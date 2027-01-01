using System;
using System.Linq;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Services;
using TessynDesktop.Tests.ApiModels.Routing;
using TessynDesktop.Tests.Codex.Fakes;
using TessynDesktop.Tests.Services.Stop;
using TessynDesktop.Tests.Services.Turns;
using Xunit;

namespace TessynDesktop.Tests.Services;

/// <summary>TC.SCH.16 (FR.14.17): the streaming process dies as the scheduled turn is written to it.</summary>
/// <remarks>Created by Claude</remarks>
[Collection(TessynDesktop.Tests.Support.ProcessSpawnCollection.Name)]
public sealed class ScheduleStreamingRetryTests : IDisposable
{
	private readonly FakeClaudeCli _cli = new();
	private ClaudeStreamingSessionManager _manager = null!;
	private readonly StopTestEnv _env;

	public ScheduleStreamingRetryTests()
	{
		_env = new StopTestEnv(settings => _manager = new ClaudeStreamingSessionManager(new ClaudeProcessLauncher(settings)));
		_env.Settings.Settings.ClaudePath = _cli.ClaudePath;
	}

	public void Dispose()
	{
		_manager.TerminateAll();
		_env.Dispose();
		_cli.Dispose();
	}

	[Fact]
	public async Task TC_SCH_11_ATurnThatRanOutOfTimeWhileStillQueued_IsRetried()
	{
		var clock = new ManualTimerTimeProvider();
		var scheduler = new SchedulerService(_env.Settings, _env.Turns, _env.Registry, time: clock);
		var node = _env.Session("Q");
		var blocking = await _env.Block(node);
		_env.Settings.Settings.Schedules.Add(new ScheduleModel
		{
			ScheduleId = "queued", TargetNodeId = node.NodeId, Kind = ScheduleKind.At, FireAtUtc = clock.GetUtcNow(), Prompt = "p",
		});
		scheduler.Poll();
		await _env.WaitQueued(node, 1);

		clock.Advance(TimeSpan.FromMilliseconds(Constants.Agent.ScheduledTurnTimeoutMs));

		await Waits.Until(() => _env.Settings.Settings.Schedules is [{ FailedAttempts: 1, RetryAtUtc: not null }]);
		_env.Process.Launches[0].Released.TrySetResult("done");
		await blocking;
	}

	[Fact]
	public async Task TC_SCH_16_TheRetryRunsInANewProcessAndSucceeds()
	{
		var node = _env.Session("S");
		node.IsStreamingMode  = true;
		node.WorkingDirectory = _cli.Dir;
		_cli.TurnMode = "die";
		_manager.EnsureStarted(node.NodeId,
			new StreamingSpawnParams(_cli.Dir, _cli.ClaudePath, null, null, null, null, null, ModelRoute.Anthropic, false, false), _ => { });
		_env.Process.Blocking = false;
		var schedule = _env.OneShot(node, "daily check");

		_env.Scheduler.Poll();

		await Waits.Until(() => _env.Settings.Settings.Schedules is [{ FailedAttempts: 1 }]);
		Assert.Contains("exited before this turn completed", schedule.LastError);
		Assert.Empty(_env.Process.Launches);
		await Waits.Until(() => !_manager.IsAlive(node.NodeId));
		await _env.Idle(node);

		schedule.RetryAtUtc = DateTimeOffset.UtcNow.AddSeconds(-1);
		_env.Scheduler.Poll();

		await Waits.Until(() => _env.Settings.Settings.Schedules.Count == 0 && schedule.LastResult == ScheduleRunResult.Ok);
		Assert.Contains("daily check", Assert.Single(_env.Process.Launches).Message);
	}
}
