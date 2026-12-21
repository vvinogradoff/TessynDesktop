using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Models.Remote;
using TessynDesktop.Models.Turns;
using TessynDesktop.Services;
using TessynDesktop.Tests.Services.Turns;
using Xunit;

namespace TessynDesktop.Tests.Services.Stop;

/// <summary>TC.ST.01.1-TC.ST.01.4: one Stop ends everything in flight (FR.12.38, ISSUE.018).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class StopTests : IDisposable
{
	private readonly StopTestEnv _env = new();

	public void Dispose() => _env.Dispose();

	private static Task Settle() => Task.Delay(200);

	// ── TC.ST.01.1 ────────────────────────────────────────────────────────────

	[Fact]
	public async Task Stop_CancelsRunningHeadlessTurn_AndQueuedWebSend_NoneStarts()
	{
		var node = _env.Session("S");
		_env.Sends.Send(node, "first", null);
		await Waits.Until(() => _env.Process.Launches.Count == 1);
		_env.Sends.Send(node, "second", null);
		await _env.WaitQueued(node, 1);

		var outcome = await _env.StopNow(node);
		await Settle();

		Assert.True(outcome.Stopped);
		Assert.Equal(1, outcome.NotSent);
		Assert.True(Assert.Single(_env.Process.Launches).Cancelled);
		Assert.Equal(["first"], _env.Lines(node, Constants.SessionFile.RoleUser));
		Assert.Empty(_env.Queue.Waiting(node.NodeId));
	}

	[Theory]
	[InlineData("typed")]
	[InlineData("web")]
	[InlineData("focus")]
	[InlineData("telegram")]
	[InlineData("send_to_session")]
	[InlineData("schedule")]
	[InlineData("resumed")]
	public async Task Stop_CancelsQueuedSends_OfEverySource(string source)
	{
		var node = _env.Session("S");
		var boss = _env.Session("boss");
		await _env.Block(node);
		Task? other = null;

		switch (source)
		{
			case "typed":
				_env.TurnSends.Send(node, "queued text", TurnEngineHarness.Chosen(), null);
				break;
			case "web":
				_env.Sends.Send(node, "queued text", null);
				break;
			case "focus":
				_env.Replies.Reply(node, [new AttentionAnswerParams(_env.Ask(node, "Which?"), "queued text")], null);
				break;
			case "telegram":
				other = _env.Run(node, "queued text", TurnSource.Telegram);
				break;
			case "send_to_session":
				other = _env.Tool(boss, "send_to_session", new JsonObject { ["nodeId"] = node.NodeId, ["prompt"] = "queued text" });
				break;
			case "schedule":
				_env.OneShot(node, "queued text");
				_env.Scheduler.Poll();
				break;
			case "resumed":
				other = _env.Run(node, "queued text", TurnSource.Resumed, new TurnOriginModel { Kind = TurnJournalKind.User });
				break;
		}

		await _env.WaitQueued(node, 1);
		var outcome = await _env.StopNow(node);
		if (other != null)
			await other.Within();
		await Settle();

		Assert.Equal(1, outcome.NotSent);
		Assert.Single(_env.Process.Launches);
		Assert.Empty(_env.Queue.Waiting(node.NodeId));
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task Stop_RunningInteractive_QueuedHeadless_AndViceVersa(bool interactiveRuns)
	{
		var node = _env.Session("S");
		if (interactiveRuns)
		{
			_env.TurnSends.Send(node, "typed", TurnEngineHarness.Chosen(), null);
			await Waits.Until(() => _env.Process.Launches.Count == 1);
			_env.Sends.Send(node, "web", null);
		}
		else
		{
			await _env.Block(node);
			_env.TurnSends.Send(node, "typed", TurnEngineHarness.Chosen(), null);
		}

		await _env.WaitQueued(node, 1);
		var outcome = await _env.StopNow(node);
		await Settle();

		Assert.Equal(1, outcome.NotSent);
		Assert.True(Assert.Single(_env.Process.Launches).Cancelled);
	}

	[Fact]
	public async Task Stop_RaceWithLockHandover_QueuedTurnNeverStarts()
	{
		var node = _env.Session("S");
		var drained = 0;
		var violations = 0;
		_env.Process.OnLaunch = launch =>
		{
			// A turn that was already running when Stop was called has a cancelled token by now; a queued one that started afterwards would not.
			if (!launch.CancelledAtStart && Volatile.Read(ref drained) == 1)
				Interlocked.Increment(ref violations);
		};

		for (var i = 0; i < 200; i++)
		{
			Volatile.Write(ref drained, 0);
			var before = _env.Process.Launches.Count;
			var first = await _env.Block(node, "first");
			var second = _env.Run(node, "second");
			await _env.WaitQueued(node, 1);
			var running = _env.Process.Launches[before];

			using var barrier = new Barrier(2);
			var release = Task.Run(() =>
			{
				barrier.SignalAndWait();
				running.Released.TrySetResult("done");
			});
			var stop = Task.Run(() =>
			{
				barrier.SignalAndWait();
				var stopping = _env.Stop.StopAsync(node.NodeId, StopOrigin.User);
				Volatile.Write(ref drained, 1); // the queue is drained before StopAsync first waits
				return stopping;
			});

			await release.Within();
			await stop.Within();
			await Task.WhenAll(first, second).Within();
			await _env.Idle(node);

			// If the second turn got a process before the Stop, the Stop cancelled it; it never ran to its end.
			foreach (var launch in _env.Process.Launches.Skip(before + 1))
				Assert.True(launch.Cancelled, $"repetition {i}: the queued turn ran");
			Assert.Equal(0, violations);
		}
	}

	[Fact]
	public async Task Stop_StreamingSession_KillsProcess_QueuedTurnsDoNotStartOneShot()
	{
		var node = _env.Session("S");
		node.IsStreamingMode = true;
		_env.Streaming.Script((_, ct) => Task.Delay(Timeout.Infinite, ct));
		_env.TurnSends.Send(node, "long", TurnEngineHarness.Chosen(), null); // the interactive path starts the persistent process
		await Waits.Until(() => _env.Streaming.Sends.Count == 1);
		var second = _env.Run(node, "queued one");
		var third = _env.Run(node, "queued two");
		await _env.WaitQueued(node, 2);

		await _env.StopNow(node);
		await Task.WhenAll(second, third).Within();
		await Settle();

		Assert.Contains(node.NodeId, _env.Streaming.Stopped);
		Assert.Single(_env.Streaming.Sends);
		Assert.Empty(_env.Process.Launches);
	}

	[Fact]
	public async Task Stop_JournalRecordsOfQueuedTurns_AreDeleted()
	{
		var node = _env.Session("S");
		var running = await _env.Block(node);
		var queued = _env.Run(node, "queued");
		var typed = _env.Engine.RunAsync(new TurnRequest(node, "typed", TurnEngineHarness.Chosen(), false), null, CancellationToken.None);
		await _env.WaitQueued(node, 2);
		Assert.NotEmpty(_env.Journal.LoadInterrupted("another-run"));

		await _env.StopNow(node);
		await Task.WhenAll(running, queued, typed).Within();

		// Nothing is left for the recovery of a later run to resume.
		Assert.Empty(_env.Journal.LoadInterrupted("another-run"));
	}

	// ── TC.ST.01.2 ────────────────────────────────────────────────────────────

	[Fact]
	public async Task Stop_WritesOneNotSentLine_ListingSourcesAndFirstLines()
	{
		var node = _env.Session("S");
		var boss = _env.Session("boss");
		await _env.Block(node);
		var longLine = new string('x', 90);

		_env.TurnSends.Send(node, longLine + "\nsecond line", TurnEngineHarness.Chosen(), null);
		await _env.WaitQueued(node, 1);
		_env.Sends.Send(node, "web one", null);
		await _env.WaitQueued(node, 2);
		var ask = _env.Ask(node, "Which?");
		_env.Replies.Reply(node, [new AttentionAnswerParams(ask, "blue")], null);
		await _env.WaitQueued(node, 3);
		var telegram = _env.Run(node, "from telegram", TurnSource.Telegram);
		var supervisor = _env.Run(node, "from boss", TurnSource.Orchestrated, new TurnOriginModel { Kind = TurnJournalKind.WorkerSendWait, SupervisorNodeId = boss.NodeId });
		await _env.WaitQueued(node, 5);
		_env.OneShot(node, "scheduled one");
		_env.Scheduler.Poll();
		await _env.WaitQueued(node, 6);
		var focusFirstLine = _env.Queue.Waiting(node.NodeId)[2].FirstLine;

		var outcome = await _env.StopNow(node);
		await Task.WhenAll(telegram, supervisor).Within();

		Assert.Equal(6, outcome.NotSent);
		Assert.Equal(
			$"[Stopped] Not sent (6): you \"{new string('x', 80)}\"; web \"web one\"; Focus answers {ask} \"{focusFirstLine}\"; " +
			"Telegram \"from telegram\"; 'boss' \"from boss\"; schedule \"scheduled one\"",
			Assert.Single(_env.StoppedLines(node)));
	}

	[Fact]
	public async Task Stop_NothingQueued_WritesNoNotSentLine()
	{
		var node = _env.Session("S");
		var running = await _env.Block(node);

		var outcome = await _env.StopNow(node);
		await running.Within();

		Assert.True(outcome.Stopped);
		Assert.Equal(0, outcome.NotSent);
		Assert.Empty(_env.StoppedLines(node));
	}

	[Fact]
	public async Task Stop_StreamingTurn_PartialAnswerIsKept_ThenInterruptedLine()
	{
		var node = _env.Session("S");
		node.IsStreamingMode = true;
		_env.Streaming.Script(async (emit, ct) =>
		{
			emit(Evt.Assistant("half of the answer"));
			await Task.Delay(Timeout.Infinite, ct);
		});
		_env.TurnSends.Send(node, "tell me", TurnEngineHarness.Chosen(), null);
		await Waits.Until(() => _env.Lines(node, Constants.SessionFile.RoleAssistant).Count == 1);

		await _env.StopNow(node);

		var entries = _env.Entries(node).ToList();
		var partial = entries.FindIndex(e => e.Role == Constants.SessionFile.RoleAssistant && e.Content == "half of the answer");
		var interrupted = entries.FindIndex(e => e.Role == Constants.SessionFile.RoleSystem && e.Content.Contains("Interrupted", StringComparison.Ordinal));
		Assert.True(partial >= 0 && interrupted > partial, string.Join(" | ", entries.Select(e => $"{e.Role}:{e.Content}")));
	}

	[Fact]
	public async Task ContextPreamble_LeavesOutMessagesListedAsNotSent()
	{
		var node = _env.Session("S");
		await _env.Block(node, "the running task");
		_env.TurnSends.Send(node, "never seen by the model", TurnEngineHarness.Chosen(), null);
		await _env.WaitQueued(node, 1);
		await Waits.Until(() => _env.Lines(node, Constants.SessionFile.RoleUser).Count == 2);

		await _env.StopNow(node);

		var preamble = InstructionBlockBuilder.BuildContextPreamble(_env.Entries(node), "next");
		Assert.Contains("the running task", preamble);
		Assert.DoesNotContain("never seen by the model", preamble);
	}

	// ── TC.ST.01.3 ────────────────────────────────────────────────────────────

	private static List<AttentionQuestionModel> Questions() =>
		[new() { Number = 1, Type = AttentionQuestionType.Text, Text = "Name?" }];

	private AttentionItemModel Item(SessionNodeModel node, string id) => _env.Attention.GetItems(node.NodeId).Single(i => i.Id == id);

	[Fact]
	public async Task Stop_QueuedFocusAnswers_ReopenItems_AnswersKeptAsDrafts()
	{
		var node = _env.Session("S");
		await _env.Block(node);
		var plain = _env.Ask(node, "Which colour?");
		var form = _env.Ask(node, "Some questions", Questions());
		_env.Replies.Reply(node,
		[
			new AttentionAnswerParams(plain, "blue"),
			new AttentionAnswerParams(form, "a note", [new AttentionQuestionAnswerParams(1, "Ada")]),
		], null);
		await _env.WaitQueued(node, 1);

		await _env.StopNow(node);

		Assert.All([plain, form], id =>
		{
			Assert.Equal(AttentionStatus.Open, Item(node, id).Status);
			Assert.Null(Item(node, id).QueuedAhead);
		});
		Assert.Equal("blue", _env.Drafts.LoadItemDraftFull(node.FileName, plain)!.Text);
		var draft = _env.Drafts.LoadItemDraftFull(node.FileName, form)!;
		Assert.Equal("a note", draft.Text);
		Assert.Equal("Ada", Assert.Single(draft.Questions!).Value);
	}

	[Fact]
	public async Task QueuedFocusAnswers_AreNotAnsweredUntilTheirTurnStarts()
	{
		var node = _env.Session("S");
		await _env.Block(node);
		var other = _env.Run(node, "in between");
		await _env.WaitQueued(node, 1);
		var id = _env.Ask(node, "Which?");

		_env.Replies.Reply(node, [new AttentionAnswerParams(id, "blue")], null);
		await _env.WaitQueued(node, 2);
		Assert.Equal(AttentionStatus.Open, Item(node, id).Status);
		Assert.Equal(1, Item(node, id).QueuedAhead);

		_env.Process.Launches[0].Released.SetResult("one");
		await Waits.Until(() => _env.Process.Launches.Count == 2);
		Assert.Equal(AttentionStatus.Open, Item(node, id).Status);
		Assert.Equal(0, Item(node, id).QueuedAhead);

		_env.Process.Launches[1].Released.SetResult("two");
		await Waits.Until(() => _env.Process.Launches.Count == 3);
		await Waits.Until(() => Item(node, id).Status == AttentionStatus.Answered);
		Assert.Null(Item(node, id).QueuedAhead);
		await other.Within();
	}

	[Fact]
	public async Task Remove_QueuedFocusAnswers_ReopensOnlyThoseItems()
	{
		var node = _env.Session("S");
		await _env.Block(node);
		var first = _env.Ask(node, "First?");
		var second = _env.Ask(node, "Second?");
		_env.Replies.Reply(node, [new AttentionAnswerParams(first, "one")], null);
		_env.Replies.Reply(node, [new AttentionAnswerParams(second, "two")], null);
		await _env.WaitQueued(node, 2);

		Assert.True(_env.Stop.Remove(node.NodeId, _env.Queue.Waiting(node.NodeId)[0].Id));

		Assert.Equal(AttentionStatus.Open, Item(node, first).Status);
		Assert.Null(Item(node, first).QueuedAhead);
		Assert.Equal("one", _env.Drafts.LoadItemDraftFull(node.FileName, first)!.Text);
		Assert.Equal(0, Item(node, second).QueuedAhead);
		Assert.Null(_env.Drafts.LoadItemDraftFull(node.FileName, second));
	}

	// ── TC.ST.01.4 ────────────────────────────────────────────────────────────

	[Fact]
	public async Task Stop_Supervisor_StopsRunningAndQueuedTurnsOfWholeSubtree()
	{
		var boss = _env.Session("boss");
		var w1 = _env.Session("w1", boss);
		var w2 = _env.Session("w2", w1);
		var idle = _env.Session("idle", boss);
		await _env.Block(boss);
		await _env.Block(w1);
		await _env.Block(w2);
		var queued = _env.Run(w2, "more work");
		await _env.WaitQueued(w2, 1);

		var outcome = await _env.Stop.StopAsync(boss.NodeId, StopOrigin.User).Within();
		await _env.Idle(boss, w1, w2);
		await queued.Within();
		await Settle();

		Assert.Equal(2, outcome.WorkersStopped);
		Assert.Equal(3, _env.Process.Launches.Count);
		Assert.All(_env.Process.Launches, l => Assert.True(l.Cancelled));
		Assert.All([boss, w1, w2], n => Assert.NotNull(n.HeldSinceUtc));
		Assert.Null(idle.HeldSinceUtc);
	}

	[Fact]
	public async Task Stop_Supervisor_WorkerLines_NameTheStoppedSupervisor()
	{
		var boss = _env.Session("boss");
		var w1 = _env.Session("w1", boss);
		var w2 = _env.Session("w2", w1);
		await _env.Block(boss);
		await _env.Block(w1);
		await _env.Block(w2);
		var queued = _env.Run(w2, "more work");
		await _env.WaitQueued(w2, 1);

		await _env.StopNow(boss);
		await queued.Within();

		Assert.Equal("[Stopped] by 'boss' being stopped", Assert.Single(_env.StoppedLines(w1)));
		Assert.Equal("[Stopped] by 'boss' being stopped. Not sent (1): web \"more work\"", Assert.Single(_env.StoppedLines(w2)));
	}

	[Fact]
	public async Task Stop_Supervisor_WorkerCancelledResults_DoNotStartSupervisorTurn()
	{
		var boss = _env.Session("boss");
		var w1 = _env.Session("w1", boss);
		await _env.Block(boss);
		await _env.Tool(boss, "send_to_session", new JsonObject { ["nodeId"] = w1.NodeId, ["prompt"] = "work", ["mode"] = "async" });
		await Waits.Until(() => _env.Process.Launches.Count == 2);

		await _env.StopNow(boss);
		await _env.Idle(w1);
		await Waits.Until(() => _env.Settings.Settings.Schedules.Any(s => s.TargetNodeId == boss.NodeId));
		_env.Scheduler.Poll();
		await Settle();

		Assert.Equal(2, _env.Process.Launches.Count);
		Assert.Single(_env.Scheduler.GetHeld(boss.NodeId));
	}

	[Fact]
	public async Task Stop_Result_CountsNotSentHeldAndWorkersStopped()
	{
		var boss = _env.Session("boss");
		var w1 = _env.Session("w1", boss);
		await _env.Block(boss);
		await _env.Block(w1);
		var queued = _env.Run(boss, "queued");
		var queuedToo = _env.Run(w1, "queued for the worker");
		await _env.WaitQueued(boss, 1);
		await _env.WaitQueued(w1, 1);
		_env.OneShot(boss, "later");

		var outcome = await _env.Stop.StopAsync(boss.NodeId, StopOrigin.User).Within();
		await Task.WhenAll(queued, queuedToo).Within();

		Assert.True(outcome.Stopped);
		Assert.Equal(2, outcome.NotSent);
		Assert.Equal(1, outcome.Held);
		Assert.Equal(1, outcome.WorkersStopped);
	}
}
