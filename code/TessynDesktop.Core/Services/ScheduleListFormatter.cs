using System;
using System.Collections.Generic;
using System.Globalization;
using TessynDesktop.Models;

namespace TessynDesktop.Services;

/// <summary>One row of <c>list_schedules</c>: what the schedule is, when it runs next and how it did (FR.14.19).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class ScheduleListFormatter
{
	public string Format(ScheduleModel schedule, bool isOnHold)
	{
		var when = schedule.Kind == ScheduleKind.Cron ? schedule.CronExpression : Time(schedule.FireAtUtc);
		var head = $"[{schedule.ScheduleId}] {schedule.Kind} {when} → {schedule.TargetNodeId}" +
		           (string.IsNullOrEmpty(schedule.Note) ? "" : $" ({schedule.Note})");

		var parts = new List<string> { head, Next(schedule), Runs(schedule), Last(schedule) };
		if (isOnHold)
			parts.Add("on hold");
		return string.Join(" | ", parts);
	}

	private static string Next(ScheduleModel schedule)
	{
		var next = schedule.NextDueUtc();
		if (next == null)
			return "no next run";
		return next == schedule.RetryAtUtc
			? $"next retry {Time(next)} (attempt {schedule.FailedAttempts + 1})"
			: $"next {Time(next)}";
	}

	private static string Runs(ScheduleModel schedule) =>
		$"{schedule.FireCount} runs, " + (schedule.IsExplicitLimit ? $"limit {schedule.MaxFires}" : "no limit");

	private static string Last(ScheduleModel schedule) => schedule.LastResult switch
	{
		ScheduleRunResult.Ok     => $"last {Time(schedule.LastRunUtc)} ok",
		ScheduleRunResult.Failed => $"last {Time(schedule.LastRunUtc)} failed: {schedule.LastError}",
		_                        => "last result not recorded",
	};

	private static string Time(DateTimeOffset? at) =>
		at?.UtcDateTime.ToString(Constants.Schedules.DisplayTimeFormat, CultureInfo.InvariantCulture) ?? "never";
}
