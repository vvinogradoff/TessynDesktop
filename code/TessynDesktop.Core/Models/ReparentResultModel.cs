namespace TessynDesktop.Models;

/// <summary>The result of a re-parent: the outcome, and the facts a refusal text needs, read under the registry lock.</summary>
/// <param name="Outcome">How it ended.</param>
/// <param name="WorkerCount">The workers the session had when it was refused with <see cref="ReparentOutcome.HasWorkers"/>; else 0.</param>
/// <param name="SupervisorDepth">The new supervisor's depth when it was refused with <see cref="ReparentOutcome.DepthLimit"/>; else 0.</param>
/// <remarks>Created by Claude</remarks>
public sealed record ReparentResultModel(ReparentOutcome Outcome, int WorkerCount = 0, int SupervisorDepth = 0);
