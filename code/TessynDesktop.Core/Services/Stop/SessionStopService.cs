using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Serilog;
using TessynDesktop.Models;
using TessynDesktop.Models.Remote;

namespace TessynDesktop.Services;

/// <inheritdoc cref="ISessionStopService" />
/// <remarks>Created by Claude</remarks>
public sealed class SessionStopService : ISessionStopService
{
	private static readonly ILogger _log = Log.ForContext<SessionStopService>();

	private readonly ISessionRegistry _registry;
	private readonly ISessionTurnService _turns;
	private readonly ISessionTurnQueue _queue;
	private readonly ITurnEngine? _engine;
	private readonly ISessionEngineRouter? _engines;
	private readonly ISessionFileService? _files;
	private readonly IAttentionService? _attention;
	private readonly IDraftService? _drafts;
	private readonly IAppSettingsService? _settings;
	private readonly Lazy<IHeldDeliveries>? _held;
	private readonly TimeProvider _clock;

	public SessionStopService(
		ISessionRegistry registry,
		ISessionTurnService turns,
		ISessionTurnQueue? queue = null,
		ITurnEngine? engine = null,
		ISessionEngineRouter? engines = null,
		ISessionFileService? files = null,
		IAttentionService? attention = null,
		IDraftService? drafts = null,
		IAppSettingsService? settings = null,
		Lazy<IHeldDeliveries>? held = null,
		TimeProvider? clock = null)
	{
		_registry  = registry;
		_turns     = turns;
		_queue     = queue ?? (turns as SessionTurnService)?.Queue ?? new SessionTurnQueue();
		_engine    = engine;
		_engines   = engines;
		_files     = files;
		_attention = attention;
		_drafts    = drafts;
		_settings  = settings;
		_held      = held;
		_clock     = clock ?? TimeProvider.System;
	}

	/// <summary>One session a Stop acts on: the stopped one, a busy worker, or an idle worker above a busy one (held only).</summary>
	private sealed class Target
	{
		public required string NodeId;
		public required SessionNodeModel? Node;
		public required bool IsRoot;
		public required bool IsBusy;
		public IReadOnlyList<TurnTicket> Drained = [];
		public TurnTicket? Running;
	}

	// ── Stop ─────────────────────────────────────────────────────────────────

	public async Task<SessionStopOutcome> StopAsync(string nodeId, StopOrigin origin)
	{
		var root    = _registry.FindModelByNodeId(nodeId);
		var targets = Targets(nodeId, root);
		var stop    = new TurnStopModel(TurnStopReason.Stopped, origin.SupervisorNodeId);

		// Steps 1 and 5 first, for the whole subtree, before anything running is cancelled: the barrier, then the hold. From here on nothing queued starts,
		// no running turn releases a hold, and what a cancelled turn reports back (a worker's result) is held.
		foreach (var target in targets)
			(target.Drained, target.Running) = _queue.Drain(target.NodeId, stop);
		Hold(targets);

		// Steps 2 and 3: the running turn, then the live persistent process.
		var turnCancelled = false;
		var processKilled = false;
		foreach (var target in targets)
		{
			var cancelled = target.Running != null;
			if (target.Running != null)
				_queue.CancelRunning(target.Running, stop);
			cancelled |= _engine?.CancelRuns(target.NodeId) ?? false;
			cancelled |= _turns.CancelTurn(target.NodeId);

			var killed = _engines?.IsAlive(target.NodeId) == true;
			if (killed)
				_engines!.Stop(target.NodeId);

			if (target.IsRoot)
			{
				turnCancelled = cancelled;
				processKilled = killed;
			}
		}

		// The cancelled turns write their own last lines first; ours follow them.
		await WhenEnded(targets.SelectMany(t => t.Running == null ? t.Drained : t.Drained.Append(t.Running)));

		var notSent = 0;
		foreach (var target in targets)
		{
			var listed = Cancelled(target.Drained, TurnStopReason.Stopped);
			notSent += listed.Count;
			if (target.Node != null)
			{
				var line = target.IsRoot
					? listed.Count == 0 ? null : TurnQueueTexts.NotSentLine(listed)
					: target.IsBusy ? TurnQueueTexts.WorkerLine(root?.Name ?? nodeId, listed) : null;
				Write(target.Node, Constants.SessionFile.RoleSystem, line);
				Reopen(target.Node, listed);
			}

			_queue.NotifyChanged(target.NodeId);
		}

		var workers = targets.Count(t => !t.IsRoot && t.IsBusy);
		var held    = _held == null ? 0 : targets.Sum(t => _held.Value.GetHeld(t.NodeId).Count);
		var stopped = turnCancelled || processKilled || notSent > 0 || workers > 0;

		_log.Information("Stop of node {NodeId}: cancelled={Cancelled} notSent={NotSent} held={Held} workers={Workers}", nodeId, turnCancelled, notSent, held, workers);
		return new SessionStopOutcome(stopped, notSent, held, workers, turnCancelled, processKilled);
	}

	/// <summary>The stopped session and, of its worker subtree (<c>SupervisorNodeId</c> chain, any depth), every session that is busy or has a busy descendant.</summary>
	private List<Target> Targets(string nodeId, SessionNodeModel? root)
	{
		var targets = new List<Target> { new() { NodeId = nodeId, Node = root, IsRoot = true, IsBusy = true } };

		var byId = new Dictionary<string, SessionNodeModel>(StringComparer.Ordinal);
		foreach (var session in _registry.Directories?.SelectMany(AllSessions) ?? [])
			byId[session.NodeId] = session;

		var children = byId.Values.Where(s => !string.IsNullOrEmpty(s.SupervisorNodeId)).ToLookup(s => s.SupervisorNodeId!, StringComparer.Ordinal);
		var visited  = new HashSet<string>(StringComparer.Ordinal) { nodeId };

		bool Visit(string supervisorId)
		{
			var anyBusy = false;
			foreach (var child in children[supervisorId])
			{
				if (!visited.Add(child.NodeId))
					continue;

				var below = Visit(child.NodeId);
				var busy  = IsBusy(child.NodeId);
				if (busy || below)
					targets.Add(new Target { NodeId = child.NodeId, Node = child, IsRoot = false, IsBusy = busy });
				anyBusy |= busy || below;
			}

			return anyBusy;
		}

		Visit(nodeId);
		return targets;
	}

	private static IEnumerable<SessionNodeModel> AllSessions(DirectoryNodeModel directory) =>
		directory.Sessions.Concat(directory.Groups.SelectMany(AllSessions));

	private static IEnumerable<SessionNodeModel> AllSessions(GroupNodeModel group) =>
		group.Sessions.Concat(group.Groups.SelectMany(AllSessions));

	private bool IsBusy(string nodeId) =>
		_queue.IsBusy(nodeId) || _registry.IsSessionRunning(nodeId) || (_engine?.IsBusy(nodeId) ?? false);

	private void Hold(IEnumerable<Target> targets)
	{
		if (_settings == null)
			return;

		lock (_settings.SyncRoot)
		{
			var now = _clock.GetUtcNow();
			foreach (var node in targets.Select(t => t.Node).OfType<SessionNodeModel>())
				node.HeldSinceUtc = now;
		}

		_settings.Save();
	}

	private static async Task WhenEnded(IEnumerable<TurnTicket> tickets)
	{
		var all = Task.WhenAll(tickets.Select(t => t.Completion));
		await Task.WhenAny(all, Task.Delay(Constants.Stop.TurnEndWait));
		if (!all.IsCompleted)
			_log.Warning("Stop: a cancelled turn did not end within {Wait}", Constants.Stop.TurnEndWait);
	}

	/// <summary>Tells each cancelled ticket why, and returns the messages among them: not a compaction and not a held delivery, which stays held.</summary>
	private static List<TurnTicket> Cancelled(IReadOnlyList<TurnTicket> tickets, TurnStopReason reason)
	{
		foreach (var ticket in tickets)
			ticket.Request.OnCancelled?.Invoke(reason);

		return tickets.Where(t => t.Kind != TurnQueueKind.Compaction && !t.Request.IsHeldDelivery).ToList();
	}

	private void Write(SessionNodeModel node, string role, string? text)
	{
		if (text == null || _files == null)
			return;

		try
		{
			_files.AppendMessage(node.FileName, role, text);
		}
		catch (Exception ex)
		{
			_log.Warning(ex, "Stop: writing to the transcript of node {NodeId} failed", node.NodeId);
		}
	}

	/// <summary>FR.12.38: the Focus items of cancelled answers are open again, with the answers as their reply drafts.</summary>
	private void Reopen(SessionNodeModel node, IReadOnlyList<TurnTicket> tickets)
	{
		var answers = tickets.SelectMany(t => t.Request.FocusAnswers ?? []).ToList();
		if (answers.Count == 0)
			return;

		foreach (var answer in answers)
		{
			try
			{
				_drafts?.SaveItemDraftFull(node.FileName, answer.ItemId, answer.Note, answer.Questions);
			}
			catch (Exception ex)
			{
				_log.Warning(ex, "Stop: keeping the answer of item {ItemId} of node {NodeId} as a draft failed", answer.ItemId, node.NodeId);
			}
		}

		var ids = answers.Select(a => a.ItemId).ToList();
		_attention?.ReopenByStop(node.NodeId, ids);
		_attention?.NotifyChanged(node.NodeId);
	}

	// ── Queue strip ──────────────────────────────────────────────────────────

	public SessionQueueResult GetQueue(string nodeId)
	{
		// FR.12.40: what sessions send each other is their own business; the strip lists only what the user (or a schedule) put there.
		var node = _registry.FindModelByNodeId(nodeId);
		var items = _queue.Waiting(nodeId)
			.Where(t => t.IsVisible && t.Kind is not (TurnQueueKind.Compaction or TurnQueueKind.Supervisor or TurnQueueKind.WorkerResults))
			.Select(t => new SessionQueueItemDto(t.Id, RemoteProtocol.SessionQueue.StateQueued, t.Label, t.FirstLine, t.QueuedAtUtc,
				t.FocusItemIds.Length == 0 ? null : t.FocusItemIds))
			.ToList();

		foreach (var schedule in (_held?.Value.GetHeld(nodeId) ?? []).Where(s => !s.IsMailboxDelivery))
			items.Add(new SessionQueueItemDto(schedule.ScheduleId, RemoteProtocol.SessionQueue.StateHeld,
				Constants.Stop.LabelSchedule,
				TurnQueueTexts.FirstLine(string.IsNullOrEmpty(schedule.Note) ? schedule.Prompt : schedule.Note),
				schedule.FireAtUtc ?? _clock.GetUtcNow()));

		return new SessionQueueResult(nodeId, node?.HeldSinceUtc != null,
			CanInject(node) ? RemoteProtocol.SessionQueue.SendNowInject : RemoteProtocol.SessionQueue.SendNowInterrupt, items);
	}

	private bool CanInject(SessionNodeModel? node) =>
		node is { IsStreamingMode: true } && _queue.Running(node.NodeId) != null && !_queue.IsCompacting(node.NodeId) && _engines != null && _engines.IsAlive(node.NodeId)
		&& string.Equals(_engines.For(node).EngineId, Constants.SessionEngines.Claude, StringComparison.OrdinalIgnoreCase);

	public bool Remove(string nodeId, string itemId)
	{
		var ticket = _queue.Claim(nodeId, itemId);
		if (ticket == null)
			return false;

		_queue.Cancel(ticket, new TurnStopModel(TurnStopReason.Removed));
		var listed = Cancelled([ticket], TurnStopReason.Removed);
		if (_registry.FindModelByNodeId(nodeId) is { } node && listed.Count > 0)
		{
			Write(node, Constants.SessionFile.RoleSystem, TurnQueueTexts.NotSentLine(listed));
			Reopen(node, listed);
		}

		return true;
	}

	public async Task<string> SendNowAsync(string nodeId, string itemId)
	{
		var ticket = _queue.Claim(nodeId, itemId);
		if (ticket == null)
			return RemoteProtocol.SessionQueue.OutcomeNotFound;

		if (await InjectClaimedAsync(nodeId, ticket))
			return RemoteProtocol.SessionQueue.OutcomeInjected;

		// Stop only the running turn (no cascade, no hold); this message runs next.
		var running = _queue.Running(nodeId);
		_queue.RestoreFirst(ticket);
		if (running != null)
		{
			_queue.CancelRunning(running, new TurnStopModel(TurnStopReason.Interrupted));
			if (_engines?.IsAlive(nodeId) == true)
				_engines.Stop(nodeId);
		}

		return RemoteProtocol.SessionQueue.OutcomeInterrupted;
	}

	public async Task<bool> TryInjectAsync(string nodeId, string itemId)
	{
		if (!CanInject(_registry.FindModelByNodeId(nodeId)) || _queue.Claim(nodeId, itemId) is not { } ticket)
			return false;

		if (await InjectClaimedAsync(nodeId, ticket))
			return true;

		_queue.Restore(ticket);
		return false;
	}

	/// <summary>
	/// Writes a claimed message into the running turn. It stays claimed, with its journal record, until the CLI confirms it; when the turn ends without that
	/// it goes back to the front of the queue and runs as its own turn (FR.12.41).
	/// </summary>
	private async Task<bool> InjectClaimedAsync(string nodeId, TurnTicket ticket)
	{
		var node     = _registry.FindModelByNodeId(nodeId);
		var request  = ticket.Request;
		var injected = false;
		// Nothing goes into a compaction: the message would become part of the summary request instead of the conversation.
		if (node != null && _queue.Running(nodeId) != null && !_queue.IsCompacting(nodeId) && _engines?.IsAlive(nodeId) == true)
		{
			try
			{
				injected = await _engines.For(node).TryInjectAsync(node, request.TextIntoTurn ?? request.Text, new InjectionCallbacks(
					// Not on the process's reader: what waits for the message goes on from here.
					Confirmed: () => _ = Task.Run(() => _queue.Cancel(ticket, new TurnStopModel(TurnStopReason.Injected))),
					Unconfirmed: () => SendAgain(node, ticket)));
			}
			catch (Exception ex)
			{
				_log.Warning(ex, "Injecting into the running turn of node {NodeId} failed", nodeId);
			}
		}

		if (!injected)
			return false;

		// A typed message is in the transcript since it was sent; a second USER entry would repeat it.
		if (request.HasUserEntry)
			Write(node!, Constants.SessionFile.RoleSystem, string.Format(Constants.Stop.SentNowFormat, ticket.FirstLine));
		else
			Write(node!, Constants.SessionFile.RoleUser, request.Text + Constants.Stop.SentDuringTurnSuffix);
		request.OnStarted?.Invoke(); // its Focus items count as answered now
		return true;
	}

	/// <summary>The turn ended without confirming the message: nothing says it was read, so it runs as its own turn. After a Stop it is listed as not sent instead.</summary>
	private void SendAgain(SessionNodeModel node, TurnTicket ticket)
	{
		if (ticket.Stop != null)
			return;

		_log.Warning("Node {NodeId}: a message written into the running turn was not confirmed; it is sent again", node.NodeId);
		Write(node, Constants.SessionFile.RoleSystem, string.Format(Constants.Stop.SentNowUnconfirmedFormat, ticket.FirstLine));
		ticket.WasReturned = true;
		_queue.RestoreFirst(ticket);
	}

	public bool Deliver(string nodeId, string itemId) =>
		_held != null && _held.Value.GetHeld(nodeId).Any(s => s.ScheduleId == itemId) && _held.Value.DeliverHeld(nodeId);

	public bool Discard(string nodeId, string itemId) => _held != null && _held.Value.Discard(nodeId, itemId);
}
