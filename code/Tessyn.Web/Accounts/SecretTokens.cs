using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace Tessyn.Web.Accounts;

/// <summary>Random secrets that are shown or mailed once (link tokens, mail links) and the hash that is kept instead.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class SecretTokens
{
	/// <summary>A new token: 256 random bits, URL-safe.</summary>
	public string Create()
	{
		return Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(Constants.Limits.TokenBytes));
	}

	/// <summary>SHA-256 as lower-case hex. A plain hash is enough: the tokens are random and long, so there is nothing to guess.</summary>
	public string HashOf(string token)
	{
		return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
	}

	/// <summary>True for text that can be the hash of a token.</summary>
	public bool IsHash(string text)
	{
		return text.Length == Constants.Limits.Sha256HexLength && text.All(char.IsAsciiHexDigit);
	}
}
