using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Tessyn.Web.Accounts;
using Tessyn.Web.Options;

namespace Tessyn.Web.Auth;

/// <summary>Builds and checks the login ticket's claims: the account, a security stamp (password hash + the account's epoch) and an absolute expiry.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class AuthSessionService
{
	private readonly AccountStore _accounts;
	private readonly IAccountConnections _connections;
	private readonly SecretTokens _tokens;
	private readonly IOptions<TessynWebOptions> _options;
	private readonly TimeProvider _time;

	public AuthSessionService(AccountStore accounts, IAccountConnections connections, SecretTokens tokens, IOptions<TessynWebOptions> options, TimeProvider time)
	{
		_accounts = accounts;
		_connections = connections;
		_tokens = tokens;
		_options = options;
		_time = time;
	}

	public ClaimsPrincipal CreatePrincipal(Account account)
	{
		var absoluteExpiry = _time.GetUtcNow().AddDays(_options.Value.Auth.AbsoluteDays).ToUnixTimeSeconds();
		var identity = new ClaimsIdentity(
			[
				new Claim(ClaimTypes.NameIdentifier, account.Id),
				new Claim(ClaimTypes.Name, account.Email),
				new Claim(Constants.Auth.StampClaim, SessionStamp(account)),
				new Claim(Constants.Auth.AbsoluteExpiryClaim, absoluteExpiry.ToString(CultureInfo.InvariantCulture)),
			],
			Constants.Auth.CookieScheme);
		return new ClaimsPrincipal(identity);
	}

	/// <summary>
	/// Notes the sign-in of an account whose password has just been verified and returns the account to sign in. Null when its password or status
	/// changed, or it was deleted, while the (slow) check ran: the old password must not open a session after that.
	/// </summary>
	public Account? RecordSignIn(Account verified)
	{
		var now = _time.GetUtcNow();
		var current = _accounts.Update(verified.Id, account => IsUnchanged(account) ? account with { LastSignInUtc = now } : account);
		return current is not null && IsUnchanged(current) ? current : null;

		bool IsUnchanged(Account account) => account.Status == AccountStatus.Approved && account.PasswordHash == verified.PasswordHash;
	}

	/// <summary>
	/// The account behind a sign-in as it is right now, or null when the sign-in no longer counts: the account is gone or not approved (any more),
	/// it signed out, its password changed, or the absolute lifetime is over.
	/// </summary>
	public Account? Authenticate(ClaimsPrincipal? principal)
	{
		var stamp = principal?.FindFirstValue(Constants.Auth.StampClaim);
		var expiry = principal?.FindFirstValue(Constants.Auth.AbsoluteExpiryClaim);
		if (stamp is null || expiry is null)
			return null;

		if (!long.TryParse(expiry, NumberStyles.None, CultureInfo.InvariantCulture, out var expirySeconds)
			|| _time.GetUtcNow().ToUnixTimeSeconds() >= expirySeconds)
			return null;

		if (_accounts.Find(principal!.AccountId()) is not { Status: AccountStatus.Approved } account)
			return null;

		return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(stamp), Encoding.UTF8.GetBytes(SessionStamp(account))) ? account : null;
	}

	/// <summary>How long this sign-in can last at the very most; zero when that is over.</summary>
	public TimeSpan RemainingLifetime(ClaimsPrincipal principal)
	{
		if (!long.TryParse(principal.FindFirstValue(Constants.Auth.AbsoluteExpiryClaim), NumberStyles.None, CultureInfo.InvariantCulture, out var expirySeconds))
			return TimeSpan.Zero;

		var left = TimeSpan.FromSeconds(expirySeconds) - (_time.GetUtcNow() - DateTimeOffset.UnixEpoch);
		return left > TimeSpan.Zero ? left : TimeSpan.Zero;
	}

	/// <summary>Invalidates every sign-in of this account and ends its open browser streams. Other accounts are not touched.</summary>
	public void SignOutEverywhere(string accountId)
	{
		_accounts.Update(accountId, account => account with { Epoch = _tokens.Create() });
		_connections.DisconnectBrowsers(accountId);
	}

	/// <summary>Hash of the account's password hash, stable across logouts (used for the trusted-device cookie).</summary>
	public string PasswordStamp(Account account)
	{
		return Hex(account.PasswordHash ?? string.Empty);
	}

	private static string SessionStamp(Account account)
	{
		return Hex(account.PasswordHash + "\n" + account.Epoch);
	}

	private static string Hex(string value)
	{
		return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
	}
}
