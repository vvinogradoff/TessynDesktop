using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading.Tasks;
using Serilog;
using TessynDesktop.Models;

namespace TessynDesktop.Services;

/// <inheritdoc cref="ISessionSendService" />
/// <remarks>Created by Claude</remarks>
public sealed class SessionSendService : ISessionSendService
{
	private static readonly ILogger _log = Log.ForContext<SessionSendService>();

	private readonly ISessionTurnService _turns;
	private readonly ISessionRegistry _registry;
	private readonly TessynDesktop.Services.ApiModels.ProviderUsageService? _providerUsage;
	private readonly ISessionTurnQueue? _queue;

	// Web turns accepted but not finished, per node: a second send that arrives before the first has taken the
	// turn lock (and set the running flag) must still be reported as queued.
	private readonly ConcurrentDictionary<string, int> _pending = new();

	public SessionSendService(ISessionTurnService turns, ISessionRegistry registry, TessynDesktop.Services.ApiModels.ProviderUsageService? providerUsage = null,
		ISessionTurnQueue? queue = null)
	{
		_queue        = queue ?? (turns as SessionTurnService)?.Queue;
		_turns        = turns;
		_registry     = registry;
		_providerUsage = providerUsage;
	}

	/// <inheritdoc />
	public bool Send(SessionNodeModel node, string text, TurnOptionsModel? options)
	{
		var nodeId = node.NodeId;
		var queued = _registry.IsSessionRunning(nodeId) || _pending.TryGetValue(nodeId, out var waiting) && waiting > 0;

		// FR.34.32: a human-prompt session.send refetches the provider usage of the node's stored model.
		_providerUsage?.NotifySend(nodeId);

		_pending.AddOrUpdate(nodeId, 1, (_, count) => count + 1);
		var ticket = Enqueue(nodeId, text);
		_ = Task.Run(() => RunAsync(node, text, options, ticket));

		return queued;
	}

	/// <summary>The send takes its queue place here, synchronously, so it is listed at once and in the order it arrived (FR.12.40).</summary>
	private TurnTicket? Enqueue(string nodeId, string text)
	{
		if (_queue == null)
			return null;

		var hints = TurnQueueScope.Current;
		var focus = hints?.FocusAnswers;
		return _queue.Enqueue(new TurnQueueRequest(nodeId,
			focus == null ? TurnQueueKind.Web : TurnQueueKind.FocusAnswers,
			focus == null ? Constants.Stop.LabelWeb : TurnQueueTexts.FocusLabel(focus.Select(a => a.ItemId)),
			text, ReleasesHold: true, focus, hints?.OnStarted, JoinsRunningTurn: TurnQueueTexts.MayJoin(text)));
	}

	private async Task RunAsync(SessionNodeModel node, string text, TurnOptionsModel? options, TurnTicket? ticket)
	{
		using var scope = TurnQueueScope.Enter(new TurnQueueHints(ticket));
		try
		{
			await _turns.RunTurnAsync(node, text, TurnSource.Web, options);
		}
		catch (Exception ex)
		{
			_log.Error(ex, "Web turn for node {NodeId} failed", node.NodeId);
		}
		finally
		{
			if (ticket != null)
				_queue!.Finish(ticket); // a no-op once the turn service finished it
			_pending.AddOrUpdate(node.NodeId, 0, (_, count) => Math.Max(0, count - 1));
		}
	}
}
