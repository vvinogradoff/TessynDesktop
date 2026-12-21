namespace TessynDesktop.Models;

/// <summary>What one Stop did (FR.12.38). The counts cover the session and its stopped workers.</summary>
/// <param name="TurnCancelled">The session's own running turn was cancelled.</param>
/// <param name="ProcessKilled">A live persistent process was killed.</param>
/// <remarks>Created by Claude</remarks>
public sealed record SessionStopOutcome(bool Stopped, int NotSent, int Held, int WorkersStopped, bool TurnCancelled = false, bool ProcessKilled = false);

/// <summary>Who stops (FR.15.25): a person (WPF, web) or a supervisor's <c>stop_session</c>, whose workers send it no delivery about it.</summary>
/// <remarks>Created by Claude</remarks>
public sealed record StopOrigin(string? SupervisorNodeId = null)
{
	public static StopOrigin User { get; } = new();
}
