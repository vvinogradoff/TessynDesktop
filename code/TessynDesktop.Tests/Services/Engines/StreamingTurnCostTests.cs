using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Services;
using TessynDesktop.Tests.ApiModels.Routing;
using TessynDesktop.Tests.Services.Turns;

namespace TessynDesktop.Tests.Services.Engines;

/// <summary>
/// ISSUE.019 (FR.17.1, FR.19, FR.12.40): in a streaming process the CLI's <c>total_cost_usd</c> is the running total of the process, so a turn
/// reports the difference to the total before it. The real streaming manager over the fake <c>claude</c> in its <c>cumulative</c> mode, where the
/// text of a line is the total the process reports.
/// </summary>
/// <remarks>Created by Claude</remarks>
[Collection(TessynDesktop.Tests.Support.ProcessSpawnCollection.Name)]
public sealed class StreamingTurnCostTests : IDisposable
{
	private const int Precision = 9;

	private readonly TurnEngineHarness _h = new();
	private readonly FakeClaudeCli _cli = new();
	private readonly ClaudeStreamingSessionManager _manager;
	private readonly string _nodeId = Guid.NewGuid().ToString();
	private readonly List<ClaudeStreamEvent> _primary = [];

	public StreamingTurnCostTests()
	{
		_h.Settings.Settings.ClaudePath = _cli.ClaudePath;
		_cli.TurnMode = "cumulative";
		_manager = new ClaudeStreamingSessionManager(new ClaudeProcessLauncher(_h.Settings));
	}

	public void Dispose()
	{
		_manager.TerminateAll();
		_h.Dispose();
		_cli.Dispose();
	}

	private void Start() =>
		_manager.EnsureStarted(_nodeId,
			new StreamingSpawnParams(_cli.Dir, _cli.ClaudePath, null, null, null, null, null, ModelRoute.Anthropic, false, false),
			evt => { lock (_primary) _primary.Add(evt); });

	/// <summary>Sends one turn and returns the results the turn's observer saw.</summary>
	private async Task<ClaudeStreamEvent[]> Turn(string text)
	{
		var seen = new List<ClaudeStreamEvent>();
		await _manager.SendTurnAsync(_nodeId, text, CancellationToken.None, evt => { lock (seen) seen.Add(evt); }).Within();
		lock (seen)
			return [.. seen.Where(e => e.Type == Constants.Turns.EventTypes.Result)];
	}

	private async Task<double> CostOf(string text) => Assert.Single(await Turn(text)).CostUsd;

	[Fact]
	public async Task ThreeTurns_EachReportsItsOwnCost_AndTheyAddUpToTheProcessTotal()
	{
		Start();

		var costs = new[] { await CostOf("0.10"), await CostOf("0.25"), await CostOf("0.30") };

		Assert.Equal(0.10, costs[0], Precision);
		Assert.Equal(0.15, costs[1], Precision);
		Assert.Equal(0.05, costs[2], Precision);
		// The session total (the sum of the turn costs) is the total the process ended on, not 0.65.
		Assert.Equal(0.30, costs.Sum(), Precision);
		// The process's primary callback sees the same per-turn values.
		lock (_primary)
			Assert.Equal(costs, _primary.Where(e => e.Type == Constants.Turns.EventTypes.Result).Select(e => e.CostUsd).ToArray());
	}

	[Fact]
	public async Task TurnWithAnInjectedMessage_TwoResults_ReportTheDifferenceAcrossBothOnce()
	{
		Start();
		Assert.Equal(0.10, await CostOf("0.10"), Precision);

		var seen = new List<ClaudeStreamEvent>();
		var turn = _manager.SendTurnAsync(_nodeId, "F:0.25,0.40", CancellationToken.None, evt => { lock (seen) seen.Add(evt); });
		await Waits.Until(() => { lock (_primary) return _primary.Any(e => e.Content == "first answer"); });
		Assert.True(await _manager.InjectAsync(_nodeId, "BANANA").Within());
		_cli.Release();
		await turn.Within();

		// Totals 0.10 (turn 1), then 0.25 and 0.40 inside turn 2: turn 2 cost 0.30, reported once, on its only delivered result.
		var result = Assert.Single(seen, e => e.Type == Constants.Turns.EventTypes.Result);
		Assert.Equal(0.30, result.CostUsd, Precision);
		Assert.Equal((4, 6), (result.InputTokens, result.OutputTokens));
		// A later turn continues from 0.40, not from the 0.25 of the withheld result.
		Assert.Equal(0.05, await CostOf("0.45"), Precision);
	}

	[Fact]
	public async Task RestartedProcess_StartsFromZero()
	{
		Start();
		Assert.Equal(0.10, await CostOf("0.10"), Precision);
		Assert.Equal(0.20, await CostOf("0.30"), Precision);

		var exited = new TaskCompletionSource();
		_manager.ProcessExited += _ => exited.TrySetResult();
		_manager.Stop(_nodeId);
		await exited.Task.Within();

		Start();
		// The new process's own total is the turn's cost: nothing is subtracted for the old process.
		Assert.Equal(0.07, await CostOf("0.07"), Precision);
		Assert.Equal(0.03, await CostOf("0.10"), Precision);
	}

	[Fact]
	public async Task TotalGoingDown_IsTakenAsIs_AndTheNextTurnContinuesFromIt()
	{
		Start();
		Assert.Equal(0.30, await CostOf("0.30"), Precision);

		// A process this manager did not see being replaced: its total is below the last one.
		Assert.Equal(0.10, await CostOf("0.10"), Precision);
		Assert.Equal(0.05, await CostOf("0.15"), Precision);
	}

	[Fact]
	public async Task ResultWithoutATotal_CostsNothing_AndDoesNotMoveTheBaseline()
	{
		Start();
		Assert.Equal(0.10, await CostOf("0.10"), Precision);

		Assert.Equal(0, await CostOf("0"));
		Assert.Equal(0.05, await CostOf("0.15"), Precision);
	}
}
