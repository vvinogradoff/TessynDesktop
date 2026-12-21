using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Models.Remote;
using TessynDesktop.Services;
using TessynDesktop.Tests.Services.Turns;
using Xunit;

namespace TessynDesktop.Tests.Services.Stop;

/// <summary>TC.ST.01.5: the hold after Stop (FR.12.39).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class StopHoldTests : IDisposable
{
	private readonly StopTestEnv _env = new();

	public void Dispose() => _env.Dispose();

	private static Task Settle() => Task.Delay(200);

	private bool Exists(ScheduleModel schedule) => _env.Settings.Settings.Schedules.Any(s => s.ScheduleId == schedule.ScheduleId);

	[Fact]
	public async Task Hold_MailboxDeliveryForHeldSession_DoesNotFire_StaysListedAsHeld()
	{
		var node = _env.Session("S");
		_env.Hold(node);
		var delivery = _env.Delivery(node, "worker result");

		_env.Scheduler.Poll();
		await Settle();

		Assert.Empty(_env.Process.Launches);
		Assert.True(Exists(delivery));
		var row = Assert.Single(_env.Stop.GetQueue(node.NodeId).Items);
		Assert.Equal((delivery.ScheduleId, "held"), (row.Id, row.State));
	}

	[Fact]
	public async Task Hold_OneShotScheduleAndSendLater_DoNotFire_AreHeld()
	{
		var node = _env.Session("S");
		_env.Hold(node);
		var at = _env.OneShot(node, "scheduled");
		var later = _env.OneShot(node, "send later");

		_env.Scheduler.Poll();
		await Settle();

		Assert.Empty(_env.Process.Launches);
		Assert.True(Exists(at) && Exists(later));
		Assert.Equal(2, _env.Scheduler.GetHeld(node.NodeId).Count);
	}

	[Fact]
	public async Task Hold_CronFireDuringHold_IsSkippedAndLogged_ScheduleRearms()
	{
		var node = _env.Session("S");
		_env.Hold(node);
		var cron = new ScheduleModel
		{
			ScheduleId = "cron-1", TargetNodeId = node.NodeId, Kind = ScheduleKind.Cron, CronExpression = "0 3 * * *",
			FireAtUtc = DateTimeOffset.UtcNow.AddSeconds(-5), Prompt = "tick",
		};
		_env.Settings.Settings.Schedules.Add(cron);

		_env.Scheduler.Poll();
		await Waits.Until(() => cron.FireAtUtc > DateTimeOffset.UtcNow);
		await Settle();

		Assert.Empty(_env.Process.Launches);
		Assert.True(Exists(cron));
		Assert.Equal(0, cron.FireCount);
		Assert.Empty(_env.Scheduler.GetHeld(node.NodeId));
	}

	[Theory]
	[InlineData("typed")]
	[InlineData("web")]
	[InlineData("focus")]
	[InlineData("telegram")]
	public async Task Hold_ReleasedByPersonMessage_MessageRunsFirst_ThenHeldItemsAsOneMergedTurn(string source)
	{
		var node = _env.Session("S");
		var ask = _env.Ask(node, "Which?");
		_env.Hold(node);
		var delivery = _env.Delivery(node, "held worker result");
		var oneShot = _env.OneShot(node, "held scheduled prompt");
		_env.Process.Blocking = false;

		switch (source)
		{
			case "typed":    _env.TurnSends.Send(node, "my message", TurnEngineHarness.Chosen(), null); break;
			case "web":      _env.Sends.Send(node, "my message", null); break;
			case "focus":    _env.Replies.Reply(node, [new AttentionAnswerParams(ask, "my message")], null); break;
			case "telegram": await _env.Run(node, "my message", TurnSource.Telegram).Within(); break;
		}

		await Waits.Until(() => _env.Process.Launches.Count == 2);
		await _env.Idle(node);
		await Settle();

		Assert.Equal(2, _env.Process.Launches.Count);
		Assert.Contains("my message", _env.Process.Launches[0].Message);
		Assert.Contains("held worker result", _env.Process.Launches[1].Message);
		Assert.Contains("held scheduled prompt", _env.Process.Launches[1].Message);
		Assert.Null(node.HeldSinceUtc);
		Assert.False(Exists(delivery) || Exists(oneShot));
	}

	[Fact]
	public async Task Hold_ReleasedBySupervisorSendToSession()
	{
		var boss = _env.Session("boss");
		var node = _env.Session("w1", boss);
		_env.Hold(node);
		_env.OneShot(node, "held scheduled prompt");
		_env.Process.Blocking = false;

		await _env.Tool(boss, "send_to_session", new JsonObject { ["nodeId"] = node.NodeId, ["prompt"] = "carry on" }).Within();
		await Waits.Until(() => _env.Process.Launches.Count == 2);
		await _env.Idle(node);

		Assert.Contains("carry on", _env.Process.Launches[0].Message);
		Assert.Contains("held scheduled prompt", _env.Process.Launches[1].Message);
		Assert.Null(node.HeldSinceUtc);
	}

	[Fact]
	public async Task Hold_NotReleasedByScheduleOrMailbox()
	{
		var node = _env.Session("S");
		_env.Hold(node);
		var delivery = _env.Delivery(node, "worker result");
		_env.Process.Blocking = false;

		await _env.Run(node, "a scheduled turn already under way", TurnSource.Scheduled).Within();
		await _env.Run(node, "a delivery already under way", TurnSource.Scheduled, new TurnOriginModel { Kind = TurnJournalKind.MailboxDelivery }).Within();
		_env.Scheduler.Poll();
		await Settle();

		Assert.NotNull(node.HeldSinceUtc);
		Assert.True(Exists(delivery));
		Assert.Equal(2, _env.Process.Launches.Count);
	}

	[Fact]
	public async Task Hold_DeliverNow_ReleasesAndRuns()
	{
		var node = _env.Session("S");
		_env.Hold(node);
		var delivery = _env.Delivery(node, "worker result");
		_env.Process.Blocking = false;

		Assert.True(_env.Stop.Deliver(node.NodeId, delivery.ScheduleId));
		await Waits.Until(() => _env.Process.Launches.Count == 1);
		await _env.Idle(node);
		await Waits.Until(() => !Exists(delivery));

		Assert.Contains("worker result", _env.Process.Launches[0].Message);
		Assert.Null(node.HeldSinceUtc);
	}

	[Fact]
	public async Task Hold_Discard_DeletesItem_NothingDelivered()
	{
		var node = _env.Session("S");
		_env.Hold(node);
		var delivery = _env.Delivery(node, "worker result");

		Assert.True(_env.Stop.Discard(node.NodeId, delivery.ScheduleId));
		_env.Scheduler.Poll();
		await Settle();

		Assert.False(Exists(delivery));
		Assert.Empty(_env.Process.Launches);
		Assert.Empty(_env.Stop.GetQueue(node.NodeId).Items);
		Assert.NotNull(node.HeldSinceUtc);
	}

	[Fact]
	public async Task Hold_PersistsAcrossDaemonRestart_RecoveryResumesNothingForHeldSession()
	{
		var node = _env.Session("S");
		await _env.StopNow(node);
		var reloaded = new AppSettingsService(_env.Dir);
		reloaded.Load();
		var persisted = reloaded.Settings.Tree.SelectMany(d => d.Sessions).Single(s => s.NodeId == node.NodeId);
		Assert.NotNull(persisted.HeldSinceUtc);

		using var recovery = new TurnRecoveryEnv();
		recovery.AddNode("held").HeldSinceUtc = persisted.HeldSinceUtc;
		recovery.Leave("t1", "held");

		await recovery.RunAsync();

		Assert.Empty(recovery.Turns.Runs);
		Assert.False(recovery.RecordExists("t1"));
	}

	[Fact]
	public async Task Stop_OnSessionAlreadyOnHold_StaysOnHold()
	{
		var node = _env.Session("S");
		_env.Hold(node);

		var outcome = await _env.StopNow(node);

		Assert.False(outcome.Stopped);
		Assert.NotNull(node.HeldSinceUtc);
	}
}
