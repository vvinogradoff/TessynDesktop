namespace Tessyn.Web.Mail;

/// <summary>Which of the server's mails this is; the only thing besides the account id that a log names.</summary>
/// <remarks>Created by Claude</remarks>
public enum MailKind
{
	Confirm,
	Waiting,
	AlreadyRegistered,
	Reset,
	PasswordChanged,
	Approved,
	Admin,
}
