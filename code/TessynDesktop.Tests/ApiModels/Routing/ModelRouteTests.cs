using TessynDesktop.Models;
using TessynDesktop.Models.Engines;
using TessynDesktop.Services;
using TessynDesktop.Services.ApiModels;
using TessynDesktop.Tests.Services;
using TessynDesktop.Tests.Services.Engines;
using TessynDesktop.Tests.Services.Turns;

namespace TessynDesktop.Tests.ApiModels.Routing;

/// <summary>FR.34.10, FR.34.13 (route equality), FR.34.23 (the refusals the resolver reports), FR.34.24.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class ModelRouteTests : IDisposable
{
	private const string OllamaId = "gemma4:26b";
	private const string ClaudeId = "claude-sonnet-5-5";

	private static readonly ClaudeModelInfo[] Catalog =
	[
		new(ClaudeId, "sonnet", "Sonnet"),
		new(OllamaId, "", "Gemma", ModelProvider.Ollama, SupportsTools: true),
	];

	private readonly ApiRouteEnv _env;

	public ModelRouteTests()
	{
		_env = new ApiRouteEnv(() => new FakeModelServiceForTurnService { Models = Catalog });
	}

	public void Dispose() => _env.Dispose();

	// ── TC.AM.33 ─────────────────────────────────────────────────────────────────────────────────

	public static TheoryData<string, ModelRouteKind> Models => new()
	{
		{ ClaudeId, ModelRouteKind.Anthropic },
		{ OllamaId, ModelRouteKind.Ollama },
		{ ApiRouteEnv.ModelId, ModelRouteKind.Api },
	};

	/// <summary>TC.AM.33: one route from the interactive resolver, the headless turn, compaction, a correction and the streaming spawn.</summary>
	[Theory]
	[MemberData(nameof(Models))]
	public async Task TC_AM_33_every_launch_site_gets_the_route_of_the_resolver(string modelId, ModelRouteKind kind)
	{
		var expected = _env.Resolver.Resolve(modelId).Route!;
		Assert.Equal(kind, expected.Kind);

		// 1. The interactive resolver.
		var profiles = new FakeProfileServiceForTurnService();
		var interactive = new TurnSettingsResolver(_env.Settings, new ProfileEnvTurnService(), profiles,
			new FakeModelServiceForTurnService { Models = Catalog }, new ProfileLabelService(profiles, _env.Settings), routes: _env.Resolver);
		var node = Node(modelId);
		var settings = await interactive.ResolveAsync(node, null);
		Assert.Equal(expected, settings.Route);

		// 2. The headless turn (SessionTurnService).
		var process = new FakeProcessManagerForTurnService
		{
			EmitEvents = onEvent =>
			{
				onEvent(new ClaudeStreamEvent { Type = "result", SessionId = "s-1" });
				return Task.CompletedTask;
			},
		};
		var files = new FakeFileServiceForTurnService();
		using var attention = new AttentionTestEnv();
		using var tags = new TagTestEnv();
		var turns = new SessionTurnService(
			TestEngines.Claude(new FakeStreamingManagerForTurnService(), process, files, _env.Settings,
				new FakeSessionStatusServiceForTurnService(), new Lazy<IAgentMcpServer>(() => _env.Listener)),
			files, _env.Settings, profiles, new FakeRegistryForTurnService(), new FakeModelServiceForTurnService { Models = Catalog },
			new Lazy<ITelegramBridgeService>(() => new FakeBridgeForTurnService()), attention.Service, tags.Service,
			new ProfileLabelService(profiles, _env.Settings), routes: _env.Resolver);
		var headless = await turns.RunTurnAsync(Node(modelId), "hello", TurnSource.Scheduled);
		Assert.False(headless.IsError);
		Assert.Equal(expected, Assert.Single(process.Routes).route);

		// 3. Compaction.
		var compactionFiles = new SessionFileService(_env.Settings);
		_env.Settings.Settings.SessionFilesRoot = _env.Root;
		var fileName = compactionFiles.CreateSessionFile();
		compactionFiles.AppendMessage(fileName, Constants.SessionFile.RoleUser, "q");
		compactionFiles.AppendMessage(fileName, Constants.SessionFile.RoleAssistant, "a");
		var compactionProcess = new CompactionProcessManagerFake
		{
			Behaviour = (onEvent, _) =>
			{
				onEvent(new ClaudeStreamEvent { Type = "assistant", Content = "compacted" });
				return Task.CompletedTask;
			},
		};
		var compaction = new SessionCompactionService(compactionProcess, compactionFiles, _env.Settings, new FakeRegistryForTurnService(),
			new CompactionTurnServiceFake(), routes: _env.Resolver);
		var compactNode = new SessionNodeModel
		{
			NodeId = "node-1", Name = "S", FileName = fileName, WorkingDirectory = _env.Root, ModelId = modelId,
		};
		await compaction.CompactAsync(compactNode, new SessionCompactionOptionsModel(modelId, null, null, null));
		Assert.Equal(expected, Assert.Single(compactionProcess.Calls).Route);

		// 4. A mid-run correction and 5. the streaming spawn: both use the turn settings of site 1.
		using var h = new TurnEngineHarness();
		var engine = new ClaudeSessionEngine(h.Process, h.Streaming, h.Files, h.Settings, h.Status, new Lazy<IAgentMcpServer>(() => h.Mcp));
		engine.SendCorrection(node, settings, "correct");
		Assert.Equal(expected, Assert.Single(h.Process.Calls).Route);

		h.Streaming.ScriptEvents(new ClaudeStreamEvent { Type = "result", SessionId = "s-2" });
		await engine.RunTurnAsync(new EngineTurnRequest(node, "hi", "hi", null, settings, null, EngineTurnMode.Interactive, Persistent: true),
			new RecordingEngineSink(), CancellationToken.None).Within();
		Assert.Equal(expected, Assert.Single(h.Streaming.EnsureCalls).Params.Route);
	}

	[Fact]
	public void The_model_lookup_is_case_insensitive()
	{
		var upper = _env.Resolver.Resolve(OllamaId.ToUpperInvariant());
		Assert.Equal(ModelRouteKind.Ollama, upper.Route!.Kind);
		Assert.Equal(OllamaId, upper.ModelInfo!.Id);

		var apiUpper = _env.Resolver.Resolve("API:Deepseek-V4-Flash");
		Assert.True(apiUpper.IsResolved);
		Assert.Equal(ApiRouteEnv.ModelId, apiUpper.Route!.Api!.Id);
	}

	[Fact]
	public void An_ollama_model_without_tool_support_disables_tools_and_an_api_model_never_does()
	{
		var noTools = new ModelRouteResolver(_env.Settings, new FakeModelServiceForTurnService
		{
			Models = [new ClaudeModelInfo("tiny:1b", "", "Tiny", ModelProvider.Ollama, SupportsTools: false)],
		}, _env.Registry);

		Assert.True(noTools.Resolve("tiny:1b").DisableTools);
		Assert.Equal("http://ollama.local:11434", noTools.Resolve("tiny:1b").Route!.OllamaBaseUrl);
		Assert.False(_env.Resolver.Resolve(ApiRouteEnv.ModelId).DisableTools);
	}

	[Fact]
	public void An_api_id_is_resolved_through_the_registry_not_the_catalog()
	{
		// The catalog does not list the API model; the route is built anyway (worker D adds it to the catalog separately).
		Assert.DoesNotContain(Catalog, m => m.Id == ApiRouteEnv.ModelId);
		var resolution = _env.Resolver.Resolve(ApiRouteEnv.ModelId);

		Assert.True(resolution.IsResolved);
		Assert.Equal("deepseek/deepseek-v4.1-flash", resolution.Route!.Api!.ModelName);
	}

	// ── FR.34.23: what the resolver reports ──────────────────────────────────────────────────────

	[Fact]
	public void A_deleted_api_model_is_refused_naming_the_id()
	{
		var resolution = _env.Resolver.Resolve("api:gone");

		Assert.False(resolution.IsResolved);
		Assert.Null(resolution.Route);
		Assert.Equal("API model 'api:gone' no longer exists. Pick another model, or add it again in Settings > API Models.", resolution.Error);
	}

	[Fact]
	public void An_api_model_whose_key_is_not_stored_is_refused_naming_the_model_and_the_key_and_never_a_value()
	{
		Assert.True(_env.Keys.Delete(ApiRouteEnv.KeyName));

		var resolution = _env.Resolver.Resolve(ApiRouteEnv.ModelId);

		Assert.Equal("API model 'DeepSeek V4 Flash': key 'openrouter' is not stored. Set it in Settings > API Models.", resolution.Error);
		Assert.DoesNotContain(ApiRouteEnv.KeyValue, resolution.Error);
	}

	[Fact]
	public void A_listener_that_is_down_refuses_the_turn_with_the_gateway_message()
	{
		_env.Listener.Port = 0;

		Assert.Equal(Constants.ApiModels.ListenerDownMessage, _env.Resolver.Resolve(ApiRouteEnv.ModelId).Error);
		// Claude and Ollama do not need the listener.
		Assert.True(_env.Resolver.Resolve(ClaudeId).IsResolved);
	}

	[Fact]
	public async Task TC_AM_73_the_interactive_resolver_refuses_a_deleted_model_like_a_pin_to_a_missing_profile()
	{
		Assert.True(_env.Registry.Delete(ApiRouteEnv.ModelId));
		var profiles = new FakeProfileServiceForTurnService();
		var interactive = new TurnSettingsResolver(_env.Settings, new ProfileEnvTurnService(), profiles,
			new FakeModelServiceForTurnService { Models = Catalog }, new ProfileLabelService(profiles, _env.Settings), routes: _env.Resolver);

		var ex = await Assert.ThrowsAsync<TdcpException>(() => interactive.ResolveAsync(Node(ApiRouteEnv.ModelId), null));

		Assert.Equal("API model 'api:deepseek-v4-flash' no longer exists. Pick another model, or add it again in Settings > API Models.", ex.Message);
	}

	[Fact]
	public async Task TC_AM_72_the_interactive_resolver_refuses_a_model_without_its_key_naming_model_and_key()
	{
		_env.Keys.Delete(ApiRouteEnv.KeyName);
		var profiles = new FakeProfileServiceForTurnService();
		var interactive = new TurnSettingsResolver(_env.Settings, new ProfileEnvTurnService(), profiles,
			new FakeModelServiceForTurnService { Models = Catalog }, new ProfileLabelService(profiles, _env.Settings), routes: _env.Resolver);

		var ex = await Assert.ThrowsAsync<TdcpException>(() => interactive.ResolveAsync(Node(ApiRouteEnv.ModelId), null));

		Assert.Contains("'DeepSeek V4 Flash'", ex.Message);
		Assert.Contains("key 'openrouter' is not stored", ex.Message);
	}

	// ── FR.34.13: when two routes are the same ───────────────────────────────────────────────────

	[Fact]
	public void Routes_are_equal_when_a_process_on_one_serves_the_other()
	{
		Assert.Equal(ModelRoute.Anthropic, new ModelRoute(ModelRouteKind.Anthropic));
		Assert.Equal(ModelRoute.ForOllama("http://a:1"), ModelRoute.ForOllama("http://a:1/"));
		Assert.NotEqual(ModelRoute.ForOllama("http://a:1"), ModelRoute.ForOllama("http://b:1"));
		Assert.NotEqual(ModelRoute.Anthropic, ModelRoute.ForOllama("http://a:1"));
		Assert.Equal(ModelRoute.ForApi(_env.Model), ModelRoute.ForApi(_env.Model.Clone()));
		Assert.Equal(ModelRoute.ForApi(_env.Model).GetHashCode(), ModelRoute.ForApi(_env.Model.Clone()).GetHashCode());

		var other = _env.Registry.Save(new ApiModelDefinition
		{
			DisplayName = "Other", EndpointUrl = "https://openrouter.ai/api/v1", ModelName = "x/y", ApiKeyName = ApiRouteEnv.KeyName, Tier = 1,
		});
		Assert.NotEqual(ModelRoute.ForApi(_env.Model), ModelRoute.ForApi(other));
	}

	[Theory]
	[InlineData(nameof(ApiModelDefinition.ModelName))]
	[InlineData(nameof(ApiModelDefinition.EndpointUrl))]
	[InlineData(nameof(ApiModelDefinition.ApiKeyName))]
	[InlineData(nameof(ApiModelDefinition.ContextWindow))]
	[InlineData(nameof(ApiModelDefinition.MaxOutputTokens))]
	[InlineData(nameof(ApiModelDefinition.Type))]
	[InlineData(nameof(ApiModelDefinition.SupportsReasoning))]
	public void A_changed_definition_of_the_same_model_is_another_route(string member)
	{
		var changed = _env.Model.Clone();
		switch (member)
		{
			case nameof(ApiModelDefinition.ModelName): changed.ModelName += "-2"; break;
			case nameof(ApiModelDefinition.EndpointUrl): changed.EndpointUrl = "https://other.example/v1"; break;
			case nameof(ApiModelDefinition.ApiKeyName): changed.ApiKeyName = "second"; break;
			case nameof(ApiModelDefinition.ContextWindow): changed.ContextWindow = 200_000; break;
			case nameof(ApiModelDefinition.MaxOutputTokens): changed.MaxOutputTokens = 8_000; break;
			case nameof(ApiModelDefinition.Type): changed.Type = ApiModelType.Anthropic; break;
			case nameof(ApiModelDefinition.SupportsReasoning): changed.SupportsReasoning = false; break;
		}

		Assert.NotEqual(ModelRoute.ForApi(_env.Model), ModelRoute.ForApi(changed));
	}

	// ── TC.AM.74: Claude Assist never uses API models ────────────────────────────────────────────

	[Fact]
	public void TC_AM_74_the_assist_fallback_order_skips_api_and_ollama_ids()
	{
		var models = new List<ClaudeModelInfo>(Catalog)
		{
			new(ApiRouteEnv.ModelId, "", "DeepSeek", ModelProvider.Api),
		};

		var api = ClaudeAssistService.GetModelFallbackOrderFromId(ApiRouteEnv.ModelId, models);
		var apiNotInCatalog = ClaudeAssistService.GetModelFallbackOrderFromId("api:unlisted", Catalog);
		var ollama = ClaudeAssistService.GetModelFallbackOrderFromId(OllamaId, models);
		var claude = ClaudeAssistService.GetModelFallbackOrderFromId(ClaudeId, models);

		Assert.Equal([Constants.ClaudeAssist.PreferredModel, null], api);
		Assert.Equal([Constants.ClaudeAssist.PreferredModel, null], apiNotInCatalog);
		Assert.Equal([Constants.ClaudeAssist.PreferredModel, null], ollama);
		Assert.Contains("sonnet", claude);
	}

	private static SessionNodeModel Node(string modelId) => new()
	{
		NodeId = "node-1", Name = "S", FileName = "node-1.txt", WorkingDirectory = @"C:\proj", ModelId = modelId,
	};
}
