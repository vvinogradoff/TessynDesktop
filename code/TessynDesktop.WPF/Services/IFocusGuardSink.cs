namespace TessynDesktop.WPF.Services;

/// <summary>Receives what the Focus guard's hooks see. Called on the hook thread: every method must return within microseconds (no I/O, no logging, FR.6.26.10).</summary>
/// <remarks>Created by Claude</remarks>
public interface IFocusGuardSink
{
	/// <summary>The foreground window changed.</summary>
	void OnForegroundChanged(FocusGuardWindow window);

	/// <summary>A mouse button, pen or touch press; <paramref name="insideOwnWindow"/> when it hit one of Tessyn's windows.</summary>
	void OnMouseDown(bool insideOwnWindow, bool injected);

	/// <summary>A key event; true holds it back (it is not delivered). <paramref name="foreground"/> carries the handle and <see cref="FocusGuardWindow.IsOwn"/> only.</summary>
	bool OnKey(FocusGuardKey key, FocusGuardWindow foreground);
}
