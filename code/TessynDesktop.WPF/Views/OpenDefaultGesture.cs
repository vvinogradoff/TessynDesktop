using System.Windows.Input;

namespace TessynDesktop.WPF.Views;

/// <summary>
/// The open-in-the-OS-default-app gesture of the Focus panel (FR.26.10): Ctrl+Shift+left-click with no Alt, the same gesture as on a transcript path.
/// (Ctrl+click alone stays the preview; Ctrl+click on a url reference is the system browser, FR.26.9.)
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class OpenDefaultGesture
{
	/// <summary>True when <paramref name="modifiers"/> are exactly Ctrl and Shift.</summary>
	public bool Matches(ModifierKeys modifiers) => (modifiers & ModifierKeys.Control) != 0 && (modifiers & ModifierKeys.Shift) != 0 && (modifiers & ModifierKeys.Alt) == 0;

	/// <summary>Runs <paramref name="command"/> when the gesture matches and the command can run; true when it did (the press is then taken).</summary>
	public bool TryRun(ICommand command, ModifierKeys modifiers)
	{
		if (!Matches(modifiers) || !command.CanExecute(null))
			return false;

		command.Execute(null);
		return true;
	}
}
