using System;
using System.Collections.Generic;
using TessynDesktop.Models;

namespace TessynDesktop.Services;

/// <summary>
/// The handle of one journaled turn (FR.36.1). <see cref="Complete"/> is a normal end and deletes the record; disposing without it is an abnormal end
/// and keeps the record, so the next daemon run finds an interrupted turn.
/// </summary>
/// <remarks>Created by Claude</remarks>
public interface ITurnJournalEntry : IDisposable
{
	/// <summary>The turn's id.</summary>
	string TurnId { get; }

	/// <summary>Records the Claude session id from the <c>init</c> event, or the Codex thread id.</summary>
	void SetConversationId(string conversationId);

	/// <summary>Records a process of the turn: the pid and the start time that identify it.</summary>
	void AddProcess(int pid, DateTime startTimeUtc, ProcessKind kind);

	/// <summary>Replaces the background-task list of a streaming session (FR.36.6).</summary>
	void SetBackgroundTasks(IReadOnlyList<TurnJournalBackgroundTaskModel> tasks);

	/// <summary>Records the profile the turn runs on (<c>"default"</c> or a stored profile's id), known once the turn's profile is resolved.</summary>
	void SetProfileId(string? profileId);

	/// <summary>
	/// A headless turn redirected into a live streaming process (FR.19.13): the record stays one record, its model becomes the session's resolved
	/// model (the live process ignores the per-turn pick) and its path <paramref name="path"/> (<see cref="TurnJournalPath.StreamingRedirect"/>).
	/// </summary>
	void Redirect(string? modelId, TurnJournalPath path);

	/// <summary>Moves a queued record to <see cref="TurnJournalState.Running"/> when its turn starts.</summary>
	void MarkRunning();

	/// <summary>
	/// A normal end (success, error, refusal, or a Stop): deletes the record, so the turn is never resumed. While the journal is frozen (an orderly stop or the
	/// end of the Windows session) only a clean end deletes it: <paramref name="endedCleanly"/> is true for a successful result. An error or a cancel there is
	/// probably the daemon's own children being killed, so the record is kept.
	/// </summary>
	void Complete(bool endedCleanly = false);
}
