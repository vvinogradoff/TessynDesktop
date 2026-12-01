using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace TessynDesktop.Services.ApiModels;

/// <summary>Where the gateway writes its answer: the HTTP listener for a CLI request, a buffer for the Test button (FR.34.8, FR.34.14).</summary>
/// <remarks>Created by Claude</remarks>
public interface IApiGatewayResponseWriter
{
	/// <summary>True once <see cref="StartAsync"/> ran; an error after that has to be an <c>event: error</c> inside the stream.</summary>
	bool Started { get; }

	/// <summary>Sends the status line and headers. <paramref name="contentLength"/> null streams the body (chunked).</summary>
	Task StartAsync(int status, IReadOnlyList<KeyValuePair<string, string>> headers, long? contentLength, CancellationToken cancellationToken);

	/// <summary>Writes and flushes. Throws <see cref="ApiGatewayClientGoneException"/> when the client has gone.</summary>
	Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken);

	/// <summary>Ends the response.</summary>
	Task CompleteAsync();
}
