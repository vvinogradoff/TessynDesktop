using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Services;
using TessynDesktop.Tests.Services.Turns;
using Xunit;

namespace TessynDesktop.Tests.Services;

/// <summary>TC.SCH.06 to 13 (FR.14.17): retries, alerts and what is not retried.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class ScheduleRetryTests : IDisposable
{
	private const string RetryStart = "[Retry] The run that was due ";

	private readonly ScheduleTestEnv _env = new();

	public void Dispose() => _env.Dispose();

	private ScheduleModel Row(string id = "one") => _env.Rows.Single(s => s.ScheduleId == id);

	private static string Composed(string note, string prompt) => $"{Constants.Agent.ScheduledTurnSystemPrefix} {note}\n{prompt}";

	private IEnumerable<ScheduledRunOutcome> Outcomes => _env.Ended.Select(e => e.Outcome);

	[Theory]
	[InlineData("error")]
	[InlineData("exception")]
	public void TC_SCH_06_AFailedOneShot_IsKeptAndRetried_AndTheThirdFailureRaisesOneAlert(string how)
	{
		if (how == "error")
			_env.Turns.Next = ScheduleTestTurns.Error("sign-in expired");
		else
			_env.Turns.Handler = _ => Task.FromException<TurnResultModel>(new InvalidOperationException("sign-in expired"));
		_env.OneShot();

		_env.Scheduler.Poll();

		Assert.Equal((1, _env.Now.AddMinutes(1), ScheduleRunResult.Failed, "sign-in expired"),
			(Row().FailedAttempts, Row().RetryAtUtc!.Value, Row().LastResult!.Value, Row().LastError));
		Assert.Empty(_env.Items());
		_env.RunNext("one");
		Assert.Empty(_env.Items());
		_env.RunNext("one");

		var alert = Assert.Single(_env.Items());
		Assert.Equal(AttentionKind.Alert, alert.Kind);
		Assert.Equal("Schedule \"check\" (one) keeps failing", alert.Title);
		Assert.Contains("sign-in expired", alert.Body);
		Assert.Contains("Next retry", alert.Body);
		Assert.Single(_env.Channels.Sent);
		Assert.Equal([ScheduledRunOutcome.Failed, ScheduledRunOutcome.Failed, ScheduledRunOutcome.Failed], Outcomes);
	}

	[Fact]
	public void TC_SCH_06_ARefusal_IsAlertedAtOnce_AndRetried()
	{
		_env.Turns.Next = new TurnResultModel(string.Empty, null, IsError: true, ErrorMessage: "profile is gone", Refused: true);
		_env.OneShot();

		_env.Scheduler.Poll();

		Assert.Contains("refused", Assert.Single(_env.Items()).Title);
		Assert.NotNull(Row().RetryAtUtc);
		Assert.DoesNotContain(_env.Rows, s => s.IsMailboxDelivery); // a top-level session has no supervisor
	}

	[Fact]
	public void TC_SCH_07_RetryTimes_EndAfter7Days_WithAFinalAlertHoldingTheFullPrompt()
	{
		var prompt = "do the work " + new string('x', 500);
		_env.Turns.Next = ScheduleTestTurns.Error();
		_env.OneShot(prompt: prompt);
		_env.Scheduler.Poll();

		var waits = new List<TimeSpan>();
		var started = _env.Now;
		while (_env.Rows.Count > 0)
		{
			waits.Add(Row().RetryAtUtc!.Value - _env.Now);
			_env.RunNext("one");
		}

		Assert.Equal([TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30)], waits.Take(3));
		var hourly = waits.Skip(3).TakeWhile(w => w == TimeSpan.FromHours(1)).Count();
		Assert.Equal(24, hourly);
		Assert.All(waits.Skip(3 + hourly), w => Assert.Equal(TimeSpan.FromHours(6), w));
		Assert.InRange(_env.Now - started, TimeSpan.FromDays(6.75), TimeSpan.FromDays(7));

		var final = Assert.Single(_env.Items());
		Assert.Contains("ended", final.Title);
		Assert.Contains(prompt, final.Body);
		Assert.Equal(ScheduledRunOutcome.GivenUp, _env.Ended[^1].Outcome);
		Assert.Equal(2, _env.Channels.Sent.Count); // the alert and the final one
	}

	[Fact]
	public void TC_SCH_08_MoreFailuresAddNothing_AndASuccessClosesTheAlertAndRemovesTheOneShot()
	{
		_env.Turns.Next = ScheduleTestTurns.Error();
		_env.OneShot();
		_env.Scheduler.Poll();
		for (var i = 0; i < 6; i++)
			_env.RunNext("one");

		Assert.Single(_env.Items());
		Assert.Single(_env.Channels.Sent);

		_env.Turns.Next = ScheduleTestTurns.Ok;
		_env.RunNext("one");

		Assert.Empty(_env.Rows);
		var item = Assert.Single(_env.Items());
		Assert.Equal(AttentionStatus.Resolved, item.Status);
		Assert.Contains("a later run succeeded at " + _env.Now.ToString("yyyy-MM-dd HH:mm"), item.ResolutionNote);
		Assert.Equal(ScheduledRunOutcome.Completed, _env.Ended[^1].Outcome);
	}

	[Fact]
	public void TC_SCH_09_TheRetriedPrompt_NamesTheDueTimeAndTheError_Once()
	{
		var due = _env.Now;
		_env.Turns.Next = ScheduleTestTurns.Error("pipe broke");
		_env.OneShot();
		_env.Scheduler.Poll();
		_env.RunNext("one");
		_env.RunNext("one");

		Assert.Equal(Composed("check", "do the work"), _env.Turns.Prompts[0]);
		foreach (var retry in _env.Turns.Prompts.Skip(1))
		{
			Assert.StartsWith(RetryStart, retry);
			Assert.Contains(due.ToString("yyyy-MM-dd HH:mm'Z'"), retry);
			Assert.Contains("pipe broke", retry);
			Assert.Contains("check what was already done", retry);
			Assert.Single(Regex.Matches(retry, Regex.Escape(RetryStart)));
			Assert.EndsWith(Composed("check", "do the work"), retry);
		}
		Assert.Equal("do the work", Row().Prompt);
	}

	[Fact]
	public async Task TC_SCH_10_AFailedDelivery_ComesBackWithAllBlocks_AndMergesWhatArrivedMeanwhile()
	{
		var turn = new TaskCompletionSource<TurnResultModel>();
		_env.Turns.Handler = _ => turn.Task;
		_env.Scheduler.AddOrMergeMailboxDelivery("top", "w1", "first");
		_env.Scheduler.AddOrMergeMailboxDelivery("top", "w2", "second");
		_env.Scheduler.Poll();
		Assert.Empty(_env.Rows);
		_env.Scheduler.AddOrMergeMailboxDelivery("top", "w3", "third"); // arrives while the delivery runs
		_env.Turns.Handler = null;

		turn.SetResult(ScheduleTestTurns.Error());
		await Waits.Until(() => _env.Rows.Count == 1 && _env.Rows[0].FailedAttempts == 1);

		var row = Assert.Single(_env.Rows);
		Assert.Matches("(?s)first.*second.*third", row.Prompt);
		Assert.Equal("Worker results (3): w1, w2, w3", row.Note);
		var retryAt = row.RetryAtUtc;

		_env.Scheduler.AddOrMergeMailboxDelivery("top", "w4", "fourth");
		Assert.Equal(retryAt, Assert.Single(_env.Rows).RetryAtUtc);
		_env.Scheduler.Poll();
		Assert.Single(_env.Turns.Prompts); // waits for its retry time

		_env.RunNext(row.ScheduleId);

		Assert.StartsWith(RetryStart, _env.Turns.Prompts[^1]);
		Assert.Matches("(?s)first.*second.*third.*fourth", _env.Turns.Prompts[^1]);
		Assert.Empty(_env.Rows);
		Assert.Equal((true, ScheduledRunOutcome.Completed), (_env.Ended[^1].IsMailboxDelivery, _env.Ended[^1].Outcome));
	}

	[Theory]
	[InlineData(TurnStopReason.Stopped)]
	[InlineData(TurnStopReason.Removed)]
	public void TC_SCH_11_AStop_PlansNoRetry_AndRaisesNothing(TurnStopReason reason)
	{
		_env.Turns.Next = new TurnResultModel(string.Empty, null, IsError: true, ErrorMessage: "Cancelled", Stopped: new TurnStopModel(reason));
		_env.OneShot();

		_env.Scheduler.Poll();

		Assert.Empty(_env.Rows);
		Assert.Empty(_env.Items());
		Assert.Empty(_env.Channels.Sent);
		Assert.Equal([ScheduledRunOutcome.Stopped], Outcomes);
	}

	[Fact]
	public async Task TC_SCH_11_TheTimeLimit_IsAlertedAtOnce_AndNotRetried()
	{
		_env.Turns.Handler = async ct =>
		{
			var cancelled = new TaskCompletionSource();
			using var registration = ct.Register(() => cancelled.SetResult());
			await cancelled.Task;
			return ScheduleTestTurns.Error("Cancelled");
		};
		_env.OneShot();
		_env.Scheduler.Poll();

		_env.Clock.Advance(TimeSpan.FromMilliseconds(Constants.Agent.ScheduledTurnTimeoutMs));
		await Waits.Until(() => _env.Items().Count == 1);

		Assert.Empty(_env.Rows);
		Assert.Contains("do the work", _env.Items()[0].Body);
		Assert.Contains("time limit", _env.Items()[0].Body);
		await Waits.Until(() => _env.Ended.Count == 1);
		Assert.Equal([ScheduledRunOutcome.TimedOut], Outcomes);
	}

	[Fact]
	public void TC_SCH_12_ACronRetry_ComesBeforeTheNextRegularRun_AndDoesNotCount()
	{
		_env.Turns.Next = ScheduleTestTurns.Error();
		_env.Cron("0 * * * *");
		_env.Scheduler.Poll();
		var next = Row("cron").FireAtUtc;

		Assert.Equal(_env.Now.AddMinutes(1), Row("cron").RetryAtUtc);
		_env.Turns.Next = ScheduleTestTurns.Ok;
		_env.RunNext("cron");

		Assert.Equal((1, next, (DateTimeOffset?)null, 0), (Row("cron").FireCount, Row("cron").FireAtUtc, Row("cron").RetryAtUtc, Row("cron").FailedAttempts));
		Assert.Equal(2, _env.Turns.Prompts.Count);
		Assert.StartsWith(RetryStart, _env.Turns.Prompts[1]);
	}

	[Fact]
	public void TC_SCH_12_ARegularRunThatComesFirst_ReplacesTheRetry_AndCountsAsTheNextAttempt()
	{
		_env.Turns.Next = ScheduleTestTurns.Error();
		_env.Cron("*/2 * * * *");
		_env.Scheduler.Poll();
		_env.RunNext("cron"); // the 1-minute retry
		Assert.True(Row("cron").RetryAtUtc > Row("cron").FireAtUtc);

		_env.RunNext("cron"); // the regular run comes first

		Assert.Equal((2, 3), (Row("cron").FireCount, Row("cron").FailedAttempts));
		Assert.Single(_env.Items());
	}

	[Fact]
	public async Task TC_SCH_12_ACronCancelledWhileItRuns_StaysCancelled()
	{
		var turn = new TaskCompletionSource<TurnResultModel>();
		_env.Turns.Handler = _ => turn.Task;
		_env.Cron();
		_env.Scheduler.Poll();
		Assert.True(_env.Scheduler.RemoveSchedule("cron"));

		turn.SetResult(ScheduleTestTurns.Error());
		await Task.Delay(100);

		Assert.Empty(_env.Rows);
		Assert.Empty(_env.Items());
	}

	[Fact]
	public async Task TC_SCH_12_ALateFailureOfAnOlderRun_DoesNotOverwriteANewerOne()
	{
		var older = new TaskCompletionSource<TurnResultModel>();
		_env.Turns.Handler = _ => older.Task;
		_env.Cron("*/5 * * * *");
		_env.Scheduler.Poll();
		_env.Turns.Handler = null;
		_env.RunNext("cron"); // a newer run, which succeeds
		var ran = Row("cron").LastRunUtc;

		older.SetResult(ScheduleTestTurns.Error());
		await Task.Delay(100);

		Assert.Equal((ScheduleRunResult.Ok, ran, 0, (DateTimeOffset?)null),
			(Row("cron").LastResult!.Value, Row("cron").LastRunUtc, Row("cron").FailedAttempts, Row("cron").RetryAtUtc));
	}

	[Fact]
	public async Task TC_SCH_13_AWaitingRetry_SurvivesARestart_AndSkipDoesNotDropIt()
	{
		_env.Turns.Next = ScheduleTestTurns.Error();
		_env.Add(new ScheduleModel { ScheduleId = "one", TargetNodeId = "top", Kind = ScheduleKind.At, FireAtUtc = _env.Now, Prompt = "p", MissedFirePolicy = MissedFirePolicy.Skip });
		_env.Scheduler.Poll();
		_env.Clock.Advance(TimeSpan.FromHours(1)); // the retry is long due when the daemon is back
		_env.Turns.Next = ScheduleTestTurns.Ok;

		_env.Restart().Start();

		await Waits.Until(() => _env.Turns.Prompts.Count == 2);
		Assert.StartsWith(RetryStart, _env.Turns.Prompts[1]);
		await Waits.Until(() => _env.Rows.Count == 0);
	}
}
