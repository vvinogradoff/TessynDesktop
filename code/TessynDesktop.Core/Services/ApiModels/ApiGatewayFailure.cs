namespace TessynDesktop.Services.ApiModels;

/// <summary>Why a gateway request did not reach an answer from the provider (FR.34.8, FR.34.14).</summary>
/// <remarks>Created by Claude</remarks>
public enum ApiGatewayFailure
{
	/// <summary>The provider answered (whatever its status).</summary>
	None,

	/// <summary>The connection failed (refused, reset, DNS).</summary>
	Network,

	/// <summary>The TLS handshake failed.</summary>
	Tls,

	/// <summary>The connect timeout or the idle timeout (no byte for 300 s) fired.</summary>
	Timeout,

	/// <summary>The client closed its connection.</summary>
	ClientGone,

	/// <summary>The caller's token or the server's Stop cancelled the request.</summary>
	Cancelled,
}
