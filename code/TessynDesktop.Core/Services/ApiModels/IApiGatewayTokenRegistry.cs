namespace TessynDesktop.Services.ApiModels;

/// <summary>In-memory registry of gateway tokens, one per CLI process (FR.34.14). Tokens are never persisted or logged.</summary>
/// <remarks>Created by Claude</remarks>
public interface IApiGatewayTokenRegistry
{
	/// <summary>Mints a token (32 random bytes, base64url) bound to one session node and one model id.</summary>
	string Mint(string nodeId, string modelId);

	void Revoke(string token);

	/// <summary>The grant of a live token, or null for null, unknown or revoked. Thread-safe.</summary>
	ApiGatewayGrant? Validate(string? token);
}
