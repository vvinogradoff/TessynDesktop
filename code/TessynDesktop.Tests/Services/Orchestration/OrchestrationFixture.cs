using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Codex;
using TessynDesktop.Models;
using TessynDesktop.Services;
using TessynDesktop.Services.ApiModels;

namespace TessynDesktop.Tests.Services.Orchestration;

/// <summary>
/// Fixture E of TC.DOM.01 at unit level: the Anthropic catalog, four GPT models, a fake Ollama discovery with a fake clock, a real API registry
/// with the four API models, and the callers Cl (Opus), ClS (Sonnet), Gp, Ap and Lo. Disposing deletes the temp dir.
/// </summary>
/// <remarks>Created by Claude</remarks>
internal sealed class OrchestrationFixture : IDisposable
{
	public const string Opus = "claude-opus-5-5";
	public const string Sonnet = "claude-sonnet-5-5";
	public const string Haiku = "claude-haiku-5-5";
	public const string Fable = "claude-fable-5-2";
	public const string Qwen = "qwen3-coder:30b";
	public const string Gemma = "gemma3:12b";

	private readonly string _root = Path.Combine(Path.GetTempPath(), "orch-fixture-" + Guid.NewGuid().ToString("N"));

	public OrchestrationFixture()
	{
		Directory.CreateDirectory(_root);
		Settings = new AppSettingsService(_root);
		var keys = new ApiKeyStore(Path.Combine(_root, "api-keys.dat"));
		keys.Save("openrouter", "sk-test-0123456789");
		keys.Save("deepseek", "sk-test-9876543210");
		Registry = new ApiModelRegistry(Settings, keys);

		Define("Kimi K3", "https://openrouter.ai/api/v1/chat/completions", "openrouter", 3, 256_000, vision: false, reasoning: true);
		Define("DeepSeek Flash", "https://openrouter.ai/api/v1/chat/completions", "openrouter", 2, 1_000_000, vision: true, reasoning: false);
		Define("Other Key", "https://OpenRouter.ai:443/api/v1/chat/completions", "deepseek", 2, null, vision: false, reasoning: false);
		Define("Other Host", "https://api.example.test/v1/chat/completions", "openrouter", 2, null, vision: false, reasoning: false);

		Ollama.Models = [Local(Qwen, tools: true), Local(Gemma, tools: false)];
		Models  = new ClaudeModelService(Ollama, Settings, Ui, Registry, Clock);
		Gpt     = new FakeGptCatalog(["gpt-x-astra", "gpt-x-sol", "gpt-x-terra", "gpt-x-luna"]);
		Catalog = new SessionModelCatalog(Models, Gpt, Registry);
		Tiers   = new ModelTierResolver(Settings, Catalog, Registry);
		Reach   = new OrchestrationReachTable(Settings);
		Turns   = new JournalTurnModels();
		Policy  = new OrchestrationPolicy(Catalog, Tiers, Reach, Turns, new SessionModelSettings(Settings, Models, Catalog, Fallback), Models, Registry, Clock, claudeCli: Cli);

		Cl  = Caller("cl", Opus);
		ClS = Caller("cls", Sonnet);
		Gp  = Caller("gp", "gpt-x-astra");
		Ap  = Caller("ap", "api:kimi-k3");
		Lo  = Caller("lo", Qwen);
	}

	public AppSettingsService Settings { get; }
	public ApiModelRegistry Registry { get; }
	public FakeOllamaDiscovery Ollama { get; } = new();
	public ManualTimeProvider Clock { get; } = new();
	public QueueingUiDispatcher Ui { get; } = new();
	public ClaudeModelService Models { get; }
	public FakeGptCatalog Gpt { get; }
	public SessionModelCatalog Catalog { get; }
	public ModelTierResolver Tiers { get; }
	public OrchestrationReachTable Reach { get; }
	internal JournalTurnModels Turns { get; }
	public OrchestrationPolicy Policy { get; }

	/// <summary>FR.33.21 fakes: Claude Code installed and the Normal state until a test changes them.</summary>
	public FakeClaudeCli Cli { get; } = new();
	public FakeFallbackPolicy Fallback { get; } = new();

	public SessionNodeModel Cl { get; }
	public SessionNodeModel ClS { get; }
	public SessionNodeModel Gp { get; }
	public SessionNodeModel Ap { get; }
	public SessionNodeModel Lo { get; }

	public static ClaudeModelInfo Local(string id, bool tools) => new(id, string.Empty, id, ModelProvider.Ollama, SupportsTools: tools);

	/// <summary>The startup discovery: Ollama is read once at the fake clock's current time.</summary>
	public Task StartAsync() => Models.EnsureModelsLoadedAsync();

	/// <summary>Writes a reach table (null = the defaults).</summary>
	public void SetReach(params OrchestrationReachRowModel[] rows) => Settings.Settings.OrchestrationReach = rows.Length == 0 ? null : [.. rows];

	public static OrchestrationReachRowModel Row(ModelDomainKind caller, params ReachTarget[] targets) => new() { Caller = caller, Targets = [.. targets] };

	public Task<ReachCheck> Worker(SessionNodeModel caller, string model) => Policy.CheckWorkerModelAsync(caller, model, CancellationToken.None);

	private static SessionNodeModel Caller(string nodeId, string model) => Node(nodeId, model);

	/// <summary>A session node with this id and stored model (null = none).</summary>
	public static SessionNodeModel Node(string nodeId, string? model) => new() { NodeId = nodeId, Name = nodeId, FileName = nodeId + ".txt", ModelId = model };

	private void Define(string name, string url, string key, int tier, int? context, bool vision, bool reasoning) =>
		Registry.Save(new ApiModelDefinition
		{
			DisplayName = name, EndpointUrl = url, ModelName = name, ApiKeyName = key, Type = ApiModelType.OpenAI, Tier = tier,
			ContextWindow = context, SupportsVision = vision, SupportsReasoning = reasoning,
		});

	public void Dispose()
	{
		try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
	}
}

/// <summary>A switchable <see cref="IClaudeCliAvailability"/> (installed by default).</summary>
/// <remarks>Created by Claude</remarks>
internal sealed class FakeClaudeCli : IClaudeCliAvailability
{
	public bool Available { get; set; } = true;

	public bool IsAvailable() => Available;
}

/// <summary>A settable <see cref="IEngineFallbackPolicy"/> (Normal by default).</summary>
/// <remarks>Created by Claude</remarks>
internal sealed class FakeFallbackPolicy : IEngineFallbackPolicy
{
	public EngineFallbackModel State { get; set; } = EngineFallbackModel.Normal;

	public EngineFallbackModel Get() => State;
}

/// <summary>A controllable Ollama discovery: the list, an answers / does-not-answer switch and a call counter (FR.16.12).</summary>
/// <remarks>Created by Claude</remarks>
internal sealed class FakeOllamaDiscovery : IOllamaModelService
{
	public bool Answers { get; set; } = true;
	public IReadOnlyList<ClaudeModelInfo> Models { get; set; } = [];
	public int Calls { get; private set; }

	public async Task<IReadOnlyList<ClaudeModelInfo>> GetModelsAsync(string baseUrl, CancellationToken cancellationToken = default) =>
		(await DiscoverAsync(baseUrl, cancellationToken)).Models;

	public Task<OllamaDiscoveryResult> DiscoverAsync(string baseUrl, CancellationToken cancellationToken = default)
	{
		Calls++;
		return Task.FromResult(Answers ? new OllamaDiscoveryResult(true, Models) : new OllamaDiscoveryResult(false, []));
	}
}

/// <summary>A GPT catalog with a fixed list; every model offers two efforts and image input.</summary>
/// <remarks>Created by Claude</remarks>
internal sealed class FakeGptCatalog : ICodexModelCatalog
{
	public FakeGptCatalog(IEnumerable<string> ids)
	{
		Models = [.. ids.Select(id => new CodexCatalogModel(id, id.ToUpperInvariant(), false,
			[new ModelEffortOptionModel("low", null), new ModelEffortOptionModel("high", null)], "low", ["text", "image"], null))];
		IsLoaded = Models.Count > 0;
	}

	public IReadOnlyList<CodexCatalogModel> Models { get; set; }
	public bool IsLoaded { get; set; }
	public DateTimeOffset? FetchedAtUtc => null;
	public string? SourceProfileId => null;

	public CodexCatalogModel? Find(string? modelId) => Models.FirstOrDefault(m => string.Equals(m.Id, modelId, StringComparison.OrdinalIgnoreCase));

	public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

	public Task<bool> RefreshAsync(CancellationToken cancellationToken = default) => Task.FromResult(false);

	public event EventHandler? Updated { add { } remove { } }
}
