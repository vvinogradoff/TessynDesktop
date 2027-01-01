> Area file of the requirements (index: [README](README.md); old IDs and where they went: [ID-MAP](ID-MAP.md)). The text below is the unchanged existing text of this area; the batch of 2026-11-17 is at the end.

### FR.14 — Scheduled Turns

The application allows any session to schedule a future turn against itself or another session, enabling "get back to me in 30 minutes" and "check this job every hour" workflows.

**FR.14.1 — In-process MCP server:** The application hosts an HTTP MCP server bound to `127.0.0.1` (loopback only). The port is persisted in `appsettings.json` (`AgentMcpPort`); 0 means a free port is chosen at startup. The server implements the MCP JSON-RPC 2.0 protocol and is started when the application launches (if `AgentToolsEnabled` is true in `appsettings.json`).

**FR.14.2 — Per-node identity:** Each Session node has a stable `NodeId` (GUID, never changes even after session detach/compact) and a `AgentToken` (random secret, regenerated only on explicit user action). Both are persisted in `appsettings.json` and backfilled for existing sessions on first load. `NodeId` is the durable handle used by all scheduling and orchestration tools.

**FR.14.3 — Agent tool injection:** When `AgentToolsEnabled` is true, every `claude` process spawn (user turns, scheduled turns, orchestrated turns) passes `--mcp-config <per-node-path>`. The config file points to the in-process MCP server with the node's `AgentToken` in the `X-CMX-Token` request header. The MCP server maps the token to the calling node, enabling self-referential scheduling.

**FR.14.4 — Scheduling tools:**
| Tool | Required args | Optional args | Effect |
|---|---|---|---|
| `schedule_wake` | `when` (object: `inSeconds`, `at`, or `cron`) | `prompt`, `note`, `target` (nodeId) | Create a schedule. When `target` is omitted, targets the caller's own node (self-wake). |
| `list_schedules` | — | `all` (bool) | Returns the caller's schedules (or all app schedules when `all=true`). |
| `cancel_schedule` | `scheduleId` | — | Removes a schedule. |

**FR.14.5 — Self-wake identity guarantee:** When `schedule_wake` is called without a `target`, the scheduled turn is always fired against the **same** session (same `NodeId`, resumed via its current `ClaudeSessionId`). A new session node is never created.

**FR.14.6 — Schedule kinds:**
- **Delay**: fire once after N seconds from now (`when.inSeconds`)
- **At**: fire once at a specific UTC datetime (`when.at`)
- **Cron**: fire repeatedly on a cron expression (`when.cron`)

**FR.14.7 — Missed fire policy:** If the application is closed when a schedule is due, on next launch the application fires the schedule once (default policy: `FireOnce`). The per-schedule policy is configurable.

**FR.14.8 — Schedule persistence:** Schedules are stored as a `List<ScheduleModel>` in `appsettings.json`. The scheduler re-arms timers from persisted schedules on startup.

**FR.14.9 — Per-node turn serialization:** At most one turn may run concurrently per `NodeId`. If a live user-initiated turn and a scheduled turn would overlap, the scheduled turn waits for the lock to be released. Exception: a Mailbox Delivery stays pending while its target session is busy instead of waiting on the lock, so results that keep arriving can be merged into it (FR.15.12).

**FR.14.10 — Scheduled turn visibility:** A scheduled turn's prompt is appended to the session file as a `USER` entry, and the response as an `ASSISTANT` entry. A `SYSTEM` entry `[Scheduled: <note>]` is prepended to the prompt so the trigger is visible in the session view. The session file watcher (`FR.3.1`, `SessionViewModel`) picks up the new entries and updates the output panel for any session that is currently open.

**FR.14.11 — Native scheduling redirect:** When `AgentToolsEnabled` is true **and** the session is in One-shot Mode (FR.19), the hidden instruction block (FR.11.2, FR.11.10) includes a directive redirecting Claude away from the CLI's built-in scheduling tools (`ScheduleWakeup`, `CronCreate`, `CronList`, `CronDelete`) toward the TessynDesktop MCP scheduling tools (`mcp__cmx__schedule_wake`, `mcp__cmx__list_schedules`, `mcp__cmx__cancel_schedule`). **Rationale:** in One-shot Mode the `claude` process is terminated after each turn, so schedules registered via the CLI's built-in tools live only within that process's lifetime and are silently lost. The MCP-served scheduling tools delegate to the host-side `SchedulerService`, which persists schedules to `appsettings.json` and re-arms them on app startup (FR.14.7, FR.14.8). When `AgentToolsEnabled` is false, or when the session is in Streaming Session Mode (FR.19.10), the redirect line is omitted. As of **FR.19.11**, One-shot Mode spawns also pass `--disallowed-tools` for the same four native tools when `AgentToolsEnabled` is true, making the redirect an enforced block rather than an advisory instruction.

**FR.14.12 — UI-initiated delayed send:** Right-clicking the Send button (SessionView) opens a "Schedule Send" popup prompting for a delay amount and unit (Minutes / Hours / Days) instead of sending the composed message immediately. Confirming registers a **Delay**-kind self-wake schedule (FR.14.5, FR.14.6) targeting the session's own `NodeId`, using the identical scheduling engine exposed to agents as the `schedule_wake` MCP tool (`ISchedulerService`/`IDaemonClient.AddSchedule`) — the eventual turn is fired by the same `SchedulerService.FireScheduleAsync` → `SessionTurnService.RunTurnAsync` path used for any other scheduled turn (FR.14.9, FR.14.10), so instruction-block building, context preamble, and cross-profile session adoption all apply unchanged with no additional code. The input box is cleared immediately (mirroring an ordinary send) and a one-off system message in the output panel confirms the scheduled fire time; this message is UI-only and is not written to the session file. The existing per-session schedule indicator (clock icon, shown next to Send/Stop whenever the session has an active schedule, with a tooltip and a cancel action) applies unchanged, since a UI-created schedule is indistinguishable from one an agent creates. Left-click Send behavior is unaffected. Right-clicking with an empty input box is a no-op — there is nothing to schedule.

---

---

## Amendments and additions (batch 2026-11-17)

**FR.14.13 — Picks on a schedule (A14).** A schedule may carry `profileId`, `modelId` and `effort`, the values the user picked when the send was scheduled.
- **Validation at add time.** The same resolver as `session.send` checks them: an unknown model, effort or profile is rejected at once (`-32602`) and nothing is stored.
- **Firing.** The turn runs with **exactly** the stored picks; a field that is absent is **not sent**, so the session's own resolution applies to it. Mailbox deliveries never carry picks. Schedules stored before the fields existed have none and behave as before.
- **A pick that no longer resolves** (profile deleted, model left the catalog): the turn **still runs** on the session's own settings and the supervisor gets a mailbox note; the message is not lost. *(Decision flagged for the Architect: the alternative is to refuse the turn, as for a pin to a missing profile, ISSUE.013.)*

---

## Amendments and additions (API Models, 2026-12-01)

| Existing | Amended by | Change |
|---|---|---|
| FR.14.13 Schedule picks ("**A pick that no longer resolves** (profile deleted, model left the catalog): the turn **still runs** on the session's own settings") | FR.34.23 | For an `api:` model the turn does **not** run on the session's own settings: it is refused, and the supervisor gets a mailbox note. A schedule pick of an unknown `api:` id or of a model whose key is missing is rejected at add time (`-32602`). |

## Amendments and additions (Interrupted turns, 2026-12-03)

| Existing | Amended by | Change |
|---|---|---|
| FR.14.7 Missed fire policy, FR.14.8 Schedule persistence | FR.36.3, FR.36.4 | A schedule or mailbox turn interrupted mid-run is delivered again by FR.36. Its row is gone, but the journal keeps the composed prompt. |

## Amendments and additions (Daemon port, ISSUE.020, 2026-12-23) — accepted (A11, 2026-12-24)

Background and root cause: [ISSUE.020](/docs/issues/ISSUE.020.daemon-port-reserved-by-windows.md).

| Existing | Amended by | Change |
|---|---|---|
| FR.14.1 In-process MCP server ("The port is persisted in `appsettings.json` (`AgentMcpPort`); 0 means a free port is chosen at startup.") | FR.14.14 | Proposed text: "The port is persisted in `appsettings.json` (`AgentMcpPort`) as the **preferred** port. When it is 0 or cannot be opened, another port is chosen at startup and saved (FR.14.14)." The rest of FR.14.1 is unchanged. |

**FR.14.14 — Choosing the listener port:**
- **Preferred port first.** The daemon opens the saved port when it can, so the address stays the same between runs.
- **Fallback.** When the saved port cannot be opened for any reason (in use, or reserved by Windows), the daemon logs a warning with the port and the reason, tries other ports a limited number of times, and saves the one that opened. No user action is needed.
- **Range.** A newly chosen port is below 49152, outside the default Windows dynamic port range, where Windows reserves blocks that can change at each boot. A saved port that still opens is kept, whatever its range.
- **Only a live address is published.** `daemon.json` and the agents' MCP configs name a port only while the listener is open on it. When no port opens, the daemon logs an error, removes a `daemon.json` left by an earlier run, and publishes nothing.

## Amendments and additions (No silent loss, ISSUE.022, 2027-01-01) — accepted (A1, 2027-01-01)

Background, evidence and root causes: [ISSUE.022](/docs/issues/ISSUE.022.schedules-and-deliveries-lost-silently.md).

| Existing | Amended by | Change |
|---|---|---|
| FR.14.4 `list_schedules` | FR.14.19 | Each row also shows the next run, the runs so far, the limit if any, and the last result. |
| FR.14.4 `schedule_wake` | FR.14.16 | A cron that would run more often than every 2 minutes is refused, as `schedules.add` already does. |
| FR.14.6 Cron ("fire repeatedly") | FR.14.16 | No default limit. Only a limit set explicitly ends a repeating schedule. |
| FR.14.13 Picks, FR.34.23 (a refused turn) | FR.14.17 | A refused scheduled turn is a failed run: it is reported to the Architect and retried. |
| FR.15.5 `MaxTurnsPerLoop` | FR.14.16 | A review mark instead of an automatic end. |
| FR.15.12 Mailbox Delivery | FR.14.17 | A delivery whose turn fails is delivered again. |
| FR.36.3 Recovery | FR.14.17 | A resumed schedule or delivery turn that fails is handled as a failed run. |

**FR.14.15 — Nothing ends silently.** No schedule ends and no scheduled run is lost without the Architect or the owning session being told.
- **Scope:** every schedule (agent, Send later, API) and every Mailbox Delivery.
- **Where:** a Focus item in the **target's top-level session**: the target itself, or the end of its supervisor chain when the target is a worker. The session sees its open Focus items at its next turn, so both learn of it.
- **The item names** the schedule (id, note, when it runs) and what happened, and stands on its own.
- **Not reported,** because someone did it on purpose: `cancel_schedule`, the clock icon's cancel, Remove in the queue strip, and a Stop.
- **Unusable cron expressions:** a schedule that is removed because its expression can't be evaluated, or parked because it never matches again, raises an alert.

**FR.14.16 — Repeating schedules keep running.**
- **Review marks.** When a repeating schedule has run 100 times (`Constants.Agent.MaxTurnsPerLoop`), and again at 1,000 and 10,000 times, one Focus **ask** is raised: "This schedule has run 100 times. Keep it?" with the options *Keep it* and *Stop it*, *Keep it* recommended. **The schedule carries on meanwhile**, and no answer means it stays. The answer goes to the session, which cancels the schedule if asked to.
- **Explicit limit.** A limit set by the caller (`maxFires` of `schedules.add`) still ends the schedule. An alert then says that it ended after that many runs.
- **Schedules stored before this change** carry the old default of 100. It counts as a review mark, not as an explicit limit. Runs already counted stay counted.
- **Runaway loops.** `schedule_wake` refuses a cron that would run more often than every 2 minutes (`Constants.ScheduleApi.MinCronIntervalMinutes`). Existing schedules are not affected.

**FR.14.17 — A failed run is retried, then reported.**
- **A run has failed** when its turn throws, ends in an error or is refused. The cause is not guessed from the error text, because the texts change and the lost wake of 2026-12-27 matched none of the known ones.
- **Two ends are not retried:**
  - a Stop: nothing is reported either (FR.14.15);
  - the 1-hour time limit of a scheduled turn: reported at once, because the turn had already done an hour of work. A turn whose hour ran out while it still waited in the queue never started, so it is retried.
- **Retry times:** 1 minute, 5 minutes and 30 minutes after the failures, then hourly for the first day, then every 6 hours. Retrying ends **7 days** after the first failure, which outlasts a weekly usage limit.
- **Repeating schedules:** a retry never competes with the next regular run. When that run comes first, it replaces the retry and counts as the next attempt. Retries don't count as runs.
- **The retried prompt** starts with a line that gives the time it was due, the last error, and the request to check what was already done before redoing anything, because a failed turn may have done part of its work (as FR.36.4 does).
- **One alert per problem.** The third failed attempt in a row raises one Focus alert; a refusal raises it at once. It gives the schedule, the error and the time of the next retry. Further failures don't notify again.
  - **A later run succeeds:** the alert closes itself with the time of that run.
  - **Retrying ends:** the alert is replaced by a final one that holds the full prompt, so the work can still be handed on.
- **Waiting retries are stored** with the schedule, so they survive a daemon restart, appear in `list_schedules` and can be cancelled. Hold after Stop (FR.12.39) applies to them. Worker results that arrive meanwhile merge into the waiting delivery (FR.15.12).
- **Interrupted turns:** a schedule or delivery turn resumed by FR.36 that then fails is put back and retried by the same rules.
- **Log:** every failed run writes a warning with the schedule, the attempt and the error.

**FR.14.18 — Schedules of a deleted session.**
- **Asked before.** When a session with schedules is deleted, the confirmation in WPF lists them (note and next run) and says that they will be removed too. Confirming removes them with the session. Tessyn Web cannot delete sessions.
- **Safety net.** A schedule whose session is missing for any other reason is found within a minute, not only when it falls due. It is removed, and a notification to the desktop and Telegram gives its note, its next run and the start of its prompt. There is no session left to hold a Focus item.

**FR.14.19 — `list_schedules` shows health.** Each row gives, after today's fields:
- the next run, or the next retry with its attempt number;
- the runs so far, and the explicit limit or "no limit";
- the last run's time and result: `ok`, or `failed:` with the first 200 characters of the error. A schedule that hasn't run since this change shows `last result not recorded`.
- `on hold` when the session is on hold after a Stop, because its runs are then skipped or wait (FR.12.39).

Example: `[be3eb8c3] Cron 7 * * * * → 9efce45b… (Slack watcher) | next 2027-01-05 07:07Z | 100 runs, no limit | last 2027-01-05 06:07Z ok`

`ok` means that the turn ended without an error. It does not say that the work was done.

**Out of scope:** new columns in the clients' schedule views, an edit command for schedules, and conditions other than time (FR.37).
