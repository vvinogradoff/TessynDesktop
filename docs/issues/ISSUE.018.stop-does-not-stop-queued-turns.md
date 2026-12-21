# ISSUE.018: Stop ends only the running turn; queued turns start right after it

**Status:** Requirements accepted by the Architect (A2, 2026-12-19). The decisions are A1 and A2 of session 0d916d02. Nothing is fixed yet.
**Affects:** Stop in WPF (`turn.stop`), Tessyn Web (`session.stop`), the MCP tool `stop_session`, and every path that queues a turn: typed sends, web sends, Focus answers, Telegram, `send_to_session`, schedules and Mailbox Deliveries.
**Requirements:** FR.12.38–FR.12.40 and FR.15.25 (accepted, A2). They amend FR.12.29, FR.14, FR.15.1, FR.15.3, FR.15.12, FR.19.5, FR.23, FR.25 (Stop) and FR.36.1.

## Summary

On 2026-12-19 the Architect could not interrupt the session "TerraMirror workspace" (b14f902c). Stop killed a process each time it was pressed, but the session kept running. A Stop ends only the running turn. Every turn queued behind it then starts at once, and Stop cannot cancel the queued turns of the headless path at all. Each Stop therefore just moved the queue on by one.

The same gap let a correction wait for 10 minutes. The typed message "Please disregard A6 and A10" was queued behind the very turn it was meant to stop. That turn then applied A6/A10, committed and started four workers.

## Timeline (local time; daemon `log-20261219.txt`, WPF `wpf-20261219.txt`)

| Time | Event |
|---|---|
| 11:19:32 | Focus answers A6/A10/A11 arrive from the phone (`session.send`, headless path). They run in the live streaming process (FR.19.13). |
| 11:20:53, 11:21:25 | Two typed messages: "Please disregard A6 and A10" and "Resurface these focus items". Both queue behind the turn (`TurnEngine`, interactive path); neither reaches it. The live row shows `3 queued` until 11:31. |
| 11:22–11:31:42 | The turn applies A6/A10, commits `27c8b06` and starts four M1 workers. |
| 11:31:42 | The turn ends. The queued "disregard" message runs. Its answer, "No response requested.", was never written to the transcript. |
| 11:32:33 | More Focus answers (A15/A14/A13) arrive from the phone and queue. |
| 11:32:41 | **Stop #1** kills the streaming process and cancels the two typed sends: two `[Interrupted by user]` lines. "Resurface these focus items" was never delivered, but its USER entry looks sent. The queued phone answer A12/A9 **starts at once** as a one-shot process (PID 16080). The streaming process is gone, so the turn runs one-shot (FR.19.6). |
| 11:32:49 | **Stop #2** kills PID 16080 (`[Turn cancelled]`). The next queued phone answer **starts at once** (PID 51128). |
| 11:42:55 | The session stops its own four workers. Each cancelled worker turn adds to a Mailbox Delivery (`da3a3312`) for the supervisor, which starts one more turn as soon as the current one ends. |

## Root cause

What the three Stop entry points do today:

| Entry point | Code | Running interactive turn | Queued interactive sends | Running headless turn | Queued headless turns | Streaming process | Due deliveries and schedules | Workers |
|---|---|---|---|---|---|---|---|---|
| WPF Stop, `turn.stop` | `TurnRpcModule.Stop` | cancelled (`TurnEngine.CancelRuns`) | cancelled | cancelled (`SessionTurnService.CancelTurn`) | **not touched** | killed | **not touched** | **not touched** |
| Web Stop, `session.stop` | `SessionRpcModule.Stop` | cancelled | cancelled | cancelled | **not touched** | killed | **not touched** | **not touched** |
| MCP `stop_session` | `AgentMcpServer.StopSession` (`AgentMcpServer.cs:1111`) | **not touched** | **not touched** | cancelled | **not touched** | **not touched** | **not touched** | **not touched** |

- `SessionTurnService.CancelTurn` cancels only the CTS of the turn that holds the lock (`_activeCts`). A queued headless turn waits in `turnLock.WaitAsync(cancellationToken)`, and that token never reaches Stop:
  - `SessionSendService.RunAsync` (web sends and Focus answers) passes none (`SessionSendService.cs:49`);
  - `SchedulerService.FireScheduleAsync` passes a timeout token only (`SchedulerService.cs:464`);
  - `send_to_session`, Telegram and the FR.36 resume take the same path.
- When the running turn ends cancelled, `SemaphoreSlim` hands the lock to the next waiter, which starts at once. It also starts a fresh one-shot process, because a streaming process is never respawned by a headless turn (FR.19.6).
- A Mailbox Delivery or a schedule that falls due after a Stop starts a new turn on its own.
- Workers keep running when their supervisor is stopped.
- Nothing shows the User what is queued, apart from the count in the live row. A Focus answer sent while the session runs says nothing about having to wait.
- The requirements never say what Stop does to queued work. FR.19.5 covers the streaming process, FR.25 lists Stop's limits on the web, and FR.15.1 says `stop_session` "cancels any running turn".

## Side effects seen

- A typed message that a Stop cancelled while it was queued leaves a USER entry that looks delivered ("Resurface these focus items").
- The partial answer of a stopped streaming turn ("No response requested.") is not in the transcript, so the session later quoted a reply the User never saw.
- After Stop #1 the session lost Streaming Mode for the rest of the queue, so no correction could reach the following turns either.

## Decisions (A1, 2026-12-19)

| Q | Decision |
|---|---|
| Q1 | Stop cancels **every queued message** of the session, whatever its source. One SYSTEM line lists what wasn't sent. Focus items whose answers were dropped **reopen**. |
| Q2 | After a Stop, Mailbox Deliveries and schedules of the session **are held until the User's next message**. Nothing is lost. |
| Q3 | **Stop always cascades to the workers** (the whole worker subtree). The Architect chose this over a separate "Stop all". |
| Q4 | Queued messages are **shown above the input box** in WPF and Tessyn Web, each with **Remove** and **Send now (interrupts the running turn)**. A Focus answer sent while the session runs says it is queued. |
| Q5 | `stop_session` does **exactly what the Stop button does**. |
| Q6 | Docs first: this issue and the requirement drafts, then the code. |
| A2.Q1 | The drafts are accepted as written. |
| A2.Q2 | `stop_session` refuses to stop the caller itself. |
| A2.Q3 | Cron fires that fall due during a hold are skipped and logged, not held. |
| A2.Q4 | **Send now injects** the message into the running turn when it runs in a live streaming process. Otherwise it stops the running turn and sends next. (Changed from the recommendation, which was to always stop and send.) |
| A2.Q5 | The partial answer of a stopped streaming turn stays in the transcript. |
| A2.Q6 | The hold is persisted on the session node and survives a daemon restart. |
| A2.Q7 | Next: UC/TC drafts, then the build with Sonnet workers in a sibling worktree, verified by the full unit, integration and E2E suites. |

## Requirements (accepted, A2)

- **FR.12.38 — Stop ends everything the session has in flight** (`docs/requirements/FR.12-Input-and-Composer.md`): the one Stop semantics for all three entry points, the stop barrier, the cascade, the transcript lines, and Focus items reopening.
- **FR.12.39 — Hold after Stop** (same file): held deliveries and schedules, and what releases them.
- **FR.12.40 — The queue strip** (same file): queued and held items above the input box, Remove, Send now, and the queued state of a Focus answer.
- **FR.15.25 — `stop_session` is Stop** (`docs/requirements/FR.15-Agent-Orchestration.md`): parity, result text, and no echo delivery for a stop the supervisor made itself.

## Implementation notes (for after approval)

- **One service, `ISessionStopService.Stop(nodeId, StopOrigin)`,** used by `turn.stop`, `session.stop` and `stop_session`. It replaces the three hand-written sequences above.
- **A per-node stop generation** in `SessionTurnService` and `TurnEngine`:
  - A queued turn captures the generation when it queues.
  - After it gets the lock, it ends as cancelled if the generation has changed.
  - Its wait also observes a per-node "queue" CTS that Stop cancels.
  - This closes the race in which `SemaphoreSlim` hands the lock to a waiter in the instant after the Stop.
- **A queue registry per node** (source, first line, queued time, Focus item ids, cancel handle). Both turn paths feed it; the queue strip and the "not sent" line are built from it. It needs a TDCP read and remove method plus a `session.queue.changed` event, which are not in `tdcp-spec.md` yet.
- **The hold flag** is kept on the session node, so it survives a daemon restart. The scheduler asks it before firing a one-shot schedule or a Mailbox Delivery for that node.
- **Tests:**
  - core integration tests for each source queued behind a running turn, for both paths, and for the lock race;
  - a WPF E2E test of the strip;
  - a web SPA test of the strip.
- **Use cases and test cases** (UC.12, TC.12) follow once the requirements are accepted.

## Open points

- **Mid-turn injection spike: done (2026-12-19).** Report: `C:\Projects\Personal\Tessyn-spike-018\report.md` (CLI 2.1.353). Injection works **partly**: during a tool call the message is absorbed into the running turn; during the final answer it runs as a follow-on turn after the first `result`. FR.12.40 now says how Tessyn handles both as one turn.
  The build must cover the four code points the report lists:
  1. Start the process with `--replay-user-messages`.
  2. Add `InjectAsync` beside `SendTurnAsync`, without replacing `PendingTurn`/`TurnObserver`.
  3. Don't complete the turn on a `result` while injected uuids are outstanding.
  4. Serialise writes to stdin.
  Not tested: `--resume` with replay, error results with a message queued, sub-agents, permission prompts, and models other than Haiku.
- **`README.md`** is not updated: its FR.12 row does not list FR.12.35–FR.12.37 either. `ID-MAP.md` has the new row.
