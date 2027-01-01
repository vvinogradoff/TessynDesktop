using System;
using System.Linq;
using TessynDesktop.Models;
using TessynDesktop.Models.Remote;
using TessynDesktop.Services;
using Xunit;

namespace TessynDesktop.Tests.Services;

/// <summary>TC.SCH.17 (FR.14.18): deleting a session that has schedules is refused with the list of them; with force the session and its schedules go.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class TreeMutationScheduleTests : IDisposable
{
	private static readonly DateTimeOffset Later = new(2099, 5, 1, 9, 0, 0, TimeSpan.Zero);

	private readonly TreeMutationTestEnv _env = new();
	private readonly SchedulerService _scheduler;
	private readonly TreeMutationService _tree;
	private readonly DirectoryNodeModel _directory;
	private readonly SessionNodeModel _session;

	public TreeMutationScheduleTests()
	{
		_scheduler = new SchedulerService(_env.Settings, new FakeTurnService(), _env.Registry);   // never started: nothing fires
		_tree      = new TreeMutationService(_env.Registry, _env.Settings, new FakeDirectoryLabelService(), _env.Origins, _env.Broad, _scheduler, _env.Files);
		_directory = _env.AddDirectory("proj");
		_session   = _env.AddSession(_directory, "Watcher");
		_env.Files.FileExists = false;
	}

	public void Dispose() => _env.Dispose();

	private void Add(string id, string nodeId, ScheduleKind kind, string note, DateTimeOffset at, string? cron = null, bool mailbox = false) =>
		_scheduler.AddSchedule(new ScheduleModel
		{
			ScheduleId = id, TargetNodeId = nodeId, Kind = kind, Note = note, Prompt = "prompt " + id, FireAtUtc = at, CronExpression = cron, IsMailboxDelivery = mailbox,
		});

	private string[] ScheduleIds() => [.. _scheduler.GetSchedules().Select(s => s.ScheduleId).Order()];

	[Fact]
	public void WithoutForce_ASessionWithSchedulesStays_AndTheAnswerListsThemByNextRun_WithoutMailboxDeliveries()
	{
		Add("later", _session.NodeId, ScheduleKind.Cron, "Slack watcher", Later.AddHours(1), "0 10 * * *");
		Add("sooner", _session.NodeId, ScheduleKind.Delay, "", Later);
		Add("delivery", _session.NodeId, ScheduleKind.Delay, "Results", Later, mailbox: true);

		var result = _tree.DeleteNode(_session.NodeId, force: false);

		Assert.False(result.Deleted);
		Assert.Equal(RemoteProtocol.TreeMutation.BlockedBy.Schedules, result.BlockedBy);
		Assert.Equal(
			[new TreeDeleteScheduleDto("", ScheduleKindDto.Delay, Later, null), new TreeDeleteScheduleDto("Slack watcher", ScheduleKindDto.Cron, Later.AddHours(1), "0 10 * * *")],
			result.Schedules!);
		Assert.Contains(_session, _directory.Sessions);
		Assert.Equal(["delivery", "later", "sooner"], ScheduleIds());
	}

	[Fact]
	public void TheTranscriptReasonComesBeforeSchedules_AndCarriesThem()
	{
		_env.Files.FileExists = true;
		Add("a", _session.NodeId, ScheduleKind.At, "wake", Later);

		var result = _tree.DeleteNode(_session.NodeId, force: false);

		Assert.Equal(RemoteProtocol.TreeMutation.BlockedBy.SessionFile, result.BlockedBy);
		Assert.Equal("wake", Assert.Single(result.Schedules!).Note);
		Assert.Contains(_session, _directory.Sessions);
		Assert.Equal(["a"], ScheduleIds());
	}

	[Fact]
	public void AFailedRunWaitingForItsRetry_IsListedWithTheRetryTime()
	{
		Add("a", _session.NodeId, ScheduleKind.At, "wake", Later);
		_scheduler.GetSchedules().Single().RetryAtUtc = Later.AddMinutes(5);

		var result = _tree.DeleteNode(_session.NodeId, force: false);

		Assert.Equal(Later.AddMinutes(5), Assert.Single(result.Schedules!).NextRunUtc);
	}

	[Fact]
	public void TheWorkersReason_CarriesTheSchedules()
	{
		_env.AddSession(_directory, "Worker", supervisorNodeId: _session.NodeId);
		Add("a", _session.NodeId, ScheduleKind.At, "wake", Later);

		var result = _tree.DeleteNode(_session.NodeId, force: false);

		Assert.Equal(RemoteProtocol.TreeMutation.BlockedBy.Workers, result.BlockedBy);
		Assert.Single(result.Schedules!);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void ARunningSession_IsRefused_WithTheSchedules_AndLosesNone(bool force)
	{
		Add("a", _session.NodeId, ScheduleKind.At, "wake", Later);
		_env.Registry.SetSessionRunning(_session.NodeId, true);

		var result = _tree.DeleteNode(_session.NodeId, force);

		Assert.False(result.Deleted);
		Assert.Equal(RemoteProtocol.TreeMutation.BlockedBy.Running, result.BlockedBy);
		Assert.Single(result.Schedules!);
		Assert.Equal(["a"], ScheduleIds());
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void WithForce_TheSessionAndEveryRowThatTargetsItGo_AndOtherSchedulesStay(bool inGroup)
	{
		var group = _env.Registry.AddGroup(_directory, "Group");
		var target = inGroup ? _env.AddSession(_directory, "Grouped", group) : _session;
		var other = _env.AddSession(_directory, "Other");
		Add("mine", target.NodeId, ScheduleKind.Cron, "cron", Later, "0 9 * * *");
		Add("delivery", target.NodeId, ScheduleKind.Delay, "Results", Later, mailbox: true);
		Add("theirs", other.NodeId, ScheduleKind.At, "keep", Later);

		var result = _tree.DeleteNode(target.NodeId, force: true);

		Assert.True(result.Deleted);
		Assert.Null(result.Schedules);
		Assert.DoesNotContain(target, inGroup ? group.Sessions : _directory.Sessions);
		Assert.Equal(["theirs"], ScheduleIds());
	}

	[Fact]
	public void AMailboxDeliveryAlone_DoesNotBlock_AndIsRemovedWithTheSession()
	{
		Add("delivery", _session.NodeId, ScheduleKind.Delay, "Results", Later, mailbox: true);

		var result = _tree.DeleteNode(_session.NodeId, force: false);

		Assert.True(result.Deleted);
		Assert.Empty(ScheduleIds());
	}

	[Fact]
	public void WithoutSchedules_TheAnswerCarriesNone()
	{
		_env.Files.FileExists = true;

		var result = _tree.DeleteNode(_session.NodeId, force: false);

		Assert.Equal(RemoteProtocol.TreeMutation.BlockedBy.SessionFile, result.BlockedBy);
		Assert.Null(result.Schedules);
	}
}
