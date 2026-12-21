using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Services;
using TessynDesktop.Tests.Services.Turns;
using Xunit;

namespace TessynDesktop.Tests.Services.Stop;

/// <summary>TC.ST.01.6: <c>stop_session</c> does what the user's Stop does (FR.15.25).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class StopSessionToolTests : IDisposable
{
	private readonly StopTestEnv _env = new();

	public void Dispose() => _env.Dispose();

	private static Task Settle() => Task.Delay(200);

	private bool HasScheduleFor(SessionNodeModel node) => _env.Settings.Settings.Schedules.Any(s => s.TargetNodeId == node.NodeId);

	[Fact]
	public async Task StopSession_DoesWhatStopDoes()
	{
		var boss = _env.Session("boss");
		var target = _env.Session("t", boss);
		var worker = _env.Session("w", target);
		await _env.Block(worker);
		target.IsStreamingMode = true;
		_env.Streaming.Script((_, ct) => Task.Delay(Timeout.Infinite, ct));
		_env.TurnSends.Send(target, "typed", TurnEngineHarness.Chosen(), null);
		await Waits.Until(() => _env.Streaming.Sends.Count == 1);
		var queued = _env.Run(target, "queued");
		await _env.WaitQueued(target, 1);

		await _env.StopTool(boss, target).Within();
		await _env.Idle(target, worker);
		await queued.Within();
		await Settle();

		Assert.Contains(target.NodeId, _env.Streaming.Stopped);
		Assert.Single(_env.Streaming.Sends);
		Assert.True(Assert.Single(_env.Process.Launches).Cancelled);
		Assert.NotNull(target.HeldSinceUtc);
		Assert.NotNull(worker.HeldSinceUtc);
		Assert.Null(boss.HeldSinceUtc);
	}

	[Fact]
	public async Task StopSession_ResultText_ListsWhatWasDone_PartsWithNothingOmitted()
	{
		var boss = _env.Session("boss");
		var full = _env.Session("full", boss);
		var worker = _env.Session("w", full);
		var plain = _env.Session("plain", boss);
		await _env.Block(full);
		await _env.Block(worker);
		await _env.Block(plain);
		var queued = _env.Run(full, "queued");
		await _env.WaitQueued(full, 1);

		Assert.Equal(
			$"Stopped 'full' ({full.NodeId}): running turn cancelled; 1 queued message(s) not sent; 1 worker(s) stopped; deliveries held until its next message.",
			await _env.StopTool(boss, full).Within());
		Assert.Equal(
			$"Stopped 'plain' ({plain.NodeId}): running turn cancelled; deliveries held until its next message.",
			await _env.StopTool(boss, plain).Within());
		await queued.Within();
	}

	[Fact]
	public async Task StopSession_NothingRunning_NothingToStopText_SessionStillOnHold()
	{
		var boss = _env.Session("boss");
		var target = _env.Session("t", boss);

		var text = await _env.StopTool(boss, target).Within();

		Assert.Equal($"Nothing to stop in 't' ({target.NodeId}): no turn running or queued, no worker running.", text);
		Assert.NotNull(target.HeldSinceUtc);
	}

	[Fact]
	public async Task StopSession_OnSelf_Refused()
	{
		var boss = _env.Session("boss");
		var turn = await _env.Block(boss);

		var error = await Assert.ThrowsAnyAsync<Exception>(() => _env.StopTool(boss, boss));

		Assert.Equal("A session cannot stop itself; finish the turn instead.", error.Message);
		Assert.False(_env.Process.Launches[0].Cancelled);
		Assert.Null(boss.HeldSinceUtc);
		_env.Process.Launches[0].Released.SetResult("done");
		await turn.Within();
	}

	private async Task<SessionNodeModel> AsyncWorker(SessionNodeModel boss)
	{
		var worker = _env.Session("w1", boss);
		await _env.Tool(boss, "send_to_session", new JsonObject { ["nodeId"] = worker.NodeId, ["prompt"] = "work", ["mode"] = "async" });
		await Waits.Until(() => _env.Process.Launches.Count == 1);
		return worker;
	}

	[Fact]
	public async Task StopSession_SupervisorStoppedWorkers_SendNoEchoDelivery()
	{
		var boss = _env.Session("boss");
		var worker = await AsyncWorker(boss);

		await _env.StopTool(boss, worker).Within();
		await _env.Idle(worker);
		await Settle();

		Assert.False(HasScheduleFor(boss));
	}

	[Fact]
	public async Task UserStoppedWorker_StillReportsToSupervisor()
	{
		var boss = _env.Session("boss");
		var worker = await AsyncWorker(boss);

		await _env.StopNow(worker);
		await Waits.Until(() => HasScheduleFor(boss));
		_env.Scheduler.Poll();
		await Waits.Until(() => _env.Process.Launches.Count == 2);

		Assert.Null(boss.HeldSinceUtc);
		Assert.Contains("Cancelled: 'w1' was stopped.", _env.Process.Launches[1].Message);
	}

	[Fact]
	public async Task SendToSession_WaitingOnStoppedSession_ReturnsCancelledAtOnce()
	{
		var boss = _env.Session("boss");
		var worker = _env.Session("w1", boss);
		var call = _env.Tool(boss, "send_to_session", new JsonObject { ["nodeId"] = worker.NodeId, ["prompt"] = "work" });
		await Waits.Until(() => _env.Process.Launches.Count == 1);

		await _env.StopNow(worker);

		Assert.StartsWith("Cancelled: 'w1' was stopped.", await call.Within());
	}

	[Fact]
	public async Task OrchestrateParallel_ItemOnStoppedSession_CountsAsFailed()
	{
		var boss = _env.Session("boss");
		var tasks = new JsonArray(
			new JsonObject { ["name"] = "a", ["prompt"] = "alpha" },
			new JsonObject { ["name"] = "b", ["prompt"] = "beta" });
		var call = _env.Tool(boss, "orchestrate_parallel", new JsonObject { ["tasks"] = tasks });
		await Waits.Until(() => _env.Process.Launches.Count == 2);
		var a = _env.Process.Launches.Single(l => l.Message.Contains("alpha", StringComparison.Ordinal));
		var b = _env.Process.Launches.Single(l => l.Message.Contains("beta", StringComparison.Ordinal));

		await _env.Stop.StopAsync(a.NodeId, StopOrigin.User).Within();
		b.Released.SetResult("beta finished");
		var text = await call.Within();

		Assert.Contains("Cancelled: 'a' was stopped.", text);
		Assert.Contains("beta finished", text);
	}

	[Fact]
	public async Task StopSession_OwnershipChecks_Unchanged()
	{
		// stop_session never required the caller to own the target (FR.16 governs models, not stopping).
		var stranger = _env.Session("stranger");
		var target = _env.Session("t");
		var turn = await _env.Block(target);

		await _env.StopTool(stranger, target).Within();
		await turn.Within();

		Assert.True(_env.Process.Launches[0].Cancelled);
	}

	[Fact]
	public async Task StopSession_UnknownId_PassedOn()
	{
		var boss = _env.Session("boss");

		var text = await _env.Tool(boss, "stop_session", new JsonObject { ["nodeId"] = "ffffffffffff" });

		Assert.Equal("Nothing to stop in 'ffffffffffff' (ffffffffffff): no turn running or queued, no worker running.", text);
	}
}
