using Microsoft.Extensions.Logging;

namespace TessynDesktop.WPF.ViewModels;

/// <summary>
/// What happens right after the user opens a session (Architect, 2026-11-25): the input box takes the keyboard focus (FR.6.20), or, when Focus is tabbed with the Session view and the
/// session has open Focus items once they loaded, Focus comes forward (FR.6.25.6). One decision per open, taken once both the session page is shown and (when the switch applies)
/// the Focus items loaded.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed partial class SessionPaneViewModel
{
	private OpenDecision? _openDecision;

	/// <summary>
	/// Raised when the input box should take the keyboard focus for a session the user opened. The argument is true when the view may do it only while the main window is active
	/// (the restore at start-up). The view defers it while a dialog or the Recent popup is open.
	/// </summary>
	public event EventHandler<bool>? InputFocusRequested;

	private void BeginOpenDecision(string nodeId, SessionOpenIntent intent) =>
		_openDecision = intent == SessionOpenIntent.Background ? null : new OpenDecision(nodeId, intent);

	/// <summary>The page of the opened session was shown.</summary>
	private void OnOpenShown(string nodeId)
	{
		if (_openDecision is not { } decision || decision.NodeId != nodeId)
			return;

		decision.Shown = true;
		Decide(decision);
	}

	/// <summary>The Focus items of the session loaded (called after the FR.6.25 reverse switch has had its turn).</summary>
	private void OnOpenFocusLoaded(string nodeId)
	{
		if (_openDecision is not { } decision || decision.NodeId != nodeId)
			return;

		decision.FocusLoaded = true;
		Decide(decision);
	}

	private void Decide(OpenDecision decision)
	{
		var layout = _shellLayout;
		if (decision.Intent == SessionOpenIntent.User && layout?.IsTabbedWithSessionView(Constants.DockedShell.FocusPanelId) == true)
		{
			if (!decision.FocusLoaded)
				return;   // the switch rule needs the items; a failed load never decides

			if (FocusBadge > 0)
			{
				_openDecision = null;
				_logger.LogInformation(Constants.DockedShell.FocusOpenSwitchLog, decision.NodeId);
				layout.BringForward(Constants.DockedShell.FocusPanelId);   // the keyboard focus does not move (FR.6.20)
				return;
			}
		}

		if (!decision.Shown)
			return;

		_openDecision = null;
		if (!HasSession || !ShowInputBox)
			return;

		InputFocusRequested?.Invoke(this, decision.Intent == SessionOpenIntent.Restore);
	}

	private sealed class OpenDecision(string nodeId, SessionOpenIntent intent)
	{
		public string NodeId { get; } = nodeId;

		public SessionOpenIntent Intent { get; } = intent;

		public bool Shown { get; set; }

		public bool FocusLoaded { get; set; }
	}
}
