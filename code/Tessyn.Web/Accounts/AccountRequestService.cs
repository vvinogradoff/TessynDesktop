using Microsoft.Extensions.Options;
using Tessyn.Web.Auth;
using Tessyn.Web.Mail;
using Tessyn.Web.Options;

namespace Tessyn.Web.Accounts;

/// <summary>
/// What a registration or a password request does once the answer has gone out. Everything that depends on whether the address has an account
/// happens here and nowhere else (FR.38.02). Runs one job at a time.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class AccountRequestService
{
	private const string AddressKeyPrefix = "address:";
	private const string ResetBudgetKey = "reset-mails";
	private const string NotApprovedBudgetKey = "reset-mails-not-approved";

	private readonly AccountStore _accounts;
	private readonly SecretTokens _tokens;
	private readonly MailTexts _texts;
	private readonly MailQueue _mails;
	private readonly SlidingWindowLimiter _limiter;
	private readonly Hosting.PublicSite _site;
	private readonly RegistrationOptions _options;
	private readonly TimeProvider _time;
	private readonly ILogger<AccountRequestService> _logger;

	public AccountRequestService(
		AccountStore accounts,
		SecretTokens tokens,
		MailTexts texts,
		MailQueue mails,
		SlidingWindowLimiter limiter,
		Hosting.PublicSite site,
		IOptions<TessynWebOptions> options,
		TimeProvider time,
		ILogger<AccountRequestService> logger)
	{
		_accounts = accounts;
		_tokens = tokens;
		_texts = texts;
		_mails = mails;
		_limiter = limiter;
		_site = site;
		_options = options.Value.Registration;
		_time = time;
		_logger = logger;
	}

	public void Process(AccountJob job)
	{
		// Without mail there is nothing to do, and replacing a link nobody can receive would only break the old one.
		if (!_site.CanSendMail)
			return;

		if (job.Kind == AccountJobKind.Register)
			Register(job.Email, job.Name!);
		else
			Forgot(job.Email);
	}

	private void Register(EmailAddress email, string name)
	{
		var account = _accounts.FindByEmail(email);
		if (account is null && _accounts.GetAll().Count(a => a.Status == AccountStatus.Unconfirmed) >= _options.MaxUnconfirmedAccounts)
		{
			_logger.LogWarning("A registration was dropped: {Limit} accounts already wait for their confirmation", _options.MaxUnconfirmedAccounts);
			return;
		}

		// Asked before anything changes: a new link that is never mailed would end the one the person has.
		if (!TryTakeAddressSlot(email))
			return;

		if (account is null)
		{
			Create(email, name);
			return;
		}

		switch (account.Status)
		{
			case AccountStatus.Unconfirmed:
				SendConfirm(account.Id, name);
				break;
			case AccountStatus.PendingApproval:
			case AccountStatus.Rejected:
				_mails.Enqueue(_texts.Waiting(account));
				break;
			default:
				_mails.Enqueue(_texts.AlreadyRegistered(account));
				break;
		}
	}

	private void Forgot(EmailAddress email)
	{
		if (_accounts.FindByEmail(email) is not { } account || !TryTakeAddressSlot(email))
			return;

		// Anyone can register addresses of their own and ask for mails to them, so those must not use up what the approved people need.
		var budget = account.Status == AccountStatus.Approved ? ResetBudgetKey : NotApprovedBudgetKey;
		if (!_limiter.TryTake(budget, _options.ResetMailsPerDay, TimeSpan.FromHours(Constants.Limits.MailBudgetHours), out _))
		{
			_limiter.Return(AddressKeyPrefix + email.Key);
			_logger.LogWarning("A password mail for account {AccountId} was dropped: the daily limit is reached", account.Id);
			return;
		}

		if (account.Status == AccountStatus.Unconfirmed)
		{
			SendConfirm(account.Id, account.Name);
			return;
		}

		var token = _tokens.Create();
		var expires = _time.GetUtcNow().AddHours(Constants.Accounts.ResetLinkHours);
		var updated = _accounts.Update(account.Id, a => a with
		{
			MailTokenSha256 = _tokens.HashOf(token),
			MailTokenPurpose = MailTokenPurpose.ResetPassword,
			MailTokenExpiresUtc = expires,
		});
		if (updated is not null)
			_mails.Enqueue(_texts.Reset(updated, token));
	}

	private void Create(EmailAddress email, string name)
	{
		var token = _tokens.Create();
		var now = _time.GetUtcNow();
		var account = new Account
		{
			Id = Guid.NewGuid().ToString("N"),
			Email = email.Value,
			Name = name,
			Status = AccountStatus.Unconfirmed,
			Epoch = _tokens.Create(),
			MailTokenSha256 = _tokens.HashOf(token),
			MailTokenPurpose = MailTokenPurpose.ConfirmEmail,
			MailTokenExpiresUtc = now.AddHours(Constants.Accounts.ConfirmLinkHours),
			CreatedUtc = now,
		};
		if (_accounts.TryAdd(account))
			_mails.Enqueue(_texts.Confirm(account, token));
	}

	/// <summary>A new confirmation link (the old one stops working) for an account that is still unconfirmed.</summary>
	private void SendConfirm(string accountId, string name)
	{
		var token = _tokens.Create();
		var hash = _tokens.HashOf(token);
		var expires = _time.GetUtcNow().AddHours(Constants.Accounts.ConfirmLinkHours);
		var updated = _accounts.Update(accountId, a => a.Status != AccountStatus.Unconfirmed
			? a
			: a with { Name = name, MailTokenSha256 = hash, MailTokenPurpose = MailTokenPurpose.ConfirmEmail, MailTokenExpiresUtc = expires });
		if (updated?.MailTokenSha256 == hash)
			_mails.Enqueue(_texts.Confirm(updated, token));
	}

	private bool TryTakeAddressSlot(EmailAddress email)
	{
		return _limiter.TryTake(AddressKeyPrefix + email.Key, _options.MailsPerAddressPerDay, TimeSpan.FromHours(Constants.Limits.MailBudgetHours), out _);
	}
}
