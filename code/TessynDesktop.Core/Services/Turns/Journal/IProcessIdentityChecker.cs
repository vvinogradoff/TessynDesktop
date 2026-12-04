using System;

namespace TessynDesktop.Services;

/// <summary>Finds and stops a process by pid <b>and</b> start time, so a reused pid is never taken for the journaled process (FR.36.3 step 2). Injectable for tests.</summary>
/// <remarks>Created by Claude</remarks>
public interface IProcessIdentityChecker
{
	/// <summary>True when a process with this pid is running and started at <paramref name="startTimeUtc"/>.</summary>
	bool IsAlive(int pid, DateTime startTimeUtc);

	/// <summary>Stops the process and its children, but only when <see cref="IsAlive"/> would be true. Returns true when the process is gone afterwards.</summary>
	bool TryKillTree(int pid, DateTime startTimeUtc);
}
