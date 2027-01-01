# UC.SCH.01 — Schedules and deliveries are never lost silently

Related requirements: FR.14.15 to FR.14.19, FR.15.5. Issue: [ISSUE.022](/docs/issues/ISSUE.022.schedules-and-deliveries-lost-silently.md). Test cases: [TC.SCH.01](/docs/testcases/TC.SCH.01-Schedules-Never-Lost.md).

## UC.SCH.01 — A watcher runs for months
**Actor:** the Architect. **Precondition:** a session created a repeating schedule.
**Main flow:** 1. The schedule runs for the 100th time. 2. A Focus ask in the session's top-level session says so and asks whether to keep it. The schedule carries on. 3. The Architect answers *Keep it*, and nothing changes. 4. The same question comes at 1,000 and at 10,000 runs.
**Alternative flows:** **A1** — The Architect doesn't answer: the schedule carries on. **A2** — The Architect answers *Stop it*: the session cancels the schedule. **A3** — The schedule was created through the API with its own limit: it ends there, and an alert says so. **A4** — The schedule was stored before this change with the old limit of 100: as the main flow.
**Covers:** FR.14.15, FR.14.16, FR.15.5.

## UC.SCH.02 — A scheduled run or a delivery fails
**Actor:** the Architect. **Precondition:** a schedule or a Mailbox Delivery is due.
**Main flow:** 1. Its turn ends in an error. 2. It is tried again after 1 minute, told what went wrong and asked to check what was already done. 3. The turn succeeds. Nobody is bothered.
**Alternative flows:** **A1** — It fails three times in a row: one Focus alert names the schedule and the error, and retrying goes on. A later success closes the alert. **A2** — The turn is refused (its profile is gone): the alert comes at once. **A3** — It still fails after 7 days: the alert is replaced by a final one with the full prompt. **A4** — The User stops the turn: no retry, no alert. **A5** — The turn reaches the 1-hour limit: an alert at once, no retry. **A6** — The daemon restarts while a retry waits: the retry still runs. **A7** — A worker result arrives while a failed delivery waits: both are delivered together.
**Covers:** FR.14.15, FR.14.17.

## UC.SCH.03 — Delete a session that has schedules
**Actor:** the User. **Precondition:** the session has schedules.
**Main flow:** 1. The User deletes the session. 2. The confirmation lists the schedules (note, next run) and says they are removed too. 3. The User confirms: the session and its schedules are gone.
**Alternative flows:** **A1** — The User cancels: nothing changes. **A2** — A schedule's session is missing for another reason: within a minute the schedule is removed, and a desktop and Telegram notification describes it.
**Covers:** FR.14.18.

## UC.SCH.04 — A session checks its own watchers
**Actor:** an agent session. **Main flow:** 1. It calls `list_schedules`. 2. Each row shows the next run or retry, the runs so far, the limit, the last result, and whether the session is on hold.
**Alternative flow:** **A1** — It asks for a cron that runs more often than every 2 minutes: refused, with the reason.
**Covers:** FR.14.16, FR.14.19.
