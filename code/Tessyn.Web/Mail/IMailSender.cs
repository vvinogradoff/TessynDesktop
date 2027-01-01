namespace Tessyn.Web.Mail;

/// <summary>Hands one mail to the mail server; throws when it did not take it.</summary>
/// <remarks>Created by Claude</remarks>
public interface IMailSender
{
	Task SendAsync(OutgoingMail mail, CancellationToken cancellation);
}
