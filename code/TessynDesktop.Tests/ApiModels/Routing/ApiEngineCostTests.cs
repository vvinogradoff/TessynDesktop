using TessynDesktop.Models;
using TessynDesktop.Models.Engines;
using TessynDesktop.Models.Turns;
using TessynDesktop.Services;
using TessynDesktop.Tests.Services.Engines;
using TessynDesktop.Tests.Services.Turns;

namespace TessynDesktop.Tests.ApiModels.Routing;

/// <summary>TC.AM.61 at the engine: the CLI's <c>total_cost_usd</c> is dropped for an API turn on every launch path; tokens pass through.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class ApiEngineCostTests : IDisposable
{
	private const string Result =
		"""{"type":"result","subtype":"success","session_id":"s-new","usage":{"input_tokens":3,"output_tokens":4},"total_cost_usd":0.5}""";

	private readonly TurnEngineHarness _h = new();
	private readonly RecordingEngineSink _sink = new();
	private readonly ClaudeSessionEngine _engine;

	public ApiEngineCostTests()
	{
		_engine = new ClaudeSessionEngine(_h.Process, _h.Streaming, _h.Files, _h.Settings, _h.Status, new Lazy<IAgentMcpServer>(() => _h.Mcp));
	}

	public void Dispose() => _h.Dispose();

	private static ApiModelDefinition Model() => new()
	{
		Id = "api:deepseek-v4-flash", DisplayName = "DeepSeek", EndpointUrl = "https://openrouter.ai/api/v1", ModelName = "x", ApiKeyName = "k", Tier = 1,
	};

	private static TurnSettings Settings(ModelRoute route) =>
		new("opus", "high", null, "Default", route, false, false, null, null);

	private void ScriptResult() =>
		_h.Process.Script((_, onEvent, _) =>
		{
			foreach (var evt in ClaudeStreamEventParser.ParseEvents(Result))
				onEvent(evt);
			return Task.CompletedTask;
		});

	private EngineTurnEnd End() => Assert.Single(_sink.Ends);

	[Theory]
	[InlineData(EngineTurnMode.Interactive)]
	[InlineData(EngineTurnMode.Headless)]
	public async Task TC_AM_61_a_one_shot_api_turn_has_no_cost(EngineTurnMode mode)
	{
		ScriptResult();
		var node = TurnEngineHarness.Node();

		await _engine.RunTurnAsync(new EngineTurnRequest(node, "Hi", "Hi", null, Settings(ModelRoute.ForApi(Model())), null, mode), _sink, CancellationToken.None).Within();

		Assert.Equal((0d, 3, 4), (End().CostUsd, End().InputTokens, End().OutputTokens));
	}

	[Theory]
	[InlineData(EngineTurnMode.Interactive)]
	[InlineData(EngineTurnMode.Headless)]
	public async Task TC_AM_61_a_claude_turn_still_reports_its_cost(EngineTurnMode mode)
	{
		ScriptResult();
		var node = TurnEngineHarness.Node();

		await _engine.RunTurnAsync(new EngineTurnRequest(node, "Hi", "Hi", null, Settings(ModelRoute.Anthropic), null, mode), _sink, CancellationToken.None).Within();

		Assert.Equal((0.5d, 3, 4), (End().CostUsd, End().InputTokens, End().OutputTokens));
	}

	[Fact]
	public async Task TC_AM_61_a_streaming_api_turn_has_no_cost()
	{
		foreach (var evt in ClaudeStreamEventParser.ParseEvents(Result))
			_h.Streaming.ScriptEvents(evt);
		var node = TurnEngineHarness.Node(streaming: true);

		await _engine.RunTurnAsync(new EngineTurnRequest(node, "Hi", "Hi", null, Settings(ModelRoute.ForApi(Model())), null, EngineTurnMode.Interactive, Persistent: true),
			_sink, CancellationToken.None).Within();

		Assert.Equal((0d, 3, 4), (End().CostUsd, End().InputTokens, End().OutputTokens));
		Assert.Equal(ModelRouteKind.Api, Assert.Single(_h.Streaming.EnsureCalls).Params.Route.Kind);
	}

	[Fact]
	public async Task The_api_route_and_the_node_id_reach_the_one_shot_launch()
	{
		ScriptResult();
		var node = TurnEngineHarness.Node();

		await _engine.RunTurnAsync(new EngineTurnRequest(node, "Hi", "Hi", null, Settings(ModelRoute.ForApi(Model())), null, EngineTurnMode.Interactive), _sink, CancellationToken.None).Within();

		var call = Assert.Single(_h.Process.Calls);
		Assert.Equal(ModelRouteKind.Api, call.Route!.Kind);
		Assert.Equal(node.NodeId, call.NodeId);
	}

	[Fact]
	public void IsAliveOn_asks_the_streaming_manager_for_the_route_of_the_live_process()
	{
		var api = ModelRoute.ForApi(Model());

		Assert.False(_engine.IsAliveOn("node-1", api));                       // nothing alive

		var streaming = new ScriptedStreamingManager();
		var engine = new ClaudeSessionEngine(_h.Process, streaming, _h.Files, _h.Settings, _h.Status, new Lazy<IAgentMcpServer>(() => _h.Mcp));
		streaming.EnsureStarted("node-1", new StreamingSpawnParams("wd", "claude", null, null, null, null, null, api, false, false), _ => { });

		// The scripted manager does not track routes: "unknown" counts as equal.
		Assert.True(engine.IsAliveOn("node-1", api));
		Assert.True(engine.IsAliveOn("node-1", ModelRoute.Anthropic));
	}
}
