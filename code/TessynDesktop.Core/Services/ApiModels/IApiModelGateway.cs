using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace TessynDesktop.Services.ApiModels;

/// <summary>The gateway between the CLI and the hosted provider (FR.34.14-FR.34.16).</summary>
/// <remarks>Created by Claude</remarks>
public interface IApiModelGateway
{
	/// <summary>Handles one request addressed to <c>/api-models/</c> on the loopback listener: Origin, path, token, model, key, then <see cref="ProcessAsync"/>.</summary>
	Task HandleAsync(HttpListenerContext context);

	/// <summary>The code path shared by turns and the Test button: pass-through or translation, streamed into <paramref name="writer"/>.</summary>
	Task<ApiGatewayResult> ProcessAsync(ApiGatewayCall call, IApiGatewayResponseWriter writer, CancellationToken cancellationToken);

	/// <summary>Cancels every open gateway request (the server's Stop).</summary>
	void CancelAll();
}
