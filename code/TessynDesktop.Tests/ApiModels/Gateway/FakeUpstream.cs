using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace TessynDesktop.Tests.ApiModels.Gateway;

/// <summary>One request a fake upstream received.</summary>
internal sealed record FakeUpstreamRequest(string Method, string PathAndQuery, IReadOnlyDictionary<string, string> Headers, byte[] Body)
{
	public string BodyText => Encoding.UTF8.GetString(Body);

	public JsonNode? BodyJson => Body.Length == 0 ? null : JsonNode.Parse(BodyText);

	public string? Header(string name) => Headers.TryGetValue(name, out var value) ? value : null;
}

/// <summary>What a script can do with the request in hand (FR.34.27): a streamed answer, a tool call, an error status, a slow stream, a dropped connection.</summary>
internal sealed class FakeUpstreamContext
{
	private readonly HttpListenerContext _context;
	private readonly FakeUpstream _owner;

	public FakeUpstreamContext(HttpListenerContext context, FakeUpstreamRequest request, FakeUpstream owner)
	{
		_context = context;
		Request = request;
		_owner = owner;
	}

	public FakeUpstreamRequest Request { get; }

	/// <summary>A plain answer with a body.</summary>
	public async Task JsonAsync(int status, string body, string contentType = "application/json", params (string Name, string Value)[] headers)
	{
		var bytes = Encoding.UTF8.GetBytes(body);
		_context.Response.StatusCode = status;
		_context.Response.ContentType = contentType;
		foreach (var (name, value) in headers)
			_context.Response.Headers.Add(name, value);
		_context.Response.ContentLength64 = bytes.Length;
		await _context.Response.OutputStream.WriteAsync(bytes);
		_context.Response.Close();
	}

	/// <summary>A gzip-compressed answer with <c>Content-Encoding: gzip</c>.</summary>
	public async Task GzipAsync(int status, string body, string contentType)
	{
		using var buffer = new MemoryStream();
		await using (var gzip = new GZipStream(buffer, CompressionLevel.Fastest, leaveOpen: true))
			await gzip.WriteAsync(Encoding.UTF8.GetBytes(body));
		var bytes = buffer.ToArray();
		_context.Response.StatusCode = status;
		_context.Response.ContentType = contentType;
		_context.Response.Headers.Add("Content-Encoding", "gzip");
		_context.Response.ContentLength64 = bytes.Length;
		await _context.Response.OutputStream.WriteAsync(bytes);
		_context.Response.Close();
	}

	/// <summary>A streamed answer: every chunk is flushed, with <paramref name="gap"/> between them. Notes a client disconnect when a write fails.</summary>
	public async Task StreamAsync(IEnumerable<string> chunks, TimeSpan? gap = null, int status = 200, string contentType = "text/event-stream", params (string Name, string Value)[] headers)
	{
		_context.Response.StatusCode = status;
		_context.Response.ContentType = contentType;
		foreach (var (name, value) in headers)
			_context.Response.Headers.Add(name, value);
		_context.Response.SendChunked = true;
		try
		{
			foreach (var chunk in chunks)
			{
				await _context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(chunk));
				await _context.Response.OutputStream.FlushAsync();
				_owner.NoteChunkSent();
				if (gap is { } delay)
					await Task.Delay(delay);
			}

			_context.Response.Close();
		}
		catch (Exception)
		{
			_owner.NoteClientDisconnected();
		}
	}

	/// <summary>An endless slow stream of comment lines: ends only when the gateway drops the request.</summary>
	public Task StreamForeverAsync(TimeSpan gap) => StreamAsync(Forever(), gap);

	private static IEnumerable<string> Forever()
	{
		while (true)
			yield return ": keepalive\n\n";
	}

	/// <summary>Closes the connection without an answer.</summary>
	public void Abort() => _context.Response.Abort();

	/// <summary>Never answers (until the test ends).</summary>
	public Task HangAsync(CancellationToken ct) => Task.Delay(Timeout.Infinite, ct).ContinueWith(_ => { }, TaskScheduler.Default);
}

/// <summary>
/// A scripted fake provider on a loopback port (FR.34.27): the Anthropic-type upstream A or the OpenAI-type upstream B.
/// Set <see cref="Script"/> per test; every request is recorded.
/// </summary>
internal sealed class FakeUpstream : IDisposable
{
	private readonly HttpListener _listener;
	private readonly CancellationTokenSource _stop = new();
	private readonly ConcurrentQueue<FakeUpstreamRequest> _requests = new();
	private readonly TaskCompletionSource _clientDisconnected = new(TaskCreationOptions.RunContinuationsAsynchronously);
	private readonly TaskCompletionSource _firstChunk = new(TaskCreationOptions.RunContinuationsAsynchronously);

	public FakeUpstream()
	{
		// ISSUE.017: the probed port can be taken by another process before the listener binds; try a fresh port a few times.
		for (var attempt = 0; ; attempt++)
		{
			var port = FreePort();
			var listener = new HttpListener();
			listener.Prefixes.Add($"http://127.0.0.1:{port}/");
			try
			{
				listener.Start();
			}
			catch (HttpListenerException) when (attempt < 10)
			{
				listener.Close();
				continue;
			}

			_listener = listener;
			Port = port;
			break;
		}

		_ = AcceptLoopAsync();
	}

	public int Port { get; }

	public IReadOnlyList<FakeUpstreamRequest> Requests => _requests.ToArray();

	/// <summary>The script that answers every request; the default answers 500.</summary>
	public Func<FakeUpstreamContext, Task> Script { get; set; } = ctx => ctx.JsonAsync(500, "{}");

	public Task ClientDisconnected => _clientDisconnected.Task;

	public Task FirstChunkSent => _firstChunk.Task;

	internal void NoteClientDisconnected() => _clientDisconnected.TrySetResult();

	internal void NoteChunkSent() => _firstChunk.TrySetResult();

	public async Task<FakeUpstreamRequest> WaitForRequestAsync(TimeSpan? timeout = null)
	{
		var until = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(10));
		while (DateTime.UtcNow < until)
		{
			if (_requests.TryPeek(out var first))
				return first;
			await Task.Delay(10);
		}

		throw new TimeoutException("The fake upstream received no request.");
	}

	private async Task AcceptLoopAsync()
	{
		while (!_stop.IsCancellationRequested)
		{
			HttpListenerContext context;
			try { context = await _listener.GetContextAsync(); }
			catch { return; }

			_ = HandleAsync(context);
		}
	}

	private async Task HandleAsync(HttpListenerContext context)
	{
		try
		{
			using var body = new MemoryStream();
			await context.Request.InputStream.CopyToAsync(body);
			var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
			foreach (var name in context.Request.Headers.AllKeys)
				if (name != null)
					headers[name] = context.Request.Headers[name] ?? string.Empty;

			var request = new FakeUpstreamRequest(context.Request.HttpMethod, context.Request.RawUrl ?? string.Empty, headers, body.ToArray());
			_requests.Enqueue(request);
			await Script(new FakeUpstreamContext(context, request, this));
		}
		catch
		{
			try { context.Response.Abort(); } catch { /* gone */ }
		}
	}

	private static int FreePort() => GatewayTestEnv.ClaimPort();

	public void Dispose()
	{
		_stop.Cancel();
		try { _listener.Close(); } catch { /* best effort */ }
	}
}
