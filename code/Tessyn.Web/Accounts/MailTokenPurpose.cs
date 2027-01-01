namespace Tessyn.Web.Accounts;

/// <summary>What the one-time link in a mail is for. Both lead to the page where a password is chosen.</summary>
/// <remarks>Created by Claude</remarks>
public enum MailTokenPurpose
{
	ConfirmEmail,
	ResetPassword,
}
