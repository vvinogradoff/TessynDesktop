using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Services;
using TessynDesktop.Tests.Services.Stop;
using Xunit;

namespace TessynDesktop.Tests.Services;

/// <summary>TC.SCH.19 to 21 (FR.14.18, FR.14.19, FR.14.16): schedules without a session, <c>list_schedules</c> and the shortest cron.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class ScheduleHealthTests : IDisposable
{
	private readonly ScheduleTestEnv _env = new();

	public void Dispose() => _env.Dispose();

	private static JsonObject Wake(string cron) => new() { ["when"] = new JsonObject { ["cron"] = cron }, ["prompt"] = "p" };

	[Fact]
	public void TC_SCH_19_SchedulesWithoutASession_AreRemovedLongBeforeTheyAreDue_WithOneNotification()
	{
		_env.Add(new ScheduleModel { ScheduleId = "a", TargetNodeId = "gone", Kind = ScheduleKind.At, FireAtUtc = _env.Now.AddYears(1), Prompt = "first " + new string('x', 500), Note = "later" });
		_env.Add(new ScheduleModel { ScheduleId = "b", TargetNodeId = "gone2", Kind = ScheduleKind.Cron, CronExpression = "0 0 1 1 *", FireAtUtc = _env.Now.AddMonths(2), Prompt = "second", Note = "yearly" });
		_env.OneShot("kept").FireAtUtc = _env.Now.AddDays(1);

		_env.Scheduler.Poll();
		_env.Scheduler.Poll();

		Assert.Equal("kept", Assert.Single(_env.Rows).ScheduleId);
		var (_, message) = Assert.Single(_env.Channels.WithoutSession);
		Assert.Contains("later", message);
		Assert.Contains("yearly", message);
		Assert.Contains(_env.Now.AddYears(1).ToString("yyyy-MM-dd HH:mm"), message);
		Assert.Contains("first xxx", message);
		Assert.True(message.Length < 800); // only the start of the prompt
	}

	[Fact]
	public void TC_SCH_19_NothingIsRemovedBeforeTheTreeIsLoaded()
	{
		using var stop = new StopTestEnv();
		var registry = new SessionRegistry(stop.Settings, stop.Files, new FakeDirectoryLabelService(), new FakeClaudeSessionStatusService());
		var scheduler = new SchedulerService(stop.Settings, stop.Turns, registry);
		stop.Settings.Settings.Schedules.Add(new ScheduleModel { ScheduleId = "a", TargetNodeId = "gone", Kind = ScheduleKind.At, FireAtUtc = DateTimeOffset.UtcNow.AddDays(1) });

		scheduler.Poll();
		Assert.Single(stop.Settings.Settings.Schedules);

		registry.LoadFromSettings();
		scheduler.Poll();
		Assert.Empty(stop.Settings.Settings.Schedules);
	}

	[Fact]
	public void TC_SCH_20_ListRows_ShowEveryState()
	{
		var formatter = new ScheduleListFormatter();
		var at = new DateTimeOffset(2027, 1, 5, 7, 7, 0, TimeSpan.Zero);
		var cron = new ScheduleModel
		{
			ScheduleId = "be3eb8c3", TargetNodeId = "9efce45b", Kind = ScheduleKind.Cron, CronExpression = "7 * * * *", Note = "Slack watcher",
			FireAtUtc = at, FireCount = 100, MaxFires = 100, LastRunUtc = at.AddHours(-1), LastResult = ScheduleRunResult.Ok,
		};

		Assert.Equal("[be3eb8c3] Cron 7 * * * * → 9efce45b (Slack watcher) | next 2027-01-05 07:07Z | 100 runs, no limit | last 2027-01-05 06:07Z ok",
			formatter.Format(cron, isOnHold: false));

		cron.IsExplicitLimit = true;
		cron.MaxFires = 200;
		cron.LastResult = null;
		Assert.EndsWith("| 100 runs, limit 200 | last result not recorded | on hold", formatter.Format(cron, isOnHold: true));

		var waiting = new ScheduleModel
		{
			ScheduleId = "x", TargetNodeId = "t", Kind = ScheduleKind.At, FireAtUtc = at.AddHours(-1), RetryAtUtc = at, FailedAttempts = 2,
			FireCount = 1, LastRunUtc = at.AddMinutes(-5), LastResult = ScheduleRunResult.Failed, LastError = "boom",
		};
		Assert.Equal("[x] At 2027-01-05 06:07Z → t | next retry 2027-01-05 07:07Z (attempt 3) | 1 runs, no limit | last 2027-01-05 07:02Z failed: boom",
			formatter.Format(waiting, isOnHold: false));
	}

	[Fact]
	public void TC_SCH_20_TheStoredErrorIsCutTo200Characters()
	{
		_env.Turns.Next = ScheduleTestTurns.Error(new string('e', 900));
		_env.OneShot();

		_env.Scheduler.Poll();

		Assert.Equal(200, Assert.Single(_env.Rows).LastError!.Length);
	}

	[Fact]
	public async Task TC_SCH_20_TheToolShowsHealthAndHold()
	{
		using var env = new StopTestEnv();
		var node = env.Session("S");
		env.OneShot(node, "p").FireAtUtc = DateTimeOffset.UtcNow.AddDays(1);
		env.Hold(node);

		var text = await env.Tool(node, "list_schedules", new JsonObject());

		Assert.Contains("| 0 runs, no limit | last result not recorded | on hold", text);
	}

	[Fact]
	public async Task TC_SCH_21_ScheduleWake_RefusesEveryMinute_AndAcceptsEveryTwo()
	{
		using var env = new StopTestEnv();
		var node = env.Session("S");

		var refused = await Assert.ThrowsAnyAsync<Exception>(() => env.Tool(node, "schedule_wake", Wake("* * * * *")));
		Assert.Contains(Constants.ScheduleApi.CronTooFrequent, refused.Message);
		Assert.Empty(env.Settings.Settings.Schedules);

		await env.Tool(node, "schedule_wake", Wake("*/2 * * * *"));

		var row = Assert.Single(env.Settings.Settings.Schedules);
		Assert.Equal((0, false), (row.MaxFires, row.IsExplicitLimit));
	}
}
