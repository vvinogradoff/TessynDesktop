namespace Tessyn.Web.Options;

/// <summary>Limits for people (FR.38.12).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class ThrottleOptions
{
	public int PerIpFailures { get; set; } = Constants.Defaults.PerIpFailures;
	public double PerIpWindowMinutes { get; set; } = Constants.Defaults.PerIpWindowMinutes;

	/// <summary>Failures of one IP per day, so that one computer cannot keep an address at its limit all day. A browser its owner has used before is exempt.</summary>
	public int PerIpFailuresPerDay { get; set; } = Constants.Defaults.PerIpFailuresPerDay;
	public int AddressFailures { get; set; } = Constants.Defaults.AddressFailures;
	public double AddressWindowMinutes { get; set; } = Constants.Defaults.AddressWindowMinutes;
	public int GlobalFailures { get; set; } = Constants.Defaults.GlobalFailures;
	public double GlobalWindowMinutes { get; set; } = Constants.Defaults.GlobalWindowMinutes;

	/// <summary>Registrations and password requests of one IP, counted together.</summary>
	public int MailRequestsPerIp { get; set; } = Constants.Defaults.MailRequestsPerIp;
	public double MailRequestWindowMinutes { get; set; } = Constants.Defaults.MailRequestWindowMinutes;

	/// <summary>The same per day, so that one computer cannot use up the mails the site sends per day.</summary>
	public int MailRequestsPerIpPerDay { get; set; } = Constants.Defaults.MailRequestsPerIpPerDay;
	public int SetPasswordPerIp { get; set; } = Constants.Defaults.SetPasswordPerIp;
	public double SetPasswordWindowMinutes { get; set; } = Constants.Defaults.SetPasswordWindowMinutes;

	/// <summary>Password hashing is deliberately slow, so only this many run at once.</summary>
	public int ConcurrentPasswordChecks { get; set; } = Constants.Defaults.ConcurrentPasswordChecks;
	public double PasswordCheckWaitSeconds { get; set; } = Constants.Defaults.PasswordCheckWaitSeconds;
}
