using System.Net;
using System.Net.Mail;
using System.Text;
using Microsoft.Extensions.Options;
using Tessyn.Web.Options;

namespace Tessyn.Web.Mail;

/// <summary>Sends over SMTP with STARTTLS, or writes .eml files into the pickup folder.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class SmtpMailSender : IMailSender
{
	private readonly SmtpOptions _options;

	public SmtpMailSender(IOptions<TessynWebOptions> options)
	{
		_options = options.Value.Smtp;
	}

	public async Task SendAsync(OutgoingMail mail, CancellationToken cancellation)
	{
		var from = string.IsNullOrWhiteSpace(_options.From) ? Constants.Mail.PickupFrom : _options.From;
		using var message = new MailMessage
		{
			From = new MailAddress(from, _options.FromName),
			Subject = mail.Subject,
			Body = mail.Body,
			SubjectEncoding = Encoding.UTF8,
			BodyEncoding = Encoding.UTF8,
		};
		message.To.Add(new MailAddress(mail.To));
		// The client makes none, and a mail without one looks like spam.
		message.Headers.Add(Constants.Mail.MessageIdHeader, $"<{Guid.NewGuid():N}@{message.From.Host}>");
		// Keeps out-of-office replies and other robots from answering.
		message.Headers.Add(Constants.Mail.AutoSubmittedHeader, Constants.Mail.AutoSubmittedValue);
		message.Headers.Add(Constants.Mail.SuppressHeader, Constants.Mail.SuppressValue);

		using var client = new SmtpClient();
		if (!string.IsNullOrWhiteSpace(_options.PickupDirectory))
		{
			var directory = Path.GetFullPath(_options.PickupDirectory);
			Directory.CreateDirectory(directory);
			client.DeliveryMethod = SmtpDeliveryMethod.SpecifiedPickupDirectory;
			client.PickupDirectoryLocation = directory;
		}
		else
		{
			client.Host = _options.Host;
			client.Port = _options.Port;
			client.EnableSsl = _options.EnableSsl;
			if (!string.IsNullOrEmpty(_options.User))
				client.Credentials = new NetworkCredential(_options.User, _options.Password);
		}

		using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
		timeout.CancelAfter(Constants.Mail.SendTimeout);
		await client.SendMailAsync(message, timeout.Token);
	}
}
