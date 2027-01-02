using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Models.Remote;
using TessynDesktop.Services;
using TessynDesktop.Tests.Services.Turns;
using Xunit;

namespace TessynDesktop.Tests.Services.Stop;

/// <summary>
/// TC.ST.01.15 - TC.ST.01.18 (FR.12.41): in Streaming Mode the user's messages, Focus answers and worker reports go into the running turn by themselves, and
/// none of them is lost when the turn ends before the CLI confirmed it. The streaming process is a fake that says what it took.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class RunningTurnInjectorTests : IDisposable
{
	private readonly StopTestEnv _env = new();
	private readonly RunningTurnInjector _injector;

	public RunningTurnInjectorTests()
	{
		_injector = new RunningTurnInjector(_env.Queue, _env.Stop, _env.Registry, TimeSpan.FromMilliseconds(20));
		_env.Streaming.InjectResult = true;
	}

	public void Dispose()
	{
		_injector.Dispose();
		_env.Dispose();
	}

	/// <summary>A streaming session with a turn running in its live process; the turn ends when the returned source completes.</summary>
	private async Task<(SessionNodeModel Node, TaskCompletionSource End)> Running()
	{
		var node = _env.Session("S");
		node.IsStreamingMode = true;
		var end = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		_env.Streaming.Script((_, ct) => end.Task.WaitAsync(ct));
		_env.TurnSends.Send(node, "long task", TurnEngineHarness.Chosen(), null);
		await Waits.Until(() => _env.Streaming.Sends.Count == 1);
		return (node, end);
	}

	private Task Injected(int count) => Waits.Until(() => _env.Streaming.Injections.Count == count);

	private int JournalFiles() => Directory.GetFiles(Path.Combine(_env.Dir, "journal"), "*.json").Length;

	[Fact]
	public async Task TypedWebAndFocusMessages_GoIntoTheRunningTurn_InOrder_NothingIsStopped()
	{
		var (node, _) = await Running();

		_env.TurnSends.Send(node, "typed", TurnEngineHarness.Chosen(), null);
		await Injected(1);
		_env.Sends.Send(node, "web", null);
		await Injected(2);
		var ask = _env.Ask(node, "Which?");
		_env.Replies.Reply(node, [new AttentionAnswerParams(ask, "blue")], null);
		await Injected(3);
		await _env.WaitQueued(node, 0);

		Assert.Equal(["typed", "web"], _env.Streaming.Injections.Take(2).Select(i => i.Message));
		Assert.Contains("blue", _env.Streaming.Injections[2].Message);
		await Waits.Until(() => _env.Attention.GetItems(node.NodeId).Single(i => i.Id == ask).Status == AttentionStatus.Answered);
		// The typed message keeps its one USER entry; the others get theirs with the suffix.
		await Waits.Until(() => _env.Lines(node, Constants.SessionFile.RoleUser).Count == 4);
		Assert.Single(_env.Lines(node, Constants.SessionFile.RoleUser), l => l == "typed");
		Assert.Contains("web (sent during the turn)", _env.Lines(node, Constants.SessionFile.RoleUser));
		Assert.Empty(_env.Streaming.Stopped);
		Assert.Single(_env.Streaming.Sends);
		await _env.StopNow(node);
	}

	[Theory]
	[InlineData("wait")]
	[InlineData("async")]
	public async Task AWorkersReport_GoesIntoTheRunningTurn_WithItsSender_AndWakesNobody(string mode)
	{
		var (node, _) = await Running();
		var worker = _env.Session("M7", node);

		var text = await _env.Tool(worker, "send_to_session", new JsonObject { ["nodeId"] = node.NodeId, ["prompt"] = "piece 8 done", ["mode"] = mode }).Within();
		await Injected(1);
		await _env.WaitQueued(node, 0);

		var message = _env.Streaming.Injections[0].Message;
		Assert.StartsWith("piece 8 done", message);
		Assert.Contains($"from your worker 'M7' (nodeId={worker.NodeId})", message);
		await Waits.Until(() => _env.Lines(node, Constants.SessionFile.RoleUser).Contains("piece 8 done (sent during the turn)"));
		if (mode == "wait")
			Assert.StartsWith("Delivered into the running turn of 'S'", text);
		await Task.Delay(100);
		Assert.DoesNotContain(_env.Settings.Settings.Schedules, s => s.TargetNodeId == worker.NodeId);
		await _env.StopNow(node);
	}

	[Fact]
	public async Task ATaskFromASupervisor_Telegram_ASchedule_AndASlashCommand_WaitForATurnOfTheirOwn()
	{
		var (node, _) = await Running();
		var supervisor = _env.Session("Lead");
		node.SupervisorNodeId = supervisor.NodeId;
		var task = new TurnOriginModel { Kind = TurnJournalKind.WorkerSendWait, SupervisorNodeId = supervisor.NodeId, WorkerName = "S" };

		_ = _env.Run(node, "a task", TurnSource.Orchestrated, task);
		_ = _env.Run(node, "from the phone", TurnSource.Telegram);
		_ = _env.Run(node, "a reminder", TurnSource.Scheduled);
		_env.Sends.Send(node, "/compact", null);
		await _env.WaitQueued(node, 4);
		// A message that may join passes them.
		_env.Sends.Send(node, "web", null);
		await Injected(1);
		await _env.WaitQueued(node, 4);

		Assert.Equal("web", _env.Streaming.Injections.Single().Message);
		await _env.StopNow(node);
	}

	[Fact]
	public async Task AOneShotTurn_TakesNothing()
	{
		var node = _env.Session("S");
		await _env.Block(node);

		_env.Sends.Send(node, "web", null);
		await _env.WaitQueued(node, 1);
		await Task.Delay(100);

		Assert.Empty(_env.Streaming.Injections);
		Assert.Single(_env.Queue.Waiting(node.NodeId));
		await _env.StopNow(node);
	}

	[Fact]
	public async Task AfterAQueuedProfileSwitch_MessagesWaitForTheNewProfile()
	{
		var (node, _) = await Running();
		node.PendingProfileId = "other";

		_env.Sends.Send(node, "web", null);
		await _env.WaitQueued(node, 1);
		await Task.Delay(100);

		Assert.Empty(_env.Streaming.Injections);
		await _env.StopNow(node);
	}

	[Fact]
	public async Task ATurnThatTakesNothingYet_IsTriedAgain_AndTheOrderHolds()
	{
		var (node, _) = await Running();
		_env.Streaming.InjectResult = false;
		_env.Sends.Send(node, "one", null);
		await _env.WaitQueued(node, 1);
		_env.Sends.Send(node, "two", null);
		await Task.Delay(150);
		await Waits.Until(() => _env.Queue.Waiting(node.NodeId).Count == 2);

		Assert.Empty(_env.Streaming.Stopped);
		_env.Streaming.InjectResult = true;
		await Injected(2);

		Assert.Equal(["one", "two"], _env.Streaming.Injections.Select(i => i.Message));
		await _env.StopNow(node);
	}

	[Fact]
	public async Task TheJournalRecord_StaysUntilTheProcessConfirms()
	{
		var (node, _) = await Running();
		_env.Streaming.ConfirmInjections = false;
		_env.Sends.Send(node, "web", null);
		await Injected(1);
		await Task.Delay(100);

		Assert.Equal(2, JournalFiles()); // the running turn and the message
		Assert.Empty(_env.Stop.GetQueue(node.NodeId).Items);

		_env.Streaming.InjectionReports[0]!.Confirmed();
		await Waits.Until(() => JournalFiles() == 1);
		await _env.StopNow(node);
	}

	[Fact]
	public async Task MessagesTheTurnNeverConfirmed_RunAsTheirOwnTurns_InOrder()
	{
		var (node, end) = await Running();
		_env.Streaming.ConfirmInjections = false;
		_env.Sends.Send(node, "one", null);
		await Injected(1);
		_env.Sends.Send(node, "two", null);
		await Injected(2);

		// As the manager does it: the last one first, before the turn ends.
		_env.Streaming.InjectionReports[1]!.Unconfirmed();
		_env.Streaming.InjectionReports[0]!.Unconfirmed();
		Assert.Equal(["one", "two"], _env.Queue.Waiting(node.NodeId).Select(t => t.Request.Text));
		end.SetResult();
		await Waits.Until(() => _env.Streaming.Sends.Count == 3);
		await _env.Idle(node);

		Assert.Equal(2, _env.Streaming.Injections.Count);
		Assert.Contains("one", _env.Streaming.Sends[1].Message);
		Assert.Contains("two", _env.Streaming.Sends[2].Message);
		Assert.Equal(2, _env.Lines(node, Constants.SessionFile.RoleSystem).Count(l => l.Contains("it is sent again as its own turn", StringComparison.Ordinal)));
		Assert.Equal(0, JournalFiles());
	}

	[Fact]
	public async Task AStopBeforeTheConfirmation_ListsTheMessageAsNotSent_AndReopensTheItem()
	{
		var (node, _) = await Running();
		_env.Streaming.ConfirmInjections = false;
		var ask = _env.Ask(node, "Which?");
		_env.Replies.Reply(node, [new AttentionAnswerParams(ask, "blue")], null);
		await Injected(1);
		await Waits.Until(() => _env.Attention.GetItems(node.NodeId).Single(i => i.Id == ask).Status == AttentionStatus.Answered);

		var outcome = await _env.StopNow(node);
		_env.Streaming.InjectionReports[0]!.Unconfirmed(); // the killed process reports afterwards

		Assert.Equal(1, outcome.NotSent);
		Assert.Contains("Not sent (1)", Assert.Single(_env.StoppedLines(node)));
		Assert.Equal(AttentionStatus.Open, _env.Attention.GetItems(node.NodeId).Single(i => i.Id == ask).Status);
		Assert.Empty(_env.Queue.Waiting(node.NodeId));
		Assert.Single(_env.Streaming.Sends);
	}

	/// <summary>FR.12.40, TC.ST.01.18: what sessions send each other never shows in the strip, waiting or held.</summary>
	[Fact]
	public async Task TheStrip_ListsNoMessagesBetweenSessions()
	{
		var node = _env.Session("S");
		var worker = _env.Session("M7", node);
		await _env.Block(node);
		_ = _env.Run(node, "report", TurnSource.Orchestrated, new TurnOriginModel { Kind = TurnJournalKind.WorkerSendAsync, SupervisorNodeId = worker.NodeId, WorkerName = "S" });
		_ = _env.Run(node, "results", TurnSource.Scheduled, new TurnOriginModel { Kind = TurnJournalKind.MailboxDelivery });
		_env.Sends.Send(node, "mine", null);
		await _env.WaitQueued(node, 3);

		Assert.Equal("mine", Assert.Single(_env.Stop.GetQueue(node.NodeId).Items).FirstLine);

		await _env.StopNow(node);
		_env.Delivery(node, "held result");
		Assert.Empty(_env.Stop.GetQueue(node.NodeId).Items);
	}
}
