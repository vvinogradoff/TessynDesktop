namespace TessynDesktop.WPF.Switch;

/// <summary>Where a staged release is in its install (FR.35).</summary>
/// <remarks>Created by Claude</remarks>
public enum PendingReleaseState
{
	/// <summary>Verified and unpacked; waiting for "Restart now" or the close of the client.</summary>
	Staged,

	/// <summary>The copy script was started; its result is read at the next start.</summary>
	Installing,

	/// <summary>The client is updated, but the host folder was not (the host ran, its files were locked): the next host start refreshes it from the staging folder.</summary>
	HostPending,
}
