# UC.CX.01 — GPT sessions through the Codex CLI

Related requirements: [FR.33.1–FR.33.20](/docs/requirements/FR.33-Codex-Engine.md); amends FR.12, FR.15, FR.16, FR.18 (see the amendment table of FR.33). Wire: tdcp-spec 10.A14. Test cases: [TC.CX.01](/docs/testcases/TC.CX.01-Codex-Engine.md). **Draft, 2026-11-22.**

## Actors

- **User**: the person at this PC. They have a ChatGPT plan (Plus or Pro) and a Claude plan.
- **Supervisor**: a session on Opus or Fable that orchestrates workers.
- **GPT session**: a session whose model is a GPT model, run by the Codex engine.
- **Daemon**: the daemon resolves the engine and runs one `codex app-server` per ChatGPT profile.
- **Codex**: the Codex CLI the User installed (`codex app-server`).
- **WPF client** and **Tessyn Web**: they show the sessions.

## Preconditions

- Codex 0.171.x is installed (`winget install OpenAI.Codex`, the official installer, or npm), and Settings > General shows `Codex 0.171.0 found at …`.
- Agent tools are enabled. The project `C:\Projects\Personal\Tessyn` is registered.

---

## UC.CX.01 — Sign in a ChatGPT profile

**Trigger:** the User opens Settings > Profiles and clicks **New ChatGPT profile…**.

1. The daemon creates `%AppData%\TessynDesktop\codex-profiles\codex_1\`, starts its app-server and asks Codex to start a ChatGPT login.
2. The system browser opens the ChatGPT sign-in page. The User signs in and approves.
3. The dialog shows `Signed in as <email> (ChatGPT Plus)`. The profile appears in the **ChatGPT** group of the profile list.
4. The daemon reads the GPT models from Codex. After a moment the model picker has a **GPT (ChatGPT plan)** group.

**Outcome:** Tessyn can run GPT sessions on this ChatGPT plan.

**Alternative A1, a device code:** the User picks **Sign in with a code**. The dialog shows a code and the URL `https://auth.openai.com/codex/device`. The User enters the code on any device. If device-code login is off in the ChatGPT security settings, Codex's error is shown with a hint to turn it on.
**Alternative A2, cancelled:** the User closes the browser tab. After the User clicks Cancel, no profile is added and the folder stays empty.

---

## UC.CX.02 — The User starts a GPT session

**Trigger:** the User creates a session in the Tessyn project and picks a GPT model in the command bar.

1. The effort picker shows Default and the efforts that model supports, with Codex's descriptions. The User picks *High*. The profile picker shows only ChatGPT profiles and selects `ChatGPT · <email>`. The Streaming toggle is hidden.
2. The User sends "Summarise docs/todo.md".
3. The daemon starts the profile's app-server, if none is running, then starts a thread in the project folder and a turn with the model and effort.
4. Text streams into the session view. A tool line `$ Get-Content docs/todo.md` appears and finishes. The answer is written as an ASSISTANT entry stamped with the model and effort.
5. The status bar shows `<model> · ChatGPT plan` and the plan's two windows (for example `5h: 12% resets 16:40` and `7d: 3% resets Thu`).
6. The User sends a second message. It continues the same thread.

**Outcome:** a GPT session works like a Claude session in the tree, transcript, Focus, Telegram and web.

**Alternative A1, the plan is used up:** the turn fails with Codex's usage-limit error. The transcript gets `Codex error: …`, the session row shows the yellow limits warning with the reset time, and the bar of the exhausted window is shown in the warning colour.
**Alternative A2, stop:** the User clicks Stop. The turn ends as interrupted and the thread stays usable. Other GPT sessions on the same profile keep running.

---

## UC.CX.03 — An Opus supervisor fans out to GPT workers

**Trigger:** the Supervisor (Opus, tier 3) calls `orchestrate_parallel` with three tasks and `model` set to a GPT `sol` model id.

1. The tier check passes (Opus tier 3 against GPT `sol` tier 2).
2. Three worker sessions are created under the Supervisor, on the directory's ChatGPT profile, not on the Supervisor's Claude profile.
3. The workers run at the same time on one app-server and use cmx tools (`workflow_log`, `read_session`) under their own identities.
4. The Supervisor gets one markdown document with each worker's answer and its token counts.

**Outcome:** Claude orchestrators use the ChatGPT plan for worker turns, and every worker is a visible, resumable session.

**Alternative A1, an unknown GPT id:** the Supervisor passes an id that Codex no longer lists. The tool fails and lists the GPT models that are available. No session is created.
**Alternative A2, no ChatGPT profile:** no profile is signed in. The tool fails with `No signed-in ChatGPT profile. Sign in under Settings > Profiles.`

---

## UC.CX.04 — A GPT session orchestrates

**Trigger:** the User asks a GPT `astra` session (tier 3) to split work between a Sonnet worker and a GPT worker.

1. The GPT session calls `spawn_session` twice, once with a Sonnet model and once with a GPT model. Both calls pass the tier check.
2. The Sonnet worker runs on the Claude engine with the Claude profile of the directory. The GPT worker runs on the GPT session's ChatGPT profile.
3. Results come back through `send_to_session` in async mode as Mailbox Deliveries. Those deliveries are turns on the GPT session, merged while it is busy.
4. The GPT session pins an ask in the Focus view with `post_attention`.

**Outcome:** GPT sessions are full supervisors.

---

## UC.CX.05 — Moving a session to the other engine

**Trigger:** a Claude session hit the Claude 5-hour limit. The User picks a GPT model for it.

1. On the next send the daemon detaches the Claude conversation, keeping its id, and starts a Codex thread seeded with the transcript.
2. The transcript shows `Engine changed: Claude -> Codex (GPT). The conversation continues from the transcript.` and then the answer.
3. Later the User picks the Claude model again. The same thing happens in reverse.

**Outcome:** the User can keep working when one plan is exhausted.

---

## UC.CX.06 — Codex is missing or changes

1. Codex is not installed. Settings > General says `Codex not found. Install it with: winget install OpenAI.Codex`. The model picker has no GPT group, and the tools reject GPT ids with that message.
2. The User upgrades Codex to a newer version. Settings shows the "newer than the tested" note, and GPT sessions keep working.
3. The app-server crashes during a turn. The transcript gets `Codex stopped unexpectedly (exit <code>). Send again to continue.`, and the next send starts a new process and resumes the thread.
