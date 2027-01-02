# UC.ST.01 — Stop a session and everything queued behind it

Related requirements: [FR.12.38–FR.12.40](/docs/requirements/FR.12-Input-and-Composer.md) and [FR.15.25](/docs/requirements/FR.15-Agent-Orchestration.md). Background: [ISSUE.018](/docs/issues/ISSUE.018.stop-does-not-stop-queued-turns.md).

## Actors

- **User** — presses Stop in WPF or Tessyn Web, sends messages, answers Focus items, and uses the queue strip.
- **Session S** — the session being stopped. It may run in Streaming Mode (FR.19) or one-shot.
- **Supervisor** — a session that orchestrates workers with `send_to_session` and stops them with `stop_session`.
- **Worker** — a session in S's subtree (`SupervisorNodeId` chain).
- **Scheduler** — fires schedules (FR.14) and Mailbox Deliveries (FR.15.3).

## Preconditions

- S is a session in the tree. For UC.ST.01.4–UC.ST.01.6, `AgentToolsEnabled` is true.

---

## UC.ST.01.1 — Stop with messages queued behind the running turn

**Trigger:** S runs a turn, and messages from several sources wait behind it: one typed in WPF, one sent from Tessyn Web, Focus answers sent from the phone, and a `send_to_session` from S's supervisor.

1. The User presses Stop (WPF or Web).
2. Tessyn marks S stopped before anything else, so no queued message can start in between (FR.12.38 step 1).
3. The running turn is cancelled and its streaming process, if any, is killed. Any partial answer stays in the transcript, followed by `[Interrupted by user]`.
4. Every queued message is cancelled. One SYSTEM line lists them: `[Stopped] Not sent (4): you "…"; web "…"; Focus answers A13, A14 "…"; '<supervisor>' "…"`.
5. Focus items A13 and A14 reopen, with the answers kept as drafts.
6. The supervisor's waiting `send_to_session` returns `Cancelled: '<S>' was stopped.`
7. S goes on hold (UC.ST.01.3), and S's running state ends.
8. A notice above the input box reads "Stopped. 4 messages not sent."

**Outcome:** after one Stop, S runs nothing. No queued message starts a new process, and nothing the User sent is silently lost.

---

## UC.ST.01.2 — Stop a supervisor whose workers are running

**Trigger:** S has three workers. Two are running, and one has a queued message from S.

1. The User presses Stop on S. Stop is offered even when S itself is idle, because its workers run (FR.12.38).
2. S's own turn and queue are stopped as in UC.ST.01.1.
3. Each worker in the subtree is stopped the same way. Each writes `[Stopped] by '<S>' being stopped`, followed by its own not-sent list when it had one.
4. The workers' cancelled turns create no Mailbox Delivery that would start S again, because S is on hold. Any worker result that does arrive is held.
5. The notice reads "Stopped. 1 message not sent, 3 workers stopped."

**Outcome:** the whole subtree is idle after one Stop.

---

## UC.ST.01.3 — Deliveries and schedules after a Stop wait for the User

**Trigger:** S was stopped (UC.ST.01.1). Afterwards a worker result arrives for S, a *Send later* schedule falls due, and a cron schedule fires.

1. The worker result and the *Send later* message are held. They appear in the queue strip under **Held after Stop**. No turn starts.
2. The cron fire is skipped and logged, and the cron schedule re-arms.
3. The daemon restarts. S is still on hold, and FR.36 recovery resumes nothing for S.
4. The User sends a new message to S. It runs first. Then the held items run as one merged turn (FR.15.12).
5. Alternatively, the User presses **Deliver now** on a held item, which releases the hold and runs it, or **Discard**, which deletes it.

**Outcome:** after a Stop, S starts again only when a person (or its supervisor) gives it work. Held results are not lost.

---

## UC.ST.01.4 — See and manage the queue

**Trigger:** S runs a long turn. The User sends a correction, and then two Focus answers arrive from the phone.

1. The queue strip appears above the input box (WPF and Web), with three rows in run order: source, first line, and time queued.
2. In the Focus panel, the answered items show `Queued (1 ahead)` and `Queued (2 ahead)`. They don't count as answered yet.
3. The User presses **Remove** on one Focus-answer row. That message is cancelled, the SYSTEM line names it, and its items reopen with the answers as drafts.
4. The strip disappears when the queue is empty.

**Outcome:** the User always sees what will run next and can drop any of it.

---

## UC.ST.01.5 — Send a correction into the running turn

**Trigger:** S runs in Streaming Mode and is in the middle of tool calls. The User has typed "Stop doing X, do Y instead", and it is queued.

1. The row's button reads **Send now (into the running turn)**. The User presses it.
2. The message is written into the live process. Its USER entry appears at once with `(sent during the turn)`. The running turn is not stopped.
3. The model reads it with its next tool result and changes course in the same turn.
4. If the model was already writing its final answer, the CLI runs the message right after. Tessyn shows this as one turn, which ends only when the injected message has its answer.
5. For a one-shot or Codex session, the button reads **Send now (stops the running turn)**. Pressing it stops only the running turn (no cascade, no hold) and runs the message next.

**Outcome:** a correction reaches the model without the User having to stop the work.

---

## UC.ST.01.6 — A supervisor stops a worker

**Trigger:** a Supervisor calls `stop_session` on one of its workers W.

1. W is stopped as in UC.ST.01.1, with its own subtree as in UC.ST.01.2, and goes on hold.
2. The tool result reads: `Stopped 'W' (<id>): running turn cancelled; …; deliveries held until its next message.`
3. The Supervisor gets no Mailbox Delivery about W being stopped.
4. A later `send_to_session` from the Supervisor to W releases W's hold and runs.
5. If the Supervisor passes its own id, the call is refused: `A session cannot stop itself; finish the turn instead.`

**Outcome:** a supervisor can halt a worker completely, with the same effect as the User's Stop.

---

## UC.ST.01.7 — Messages reach a running streaming session

**Trigger:** S runs in Streaming Mode in a long turn. The User answers Focus items, and a worker of S reports (FR.12.41).

1. The answers are written into the running turn. The items count as answered; nothing is stopped.
2. The worker's message is written into it too, with the worker's name. The User does not see it in the queue strip (FR.12.42).
3. The model reads both at its next step.
4. If the process dies before it has read them, both run as their own turns afterwards.

**Outcome:** a session in a long turn gets what it waits for, and no message is lost.
