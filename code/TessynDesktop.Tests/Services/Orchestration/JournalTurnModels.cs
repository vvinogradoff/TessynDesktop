using System;
using System.IO;
using TessynDesktop.Models;
using TessynDesktop.Services;

namespace TessynDesktop.Tests.Services.Orchestration;

/// <summary>
/// FR.16.10 over the one registry of running turns (FR.36.1): the real <see cref="TurnModelRegistry"/> on a real <see cref="TurnJournal"/> in a temp folder.
/// <see cref="Track"/> is the test's way to say "a turn is running on this node with this model": it begins a running record and completes it on dispose.
/// </summary>
/// <remarks>Created by Claude</remarks>
internal sealed class JournalTurnModels : ITurnModelRegistry
{
	private readonly TurnModelRegistry _registry;

	public JournalTurnModels(ITurnJournal? journal = null)
	{
		Journal   = journal ?? new TurnJournal(new DaemonRunInfo(), Path.Combine(Path.GetTempPath(), "tessyn-journal-" + Guid.NewGuid().ToString("N")));
		_registry = new TurnModelRegistry(Journal);
	}

	public ITurnJournal Journal { get; }

	/// <summary>A running turn on <paramref name="nodeId"/> with <paramref name="modelId"/> until the handle is disposed.</summary>
	public IDisposable Track(string nodeId, string? modelId)
	{
		var entry = Journal.Begin(new TurnJournalRecordModel
		{
			NodeId  = nodeId,
			State   = TurnJournalState.Running,
			Path    = TurnJournalPath.Headless,
			ModelId = modelId,
		});
		return new Handle(entry);
	}

	public bool TryGetRunning(string nodeId, out string? modelId) => _registry.TryGetRunning(nodeId, out modelId);

	private sealed class Handle : IDisposable
	{
		private readonly ITurnJournalEntry _entry;

		public Handle(ITurnJournalEntry entry) => _entry = entry;

		public void Dispose()
		{
			_entry.Complete();
			_entry.Dispose();
		}
	}
}
