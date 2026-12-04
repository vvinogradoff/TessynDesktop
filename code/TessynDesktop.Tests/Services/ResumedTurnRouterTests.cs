using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Services;
using Xunit;

namespace TessynDesktop.Tests.Services;

/// <summary>TC.RCV.36 to TC.RCV.39: the router of resumed turns (FR.36.5): routing, the detail cap and the budget, pipeline items, no barrier rebuild.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class ResumedTurnRouterTests : IDisposable
{
	private readonly string _tempDir;
	private readonly string _workDir;
	private readonly FakeSessionRegistry _registry = new();
	private readonly FakeTurnService _turns = new();
	private readonly RecordingScheduler _scheduler = new();
	private readonly ResumedTurnRouter _router;
	private readonly SessionNodeModel _supervisor;
	private readonly SessionNodeModel _worker;

	public ResumedTurnRouterTests()
	{
		_tempDir = Path.Combine(Path.GetTempPath(), $"cmx-router-tests-{Guid.NewGuid():N}");
		_workDir = Path.Combine(_tempDir, "work");
		Directory.CreateDirectory(_workDir);
		_supervisor = new SessionNodeModel { NodeId = "sup", Name = "Boss", FileName = "sup.txt", WorkingDirectory = _workDir };
		_worker     = new SessionNodeModel { NodeId = "wrk", Name = "pipeline-1", FileName = "wrk.txt", WorkingDirectory = _workDir, OrchestrationDepth = 1, SupervisorNodeId = "sup" };
		_registry.AddNode(_supervisor);
		_registry.AddNode(_worker);
		_router = new ResumedTurnRouter(new Lazy<ISessionTurnService>(() => _turns), new Lazy<ISchedulerService>(() => _scheduler), _registry);
	}

	public void Dispose()
	{
		try { Directory.Delete(_tempDir, recursive: true); }
		catch (IOException) { }
	}

	private TurnJournalRecordModel Record(TurnJournalKind kind, string? supervisor = "sup", string detail = "full", string name = "builder") => new()
	{
		TurnId = "t1",
		NodeId = "wrk",
		Origin = new TurnOriginModel { Kind = kind, SupervisorNodeId = supervisor, WorkerName = name, Detail = detail },
	};

	private static TurnResultModel Ok(string text) => new(text, null);

	[Theory]
	[InlineData(TurnJournalKind.WorkerSpawn)]
	[InlineData(TurnJournalKind.WorkerSendWait)]
	[InlineData(TurnJournalKind.WorkerSendAsync)]
	[InlineData(TurnJournalKind.WorkerParallel)]
	[InlineData(TurnJournalKind.WorkerPipeline)]
	public async Task EveryWorkerKind_DeliversItsResultToTheSupervisorUnderItsName(TurnJournalKind kind)
	{
		await _router.OnResumedTurnCompletedAsync(Record(kind), Ok("the answer"), CancellationToken.None);

		var delivery = Assert.Single(_scheduler.ResumedDeliveries);
		Assert.Equal(("sup", "builder", "the answer"), delivery);
		Assert.Empty(_scheduler.Deliveries);
	}

	[Theory]
	[InlineData(TurnJournalKind.User, null)]
	[InlineData(TurnJournalKind.Schedule, null)]
	[InlineData(TurnJournalKind.MailboxDelivery, "")]
	[InlineData(TurnJournalKind.ElevatedOutcome, null)]
	public async Task AnOriginWithoutASupervisor_IsNotRouted(TurnJournalKind kind, string? supervisor)
	{
		await _router.OnResumedTurnCompletedAsync(Record(kind, supervisor), Ok("text"), CancellationToken.None);

		Assert.Empty(_scheduler.ResumedDeliveries);
		Assert.Empty(_scheduler.Deliveries);
		Assert.Empty(_turns.Calls);
	}

	[Fact]
	public async Task ASupervisorThatIsGone_DropsTheResultWithoutThrowing()
	{
		await _router.OnResumedTurnCompletedAsync(Record(TurnJournalKind.WorkerSpawn, "nobody"), Ok("text"), CancellationToken.None);

		Assert.Empty(_scheduler.ResumedDeliveries);
	}

	[Fact]
	public async Task AnErrorResult_IsDeliveredAsItIsEvenForBrief()
	{
		var error = new TurnResultModel(new string('e', Constants.Agent.DetailCapChars + 500), null, IsError: true, ErrorMessage: "boom");

		await _router.OnResumedTurnCompletedAsync(Record(TurnJournalKind.WorkerSendAsync, detail: "brief"), error, CancellationToken.None);

		Assert.Equal(error.AssistantText, Assert.Single(_scheduler.ResumedDeliveries).text);
	}

	[Fact]
	public async Task AnErrorResultWithNoText_IsDeliveredAsTheErrorMessage()
	{
		var error = new TurnResultModel(string.Empty, null, IsError: true, ErrorMessage: "the turn failed");

		await _router.OnResumedTurnCompletedAsync(Record(TurnJournalKind.WorkerSendAsync), error, CancellationToken.None);

		Assert.Equal("Error: the turn failed", Assert.Single(_scheduler.ResumedDeliveries).text);
	}

	[Fact]
	public async Task ABriefRecord_CapsALongResultAndFilesTheFullText()
	{
		var full = new string('x', Constants.Agent.DetailCapChars * 3);

		await _router.OnResumedTurnCompletedAsync(Record(TurnJournalKind.WorkerParallel, detail: "brief"), Ok(full), CancellationToken.None);

		var text = Assert.Single(_scheduler.ResumedDeliveries).text;
		Assert.True(text.Length < full.Length);
		Assert.StartsWith(new string('x', Constants.Agent.DetailCapChars), text);
		var filed = Directory.GetFiles(Path.Combine(_workDir, Constants.Agent.ResultsFolderName));
		Assert.Equal(full, File.ReadAllText(Assert.Single(filed)));
	}

	[Fact]
	public async Task AFullRecord_KeepsALongResultInline()
	{
		var full = new string('x', Constants.Agent.DetailCapChars * 3);

		await _router.OnResumedTurnCompletedAsync(Record(TurnJournalKind.WorkerParallel, detail: "full"), Ok(full), CancellationToken.None);

		Assert.Equal(full, Assert.Single(_scheduler.ResumedDeliveries).text);
		Assert.False(Directory.Exists(Path.Combine(_workDir, Constants.Agent.ResultsFolderName)));
	}

	[Fact]
	public async Task TheDelivery_HasTheWorkerFinishedHeaderAndTheResumedNote()
	{
		var scheduler = new SchedulerService(new AppSettingsService(_tempDir), _turns, _registry);
		var router = new ResumedTurnRouter(new Lazy<ISessionTurnService>(() => _turns), new Lazy<ISchedulerService>(() => scheduler), _registry);

		await router.OnResumedTurnCompletedAsync(Record(TurnJournalKind.WorkerSpawn), Ok("done"), CancellationToken.None);

		var delivery = Assert.Single(scheduler.GetSchedules("sup"));
		Assert.True(delivery.IsMailboxDelivery);
		Assert.Equal($"{Constants.Agent.WorkerFinishedPrefix} builder\ndone", delivery.Prompt);
		Assert.Equal(string.Format(Constants.Agent.MailboxResumedNoteFormat, "builder"), delivery.Note);
		Assert.Equal("Worker 'builder' result (resumed after a restart)", delivery.Note);
	}

	[Fact]
	public async Task SeveralResumedResults_MergeIntoOneDeliveryWithinTheBudget()
	{
		var scheduler = new SchedulerService(new AppSettingsService(_tempDir), _turns, _registry);
		var router = new ResumedTurnRouter(new Lazy<ISessionTurnService>(() => _turns), new Lazy<ISchedulerService>(() => scheduler), _registry);
		var big = new string('y', Constants.Agent.MailboxBudgetChars);

		await router.OnResumedTurnCompletedAsync(Record(TurnJournalKind.WorkerParallel, name: "one"), Ok(big), CancellationToken.None);
		await router.OnResumedTurnCompletedAsync(Record(TurnJournalKind.WorkerParallel, name: "two"), Ok(big), CancellationToken.None);
		await router.OnResumedTurnCompletedAsync(Record(TurnJournalKind.WorkerParallel, name: "three"), Ok("small"), CancellationToken.None);

		var delivery = Assert.Single(scheduler.GetSchedules("sup"));
		Assert.Equal(string.Format(Constants.Agent.MailboxMergedNoteFormat, 3, "one, two, three"), delivery.Note);
		Assert.True(delivery.Prompt.Length <= Constants.Agent.MailboxBudgetChars + 1_000, "the merged prompt stays near the FR.15.22 budget");
		Assert.Contains("small", delivery.Prompt);
	}

	[Fact]
	public async Task APipelineItem_RunsItsRemainingStagesInOrderAndDeliversOnlyTheLast()
	{
		var record = Record(TurnJournalKind.WorkerPipeline, name: "a.cs");
		record.Origin.PipelineRemainingStages = ["review a.cs", "summarize a.cs"];
		record.Origin.PipelineOutputFormat    = "bullets";
		_turns.ResultFor = prompt => Ok("result of: " + prompt.Split('\n')[0]);

		await _router.OnResumedTurnCompletedAsync(record, Ok("stage one output"), CancellationToken.None);

		Assert.Equal(["wrk", "wrk"], _turns.Calls.Select(c => c.nodeId).ToArray());
		Assert.Equal("review a.cs", _turns.Calls[0].prompt);
		Assert.Equal(AgentMcpServer.ApplyOutputFormat("summarize a.cs", "bullets"), _turns.Calls[1].prompt);
		Assert.All(_turns.SourcesSeen, s => Assert.Equal(TurnSource.Orchestrated, s));

		var first = _turns.OriginsSeen[0]!;
		Assert.Equal(TurnJournalKind.WorkerPipeline, first.Kind);
		Assert.Equal("sup", first.SupervisorNodeId);
		Assert.Equal("a.cs", first.WorkerName);
		Assert.Equal(["summarize a.cs"], first.PipelineRemainingStages);
		Assert.Empty(_turns.OriginsSeen[1]!.PipelineRemainingStages!);

		var delivery = Assert.Single(_scheduler.ResumedDeliveries);
		Assert.Equal("a.cs", delivery.worker);
		Assert.Equal("result of: summarize a.cs", delivery.text);
	}

	[Fact]
	public async Task APipelineItem_WhoseStageFails_DeliversThatFailureAndStops()
	{
		var record = Record(TurnJournalKind.WorkerPipeline, name: "a.cs");
		record.Origin.PipelineRemainingStages = ["two", "three"];
		_turns.ResultFor = prompt => new TurnResultModel("stage two failed", null, IsError: true, ErrorMessage: "x");

		await _router.OnResumedTurnCompletedAsync(record, Ok("one"), CancellationToken.None);

		Assert.Equal("two", Assert.Single(_turns.Calls).prompt);
		Assert.Equal("stage two failed", Assert.Single(_scheduler.ResumedDeliveries).text);
	}

	[Fact]
	public async Task APipelineItem_WhoseResumedStageFailed_RunsNoFurtherStage()
	{
		var record = Record(TurnJournalKind.WorkerPipeline, name: "a.cs");
		record.Origin.PipelineRemainingStages = ["two"];

		await _router.OnResumedTurnCompletedAsync(record, new TurnResultModel("failed", null, IsError: true), CancellationToken.None);

		Assert.Empty(_turns.Calls);
		Assert.Equal("failed", Assert.Single(_scheduler.ResumedDeliveries).text);
	}

	[Fact]
	public async Task APipelineItemOnItsLastStage_DeliversTheShapedResultWithoutRunningAnything()
	{
		var record = Record(TurnJournalKind.WorkerPipeline, name: "a.cs", detail: "brief");
		record.Origin.PipelineRemainingStages = [];
		var full = new string('z', Constants.Agent.DetailCapChars * 2);

		await _router.OnResumedTurnCompletedAsync(record, Ok(full), CancellationToken.None);

		Assert.Empty(_turns.Calls);
		Assert.True(Assert.Single(_scheduler.ResumedDeliveries).text.Length < full.Length);
	}

	[Fact]
	public async Task TwoInterruptedWorkers_GetTwoSeparateDeliveriesAndNoCombinedDocument()
	{
		await _router.OnResumedTurnCompletedAsync(Record(TurnJournalKind.WorkerParallel, name: "alpha"), Ok("A"), CancellationToken.None);
		await _router.OnResumedTurnCompletedAsync(Record(TurnJournalKind.WorkerParallel, name: "beta"), Ok("B"), CancellationToken.None);

		Assert.Equal([("sup", "alpha", "A"), ("sup", "beta", "B")], _scheduler.ResumedDeliveries.ToArray());
		Assert.DoesNotContain(_scheduler.ResumedDeliveries, d => d.text.Contains("## ") || d.text.Contains("_tokens:"));
		Assert.Empty(_turns.Calls);
	}
}
