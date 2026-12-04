using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using TessynDesktop.Models;
using TessynDesktop.Services;
using Xunit;

namespace TessynDesktop.Tests.Services.Turns;

/// <summary>The review fixes of FR.36: M1 (failed delete), M2 (Remove while frozen, the recovery token), M3 (the session-end freeze and its lifting), M4 (clean end), L2, L5.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class TurnJournalFixTests : IDisposable
{
	private readonly string _root = Path.Combine(Path.GetTempPath(), "tessyn-journal-fix-" + Guid.NewGuid().ToString("N"));
	private readonly TurnRecoveryEnv.ListSink _sink = new();

	public void Dispose()
	{
		if (Directory.Exists(_root))
			Directory.Delete(_root, recursive: true);
	}

	private TurnJournal Journal(string run = "run-now") =>
		new(new TurnRecoveryEnv.FixedRun(run), _root, null, new LoggerConfiguration().WriteTo.Sink(_sink).CreateLogger());

	private static TurnJournalRecordModel Record(string id, string node = "n1") =>
		new() { TurnId = id, NodeId = node, State = TurnJournalState.Running, Path = TurnJournalPath.Headless, Prompt = "p" };

	private string FileOf(string id) => Path.Combine(_root, id + ".json");

	private TurnJournalRecordModel Read(string id) => System.Text.Json.JsonSerializer.Deserialize<TurnJournalRecordModel>(File.ReadAllText(FileOf(id)))!;

	// ── M2 ──

	[Fact]
	public void Remove_deletes_the_records_of_earlier_runs_while_frozen_but_not_those_of_this_run()
	{
		Journal("run-old").Begin(Record("old")).Dispose();
		var journal = Journal();
		journal.Begin(Record("mine"));
		journal.MarkAllStoppedByRestart();

		journal.Remove("old");
		journal.Remove("mine");

		Assert.False(File.Exists(FileOf("old")));
		Assert.True(File.Exists(FileOf("mine")));
	}

	[Fact]
	public async Task A_cancelled_recovery_token_stops_the_pass_and_leaves_every_record_for_the_next_start()
	{
		using var env = new TurnRecoveryEnv();
		env.AddNode("a");
		env.Leave("t1", "a");
		using var cts = new CancellationTokenSource();

		var run = env.Service.RunAsync(cts.Token);
		cts.Cancel();

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
		Assert.True(env.RecordExists("t1"));
		Assert.Empty(env.Turns.Runs);
		Assert.Empty(env.Files.Appended);
	}

	[Fact]
	public async Task The_token_cancelled_during_an_orphan_wait_starts_no_resume()
	{
		using var env = new TurnRecoveryEnv();
		env.AddNode("a");
		var start = new DateTime(2026, 11, 22, 11, 0, 0, DateTimeKind.Utc);
		env.Leave("t1", "a", more: r => r.Processes.Add(new TurnJournalProcessModel { Pid = 10, StartTimeUtc = start, ProcessKind = ProcessKind.ClaudeCli }));
		env.Processes.Add(10, start, null);
		using var cts = new CancellationTokenSource();

		var run = env.Service.RunAsync(cts.Token);
		for (var i = 0; i < 25; i++)
		{
			env.Clock.Advance(TimeSpan.FromSeconds(1));
			await Task.Delay(1);
		}
		cts.Cancel();

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
		Assert.True(env.RecordExists("t1"));
		Assert.Empty(env.Turns.Runs);
	}

	[Fact]
	public void The_orderly_stop_cancels_recovery_before_it_marks_the_journal()
	{
		var journal = Journal();
		using var cts = new CancellationTokenSource();
		bool? cancelledWhenMarked = null;
		var marking = new MarkSpy(journal, () => cancelledWhenMarked = cts.IsCancellationRequested);

		new OrderlyStop(marking, () => { }, cts).Run();

		Assert.True(cancelledWhenMarked);
	}

	// ── M1 ──

	[Fact]
	public void A_delete_that_fails_is_retried_at_the_next_write_and_logged_once()
	{
		var journal = Journal();
		var first   = journal.Begin(Record("a"));
		var second  = journal.Begin(Record("b"));
		var third   = journal.Begin(Record("c"));

		var heldA = new FileStream(FileOf("a"), FileMode.Open, FileAccess.Read, FileShare.None);
		var heldB = new FileStream(FileOf("b"), FileMode.Open, FileAccess.Read, FileShare.None);
		first.Complete(endedCleanly: true);  // the files are held: each delete fails three times
		second.Complete(endedCleanly: true);

		Assert.True(File.Exists(FileOf("a")));
		Assert.True(File.Exists(FileOf("b")));
		Assert.Equal(1, _sink.Messages().Count(m => m.Contains("could not delete the record")));
		heldA.Dispose();
		heldB.Dispose();

		third.SetConversationId("x"); // a write: the held files are free now

		Assert.False(File.Exists(FileOf("a")));
		Assert.False(File.Exists(FileOf("b")));
	}

	// ── M4 ──

	[Fact]
	public void While_frozen_a_clean_end_deletes_the_record_and_an_error_or_cancel_end_keeps_it()
	{
		var journal = Journal();
		var clean   = journal.Begin(Record("clean"));
		var failed  = journal.Begin(Record("failed", "n2"));
		journal.MarkAllStoppedByRestart();

		clean.Complete(endedCleanly: true);
		failed.Complete(endedCleanly: false);

		Assert.False(File.Exists(FileOf("clean")));
		Assert.Equal("restart", Read("failed").StoppedBy);
	}

	// ── M3 ──

	[Fact]
	public void Query_then_cancelled_unfreezes_deletes_the_ended_and_clears_the_mark_of_the_running()
	{
		var journal = Journal();
		var signal  = new FakeSignal();
		using var freeze = new JournalFreezeOnSessionEnd(signal, journal);
		var ending  = journal.Begin(Record("ending"));
		var running = journal.Begin(Record("running", "n2"));

		signal.Query();
		Assert.Equal("restart", Read("running").StoppedBy);
		ending.Complete(endedCleanly: false); // a child died first: its turn ends by error
		Assert.True(File.Exists(FileOf("ending")));

		signal.Cancel();

		Assert.False(File.Exists(FileOf("ending")));
		Assert.Null(Read("running").StoppedBy);
		running.SetConversationId("live");               // updates work again
		Assert.Equal("live", Read("running").ConversationId);
		running.Complete(endedCleanly: false);           // and a normal end deletes again
		Assert.False(File.Exists(FileOf("running")));
	}

	[Fact]
	public void Query_then_ended_stays_frozen()
	{
		var journal = Journal();
		var signal  = new FakeSignal();
		using var freeze = new JournalFreezeOnSessionEnd(signal, journal);
		var entry = journal.Begin(Record("t"));

		signal.Query();
		signal.End();
		entry.Complete(endedCleanly: false);

		Assert.Equal("restart", Read("t").StoppedBy);
	}

	[Fact]
	public void The_orderly_stop_freeze_is_permanent_and_a_cancelled_shutdown_does_not_lift_it()
	{
		var journal = Journal();
		var entry   = journal.Begin(Record("t"));
		journal.MarkAllStoppedByRestart();
		journal.FreezeForSessionEnd();

		journal.UnfreezeAfterCancelledSessionEnd();
		entry.Complete(endedCleanly: false);

		Assert.Equal("restart", Read("t").StoppedBy);
	}

	[Fact]
	public void A_turn_begun_during_the_session_end_freeze_is_unmarked_when_the_shutdown_is_cancelled()
	{
		var journal = Journal();
		journal.FreezeForSessionEnd();
		journal.Begin(Record("born"));
		Assert.Equal("restart", Read("born").StoppedBy);

		journal.UnfreezeAfterCancelledSessionEnd();

		Assert.Null(Read("born").StoppedBy);
	}

	// ── L5 and L2 ──

	[Fact]
	public void An_unreadable_record_is_renamed_once_and_logged_once()
	{
		Directory.CreateDirectory(_root);
		File.WriteAllText(FileOf("broken"), "{ not json");
		File.WriteAllText(FileOf("empty"), "{}");
		var journal = Journal();

		Assert.Empty(journal.LoadInterrupted("run-now"));
		Assert.Empty(journal.LoadInterrupted("run-now"));

		Assert.True(File.Exists(FileOf("broken") + ".bad"));
		Assert.True(File.Exists(FileOf("empty") + ".bad"));
		Assert.False(File.Exists(FileOf("broken")));
		Assert.Equal(2, _sink.Messages().Count(m => m.Contains("cannot be read")));
	}

	[Fact]
	public void The_init_id_of_a_persistent_process_goes_to_the_running_turn_of_the_node()
	{
		var journal = Journal();
		journal.Begin(Record("a", "n1"));
		journal.Begin(Record("b", "n2"));

		journal.SetConversationIdOfRunningTurn("n1", "conv-9");

		Assert.Equal("conv-9", Read("a").ConversationId);
		Assert.Null(Read("b").ConversationId);
	}

	private sealed class FakeSignal : ISessionEndSignal
	{
		public event Action? QueryEndSession;
		public event Action? EndSessionCancelled;
		public event Action? SessionEnded;
		public void Query() => QueryEndSession?.Invoke();
		public void Cancel() => EndSessionCancelled?.Invoke();
		public void End() => SessionEnded?.Invoke();
	}

	private sealed class MarkSpy : ITurnJournal
	{
		private readonly ITurnJournal _inner;
		private readonly Action _onMark;

		public MarkSpy(ITurnJournal inner, Action onMark)
		{
			_inner  = inner;
			_onMark = onMark;
		}

		public void MarkAllStoppedByRestart()
		{
			_onMark();
			_inner.MarkAllStoppedByRestart();
		}

		public ITurnJournalEntry Begin(TurnJournalRecordModel record) => _inner.Begin(record);
		public bool TryGetRunning(string nodeId, out string? modelId) => _inner.TryGetRunning(nodeId, out modelId);
		public void FreezeForSessionEnd() => _inner.FreezeForSessionEnd();
		public void UnfreezeAfterCancelledSessionEnd() => _inner.UnfreezeAfterCancelledSessionEnd();
		public void SetConversationIdOfRunningTurn(string nodeId, string conversationId) => _inner.SetConversationIdOfRunningTurn(nodeId, conversationId);
		public IReadOnlyList<TurnJournalRecordModel> LoadInterrupted(string currentRunId) => _inner.LoadInterrupted(currentRunId);
		public void Remove(string turnId) => _inner.Remove(turnId);
	}
}
