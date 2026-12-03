using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Xunit;
using static TessynDesktop.Tests.Services.Orchestration.McpOrchestrationEnv;
using static TessynDesktop.Tests.Services.Orchestration.OrchestrationFixture;

namespace TessynDesktop.Tests.Services.Orchestration;

/// <summary>
/// TC.DOM.41: Fixture E over the real loopback MCP listener with real agent tokens. The callers Cl, ClS, Gp, Ap and Lo call <c>list_models</c>,
/// <c>spawn_session</c> and <c>orchestrate_parallel</c> over HTTP; the outcomes of TC.DOM.11, TC.DOM.12 and TC.DOM.26 are the same as through the
/// handlers, and the refusal reaches the caller as the tool's error text.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class McpOrchestrationE2ETests : IAsyncLifetime
{
	private McpOrchestrationEnv _e = null!;

	public async Task InitializeAsync()
	{
		_e = await McpOrchestrationEnv.CreateAsync();
		_e.Listen();
	}

	public Task DisposeAsync()
	{
		_e.Dispose();
		return Task.CompletedTask;
	}

	private static JsonObject Spawn(string name, string? model)
	{
		var args = Args(("name", name));
		args["model"] = model;
		return args;
	}

	private static JsonObject Parallel(string model, params string[] names)
	{
		var args = Args(("tasks", Tasks(names)));
		args["model"] = model;
		return args;
	}

	[Fact]
	public async Task TC_DOM_41_every_caller_lists_its_models_over_HTTP()
	{
		foreach (var (caller, first) in new[]
		         {
			         (_e.Cl, "You: claude-opus-5-5 (Opus 5.5), Claude (Anthropic), tier 3 (orchestrator)."),
			         (_e.ClS, "You: claude-sonnet-5-5 (Sonnet 5.5), Claude (Anthropic), tier 2 (worker)."),
			         (_e.Gp, "You: gpt-x-astra (GPT-X-ASTRA), GPT (ChatGPT plan), tier 3 (orchestrator)."),
			         (_e.Ap, "You: api:kimi-k3 (Kimi K3), API: openrouter.ai, key 'openrouter', tier 3 (orchestrator)."),
			         (_e.Lo, "You: qwen3-coder:30b (qwen3-coder:30b), Local (Ollama), tier 0 (simplest tasks)."),
		         })
			Assert.StartsWith(first, await _e.HttpCallAsync(caller, "list_models", new JsonObject()));
	}

	[Fact]
	public async Task TC_DOM_41_spawn_session_allowed_and_refused_over_HTTP_matches_the_handlers()
	{
		var allowed = await _e.HttpCallAsync(_e.Cl, "spawn_session", Spawn("S", Sonnet));
		Assert.StartsWith("Session 'S' created", allowed);
		Assert.Equal(Sonnet, _e.Find("S")!.ModelId);

		var before  = _e.Count;
		var refused = await _e.HttpCallAsync(_e.Cl, "spawn_session", Spawn("G", "gpt-x-sol"));
		Assert.StartsWith("Error: Not allowed: a session on 'claude-opus-5-5' (Claude (Anthropic)) may not start 'gpt-x-sol' (GPT (ChatGPT plan)).", refused);
		Assert.Equal(before, _e.Count);

		Assert.StartsWith("Error: Not allowed: a session on 'gpt-x-astra' (GPT (ChatGPT plan)) may not start 'claude-sonnet-5-5' (Claude (Anthropic)).", await _e.HttpCallAsync(_e.Gp, "spawn_session", Spawn("A", Sonnet)));
		Assert.StartsWith("Error: Not allowed: a session on 'api:kimi-k3' (API: openrouter.ai, key 'openrouter') may not start 'api:other-key' (API: openrouter.ai, key 'deepseek').", await _e.HttpCallAsync(_e.Ap, "spawn_session", Spawn("B", "api:other-key")));
		Assert.StartsWith("Session 'C' created", await _e.HttpCallAsync(_e.Ap, "spawn_session", Spawn("C", "api:deepseek-flash")));
		Assert.StartsWith("Error: Unknown model 'some-id'. You may use: ", await _e.HttpCallAsync(_e.Lo, "spawn_session", Spawn("D", "some-id")));
		Assert.StartsWith("Error: A worker needs a model. Pick one with list_models. You may use: ", await _e.HttpCallAsync(_e.ClS, "spawn_session", Spawn("E", null)));
		Assert.StartsWith("Error: Tier violation: a Sonnet session cannot spawn a Opus worker.", await _e.HttpCallAsync(_e.ClS, "spawn_session", Spawn("F", Opus)));
	}

	[Fact]
	public async Task TC_DOM_41_orchestrate_parallel_over_HTTP_checks_the_model_before_creating_workers()
	{
		var before = _e.Count;

		var refused = await _e.HttpCallAsync(_e.Cl, "orchestrate_parallel", Parallel("gpt-x-sol", "A", "B", "C"));
		Assert.StartsWith("Error: Not allowed: ", refused);
		Assert.Equal(before, _e.Count);

		var allowed = await _e.HttpCallAsync(_e.Cl, "orchestrate_parallel", Parallel("claude-haiku-5-5", "A", "B", "C"));
		Assert.DoesNotContain("Error:", allowed.Split('\n').First());
		Assert.Equal(before + 3, _e.Count);

		var none = await _e.HttpCallAsync(_e.Lo, "orchestrate_parallel", Parallel("claude-haiku-5-5", "X"));
		Assert.StartsWith("Error: Not allowed: a session on 'qwen3-coder:30b' (Local (Ollama)) may not start 'claude-haiku-5-5' (Claude (Anthropic)).", none);
		Assert.Equal(before + 3, _e.Count);
	}
}
