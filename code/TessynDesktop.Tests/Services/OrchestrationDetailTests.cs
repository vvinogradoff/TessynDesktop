using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Services;
using Xunit;

namespace TessynDesktop.Tests.Services;

/// <summary>
/// FR.15.21 (the <c>detail</c> cap on orchestrated results) and FR.15.23 (the filed-results footer and the read_session description),
/// through <see cref="AgentMcpServer"/> over a real <see cref="SessionRegistry"/>.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class OrchestrationDetailTests : IDisposable
{
	private readonly string _tempDir;
	private readonly AppSettingsService _settings;
	private readonly FakeSessionFileService _fileService = new();
	private readonly SessionRegistry _registry;
	private readonly FakeTurnService _turns = new();
	private readonly RecordingScheduler _scheduler = new();
	private readonly AgentMcpServer _server;
	private readonly DirectoryNodeModel _dir;

	public OrchestrationDetailTests()
	{
		_tempDir = Path.Combine(Path.GetTempPath(), "cm_detail_" + Path.GetRandomFileName());
		Directory.CreateDirectory(_tempDir);
		_settings = new AppSettingsService(_tempDir);
		_registry = new SessionRegistry(_settings, _fileService, new FakeDirectoryLabelService(), new FakeClaudeSessionStatusService());
		_server = new AgentMcpServer(
			_settings,
			new Lazy<ISessionTurnService>(() => _turns),
			new Lazy<ISchedulerService>(() => _scheduler),
			_registry,
			_fileService,
			modelService: null!,
			tdcpServer: null!,
			configMerger: null!,
			new FakeTelegramBridge(),
			new FakeNotificationService(),
			new FakeDirectoryLabelService(),
			new AttentionService(new AttentionLedgerStore(Path.Combine(_tempDir, "attention")), _fileService),
			TagTestEnv.Unused());
		_dir = _registry.AddDirectory(Path.Combine(_tempDir, "dir"));
	}

	public void Dispose()
	{
		try { Directory.Delete(_tempDir, recursive: true); }
		catch (IOException) { }
	}

	// ── Helpers ───────────────────────────────────────────────────────────────

	private string ResultsFolder => Path.Combine(_dir.Path, Constants.Agent.ResultsFolderName);

	private SessionNodeModel AddSession(string name)
	{
		var session = _registry.AddSession(_dir, name);
		session.ModelId = "claude-haiku-4-5-20251001";
		return session;
	}

	private void WorkerReturns(string text) => _turns.Result = new TurnResultModel(AssistantText: text, SessionId: null);

	private Task<JsonNode> Call(string tool, JsonObject arguments, SessionNodeModel caller) =>
		_server.HandleToolCallAsync(new JsonObject { ["name"] = tool, ["arguments"] = arguments }, caller);

	private static string TextOf(JsonNode result) => result["content"]![0]!["text"]!.GetValue<string>();

	private static string LongText(int length) => string.Concat(Enumerable.Range(0, length).Select(i => (char)('a' + i % 26)));

	private static JsonNode ToolsList()
	{
		var method = typeof(AgentMcpServer).GetMethod("HandleToolsList", BindingFlags.NonPublic | BindingFlags.Static)!;
		return (JsonNode)method.Invoke(null, null)!;
	}

	private static JsonNode Tool(string name) =>
		ToolsList()["tools"]!.AsArray().Single(t => t!["name"]!.GetValue<string>() == name)!;

	private string SingleFiledFile() => Assert.Single(Directory.GetFiles(ResultsFolder));

	private static JsonArray Tasks(params string[] names) =>
		new(names.Select(n => (JsonNode)new JsonObject { ["name"] = n, ["prompt"] = "go" }).ToArray());

	// ── Schemas and descriptions ─────────────────────────────────────────────

	[Theory]
	[InlineData("spawn_session")]
	[InlineData("send_to_session")]
	[InlineData("orchestrate_parallel")]
	[InlineData("orchestrate_pipeline")]
	public void ToolsList_OrchestrationTools_DeclareOptionalDetail(string tool)
	{
		var schema = Tool(tool)["inputSchema"]!;
		var detail = schema["properties"]![Constants.Agent.DetailArgument]!;

		Assert.Equal("string", detail["type"]!.GetValue<string>());
		Assert.Equal(new[] { "full", "brief" }, detail["enum"]!.AsArray().Select(v => v!.GetValue<string>()));
		Assert.Equal(Constants.Agent.DetailSchemaDescription, detail["description"]!.GetValue<string>());
		var required = schema["required"]?.AsArray().Select(v => v!.GetValue<string>()) ?? [];
		Assert.DoesNotContain(Constants.Agent.DetailArgument, required);
	}

	[Fact]
	public void ToolsList_ReadSession_DescriptionAdvisesATailFirst()
	{
		var tool = Tool("read_session");
		Assert.Equal(Constants.Agent.ReadSessionDescription, tool["description"]!.GetValue<string>());
		Assert.Contains("lastN", tool["inputSchema"]!["properties"]!.AsObject().Select(p => p.Key));
	}

	// ── FR.15.21 ─────────────────────────────────────────────────────────────

	[Fact]
	public async Task SendToSession_Brief_LongResult_IsCappedAndFiledUnderTheCallersWorkingDirectory()
	{
		var caller = AddSession("Caller");
		var target = AddSession("Target Worker");
		var full = LongText(5_000);
		WorkerReturns(full);

		var text = TextOf(await Call("send_to_session",
			new JsonObject { ["nodeId"] = target.NodeId, ["prompt"] = "go", ["detail"] = "brief" }, caller));

		var file = SingleFiledFile();
		var fileName = Path.GetFileName(file);
		Assert.StartsWith("Target-Worker-", fileName);
		Assert.Equal(full, File.ReadAllText(file));
		Assert.Equal(full[..Constants.Agent.DetailCapChars] + "\n" + $"`… [full result: .tessyn-results/{fileName}]`", text);
	}

	[Fact]
	public async Task SendToSession_Brief_ShortResult_IsUnchangedAndNothingIsFiled()
	{
		var caller = AddSession("Caller");
		var target = AddSession("Target");
		var shortText = LongText(Constants.Agent.DetailCapChars);
		WorkerReturns(shortText);

		var text = TextOf(await Call("send_to_session",
			new JsonObject { ["nodeId"] = target.NodeId, ["prompt"] = "go", ["detail"] = "brief" }, caller));

		Assert.Equal(shortText, text);
		Assert.False(Directory.Exists(ResultsFolder));
	}

	[Theory]
	[InlineData("full")]
	[InlineData(null)]
	public async Task SendToSession_FullOrOmitted_LongResult_IsUntouched(string? detail)
	{
		var caller = AddSession("Caller");
		var target = AddSession("Target");
		var full = LongText(5_000);
		WorkerReturns(full);

		var args = new JsonObject { ["nodeId"] = target.NodeId, ["prompt"] = "go" };
		if (detail != null)
			args["detail"] = detail;

		Assert.Equal(full, TextOf(await Call("send_to_session", args, caller)));
		Assert.False(Directory.Exists(ResultsFolder));
	}

	[Theory]
	[InlineData("send_to_session")]
	[InlineData("spawn_session")]
	[InlineData("orchestrate_parallel")]
	[InlineData("orchestrate_pipeline")]
	public async Task InvalidDetail_IsAToolError(string tool)
	{
		var caller = AddSession("Caller");
		var target = AddSession("Target");
		var args = tool switch
		{
			"send_to_session"      => new JsonObject { ["nodeId"] = target.NodeId, ["prompt"] = "go" },
			"spawn_session"        => new JsonObject { ["name"] = "W", ["parentNodeId"] = caller.NodeId, ["prompt"] = "go" },
			"orchestrate_parallel" => new JsonObject { ["tasks"] = Tasks("A") },
			_                      => new JsonObject { ["items"] = new JsonArray("x"), ["stages"] = new JsonArray(new JsonObject { ["prompt"] = "{{item}}" }) },
		};
		args["detail"] = "verbose";

		var ex = await Assert.ThrowsAnyAsync<Exception>(() => Call(tool, args, caller));

		Assert.Equal("McpToolException", ex.GetType().Name);
		Assert.Equal(Constants.Agent.DetailInvalidText, ex.Message);
		Assert.Empty(_turns.Calls);
	}

	[Fact]
	public async Task SpawnSession_Brief_FirstTurnResultIsCapped()
	{
		var caller = AddSession("Caller");
		var full = LongText(3_000);
		WorkerReturns(full);

		var text = TextOf(await Call("spawn_session",
			new JsonObject { ["name"] = "Spawned", ["parentNodeId"] = caller.NodeId, ["prompt"] = "go", ["detail"] = "brief" }, caller));

		var fileName = Path.GetFileName(SingleFiledFile());
		Assert.StartsWith("Spawned-", fileName);
		Assert.EndsWith(full[..Constants.Agent.DetailCapChars] + "\n" + $"`… [full result: .tessyn-results/{fileName}]`", text);
	}

	[Fact]
	public async Task SendToSession_AsyncBrief_MailboxDeliveryCarriesTheCappedText()
	{
		var caller = AddSession("Caller");
		var target = AddSession("Target");
		var full = LongText(4_000);
		WorkerReturns(full);

		await Call("send_to_session",
			new JsonObject { ["nodeId"] = target.NodeId, ["prompt"] = "go", ["mode"] = "async", ["detail"] = "brief" }, caller);

		for (var i = 0; i < 100 && _scheduler.Deliveries.Count == 0; i++)
			await Task.Delay(50);

		var (supervisor, worker, delivered) = Assert.Single(_scheduler.Deliveries);
		Assert.Equal(caller.NodeId, supervisor);
		Assert.Equal("Target", worker);
		var fileName = Path.GetFileName(SingleFiledFile());
		Assert.Equal(full[..Constants.Agent.DetailCapChars] + "\n" + $"`… [full result: .tessyn-results/{fileName}]`", delivered);
	}

	// ── FR.15.23 footer ──────────────────────────────────────────────────────

	[Fact]
	public async Task OrchestrateParallel_Brief_LongResults_AreFiledAndTheDocumentEndsWithTheFooter()
	{
		var caller = AddSession("Caller");
		WorkerReturns(LongText(2_500));

		var text = TextOf(await Call("orchestrate_parallel",
			new JsonObject { ["tasks"] = Tasks("Alpha", "Beta"), ["detail"] = "brief" }, caller));

		Assert.Equal(2, Directory.GetFiles(ResultsFolder).Length);
		Assert.Equal(2, CountOccurrences(text, "`… [full result: .tessyn-results/"));
		Assert.EndsWith("\n\n" + Constants.Agent.ResultsFiledFooter, text);
	}

	[Fact]
	public async Task OrchestrateParallel_Brief_ShortResults_NoFooter()
	{
		var caller = AddSession("Caller");
		WorkerReturns("short");

		var text = TextOf(await Call("orchestrate_parallel",
			new JsonObject { ["tasks"] = Tasks("Alpha"), ["detail"] = "brief" }, caller));

		Assert.DoesNotContain(Constants.Agent.ResultsFiledFooter, text);
		Assert.False(Directory.Exists(ResultsFolder));
	}

	[Fact]
	public async Task OrchestrateParallel_Full_LongResults_InlineAndNoFooter()
	{
		var caller = AddSession("Caller");
		var full = LongText(2_500);
		WorkerReturns(full);

		var text = TextOf(await Call("orchestrate_parallel", new JsonObject { ["tasks"] = Tasks("Alpha") }, caller));

		Assert.Contains(full, text);
		Assert.DoesNotContain(Constants.Agent.ResultsFiledFooter, text);
		Assert.False(Directory.Exists(ResultsFolder));
	}

	[Fact]
	public async Task OrchestratePipeline_Brief_LongResult_IsFiledUnderTheItemNameWithTheFooter()
	{
		var caller = AddSession("Caller");
		WorkerReturns(LongText(2_500));

		var text = TextOf(await Call("orchestrate_pipeline", new JsonObject
		{
			["items"]  = new JsonArray("item one"),
			["stages"] = new JsonArray(new JsonObject { ["prompt"] = "{{item}}" }),
			["detail"] = "brief",
		}, caller));

		Assert.StartsWith("item-one-", Path.GetFileName(SingleFiledFile()));
		Assert.EndsWith("\n\n" + Constants.Agent.ResultsFiledFooter, text);
	}

	private static int CountOccurrences(string text, string value)
	{
		var count = 0;
		for (var i = text.IndexOf(value, StringComparison.Ordinal); i >= 0; i = text.IndexOf(value, i + value.Length, StringComparison.Ordinal))
			count++;
		return count;
	}
}
