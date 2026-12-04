> Area file of the requirements (index: [README](README.md); old IDs and where they went: [ID-MAP](ID-MAP.md)). **New area, drafted 2026-12-03, approved by the Architect on 2026-12-04 (Focus A13) and built the same day. The decisions Q1 to Q10 were given by the Architect on 2026-12-03 (Focus A11; table at the end). The supervisor's calls S1 to S7 were approved with the area. Clarified after the build (Focus A18, 2026-12-04): FR.36.1 (a Windows logoff or shutdown) and FR.36.3 step 7 (the profile). Implementation summary: [turn-recovery](/docs/features/turn-recovery.md).**

### FR.36 — Interrupted turns: journal and recovery after a restart

> **Why.** When the daemon stops in the middle of work, the turns that were running are lost. The cause can be a PC restart, a crash, a self-update, **Restart daemon** or closing the host. A worker orchestrated by a supervisor, a mailbox delivery, a schedule and the User's own turn all stop silently. The supervisor never gets the worker's result, and the User has to find out which sessions died and what they were doing. The investigation of 2026-12-03 (the spike) showed that this can be fixed: a killed Claude turn leaves its prompt in the CLI's JSONL, and `--resume` with the session id continues it. A Codex thread keeps an interrupted turn and `thread/resume` followed by `turn/start` continues it. What is missing is a **record of what was running**, kept by the daemon. This area adds that record (the turn journal) and, at the next daemon start, resumes the interrupted turns of all four kinds, tells the User in each affected session, and does nothing else noisy. **Architect decision of 2026-12-03 (Focus A11):** resume all four kinds of turn, after at most 24 hours, once per turn; the notice is a SYSTEM line in the session only; the settings and the **Resumed** label are wanted. **The Architect's comment:** "Looks good, just keep in mind streaming sessions too" (FR.36.6).
>
> Investigation behind this draft (not committed, in the main tree): `.orch-work/70-recovery-spike.md` (the spike, with the facts of section B below), `.orch-work/turn-recovery-proposal.md` (the first proposal; where it differs from this area, this area wins), `.orch-work/60-turn-lifecycle.md` and `.orch-work/61-resume-semantics.md` (code maps). Use cases: [UC.RCV.01](/docs/usecases/UC.RCV.01-Interrupted-Turns.md). Test cases: [TC.RCV.01](/docs/testcases/TC.RCV.01-Interrupted-Turns.md). Wire: [tdcp-spec 10.A17](/docs/refactoring/tdcp-spec.md) (`settings.general`, `SessionEntryDto.Source`).

**Terms.**
- **Turn journal:** the daemon's folder of one record per running or queued turn (FR.36.1).
- **Interrupted turn:** a turn whose record is left over from an earlier run of the daemon, because the turn did not end normally (FR.36.3).
- **Resumed input:** the input of a resumed turn. Its source is `resumed` and its text starts with `[Resumed]` (FR.36.4, FR.36.8).
- **Recovery pass:** the one pass the daemon makes at its start over the records of earlier runs (FR.36.3).

**The spike's facts the requirements rely on.**
- **Session id from `init`.** A killed Claude turn leaves the prompt and the `tool_use` in the CLI's JSONL, under the session id of the turn's `init` event. This holds even for a first turn. So when Tessyn records the id from `init`, every Claude turn can be resumed with `--resume`.
- **The CLI repairs the interrupted call itself.** `--resume` after an interruption keeps the same session id. The CLI adds an error `tool_result` ("outcome is unknown…") and goes on. The model usually **re-runs** the interrupted command.
- **Claude orphans survive.** An orphaned `claude -p` (its parent died) is not stopped by its broken pipes. It finishes the turn (tool, model call, JSONL) and exits a few seconds later. Resuming while it runs forks the JSONL silently: there is no lock and no error.
- **Codex orphans do not.** The Codex app-server exits within about 4 s when its stdin closes, and takes its children with it. A thread keeps an interrupted turn as `status: "interrupted"`, and `thread/resume` then `turn/start` works.
- **Streaming background tasks.** The streaming Claude CLI reports its background tasks: `background_tasks_changed` with `tasks[]`, and `task_started`, `task_updated`, `task_notification`. A finished task starts a new turn by itself. After a kill, `--resume` reports `task_notification status: "stopped"` for each lost task.

### Amendments to existing requirements

| Existing | Amended by | Change |
|---|---|---|
| FR.14.7 Missed fire policy, FR.14.8 Schedule persistence | FR.36.3, FR.36.4 | A schedule or mailbox turn interrupted mid-run is delivered again by FR.36. Its row is gone, but the journal keeps the composed prompt. |
| FR.15.3 Delivery of worker results, FR.15.12 Mailbox coalescing | FR.36.5 | A resumed worker's result is delivered by mailbox, whatever its original call was. |
| FR.15.18 Request lifecycle, limits and records | FR.36.1 | The same persistence pattern (atomic files under one lock) is used for turns. |
| FR.16.10 The caller's model is the model of its running turn | FR.36.1 | The running-turn model comes from the journal's in-memory index, which replaces the in-memory turn-model registry. |
| FR.19.6 Toggle persistence ("no streaming process is automatically respawned"), FR.19.13 Headless turns redirect | FR.36.6 | A resume starts a new streaming process; the background tasks of a streaming session are journaled. |
| FR.32.7 Stale daemon banner (Restart daemon) | FR.36.1 | An orderly stop keeps the journal, marked `stoppedBy: "restart"`. |
| FR.33.6 The app-server host, FR.33.8 Turns | FR.36.3, FR.36.7 | A Codex turn interrupted by the daemon's end is resumed through `thread/resume`. |
| FR.2.6 Input sources and input navigation | FR.36.8 | Adds the **Resumed** label. |
| FR.4.4 Settings window | FR.36.7 | Settings > General gets the section **After a restart**. |
| FR.4.7 Ask before closing Settings with unsaved changes | FR.36.7 | The section takes part in the window's Save and the guard. |
| FR.11.7 Terminate Session button | FR.36.1 | A Stop removes the turn's record, so it is never resumed. |
| tdcp-spec `settings.general`, `SessionEntryDto.Source` | FR.36.7, FR.36.8 | New members and the value `"resumed"`. |

### New requirements

**FR.36.1 — The turn journal.**
- **Where.** The daemon keeps one record per turn in `%AppData%\TessynDesktop\turn-journal\<turnId>.json`. Each write is atomic (a temp file, then a move), under one lock, as the elevated-run records are (FR.15.18). The journal is never sent to clients.
- **Created** when a turn holds its session's turn lock and starts (state `running`), or when a send is queued behind a running turn (state `queued`, A11.Q1).
- **Updated** when:
  - the Claude session id arrives in the turn's `init` event;
  - a process starts (its pid and the process start time);
  - a streaming session's background task list changes (FR.36.6).
- **Deleted at every normal end:** success, an error, a refusal, and a Stop by the User or `stop_session` (FR.11.7). **A stopped turn is never resumed.** A queued record moves to `running` when its turn starts.
- **Kept at an orderly stop.** On exit, Restart daemon or a self-update, `TerminateAll` keeps the records and marks them `stoppedBy: "restart"` before it stops the processes.
- **A Windows logoff or shutdown is handled like an orderly stop** (A18).
  - The daemon asks Windows to end it before its child processes (`SetProcessShutdownParameters`).
  - A hidden window freezes the journal at the shutdown query (`WM_QUERYENDSESSION`), so a child that dies first cannot delete its turn's record.
  - If the shutdown is cancelled (`WM_ENDSESSION` with wParam FALSE), the freeze is lifted. The marks are cleared from the turns still running, and the records of turns that ended during the freeze are deleted.
- **While the journal is frozen** (an orderly stop or a session end), a turn that ends cleanly still deletes its record. A turn that ends with an error or a cancel keeps it, because the stop may have caused that end.
- **One registry.** The journal's in-memory index also answers FR.16.10's question ("the model of the caller's running turn"). It replaces the in-memory turn-model registry, so there is one registry of running turns.

**FR.36.2 — What a record holds.**

| Member | Why |
|---|---|
| Turn id, node id, session file | Identity |
| Daemon run id, the time it started, the time of its last update | Which run it belongs to; the interruption time (S1) |
| State: `queued` or `running` | A queued send never started (A11.Q1) |
| Path: interactive, headless, streaming redirect or background task | They restart differently |
| Source and kind | Kinds: user, schedule, mailbox delivery, elevated-run outcome, and worker (`spawn_session` first turn, `send_to_session` wait or async, `orchestrate_parallel` task, `orchestrate_pipeline` item) |
| The clean prompt; for schedule, mailbox and outcome kinds also the full composed prompt and its note | A delivery row is removed before its turn runs, so the record is the only copy |
| Where the result goes: none, or the supervisor node and the worker name; plus the caller's `detail` | FR.36.5, S5 |
| For a pipeline item: the stages still to run, with `{{item}}` filled in, and the last stage's `outputFormat` | A11.Q4 |
| Model, effort, profile and engine of the turn | The resumed turn runs the same way |
| Conversation id: the Claude session id from `init`, or the Codex thread id | Spike: `--resume` works with it |
| Transcript position at the start | To tell the interrupted turn's partial output apart |
| Process ids: pid plus process start time, for the claude CLI or the app-server | The orphan wait, FR.36.3 |
| Resume attempt (0 for an original turn) | A11.Q3 |
| Streaming background tasks: id and description | FR.36.6 |

**FR.36.3 — Recovery at daemon start.** Recovery runs once, after the scheduler has started and the elevated-run reconcile has run (FR.15.18), and before the first resumed turn.
1. **Load.** Load the records whose daemon run id is not the current run.
2. **Orphans** (A11.Q5, S3).
   - **Claude:** when a record's process is still alive (the pid **and** the start time match), wait up to **120 s** (`Constants.TurnRecovery.OrphanWaitSeconds`) for it to end by itself, then stop it and its children.
   - **Codex:** wait **5 s** (`Constants.TurnRecovery.CodexSettleSeconds`), then check that the process is gone and stop it if not.
   - Log every orphan, whether it was waited for or stopped.
3. **The reason.** It is "the PC restarted" when the PC's boot time is later than the interruption time; "Tessyn restarted" when the record says `stoppedBy: "restart"`; otherwise "Tessyn stopped unexpectedly". The interruption time is S1.
4. **Decide.** A record is resumed unless one of these holds. Each reason has a fixed text:

| Condition | Text of `{why}` |
|---|---|
| Resuming is off in Settings | `resuming interrupted turns is off in Settings` |
| The interruption is older than the maximum age | `it is older than {n} hours` |
| The attempt cap is reached | `it was interrupted again after being resumed` |
| The session no longer exists | Logged only; no SYSTEM line |

5. **The SYSTEM line, the only notice (A11.Q6).** It is written in the session:
   - **Resumed:** `[Interrupted] This turn stopped at {HH:mm} because {reason}. Resuming it.`
   - **Not resumed:** `[Interrupted] This turn stopped at {HH:mm} because {reason}. Not resumed: {why}. Send a message to continue.`
   - For a queued send, the first sentence is `[Interrupted] A message waiting to be sent was held when Tessyn stopped at {HH:mm} because {reason}.`
   - For a streaming session, add `Its streaming process ended; its background tasks were stopped.`
6. **Order.** Recovery waits **15 s** after it starts (`Constants.TurnRecovery.StartDelaySeconds`), so the daemon is fully up. Then:
   - workers go first, deepest first, then supervisors, then top-level sessions;
   - at most `MaxConcurrentWorkers` turns resume at once;
   - a session's queued sends run after its resumed turn, in their order.
7. **The resumed turn** runs on the headless turn path with source `resumed`, the record's model, effort and engine, and the session's profile pin. ISSUE.013 records the pin at every turn, so it is the profile of the interrupted turn (A18). It gets a new record with attempt + 1. On the Claude engine it resumes the conversation id from the record (`--resume`). On Codex it resumes the thread (`thread/resume`, then `turn/start`).

**FR.36.4 — The resume prompts.** The texts live in `Constants.TurnRecovery`.

| Case | Text |
|---|---|
| **Base** | `[Resumed] Your previous turn was interrupted at {HH:mm} because {reason}. Continue where you left off. Check what was already done (files, git status, your workers' sessions) before you redo anything: an interrupted command may already have taken effect.` |
| **No conversation id at all** (neither a Claude id from `init` nor a Codex thread) | The base, plus `\n\nYour task was:\n{clean prompt}` |
| **A schedule, a mailbox delivery or an elevated-run outcome** | The base, plus `\n\nYou were handling this when it stopped:\n{composed prompt}`. This way worker results are not lost. |
| **A supervisor some of whose workers are also being resumed** | The base, plus `\n\nThese workers of yours were also interrupted and are being resumed; their results will reach you as worker results. Do not send their tasks again: {names}.` |
| **A queued send** (S2) | `[Resumed] This message was waiting to be sent when Tessyn stopped at {HH:mm} ({reason}); it is sent now:\n{clean prompt}`. Its old USER entry stays. |
| **An idle streaming session with background tasks** (FR.36.6) | `[Resumed] Your streaming process ended at {HH:mm} because {reason}, and the background tasks running in it were stopped: {task descriptions}. Check them and restart what you still need.` |

**FR.36.5 — The results of resumed workers.**
- **Delivery.** A resumed worker turn whose record routes its result to a supervisor delivers its final answer as a Mailbox Delivery to that supervisor (FR.15.3, FR.15.12): `[Worker finished] {name}`, the text, and the note `Worker '{name}' result (resumed after a restart)`. This holds whatever the original call was: async, wait, `spawn_session`'s first turn, an `orchestrate_parallel` task, or a pipeline item.
- **Detail cap.** FR.15.21's cap applies when the record holds `detail: "brief"` (S5), and FR.15.22's delivery budget applies as usual.
- **Pipeline items** (A11.Q4). After the resumed stage, the remaining stages run as sequential turns (source `orchestrated`), and the last stage's result is delivered.
- **The barrier result is not rebuilt.** An `orchestrate_parallel` or `orchestrate_pipeline` barrier document is not rebuilt: each result arrives as its own delivery.

**FR.36.6 — Streaming sessions** (the Architect's comment).
- **Running turns.** A running turn on a streaming session is journaled and resumed like any turn, including a redirected headless turn (FR.19.13). Its resumed turn starts a new persistent process: this amends FR.19.6's "no streaming process is automatically respawned" for a resume.
- **Idle sessions with background work.** For an **idle** streaming session, the daemon keeps a record of kind `backgroundTasks` while the CLI's `background_tasks_changed.tasks[]` is not empty, and removes it when the list is empty or the process ends normally (Stop, the streaming toggle off, a normal exit). Recovery resumes such a session with the background-task prompt of FR.36.4.
- **Background-task turns** (S4). A turn that the CLI starts by itself when a background task finishes is journaled like any turn, with path `background task`.

**FR.36.7 — Settings** (A11.Q7).
- **Where.** Settings > General, a section **After a restart**:
  - **Resume interrupted turns:** a check box, default on (`AppSettingsModel.ResumeInterruptedTurns`);
  - **Maximum age (hours):** 1 to 720, default 24 (`ResumeMaxAgeHours`);
  - **Resume attempts per turn:** 1 to 5, default 1 (`ResumeMaxAttempts`).
- **Save.** The section is part of the window's Save and the unsaved-changes guard (FR.4.7), the way General already is.
- **Wire.** `settings.general` gains `resumeInterruptedTurns`, `resumeMaxAgeHours` and `resumeMaxAttempts`. Editing is loopback only (FR.20.10).
- **UI Automation names:** `Resume interrupted turns`, `Maximum age of an interrupted turn (hours)`, `Resume attempts per turn`.

**FR.36.8 — The "Resumed" label** (A11.Q8). A new entry source `resumed`:
- in the code: `TurnSource.Resumed`, `EntrySources.Resumed`;
- on the wire: `SessionEntryDto.Source = "resumed"`;
- WPF and Tessyn Web show a resumed USER entry teal with the label **Resumed**, as **Scheduled** and **Supervisor** are shown (FR.2.6);
- the Telegram mirror treats it like a scheduled input.

**FR.36.9 — Logging.** Each recovery decision is logged at Information level: node, kind, interruption time, reason, resumed or not and why, orphan waited for or stopped. A resumed turn's start and end are logged as for any turn.

**FR.36.10 — Testability.**
- **Unit and integration:**
  - the journal at every start and end point, including Stop and an orderly stop;
  - recovery from records of an earlier run, with a fake process checker (pid plus start time), a fake clock and a fake boot time: every decision and SYSTEM text, the orphan wait (Claude 120 s, Codex 5 s), the order, every prompt variant, and the mailbox routing including a pipeline's remaining stages;
  - streaming background tasks;
  - the settings wire;
  - the `resumed` source on the wire.
- **Daemon-level E2E:** a fake `claude` that hangs mid-turn. Kill the test daemon process and start it again, then check the SYSTEM line, the resume prompt, and the supervisor's delivery.
- **WPF E2E:** the **Resumed** label, and the Settings section.
- **Manual:**
  - a PC restart during a real two-worker orchestration;
  - a streaming session with a background task across a restart;
  - a Codex worker across a restart.

**Out of scope.**
- **A job object for child processes** (S7). It was considered: it would stop orphans at the source, but the Architect chose to let an orphan finish within 2 minutes.
- **Detecting interrupted Codex turns from the thread** (`status: "interrupted"`): the journal is the source.
- **Rebuilding an orchestrate barrier document.**
- **Keeping orchestration budgets** (FR.15.6) across a restart.
- **Any notice other than the SYSTEM line** (A11.Q6): no Focus alert, toast or Telegram ping.

### Decisions

| # | Decision |
|---|---|
| — | **Q1 to Q10: answered by the Architect, 2026-12-03 (Focus A11).** |
| Q1 | Which interrupted turns resume automatically? **All four kinds:** workers (orchestrated turns); mailbox deliveries, schedules and elevated-run outcomes; the User's own turns (desktop, web, Telegram); sends queued behind a running turn. |
| Q2 | Maximum age (the setting's default): **24 hours**. |
| Q3 | Automatic resume attempts per turn: **1**. |
| Q4 | An interrupted `orchestrate_pipeline` item: **resume the stage, then run its remaining stages**. |
| Q5 | Processes a crash left behind: **wait up to 2 minutes for them to end, then stop them**. |
| Q6 | How the User is told: **a SYSTEM line in each affected session, only.** No Focus alert, toast or Telegram ping. |
| Q7 | Settings > General, "After a restart": **yes**. |
| Q8 | A teal "Resumed" label in WPF and Tessyn Web: **yes**. |
| Q9 | Where the requirements go: **a new area, FR.36**. |
| Q10 | A spike first: **yes, done** (`.orch-work/70-recovery-spike.md`). |
| — | **S1 to S7: the supervisor's calls, open to review.** |
| S1 | **The interruption time** is the later of the record's last update and the session file's last write. The maximum age is measured from it. |
| S2 | **A queued send** that never started is sent again with a `[Resumed]` prefix (FR.36.4). Its old USER entry stays. |
| S3 | **Codex settle time.** Codex needs no orphan wait: the app-server exits with its stdin (spike). Recovery waits 5 s, then checks that the process is gone. |
| S4 | **Background-task turns.** A turn the Claude CLI starts by itself when a background task finishes (streaming) is journaled like any turn. |
| S5 | **Detail cap.** A resumed worker's result keeps the caller's `detail` (FR.15.21) when its record holds `brief`. |
| S6 | **Names.** The new source is `resumed` (`TurnSource.Resumed`, `EntrySources.Resumed`, wire value `"resumed"`). The use and test case code is `RCV`. |
| S7 | **No job object** for child processes (see Out of scope). The 2-minute wait of Q5 depends on orphans being allowed to finish. |
