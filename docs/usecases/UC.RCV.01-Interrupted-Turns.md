# UC.RCV.01 — Interrupted turns: journal and recovery after a restart

Related requirements: [FR.36.1–FR.36.10](/docs/requirements/FR.36-Interrupted-Turns.md); amends FR.14.7, FR.14.8, FR.15.3, FR.15.12, FR.15.18, FR.16.10, FR.19.6, FR.19.13, FR.32.7, FR.33.6, FR.33.8, FR.2.6, FR.4.4, FR.4.7, FR.11.7. Wire: tdcp-spec 10.A17 (`settings.general`, `SessionEntryDto.Source`). Test cases: [TC.RCV.01](/docs/testcases/TC.RCV.01-Interrupted-Turns.md). Related: [UC.15](/docs/usecases/UC.15-Agent-Orchestration.md) (orchestration), [UC.ER.01](/docs/usecases/UC.ER.01-Elevated-Runs.md) (elevated runs), [UC.CX.01](/docs/usecases/UC.CX.01-Codex-Engine.md) (GPT sessions). **Draft, 2026-12-03.**

## Actors

- **User**: the person at this PC.
- **Supervisor**: a session that orchestrates workers.
- **Worker**: a session a supervisor starts with `spawn_session`, `send_to_session`, `orchestrate_parallel` or `orchestrate_pipeline`.
- **Daemon**: it keeps the turn journal and runs the recovery pass at its start.
- **CLI**: the `claude` process of a Claude turn, or the Codex app-server of a GPT turn.
- **WPF client** and **Tessyn Web**: they show the SYSTEM line and the **Resumed** label.

## Preconditions

- Settings > General > After a restart is at its defaults (resume on, maximum age 24 hours, 1 attempt) unless a use case says otherwise.
- The project `C:\Projects\Personal\Tessyn` is registered. The `claude` CLI is installed and signed in.
- The turn journal is the folder `%AppData%\TessynDesktop\turn-journal\` (FR.36.1).
- Times in the examples: the daemon stopped at 14:05 and started again at 14:12.

---

## UC.RCV.01 — A worker interrupted by a PC restart

**Trigger:** a supervisor started two workers with `orchestrate_parallel`. While they run, the PC restarts (a Windows update).

1. Each running turn had a journal record from the moment it started (state `running`), with the session id from the CLI's `init` event, the pid and the process start time, and the route of its result (the supervisor and the worker name).
2. The PC restarted, so every CLI process died with it. The records stayed on disk.
3. The daemon starts at 14:12. After the scheduler and the elevated-run reconcile, recovery loads the records of the earlier run and finds no live process (the pids do not match any running process with that start time).
4. The reason is "the PC restarted" (the boot time is later than the interruption time). The records are young enough, the attempt is 0, the sessions exist: both are resumed.
5. Each worker session gets the SYSTEM line `[Interrupted] This turn stopped at 14:05 because the PC restarted. Resuming it.`
6. After 15 s, workers resume first. Each runs a headless turn with source `resumed`, `--resume` and the conversation id from the record, and the base prompt of FR.36.4. The worker's USER entry shows the teal **Resumed** label.
7. The CLI repairs the interrupted tool call itself. The worker checks what was done and goes on.
8. Each worker's final answer reaches the supervisor as a Mailbox Delivery: `[Worker finished] {name}` with the note `Worker '{name}' result (resumed after a restart)`. No barrier document is rebuilt.

**Outcome:** the supervisor gets both results although the PC restarted, and the User did nothing.

**Alternative A1, the worker's caller wanted `detail: "brief"`:** the record holds it, so the delivered result is capped as FR.15.21 says.
**Alternative A2, a worker that was started by `spawn_session`:** its first turn is resumed the same way; the delivery goes to the supervisor named in the record.

---

## UC.RCV.02 — A supervisor and its workers interrupted together

**Trigger:** the daemon is stopped by Restart daemon while a supervisor waits and two of its workers run.

1. The orderly stop keeps all three records and marks them `stoppedBy: "restart"`. The reason is "Tessyn restarted".
2. Recovery orders the turns: the workers first, deepest first, then the supervisor. At most `MaxConcurrentWorkers` turns resume at once.
3. The supervisor's resume prompt is the base plus `These workers of yours were also interrupted and are being resumed; their results will reach you as worker results. Do not send their tasks again: {names}.`
4. The workers finish and their results arrive as deliveries. The supervisor's turn goes on without sending their tasks again.

**Outcome:** no duplicate sends, no lost results.

**Alternative A1, only the supervisor is interrupted:** its prompt is the base only, plus the composed prompt when it was handling a delivery.

---

## UC.RCV.03 — The User's own turn

**Trigger:** the User sent a message in the desktop client (or Tessyn Web, or Telegram) and the daemon crashed while the turn ran.

1. The turn had a record (path interactive or headless, source `user`, `web` or `telegram`). No result route.
2. At the next start, the reason is "Tessyn stopped unexpectedly" (no `stoppedBy`, the PC did not restart).
3. The session gets `[Interrupted] This turn stopped at {HH:mm} because Tessyn stopped unexpectedly. Resuming it.` and the turn resumes with the base prompt and the `Resumed` label.
4. The model continues, using the CLI's own repair of the interrupted call.

**Outcome:** the User comes back to a session that continued. They were told by one SYSTEM line, with no pop-up, toast or Telegram message.

**Alternative A1, the User stopped the turn before the crash:** a Stop deleted the record (FR.36.1), so nothing is resumed and nothing is written.

---

## UC.RCV.04 — An interrupted mailbox delivery

**Trigger:** a supervisor was running a turn that handled a delivery (a worker result, a schedule or an elevated-run outcome), and the daemon stopped.

1. The delivery row was removed before its turn ran, so the journal record is the only copy. It holds the clean prompt and the full composed prompt with its note.
2. At the next start the turn is resumed. Its prompt is the base plus `You were handling this when it stopped:\n{composed prompt}`. A worker's result is thereby not lost.

**Outcome:** the schedule, the delivery or the outcome is handled although its row was gone.

---

## UC.RCV.05 — A queued send

**Trigger:** the User sent a second message while a turn ran. It was queued behind the running turn. The daemon then stopped.

1. The queued send had a record in state `queued` (FR.36.1). Its old USER entry is in the transcript.
2. At the next start the session gets `[Interrupted] A message waiting to be sent was held when Tessyn stopped at {HH:mm} because {reason}.` followed by the resume sentence.
3. The session's interrupted turn (if any) resumes first. Then the queued send is sent as `[Resumed] This message was waiting to be sent when Tessyn stopped at {HH:mm} ({reason}); it is sent now:\n{clean prompt}`. The queued sends keep their order.

**Outcome:** the message is not lost and is not sent twice.

---

## UC.RCV.06 — A pipeline item that continues its stages

**Trigger:** an `orchestrate_pipeline` item was in its first of three stages when the daemon stopped.

1. The record holds the stages still to run, with `{{item}}` filled in, and the last stage's `outputFormat`.
2. The item's stage is resumed with source `resumed`.
3. When it finishes, the remaining stages run one after another as turns with source `orchestrated`.
4. The last stage's result is delivered to the supervisor as a Mailbox Delivery.

**Outcome:** the item reaches its last stage as if nothing had happened. The pipeline's barrier document is not rebuilt: each item's result arrives by itself.

---

## UC.RCV.07 — An orphan CLI that is waited for, then stopped

**Trigger:** the daemon crashed. The `claude -p` process of a turn kept running (a Claude CLI orphan is not stopped by its broken pipes).

1. At the next start, recovery finds the record's pid alive and the process start time matching.
2. Resuming now would fork the CLI's JSONL silently, so recovery waits up to 120 s for the process to finish its turn and exit.
3. The orphan exits after 8 s. The turn is already complete in the JSONL; recovery resumes the conversation, and the model finds the work done.
4. When an orphan does not exit within 120 s, recovery stops it and its children, and then resumes.
5. Every orphan is logged, with whether it was waited for or stopped.

**Outcome:** a surviving orphan never writes to the same conversation as the resumed turn.

**Alternative A1, a pid reused by another program:** the start time does not match, so the process is not an orphan and is left alone.

---

## UC.RCV.08 — A Codex worker

**Trigger:** a GPT worker (Codex engine) was running when the daemon stopped.

1. The record holds the Codex thread id and the app-server process.
2. The app-server exits within about 4 s when its stdin closes, so there is no long wait: recovery waits 5 s, checks that the process is gone and stops it if not.
3. The turn resumes with `thread/resume`, then `turn/start`, with the base prompt. The worker's result is delivered to the supervisor as in UC.RCV.01.

**Outcome:** GPT workers survive a restart as Claude workers do.

---

## UC.RCV.09 — Streaming sessions

**Trigger A, a running turn:** a streaming session (FR.19) was running a turn, or a redirected headless turn, when the daemon stopped.

1. The turn is journaled and is resumed like any turn. The resumed turn starts a **new** persistent process.
2. The SYSTEM line adds `Its streaming process ended; its background tasks were stopped.`

**Trigger B, an idle session with background tasks:** a streaming session was idle, but a background task (for example a long build) was running in its CLI.

1. While the CLI reported tasks in `background_tasks_changed`, the daemon kept a record of kind `backgroundTasks` with the task ids and descriptions.
2. At the next start the session is resumed with `[Resumed] Your streaming process ended at {HH:mm} because {reason}, and the background tasks running in it were stopped: {task descriptions}. Check them and restart what you still need.`

**Alternative A1, the tasks finished before the stop:** the list was empty, so the record was removed and nothing is resumed.
**Alternative A2, the User turned streaming off or stopped the session:** the record is removed (a normal end).

**Outcome:** a streaming session is not forgotten, with or without a running turn.

---

## UC.RCV.10 — Turns that are not resumed

**Trigger:** the recovery pass finds records that must not be resumed. Each gets one SYSTEM line, with `Send a message to continue.` at its end.

| Case | The line says |
|---|---|
| The interruption is older than the maximum age (the PC was off for two days) | `Not resumed: it is older than 24 hours.` |
| The turn was already resumed once and was interrupted again | `Not resumed: it was interrupted again after being resumed.` |
| The User turned resuming off in Settings | `Not resumed: resuming interrupted turns is off in Settings.` |
| The session no longer exists | No line (logged only) |

**Outcome:** the User sees why a session did not continue and can send a message to continue it by hand.

---

## UC.RCV.11 — The Settings section

**Trigger:** the User opens Settings > General and finds the section **After a restart**.

1. It shows the check box **Resume interrupted turns** (on), **Maximum age (hours)** (24) and **Resume attempts per turn** (1).
2. The User changes the age to 48 and clicks Save. The new value applies from the next recovery pass.
3. Closing the window with an unsaved change in the section asks first (FR.4.7).
4. Tessyn Web shows no such section (loopback only, FR.20.10).

**Outcome:** the User decides how far back and how often the daemon resumes.

---

## UC.RCV.12 — The Resumed label

**Trigger:** the User opens a session whose turn was resumed.

1. The USER entry of the resumed turn is teal with the label **Resumed**, in WPF and in Tessyn Web, as **Scheduled** and **Supervisor** entries are.
2. The Telegram mirror treats it as a scheduled input.

**Outcome:** the User can tell at a glance that Tessyn, not they, sent this input.
