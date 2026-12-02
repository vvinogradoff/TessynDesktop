using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace TessynDesktop.Services.ApiModels;

/// <summary>The DPAPI-protected store of provider keys, by name (FR.34.4). Write-only for clients: only the daemon's gateway code calls <see cref="Load"/>.</summary>
/// <remarks>Created by Claude</remarks>
public interface IApiKeyStore
{
	/// <summary>The stored key names, sorted. Never a value.</summary>
	IReadOnlyList<string> ListNames();

	bool Exists(string name);

	/// <summary>The key value, or null when the name is not stored. For the gateway only.</summary>
	string? Load(string name);

	/// <summary>
	/// Makes an authorized GET to <paramref name="url"/> with the named key added as <c>Authorization: Bearer &lt;key&gt;</c> (FR.34.28).
	/// The key stays inside the store: the caller receives only the status and the response body. A missing key answers <c>(-1, null)</c>
	/// without any request; a transport failure also answers <c>(-1, null)</c> (the caller keeps its last reading).
	/// </summary>
	Task<ApiKeyStoreResponse> GetAuthorizedAsync(string name, string url, CancellationToken cancellationToken);

	/// <summary>Creates or replaces a key. Throws <see cref="System.ArgumentException"/> (never naming the value) when the name or value breaks the rules.</summary>
	void Save(string name, string value);

	/// <summary>Deletes a key; false when it was not stored. Whether a model uses it is the caller's check.</summary>
	bool Delete(string name);
}

/// <summary>The answer of <see cref="IApiKeyStore.GetAuthorizedAsync"/>: the HTTP status, or -1 when no request was made, and the body (never the key).</summary>
/// <remarks>Created by Claude</remarks>
public sealed record ApiKeyStoreResponse(int StatusCode, string? Body);
