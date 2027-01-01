using System;

namespace TessynDesktop.Services;

/// <summary>The shortest interval of a new cron schedule (<see cref="Constants.ScheduleApi.MinCronIntervalMinutes"/>, FR.14.16), shared by the schedule API and <c>schedule_wake</c>.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class CronIntervalRule
{
	/// <summary>True when one of the first fire gaps of <paramref name="cron"/> is below the minimum. Throws <see cref="ArgumentException"/> for an invalid expression.</summary>
	public bool IsTooFrequent(string cron, DateTimeOffset now)
	{
		var at = now;
		for (var i = 0; i <= Constants.ScheduleApi.CronGapsChecked; i++)
		{
			var next = CronHelper.TryGetNextOccurrence(cron, at);
			if (next == null)
				return false;   // valid but never matches: parked, as the scheduler does
			if (i > 0 && next.Value - at < TimeSpan.FromMinutes(Constants.ScheduleApi.MinCronIntervalMinutes))
				return true;
			at = next.Value;
		}

		return false;
	}
}
