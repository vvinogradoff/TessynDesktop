# ISSUE.022: Schedules end and scheduled runs are lost without anyone being told

**Status:** Requirements approved 2027-01-01 (Focus A1 of "Schedules vanish without notice"). Fixed on `fix/issue022-silent-schedules`, merged to `master` 2027-01-01; in effect once that build is installed.
**Affects:** every schedule (`schedule_wake`, Send later, `schedules.add`) and every Mailbox Delivery (worker results, elevated-run outcomes).
**Requirements:** FR.14.15 to FR.14.19, which amend FR.14.4, FR.14.6, FR.14.13 and FR.15.5.

## Symptom

A watcher stops, or a planned piece of work never happens, and nothing says so. "It stopped" looks the same as "it found nothing".

## Evidence

Times are UTC. Source: `%AppData%\TessynDesktop\logs`, 15 December 2026 to 1 January 2027 unless stated.

| When | Schedule | What was lost |
|---|---|---|
| 2026-11-24 05:07 | `ba6c1ad6`, hourly | The watcher ended at run 100. Noticed 5 weeks later. |
| 2026-12-15 00:37 | `08033cd9`, every 4 hours | The same. Noticed 2 weeks later. The log shows the last fire and no "re-armed" line after it. |
| 2026-12-18 08:05 | `c373d358`, delivery | 3 worker results for one supervisor: "The pipe is being closed". |
| 2026-12-21 00:26 | `74d15bc8`, delivery | 1 worker result, same error. |
| 2026-12-27 04:00 | `b0140fc7`, one-shot | Approved work. The sign-in had expired; the log has no warning at all. Picked up on 31 December. |
| 2026-12-28 10:41 | `dc21ab38`, delivery | 1 worker result, "The pipe is being closed". |
| 2026-12-28 16:07 | `1af49170`, one-shot | A wake, same error. |
| 2026-12-31 06:23 | `32e70bbd`, delivery | A delivery of 27 worker results: "Streaming process exited before this turn completed", 10 minutes into the turn. |
| 2027-01-01 01:00 | `19c1af1a`, one-shot | The daily check of the session HSE-668, "The pipe is being closed". The check schedules its own successor, so the chain stopped. |

The table shows what failed at the time. Whether a supervisor recovered later by reading its transcript was only checked for the last row (not recovered when this was written). Runs that ended in an error *result*, like `b0140fc7`, leave no log line, so there may be more of them.

## Root causes

Line numbers: `code/TessynDesktop.Core/` at c7347043.

1. **The run limit removes the schedule.** Every repeating schedule gets `MaxFires` = `Constants.Agent.MaxTurnsPerLoop` = 100 (`Services/AgentMcpServer.cs:683`, `Services/ScheduleApiService.cs:82`). At run 100 `SchedulerService.FireScheduleAsync` removes the row and says nothing (`Services/SchedulerService.cs:604`).
2. **A failed run is forgotten.** The row is removed before the turn runs. Afterwards:
   - an exception is only logged;
   - an error result (`TurnResultModel.IsError`) is not even logged;
   - a refusal is told to a supervisor, and a top-level session has none.
   - The turn journal (FR.36) does not help, because an error is a normal end and deletes the record.
3. **The streaming process can die between the check and the write.** A scheduled turn goes into the live streaming process when there is one (FR.19.13). When that process is ending, the turn fails with a broken pipe. All six exceptions in the table come from this. A second attempt would start a new process.
4. **A deleted session's schedules stay behind** and are dropped when they fall due, with a log warning (`Services/SchedulerService.cs:583`). Seen in the code. None is waiting today: all 21 stored schedules have a live session.
5. **Two smaller silent ends in the same file:** a cron expression that can no longer be evaluated is removed, and one that never matches again is parked. Both only write a log line.

## Fix

See FR.14.15 to FR.14.19.

## Schedules that exist today

All four repeating schedules carry the limit of 100 in their stored row. The fix treats that stored default as a review mark (FR.14.16), so no row has to be edited.

| Schedule | Runs so far (2027-01-01) | Would end without the fix |
|---|---|---|
| `be4530ff`, daily | 44 | 2027-02-26 |
| `269df788`, weekly | 0 | after about 2 years |
| `be3eb8c3`, hourly | 0 | 2027-01-05 06:07 |
| `557c6a06`, every 4 hours | 0 | 2027-01-17 16:37 |
