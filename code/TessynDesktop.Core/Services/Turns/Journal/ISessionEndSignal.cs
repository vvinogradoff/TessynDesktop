using System;

namespace TessynDesktop.Services;

/// <summary>
/// Raised when the Windows session has really ended (a logoff or shutdown that was not cancelled: WM_ENDSESSION with the session ending). The host wires it
/// to <c>SystemEvents.SessionEnded</c>; tests raise it by hand.
/// </summary>
/// <remarks>Created by Claude</remarks>
public interface ISessionEndSignal
{
	/// <summary>The session ended; the daemon is about to be ended too.</summary>
	event Action? SessionEnded;
}
