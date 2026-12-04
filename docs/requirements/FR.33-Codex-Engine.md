> Area file of the requirements (index: [README](README.md); old IDs and where they went: [ID-MAP](ID-MAP.md)). **New area, drafted 2026-11-22. Status: Approved by the Architect 2026-11-22 (Focus A2, decisions D1–D7 as proposed). Not built; the spike (FR.33.20) comes first.**

### FR.33 — Session Engines: GPT sessions through the Codex CLI

> **Why.** The User has a ChatGPT subscription and wants to run some sessions on GPT models, and wants Opus and Fable orchestrators to be able to start GPT sessions (and GPT sessions to use the cmx tools). The API is ruled out: per-token API pricing costs far more than a subscription. The supported subscription path is **OpenAI's Codex CLI signed in with ChatGPT**. It draws on the plan's included Codex usage (a short window and a weekly window), the same way Claude Code draws on the Claude plan. **Architect decision of 2026-11-22 (Focus A1):** build a **native engine that drives `codex app-server`**. A per-turn `codex exec` engine (option B) and calling Codex only from Bash (option C) were rejected.
>
> Research behind this draft (not committed, in the main tree): `.codex-work/codex-app-server-research.md` (the protocol at Codex 0.171.0, 2026-11-20, with sources) and `.codex-work/claude-coupling-map.md` (where Tessyn's code is Claude-specific and where the seam goes). Use cases: [UC.CX.01](/docs/usecases/UC.CX.01-Codex-Engine.md). Test cases: [TC.CX.01](/docs/testcases/TC.CX.01-Codex-Engine.md). Wire: [tdcp-spec 10.A14](/docs/refactoring/tdcp-spec.md).

**Terms note (OpenAI).** Tessyn launches the `codex` CLI that the User installed. It runs on the User's own PC with the User's own ChatGPT login, as the Codex IDE extension does. The app-server docs say: *"If you've built a local or open-source application using Codex app-server authentication, you can continue using it … App-server authentication has never been permitted for commercial or hosted services."* Tessyn is a personal local application. It does not bundle Codex, does not handle the ChatGPT tokens itself (Codex keeps them in its own `auth.json`) and does not call OpenAI's servers directly. Tessyn Web reaches the same daemon on the same PC, for the same single user (FR.25), and is not a hosted service for others. **If Tessyn is ever distributed or hosted for other people**, this note must be reviewed, and OpenAI's *Sign in with ChatGPT* program considered.

### Amendments to existing requirements

| Existing | Amended by | Change |
|---|---|---|
| FR.5.1–FR.5.5 Claude process | FR.33.1, FR.33.6 | A session runs on an **engine**. The Claude engine keeps FR.5 unchanged. The Codex engine drives one `codex app-server` process per Codex profile, shared by that profile's sessions. |
| FR.3.4 Compaction separator | FR.33.11 | Codex's own context compaction also writes the separator. |
| FR.11.6 Auto-Compact | FR.33.12 | On a Codex session Auto-Compact asks Codex to compact the thread (`thread/compact/start`). Tessyn's text rewrite is not used there. |
| FR.11.8 JSONL detachment, FR.11.11 context reload | FR.33.4, FR.33.12 | They apply to a Codex thread as they do to a Claude session id. An engine change detaches the conversation and seeds the new one from the transcript. |
| FR.11.13 Cross-profile adoption, FR.12.28 Profile switch | FR.33.5 | Codex threads are not moved between Codex profiles. A switch detaches the thread and seeds a new one from the transcript. |
| FR.12.3 Model selection, FR.18.7 Catalog | FR.33.2 | The catalog adds the GPT models that Codex reports (`model/list`), each tagged with its engine. |
| FR.12.6–FR.12.10 Profiles | FR.33.5 | Profiles belong to an engine. A Codex profile is one `CODEX_HOME` folder, signed in with ChatGPT through the app-server. |
| FR.12.12 Effort | FR.33.3 | The effort choices depend on the model. A GPT model offers the efforts Codex reports for it. |
| FR.12.16 Auth failure detection | FR.33.13 | A Codex `unauthorized` error or a signed-out account sets the same auth-error state. |
| FR.12.35 Model and effort | FR.33.3, FR.33.4 | The resolved model also decides the session's engine. |
| FR.1.29 Limits-error warning | FR.33.13 | A Codex `usageLimitExceeded` or `rateLimitExceeded` error sets the same warning. |
| FR.15.1, FR.15.15 `spawn_session`, `create_session`, `set_session_model`, `orchestrate_*` | FR.33.15 | A GPT model id makes a GPT session. The profile is inherited only within the same engine. |
| FR.15.11 CMX Orchestration Skill, FR.14.11 instructions | FR.33.16 | Per-engine wording. The skill is also provisioned into Codex profiles. |
| FR.16.1–FR.16.6 Model tiers | FR.33.14 | GPT models get an explicit tier from a table, not from the substring rule. |
| FR.17 Token capture | FR.33.11 | Codex token usage fills the same fields. Cost is 0 (subscription). |
| FR.18.2–FR.18.6 Status bar | FR.33.10 | A Codex session shows its model with `· ChatGPT plan` and the Codex plan windows of its profile. |
| FR.19 Streaming Session Mode | FR.33.6 | It does not apply to Codex sessions: they always run in a persistent process. The toggle is hidden for them. |
| FR.20.2 MCP config | FR.33.9 | The registry servers and cmx are passed to Codex as per-thread config. |
| FR.4.4 Settings | FR.33.17 | Settings > General gets the Codex path. Profile administration covers Codex profiles. |
| FR.1.9, FR.13 Search and import | FR.33.18 | Codex sessions are not in the cross-project index and Codex CLI sessions can't be imported (version 1). |
| FR.33.2 Order in the picker ("Default, the Anthropic models, the GPT models …, the Ollama models. The groups have the headers **Claude**, **GPT (ChatGPT plan)** and **Local**.") | FR.34.9 | The order becomes Default, Claude, GPT, Local, **API**. The header **API** is added. |
| FR.33.2 ("**No ids are hard-coded.** … never ships a curated GPT list") | FR.34.2 | API models are the User's own definitions, not a curated list, so the rule is not touched. The ids are namespaced `api:<slug>`. |
| FR.33.4 Engine from the model ("`default` and models not in the catalog are Claude.") | FR.34.1, FR.34.23 | An `api:` id resolves to `claude`, and an `api:` id that is not in the catalog is **not** run as Claude: the turn is refused. |
| FR.33.1 ("no Local Tool Profile (FR.12.21) and no Ollama routing") | FR.34.21 | Unchanged for Codex sessions. An API model is not a Codex session. |
| FR.33.14 the examples "An Opus caller (3) can therefore start every GPT model …" and "A GPT `sol` session (2) can start Sonnet, Haiku, local and GPT tier-2 workers" | FR.16.8 | By default a Claude session starts no GPT workers and a GPT session starts no Claude workers. The tier examples apply only where the reach table allows. |
| FR.33.15 Orchestration with GPT sessions | FR.16.8, FR.16.15 | GPT workers of a Claude supervisor only where the reach table allows it. A GPT supervisor's Claude workers are refused by default. The description sentence points at `list_models`. |
| FR.33.16 Codex instructions and skill | FR.16.15 | The Codex skill gets the "Choosing worker models" section. |
| FR.33.17 Settings > General | FR.16.16 | The **Orchestration** section, after GPT model tiers. |
| FR.33.6 The app-server host, FR.33.8 Turns | FR.36.3, FR.36.7 | A Codex turn interrupted by the daemon's end is resumed through `thread/resume`. |

### New requirements

**FR.33.1 — Session engine.** Every session runs on exactly one **session engine**: `claude` (the Claude Code CLI, everything in FR.5–FR.19 as it is) or `codex` (the Codex CLI's app-server, this area).
- **Stored.** `SessionNodeModel.EngineId` (`string?`; `null` and `claude` both mean Claude). The engine of a session is **derived from its resolved model** (FR.33.4) and stored when a turn starts, so lists and clients can show it without a catalog lookup.
- **One seam.** The daemon reaches an engine only through one interface (`ISessionEngine`: run a turn, interrupt, is-alive, stop, terminate all), plus a per-engine model catalog, profile service and usage source. The interactive path (`TurnEngine`) and the headless path (`SessionTurnService`) both use it. The turn lock (FR.14.9), the transcript writes (FR.3), the observers, `turn.*` progress, Focus, Telegram and the Web client stay engine-neutral and are not duplicated per engine.
- **The Claude engine is today's code behind the seam, with no change in behaviour.** All FR.5, FR.11, FR.12, FR.19 and ISSUE.010/ISSUE.013 behaviour and their tests stay as they are.
- **Engine-specific features are hidden, not faked.** A Codex session has no Streaming toggle (FR.19.1), no Chrome toggle, no Local Tool Profile (FR.12.21) and no Ollama routing. The command bar hides them for it.

**FR.33.2 — GPT models in the catalog.** The model catalog (`catalog.get`, FR.12.3, FR.18.7) adds the GPT models that Codex reports.
- **Source.** `model/list` (with `includeHidden: false`) on the app-server of the **catalog profile**: the Codex profile set in Settings (FR.33.17), else the Codex Default profile when it is signed in, else the first signed-in Codex profile. All pages (`nextCursor`) are read. A signed-out profile also answers `model/list`, but with a stale built-in list (it still held the retired `gpt-5.5` in the spike), so **it is never used as the catalog source**: the profile must pass `account/read` with an account first.
- **Kept per model:** `id` (the model id Tessyn stores and sends), `displayName`, `isDefault`, `supportedReasoningEfforts` (with descriptions), `defaultReasoningEffort`, `inputModalities` (a missing list means text and image), and `upgrade` (shown in the tooltip as "Codex suggests <upgrade>").
- **Each catalog entry carries its engine** (`claude` or `codex`). The Anthropic list and the Ollama list are tagged `claude` (Ollama runs through the Claude engine, FR.12.14). `ModelProvider` stays as it is and gains `OpenAI` for GPT entries.
- **Caching.** The list is cached on disk with its fetch time (`%AppData%\TessynDesktop\codex-models.json`). It is refreshed at daemon start when it is older than 24 hours, on `models.refresh` (FR.12.34), and when a Codex profile signs in. A failed fetch keeps the cached list and logs a Warning. With no cache and no signed-in Codex profile, the catalog has no GPT entries, and the model picker shows one disabled line: `GPT models: sign in to ChatGPT in Settings > Profiles`.
- **Order in the picker.** Default, the Anthropic models, the GPT models (the `isDefault` model first, then in Codex's order), the Ollama models. The groups have the headers **Claude**, **GPT (ChatGPT plan)** and **Local**.
- **No ids are hard-coded.** OpenAI changes the model list often, and models are retired (GPT-5.5 left Codex on 2026-10-14). Tessyn shows what `model/list` returns and never ships a curated GPT list.

**FR.33.3 — Effort per model.** The effort picker (FR.12.12) shows, for the session's model:
- a Claude or Ollama model: the existing list (Default, Max, High, Medium, Low);
- a GPT model: **Default** (no `effort` sent; Codex uses the model's `defaultReasoningEffort`) and then the model's `supportedReasoningEfforts` in Codex's order, each with Codex's description as its tooltip. **`ultra` is left out** (in Codex, Ultra means Codex-native sub-agents, which the session tree can't see; the same reason the Claude `Agent` tool is redirected, FR.15.11).
- A stored effort that the session's model does not offer is shown as **Default**, and the turn sends no effort. It is not rewritten, so it returns when the model changes back.
- `create_session`'s `effort` takes the same values per model. An effort the model does not offer is an error that lists the model's efforts.
- The catalog sends each model's efforts with the model (tdcp-spec 10.A14). The global `efforts` list stays for older clients.

**FR.33.4 — Engine from the model, and changing it.**
- A turn's engine is the engine of its resolved model (FR.12.35 rule). `default` and models not in the catalog are Claude. That way a stored id that is not in the catalog runs as it does today.
- **Exception while the GPT list is unknown.** When the GPT catalog has never loaded (no cache, no signed-in ChatGPT profile reachable yet, for example right after a daemon start), a session whose stored engine is `codex` and whose model looks like GPT (FR.33.15 rule) keeps the Codex engine. Without this, every GPT session would switch to Claude and lose its thread on such a start.
- **Changing the engine of a session** (picking a GPT model for a Claude session or the reverse, by the picker, `set_session_model`, a per-turn pick or a schedule pick) is allowed. The conversation can't move between engines, so on the first turn on the new engine:
  - the old conversation id is detached and kept (a Claude session id goes to `PriorClaudeSessionIds`; a Codex thread id goes to `PriorCodexThreadIds`), as FR.11.8 does;
  - the new conversation is seeded with the context preamble built from the transcript (FR.11.11, `BuildContextPreamble`);
  - a SYSTEM entry is written: `Engine changed: Claude -> Codex (GPT). The conversation continues from the transcript.` (or the reverse).
- The profile follows the engine: the new engine's profile comes from FR.33.5 (inherit rule). A profile is never used across engines.
- **The tier check uses the requested model** (FR.33.14). A worker can therefore not be moved to a GPT model above its caller's tier.

**FR.33.5 — Codex profiles.** Profiles belong to an engine (`ClaudeProfileModel` keeps the Claude ones; Codex ones are `CodexProfileModel`). A **Codex profile** is one `CODEX_HOME` folder with its own ChatGPT login, `config.toml`, threads and logs.
- **Codex Default.** The User's own `%USERPROFILE%\.codex` (what the `codex` CLI uses). Its id is `codex-default`. Tessyn uses it only when the User selects it, and never changes its `config.toml` or `auth.json` (everything Tessyn needs is passed per process or per thread, FR.33.7, FR.33.9).
- **Stored Codex profiles.** `%AppData%\TessynDesktop\codex-profiles\<profileId>\`, with ids `codex_1`, `codex_2` and so on. The folder is created before Codex starts (Codex requires an existing `CODEX_HOME`). Every app-server process of a stored profile is started with `-c cli_auth_credentials_store="file"`, so the login stays in that folder's `auth.json` and is not shared through the Windows credential store.
- **Sign-in (Settings > Profiles, "New ChatGPT profile…", and "Sign in again").** The daemon starts the profile's app-server and calls `account/login/start { type: "chatgpt" }`. The client opens the returned `authUrl` in the system browser (FR.26.9). Codex hosts the localhost callback. `account/login/completed` gives the outcome. On success `account/read` gives the e-mail and plan type, and the profile is added with the display name `<email>` and the plan shown next to it (for example `ChatGPT Plus`). A failure or a cancel adds nothing and shows Codex's error text. A second choice, **Sign in with a code**, uses `{ type: "chatgptDeviceCode" }` and shows the code and `verificationUrl` (it needs device-code login enabled in the ChatGPT security settings, and the dialog says so).
- **Sign-out** calls `account/logout`. **Delete** stops the profile's app-server and renames the folder with the `_rem` suffix (the Removed Profile rule; nothing is deleted).
- **Pins.** A Codex session is pinned to a Codex profile id (FR.12.27 rules: pinned means exact, a missing pin is an error that names the profile). A Codex profile pin and a Claude profile pin never stand in for each other.
- **Inherit rule** (spawn, create, engine change): the supervisor's or caller's profile when it is of the same engine; else the directory's last-used profile of that engine; else the engine's catalog profile (FR.33.2); else an error: `No signed-in ChatGPT profile. Sign in under Settings > Profiles.`
- **Profile switch** (FR.12.28 `profile.switch`) between two Codex profiles detaches the thread and seeds a new one on the target profile from the transcript (FR.33.4 mechanism). Rollout files are not moved between `CODEX_HOME`s (version 1).
- **Shown as** `ChatGPT · <email>` wherever a profile name is shown (the session row FR.11.14, the Recent dropdown FR.1.33, `list_sessions` `profile=`). That is how a GPT session can be told apart in the lists without a new badge.

**FR.33.6 — The app-server host.** The daemon runs **one `codex app-server` process per Codex profile** that has work, shared by every Codex session on that profile. Two processes on one `CODEX_HOME` can't share a thread: the spike saw `thread <id> already has an active writer` when a second process resumed a thread loaded on the first (see also openai/codex issue 35619).
- **Launch.** `<CodexPath> app-server` (stdio), with `CODEX_HOME` set for stored profiles and left unset for Codex Default. The working directory is the profile folder. The window is hidden. Stdin, stdout and stderr are redirected (UTF-8 without BOM).
- **Where Tessyn's threads show up.** Codex 0.171 has no `--session-source` option: every thread an app-server starts gets `source: "vscode"` and appears in the history of its `CODEX_HOME` (`codex resume`, the VS Code extension, the default `thread/list`). Tessyn passes `threadSource: "tessyn"` on `thread/start` and names every thread (FR.33.7), so its threads can be recognised there. Only a stored Tessyn ChatGPT profile keeps them out of the User's own Codex history. (A `thread/start` with no turn is never written to disk.)
- **Handshake.** `initialize { clientInfo: { name: "tessyn_desktop", title: "Tessyn", version: <Tessyn version> }, capabilities: { experimentalApi: false } }`, then `initialized`. Tessyn uses **only the stable API**. A feature that would need `experimentalApi` needs a new decision.
- **Framing.** JSON-RPC 2.0 without the `jsonrpc` member, one message per line. Lines can be very large (a resumed thread, openai/codex issue 40362), so the reader has **no line-length limit** other than memory. Server notifications and server requests are both handled (FR.33.8).
- **Lifetime.** Started on the first need (a turn, a sign-in, a model list, a usage read). A thread with no turn for **15 minutes** is unloaded (`thread/unsubscribe`; it is resumed on its next turn). The host is stopped after **15 minutes** with no turn in progress and no thread loaded on it (`Constants.Codex.HostIdleShutdown`), at daemon exit, at profile delete, and by "Terminate all" (FR.15.5). A process that exits unexpectedly fails every turn in progress on it (a SYSTEM entry `Codex stopped unexpectedly (exit <code>). Send again to continue.`, then the turn ends with an error). Its stderr tail (the last 50 lines) goes to the daemon log, and the next need starts a new process.
- **One host per profile per user.** An app-server that Tessyn starts for **Codex Default** can run next to the User's own `codex` CLI on the same home. That is a known risk, accepted by choosing Codex Default. The Settings page says: `Codex Default shares %USERPROFILE%\.codex with your own Codex CLI: Tessyn's GPT sessions appear in your Codex history, and a conversation open in Tessyn can't be resumed in your CLI at the same time. Prefer a Tessyn ChatGPT profile.` Two hosts on two different homes run side by side without trouble (spike item 11).
- **Version.** At start the daemon reads `codex --version` and logs it. `Constants.Codex.TestedVersion` is the version the build was tested with (0.171.x at the time of writing). Another version logs a Warning and shows a note in Settings > General (`Codex <v> is newer than the tested <t>. If GPT sessions misbehave, install <t>.`). It never blocks.

**FR.33.7 — Threads.** A Codex session's conversation is one Codex **thread**.
- **Stored.** `SessionNodeModel.CodexThreadId` (`string?`) and `PriorCodexThreadIds` (`List<string>?`, null until the first detach, so Claude sessions don't carry an empty list in the settings file). `ExternalId` is set from the first thread id, as it is from the first Claude session id (`SessionIdentityMigration` rule), so the session keeps one stable external key.
- **First turn:** `thread/start` with:
  - `cwd` = the session's working directory (FR.1.4);
  - `model` = the resolved model (FR.12.35);
  - `approvalPolicy: "never"`, `sandbox: "danger-full-access"`: no prompts and no sandbox, the same as `--dangerously-skip-permissions` on the Claude engine (FR.5). Decision D2 below;
  - `serviceName: "tessyn"`, `threadSource: "tessyn"`;
  - `config` = the per-thread overrides of FR.33.9 (MCP servers and project instructions), plus `features.apps = false`. A ChatGPT login otherwise turns on Codex's `codex_apps` server, the User's ChatGPT connectors (251 tools in the spike), which sit outside the cmx and registry model of FR.33.9 and cost about 1,000 input tokens per model call;
  - `developerInstructions` = none. Tessyn's instruction text goes into the user message, as on the Claude engine (FR.33.16).
- The response's `thread.id` is stored at once, before the turn's first event is processed, and the settings are saved.
- **Later turns:** `thread/resume { threadId, excludeTurns: true, config }` once per host process (a thread is loaded on its process after that), then `turn/start`. Codex sends no structured code for resume failures, so they are told apart by the `-32600` message:
  - `no rollout found for thread id …` or `invalid session id: …`: the thread is gone. The id is detached and a new thread starts, seeded from the transcript (FR.11.11). This is the Codex counterpart of Claude's "No conversation found" retry;
  - `… already has an active writer`: another Codex process on the same `CODEX_HOME` has the thread open (the User's own CLI on Codex Default). The thread is **not** detached. The turn ends with the SYSTEM entry `This conversation is open in another Codex window. Close it there and send again.`;
  - `thread not found: …` on `turn/start`: the thread is no longer loaded on this host. Tessyn resumes it once and retries the turn.
  The resumed thread's `path` comes back with a `\\?\` prefix. Tessyn does not use `path`.
- **Name.** After the first turn, and after each rename in Tessyn, `thread/name/set` gives the thread the session's name, so the thread is recognisable in the Codex CLI. The confirmation `thread/name/updated` carries the name as `threadName`.
- **Tessyn never deletes or archives a thread.** Deleting a session leaves its rollout files (no-cascade policy, FR.1.7).

**FR.33.8 — Turns.**
- **`turn/start`** `{ threadId, input, model?, effort?, summary: "concise", clientUserMessageId: <Tessyn entry id of the USER entry> }`. `model` and `effort` are sent on every turn (Codex keeps them for later turns otherwise, so a turn without a pick must still send the resolved ones). `effort` is omitted for Default.
- **Input.** One `text` item holding exactly what the Claude engine would send on stdin: the user's text, then the instruction block (FR.11.2, FR.33.16), or the context preamble on a reseeded thread. Each attached image (FR.31) whose model lists `image` in `inputModalities` is also sent as a `localImage { path }` item. Its path also stays in the text (FR.31.4).
- **Model and effort change between turns.** Because both are sent per turn, the FR.19.8 lock does not apply. The selectors of a Codex session stay enabled while idle and take effect from the next send (FR.12.15).
- **Message while busy.** A send to a Codex session with a turn in progress queues as it does today (the turn lock, FR.14.9). `turn/steer` is not used (version 1).
- **Stop.** Stop (FR.11.7, `stop_session`, the Stop button) calls `turn/interrupt { threadId, turnId }`. The turn ends when `turn/completed` arrives with `status: "interrupted"` (43 ms after the request in the spike). The `agentMessage` that was streaming gets **no** `item/completed`, so the engine writes the text it received through `item/agentMessage/delta` as that message's ASSISTANT entry, followed by a line `[interrupted]`. Nothing is written when no text had arrived. If `turn/completed` has not arrived after **15 s**, Tessyn ends the turn as cancelled, writes `Stop did not confirm within 15 s; the Codex turn may still be finishing.` as a SYSTEM entry, logs a Warning, and unsubscribes the thread (`thread/unsubscribe`). The host process is **not** killed, because other sessions share it. "Terminate all" (FR.15.5) kills every host.
- **Server requests** (Codex asking the client) must always be answered, or the turn hangs in `waitingOnApproval`:
  - `item/commandExecution/requestApproval` and `item/fileChange/requestApproval`: `{ decision: "accept" }`. They are not expected under `never` plus full access. When one comes, it is answered at once and logged at Information level, with the command or the paths.
  - `item/permissions/requestApproval`: grants the requested profile for the turn, logged the same way.
  - `mcpServer/elicitation/request`: `{ action: "decline" }` (Codex rejects these itself under `never`; this is the fallback).
  - any other request (for example `item/tool/requestUserInput`, which needs the experimental API Tessyn does not enable): a JSON-RPC error `-32601 Tessyn does not support <method>`. The turn goes on.

**FR.33.9 — MCP servers for Codex sessions.** A Codex session gets the same MCP servers as a Claude session: cmx (when agent tools are enabled, FR.15) and the enabled entries of the External MCP Server Registry (FR.20, with the same refreshed OAuth bearer tokens, FR.20.6).
- **Passed per thread, never written to a file.** They go into the `config` map of `thread/start` and `thread/resume` as Codex `mcp_servers.<name>` settings. The agent token travels only inside Tessyn's stdio pipe to its own child process. Nothing is written to `config.toml` (the User's file stays untouched) and nothing goes on a command line.
  - cmx: `url` = the in-process agent MCP endpoint (`http://127.0.0.1:<port>/mcp`), `http_headers = { "X-CMX-Token": <the session's agent token> }`, `startup_timeout_sec = 20`, `tool_timeout_sec = 3600` (orchestration calls can block for a long time, FR.15.1 `wait` mode), and `default_tools_approval_mode = "approve"`. Codex 0.171 runs a custom HTTP server's tools under `approvalPolicy: never` even without that key, including tools marked destructive. The key guards against a User `config.toml` that sets `prompt`, because a call that would need approval is denied under `never`. The same key is set for registry entries.
  - Registry entries over Streamable HTTP: `url` plus their headers (the bearer token as `http_headers.Authorization`). Stdio entries: `command`, `args`, `env`. Known Windows issues with Codex's stdio MCP clients (console windows, per-thread processes, openai/codex issues 48023 and 53285) are accepted for version 1 and logged when seen.
  - A server is never `required`: a failing registry server must not stop the thread from starting. `mcpServer/startupStatus/updated` failures are logged as Warnings, and a `reauthenticationRequired` failure marks the registry entry as needing re-authorisation (FR.20.7 status).
- **The caller is still found by its token** (`FindModelByAgentToken`), so a GPT session's cmx calls act as that session: Focus items, tags, spawning, schedules all work as for a Claude session.
- **Tool names.** Codex shows MCP tools to the model as `mcp__<server>__<tool>`, for example `mcp__cmx__spawn_session`, the same names as Claude Code. The `mcpToolCall` item carries them split (`server`, `tool`).

**FR.33.10 — Plan usage for Codex profiles (status bar).**
- **Left section** (FR.18.2): `<model display name>  ·  ChatGPT plan` for a GPT model. There are no prices.
- **Right section** (FR.18.3): the two bars show the **Codex plan windows of the session's Codex profile**, read with `account/rateLimits/read` and kept current with `account/rateLimits/updated` (a sparse update, merged into the last reading; a null field does not clear a known value). The bucket used is the one with `limitId: "codex"` from `rateLimitsByLimitId`, else `rateLimits`.
  - The top bar is `primary` and the bottom bar is `secondary`. Each label is built from the window's own `windowDurationMins`: `5h`, `7d`, or `<n>h`/`<n>d`, never assumed. A window that is null is hidden (Pro plans have no short window).
  - `usedPercent` is the fill. `resetsAt` (Unix seconds) gives the reset text, in the FR.18.3 format.
  - Polling and staleness follow FR.18.6 and FR.18.8. A read error keeps the last reading.
- **Out of credits.** When the snapshot's `rateLimitReachedType` is set, the bar of the exhausted window is shown with the limits-error colour (FR.9.17) and its tooltip says Codex's reason.
- **On the wire** the existing `UsageResult` is reused, with window labels added (tdcp-spec 10.A14).

**FR.33.11 — What a Codex turn writes and reports.** The engine turns Codex's notifications into the same neutral events the Claude engine produces. So the transcript, `turn.*` progress, Focus, Telegram and the Web client need no Codex-specific code.

| Codex | Tessyn |
|---|---|
| `item/agentMessage/delta` | kept for the interrupted case (FR.33.8). Not sent as live `turn.delta` text in version 1: the Claude engine sends whole messages too, and live streaming would need a delta-only call on the seam (later, FR.33.18) |
| `item/completed` of an `agentMessage` | one **ASSISTANT** entry with the item's `text`; the first one of the turn is stamped `model=` and `effort=` as FR.2.3.5 says (later ones are not) |
| `item/reasoning/summaryTextDelta` | `turn.delta` thinking (live, not written to the transcript, as for Claude) |
| `item/started` and `item/completed` of `commandExecution`, `fileChange`, `mcpToolCall`, `webSearch`, `imageView` | `turn.tool` started and finished, with a one-line summary: `$ <command>` (exit code when it fails), `edit <n> file(s): <first path>`, `<server>.<tool>`, `search "<query>"`, `view <path>` |
| `turn/plan/updated` | `turn.tool` progress line `Plan: <done>/<total> - <current step>` |
| `item/completed` of `contextCompaction` | a **COMPACTION** separator (FR.3.4) |
| `thread/tokenUsage/updated` | `turn.usage`: input = `last.inputTokens`, output = `last.outputTokens + last.reasoningOutputTokens`, context window = `modelContextWindow` |
| `turn/completed` `completed` | the turn ends successfully |
| `turn/completed` `failed`, or `error` with `willRetry: false` | a **SYSTEM** entry `Codex error: <message>` (plus the error kind), and the turn ends with an error; FR.33.13 classifies it |
| `error` with `willRetry: true` | a progress line `Codex is retrying: <message>`, nothing in the transcript |
| `turn/completed` `interrupted` | the turn ends as cancelled (FR.33.8) |
| an `agentMessage` with `item/started` but no `item/completed` before an interrupted `turn/completed` | the text received through its deltas as an ASSISTANT entry, with a last line `[interrupted]` (FR.33.8) |
| `account/rateLimits/updated` (after every model response) | the profile's usage reading (FR.33.10) |

- **The worker result** (`TurnResultModel.AssistantText`, which `spawn_session`, `send_to_session`, mailbox deliveries and `orchestrate_*` return) is the text of the turn's `agentMessage` items, in order, separated by a blank line. The Claude engine works the same way.
- **Tokens and budget.** `TurnResultModel.InputTokens` and `OutputTokens` are the sum of the turn's `last` breakdowns. They count against `budgetTokens` (FR.15.6, FR.17.3). `CostUsd` is 0.
- **Tool calls are not written to the transcript**, as for Claude turns run by Tessyn (they exist only as live progress).
- Turn items Tessyn does not map (for example `collabAgentToolCall`, `subAgentActivity`, `imageGeneration`, review mode) give one progress line `Codex: <type>` and are logged at Debug level.

**FR.33.12 — Compaction, detachment and context reload on Codex sessions.**
- **Auto-Compact** (FR.11.6) on a Codex session calls `thread/compact/start { threadId }` when the toggle's condition is met, under the turn lock. Codex reports progress as a turn with a `contextCompaction` item, which writes the COMPACTION separator (FR.33.11). The thread id is kept, and Tessyn's text rewrite and detachment are not used. **Compact now** (`session.compact`) does the same for a Codex session.
- **Detach / reset conversation** (FR.11.8, `SessionOptionsService`) moves `CodexThreadId` to `PriorCodexThreadIds`. The next turn starts a new thread with the context preamble (FR.11.11).
- **Mid-run corrections** (FR.11.12) on a Codex session are queued as the next turn's instruction block. They do not run as a separate call, because there is no stateless side channel.

**FR.33.13 — Errors: auth and limits.**
- **Auth.** `codexErrorInfo: "unauthorized"`, a failing `account/read` (`account: null` with `requiresOpenaiAuth: true`), or `account/updated { authMode: null }` sets the session's and the profile's **auth-error** state (FR.12.16, `SessionStateDto.authError`). Other `account/updated` notifications are not auth changes: one with `reason: "workspaceRoutingReady"` comes at every turn start and is ignored. The profile flyout then offers **Sign in again** (FR.33.5) in place of Claude's re-authenticate.
- **Limits.** `codexErrorInfo` `usageLimitExceeded` or `rateLimitExceeded`, on the `error` notification or on the failed turn, sets the **limits-error warning** (FR.1.29). The tooltip is Codex's message, plus the reset time of the exhausted window from the last rate-limit reading (`resets <time>`). It clears on the next successful turn, as FR.1.29 says. Detection is **structured only**: Codex text is never pattern-matched.
- **Context full.** `contextWindowExceeded` writes `Codex error: the conversation is longer than the model's context window. Compact the session (Compact now) and send again.` and does not retry.
- Other kinds (`serverOverloaded`, `httpConnectionFailed`, `internalServerError`, …) end the turn with the SYSTEM entry. Tessyn does not retry them itself (Codex already retries what it can, `willRetry`).

**FR.33.14 — Model tiers for GPT models.** (Amends FR.16.1.) The substring rule of FR.16.1 stays for Claude and Ollama. A **GPT model's tier comes from a table** in the settings, `AppSettingsModel.CodexModelTiers` (a list of `{ match, tier }` rows, matched case-insensitively as a substring of the model id, top row first). The defaults below are the draft's proposal, **decision D4**:

| Match | Tier | Why |
|---|---|---|
| `astra` | 3 (like Opus) | Codex's model for demanding work |
| `sol` | 2 (like Sonnet) | the everyday model |
| `terra` | 2 | |
| `luna` | 1 (like Haiku) | the small model of Free and Go |
| `gpt` (any other) | 2 | unknown GPT models are mid-tier |

- A GPT caller's tier and a GPT requested model use this table everywhere FR.16 applies (`spawn_session`, `set_session_model`, `orchestrate_*`, `create_session`). The caller-tier fallback (FR.16.4) is unchanged.
- An Opus caller (3) can therefore start every GPT model except one matched at a higher tier, and a Fable caller (4) can start all of them. A GPT `sol` session (2) can start Sonnet, Haiku, local and GPT tier-2 workers.
- The table is editable in Settings > General (FR.33.17). A change applies from the next tool call.

**FR.33.15 — Orchestration with GPT sessions.** (Amends FR.15.1, FR.15.10, FR.15.14, FR.15.15.)
- **`spawn_session`, `orchestrate_parallel`, `orchestrate_pipeline`, `set_session_model`, `create_session`:** a `model` that is a GPT id of the catalog makes a Codex session (FR.33.4). The tool descriptions add: `GPT models (ids from catalog.get / the model list, for example the ids Codex reports) run on the user's ChatGPT plan through Codex.`
- **GPT model ids are checked against the catalog** for these tools: an id that looks like GPT (`gpt-` prefix, or `o` followed by a digit) and is **in no catalog** (neither the GPT list nor the Anthropic or Ollama lists) is an error. Catalog membership comes first: a local Ollama model such as `gpt-oss:20b` is in the Ollama list, so it is a local model on the Claude engine, takes its tier from the FR.16.1 rule (not the GPT table, FR.33.14), and is never refused or treated as GPT. The error that lists the GPT models (the first 12, then `(+N more)`), so a stale id fails loudly instead of running on Claude. Other ids keep today's behaviour (FR.15.1 stores them as given).
- **Profiles.** The child's profile follows the inherit rule of FR.33.5 (same engine only). An Opus supervisor's GPT worker therefore runs on the directory's or the catalog's ChatGPT profile, never on a Claude profile. `create_session`'s `profile` accepts Codex profile ids and names for a GPT model. A Claude profile with a GPT model, or the reverse, is an error: `Profile '<name>' is a Claude profile; GPT models need a ChatGPT profile: <list>.`
- **`create_session`'s `streaming`** is ignored for a GPT model, and the result line says `streaming=n/a`.
- **`list_sessions`** rows of Codex sessions show `profile=ChatGPT · <email>` (FR.33.5) and, after the age, `engine=codex`. Claude rows are unchanged.
- **A GPT session as a supervisor** uses the same tools with the same rules: depth (FR.15.5), concurrency, mailbox deliveries (FR.15.3, FR.15.12), schedules (FR.14) and `get_budget`. Mailbox deliveries and scheduled turns reach it through the same headless path (`RunTurnAsync`), on its engine.
- **Concurrency.** `MaxConcurrentWorkers` (FR.15.5) counts Claude and Codex workers together. Several turns may run at once on one Codex host (one per thread).

**FR.33.16 — Instructions and guidance for Codex sessions.**
- **Same mechanism.** The instruction block (FR.11.2, FR.11.10) and the session-start guidance (`IsAgentToolsEnabled && IsNewSession`: `NoWorkflowTool`, Focus, tags, elevated runs, schedules) go into the user message, as on the Claude engine.
- **Per-engine wording.** Every `Constants.Instructions` text that names Claude Code tools has a Codex version (`Constants.Instructions.Codex.*`):
  - MCP tools keep their `mcp__cmx__<tool>` names (Codex uses the same form, FR.33.9);
  - one added line: `Shell commands run in Windows PowerShell 5.1.` (Codex runs them through `powershell.exe -Command`);
  - lines about `ScheduleWakeup`, `CronCreate`, `Workflow`, `Agent`, `/deep-research` and the native scheduling ban (FR.14.11, FR.19.10) are replaced by one line: `Do not use Codex sub-agents or Codex's own multi-agent features; start sessions with the cmx tools so they appear in the user's session tree.`;
  - everything else (Focus, tags, notify, elevated runs, schedules through cmx) keeps its content.
- **Project instructions.** Tessyn projects keep their rules in `CLAUDE.md`. Every Codex thread gets `project_doc_fallback_filenames = ["CLAUDE.md"]` in its `config` (FR.33.9), so Codex reads `CLAUDE.md` in each folder that has no `AGENTS.md`. The User's global `~/.claude/CLAUDE.md` is not read by Codex (version 1).
- **The `cmx-orchestration` skill** (FR.15.11) is also written into every stored Codex profile's skills folder (`<CODEX_HOME>\skills\cmx-orchestration\SKILL.md`, which Codex loads as a `user` skill) by `SkillProvisioningService`, with Codex wording. Codex Default is skipped, as Claude's Default is. Tessyn never touches `<CODEX_HOME>\skills\.system\`, which Codex writes at start.

**FR.33.17 — Settings.**
- **Settings > General: Codex.**
  - **Codex path** (`AppSettingsModel.CodexPath`, default empty = find it). Finding it means trying, in order: `%LOCALAPPDATA%\Programs\OpenAI\Codex\bin\codex.exe` (the official installer), the winget link `%LOCALAPPDATA%\Microsoft\WinGet\Links\codex.exe` (a symbolic link to `%LOCALAPPDATA%\Microsoft\WinGet\Packages\OpenAI.Codex_Microsoft.Winget.Source_8wekyb3d8bbwe\codex-x86_64-pc-windows-msvc.exe`, a native exe; Tessyn resolves the link and launches its target; `app-server` is a subcommand of that exe, there is no separate app-server exe), the native exe of a global npm install (`%APPDATA%\npm\node_modules\@openai\codex\node_modules\@openai\codex-win32-x64\…\codex.exe`; the exact path is fixed by the spike), then `codex.exe` on the PATH. Tessyn launches the native exe, never the `codex.cmd` or Node shim.
  - A status line: `Codex 0.171.0 found at <path>` / `Codex not found. Install it with: winget install OpenAI.Codex` (plus the version note of FR.33.6). Node.js is not needed: the winget package and the official installer are native.
  - **Catalog profile** (FR.33.2): a dropdown of the signed-in Codex profiles.
  - **GPT model tiers** (FR.33.14): an editable table with **Reset to defaults**.
- **Settings > Profiles** lists Claude and ChatGPT profiles in two groups, with **New ChatGPT profile…**, **Sign in again**, **Sign out** and **Delete** for ChatGPT ones (FR.33.5), and the plan type next to each.
- All of it goes through the Remote API settings administration (FR.20.10 pattern, loopback only). The web client gets read-only status (tdcp-spec 10.A14).

**FR.33.18 — Out of scope in version 1.**
- Importing Codex CLI sessions (`~/.codex/sessions`) into the tree, and Codex sessions in the cross-project search index (FR.13.15, FR.1.9). Tree search finds Codex sessions only by name. Searching message text across sessions does not cover them.
- Moving threads between Codex profiles (FR.33.5 reseeds instead).
- Live streaming of GPT text as it is generated (`item/agentMessage/delta` to `turn.delta`); version 1 shows whole messages, as the Claude engine does.
- `turn/steer`, Codex plan mode, `outputSchema`, review mode, `thread/fork`, `thread/revert`, Codex cloud tasks, the experimental app-server API and the API-key login.
- Using a Codex model for Tessyn's helper calls (titles, summaries, Claude Assist); they stay on Claude.
- A Codex OSS or local provider (Codex's own Ollama support). Local models stay on the Claude engine (FR.12.14).

**FR.33.19 — Testability.**
- **The Codex engine never needs a real Codex in tests.** The host launches the app-server through `ICodexProcessLauncher`. Unit and integration tests use **a fake app-server that runs in the test process**: the fake launcher hands the host a pair of in-memory streams driven by a scripted fake. It follows the existing in-process fakes (`FakeClaudeProcessManager`, `ScriptedTurnModule`), so **no new project is needed**. It speaks the stable protocol subset Tessyn uses, from scripts of canned exchanges (the spike's transcripts, `%TEMP%\codex-spike\tx\`, are the reference): handshake, `account/*`, `model/list`, `thread/*`, `turn/*`, notifications, server requests, a crash (the stream ends) and a hang.
- **The protocol DTOs cover only the stable subset Tessyn uses** and are written by hand against the pinned version's schema (`codex app-server generate-json-schema`). The schema files of the methods and notifications in use are kept under `code/TessynDesktop.Core/Codex/Schema/<version>/`, and a unit test checks that every DTO member exists in them. A Codex upgrade starts by regenerating the schema and running that test.
- **E2E.** The WPF and web E2E suites run against the in-process fake app-server, injected into the test daemon the same way their fake `claude` is. Real-Codex checks are manual test cases (TC.CX.01, marked *manual*).

**FR.33.20 — Spike before the build (to be done first, with the User's Codex sign-in).** These facts could not be confirmed from the docs and source alone. Each one is checked against a real Codex 0.171.x with a ChatGPT login, and the answers are written into this area (the FR text is corrected where it was wrong) before the implementation is planned.

**Status: done 2026-11-22** on Codex 0.171.0, ChatGPT Plus, Windows 11 26200 (report `.codex-work/spike-report.md`, transcripts in `%TEMP%\codex-spike\tx\`). The answers are written into FR.33.2, FR.33.6–FR.33.9, FR.33.11, FR.33.13, FR.33.16 and FR.33.17. Still open: item 6 for the npm and official-installer paths (neither is installed on this PC), and item 9 beyond its shape (the plan could not be exhausted; `usageLimitExceeded` has the same `error` + `turn.error` shape as the `modelNotFound` failure the spike provoked). The items were:
1. the `--session-source` value that keeps Tessyn's threads out of the CLI and VS Code history, and how such threads look in `thread/list`;
2. that per-thread `config` overrides of `mcp_servers.*` (with `http_headers`) and `project_doc_fallback_filenames` take effect, and that two threads on one host can have **different** cmx tokens;
3. the tool approval key and value for an MCP server under `approvalPolicy: never`, and that no approval requests arrive with `danger-full-access`;
4. the names the model sees for cmx tools;
5. the Codex profile skills folder;
6. the native exe path of an npm install, and whether the official installer's `codex.exe` is a native exe;
7. `account/rateLimits/read` and `updated` on the User's plan: which `limitId`s come back, and the window durations;
8. `model/list` on the User's plan: the ids, efforts and whether `ultra` appears;
9. a turn that hits the usage limit (or a simulated one) and the exact error shape;
10. Windows: a turn with a command and a file change in a Tessyn worktree with `danger-full-access`, and that no sandbox setup is triggered;
11. two Codex hosts on two `CODEX_HOME`s at once, and a Tessyn host on Codex Default while the User's CLI runs.

**FR.33.21 — Which engine runs when Claude Code is not installed (v1.2.0).** (Amends FR.33.4 "`default` is Claude" and FR.12.35's "no model, no flag"; extends FR.33.2 and FR.33.5.) A machine with only Codex must work without the User first picking a GPT model. Test cases: TC.CX.46–TC.CX.55.
- **Is the Claude CLI available?** The configured `ClaudePath` (default `claude`) is *found* when it names an existing file (an absolute or relative path; a name with no extension is tried with `.exe`, `.cmd`, `.bat`, `.com` added, never as written, since an extensionless file such as an npm shell shim cannot be started), or, for a bare name, when such a file is in a folder of the PATH. Files are only looked up; no process is started. The answer is cached for 15 s (`Constants.ClaudeCli.ProbeCacheSeconds`) by the configured path, so a changed `ClaudePath` is seen at once and an install is seen within 15 s, without a restart. `client.hello`'s `engines` lists `claude` only when it is found (it listed it always before).
- **The state** is decided from Claude's and Codex's availability (Codex as FR.33.17 finds it) and whether the GPT catalog has models (FR.33.2):

| Claude CLI | Codex | GPT catalog | State | Behaviour |
|---|---|---|---|---|
| found | any | any | **Normal** | Unchanged. |
| missing | found | has models | **Codex default** | The rules below. |
| missing | found | empty (not signed in) | **Needs sign-in** | The sign-in message below on a send that would use Default. |
| missing | missing | any | **No engine** | The setup message below on every send that would run on Claude. |

- **Codex default state.**
  - `default` resolves to the catalog's **default GPT model** (the entry with `isDefault`, else the first GPT entry) wherever a turn resolves its model: a per-turn pick of Default, the session's stored `default`, and a session with no model at any level of FR.12.35 (session, directory, app). The turn's engine is therefore `codex` (FR.33.4) and its profile follows FR.33.5 (inherit rule, ChatGPT profiles).
  - **Nothing stored is rewritten.** The substitution is made when a turn resolves; `ModelId`, the directory's and the app's `SelectedModelId` stay as they are, and `lastUsed.modelId` still reports `default` (so the picker keeps showing Default, and a client that sends back the `default` it was shown pins nothing).
  - **`catalog.get`** tags the **Default** entry `codex` (with the Codex efforts of the default GPT model), so the profile list shows the ChatGPT profiles (FR.33.5), and **omits every model of the `claude` engine** (Anthropic, local, API models): they could not start. The omission is presentation only; `ISessionModelCatalog` still knows those models, so engine, tier and orchestration decisions about stored ids are unchanged. When the state is **Needs sign-in** or **No engine**, `catalog.get` is as in Normal (there is nothing better to show; the GPT hint line of FR.33.2 stays).
  - **A session pinned to a Claude-engine model** keeps its pin. The picker does not list the model, so it shows Default (the "not in the catalog" display rule of FR.12.35); sending `default` back leaves the pin; the pin is never cleared. A send runs on Claude and fails with the normal launch error (`Could not launch claude at '<path>'. Check the claude path in Settings.`). Installing Claude Code (or fixing `ClaudePath`) makes the session work again with no change to it.
- **No engine and Needs sign-in: the first send fails fast.** Before anything is written to the transcript, `turn.send` and every other turn start (scheduled, orchestrated, web) fails with one of (texts in `Constants.SessionEngines.Texts`):
  - No engine: `No AI engine found. Install Claude Code (https://docs.claude.com/claude-code) or Codex (https://developers.openai.com/codex) and sign in, then try again.`
  - Needs sign-in (Codex found, nobody signed in, so no GPT model; only for a turn that would run on Default): `Codex is installed but not signed in to ChatGPT. Open Settings > Profiles, sign in to ChatGPT in Codex, then try again.`
  A turn on an explicit Claude-engine model while Codex is found and Claude is missing is not a setup problem: it gets the normal launch error. A turn on an explicit GPT model is unaffected (FR.33.5, FR.33.13).
- **Out of scope:** installing either CLI; a first-run wizard; changing the engine of a session that has a thread (FR.33.4 still does that only on a model change).

### Decisions for the Architect

| # | Question | Proposal |
|---|---|---|
| — | **All seven approved as proposed by the Architect, 2026-11-22 (Focus A2).** | |
| D1 | May a session change engine (FR.33.4), or is the engine fixed when it is created? | Allow it, detaching and reseeding from the transcript. It reuses FR.11.8/FR.11.11 and lets the User move a stuck session to the other plan. |
| D2 | Permissions of Codex sessions (FR.33.7): `never` plus `danger-full-access` (parity with `--dangerously-skip-permissions`), or `workspace-write` with network on (Codex's sandbox, which on Windows needs MXC or an admin setup)? | Full access, for parity and because the Windows sandbox adds setup and failure modes. Revisit when MXC is mature. |
| D3 | Codex Default (`~/.codex`, shared with the User's own CLI) allowed, or only Tessyn ChatGPT profiles? | Allowed but not preferred, with the warning of FR.33.6. |
| D4 | GPT tier table (FR.33.14). | As proposed. `astra` = 3, so Opus can spawn it and a GPT astra session can spawn Opus but not Fable. |
| D5 | Leave out `ultra` effort (Codex-native sub-agents, invisible to the tree)? | Leave it out. |
| D6 | GPT turns from Tessyn Web and Telegram (terms: personal remote UI, FR.33 terms note). | Allow them. |
| D7 | Compaction of a Codex session (FR.33.12): Codex's native `thread/compact/start`, or Tessyn's text compaction run on Claude? | Native. It keeps the thread and does not mix engines. |
