using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace TessynDesktop.Services.ApiModels;

/// <summary>Collects a gateway answer in memory. Used by the Test button, which runs the same code path as a turn (FR.34.8).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class BufferedGatewayWriter : IApiGatewayResponseWriter
{
	private readonly MemoryStream _body = new();

	public bool Started { get; private set; }

	public int Status { get; private set; }

	public IReadOnlyList<KeyValuePair<string, string>> Headers { get; private set; } = [];

	public string Body => Encoding.UTF8.GetString(_body.GetBuffer(), 0, (int)_body.Length);

	public Task StartAsync(int status, IReadOnlyList<KeyValuePair<string, string>> headers, long? contentLength, CancellationToken cancellationToken)
	{
		Status = status;
		Headers = headers;
		Started = true;
		return Task.CompletedTask;
	}

	public Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
	{
		_body.Write(data.Span);
		return Task.CompletedTask;
	}

	public Task CompleteAsync() => Task.CompletedTask;
}
