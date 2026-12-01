using System;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace TessynDesktop.Services.ApiModels;

/// <summary>Gateway tokens indexed by their SHA-256; the lookup result is confirmed with a constant-time compare (FR.34.14).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class ApiGatewayTokenRegistry : IApiGatewayTokenRegistry
{
	/// <summary>A token is 43 base64url characters; anything much longer cannot be one.</summary>
	private const int MaxTokenLength = 256;

	private sealed record Entry(byte[] Hash, ApiGatewayGrant Grant);

	private readonly ConcurrentDictionary<string, Entry> _byHash = new(StringComparer.Ordinal);

	public string Mint(string nodeId, string modelId)
	{
		ArgumentException.ThrowIfNullOrEmpty(nodeId);
		ArgumentException.ThrowIfNullOrEmpty(modelId);

		while (true)
		{
			var bytes = RandomNumberGenerator.GetBytes(Constants.ApiModels.GatewayTokenBytes);
			var token = Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
			var hash = Hash(token);
			if (_byHash.TryAdd(Convert.ToHexString(hash), new Entry(hash, new ApiGatewayGrant(nodeId, modelId))))
				return token;
		}
	}

	public void Revoke(string token)
	{
		if (string.IsNullOrEmpty(token) || token.Length > MaxTokenLength)
			return;
		_byHash.TryRemove(Convert.ToHexString(Hash(token)), out _);
	}

	public ApiGatewayGrant? Validate(string? token)
	{
		if (string.IsNullOrEmpty(token) || token.Length > MaxTokenLength)
			return null;
		var hash = Hash(token);
		if (!_byHash.TryGetValue(Convert.ToHexString(hash), out var entry))
			return null;
		return CryptographicOperations.FixedTimeEquals(hash, entry.Hash) ? entry.Grant : null;
	}

	private static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));
}
