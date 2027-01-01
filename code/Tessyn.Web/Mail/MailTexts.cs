using System.Globalization;
using Microsoft.Extensions.Options;
using Tessyn.Web.Accounts;
using Tessyn.Web.Hosting;
using Tessyn.Web.Options;

namespace Tessyn.Web.Mail;

/// <summary>The server's mails. Links start with the configured address, never with anything from a request.</summary>
/// <remarks>Only the administrator's mail carries the person's name: it is a stranger's free text. Created by Claude</remarks>
public sealed class MailTexts
{
	private readonly PublicSite _site;
	private readonly RegistrationOptions _options;

	public MailTexts(PublicSite site, IOptions<TessynWebOptions> options)
	{
		_site = site;
		_options = options.Value.Registration;
	}

	public OutgoingMail Confirm(Account account, string token)
	{
		return ToPerson(MailKind.Confirm, account, Constants.Mail.ConfirmSubject, string.Format(Constants.Mail.ConfirmBodyFormat, _site.BaseUrl, token));
	}

	public OutgoingMail Waiting(Account account)
	{
		return ToPerson(MailKind.Waiting, account, Constants.Mail.WaitingSubject, Constants.Mail.WaitingBody);
	}

	public OutgoingMail AlreadyRegistered(Account account)
	{
		return ToPerson(MailKind.AlreadyRegistered, account, Constants.Mail.AlreadyRegisteredSubject, string.Format(Constants.Mail.AlreadyRegisteredBodyFormat, _site.BaseUrl));
	}

	public OutgoingMail Reset(Account account, string token)
	{
		return ToPerson(MailKind.Reset, account, Constants.Mail.ResetSubject, string.Format(Constants.Mail.ResetBodyFormat, _site.BaseUrl, token));
	}

	public OutgoingMail PasswordChanged(Account account)
	{
		return ToPerson(MailKind.PasswordChanged, account, Constants.Mail.PasswordChangedSubject, string.Format(Constants.Mail.PasswordChangedBodyFormat, _site.BaseUrl));
	}

	public OutgoingMail Approved(Account account)
	{
		return ToPerson(MailKind.Approved, account, Constants.Mail.ApprovedSubject, string.Format(Constants.Mail.ApprovedBodyFormat, _site.BaseUrl));
	}

	/// <summary>Null when no administrator address is configured.</summary>
	public OutgoingMail? Admin(Account account)
	{
		if (EmailAddress.TryParse(_options.AdminEmail) is not { } to)
			return null;

		var registered = account.CreatedUtc.UtcDateTime.ToString(Constants.Mail.AdminDateFormat, CultureInfo.InvariantCulture);
		var body = string.Format(Constants.Mail.AdminBodyFormat, account.Name, account.Email, registered, _site.BaseUrl);
		return new OutgoingMail(MailKind.Admin, account.Id, to.Value, string.Format(Constants.Mail.AdminSubjectFormat, account.Email), body.ReplaceLineEndings("\r\n"));
	}

	private OutgoingMail ToPerson(MailKind kind, Account account, string subject, string body)
	{
		if (EmailAddress.TryParse(_options.ContactEmail) is { } contact)
			body += string.Format(Constants.Mail.QuestionsFormat, contact.Value);

		return new OutgoingMail(kind, account.Id, account.Email, subject, body.ReplaceLineEndings("\r\n"));
	}
}
