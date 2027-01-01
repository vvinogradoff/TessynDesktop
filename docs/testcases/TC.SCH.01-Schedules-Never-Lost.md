# TC.SCH.01 — Schedules and deliveries are never lost silently

Related requirements: FR.14.15 to FR.14.19, FR.15.5. Use cases: [UC.SCH.01](/docs/usecases/UC.SCH.01-Schedules-Never-Lost.md).

**Legend.** Core = daemon unit and integration tests (`code/TessynDesktop.Tests`) with a fake clock and a fake turn service. WPF = the client's own tests. E2E = end to end.

| TC | Title | Kind | UC | FR |
|---|---|---|---|---|
| TC.SCH.01 | The 100th run of a repeating schedule raises one ask and the schedule re-arms; runs 101 to 999 raise nothing; 1,000 and 10,000 ask again | Core | UC.SCH.01 | FR.14.16 |
| TC.SCH.02 | A row stored before the change (limit 100, no marker for an explicit limit) does not end at 100 and keeps its count | Core | UC.SCH.01 | FR.14.16 |
| TC.SCH.03 | An explicit `maxFires` ends the schedule at that run and raises an alert, also when it is 100, and also after a restart | Core | UC.SCH.01 | FR.14.16 |
| TC.SCH.04 | For a worker's schedule, the Focus item is in its top-level supervisor | Core | UC.SCH.01 | FR.14.15 |
| TC.SCH.05 | An unusable cron expression, and one that never matches again, raise an alert | Core | UC.SCH.01 | FR.14.15 |
| TC.SCH.06 | An error result, an exception and a refusal each keep a one-shot schedule and plan a retry; the third failure raises one alert, a refusal raises it at once | Core | UC.SCH.02 | FR.14.17 |
| TC.SCH.07 | Retry times: 1, 5 and 30 minutes, hourly for a day, every 6 hours, end after 7 days; the final alert holds the full prompt | Core | UC.SCH.02 | FR.14.17 |
| TC.SCH.08 | More failures after the alert add no second item and no second notification; a success closes the alert and removes the one-shot | Core | UC.SCH.02 | FR.14.17 |
| TC.SCH.09 | The retried prompt names the due time, the error and the request to check first; a third attempt does not repeat the line of the second | Core | UC.SCH.02 | FR.14.17 |
| TC.SCH.10 | A failed delivery is delivered again with all its blocks, and a result that arrives meanwhile merges into it | Core | UC.SCH.02 | FR.14.17 |
| TC.SCH.11 | A Stop plans no retry and raises no alert; the 1-hour limit raises an alert and plans no retry | Core | UC.SCH.02 | FR.14.17 |
| TC.SCH.12 | Repeating schedule: a retry before the next regular run is taken, and does not count as a run; a regular run that comes first replaces the retry | Core | UC.SCH.02 | FR.14.17 |
| TC.SCH.13 | A waiting retry survives a restart, and a missed-fire policy of `skip` does not drop it | Core | UC.SCH.02 | FR.14.17 |
| TC.SCH.14 | A session on hold: a waiting retry does not run until the hold is released, and a failed merged delivery of held items is kept | Core | UC.SCH.02 | FR.14.17 |
| TC.SCH.15 | A schedule or delivery turn resumed after a restart (FR.36) that fails is put back and retried | Core | UC.SCH.02 | FR.14.17 |
| TC.SCH.16 | A session's streaming process dies as the scheduled turn is written to it: the retry runs in a new process and succeeds | Core | UC.SCH.02 | FR.14.17 |
| TC.SCH.17 | Deleting a session with schedules is blocked with the list of them; with `force` the session and its schedules are removed | Core | UC.SCH.03 | FR.14.18 |
| TC.SCH.18 | The confirmation lists the schedules; Cancel changes nothing | WPF | UC.SCH.03 | FR.14.18 |
| TC.SCH.19 | A schedule without a session is removed within a minute, long before it is due, with one notification | Core | UC.SCH.03 | FR.14.18 |
| TC.SCH.20 | `list_schedules`: every state of FR.14.19, including a row that hasn't run since the change, a waiting retry and a session on hold | Core | UC.SCH.04 | FR.14.19 |
| TC.SCH.21 | `schedule_wake` refuses `* * * * *` and accepts `*/2 * * * *` | Core | UC.SCH.04 | FR.14.16 |
| TC.SCH.22 | End to end: delete a session with a schedule in the WPF client, see it listed, confirm, and both are gone | E2E (WPF) | UC.SCH.03 | FR.14.18 |

## FR → TC coverage
| FR | Test cases |
|---|---|
| FR.14.15 | TC.SCH.04, 05 |
| FR.14.16, FR.15.5 | TC.SCH.01–03, 21 |
| FR.14.17 | TC.SCH.06–16 |
| FR.14.18 | TC.SCH.17–19, 22 |
| FR.14.19 | TC.SCH.20 |
