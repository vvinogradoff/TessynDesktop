using TessynDesktop.Models;
using TessynDesktop.Services;

namespace TessynDesktop.Tests.ApiModels.Routing;

/// <summary>FR.34.11, FR.34.12, FR.34.19: the CLI environment by route (a pure function over a dictionary).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class ClaudeProcessEnvironmentTests
{
	private const string Token = "gw-token-123";
	private const string ProfileDir = @"C:\Users\x\AppData\Roaming\TessynDesktop\profiles\profile_1";

	private static ApiModelDefinition Model(int? window = null, int? maxOutput = null) => new()
	{
		Id = "api:deepseek-v4-flash", DisplayName = "DeepSeek", EndpointUrl = "https://openrouter.ai/api/v1",
		ModelName = "deepseek/deepseek-v4.1-flash", ApiKeyName = "openrouter", Tier = 1, ContextWindow = window, MaxOutputTokens = maxOutput,
	};

	private static Dictionary<string, string?> Apply(ModelRoute route, Dictionary<string, string?>? inherited = null, string? profile = null,
		string? proxy = null, int port = 48123, string? token = Token)
	{
		var env = inherited ?? [];
		ClaudeProcessEnvironment.Apply(env, route, profile, proxy, port, token);
		return env;
	}

	// ── TC.AM.34 ─────────────────────────────────────────────────────────────────────────────────

	[Fact]
	public void TC_AM_34_an_api_turn_gets_exactly_the_environment_of_the_table()
	{
		var env = Apply(ModelRoute.ForApi(Model(window: 1_000_000, maxOutput: 32_000)), port: 51234);

		Assert.Equal("http://127.0.0.1:51234/api-models/api:deepseek-v4-flash", env["ANTHROPIC_BASE_URL"]);
		Assert.Equal(Token, env["ANTHROPIC_AUTH_TOKEN"]);
		Assert.Equal("", env["ANTHROPIC_API_KEY"]);
		foreach (var name in new[]
		{
			"ANTHROPIC_SMALL_FAST_MODEL", "ANTHROPIC_DEFAULT_HAIKU_MODEL", "ANTHROPIC_DEFAULT_SONNET_MODEL",
			"ANTHROPIC_DEFAULT_OPUS_MODEL", "CLAUDE_CODE_SUBAGENT_MODEL",
		})
			Assert.Equal("api:deepseek-v4-flash", env[name]);
		Assert.Equal("1", env["CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC"]);
		Assert.Equal("1000000", env["CLAUDE_CODE_AUTO_COMPACT_WINDOW"]);
		Assert.Equal("32000", env["CLAUDE_CODE_MAX_OUTPUT_TOKENS"]);
		Assert.DoesNotContain("CLAUDE_CODE_DISABLE_EXPERIMENTAL_BETAS", env.Keys);
		Assert.DoesNotContain("NODE_TLS_REJECT_UNAUTHORIZED", env.Keys);
		Assert.DoesNotContain("NO_PROXY", env.Keys);
	}

	[Fact]
	public void TC_AM_34_the_port_comes_from_the_call_not_from_the_route()
	{
		var route = ModelRoute.ForApi(Model());

		Assert.StartsWith("http://127.0.0.1:1111/", Apply(route, port: 1111)["ANTHROPIC_BASE_URL"]);
		Assert.StartsWith("http://127.0.0.1:2222/", Apply(route, port: 2222)["ANTHROPIC_BASE_URL"]);
	}

	[Fact]
	public void An_api_route_without_a_live_port_or_a_token_cannot_be_started()
	{
		var route = ModelRoute.ForApi(Model());

		var noPort = Assert.Throws<InvalidOperationException>(() => Apply(route, port: 0));
		Assert.Equal(Constants.ApiModels.ListenerDownMessage, noPort.Message);
		Assert.Throws<InvalidOperationException>(() => Apply(route, token: null));
	}

	// ── TC.AM.63 (environment part) ──────────────────────────────────────────────────────────────

	[Fact]
	public void TC_AM_63_the_window_and_the_output_limit_are_set_only_when_the_model_has_them()
	{
		var none = Apply(ModelRoute.ForApi(Model()));
		Assert.DoesNotContain("CLAUDE_CODE_AUTO_COMPACT_WINDOW", none.Keys);
		Assert.DoesNotContain("CLAUDE_CODE_MAX_OUTPUT_TOKENS", none.Keys);

		var windowOnly = Apply(ModelRoute.ForApi(Model(window: 1_000_000)));
		Assert.Equal("1000000", windowOnly["CLAUDE_CODE_AUTO_COMPACT_WINDOW"]);
		Assert.DoesNotContain("CLAUDE_CODE_MAX_OUTPUT_TOKENS", windowOnly.Keys);

		var outputOnly = Apply(ModelRoute.ForApi(Model(maxOutput: 8192)));
		Assert.DoesNotContain("CLAUDE_CODE_AUTO_COMPACT_WINDOW", outputOnly.Keys);
		Assert.Equal("8192", outputOnly["CLAUDE_CODE_MAX_OUTPUT_TOKENS"]);
	}

	// ── TC.AM.35 ─────────────────────────────────────────────────────────────────────────────────

	private static Dictionary<string, string?> Inherited() => new()
	{
		["ANTHROPIC_API_KEY"] = "sk-test-stray",
		["ANTHROPIC_BASE_URL"] = "https://stray.example",
		["ANTHROPIC_AUTH_TOKEN"] = "stray-token",
		["CLAUDE_CODE_SOMETHING"] = "1",
		["claude_code_lowercase"] = "1",
		["CLAUDECODE"] = "1",
		["PATH"] = @"C:\bin",
	};

	[Theory]
	[InlineData(ModelRouteKind.Anthropic)]
	[InlineData(ModelRouteKind.Ollama)]
	[InlineData(ModelRouteKind.Api)]
	public void TC_AM_35_inherited_anthropic_and_claude_code_variables_do_not_reach_the_cli_on_any_route(ModelRouteKind kind)
	{
		var route = kind switch
		{
			ModelRouteKind.Ollama => ModelRoute.ForOllama("http://localhost:11434"),
			ModelRouteKind.Api => ModelRoute.ForApi(Model()),
			_ => ModelRoute.Anthropic,
		};

		var env = Apply(route, Inherited());

		Assert.DoesNotContain("sk-test-stray", env.Values);
		Assert.DoesNotContain("https://stray.example", env.Values);
		Assert.DoesNotContain("stray-token", env.Values);
		Assert.DoesNotContain("CLAUDE_CODE_SOMETHING", env.Keys);
		Assert.DoesNotContain("claude_code_lowercase", env.Keys);
		Assert.DoesNotContain("CLAUDECODE", env.Keys);
		Assert.Equal(@"C:\bin", env["PATH"]);
	}

	[Fact]
	public void TC_AM_35_with_a_proxy_the_api_cli_gets_the_proxy_variables_and_no_proxy_for_the_gateway()
	{
		var env = Apply(ModelRoute.ForApi(Model()), proxy: "http://proxy.corp:3128");

		Assert.Equal("http://proxy.corp:3128", env["HTTPS_PROXY"]);
		Assert.Equal("http://proxy.corp:3128", env["HTTP_PROXY"]);
		Assert.Equal("127.0.0.1,localhost", env["NO_PROXY"]);
		Assert.DoesNotContain("NODE_TLS_REJECT_UNAUTHORIZED", env.Keys);
	}

	[Fact]
	public void TC_AM_35_without_a_proxy_no_proxy_variable_is_set()
	{
		var env = Apply(ModelRoute.ForApi(Model()), proxy: "  ");

		Assert.DoesNotContain("HTTPS_PROXY", env.Keys);
		Assert.DoesNotContain("HTTP_PROXY", env.Keys);
		Assert.DoesNotContain("NO_PROXY", env.Keys);
	}

	[Fact]
	public void A_proxy_inherited_from_the_daemon_never_catches_the_gateway_hop()
	{
		var env = Apply(ModelRoute.ForApi(Model()), new Dictionary<string, string?> { ["HTTPS_PROXY"] = "http://daemon-proxy:1" });

		Assert.Equal("127.0.0.1,localhost", env["NO_PROXY"]);
	}

	[Fact]
	public void TC_AM_35_the_ollama_route_keeps_its_variables()
	{
		var env = Apply(ModelRoute.ForOllama("http://localhost:11434/"), proxy: "http://proxy.corp:3128");

		Assert.Equal("http://localhost:11434", env["ANTHROPIC_BASE_URL"]);
		Assert.Equal("ollama", env["ANTHROPIC_AUTH_TOKEN"]);
		Assert.Equal("ollama", env["ANTHROPIC_API_KEY"]);
		Assert.DoesNotContain("ANTHROPIC_SMALL_FAST_MODEL", env.Keys);
		Assert.DoesNotContain("HTTPS_PROXY", env.Keys);
		Assert.DoesNotContain("NODE_TLS_REJECT_UNAUTHORIZED", env.Keys);
	}

	[Fact]
	public void The_anthropic_route_keeps_its_variables()
	{
		var env = Apply(ModelRoute.Anthropic, profile: ProfileDir, proxy: "http://proxy.corp:3128");

		Assert.Equal(ProfileDir, env["CLAUDE_CONFIG_DIR"]);
		Assert.Equal(Constants.ClaudeAssist.PreferredModelId, env["ANTHROPIC_SMALL_FAST_MODEL"]);
		Assert.Equal("http://proxy.corp:3128", env["HTTPS_PROXY"]);
		Assert.Equal("0", env["NODE_TLS_REJECT_UNAUTHORIZED"]);
		Assert.DoesNotContain("ANTHROPIC_BASE_URL", env.Keys);
		Assert.DoesNotContain("ANTHROPIC_AUTH_TOKEN", env.Keys);
	}

	// ── TC.AM.37 (the environment part): the profile folder for every route ─────────────────────

	[Fact]
	public void TC_AM_37_every_route_runs_with_the_profile_folder_and_the_default_profile_leaves_it_unset()
	{
		foreach (var route in new[] { ModelRoute.Anthropic, ModelRoute.ForOllama("http://localhost:11434"), ModelRoute.ForApi(Model()) })
		{
			Assert.Equal(ProfileDir, Apply(route, profile: ProfileDir)["CLAUDE_CONFIG_DIR"]);
			Assert.DoesNotContain("CLAUDE_CONFIG_DIR", Apply(route, profile: null).Keys);
			Assert.DoesNotContain("CLAUDE_CONFIG_DIR", Apply(route, profile: "").Keys);
		}
	}

	[Fact]
	public void No_route_ever_puts_a_provider_key_in_the_environment()
	{
		// The environment function is never given a key value; the gateway token is the only credential of an API turn.
		var env = Apply(ModelRoute.ForApi(Model()), proxy: "http://p:1", profile: ProfileDir);

		Assert.DoesNotContain(env.Values, v => v != null && v.Contains("sk-test", StringComparison.Ordinal));
		Assert.Equal(Token, env["ANTHROPIC_AUTH_TOKEN"]);
		Assert.Equal("", env["ANTHROPIC_API_KEY"]);
	}
}
