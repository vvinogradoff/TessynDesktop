namespace Tessyn.Web.Options;

/// <summary>Web Push settings. Every value has a working default; nothing needs to be configured.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class PushOptions
{
	/// <summary>The VAPID subject (RFC 8292): a mailto: or https: URL that identifies the sender to the push service.</summary>
	public string Subject { get; set; } = "https://tessyn.vvinogradoff.com";

	/// <summary>Directory of the VAPID keys and the subscriptions file; empty = the parent of <see cref="TessynWebOptions.DataProtectionKeysPath"/>, and none of it persists when that is empty too.</summary>
	public string StatePath { get; set; } = string.Empty;

	/// <summary>The window in which more than <see cref="BurstMaxIndividual"/> new items are merged into one notification.</summary>
	public double BurstWindowSeconds { get; set; } = 10;

	public int BurstMaxIndividual { get; set; } = 5;
}
