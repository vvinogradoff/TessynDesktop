using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Services;
using TessynDesktop.Tests.ApiModels.Routing;
using TessynDesktop.Tests.Services.Stop;
using TessynDesktop.Tests.Services.Turns;
using Xunit;

namespace TessynDesktop.Tests.Services;

/// <summary>TC.SCH.14 and 15 (FR.14.17): Hold after Stop and turns resumed after a restart.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class ScheduleHoldAndRecoveryTests : IDisposable
{
	private readonly ScheduleTestEnv _env = new();

	public void Dispose() => _env.Dispose();

	private ResumedTurnRouter Router() =>
		new(new Lazy<ISessionTurnService>(() => _env.Turns), new Lazy<ISchedulerService>(() => _env.Scheduler), _env.Registry);

	/// <summary>The record of a turn that was running when the daemon stopped, as the journal reads it back.</summary>
	private TurnJournalRecordModel Interrupted(TurnOriginModel origin, string prompt = "resume")
	{
		var journal = new TurnJournal(new TurnRecoveryEnv.FixedRun("run-0"), Path.Combine(Path.GetTempPath(), "sch-journal-" + Guid.NewGuid().ToString("N")), _env.Clock);
		journal.Begin(new TurnJournalRecordModel { NodeId = "top", Origin = origin, Prompt = prompt, State = TurnJournalState.Running });
		return Assert.Single(journal.LoadInterrupted("run-1"));
	}

	/// <summary>A run that is under way when the daemon stops: the row is gone and only the journaled origin is left.</summary>
	private TurnOriginModel StartAndLose()
	{
		_env.Turns.Handler = _ => new TaskCompletionSource<TurnResultModel>().Task;
		_env.Scheduler.Poll();
		_env.Turns.Handler = null;
		var origin = _env.Turns.Origins[^1]!;
		_env.Restart();
		return origin;
	}

	[Fact]
	public async Task TC_SCH_14_AWaitingRetry_DoesNotRunWhileTheSessionIsOnHold()
	{
		_env.Turns.Next = ScheduleTestTurns.Error();
		_env.OneShot();
		_env.Cron("0 0 1 1 *", fireCount: 0);
		_env.Scheduler.Poll();
		_env.Top.HeldSinceUtc = _env.Now;
		_env.Clock.Advance(TimeSpan.FromHours(2));

		_env.Scheduler.Poll();

		Assert.Equal(2, _env.Turns.Prompts.Count);
		Assert.Equal("one", Assert.Single(_env.Scheduler.GetHeld("top")).ScheduleId);

		_env.Turns.Next = ScheduleTestTurns.Ok;
		Assert.True(_env.Scheduler.DeliverHeld("top"));
		await Waits.Until(() => _env.Rows.All(s => s.ScheduleId != "one"));
		_env.Scheduler.Poll();
		Assert.Equal(4, _env.Turns.Prompts.Count); // the held one-shot and the cron retry
	}

	[Fact]
	public async Task TC_SCH_14_AFailedMergedDeliveryOfHeldItems_IsKept()
	{
		_env.Top.HeldSinceUtc = _env.Now;
		_env.OneShot();
		_env.Scheduler.AddOrMergeMailboxDelivery("top", "w1", "result one");
		_env.Turns.Next = ScheduleTestTurns.Error();

		Assert.True(_env.Scheduler.DeliverHeld("top"));
		await Waits.Until(() => _env.Rows.Count == 2 && _env.Rows.All(s => s.FailedAttempts == 1));

		Assert.All(_env.Rows, s => Assert.Equal(_env.Now.AddMinutes(1), s.RetryAtUtc));
		_env.Turns.Next = ScheduleTestTurns.Ok;
		_env.Clock.Advance(TimeSpan.FromMinutes(1));
		_env.Scheduler.Poll();
		Assert.Empty(_env.Rows);
		Assert.Contains(_env.Turns.Prompts.Skip(1), p => p.Contains("result one"));
		Assert.Contains(_env.Turns.Prompts.Skip(1), p => p.Contains("do the work"));
	}

	[Fact]
	public async Task TC_SCH_14_AFailedHeldDeliveryThroughTheQueue_IsPutBack()
	{
		using var env = new StopTestEnv();
		var node = env.Session("S");
		env.Process.OnLaunch = launch => launch.Released.TrySetException(new IOException("The pipe is being closed."));
		env.Hold(node);
		env.Delivery(node, "result of w1");

		Assert.True(env.Scheduler.DeliverHeld(node.NodeId));

		await Waits.Until(() => env.Settings.Settings.Schedules is [{ FailedAttempts: 1 }]);
		var row = Assert.Single(env.Settings.Settings.Schedules);
		Assert.EndsWith("result of w1", row.Prompt);
		Assert.Equal("The pipe is being closed.", row.LastError);
		Assert.NotNull(row.RetryAtUtc);
	}

	[Fact]
	public async Task TC_SCH_15_AResumedOneShotThatFails_IsPutBackAndRetried()
	{
		_env.OneShot();
		var record = Interrupted(StartAndLose());

		await Router().OnResumedTurnCompletedAsync(record, ScheduleTestTurns.Error("again"), CancellationToken.None);

		var row = Assert.Single(_env.Rows);
		Assert.Equal(("one", "do the work", 1, "again"), (row.ScheduleId, row.Prompt, row.FailedAttempts, row.LastError));
		_env.RunNext("one");
		Assert.StartsWith("[Retry] The run that was due ", _env.Turns.Prompts[^1]);
		Assert.Empty(_env.Rows);
	}

	[Fact]
	public async Task TC_SCH_15_AResumedDeliveryAndAResumedCronThatFail_AreRetried()
	{
		_env.Scheduler.AddOrMergeMailboxDelivery("top", "w1", "result one");
		var delivery = Interrupted(StartAndLose());
		await Router().OnResumedTurnCompletedAsync(delivery, ScheduleTestTurns.Error(), CancellationToken.None);

		var row = Assert.Single(_env.Rows);
		Assert.True(row.IsMailboxDelivery);
		Assert.Contains("result one", row.Prompt);
		_env.Scheduler.RemoveSchedule(row.ScheduleId);

		_env.Cron();
		var cron = Interrupted(StartAndLose());
		await Router().OnResumedTurnCompletedAsync(cron, ScheduleTestTurns.Error(), CancellationToken.None);

		var listed = Assert.Single(_env.Rows);
		Assert.Equal((1, _env.Now.AddMinutes(1)), (listed.FailedAttempts, listed.RetryAtUtc!.Value));
	}

	[Fact]
	public async Task TC_SCH_15_ARecordWrittenBeforeTheScheduleWasJournaled_BecomesAOneShotWithTheComposedPrompt()
	{
		var composed = $"{Constants.Agent.ScheduledTurnSystemPrefix} check\ndo the work";
		var record = Interrupted(new TurnOriginModel { Kind = TurnJournalKind.Schedule, ComposedPrompt = composed, Note = "check" });

		await Router().OnResumedTurnCompletedAsync(record, ScheduleTestTurns.Error(), CancellationToken.None);

		var row = Assert.Single(_env.Rows);
		Assert.Equal((ScheduleKind.At, "do the work", "check", 1), (row.Kind, row.Prompt, row.Note, row.FailedAttempts));
	}

	[Fact]
	public async Task TC_SCH_15_AResumedTurnThatSucceeds_LeavesNothingBehind()
	{
		_env.OneShot();
		var record = Interrupted(StartAndLose());

		await Router().OnResumedTurnCompletedAsync(record, ScheduleTestTurns.Ok, CancellationToken.None);

		Assert.Empty(_env.Rows);
		Assert.Empty(_env.Items());
	}

	[Fact]
	public void TC_SCH_15_ATurnThatFailsBecauseTheDaemonStops_IsLeftToTheRecovery()
	{
		_env.Turns.Handler = _ =>
		{
			_env.Journal.MarkAllStoppedByRestart();
			return Task.FromResult(ScheduleTestTurns.Error());
		};
		_env.OneShot();

		_env.Scheduler.Poll();

		Assert.Empty(_env.Rows);
		Assert.Empty(_env.Items());
	}
}
