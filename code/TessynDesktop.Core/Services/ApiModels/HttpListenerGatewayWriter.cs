using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace TessynDesktop.Services.ApiModels;

/// <summary>Writes a gateway answer to an <see cref="HttpListenerResponse"/>, flushing every chunk (FR.34.14).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class HttpListenerGatewayWriter : IApiGatewayResponseWriter
{
	private readonly HttpListenerResponse _response;
	private bool _closed;

	public HttpListenerGatewayWriter(HttpListenerResponse response)
	{
		_response = response;
	}

	public bool Started { get; private set; }

	public Task StartAsync(int status, IReadOnlyList<KeyValuePair<string, string>> headers, long? contentLength, CancellationToken cancellationToken)
	{
		_response.StatusCode = status;
		foreach (var (name, value) in headers)
		{
			if (string.Equals(name, "Content-Type", StringComparison.OrdinalIgnoreCase))
			{
				_response.ContentType = value;
				continue;
			}

			try { _response.Headers.Add(name, value); }
			catch (ArgumentException) { /* a header HttpListener manages itself */ }
		}

		if (contentLength is { } length)
			_response.ContentLength64 = length;
		else
			_response.SendChunked = true;

		Started = true;
		return Task.CompletedTask;
	}

	public async Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
	{
		try
		{
			await _response.OutputStream.WriteAsync(data, cancellationToken);
			await _response.OutputStream.FlushAsync(cancellationToken);
		}
		catch (Exception ex) when (ex is HttpListenerException or IOException or ObjectDisposedException or InvalidOperationException)
		{
			throw new ApiGatewayClientGoneException(ex);
		}
	}

	public Task CompleteAsync()
	{
		if (_closed)
			return Task.CompletedTask;
		_closed = true;
		try { _response.Close(); }
		catch { /* best effort: the client may already be gone */ }
		return Task.CompletedTask;
	}
}
