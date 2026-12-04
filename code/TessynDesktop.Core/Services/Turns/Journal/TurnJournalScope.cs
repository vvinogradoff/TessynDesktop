using System;
using System.Threading;

namespace TessynDesktop.Services;

/// <summary>
/// The journal entry of the turn that is running on the current async flow (FR.36.1). The turn services set it around the engine call, so the places
/// that learn something about the turn deep in the engines (the <c>init</c> event's session id, a started process) can report it to the entry
/// without every engine signature carrying it. Readers capture <see cref="Current"/> where the turn's own code runs.
/// </summary>
/// <remarks>Static by necessity: it is ambient state of the call chain, not a service. Created by Claude.</remarks>
public static class TurnJournalScope
{
	private static readonly AsyncLocal<ITurnJournalEntry?> CurrentEntry = new();

	/// <summary>The entry of the turn running on this async flow; null outside a journaled turn.</summary>
	public static ITurnJournalEntry? Current => CurrentEntry.Value;

	/// <summary>Makes <paramref name="entry"/> current until the returned handle is disposed, which restores the previous one.</summary>
	public static IDisposable Enter(ITurnJournalEntry? entry)
	{
		var previous = CurrentEntry.Value;
		CurrentEntry.Value = entry;
		return new Restore(previous);
	}

	private sealed class Restore : IDisposable
	{
		private readonly ITurnJournalEntry? _previous;
		private int _disposed;

		public Restore(ITurnJournalEntry? previous) => _previous = previous;

		public void Dispose()
		{
			if (Interlocked.Exchange(ref _disposed, 1) == 0)
				CurrentEntry.Value = _previous;
		}
	}
}
