namespace TessynDesktop.Services;

/// <summary>
/// Whether the user is away from the desktop, as reported by the desktop clients (the WPF client reports its screensaver). The user is present while at least one
/// connected client reported "present"; with every connected client away, or none connected at all, the user is away. A client that disconnects drops out.
/// </summary>
/// <remarks>Created by Claude</remarks>
public interface IDesktopPresence
{
	/// <summary>True when no connected desktop client reported "present" (including when no desktop client is connected).</summary>
	bool IsDesktopAway { get; }

	/// <summary>Records the report of <paramref name="clientId"/>; it counts while a stream of that client is open and is forgotten when the last one closes.</summary>
	void SetDesktopAway(string clientId, bool away);
}
