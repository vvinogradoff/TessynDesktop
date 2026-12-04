using System.Threading;
using System.Threading.Tasks;

namespace TessynDesktop.Services;

/// <summary>The recovery pass (FR.36.3): resumes, or reports, the turns an earlier run of the daemon left interrupted.</summary>
/// <remarks>Created by Claude</remarks>
public interface ITurnRecoveryService
{
	/// <summary>
	/// Runs the pass once, called from <c>DaemonHost</c> after the scheduler has started and the elevated-run reconcile has run. It waits
	/// <c>Constants.TurnRecovery.StartDelaySeconds</c>, then deals with every interrupted record. Completes when the resumed turns have ended.
	/// </summary>
	Task RunAsync(CancellationToken ct);
}
