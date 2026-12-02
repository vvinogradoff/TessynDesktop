using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using static TessynDesktop.Services.ApiModels.Translation.ApiModelTranslationConstants;

namespace TessynDesktop.Services.ApiModels.Translation;

/// <summary>
/// Carries the provider reasoning_details through the Anthropic thinking signature: <c>tg1:</c> + base64url(JSON array),
/// or <c>tg1:</c> + sha256 hex when the JSON exceeds the cap (such a signature cannot be decoded again).
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class ReasoningSignatureCodec
{
	private const int Sha256HexLength = 64;

	/// <summary>The signature for a reasoning_details array (null or empty means "[]").</summary>
	public string Encode(JsonArray? details)
	{
		var json = details?.ToJsonString() ?? "[]";
		var bytes = Encoding.UTF8.GetBytes(json);
		if (bytes.Length > Limits.MaxSignatureBytes)
			return Text.SignaturePrefix + Convert.ToHexStringLower(SHA256.HashData(bytes));

		return Text.SignaturePrefix + Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
	}

	/// <summary>The reasoning_details array, or null when the signature is not ours, is a hash, or is malformed.</summary>
	public JsonArray? Decode(string? signature)
	{
		if (string.IsNullOrEmpty(signature) || !signature.StartsWith(Text.SignaturePrefix, StringComparison.Ordinal))
			return null;

		var payload = signature[Text.SignaturePrefix.Length..];
		if (payload.Length == Sha256HexLength && payload.All(Uri.IsHexDigit))
			return null;

		try
		{
			var base64 = payload.Replace('-', '+').Replace('_', '/');
			base64 = base64.PadRight(base64.Length + (4 - base64.Length % 4) % 4, '=');
			return JsonNode.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(base64))) as JsonArray;
		}
		catch (Exception ex) when (ex is FormatException or System.Text.Json.JsonException)
		{
			return null;
		}
	}
}
