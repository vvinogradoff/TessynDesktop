using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using TessynDesktop.Models;
using Xunit;

namespace TessynDesktop.Tests.Codex.Engine;

/// <summary>
/// The orchestration tools with GPT models (FR.33.15): spawn on a ChatGPT profile (TC.CX.25), GPT-looking ids (TC.CX.26), create_session
/// profiles, streaming and efforts (TC.CX.27, TC.CX.06), tiers through the tools (TC.CX.24), list_sessions rows (TC.CX.28), tool descriptions.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class GptOrchestrationTests : IAsyncLifetime
{
	private GptOrchestrationTestEnv _env = null!;

	public async Task InitializeAsync() => _env = await GptOrchestrationTestEnv.CreateAsync();

	public async Task DisposeAsync() => await _env.DisposeAsync();

	private static JsonObject Args(params (string Key, JsonNode? Value)[] pairs)
	{
		var args = new JsonObject();
		foreach (var (key, value) in pairs)
			args[key] = value;
		return args;
	}

	private static async Task<string> ErrorOf(Func<Task<JsonNode>> action) => (await Assert.ThrowsAnyAsync<Exception>(action)).Message;

	/// <summary>The reach table with the Claude to GPT cell ticked (the default refuses it by domain), the rest as by default.</summary>
	private void AllowClaudeToGpt() => _env.Settings.Settings.OrchestrationReach =
		[new() { Caller = ModelDomainKind.Claude, Targets = [ReachTarget.Claude, ReachTarget.Gpt, ReachTarget.ApiOtherEndpoints, ReachTarget.Local] }];

	/// <summary>The reach table with the GPT to Claude cell ticked.</summary>
	private void AllowGptToClaude() => _env.Settings.Settings.OrchestrationReach =
		[new() { Caller = ModelDomainKind.Gpt, Targets = [ReachTarget.Gpt, ReachTarget.Claude, ReachTarget.Local] }];

	[Fact]
	public async Task TC_CX_25_spawn_with_a_GPT_model_makes_a_Codex_worker_on_the_directory_s_ChatGPT_profile_never_on_the_supervisor_s_Claude_one()
	{
		AllowClaudeToGpt();   // TC.CX.25 amended: the default table refuses Claude to GPT by domain
		_env.AddGptSession("G", "codex_2");
		var sup = _env.AddClaudeSupervisor();

		await _env.Call("spawn_session", Args(("name", "W"), ("model", "gpt-x-sol")), sup);

		var worker = _env.Named("W");
		Assert.Equal(("codex", "codex_2", "ChatGPT · w@example.com", "gpt-x-sol"), (worker.EngineId, worker.ProfileId, worker.ProfileName, worker.ModelId));
	}

	[Fact]
	public async Task TC_CX_25_without_a_directory_ChatGPT_session_the_catalog_profile_is_used()
	{
		AllowClaudeToGpt();
		var sup = _env.AddClaudeSupervisor();

		await _env.Call("spawn_session", Args(("name", "W"), ("model", "gpt-x-sol")), sup);

		Assert.Equal("codex_1", _env.Named("W").ProfileId);
	}

	[Fact]
	public async Task TC_CX_25_with_no_signed_in_ChatGPT_profile_spawn_fails_with_the_stated_message_and_creates_nothing()
	{
		await using var env = await GptOrchestrationTestEnv.CreateAsync(signedIn: false);
		env.Settings.Settings.OrchestrationReach =
			[new() { Caller = ModelDomainKind.Claude, Targets = [ReachTarget.Claude, ReachTarget.Gpt, ReachTarget.ApiOtherEndpoints, ReachTarget.Local] }];
		var sup = env.AddClaudeSupervisor();

		var error = await ErrorOf(() => env.Call("spawn_session", Args(("name", "W"), ("model", "gpt-x-sol")), sup));

		Assert.Equal("No signed-in ChatGPT profile. Sign in under Settings > Profiles.", error);
		Assert.DoesNotContain(env.Settings.Settings.Tree.SelectMany(d => d.Sessions), s => s.Name == "W");
	}

	[Fact]
	public async Task A_GPT_supervisor_s_Claude_worker_does_not_inherit_the_ChatGPT_pin_and_its_GPT_worker_does()
	{
		AllowGptToClaude();   // TC.CX.29 amended: by default a GPT supervisor's Sonnet worker is refused by domain
		var g = _env.AddGptSession("G", "codex_2");

		await _env.Call("spawn_session", Args(("name", "Claude W"), ("model", FixedClaudeModels.Sonnet)), g);
		await _env.Call("spawn_session", Args(("name", "GPT W"), ("model", "gpt-x-luna")), g);

		var claude = _env.Named("Claude W");
		Assert.Null(claude.EngineId);
		Assert.Null(claude.ProfileId);
		Assert.Null(claude.ProfileName);
		Assert.Equal("codex_2", _env.Named("GPT W").ProfileId);
	}

	[Fact]
	public async Task TC_CX_26_GPT_looking_ids_not_in_the_catalog_are_refused_with_the_GPT_list_and_other_ids_keep_today_s_behaviour()
	{
		var sup = _env.AddClaudeSupervisor();

		var stale  = await ErrorOf(() => _env.Call("spawn_session", Args(("name", "A"), ("model", "gpt-old-1")), sup));
		var oSerie = await ErrorOf(() => _env.Call("spawn_session", Args(("name", "B"), ("model", "o9-mini")), sup));
		// TC.CX.26 amended (FR.16.12): a tag in no list is now refused as a local model that is not available.
		var local = await ErrorOf(() => _env.Call("spawn_session", Args(("name", "C"), ("model", "my-local:7b")), sup));
		var target = _env.Registry.AddSession(_env.Dir, "T");

		Assert.Equal("'gpt-old-1' looks like a GPT model but is not in the GPT catalog. GPT models: gpt-x-sol, gpt-x-astra, gpt-x-luna.", stale);
		Assert.StartsWith("'o9-mini' looks like a GPT model", oSerie);
		Assert.StartsWith("Local model 'my-local:7b' is not available: ", local);
		Assert.DoesNotContain(_env.Settings.Settings.Tree.SelectMany(d => d.Sessions), s => s.Name == "C");
		var setError = await ErrorOf(() => _env.Call("set_session_model", Args(("nodeId", target.NodeId), ("model", "gpt-old-1")), sup));
		Assert.StartsWith("'gpt-old-1' looks like a GPT model", setError);
		var orchestrateError = await ErrorOf(() => _env.Call("orchestrate_parallel", Args(("model", "gpt-old-1"), ("tasks", new JsonArray(new JsonObject { ["prompt"] = "x" }))), sup));
		Assert.StartsWith("'gpt-old-1' looks like a GPT model", orchestrateError);
	}

	[Fact]
	public async Task TC_CX_24_through_the_tools_a_Sonnet_caller_may_spawn_sol_but_not_astra_where_Claude_to_GPT_is_allowed()
	{
		AllowClaudeToGpt();   // TC.CX.24 amended: the tier examples hold only where the reach table allows the domain
		var sonnet = _env.AddClaudeSupervisor("Sonnet sup", FixedClaudeModels.Sonnet);

		await _env.Call("spawn_session", Args(("name", "Sol W"), ("model", "gpt-x-sol")), sonnet);
		var error = await ErrorOf(() => _env.Call("spawn_session", Args(("name", "Astra W"), ("model", "gpt-x-astra")), sonnet));

		Assert.Equal("codex", _env.Named("Sol W").EngineId);
		Assert.Equal("Tier violation: a Sonnet session cannot spawn a Opus worker. Caller model: 'claude-sonnet-5-5', requested: 'gpt-x-astra'.", error);
	}

	[Fact]
	public async Task TC_CX_24_through_the_tools_with_the_default_table_Opus_is_refused_GPT_models_by_domain_and_a_sol_caller_is_refused_Claude_models()
	{
		var opus = _env.AddClaudeSupervisor();
		var sol  = _env.AddGptSession("G", "codex_1");

		var sol1  = await ErrorOf(() => _env.Call("spawn_session", Args(("name", "A"), ("model", "gpt-x-sol")), opus));
		var astra = await ErrorOf(() => _env.Call("spawn_session", Args(("name", "B"), ("model", "gpt-x-astra")), opus));
		var toSonnet = await ErrorOf(() => _env.Call("spawn_session", Args(("name", "C"), ("model", FixedClaudeModels.Sonnet)), sol));
		var toOpus   = await ErrorOf(() => _env.Call("spawn_session", Args(("name", "D"), ("model", FixedClaudeModels.Opus)), sol));
		await _env.Call("spawn_session", Args(("name", "Luna W"), ("model", "gpt-x-luna")), sol);
		await _env.Call("spawn_session", Args(("name", "Local W"), ("model", FixedClaudeModels.Local)), sol);

		Assert.StartsWith("Not allowed: a session on 'claude-opus-5-5' (Claude (Anthropic)) may not start 'gpt-x-sol' (GPT (ChatGPT plan)).", sol1);
		Assert.StartsWith("Not allowed: a session on 'claude-opus-5-5' (Claude (Anthropic)) may not start 'gpt-x-astra' (GPT (ChatGPT plan)).", astra);
		Assert.StartsWith("Not allowed: a session on 'gpt-x-sol' (GPT (ChatGPT plan)) may not start 'claude-sonnet-5-5' (Claude (Anthropic)).", toSonnet);
		Assert.StartsWith("Not allowed: a session on 'gpt-x-sol' (GPT (ChatGPT plan)) may not start 'claude-opus-5-5' (Claude (Anthropic)).", toOpus);
		Assert.Equal(["Luna W", "Local W"], _env.Settings.Settings.Tree.SelectMany(d => d.Sessions).Where(s => s.SupervisorNodeId is not null).Select(s => s.Name));
	}

	[Fact]
	public async Task TC_DOM_14_the_unchecked_tools_are_not_refused_for_reach_and_add_no_tier_check()
	{
		var sup    = _env.AddClaudeSupervisor("Sup");
		var other  = _env.AddClaudeSupervisor("Other", FixedClaudeModels.Haiku);
		var gpt    = _env.AddGptSession("G", "codex_1");

		// create_session with a GPT model: created (the FR.16.6 tier check still applies, Opus may start sol)
		await _env.Call("create_session", Args(("name", "New"), ("model", "gpt-x-sol"), ("profile", "codex_1")), sup);
		Assert.Equal("gpt-x-sol", _env.Named("New").ModelId);

		// set_session_model on a session that is not its descendant: allowed within FR.16.2
		await _env.Call("set_session_model", Args(("nodeId", other.NodeId), ("model", "gpt-x-sol")), sup);
		Assert.Equal("gpt-x-sol", other.ModelId);

		// send_to_session and schedule_wake with a target on a GPT session: they work
		var sent = GptOrchestrationTestEnv.TextOf(await _env.Call("send_to_session", Args(("nodeId", gpt.NodeId), ("prompt", "hi"), ("mode", "wait")), sup));
		Assert.Contains("ok", sent);
		await _env.Call("schedule_wake", Args(("when", new JsonObject { ["inSeconds"] = 60.0 }), ("target", gpt.NodeId)), sup);

		// set_session_model on the caller itself: allowed (done last, it makes the caller a GPT session)
		await _env.Call("set_session_model", Args(("nodeId", sup.NodeId), ("model", "gpt-x-sol")), sup);
		Assert.Equal("gpt-x-sol", sup.ModelId);
	}

	[Fact]
	public async Task TC_CX_27_create_session_with_a_GPT_model_and_a_Claude_profile_is_the_cross_engine_error()
	{
		var sup = _env.AddClaudeSupervisor();

		var error = await ErrorOf(() => _env.Call("create_session", Args(("name", "New"), ("model", "gpt-x-sol"), ("profile", "p1")), sup));

		Assert.Equal("Profile 'Account A' is a Claude profile; GPT models need a ChatGPT profile: ChatGPT · u@example.com, ChatGPT · w@example.com.", error);
	}

	[Fact]
	public async Task TC_CX_27_create_session_with_a_GPT_model_and_streaming_succeeds_with_streaming_n_a()
	{
		var sup = _env.AddClaudeSupervisor();

		var text = GptOrchestrationTestEnv.TextOf(await _env.Call("create_session", Args(("name", "New"), ("model", "gpt-x-sol"), ("streaming", true), ("profile", "codex_2")), sup));

		var created = _env.Named("New");
		Assert.Contains("streaming=n/a", text);
		Assert.Contains("profile=ChatGPT · w@example.com", text);
		Assert.Equal(("codex", "codex_2", false), (created.EngineId, created.ProfileId, created.IsStreamingMode));
	}

	[Fact]
	public async Task A_ChatGPT_profile_with_a_Claude_model_is_the_reverse_cross_engine_error()
	{
		var sup = _env.AddClaudeSupervisor();

		var error = await ErrorOf(() => _env.Call("create_session", Args(("name", "New"), ("model", FixedClaudeModels.Sonnet), ("profile", "codex_1")), sup));

		Assert.StartsWith("Profile 'ChatGPT · u@example.com' is a ChatGPT profile; Claude models need a Claude profile:", error);
	}

	[Fact]
	public async Task TC_CX_06_create_session_with_an_effort_the_GPT_model_lacks_lists_its_efforts()
	{
		var sup = _env.AddClaudeSupervisor();

		var error = await ErrorOf(() => _env.Call("create_session", Args(("name", "New"), ("model", "gpt-x-luna"), ("effort", "high")), sup));
		var ok    = GptOrchestrationTestEnv.TextOf(await _env.Call("create_session", Args(("name", "Fine"), ("model", "gpt-x-sol"), ("effort", "xhigh")), sup));

		Assert.Equal("Effort 'high' is not offered by gpt-x-luna. Its efforts: low, medium.", error);
		Assert.Contains("effort=xhigh", ok);
	}

	[Fact]
	public async Task TC_CX_28_list_sessions_shows_a_GPT_row_with_its_ChatGPT_profile_and_engine_and_leaves_Claude_rows_alone()
	{
		var g   = _env.AddGptSession("G", "codex_1");
		var sup = _env.AddClaudeSupervisor();

		var text  = GptOrchestrationTestEnv.TextOf(await _env.Call("list_sessions", new JsonObject(), sup));
		var lines = text.Split('\n');

		var gRow   = lines.Single(l => l.Contains(" G "));
		var supRow = lines.Single(l => l.Contains(" Sup "));
		Assert.Matches(@"  G  \S+  engine=codex  profile=ChatGPT · u@example\.com$", gRow.TrimEnd('\r'));
		Assert.DoesNotContain("no-resume", gRow);
		Assert.DoesNotContain("engine=", supRow);
		Assert.Contains("profile=Account B", supRow);
	}

	[Fact]
	public async Task The_orchestration_tool_descriptions_say_GPT_models_run_on_the_ChatGPT_plan()
	{
		var list  = await _env.Server.HandleToolCallAsync(new JsonObject { ["name"] = "list_sessions", ["arguments"] = new JsonObject() }, _env.AddClaudeSupervisor());
		Assert.NotNull(list);

		var tools = typeof(TessynDesktop.Services.AgentMcpServer).GetMethod("HandleToolsList", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
			.Invoke(null, null) as JsonNode;
		foreach (var name in new[] { "spawn_session", "create_session", "set_session_model", "orchestrate_parallel", "orchestrate_pipeline" })
		{
			var description = tools!["tools"]!.AsArray().Single(t => t!["name"]!.GetValue<string>() == name)!["description"]!.GetValue<string>();
			// FR.34.22 adds the API sentence after the GPT one; FR.16.15 ends every description with the provider guidance. The sentence says list_models.
			Assert.EndsWith(Constants.Codex.Texts.GptToolDescription + Constants.ApiCatalog.ToolDescription + " " + Constants.Agent.ProviderGuidance, description);
			Assert.Contains("ids from list_models", Constants.Codex.Texts.GptToolDescription);
			Assert.DoesNotContain("catalog.get", description);
		}
	}
}
