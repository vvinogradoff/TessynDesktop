using System;

namespace TessynDesktop.Services;

/// <summary>
/// The end of the Windows session, as a hidden top-level window sees it. The host wires it to <see cref="SessionEndWindow"/>; tests raise it by hand.
/// The order is: <see cref="QueryEndSession"/>, then either <see cref="EndSessionCancelled"/> or <see cref="SessionEnded"/>.
/// </summary>
/// <remarks>Created by Claude</remarks>
public interface ISessionEndSignal
{
	/// <summary>WM_QUERYENDSESSION: the session is about to end (it can still be cancelled by any application).</summary>
	event Action? QueryEndSession;

	/// <summary>WM_ENDSESSION with wParam FALSE: the shutdown was cancelled.</summary>
	event Action? EndSessionCancelled;

	/// <summary>WM_ENDSESSION with wParam TRUE: the session ended; the daemon is about to be ended too.</summary>
	event Action? SessionEnded;
}
