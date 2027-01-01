using Microsoft.Extensions.Options;
using Tessyn.Web.Auth;
using Tessyn.Web.Options;

namespace Tessyn.Web.Accounts;

/// <summary>
/// The first account of an installation: the login and link token from the configuration, which is what the server used before it had accounts
/// (FR.38.41). Read only while there is no accounts file; afterwards the account is changed on the site like any other.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class AdministratorSeed
{
	private readonly IOptions<TessynWebOptions> _options;
	private readonly PasswordHasher _hasher;
	private readonly SecretTokens _tokens;
	private readonly TimeProvider _time;

	public AdministratorSeed(IOptions<TessynWebOptions> options, PasswordHasher hasher, SecretTokens tokens, TimeProvider time)
	{
		_options = options;
		_hasher = hasher;
		_tokens = tokens;
		_time = time;
	}

	/// <summary>Null when the configuration names no usable login (the start-up validation then says what is missing).</summary>
	public Account? Create()
	{
		var auth = _options.Value.Auth;
		var linkToken = string.IsNullOrWhiteSpace(_options.Value.Link.TokenSha256) ? null : _options.Value.Link.TokenSha256;
		var email = EmailAddress.TryParse(auth.Email);
		if (email is null || !_hasher.IsValidFormat(auth.PasswordHash) || (linkToken is not null && !_tokens.IsHash(linkToken)))
			return null;

		var now = _time.GetUtcNow();
		return new Account
		{
			Id = Guid.NewGuid().ToString("N"),
			Email = email.Value,
			Name = Constants.Accounts.AdministratorName,
			Status = AccountStatus.Approved,
			IsAdmin = true,
			PasswordHash = auth.PasswordHash,
			Epoch = _tokens.Create(),
			LinkTokenSha256 = linkToken?.ToLowerInvariant(),
			LinkTokenCreatedUtc = linkToken is null ? null : now,
			CreatedUtc = now,
			ConfirmedUtc = now,
			AdminNotifiedUtc = now,
			DecidedUtc = now,
		};
	}
}
