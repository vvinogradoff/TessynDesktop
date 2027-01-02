using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Models;
using Serilog;

namespace TessynDesktop.Services;

/// <summary>
/// Polls every 30 s; fires any schedule whose <c>FireAtUtc</c> has passed.
/// Cron schedules re-arm immediately after firing by advancing <c>FireAtUtc</c>.
/// Missed-fire handling (default: FireOnce) runs once on <see cref="Start"/>.
/// A row leaves the list (or is advanced) before its turn runs; a failed run puts it back with its retry state (FR.14.17).
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class SchedulerService : ISchedulerService, IHeldDeliveries
{
	private static readonly ILogger _log = Log.ForContext<SchedulerService>();
	private const int PollIntervalMs = 30_000;

	private readonly IAppSettingsService    _appSettings;
	private readonly ISessionTurnService    _turnService;
	private readonly ISessionRegistry       _registry;
	private readonly ITurnOptionsResolver?  _options;
	private readonly ISessionTurnQueue?     _queue;
	private readonly ScheduleAlertService?  _alerts;
	private readonly ITurnJournal?          _journal;
	private readonly TimeProvider           _time;

	// The order of the runs of each schedule, so that a late end of an older run never overwrites the state of a newer one. Memory only, guarded by _lock.
	private long _sequence;
	private readonly Dictionary<string, long> _latestStarted = new(StringComparer.Ordinal);
	private readonly Dictionary<string, long> _latestEnded = new(StringComparer.Ordinal);

	// FR.12.39: held items already queued as a turn but not started; they stay in the settings until it starts. Guarded by _lock.
	private readonly HashSet<string> _claimed = new(StringComparer.Ordinal);

	private Timer? _timer;
	// No private lock: Settings.Schedules is part of the settings graph that Save() serializes under
	// IAppSettingsService.SyncRoot, so every access must use that same lock (ISSUE.008 class).
	private object _lock => _appSettings.SyncRoot;

	// FR.15.22: the blocks of each pending Mailbox Delivery, keyed by its ScheduleId, in arrival order. Memory only (guarded by _lock):
	// after a daemon restart a pending delivery has no entry and its persisted prompt counts as one block.
	private readonly Dictionary<string, List<MailboxBlock>> _pendingBlocks = new();

	public event EventHandler? ScheduleChanged;

	public event EventHandler<ScheduledRunEndedEventArgs>? ScheduledRunEnded;

	public SchedulerService(
		IAppSettingsService appSettings,
		ISessionTurnService turnService,
		ISessionRegistry registry,
		ITurnOptionsResolver? options = null,
		ISessionTurnQueue? queue = null,
		ScheduleAlertService? alerts = null,
		ITurnJournal? journal = null,
		TimeProvider? time = null)
	{
		_alerts        = alerts;
		_journal       = journal;
		_time          = time ?? TimeProvider.System;
		_queue         = queue ?? (turnService as SessionTurnService)?.Queue;
		if (_queue != null)
			_queue.HoldReleaseRequested += OnHoldReleaseRequested;
		_appSettings   = appSettings;
		_turnService   = turnService;
		_registry      = registry;
		_options       = options;
	}

	public void Start()
	{
		HandleMissedFires();
		_timer = new Timer(_ => PollSafe(), null, 0, PollIntervalMs);
		_log.Information("SchedulerService started. Active schedules: {Count}", _appSettings.Settings.Schedules.Count);
	}

	public void Stop()
	{
		_timer?.Dispose();
		_timer = null;
	}

	public void AddSchedule(ScheduleModel schedule)
	{
		// For cron, compute the first FireAtUtc from 'now'.
		if (schedule.Kind == ScheduleKind.Cron && schedule.FireAtUtc == null)
		{
			// An invalid expression throws ArgumentException to the caller and nothing is added. An expression that
			// is valid but never matches within the scan window is stored parked (FireAtUtc null: never due).
			var first = CronHelper.TryGetNextOccurrence(schedule.CronExpression!, _time.GetUtcNow());
			schedule.FireAtUtc = first;
		}

		lock (_lock)
			_appSettings.Settings.Schedules.Add(schedule);
		_appSettings.Save();

		_log.Information("Schedule added: {Id} kind={Kind} target={Target} fireAt={At}",
			schedule.ScheduleId, schedule.Kind, schedule.TargetNodeId, schedule.FireAtUtc);
		ScheduleChanged?.Invoke(this, EventArgs.Empty);
		if (schedule.Kind == ScheduleKind.Cron && schedule.FireAtUtc == null)
			_alerts?.RaiseUnusableCron(schedule, invalid: false);
	}

	/// <summary>Posts a note about a scheduled turn to the target's supervisor through the mailbox; nothing for a top-level session or for a mailbox delivery itself (no loop).</summary>
	private void NotifySupervisor(ScheduleModel schedule, SessionNodeModel targetNode, string text)
	{
		if (schedule.IsMailboxDelivery || string.IsNullOrEmpty(targetNode.SupervisorNodeId))
			return;

		try { AddOrMergeMailboxDelivery(targetNode.SupervisorNodeId, targetNode.Name, text); }
		catch (Exception ex) { _log.Warning(ex, "SchedulerService: could not notify the supervisor of {NodeId}", targetNode.NodeId); }
	}

	public void AddOrMergeMailboxDelivery(string supervisorNodeId, string workerName, string resultText) =>
		AddOrMergeBlock(
			supervisorNodeId,
			$"{Constants.Agent.WorkerFinishedPrefix} {workerName}\n{resultText}",
			workerName,
			string.Format(Constants.Agent.MailboxSingleNoteFormat, workerName),
			workerName);

	public void AddOrMergeResumedMailboxDelivery(string supervisorNodeId, string workerName, string resultText) =>
		AddOrMergeBlock(
			supervisorNodeId,
			$"{Constants.Agent.WorkerFinishedPrefix} {workerName}\n{resultText}",
			workerName,
			string.Format(Constants.Agent.MailboxResumedNoteFormat, workerName),
			workerName);

	public void AddOrMergeElevatedRunDelivery(string targetNodeId, string runId, string outcomeText) =>
		AddOrMergeBlock(
			targetNodeId,
			outcomeText,
			string.Format(Constants.ElevatedRuns.MailboxNoteFormat, runId),
			string.Format(Constants.ElevatedRuns.MailboxNoteFormat, runId),
			string.Format(Constants.Agent.ElevatedRunSpillNameFormat, runId));

	/// <summary>
	/// The mailbox delivery of FR.15.12: appends <paramref name="block"/> to the target's pending delivery (a worker result or the outcome of an elevated run,
	/// FR.15.19) when there is one, otherwise adds a new delay-0 delivery with <paramref name="singleNote"/>. A merged delivery above
	/// <see cref="Constants.Agent.MailboxBudgetChars"/> files its oldest blocks under the target's working directory (FR.15.22);
	/// <paramref name="spillName"/> names the block's file.
	/// </summary>
	private void AddOrMergeBlock(string supervisorNodeId, string block, string workerName, string singleNote, string spillName)
	{
		ScheduleModel schedule;
		// Resolved outside the settings lock: the registry has its own synchronization.
		var workingDirectory = _registry.FindModelByNodeId(supervisorNodeId)?.WorkingDirectory;

		// The merge and Poll/FireScheduleAsync's removal both run under _lock, so a result either lands in a
		// delivery that has not been claimed yet or finds none and starts a new one — never lost, never twice.
		lock (_lock)
		{
			var pending = _appSettings.Settings.Schedules.FirstOrDefault(
				s => s.IsMailboxDelivery && s.TargetNodeId == supervisorNodeId && !_claimed.Contains(s.ScheduleId));
			PruneStaleBlocks();
			if (pending != null)
			{
				if (!_pendingBlocks.TryGetValue(pending.ScheduleId, out var blocks))
				{
					// Restored after a restart: the persisted prompt counts as one block.
					blocks = [new MailboxBlock(pending.Note, pending.Prompt, Filed: false)];
					_pendingBlocks[pending.ScheduleId] = blocks;
				}
				blocks.Add(new MailboxBlock(spillName, block, Filed: false));
				pending.Prompt = JoinWithinBudget(blocks, workingDirectory);
				pending.Note   = BuildMergedNote(pending.Note, workerName);
				schedule = pending;
			}
			else
			{
				schedule = new ScheduleModel
				{
					ScheduleId        = Guid.NewGuid().ToString("N")[..8],
					TargetNodeId      = supervisorNodeId,
					Prompt            = block,
					Note              = singleNote,
					Kind              = ScheduleKind.Delay,
					FireAtUtc         = _time.GetUtcNow(),
					IsMailboxDelivery = true,
				};
				_appSettings.Settings.Schedules.Add(schedule);
				_pendingBlocks[schedule.ScheduleId] = [new MailboxBlock(spillName, block, Filed: false)];
			}
		}
		_appSettings.Save();

		_log.Information("Mailbox delivery {Id} for supervisor {Target}: {Note}",
			schedule.ScheduleId, supervisorNodeId, schedule.Note);
		ScheduleChanged?.Invoke(this, EventArgs.Empty);
	}

	/// <summary>
	/// The prompt of a merged delivery (FR.15.22): the blocks joined by a blank line in arrival order. While the joined text exceeds
	/// <see cref="Constants.Agent.MailboxBudgetChars"/>, older blocks (oldest first, never the newest) longer than
	/// <see cref="Constants.Agent.MailboxSpillHeadChars"/> are filed and replaced by their head and marker. A failed write keeps the block inline.
	/// Caller holds <see cref="_lock"/>.
	/// </summary>
	private static string JoinWithinBudget(List<MailboxBlock> blocks, string? workingDirectory)
	{
		var length = JoinedLength(blocks);
		for (var i = 0; i < blocks.Count - 1 && length > Constants.Agent.MailboxBudgetChars; i++)
		{
			var b = blocks[i];
			if (b.Filed || b.Text.Length <= Constants.Agent.MailboxSpillHeadChars)
				continue;
			if (!OrchestrationResultSpill.TrySpill(workingDirectory, b.Name, b.Text, Constants.Agent.MailboxSpillHeadChars, out var inline, out _))
				continue;

			length   += inline.Length - b.Text.Length;
			blocks[i] = b with { Text = inline, Filed = true };
		}
		return string.Join("\n\n", blocks.Select(b => b.Text));
	}

	private static int JoinedLength(List<MailboxBlock> blocks) =>
		blocks.Sum(b => b.Text.Length) + Math.Max(0, blocks.Count - 1) * 2;

	/// <summary>Drops the block lists of deliveries that are no longer pending (fired or cancelled). Caller holds <see cref="_lock"/>.</summary>
	private void PruneStaleBlocks()
	{
		if (_pendingBlocks.Count == 0)
			return;
		var pendingIds = _appSettings.Settings.Schedules.Where(s => s.IsMailboxDelivery).Select(s => s.ScheduleId).ToHashSet();
		foreach (var id in _pendingBlocks.Keys.Where(id => !pendingIds.Contains(id)).ToList())
			_pendingBlocks.Remove(id);
	}

	/// <summary>One block of a pending Mailbox Delivery (FR.15.22): its file-name part, its inline text, and whether it was filed.</summary>
	private sealed record MailboxBlock(string Name, string Text, bool Filed);

	public bool RemoveSchedule(string scheduleId)
	{
		ScheduleModel? found;
		lock (_lock)
		{
			found = _appSettings.Settings.Schedules.FirstOrDefault(s => s.ScheduleId == scheduleId);
			if (found == null)
				return false;
			_appSettings.Settings.Schedules.Remove(found);
			_pendingBlocks.Remove(scheduleId);
		}
		_appSettings.Save();
		_log.Information("Schedule cancelled: {Id}", scheduleId);
		ScheduleChanged?.Invoke(this, EventArgs.Empty);
		if (found.LastResult == ScheduleRunResult.Failed)
			_alerts?.CloseCancelled(found);
		return true;
	}

	public IReadOnlyList<ScheduleModel> GetSchedules(string? targetNodeId = null)
	{
		lock (_lock)
		{
			var list = _appSettings.Settings.Schedules.AsEnumerable();
			if (targetNodeId != null)
				list = list.Where(s => s.TargetNodeId == targetNodeId);
			return list.ToList();
		}
	}

	// ── Private ───────────────────────────────────────────────────────────────

	private void HandleMissedFires()
	{
		var now = _time.GetUtcNow();
		List<ScheduleModel> missed;
		lock (_lock)
			missed = _appSettings.Settings.Schedules
				.Where(s => s.NextDueUtc() <= now)
				.ToList();

		foreach (var s in missed)
		{
			try
			{
				// FR.12.39: what a session on hold is due for stays, whatever its missed-fire policy.
				if (s.Kind != ScheduleKind.Cron && IsHeld(s.TargetNodeId))
					continue;

				switch (s.MissedFirePolicy)
				{
					case MissedFirePolicy.Skip:
						if (s.Kind == ScheduleKind.Cron)
						{
							// Advance to next future occurrence without firing; a waiting retry stays.
							var alerts = new List<Action>();
							lock (_lock)
							{
								if (s.FireAtUtc <= now)
									AdvanceCron(s, now, alerts);
							}
							Run(alerts);
							_log.Information("Missed cron fire skipped: {Id} → {At}", s.ScheduleId, s.FireAtUtc);
						}
						else if (s.FailedAttempts == 0) // FR.14.17: a waiting retry is not a missed fire
						{
							lock (_lock)
								_appSettings.Settings.Schedules.Remove(s);
							_log.Information("Missed one-shot fire skipped and removed: {Id}", s.ScheduleId);
						}
						break;

					default: // FireOnce
						_log.Information("Firing missed schedule on startup: {Id}", s.ScheduleId);
						_ = FireScheduleAsync(s);
						break;
				}
			}
			catch (Exception ex)
			{
				// One bad persisted schedule must not abort startup or the handling of the others.
				_log.Error(ex, "SchedulerService: could not handle missed fire of schedule {Id}", s.ScheduleId);
			}
		}

		_appSettings.Save();
	}

	/// <summary>
	/// Moves a cron schedule to its next occurrence after <paramref name="now"/>. An unusable expression removes it, one that never matches again parks it; both are
	/// announced by the actions added to <paramref name="alerts"/>, which the caller runs outside the lock. Caller holds <see cref="_lock"/>.
	/// </summary>
	private void AdvanceCron(ScheduleModel schedule, DateTimeOffset now, List<Action> alerts)
	{
		var (invalid, next) = TryGetNextCronOccurrence(schedule, now);
		schedule.FireAtUtc = next; // null parks a schedule that never matches again
		if (invalid)
		{
			schedule.IsEnded = true; // unusable expression: drop it so it is not retried on every poll
			_appSettings.Settings.Schedules.Remove(schedule);
		}
		if (next == null)
			alerts.Add(() => _alerts?.RaiseUnusableCron(schedule, invalid));
	}

	private static void Run(List<Action> actions)
	{
		foreach (var action in actions)
			action();
	}

	/// <summary>
	/// The next occurrence of a cron schedule. <c>Invalid</c> is true (and logged) when the expression cannot be
	/// evaluated: such a schedule can never fire correctly, so callers drop it instead of retrying forever.
	/// A valid expression with no match inside the scan window yields <c>Next == null</c> and is NOT invalid.
	/// </summary>
	private (bool Invalid, DateTimeOffset? Next) TryGetNextCronOccurrence(ScheduleModel schedule, DateTimeOffset after)
	{
		try
		{
			var next = CronHelper.TryGetNextOccurrence(schedule.CronExpression!, after);
			if (next == null)
				_log.Warning("Schedule {Id}: cron expression '{Cron}' has no occurrence within {Years} years → parked",
					schedule.ScheduleId, schedule.CronExpression, CronHelper.ScanYears);
			return (false, next);
		}
		catch (Exception ex)
		{
			_log.Error(ex, "Schedule {Id}: cron expression '{Cron}' is not usable → removing the schedule",
				schedule.ScheduleId, schedule.CronExpression);
			return (true, null);
		}
	}

	private static readonly Regex _singleNote = new(
		"^Worker '(?<name>.*)' result( \\(resumed after a restart\\))?$", RegexOptions.Singleline | RegexOptions.Compiled);
	private static readonly Regex _mergedNote = new(
		@"^Worker results \((?<n>\d+)\): (?<names>.*)$", RegexOptions.Singleline | RegexOptions.Compiled);

	/// <summary>The note of two deliveries merged into one, <paramref name="first"/> ahead of <paramref name="second"/>.</summary>
	private static string CombineNotes(string first, string second)
	{
		var a = ParseNote(first);
		var b = ParseNote(second);
		return string.Format(Constants.Agent.MailboxMergedNoteFormat, a.Count + b.Count, $"{a.Names}, {b.Names}");
	}

	private static (int Count, string Names) ParseNote(string note)
	{
		var merged = _mergedNote.Match(note);
		if (merged.Success)
			return (int.Parse(merged.Groups["n"].Value), merged.Groups["names"].Value);

		var single = _singleNote.Match(note);
		return (1, single.Success ? single.Groups["name"].Value : note);
	}

	/// <summary>Builds the note of a mailbox delivery after one more worker result was merged into it (FR.15.12).</summary>
	private static string BuildMergedNote(string currentNote, string workerName)
	{
		var merged = _mergedNote.Match(currentNote);
		if (merged.Success)
			return string.Format(Constants.Agent.MailboxMergedNoteFormat,
				int.Parse(merged.Groups["n"].Value) + 1, $"{merged.Groups["names"].Value}, {workerName}");

		var single = _singleNote.Match(currentNote);
		var first  = single.Success ? single.Groups["name"].Value : currentNote;
		return string.Format(Constants.Agent.MailboxMergedNoteFormat, 2, $"{first}, {workerName}");
	}

	/// <summary>Timer entry point: an exception escaping a thread-pool timer callback would take the whole process down.</summary>
	private void PollSafe()
	{
		try { Poll(); }
		catch (Exception ex) { _log.Error(ex, "SchedulerService: poll failed; will retry on the next tick"); }
	}

	internal void Poll()
	{
		RemoveOrphans();

		var now = _time.GetUtcNow();
		List<ScheduleModel> due;
		lock (_lock)
			due = _appSettings.Settings.Schedules
				.Where(s => s.NextDueUtc() <= now)
				// FR.14.9, FR.15.12: a Mailbox Delivery stays pending while its target has a turn in progress,
				// so results that keep arriving merge into it instead of each queueing on the turn lock.
				.Where(s => !(s.IsMailboxDelivery && _turnService.GetTurnLock(s.TargetNodeId).CurrentCount == 0))
				.Where(s => !_claimed.Contains(s.ScheduleId) && (s.Kind == ScheduleKind.Cron || !IsHeld(s.TargetNodeId)))
				.ToList();

		foreach (var s in due)
			_ = FireScheduleAsync(s);
	}

	/// <summary>FR.14.18: removes the schedules whose session is gone, whether they are due or not, with one notification. Never before the tree is loaded.</summary>
	private void RemoveOrphans()
	{
		if (!_registry.IsLoaded)
			return;

		List<ScheduleModel> orphans;
		lock (_lock)
		{
			orphans = _appSettings.Settings.Schedules
				.Where(s => !_claimed.Contains(s.ScheduleId) && _registry.FindModelByNodeId(s.TargetNodeId) == null)
				.ToList();
			if (orphans.Count == 0)
				return;

			foreach (var s in orphans)
			{
				_appSettings.Settings.Schedules.Remove(s);
				_pendingBlocks.Remove(s.ScheduleId);
				_log.Warning("Schedule {Id}: target node {Target} not found — removing", s.ScheduleId, s.TargetNodeId);
			}
			_appSettings.Save();
		}

		_alerts?.NotifyOrphans(orphans);
		ScheduleChanged?.Invoke(this, EventArgs.Empty);
	}

	/// <summary>The prompt of a fired schedule: prefixed with the note if there is one.</summary>
	private static string ComposePrompt(ScheduleModel schedule) =>
		string.IsNullOrEmpty(schedule.Note)
			? schedule.Prompt
			: $"{Constants.Agent.ScheduledTurnSystemPrefix} {schedule.Note}\n{schedule.Prompt}";

	/// <summary>The prompt of a run: after a failed one it starts with the retry line (FR.14.17), which is never stored in the schedule.</summary>
	private static string ComposeRunPrompt(ScheduleModel schedule)
	{
		if (schedule.FailedAttempts == 0)
			return ComposePrompt(schedule);

		var due = (schedule.RetryDueUtc ?? schedule.FireAtUtc)?.UtcDateTime
			.ToString(Constants.Schedules.DisplayTimeFormat, System.Globalization.CultureInfo.InvariantCulture);
		var error = schedule.LastError ?? Constants.Schedules.UnknownError;
		if (!error.EndsWith('.'))
			error += ".";
		return string.Format(Constants.Schedules.RetryPromptLineFormat, due, error) + "\n" + ComposePrompt(schedule);
	}

	// ── Hold after Stop (FR.12.39) ────────────────────────────────────────────

	private bool IsHeld(string nodeId) => _registry.FindModelByNodeId(nodeId)?.HeldSinceUtc != null;

	/// <summary>Advances a cron schedule past a fire that fell due during a hold. Caller holds <see cref="_lock"/>.</summary>
	private void SkipHeldCronFire(ScheduleModel schedule, DateTimeOffset now, List<Action> alerts)
	{
		AdvanceCron(schedule, now, alerts);
		_appSettings.Save();
		_log.Information("Cron schedule {Id}: fire skipped, session {Node} is on hold; re-armed for {At}", schedule.ScheduleId, schedule.TargetNodeId, schedule.FireAtUtc);
	}

	public IReadOnlyList<ScheduleModel> GetHeld(string nodeId)
	{
		if (!IsHeld(nodeId))
			return [];

		lock (_lock)
			return DueOneShotsLocked(nodeId);
	}

	private List<ScheduleModel> DueOneShotsLocked(string nodeId)
	{
		var now = _time.GetUtcNow();
		return _appSettings.Settings.Schedules
			.Where(s => s.TargetNodeId == nodeId && s.Kind != ScheduleKind.Cron && s.NextDueUtc() <= now && !_claimed.Contains(s.ScheduleId))
			.OrderBy(s => s.FireAtUtc)
			.ToList();
	}

	public bool Discard(string nodeId, string scheduleId)
	{
		if (GetHeld(nodeId).All(s => s.ScheduleId != scheduleId) || !RemoveSchedule(scheduleId))
			return false;

		_queue?.NotifyChanged(nodeId);
		return true;
	}

	private void OnHoldReleaseRequested(string nodeId)
	{
		if (IsHeld(nodeId))
			DeliverHeld(nodeId);
	}

	public bool DeliverHeld(string nodeId)
	{
		var node = _registry.FindModelByNodeId(nodeId);
		if (node == null)
			return false;

		List<ScheduleModel> held;
		var runs = new List<ScheduledRun>();
		TurnTicket? ticket = null;
		string prompt = string.Empty;
		lock (_lock)
		{
			node.HeldSinceUtc = null;
			held = DueOneShotsLocked(nodeId);
			if (held.Count > 0)
			{
				foreach (var schedule in held)
				{
					_claimed.Add(schedule.ScheduleId);
					runs.Add(StartRunLocked(schedule, schedule.FireAtUtc));
				}

				// Merged as FR.15.12 merges deliveries, within the same budget (FR.15.22).
				var blocks = held.Select(s => new MailboxBlock($"held-{s.ScheduleId}", ComposeRunPrompt(s), Filed: false)).ToList();
				prompt = JoinWithinBudget(blocks, node.WorkingDirectory);

				var mailbox = held.Any(s => s.IsMailboxDelivery);
				var ids     = held.Select(s => s.ScheduleId).ToList();
				ticket = _queue?.Enqueue(new TurnQueueRequest(nodeId,
					mailbox ? TurnQueueKind.WorkerResults : TurnQueueKind.Schedule,
					mailbox ? Constants.Stop.LabelWorkerResults : Constants.Stop.LabelSchedule,
					prompt,
					OnStarted: () => CompleteHeld(ids),
					OnCancelled: reason =>
					{
						if (reason == TurnStopReason.Removed)
							CompleteHeld(ids);
						else
							Unclaim(ids);
					},
					IsHeldDelivery: true), atFront: true);
			}
		}

		_appSettings.Save();
		_queue?.NotifyChanged(nodeId);
		ScheduleChanged?.Invoke(this, EventArgs.Empty);

		if (held.Count > 0)
			_ = Task.Run(() => RunHeldAsync(node, held, runs, prompt, ticket));
		return true;
	}

	private async Task RunHeldAsync(SessionNodeModel node, List<ScheduleModel> held, List<ScheduledRun> runs, string prompt, TurnTicket? ticket)
	{
		var mailbox = held.FirstOrDefault(s => s.IsMailboxDelivery);
		var first   = mailbox ?? held[0];
		var origin = new TurnOriginModel
		{
			Kind           = mailbox == null ? TurnJournalKind.Schedule
				: mailbox.Note.StartsWith(Constants.Agent.ElevatedRunNotePrefix, StringComparison.Ordinal) && held.Count == 1 ? TurnJournalKind.ElevatedOutcome
				: TurnJournalKind.MailboxDelivery,
			ComposedPrompt = prompt,
			Note           = first.Note,
			Schedules      = [.. held.Select(s => s.Copy())],
		};

		using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(Constants.Agent.ScheduledTurnTimeoutMs), _time);
		using var scope = TurnQueueScope.Enter(new TurnQueueHints(ticket));
		TurnResultModel? result = null;
		Exception? failure = null;
		try
		{
			var options = held.Count == 1 ? await ResolvePicksAsync(first, node) : null;
			result = await _turnService.RunTurnAsync(node, prompt, TurnSource.Scheduled, options, cts.Token, origin);
		}
		catch (Exception ex)
		{
			failure = ex;
			_log.Warning(ex, "SchedulerService: delivering the held items of node {NodeId} failed", node.NodeId);
		}
		finally
		{
			if (ticket != null)
				_queue!.Finish(ticket);
			// Not started (cancelled or failed before it began): the items stay held, nothing is lost.
			if (ticket is { HasStarted: false })
				Unclaim(held.Select(s => s.ScheduleId));
			else if (ticket == null)
				CompleteHeld(held.Select(s => s.ScheduleId).ToList());
		}

		// Items that never started stay held and have no outcome; a started turn (or one the user removed) has one for each of them.
		if (ticket is { HasStarted: false } && ticket.Stop?.Reason != TurnStopReason.Removed)
			return;

		var outcome = Decide(result, failure, cts.IsCancellationRequested, ticket);
		foreach (var run in runs)
			CompleteRun(run, outcome, failure?.Message ?? result?.ErrorMessage, result?.Refused == true, node);
	}

	/// <summary>The merged turn started (or the user removed it): its items are delivered and leave the settings.</summary>
	private void CompleteHeld(IReadOnlyList<string> scheduleIds)
	{
		lock (_lock)
		{
			foreach (var id in scheduleIds)
			{
				_appSettings.Settings.Schedules.RemoveAll(s => s.ScheduleId == id);
				_pendingBlocks.Remove(id);
				_claimed.Remove(id);
			}
		}

		_appSettings.Save();
		ScheduleChanged?.Invoke(this, EventArgs.Empty);
	}

	private void Unclaim(IEnumerable<string> scheduleIds)
	{
		lock (_lock)
		{
			foreach (var id in scheduleIds)
				_claimed.Remove(id);
		}
	}

	/// <summary>
	/// The per-turn options of the picks stored with the schedule, or null when it has none (every schedule stored before the picks existed, mailbox
	/// deliveries, agent schedules) so the turn runs exactly as before. Only what was picked is sent. When a pick no longer resolves (the profile
	/// was deleted, the model left the catalog) the turn still runs on the session's own settings and the supervisor is told, rather than the message being lost.
	/// </summary>
	private async Task<TurnOptionsModel?> ResolvePicksAsync(ScheduleModel schedule, SessionNodeModel targetNode)
	{
		if (_options == null || (schedule.ProfileId == null && schedule.ModelId == null && schedule.Effort == null))
			return null;

		var picks = new JsonObject();
		if (schedule.ModelId != null)   picks["modelId"]   = schedule.ModelId;
		if (schedule.Effort != null)    picks["effort"]    = schedule.Effort;
		if (schedule.ProfileId != null) picks["profileId"] = schedule.ProfileId;

		try
		{
			return await _options.ResolveAsync(picks);
		}
		catch (TdcpInvalidParamsException ex)
		{
			_log.Warning(ex, "Schedule {Id}: the picked profile/model/effort no longer resolves; the turn runs on the session's own settings", schedule.ScheduleId);
			NotifySupervisor(schedule, targetNode, $"Scheduled turn ran on the session's own settings: {ex.Message}.");
			return null;
		}
		catch (Exception ex)
		{
			// The one-shot schedule is already removed: a failure while resolving must never lose the message.
			_log.Warning(ex, "Schedule {Id}: resolving the picked profile/model/effort failed; the turn runs on the session's own settings", schedule.ScheduleId);
			NotifySupervisor(schedule, targetNode, "Scheduled turn ran on the session's own settings: the picked profile, model or effort could not be read.");
			return null;
		}
	}

	private async Task FireScheduleAsync(ScheduleModel schedule)
	{
		// Resolve target node via the registry (thread-safe, no UI dispatch needed).
		var targetNode = _registry.FindModelByNodeId(schedule.TargetNodeId);

		if (targetNode == null)
		{
			RemoveOrphans();
			return;
		}

		var alerts = new List<Action>();
		var claimed = ClaimFire(schedule, targetNode, alerts);
		if (claimed == null)
		{
			Run(alerts);
			return;
		}
		var (run, prompt, snapshot, ticket) = claimed;
		try
		{
			_appSettings.Save();
			ScheduleChanged?.Invoke(this, EventArgs.Empty);
		}
		catch (Exception ex)
		{
			// The schedule is already advanced/removed in memory; a failed save or a throwing subscriber must
			// not turn this fire-and-forget task into an unobserved fault or skip the turn.
			_log.Warning(ex, "SchedulerService: persisting/announcing schedule {Id} failed", schedule.ScheduleId);
		}
		Run(alerts);

		// FR.36.2: the delivery row is gone before the turn runs, so the record keeps the composed prompt, the note and the schedule itself.
		var origin = new TurnOriginModel
		{
			Kind           = !schedule.IsMailboxDelivery ? TurnJournalKind.Schedule
				: schedule.Note.StartsWith(Constants.Agent.ElevatedRunNotePrefix, StringComparison.Ordinal) ? TurnJournalKind.ElevatedOutcome
				: TurnJournalKind.MailboxDelivery,
			ComposedPrompt = prompt,
			Note           = schedule.Note,
			Schedules      = [snapshot],
		};

		using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(Constants.Agent.ScheduledTurnTimeoutMs), _time);
		using var scope = TurnQueueScope.Enter(new TurnQueueHints(ticket));
		TurnResultModel? result = null;
		Exception? failure = null;
		try
		{
			// A14: a delayed send keeps the profile, model and effort the user picked when scheduling it, through the path an interactive send uses.
			var options = await ResolvePicksAsync(schedule, targetNode);
			result = options == null
				? await _turnService.RunTurnAsync(targetNode, prompt, TurnSource.Scheduled, options: null, cts.Token, origin)
				: await _turnService.RunTurnAsync(targetNode, prompt, TurnSource.Scheduled, options, cts.Token, origin);

			if (result is { Refused: false, Note: not null })
				NotifySupervisor(schedule, targetNode, $"Scheduled turn ran on the Default profile: {result.Note}.");
		}
		catch (Exception ex)
		{
			failure = ex;
			_log.Warning(ex, "SchedulerService: turn failed for schedule {Id}", schedule.ScheduleId);
		}
		finally
		{
			if (ticket != null)
				_queue!.Finish(ticket);
		}

		CompleteRun(run, Decide(result, failure, cts.IsCancellationRequested, ticket), failure?.Message ?? result?.ErrorMessage,
			result?.Refused == true, targetNode);
	}

	/// <summary>
	/// Takes a due schedule off the list, or advances it, before its turn runs, so that a slow turn cannot fire twice. Null when nothing is to run. What is to be
	/// raised is added to <paramref name="alerts"/> and run by the caller outside the lock.
	/// </summary>
	private ClaimedFire? ClaimFire(ScheduleModel schedule, SessionNodeModel targetNode, List<Action> alerts)
	{
		lock (_lock)
		{
			var now      = _time.GetUtcNow();
			var isCron   = schedule.Kind == ScheduleKind.Cron;
			var regular  = isCron && !schedule.IsEnded && schedule.FireAtUtc <= now;
			if (isCron && !regular && !(schedule.RetryAtUtc <= now))
				return null;

			// FR.12.39: nothing of a session on hold fires; a regular cron fire is skipped and the schedule re-arms, a retry waits.
			if (targetNode.HeldSinceUtc != null)
			{
				if (regular)
					SkipHeldCronFire(schedule, now, alerts);
				return null;
			}

			_log.Information("Firing schedule {Id} → node {Target}", schedule.ScheduleId, schedule.TargetNodeId);

			// A mailbox delivery already claimed by another fire must not be delivered twice.
			if (!isCron && !_appSettings.Settings.Schedules.Remove(schedule) && schedule.IsMailboxDelivery)
				return null;

			var prompt = ComposeRunPrompt(schedule);
			var due = !isCron || regular ? schedule.FireAtUtc : schedule.RetryDueUtc;

			// Retries don't count as runs; a regular run replaces a waiting retry and counts as the next attempt.
			if (regular || (!isCron && schedule.FailedAttempts == 0))
				schedule.FireCount++;
			schedule.RetryAtUtc = null;

			if (regular)
			{
				if (schedule.IsExplicitLimit && schedule.MaxFires > 0 && schedule.FireCount >= schedule.MaxFires)
				{
					schedule.IsEnded = true;
					schedule.FireAtUtc = null;
					_appSettings.Settings.Schedules.Remove(schedule);
					alerts.Add(() => _alerts?.RaiseLimitReached(schedule));
				}
				else
				{
					if (!schedule.IsExplicitLimit && Constants.Schedules.ReviewMarks.Contains(schedule.FireCount))
						alerts.Add(() => _alerts?.RaiseReview(schedule));
					AdvanceCron(schedule, now, alerts);
				}
			}
			else if (isCron && schedule.IsEnded)
				_appSettings.Settings.Schedules.Remove(schedule);

			var run = StartRunLocked(schedule, due);
			if (schedule.IsMailboxDelivery)
				_pendingBlocks.Remove(schedule.ScheduleId);
			schedule.RetryDueUtc = due;
			var snapshot = schedule.Copy();

			// The fired turn takes its queue place with the hold check, so a Stop from here on finds it (FR.12.38 step 4).
			var ticket = _queue?.Enqueue(new TurnQueueRequest(targetNode.NodeId,
				schedule.IsMailboxDelivery ? TurnQueueKind.WorkerResults : TurnQueueKind.Schedule,
				schedule.IsMailboxDelivery ? Constants.Stop.LabelWorkerResults : Constants.Stop.LabelSchedule,
				prompt, JoinsRunningTurn: schedule.IsMailboxDelivery));
			return new ClaimedFire(run, prompt, snapshot, ticket);
		}
	}

	// ── The end of a run (FR.14.17) ───────────────────────────────────────────

	/// <summary>
	/// How a run ended. A Stop wins over the error it causes; a message written into the running turn was delivered. The time limit ends a run for good only when
	/// its turn had started (it may have done an hour of work); one that ran out while still waiting in the queue is retried.
	/// </summary>
	private static ScheduledRunOutcome Decide(TurnResultModel? result, Exception? failure, bool timedOut, TurnTicket? ticket)
	{
		var stop = result?.Stopped ?? ticket?.Stop;
		if (stop != null && stop.Reason != TurnStopReason.Injected)
			return ScheduledRunOutcome.Stopped;
		if (failure == null && result is not { IsError: true })
			return ScheduledRunOutcome.Completed;
		return timedOut && ticket is not { HasStarted: false } ? ScheduledRunOutcome.TimedOut : ScheduledRunOutcome.Failed;
	}

	/// <summary>Numbers a run of a schedule and keeps what putting it back needs. Caller holds <see cref="_lock"/>.</summary>
	private ScheduledRun StartRunLocked(ScheduleModel schedule, DateTimeOffset? due)
	{
		var sequence = ++_sequence;
		_latestStarted[schedule.ScheduleId] = sequence;
		var blocks = _pendingBlocks.TryGetValue(schedule.ScheduleId, out var pending) ? pending.ToList() : null;
		return new ScheduledRun(schedule, sequence, _time.GetUtcNow(), due, blocks);
	}

	/// <summary>Applies the end of a run to its schedule: records it, plans the retry (putting the row back when it left the list) and raises what is due.</summary>
	private void CompleteRun(ScheduledRun run, ScheduledRunOutcome outcome, string? error, bool refused, SessionNodeModel? node)
	{
		var schedule = run.Schedule;

		// A turn that fails because the daemon stops is resumed by the recovery (FR.36): putting it back as well would run it twice.
		if (outcome != ScheduledRunOutcome.Completed && _journal?.IsFrozen == true)
		{
			_log.Information("Schedule {Id}: the run ended while the daemon is stopping; the turn recovery takes it over", schedule.ScheduleId);
			return;
		}

		var after = new List<Action>();
		ScheduledRunOutcome? announce = outcome;
		// Resolved outside the settings lock, as a delivery's working directory is.
		var workingDirectory = _registry.FindModelByNodeId(schedule.TargetNodeId)?.WorkingDirectory;

		lock (_lock)
		{
			if (_latestEnded.GetValueOrDefault(schedule.ScheduleId) > run.Sequence)
			{
				_log.Warning("Schedule {Id}: an older run ended {Outcome} after a newer one; nothing is changed", schedule.ScheduleId, outcome);
				return;
			}
			_latestEnded[schedule.ScheduleId] = run.Sequence;

			var isLatest = _latestStarted.GetValueOrDefault(schedule.ScheduleId) == run.Sequence;
			var inList = _appSettings.Settings.Schedules.Any(s => s.ScheduleId == schedule.ScheduleId);
			// Cancelled while it ran: it must not come back.
			if (schedule.Kind == ScheduleKind.Cron && !schedule.IsEnded && !inList)
				return;

			var now = _time.GetUtcNow();
			switch (outcome)
			{
				case ScheduledRunOutcome.Completed:
					var failedBefore = schedule.LastResult == ScheduleRunResult.Failed;
					schedule.LastRunUtc           = run.StartedUtc;
					schedule.LastResult           = ScheduleRunResult.Ok;
					schedule.LastError            = null;
					schedule.FailedAttempts       = 0;
					schedule.FirstFailureUtc      = null;
					schedule.RetryAtUtc           = null;
					schedule.IsFailureAlertRaised = false;
					schedule.IsRetryingEnded      = false;
					if (failedBefore)
						after.Add(() => _alerts?.CloseRecovered(schedule, run.StartedUtc));
					break;

				case ScheduledRunOutcome.Stopped:
					if (isLatest)
						schedule.RetryAtUtc = null;
					if (schedule.Kind != ScheduleKind.Cron && schedule.FailedAttempts > 0)
						after.Add(() => _alerts?.CloseStopped(schedule));
					break;

				case ScheduledRunOutcome.TimedOut:
					RecordFailure(schedule, run, error);
					if (isLatest)
						schedule.RetryAtUtc = null;
					_log.Warning("Schedule {Id}: the run reached the time limit: {Error}", schedule.ScheduleId, schedule.LastError);
					after.Add(() => _alerts?.RaiseTimedOut(schedule));
					break;

				case ScheduledRunOutcome.Failed:
					RecordFailure(schedule, run, error);
					schedule.FailedAttempts++;
					schedule.FirstFailureUtc ??= now;
					_log.Warning("Schedule {Id} on node {NodeId}: attempt {Attempt} failed{Refused}: {Error}", schedule.ScheduleId, schedule.TargetNodeId,
						schedule.FailedAttempts, refused ? " (refused)" : string.Empty, schedule.LastError);

					// ISSUE.013: a supervisor also learns of a refusal through its mailbox, once per series.
					if (refused && schedule.FailedAttempts == 1 && node != null)
						after.Add(() => NotifySupervisor(schedule, node, $"Scheduled turn was refused: {error}"));

					var next = now + RetryDelay(schedule.FailedAttempts, now - schedule.FirstFailureUtc.Value);
					if (next > schedule.FirstFailureUtc.Value.AddDays(Constants.Schedules.RetryLimitDays))
					{
						announce = null;
						schedule.RetryAtUtc = null;
						if (!schedule.IsRetryingEnded)
						{
							schedule.IsRetryingEnded = true;
							announce = ScheduledRunOutcome.GivenUp;
							after.Add(() => _alerts?.RaiseGivenUp(schedule));
						}
						break;
					}

					if (isLatest)
					{
						schedule.RetryAtUtc = next;
						if (!inList)
							PutBackLocked(schedule, run.Blocks, workingDirectory);
					}
					else
						announce = null; // a newer run is under way and takes the place of the retry

					if (!schedule.IsFailureAlertRaised && (refused || schedule.FailedAttempts >= Constants.Schedules.FailuresBeforeAlert))
					{
						schedule.IsFailureAlertRaised = true;
						var due = schedule.NextDueUtc();
						after.Add(() => _alerts?.RaiseFailure(schedule, refused, due));
					}
					break;
			}

			try { _appSettings.Save(); }
			catch (Exception ex) { _log.Warning(ex, "SchedulerService: persisting schedule {Id} failed", schedule.ScheduleId); }
		}

		Run(after);
		if (announce is { } ended)
			Announce(schedule, ended);
		ScheduleChanged?.Invoke(this, EventArgs.Empty);
	}

	private static void RecordFailure(ScheduleModel schedule, ScheduledRun run, string? error)
	{
		var text = string.IsNullOrWhiteSpace(error) ? Constants.Schedules.UnknownError : error;
		schedule.LastRunUtc  = run.StartedUtc;
		schedule.LastResult  = ScheduleRunResult.Failed;
		schedule.LastError   = text.Length <= Constants.Schedules.ErrorMaxChars ? text : text[..Constants.Schedules.ErrorMaxChars];
		schedule.RetryDueUtc = run.DueUtc;
	}

	private static TimeSpan RetryDelay(int failedAttempts, TimeSpan sinceFirstFailure)
	{
		if (failedAttempts <= Constants.Schedules.FirstRetryMinutes.Length)
			return TimeSpan.FromMinutes(Constants.Schedules.FirstRetryMinutes[failedAttempts - 1]);
		return TimeSpan.FromHours(sinceFirstFailure < TimeSpan.FromHours(Constants.Schedules.HourlyRetryWindowHours)
			? Constants.Schedules.HourlyRetryHours
			: Constants.Schedules.SlowRetryHours);
	}

	/// <summary>
	/// Returns a failed one-shot, delivery or ended cron to the list. A delivery takes the blocks of a newer one that arrived while it ran (FR.15.12), its own
	/// first, so that one row with one retry time remains. Caller holds <see cref="_lock"/>.
	/// </summary>
	private void PutBackLocked(ScheduleModel schedule, List<MailboxBlock>? blocks, string? workingDirectory)
	{
		if (schedule.IsMailboxDelivery)
		{
			blocks ??= [new MailboxBlock(schedule.Note, schedule.Prompt, Filed: false)];
			var newer = _appSettings.Settings.Schedules.FirstOrDefault(
				s => s.IsMailboxDelivery && s.TargetNodeId == schedule.TargetNodeId && !_claimed.Contains(s.ScheduleId));
			if (newer != null)
			{
				if (_pendingBlocks.TryGetValue(newer.ScheduleId, out var newerBlocks))
					blocks.AddRange(newerBlocks);
				else
					blocks.Add(new MailboxBlock(newer.Note, newer.Prompt, Filed: false));
				schedule.Prompt = JoinWithinBudget(blocks, workingDirectory);
				schedule.Note   = CombineNotes(schedule.Note, newer.Note);
				_appSettings.Settings.Schedules.Remove(newer);
				_pendingBlocks.Remove(newer.ScheduleId);
			}
			_pendingBlocks[schedule.ScheduleId] = blocks;
		}

		_appSettings.Settings.Schedules.Add(schedule);
	}

	private void Announce(ScheduleModel schedule, ScheduledRunOutcome outcome)
	{
		try
		{
			ScheduledRunEnded?.Invoke(this, new ScheduledRunEndedEventArgs
			{
				ScheduleId        = schedule.ScheduleId,
				TargetNodeId      = schedule.TargetNodeId,
				IsMailboxDelivery = schedule.IsMailboxDelivery,
				Note              = schedule.Note,
				Outcome           = outcome,
			});
		}
		catch (Exception ex)
		{
			_log.Warning(ex, "SchedulerService: a subscriber of the end of schedule {Id} failed", schedule.ScheduleId);
		}
	}

	/// <inheritdoc />
	public void CompleteResumedRun(TurnJournalRecordModel record, TurnResultModel result)
	{
		var node    = _registry.FindModelByNodeId(record.NodeId);
		var outcome = Decide(result, failure: null, timedOut: false, ticket: null);

		foreach (var journaled in record.Origin.Schedules ?? [RebuildSchedule(record)])
		{
			ScheduledRun run;
			lock (_lock)
			{
				var row = _appSettings.Settings.Schedules.FirstOrDefault(s => s.ScheduleId == journaled.ScheduleId);
				// A cron still listed keeps its own state; one that is gone and had not ended was cancelled. A one-shot that is listed was put back already.
				var schedule = journaled.Kind == ScheduleKind.Cron
					? row ?? (journaled.IsEnded ? journaled : null)
					: row == null ? journaled : null;
				if (schedule == null)
					continue;

				var id = schedule.ScheduleId;
				var sequence = 0L; // older than a run of the schedule that this daemon already started
				if (!_latestStarted.ContainsKey(id))
					_latestStarted[id] = sequence = ++_sequence;
				run = new ScheduledRun(schedule, sequence, new DateTimeOffset(record.StartedAtUtc, TimeSpan.Zero),
					journaled.Kind == ScheduleKind.Cron ? journaled.RetryDueUtc : journaled.FireAtUtc, Blocks: null);
			}

			CompleteRun(run, outcome, result.ErrorMessage, result.Refused, node);
		}
	}

	/// <summary>A journal record written before it carried the schedule: a one-shot with the composed prompt.</summary>
	private static ScheduleModel RebuildSchedule(TurnJournalRecordModel record)
	{
		var note     = record.Origin.Note ?? string.Empty;
		var composed = record.Origin.ComposedPrompt ?? record.Prompt;
		var prefix   = $"{Constants.Agent.ScheduledTurnSystemPrefix} {note}\n";
		var hasNote  = note.Length > 0 && composed.StartsWith(prefix, StringComparison.Ordinal);
		return new ScheduleModel
		{
			ScheduleId        = Guid.NewGuid().ToString("N")[..8],
			TargetNodeId      = record.NodeId,
			Prompt            = hasNote ? composed[prefix.Length..] : composed,
			Note              = hasNote ? note : string.Empty,
			Kind              = ScheduleKind.At,
			FireAtUtc         = new DateTimeOffset(record.StartedAtUtc, TimeSpan.Zero),
			FireCount         = 1,
			IsMailboxDelivery = record.Origin.Kind != TurnJournalKind.Schedule,
		};
	}

	/// <summary>A fire that is to run: its run, the composed prompt, the schedule as it was and its place in the session's queue.</summary>
	private sealed record ClaimedFire(ScheduledRun Run, string Prompt, ScheduleModel Snapshot, TurnTicket? Ticket);

	/// <summary>One run of a schedule: its place in the order of runs, when it started and was due, and the blocks of a delivery.</summary>
	private sealed record ScheduledRun(ScheduleModel Schedule, long Sequence, DateTimeOffset StartedUtc, DateTimeOffset? DueUtc, List<MailboxBlock>? Blocks);
}

// ── Minimal cron helper ───────────────────────────────────────────────────────

/// <summary>
/// Minimal 5-field cron parser (minute hour DOM month DOW).
/// Supports: * (any), number, */n (step), a-b (range), a,b,c (list).
/// </summary>
internal static class CronHelper
{
	/// <summary>
	/// How far ahead the scan looks. A 29 February schedule's next match can be 8 years away (2096 → 2104), so
	/// the window must exceed that.
	/// </summary>
	public const int ScanYears = 10;

	/// <summary>
	/// Returns the next occurrence after <paramref name="after"/>, aligned to whole minutes, or null when the
	/// (valid) expression has no match within <see cref="ScanYears"/>. Throws for an invalid expression.
	/// </summary>
	public static DateTimeOffset? TryGetNextOccurrence(string expression, DateTimeOffset after)
	{
		var parts = expression.Trim().Split(' ');
		if (parts.Length != 5)
			throw new ArgumentException($"Invalid cron expression (expected 5 fields): '{expression}'");

		var minuteSet = Expand(parts[0], 0, 59);
		var hourSet   = Expand(parts[1], 0, 23);
		var domSet    = Expand(parts[2], 1, 31);
		var monthSet  = Expand(parts[3], 1, 12);
		var dowSet    = Expand(parts[4], 0, 6);

		// Start one minute after 'after', aligned to the minute boundary.
		var candidate = new DateTimeOffset(
			after.UtcDateTime.Year, after.UtcDateTime.Month, after.UtcDateTime.Day,
			after.UtcDateTime.Hour, after.UtcDateTime.Minute, 0, TimeSpan.Zero)
			.AddMinutes(1);

		var limit = after.AddYears(ScanYears);
		while (candidate < limit)
		{
			if (!monthSet.Contains(candidate.Month))     { candidate = candidate.AddMonths(1); candidate = AlignToMonth(candidate); continue; }
			if (!domSet.Contains(candidate.Day))         { candidate = candidate.AddDays(1);   candidate = AlignToDay(candidate);   continue; }
			if (!dowSet.Contains((int)candidate.DayOfWeek)) { candidate = candidate.AddDays(1); candidate = AlignToDay(candidate);   continue; }
			if (!hourSet.Contains(candidate.Hour))       { candidate = candidate.AddHours(1);  candidate = AlignToHour(candidate);  continue; }
			if (!minuteSet.Contains(candidate.Minute))   { candidate = candidate.AddMinutes(1); continue; }
			return candidate;
		}
		return null;
	}

	private static DateTimeOffset AlignToMonth(DateTimeOffset dt) =>
		new(dt.Year, dt.Month, 1, 0, 0, 0, TimeSpan.Zero);
	private static DateTimeOffset AlignToDay(DateTimeOffset dt) =>
		new(dt.Year, dt.Month, dt.Day, 0, 0, 0, TimeSpan.Zero);
	private static DateTimeOffset AlignToHour(DateTimeOffset dt) =>
		new(dt.Year, dt.Month, dt.Day, dt.Hour, 0, 0, TimeSpan.Zero);

	private static HashSet<int> Expand(string field, int min, int max)
	{
		var set = new HashSet<int>();
		foreach (var part in field.Split(','))
		{
			if (part == "*")
				AddRange(set, min, max, 1, field, min, max);
			else if (part.StartsWith("*/"))
				AddRange(set, min, max, ParseNumber(part[2..], field), field, min, max);
			else if (part.Contains('-'))
			{
				var dash = part.IndexOf('-');
				var lo   = ParseNumber(part[..dash], field);
				var rest = part[(dash + 1)..];
				var step = 1;
				int hi;
				if (rest.Contains('/'))
				{
					var slash = rest.IndexOf('/');
					hi   = ParseNumber(rest[..slash], field);
					step = ParseNumber(rest[(slash + 1)..], field);
				}
				else
					hi = ParseNumber(rest, field);
				AddRange(set, lo, hi, step, field, min, max);
			}
			else
			{
				var value = ParseNumber(part, field);
				AddRange(set, value, value, 1, field, min, max);
			}
		}
		return set;
	}

	private static int ParseNumber(string text, string field) =>
		int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n)
			? n
			: throw new ArgumentException($"Invalid cron field '{field}': '{text}' is not a number");

	/// <summary>Adds lo..hi by step. A step of 0 would never advance, so it (and any out-of-range bound) is invalid.</summary>
	private static void AddRange(HashSet<int> set, int lo, int hi, int step, string field, int min, int max)
	{
		if (step <= 0)
			throw new ArgumentException($"Invalid cron field '{field}': step must be at least 1");
		if (lo < min || hi > max || lo > hi)
			throw new ArgumentException($"Invalid cron field '{field}': range {lo}-{hi} is outside {min}-{max}");
		for (long i = lo; i <= hi; i += step) set.Add((int)i);
	}
}
