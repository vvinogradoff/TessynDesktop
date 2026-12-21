using System.Collections.Generic;
using TessynDesktop.Models.Remote;

namespace TessynDesktop.Models;

/// <summary>Where a queued turn came from (FR.12.38 source labels).</summary>
/// <remarks>Created by Claude</remarks>
public enum TurnQueueKind
{
	User,
	Web,
	FocusAnswers,
	Telegram,
	Supervisor,
	Schedule,
	WorkerResults,

	/// <summary>A compaction (FR.11.6): cancelled by Stop, never listed.</summary>
	Compaction,
}

/// <summary>One Focus answer a queued turn carries, kept so that a Stop or Remove can reopen its item with the answer as its draft.</summary>
/// <remarks>Created by Claude</remarks>
public sealed record QueuedFocusAnswer(string ItemId, string Note, IReadOnlyList<AttentionQuestionAnswerParams>? Questions);

/// <summary>Why a turn was taken out of the queue or cancelled.</summary>
/// <remarks>Created by Claude</remarks>
public enum TurnStopReason
{
	/// <summary>Stop (FR.12.38).</summary>
	Stopped,

	/// <summary>The queue strip's Remove (FR.12.40).</summary>
	Removed,

	/// <summary>Send now wrote it into the running turn (FR.12.40).</summary>
	Injected,

	/// <summary>Send now stopped the running turn only (FR.12.40).</summary>
	Interrupted,
}

/// <summary>Set on a turn that was stopped; <paramref name="BySupervisorNodeId"/> is the session whose <c>stop_session</c> did it (FR.15.25), null for a person.</summary>
/// <remarks>Created by Claude</remarks>
public sealed record TurnStopModel(TurnStopReason Reason, string? BySupervisorNodeId = null);
