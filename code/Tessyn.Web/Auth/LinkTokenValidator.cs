using Tessyn.Web.Accounts;

namespace Tessyn.Web.Auth;

/// <summary>Finds the account whose desktop is calling by the Bearer token of a link request.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class LinkTokenValidator
{
	private readonly AccountStore _accounts;

	public LinkTokenValidator(AccountStore accounts)
	{
		_accounts = accounts;
	}

	/// <summary>The approved account this desktop belongs to; null for a missing, unknown or replaced token and for an account that may not connect (any more).</summary>
	public Account? Authenticate(HttpRequest request)
	{
		var header = request.Headers.Authorization.ToString();
		if (!header.StartsWith(Constants.Headers.BearerPrefix, StringComparison.OrdinalIgnoreCase))
			return null;

		var presented = header[Constants.Headers.BearerPrefix.Length..].Trim();
		return presented.Length > 0 && _accounts.FindByLinkToken(presented) is { Status: AccountStatus.Approved } account ? account : null;
	}
}
