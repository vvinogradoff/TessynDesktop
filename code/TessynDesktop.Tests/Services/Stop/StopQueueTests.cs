using System;
using System.Linq;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Services;
using TessynDesktop.Tests.Services.Turns;
using Xunit;

namespace TessynDesktop.Tests.Services.Stop;

/// <summary>TC.ST.01.7 (the queue: list, remove, events) and the daemon side of Send now with a fake engine answer (FR.12.40).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class StopQueueTests : IDisposable
{
	private readonly StopTestEnv _env = new();

	public void Dispose() => _env.Dispose();

	private static Task Settle() => Task.Delay(200);

	[Fact]
	public async Task Queue_ListsItemsInRunOrder_WithSourceFirstLineAndTime()
	{
		var node = _env.Session("S");
		var before = DateTimeOffset.UtcNow;
		await _env.Block(node);
		_env.TurnSends.Send(node, "typed\nmore", TurnEngineHarness.Chosen(), null);
		await _env.WaitQueued(node, 1);
		_env.Sends.Send(node, "from the web", null);
		await _env.WaitQueued(node, 2);

		var queue = _env.Stop.GetQueue(node.NodeId);

		Assert.False(queue.OnHold);
		Assert.Equal("interrupt", queue.SendNow);
		Assert.Equal(["you|typed|queued", "web|from the web|queued"], queue.Items.Select(i => $"{i.Source}|{i.FirstLine}|{i.State}"));
		Assert.All(queue.Items, i => Assert.InRange(i.QueuedAtUtc, before, DateTimeOffset.UtcNow));
	}

	[Fact]
	public async Task Queue_HeldItemsListedAfterQueued()
	{
		var node = _env.Session("S");
		await _env.Block(node);
		var queued = _env.Run(node, "queued", TurnSource.Scheduled);
		await _env.WaitQueued(node, 1);
		_env.Hold(node);
		_env.OneShot(node, "held reminder");

		var queue = _env.Stop.GetQueue(node.NodeId);

		Assert.True(queue.OnHold);
		Assert.Equal(["queued", "held"], queue.Items.Select(i => i.State));
	}

	[Fact]
	public async Task Queue_Remove_CancelsOnlyThatItem_WritesItsNotSentLine()
	{
		var node = _env.Session("S");
		await _env.Block(node);
		var removed = _env.Run(node, "remove me");
		var kept = _env.Run(node, "keep me");
		await _env.WaitQueued(node, 2);

		Assert.True(_env.Stop.Remove(node.NodeId, _env.Queue.Waiting(node.NodeId)[0].Id));
		await removed.Within();

		Assert.Equal("[Stopped] Not sent (1): web \"remove me\"", Assert.Single(_env.StoppedLines(node)));
		Assert.Null(node.HeldSinceUtc);
		Assert.False(_env.Process.Launches[0].Cancelled);
		_env.Process.Launches[0].Released.SetResult("one");
		await Waits.Until(() => _env.Process.Launches.Count == 2);
		Assert.Contains("keep me", _env.Process.Launches[1].Message);
		_env.Process.Launches[1].Released.SetResult("two");
		await kept.Within();
		Assert.False(_env.Stop.Remove(node.NodeId, "gone"));
	}

	[Fact]
	public async Task Queue_Changes_PublishSessionQueueChanged()
	{
		var node = _env.Session("S");
		await _env.Block(node);
		var seen = 0;
		void Changed(string what)
		{
			var now = _env.Bus.QueueChanges(node.NodeId);
			Assert.True(now > seen, $"no session.queue.changed on {what}");
			seen = now;
		}

		var removed = _env.Run(node, "one");
		await _env.WaitQueued(node, 1);
		Changed("queue");
		_env.Stop.Remove(node.NodeId, _env.Queue.Waiting(node.NodeId)[0].Id);
		await removed.Within();
		Changed("remove");

		var next = _env.Run(node, "two");
		await _env.WaitQueued(node, 1);
		Changed("queue again");
		_env.Process.Launches[0].Released.SetResult("done");
		await Waits.Until(() => _env.Process.Launches.Count == 2);
		Changed("start");

		await _env.StopNow(node);
		await next.Within();
		Changed("Stop");

		var delivery = _env.Delivery(node, "held");
		_env.Process.Blocking = false;
		_env.Stop.Deliver(node.NodeId, delivery.ScheduleId);
		await _env.Idle(node);
		Changed("release");
	}

	[Fact]
	public async Task SendNow_WithoutInjection_StopsRunningTurnOnly_RunsMessageNext_NoCascadeNoHold()
	{
		var boss = _env.Session("boss");
		var worker = _env.Session("w1", boss);
		await _env.Block(boss);
		await _env.Block(worker);
		var earlier = _env.Run(boss, "earlier");
		var urgent = _env.Run(boss, "urgent");
		await _env.WaitQueued(boss, 2);

		var outcome = await _env.Stop.SendNowAsync(boss.NodeId, _env.Queue.Waiting(boss.NodeId)[1].Id);
		await Waits.Until(() => _env.Process.Launches.Count == 3);

		Assert.Equal("interrupted", outcome);
		Assert.True(_env.Process.Launches[0].Cancelled);
		Assert.False(_env.Process.Launches[1].Cancelled);
		Assert.Contains("urgent", _env.Process.Launches[2].Message);
		Assert.Null(boss.HeldSinceUtc);
		Assert.Empty(_env.StoppedLines(boss));
		Assert.Equal("notFound", await _env.Stop.SendNowAsync(boss.NodeId, "gone"));
	}
}
