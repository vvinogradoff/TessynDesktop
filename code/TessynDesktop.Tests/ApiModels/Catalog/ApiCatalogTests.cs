using System.Text.Json;
using System.Text.Json.Nodes;
using TessynDesktop.Models;
using TessynDesktop.Models.Remote;
using TessynDesktop.Services;
using TessynDesktop.Services.ApiModels;
using TessynDesktop.Tests.Services;

namespace TessynDesktop.Tests.ApiModels.Catalog;

/// <summary>
/// The catalog side of API models (FR.34.9, FR.34.18, FR.34.20): the merged list, the efforts and modalities, the wire value of the provider, the
/// tiers and the id rules (TC.AM.28, 29, 32, 64). Fixture D of TC.AM.01.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class ApiCatalogTests : IDisposable
{
	private sealed class ScriptedOllama : IOllamaModelService
	{
		public int Asked;
		public List<ClaudeModelInfo> Models { get; set; } = [];

		public Task<IReadOnlyList<ClaudeModelInfo>> GetModelsAsync(string baseUrl, CancellationToken cancellationToken = default)
		{
			Interlocked.Increment(ref Asked);
			return Task.FromResult<IReadOnlyList<ClaudeModelInfo>>(Models);
		}
	}

	private readonly string _dir = Path.Combine(Path.GetTempPath(), "api-catalog-" + Guid.NewGuid().ToString("N")[..8]);
	private readonly AppSettingsService _settings;
	private readonly ApiKeyStore _keys;
	private readonly ApiModelRegistry _registry;
	private readonly ScriptedOllama _ollama = new() { Models = [new("qwen3:8b", "", "qwen3:8b", ModelProvider.Ollama)] };
	private readonly QueueingUiDispatcher _ui = new();

	public ApiCatalogTests()
	{
		Directory.CreateDirectory(_dir);
		_settings = new AppSettingsService(_dir);
		_keys     = new ApiKeyStore(Path.Combine(_dir, "api-keys.dat"));
		_registry = new ApiModelRegistry(_settings, _keys);
		_keys.Save("or-test", "sk-test-0123456789");
	}

	public void Dispose()
	{
		try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
	}

	private ApiModelDefinition Add(string displayName, int tier, ApiModelType type = ApiModelType.Anthropic, string modelName = "deepseek/deepseek-v4.1-flash-1017",
		string url = "https://upstream-a.test/anthropic", bool vision = false, bool reasoning = true) =>
		_registry.Save(new ApiModelDefinition
		{
			DisplayName = displayName, EndpointUrl = url, ModelName = modelName, ApiKeyName = "or-test", Type = type, Tier = tier,
			SupportsVision = vision, SupportsReasoning = reasoning, ContextWindow = 1_000_000, MaxOutputTokens = 32_000,
		});

	private ClaudeModelService NewModels() => new(_ollama, _settings, _ui, _registry);

	// ---- TC.AM.32 ----

	[Fact]
	public void TC_AM_32_the_api_models_are_in_the_list_before_the_first_ollama_discovery_returns()
	{
		Add("DeepSeek V4 Flash", 2);

		var models = NewModels();

		var api = Assert.Single(models.GetCachedModels(), m => m.Provider == ModelProvider.Api);
		Assert.Equal(("api:deepseek-v4-flash", "DeepSeek V4 Flash", true), (api.Id, api.DisplayName, api.SupportsTools));
		Assert.Equal(0, _ollama.Asked);   // nothing was asked of anyone to build it
	}

	[Fact]
	public async Task TC_AM_32_a_save_and_a_delete_re_merge_the_list_and_raise_models_updated()
	{
		var models = NewModels();
		var raised = 0;
		models.ModelsUpdated += (_, _) => raised++;
		Assert.DoesNotContain(models.GetCachedModels(), m => m.Provider == ModelProvider.Api);

		var saved = Add("DeepSeek V4 Flash", 2);
		Assert.Contains(models.GetCachedModels(), m => m.Id == saved.Id);   // synchronously: the next turn already sees it
		_ui.RunPending();
		Assert.Equal(1, raised);

		_registry.Delete(saved.Id);
		Assert.DoesNotContain(models.GetCachedModels(), m => m.Id == saved.Id);
		_ui.RunPending();
		Assert.Equal(2, raised);

		await models.EnsureModelsLoadedAsync();
		Add("GLM OA", 1, ApiModelType.OpenAI, "z-ai/glm-test", "https://upstream-b.test/v1/chat/completions", vision: true);
		Assert.Equal(["claude-fable-5-2", "claude-opus-5-5", "claude-sonnet-5-5", Constants.ClaudeAssist.PreferredModelId, "qwen3:8b", "api:glm-oa"],
			models.GetCachedModels().Select(m => m.Id));   // Claude, then Local, then API
	}

	[Fact]
	public async Task TC_AM_32_models_refresh_re_reads_the_api_models_and_calls_no_provider()
	{
		var models = NewModels();
		Add("DeepSeek V4 Flash", 2);

		await models.RefreshAsync();

		Assert.Equal(1, _ollama.Asked);   // the one lookup the refresh always did; the API models came from the registry alone
		Assert.Contains(models.GetCachedModels(), m => m.Id == "api:deepseek-v4-flash");
		Assert.Contains(models.GetCachedModels(), m => m.Id == "qwen3:8b");
	}

	// ---- TC.AM.28 ----

	private async Task<JsonNode> CatalogGetAsync(ClaudeModelService models)
	{
		var catalog = new SessionModelCatalog(models);
		var module  = new CatalogRpcModule(models, _settings, new ProfileLabelService(new FakeProfileServiceForTurnService(), _settings), catalog);
		return (await RemoteTestHelpers.CallAsync(module, "catalog.get", "{}"))!;
	}

	[Fact]
	public async Task TC_AM_28_catalog_get_lists_the_api_models_after_local_with_only_id_name_provider_engine_and_efforts()
	{
		Add("DeepSeek V4 Flash", 2);
		Add("GLM OA", 1, ApiModelType.OpenAI, "z-ai/glm-test", "https://upstream-b.test/v1/chat/completions", vision: true, reasoning: false);
		var models = NewModels();
		await models.EnsureModelsLoadedAsync();

		var json   = await CatalogGetAsync(models);
		var list   = json["models"]!.AsArray();
		var ids    = list.Select(m => (string)m!["id"]!).ToList();

		Assert.Equal(["default", "claude-fable-5-2", "claude-opus-5-5", "claude-sonnet-5-5", Constants.ClaudeAssist.PreferredModelId, "qwen3:8b", "api:deepseek-v4-flash", "api:glm-oa"], ids);

		var deepseek = list.Single(m => (string)m!["id"]! == "api:deepseek-v4-flash")!.AsObject();
		Assert.Equal(("DeepSeek V4 Flash", "api", "claude"), ((string)deepseek["displayName"]!, (string)deepseek["provider"]!, (string)deepseek["engine"]!));
		Assert.Equal(["max", "high", "medium", "low"], deepseek["efforts"]!.AsArray().Select(e => (string)e!["id"]!));
		Assert.Equal(["id", "displayName", "provider", "engine", "efforts"], deepseek.Select(p => p.Key));   // nothing else, in particular no URL, key name or Type

		var glm = list.Single(m => (string)m!["id"]! == "api:glm-oa")!;
		Assert.Empty(glm["efforts"]!.AsArray());   // reasoning off: the picker shows only Default
	}

	[Fact]
	public async Task TC_AM_28_no_url_key_name_type_provider_model_name_or_price_appears_anywhere_in_catalog_get()
	{
		Add("DeepSeek V4 Flash", 2);
		Add("GLM OA", 1, ApiModelType.OpenAI, "z-ai/glm-test", "https://upstream-b.test/v1/chat/completions");
		var models = NewModels();
		await models.EnsureModelsLoadedAsync();

		var text = (await CatalogGetAsync(models)).ToJsonString();

		foreach (var secret in new[] { "upstream-a.test", "upstream-b.test", "or-test", "sk-test", "deepseek/deepseek-v4.1-flash-1017", "z-ai/glm-test", "apiKey", "keyName", "endpoint", "modelName" })
			Assert.DoesNotContain(secret, text, StringComparison.OrdinalIgnoreCase);

		Assert.DoesNotContain("price", text, StringComparison.OrdinalIgnoreCase);   // no price member on any model (FR.18.7 as amended)
		Assert.DoesNotContain("perMillion", text, StringComparison.OrdinalIgnoreCase);
	}

	[Fact]
	public void TC_AM_28_the_session_catalog_puts_api_after_ollama_and_sets_modalities_from_vision()
	{
		Add("DeepSeek V4 Flash", 2, vision: false);
		Add("GLM OA", 1, vision: true);
		var catalog = new SessionModelCatalog(NewModels());

		var entries = catalog.GetModels();
		Assert.Equal(["api:deepseek-v4-flash", "api:glm-oa"], entries.Skip(entries.Count - 2).Select(e => e.Id));
		Assert.Equal(["text"], catalog.Find("api:deepseek-v4-flash")!.InputModalities);
		Assert.Equal(["text", "image"], catalog.Find("api:glm-oa")!.InputModalities);
	}

	[Fact]
	public void TC_AM_28_find_is_case_insensitive_and_an_api_id_is_never_a_gpt_id()
	{
		Add("DeepSeek V4 Flash", 2);
		var catalog = new SessionModelCatalog(NewModels());

		Assert.Equal("api:deepseek-v4-flash", catalog.Find("API:DeepSeek-V4-Flash")!.Id);
		Assert.Equal(("claude", ModelProvider.Api), (catalog.Find("api:deepseek-v4-flash")!.EngineId, catalog.Find("api:deepseek-v4-flash")!.Provider));
		Assert.True(catalog.LooksLikeGpt("gpt-5"));
		Assert.False(catalog.LooksLikeGpt("api:gpt-5"));
		Assert.False(catalog.LooksLikeGpt("api:o3-mini"));
		Assert.False(catalog.IsGpt("api:gpt-5"));
	}

	[Fact]
	public void TC_AM_28_the_engine_selector_resolves_every_api_id_to_claude()
	{
		Add("DeepSeek V4 Flash", 2);
		var selector = new ModelEngineSelector(new SessionModelCatalog(NewModels()));
		var node = new SessionNodeModel { Name = "S", FileName = "s.jsonl" };

		Assert.Equal(Constants.SessionEngines.Claude, selector.SelectEngineId(node, "api:deepseek-v4-flash"));
		Assert.Equal(Constants.SessionEngines.Claude, selector.SelectEngineId(node, "api:gpt-5"));      // never a GPT id, and no "catalog not loaded" null
		Assert.Equal(Constants.SessionEngines.Claude, selector.SelectEngineId(node, "api:not-defined"));
	}

	// ---- TC.AM.29 ----

	[Fact]
	public void TC_AM_29_the_api_provider_is_sent_as_api_and_read_back()
	{
		var wire = JsonSerializer.Serialize(new ModelOptionDto("api:x", "X", ModelProvider.Api), TdcpJsonOptions.Default);

		Assert.Contains("\"provider\":\"api\"", wire);
		Assert.Equal(ModelProvider.Api, JsonSerializer.Deserialize<ModelOptionDto>(wire, TdcpJsonOptions.Default)!.Provider);
		Assert.Contains("\"provider\":\"openAI\"", JsonSerializer.Serialize(new ModelOptionDto("g", "G", ModelProvider.OpenAI), TdcpJsonOptions.Default));
	}

	[Theory]
	[InlineData("anthropic", ModelProvider.Anthropic)]
	[InlineData("ollama", ModelProvider.Ollama)]
	[InlineData("openAI", ModelProvider.OpenAI)]
	[InlineData("api", ModelProvider.Api)]
	[InlineData("somethingNew", ModelProvider.Api)]   // not Claude, and no exception
	public void TC_AM_29_an_unknown_provider_string_does_not_throw_and_is_an_api_model(string provider, ModelProvider expected)
	{
		var model = JsonSerializer.Deserialize<ModelOptionDto>($$"""{"id":"m","displayName":"M","provider":"{{provider}}","engine":"claude"}""", TdcpJsonOptions.Default)!;

		Assert.Equal(expected, model.Provider);
	}

	[Fact]
	public void TC_AM_29_a_missing_provider_stays_null()
	{
		var model = JsonSerializer.Deserialize<ModelOptionDto>("""{"id":"default","displayName":"Default"}""", TdcpJsonOptions.Default)!;

		Assert.Null(model.Provider);
	}

	// ---- TC.AM.64 ----

	[Fact]
	public void TC_AM_64_the_configured_tier_wins_over_the_substring_rule_and_an_unknown_api_id_is_tier_0()
	{
		var opusViaOr = Add("Claude Opus via OR", 1, modelName: "anthropic/claude-opus-5-5");
		var flash     = Add("DeepSeek V4 Flash", 2);
		var big       = Add("Big One", 3);
		var catalog   = new SessionModelCatalog(NewModels());
		var tiers     = new ModelTierResolver(_settings, catalog, _registry);

		Assert.Equal("api:claude-opus-via-or", opusViaOr.Id);
		Assert.Equal(1, tiers.GetTier(opusViaOr.Id));
		Assert.Equal(2, tiers.GetTier(flash.Id));
		Assert.Equal(0, tiers.GetTier("api:not-defined"));
		Assert.Equal(0, tiers.GetTier("api:anthropic/claude-opus-5-5"));   // the substring rule never applies to an api: id
		Assert.Equal(2, tiers.GetTier("API:DeepSeek-V4-Flash"));

		Assert.True(tiers.IsAllowed("claude-opus-5-5", opusViaOr.Id));      // Opus may spawn it
		Assert.True(tiers.IsAllowed("claude-sonnet-5-5", flash.Id));        // a Sonnet caller may spawn a tier-2 API model
		Assert.False(tiers.IsAllowed("claude-sonnet-5-5", big.Id));         // but not a tier-3 one
		Assert.True(tiers.IsAllowed(big.Id, "claude-sonnet-5-5"));          // the tier of an API-model caller is its configured tier
		Assert.False(tiers.IsAllowed(opusViaOr.Id, "claude-sonnet-5-5"));
	}

	[Fact]
	public async Task TC_AM_64_amended_reach_comes_before_the_tier_for_api_callers_and_a_gpt_caller_may_start_no_api_model()
	{
		var kimi     = Add("Kimi K3", 3);
		var flash    = Add("DeepSeek V4 Flash", 2);
		var elsewhere = Add("Elsewhere", 2, url: "https://other-host.test/v1");
		var models   = NewModels();
		var catalog  = new SessionModelCatalog(models, null, _registry);
		var policy   = TessynDesktop.Tests.Services.Orchestration.McpPolicyHelper.Create(_settings, models, catalog, new ModelTierResolver(_settings, catalog, _registry), _registry);
		var ap       = TessynDesktop.Tests.Services.Orchestration.OrchestrationFixture.Node("ap", kimi.Id);
		var gp       = TessynDesktop.Tests.Services.Orchestration.OrchestrationFixture.Node("gp", "gpt-x-sol");
		var opus     = TessynDesktop.Tests.Services.Orchestration.OrchestrationFixture.Node("opus", "claude-opus-5-5");

		Assert.True((await policy.CheckWorkerModelAsync(opus, kimi.Id, default)).Allowed);                 // a Claude caller may start API models of other endpoints
		Assert.True((await policy.CheckWorkerModelAsync(ap, flash.Id, default)).Allowed);                  // same host and key
		Assert.Equal(ReachRefusal.Domain, (await policy.CheckWorkerModelAsync(ap, elsewhere.Id, default)).Refusal);   // another host
		Assert.Equal(ReachRefusal.Domain, (await policy.CheckWorkerModelAsync(ap, "claude-haiku-5-5", default)).Refusal);
		Assert.Equal(ReachRefusal.Domain, (await policy.CheckWorkerModelAsync(gp, flash.Id, default)).Refusal);
		Assert.Equal(ReachRefusal.Domain, (await policy.CheckWorkerModelAsync(gp, kimi.Id, default)).Refusal);
		Assert.True((await policy.CheckWorkerModelAsync(ap, "qwen3:8b", default)).Allowed);                 // local models stay allowed
	}

	[Fact]
	public void TC_AM_64_the_claude_rules_are_unchanged()
	{
		var tiers = new ModelTierResolver(_settings, new SessionModelCatalog(NewModels()), _registry);

		Assert.Equal([4, 3, 2, 1, 0], new[] { "claude-fable-5-2", "claude-opus-5-5", "claude-sonnet-5-5", "claude-haiku-5-5", "qwen3:8b" }.Select(tiers.GetTier));
		Assert.Equal(ModelTierService.GetTier(null), tiers.GetTier(null));
		Assert.Equal(0, ModelTierService.GetTier("api:claude-opus-5-5"));   // the static fallback without the registry
	}
}
