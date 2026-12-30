namespace Tessyn.Web.Options;

/// <summary>Outgoing mail (FR.37.42). STARTTLS only: the client of the framework does not speak implicit TLS.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class SmtpOptions
{
	public string Host { get; set; } = string.Empty;
	public int Port { get; set; } = Constants.Mail.DefaultPort;
	public string User { get; set; } = string.Empty;
	public string Password { get; set; } = string.Empty;
	public string From { get; set; } = string.Empty;
	public string FromName { get; set; } = Constants.Mail.DefaultFromName;
	public bool EnableSsl { get; set; } = true;

	/// <summary>When set, mails are written there as .eml files instead of being sent (tests, development).</summary>
	public string PickupDirectory { get; set; } = string.Empty;
}
