using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using TessynDesktop.Models;

namespace TessynDesktop.Services;

/// <summary>
/// Default <see cref="ITurnRecoveryService"/> (FR.36.3, FR.36.4, FR.36.9). One pass: wait out the start delay, load the records of earlier runs, deal with
/// orphaned processes, decide every record (the interruption time and the SYSTEM lines are settled before the first line is written, so the lines do not
/// move the session files' write times), write the lines, then resume the turns on the headless path with source <c>resumed</c>: workers first, deepest first,
/// at most <c>MaxConcurrentWorkers</c> at once, a session's queued sends after its resumed turn. The clock, the process checker and the boot time are
/// injected, so tests run the pass on a fake clock.
/// </summary>
/// <remarks>A Singleton in the daemon (one pass per run), but holding no state between passes. Created by Claude.</remarks>
public sealed class TurnRecoveryService : ITurnRecoveryService
{
	private readonly ITurnJournal _journal;
	private readonly IDaemonRunInfo _run;
	private readonly IAppSettingsService _settings;
	private readonly Func<string, SessionNodeModel?> _findNode;
	private readonly ISessionFileService _files;
	private readonly ISessionTurnService _turns;
	private readonly IProcessIdentityChecker _processes;
	private readonly IBootTimeProvider _boot;
	private readonly IResumedTurnRouter _router;
	private readonly TimeProvider _clock;
	private readonly int _maxConcurrent;
	private readonly ILogger _log;

	/// <summary>The daemon's constructor: sessions are looked up in the session registry.</summary>
	/// <param name="clock">The clock the waits and the age use; null = the system clock.</param>
	/// <param name="maxConcurrent">How many resumed turns run at once; null = <c>Constants.Agent.MaxConcurrentWorkers</c>.</param>
	/// <param name="log">The logger; null = the application log.</param>
	public TurnRecoveryService(
		ITurnJournal journal,
		IDaemonRunInfo run,
		IAppSettingsService settings,
		ISessionRegistry registry,
		ISessionFileService files,
		ISessionTurnService turns,
		IProcessIdentityChecker processes,
		IBootTimeProvider boot,
		IResumedTurnRouter router,
		TimeProvider? clock = null,
		int? maxConcurrent = null,
		ILogger? log = null)
		: this(journal, run, settings, registry.FindModelByNodeId, files, turns, processes, boot, router, clock, maxConcurrent, log)
	{
	}

	/// <summary>The same with the session lookup given as a function (tests, and any host without a registry).</summary>
	public TurnRecoveryService(
		ITurnJournal journal,
		IDaemonRunInfo run,
		IAppSettingsService settings,
		Func<string, SessionNodeModel?> findNode,
		ISessionFileService files,
		ISessionTurnService turns,
		IProcessIdentityChecker processes,
		IBootTimeProvider boot,
		IResumedTurnRouter router,
		TimeProvider? clock = null,
		int? maxConcurrent = null,
		ILogger? log = null)
	{
		_journal       = journal;
		_run           = run;
		_settings      = settings;
		_findNode      = findNode;
		_files         = files;
		_turns         = turns;
		_processes     = processes;
		_boot          = boot;
		_router        = router;
		_clock         = clock ?? TimeProvider.System;
		_maxConcurrent = maxConcurrent ?? Constants.Agent.MaxConcurrentWorkers;
		_log           = log ?? Log.ForContext<TurnRecoveryService>();
	}

	/// <inheritdoc />
	public async Task RunAsync(CancellationToken ct)
	{
		await Task.Delay(TimeSpan.FromSeconds(Constants.TurnRecovery.StartDelaySeconds), _clock, ct);

		var records = _journal.LoadInterrupted(_run.RunId);
		if (records.Count == 0)
			return;

		var orphanOutcomes = new Dictionary<string, string>(StringComparer.Ordinal);
		await Task.WhenAll(records.Select(async record =>
		{
			var outcome = await HandleOrphansAsync(record, ct);
			lock (orphanOutcomes)
				orphanOutcomes[record.TurnId] = outcome;
		}));

		// A stop that began during the waits: nothing is decided, resumed or removed; the records stay for the next start.
		ct.ThrowIfCancellationRequested();

		var plan = Decide(records, orphanOutcomes);

		foreach (var item in plan.Where(p => p.Node != null))
			WriteNotice(item);

		var resumed = plan.Where(p => p.Resume).ToList();
		var groups = resumed
			.GroupBy(p => p.Node!.NodeId, StringComparer.Ordinal)
			.Select(g => g.OrderBy(p => p.Record.State == TurnJournalState.Queued ? 1 : 0).ThenBy(p => p.Record.StartedAtUtc).ToList())
			.OrderByDescending(g => g[0].Node!.OrchestrationDepth)
			.ThenBy(g => resumed.Any(w => string.Equals(w.Record.Origin.SupervisorNodeId, g[0].Node!.NodeId, StringComparison.Ordinal)) ? 0 : 1)
			.ThenBy(g => g.Min(p => p.Record.StartedAtUtc))
			.ToList();

		using var slots = new SemaphoreSlim(Math.Max(1, _maxConcurrent));
		var tasks = groups.Select(group => RunGroupAsync(group, resumed, slots, ct)).ToList();
		await Task.WhenAll(tasks);
	}

	// ── Orphans (FR.36.3 step 2) ──────────────────────────────────────────────

	private async Task<string> HandleOrphansAsync(TurnJournalRecordModel record, CancellationToken ct)
	{
		var outcome = Constants.TurnRecovery.OrphanNone;

		foreach (var process in record.Processes)
		{
			if (process.ProcessKind == ProcessKind.CodexHost)
			{
				await Task.Delay(TimeSpan.FromSeconds(Constants.TurnRecovery.CodexSettleSeconds), _clock, ct);
				if (_processes.IsAlive(process.Pid, process.StartTimeUtc))
				{
					_processes.TryKillTree(process.Pid, process.StartTimeUtc);
					outcome = Constants.TurnRecovery.OrphanStopped;
					_log.Information("Turn recovery: the Codex process {Pid} of turn {TurnId} was still there after {Seconds} s and was stopped",
						process.Pid, record.TurnId, Constants.TurnRecovery.CodexSettleSeconds);
				}
				continue;
			}

			if (!_processes.IsAlive(process.Pid, process.StartTimeUtc))
				continue;

			var waited = 0;
			while (waited < Constants.TurnRecovery.OrphanWaitSeconds && _processes.IsAlive(process.Pid, process.StartTimeUtc))
			{
				await Task.Delay(TimeSpan.FromSeconds(Constants.TurnRecovery.OrphanPollSeconds), _clock, ct);
				waited += Constants.TurnRecovery.OrphanPollSeconds;
			}

			if (_processes.IsAlive(process.Pid, process.StartTimeUtc))
			{
				_processes.TryKillTree(process.Pid, process.StartTimeUtc);
				outcome = Constants.TurnRecovery.OrphanStopped;
				_log.Information("Turn recovery: the orphaned claude process {Pid} of turn {TurnId} did not end within {Seconds} s and was stopped",
					process.Pid, record.TurnId, Constants.TurnRecovery.OrphanWaitSeconds);
			}
			else
			{
				if (outcome != Constants.TurnRecovery.OrphanStopped)
					outcome = Constants.TurnRecovery.OrphanWaited;
				_log.Information("Turn recovery: the orphaned claude process {Pid} of turn {TurnId} ended by itself after {Seconds} s",
					process.Pid, record.TurnId, waited);
			}
		}

		return outcome;
	}

	// ── Decisions (FR.36.3 steps 3 and 4) ─────────────────────────────────────

	private List<Planned> Decide(IReadOnlyList<TurnJournalRecordModel> records, Dictionary<string, string> orphanOutcomes)
	{
		var settings = _settings.Settings;
		var now      = _clock.GetUtcNow().UtcDateTime;
		var boot     = _boot.LastBootUtc;
		var plan     = new List<Planned>();

		foreach (var record in records)
		{
			var orphan = orphanOutcomes.GetValueOrDefault(record.TurnId) ?? Constants.TurnRecovery.OrphanNone;
			var node   = _findNode(record.NodeId);
			if (node == null)
			{
				_log.Information(Constants.TurnRecovery.DecisionLogTemplate, record.NodeId, record.Origin.Kind, record.UpdatedAtUtc, string.Empty, false,
					Constants.TurnRecovery.WhySessionGone, orphan);
				_journal.Remove(record.TurnId);
				continue;
			}

			// S1: the later of the record's last update and the session file's last write.
			var interrupted = record.UpdatedAtUtc.ToUniversalTime();
			try
			{
				var written = File.GetLastWriteTimeUtc(_files.GetFullPath(node.FileName));
				if (written > interrupted)
					interrupted = written;
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
			{
				_log.Debug(ex, "Turn recovery: no write time for the file of node {NodeId}", record.NodeId);
			}

			var reason = TurnRecoveryTexts.Reason(interrupted, boot, record.StoppedBy);

			string? why = null;
			if (!settings.ResumeInterruptedTurns)
				why = Constants.TurnRecovery.WhyOffInSettings;
			else if (now - interrupted > TimeSpan.FromHours(settings.ResumeMaxAgeHours))
				why = TurnRecoveryTexts.TooOld(settings.ResumeMaxAgeHours);
			else if (record.ResumeAttempt >= settings.ResumeMaxAttempts)
				why = Constants.TurnRecovery.WhyAttemptCapReached;
			// FR.12.39: nothing is resumed for a session on hold.
			if (node.HeldSinceUtc != null)
				why = Constants.TurnRecovery.WhyOnHold;

			_log.Information(Constants.TurnRecovery.DecisionLogTemplate, node.NodeId, record.Origin.Kind, interrupted, reason, why == null,
				why ?? string.Empty, orphan);

			if (why == null && record.Origin.Kind == TurnJournalKind.BackgroundTasks && record.BackgroundTasks.Count == 0)
			{
				_journal.Remove(record.TurnId);
				continue;
			}

			plan.Add(new Planned(record, node, interrupted, reason, why));
		}

		return plan;
	}

	/// <summary>The SYSTEM line, the only notice (A11.Q6). A record that is not resumed is dealt with: its record is removed.</summary>
	private void WriteNotice(Planned item)
	{
		var record = item.Record;
		try
		{
			var line = TurnRecoveryTexts.SystemLine(item.InterruptedUtc, item.Reason, item.Why, record.State == TurnJournalState.Queued,
				item.Node!.IsStreamingMode || record.Origin.Kind == TurnJournalKind.BackgroundTasks);
			_files.AppendMessage(item.Node.FileName, Constants.SessionFile.RoleSystem, line);
		}
		catch (Exception ex)
		{
			_log.Warning(ex, "Turn recovery: could not write the notice for node {NodeId}", record.NodeId);
		}

		if (!item.Resume)
			_journal.Remove(record.TurnId);
	}

	// ── Resuming (FR.36.3 steps 6 and 7) ──────────────────────────────────────

	private async Task RunGroupAsync(List<Planned> group, List<Planned> allResumed, SemaphoreSlim slots, CancellationToken ct)
	{
		foreach (var item in group)
		{
			await slots.WaitAsync(ct);
			try
			{
				ct.ThrowIfCancellationRequested();
				await ResumeOneAsync(item, allResumed, ct);
			}
			catch (OperationCanceledException) when (ct.IsCancellationRequested)
			{
				throw;
			}
			catch (Exception ex)
			{
				_log.Error(ex, "Turn recovery: resuming the turn of node {NodeId} failed", item.Record.NodeId);
			}
			finally
			{
				slots.Release();
			}
		}
	}

	private async Task ResumeOneAsync(Planned item, List<Planned> allResumed, CancellationToken ct)
	{
		var record = item.Record;
		var node   = item.Node!;
		var queued = record.State == TurnJournalState.Queued;

		// A Stop may have come between the decision and this turn's slot.
		if (node.HeldSinceUtc != null)
		{
			_journal.Remove(record.TurnId);
			return;
		}

		var workers = queued ? [] : allResumed
			.Where(w => w.Record.State != TurnJournalState.Queued && string.Equals(w.Record.Origin.SupervisorNodeId, node.NodeId, StringComparison.Ordinal))
			.Select(w => w.Record.Origin.WorkerName ?? w.Node!.Name)
			.Distinct(StringComparer.Ordinal)
			.ToList();

		var prompt  = TurnRecoveryTexts.ResumePrompt(record, item.InterruptedUtc, item.Reason, workers);
		var options = new TurnOptionsModel(record.ModelId, record.Effort);
		var origin  = record.Origin.CopyForResume(record.ResumeAttempt + 1, queued ? null : record.ConversationId);

		// The old record goes just before the new one is written, so a second crash finds one record of the turn, not two.
		_journal.Remove(record.TurnId);

		_log.Information("Turn recovery: resuming the {Kind} turn of node {NodeId} as attempt {Attempt}", record.Origin.Kind, node.NodeId, origin.ResumeAttempt);

		TurnResultModel result;
		try
		{
			result = await _turns.RunTurnAsync(node, prompt, TurnSource.Resumed, options, ct, origin);
		}
		catch (OperationCanceledException) when (ct.IsCancellationRequested)
		{
			throw;
		}
		catch (Exception ex)
		{
			_log.Error(ex, "Turn recovery: the resumed turn of node {NodeId} failed", node.NodeId);
			result = new TurnResultModel(string.Empty, null, IsError: true, ErrorMessage: ex.Message);
		}

		_log.Information("Turn recovery: the resumed turn of node {NodeId} ended (error {IsError})", node.NodeId, result.IsError);

		try
		{
			await _router.OnResumedTurnCompletedAsync(record, result, ct);
		}
		catch (OperationCanceledException) when (ct.IsCancellationRequested)
		{
			throw;
		}
		catch (Exception ex)
		{
			_log.Error(ex, "Turn recovery: routing the result of the resumed turn of node {NodeId} failed", node.NodeId);
		}
	}

	private sealed record Planned(TurnJournalRecordModel Record, SessionNodeModel? Node, DateTime InterruptedUtc, string Reason, string? Why)
	{
		public bool Resume => Why == null && Node != null;
	}
}
