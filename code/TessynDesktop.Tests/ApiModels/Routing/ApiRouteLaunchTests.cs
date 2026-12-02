using TessynDesktop.Models;
using TessynDesktop.Services;
using TessynDesktop.Services.ApiModels;

namespace TessynDesktop.Tests.ApiModels.Routing;

/// <summary>
/// The launch path end to end with a fake <c>claude</c> executable (FR.34.11, FR.34.12, FR.34.14, FR.34.17, FR.34.26): the real launcher and
/// process manager, the real route resolver, registry and token registry.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class ApiRouteLaunchTests : IDisposable
{
	private const string NodeId = "node-1";
	private const string Profile1 = @"C:\profiles\profile_1";

	private readonly ApiRouteEnv _env = new();
	private readonly FakeClaudeCli _cli = new();
	private readonly RecordingTokenRegistry _tokens = new();
	private readonly ReadTrapKeyStore _trap;
	private readonly string _profiles;

	public ApiRouteLaunchTests()
	{
		_trap = new ReadTrapKeyStore(_env.Keys);
		// A profile folder per test run, so the fake's conversations are isolated.
		_profiles = Path.Combine(_cli.Dir, "profiles");
	}

	public void Dispose()
	{
		_env.Dispose();
		_cli.Dispose();
	}

	private string Profile(string name) => Path.Combine(_profiles, name);

	private ClaudeProcessManager NewManager(string? proxy = null)
	{
		_env.Settings.Settings.HttpsProxy = proxy ?? string.Empty;
		return new ClaudeProcessManager(_env.Settings,
			new ClaudeProcessLauncher(_env.Settings, _tokens, new Lazy<IAgentMcpServer>(() => _env.Listener)));
	}

	private ModelRoute Route(string modelId) => _env.Resolver.Resolve(modelId).Route!;

	private async Task<List<ClaudeStreamEvent>> RunAsync(ClaudeProcessManager manager, ModelRoute route, string modelId, string? sessionId = null,
		string? profile = null, string? mcpConfig = null)
	{
		var events = new List<ClaudeStreamEvent>();
		using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
		await manager.SendMessageAsync(_cli.Dir, _cli.ClaudePath, sessionId, "hello", events.Add, model: modelId, profileConfigDir: profile,
			mcpConfigPath: mcpConfig, route: route, nodeId: NodeId, cancellationToken: cts.Token);
		return events;
	}

	// ── TC.AM.34 (the launcher reads the port at spawn time) ─────────────────────────────────────

	[Fact]
	public async Task TC_AM_34_the_cli_of_an_api_turn_gets_the_gateway_environment_with_the_live_port()
	{
		var manager = NewManager();

		_env.Listener.Port = 50101;
		await RunAsync(manager, Route(ApiRouteEnv.ModelId), ApiRouteEnv.ModelId);
		_env.Listener.Port = 50202; // the listener restarted on another port
		await RunAsync(manager, Route(ApiRouteEnv.ModelId), ApiRouteEnv.ModelId);

		var runs = _cli.Runs();
		Assert.Equal("http://127.0.0.1:50101/api-models/api:deepseek-v4-flash", runs[0].Record.EnvOrNull("ANTHROPIC_BASE_URL"));
		Assert.Equal("http://127.0.0.1:50202/api-models/api:deepseek-v4-flash", runs[1].Record.EnvOrNull("ANTHROPIC_BASE_URL"));
		Assert.Contains("--model api:deepseek-v4-flash", runs[0].Record.Args);
		Assert.Equal("1000000", runs[0].Record.EnvOrNull("CLAUDE_CODE_AUTO_COMPACT_WINDOW"));
		Assert.Equal("32000", runs[0].Record.EnvOrNull("CLAUDE_CODE_MAX_OUTPUT_TOKENS"));
		Assert.Null(runs[0].Record.EnvOrNull("CLAUDE_CODE_DISABLE_EXPERIMENTAL_BETAS"));
	}

	[Fact]
	public async Task A_gateway_token_is_minted_per_process_for_the_node_and_model_and_revoked_when_it_exits()
	{
		var manager = NewManager();

		await RunAsync(manager, Route(ApiRouteEnv.ModelId), ApiRouteEnv.ModelId);
		await RunAsync(manager, Route(ApiRouteEnv.ModelId), ApiRouteEnv.ModelId);

		var runs = _cli.Runs();
		Assert.Equal(2, _tokens.Minted.Count);
		for (var i = 0; i < 2; i++)
		{
			var (nodeId, modelId, token) = _tokens.Minted[i];
			Assert.Equal((NodeId, ApiRouteEnv.ModelId), (nodeId, modelId));
			Assert.Equal(token, runs[i].Record.EnvOrNull("ANTHROPIC_AUTH_TOKEN"));
			Assert.True(await _tokens.WaitRevokedAsync(token), "the token must die with its process");
		}
		Assert.NotEqual(_tokens.Minted[0].Token, _tokens.Minted[1].Token);
	}

	[Fact]
	public async Task The_token_is_valid_for_the_node_and_the_model_while_the_process_runs()
	{
		var manager = NewManager();
		ApiGatewayGrant? seen = null;
		var events = new List<ClaudeStreamEvent>();

		// Observe the grant from inside the turn: the first event arrives while the process is still alive.
		await manager.SendMessageAsync(_cli.Dir, _cli.ClaudePath, null, "hello", e =>
		{
			events.Add(e);
			if (seen == null && _tokens.Minted.Count > 0)
				seen = _tokens.Validate(_tokens.Minted[0].Token);
		}, model: ApiRouteEnv.ModelId, route: Route(ApiRouteEnv.ModelId), nodeId: NodeId);

		Assert.Equal(new ApiGatewayGrant(NodeId, ApiRouteEnv.ModelId), seen);
	}

	[Fact]
	public async Task A_listener_that_went_down_since_the_route_was_resolved_fails_the_launch_and_no_process_starts()
	{
		var manager = NewManager();
		var route = Route(ApiRouteEnv.ModelId);
		_env.Listener.Port = 0;

		var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => RunAsync(manager, route, ApiRouteEnv.ModelId));

		Assert.Equal(Constants.ApiModels.ListenerDownMessage, ex.Message);
		Assert.Empty(_cli.Runs());
		Assert.Empty(_tokens.Minted);
	}

	[Fact]
	public async Task A_process_that_cannot_start_leaves_no_live_token()
	{
		var manager = NewManager();
		var events = new List<ClaudeStreamEvent>();

		await manager.SendMessageAsync(_cli.Dir, Path.Combine(_cli.Dir, "does-not-exist.exe"), null, "hello", events.Add,
			model: ApiRouteEnv.ModelId, route: Route(ApiRouteEnv.ModelId), nodeId: NodeId);

		Assert.Contains(events, e => e.IsError);
		Assert.NotEmpty(_tokens.Minted);
		Assert.All(_tokens.Minted, m => Assert.Null(_tokens.Validate(m.Token)));
	}

	// ── TC.AM.35 (a real process) ────────────────────────────────────────────────────────────────

	[Fact]
	public async Task TC_AM_35_a_stray_key_in_the_daemons_own_environment_does_not_reach_the_cli()
	{
		var manager = NewManager(proxy: "http://proxy.corp:3128");
		Environment.SetEnvironmentVariable("ANTHROPIC_API_KEY", "sk-test-stray-from-daemon");
		Environment.SetEnvironmentVariable("CLAUDE_CODE_SOMETHING", "1");
		try
		{
			await RunAsync(manager, Route(ApiRouteEnv.ModelId), ApiRouteEnv.ModelId);
			await RunAsync(manager, ModelRoute.Anthropic, "claude-sonnet-5-5");
		}
		finally
		{
			Environment.SetEnvironmentVariable("ANTHROPIC_API_KEY", null);
			Environment.SetEnvironmentVariable("CLAUDE_CODE_SOMETHING", null);
		}

		var runs = _cli.Runs();
		Assert.DoesNotContain("sk-test-stray-from-daemon", _cli.AllRecordsText());
		Assert.All(runs, r => Assert.Null(r.Record.EnvOrNull("CLAUDE_CODE_SOMETHING")));
		Assert.Equal("127.0.0.1,localhost", runs[0].Record.EnvOrNull("NO_PROXY"));
		Assert.Equal("http://proxy.corp:3128", runs[0].Record.EnvOrNull("HTTPS_PROXY"));
		Assert.NotEqual("sk-test-stray-from-daemon", runs[1].Record.EnvOrNull("ANTHROPIC_API_KEY"));
	}

	// ── TC.AM.36 ─────────────────────────────────────────────────────────────────────────────────

	[Fact]
	public async Task TC_AM_36_the_provider_key_is_in_no_environment_variable_argument_or_mcp_config()
	{
		// The registry the resolver uses reads the key store through a trap: only Exists() may be asked.
		var registry = new ApiModelRegistry(_env.Settings, _trap);
		var resolver = new ModelRouteResolver(_env.Settings, null, registry, new Lazy<IAgentMcpServer>(() => _env.Listener));
		var mcpConfig = Path.Combine(_cli.Dir, "node-1.json");
		File.WriteAllText(mcpConfig, """{"mcpServers":{"cmx":{"type":"http","url":"http://127.0.0.1:48123/mcp","headers":{"X-CMX-Token":"agent-token"}}}}""");
		var manager = NewManager();

		var events = await RunAsync(manager, resolver.Resolve(ApiRouteEnv.ModelId).Route!, ApiRouteEnv.ModelId, mcpConfig: mcpConfig);

		var record = _cli.Single();
		Assert.DoesNotContain(ApiRouteEnv.KeyValue, record.Args);
		Assert.All(record.Env.Values, v => Assert.DoesNotContain(ApiRouteEnv.KeyValue, v));
		Assert.DoesNotContain(ApiRouteEnv.KeyValue, File.ReadAllText(mcpConfig));
		Assert.DoesNotContain(ApiRouteEnv.KeyValue, string.Join('\n', events.Select(e => e.Content)));
		Assert.Contains("--mcp-config", record.Args);
		Assert.Equal(0, _trap.Loads);
	}

	// ── TC.AM.37 ─────────────────────────────────────────────────────────────────────────────────

	[Fact]
	public async Task TC_AM_37_the_profile_folder_is_the_config_dir_on_every_route_and_a_conversation_survives_the_model_switches()
	{
		var manager = NewManager();
		var profile = Profile("profile_1");

		// The conversation starts on Claude, in profile_1.
		var first = await RunAsync(manager, ModelRoute.Anthropic, "claude-sonnet-5-5", profile: profile);
		var sessionId = first.Single(e => e.Type == "result").SessionId!;

		// ...continues on the API model, then on a local model, then back on Claude; --resume finds it each time.
		var onApi = await RunAsync(manager, Route(ApiRouteEnv.ModelId), ApiRouteEnv.ModelId, sessionId, profile);
		var onOllama = await RunAsync(manager, ModelRoute.ForOllama("http://localhost:11434"), "gemma4:26b", sessionId, profile);
		var back = await RunAsync(manager, ModelRoute.Anthropic, "claude-sonnet-5-5", sessionId, profile);

		var runs = _cli.Runs();
		Assert.All(runs, r => Assert.Equal(profile, r.Record.EnvOrNull("CLAUDE_CONFIG_DIR")));
		Assert.All(runs.Skip(1), r => Assert.True(r.Record.Found, "--resume must find the conversation in the profile folder"));
		Assert.All(new[] { onApi, onOllama, back }, events => Assert.DoesNotContain(events, e => e.IsError));
	}

	[Fact]
	public async Task TC_AM_37_the_default_profile_leaves_the_config_dir_unset_on_every_route()
	{
		var manager = NewManager();

		// The daemon may itself run inside a CLI that has the variable; the launcher inherits it as it always did.
		var inherited = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
		Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", null);
		try
		{
			await RunAsync(manager, ModelRoute.Anthropic, "claude-sonnet-5-5");
			await RunAsync(manager, ModelRoute.ForOllama("http://localhost:11434"), "gemma4:26b");
			await RunAsync(manager, Route(ApiRouteEnv.ModelId), ApiRouteEnv.ModelId);
		}
		finally
		{
			Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", inherited);
		}

		Assert.All(_cli.Runs(), r => Assert.Null(r.Record.EnvOrNull("CLAUDE_CONFIG_DIR")));
	}

	// ── The process manager and the interface: a route-less call is the Anthropic route ──────────

	[Fact]
	public async Task A_call_without_a_route_runs_on_the_anthropic_route()
	{
		var manager = NewManager();
		var events = new List<ClaudeStreamEvent>();

		await manager.SendMessageAsync(_cli.Dir, _cli.ClaudePath, null, "hello", events.Add, model: "claude-sonnet-5-5");

		var record = _cli.Single();
		Assert.Null(record.EnvOrNull("ANTHROPIC_BASE_URL"));
		Assert.Equal(Constants.ClaudeAssist.PreferredModelId, record.EnvOrNull("ANTHROPIC_SMALL_FAST_MODEL"));
	}
}
