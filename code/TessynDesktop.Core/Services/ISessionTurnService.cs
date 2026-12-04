using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Models;

namespace TessynDesktop.Services;

/// <summary>
/// Runs headless claude turns against a session node from outside the UI
/// (scheduler, orchestration). Also owns the per-node turn lock used by
/// <c>SessionViewModel.SendAsync</c> to prevent concurrent --resume conflicts.
/// </summary>
/// <remarks>Created by Claude</remarks>
public interface ISessionTurnService
{
	/// <summary>
	/// Acquires (or creates) the exclusive per-node turn lock.
	/// Both <c>SessionViewModel.SendAsync</c> and <c>RunTurnAsync</c> acquire this
	/// lock to ensure at most one turn runs concurrently per NodeId.
	/// </summary>
	SemaphoreSlim GetTurnLock(string nodeId);

	/// <summary>
	/// Runs a single turn against <paramref name="node"/>: writes the prompt to the session
	/// file, spawns claude, streams events back to the file, and captures the new ClaudeSessionId.
	/// Acquires the per-node turn lock before spawning.
	/// </summary>
	Task<TurnResultModel> RunTurnAsync(
		SessionNodeModel node,
		string prompt,
		TurnSource source,
		CancellationToken cancellationToken = default);

	/// <summary>
	/// Same as <see cref="RunTurnAsync(SessionNodeModel, string, TurnSource, CancellationToken)"/> with per-turn
	/// <paramref name="options"/> (model, effort, profile) that override the session's resolution for this turn only.
	/// A null <paramref name="options"/> behaves exactly like the overload above.
	/// <paramref name="origin"/> (FR.36.2) tells the turn journal what the turn is and where its result goes, so it can be resumed and routed after a
	/// restart; null means a plain User turn. It changes nothing about how the turn runs.
	/// </summary>
	Task<TurnResultModel> RunTurnAsync(
		SessionNodeModel node,
		string prompt,
		TurnSource source,
		TurnOptionsModel? options,
		CancellationToken cancellationToken = default,
		TurnOriginModel? origin = null);

	/// <summary>
	/// Cancels any running turn for the given node by cancelling its CancellationTokenSource.
	/// Returns true if a running turn was found and cancelled.
	/// </summary>
	bool CancelTurn(string nodeId);

	/// <summary>
	/// Resolves the profile display name for a session: the pinned/inherited
	/// <see cref="SessionNodeModel.ProfileName"/> if set, otherwise the last profile recorded in
	/// the session's own file history. Returns null when nothing is recorded (→ Default profile).
	/// Used at spawn time so orchestrated children can inherit their supervisor's profile
	/// (see docs/issues/ISSUE-002-orchestrated-child-profile-inheritance.md).
	/// </summary>
	string? ResolveProfileName(SessionNodeModel node);
}
