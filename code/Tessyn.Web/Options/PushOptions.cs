namespace Tessyn.Web.Options;

/// <summary>Web Push settings. Every value has a working default; nothing needs to be configured.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class PushOptions
{
	/// <summary>The VAPID subject (RFC 8292): a mailto: or https: URL that identifies the sender to the push service.</summary>
	public string Subject { get; set; } = "https://tessyn.pro";

	/// <summary>The window in which more than <see cref="BurstMaxIndividual"/> new items are merged into one notification.</summary>
	public double BurstWindowSeconds { get; set; } = 10;

	public int BurstMaxIndividual { get; set; } = 5;

	/// <summary>
	/// Hosts a notification address may point to, exact or <c>*.domain</c>. Set, it replaces <see cref="Constants.Push.AllowedHosts"/>;
	/// it is empty rather than pre-filled because the configuration binder appends to an existing array.
	/// </summary>
	public string[] AllowedHosts { get; set; } = [];
}
