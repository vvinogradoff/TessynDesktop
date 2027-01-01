using Tessyn.Web.Mail;

namespace Tessyn.Web.Accounts;

/// <summary>What the administrator may do with accounts (FR.38.05). The account is changed first and disconnected afterwards.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class AccountAdministration
{
	private readonly AccountStore _accounts;
	private readonly IAccountConnections _connections;
	private readonly SecretTokens _tokens;
	private readonly MailTexts _texts;
	private readonly MailQueue _mails;
	private readonly TimeProvider _time;
	private readonly ILogger<AccountAdministration> _logger;

	public AccountAdministration(
		AccountStore accounts,
		IAccountConnections connections,
		SecretTokens tokens,
		MailTexts texts,
		MailQueue mails,
		TimeProvider time,
		ILogger<AccountAdministration> logger)
	{
		_accounts = accounts;
		_connections = connections;
		_tokens = tokens;
		_texts = texts;
		_mails = mails;
		_time = time;
		_logger = logger;
	}

	public AdminActionOutcome Approve(string id)
	{
		var outcome = Decide(id, AccountStatus.Approved, out var account,
			AccountStatus.PendingApproval, AccountStatus.Rejected, AccountStatus.Suspended);
		if (outcome == AdminActionOutcome.Done)
			_mails.Enqueue(_texts.Approved(account!));

		return outcome;
	}

	/// <summary>The person is not told: everything keeps saying that the account waits.</summary>
	public AdminActionOutcome Reject(string id)
	{
		return Decide(id, AccountStatus.Rejected, out _, AccountStatus.PendingApproval);
	}

	public AdminActionOutcome Suspend(string id, string administratorId)
	{
		if (id == administratorId)
			return AdminActionOutcome.OwnAccount;

		var outcome = Decide(id, AccountStatus.Suspended, out _, AccountStatus.Approved);
		if (outcome != AdminActionOutcome.Done)
			return outcome;

		_connections.DisconnectBrowsers(id);
		_connections.DisconnectDesktop(id);
		return outcome;
	}

	public AdminActionOutcome Delete(string id, string administratorId)
	{
		if (_accounts.Find(id) is not { } account)
			return AdminActionOutcome.NotFound;

		if (id == administratorId || account.IsAdmin || !_accounts.Remove(id, a => !a.IsAdmin))
			return AdminActionOutcome.OwnAccount;

		_connections.Forget(id);
		_logger.LogInformation("Account {AccountId} was deleted by the administrator", id);
		return AdminActionOutcome.Done;
	}

	/// <summary>Changes the status, only from one of the given ones. A suspension also signs the account out.</summary>
	private AdminActionOutcome Decide(string id, AccountStatus to, out Account? account, params AccountStatus[] from)
	{
		var epoch = _tokens.Create();
		var changed = false;
		account = _accounts.Update(id, current =>
		{
			if (!from.Contains(current.Status))
				return current;

			changed = true;
			var next = current with { Status = to, DecidedUtc = _time.GetUtcNow() };
			return to == AccountStatus.Suspended ? next with { Epoch = epoch } : next;
		});

		if (account is null)
			return AdminActionOutcome.NotFound;

		if (!changed)
			return AdminActionOutcome.InvalidState;

		_logger.LogInformation("Account {AccountId} is now {Status}", id, to);
		return AdminActionOutcome.Done;
	}
}
