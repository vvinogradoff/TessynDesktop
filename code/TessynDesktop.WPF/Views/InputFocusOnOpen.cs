using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TessynDesktop.WPF.Views;

/// <summary>
/// Gives the input box the focus after the user opened a session (FR.6.20). An active window gets the keyboard focus. A window that is not active (a <c>--test-window</c> instance, which must
/// never take the OS foreground, or the app while another one is in front) gets the LOGICAL focus: WPF restores keyboard focus to the focus scope's focused element when the window is
/// activated, as after an alt-tab, so the input box has it from then on.
/// </summary>
/// <remarks>Created by Claude</remarks>
public static class InputFocusOnOpen
{
	public const string Taken = "taken";
	public const string Logical = "logical, window inactive";

	/// <summary>Moves the focus to <paramref name="box"/>; returns <see cref="Taken"/>, <see cref="Logical"/> or "refused: ..." with the facts that explain it.</summary>
	public static string Apply(TextBox box, Window? window)
	{
		if (window is { IsActive: true })
		{
			DockingFocusGuard.NoteDeliberateFocus();   // the user opened this session: the docking focus guard must let the move through
			if (box.Focus() || ReferenceEquals(FocusManager.GetFocusedElement(FocusManager.GetFocusScope(box)), box))
				return Taken;
		}
		else
		{
			SetLogical(box, window);
			if (ReferenceEquals(FocusManager.GetFocusedElement(FocusManager.GetFocusScope(box)), box))
				return Logical;
		}

		return $"refused: enabled={box.IsEnabled} visible={box.IsVisible} focusable={box.Focusable} windowActive={window?.IsActive} focused={Keyboard.FocusedElement?.GetType().Name}";
	}

	private static void SetLogical(TextBox box, Window? window)
	{
		var scope = FocusManager.GetFocusScope(box);
		FocusManager.SetFocusedElement(scope, box);
		if (window != null && !ReferenceEquals(scope, window))
			FocusManager.SetFocusedElement(window, box);   // the window's own scope is what activation restores
	}
}
