using System.Collections.Generic;
using TessynDesktop.Models;

namespace TessynDesktop.Services;

/// <summary>
/// The daemon's record of its running and queued turns (FR.36.1): one file per turn, and the in-memory index that also answers FR.16.10's question,
/// "the model of the caller's running turn" (so it replaces the in-memory turn-model registry; <see cref="ITurnModelRegistry"/> keeps working on top of it).
/// </summary>
/// <remarks>A Singleton: one journal owns the folder, the lock and the index for the whole daemon. Created by Claude.</remarks>
public interface ITurnJournal
{
	/// <summary>Writes <paramref name="record"/> and returns its handle. The record's <see cref="TurnJournalRecordModel.DaemonRunId"/> is the current run.</summary>
	ITurnJournalEntry Begin(TurnJournalRecordModel record);

	/// <summary>True when a turn is running on the node; <paramref name="modelId"/> is its model (null for <c>default</c>). Queued records do not count.</summary>
	bool TryGetRunning(string nodeId, out string? modelId);

	/// <summary>
	/// The Windows session is ending (WM_QUERYENDSESSION): like <see cref="MarkAllStoppedByRestart"/>, but the freeze can be lifted again by
	/// <see cref="UnfreezeAfterCancelledSessionEnd"/> when the shutdown is cancelled.
	/// </summary>
	void FreezeForSessionEnd();

	/// <summary>
	/// The shutdown was cancelled (WM_ENDSESSION, wParam FALSE): lifts the session-end freeze, clears the mark on the records of turns still running and deletes
	/// the records of turns that ended during it. Does nothing after the permanent freeze of the orderly stop.
	/// </summary>
	void UnfreezeAfterCancelledSessionEnd();

	/// <summary>Records <paramref name="conversationId"/> on the running turn of the node, if any (a persistent process reports its <c>init</c> id here, FR.36.6).</summary>
	void SetConversationIdOfRunningTurn(string nodeId, string conversationId);

	/// <summary>An orderly stop: marks every record <c>stoppedBy: "restart"</c> before the processes are stopped (FR.36.1).</summary>
	void MarkAllStoppedByRestart();

	/// <summary>The records whose daemon run id is not <paramref name="currentRunId"/>: the interrupted turns of earlier runs.</summary>
	IReadOnlyList<TurnJournalRecordModel> LoadInterrupted(string currentRunId);

	/// <summary>True while a stop of the daemon or of the Windows session protects the records (FR.36.1): a turn that fails now belongs to the recovery.</summary>
	bool IsFrozen => false;

	/// <summary>Deletes a record; the recovery service calls it when it has dealt with an interrupted turn.</summary>
	void Remove(string turnId);
}
