using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Serilog;

namespace TessynDesktop.Services.ApiModels;

/// <summary>
/// One DPAPI (CurrentUser) file holding a JSON object of name to value (FR.34.4). Written to <c>.tmp</c> and moved over the target; one lock
/// serialises every read and write. A missing, corrupt or other-user file loads as empty and logs a Warning (the pattern of <see cref="TelegramTokenStore"/>).
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class ApiKeyStore : IApiKeyStore
{
	private static readonly ILogger _log = Log.ForContext<ApiKeyStore>();

	private readonly string _path;
	private readonly object _lock = new();

	public ApiKeyStore() : this(Path.Combine(Constants.DataRoot, Constants.ApiModels.KeyFileName))
	{
	}

	/// <summary>Constructor for testing: a custom file path.</summary>
	public ApiKeyStore(string path)
	{
		_path = path;
		var dir = Path.GetDirectoryName(_path);
		if (!string.IsNullOrEmpty(dir))
			Directory.CreateDirectory(dir);
	}

	public IReadOnlyList<string> ListNames()
	{
		lock (_lock)
			return ReadAll().Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();
	}

	public bool Exists(string name)
	{
		if (!ApiKeyRules.IsValidName(name))
			return false;
		lock (_lock)
			return ReadAll().ContainsKey(name);
	}

	public string? Load(string name)
	{
		if (!ApiKeyRules.IsValidName(name))
			return null;
		lock (_lock)
			return ReadAll().TryGetValue(name, out var value) ? value : null;
	}

	public void Save(string name, string value)
	{
		if (!ApiKeyRules.IsValidName(name))
			throw new ArgumentException(Constants.ApiModels.KeyNameInvalidMessage, nameof(name));
		var trimmed = ApiKeyRules.NormalizeValue(value);
		if (!ApiKeyRules.IsValidValue(trimmed))
			throw new ArgumentException(Constants.ApiModels.KeyValueInvalidMessage, nameof(value));

		lock (_lock)
		{
			var all = ReadAll();
			// Names are unique case-insensitively: replacing keeps the casing the key was first stored with.
			var existing = all.Keys.FirstOrDefault(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase));
			all[existing ?? name] = trimmed;
			WriteAll(all);
		}
	}

	public bool Delete(string name)
	{
		if (!ApiKeyRules.IsValidName(name))
			return false;
		lock (_lock)
		{
			var all = ReadAll();
			if (!all.Remove(name))
				return false;
			WriteAll(all);
			return true;
		}
	}

	/// <summary>Reads the file; must be called under <see cref="_lock"/>. Never throws.</summary>
	private Dictionary<string, string> ReadAll()
	{
		var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		if (!File.Exists(_path))
			return result;

		try
		{
			var encrypted = File.ReadAllBytes(_path);
			var plaintext = ProtectedData.Unprotect(encrypted, optionalEntropy: null, DataProtectionScope.CurrentUser);
			var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(plaintext);
			if (parsed is null)
				return result;
			foreach (var (k, v) in parsed)
				if (ApiKeyRules.IsValidName(k) && !string.IsNullOrEmpty(v))
					result[k] = v;
		}
		catch (Exception ex)
		{
			// Corrupt, or protected by another user: "no keys". Only the exception type is logged, never content.
			_log.Warning("ApiKeyStore: could not read or decrypt the key file ({ExceptionType}); treating it as empty", ex.GetType().Name);
			result.Clear();
		}
		return result;
	}

	private void WriteAll(Dictionary<string, string> all)
	{
		var plaintext = JsonSerializer.SerializeToUtf8Bytes(all);
		var encrypted = ProtectedData.Protect(plaintext, optionalEntropy: null, DataProtectionScope.CurrentUser);
		var tempPath = _path + ".tmp";
		File.WriteAllBytes(tempPath, encrypted);
		File.Move(tempPath, _path, overwrite: true);
	}
}
