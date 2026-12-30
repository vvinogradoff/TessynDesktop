using System.Threading.Channels;
using Tessyn.Web.Accounts;
using Tessyn.Web.Hosting;

namespace Tessyn.Web.Mail;

/// <summary>
/// Sends the mails one at a time in the background (FR.37.42), so that no request waits for, or learns anything from, the mail server.
/// A failed mail is tried again after the delays in <see cref="Constants.Mail.RetryDelays"/> and then dropped. Mails still waiting when the server
/// stops are lost; only the administrator's notice is made again at the next start.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class MailQueue : BackgroundService
{
	private readonly Channel<QueuedMail> _channel = Channel.CreateBounded<QueuedMail>(Constants.Mail.QueueCapacity);
	private readonly IMailSender _sender;
	private readonly AccountStore _accounts;
	private readonly PublicSite _site;
	private readonly TimeProvider _time;
	private readonly ILogger<MailQueue> _logger;

	public MailQueue(IMailSender sender, AccountStore accounts, PublicSite site, TimeProvider time, ILogger<MailQueue> logger)
	{
		_sender = sender;
		_accounts = accounts;
		_site = site;
		_time = time;
		_logger = logger;
	}

	/// <summary>Takes the mail for sending; nothing happens when mail is not configured.</summary>
	public void Enqueue(OutgoingMail mail)
	{
		if (!_site.CanSendMail)
			return;

		Write(new QueuedMail(mail, 0));
	}

	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		if (!_site.CanSendMail)
			_logger.LogWarning(Constants.Mail.CannotSendWarning);

		try
		{
			await foreach (var queued in _channel.Reader.ReadAllAsync(stoppingToken))
				await SendAsync(queued, stoppingToken);
		}
		catch (OperationCanceledException)
		{
			// The server is stopping.
		}
	}

	private void Write(QueuedMail queued)
	{
		if (!_channel.Writer.TryWrite(queued))
			_logger.LogError("Too many mails are waiting; dropped a {Kind} mail for account {AccountId}", queued.Mail.Kind, queued.Mail.AccountId);
	}

	private async Task SendAsync(QueuedMail queued, CancellationToken stoppingToken)
	{
		var mail = queued.Mail;
		// A decision made meanwhile (or a deletion) leaves the administrator nothing to do.
		if (mail.Kind == MailKind.Admin && _accounts.Find(mail.AccountId) is not { Status: AccountStatus.PendingApproval, AdminNotifiedUtc: null })
			return;

		try
		{
			await _sender.SendAsync(mail, stoppingToken);
			if (mail.Kind == MailKind.Admin)
				_accounts.Update(mail.AccountId, account => account with { AdminNotifiedUtc = _time.GetUtcNow() });
		}
		catch (Exception ex)
		{
			// A send that was cut off by the server stopping is not a failure to report or repeat.
			if (stoppingToken.IsCancellationRequested)
				return;

			// Exception messages can quote the recipient, so only the kind of failure is logged.
			if (queued.FailedAttempts >= Constants.Mail.RetryDelays.Count)
			{
				_logger.LogError("Giving up on a {Kind} mail for account {AccountId}: {Error}", mail.Kind, mail.AccountId, ex.GetType().Name);
				return;
			}

			_logger.LogWarning("A {Kind} mail for account {AccountId} failed and will be tried again: {Error}", mail.Kind, mail.AccountId, ex.GetType().Name);
			_ = RetryLaterAsync(queued with { FailedAttempts = queued.FailedAttempts + 1 }, stoppingToken);
		}
	}

	/// <summary>Waits beside the queue, so that one unreachable mailbox does not hold up the others.</summary>
	private async Task RetryLaterAsync(QueuedMail queued, CancellationToken stoppingToken)
	{
		try
		{
			await Task.Delay(Constants.Mail.RetryDelays[queued.FailedAttempts - 1], _time, stoppingToken);
			Write(queued);
		}
		catch (OperationCanceledException)
		{
			// The server is stopping.
		}
	}
}
