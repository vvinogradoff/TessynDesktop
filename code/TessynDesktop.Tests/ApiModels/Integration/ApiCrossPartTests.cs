using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using TessynDesktop.Models;
using TessynDesktop.Services;
using TessynDesktop.Services.ApiModels;
using TessynDesktop.Tests.ApiModels.Gateway;
using TessynDesktop.Tests.ApiModels.Routing;
using TessynDesktop.Tests.Services;

namespace TessynDesktop.Tests.ApiModels.Integration;

/// <summary>
/// The tests that need all four parts together (FR.34.14, FR.34.17, FR.34.22, FR.34.26): a real route resolver, process manager and launcher start the fake
/// <c>claude</c>, which calls the real gateway on a real listener with its own gateway token; the gateway calls fake upstream A with the provider key.
/// TC.AM.47 (lifecycle), 62, 70, 78 and 79.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class ApiCrossPartTests : IDisposable
{
	private const string UpstreamAnswer = """{"id":"msg_1","type":"message","role":"assistant","content":[{"type":"text","text":"from upstream A"}],"stop_reason":"end_turn","usage":{"input_tokens":7,"output_tokens":9}}""";

	private readonly GatewayTestEnv _env = new();
	private readonly FakeClaudeCli _cli = new();
	private readonly MintLog _tokens;
	private readonly string _workDir;
	private readonly SessionFileService _files;
	private readonly SessionRegistry _sessions;
	private readonly AttentionTestEnv _attention = new();
	private readonly ClaudeProcessManager _manager;
	private readonly SessionTurnService _turns;
	private readonly AgentMcpServer _server = null!;
	private readonly DirectoryNodeModel _dir;

	public ApiCrossPartTests()
	{
		// The environment's own listener is replaced by one whose turn service is the real one.
		_env.Server.Stop();
		_env.UpstreamA.Script = ctx => ctx.JsonAsync(200, UpstreamAnswer);
		_env.Settings.Settings.ClaudePath = _cli.ClaudePath;
		_cli.GatewayMode = "call";
		_tokens = new MintLog(_env.Tokens);
		_workDir = Path.Combine(_env.Root, "work");
		Directory.CreateDirectory(_workDir);
		Directory.CreateDirectory(Path.Combine(_env.Root, "sessions"));

		_files = new SessionFileService(_env.Settings);
		_sessions = new SessionRegistry(_env.Settings, _files, new FakeDirectoryLabelService(), new FakeClaudeSessionStatusService());
		var models = new ClaudeModelService(new NoOllama(), _env.Settings, new QueueingUiDispatcher(), _env.Registry);
		var catalog = new SessionModelCatalog(models);
		var profiles = new TempProfileService(Path.Combine(_env.Root, "profiles"));
		var listener = new Lazy<IAgentMcpServer>(() => _server);
		_manager = new ClaudeProcessManager(_env.Settings, new ClaudeProcessLauncher(_env.Settings, _tokens, listener));
		var resolver = new ModelRouteResolver(_env.Settings, models, _env.Registry, listener);
		_turns = new SessionTurnService(
			TestEngines.Claude(new FakeStreamingManagerForTurnService(), _manager, _files, _env.Settings, new FakeSessionStatusServiceForTurnService(), listener),
			_files, _env.Settings, profiles, _sessions, models,
			new Lazy<ITelegramBridgeService>(() => new FakeBridgeForTurnService()), _attention.Service, TagTestEnv.Unused(),
			new ProfileLabelService(profiles, _env.Settings), routes: resolver);
		_server = new AgentMcpServer(
			_env.Settings, new Lazy<ISessionTurnService>(() => _turns), new Lazy<ISchedulerService>(() => new RecordingScheduler()),
			_sessions, _files, models, new TdcpServer(null!, null!, "tdcp-test-token"), configMerger: new NoRegistryServers(),
			new FakeTelegramBridge(), new FakeNotificationService(), new FakeDirectoryLabelService(), _attention.Service, TagTestEnv.Unused(),
			profiles: new ProfileResolver(_env.Settings, profiles), sessionModels: catalog,
			tiers: new ModelTierResolver(_env.Settings, catalog, _env.Registry), apiModels: _env.Registry, apiGateway: _env.Gateway);
		_server.Start();
		Assert.True(_server.Port > 0);
		_dir = _sessions.AddDirectory(_workDir);
	}

	public void Dispose()
	{
		try { _server.Stop(); } catch { /* best effort */ }
		_attention.Dispose();
		_env.Dispose();
		_cli.Dispose();
	}

	/// <summary>No external MCP servers: the agent config holds the cmx server only.</summary>
	private sealed class NoRegistryServers : IMcpConfigMerger
	{
		public Task<Dictionary<string, object>> BuildRegistryServersAsync(IReadOnlyList<ExternalMcpServerModel> entries, CancellationToken cancellationToken = default) =>
			Task.FromResult(new Dictionary<string, object>());
	}

	private sealed class NoOllama : IOllamaModelService
	{
		public Task<IReadOnlyList<ClaudeModelInfo>> GetModelsAsync(string baseUrl, CancellationToken cancellationToken = default) =>
			Task.FromResult<IReadOnlyList<ClaudeModelInfo>>([]);
	}

	/// <summary>Remembers every mint and passes it on to the registry the gateway validates with.</summary>
	private sealed class MintLog(IApiGatewayTokenRegistry inner) : IApiGatewayTokenRegistry
	{
		public List<(string NodeId, string ModelId, string Token)> Minted { get; } = [];

		public string Mint(string nodeId, string modelId)
		{
			var token = inner.Mint(nodeId, modelId);
			lock (Minted)
				Minted.Add((nodeId, modelId, token));
			return token;
		}

		public void Revoke(string token) => inner.Revoke(token);

		public ApiGatewayGrant? Validate(string? token) => inner.Validate(token);
	}

	private SessionNodeModel ApiSession(string name, string? modelId = null)
	{
		var node = _sessions.AddSession(_dir, name);
		node.ModelId = modelId ?? _env.ModelAId;
		return node;
	}

	private IEnumerable<string> DataRootFiles() => Directory.EnumerateFiles(_env.Root, "*", SearchOption.AllDirectories);

	private static string ReadShared(string path)
	{
		using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
		using var reader = new StreamReader(stream);
		return reader.ReadToEnd();
	}

	// ---- TC.AM.78 ----

	[Fact]
	public async Task TC_AM_78_after_a_full_api_turn_neither_the_provider_key_nor_the_gateway_token_is_in_any_file_or_output()
	{
		var node = ApiSession("S");
		var result = await _turns.RunTurnAsync(node, "hello", TurnSource.Scheduled);

		Assert.False(result.IsError, result.ErrorMessage);
		Assert.Contains("from upstream A", result.AssistantText);                       // the turn really went CLI -> gateway -> upstream A
		var token = Assert.Single(_tokens.Minted).Token;
		var upstream = Assert.Single(_env.UpstreamA.Requests);
		Assert.Contains(GatewayTestEnv.TestKey, string.Concat(upstream.Headers.Values));  // the key reached the provider...
		Assert.DoesNotContain(token, string.Concat(upstream.Headers.Values));             // ...and the token did not

		var files = DataRootFiles().ToList();
		Assert.Contains(files, f => f.EndsWith(".txt", StringComparison.OrdinalIgnoreCase));   // the session file is among them
		foreach (var file in files)
		{
			var text = ReadShared(file);
			Assert.DoesNotContain(GatewayTestEnv.TestKey, text, StringComparison.Ordinal);
			Assert.DoesNotContain(token, text, StringComparison.Ordinal);
		}

		var output = result.AssistantText + result.ErrorMessage;
		Assert.DoesNotContain(GatewayTestEnv.TestKey, output);
		Assert.DoesNotContain(token, output);
		Assert.DoesNotContain(GatewayTestEnv.TestKey, _cli.AllRecordsText());   // the CLI's environment holds the token, never the key
		foreach (var model in _env.Registry.GetAll())
			Assert.DoesNotContain(GatewayTestEnv.TestKey, JsonSerializer.Serialize(model));
	}

	// ---- TC.AM.79 ----

	[Fact]
	public async Task TC_AM_79_a_model_that_prints_its_environment_shows_the_gateway_token_and_never_the_provider_key()
	{
		_cli.GatewayMode = "env";
		var node = ApiSession("S");

		var result = await _turns.RunTurnAsync(node, "run env", TurnSource.Scheduled);

		Assert.False(result.IsError, result.ErrorMessage);
		var token = Assert.Single(_tokens.Minted).Token;
		var transcript = ReadShared(_files.GetFullPath(node.FileName));
		Assert.Contains("ANTHROPIC_AUTH_TOKEN=" + token, transcript);
		Assert.Contains("ANTHROPIC_BASE_URL=http://127.0.0.1:" + _server.Port + "/api-models/" + _env.ModelAId, transcript);
		Assert.DoesNotContain(GatewayTestEnv.TestKey, transcript);
		Assert.DoesNotContain(token, string.Concat(_env.UpstreamA.Requests.SelectMany(r => r.Headers.Values)));   // the provider never saw the token

		// The token died with its process (TC.AM.40, TC.AM.79).
		using var late = await _env.PostAsync(_env.ModelAId, GatewayTestEnv.CliBody(), bearer: token);
		Assert.Equal(HttpStatusCode.Unauthorized, late.StatusCode);
	}

	// ---- TC.AM.70, TC.AM.62 ----

	[Fact]
	public async Task TC_AM_70_an_api_turn_reports_the_clis_tokens_and_no_cost()
	{
		var result = await _turns.RunTurnAsync(ApiSession("S"), "hello", TurnSource.Orchestrated);

		Assert.Equal((7, 9), (result.InputTokens, result.OutputTokens));
		Assert.Equal(0, result.CostUsd);   // the fake CLI claims $0.11: an API turn bills the provider, not Claude (FR.34.17)
	}

	[Fact]
	public async Task TC_AM_70_three_orchestrated_api_workers_run_at_once_each_with_its_own_gateway_token()
	{
		var sup = _sessions.AddSession(_dir, "Sup");
		sup.ModelId = "claude-opus-5-5";

		var result = await _server.HandleToolCallAsync(Call("orchestrate_parallel", ("model", _env.ModelAId), ("tasks", Tasks(3))), sup);

		var text = result["content"]![0]!["text"]!.GetValue<string>();
		Assert.Equal(3, Count(text, "_tokens: in=7 out=9_"));
		Assert.Equal(3, Count(text, "from upstream A"));
		var minted = _tokens.Minted.ToList();
		Assert.Equal(3, minted.Count);
		Assert.Equal(3, minted.Select(m => m.Token).Distinct().Count());
		Assert.Equal(3, minted.Select(m => m.NodeId).Distinct().Count());
		Assert.All(minted, m => Assert.Equal(_env.ModelAId, m.ModelId));
		Assert.Equal(3, _env.UpstreamA.Requests.Count);
	}

	[Fact]
	public async Task TC_AM_62_the_budget_counts_the_tokens_the_cli_reported_and_stops_further_workers()
	{
		var sup = _sessions.AddSession(_dir, "Sup");
		sup.ModelId = "claude-opus-5-5";
		var slots = Constants.Agent.MaxConcurrentWorkers;

		// Each worker uses 7 + 9 = 16 tokens; the first slots are all taken at once, the worker after them finds the budget spent.
		var result = await _server.HandleToolCallAsync(Call("orchestrate_parallel", ("model", _env.ModelAId), ("budgetTokens", 10), ("tasks", Tasks(slots + 1))), sup);

		var text = result["content"]![0]!["text"]!.GetValue<string>();
		var ran = Count(text, "_tokens: in=7 out=9_");
		var stopped = Count(text, "[budget-exhausted]");
		Assert.Equal(slots + 1, ran + stopped);
		Assert.True(stopped >= 1, "the worker that waited for a free slot must find the budget spent");
		Assert.True(ran >= 1);
		Assert.Equal(ran, _tokens.Minted.Count);   // a stopped worker never started a process
	}

	// ---- TC.AM.82 (the integration part: the same flow as the WPF E2E, without the window) ----

	[Fact]
	public async Task TC_AM_82_an_openai_type_model_answers_through_the_translator_with_its_thinking_and_its_tool_call()
	{
		_cli.GatewayMode = "sse";
		var recorded = TessynDesktop.Tests.ApiModels.Translation.TranslationFixtures.OpenAi("C5a-reasoning-object-high.stream.response.sse");
		_env.UpstreamB.Script = ctx => ctx.StreamAsync(SseEvents(recorded));

		var result = await _turns.RunTurnAsync(ApiSession("S", _env.ModelBId), "hello", TurnSource.Scheduled);

		Assert.False(result.IsError, result.ErrorMessage);
		Assert.Contains("thinking: The user asks", result.AssistantText);   // the thinking text of the recorded stream reached the CLI as Anthropic thinking deltas
		Assert.Contains("[tool_use get_weather]", result.AssistantText);
		var seen = Assert.Single(_env.UpstreamB.Requests);
		Assert.Equal("/v1/chat/completions", seen.PathAndQuery);
		Assert.Equal("Bearer " + GatewayTestEnv.TestKey, seen.Header("Authorization"));
		Assert.Equal("get_weather", (string)seen.BodyJson!["tools"]![0]!["function"]!["name"]!);   // the CLI's tool arrived in the OpenAI shape
		Assert.Equal(0, result.CostUsd);
	}

	// ---- TC.AM.47 with the real process lifecycle ----

	[Fact]
	public async Task TC_AM_47_stopping_the_turn_kills_the_cli_and_the_gateway_cancels_the_upstream_request()
	{
		_cli.GatewayMode = "hang";
		_env.UpstreamA.Script = ctx => ctx.StreamForeverAsync(TimeSpan.FromMilliseconds(40));
		using var cts = new CancellationTokenSource();
		var route = new ModelRouteResolver(_env.Settings, null, _env.Registry, new Lazy<IAgentMcpServer>(() => _server)).Resolve(_env.ModelAId).Route!;
		var run = _manager.SendMessageAsync(_cli.Dir, _cli.ClaudePath, null, "hello", _ => { }, model: _env.ModelAId, route: route, nodeId: "node-stop", cancellationToken: cts.Token);

		await _env.UpstreamA.FirstChunkSent.WaitAsync(TimeSpan.FromSeconds(30));
		var clock = System.Diagnostics.Stopwatch.StartNew();
		cts.Cancel();   // Stop

		await _env.UpstreamA.ClientDisconnected.WaitAsync(TimeSpan.FromSeconds(10));
		Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3), $"the upstream request was cancelled after {clock.ElapsedMilliseconds} ms");
		try { await run.WaitAsync(TimeSpan.FromSeconds(10)); } catch (OperationCanceledException) { /* the turn is cancelled */ }
		var token = Assert.Single(_tokens.Minted).Token;
		using var late = await _env.PostAsync(_env.ModelAId, GatewayTestEnv.CliBody(), bearer: token);
		Assert.Equal(HttpStatusCode.Unauthorized, late.StatusCode);   // the token is revoked with the process
	}

	/// <summary>The events of a recorded stream, one chunk each (the upstream flushes event by event).</summary>
	private static IEnumerable<string> SseEvents(string recorded) =>
		recorded.Replace("\r\n", "\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries).Select(e => e + "\n\n");

	private static int Count(string text, string part) => (text.Length - text.Replace(part, "").Length) / part.Length;

	private static JsonNode Tasks(int count) =>
		new JsonArray([.. Enumerable.Range(1, count).Select(i => (JsonNode)new JsonObject { ["name"] = "W" + i, ["prompt"] = "go" })]);

	private static JsonNode Call(string tool, params (string Key, JsonNode? Value)[] pairs)
	{
		var args = new JsonObject();
		foreach (var (key, value) in pairs)
			args[key] = value;
		return new JsonObject { ["name"] = tool, ["arguments"] = args };
	}
}
