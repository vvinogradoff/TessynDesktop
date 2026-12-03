using System.Text.Json.Nodes;
using TessynDesktop.Models;
using TessynDesktop.Services;
using TessynDesktop.Services.ApiModels;
using TessynDesktop.Tests.Codex.Engine;
using TessynDesktop.Tests.Services;

namespace TessynDesktop.Tests.ApiModels.Catalog;

/// <summary>
/// The orchestration tools with API models (FR.34.22): <c>spawn_session</c>, <c>orchestrate_parallel</c>, <c>orchestrate_pipeline</c>,
/// <c>set_session_model</c> and <c>create_session</c> accept an <c>api:</c> id; an unknown id and a missing key are refused before anything is created
/// (TC.AM.69, 70, 71).
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class ApiOrchestrationTests : IAsyncLifetime
{
	private string _root = null!;
	private AppSettingsService _settings = null!;
	private ApiKeyStore _keys = null!;
	private ApiModelRegistry _registry = null!;
	private SessionRegistry _sessions = null!;
	private GatedTurnService _turns = null!;
	private AgentMcpServer _server = null!;
	private DirectoryNodeModel _dir = null!;

	public Task InitializeAsync()
	{
		_root     = Path.Combine(Path.GetTempPath(), "api-orch-" + Path.GetRandomFileName());
		var profilesRoot = Path.Combine(_root, "profiles");
		Directory.CreateDirectory(profilesRoot);
		_settings = new AppSettingsService(_root);
		_keys     = new ApiKeyStore(Path.Combine(_root, "api-keys.dat"));
		_registry = new ApiModelRegistry(_settings, _keys);
		var files = new FakeSessionFileService();
		_sessions = new SessionRegistry(_settings, files, new FakeDirectoryLabelService(), new FakeClaudeSessionStatusService());
		_turns    = new GatedTurnService();

		foreach (var (id, name) in new[] { ("p1", "Account A"), ("p2", "Account B") })
		{
			_settings.Settings.Profiles.Add(new ClaudeProfileModel { ProfileId = id, DisplayName = name });
			var dir = Path.Combine(profilesRoot, id);
			Directory.CreateDirectory(dir);
			File.WriteAllText(ClaudeCredentialsPaths.Resolve(dir), "{}");
		}

		_keys.Save("or-test", "sk-test-0123456789");
		var models  = new ClaudeModelService(new NoOllama(), _settings, new QueueingUiDispatcher(), _registry);
		var catalog = new SessionModelCatalog(models, null, _registry);
		_server = new AgentMcpServer(
			_settings,
			new Lazy<ISessionTurnService>(() => _turns),
			new Lazy<ISchedulerService>(() => new RecordingScheduler()),
			_sessions, files, models, tdcpServer: null!, configMerger: null!,
			new FakeTelegramBridge(), new FakeNotificationService(), new FakeDirectoryLabelService(),
			new AttentionService(new AttentionLedgerStore(Path.Combine(_root, "attention")), files),
			TagTestEnv.Unused(),
			profiles: new ProfileResolver(_settings, new TempProfileService(profilesRoot)),
			clock: new ManualTimeProvider(),
			sessionModels: catalog,
			tiers: new ModelTierResolver(_settings, catalog, _registry),
			apiModels: _registry,
			orchestrationPolicy: TessynDesktop.Tests.Services.Orchestration.McpPolicyHelper.Create(_settings, models, catalog, new ModelTierResolver(_settings, catalog, _registry), _registry));
		_dir = _sessions.AddDirectory(Path.Combine(_root, "dir"));
		return Task.CompletedTask;
	}

	public Task DisposeAsync()
	{
		try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
		return Task.CompletedTask;
	}

	private sealed class NoOllama : IOllamaModelService
	{
		public Task<IReadOnlyList<ClaudeModelInfo>> GetModelsAsync(string baseUrl, CancellationToken cancellationToken = default) =>
			Task.FromResult<IReadOnlyList<ClaudeModelInfo>>([]);
	}

	private ApiModelDefinition Define(string displayName, int tier, string key = "or-test") =>
		_registry.Save(new ApiModelDefinition
		{
			DisplayName = displayName, EndpointUrl = "https://upstream-a.test/anthropic", ModelName = "deepseek/deepseek-v4.1-flash-1017",
			ApiKeyName = key, Type = ApiModelType.Anthropic, Tier = tier,
		});

	private SessionNodeModel Supervisor(string model, string name = "Sup")
	{
		var node = _sessions.AddSession(_dir, name);
		node.ProfileId   = "p2";
		node.ProfileName = "Account B";
		node.ModelId     = model;
		return node;
	}

	private SessionNodeModel Named(string name) =>
		_settings.Settings.Tree.SelectMany(d => d.Sessions.Concat(d.Groups.SelectMany(g => g.Sessions))).Single(s => s.Name == name);

	private bool Exists(string name) =>
		_settings.Settings.Tree.SelectMany(d => d.Sessions.Concat(d.Groups.SelectMany(g => g.Sessions))).Any(s => s.Name == name);

	private Task<JsonNode> Call(string tool, SessionNodeModel caller, params (string Key, JsonNode? Value)[] pairs)
	{
		var args = new JsonObject();
		foreach (var (key, value) in pairs)
			args[key] = value;
		return _server.HandleToolCallAsync(new JsonObject { ["name"] = tool, ["arguments"] = args }, caller);
	}

	private static async Task<string> ErrorOf(Func<Task<JsonNode>> action) => (await Assert.ThrowsAnyAsync<Exception>(action)).Message;

	private static JsonArray Tasks(params string[] names) => new([.. names.Select(n => (JsonNode)new JsonObject { ["name"] = n, ["prompt"] = "go" })]);

	// ---- TC.AM.69 ----

	[Fact]
	public async Task TC_AM_69_spawn_session_accepts_an_api_id_and_stores_it()
	{
		Define("DeepSeek V4 Flash", 2);
		var sup = Supervisor("claude-opus-5-5");

		await Call("spawn_session", sup, ("name", "W"), ("model", "api:deepseek-v4-flash"));

		Assert.Equal("api:deepseek-v4-flash", Named("W").ModelId);
	}

	[Fact]
	public async Task TC_AM_69_set_session_model_accepts_an_api_id_and_checks_the_tier()
	{
		Define("DeepSeek V4 Flash", 2);
		Define("Big One", 3);
		var sup    = Supervisor("claude-sonnet-5-5");
		var target = _sessions.AddSession(_dir, "T");

		await Call("set_session_model", sup, ("nodeId", target.NodeId), ("model", "api:deepseek-v4-flash"));
		Assert.Equal("api:deepseek-v4-flash", target.ModelId);

		var error = await ErrorOf(() => Call("set_session_model", sup, ("nodeId", target.NodeId), ("model", "api:big-one")));
		Assert.Contains("Tier violation", error);
		Assert.Equal("api:deepseek-v4-flash", target.ModelId);
	}

	[Fact]
	public async Task TC_AM_69_amended_set_session_model_checks_reach_on_a_descendant_and_not_on_the_caller_itself_or_another_session()
	{
		Define("DeepSeek V4 Flash", 2);
		var sup    = Supervisor("claude-opus-5-5");
		var child  = _sessions.AddSession(_dir, "Child");
		child.SupervisorNodeId = sup.NodeId;
		var other  = _sessions.AddSession(_dir, "Other");

		// Opus (Claude) may start an API model of another endpoint: allowed on a descendant, on itself and on another session.
		await Call("set_session_model", sup, ("nodeId", child.NodeId), ("model", "api:deepseek-v4-flash"));
		await Call("set_session_model", sup, ("nodeId", other.NodeId), ("model", "api:deepseek-v4-flash"));
		Assert.Equal(["api:deepseek-v4-flash", "api:deepseek-v4-flash"], new[] { child.ModelId, other.ModelId });

		// With Claude to API (other endpoints) off, the descendant is refused by domain; the caller itself and another session are not checked.
		_settings.Settings.OrchestrationReach = [new() { Caller = ModelDomainKind.Claude, Targets = [ReachTarget.Claude, ReachTarget.Local] }];
		child.ModelId = "claude-haiku-4-5-20251001";
		var error = await ErrorOf(() => Call("set_session_model", sup, ("nodeId", child.NodeId), ("model", "api:deepseek-v4-flash")));
		Assert.StartsWith("Not allowed: a session on 'claude-opus-5-5' (Claude (Anthropic)) may not start 'api:deepseek-v4-flash'", error);
		Assert.Equal("claude-haiku-4-5-20251001", child.ModelId);
		other.ModelId = "claude-haiku-4-5-20251001";
		await Call("set_session_model", sup, ("nodeId", other.NodeId), ("model", "api:deepseek-v4-flash"));
		Assert.Equal("api:deepseek-v4-flash", other.ModelId);
		await Call("set_session_model", sup, ("nodeId", sup.NodeId), ("model", "api:deepseek-v4-flash"));   // the caller itself: not checked
		Assert.Equal("api:deepseek-v4-flash", sup.ModelId);
	}

	[Fact]
	public async Task TC_AM_64_amended_an_api_caller_may_start_its_own_endpoint_and_a_gpt_caller_no_api_model()
	{
		Define("Kimi", 3);
		Define("Flash", 2);
		_registry.Save(new ApiModelDefinition
		{
			DisplayName = "Elsewhere", EndpointUrl = "https://other-host.test/v1", ModelName = "x", ApiKeyName = "or-test", Type = ApiModelType.Anthropic, Tier = 2,
		});
		var ap = Supervisor("api:kimi");
		var gp = Supervisor("gpt-x-sol", "GptSup");

		await Call("spawn_session", ap, ("name", "Same"), ("model", "api:flash"));
		var otherHost = await ErrorOf(() => Call("spawn_session", ap, ("name", "Far"), ("model", "api:elsewhere")));
		var toClaude  = await ErrorOf(() => Call("spawn_session", ap, ("name", "Cl"), ("model", "claude-haiku-5-5")));
		var gptToApi  = await ErrorOf(() => Call("spawn_session", gp, ("name", "G"), ("model", "api:flash")));

		Assert.True(Exists("Same"));
		Assert.StartsWith("Not allowed: a session on 'api:kimi' (API: upstream-a.test, key 'or-test') may not start 'api:elsewhere' (API: other-host.test, key 'or-test').", otherHost);
		Assert.StartsWith("Not allowed: a session on 'api:kimi'", toClaude);
		Assert.StartsWith("Not allowed: a session on 'gpt-x-sol' (GPT (ChatGPT plan)) may not start 'api:flash'", gptToApi);
		Assert.False(Exists("Far") || Exists("Cl") || Exists("G"));
	}

	[Fact]
	public async Task TC_AM_69_amended_the_three_worker_tools_need_a_model()
	{
		var sup = Supervisor("claude-opus-5-5");

		var spawn    = await ErrorOf(() => Call("spawn_session", sup, ("name", "W")));
		var parallel = await ErrorOf(() => Call("orchestrate_parallel", sup, ("tasks", Tasks("P1"))));
		var pipeline = await ErrorOf(() => Call("orchestrate_pipeline", sup, ("items", new JsonArray("a")), ("stages", new JsonArray(new JsonObject { ["prompt"] = "x" }))));

		Assert.All(new[] { spawn, parallel, pipeline }, e => Assert.StartsWith("A worker needs a model. Pick one with list_models. You may use: ", e));
		Assert.False(Exists("W") || Exists("P1"));
	}

	[Fact]
	public async Task TC_AM_69_create_session_accepts_an_api_id()
	{
		Define("DeepSeek V4 Flash", 2);
		var sup = Supervisor("claude-opus-5-5");

		await Call("create_session", sup, ("name", "Created"), ("model", "api:deepseek-v4-flash"));

		Assert.Equal("api:deepseek-v4-flash", Named("Created").ModelId);
		Assert.NotEqual("codex", Named("Created").EngineId);
	}

	[Fact]
	public async Task TC_AM_69_orchestrate_parallel_and_pipeline_accept_an_api_id()
	{
		Define("DeepSeek V4 Flash", 2);
		var sup = Supervisor("claude-opus-5-5");

		await Call("orchestrate_parallel", sup, ("model", "api:deepseek-v4-flash"), ("tasks", Tasks("P1", "P2", "P3")));
		await Call("orchestrate_pipeline", sup, ("model", "api:deepseek-v4-flash"), ("items", new JsonArray("a")), ("stages", new JsonArray(new JsonObject { ["prompt"] = "do {{item}}" })));

		Assert.Equal(3, _turns.Runs.Count(r => r.Node.Name.StartsWith('P') && r.Node.ModelId == "api:deepseek-v4-flash"));
		Assert.Contains(_turns.Runs, r => r.Node.ModelId == "api:deepseek-v4-flash" && r.Prompt.Contains("do a"));
	}

	[Fact]
	public async Task TC_AM_69_an_unknown_api_id_is_refused_with_the_list_of_api_models_by_every_tool_and_creates_nothing()
	{
		Define("DeepSeek V4 Flash", 2);
		Define("GLM OA", 1);
		var sup    = Supervisor("claude-opus-5-5");
		var target = _sessions.AddSession(_dir, "T");
		target.ModelId = "claude-sonnet-5-5";
		const string expected = "Unknown API model 'api:gone'. API models: api:deepseek-v4-flash (DeepSeek V4 Flash), api:glm-oa (GLM OA)";

		Assert.Equal(expected, await ErrorOf(() => Call("spawn_session", sup, ("name", "W"), ("model", "api:gone"))));
		Assert.Equal(expected, await ErrorOf(() => Call("create_session", sup, ("name", "C"), ("model", "api:gone"))));
		Assert.Equal(expected, await ErrorOf(() => Call("set_session_model", sup, ("nodeId", target.NodeId), ("model", "api:gone"))));
		Assert.Equal(expected, await ErrorOf(() => Call("orchestrate_parallel", sup, ("model", "api:gone"), ("tasks", Tasks("P1")))));
		Assert.Equal(expected, await ErrorOf(() => Call("orchestrate_pipeline", sup, ("model", "api:gone"), ("items", new JsonArray("a")),
			("stages", new JsonArray(new JsonObject { ["prompt"] = "x" })))));

		Assert.False(Exists("W") || Exists("C") || Exists("P1"));
		Assert.Equal("claude-sonnet-5-5", target.ModelId);
		Assert.Empty(_turns.Runs);
	}

	[Fact]
	public async Task TC_AM_69_the_list_of_an_unknown_id_shows_twelve_models_then_the_rest_as_more()
	{
		for (var i = 1; i <= 14; i++)
			Define($"Model {i:00}", 1);
		var sup = Supervisor("claude-opus-5-5");

		var error = await ErrorOf(() => Call("spawn_session", sup, ("name", "W"), ("model", "api:gone")));

		Assert.StartsWith("Unknown API model 'api:gone'. API models: api:model-01 (Model 01), ", error);
		Assert.Contains("api:model-12 (Model 12)", error);
		Assert.DoesNotContain("api:model-13", error);
		Assert.EndsWith("(+2 more)", error);
	}

	[Fact]
	public async Task TC_AM_69_with_no_api_models_defined_the_error_says_so()
	{
		var sup = Supervisor("claude-opus-5-5");

		var error = await ErrorOf(() => Call("spawn_session", sup, ("name", "W"), ("model", "api:gone")));

		Assert.Equal("Unknown API model 'api:gone'. No API models are defined; add one in Settings > API Models.", error);
	}

	[Fact]
	public async Task TC_AM_69_a_model_whose_key_is_not_stored_is_refused_with_the_missing_key_message_and_creates_nothing()
	{
		Define("No Key", 1, key: "gone");
		var sup = Supervisor("claude-opus-5-5");
		const string expected = "API model 'No Key': key 'gone' is not stored.";

		Assert.Equal(expected, await ErrorOf(() => Call("spawn_session", sup, ("name", "W"), ("model", "api:no-key"))));
		Assert.Equal(expected, await ErrorOf(() => Call("create_session", sup, ("name", "C"), ("model", "api:no-key"))));
		Assert.Equal(expected, await ErrorOf(() => Call("orchestrate_parallel", sup, ("model", "api:no-key"), ("tasks", Tasks("P1")))));

		Assert.False(Exists("W") || Exists("C") || Exists("P1"));
	}

	[Fact]
	public async Task TC_AM_69_a_tier_3_api_model_is_refused_for_a_sonnet_caller_and_a_tier_2_one_is_accepted()
	{
		Define("DeepSeek V4 Flash", 2);
		Define("Big One", 3);
		var sup = Supervisor("claude-sonnet-5-5");

		await Call("spawn_session", sup, ("name", "Ok"), ("model", "api:deepseek-v4-flash"));
		var error = await ErrorOf(() => Call("spawn_session", sup, ("name", "Too"), ("model", "api:big-one")));

		Assert.Contains("Tier violation", error);
		Assert.True(Exists("Ok"));
		Assert.False(Exists("Too"));
	}

	// ---- TC.AM.70 (the part that is the catalog's: the worker's profile and model) ----

	[Fact]
	public async Task TC_AM_70_an_api_worker_runs_on_the_supervisor_s_claude_profile_and_the_model_is_its_own()
	{
		Define("DeepSeek V4 Flash", 2);
		var sup = Supervisor("claude-opus-5-5");

		await Call("orchestrate_parallel", sup, ("model", "api:deepseek-v4-flash"), ("tasks", Tasks("W1", "W2", "W3")));

		foreach (var name in new[] { "W1", "W2", "W3" })
		{
			var worker = Named(name);
			Assert.Equal(("p2", "Account B", "api:deepseek-v4-flash"), (worker.ProfileId, worker.ProfileName, worker.ModelId));   // FR.34.12: the inherit rule of FR.15.14
			Assert.NotEqual(Constants.SessionEngines.Codex, worker.EngineId);
		}
	}

	// ---- TC.AM.71 ----

	[Fact]
	public void TC_AM_71_the_api_sentence_is_in_the_description_of_the_five_tools()
	{
		var tools = typeof(AgentMcpServer).GetMethod("HandleToolsList", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, null) as JsonNode;

		foreach (var name in new[] { "spawn_session", "create_session", "set_session_model", "orchestrate_parallel", "orchestrate_pipeline" })
		{
			var description = tools!["tools"]!.AsArray().Single(t => t!["name"]!.GetValue<string>() == name)!["description"]!.GetValue<string>();
			// TC.AM.71 amended (FR.16.14, FR.16.15): the API sentence says list_models and every description ends with the provider guidance.
			Assert.Contains("API models (ids starting with api:, from list_models) run through the Claude Code CLI on a hosted provider and bill the user's provider key.", description);
			Assert.DoesNotContain("catalog.get", description);
			Assert.EndsWith(Constants.Agent.ProviderGuidance, description);
		}

		foreach (var name in new[] { "spawn_session", "orchestrate_parallel", "orchestrate_pipeline" })
		{
			var tool = tools!["tools"]!.AsArray().Single(t => t!["name"]!.GetValue<string>() == name)!;
			Assert.Equal("Required. A model id from list_models; checked against your provider and tier (FR.16).", tool["inputSchema"]!["properties"]!["model"]!["description"]!.GetValue<string>());
			Assert.Contains("model", tool["inputSchema"]!["required"]!.AsArray().Select(v => v!.GetValue<string>()));
		}

		var others = tools!["tools"]!.AsArray().Where(t => t!["name"]!.GetValue<string>() is "read_session" or "stop_session" or "list_sessions");
		Assert.All(others, t => Assert.DoesNotContain("api:", t!["description"]!.GetValue<string>()));
	}
}
