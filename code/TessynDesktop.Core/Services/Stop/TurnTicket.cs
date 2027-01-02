using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Models;

namespace TessynDesktop.Services;

/// <summary>One turn in the queue: its identity, its cancel handle and its state. The state is changed only by the queue, under its lock.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class TurnTicket
{
	private readonly CancellationTokenSource _cts = new();
	private readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);

	internal TurnTicket(TurnQueueRequest request, DateTimeOffset queuedAtUtc)
	{
		Request     = request;
		QueuedAtUtc = queuedAtUtc;
	}

	public string Id { get; } = Guid.NewGuid().ToString("N")[..12];
	public TurnQueueRequest Request { get; }
	public DateTimeOffset QueuedAtUtc { get; }
	public string NodeId => Request.NodeId;
	public TurnQueueKind Kind => Request.Kind;
	public string Label => Request.Label;
	public string FirstLine => TurnQueueTexts.FirstLine(Request.Text);
	public string[] FocusItemIds => Request.FocusAnswers?.Select(a => a.ItemId).ToArray() ?? [];

	/// <summary>Cancelled by Stop, Remove or Send now.</summary>
	public CancellationToken Token => _cts.Token;

	/// <summary>Why the turn was stopped; null while it was not.</summary>
	public TurnStopModel? Stop { get; internal set; }

	/// <summary>True when it was stopped before it ever ran.</summary>
	public bool CancelledWhileQueued { get; internal set; }

	public bool HasStarted { get; internal set; }

	/// <summary>A Stop came while the turn was running: it no longer releases a hold.</summary>
	internal volatile bool ReleaseRevoked;

	/// <summary>True once the turn had to wait, so clients show it as queued.</summary>
	public bool IsVisible { get; internal set; }

	/// <summary>Completes when the turn is over, its last transcript lines written.</summary>
	public Task Completion => _done.Task;

	/// <summary>The turn waits for its start: its transcript entry and its journal record are written.</summary>
	internal volatile bool IsAwaitingTurn;

	/// <summary>Its message was written into a running turn that ended without confirming it: it runs as its own turn (FR.12.41).</summary>
	internal volatile bool WasReturned;

	/// <summary>The turns that were ahead of it when it was claimed.</summary>
	internal TurnTicket[] ClaimedBehind { get; set; } = [];

	internal bool IsFinished { get; set; }

	internal CancellationTokenSource? Yield { get; set; }

	internal void CancelToken() => _cts.Cancel();

	internal void Complete() => _done.TrySetResult();
}
