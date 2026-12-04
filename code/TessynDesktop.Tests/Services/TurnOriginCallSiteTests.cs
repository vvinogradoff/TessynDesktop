using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Services;
using Xunit;

namespace TessynDesktop.Tests.Services;

/// <summary>
/// TC.RCV.11, origin side: every call site that starts a turn for someone else hands the turn service the right <see cref="TurnOriginModel"/>
/// (FR.36.2), asserted through a fake <see cref="ISessionTurnService"/>.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class TurnOriginCallSiteTests : IDisposable
{
	private readonly string _tempDir;
	private readonly RecordingScheduler _recordingScheduler = new();
	private readonly FakeSessionRegistry _registry = new();
	private readonly FakeTurnService _turns = new();
	private readonly AttentionTestEnv _attention = new();
	private readonly AppSettingsService _appSettings;
	private readonly AgentMcpServer _server;
	private int _spawned;

	public TurnOriginCallSiteTests()
	{
		_tempDir = Path.Combine(Path.GetTempPath(), $"cmx-origin-tests-{Guid.NewGuid():N}");
		Directory.CreateDirectory(_tempDir);
		_appSettings = new AppSettingsService(_tempDir);
		_registry.AgentSessionFactory = (dir, name, depth, supervisor) => new SessionNodeModel
		{
			NodeId             = $"w{++_spawned}",
			Name               = name,
			FileName           = $"w{_spawned}.txt",
			WorkingDirectory   = dir,
			OrchestrationDepth = depth,
			SupervisorNodeId   = supervisor ?? string.Empty,
		};
		_server = new AgentMcpServer(
			_appSettings,
			new Lazy<ISessionTurnService>(() => _turns),
			new Lazy<ISchedulerService>(() => _recordingScheduler),
			_registry,
			fileService: null!,
			modelService: null!,
			tdcpServer: null!,
			configMerger: null!,
			new FakeTelegramBridge(),
			new FakeNotificationService(),
			new FakeDirectoryLabelService(),
			_attention.Service,
			TagTestEnv.Unused());
	}

	public void Dispose()
	{
		_attention.Dispose();
		if (Directory.Exists(_tempDir))
			Directory.Delete(_tempDir, recursive: true);
	}

	private static SessionNodeModel Node(string id, int depth = 0) => new()
	{
		NodeId             = id,
		Name               = $"Session-{id}",
		FileName           = $"{id}.txt",
		WorkingDirectory   = @"C:\Proj\" + id,
		OrchestrationDepth = depth,
	};

	private Task<JsonNode> Call(string tool, JsonObject arguments, SessionNodeModel caller) =>
		_server.HandleToolCallAsync(new JsonObject { ["name"] = tool, ["arguments"] = arguments }, caller);

	private TurnOriginModel SingleOrigin()
	{
		lock (_turns.Calls)
			return Assert.IsType<TurnOriginModel>(Assert.Single(_turns.OriginsSeen));
	}

	[Fact]
	public async Task SpawnSession_FirstTurn_IsWorkerSpawnWithTheCallerAndTheName()
	{
		var supervisor = Node("sup");

		await Call("spawn_session", new JsonObject { ["name"] = "builder", ["prompt"] = "go", ["detail"] = "brief" }, supervisor);

		var origin = SingleOrigin();
		Assert.Equal(TurnJournalKind.WorkerSpawn, origin.Kind);
		Assert.Equal("sup", origin.SupervisorNodeId);
		Assert.Equal("builder", origin.WorkerName);
		Assert.Equal(Constants.Agent.DetailBrief, origin.Detail);
		Assert.Equal(TurnSource.Orchestrated, _turns.SourcesSeen.Single());
	}

	[Fact]
	public async Task SendToSession_Wait_IsWorkerSendWaitAndDetailDefaultsToFull()
	{
		var supervisor = Node("sup");
		var worker = Node("wrk", depth: 1);
		_registry.AddNode(worker);

		await Call("send_to_session", new JsonObject { ["nodeId"] = "wrk", ["prompt"] = "do it" }, supervisor);

		var origin = SingleOrigin();
		Assert.Equal(TurnJournalKind.WorkerSendWait, origin.Kind);
		Assert.Equal("sup", origin.SupervisorNodeId);
		Assert.Equal(worker.Name, origin.WorkerName);
		Assert.Equal(Constants.Agent.DetailFull, origin.Detail);
	}

	[Fact]
	public async Task SendToSession_Async_IsWorkerSendAsync()
	{
		var supervisor = Node("sup");
		var worker = Node("wrk", depth: 1);
		_registry.AddNode(worker);

		await Call("send_to_session", new JsonObject { ["nodeId"] = "wrk", ["prompt"] = "do it", ["mode"] = "async", ["detail"] = "brief" }, supervisor);
		await WaitForAsync(() => _recordingScheduler.Deliveries.Count == 1);

		var origin = SingleOrigin();
		Assert.Equal(TurnJournalKind.WorkerSendAsync, origin.Kind);
		Assert.Equal("sup", origin.SupervisorNodeId);
		Assert.Equal(worker.Name, origin.WorkerName);
		Assert.Equal(Constants.Agent.DetailBrief, origin.Detail);
	}

	[Fact]
	public async Task OrchestrateParallel_EveryTask_IsWorkerParallelUnderItsOwnName()
	{
		var supervisor = Node("sup");
		var tasks = new JsonArray(
			new JsonObject { ["name"] = "alpha", ["prompt"] = "a" },
			new JsonObject { ["name"] = "beta", ["prompt"] = "b" });

		await Call("orchestrate_parallel", new JsonObject { ["tasks"] = tasks }, supervisor);

		List<TurnOriginModel?> origins;
		lock (_turns.Calls) origins = [.. _turns.OriginsSeen];
		Assert.Equal(2, origins.Count);
		Assert.All(origins, o =>
		{
			Assert.Equal(TurnJournalKind.WorkerParallel, o!.Kind);
			Assert.Equal("sup", o.SupervisorNodeId);
			Assert.Equal(Constants.Agent.DetailFull, o.Detail);
		});
		Assert.Equal(["alpha", "beta"], origins.Select(o => o!.WorkerName).Order().ToArray());
	}

	[Fact]
	public async Task OrchestratePipeline_EveryStageTurn_CarriesTheStagesAfterItAndTheLastOutputFormat()
	{
		var supervisor = Node("sup");
		var stages = new JsonArray(
			new JsonObject { ["prompt"] = "read {{item}}" },
			new JsonObject { ["prompt"] = "review {{item}}" },
			new JsonObject { ["prompt"] = "summarize {{item}}" });

		await Call("orchestrate_pipeline", new JsonObject
		{
			["items"]        = new JsonArray("a.cs"),
			["stages"]       = stages,
			["outputFormat"] = "bullets",
			["detail"]       = "brief",
		}, supervisor);

		List<TurnOriginModel?> origins;
		lock (_turns.Calls) origins = [.. _turns.OriginsSeen];
		Assert.Equal(3, origins.Count);
		Assert.All(origins, o =>
		{
			Assert.Equal(TurnJournalKind.WorkerPipeline, o!.Kind);
			Assert.Equal("sup", o.SupervisorNodeId);
			Assert.Equal("a.cs", o.WorkerName);
			Assert.Equal(Constants.Agent.DetailBrief, o.Detail);
			Assert.Equal("bullets", o.PipelineOutputFormat);
		});
		Assert.Equal(["review a.cs", "summarize a.cs"], origins[0]!.PipelineRemainingStages);
		Assert.Equal(["summarize a.cs"], origins[1]!.PipelineRemainingStages);
		Assert.Empty(origins[2]!.PipelineRemainingStages!);
	}

	[Fact]
	public async Task OrchestratePipeline_ASecondItem_GetsItsOwnItemFilledIntoTheRemainingStages()
	{
		var supervisor = Node("sup");

		await Call("orchestrate_pipeline", new JsonObject
		{
			["items"]  = new JsonArray("x", "y"),
			["stages"] = new JsonArray(new JsonObject { ["prompt"] = "one {{item}}" }, new JsonObject { ["prompt"] = "two {{item}}" }),
		}, supervisor);

		List<TurnOriginModel?> origins;
		lock (_turns.Calls) origins = [.. _turns.OriginsSeen];
		var firstStages = origins.Where(o => o!.PipelineRemainingStages!.Count == 1).Select(o => o!.PipelineRemainingStages![0]).Order().ToArray();
		Assert.Equal(["two x", "two y"], firstStages);
	}

	[Fact]
	public async Task Schedule_Turn_IsScheduleWithTheComposedPromptAndTheNote()
	{
		using var scheduler = BuildScheduler(out var node);
		var schedule = new ScheduleModel
		{
			ScheduleId   = "s1",
			TargetNodeId = node.NodeId,
			Kind         = ScheduleKind.At,
			FireAtUtc    = DateTimeOffset.UtcNow.AddMinutes(10),
			Prompt       = "wake up",
			Note         = "morning",
		};
		scheduler.Service.AddSchedule(schedule);
		schedule.FireAtUtc = DateTimeOffset.UtcNow.AddMinutes(-1);

		scheduler.Service.Poll();
		await WaitForAsync(() => _turns.Calls.Count == 1);

		var origin = SingleOrigin();
		Assert.Equal(TurnJournalKind.Schedule, origin.Kind);
		Assert.Equal($"{Constants.Agent.ScheduledTurnSystemPrefix} morning\nwake up", origin.ComposedPrompt);
		Assert.Equal("morning", origin.Note);
		Assert.Null(origin.SupervisorNodeId);
		Assert.Equal(TurnSource.Scheduled, _turns.SourcesSeen.Single());
	}

	[Fact]
	public async Task MailboxDelivery_Turn_IsMailboxDeliveryWithTheComposedPromptAndTheNote()
	{
		using var scheduler = BuildScheduler(out var node);

		scheduler.Service.AddOrMergeMailboxDelivery(node.NodeId, "builder", "all done");
		scheduler.Service.Poll();
		await WaitForAsync(() => _turns.Calls.Count == 1);

		var origin = SingleOrigin();
		Assert.Equal(TurnJournalKind.MailboxDelivery, origin.Kind);
		var note = string.Format(Constants.Agent.MailboxSingleNoteFormat, "builder");
		Assert.Equal($"{Constants.Agent.ScheduledTurnSystemPrefix} {note}\n{Constants.Agent.WorkerFinishedPrefix} builder\nall done", origin.ComposedPrompt);
		Assert.Equal(note, origin.Note);
		Assert.Null(origin.SupervisorNodeId);
	}

	[Fact]
	public async Task ElevatedRunOutcome_Turn_IsElevatedOutcomeWithTheComposedPromptAndTheNote()
	{
		using var scheduler = BuildScheduler(out var node);
		var outcome = string.Format(Constants.ElevatedRuns.OutcomeHeaderFormat, "r7", "succeeded", "install tool") + "\nexit 0";

		scheduler.Service.AddOrMergeElevatedRunDelivery(node.NodeId, "r7", outcome);
		scheduler.Service.Poll();
		await WaitForAsync(() => _turns.Calls.Count == 1);

		var origin = SingleOrigin();
		Assert.Equal(TurnJournalKind.ElevatedOutcome, origin.Kind);
		var note = string.Format(Constants.ElevatedRuns.MailboxNoteFormat, "r7");
		Assert.Equal($"{Constants.Agent.ScheduledTurnSystemPrefix} {note}\n{outcome}", origin.ComposedPrompt);
		Assert.Equal(note, origin.Note);
	}

	private sealed class SchedulerHandle(SchedulerService service) : IDisposable
	{
		public SchedulerService Service { get; } = service;
		public void Dispose() => Service.Stop();
	}

	private SchedulerHandle BuildScheduler(out SessionNodeModel node)
	{
		node = Node("top");
		_registry.AddNode(node);
		return new SchedulerHandle(new SchedulerService(_appSettings, _turns, _registry));
	}

	private static async Task WaitForAsync(Func<bool> condition)
	{
		for (var i = 0; i < 200 && !condition(); i++)
			await Task.Delay(25);
		Assert.True(condition(), "the expected call did not happen in time");
	}
}
