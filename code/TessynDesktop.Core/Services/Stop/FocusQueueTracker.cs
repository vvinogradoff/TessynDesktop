using System;
using System.Collections.Generic;
using System.Linq;
using TessynDesktop.Models;

namespace TessynDesktop.Services;

/// <summary>
/// The queued state of Focus answers (FR.12.40): which items wait in the queue and how many turns are ahead of them. It gives the attention ledger
/// that probe and tells the clients when the positions change.
/// </summary>
/// <remarks>Created by Claude. A Singleton: it subscribes to the queue once.</remarks>
public sealed class FocusQueueTracker
{
	private readonly ISessionTurnQueue _queue;
	private readonly IAttentionService _attention;
	private readonly object _lock = new();
	private readonly HashSet<string> _nodesWithQueuedAnswers = new(StringComparer.Ordinal);

	public FocusQueueTracker(ISessionTurnQueue queue, IAttentionService attention)
	{
		_queue     = queue;
		_attention = attention;
		_attention.SetQueuePositions(Position);
		_queue.Changed += OnQueueChanged;
	}

	public bool IsBusy(string nodeId) => _queue.IsBusy(nodeId);

	public bool IsQueued(string nodeId, string itemId) => Position(nodeId, itemId) != null;

	/// <summary>The number of queued turns ahead of the one carrying the item's answers, or null when no queued turn carries them.</summary>
	public int? Position(string nodeId, string itemId)
	{
		var ahead = 0;
		foreach (var ticket in _queue.Waiting(nodeId).Where(t => t.Kind != TurnQueueKind.Compaction))
		{
			if (ticket.FocusItemIds.Contains(itemId, StringComparer.OrdinalIgnoreCase))
				return ticket.IsVisible ? ahead : null;
			ahead++;
		}

		return null;
	}

	private void OnQueueChanged(string nodeId)
	{
		var has = _queue.Waiting(nodeId).Any(t => t.FocusItemIds.Length > 0);
		bool notify;
		lock (_lock)
		{
			notify = has || _nodesWithQueuedAnswers.Contains(nodeId);
			if (has)
				_nodesWithQueuedAnswers.Add(nodeId);
			else
				_nodesWithQueuedAnswers.Remove(nodeId);
		}

		if (notify)
			_attention.NotifyChanged(nodeId);
	}
}
