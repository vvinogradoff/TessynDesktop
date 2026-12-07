namespace Tessyn.Web.Models;

/// <summary>Params of the daemon notification <c>attention.posted</c> (no body, no paths).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class AttentionPostedParams
{
	public string? NodeId { get; set; }
	public string? SessionName { get; set; }
	public string? ItemId { get; set; }
	public int Number { get; set; }
	public string? Kind { get; set; }
	public string? Title { get; set; }

	/// <summary>True when the desktop showed its screensaver (or no desktop was connected) when the item was posted; null from an older daemon, which pushes as before.</summary>
	public bool? DesktopAway { get; set; }
}
