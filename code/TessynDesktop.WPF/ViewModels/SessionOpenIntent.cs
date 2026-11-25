namespace TessynDesktop.WPF.ViewModels;

/// <summary>Who asked for a session to open in the Session view; decides the input focus and the switch to Focus on open (FR.6.20, FR.6.25.6).</summary>
/// <remarks>Created by Claude</remarks>
public enum SessionOpenIntent
{
	/// <summary>Not the user's doing (a jump, Back, a test, a background open): no input focus, no switch to Focus.</summary>
	Background,

	/// <summary>The restore of the last selected session at start-up: the input box takes the focus only when the main window is active; no switch to Focus.</summary>
	Restore,

	/// <summary>The user opened a different session (tree, Recent, Tags, the Recent drop-down, a session just created).</summary>
	User,
}
