using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Services;
using Xunit;

namespace TessynDesktop.Tests.Services.Turns;

/// <summary>TC.RCV.12 to TC.RCV.35, TC.RCV.49 (FR.36.3, FR.36.4, FR.36.9): the recovery pass on a fake clock, a fake process checker and a fake boot time.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class TurnRecoveryServiceTests : IDisposable
{
	private readonly TurnRecoveryEnv _e = new();

	public void Dispose() => _e.Dispose();

	private static string HhMm(TurnJournalRecordModel r) => r.UpdatedAtUtc.ToLocalTime().ToString("HH:mm");

	private string[] Lines(string node) => [.. _e.SystemLines(node)];

	/// <summary>The fake-clock second of the first event that ends with <paramref name="what"/>.</summary>
	private int At(string what) => int.Parse(_e.Events.First(x => x.EndsWith(what)).Split('s')[0]);

	[Fact]
	public async Task A_young_record_is_resumed_with_the_system_line_the_resumed_source_and_the_records_own_settings()
	{
		_e.AddNode("top");
		var record = _e.Leave("t1", "top", ago: TimeSpan.FromHours(1), conversationId: "conv-7", more: r => r.Origin.SupervisorNodeId = "nobody");

		await _e.RunAsync();

		Assert.Equal([$"[Interrupted] This turn stopped at {HhMm(record)} because Tessyn stopped unexpectedly. Resuming it."], Lines("top"));
		var run = Assert.Single(_e.Turns.Runs);
		Assert.Equal(TurnSource.Resumed, run.Source);
		Assert.Equal("model-x", run.Options!.ModelId);
		Assert.Equal("high", run.Options.Effort);
		Assert.Equal(1, run.Origin!.ResumeAttempt);
		Assert.Equal("conv-7", run.Origin.ResumeConversationId);
		Assert.Equal("nobody", run.Origin.SupervisorNodeId);
		Assert.StartsWith($"[Resumed] Your previous turn was interrupted at {HhMm(record)} because Tessyn stopped unexpectedly. Continue where you left off. Check what was already done (files, git status, your workers' sessions) before you redo anything: an interrupted command may already have taken effect.", run.Prompt);
		Assert.DoesNotContain("Your task was", run.Prompt);
		Assert.False(_e.RecordExists("t1"));
		Assert.Equal("t1", Assert.Single(_e.Router.Routed).Original.TurnId);
	}

	[Theory]
	[InlineData("pc", "the PC restarted")]
	[InlineData("restart", "Tessyn restarted")]
	[InlineData("none", "Tessyn stopped unexpectedly")]
	[InlineData("both", "the PC restarted")]
	public async Task The_reason_is_the_boot_time_first_then_the_orderly_stop_then_unexpected(string case_, string reason)
	{
		_e.AddNode("top");
		_e.Leave("t1", "top", ago: TimeSpan.FromHours(1), stoppedBy: case_ is "restart" or "both" ? "restart" : null);
		if (case_ is "pc" or "both")
			_e.Boot.LastBootUtc = _e.Clock.GetUtcNow() - TimeSpan.FromMinutes(30);

		await _e.RunAsync();

		Assert.Contains($"because {reason}. Resuming it.", Assert.Single(Lines("top")));
	}

	[Fact]
	public async Task The_interruption_time_is_the_later_of_the_record_and_the_session_file()
	{
		var file = Path.Combine(Path.GetTempPath(), "tessyn-s1-" + Guid.NewGuid().ToString("N") + ".txt");
		File.WriteAllText(file, "x");
		try
		{
			// The record says 30 hours ago (too old), the session file was written 2 hours ago: the age counts from the later one.
			File.SetLastWriteTimeUtc(file, (_e.Clock.GetUtcNow() - TimeSpan.FromHours(2)).UtcDateTime);
			_e.AddNode("top", fileName: file);
			_e.Leave("t1", "top", ago: TimeSpan.FromHours(30));

			await _e.RunAsync();

			Assert.Single(_e.Turns.Runs);
			Assert.Contains("Resuming it.", Assert.Single(_e.Files.Appended.Where(a => a.File == file)).Text);
		}
		finally
		{
			File.Delete(file);
		}
	}

	[Fact]
	public async Task With_resuming_off_the_line_says_so_nothing_runs_and_the_record_is_removed()
	{
		_e.Settings.Settings.ResumeInterruptedTurns = false;
		_e.AddNode("top");
		var record = _e.Leave("t1", "top");

		await _e.RunAsync();

		Assert.Equal([$"[Interrupted] This turn stopped at {HhMm(record)} because Tessyn stopped unexpectedly. Not resumed: resuming interrupted turns is off in Settings. Send a message to continue."], Lines("top"));
		Assert.Empty(_e.Turns.Runs);
		Assert.Empty(_e.Router.Routed);
		Assert.False(_e.RecordExists("t1"));
	}

	[Theory]
	[InlineData(25, 24, false)]
	[InlineData(23, 24, true)]
	[InlineData(25, 48, true)]
	[InlineData(49, 48, false)]
	public async Task The_age_limit_decides_and_names_the_maximum(int hoursAgo, int max, bool resumed)
	{
		_e.Settings.Settings.ResumeMaxAgeHours = max;
		_e.AddNode("top");
		_e.Leave("t1", "top", ago: TimeSpan.FromHours(hoursAgo));

		await _e.RunAsync();

		var line = Assert.Single(Lines("top"));
		Assert.Equal(resumed, _e.Turns.Runs.Count == 1);
		if (resumed)
			Assert.EndsWith("Resuming it.", line);
		else
			Assert.EndsWith($"Not resumed: it is older than {max} hours. Send a message to continue.", line);
	}

	[Theory]
	[InlineData(1, false)]
	[InlineData(2, true)]
	public async Task The_attempt_cap_stops_a_turn_that_was_interrupted_again(int cap, bool resumed)
	{
		_e.Settings.Settings.ResumeMaxAttempts = cap;
		_e.AddNode("top");
		_e.Leave("t1", "top", attempt: 1);

		await _e.RunAsync();

		Assert.Equal(resumed, _e.Turns.Runs.Count == 1);
		if (resumed)
			Assert.Equal(2, _e.Turns.Runs[0].Origin!.ResumeAttempt);
		else
			Assert.EndsWith("Not resumed: it was interrupted again after being resumed. Send a message to continue.", Assert.Single(Lines("top")));
	}

	[Fact]
	public async Task A_record_of_a_session_that_is_gone_is_logged_and_removed_without_any_line()
	{
		_e.Leave("t1", "ghost");

		await _e.RunAsync();

		Assert.Empty(_e.Files.Appended);
		Assert.Empty(_e.Turns.Runs);
		Assert.False(_e.RecordExists("t1"));
		Assert.Contains(_e.LogSink.Messages(), m => m.Contains("ghost") && m.Contains("the session no longer exists"));
	}

	[Fact]
	public async Task Recovery_waits_the_start_delay_and_leaves_the_records_of_the_current_run_alone()
	{
		_e.AddNode("top");
		_e.Leave("t1", "top");
		_e.LeaveCurrent("mine", "top");

		await _e.RunAsync();

		Assert.InRange(At("run:top"), 15, 18);
		Assert.True(_e.RecordExists("mine"));
	}

	[Fact]
	public async Task A_claude_orphan_that_ends_by_itself_is_waited_for_and_the_turn_resumes_only_after()
	{
		_e.AddNode("top");
		var start = new DateTime(2026, 11, 22, 11, 0, 0, DateTimeKind.Utc);
		_e.Leave("t1", "top", more: r => r.Processes.Add(new TurnJournalProcessModel { Pid = 10, StartTimeUtc = start, ProcessKind = ProcessKind.ClaudeCli }));
		_e.Processes.Add(10, start, TimeSpan.FromSeconds(15 + 8));

		await _e.RunAsync();

		Assert.Empty(_e.Processes.Killed);
		Assert.True(At("run:top") >= 23, "resumed before the orphan ended");
		Assert.Contains(_e.LogSink.Messages(), m => m.Contains("orphan \"waited\""));
	}

	[Theory]
	[InlineData(119, false)]
	[InlineData(0, true)] // alive until killed
	public async Task A_claude_orphan_is_stopped_only_when_it_does_not_end_within_120_seconds(int aliveSeconds, bool killed)
	{
		_e.AddNode("top");
		var start = new DateTime(2026, 11, 22, 11, 0, 0, DateTimeKind.Utc);
		_e.Leave("t1", "top", more: r => r.Processes.Add(new TurnJournalProcessModel { Pid = 10, StartTimeUtc = start, ProcessKind = ProcessKind.ClaudeCli }));
		_e.Processes.Add(10, start, aliveSeconds == 0 ? null : TimeSpan.FromSeconds(15 + aliveSeconds));

		await _e.RunAsync();

		Assert.Equal(killed, _e.Processes.Killed.Contains(10));
		if (killed)
		{
			var killAt = At("kill:10");
			Assert.True(killAt >= 15 + 120, $"killed at {killAt}");
			Assert.True(At("run:top") >= killAt);
			Assert.Contains(_e.LogSink.Messages(), m => m.Contains("orphan \"stopped\""));
		}
		Assert.Single(_e.Turns.Runs);
	}

	[Fact]
	public async Task A_reused_pid_is_not_an_orphan()
	{
		_e.AddNode("top");
		var start = new DateTime(2026, 11, 22, 11, 0, 0, DateTimeKind.Utc);
		_e.Leave("t1", "top", more: r => r.Processes.Add(new TurnJournalProcessModel { Pid = 10, StartTimeUtc = start, ProcessKind = ProcessKind.ClaudeCli }));
		_e.Processes.Add(10, start.AddHours(3), null); // another process, same pid

		await _e.RunAsync();

		Assert.Empty(_e.Processes.Killed);
		Assert.InRange(At("run:top"), 15, 18);
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task A_codex_process_gets_five_seconds_then_is_stopped_only_when_still_there(bool stillThere)
	{
		_e.AddNode("top");
		var start = new DateTime(2026, 11, 22, 11, 0, 0, DateTimeKind.Utc);
		_e.Leave("t1", "top", more: r => r.Processes.Add(new TurnJournalProcessModel { Pid = 20, StartTimeUtc = start, ProcessKind = ProcessKind.CodexHost }));
		_e.Processes.Add(20, start, stillThere ? null : TimeSpan.FromSeconds(15 + 2));

		await _e.RunAsync();

		Assert.Equal(stillThere, _e.Processes.Killed.Contains(20));
		Assert.InRange(At("run:top"), 20, 26); // 15 s start delay + 5 s settle; never the 120 s wait
	}

	[Fact]
	public async Task Workers_resume_before_supervisors_before_top_level_sessions_and_the_supervisor_names_its_workers()
	{
		_e.AddNode("top");
		_e.AddNode("sup");
		_e.AddNode("w1", depth: 1, supervisor: "sup");
		_e.AddNode("w2", depth: 1, supervisor: "sup");
		_e.Leave("a", "top");
		_e.Leave("b", "sup");
		_e.Leave("c", "w1", kind: TurnJournalKind.WorkerSendAsync, more: r => { r.Origin.SupervisorNodeId = "sup"; r.Origin.WorkerName = "alpha"; });
		_e.Leave("d", "w2", kind: TurnJournalKind.WorkerSendAsync, more: r => { r.Origin.SupervisorNodeId = "sup"; r.Origin.WorkerName = "beta"; });

		await _e.RunAsync();

		Assert.Equal(["w1", "w2", "sup", "top"], _e.Turns.Runs.Select(r => r.NodeId));
		Assert.EndsWith("Do not send their tasks again: alpha, beta.", _e.Turns.Runs[2].Prompt);
		Assert.Contains("These workers of yours were also interrupted and are being resumed; their results will reach you as worker results.", _e.Turns.Runs[2].Prompt);
		Assert.DoesNotContain("workers of yours", _e.Turns.Runs[3].Prompt);
		Assert.DoesNotContain("workers of yours", _e.Turns.Runs[0].Prompt);
	}

	[Fact]
	public async Task A_worker_that_is_not_resumed_is_not_named_to_its_supervisor()
	{
		_e.AddNode("sup");
		_e.AddNode("w1", depth: 1, supervisor: "sup");
		_e.AddNode("w2", depth: 1, supervisor: "sup");
		_e.Leave("b", "sup");
		_e.Leave("c", "w1", kind: TurnJournalKind.WorkerSendAsync, more: r => { r.Origin.SupervisorNodeId = "sup"; r.Origin.WorkerName = "alpha"; });
		_e.Leave("d", "w2", ago: TimeSpan.FromHours(30), kind: TurnJournalKind.WorkerSendAsync, more: r => { r.Origin.SupervisorNodeId = "sup"; r.Origin.WorkerName = "beta"; });

		await _e.RunAsync();

		var sup = _e.Turns.Runs.Single(r => r.NodeId == "sup");
		Assert.EndsWith("Do not send their tasks again: alpha.", sup.Prompt);
		Assert.DoesNotContain("beta", sup.Prompt);
	}

	[Fact]
	public async Task At_most_the_limit_of_resumed_turns_run_at_once()
	{
		using var env = new TurnRecoveryEnv(maxConcurrent: 2);
		env.Turns.HoldMs = 40;
		for (var i = 1; i <= 4; i++)
		{
			env.AddNode("w" + i, depth: 1, supervisor: "sup");
			env.Leave("t" + i, "w" + i);
		}

		await env.RunAsync();

		Assert.Equal(4, env.Turns.Runs.Count);
		Assert.Equal(2, env.Turns.MaxConcurrent);
	}

	[Fact]
	public async Task Queued_sends_run_after_the_resumed_turn_in_their_order_with_their_own_line_and_prompt()
	{
		_e.AddNode("top");
		_e.Leave("r", "top");
		_e.Leave("qb", "top", state: TurnJournalState.Queued, prompt: "message B", conversationId: null, more: r => r.StartedAtUtc += TimeSpan.FromSeconds(2));
		_e.Leave("qa", "top", state: TurnJournalState.Queued, prompt: "message A", conversationId: null, more: r => r.StartedAtUtc += TimeSpan.FromSeconds(1));

		await _e.RunAsync();

		Assert.Equal(3, _e.Turns.Runs.Count);
		Assert.StartsWith("[Resumed] Your previous turn", _e.Turns.Runs[0].Prompt);
		Assert.EndsWith("it is sent now:\nmessage A", _e.Turns.Runs[1].Prompt);
		Assert.EndsWith("it is sent now:\nmessage B", _e.Turns.Runs[2].Prompt);
		Assert.StartsWith("[Resumed] This message was waiting to be sent when Tessyn stopped at ", _e.Turns.Runs[1].Prompt);
		Assert.Null(_e.Turns.Runs[1].Origin!.ResumeConversationId);
		Assert.Equal(2, Lines("top").Count(l => l.StartsWith("[Interrupted] A message waiting to be sent was held when Tessyn stopped at ")));
		Assert.All(Lines("top").Where(l => l.Contains("A message waiting")), l => Assert.EndsWith("Resuming it.", l));
	}

	[Fact]
	public async Task A_record_without_a_conversation_gets_its_task_and_a_composed_kind_gets_the_composed_prompt()
	{
		_e.AddNode("n1");
		_e.AddNode("n2");
		_e.AddNode("n3");
		_e.Leave("a", "n1", conversationId: null, prompt: "build the thing");
		_e.Leave("b", "n2", kind: TurnJournalKind.MailboxDelivery, more: r => r.Origin.ComposedPrompt = "[Worker finished] w\nthe text");
		_e.Leave("c", "n3", kind: TurnJournalKind.ElevatedOutcome, conversationId: null, more: r => r.Origin.ComposedPrompt = "[Elevated run 1 completed]");

		await _e.RunAsync();

		string P(string node) => _e.Turns.Runs.Single(r => r.NodeId == node).Prompt;
		Assert.EndsWith("\n\nYour task was:\nbuild the thing", P("n1"));
		Assert.EndsWith("\n\nYou were handling this when it stopped:\n[Worker finished] w\nthe text", P("n2"));
		Assert.DoesNotContain("Your task was", P("n2"));
		Assert.EndsWith("\n\nYou were handling this when it stopped:\n[Elevated run 1 completed]", P("n3"));
	}

	[Fact]
	public async Task A_streaming_session_gets_the_streaming_sentence_and_a_background_task_record_the_task_prompt()
	{
		_e.AddNode("str", streaming: true);
		_e.AddNode("idle", streaming: true);
		_e.Leave("a", "str");
		var tasks   = _e.Leave("b", "idle", kind: TurnJournalKind.BackgroundTasks, conversationId: "conv-2", more: r =>
			r.BackgroundTasks = [new TurnJournalBackgroundTaskModel { Id = "1", Description = "dotnet watch" }, new TurnJournalBackgroundTaskModel { Id = "2", Description = "npm run build" }]);

		await _e.RunAsync();

		Assert.EndsWith("Resuming it. Its streaming process ended; its background tasks were stopped.", Assert.Single(Lines("str")));
		Assert.EndsWith("Its streaming process ended; its background tasks were stopped.", Assert.Single(Lines("idle")));
		Assert.Equal($"[Resumed] Your streaming process ended at {HhMm(tasks)} because Tessyn stopped unexpectedly, and the background tasks running in it were stopped: dotnet watch, npm run build. Check them and restart what you still need.",
			_e.Turns.Runs.Single(r => r.NodeId == "idle").Prompt);
	}

	[Fact]
	public async Task The_only_notice_is_the_system_line_and_each_decision_is_logged_once_without_the_prompt()
	{
		_e.AddNode("a");
		_e.AddNode("b");
		_e.Leave("t1", "a", prompt: "SECRET-PROMPT-TEXT", kind: TurnJournalKind.Schedule, more: r => r.Origin.ComposedPrompt = "SECRET-COMPOSED");
		_e.Leave("t2", "b", ago: TimeSpan.FromHours(30), prompt: "SECRET-PROMPT-TEXT");

		await _e.RunAsync();

		Assert.All(_e.Files.Appended, x => Assert.Equal(Constants.SessionFile.RoleSystem, x.Role));
		Assert.Equal(2, _e.Files.Appended.Count);
		var decisions = _e.LogSink.Messages().Where(m => m.StartsWith("Turn recovery: node")).ToList();
		Assert.Equal(2, decisions.Count);
		Assert.Contains(decisions, m => m.Contains("node \"a\"") && m.Contains("Schedule") && m.Contains("resumed True") && m.Contains("orphan \"none\""));
		Assert.Contains(decisions, m => m.Contains("node \"b\"") && m.Contains("resumed False") && m.Contains("it is older than 24 hours"));
		Assert.DoesNotContain(_e.LogSink.Messages(), m => m.Contains("SECRET"));
	}

	[Fact]
	public async Task A_failing_turn_or_router_does_not_stop_the_other_resumes_and_the_router_hears_every_result()
	{
		_e.AddNode("a");
		_e.AddNode("b");
		_e.Leave("t1", "a");
		_e.Leave("t2", "b");
		_e.Router.Throw = true;
		_e.Turns.Result = node => node == "a" ? throw new InvalidOperationException("turn failed") : new TurnResultModel("ok", "s");

		await _e.RunAsync();

		Assert.Equal(2, _e.Turns.Runs.Count);
		Assert.Equal(2, _e.Router.Routed.Count);
		Assert.True(_e.Router.Routed.Single(r => r.Original.NodeId == "a").Result.IsError);
	}
}
