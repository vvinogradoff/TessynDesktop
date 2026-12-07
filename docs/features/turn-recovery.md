# Interrupted turns: journal and recovery after a restart — as built

> Written 2026-12-04 at the Architect's request (Focus A18). Author: Developer/Claude (the supervisor session e17b5207 and its workers).
> Requirements: FR.36.1–FR.36.10 (approved in Focus A13; FR.36.1 and FR.36.3 step 7 clarified in A18). Use case: UC.RCV.01. Test cases: TC.RCV.01–TC.RCV.55. Protocol: tdcp-spec 10.A17 (`settings.general`, `SessionEntryDto.Source`).
> Built on branch `feat/fr36` (integration commit `9035fee5`) and merged to master as `351fcac1`.
> Code references below are to `feat/fr36` at `9035fee5`; line numbers move, so check the names first.

## 1. What it is

When the daemon stops in the middle of work, the turns that were running used to be lost. The daemon now keeps a **turn journal**, one file per running or queued turn. At the next start it resumes the interrupted turns and tells the User, in each affected session, what happened.

What the User sees:

- **A SYSTEM line** in each affected session (FR.36.3 step 5):
  - resumed: `[Interrupted] This turn stopped at {HH:mm} because {reason}. Resuming it.`
  - not resumed: the same, then `Not resumed: {why}. Send a message to continue.`
  - for a send that was still queued: `A message waiting to be sent was held when Tessyn stopped at ...`
  - for a streaming session, the line adds that its streaming process ended and its background tasks were stopped.
- **The teal Resumed label** on the USER entry of a resumed turn (FR.36.8). WPF shows `RESUMED`, Tessyn Web shows `Resumed`, each in the casing of its other source labels (SCHEDULED, SUPERVISOR in WPF; title case on the web).
- **Settings > General > After a restart** (FR.36.7):
  - check box *Resume interrupted turns* (default on);
  - *Maximum age (hours)*, 1 to 720, default 24;
  - *Resume attempts per turn*, 1 to 5, default 1.
- **Nothing else** (A11.Q6). No Focus alert, toast or Telegram ping. The Telegram mirror shows a resumed input like a scheduled one, because it formats by content, not by source.

What is resumed:

- **All four kinds** (A11.Q1):
  - workers (the turns of `spawn_session`, `send_to_session`, `orchestrate_parallel` and `orchestrate_pipeline`);
  - mailbox deliveries, schedules and elevated-run outcomes;
  - the User's own turns (desktop, web, Telegram);
  - sends that were queued behind a running turn.
- **Streaming sessions** (the Architect's comment, FR.36.6):
  - a running turn, including a headless turn redirected into the streaming process (FR.19.13);
  - an idle session whose CLI still had background tasks;
  - a turn the CLI started by itself when a background task finished.
- **How:** Claude turns continue with `--resume <session id>`, Codex turns with `thread/resume` then `turn/start`. A turn is resumed once (default), and only if it is younger than the maximum age.

## 2. Key decisions and why

### The Architect's answers

| # | Answer | Effect in the build |
|---|---|---|
| A11.Q1 | Resume all four kinds | One journal for every turn path; queued sends get `queued` records |
| A11.Q2 | Maximum age 24 hours | `ResumeMaxAgeHours`, default 24 |
| A11.Q3 | One automatic attempt | `ResumeMaxAttempts`, default 1; a resumed turn carries attempt + 1, so a second crash is not resumed |
| A11.Q4 | Pipeline item: resume the stage, then run the remaining stages | The record holds the remaining stages; the router runs them (section 3.3) |
| A11.Q5 | Wait up to 2 minutes for orphans, then stop them | `OrphanWaitSeconds = 120` |
| A11.Q6 | SYSTEM line only | `TurnRecoveryNoOtherNoticeTests` checks that no Focus item, toast or Telegram message is made |
| A11.Q7 | Settings > General, *After a restart* | `ResumeSectionViewModel`, part of Save and the close guard |
| A11.Q8 | Teal *Resumed* label in WPF and web | `TurnSource.Resumed`, `EntrySources.Resumed`, wire value `resumed` |
| A11.Q9 | A new area FR.36 | |
| A11.Q10 | A spike first | Done: `.orch-work/70-recovery-spike.md` |
| A13 | Approved the area as drafted, with S1 to S7 | Build started the same day |
| A18 | After the build: a Windows logoff or shutdown is handled like an orderly stop (FR.36.1); the resumed turn runs on the session's profile pin (FR.36.3 step 7) | Session-end window, shutdown priority; no profile name is passed to a resumed turn |

### The supervisor's calls

| # | Call |
|---|---|
| S1 | The interruption time is the later of the record's last update and the session file's last write. The maximum age counts from it. |
| S2 | A queued send is sent again with a `[Resumed]` prefix; its old USER entry stays. |
| S3 | Codex needs no orphan wait: recovery waits 5 s, then checks that the process is gone. |
| S4 | A turn the CLI starts by itself after a background task is journaled like any turn (path `BackgroundTask`). |
| S5 | A resumed worker's result keeps the caller's `detail` when its record holds `brief`. |
| S6 | Names: source `resumed`; use and test case code `RCV`. |
| S7 | No job object for child processes. The 2-minute wait depends on orphans being allowed to finish. |

### Design calls made during the build

- **One record per turn.** A headless turn redirected into a live streaming process (FR.19.13) updates its own record through `ITurnJournalEntry.Redirect(modelId, path)` instead of making a second one (`Services/Turns/Journal/ITurnJournalEntry.cs`).
- **The journal is the one registry of running turns** (FR.16.10). `TurnModelRegistry` is now a read-only view over the journal, and `TryGetRunning` answers "the model of the caller's running turn". It counts only `Running` records: a queued record and the idle `backgroundTasks` record are not running turns (`TurnJournal.cs:73`).
- **`ResumeAttempt` and `ResumeConversationId` on `TurnOriginModel`** (`Models/Journal/TurnOriginModel.cs:37`, `:40`, with `CopyForResume`). This avoids a new parameter on `RunTurnAsync`. `SessionTurnService` applies the id to the node before the turn (`ApplyResumedConversation`, `SessionTurnService.cs:432`), so even a first turn that died is resumed with the id from its `init` event.
- **The freeze at an orderly stop.** `OrderlyStop.Run()` marks every record `stoppedBy: "restart"` and freezes the journal, then stops the processes (`OrderlyStop.cs:26`). While frozen, the records and their update times do not change, so the interruption time stays the stop time.
- **The Windows session-end window and the shutdown priority.** Windows may end the daemon and its `claude` children in any order at logoff or shutdown. Two parts handle this (A18):
  - `ShutdownPriority.Apply()` asks Windows to end the daemon before its children (`SetProcessShutdownParameters(0x3FF, 0)`). A failure logs a warning and never stops the start.
  - `SessionEndWindow`, a hidden top-level window, freezes the journal at `WM_QUERYENDSESSION` and lifts the freeze if `WM_ENDSESSION` arrives with FALSE. The review (M3) found that `SystemEvents.SessionEnded` came too late, so it was replaced.
- **A clean end deletes even while frozen.** `Complete(bool endedCleanly)` deletes the record on a clean end (the result was seen, no error, no cancel). An error or cancel keeps it, because the stop may have caused it (review M4).
- **Recovery removes earlier runs' records while frozen.** `Remove` skips only records of the current run. Without this, recovery overlapping a freeze left the old record beside the new one, and the turn ran twice (review M2).
- **Delete retries.** A failed delete (a virus scanner or indexer holds the file) is tried three times with 20 and 40 ms back-off. If it still fails, the id goes into `_pendingDeletes` and is tried at every later write or delete. It is logged once (review M1).
- **Recovery runs in a background task with its own token.** `DaemonHost` creates `recoveryCts` and passes it to `RunAsync`. `OrderlyStop` cancels it before marking the journal, so no new resume starts once the stop begins. The pass throws on cancel after the waits and before each resume, so records that were not handled stay for the next start.
- **The router is a Singleton.** `ResumedTurnRouter` keeps no per-call state; it takes `Lazy` turn service and scheduler to avoid a dependency cycle (`ResumedTurnRouter.cs:27`).
- **An elevated-run outcome is told apart by its note prefix.** Outcomes go through the scheduler's mailbox. A delivery whose note starts with `Constants.Agent.ElevatedRunNotePrefix` (`"Elevated run "`) is recorded as `ElevatedOutcome` (`SchedulerService.cs:458`). A merged delivery whose note starts "Worker results (n)" is recorded as `MailboxDelivery`, even if it merged an outcome.
- **Unreadable record files are renamed to `*.json.bad`** and logged once each, instead of failing on every start (review L5).
- **`create_session` keeps origin null.** Its first turn belongs to the User, so there is no hand-back to a supervisor.

## 3. How it works

### 3.1 The life of a record

The record is `TurnJournalRecordModel` in `%AppData%\TessynDesktop\turn-journal\<turnId>.json`. Each write is a temp file and a move, under one lock. The journal is never sent to clients (checked by `TurnJournalNotOnTheWireTests`).

| Moment | What happens | Where |
|---|---|---|
| A send waits for its session's turn lock | A `queued` record is made | `TurnEngine.cs:161`, `SessionTurnService.cs:154` |
| The turn holds the lock and starts | A `running` record is made, or the queued one moves to `running` (`MarkRunning`) | `TurnEngine.cs:199`, `SessionTurnService.cs:209` |
| The turn's `init` event arrives | The Claude session id is stored. The Codex thread id is stored when the thread starts | `ClaudeEventTranslator.cs:64`, `CodexSessionEngine.Turn.cs:253` |
| A process starts | Pid, start time and kind (`ClaudeCli` or `CodexHost`) are added | `ClaudeProcessLauncher.cs:102`, `CodexProcessLauncher.cs:57` |
| The turn ends normally (success, error, refusal) or the User presses Stop | The record is deleted, so it is never resumed | `Complete(...)` in the `finally` of both turn services |
| Orderly stop (exit, Restart daemon, self-update) | All records are marked `stoppedBy: "restart"`, the journal is frozen | `OrderlyStop.cs:26` |
| Windows session end | Frozen at the query, unfrozen on a cancelled shutdown | `SessionEndWindow`, `JournalFreezeOnSessionEnd` |
| A cancelled queued send | The queued record is completed | both turn services |

While the journal is frozen, a clean end still deletes; an error or cancel end keeps the record (section 2). When a session-end freeze is lifted, records of turns that ended during it are deleted and `stoppedBy` is cleared on the rest, including turns that began in the freeze.

### 3.2 The recovery pass

`TurnRecoveryService.RunAsync` (`TurnRecoveryService.cs:86`) runs once per daemon start. `DaemonHost` starts it in a background task after the scheduler and the elevated-run reconcile (`DaemonHost.cs:141`). The order is pinned by `TurnRecoveryStartOrderTests`.

1. **The delay.** It waits `StartDelaySeconds` (15) so the daemon is fully up.
2. **Load.** `LoadInterrupted` returns the records whose `DaemonRunId` is not the current run.
3. **Orphans** (`HandleOrphansAsync`, `:126`), all records in parallel:
   - Claude: if the pid and the start time still match a live process, poll every second up to 120 s, then stop the process and its children.
   - Codex: wait 5 s, then stop the process if it is still there.
   - A reused pid does not match, because the start time must agree within a tolerance.
   - Each orphan is logged as waited for or stopped.
4. **The reason.** "the PC restarted" if the boot time is later than the interruption time; "Tessyn restarted" if the record says `stoppedBy: "restart"`; otherwise "Tessyn stopped unexpectedly". The interruption time is S1, and it is settled for all records before any line is written.
5. **The decision** (`:183`). A record whose session is gone is logged and removed, with no SYSTEM line. Otherwise it is not resumed when Settings turn resuming off, when it is older than the maximum age, or when the attempt cap is reached. Each has a fixed reason text from `Constants.TurnRecovery`.
6. **The SYSTEM lines** (`WriteNotice`, `:233`). One per record, written before the first resume. A record that is not resumed is removed after its line.
7. **The order** (`:113`). One group per session. Groups with the deepest orchestration depth go first, then supervisors that have a resumed worker, then the rest by start time. Inside a group, the running record goes before its queued ones. A `SemaphoreSlim` of `MaxConcurrentWorkers` limits how many resume at once.
8. **The resume** (`ResumeOneAsync`, `:279`).
   - The prompt comes from `TurnRecoveryTexts`: the base text, plus the task text if no conversation id exists, plus the composed prompt for schedule, mailbox and outcome kinds, plus the list of workers also being resumed for a supervisor, or the queued-send text, or the background-task text.
   - The old record is removed just before the new turn starts, so a second crash finds one record of the turn, not two.
   - The turn runs through `ISessionTurnService.RunTurnAsync` with source `Resumed`, the record's model and effort, the node's own profile pin, and a `TurnOriginModel` copied for resume (attempt + 1, the conversation id).
   - When it ends, `IResumedTurnRouter` is called, also with an error result when the turn threw.

### 3.3 Routing of resumed workers

`ResumedTurnRouter.OnResumedTurnCompletedAsync` (`ResumedTurnRouter.cs:34`) handles the result of a resumed turn.

- The origin kinds are written by the call sites: `WorkerSpawn`, `WorkerSendWait`, `WorkerSendAsync`, `WorkerParallel`, `WorkerPipeline`, and for the scheduler `Schedule`, `MailboxDelivery`, `ElevatedOutcome`. A User turn has no origin and nothing is routed.
- With no supervisor in the record, nothing is delivered. If the supervisor session is gone, this is logged and dropped.
- Otherwise the result is delivered through `ISchedulerService.AddOrMergeResumedMailboxDelivery`, the same header, merge and budget path as a normal worker delivery, with the note `Worker '{name}' result (resumed after a restart)`. `brief` goes through `AgentMcpServer.ShapeResult` (the FR.15.21 cap). An error with no text is delivered as `Error: {message}`.
- **A pipeline item** with remaining stages runs them on the worker's session as `Orchestrated` turns. Each stage carries the stages after it, so a second crash still resumes correctly. The last stage gets `ApplyOutputFormat`. It stops at the first error, and if the resumed turn itself failed no further stage runs. Only the final result is delivered.
- No combined barrier document is rebuilt; each result is its own delivery.

### 3.4 Streaming

`StreamingBackgroundJournal` (owned by `ClaudeSessionEngine`, `ClaudeSessionEngine.cs:51`) reads every event of the persistent process through `PersistentHandlerFor` (`:374`).

- **The idle `backgroundTasks` record.** While no turn runs and the CLI's `background_tasks_changed` list is not empty, one record of kind `BackgroundTasks` follows the list (id and description). It is completed on an empty list, on a normal process exit (Stop, the toggle off, a self-exit) and when a new process starts. A crash keeps it. A list reported mid-turn is written when the turn's `result` arrives. The next turn's `init` drops it.
- **Background-task turns.** An `init` with no turn pending, after at least one `result` in that process, begins a record with path `BackgroundTask` and no origin. Its clean prompt is `A background task finished: <summary>` from the last `task_notification` that is not `stopped`, or a plain sentence. The record ends at the next `result`.
- **The live pid on every turn.** `RecordLiveProcess` (`ClaudeSessionEngine.cs:166`) adds the persistent process's pid and start time to the current turn's record, for interactive turns in an already live process and for the headless redirect. A new process is reported by the launcher.
- **A resumed streaming turn starts a persistent process.** `SessionTurnService.cs:203` sets `startsStreamingProcess` only for source `Resumed` on a streaming, non-Codex node with no live process. The turn then runs on the engine's persistent path and its spawn resumes the record's conversation id. Every other source keeps the one-shot path, so FR.19.6 still holds for them.

## 4. Code map

Paths are under `code/`. `Core` = `TessynDesktop.Core`.

| Type or file | Role |
|---|---|
| `Core/Models/Journal/` | `TurnJournalRecordModel`, `TurnOriginModel`, `TurnJournalProcessModel`, `TurnJournalBackgroundTaskModel`, and the enums `TurnJournalState`, `TurnJournalPath`, `TurnJournalKind`, `ProcessKind` |
| `Core/Constants.TurnRecovery.cs` | Delays, limits, defaults, every SYSTEM and prompt text, log templates |
| `Core/Services/Turns/Journal/TurnJournal.cs` | The journal: files, index, freeze, delete retries, `LoadInterrupted`, `Remove` |
| `.../ITurnJournal.cs`, `ITurnJournalEntry.cs` | Contracts; `Complete(endedCleanly)`, `Redirect`, `SetProfileId` |
| `.../TurnJournalRecords.cs` | Record factory used by the turn services |
| `.../TurnJournalScope.cs` | `AsyncLocal` holder of the running turn's entry; read by the translator and the launchers |
| `.../TurnRecoveryService.cs`, `TurnRecoveryTexts.cs` | The recovery pass; SYSTEM lines and prompts |
| `.../ProcessIdentityChecker.cs`, `BootTimeProvider.cs` | Pid plus start time check; boot time |
| `.../ResumedTurnRouter.cs`, `IResumedTurnRouter.cs` | Delivery of resumed worker results; pipeline stages |
| `.../StreamingBackgroundJournal.cs` | Idle `backgroundTasks` record, background-task turns |
| `.../OrderlyStop.cs` | Mark and freeze, then stop; cancels recovery first |
| `.../ISessionEndSignal.cs`, `JournalFreezeOnSessionEnd.cs` | Session-end events and the freeze they cause |
| `TessynDesktop/Services/SessionEndWindow.cs` | The hidden window that receives `WM_QUERYENDSESSION` and `WM_ENDSESSION` |
| `TessynDesktop/Services/ShutdownPriority.cs` | `SetProcessShutdownParameters` |
| `TessynDesktop/DaemonHost.cs` | Wiring: `ShutdownPriority.Apply()` (`:57`), `recoveryCts` and the recovery task (`:132`, `:141`), `OrderlyStop` and session end (`:229`–`:233`), registrations (`:396`–`:399`, `:459`) |
| `Core/Services/SessionTurnService.cs` | Hooks for headless turns (`:154`, `:203`, `:209`, `:432`) |
| `Core/Services/Turns/TurnEngine.cs` | Hooks for interactive turns (`:161`, `:199`, `:207`) |
| `Core/Services/ClaudeProcessLauncher.cs`, `Core/Codex/CodexProcessLauncher.cs` | Record pid and start time |
| `Core/Services/Engines/ClaudeEventTranslator.cs`, `CodexSessionEngine.Turn.cs` | Record the Claude session id and the Codex thread id |
| `Core/Services/Engines/ClaudeSessionEngine.cs` | Owns `StreamingBackgroundJournal`; `RecordLiveProcess` |
| `Core/Services/SchedulerService.cs`, `ISchedulerService.cs` | `AddOrMergeResumedMailboxDelivery`; origin of schedule, mailbox and outcome turns |
| `Core/Services/Settings/GeneralSettingsSection.cs`, `Protocol/Models/Remote/GeneralSettingsDto.cs`, `GeneralSettingsPatch.cs` | The three settings on the wire, with range checks |
| `Core/Services/InputSourceDisplay.cs`, `Core/Constants.Transcript.cs` | The teal flag and `LabelResumed` |
| `TessynDesktop.WPF/ViewModels/Settings/ResumeSectionViewModel.cs`, `GeneralSectionViewModel.cs`, `Views/Settings/GeneralSettingsView.xaml` | *After a restart* in WPF |
| `TessynDesktop.WPF/Web/inputnav.js` | `resumed: 'RESUMED'`, the `auto` class, input navigation |
| `Tessyn.Web/ClientApp/src/lib/inputSource.ts`, `src/api/types.ts` | The web label and the `EntrySource` type |

## 5. Tests

QA's traceability table, TC to test, is in `.orch-work/150-fr36-qa.md`. It is not copied here.

| Area | Classes (project `TessynDesktop.Tests` unless noted) |
|---|---|
| Record model, constants | `TurnJournalRecordModelTests` |
| Journal | `TurnJournalTests`, `TurnJournalHookTests`, `TurnJournalFixTests` |
| Not on the wire (TC.RCV.09) | `Contract/TurnJournalNotOnTheWireTests` |
| `init` session id | `ClaudeInitEventTests` |
| Recovery | `TurnRecoveryServiceTests`, `TurnRecoveryNoOtherNoticeTests`, `TurnRecoveryStartOrderTests` |
| Origins and routing | `TurnOriginCallSiteTests`, `ResumedTurnRouterTests` |
| Streaming | `StreamingBackgroundJournalTests`, `BackgroundTaskEventParserTests` |
| Settings wire | `Contract/ResumeSettingsWireTests` |
| Settings section, label (WPF.Tests) | `ResumeSettingsTests`, `InputSourceDisplayTests`, `InputSourceRenderTests`, `InputNavScriptTests` |
| Label (web) | `inputSource.test.ts` (vitest) |

- **Daemon-level E2E:** `HostInterruptedTurnsE2ETests` in `TessynDesktop.WPF.E2E.Tests`, with its own fake `HangingClaudeCli`. TC.RCV.50 kills the host with a supervisor, a worker and a User turn running, starts it again and checks the SYSTEM line, `--resume`, the `Resumed` source and the supervisor's delivery. TC.RCV.51 keeps an orphaned fake alive past the host and checks that the resume waits for it.
- **WPF E2E:** `WpfInterruptedTurnsE2ETests` (TC.RCV.52): the teal RESUMED label, and the settings section with the close guard.
- **Both E2E classes pass.**
  - The full elevated WPF E2E run `0fd2e889` passed 219 of 222, TC.RCV.52 included.
  - The two host tests failed there on a harness bug at start-up: `ExitCode` was read in an eagerly built assert message. Commit `24cb6819` fixed it, and the tests then passed 3 times in a row in the runner's hidden mode.
  - TC_CX_40 failed once, as it also did before FR.36 (ISSUE.017).
  - The elevated rerun `e8fa1a5e` passed 3 of 3: TC.RCV.50 in 49 s, TC.RCV.51 in 62 s, and TC_CX_40.
  - The host tests are WebView2-free. They can run without elevation through `tools\e2e\Run-WpfE2E.ps1 -Hidden --no-build --filter "FullyQualifiedName~HostInterruptedTurnsE2ETests"`.
- **Manual, TC.RCV.53 passed on 2026-12-07.** A real PC restart interrupted two Haiku workers of a supervisor during a 9-minute command.
  - The journal froze at the shutdown query.
  - After the start, recovery resumed both with the reason "the PC restarted".
  - Both transcripts show the SYSTEM line and the RESUMED entry.
  - The supervisor received both results as "resumed after a restart".
- **Manual, still to do:** TC.RCV.54 (a streaming session with a background task across a restart) and TC.RCV.55 (a Codex worker across a restart).
- **Flaky under load** (ISSUE.017): a few tests failed in full-suite runs and passed alone.
  - `ReleaseDaemonTests.TC_REL_21` failed alone on the review-fix branch, which did not yet have ISSUE.017's fix for it. On `feat/fr36` with that fix, the WPF suite passed 3241 of 3241.
  - The one core failure on `9035fee5`, a notification-ack timeout under load, is listed in ISSUE.017.

## 6. Known limits and gotchas

- **L3: a message during the orphan wait can run beside the orphan.** The session is not blocked while recovery waits up to 120 s. A User send in that window starts a second `claude --resume` on the same conversation, which can fork the JSONL (see `Streaming-Headless-Context-Divergence.md`). It needs an orphan that outlived the daemon.
- **L4: one slow orphan delays every resume.** The decisions and resumes start after all orphan waits have ended, so one orphan can hold everything back by up to 120 s plus the stop wait.
- **L6: the resume order is a heuristic.** Depth order only orders how the group tasks are created. The semaphore does not promise FIFO. A supervisor holding a slot while it waits for a worker that is still queued needs more than `MaxConcurrentWorkers` supervisors, so it is theoretical.
- **M5: left unchanged on purpose.** A record whose session is not found in the registry is removed and logged only, with no SYSTEM line. TC.RCV.22 requires exactly this. The review feared a registry that has not loaded yet, but that cannot happen:
  - the session tree is part of the settings that the daemon loads before it starts the scheduler;
  - `SessionRegistry.FindModelByNodeId` reads that in-memory tree;
  - recovery starts after the scheduler, then waits 15 s more.

  If the settings ever load later, wait for a loaded signal, or keep such records for one more run.
- **A resumed turn runs on the session's profile pin.** The pin is recorded for every turn (ISSUE.013), so it is the profile of the interrupted turn. If the User changes the pin before the restart, the resume uses the new one.
- **Background-turn detection relies on the CLI's `init` for each turn.** A background turn is recognised by an `init` with no pending turn, after a `result` in that process. One narrow race: a User turn written while the CLI starts its own background turn makes that `init` look like the User's, and the background record is missing. No record is leaked.
- **A text check pins TC.RCV.12's start order.** `TurnRecoveryStartOrderTests` reads `DaemonHost.cs` as text: scheduler start, then elevated-run start, then `RunAsync`. A refactor of the host must keep that order or change the test. The E2E log check covers scheduler then recovery only, because the elevated reconcile logs nothing.
- **The Codex app-server pid is recorded only on the turn that started it.** The streaming process's pid is recorded on each later turn, but a Codex turn on an already running host has no pid, so the orphan check can miss it. Codex orphans end by themselves within about 4 s, so the 5 s settle covers the usual case.
- **A resume may repeat work.** The CLI marks an interrupted tool call as "outcome unknown" and the model usually re-runs it. The resume prompt tells the model to check what was done first; a command with side effects can still run twice.
- **The idle `backgroundTasks` record uses path `Interactive`.** The path enum has no idle value.
- **Not rebuilt:** an orchestrate barrier document, orchestration budgets (FR.15.6) across a restart, and detection of interrupted Codex turns from the thread (the journal is the source).
