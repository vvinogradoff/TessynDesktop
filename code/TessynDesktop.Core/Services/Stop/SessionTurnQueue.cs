using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using TessynDesktop.Models;
using TessynDesktop.Models.Remote;

namespace TessynDesktop.Services;

/// <inheritdoc cref="ISessionTurnQueue" />
/// <remarks>Created by Claude. A Singleton: both turn paths, the stop service and the scheduler must share one.</remarks>
public sealed class SessionTurnQueue : ISessionTurnQueue
{
	private static readonly ILogger _log = Log.ForContext<SessionTurnQueue>();

	private sealed class NodeQueue
	{
		public readonly List<TurnTicket> Waiting = [];

		/// <summary>Claimed: being written into the running turn, or written and not confirmed yet.</summary>
		public readonly List<TurnTicket> Claimed = [];

		public TurnTicket? Running;
		public int Stops;

		/// <summary>Completed and replaced whenever the run order changes.</summary>
		public TaskCompletionSource Order = new(TaskCreationOptions.RunContinuationsAsynchronously);
	}

	private readonly object _lock = new();
	private readonly Dictionary<string, int> _compactions = new(StringComparer.Ordinal);
	private readonly Dictionary<string, NodeQueue> _nodes = new(StringComparer.Ordinal);
	private readonly IRemoteEventBus? _bus;
	private readonly TimeProvider _clock;

	public event Action<string>? Changed;
	public event Action<string>? HoldReleaseRequested;
	public event Action<string>? WaitStarted;

	public SessionTurnQueue(IRemoteEventBus? bus = null, TimeProvider? clock = null)
	{
		_bus   = bus;
		_clock = clock ?? TimeProvider.System;
	}

	public TurnTicket Enqueue(TurnQueueRequest request, bool atFront = false)
	{
		var ticket = new TurnTicket(request, _clock.GetUtcNow());
		bool visible;
		lock (_lock)
		{
			var node = NodeLocked(request.NodeId);
			visible = node.Running != null || node.Waiting.Count > 0;
			ticket.IsVisible = visible;
			if (atFront)
				node.Waiting.Insert(0, ticket);
			else
				node.Waiting.Add(ticket);
			ReorderedLocked(node);
		}

		if (visible)
			NotifyChanged(request.NodeId);
		return ticket;
	}

	public async Task AcquireAsync(TurnTicket ticket, SemaphoreSlim turnLock, CancellationToken cancellationToken)
	{
		using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, ticket.Token);
		var ct = linked.Token;
		ticket.IsAwaitingTurn = true;
		WaitStarted?.Invoke(ticket.NodeId);

		while (true)
		{
			ct.ThrowIfCancellationRequested();

			Task order;
			CancellationTokenSource? yield = null;
			var becameVisible = false;
			lock (_lock)
			{
				var node = NodeLocked(ticket.NodeId);
				order = node.Order.Task;
				var isHead = node.Waiting.Count > 0 && ReferenceEquals(node.Waiting[0], ticket);
				if (isHead)
					ticket.Yield = yield = new CancellationTokenSource();
				if (!ticket.IsVisible && (!isHead || turnLock.CurrentCount == 0))
					ticket.IsVisible = becameVisible = true;
			}

			if (becameVisible)
				NotifyChanged(ticket.NodeId);

			if (yield == null)
			{
				await order.WaitAsync(ct);
				continue;
			}

			try
			{
				using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct, yield.Token);
				await turnLock.WaitAsync(wait.Token);
			}
			catch (OperationCanceledException) when (!ct.IsCancellationRequested)
			{
				continue; // another turn went ahead of this one
			}

			var started = false;
			var wasVisible = false;
			lock (_lock)
			{
				// SemaphoreSlim can hand the lock to a waiter in the instant after a Stop: the start is decided under the queue lock (FR.12.38 step 1).
				var node = NodeLocked(ticket.NodeId);
				if (!ct.IsCancellationRequested && ticket.Stop == null && node.Waiting.Count > 0 && ReferenceEquals(node.Waiting[0], ticket))
				{
					node.Waiting.RemoveAt(0);
					node.Running      = ticket;
					ticket.HasStarted = started = true;
					ticket.Yield      = null;
					wasVisible        = ticket.IsVisible;
					ReorderedLocked(node);
				}
			}

			if (!started)
			{
				turnLock.Release();
				continue;
			}

			try
			{
				ticket.Request.OnStarted?.Invoke();
			}
			catch (Exception ex)
			{
				_log.Warning(ex, "A start handler of a queued turn of node {NodeId} failed", ticket.NodeId);
			}

			if (wasVisible)
				NotifyChanged(ticket.NodeId);
			return;
		}
	}

	public void Finish(TurnTicket ticket)
	{
		bool changed;
		lock (_lock)
		{
			if (ticket.IsFinished)
				return;
			ticket.IsFinished = true;

			var node = NodeLocked(ticket.NodeId);
			changed = node.Waiting.Remove(ticket) && ticket.IsVisible;
			node.Claimed.Remove(ticket);
			if (ReferenceEquals(node.Running, ticket))
				node.Running = null;
			ReorderedLocked(node);
		}

		ticket.Complete();
		if (changed)
			NotifyChanged(ticket.NodeId);
	}

	public IDisposable Compacting(string nodeId)
	{
		lock (_lock)
			_compactions[nodeId] = _compactions.GetValueOrDefault(nodeId) + 1;
		NotifyChanged(nodeId);
		return new CompactionMark(this, nodeId);
	}

	public bool IsCompacting(string nodeId)
	{
		lock (_lock)
			return _compactions.GetValueOrDefault(nodeId) > 0;
	}

	private void EndCompaction(string nodeId)
	{
		lock (_lock)
		{
			if (--_compactions[nodeId] == 0)
				_compactions.Remove(nodeId);
		}

		NotifyChanged(nodeId);
	}

	private sealed class CompactionMark(SessionTurnQueue queue, string nodeId) : IDisposable
	{
		private int _disposed;

		public void Dispose()
		{
			if (Interlocked.Exchange(ref _disposed, 1) == 0)
				queue.EndCompaction(nodeId);
		}
	}

	public void CompleteTurn(TurnTicket ticket)
	{
		if (!ticket.HasStarted || ticket.Stop != null || ticket.ReleaseRevoked || !ticket.Request.ReleasesHold)
			return;

		try
		{
			HoldReleaseRequested?.Invoke(ticket.NodeId);
		}
		catch (Exception ex)
		{
			_log.Warning(ex, "Releasing the hold of node {NodeId} failed", ticket.NodeId);
		}
	}

	public IReadOnlyList<TurnTicket> Waiting(string nodeId)
	{
		lock (_lock)
			return _nodes.TryGetValue(nodeId, out var node) ? node.Waiting.ToList() : [];
	}

	public int StopCount(string nodeId)
	{
		lock (_lock)
			return _nodes.TryGetValue(nodeId, out var node) ? node.Stops : 0;
	}

	public TurnTicket? Running(string nodeId)
	{
		lock (_lock)
			return _nodes.TryGetValue(nodeId, out var node) ? node.Running : null;
	}

	public bool IsBusy(string nodeId)
	{
		lock (_lock)
			return _nodes.TryGetValue(nodeId, out var node) && (node.Running != null || node.Waiting.Count > 0 || node.Claimed.Count > 0);
	}

	public (IReadOnlyList<TurnTicket> Drained, TurnTicket? Running) Drain(string nodeId, TurnStopModel stop)
	{
		List<TurnTicket> drained;
		TurnTicket? running;
		lock (_lock)
		{
			var node = NodeLocked(nodeId);
			if (stop.Reason == TurnStopReason.Stopped)
				node.Stops++;
			drained = [.. node.Claimed, .. node.Waiting];
			node.Claimed.Clear();
			node.Waiting.Clear();
			foreach (var ticket in drained)
			{
				ticket.Stop                 = stop;
				ticket.CancelledWhileQueued = true;
			}

			running = node.Running;
			// FR.12.39: from here on the running turn no longer releases a hold, even if it ends before it is cancelled.
			if (running != null && stop.Reason == TurnStopReason.Stopped)
				running.ReleaseRevoked = true;
			ReorderedLocked(node);
		}

		foreach (var ticket in drained)
			ticket.CancelToken();
		if (drained.Count > 0)
			NotifyChanged(nodeId);
		return (drained, running);
	}

	public void CancelRunning(TurnTicket running, TurnStopModel stop)
	{
		lock (_lock)
			running.Stop ??= stop;
		running.CancelToken();
	}

	public TurnTicket? Claim(string nodeId, string ticketId)
	{
		TurnTicket? ticket;
		lock (_lock)
		{
			var node = NodeLocked(nodeId);
			ticket = node.Waiting.FirstOrDefault(t => t.Id == ticketId);
			if (ticket == null)
				return null;

			ticket.ClaimedBehind = node.Waiting.TakeWhile(t => t != ticket).ToArray();
			node.Waiting.Remove(ticket);
			node.Claimed.Add(ticket);
			ticket.Yield?.Cancel();
			ticket.Yield = null;
			ReorderedLocked(node);
		}

		NotifyChanged(nodeId);
		return ticket;
	}

	public void Restore(TurnTicket ticket) => Restore(ticket, node => node.Waiting.FindLastIndex(t => ticket.ClaimedBehind.Contains(t)) + 1);

	public void RestoreFirst(TurnTicket ticket) => Restore(ticket, _ => 0);

	private void Restore(TurnTicket ticket, Func<NodeQueue, int> position)
	{
		lock (_lock)
		{
			if (ticket.IsFinished || ticket.Stop != null)
				return;

			var node = NodeLocked(ticket.NodeId);
			node.Claimed.Remove(ticket);
			node.Waiting.Remove(ticket);
			var index = position(node);
			if (index == 0 && node.Waiting.Count > 0)
				node.Waiting[0].Yield?.Cancel();
			node.Waiting.Insert(index, ticket);
			ReorderedLocked(node);
		}

		NotifyChanged(ticket.NodeId);
	}

	public void Cancel(TurnTicket ticket, TurnStopModel stop)
	{
		lock (_lock)
		{
			if (ticket.Stop != null)
				return;
			ticket.Stop                 = stop;
			ticket.CancelledWhileQueued = true;
			var node = NodeLocked(ticket.NodeId);
			node.Claimed.Remove(ticket);
			node.Waiting.Remove(ticket);
			ReorderedLocked(node);
		}

		ticket.CancelToken();
		NotifyChanged(ticket.NodeId);
	}

	public void NotifyChanged(string nodeId)
	{
		try
		{
			_bus?.Publish(RemoteProtocol.Events.SessionQueueChanged, new SessionQueueChangedPayload(nodeId));
			Changed?.Invoke(nodeId);
		}
		catch (Exception ex)
		{
			_log.Warning(ex, "Publishing the queue change of node {NodeId} failed", nodeId);
		}
	}

	private NodeQueue NodeLocked(string nodeId)
	{
		if (!_nodes.TryGetValue(nodeId, out var node))
			_nodes[nodeId] = node = new NodeQueue();
		return node;
	}

	private static void ReorderedLocked(NodeQueue node)
	{
		var order = node.Order;
		node.Order = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		order.TrySetResult();
	}
}
