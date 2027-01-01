using System;

namespace TessynDesktop.Models.Remote;

/// <summary>A schedule that would be removed with its session, as <c>tree.deleteNode</c> lists it (FR.14.18).</summary>
/// <param name="Note">The human note; may be empty.</param>
/// <param name="Kind">Delay, at or cron.</param>
/// <param name="NextRunUtc">The next run, or the retry of a failed run when that comes first; null for a cron schedule that never matches.</param>
/// <param name="Cron">The cron expression of a cron schedule.</param>
/// <remarks>Created by Claude</remarks>
public sealed record TreeDeleteScheduleDto(string Note, ScheduleKindDto Kind, DateTimeOffset? NextRunUtc, string? Cron);
