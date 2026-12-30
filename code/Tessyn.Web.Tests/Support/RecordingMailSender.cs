using System.Collections.Concurrent;
using Tessyn.Web.Mail;

namespace Tessyn.Web.Tests.Support;

/// <summary>A mail server that can be told to refuse.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class RecordingMailSender : IMailSender
{
	private readonly ConcurrentQueue<OutgoingMail> _attempts = new();
	private readonly ConcurrentQueue<OutgoingMail> _sent = new();

	/// <summary>How many of the next sends fail.</summary>
	public int Failures;

	public IReadOnlyList<OutgoingMail> Attempts => [.. _attempts];
	public IReadOnlyList<OutgoingMail> Sent => [.. _sent];

	public Task SendAsync(OutgoingMail mail, CancellationToken cancellation)
	{
		_attempts.Enqueue(mail);
		if (Interlocked.Decrement(ref Failures) >= 0)
			throw new InvalidOperationException($"mailbox {mail.To} unavailable: {mail.Body}");

		_sent.Enqueue(mail);
		return Task.CompletedTask;
	}
}
