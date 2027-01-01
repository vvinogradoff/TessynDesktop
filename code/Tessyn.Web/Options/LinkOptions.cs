namespace Tessyn.Web.Options;

/// <remarks>Created by Claude</remarks>
public sealed class LinkOptions
{
	/// <summary>Link token (hash) of the administrator's account; optional, a token can also be made on the site. Read only on the very first start, before there is an accounts file.</summary>
	public string TokenSha256 { get; set; } = string.Empty;

	public double RequestTimeoutSeconds { get; set; } = Constants.Defaults.RequestTimeoutSeconds;
	public double LongRequestTimeoutSeconds { get; set; } = Constants.Defaults.LongRequestTimeoutSeconds;
	public double PingSeconds { get; set; } = Constants.Defaults.PingSeconds;
	public int RingBufferEvents { get; set; } = Constants.Defaults.RingBufferEvents;
	public double RingBufferMinutes { get; set; } = Constants.Defaults.RingBufferMinutes;
}
