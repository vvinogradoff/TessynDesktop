using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Services;

namespace TessynDesktop.Tests.Services.Orchestration;

/// <summary>
/// Fixture E of TC.DOM.01 behind a real <see cref="AgentMcpServer"/>: the <see cref="OrchestrationFixture"/> catalogs, API registry, fake Ollama
/// and policy, a real <see cref="SessionRegistry"/> with the project directory Alpha, and the callers Cl (Opus), ClS (Sonnet), Gp (gpt-x-astra),
/// Ap (api:kimi-k3) and Lo (qwen3-coder:30b) as real session nodes. A recording turn service runs worker turns instantly.
/// </summary>
/// <remarks>Created by Claude</remarks>
internal sealed class McpOrchestrationEnv : IDisposable
{
	private McpOrchestrationEnv()
	{
		F        = new OrchestrationFixture();
		Attention = new AttentionService(new AttentionLedgerStore(Path.Combine(Path.GetTempPath(), "orch-mcp-att-" + Guid.NewGuid().ToString("N"))), Files);
		Registry = new SessionRegistry(F.Settings, Files, new FakeDirectoryLabelService(), new FakeClaudeSessionStatusService());
		Server   = new AgentMcpServer(
			F.Settings,
			new Lazy<ISessionTurnService>(() => Turns),
			new Lazy<ISchedulerService>(() => Scheduler),
			Registry, Files,
			F.Models, tdcpServer: new TdcpServer(null!, null!, "tdcp-test-token"), configMerger: null!,
			new FakeTelegramBridge(), new FakeNotificationService(), new FakeDirectoryLabelService(),
			Attention,
			TagTestEnv.Unused(),
			clock: F.Clock,
			sessionModels: F.Catalog,
			tiers: F.Tiers,
			apiModels: F.Registry,
			orchestrationPolicy: McpPolicyHelper.Create(F.Settings, F.Models, F.Catalog, F.Tiers, F.Registry, F.Clock, F.Turns,
				new Serilog.LoggerConfiguration().MinimumLevel.Debug().WriteTo.Sink(Sink).CreateLogger()));
		Dir = Registry.AddDirectory(Path.Combine(Path.GetTempPath(), "alpha-" + Guid.NewGuid().ToString("N")));
		Cl  = Caller("Cl", OrchestrationFixture.Opus);
		ClS = Caller("ClS", OrchestrationFixture.Sonnet);
		Gp  = Caller("Gp", "gpt-x-astra");
		Ap  = Caller("Ap", "api:kimi-k3");
		Lo  = Caller("Lo", OrchestrationFixture.Qwen);
	}

	/// <summary>The lines the policy logged (TC.DOM.28).</summary>
	public TessynDesktop.Tests.Services.ElevatedRuns.CollectingSink Sink { get; } = new();

	public OrchestrationFixture F { get; }
	public FakeSessionFileService Files { get; } = new();
	public AttentionService Attention { get; }
	public SessionRegistry Registry { get; }
	public RecordingTurnService Turns { get; } = new();
	public RecordingScheduler Scheduler { get; } = new();
	public AgentMcpServer Server { get; }
	public DirectoryNodeModel Dir { get; }
	public SessionNodeModel Cl { get; }
	public SessionNodeModel ClS { get; }
	public SessionNodeModel Gp { get; }
	public SessionNodeModel Ap { get; }
	public SessionNodeModel Lo { get; }

	/// <summary>The environment with Ollama read once at the fake clock's start (the fixture's startup discovery).</summary>
	public static async Task<McpOrchestrationEnv> CreateAsync()
	{
		var env = new McpOrchestrationEnv();
		await env.F.StartAsync();
		return env;
	}

	private readonly System.Net.Http.HttpClient _http = new(new System.Net.Http.SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(30) };

	/// <summary>Starts the real loopback MCP listener on a free port (TC.DOM.41); the callers' agent tokens are the ones the registry minted.</summary>
	public void Listen()
	{
		F.Settings.Settings.AgentToolsEnabled = true;
		F.Settings.Settings.AgentMcpPort      = TessynDesktop.Tests.ApiModels.Gateway.GatewayTestEnv.ClaimPort();
		Server.Start();
		if (Server.Port == 0)
			throw new InvalidOperationException("The listener did not start.");
	}

	/// <summary>A <c>tools/call</c> over HTTP with the caller's agent token; the text of the tool's answer (a refusal reads <c>Error: ...</c>).</summary>
	public async Task<string> HttpCallAsync(SessionNodeModel caller, string tool, JsonObject arguments)
	{
		var body = new JsonObject
		{
			["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call",
			["params"]  = new JsonObject { ["name"] = tool, ["arguments"] = arguments },
		};
		using var request = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Post, $"http://127.0.0.1:{Server.Port}{Constants.Agent.McpEndpointPath}")
		{
			Content = new System.Net.Http.StringContent(body.ToJsonString(), System.Text.Encoding.UTF8, "application/json"),
		};
		request.Headers.Add(Constants.Agent.TokenHeader, caller.AgentToken);
		using var response = await _http.SendAsync(request);
		var json = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
		return json["result"]!["content"]![0]!["text"]!.GetValue<string>();
	}

	public SessionNodeModel Caller(string name, string model)
	{
		var node = Registry.AddSession(Dir, name);
		node.ModelId = model;
		return node;
	}

	/// <summary>A worker of <paramref name="supervisor"/>: its <c>SupervisorNodeId</c> chain makes it a descendant.</summary>
	public SessionNodeModel AddWorker(SessionNodeModel supervisor, string name, string model)
	{
		var node = Caller(name, model);
		node.SupervisorNodeId   = supervisor.NodeId;
		node.OrchestrationDepth = supervisor.OrchestrationDepth + 1;
		return node;
	}

	public Task<JsonNode> Call(string tool, JsonObject arguments, SessionNodeModel caller) =>
		Server.HandleToolCallAsync(new JsonObject { ["name"] = tool, ["arguments"] = arguments }, caller);

	public Task<JsonNode> Spawn(SessionNodeModel caller, string name, string? model, params (string Key, JsonNode? Value)[] more)
	{
		var args = Args(("name", name), ("model", model));
		foreach (var (key, value) in more)
			args[key] = value;
		return Call("spawn_session", args, caller);
	}

	public static JsonObject Args(params (string Key, JsonNode? Value)[] pairs)
	{
		var args = new JsonObject();
		foreach (var (key, value) in pairs)
			args[key] = value;
		return args;
	}

	public static JsonArray Tasks(params string[] names) => new([.. names.Select(n => (JsonNode)new JsonObject { ["name"] = n, ["prompt"] = "go" })]);

	public static JsonObject OneStage() => new() { ["prompt"] = "do {{item}}" };

	public static string TextOf(JsonNode result) => result["content"]![0]!["text"]!.GetValue<string>();

	public static async Task<string> ErrorOf(Func<Task<JsonNode>> action)
	{
		try
		{
			await action();
		}
		catch (Exception ex)
		{
			return ex.Message;
		}

		throw new InvalidOperationException("The call did not fail.");
	}

	/// <summary>Every session in the tree, workers included.</summary>
	public IReadOnlyList<SessionNodeModel> AllSessions()
	{
		var all = new List<SessionNodeModel>();
		void Walk(List<SessionNodeModel> sessions, List<GroupNodeModel> groups)
		{
			all.AddRange(sessions);
			foreach (var group in groups)
				Walk(group.Sessions, group.Groups);
		}

		foreach (var dir in F.Settings.Settings.Tree)
			Walk(dir.Sessions, dir.Groups);
		return all;
	}

	public int Count => AllSessions().Count;

	public SessionNodeModel? Find(string name) => AllSessions().SingleOrDefault(s => s.Name == name);

	public static JsonNode ToolsList() =>
		(JsonNode)typeof(AgentMcpServer).GetMethod("HandleToolsList", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, null)!;

	public void Dispose()
	{
		try { Server.Stop(); } catch { /* best effort */ }
		_http.Dispose();
		F.Dispose();
	}
}
