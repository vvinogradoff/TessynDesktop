namespace Tessyn.Web.Accounts;

/// <summary>An unchangeable snapshot of all accounts with the lookups the server needs. A change makes a new snapshot, so readers never wait or see half a change.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class AccountIndex
{
	private readonly Dictionary<string, Account> _byId = new(StringComparer.Ordinal);
	private readonly Dictionary<string, Account> _byEmail = new(StringComparer.Ordinal);
	private readonly Dictionary<string, Account> _byLinkToken = new(StringComparer.Ordinal);
	private readonly Dictionary<string, Account> _byMailToken = new(StringComparer.Ordinal);

	/// <summary>Throws <see cref="ArgumentException"/> when two accounts share an id, an address or a token.</summary>
	public AccountIndex(IEnumerable<Account> accounts)
	{
		foreach (var account in accounts)
		{
			_byId.Add(account.Id, account);
			_byEmail.Add(EmailAddress.KeyOf(account.Email), account);
			if (account.LinkTokenSha256 is { } linkToken)
				_byLinkToken.Add(linkToken, account);

			if (account.MailTokenSha256 is { } mailToken)
				_byMailToken.Add(mailToken, account);
		}
	}

	public static AccountIndex Empty { get; } = new([]);

	public IReadOnlyCollection<Account> All => _byId.Values;

	public Account? ById(string id)
	{
		return _byId.GetValueOrDefault(id);
	}

	public Account? ByEmailKey(string key)
	{
		return _byEmail.GetValueOrDefault(key);
	}

	public Account? ByLinkTokenHash(string hash)
	{
		return _byLinkToken.GetValueOrDefault(hash);
	}

	public Account? ByMailTokenHash(string hash)
	{
		return _byMailToken.GetValueOrDefault(hash);
	}

	/// <summary>This snapshot with the account added, or replacing the one with the same id.</summary>
	public AccountIndex With(Account account)
	{
		return new AccountIndex(_byId.Values.Where(a => a.Id != account.Id).Append(account));
	}

	public AccountIndex Without(string id)
	{
		return new AccountIndex(_byId.Values.Where(a => a.Id != id));
	}
}
