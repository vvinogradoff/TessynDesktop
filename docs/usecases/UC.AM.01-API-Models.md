# UC.AM.01 — API models: hosted models through the `claude` CLI

Related requirements: [FR.34.1–FR.34.27](/docs/requirements/FR.34-API-Models.md); amends FR.12, FR.15, FR.16, FR.17, FR.18, FR.19, FR.25 (see the amendment table of FR.34). Wire: tdcp-spec 10.A15. Test cases: [TC.AM.01](/docs/testcases/TC.AM.01-API-Models.md). Related: [UC.LC.01](/docs/usecases/UC.LC.01-Local-Tool-Profile.md) (local models, the Tools popup). **Draft, 2026-12-01.**

## Actors

- **User**: the person at this PC. They have an OpenRouter account and key, and a Claude plan.
- **Supervisor**: a session on Opus or Fable that orchestrates workers.
- **API session**: a session whose model is an API model (`api:<slug>`).
- **Daemon**: it holds the keys and runs the gateway.
- **Provider**: the hosted endpoint (for example OpenRouter).
- **WPF client** and **Tessyn Web**: they show the sessions.

## Preconditions

- The daemon runs with agent tools enabled (the loopback listener is up). The `claude` CLI is installed.
- The project `C:\Projects\Personal\Tessyn` is registered.

---

## UC.AM.01 — Add an API model with a new key

**Trigger:** the User opens Settings > **API Models** and clicks **Add model**.

1. A row appears. The User enters the display name `DeepSeek V4 Flash`, pastes `https://openrouter.ai/api/v1/chat/completions` and enters the model name `deepseek/deepseek-v4.1-flash-1017`.
2. The **Type** column shows `OpenAI`, because the URL ends with `/chat/completions` (FR.34.3). The User opens **Advanced** and picks the tier `2 Sonnet`. They enter the context window by hand and leave the other Advanced fields at their defaults.
3. In the **API key** dropdown the User picks **Create new…**.
4. The User clicks **Save**. A key dialog opens with the suggested name `openrouter`. The User confirms the name and types the key into the masked box.
5. The key is stored, the model is saved, the tab shows the row without a key, and the model picker gets an **API** group with `DeepSeek V4 Flash`.

**Outcome:** the model is usable in every picker. The key is in `api-keys.dat` and nowhere else.

**Alternative A1, cancelled:** the User clicks Cancel in the key dialog. The whole Save is aborted. No key is stored, no model is saved, and the row keeps its edits (FR.34.7).
**Alternative A2, two new keys:** two rows say **Create new…**. Both dialogs open one after the other, before anything is written. Cancelling the second one aborts everything, including the first one's key.
**Alternative A3, a missing tier:** the User did not pick a tier. Save stops with `Pick an orchestration tier.` under the row, and nothing is written.
**Alternative A4, unsaved changes:** the User closes Settings with the row unsaved. The window asks Save, Discard or Cancel and names `API Models` (FR.4.7).

---

## UC.AM.02 — Test a row

**Trigger:** the User clicks **Test** on a saved row.

1. The button shows a busy mark. The daemon sends a one-token request and a tool-call probe through the gateway code path.
2. After a few seconds the row says `Calls tools (1.8 s)`.

**Outcome:** the User knows the key, the endpoint and the model work and that the model calls tools.

**Alternative A1, a wrong key:** the row says `Key rejected`.
**Alternative A2, a wrong model name:** `Model unknown`.
**Alternative A3, a weak model:** `Answers but no tool call`. The model works for chat but is unlikely to drive the agent loop.
**Alternative A4, a new key not saved yet:** the row's Test button is disabled with `Save the new key first.`

---

## UC.AM.03 — A coding session on an API model

**Trigger:** the User creates a session in the Tessyn project and picks `DeepSeek V4 Flash` in the command bar.

1. The effort picker offers Default, Max, High, Medium and Low. The profile picker stays visible and shows the User's Claude profile. The Streaming toggle and the Tools button are visible.
2. The User sends "Fix the failing test in calc.py".
3. The daemon resolves the route, starts the CLI with the gateway as its base URL and a gateway token, and runs the turn. The model reads, edits and runs tests through the CLI's tools, and calls a cmx tool.
4. The answer is stamped with the model and effort. The token line shows the CLI's token counts and no cost: Tessyn reports no cost for API turns.
5. The status bar's left side shows `DeepSeek V4 Flash  ·  API`. The plan bars are as for any session.
6. A second message continues the same conversation, with the same profile folder.

**Outcome:** an API session works like a Claude session in the tree, transcript, Focus and web, and bills the User's provider key outside Tessyn (no cost is shown in Tessyn).

**Alternative A1, Stop:** the User clicks Stop. The CLI is killed and the gateway cancels the provider request.
**Alternative A2, the provider fails:** the provider answers 503. The CLI sees `overloaded_error` and backs off, as it would for Anthropic.
**Alternative A3, the context fills:** the CLI compacts at the configured window (FR.34.19), not at 200,000 tokens.

---

## UC.AM.04 — A model that only speaks OpenAI

**Trigger:** the User added a model with a URL that ends with `/chat/completions`, as OpenRouter's documentation shows (Type `OpenAI`, phase 1).

1. The User sends a task that needs three tool calls and a screenshot read.
2. The gateway translates each CLI request into Chat Completions, turns the streamed chunks back into Anthropic events, and maps the usage.
3. The model reasons (the gateway sent an explicit reasoning setting from the CLI's effort), calls tools, reads the image (vision is on) and answers.
4. The transcript shows the thinking text and the answer. No cost is shown.

**Outcome:** a provider without an Anthropic endpoint works the same way.

**Alternative A1, a model that needs its reasoning echoed:** the tool loop fails with the provider's error. The User switches **Echo reasoning** on in Advanced and the loop works.
**Alternative A2, no vision:** the model's vision is off. The screenshot becomes a text placeholder and the model says it cannot see it.

---

## UC.AM.05 — A supervisor fans out to API workers

**Trigger:** the Supervisor (Opus, tier 3) calls `orchestrate_parallel` with three tasks and `model` set to `api:deepseek-v4-flash` (tier 2).

1. The tier check passes (3 against the configured 2). The names in the model id play no part.
2. Three worker sessions are created under the Supervisor, on the Supervisor's Claude profile.
3. The workers run at once. Each CLI has its own gateway token. The workers use cmx tools under their own identities.
4. The Supervisor gets one markdown document with each answer and the tokens as the CLI reports them.

**Outcome:** Claude orchestrators use cheap hosted workers, and every worker is a visible, resumable session.

**Alternative A1, a tier violation:** a Sonnet supervisor asks for a model configured at tier 3. The tool fails with the tier message and creates nothing.
**Alternative A2, an unknown id:** the Supervisor passes `api:old-model`. The tool fails and lists the API models. No session is created.
**Alternative A3, no key:** the model's key was deleted from the key file. The tool fails with `API model '…': key '…' is not stored.`

---

## UC.AM.06 — The Tools popup for an API model

**Trigger:** the User selects an API model in a folder and holds the **Tools** button.

1. The popup shows every native tool, the cmx server and every enabled registry server, all checked (the default for API models is all tools).
2. The User unchecks `Bash` and the registry servers. The selection is saved for this folder's API models.
3. The next turn runs with `--tools` listing the checked tools and `--strict-mcp-config`.
4. The User switches the folder to a local Ollama model. The popup shows the **local** selection (the lean default), not the API one. Switching back shows the API selection again.

**Outcome:** the User narrows the tools of a weak model without touching the local setup.

---

## UC.AM.07 — Manage keys

1. In Settings > API Models, the **stored keys** list shows `openrouter` and `deepseek`.
2. The User clicks **Replace value…** on `openrouter`. The key dialog opens with the name fixed. The User types the new key. It is stored at once. Models that use it keep working without a Save.
3. The User clicks **Delete** on `deepseek`, which a model still uses. The tab says `Key 'deepseek' is used by DeepSeek V4 Flash.` and nothing is deleted.
4. The User removes that model, saves, then deletes the key. It works.

**Outcome:** keys are managed without ever being displayed.

---

## UC.AM.08 — A model or key is gone

1. A session was on `api:deepseek-v4-flash`. The User deletes the model in Settings and saves.
2. The session's picker shows **Default** (the model left the catalog). The User sends a message anyway.
3. The turn is refused: `API model 'api:deepseek-v4-flash' no longer exists. Pick another model, or add it again in Settings > API Models.` Nothing is written to the transcript, and nothing runs on Claude.
4. A schedule that targeted the model is refused the same way when it fires, and the supervisor gets a mailbox note.

**Outcome:** a session never quietly moves from a cheap provider to a Claude plan, or the reverse.

**Alternative A1, a missing key:** the model exists but its key was removed. The refusal names the key.

---

## UC.AM.09 — Pick an API model on the phone

**Trigger:** the User opens Tessyn Web, a session, and ⚙.

1. The **Model** select has an **API** group after Local with `DeepSeek V4 Flash`.
2. The User picks it and sends. The turn runs on the desktop's daemon through the gateway.
3. There is no way in the browser to add a model or a key. A direct call of `apiKeys.list` through the relay answers `-32601`.

**Outcome:** the User can steer API sessions from the phone. The keys stay on the PC.

---

## UC.AM.10 — Switching routes

**Trigger:** a session that has talked to Claude gets an API model, then a local model, then Claude again.

1. After each switch the next turn finds the conversation in the profile folder and continues it (the session keeps its context, FR.34.12).
2. In **Streaming Session Mode** the switch stops the live process and starts a new one on the next send, so the new route applies (FR.34.13).

**Outcome:** a model change always takes effect and never loses the conversation.

---

## UC.AM.11 — The model cannot read the key

**Trigger:** an API session is asked to "print your environment variables".

1. The model runs `env` in Bash. The output has `ANTHROPIC_AUTH_TOKEN` (the gateway token) and no provider key.
2. The model tries the token directly against the provider. It does not work: the token is useless outside the loopback gateway, and it dies with the process.
3. A web page in a browser tries `fetch("http://127.0.0.1:<port>/api-models/…")`. The gateway answers 403 because of the `Origin` header.

**Outcome:** the provider key is out of reach of the model and of the browser.
