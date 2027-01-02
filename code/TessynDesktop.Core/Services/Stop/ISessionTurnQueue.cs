using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Models;

namespace TessynDesktop.Services;

/// <summary>
/// What a caller puts into the queue. <paramref name="JoinsRunningTurn"/>: in Streaming Mode the message goes into the running turn by itself (FR.12.41).
/// <paramref name="TextIntoTurn"/>: what the process gets then, when it differs from <paramref name="Text"/>.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed record TurnQueueRequest(
	string NodeId,
	TurnQueueKind Kind,
	string Label,
	string Text,
	bool ReleasesHold = false,
	IReadOnlyList<QueuedFocusAnswer>? FocusAnswers = null,
	Action? OnStarted = null,
	Action<TurnStopReason>? OnCancelled = null,
	bool IsHeldDelivery = false,
	bool HasUserEntry = false,
	bool JoinsRunningTurn = false,
	string? TextIntoTurn = null);

/// <summary>
/// The one registry of the turns of a session that run or wait (ISSUE.018, FR.12.38, FR.12.40), fed by both turn paths. It is the Stop barrier:
/// a turn starts only through <see cref="AcquireAsync"/>, which refuses (atomically with the start) a turn a Stop has drained, and it decides the run order.
/// </summary>
/// <remarks>Created by Claude</remarks>
public interface ISessionTurnQueue
{
	/// <summary>Adds a turn at the end of the queue (or first with <paramref name="atFront"/>).</summary>
	TurnTicket Enqueue(TurnQueueRequest request, bool atFront = false);

	/// <summary>
	/// Waits until the ticket is first in the queue and holds <paramref name="turnLock"/>, then marks it running. Throws
	/// <see cref="OperationCanceledException"/> (without holding the lock) when the ticket was drained or <paramref name="cancellationToken"/> fired.
	/// </summary>
	Task AcquireAsync(TurnTicket ticket, SemaphoreSlim turnLock, CancellationToken cancellationToken);

	/// <summary>Marks a compaction of the session as running until the returned value is disposed: nothing is injected meanwhile (FR.12.40).</summary>
	IDisposable Compacting(string nodeId);

	/// <summary>True while a compaction of the session runs.</summary>
	bool IsCompacting(string nodeId);

	/// <summary>The ticket is done (ran, was cancelled, or was never used). Safe to call more than once.</summary>
	void Finish(TurnTicket ticket);

	/// <summary>Raises <see cref="HoldReleaseRequested"/> for a releasing turn that ran and was not stopped (FR.12.39). Call before the turn lock is released.</summary>
	void CompleteTurn(TurnTicket ticket);

	/// <summary>The turns that wait, in run order.</summary>
	IReadOnlyList<TurnTicket> Waiting(string nodeId);

	/// <summary>How often the node was stopped; an orchestration compares it to see a Stop of its supervisor that happened meanwhile.</summary>
	int StopCount(string nodeId);

	/// <summary>The turn that runs, or null.</summary>
	TurnTicket? Running(string nodeId);

	/// <summary>A turn of the node runs or waits.</summary>
	bool IsBusy(string nodeId);

	/// <summary>Stop (FR.12.38 step 1): every waiting turn is marked stopped and leaves the queue, atomically. The running turn is only returned.</summary>
	(IReadOnlyList<TurnTicket> Drained, TurnTicket? Running) Drain(string nodeId, TurnStopModel stop);

	/// <summary>Marks the running turn stopped and cancels its token.</summary>
	void CancelRunning(TurnTicket running, TurnStopModel stop);

	/// <summary>
	/// Takes a waiting turn out of the run order without cancelling it yet; null when it is not waiting. Until it is cancelled, restored or finished, a Stop
	/// still finds it (<see cref="Drain"/>): its message may be written into the running turn and not be confirmed yet.
	/// </summary>
	TurnTicket? Claim(string nodeId, string ticketId);

	/// <summary>Puts a claimed turn back where it was.</summary>
	void Restore(TurnTicket ticket);

	/// <summary>Puts a claimed turn back, first in the queue.</summary>
	void RestoreFirst(TurnTicket ticket);

	/// <summary>Cancels a claimed (or waiting) turn; does nothing when a Stop already did.</summary>
	void Cancel(TurnTicket ticket, TurnStopModel stop);

	/// <summary>Publishes <c>session.queue.changed</c> (the hold and the held items changed).</summary>
	void NotifyChanged(string nodeId);

	/// <summary>The queue of a node changed.</summary>
	event Action<string>? Changed;

	/// <summary>A turn of the node began to wait: its transcript entry and its journal record are written.</summary>
	event Action<string>? WaitStarted;

	/// <summary>A releasing turn ended: the hold is to be released and the held items delivered next.</summary>
	event Action<string>? HoldReleaseRequested;
}
