using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using TessynDesktop.Models;
using Xunit;
using static TessynDesktop.Tests.Services.Orchestration.McpOrchestrationEnv;
using static TessynDesktop.Tests.Services.Orchestration.OrchestrationFixture;

namespace TessynDesktop.Tests.Services.Orchestration;

/// <summary>
/// The cmx tools with Fixture E of TC.DOM.01 (FR.16.9 to FR.16.15): reach, the required model, local availability, the order of the checks, the
/// refusal texts and log line, <c>list_models</c> and the guidance texts.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class McpOrchestrationTests : IAsyncLifetime
{
	private const string Required = "A worker needs a model. Pick one with list_models. You may use: ";
	private const string Header = "| Model | Name | Provider | Tier and role | Notes |\n|---|---|---|---|---|";
	private const string Haiku5 = "claude-haiku-5-5";

	private McpOrchestrationEnv _e = null!;

	public async Task InitializeAsync() => _e = await McpOrchestrationEnv.CreateAsync();

	public Task DisposeAsync()
	{
		_e.Dispose();
		return Task.CompletedTask;
	}

	private static JsonObject ParallelArgs(string? model, params string[] names)
	{
		var args = Args(("tasks", Tasks(names)));
		args["model"] = model;
		return args;
	}

	private static JsonObject PipelineArgs(string? model, params string[] items)
	{
		var args = Args(("items", new JsonArray([.. items.Select(i => (JsonNode)i)])), ("stages", new JsonArray(OneStage())));
		args["model"] = model;
		return args;
	}

	// ---- TC.DOM.11 ----

	[Fact]
	public async Task TC_DOM_11_spawn_session_reach_allowed_and_refused()
	{
		await _e.Spawn(_e.Cl, "S", Sonnet);
		await _e.Spawn(_e.Cl, "H", Haiku);
		await _e.Spawn(_e.Cl, "Q", Qwen);
		await _e.Spawn(_e.Cl, "D", "api:deepseek-flash");
		var before = _e.Count;

		var error = await ErrorOf(() => _e.Spawn(_e.Cl, "G", "gpt-x-sol"));

		Assert.StartsWith("Not allowed: a session on 'claude-opus-5-5' (Claude (Anthropic)) may not start 'gpt-x-sol' (GPT (ChatGPT plan)).", error);
		Assert.Equal(before, _e.Count);
		Assert.Null(_e.Find("G"));
		Assert.Equal(["claude-sonnet-5-5", Haiku, Qwen, "api:deepseek-flash"], new[] { "S", "H", "Q", "D" }.Select(n => _e.Find(n)!.ModelId));
	}

	// ---- TC.DOM.12 ----

	[Fact]
	public async Task TC_DOM_12_orchestrate_tools_check_the_one_model_once_before_any_worker_exists()
	{
		var before = _e.Count;

		var parallelError = await ErrorOf(() => _e.Call("orchestrate_parallel", ParallelArgs("gpt-x-sol", "A", "B", "C"), _e.Cl));
		var pipelineError = await ErrorOf(() => _e.Call("orchestrate_pipeline", PipelineArgs("gpt-x-sol", "a", "b", "c"), _e.Cl));

		Assert.StartsWith("Not allowed: ", parallelError);
		Assert.StartsWith("Not allowed: ", pipelineError);
		Assert.Equal(before, _e.Count);
		Assert.Empty(_e.Turns.RunNodeIds);

		await _e.Call("orchestrate_parallel", ParallelArgs(Haiku, "A", "B", "C"), _e.Cl);
		Assert.Equal(before + 3, _e.Count);
		Assert.Equal(3, _e.Turns.RunNodeIds.Count);

		await _e.Call("orchestrate_pipeline", PipelineArgs(Haiku, "a", "b", "c"), _e.Cl);
		Assert.Equal(before + 6, _e.Count);
	}

	[Fact]
	public async Task TC_DOM_12_a_local_model_is_checked_once_for_the_whole_call()
	{
		_e.F.Clock.Advance(TimeSpan.FromSeconds(31));
		var calls = _e.F.Ollama.Calls;

		await _e.Call("orchestrate_parallel", ParallelArgs(Qwen, "A", "B", "C"), _e.Cl);

		Assert.Equal(calls + 1, _e.F.Ollama.Calls);
		Assert.Equal(3, _e.Turns.RunNodeIds.Count);
	}

	// ---- TC.DOM.13 ----

	[Fact]
	public async Task TC_DOM_13_set_session_model_on_a_descendant_checks_reach()
	{
		var worker = _e.AddWorker(_e.Cl, "W", Sonnet);

		var error = await ErrorOf(() => _e.Call("set_session_model", Args(("nodeId", worker.NodeId), ("model", "gpt-x-sol")), _e.Cl));
		Assert.StartsWith("Not allowed: a session on 'claude-opus-5-5'", error);
		Assert.Equal(Sonnet, worker.ModelId);

		await _e.Call("set_session_model", Args(("nodeId", worker.NodeId), ("model", Haiku)), _e.Cl);
		Assert.Equal(Haiku, worker.ModelId);
	}

	[Fact]
	public async Task TC_DOM_13_a_grandchild_counts_as_a_descendant()
	{
		var child      = _e.AddWorker(_e.Cl, "Child", Sonnet);
		var grandchild = _e.AddWorker(child, "Grandchild", Haiku);

		var error = await ErrorOf(() => _e.Call("set_session_model", Args(("nodeId", grandchild.NodeId), ("model", "gpt-x-sol")), _e.Cl));

		Assert.StartsWith("Not allowed: ", error);
		Assert.Equal(Haiku, grandchild.ModelId);
	}

	// ---- TC.DOM.15 ----

	[Fact]
	public async Task TC_DOM_15_the_existing_tier_checks_stay()
	{
		var worker = _e.AddWorker(_e.ClS, "W", Haiku);
		var other  = _e.Caller("Other", Sonnet);
		const string tier = "Tier violation: a Sonnet session cannot spawn a Opus worker. Caller model: 'claude-sonnet-5-5', requested: 'claude-opus-5-5'.";

		Assert.Equal(tier, await ErrorOf(() => _e.Call("set_session_model", Args(("nodeId", worker.NodeId), ("model", Opus)), _e.ClS)));   // a descendant: through the policy
		Assert.Equal(tier, await ErrorOf(() => _e.Call("set_session_model", Args(("nodeId", other.NodeId), ("model", Opus)), _e.ClS)));    // another session: FR.16.2 alone
		Assert.Equal("Tier violation: a Sonnet session cannot create a Opus session. Caller model: 'claude-sonnet-5-5', requested: 'claude-opus-5-5'.",
			await ErrorOf(() => _e.Call("create_session", Args(("name", "New"), ("model", Opus)), _e.ClS)));
		Assert.Equal(Haiku, worker.ModelId);
	}

	[Fact]
	public async Task TC_DOM_15_a_session_may_set_its_own_model_within_the_tier_without_a_reach_check()
	{
		var other = _e.Caller("Other", Haiku);

		await _e.Call("set_session_model", Args(("nodeId", other.NodeId), ("model", "api:deepseek-flash")), _e.ClS);   // not a descendant: only the tier is checked
		await _e.Call("set_session_model", Args(("nodeId", _e.ClS.NodeId), ("model", Haiku)), _e.ClS);

		Assert.Equal("api:deepseek-flash", other.ModelId);
		Assert.Equal(Haiku, _e.ClS.ModelId);
	}

	// ---- TC.DOM.19 ----

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("   ")]
	[InlineData("default")]
	public async Task TC_DOM_19_a_worker_tool_without_a_model_is_refused_with_the_roster_and_creates_nothing(string? model)
	{
		var before = _e.Count;

		var spawn    = await ErrorOf(() => _e.Spawn(_e.Cl, "W", model));
		var parallel = await ErrorOf(() => _e.Call("orchestrate_parallel", ParallelArgs(model, "A"), _e.Cl));
		var pipeline = await ErrorOf(() => _e.Call("orchestrate_pipeline", PipelineArgs(model, "a"), _e.Cl));
		var lo       = await ErrorOf(() => _e.Spawn(_e.Lo, "W", model));

		Assert.All(new[] { spawn, parallel, pipeline, lo }, e => Assert.StartsWith(Required, e));
		Assert.StartsWith(Required + "claude-opus-5-5 (tier 3, orchestrator), claude-sonnet-5-5 (tier 2, worker), claude-haiku-5-5 (tier 1, light worker), qwen3-coder:30b (tier 0, simplest tasks)", spawn);
		Assert.EndsWith(".", spawn);
		Assert.Equal(before, _e.Count);
		Assert.Empty(_e.Turns.RunNodeIds);
	}

	[Fact]
	public async Task TC_DOM_19_the_model_check_comes_first_even_for_a_call_that_would_also_fail_later()
	{
		var deep = _e.Caller("Deep", Opus);
		deep.OrchestrationDepth = Constants.Agent.MaxOrchestrationDepth;

		Assert.StartsWith(Required, await ErrorOf(() => _e.Spawn(deep, "W", null)));
	}

	// ---- TC.DOM.21 ----

	[Fact]
	public async Task TC_DOM_21_create_session_keeps_the_model_optional_for_the_policy()
	{
		var text = TextOf(await _e.Call("create_session", Args(("name", "New")), _e.Cl));

		Assert.Contains("Session 'New' created", text);
		Assert.NotNull(_e.Find("New"));
	}

	// ---- TC.DOM.23 ----

	[Fact]
	public async Task TC_DOM_23_an_unavailable_local_model_is_refused_with_the_stated_text_and_succeeds_when_Ollama_answers_again()
	{
		_e.F.Ollama.Answers = false;
		_e.F.Clock.Advance(TimeSpan.FromSeconds(31));

		var stopped = await ErrorOf(() => _e.Spawn(_e.Cl, "Q", Qwen));
		Assert.Equal("Local model 'qwen3-coder:30b' is not available: Ollama does not answer at http://localhost:11434, or the model is not pulled. Local models now: none.", stopped);
		Assert.Null(_e.Find("Q"));

		_e.F.Ollama.Answers = true;
		_e.F.Ollama.Models = [Local(Gemma, tools: false)];
		_e.F.Clock.Advance(TimeSpan.FromSeconds(31));
		var notPulled = await ErrorOf(() => _e.Spawn(_e.Cl, "Q", Qwen));
		var tagged    = await ErrorOf(() => _e.Spawn(_e.Cl, "T", "mymodel:7b"));
		Assert.Equal("Local model 'qwen3-coder:30b' is not available: Ollama does not answer at http://localhost:11434, or the model is not pulled. Local models now: gemma3:12b.", notPulled);
		Assert.Equal("Local model 'mymodel:7b' is not available: Ollama does not answer at http://localhost:11434, or the model is not pulled. Local models now: gemma3:12b.", tagged);

		_e.F.Ollama.Models = [Local(Qwen, tools: true), Local(Gemma, tools: false)];
		_e.F.Clock.Advance(TimeSpan.FromSeconds(31));
		await _e.Spawn(_e.Cl, "Q", Qwen);
		Assert.Equal(Qwen, _e.Find("Q")!.ModelId);
	}

	// ---- TC.DOM.25 ----

	[Fact]
	public async Task TC_DOM_25_the_order_of_the_checks()
	{
		// unknown for a non-Claude caller, before the domain
		var unknown = await ErrorOf(() => _e.Spawn(_e.Gp, "U", "some-id"));
		Assert.StartsWith("Unknown model 'some-id'. You may use: ", unknown);

		// an unavailable local model, before the domain (the Local cell is off for Claude)
		_e.F.SetReach(Row(ModelDomainKind.Claude, ReachTarget.Claude, ReachTarget.ApiOtherEndpoints));
		var unavailable = await ErrorOf(() => _e.Spawn(_e.Cl, "L", "mymodel:7b"));
		Assert.StartsWith("Local model 'mymodel:7b' is not available: ", unavailable);
		_e.F.SetReach();

		// a refused domain above the caller's tier: the domain text, not the tier one
		var domain = await ErrorOf(() => _e.Spawn(_e.ClS, "A", "gpt-x-astra"));
		Assert.StartsWith("Not allowed: a session on 'claude-sonnet-5-5'", domain);

		// an allowed domain above the caller's tier: the FR.16.2 text
		var tier = await ErrorOf(() => _e.Spawn(_e.ClS, "O", Opus));
		Assert.Equal("Tier violation: a Sonnet session cannot spawn a Opus worker. Caller model: 'claude-sonnet-5-5', requested: 'claude-opus-5-5'.", tier);

		// depth comes after all of them
		var deep = _e.Caller("Deep", Opus);
		deep.OrchestrationDepth = Constants.Agent.MaxOrchestrationDepth;
		Assert.StartsWith("Not allowed: ", await ErrorOf(() => _e.Spawn(deep, "X", "gpt-x-sol")));
		Assert.StartsWith("Orchestration depth limit exceeded", await ErrorOf(() => _e.Spawn(deep, "Y", Sonnet)));
	}

	// ---- TC.DOM.26 ----

	[Fact]
	public async Task TC_DOM_26_the_domain_refusal_text_is_golden()
	{
		const string Mid  = " The reach table in Settings > General > Orchestration decides which providers a session's workers may use. You may use: ";
		const string Tail = ". If only another provider's model can do the task, ask the user to decide and to name the model.";

		var clRoster = "claude-opus-5-5 (tier 3, orchestrator), claude-sonnet-5-5 (tier 2, worker), claude-haiku-5-5 (tier 1, light worker), qwen3-coder:30b (tier 0, simplest tasks), gemma3:12b (tier 0, simplest tasks)";
		Assert.Equal("Not allowed: a session on 'claude-opus-5-5' (Claude (Anthropic)) may not start 'gpt-x-sol' (GPT (ChatGPT plan))." + Mid + clRoster + Tail,
			await ErrorOf(() => _e.Spawn(_e.Cl, "A", "gpt-x-sol")));

		var gp = await ErrorOf(() => _e.Spawn(_e.Gp, "B", Sonnet));
		Assert.StartsWith("Not allowed: a session on 'gpt-x-astra' (GPT (ChatGPT plan)) may not start 'claude-sonnet-5-5' (Claude (Anthropic))." + Mid, gp);
		Assert.EndsWith(Tail, gp);

		var ap = await ErrorOf(() => _e.Spawn(_e.Ap, "C", Opus));
		Assert.StartsWith("Not allowed: a session on 'api:kimi-k3' (API: openrouter.ai, key 'openrouter') may not start 'claude-opus-5-5' (Claude (Anthropic))." + Mid, ap);

		var otherKey = await ErrorOf(() => _e.Spawn(_e.Ap, "D", "api:other-key"));
		Assert.StartsWith("Not allowed: a session on 'api:kimi-k3' (API: openrouter.ai, key 'openrouter') may not start 'api:other-key' (API: openrouter.ai, key 'deepseek')." + Mid, otherKey);
		Assert.EndsWith(Tail, otherKey);
	}

	// ---- TC.DOM.27 ----

	[Theory]
	[InlineData("Gp")]
	[InlineData("Ap")]
	[InlineData("Lo")]
	public async Task TC_DOM_27_an_unknown_model_is_refused_for_a_caller_that_is_not_on_Claude(string caller)
	{
		var node   = caller switch { "Gp" => _e.Gp, "Ap" => _e.Ap, _ => _e.Lo };
		var before = _e.Count;

		var error = await ErrorOf(() => _e.Spawn(node, "W", "some-id"));

		Assert.StartsWith("Unknown model 'some-id'. You may use: ", error);
		Assert.EndsWith(".", error);
		Assert.Equal(before, _e.Count);
	}

	[Fact]
	public async Task TC_DOM_27_for_a_Claude_caller_an_unknown_id_is_stored_as_given()
	{
		await _e.Spawn(_e.Cl, "W", "some-id");

		Assert.Equal("some-id", _e.Find("W")!.ModelId);
	}

	// ---- TC.DOM.28 ----

	[Fact]
	public async Task TC_DOM_28_a_refusal_is_logged_at_Information_with_caller_model_domain_and_reason_and_no_secrets()
	{
		await ErrorOf(() => _e.Spawn(_e.Cl, "A", "gpt-x-sol"));
		await ErrorOf(() => _e.Spawn(_e.Ap, "B", "api:other-key"));

		var all   = _e.Sink.Lines(Serilog.Events.LogEventLevel.Information);
		var lines = all.Where(l => l.Contains(_e.Cl.NodeId)).ToList();
		var line  = Assert.Single(lines);
		Assert.Equal(2, all.Count);   // one line per refusal, nothing else at Information
		Assert.Contains("claude-opus-5-5", line);
		Assert.Contains("claude", line);
		Assert.Contains("gpt-x-sol", line);
		Assert.Contains("gpt", line);
		Assert.Contains("Domain", line);

		var api = Assert.Single(all.Where(l => l.Contains(_e.Ap.NodeId)));
		Assert.Contains("api:openrouter.ai#openrouter", api);   // the caller's log key carries the host and key name
		Assert.Contains("api:other-key", api);
		Assert.Contains("api:openrouter.ai#deepseek", api);

		foreach (var text in lines.Concat([api]))
		{
			Assert.DoesNotContain("sk-test", text);
			Assert.DoesNotContain("http", text, StringComparison.OrdinalIgnoreCase);
			Assert.DoesNotContain("token", text, StringComparison.OrdinalIgnoreCase);
			Assert.DoesNotContain("A worker needs a model", text);   // the reason is the check that refused, not the text sent to the session
		}
	}

	// ---- TC.DOM.29 to TC.DOM.33 (golden list_models through the tool) ----

	private async Task<string> List(SessionNodeModel caller, bool? all = null)
	{
		var args = new JsonObject();
		if (all is not null)
			args["all"] = all;
		return TextOf(await _e.Call("list_models", args, caller));
	}

	[Fact]
	public async Task TC_DOM_29_list_models_for_Claude_lists_its_models_then_local_and_names_API()
	{
		var text = await List(_e.Cl);

		Assert.Equal(string.Join('\n',
			"You: claude-opus-5-5 (Opus 5.5), Claude (Anthropic), tier 3 (orchestrator).",
			Header,
			"| claude-opus-5-5 | Opus 5.5 | Claude (Anthropic) | 3 orchestrator |  |",
			"| claude-sonnet-5-5 | Sonnet 5.5 | Claude (Anthropic) | 2 worker |  |",
			"| claude-haiku-5-5 | Haiku 5.5 | Claude (Anthropic) | 1 light worker |  |",
			"| qwen3-coder:30b | qwen3-coder:30b | Local (Ollama) | 0 simplest tasks | free, tools |",
			"| gemma3:12b | gemma3:12b | Local (Ollama) | 0 simplest tasks | free, no tools: put everything in the prompt |",
			"Ollama: running, 2 models (checked 0 s ago).",
			"You may also start API models when the user names the exact model for the task (list_models all=true lists them)."), text);
	}

	[Fact]
	public async Task TC_DOM_30_all_true_adds_the_other_endpoint_API_models_and_never_a_refused_domain()
	{
		var text = await List(_e.Cl, all: true);

		Assert.Contains("| api:kimi-k3 | Kimi K3 | API: openrouter.ai, key 'openrouter' | 3 orchestrator | 256k context, reasoning; bills your openrouter.ai key 'openrouter' |", text);
		Assert.Contains("| api:other-host | Other Host | API: api.example.test, key 'openrouter' | 2 worker | bills your api.example.test key 'openrouter' |", text);
		Assert.DoesNotContain("gpt-x", text);

		_e.F.SetReach(Row(ModelDomainKind.Claude, ReachTarget.Gpt, ReachTarget.ApiOtherEndpoints));
		Assert.Contains("| gpt-x-astra | GPT-X-ASTRA | GPT (ChatGPT plan) | 3 orchestrator | vision, reasoning |", await List(_e.Cl, all: true));
	}

	[Fact]
	public async Task TC_DOM_31_list_models_for_GPT_names_no_other_provider_and_all_adds_nothing()
	{
		var text = await List(_e.Gp);

		Assert.StartsWith("You: gpt-x-astra (GPT-X-ASTRA), GPT (ChatGPT plan), tier 3 (orchestrator).\n" + Header + "\n| gpt-x-astra | GPT-X-ASTRA | GPT (ChatGPT plan) | 3 orchestrator | vision, reasoning |", text);
		Assert.EndsWith("Ollama: running, 2 models (checked 0 s ago).\nOther providers: none allowed for you.", text);
		Assert.Equal(text, await List(_e.Gp, all: true));
	}

	[Fact]
	public async Task TC_DOM_32_list_models_for_an_API_caller_is_the_golden_example()
	{
		_e.F.Clock.Advance(TimeSpan.FromSeconds(12));

		var text = await List(_e.Ap);

		Assert.Equal(string.Join('\n',
			"You: api:kimi-k3 (Kimi K3), API: openrouter.ai, key 'openrouter', tier 3 (orchestrator).",
			Header,
			"| api:kimi-k3 | Kimi K3 | API: openrouter.ai, key 'openrouter' | 3 orchestrator | 256k context, reasoning; bills your openrouter.ai key 'openrouter' |",
			"| api:deepseek-flash | DeepSeek Flash | API: openrouter.ai, key 'openrouter' | 2 worker | 1M context, vision; bills your openrouter.ai key 'openrouter' |",
			"| qwen3-coder:30b | qwen3-coder:30b | Local (Ollama) | 0 simplest tasks | free, tools |",
			"| gemma3:12b | gemma3:12b | Local (Ollama) | 0 simplest tasks | free, no tools: put everything in the prompt |",
			"Ollama: running, 2 models (checked 12 s ago).",
			"Other providers: none allowed for you."), text);
	}

	[Fact]
	public async Task TC_DOM_33_list_models_with_Ollama_stopped_and_the_tool_declaration()
	{
		_e.F.Ollama.Answers = false;
		_e.F.Clock.Advance(TimeSpan.FromSeconds(31));

		var text = await List(_e.Cl, all: false);
		Assert.Contains("Ollama: not answering at http://localhost:11434.", text);
		Assert.DoesNotContain("qwen3", text);

		var tool = ToolsList()["tools"]!.AsArray().Single(t => t!["name"]!.GetValue<string>() == "list_models")!;
		Assert.Equal("List the models you may give your workers, with their tier and role. Your own provider's models and local models come first; all=true adds the models of other providers you may start - use those only when the user named one.",
			tool["description"]!.GetValue<string>());
		Assert.Null(tool["inputSchema"]!["required"]);
		Assert.Equal(["all"], tool["inputSchema"]!["properties"]!.AsObject().Select(p => p.Key));
		Assert.Equal("boolean", tool["inputSchema"]!["properties"]!["all"]!["type"]!.GetValue<string>());
	}

	// ---- TC.DOM.34 to TC.DOM.36 ----

	private static readonly string[] ModelChoosingTools = ["spawn_session", "orchestrate_parallel", "orchestrate_pipeline", "set_session_model", "create_session", "move_session"];
	private static readonly string[] ThreeWorkerTools = ["spawn_session", "orchestrate_parallel", "orchestrate_pipeline"];

	private static JsonNode Tool(string name) => ToolsList()["tools"]!.AsArray().Single(t => t!["name"]!.GetValue<string>() == name)!;

	[Fact]
	public void TC_DOM_34_the_model_choosing_descriptions_end_with_the_provider_guidance_and_are_the_same_for_every_caller()
	{
		const string guidance = "Choose models with list_models. Stay with your own provider's models, and local models, whenever they can do the task. If only another provider's model can do it (for example, your provider's models would refuse the task), do not choose one yourself: ask the user to decide and to name the exact model (post_attention; a worker tells its supervisor), then use that model.";

		Assert.Equal(guidance, Constants.Agent.ProviderGuidance);
		foreach (var name in ModelChoosingTools)
			Assert.EndsWith(guidance, Tool(name)["description"]!.GetValue<string>());

		Assert.Equal(ToolsList().ToJsonString(), ToolsList().ToJsonString());   // built from constants: no per-caller text
		Assert.DoesNotContain("list_models", Constants.Instructions.NoWorkflowTool);
		Assert.DoesNotContain("list_models", TessynDesktop.Services.InstructionBlockBuilder.Build(new InstructionOptionsModel(
			IsAutoCommit: false, IsNewBranch: false, IsAutoDocument: false, IsAgentToolsEnabled: true, IsNewSession: true, IsStreamingMode: false,
			IsTelegramEnabled: false, IsWorkerSession: false)));
	}

	[Fact]
	public void TC_DOM_35_the_model_parameter_is_required_and_worded_for_the_three_worker_tools()
	{
		foreach (var name in ThreeWorkerTools)
		{
			var tool = Tool(name);
			Assert.Equal("Required. A model id from list_models; checked against your provider and tier (FR.16).", tool["inputSchema"]!["properties"]!["model"]!["description"]!.GetValue<string>());
			Assert.Contains("model", tool["inputSchema"]!["required"]!.AsArray().Select(v => v!.GetValue<string>()));
		}

		Assert.Equal(["name", "model"], Tool("spawn_session")["inputSchema"]!["required"]!.AsArray().Select(v => v!.GetValue<string>()));
		Assert.DoesNotContain("model", Tool("create_session")["inputSchema"]!["required"]!.AsArray().Select(v => v!.GetValue<string>()));
		Assert.Contains("ids from list_models", Constants.Codex.Texts.GptToolDescription);
		Assert.Contains("from list_models", Constants.ApiCatalog.ToolDescription);
		Assert.DoesNotContain("catalog.get", Constants.Codex.Texts.GptToolDescription + Constants.ApiCatalog.ToolDescription);
	}

	private const string SkillSection = """
		## Choosing worker models

		Every worker needs a model: call `list_models` and pick from it.

		| Tier | Use it for |
		|---|---|
		| 4 | The hardest problems, architecture, final review (mastermind) |
		| 3 | Orchestration: plans, briefs, reviews, decisions, hard debugging |
		| 2 | Coding, docs, code-reading maps, tests (the default worker) |
		| 1 | Grep-and-list crawls, inventories, mechanical edits, short summaries |
		| 0 | The simplest tasks; local models are free |

		- Pick the lowest tier that does the task well. Local models cost nothing: use them for simple or bulk work. A local model marked `no tools` cannot read files: put everything it needs into the prompt and ask for text back.
		- Stay with your own provider's models, and local models, whenever they can do the task. If only another provider's model can do it (for example, your provider's models would refuse the task), do not choose one yourself, even when `list_models all=true` shows some: ask the user (`post_attention`, kind ask) to decide and to name the exact model, then use that model.
		- As a worker, never start another provider's model: tell your supervisor what you need.
		""";

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void TC_DOM_36_both_skills_hold_the_section_after_the_supervisor_part_and_before_creating_a_session(bool codex)
	{
		var skill = (codex ? Constants.Agent.CodexOrchestrationSkillMarkdown : Constants.Agent.OrchestrationSkillMarkdown).Replace("\r\n", "\n");

		var supervisor = skill.IndexOf("## As a supervisor", StringComparison.Ordinal);
		var section    = skill.IndexOf(SkillSection.Replace("\r\n", "\n"), StringComparison.Ordinal);
		var creating   = skill.IndexOf("## Creating a session for the user", StringComparison.Ordinal);

		Assert.True(supervisor >= 0 && section > supervisor && creating > section, "the section sits between 'As a supervisor' and 'Creating a session for the user'");
		Assert.Contains("As a worker, never start another provider's model: tell your supervisor what you need.", skill);
		Assert.Single(System.Text.RegularExpressions.Regex.Matches(skill, "## Choosing worker models"));
	}
}
