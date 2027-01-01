using System;

namespace TessynDesktop.Models;

/// <summary>
/// A persisted schedule entry. Stored in <c>AppSettingsModel.Schedules</c>.
/// The scheduler re-arms timers from these on startup.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class ScheduleModel
{
	/// <summary>Unique identifier for this schedule (used by <c>cancel_schedule</c>).</summary>
	public required string ScheduleId { get; init; }

	/// <summary>NodeId of the target session (FR.14.2). Never null — uses the caller's NodeId for self-wake.</summary>
	public required string TargetNodeId { get; init; }

	/// <summary>Prompt to send when the schedule fires.</summary>
	public string Prompt { get; set; } = string.Empty;

	/// <summary>Human-readable note shown in <c>list_schedules</c> and the session SYSTEM message.</summary>
	public string Note { get; set; } = string.Empty;

	public ScheduleKind Kind { get; init; }

	/// <summary>UTC time to fire (used by <see cref="ScheduleKind.Delay"/> and <see cref="ScheduleKind.At"/>).</summary>
	public DateTimeOffset? FireAtUtc { get; set; }

	/// <summary>Cron expression (used by <see cref="ScheduleKind.Cron"/>).</summary>
	public string? CronExpression { get; set; }

	public MissedFirePolicy MissedFirePolicy { get; set; } = MissedFirePolicy.FireOnce;

	/// <summary>Total number of times this schedule has fired.</summary>
	public int FireCount { get; set; }

	/// <summary>Maximum number of times a cron schedule fires before auto-cancellation (0 = unlimited).</summary>
	public int MaxFires { get; set; }

	/// <summary>
	/// True when the caller set <see cref="MaxFires"/> (FR.14.16): only then does the limit end the schedule. Rows stored before this field carry the old default of 100,
	/// which counts as a review mark.
	/// </summary>
	public bool IsExplicitLimit { get; set; }

	/// <summary>The schedule has had its last run (explicit limit, unusable expression) and stays only for the retry of that run.</summary>
	public bool IsEnded { get; set; }

	/// <summary>When the failed run is tried again (FR.14.17); null when no retry is waiting.</summary>
	public DateTimeOffset? RetryAtUtc { get; set; }

	/// <summary>When the latest failed run was due; named by the retried prompt.</summary>
	public DateTimeOffset? RetryDueUtc { get; set; }

	/// <summary>Failed attempts in a row.</summary>
	public int FailedAttempts { get; set; }

	/// <summary>When the first of these failed attempts ended.</summary>
	public DateTimeOffset? FirstFailureUtc { get; set; }

	/// <summary>The failure alert of the current series was raised: further failures don't notify again.</summary>
	public bool IsFailureAlertRaised { get; set; }

	/// <summary>Retrying the current series ended, 7 days after its first failure.</summary>
	public bool IsRetryingEnded { get; set; }

	/// <summary>When the last finished run was started.</summary>
	public DateTimeOffset? LastRunUtc { get; set; }

	/// <summary>How the last finished run ended (FR.14.19); null when no run has finished since this was recorded.</summary>
	public ScheduleRunResult? LastResult { get; set; }

	/// <summary>The error of the last run, cut to <see cref="Constants.Schedules.ErrorMaxChars"/>.</summary>
	public string? LastError { get; set; }

	/// <summary>When this schedule is next due: the retry or the regular run, whichever is first. Null = never.</summary>
	public DateTimeOffset? NextDueUtc()
	{
		if (Kind != ScheduleKind.Cron)
			return RetryAtUtc ?? FireAtUtc;
		if (RetryAtUtc == null)
			return FireAtUtc;
		return FireAtUtc is { } regular && regular < RetryAtUtc ? regular : RetryAtUtc;
	}

	/// <summary>A snapshot, for the turn journal.</summary>
	public ScheduleModel Copy() => (ScheduleModel)MemberwiseClone();

	/// <summary>
	/// True for a Mailbox Delivery (FR.15.3, FR.15.12): the delay-0 schedule that hands async worker results to
	/// their supervisor. Such a schedule is merged into while pending and held while its target is busy.
	/// </summary>
	public bool IsMailboxDelivery { get; set; }

	/// <summary>The profile the user picked when the send was scheduled (A14, FR.12.27): <c>"default"</c> or a stored profile id; null = none picked, the session's own resolution applies. Absent in schedules stored before this field existed.</summary>
	public string? ProfileId { get; set; }

	/// <summary>The model picked when the send was scheduled (<c>"default"</c> = no --model flag); null = none picked.</summary>
	public string? ModelId { get; set; }

	/// <summary>The effort picked when the send was scheduled (<c>"default"</c> = no --effort flag); null = none picked.</summary>
	public string? Effort { get; set; }
}
