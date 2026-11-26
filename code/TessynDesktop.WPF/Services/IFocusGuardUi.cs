namespace TessynDesktop.WPF.Services;

/// <summary>The UI side the Focus guard needs after a take-back (FR.6.26.4, FR.6.26.6); implemented over the WPF dispatcher and keyboard focus.</summary>
/// <remarks>Created by Claude</remarks>
public interface IFocusGuardUi
{
	/// <summary>Queues <paramref name="action"/> on the UI thread (never inline).</summary>
	void Post(Action action);

	/// <summary>Queues <paramref name="action"/> on the UI thread after the pending input and focus work (activation, focus restore).</summary>
	void Defer(Action action);

	/// <summary>Gives the keyboard focus back to the guarded input that had it; its caret and selection are its own and stay as they were.</summary>
	void RestoreFocus();
}
