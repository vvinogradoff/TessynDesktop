using System.Collections.Generic;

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

	/// <summary>Creates or replaces a key. Throws <see cref="System.ArgumentException"/> (never naming the value) when the name or value breaks the rules.</summary>
	void Save(string name, string value);

	/// <summary>Deletes a key; false when it was not stored. Whether a model uses it is the caller's check.</summary>
	bool Delete(string name);
}
