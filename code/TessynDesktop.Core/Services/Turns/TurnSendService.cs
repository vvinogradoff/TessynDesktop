using System;
using System.Collections.Concurrent;
using System.Threading.Tasks;
using Serilog;
using TessynDesktop.Models;
using TessynDesktop.Models.Turns;

namespace TessynDesktop.Services;

/// <inheritdoc cref="ITurnSendService" />
/// <remarks>Created by Claude</remarks>
public sealed class TurnSendService : ITurnSendService
{
	private static readonly ILogger _log = Log.ForContext<TurnSendService>();

	private readonly ITurnEngine _engine;
	private readonly ISessionRegistry _registry;
	private readonly TessynDesktop.Services.ApiModels.ProviderUsageService? _providerUsage;
	private readonly ISessionTurnQueue? _queue;

	// Turns accepted but not finished, per node: a second send that arrives before the first has reached the engine (and set the running
	// flag) must still be reported as queued.
	private readonly ConcurrentDictionary<string, int> _pending = new();

	public TurnSendService(ITurnEngine engine, ISessionRegistry registry, TessynDesktop.Services.ApiModels.ProviderUsageService? providerUsage = null,
		ISessionTurnQueue? queue = null)
	{
		_queue         = queue;
		_engine        = engine;
		_registry      = registry;
		_providerUsage = providerUsage;
	}

	/// <inheritdoc />
	public TurnTicketModel Send(SessionNodeModel node, string text, TurnSettings settings, string? clientRequestId, bool newBranch = false, bool autoCompact = false)
	{
		var nodeId = node.NodeId;
		var queued = _registry.IsSessionRunning(nodeId) || _engine.IsBusy(nodeId) || _pending.TryGetValue(nodeId, out var waiting) && waiting > 0;
		var turnId = Guid.NewGuid().ToString(Constants.Turns.TurnIdFormat);

		// FR.34.32: a human-prompt send (the WPF send path) invalidates and refetches the provider usage of the node's stored model.
		_providerUsage?.NotifySend(nodeId);

		_pending.AddOrUpdate(nodeId, 1, (_, count) => count + 1);
		// FR.12.40: the send takes its queue place here, synchronously, so it is listed in the order it arrived. A compaction-only send is not listed.
		var ticket = _queue == null || text.Length == 0
			? null
			: _queue.Enqueue(new TurnQueueRequest(nodeId, TurnQueueKind.User, Constants.Stop.LabelYou, text, ReleasesHold: true, HasUserEntry: true,
				// A new branch and Auto-Compact belong to a turn of their own.
				JoinsRunningTurn: !newBranch && !autoCompact && TurnQueueTexts.MayJoin(text)));
		var turn = new TurnRequest(node, text, settings, IsNewBranch: newBranch, turnId, clientRequestId, AutoCompact: autoCompact);
		_ = Task.Run(() => RunAsync(turn, ticket));

		return new TurnTicketModel(turnId, queued);
	}

	private async Task RunAsync(TurnRequest request, TurnTicket? ticket)
	{
		using var scope = TurnQueueScope.Enter(new TurnQueueHints(ticket));
		try
		{
			await _engine.RunAsync(request);
		}
		catch (Exception ex)
		{
			_log.Error(ex, "Turn {TurnId} for node {NodeId} failed", request.TurnId, request.Node.NodeId);
		}
		finally
		{
			if (ticket != null)
				_queue!.Finish(ticket);
			_pending.AddOrUpdate(request.Node.NodeId, 0, (_, count) => Math.Max(0, count - 1));
		}
	}
}
