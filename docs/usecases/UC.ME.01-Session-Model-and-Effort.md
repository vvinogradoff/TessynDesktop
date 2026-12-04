# UC.ME.01 — The session's model and effort

Related requirement: [FR.12.35](/docs/requirements/FR.12-Input-and-Composer.md). Test cases: [TC.ME.01](/docs/testcases/TC.ME.01-Session-Model-and-Effort.md).

## Actors

- **User** — picks a model or effort in the command bar of a session, on the desktop or the web.
- **Daemon** — keeps the session's settings and runs its turns.

---

## UC.ME.01 — The effort picked for a session stays

**Trigger:** the user picks **Max** in the Effort selector of a session and sends.

1. The turn runs with `--effort max`.
2. Tessyn stores Max as the session's effort.
3. Later the user restarts Tessyn, or the client updates itself, and opens the session.
4. The Effort selector shows **Max**. The user sends without touching it, and the turn runs with `--effort max`.
5. The session's other turns (scheduled turns, worker results, Telegram replies) also run with Max.

**Outcome:** the selector and the turns agree. The effort no longer falls back to the CLI default after a restart.

---

## UC.ME.02 — Back to Default

**Trigger:** the user picks **Default** as the model or effort of a session that has its own value or, for the model, inherits one from the directory or the app.

1. The send runs without `--model` (or `--effort`).
2. Tessyn stores Default as the session's choice. Later sends without a pick run without the flag, and the selector shows Default.

---

## UC.ME.03 — A session that has no effort of its own yet

**Trigger:** the user opens a session that existed before this change, or that was created without an effort.

1. The Effort selector shows Default, and sends run without `--effort`, as they did before.
2. The user picks Max once; from then on UC.ME.01 applies.

---

## UC.ME.04 — Reload a session (FR.11.15, draft 2026-12-03)

**Trigger:** a session in Streaming Session Mode seems stuck, or its process should pick up a changed environment; the user presses **Reload session** (↻, right of Compact now).

1. No dialog appears. The button is disabled while the call runs.
2. The daemon stops the session's live streaming process (a pending turn fails as after Stop) and forgets the session's cached resumable flag.
3. The conversation is kept: the next send starts a new process that resumes the same Claude session id.
4. With no live process the button still works: only the cached flag is cleared.

**Outcome:** the client process is restarted without losing the conversation; the model, effort, profile and Tools controls are enabled again (UC.ME.05).

---

## UC.ME.05 — Selectors follow the model and the live process (FR.11.16, draft 2026-12-03)

**Trigger:** the user picks a model, or a streaming process of the open session starts or ends.

1. An API or local (Ollama) model is picked: the Profile selector is disabled, its value stays shown.
2. A model that offers no effort is picked: the Effort selector is disabled and shows its current value (Default).
3. A Claude model with efforts is picked: both are enabled again.
4. While the session's streaming process is alive, Model, Effort, Profile and Tools are disabled. When the process ends (output ends and it exits, Streaming off, Stop, Reload session) they are enabled again with the same values.

