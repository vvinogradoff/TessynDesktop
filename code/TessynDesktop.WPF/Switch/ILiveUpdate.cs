namespace TessynDesktop.WPF.Switch;

/// <summary>
/// The running client's update source (FR.32.3 or FR.35; exactly one is registered): it checks while the client runs, drives the update notice, and installs on exit.
/// <see cref="LiveUpdateService"/> follows the source tree, <see cref="ReleaseUpdateService"/> follows GitHub releases.
/// </summary>
/// <remarks>Created by Claude</remarks>
public interface ILiveUpdate : IDisposable
{
	/// <summary>Raised after every check, on the thread that ran it (FR.32.9: the stale-daemon banner is evaluated again then).</summary>
	event Action? Checked;

	/// <summary>Starts the periodic check on the thread pool.</summary>
	void Start();

	/// <summary>On exit: installs what is ready without starting anything; does nothing when a restart script is already pending.</summary>
	SelfUpdateOutcome OnExit();

	/// <summary>A restart script is already waiting for this process: the exit must not start a copy-only script beside it.</summary>
	void MarkRestarting();
}
