using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Serilog;

namespace TessynDesktop.Services;

/// <summary>
/// Streaming Mode (FR.19): sends waiting messages into the running turn by itself (FR.12.41), in the order they arrived, instead of leaving them until the
/// turn ends. Which messages may join is decided by whoever queued them (<see cref="TurnQueueRequest.JoinsRunningTurn"/>).
/// </summary>
/// <remarks>
/// Created by Claude. A Singleton: it subscribes to the queue once. While a message waits and a turn runs it tries again every
/// <see cref="Constants.Stop.InjectRetry"/>, because a turn that is still starting, or a compaction, takes nothing yet.
/// </remarks>
public sealed class RunningTurnInjector : IDisposable
{
	private static readonly ILogger _log = Log.ForContext<RunningTurnInjector>();

	private readonly ISessionTurnQueue _queue;
	private readonly ISessionStopService _stop;
	private readonly ISessionRegistry _registry;
	private readonly TimeSpan _retry;
	private readonly CancellationTokenSource _disposed = new();
	private readonly object _lock = new();

	/// <summary>The nodes a loop runs for; true when something changed since the loop last looked.</summary>
	private readonly Dictionary<string, bool> _loops = new(StringComparer.Ordinal);

	public RunningTurnInjector(ISessionTurnQueue queue, ISessionStopService stop, ISessionRegistry registry, TimeSpan? retry = null)
	{
		_queue    = queue;
		_stop     = stop;
		_registry = registry;
		_retry    = retry ?? Constants.Stop.InjectRetry;
		_queue.Changed     += Wake;
		_queue.WaitStarted += Wake;
	}

	public void Dispose()
	{
		_queue.Changed     -= Wake;
		_queue.WaitStarted -= Wake;
		_disposed.Cancel();
	}

	private void Wake(string nodeId)
	{
		if (Next(nodeId) == null)
			return;

		lock (_lock)
		{
			if (_loops.ContainsKey(nodeId))
			{
				_loops[nodeId] = true;
				return;
			}

			_loops[nodeId] = false;
		}

		_ = Task.Run(() => LoopAsync(nodeId));
	}

	private async Task LoopAsync(string nodeId)
	{
		while (true)
		{
			try
			{
				while (!_disposed.IsCancellationRequested && Next(nodeId) is { } ticket)
				{
					if (!await _stop.TryInjectAsync(nodeId, ticket.Id))
						await Task.Delay(_retry, _disposed.Token);
				}
			}
			catch (OperationCanceledException) when (_disposed.IsCancellationRequested)
			{
				// The daemon is closing.
			}
			catch (Exception ex)
			{
				_log.Warning(ex, "Sending waiting messages into the running turn of node {NodeId} failed; they stay queued", nodeId);
			}

			lock (_lock)
			{
				if (_disposed.IsCancellationRequested || !_loops[nodeId])
				{
					_loops.Remove(nodeId);
					return;
				}

				_loops[nodeId] = false;
			}
		}
	}

	/// <summary>The first waiting message that may join the running turn; null when there is none, or nothing runs in Streaming Mode.</summary>
	private TurnTicket? Next(string nodeId)
	{
		if (_queue.Running(nodeId) == null)
			return null;

		// A queued profile switch applies when the next turn starts: a message sent after it is meant for the new profile.
		if (_registry.FindModelByNodeId(nodeId) is not { IsStreamingMode: true, PendingProfileId: null or "" })
			return null;

		return _queue.Waiting(nodeId).FirstOrDefault(t => t.Request.JoinsRunningTurn && t.IsAwaitingTurn && !t.WasReturned);
	}
}
