using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Services;
using Xunit;
using static TessynDesktop.Tests.Services.Orchestration.OrchestrationFixture;

namespace TessynDesktop.Tests.Services.Orchestration;

/// <summary>TC.DOM.07, 09, 16 to 18, 20, 25, 26 and the FR.16.11 to FR.16.13 texts, at policy level.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class OrchestrationPolicyTests : IAsyncLifetime
{
	private readonly OrchestrationFixture _f = new();

	public Task InitializeAsync() => _f.StartAsync();

	public Task DisposeAsync()
	{
		_f.Dispose();
		return Task.CompletedTask;
	}

	[Fact]
	public async Task TC_DOM_07_Edited_tables_apply_from_the_next_call()
	{
		Assert.Equal(ReachRefusal.Domain, (await _f.Worker(_f.Cl, "gpt-x-sol")).Refusal);
		_f.SetReach(Row(ModelDomainKind.Claude, ReachTarget.Gpt));
		Assert.True((await _f.Worker(_f.Cl, "gpt-x-sol")).Allowed);

		Assert.Equal(ReachRefusal.Domain, (await _f.Worker(_f.Gp, Sonnet)).Refusal);
		_f.SetReach(Row(ModelDomainKind.Gpt, ReachTarget.Claude));
		Assert.True((await _f.Worker(_f.Gp, Sonnet)).Allowed);

		_f.SetReach(Row(ModelDomainKind.Claude, ReachTarget.Local));
		Assert.Equal(ReachRefusal.Domain, (await _f.Worker(_f.Cl, "api:kimi-k3")).Refusal);
	}

	[Fact]
	public async Task TC_DOM_07_The_Local_cell_is_editable_for_the_other_rows()
	{
		Assert.True((await _f.Worker(_f.Cl, Qwen)).Allowed);
		_f.SetReach(Row(ModelDomainKind.Claude, ReachTarget.ApiOtherEndpoints));
		var check = await _f.Worker(_f.Cl, Qwen);
		Assert.Equal(ReachRefusal.Domain, check.Refusal);
	}

	[Fact]
	public async Task TC_DOM_09_The_tier_rule_applies_in_addition_with_the_FR_16_2_text()
	{
		_f.SetReach(Row(ModelDomainKind.Claude, ReachTarget.Gpt));
		Assert.True((await _f.Worker(_f.ClS, "gpt-x-sol")).Allowed);

		var refused = await _f.Worker(_f.ClS, "gpt-x-astra");
		Assert.Equal(ReachRefusal.Tier, refused.Refusal);
		Assert.Equal("Tier violation: a Sonnet session cannot spawn a Opus worker. Caller model: 'claude-sonnet-5-5', requested: 'gpt-x-astra'.", refused.Message);
	}

	[Fact]
	public void TC_DOM_16_A_running_turn_decides_the_callers_domain_and_tier()
	{
		var stored = Node("stored-opus", Opus);
		Assert.Equal(ModelDomainKind.Claude, _f.Policy.CallerDomain(stored).Kind);

		using var turn = _f.Turns.Track("stored-opus", "api:kimi-k3");
		Assert.Equal("api:kimi-k3", _f.Policy.ResolveCallerModel(stored));
		Assert.Equal(_f.Catalog.DomainOf("api:kimi-k3"), _f.Policy.CallerDomain(stored));
	}

	[Fact]
	public async Task TC_DOM_16_A_session_stored_as_Opus_on_an_API_turn_is_governed_as_an_API_caller()
	{
		var stored = Node("sched", Opus);
		using var turn = _f.Turns.Track("sched", "api:kimi-k3");

		Assert.Equal(ReachRefusal.Domain, (await _f.Worker(stored, Opus)).Refusal);
		Assert.Equal(ReachRefusal.Domain, (await _f.Worker(stored, "gpt-x-sol")).Refusal);
		Assert.True((await _f.Worker(stored, "api:deepseek-flash")).Allowed);
	}

	[Fact]
	public void TC_DOM_17_Without_a_running_turn_the_stored_model_governs_and_the_entry_is_gone_after_the_turn()
	{
		var node = Node("n1", Sonnet);
		using (_f.Turns.Track("n1", "gpt-x-sol"))
			Assert.Equal("gpt-x-sol", _f.Policy.ResolveCallerModel(node));

		Assert.False(_f.Turns.TryGetRunning("n1", out _));
		Assert.Equal(Sonnet, _f.Policy.ResolveCallerModel(node));
		Assert.Equal(ModelDomainKind.Claude, _f.Policy.CallerDomain(node).Kind);
	}

	[Fact]
	public void TC_DOM_17_The_directory_and_app_models_decide_when_the_session_has_none()
	{
		_f.Settings.Settings.SelectedModelId = "gpt-x-sol";
		var node = Node("n2", null);
		Assert.Equal("gpt-x-sol", _f.Policy.ResolveCallerModel(node));
		Assert.Equal(ModelDomainKind.Gpt, _f.Policy.CallerDomain(node).Kind);
	}

	[Fact]
	public void TC_DOM_18_Default_is_claude_with_the_default_tier()
	{
		var node = Node("n3", "default");
		Assert.Null(_f.Policy.ResolveCallerModel(node));
		Assert.Equal(ModelDomainKind.Claude, _f.Policy.CallerDomain(node).Kind);
		Assert.Equal(Constants.Agent.DefaultModelTier, _f.Tiers.GetTier(_f.Policy.ResolveCallerModel(node)));

		using var turn = _f.Turns.Track("n3", null);
		Assert.Null(_f.Policy.ResolveCallerModel(node));
	}

	[Fact]
	public async Task TC_DOM_18_In_the_Codex_default_state_a_default_caller_is_gpt_with_the_gpt_tier()
	{
		_f.Fallback.State = new EngineFallbackModel(EngineFallbackMode.CodexDefault, "gpt-x-astra");
		var node = Node("n4", "default");

		Assert.Equal("gpt-x-astra", _f.Policy.ResolveCallerModel(node));
		Assert.Equal(ModelDomainKind.Gpt, _f.Policy.CallerDomain(node).Kind);
		Assert.Equal(_f.Tiers.GetTier("gpt-x-astra"), _f.Tiers.GetTier(_f.Policy.ResolveCallerModel(node)));
		Assert.NotEqual(Constants.Agent.DefaultModelTier, _f.Tiers.GetTier("gpt-x-astra"));

		var list = await _f.Policy.BuildModelListAsync(node, all: false, CancellationToken.None);
		Assert.StartsWith("You: gpt-x-astra (GPT-X-ASTRA), ", list);

		// Back in the normal state the same node is Claude with the default tier.
		_f.Fallback.State = EngineFallbackModel.Normal;
		Assert.Null(_f.Policy.ResolveCallerModel(node));
		Assert.Equal(ModelDomainKind.Claude, _f.Policy.CallerDomain(node).Kind);
		Assert.Equal(Constants.Agent.DefaultModelTier, _f.Tiers.GetTier(_f.Policy.ResolveCallerModel(node)));
	}

	[Fact]
	public void TC_DOM_18_The_turn_hooks_record_the_turn_resolved_model_in_each_state()
	{
		var node    = Node("n5", "default");
		var settings = new SessionModelSettings(_f.Settings, _f.Models, _f.Catalog, _f.Fallback);

		// Normal: the hooks record null (no flag), the policy sees Claude with the default tier.
		using (_f.Turns.Track("n5", settings.ResolveTurn(node, null).ModelId))
		{
			Assert.Null(_f.Policy.ResolveCallerModel(node));
			Assert.Equal(ModelDomainKind.Claude, _f.Policy.CallerDomain(node).Kind);
		}

		// Codex default: the hooks record the substituted GPT model, so the running turn is gpt.
		_f.Fallback.State = new EngineFallbackModel(EngineFallbackMode.CodexDefault, "gpt-x-astra");
		using (_f.Turns.Track("n5", settings.ResolveTurn(node, null).ModelId))
		{
			Assert.Equal("gpt-x-astra", _f.Policy.ResolveCallerModel(node));
			Assert.Equal(ModelDomainKind.Gpt, _f.Policy.CallerDomain(node).Kind);
		}
	}

	[Fact]
	public async Task TC_DOM_24_Without_Claude_Code_a_named_local_model_is_refused_before_Ollama_is_read()
	{
		_f.Cli.Available = false;
		_f.Clock.Advance(TimeSpan.FromSeconds(31));
		var reads = _f.Ollama.Calls;

		var check = await _f.Worker(_f.Cl, Qwen);
		Assert.Equal(ReachRefusal.LocalUnavailable, check.Refusal);
		Assert.Equal("Local model 'qwen3-coder:30b' is not available: local models run through Claude Code, which is not installed.", check.Message);
		Assert.Equal(reads, _f.Ollama.Calls);

		// A Claude model is not affected.
		Assert.True((await _f.Worker(_f.Cl, Sonnet)).Allowed);

		_f.Cli.Available = true;
		Assert.True((await _f.Worker(_f.Cl, Qwen)).Allowed);
	}

	[Fact]
	public async Task TC_DOM_24_Without_Claude_Code_the_roster_and_list_models_show_no_local_models_and_Ollama_is_not_read()
	{
		_f.Cli.Available = false;
		_f.Clock.Advance(TimeSpan.FromSeconds(31));
		var reads = _f.Ollama.Calls;

		var excerpt = await _f.Policy.RosterExcerptAsync(_f.Cl, CancellationToken.None);
		Assert.DoesNotContain("qwen3", excerpt);
		Assert.DoesNotContain("gemma3", excerpt);
		Assert.Contains("claude-opus-5-5", excerpt);

		var list = await _f.Policy.BuildModelListAsync(_f.Cl, all: false, CancellationToken.None);
		var lines = list.Split('\n');
		Assert.DoesNotContain("qwen3", list);
		Assert.DoesNotContain("Ollama:", list);
		Assert.Contains("Local models: not available, because Claude Code is not installed.", lines);
		Assert.Equal(reads, _f.Ollama.Calls);

		_f.Cli.Available = true;
		var normal = await _f.Policy.BuildModelListAsync(_f.Cl, all: false, CancellationToken.None);
		Assert.Contains("qwen3-coder:30b", normal);
		Assert.DoesNotContain("Local models: not available", normal);
	}

	[Fact]
	public async Task TC_DOM_20_The_roster_excerpt_lists_own_models_up_to_the_tier_then_local_models()
	{
		var excerpt = await _f.Policy.RosterExcerptAsync(_f.Cl, CancellationToken.None);
		Assert.Equal(
			"claude-opus-5-5 (tier 3, orchestrator), claude-sonnet-5-5 (tier 2, worker), claude-haiku-5-5 (tier 1, light worker), " +
			"qwen3-coder:30b (tier 0, simplest tasks), gemma3:12b (tier 0, simplest tasks)",
			excerpt);
		Assert.DoesNotContain("claude-fable", excerpt);
	}

	[Fact]
	public async Task TC_DOM_20_Fourteen_entries_list_twelve_and_the_more_tail()
	{
		_f.Ollama.Models = [.. Enumerable.Range(1, 11).Select(i => Local($"local{i:00}:1b", tools: true))];
		await _f.Models.RefreshOllamaAsync(TimeSpan.FromTicks(-1));

		var excerpt = await _f.Policy.RosterExcerptAsync(_f.Cl, CancellationToken.None);
		Assert.EndsWith(", (+2 more: list_models)", excerpt);
		Assert.Equal(12, System.Text.RegularExpressions.Regex.Matches(excerpt, @"\(tier \d, ").Count);
	}

	[Fact]
	public async Task TC_DOM_20_Unavailable_local_models_are_not_in_the_excerpt_and_Local_needs_the_cell()
	{
		_f.Ollama.Answers = false;
		await _f.Models.RefreshOllamaAsync(TimeSpan.FromTicks(-1));
		Assert.DoesNotContain("qwen3", await _f.Policy.RosterExcerptAsync(_f.Cl, CancellationToken.None));

		_f.Ollama.Answers = true;
		await _f.Models.RefreshOllamaAsync(TimeSpan.FromTicks(-1));
		_f.SetReach(Row(ModelDomainKind.Claude, ReachTarget.ApiOtherEndpoints));
		Assert.DoesNotContain("qwen3", await _f.Policy.RosterExcerptAsync(_f.Cl, CancellationToken.None));
	}

	[Fact]
	public async Task TC_DOM_20_An_API_callers_roster_is_its_own_endpoint_with_a_key()
	{
		var excerpt = await _f.Policy.RosterExcerptAsync(_f.Ap, CancellationToken.None);
		Assert.Contains("api:kimi-k3 (tier 3, orchestrator)", excerpt);
		Assert.Contains("api:deepseek-flash (tier 2, worker)", excerpt);
		Assert.DoesNotContain("api:other-key", excerpt);
		Assert.DoesNotContain("api:other-host", excerpt);
	}

	[Fact]
	public async Task The_model_required_text_for_a_missing_blank_or_default_model()
	{
		foreach (var model in new string?[] { null, "", "  ", "default", "DEFAULT" })
		{
			var check = await _f.Policy.CheckModelGivenAsync(_f.Cl, model, CancellationToken.None);
			Assert.Equal(ReachRefusal.ModelMissing, check.Refusal);
			Assert.StartsWith("A worker needs a model. Pick one with list_models. You may use: claude-opus-5-5 (tier 3, orchestrator)", check.Message);
			Assert.EndsWith(".", check.Message);
		}

		Assert.True((await _f.Policy.CheckModelGivenAsync(_f.Cl, Sonnet, CancellationToken.None)).Allowed);
	}

	[Fact]
	public async Task TC_DOM_25_No_model_wins_even_over_an_over_tier_caller()
	{
		var check = await _f.Policy.CheckModelGivenAsync(_f.ClS, null, CancellationToken.None);
		Assert.Equal(ReachRefusal.ModelMissing, check.Refusal);
	}

	[Fact]
	public async Task TC_DOM_25_Unknown_or_unavailable_comes_before_domain_and_domain_before_tier()
	{
		// Unavailable local model for a Claude caller that may not start Local: the availability text, not the domain one.
		_f.SetReach(Row(ModelDomainKind.Claude, ReachTarget.ApiOtherEndpoints));
		Assert.Equal(ReachRefusal.LocalUnavailable, (await _f.Worker(_f.Cl, "mymodel:7b")).Refusal);

		// A refused domain above the caller's tier gets the domain text, not the tier one (ClS, GPT astra is tier 3).
		_f.SetReach();
		Assert.Equal(ReachRefusal.Domain, (await _f.Worker(_f.ClS, "gpt-x-astra")).Refusal);

		// An allowed domain above the caller's tier gets the FR.16.2 text.
		_f.SetReach(Row(ModelDomainKind.Claude, ReachTarget.Gpt));
		Assert.Equal(ReachRefusal.Tier, (await _f.Worker(_f.ClS, "gpt-x-astra")).Refusal);
	}

	[Fact]
	public async Task TC_DOM_26_The_domain_refusal_text_is_golden()
	{
		const string tail = ". The reach table in Settings > General > Orchestration decides which providers a session's workers may use. You may use: ";
		const string end  = ". If only another provider's model can do the task, ask the user to decide and to name the model.";

		var clToGpt = await _f.Worker(_f.Cl, "gpt-x-sol");
		Assert.Equal(ReachRefusal.Domain, clToGpt.Refusal);
		var clRoster = await _f.Policy.RosterExcerptAsync(_f.Cl, CancellationToken.None);
		Assert.Equal("Not allowed: a session on 'claude-opus-5-5' (Claude (Anthropic)) may not start 'gpt-x-sol' (GPT (ChatGPT plan))" + tail + clRoster + end, clToGpt.Message);

		var gpToSonnet = await _f.Worker(_f.Gp, Sonnet);
		Assert.StartsWith("Not allowed: a session on 'gpt-x-astra' (GPT (ChatGPT plan)) may not start 'claude-sonnet-5-5' (Claude (Anthropic))" + tail, gpToSonnet.Message);

		var apToOpus = await _f.Worker(_f.Ap, Opus);
		Assert.StartsWith("Not allowed: a session on 'api:kimi-k3' (API: openrouter.ai, key 'openrouter') may not start 'claude-opus-5-5' (Claude (Anthropic))" + tail, apToOpus.Message);

		var apToOtherKey = await _f.Worker(_f.Ap, "api:other-key");
		Assert.StartsWith("Not allowed: a session on 'api:kimi-k3' (API: openrouter.ai, key 'openrouter') may not start 'api:other-key' (API: openrouter.ai, key 'deepseek')" + tail, apToOtherKey.Message);
		Assert.EndsWith(end, apToOtherKey.Message);
	}

	[Fact]
	public async Task TC_DOM_27_An_unknown_id_is_refused_for_callers_not_on_Claude_but_not_for_Claude()
	{
		foreach (var caller in new[] { _f.Gp, _f.Ap, _f.Lo })
		{
			var check = await _f.Worker(caller, "some-id");
			Assert.Equal(ReachRefusal.Unknown, check.Refusal);
			Assert.StartsWith("Unknown model 'some-id'. You may use: ", check.Message);
			Assert.EndsWith(".", check.Message);
		}

		Assert.True((await _f.Worker(_f.Cl, "some-id")).Allowed);
	}

	[Fact]
	public async Task The_local_unavailable_text_names_the_url_and_the_models_pulled()
	{
		var down = await _f.Worker(_f.Cl, "mymodel:7b");
		Assert.Equal(ReachRefusal.LocalUnavailable, down.Refusal);
		Assert.Equal("Local model 'mymodel:7b' is not available: Ollama does not answer at http://localhost:11434, or the model is not pulled. Local models now: qwen3-coder:30b, gemma3:12b.", down.Message);

		_f.Ollama.Answers = false;
		_f.Clock.Advance(TimeSpan.FromSeconds(31));
		var none = await _f.Worker(_f.Cl, Qwen);
		Assert.Equal("Local model 'qwen3-coder:30b' is not available: Ollama does not answer at http://localhost:11434, or the model is not pulled. Local models now: none.", none.Message);

		_f.Ollama.Answers = true;
		_f.Clock.Advance(TimeSpan.FromSeconds(31));
		Assert.True((await _f.Worker(_f.Cl, Qwen)).Allowed);
	}

	[Fact]
	public async Task TC_DOM_22_The_list_is_re_read_only_when_a_tool_names_a_local_model_and_the_last_read_is_older_than_30_s()
	{
		var calls = _f.Ollama.Calls; // the startup read
		Assert.Equal(1, calls);

		await _f.Worker(_f.Cl, Qwen);
		await _f.Worker(_f.Cl, Sonnet);
		Assert.Equal(1, _f.Ollama.Calls); // within 30 s, and a Claude model reads nothing

		_f.Clock.Advance(TimeSpan.FromSeconds(31));
		await _f.Worker(_f.Cl, Sonnet);
		Assert.Equal(1, _f.Ollama.Calls); // a Claude id does not trigger a read

		await _f.Worker(_f.Cl, Qwen);
		Assert.Equal(2, _f.Ollama.Calls);

		_f.Clock.Advance(TimeSpan.FromSeconds(31));
		await _f.Worker(_f.Cl, "mymodel:7b"); // an id with a tag does
		Assert.Equal(3, _f.Ollama.Calls);

		_f.Clock.Advance(TimeSpan.FromSeconds(31));
		await _f.Policy.BuildModelListAsync(_f.Cl, all: false, CancellationToken.None); // list_models does
		Assert.Equal(4, _f.Ollama.Calls);

		_f.Clock.Advance(TimeSpan.FromMinutes(10)); // no timer: nothing reads while no tool is called
		Assert.Equal(4, _f.Ollama.Calls);
	}

	[Fact]
	public async Task TC_DOM_22_A_successful_read_replaces_the_list_and_raises_the_update_and_a_failed_read_empties_it()
	{
		var raised = 0;
		_f.Models.ModelsUpdated += (_, _) => raised++;
		_f.Ui.RunPending();
		raised = 0;

		_f.Ollama.Models = [Local(Qwen, true), Local("new-model:3b", true)];
		_f.Clock.Advance(TimeSpan.FromSeconds(31));
		await _f.Worker(_f.Cl, Qwen);
		_f.Ui.RunPending();
		Assert.Equal(1, raised);
		Assert.True(_f.Catalog.DomainOf("new-model:3b").IsAvailable);

		_f.Ollama.Answers = false;
		_f.Clock.Advance(TimeSpan.FromSeconds(31));
		await _f.Worker(_f.Cl, Qwen);
		_f.Ui.RunPending();
		Assert.Equal(2, raised);
		Assert.False(_f.Catalog.DomainOf(Qwen).IsAvailable);
		Assert.Empty(_f.Models.GetCachedModels().Where(m => m.Provider == ModelProvider.Ollama));
	}

	[Fact]
	public async Task TC_DOM_22_A_successful_read_that_returns_the_same_list_does_not_raise_the_update()
	{
		var raised = 0;
		_f.Models.ModelsUpdated += (_, _) => raised++;
		_f.Ui.RunPending();
		raised = 0;

		_f.Clock.Advance(TimeSpan.FromSeconds(31));
		await _f.Worker(_f.Cl, Qwen);
		_f.Ui.RunPending();
		Assert.Equal(2, _f.Ollama.Calls);   // it did read
		Assert.Equal(0, raised);            // the list is the same
	}
}
