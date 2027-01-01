using Tessyn.Web.Auth;
using Tessyn.Web.Mail;

namespace Tessyn.Web.Accounts;

/// <summary>Sets the password behind a one-time mail link: confirming a registration, or replacing a forgotten password (FR.38.03, FR.38.08).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class PasswordSetter
{
	private readonly AccountStore _accounts;
	private readonly IAccountConnections _connections;
	private readonly SecretTokens _tokens;
	private readonly PasswordHasher _hasher;
	private readonly PasswordGate _gate;
	private readonly MailTexts _texts;
	private readonly MailQueue _mails;
	private readonly TimeProvider _time;

	public PasswordSetter(
		AccountStore accounts,
		IAccountConnections connections,
		SecretTokens tokens,
		PasswordHasher hasher,
		PasswordGate gate,
		MailTexts texts,
		MailQueue mails,
		TimeProvider time)
	{
		_accounts = accounts;
		_connections = connections;
		_tokens = tokens;
		_hasher = hasher;
		_gate = gate;
		_texts = texts;
		_mails = mails;
		_time = time;
	}

	public async Task<SetPasswordResult> SetAsync(string token, string password, CancellationToken cancellation)
	{
		if (token.Length == 0 || _accounts.FindByMailToken(token) is not { } account || !IsOpen(account, _tokens.HashOf(token)))
			return new SetPasswordResult(SetPasswordOutcome.LinkExpired);

		if (!IsAcceptable(password, account.Email))
			return new SetPasswordResult(SetPasswordOutcome.WeakPassword);

		string passwordHash;
		using (var slot = await _gate.TryEnterAsync(cancellation))
		{
			if (slot is null)
				return new SetPasswordResult(SetPasswordOutcome.Busy);

			passwordHash = _hasher.Hash(password);
		}

		return Apply(account.Id, _tokens.HashOf(token), passwordHash);
	}

	private static bool IsAcceptable(string password, string email)
	{
		return password.Length is >= Constants.Accounts.MinPasswordLength and <= Constants.Limits.MaxPasswordLength
			&& !string.Equals(password.Trim(), email, StringComparison.OrdinalIgnoreCase);
	}

	private bool IsOpen(Account account, string tokenHash)
	{
		return account.MailTokenSha256 == tokenHash && account.MailTokenPurpose is not null && account.MailTokenExpiresUtc > _time.GetUtcNow();
	}

	/// <summary>One step under the store's lock, so of two requests with the same link exactly one gets through.</summary>
	private SetPasswordResult Apply(string accountId, string tokenHash, string passwordHash)
	{
		var epoch = _tokens.Create();
		MailTokenPurpose? used = null;
		var updated = _accounts.Update(accountId, current =>
		{
			if (!IsOpen(current, tokenHash))
				return current;

			used = current.MailTokenPurpose;
			var next = current with
			{
				PasswordHash = passwordHash,
				Epoch = epoch,
				MailTokenSha256 = null,
				MailTokenPurpose = null,
				MailTokenExpiresUtc = null,
			};
			return current.Status == AccountStatus.Unconfirmed
				? next with { Status = AccountStatus.PendingApproval, ConfirmedUtc = _time.GetUtcNow() }
				: next;
		});

		if (updated is null || used is null)
			return new SetPasswordResult(SetPasswordOutcome.LinkExpired);

		if (used == MailTokenPurpose.ConfirmEmail)
		{
			if (_texts.Admin(updated) is { } notice)
				_mails.Enqueue(notice);

			return new SetPasswordResult(SetPasswordOutcome.Pending, updated);
		}

		_connections.DisconnectBrowsers(accountId);
		_mails.Enqueue(_texts.PasswordChanged(updated));
		return new SetPasswordResult(updated.Status == AccountStatus.Approved ? SetPasswordOutcome.Approved : SetPasswordOutcome.Pending, updated);
	}
}
