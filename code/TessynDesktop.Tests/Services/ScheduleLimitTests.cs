using System;
using System.Linq;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Models.Remote;
using TessynDesktop.Services;
using Xunit;

namespace TessynDesktop.Tests.Services;

/// <summary>TC.SCH.01 to 05 (FR.14.15, FR.14.16): review marks, explicit limits and unusable cron expressions.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class ScheduleLimitTests : IDisposable
{
	private readonly ScheduleTestEnv _env = new();

	public void Dispose() => _env.Dispose();

	private AttentionItemModel Resolve()
	{
		var item = Assert.Single(_env.OpenItems());
		_env.Attention.ResolveBySession(_env.Top, item.Id, AttentionStatus.Resolved, "kept");
		return item;
	}

	[Fact]
	public void TC_SCH_01_ReviewAsks_At100_1000_And10000_WhileTheScheduleCarriesOn()
	{
		_env.Cron("*/5 * * * *", fireCount: 99);

		_env.RunNext("cron");

		var ask = Assert.Single(_env.OpenItems());
		Assert.Equal(AttentionKind.Ask, ask.Kind);
		Assert.Contains("100 times. Keep it?", ask.Body);
		Assert.Equal([Constants.Schedules.KeepOption, Constants.Schedules.StopOption], ask.Options);
		Assert.Equal(Constants.Schedules.KeepOption, ask.Recommendation);
		Assert.Equal(100, Assert.Single(_env.Rows).FireCount);
		Assert.Single(_env.Channels.Sent);
		Resolve();

		for (var run = 101; run <= 999; run++)
			_env.RunNext("cron");
		Assert.Empty(_env.OpenItems());
		Assert.Single(_env.Items());

		_env.RunNext("cron");
		Assert.Contains("1000 times", Resolve().Body);

		_env.Rows.Single().FireCount = 9_999;
		_env.RunNext("cron");
		Assert.Contains("10000 times", Assert.Single(_env.OpenItems()).Body);
		Assert.Equal(10_000, Assert.Single(_env.Rows).FireCount);
		Assert.Equal(3, _env.Channels.Sent.Count);
	}

	[Fact]
	public void TC_SCH_02_AStoredRowWithTheOldDefault_DoesNotEndAt100_AndKeepsItsCount()
	{
		_env.Cron(fireCount: 99, maxFires: 100);
		_env.Restart();

		_env.RunNext("cron");
		_env.RunNext("cron");

		var row = Assert.Single(_env.Rows);
		Assert.Equal((101, false), (row.FireCount, row.IsExplicitLimit));
		Assert.Equal(AttentionKind.Ask, Assert.Single(_env.Items()).Kind);
	}

	[Theory]
	[InlineData(3)]
	[InlineData(100)]
	public void TC_SCH_03_AnExplicitLimit_EndsTheScheduleAtThatRun_AlsoAfterARestart(int limit)
	{
		_env.Cron(fireCount: limit - 2, maxFires: limit, explicitLimit: true);

		_env.RunNext("cron");
		Assert.Single(_env.Rows);
		Assert.Empty(_env.Items());
		_env.Restart();
		_env.RunNext("cron");

		Assert.Empty(_env.Rows);
		var alert = Assert.Single(_env.Items());
		Assert.Equal(AttentionKind.Alert, alert.Kind);
		Assert.Contains($"{limit} of {limit} runs", alert.Body);
		Assert.Equal(2, _env.Turns.Prompts.Count);
	}

	[Fact]
	public void TC_SCH_03_TheApiMarksOnlyALimitTheCallerGave()
	{
		var api = new ScheduleApiService(_env.Scheduler, _env.Registry, _env.Clock);
		ScheduleAddRequestModel Request(int? maxFires) => new("top", "p", RemoteProtocol.Schedules.Kinds.Cron, null, "0 * * * *", null, null, maxFires);

		api.Add(Request(5));
		api.Add(Request(null));
		api.Add(Request(0));

		Assert.Equal([(5, true), (0, false), (0, false)], _env.Rows.Select(s => (s.MaxFires, s.IsExplicitLimit)).ToArray());
	}

	[Fact]
	public void TC_SCH_04_AWorkersSchedule_IsAlertedInItsTopLevelSupervisor()
	{
		_env.Session("middle", "top");
		var worker = _env.Session("worker", "middle");
		_env.Cron(target: "worker", fireCount: 99);

		_env.RunNext("cron");

		Assert.Single(_env.Items("top"));
		Assert.Empty(_env.Items("middle"));
		Assert.Empty(_env.Items(worker.NodeId));
		Assert.Equal("top", Assert.Single(_env.Channels.Sent).NodeId);
	}

	[Fact]
	public void TC_SCH_05_AnInvalidExpression_IsRemovedWithAnAlert()
	{
		_env.Cron("not a cron");

		_env.Scheduler.Poll();

		Assert.Empty(_env.Rows);
		var alert = Assert.Single(_env.Items());
		Assert.Equal(AttentionKind.Alert, alert.Kind);
		Assert.Contains("cannot be evaluated", alert.Body);
		Assert.Contains("watch", alert.Body);
	}

	[Fact]
	public void TC_SCH_05_AnExpressionThatNeverMatchesAgain_IsParkedWithOneAlert()
	{
		_env.Cron("0 0 30 2 *");

		_env.Scheduler.Poll();
		_env.Scheduler.Poll();

		Assert.Null(Assert.Single(_env.Rows).FireAtUtc);
		Assert.Contains("never matches again", Assert.Single(_env.Items()).Body);
	}

	[Fact]
	public void TC_SCH_05_AnAddedExpressionThatNeverMatches_IsAlerted()
	{
		_env.Scheduler.AddSchedule(new ScheduleModel { ScheduleId = "never", TargetNodeId = "top", Kind = ScheduleKind.Cron, CronExpression = "0 0 30 2 *" });

		Assert.Contains("never matches again", Assert.Single(_env.Items()).Body);
	}
}
