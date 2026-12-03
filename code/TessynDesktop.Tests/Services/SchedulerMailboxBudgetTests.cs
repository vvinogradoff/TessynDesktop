using System;
using System.IO;
using System.Linq;
using TessynDesktop.Models;
using TessynDesktop.Services;
using Xunit;

namespace TessynDesktop.Tests.Services;

/// <summary>FR.15.22 — a merged Mailbox Delivery above <see cref="Constants.Agent.MailboxBudgetChars"/> files its oldest blocks.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class SchedulerMailboxBudgetTests : IDisposable
{
	private const string Supervisor = "sup";

	private readonly string _tempDir;
	private readonly string _workDir;
	private readonly AppSettingsService _appSettings;
	private readonly FakeSessionRegistry _registry = new();
	private readonly SchedulerService _service;

	public SchedulerMailboxBudgetTests()
	{
		_tempDir = Path.Combine(Path.GetTempPath(), $"cmx-budget-tests-{Guid.NewGuid():N}");
		_workDir = Path.Combine(_tempDir, "work");
		Directory.CreateDirectory(_workDir);
		_appSettings = new AppSettingsService(_tempDir);
		_service     = new SchedulerService(_appSettings, new FakeTurnService(), _registry);
	}

	public void Dispose()
	{
		try { Directory.Delete(_tempDir, recursive: true); }
		catch (IOException) { }
	}

	// ── Helpers ───────────────────────────────────────────────────────────────

	private string ResultsFolder => Path.Combine(_workDir, Constants.Agent.ResultsFolderName);

	private void AddSupervisor(string? workingDirectory = null) =>
		_registry.AddNode(new SessionNodeModel
		{
			NodeId = Supervisor, Name = "Sup", FileName = "sup.txt", WorkingDirectory = workingDirectory ?? _workDir,
		});

	private static string Block(string worker, string text) => $"{Constants.Agent.WorkerFinishedPrefix} {worker}\n{text}";

	private static string Text(char c, int length) => new(c, length);

	private string Prompt => Assert.Single(_appSettings.Settings.Schedules).Prompt;

	private string FiledFile(string namePrefix) =>
		Assert.Single(Directory.GetFiles(ResultsFolder), f => Path.GetFileName(f).StartsWith(namePrefix, StringComparison.Ordinal));

	private static string FiledHead(string block, string file) =>
		block[..Constants.Agent.MailboxSpillHeadChars] + "\n" + $"`… [full result: .tessyn-results/{Path.GetFileName(file)}]`";

	// ── Tests ─────────────────────────────────────────────────────────────────

	[Fact]
	public void BelowTheBudget_NothingIsFiled_AndTheDeliveryIsTheJoinedBlocks()
	{
		AddSupervisor();

		_service.AddOrMergeMailboxDelivery(Supervisor, "W1", Text('a', 5_000));
		_service.AddOrMergeMailboxDelivery(Supervisor, "W2", Text('b', 5_000));

		Assert.Equal(Block("W1", Text('a', 5_000)) + "\n\n" + Block("W2", Text('b', 5_000)), Prompt);
		Assert.False(Directory.Exists(ResultsFolder));
	}

	[Fact]
	public void AboveTheBudget_TheOldestBlockIsFiled_TheNewerOnesStayInline()
	{
		AddSupervisor();
		var b1 = Block("W1", Text('a', 5_000));
		var b2 = Block("W2", Text('b', 5_000));
		var b3 = Block("W3", Text('c', 5_000));

		_service.AddOrMergeMailboxDelivery(Supervisor, "W1", Text('a', 5_000));
		_service.AddOrMergeMailboxDelivery(Supervisor, "W2", Text('b', 5_000));
		_service.AddOrMergeMailboxDelivery(Supervisor, "W3", Text('c', 5_000));

		var file = FiledFile("W1-");
		Assert.Equal(b1, File.ReadAllText(file));
		Assert.Single(Directory.GetFiles(ResultsFolder));
		Assert.Equal(FiledHead(b1, file) + "\n\n" + b2 + "\n\n" + b3, Prompt);
		Assert.True(Prompt.Length <= Constants.Agent.MailboxBudgetChars);
		Assert.Equal("Worker results (3): W1, W2, W3", Assert.Single(_appSettings.Settings.Schedules).Note);
	}

	[Fact]
	public void FilesOldestFirst_UntilTheDeliveryFits()
	{
		AddSupervisor();
		var b1 = Block("W1", Text('a', 6_000));
		var b2 = Block("W2", Text('b', 6_000));
		var b3 = Block("W3", Text('c', 6_000));

		_service.AddOrMergeMailboxDelivery(Supervisor, "W1", Text('a', 6_000));
		_service.AddOrMergeMailboxDelivery(Supervisor, "W2", Text('b', 6_000));
		_service.AddOrMergeMailboxDelivery(Supervisor, "W3", Text('c', 6_000));

		var f1 = FiledFile("W1-");
		var f2 = FiledFile("W2-");
		Assert.Equal(2, Directory.GetFiles(ResultsFolder).Length);
		Assert.Equal(FiledHead(b1, f1) + "\n\n" + FiledHead(b2, f2) + "\n\n" + b3, Prompt);
	}

	[Fact]
	public void TheNewestBlockIsNeverFiled_NorABlockNoLongerThanTheHead()
	{
		AddSupervisor();
		var small = Text('a', 100);
		var huge  = Text('b', 20_000);

		_service.AddOrMergeMailboxDelivery(Supervisor, "W1", small);
		_service.AddOrMergeMailboxDelivery(Supervisor, "W2", huge);

		Assert.Equal(Block("W1", small) + "\n\n" + Block("W2", huge), Prompt);
		Assert.False(Directory.Exists(ResultsFolder));
	}

	[Fact]
	public void AFiledBlockIsNotFiledAgain_OnLaterMerges()
	{
		AddSupervisor();
		_service.AddOrMergeMailboxDelivery(Supervisor, "W1", Text('a', 8_000));
		_service.AddOrMergeMailboxDelivery(Supervisor, "W2", Text('b', 8_000)); // W1 filed
		_service.AddOrMergeMailboxDelivery(Supervisor, "W3", Text('c', 8_000)); // W2 filed

		Assert.Equal(2, Directory.GetFiles(ResultsFolder).Length);
		FiledFile("W1-");
		FiledFile("W2-");
		Assert.EndsWith(Block("W3", Text('c', 8_000)), Prompt);
	}

	[Fact]
	public void TargetWithoutAWorkingDirectory_FilesNothing()
	{
		AddSupervisor(workingDirectory: string.Empty);

		_service.AddOrMergeMailboxDelivery(Supervisor, "W1", Text('a', 8_000));
		_service.AddOrMergeMailboxDelivery(Supervisor, "W2", Text('b', 8_000));

		Assert.Equal(Block("W1", Text('a', 8_000)) + "\n\n" + Block("W2", Text('b', 8_000)), Prompt);
	}

	[Fact]
	public void TargetNotInTheTree_FilesNothing()
	{
		_service.AddOrMergeMailboxDelivery(Supervisor, "W1", Text('a', 8_000));
		_service.AddOrMergeMailboxDelivery(Supervisor, "W2", Text('b', 8_000));

		Assert.Equal(16_000 + 2 * 21 + 2, Prompt.Length);
		Assert.False(Directory.Exists(ResultsFolder));
	}

	[Fact]
	public void AnElevatedRunOutcome_IsFiledUnderElevatedRunAndItsId()
	{
		AddSupervisor();
		var outcome = Text('e', 9_000);

		_service.AddOrMergeElevatedRunDelivery(Supervisor, "run42", outcome);
		_service.AddOrMergeMailboxDelivery(Supervisor, "W1", Text('a', 8_000));

		var file = FiledFile("elevated-run-run42-");
		Assert.Equal(outcome, File.ReadAllText(file));
		Assert.StartsWith(FiledHead(outcome, file) + "\n\n", Prompt);
	}

	[Fact]
	public void AfterADaemonRestart_ThePersistedPromptCountsAsOneBlock()
	{
		AddSupervisor();
		var persisted = Block("W1", Text('a', 5_000)) + "\n\n" + Block("W2", Text('b', 5_000));
		_appSettings.Settings.Schedules.Add(new ScheduleModel
		{
			ScheduleId        = "restored",
			TargetNodeId      = Supervisor,
			Prompt            = persisted,
			Note              = "Worker results (2): W1, W2",
			Kind              = ScheduleKind.Delay,
			FireAtUtc         = DateTimeOffset.UtcNow,
			IsMailboxDelivery = true,
		});

		_service.AddOrMergeMailboxDelivery(Supervisor, "W3", Text('c', 5_000));

		var file = Assert.Single(Directory.GetFiles(ResultsFolder));
		Assert.Equal(persisted, File.ReadAllText(file));
		Assert.Equal(FiledHead(persisted, file) + "\n\n" + Block("W3", Text('c', 5_000)), Prompt);
	}

	[Fact]
	public void ACancelledDelivery_StartsFreshOnTheNextResult()
	{
		AddSupervisor();
		_service.AddOrMergeMailboxDelivery(Supervisor, "W1", Text('a', 8_000));
		Assert.True(_service.RemoveSchedule(Assert.Single(_appSettings.Settings.Schedules).ScheduleId));

		_service.AddOrMergeMailboxDelivery(Supervisor, "W2", Text('b', 100));

		Assert.Equal(Block("W2", Text('b', 100)), Prompt);
		Assert.False(Directory.Exists(ResultsFolder));
	}
}
