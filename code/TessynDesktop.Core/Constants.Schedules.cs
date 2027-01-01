namespace TessynDesktop;

public static partial class Constants
{
	/// <summary>Constants of retries, alerts and reviews of schedules (FR.14.15 to FR.14.19).</summary>
	/// <remarks>Created by Claude</remarks>
	public static class Schedules
	{
		// ── Retry times ──
		/// <summary>The waits after the first, second and third failure in a row, in minutes.</summary>
		public static readonly int[] FirstRetryMinutes = [1, 5, 30];
		public const int HourlyRetryHours = 1;
		public const int SlowRetryHours = 6;
		public const int HourlyRetryWindowHours = 24;
		public const int RetryLimitDays = 7;
		public const int FailuresBeforeAlert = 3;

		// ── Review marks ──
		/// <summary>The runs at which a repeating schedule without an explicit limit asks whether to keep it.</summary>
		public static readonly int[] ReviewMarks = [Agent.MaxTurnsPerLoop, 1_000, 10_000];

		// ── Lengths ──
		public const int ErrorMaxChars = 200;
		public const int PromptStartChars = 200;
		public const int TitleNoteChars = 80;
		public const string DisplayTimeFormat = "yyyy-MM-dd HH:mm'Z'";

		// ── Focus item keys, per schedule id ──
		public const string FailureKeyFormat = "schedule-failed-{0}";
		public const string TimeoutKeyFormat = "schedule-timeout-{0}";
		public const string ReviewKeyFormat = "schedule-review-{0}";
		public const string LimitKeyFormat = "schedule-limit-{0}";
		public const string CronKeyFormat = "schedule-cron-{0}";

		// ── Texts ──
		public const string RetryPromptLineFormat =
			"[Retry] The run that was due {0} failed: {1} A failed turn may have done part of its work: check what was already done before redoing anything.";
		public const string UnknownError = "no error text";

		public const string KeepOption = "Keep it";
		public const string StopOption = "Stop it";
		public const string ReviewTitleFormat = "Keep schedule {0}?";
		public const string ReviewBodyFormat = "This schedule has run {0} times. Keep it?\n{1}\nIt carries on meanwhile; no answer means it stays. To stop it: cancel_schedule {2}.";

		public const string FailureTitleFormat = "Schedule {0} keeps failing";
		public const string RefusedTitleFormat = "Schedule {0} was refused";
		public const string FailureBodyFormat = "{0}\nFailed attempts: {1}. Last error: {2}\nNext retry: {3}. cancel_schedule {4} ends it.";
		public const string GivenUpTitleFormat = "Retrying schedule {0} ended";
		public const string GivenUpBodyFormat = "{0}\nIt kept failing for {1} days ({2} attempts), so it is no longer retried. Last error: {3}\n{4}\nFull prompt:\n{5}";
		public const string GivenUpRemovedLine = "The schedule is removed; its work was not done.";
		public const string GivenUpRepeatingLine = "The schedule stays and its regular runs continue.";
		public const string TimeoutTitleFormat = "Schedule {0} ran out of time";
		public const string TimeoutBodyFormat = "{0}\nIts turn was stopped at the time limit of {1} minutes and is not retried; it may have done part of its work.\nFull prompt:\n{2}";
		public const string LimitTitleFormat = "Schedule {0} ended";
		public const string LimitBodyFormat = "{0}\nIt ran its last time: {1} of {1} runs. It is removed.";
		public const string UnusableCronTitleFormat = "Schedule {0} can no longer run";
		public const string InvalidCronBodyFormat = "{0}\nIts cron expression cannot be evaluated, so the schedule is removed.\nFull prompt:\n{1}";
		public const string ParkedCronBodyFormat = "{0}\nIts cron expression never matches again, so it will not run. cancel_schedule {1} removes it.\nFull prompt:\n{2}";

		public const string CronDescriptionFormat = "Schedule [{0}] (note: {1}), cron '{2}'.";
		public const string OneShotDescriptionFormat = "Schedule [{0}] (note: {1}), one-shot due {2}.";
		public const string DeliveryDescriptionFormat = "Delivery [{0}] (note: {1}), due {2}.";
		public const string NoNote = "none";
		public const string TitleNameFormat = "\"{0}\" ({1})";

		public const string RecoveredNote = "Closed: a later run succeeded at {0}.";
		public const string StoppedNote = "Closed: the run was stopped.";
		public const string ReplacedNote = "Closed: the schedule is no longer retried.";
		public const string CancelledNote = "Closed: the schedule was cancelled.";

		public const string OrphanTitle = "Schedules removed: their session is gone";
		public const string OrphanLineFormat = "[{0}] note: {1} | next run {2} | prompt: {3}";
	}
}
