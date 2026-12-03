using System;
using System.Collections.Generic;

namespace TessynDesktop.Services;

/// <inheritdoc cref="ITurnModelRegistry" />
/// <remarks>
/// A Singleton, because it holds per-node state that the turn services and the MCP server share. Stack-safe: two turns can be tracked on one node
/// (the running flag is reference-counted, and a headless turn can redirect into a streaming process), so each <see cref="Track"/> adds its own
/// entry, disposing removes only that entry, and <see cref="TryGetRunning"/> reads the most recent live one. Created by Claude.
/// </remarks>
public sealed class TurnModelRegistry : ITurnModelRegistry
{
	private readonly object _gate = new();
	private readonly Dictionary<string, List<Entry>> _entries = new(StringComparer.Ordinal);

	/// <inheritdoc />
	public IDisposable Track(string nodeId, string? modelId)
	{
		var entry = new Entry(this, nodeId, modelId);
		lock (_gate)
		{
			if (!_entries.TryGetValue(nodeId, out var list))
				_entries[nodeId] = list = [];
			list.Add(entry);
		}
		return entry;
	}

	/// <inheritdoc />
	public bool TryGetRunning(string nodeId, out string? modelId)
	{
		lock (_gate)
		{
			if (_entries.TryGetValue(nodeId, out var list) && list.Count > 0)
			{
				modelId = list[^1].ModelId;
				return true;
			}
		}
		modelId = null;
		return false;
	}

	private void Remove(Entry entry)
	{
		lock (_gate)
		{
			if (!_entries.TryGetValue(entry.NodeId, out var list))
				return;
			list.Remove(entry);
			if (list.Count == 0)
				_entries.Remove(entry.NodeId);
		}
	}

	private sealed class Entry : IDisposable
	{
		private readonly TurnModelRegistry _owner;
		private int _disposed;

		public Entry(TurnModelRegistry owner, string nodeId, string? modelId)
		{
			_owner  = owner;
			NodeId  = nodeId;
			ModelId = modelId;
		}

		public string NodeId { get; }

		public string? ModelId { get; }

		public void Dispose()
		{
			if (System.Threading.Interlocked.Exchange(ref _disposed, 1) == 0)
				_owner.Remove(this);
		}
	}
}
