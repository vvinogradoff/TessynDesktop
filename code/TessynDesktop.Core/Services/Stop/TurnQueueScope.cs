using System;
using System.Collections.Generic;
using System.Threading;

namespace TessynDesktop.Services;

/// <summary>What a caller knows about the turn it is about to start: its queue place (already taken) or the Focus answers it carries.</summary>
/// <remarks>Created by Claude</remarks>
public sealed record TurnQueueHints(
	TurnTicket? Ticket = null,
	IReadOnlyList<Models.QueuedFocusAnswer>? FocusAnswers = null,
	Action? OnStarted = null);

/// <summary>Hands <see cref="TurnQueueHints"/> to the turn service that starts inside the scope, without widening its interface.</summary>
/// <remarks>Created by Claude</remarks>
public static class TurnQueueScope
{
	private static readonly AsyncLocal<TurnQueueHints?> _current = new();

	public static TurnQueueHints? Current => _current.Value;

	public static IDisposable Enter(TurnQueueHints hints)
	{
		var previous = _current.Value;
		_current.Value = hints;
		return new Restore(previous);
	}

	/// <summary>Reads the hints and clears them, so a turn started from inside this one does not inherit them.</summary>
	public static TurnQueueHints? Take()
	{
		var hints = _current.Value;
		_current.Value = null;
		return hints;
	}

	private sealed class Restore(TurnQueueHints? previous) : IDisposable
	{
		public void Dispose() => _current.Value = previous;
	}
}
