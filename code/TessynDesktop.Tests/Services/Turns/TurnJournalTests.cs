using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Services;
using TessynDesktop.Tests.Services.Orchestration;
using Xunit;

namespace TessynDesktop.Tests.Services.Turns;

/// <summary>TC.RCV.01 to TC.RCV.05, TC.RCV.07, TC.RCV.08, TC.RCV.10, TC.RCV.12: the turn journal (FR.36.1, FR.36.2).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class TurnJournalTests : IDisposable
{
	private readonly string _root = Path.Combine(Path.GetTempPath(), "tessyn-journal-tests-" + Guid.NewGuid().ToString("N"));
	private readonly DateTimeOffset[] _now = [new(2026, 12, 4, 14, 0, 0, TimeSpan.Zero)];
	private readonly ClockStub _clock;

	public TurnJournalTests() => _clock = new ClockStub(_now);

	public void Dispose()
	{
		if (Directory.Exists(_root))
			Directory.Delete(_root, recursive: true);
	}

	private TurnJournal Journal(string runId = "run-now") => new(new StubRun(runId), _root, _clock);

	private static TurnJournalRecordModel Record(string turnId = "t1", string nodeId = "n1", TurnJournalState state = TurnJournalState.Running, string? model = "m1") => new()
	{
		TurnId = turnId, NodeId = nodeId, SessionFile = nodeId + ".txt", State = state, Path = TurnJournalPath.Headless, ModelId = model, Prompt = "do it",
	};

	private string FileOf(string turnId) => Path.Combine(_root, turnId + ".json");

	[Fact]
	public void A_record_is_one_json_file_named_by_its_turn_and_no_temp_file_is_left()
	{
		var journal = Journal();
		journal.Begin(Record());

		Assert.True(File.Exists(FileOf("t1")));
		Assert.Empty(Directory.GetFiles(_root, "*.tmp"));
		var read = System.Text.Json.JsonSerializer.Deserialize<TurnJournalRecordModel>(File.ReadAllText(FileOf("t1")))!;
		Assert.Equal("run-now", read.DaemonRunId);
		Assert.Equal(_now[0].UtcDateTime, read.StartedAtUtc);
	}

	[Fact]
	public void Concurrent_updates_of_one_record_are_all_applied()
	{
		var journal = Journal();
		var entry   = journal.Begin(Record());

		Parallel.For(0, 40, i => entry.AddProcess(1000 + i, _now[0].UtcDateTime, ProcessKind.ClaudeCli));

		var read = System.Text.Json.JsonSerializer.Deserialize<TurnJournalRecordModel>(File.ReadAllText(FileOf("t1")))!;
		Assert.Equal(40, read.Processes.Count);
	}

	[Fact]
	public void A_queued_record_moves_to_running_and_only_then_answers_the_model_question()
	{
		var journal = Journal();
		var entry   = journal.Begin(Record(state: TurnJournalState.Queued));

		Assert.False(journal.TryGetRunning("n1", out _));
		entry.MarkRunning();
		Assert.True(journal.TryGetRunning("n1", out var model));
		Assert.Equal("m1", model);
		Assert.Contains("\"State\": \"Running\"", File.ReadAllText(FileOf("t1")));
	}

	[Fact]
	public void Updates_carry_the_conversation_id_the_process_the_tasks_and_refresh_the_update_time()
	{
		var journal = Journal();
		var entry   = journal.Begin(Record());
		_now[0] = _now[0].AddMinutes(5);

		entry.SetConversationId("sess-1");
		entry.AddProcess(42, new DateTime(2026, 12, 4, 13, 59, 0, DateTimeKind.Utc), ProcessKind.CodexHost);
		entry.SetBackgroundTasks([new TurnJournalBackgroundTaskModel { Id = "b1", Description = "watch" }]);
		entry.SetProfileId("profile_2");

		var read = System.Text.Json.JsonSerializer.Deserialize<TurnJournalRecordModel>(File.ReadAllText(FileOf("t1")))!;
		Assert.Equal("sess-1", read.ConversationId);
		Assert.Equal(42, read.Processes.Single().Pid);
		Assert.Equal(ProcessKind.CodexHost, read.Processes.Single().ProcessKind);
		Assert.Equal("watch", read.BackgroundTasks.Single().Description);
		Assert.Equal("profile_2", read.ProfileId);
		Assert.Equal(_now[0].UtcDateTime, read.UpdatedAtUtc);
	}

	[Fact]
	public void Complete_deletes_the_record_and_clears_the_model_while_a_disposed_entry_keeps_the_file()
	{
		var journal = Journal();
		var done    = journal.Begin(Record("done"));
		var broken  = journal.Begin(Record("broken", "n2"));

		done.Complete();
		broken.Dispose();

		Assert.False(File.Exists(FileOf("done")));
		Assert.True(File.Exists(FileOf("broken")));
		Assert.False(journal.TryGetRunning("n1", out _));
		Assert.False(journal.TryGetRunning("n2", out _));
	}

	[Fact]
	public void The_model_of_the_most_recent_running_record_of_a_node_answers_and_each_entry_clears_on_its_own()
	{
		var journal = Journal();
		var first   = journal.Begin(Record("a", model: "m-first"));
		var second  = journal.Begin(Record("b", model: "m-second"));

		Assert.True(journal.TryGetRunning("n1", out var model));
		Assert.Equal("m-second", model);
		second.Complete();
		Assert.True(journal.TryGetRunning("n1", out model));
		Assert.Equal("m-first", model);
		first.Complete();
		Assert.False(journal.TryGetRunning("n1", out _));
	}

	[Fact]
	public void The_registry_view_answers_from_the_journal()
	{
		var journal  = Journal();
		var registry = new TurnModelRegistry(journal);
		journal.Begin(Record(model: null));

		Assert.True(registry.TryGetRunning("n1", out var model));
		Assert.Null(model);
	}

	[Fact]
	public void A_redirect_keeps_one_record_with_the_new_model_and_path()
	{
		var journal = Journal();
		var entry   = journal.Begin(Record());

		entry.Redirect("session-model", TurnJournalPath.StreamingRedirect);

		Assert.Single(Directory.GetFiles(_root, "*.json"));
		journal.TryGetRunning("n1", out var model);
		Assert.Equal("session-model", model);
		Assert.Contains("\"Path\": \"StreamingRedirect\"", File.ReadAllText(FileOf("t1")));
	}

	[Fact]
	public void After_the_orderly_stop_nothing_deletes_or_changes_a_record_and_a_new_one_is_born_marked()
	{
		var journal = Journal();
		var kept    = journal.Begin(Record("kept"));
		var queued  = journal.Begin(Record("queued", "n2", TurnJournalState.Queued));
		var stamp   = _now[0];

		_now[0] = _now[0].AddMinutes(3);
		journal.MarkAllStoppedByRestart();
		_now[0] = _now[0].AddMinutes(3);

		kept.Complete();
		queued.MarkRunning();
		kept.SetConversationId("late");
		journal.Remove("queued");
		var born = journal.Begin(Record("born", "n3"));
		born.Complete();

		var keptRecord   = System.Text.Json.JsonSerializer.Deserialize<TurnJournalRecordModel>(File.ReadAllText(FileOf("kept")))!;
		var queuedRecord = System.Text.Json.JsonSerializer.Deserialize<TurnJournalRecordModel>(File.ReadAllText(FileOf("queued")))!;
		var bornRecord   = System.Text.Json.JsonSerializer.Deserialize<TurnJournalRecordModel>(File.ReadAllText(FileOf("born")))!;
		Assert.Equal("restart", keptRecord.StoppedBy);
		Assert.Null(keptRecord.ConversationId);
		Assert.Equal(stamp.AddMinutes(3).UtcDateTime, keptRecord.UpdatedAtUtc);
		Assert.Equal(TurnJournalState.Queued, queuedRecord.State);
		Assert.Equal("restart", bornRecord.StoppedBy);
		Assert.False(journal.TryGetRunning("n1", out _));
	}

	[Fact]
	public void The_orderly_stop_marks_the_journal_before_it_stops_the_processes()
	{
		var journal = Journal();
		journal.Begin(Record());
		string? stoppedByWhenStopping = null;

		new OrderlyStop(journal, () => stoppedByWhenStopping = System.Text.Json.JsonSerializer.Deserialize<TurnJournalRecordModel>(File.ReadAllText(FileOf("t1")))!.StoppedBy).Run();

		Assert.Equal("restart", stoppedByWhenStopping);
	}

	[Fact]
	public void The_next_run_loads_the_kept_records_and_never_those_of_its_own_run()
	{
		var earlier = Journal("run-old");
		earlier.Begin(Record("old1")).Dispose();
		earlier.Begin(Record("old2", "n2")).Dispose();
		var current = Journal("run-now");
		current.Begin(Record("mine"));

		var loaded = current.LoadInterrupted("run-now");

		Assert.Equal(["old1", "old2"], loaded.Select(r => r.TurnId).OrderBy(x => x).ToArray());
		Assert.True(File.Exists(FileOf("mine")));
	}

	[Fact]
	public void A_record_without_its_optional_members_loads()
	{
		Directory.CreateDirectory(_root);
		File.WriteAllText(FileOf("bare"), "{\"TurnId\":\"bare\",\"NodeId\":\"n9\",\"DaemonRunId\":\"run-old\",\"State\":\"Queued\",\"Path\":\"Interactive\",\"TurnSource\":\"User\",\"Origin\":{\"Kind\":\"User\"}}");

		var loaded = Journal().LoadInterrupted("run-now");

		var record = Assert.Single(loaded);
		Assert.Null(record.ConversationId);
		Assert.Null(record.StoppedBy);
		Assert.Empty(record.Processes);
		Assert.Equal(TurnJournalState.Queued, record.State);
	}

	[Fact]
	public void A_half_written_temp_file_is_never_read_as_a_record()
	{
		Directory.CreateDirectory(_root);
		File.WriteAllText(FileOf("x") + ".tmp", "{\"TurnId\":\"x\",\"DaemonRunId\":\"run-old\"");

		Assert.Empty(Journal().LoadInterrupted("run-now"));
	}

	private sealed class StubRun : IDaemonRunInfo
	{
		public StubRun(string runId) => RunId = runId;
		public string RunId { get; }
		public int ProcessId => 1;
	}

	private sealed class ClockStub : TimeProvider
	{
		private readonly DateTimeOffset[] _now;
		public ClockStub(DateTimeOffset[] now) => _now = now;
		public override DateTimeOffset GetUtcNow() => _now[0];
	}
}
