# TC.ST.01 — Stop, hold and the queue strip

Related requirements: [FR.12.38–FR.12.40](/docs/requirements/FR.12-Input-and-Composer.md), [FR.15.25](/docs/requirements/FR.15-Agent-Orchestration.md). Use cases: [UC.ST.01](/docs/usecases/UC.ST.01-Stop.md). Issue: [ISSUE.018](/docs/issues/ISSUE.018.stop-does-not-stop-queued-turns.md).

Each test case names its suite. Every case below must be red on master `7d789a25` before the fix (except TC.ST.01.12, which guards existing behaviour) and green after it.

## Integration tests (xUnit, `TessynDesktop.Tests`)

The test sessions use the existing fake engine or fake `claude` with a turn that blocks until released, so that turns can be queued deterministically.

### TC.ST.01.1 — One Stop cancels every queued source (both turn paths) — FR.12.38; UC.ST.01.1
- `Stop_CancelsRunningHeadlessTurn_AndQueuedWebSend_NoneStarts` — the ISSUE.018 regression. A web `session.send` runs; a second one is queued; Stop. The second never runs: no USER entry, no process, and no `turn.completed` with `ran: true` for it. As today, a queued send may already have reported `turn.started` with status queued.
- `Stop_CancelsQueuedSends_OfEverySource`:
  - a theory over the sources: typed (`turn.send`), web (`session.send`), Focus answers (`attention.reply`), Telegram, `send_to_session` (wait mode), a fired schedule, a resumed turn (FR.36);
  - each one is queued behind a running turn, and after Stop none of them runs.
- `Stop_RunningInteractive_QueuedHeadless_AndViceVersa` — mixed paths in both orders.
- `Stop_RaceWithLockHandover_QueuedTurnNeverStarts`:
  - the running turn ends at the same moment Stop is called (released from the test with a barrier, repeated 200 times);
  - the queued turn never runs and never spawns a process (stop generation, FR.12.38 step 1).
- `Stop_StreamingSession_KillsProcess_QueuedTurnsDoNotStartOneShot` — after the kill, no one-shot `claude` process is started for any queued turn.
- `Stop_JournalRecordsOfQueuedTurns_AreDeleted` (FR.36.1) — no record of a cancelled queued turn remains, and recovery after a simulated crash resumes nothing.

### TC.ST.01.2 — Transcript lines and the preamble — FR.12.38
- `Stop_WritesOneNotSentLine_ListingSourcesAndFirstLines` — the exact format `[Stopped] Not sent (<n>): <source> "<first line ≤80>"; …`, in queue order, with source labels `you`, `web`, `Focus answers A<ids>`, `Telegram`, `'<supervisor>'`, `schedule`.
- `Stop_NothingQueued_WritesNoNotSentLine`.
- `Stop_StreamingTurn_PartialAnswerIsKept_ThenInterruptedLine` — the partial assistant text streamed before the Stop is in the transcript (the 2026-12-19 side effect).
- `ContextPreamble_LeavesOutMessagesListedAsNotSent` (FR.11.11) — a typed USER entry that a Stop cancelled is not in the rebuilt context.

### TC.ST.01.3 — Focus answers reopen — FR.12.38, FR.12.40; UC.ST.01.1, UC.ST.01.4
- `Stop_QueuedFocusAnswers_ReopenItems_AnswersKeptAsDrafts` — the items are open again, and the reply drafts hold the answers, including questionnaire answers.
- `QueuedFocusAnswers_AreNotAnsweredUntilTheirTurnStarts` — the item state is queued with its position, and becomes answered when the turn starts.
- `Remove_QueuedFocusAnswers_ReopensOnlyThoseItems`.

### TC.ST.01.4 — Cascade to workers — FR.12.38 step 6; UC.ST.01.2
- `Stop_Supervisor_StopsRunningAndQueuedTurnsOfWholeSubtree` — depth 2; every node ends idle and on hold.
- `Stop_Supervisor_WorkerLines_NameTheStoppedSupervisor`.
- `Stop_Supervisor_WorkerCancelledResults_DoNotStartSupervisorTurn` — no Mailbox Delivery fires for the supervisor; anything created is held.
- `Stop_Result_CountsNotSentHeldAndWorkersStopped` — `turn.stop` and `session.stop` return `stopped`, `notSent`, `held`, `workersStopped`.

### TC.ST.01.5 — Hold after Stop (`SchedulerServiceTests` and the stop service) — FR.12.39; UC.ST.01.3
- `Hold_MailboxDeliveryForHeldSession_DoesNotFire_StaysListedAsHeld`.
- `Hold_OneShotScheduleAndSendLater_DoNotFire_AreHeld`.
- `Hold_CronFireDuringHold_IsSkippedAndLogged_ScheduleRearms`.
- `Hold_ReleasedByPersonMessage_MessageRunsFirst_ThenHeldItemsAsOneMergedTurn` — a theory over the sources typed, web, Focus answers and Telegram.
- `Hold_ReleasedBySupervisorSendToSession`.
- `Hold_NotReleasedByScheduleOrMailbox`.
- `Hold_DeliverNow_ReleasesAndRuns`; `Hold_Discard_DeletesItem_NothingDelivered`.
- `Hold_PersistsAcrossDaemonRestart_RecoveryResumesNothingForHeldSession` (FR.36).
- `Stop_OnSessionAlreadyOnHold_StaysOnHold`.

### TC.ST.01.6 — `stop_session` parity — FR.15.25; UC.ST.01.6
- `StopSession_DoesWhatStopDoes` — the same scenario as TC.ST.01.1 and TC.ST.01.4, run through the MCP tool. It cancels a running **interactive** turn and kills the streaming process, which it cannot do today.
- `StopSession_ResultText_ListsWhatWasDone_PartsWithNothingOmitted`; `StopSession_NothingRunning_NothingToStopText_SessionStillOnHold`.
- `StopSession_OnSelf_Refused` — `A session cannot stop itself; finish the turn instead.`; nothing is stopped.
- `StopSession_SupervisorStoppedWorkers_SendNoEchoDelivery`; `UserStoppedWorker_StillReportsToSupervisor` — the supervisor is not on hold, so that delivery runs.
- `SendToSession_WaitingOnStoppedSession_ReturnsCancelledAtOnce`; `OrchestrateParallel_ItemOnStoppedSession_CountsAsFailed`.
- `StopSession_OwnershipChecks_Unchanged` (FR.16); `StopSession_UnknownId_PassedOn` (FR.15.13).

### TC.ST.01.7 — The queue: remove and order — FR.12.40; UC.ST.01.4
- `Queue_ListsItemsInRunOrder_WithSourceFirstLineAndTime`; `Queue_HeldItemsListedAfterQueued`.
- `Queue_Remove_CancelsOnlyThatItem_WritesItsNotSentLine`.
- `Queue_Changes_PublishSessionQueueChanged` — on queue, start, remove, Stop, hold and release.

### TC.ST.01.8 — Send now — FR.12.40; UC.ST.01.5
These tests use the fake `claude` executable. It is extended to echo stdin lines as `isReplay` user events and to absorb a mid-turn message, or produce a follow-on `result`, as the 2026-12-19 spike recorded.
- `SendNow_StreamingTurnDuringToolCall_InjectsIntoLiveProcess_TurnNotStopped` — the line carries a `uuid`; the USER entry with `(sent during the turn)` is written at once; one `turn.completed`.
- `SendNow_StreamingTurnDuringFinalAnswer_FollowOnResult_CountedAsSameTurn` — the turn completes only at the `result` with nothing outstanding; `context.Active` stays set; no background run.
- `SendNow_DoesNotOrphanThePendingTurn` — the running turn's await completes.
- `SendNow_NextQueuedPromptNotWrittenBeforeOutstandingInjectionResolved` — results don't shift by one (spike point 4.3).
- `SendNow_ConcurrentWrites_AreSerialised`.
- `SendNow_OneShotOrCodexTurn_StopsRunningTurnOnly_RunsMessageNext_NoCascadeNoHold`.
- `StreamingProcess_StartedWithReplayUserMessages`.

### TC.ST.01.9 — Wire contract (`Contract\…WireTests`) — FR.12.38–FR.12.40
- `turn.stop` and `session.stop` return the result fields.
- The queue read, remove, send-now, deliver and discard methods are web-callable.
- `session.queue.changed` arrives on the stream.
- The shapes follow `tdcp-spec.md` once it is updated.

## WPF unit tests (`TessynDesktop.WPF.Tests`)

### TC.ST.01.10 — Composer and strip view models — FR.12.29, FR.12.40
- `StopVisible_WhenTurnRunningOrQueued_OrWorkerRunning`.
- `QueueStrip_RowsFollowSessionQueueChanged_HiddenWhenEmpty`.
- `SendNowLabel_IntoRunningTurn_WhenStreamingProcessLive_ElseStopsRunningTurn`.
- `StopNotice_ShowsCounts_NotWrittenToTranscript`.
- `FocusItem_QueuedState_ShowsPositionAhead`.

## WPF E2E (`TessynDesktop.WPF.E2E.Tests`, run with `tools\e2e\Run-WpfE2E.ps1`)

### TC.ST.01.11 — Stop with a queue, end to end — UC.ST.01.1, UC.ST.01.4
1. A session runs a blocking turn.
2. Type and send two messages; the strip shows two rows and the live row shows `2 queued`.
3. Press **Remove** on the first row.
4. Press Stop.
5. Expected:
   - the session is idle;
   - the transcript has two `[Stopped] Not sent (1)` lines: one for the removed message (written by Remove) and one for the message the Stop cancelled;
   - the strip is gone;
   - the notice shows the counts;
   - no further turn starts within 10 s.

### TC.ST.01.12 — Stop on an idle session with no workers
Stop is not shown. This guards existing behaviour.

### TC.ST.01.13 — Send now into a streaming turn — UC.ST.01.5
1. A streaming session's fake turn is in a tool call. A queued message shows **Send now (into the running turn)**.
2. Press it.
3. Expected:
   - the USER entry carries `(sent during the turn)`;
   - the turn continues and ends once;
   - the strip is empty.

## Messages into a running streaming turn (integration tests, `RunningTurnInjectorTests`)

### TC.ST.01.15 — Messages join the running turn — FR.12.41, UC.ST.01.7
1. A streaming session's fake turn runs. Send a typed message, a web message and Focus answers.
2. Expected: all three are written into the turn in that order, the item is answered, nothing is stopped and no second turn starts.
3. A worker of the session sends it a message (wait and async). Expected: it joins with the worker's name; the worker is not woken by an echo.

### TC.ST.01.16 — What waits for its own turn — FR.12.41
- A supervisor's task, a Telegram message, a schedule and a slash command stay queued while a later web message joins.
- A one-shot turn takes nothing. With a queued profile switch nothing joins.
- A turn that takes nothing yet is tried again; the order holds.

### TC.ST.01.17 — No message is lost before the confirmation — FR.12.41
- The journal record stays until the echo.
- The turn ends without the echo: the messages run as their own turns, in order, with a SYSTEM line each.
- Stop before the echo: the message is listed as not sent and its Focus item is open again.
- The process dies: each message is reported exactly once (`SendNowInjectionTests`).

### TC.ST.01.18 — The strip without messages between sessions — FR.12.42
A worker's message, worker results and a held result are not listed; the User's own message is.

## Tessyn Web (SPA tests, `Tessyn.Web.E2E.Tests`)

### TC.ST.01.14 — Web strip and Stop — FR.12.40, FR.25
- **SPA unit tests:**
  - the strip renders from the queue events, with Remove and Send now;
  - Stop shows the notice;
  - Focus cards show `Queued (n ahead)`.
- **Web E2E against a test daemon:**
  1. Send twice from the web while a turn runs.
  2. Press Stop.
  3. Expected: the session is idle, the not-sent line is in the transcript, and no turn starts afterwards.
