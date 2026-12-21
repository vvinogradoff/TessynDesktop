using System;
using System.Linq;
using System.Threading.Tasks;
using TessynDesktop.Services;
using TessynDesktop.Tests.ApiModels.Routing;
using TessynDesktop.Tests.Services.Turns;
using Xunit;

namespace TessynDesktop.Tests.Services.Stop;

/// <summary>Stop while an injected message is outstanding, over the real streaming manager and the fake <c>claude</c> (FR.12.38, FR.12.40).</summary>
/// <remarks>Created by Claude</remarks>
[Collection(TessynDesktop.Tests.Support.ProcessSpawnCollection.Name)]
public sealed class StopInjectionTests : IDisposable
{
	private readonly FakeClaudeCli _cli = new();
	private readonly StopTestEnv _env;
	private ClaudeStreamingSessionManager _manager = null!;

	public StopInjectionTests()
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
	public async Task Stop_WithAnInjectionOutstanding_KillsTheProcess_CancelsTheRest_AndHolds()
	{
		var node = _env.Session("S");
		node.IsStreamingMode  = true;
		node.WorkingDirectory = _cli.Dir;
		_cli.TurnMode = "followon";
		var settings = TurnEngineHarness.Chosen(profileDir: null);
		_env.TurnSends.Send(node, "long task", settings, null);
		await Waits.Until(() => _env.Lines(node, Constants.SessionFile.RoleAssistant).Contains("first answer"));
		_env.TurnSends.Send(node, "into the turn", settings, null);
		await _env.WaitQueued(node, 1);
		_env.Sends.Send(node, "the rest", null);
		await _env.WaitQueued(node, 2);
		Assert.Equal("injected", await _env.Stop.SendNowAsync(node.NodeId, _env.Queue.Waiting(node.NodeId)[0].Id).Within());
		await Waits.Until(() => _env.Lines(node, Constants.SessionFile.RoleAssistant).Contains("following on"));

		var outcome = await _env.StopNow(node);
		await Waits.Until(() => !_manager.IsAlive(node.NodeId));

		Assert.True(outcome.Stopped);
		Assert.Equal(1, outcome.NotSent);
		Assert.NotNull(node.HeldSinceUtc);
		Assert.Equal("[Stopped] Not sent (1): web \"the rest\"", Assert.Single(_env.StoppedLines(node)));
		Assert.DoesNotContain("the rest", _env.Lines(node, Constants.SessionFile.RoleUser));
		Assert.Contains(Constants.Turns.InterruptedByUserText, _env.Lines(node, Constants.SessionFile.RoleSystem));
		Assert.Equal(2, _cli.StdinLines().Count); // the turn's own line and the injected one
		Assert.Empty(_env.Process.Launches);
		Assert.Equal(1, _env.Turns.GetTurnLock(node.NodeId).CurrentCount);
	}
}
