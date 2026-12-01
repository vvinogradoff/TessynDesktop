using TessynDesktop.Models;
using TessynDesktop.Services;
using TessynDesktop.Tests.Services;

namespace TessynDesktop.Tests.ApiModels.Routing;

/// <summary>
/// The headless turn (<see cref="SessionTurnService"/>, which scheduled, orchestrated, Telegram and web turns share) on an API model:
/// the refusals of FR.34.23, the streaming redirect of FR.34.13 and the no-cost rule of FR.34.17.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class ApiTurnTests : IDisposable
{
	private static readonly ClaudeModelInfo[] Catalog = [new("claude-sonnet-5-5", "sonnet", "Sonnet")];

	private readonly ApiRouteEnv _env;
	private readonly FakeProcessManagerForTurnService _process = new();
	private readonly FakeStreamingManagerForTurnService _streaming = new();
	private readonly FakeFileServiceForTurnService _files = new();
	private readonly AttentionTestEnv _attention = new();
	private readonly TagTestEnv _tags = new();
	private readonly SessionTurnService _sut;

	public ApiTurnTests()
	{
		_env = new ApiRouteEnv(() => new FakeModelServiceForTurnService { Models = Catalog });
		var profiles = new FakeProfileServiceForTurnService();
		_sut = new SessionTurnService(
			TestEngines.Claude(_streaming, _process, _files, _env.Settings, new FakeSessionStatusServiceForTurnService(),
				new Lazy<IAgentMcpServer>(() => _env.Listener)),
			_files, _env.Settings, profiles, new FakeRegistryForTurnService(), new FakeModelServiceForTurnService { Models = Catalog },
			new Lazy<ITelegramBridgeService>(() => new FakeBridgeForTurnService()), _attention.Service, _tags.Service,
			new ProfileLabelService(profiles, _env.Settings), routes: _env.Resolver);
	}

	public void Dispose()
	{
		_attention.Dispose();
		_tags.Dispose();
		_env.Dispose();
	}

	private static SessionNodeModel Node(string modelId) => new()
	{
		NodeId = "node-1", Name = "S", FileName = "node-1.txt", WorkingDirectory = @"C:\proj", ModelId = modelId,
	};

	private void CliAnswersWithCost(double cost) =>
		_process.EmitEvents = onEvent =>
		{
			onEvent(new ClaudeStreamEvent { Type = "assistant", Content = "hi there" });
			onEvent(new ClaudeStreamEvent { Type = "result", SessionId = "sess-1", InputTokens = 11, OutputTokens = 22, CostUsd = cost });
			return Task.CompletedTask;
		};

	private void AssertNothingStarted()
	{
		Assert.Empty(_process.Calls);
		Assert.Empty(_streaming.SendTurnCalls);
		Assert.Empty(_files.AppendCalls);
	}

	// ── TC.AM.72 ─────────────────────────────────────────────────────────────────────────────────

	[Fact]
	public async Task TC_AM_72_a_model_whose_key_is_missing_is_refused_before_any_process_and_nothing_is_written()
	{
		Assert.True(_env.Keys.Delete(ApiRouteEnv.KeyName));

		var result = await _sut.RunTurnAsync(Node(ApiRouteEnv.ModelId), "hello", TurnSource.Telegram);

		Assert.True(result.Refused);
		Assert.True(result.IsError);
		Assert.Equal("API model 'DeepSeek V4 Flash': key 'openrouter' is not stored. Set it in Settings > API Models.", result.ErrorMessage);
		Assert.DoesNotContain(ApiRouteEnv.KeyValue, result.ErrorMessage);
		AssertNothingStarted();
	}

	// ── TC.AM.73 ─────────────────────────────────────────────────────────────────────────────────

	[Fact]
	public async Task TC_AM_73_a_deleted_model_is_refused_with_no_process_of_any_kind_and_no_fallback_to_claude()
	{
		Assert.True(_env.Registry.Delete(ApiRouteEnv.ModelId));

		var result = await _sut.RunTurnAsync(Node(ApiRouteEnv.ModelId), "hello", TurnSource.Scheduled);

		Assert.True(result.Refused);
		Assert.Equal("API model 'api:deepseek-v4-flash' no longer exists. Pick another model, or add it again in Settings > API Models.", result.ErrorMessage);
		AssertNothingStarted();
	}

	[Fact]
	public async Task TC_AM_73_a_pick_of_a_deleted_model_in_a_turn_refuses_it_instead_of_running_on_the_sessions_own_settings()
	{
		Assert.True(_env.Registry.Delete(ApiRouteEnv.ModelId));
		var node = Node("claude-sonnet-5-5");

		var result = await _sut.RunTurnAsync(node, "hello", TurnSource.Scheduled, new TurnOptionsModel(ModelId: ApiRouteEnv.ModelId));

		Assert.True(result.Refused);
		AssertNothingStarted();
	}

	[Fact]
	public async Task A_listener_that_is_down_refuses_the_turn_with_the_gateway_message()
	{
		_env.Listener.Port = 0;

		var result = await _sut.RunTurnAsync(Node(ApiRouteEnv.ModelId), "hello", TurnSource.Scheduled);

		Assert.True(result.Refused);
		Assert.Equal(Constants.ApiModels.ListenerDownMessage, result.ErrorMessage);
		AssertNothingStarted();
	}

	[Fact]
	public async Task A_refused_turn_releases_the_turn_lock()
	{
		Assert.True(_env.Registry.Delete(ApiRouteEnv.ModelId));
		var node = Node(ApiRouteEnv.ModelId);

		await _sut.RunTurnAsync(node, "hello", TurnSource.Scheduled);

		Assert.Equal(1, _sut.GetTurnLock(node.NodeId).CurrentCount);
	}

	[Fact]
	public async Task An_api_turn_launches_the_process_on_the_api_route_for_the_node()
	{
		CliAnswersWithCost(0);
		var node = Node(ApiRouteEnv.ModelId);

		var result = await _sut.RunTurnAsync(node, "hello", TurnSource.Scheduled);

		Assert.False(result.IsError);
		var (route, nodeId) = Assert.Single(_process.Routes);
		Assert.Equal(ModelRouteKind.Api, route!.Kind);
		Assert.Equal(ApiRouteEnv.ModelId, route.Api!.Id);
		Assert.Equal(node.NodeId, nodeId);
		Assert.Equal(ApiRouteEnv.ModelId, Assert.Single(_process.Spawns).model);
	}

	// ── TC.AM.61 ─────────────────────────────────────────────────────────────────────────────────

	[Fact]
	public async Task TC_AM_61_an_api_turn_reports_no_cost_and_the_clis_own_token_numbers()
	{
		CliAnswersWithCost(0.11);

		var result = await _sut.RunTurnAsync(Node(ApiRouteEnv.ModelId), "hello", TurnSource.Scheduled);

		Assert.Equal(0, result.CostUsd);
		Assert.Equal((11, 22), (result.InputTokens, result.OutputTokens));
	}

	[Fact]
	public async Task TC_AM_61_a_claude_turn_still_reports_its_cost()
	{
		CliAnswersWithCost(0.11);

		var result = await _sut.RunTurnAsync(Node("claude-sonnet-5-5"), "hello", TurnSource.Scheduled);

		Assert.Equal(0.11, result.CostUsd);
		Assert.Equal((11, 22), (result.InputTokens, result.OutputTokens));
	}

	// ── TC.AM.39: a redirected headless turn ─────────────────────────────────────────────────────

	[Fact]
	public async Task TC_AM_39_a_headless_turn_with_the_same_route_is_redirected_into_the_live_process()
	{
		_streaming.AliveResult = true;
		_streaming.Route = ModelRoute.ForApi(_env.Model);
		_streaming.EmitTurnEvents = onEvent =>
		{
			onEvent(new ClaudeStreamEvent { Type = "assistant", Content = "from the live process" });
			onEvent(new ClaudeStreamEvent { Type = "result", SessionId = "sess-1" });
			return Task.CompletedTask;
		};

		var result = await _sut.RunTurnAsync(Node(ApiRouteEnv.ModelId), "hello", TurnSource.Scheduled);

		Assert.Equal("from the live process", result.AssistantText);
		Assert.Single(_streaming.SendTurnCalls);
		Assert.Empty(_streaming.Stopped);
		Assert.Empty(_process.Calls);
	}

	[Fact]
	public async Task TC_AM_39_a_headless_turn_with_another_route_stops_the_live_process_and_runs_on_its_own_route()
	{
		_streaming.AliveResult = true;
		_streaming.Route = ModelRoute.Anthropic;      // the live process runs on Claude...
		CliAnswersWithCost(0.11);

		var result = await _sut.RunTurnAsync(Node(ApiRouteEnv.ModelId), "hello", TurnSource.Scheduled); // ...the turn wants the API model

		Assert.Equal(["node-1"], _streaming.Stopped);
		Assert.Empty(_streaming.SendTurnCalls);
		Assert.Equal(ModelRouteKind.Api, Assert.Single(_process.Routes).route!.Kind);
		Assert.Equal(0, result.CostUsd);
	}
}
