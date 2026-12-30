using Tessyn.Web.Mail;

namespace Tessyn.Web.Accounts;

/// <summary>Removes registrations nobody confirmed (at start and every hour) and, at start, makes the administrator's notices that never went out.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class AccountMaintenance : BackgroundService
{
	private readonly AccountStore _accounts;
	private readonly MailTexts _texts;
	private readonly MailQueue _mails;
	private readonly TimeProvider _time;
	private readonly ILogger<AccountMaintenance> _logger;

	public AccountMaintenance(AccountStore accounts, MailTexts texts, MailQueue mails, TimeProvider time, ILogger<AccountMaintenance> logger)
	{
		_accounts = accounts;
		_texts = texts;
		_mails = mails;
		_time = time;
		_logger = logger;
	}

	/// <summary>Removes every unconfirmed account whose link has expired.</summary>
	public void Purge()
	{
		var now = _time.GetUtcNow();
		foreach (var account in _accounts.GetAll().Where(a => IsAbandoned(a, now)))
		{
			if (_accounts.Remove(account.Id, a => IsAbandoned(a, now)))
				_logger.LogInformation("Removed account {AccountId}: it was never confirmed", account.Id);
		}
	}

	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		NotifyAboutPending();
		try
		{
			while (!stoppingToken.IsCancellationRequested)
			{
				TryPurge();
				await Task.Delay(TimeSpan.FromHours(Constants.Accounts.PurgeHours), _time, stoppingToken);
			}
		}
		catch (OperationCanceledException)
		{
			// The server is stopping.
		}
	}

	private static bool IsAbandoned(Account account, DateTimeOffset now)
	{
		return account.Status == AccountStatus.Unconfirmed && !(account.MailTokenExpiresUtc > now);
	}

	private void TryPurge()
	{
		try
		{
			Purge();
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			_logger.LogError("Removing unconfirmed accounts failed: {Error}", ex.GetType().Name);
		}
	}

	private void NotifyAboutPending()
	{
		foreach (var account in _accounts.GetAll().Where(a => a is { Status: AccountStatus.PendingApproval, AdminNotifiedUtc: null }))
		{
			if (_texts.Admin(account) is { } mail)
				_mails.Enqueue(mail);
		}
	}
}
