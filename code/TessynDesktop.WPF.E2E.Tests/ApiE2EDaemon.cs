using TessynDesktop.Models;
using TessynDesktop.Models.Remote;
using TessynDesktop.Services;
using TessynDesktop.Services.ApiModels;
using TessynDesktop.Tests.ApiModels.Gateway;
using TessynDesktop.Tests.ApiModels.Routing;
using TessynDesktop.Tests.Client;
using TessynDesktop.Tests.Contract;
using TessynDesktop.Tests.Services;
using TessynDesktop.Tests.Services.Turns;

namespace TessynDesktop.WPF.E2E.Tests;

/// <summary>
/// The test daemon of the API model WPF E2E tests (FR.34.27, TC.AM.80, TC.AM.81, TC.AM.82): a real loopback <see cref="TdcpServer"/> whose turns run the real Claude engine,
/// the real route resolver, process manager and launcher over the <b>fake <c>claude</c></b> (<see cref="FakeClaudeCli"/> in gateway mode), which calls the real gateway on a real
/// listener with its own gateway token; the gateway calls the fake upstreams A (Anthropic type) and B (OpenAI type) with the provider key. Real modules: the session, attention
/// and file modules of <see cref="FocusRefsEnv"/>, the tree, <c>catalog.get</c> (the API models of the real registry), the draft, tree-mutation, session-options and
/// local-tool modules, and <c>turn.*</c> through a real <see cref="TurnEngine"/>. The models are fixture D of the daemon tests (<see cref="GatewayTestEnv"/>): "DeepSeek V4 Flash"
/// (Type Anthropic, upstream A) and "GLM OA" (Type OpenAI, upstream B), both on the key <c>or-test</c> (a fake key).
/// </summary>
/// <remarks>Created by Claude</remarks>
internal sealed class ApiE2EDaemon : IDisposable
{
	public const string KeyName = "or-test";
	public const string KeyValue = "sk-test-0123456789";
	public const string ModelAName = "DeepSeek V4 Flash";
	public const string ModelBName = "GLM OA";

	private readonly ClientTestHost _host;
	private readonly TurnEventPublisher _publisher;
	private readonly string _root = Path.Combine(Path.GetTempPath(), "tessyn-api-e2e-" + Guid.NewGuid().ToString("N"));
	private readonly MintLog _mintLog;

	public ApiE2EDaemon()
	{
		Directory.CreateDirectory(_root);
		Env.WriteBodies("question 0", "answer 1");
		Settings.Settings.AgentToolsEnabled = true;
		Settings.Settings.AgentMcpPort = GatewayTestEnv.ClaimPort();
		Settings.Settings.ClaudePath = Cli.ClaudePath;

		Keys = new ApiKeyStore(Path.Combine(_root, Constants.ApiModels.KeyFileName));
		Registry = new ApiModelRegistry(Settings, Keys);
		Keys.Save(KeyName, KeyValue);
		ModelAId = Registry.Save(new ApiModelDefinition
		{
			DisplayName = ModelAName, EndpointUrl = "https://upstream-a.test/anthropic", ModelName = "deepseek/deepseek-v4.1-flash-1017",
			ApiKeyName = KeyName, Type = ApiModelType.Anthropic, Tier = 2, ContextWindow = 1_000_000, MaxOutputTokens = 32_000,
		}).Id;
		ModelBId = Registry.Save(new ApiModelDefinition
		{
			DisplayName = ModelBName, EndpointUrl = "https://upstream-b.test/v1/chat/completions", ModelName = "z-ai/glm-test",
			ApiKeyName = KeyName, Type = ApiModelType.OpenAI, Tier = 1,
		}).Id;

		UpstreamA = new FakeUpstream();
		UpstreamB = new FakeUpstream();
		var factory = new FakeUpstreamClientFactory();
		factory.Route(FakeUpstreamClientFactory.HostA, UpstreamA);
		factory.Route(FakeUpstreamClientFactory.HostB, UpstreamB);
		var tokens = new ApiGatewayTokenRegistry();
		_mintLog = new MintLog(tokens);
		Gateway = new ApiModelGateway(Registry, Keys, tokens, factory, Settings);

		var models = new ClaudeModelService(new NoOllama(), Settings, new QueueingUiDispatcher(), Registry);
		var catalog = new SessionModelCatalog(models);
		ClaudeProfiles = new ScriptedProfileService(Path.Combine(_root, "profiles"));
		ClaudeProfiles.SetEmail(null, "system.account@example.com");
		var labels = new ProfileLabelService(ClaudeProfiles, Settings);
		var listener = new Lazy<IAgentMcpServer>(() => Server);
		var routes = new ModelRouteResolver(Settings, models, Registry, listener);

		// The gateway listener: the real AgentMcpServer with the gateway on it (its turn service is never used by these tests).
		Server = new AgentMcpServer(
			Settings, new Lazy<ISessionTurnService>(() => new SharedLockTurnService()), new Lazy<ISchedulerService>(() => new RecordingScheduler()),
			Env.Base.Registry, Env.Base.Files, models, new TdcpServer(null!, null!, "tdcp-test-token"), new NoRegistryServers(),
			new FakeTelegramBridge(), new FakeNotificationService(), new FakeDirectoryLabelService(), Env.Attention, Env.Base.TagService,
			sessionModels: catalog, apiModels: Registry, apiGateway: Gateway);
		Server.Start();

		// The turn pipeline: the Claude engine over the real process manager (the fake claude), headless and streaming-less.
		var process = new ClaudeProcessManager(Settings, new ClaudeProcessLauncher(Settings, _mintLog, listener));
		var claudeEngine = new ClaudeSessionEngine(process, new StubStreamingManager(), Env.Base.Files, Settings, new FakeClaudeSessionStatusService(), listener);
		Router = new SessionEngineRegistry([claudeEngine]);
		_publisher = new TurnEventPublisher(Bus, TimeSpan.FromMilliseconds(20));
		var turns = new SharedLockTurnService();
		Engine = new TurnEngine(Env.Base.Files, Env.Base.Registry, turns, Router, Settings, new Lazy<ITelegramBridgeService>(() => new RecordingTelegramBridge()),
			Env.Attention, Env.Base.TagService, [_publisher]);
		var modelSettings = new SessionModelSettings(Settings, models);
		var options = new TurnOptionsResolver(models, Settings, labels, catalog, apiModels: Registry);
		var resolver = new TurnSettingsResolver(Settings, turns, ClaudeProfiles, models, labels, new ProfileResolver(Settings, ClaudeProfiles), modelSettings, Router, routes: routes);
		var turnModule = new TurnRpcModule(Env.Base.Registry, options, resolver, new TurnSendService(Engine, Env.Base.Registry), Engine, turns, Router, modelSettings);
		Env.Base.Files.TurnCompleted += (_, e) =>
		{
			var node = Env.Base.Registry.FindModelByFileName(e.FileName);
			if (node != null)
				Bus.Publish(RemoteProtocol.Events.TurnCompleted, new TurnCompletedPayload(node.NodeId, e.Cancelled, e.ErrorText, e.TurnId));
		};

		var activity = new ActivityByNodeService();
		var states = new SessionStateBuilder(Env.Base.Registry, Router, Env.Attention, activity);
		var reader = new RemoteTreeReader(Settings);
		var dirLabels = new FakeDirectoryLabelService();
		var tree = new TreeRemoteRpcModule(reader, Env.Base.Registry, states, activity, new TreeVersionTracker(),
			dirLabels, new InProcFakeIndexService(), new FakeSessionSearchService());
		var drafts = new DraftService(Path.Combine(_root, "drafts"));
		var mutation = new TreeMutationService(Env.Base.Registry, Settings, dirLabels, new FakeDirectoryGitOrigins());
		var sessionOpts = new SessionOptionsService(Env.Base.Registry, Settings, Engine, resolver, Router, turns);
		var localTools = new LocalToolsService(Env.Base.Registry, Settings);

		ClientTestHost? host = null;
		Bus.Published += n => host?.Bus.Publish(n.Method, n.Params);   // the services publish on this bus; the stream reads the host's
		_host = host = new ClientTestHost((run, log) => new TdcpDispatcher(
		[
			new ClientRpcModule(runInfo: run, eventLog: log, turnEngine: Engine, drafts: drafts, treeMutation: mutation, sessionOptions: sessionOpts,
				localTools: localTools, engines: Engines, apiModels: Registry),
			.. Env.Modules,
			tree,
			new DraftRpcModule(Env.Base.Registry, drafts, Env.Attention),
			new TreeMutationRpcModule(mutation),
			new SessionOptionsRpcModule(sessionOpts),
			new LocalToolsRpcModule(localTools),
			new RecentRemoteRpcModule(reader, states, activity, Env.Attention, new InProcFakeScheduler(), dirLabels, Env.Base.Registry, Settings),
			new TagsRemoteRpcModule(reader, Env.Base.TagService, activity, states, dirLabels),
			new CatalogRpcModule(models, Settings, labels, catalog, engines: Engines),
			turnModule,
		]));
	}

	public FocusRefsEnv Env { get; } = new();
	public AppSettingsService Settings => Env.Base.Settings;
	public FakeClaudeCli Cli { get; } = new();
	public FakeUpstream UpstreamA { get; }
	public FakeUpstream UpstreamB { get; }
	public ApiKeyStore Keys { get; }
	public ApiModelRegistry Registry { get; }
	public ApiModelGateway Gateway { get; }
	public AgentMcpServer Server { get; } = null!;
	public ScriptedProfileService ClaudeProfiles { get; }
	public RemoteEventBus Bus { get; } = new();
	public SessionEngineRegistry Router { get; }
	public TurnEngine Engine { get; }
	public FixedEngineAvailability Engines { get; } = new() { Available = [Constants.SessionEngines.Claude] };
	public ClientTestHost Host => _host;
	public SessionNodeModel Session => Env.Session;
	public string ModelAId { get; }
	public string ModelBId { get; }

	/// <summary>The gateway tokens minted for the CLI processes, in order.</summary>
	public IReadOnlyList<(string NodeId, string ModelId, string Token)> Minted => _mintLog.Snapshot();

	/// <summary>Writes the token and the discovery file the app finds the daemon by, and the client state that opens <see cref="Session"/>.</summary>
	public string WriteDiscovery(string root)
	{
		var tokenStore = new TdcpTokenStore(Path.Combine(root, "tdcp-token.dat"));
		tokenStore.Save(ClientTestHost.Token);
		var daemonFile = Path.Combine(root, "daemon.json");
		new DaemonDiscoveryFile(_host.RunInfo, tokenStore, daemonFile).Write(_host.Port);

		var clients = Directory.CreateDirectory(Path.Combine(root, "clients"));
		File.WriteAllText(Path.Combine(clients.FullName, "wpf.json"),
			$"{{\"lastSelectedNodeId\":\"{Session.NodeId}\",\"expandedNodeIds\":[\"{Env.Base.Directory.NodeId}\"]}}");
		return daemonFile;
	}

	public void Dispose()
	{
		_host.Dispose();
		_publisher.Dispose();
		try { Server.Stop(); } catch { /* best effort */ }
		UpstreamA.Dispose();
		UpstreamB.Dispose();
		Bus.Dispose();
		Env.Dispose();
		Cli.Dispose();
		try { Directory.Delete(_root, recursive: true); }
		catch (IOException) { }
		catch (UnauthorizedAccessException) { }
	}

	private sealed class NoOllama : IOllamaModelService
	{
		public Task<IReadOnlyList<ClaudeModelInfo>> GetModelsAsync(string baseUrl, CancellationToken cancellationToken = default) =>
			Task.FromResult<IReadOnlyList<ClaudeModelInfo>>([]);
	}

	/// <summary>No external MCP servers: the agent config holds the cmx server only.</summary>
	private sealed class NoRegistryServers : IMcpConfigMerger
	{
		public Task<Dictionary<string, object>> BuildRegistryServersAsync(IReadOnlyList<ExternalMcpServerModel> entries, CancellationToken cancellationToken = default) =>
			Task.FromResult(new Dictionary<string, object>());
	}

	/// <summary>Remembers every mint and passes it on to the registry the gateway validates with.</summary>
	private sealed class MintLog(IApiGatewayTokenRegistry inner) : IApiGatewayTokenRegistry
	{
		private readonly List<(string NodeId, string ModelId, string Token)> _minted = [];

		public IReadOnlyList<(string NodeId, string ModelId, string Token)> Snapshot()
		{
			lock (_minted)
				return [.. _minted];
		}

		public string Mint(string nodeId, string modelId)
		{
			var token = inner.Mint(nodeId, modelId);
			lock (_minted)
				_minted.Add((nodeId, modelId, token));
			return token;
		}

		public void Revoke(string token) => inner.Revoke(token);

		public ApiGatewayGrant? Validate(string? token) => inner.Validate(token);
	}
}
