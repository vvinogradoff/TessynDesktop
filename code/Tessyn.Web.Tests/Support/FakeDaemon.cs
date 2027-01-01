using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Tessyn.Web.Tests.Support;

/// <summary>Plays the desktop connector: holds /link/stream open, reads requests, posts replies and events.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class FakeDaemon : IAsyncDisposable
{
	private readonly HttpClient _http;
	private readonly SseClient _stream;
	private readonly string _token;

	private FakeDaemon(HttpClient http, SseClient stream, string token)
	{
		_http = http;
		_stream = stream;
		_token = token;
	}

	public SseClient Stream => _stream;

	public static async Task<FakeDaemon> ConnectAsync(TessynWebFactory factory, string token = TessynWebFactory.LinkToken)
	{
		var http = factory.CreateDaemonHttp();
		var stream = await SseClient.OpenAsync(http, Constants.Paths.LinkStream, request =>
		{
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
			request.Headers.Add(Constants.Headers.Daemon, TessynWebFactory.DaemonName);
			request.Headers.Add(Constants.Headers.Protocol, "1");
		});
		var daemon = new FakeDaemon(http, stream, token);
		return daemon;
	}

	public async Task<JsonDocument> ReadRequestAsync(TimeSpan? timeout = null)
	{
		var frame = await _stream.NextDataAsync(timeout);
		return JsonDocument.Parse(frame.Data!);
	}

	public Task<HttpResponseMessage> ReplyAsync(string id, string resultJson)
	{
		return PostAsync(Constants.Paths.LinkReply, $"[{{\"jsonrpc\":\"2.0\",\"id\":\"{id}\",\"result\":{resultJson}}}]");
	}

	public Task<HttpResponseMessage> ReplyErrorAsync(string id, int code, string message)
	{
		return PostAsync(Constants.Paths.LinkReply, $"[{{\"jsonrpc\":\"2.0\",\"id\":\"{id}\",\"error\":{{\"code\":{code},\"message\":\"{message}\"}}}}]");
	}

	public Task<HttpResponseMessage> PostEventsAsync(string eventsJson)
	{
		return PostAsync(Constants.Paths.LinkEvents, $"{{\"events\":{eventsJson}}}");
	}

	/// <summary>Posts with the token this daemon connected with, unless another one is given.</summary>
	public async Task<HttpResponseMessage> PostAsync(string path, string json, string? token = null)
	{
		var request = new HttpRequestMessage(HttpMethod.Post, path)
		{
			Content = new StringContent(json, Encoding.UTF8, Constants.ContentTypes.Json),
		};
		request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token ?? _token);
		return await _http.SendAsync(request);
	}

	public async Task<HttpResponseMessage> GetAsync(string path, string? token = TessynWebFactory.LinkToken)
	{
		var request = new HttpRequestMessage(HttpMethod.Get, path);
		if (token != null)
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
		return await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
	}

	public async ValueTask DisposeAsync()
	{
		await _stream.DisposeAsync();
		_http.Dispose();
	}
}
