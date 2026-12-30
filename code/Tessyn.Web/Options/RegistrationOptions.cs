namespace Tessyn.Web.Options;

/// <summary>Who may register and where the site is reached (FR.37). Nothing is needed while registration is closed.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class RegistrationOptions
{
	public bool Enabled { get; set; }

	/// <summary>The address links in mails start with. Never taken from a request, so a forged Host header cannot redirect a link.</summary>
	public string PublicBaseUrl { get; set; } = string.Empty;

	/// <summary>Where the notice about a new registration goes.</summary>
	public string AdminEmail { get; set; } = string.Empty;

	/// <summary>Shown on the site and in the last line of the mails to people; optional.</summary>
	public string ContactEmail { get; set; } = string.Empty;

	/// <summary>Who runs the site, for the privacy and terms pages; optional.</summary>
	public string OperatorName { get; set; } = string.Empty;

	/// <summary>Mails one address can be sent per day, so the server cannot be used to flood a mailbox.</summary>
	public int MailsPerAddressPerDay { get; set; } = Constants.Defaults.MailsPerAddressPerDay;

	public int RegistrationMailsPerDay { get; set; } = Constants.Defaults.RegistrationMailsPerDay;

	/// <summary>Password mails to approved accounts per day. The accounts that are not approved share a second budget of the same size.</summary>
	public int ResetMailsPerDay { get; set; } = Constants.Defaults.ResetMailsPerDay;

	/// <summary>Accounts that may wait for their confirmation at the same time.</summary>
	public int MaxUnconfirmedAccounts { get; set; } = Constants.Defaults.MaxUnconfirmedAccounts;
}
