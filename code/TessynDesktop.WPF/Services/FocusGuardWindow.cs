namespace TessynDesktop.WPF.Services;

/// <summary>What the Focus guard knows about a window that became the foreground window (FR.6.26.4, FR.6.26.7).</summary>
/// <param name="Handle">The top-level window; zero when no window is in front (secure desktop, lock screen).</param>
/// <param name="IsOwn">A window of Tessyn's process, of the daemon host or of a process Tessyn started.</param>
/// <param name="IsElevated">The window's process runs elevated while Tessyn does not (or could not be inspected): it cannot be taken back from.</param>
/// <param name="ProcessName">The process name without extension, for the log.</param>
/// <param name="Title">The window title, for the log.</param>
/// <remarks>Created by Claude</remarks>
public sealed record FocusGuardWindow(IntPtr Handle, bool IsOwn, bool IsElevated, string ProcessName, string Title)
{
	/// <summary>No window in front.</summary>
	public static FocusGuardWindow None { get; } = new(IntPtr.Zero, false, false, string.Empty, string.Empty);
}
