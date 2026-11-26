namespace TessynDesktop.WPF.Services;

/// <summary>
/// Tells the Focus guard that Tessyn itself is about to put something else in front: a link opened in the browser, a file opened in its app, Explorer, an editor
/// (FR.6.26.5). The next foreground change then counts as the user's and is not taken back.
/// </summary>
/// <remarks>Created by Claude</remarks>
public interface IFocusGuardIntent
{
	void NoteOwnSwitch();
}
