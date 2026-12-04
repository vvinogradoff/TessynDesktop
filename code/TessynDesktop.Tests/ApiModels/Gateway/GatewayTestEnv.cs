using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using TessynDesktop.Models;
using TessynDesktop.Services;
using TessynDesktop.Services.ApiModels;
using TessynDesktop.Tests.Services;

namespace TessynDesktop.Tests.ApiModels.Gateway;

/// <summary>
/// The harness of FR.34.27 / TC.AM.80: fixture D (the API models, the key <c>or-test</c>), the fake upstreams A (Anthropic type) and B (OpenAI type),
/// a real <see cref="AgentMcpServer"/> listener with the gateway on it, and an HTTP client that plays the CLI.
/// </summary>
internal sealed class GatewayTestEnv : IDisposable
{
	public const string TestKey = "sk-test-0123456789";
	public const string KeyName = "or-test";
	public const string NodeId = "node-s";
	public const string ModelA = "api:deepseek-v4-flash";
	public const string ModelB = "api:glm-oa";
	public const string ModelNoKey = "api:no-key";

	private readonly string _dir = Path.Combine(Path.GetTempPath(), "apigw-" + Guid.NewGuid().ToString("N"));
	private readonly HttpClient _client = new(new SocketsHttpHandler { UseProxy = false, MaxResponseDrainSize = 0 }) { Timeout = TimeSpan.FromSeconds(30) };

	public GatewayTestEnv(TimeSpan? idleTimeout = null, IApiModelSessionNotices? notices = null)
	{
		Directory.CreateDirectory(_dir);
		Settings = new AppSettingsService(_dir);
		Settings.Settings.AgentToolsEnabled = true;
		Settings.Settings.AgentMcpPort = ClaimPort();
		Keys = new ApiKeyStore(Path.Combine(_dir, "api-keys.dat"));
		Registry = new ApiModelRegistry(Settings, Keys);
		Tokens = new CountingTokenRegistry(new ApiGatewayTokenRegistry());
		UpstreamA = new FakeUpstream();
		UpstreamB = new FakeUpstream();
		Factory = new FakeUpstreamClientFactory();
		Factory.Route(FakeUpstreamClientFactory.HostA, UpstreamA);
		Factory.Route(FakeUpstreamClientFactory.HostB, UpstreamB);

		Keys.Save(KeyName, TestKey);
		ModelAId = Registry.Save(new ApiModelDefinition
		{
			DisplayName = "DeepSeek V4 Flash",
			EndpointUrl = "https://upstream-a.test/anthropic",
			ModelName = "deepseek/deepseek-v4.1-flash-1017",
			ApiKeyName = KeyName,
			Type = ApiModelType.Anthropic,
			Tier = 2,
			ContextWindow = 1_000_000,
			MaxOutputTokens = 32_000,
		}).Id;
		ModelBId = Registry.Save(new ApiModelDefinition
		{
			DisplayName = "GLM OA",
			EndpointUrl = "https://upstream-b.test/v1/chat/completions",
			ModelName = "z-ai/glm-test",
			ApiKeyName = KeyName,
			Type = ApiModelType.OpenAI,
			Tier = 1,
			SupportsVision = true,
		}).Id;
		ModelNoKeyId = Registry.Save(new ApiModelDefinition
		{
			DisplayName = "No Key",
			EndpointUrl = "https://upstream-a.test/anthropic",
			ModelName = "x/no-key",
			ApiKeyName = "gone",
			Type = ApiModelType.Anthropic,
			Tier = 0,
		}).Id;

		Gateway = new ApiModelGateway(Registry, Keys, Tokens, Factory, Settings, idleTimeout, notices);
		Server = new AgentMcpServer(
			Settings,
			new Lazy<ISessionTurnService>(() => new FakeTurnService()),
			new Lazy<ISchedulerService>(() => new RecordingScheduler()),
			new FakeSessionRegistry(),
			fileService: null!,
			modelService: null!,
			tdcpServer: new TdcpServer(null!, null!, "tdcp-test-token"),
			configMerger: null!,
			new FakeTelegramBridge(),
			new FakeNotificationService(),
			new FakeDirectoryLabelService(),
			new AttentionTestEnv().Service,
			TagTestEnv.Unused(),
			apiGateway: Gateway);
		// ISSUE.017: ClaimPort releases its probe before the listener binds, so under load another process (or an outgoing connection's
		// ephemeral port) can take the port in between; bind again on a fresh port instead of failing the test in its constructor.
		// (AgentMcpServer keeps Port set after a failed bind, so its listener is checked instead.)
		for (var attempt = 0; attempt < 10; attempt++)
		{
			if (attempt > 0)
				Settings.Settings.AgentMcpPort = ClaimPort();
			Server.Start();
			if (IsListening(Server))
				break;
		}

		if (!IsListening(Server))
			throw new InvalidOperationException("The listener did not start.");
		GatewayToken = Tokens.Mint(NodeId, ModelAId);
		GatewayTokenB = Tokens.Mint(NodeId, ModelBId);
	}

	/// <summary>True when the server's own listener is up. A connect probe would also succeed against another process that took the port.</summary>
	private static bool IsListening(AgentMcpServer server) =>
		typeof(AgentMcpServer).GetField("_listener", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
			.GetValue(server) is HttpListener { IsListening: true };

	private static readonly object _portLock = new();
	private static readonly HashSet<int> _claimedPorts = [];

	/// <summary>A free loopback port no other test environment of this process has claimed (parallel test classes must not race for one port).</summary>
	internal static int ClaimPort()
	{
		lock (_portLock)
		{
			while (true)
			{
				var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
				probe.Start();
				var port = ((IPEndPoint)probe.LocalEndpoint).Port;
				probe.Stop();
				if (_claimedPorts.Add(port))
					return port;
			}
		}
	}

	/// <summary>The temp data root (settings, key file, session files, MCP configs).</summary>
	public string Root => _dir;

	public AppSettingsService Settings { get; }

	public ApiKeyStore Keys { get; }

	public ApiModelRegistry Registry { get; }

	public CountingTokenRegistry Tokens { get; }

	public FakeUpstream UpstreamA { get; }

	public FakeUpstream UpstreamB { get; }

	public FakeUpstreamClientFactory Factory { get; }

	public ApiModelGateway Gateway { get; }

	public AgentMcpServer Server { get; }

	public string ModelAId { get; }

	public string ModelBId { get; }

	public string ModelNoKeyId { get; }

	/// <summary>The token of the CLI process of S on model A.</summary>
	public string GatewayToken { get; }

	public string GatewayTokenB { get; }

	public string BaseUrl(string modelId) => $"http://127.0.0.1:{Server.Port}{Constants.ApiModels.GatewayPathPrefix}{modelId}";

	/// <summary>Plays the CLI: a POST to <c>/api-models/{id}/v1/messages</c> with the token as a Bearer header unless overridden.</summary>
	public Task<HttpResponseMessage> PostAsync(string modelPathSegment, string body, string subPath = "/v1/messages?beta=true", string? bearer = null,
		Action<HttpRequestMessage>? configure = null, HttpCompletionOption completion = HttpCompletionOption.ResponseContentRead, CancellationToken ct = default)
	{
		var request = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{Server.Port}{Constants.ApiModels.GatewayPathPrefix}{modelPathSegment}{subPath}")
		{
			Content = new StringContent(body, new UTF8Encoding(false), "application/json"),
		};
		request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer ?? GatewayToken);
		configure?.Invoke(request);
		return _client.SendAsync(request, completion, ct);
	}

	public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, HttpCompletionOption completion = HttpCompletionOption.ResponseContentRead) =>
		_client.SendAsync(request, completion);

	/// <summary>A small request body the way the CLI sends it.</summary>
	public static string CliBody(string model = "api:deepseek-v4-flash", bool stream = false, string? extra = null) =>
		$$"""
		{"model":"{{model}}","max_tokens":64,"stream":{{(stream ? "true" : "false")}},"messages":[{"role":"user","content":"hi"}]{{extra}}}
		""";

	public static JsonNode Json(string text) => JsonNode.Parse(text)!;

	public void Dispose()
	{
		try { Server.Stop(); } catch { /* best effort */ }
		_client.Dispose();
		UpstreamA.Dispose();
		UpstreamB.Dispose();
		try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
		catch (UnauthorizedAccessException) { }
	}
}

/// <summary>A token registry double that counts lookups: the gateway validates a token with one in-memory lookup (TC.AM.41).</summary>
internal sealed class CountingTokenRegistry : IApiGatewayTokenRegistry
{
	private readonly IApiGatewayTokenRegistry _inner;
	private int _validations;

	public CountingTokenRegistry(IApiGatewayTokenRegistry inner)
	{
		_inner = inner;
	}

	public int Validations => Volatile.Read(ref _validations);

	public string Mint(string nodeId, string modelId) => _inner.Mint(nodeId, modelId);

	public void Revoke(string token) => _inner.Revoke(token);

	public ApiGatewayGrant? Validate(string? token)
	{
		Interlocked.Increment(ref _validations);
		return _inner.Validate(token);
	}
}
