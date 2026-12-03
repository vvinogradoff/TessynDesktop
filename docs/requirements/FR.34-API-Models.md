> Area file of the requirements (index: [README](README.md); old IDs and where they went: [ID-MAP](ID-MAP.md)). **New area, drafted 2026-12-01. Status: Draft for the Architect. The scope of version 1 (both endpoint types, the daemon gateway, the Settings tab) was accepted by the Architect on 2026-12-01 (Focus A1). The Architect answered Focus A3 on 2026-12-01 (decisions at the end). Not built.**

### FR.34 — API Models: hosted models through the `claude` CLI

> **Why.** The User wants to run Tessyn sessions on hosted models that are not Claude and not GPT: DeepSeek, GLM, Kimi, and anything on OpenRouter. They should work as local Ollama models do (FR.12.14): the `claude` CLI runs the agent loop and the tools, and only the model behind it changes. Hosted models bill per token and need a key. **Architect decision of 2026-12-01 (Focus A1):** version 1 supports both endpoint types, Anthropic-compatible (pass-through) and OpenAI Chat Completions (translation inside Tessyn), and OpenRouter must work from day one. A **gateway in the daemon** holds the provider keys, so the CLI and the model never see one.
>
> **Phase 1 scope.** OpenRouter is the first provider. OpenAI Chat Completions translation (Type OpenAI) is part of phase 1, and the Type comes only from the URL (FR.34.3): the Architect wants the translator used as much as possible, because only real usage uncovers its issues. **Cost display and prices for API models are out of scope** — Tessyn reports no cost for an API turn and carries no prices (FR.34.17). **Usage tracking for the well-known providers (Venice, OpenRouter) is in scope since 2026-12-02 (FR.34.28–FR.34.33):** the status-bar plan bars show the provider's own reported usage for a tracked provider's API session.
>
> Investigation behind this draft (not committed, in the main tree): `.apimodels-work\plan.md`, the spikes (`.apimodels-work\spike\`) and the code maps (`.apimodels-work\codemap\`). What the spikes proved, with numbers: [API-Models_OpenRouter-Spike-Findings](/docs/business-analysis/API-Models_OpenRouter-Spike-Findings.md). The translation rules: [API-Models_OpenAI-Translation](/docs/business-analysis/API-Models_OpenAI-Translation.md) (normative for FR.34.16). Use cases: [UC.AM.01](/docs/usecases/UC.AM.01-API-Models.md). Test cases: [TC.AM.01](/docs/testcases/TC.AM.01-API-Models.md). Wire: [tdcp-spec 10.A15](/docs/refactoring/tdcp-spec.md).

**Terms.**
- **API model:** a model the User defined in Settings > API Models: a display name, an endpoint, a provider model name and a key.
- **Gateway:** the daemon component that receives the CLI's requests on the loopback listener and talks to the provider (FR.34.14).
- **Gateway token:** a secret minted for one CLI process. It is the only credential the CLI holds (FR.34.14).
- **Type:** `Anthropic` (the endpoint speaks Anthropic Messages; the gateway forwards) or `OpenAI` (the endpoint speaks Chat Completions; the gateway translates).
- **Key name:** the User's label for a stored provider key, for example `openrouter`.

### Amendments to existing requirements

| Existing | Amended by | Change |
|---|---|---|
| FR.4.4 Settings window, FR.4.7 Unsaved-changes guard | FR.34.6, FR.34.7 | A new tab **API Models**. It is an editor of the window Save and takes part in the guard. |
| FR.12.3 Model selection, FR.12.13 Ollama discovery, FR.18.7 Catalog | FR.34.9 | The catalog adds the API models in an **API** group after Local. |
| FR.12.4 Model persistence, FR.12.35 Model and effort | FR.34.9, FR.34.23 | An API model id that left the catalog is not a silent fallback to Claude. |
| FR.12.5 Model flag injection, FR.12.14 Local model routing | FR.34.10, FR.34.11 | One route resolver replaces the three Ollama-only copies. API turns get their own environment. |
| FR.12.6 Profile selection, FR.12.27 Profile pins | FR.34.12 | API and Ollama sessions keep their profile; the CLI runs with `CLAUDE_CONFIG_DIR`. |
| FR.12.20 Small-fast model | FR.34.11 | API sessions map every model variable to the API model. |
| FR.12.21 Local Tool Profile, FR.12.22, FR.12.23 | FR.34.21 | The Tools popup also applies to API models, default all tools. |
| FR.12.34 Catalogue refresh | FR.34.9 | `models.refresh` also re-reads the API models. |
| FR.14.13 Schedule picks | FR.34.23 | A pick of an API model that no longer resolves refuses the turn. |
| FR.15 `spawn_session`, `create_session`, `set_session_model`, `orchestrate_*` | FR.34.22 | They accept API model ids. |
| FR.16.1 Tier table, FR.16.4 | FR.34.20 | An API model has an explicit tier. The substring rule does not apply to it. |
| FR.17.1–FR.17.3 Token capture | FR.34.17 | An API turn reports no cost. Tokens pass through as the CLI reports them. |
| FR.18.2 Model pricing, FR.18.7 Catalog | FR.34.18 | Prices are removed from the status bar and the catalog for every model. The model line shows an API model's display name with an `API` marker. |
| FR.18.3 Usage bars | FR.34.32 | The two bars show a tracked provider's usage for a provider API session: Venice as credits-left % and USD-used %, OpenRouter as today/month dollars against the key limit. A dollars window shows its amount in the label; a cumulative window omits the "resets" suffix. |
| FR.19.8 Locked configuration | FR.34.13 | A route change restarts a streaming session's process. |
| FR.20.10 Remote API settings, FR.21.6 | FR.34.4, FR.34.5 | Same write-only secret pattern for provider keys. |
| FR.25.06, FR.25.07, FR.25.23, FR.25.27 | FR.34.25, FR.34.26 | The web picker shows an API group. Keys and definitions are desktop only. |
| FR.31.1 Attachment storage | FR.34.12 | `profileKey` for an API session is its profile as for Claude. |
| FR.33.2 Catalog order, FR.33.4 | FR.34.9 | The picker order becomes Claude, GPT, Local, API. |
| NR.5 Testability | FR.34.27, NR.8 | New contract and golden files; fake upstreams. |
| FR.34.22 Orchestration with API models | FR.16.8, FR.16.15 | By default a Claude caller may start API workers. An API caller may start only models on its own endpoint (host and key) and local models. A GPT caller starts none. The description sentence points at `list_models`. |

### New requirements

**FR.34.1 — API models are a route inside the `claude` engine.**
- An API model runs on the **`claude` session engine** (FR.33.1). It is not a new engine. `SessionNodeModel.EngineId` stays `claude` (or null). The engine selector (`ModelEngineSelector`) resolves every `api:` id to `claude`.
- The `claude` CLI is the harness. The agent loop, the native tools, the cmx MCP server, FR.20 registry servers, skills, hooks and subagents work as they do for Claude and Ollama sessions, because the CLI is unchanged.
- What changes is only where the CLI sends its requests (FR.34.11) and what answers them (FR.34.14).
- **Not supported on the Codex engine.** A GPT model is never an API model.
- **Streaming Session Mode (FR.19) works** for an API session. Route changes follow FR.34.13.

**FR.34.2 — The model definition.** A definition is stored in `AppSettingsModel.ApiModels` (`List<ApiModelDefinition>`) in `appsettings.json`. A settings file without the list loads as an empty list. **No key value is ever stored there** (FR.34.4, FR.34.26).

| Member | Rule |
|---|---|
| `Id` | `api:<slug>` (below). Never changes after creation. |
| `DisplayName` | Required, 1–60 characters, unique case-insensitively among API models. It may change at any time. |
| `EndpointUrl` | Required. An absolute `https` URL, or `http` only for `localhost`, `127.0.0.1` and `::1`. |
| `ModelName` | Required. The model id the provider expects, for example `deepseek/deepseek-v4.1-flash-1017`. |
| `ApiKeyName` | Required. The name of a stored key (FR.34.4). |
| `Type` | `Anthropic` or `OpenAI`. Detected from the URL only (FR.34.3), editable. |
| `Tier` | **Required**, 0–4 (FR.34.20). No default. |
| `ContextWindow` | Optional integer, 1,000–10,000,000 tokens (FR.34.19). |
| `MaxOutputTokens` | Optional integer, 1–1,000,000 (FR.34.19). |
| `SupportsVision` | Image input. **Default on** (Architect decision A9, 2026-12-02), so screenshots read by the CLI reach the model. For a text-only model the User turns it off; otherwise its provider rejects the image. |
| `SupportsReasoning` | Default on. When off, the model offers no efforts (FR.34.9) and the translator sends reasoning disabled (FR.34.16). |
| `EchoReasoning` | Default off. Only for Type OpenAI (FR.34.16). |

- **The id.** `<slug>` is made from the display name when the model is first saved: lower case, every run of characters outside `a–z` and `0–9` becomes one `-`, leading and trailing `-` removed, at most 40 characters; an empty result becomes `model`. If `api:<slug>` is taken, `-2`, `-3` and so on are appended. The id is the model's identity for sessions, schedules, the catalog and the gateway path. Renaming the display name never changes it. Deleting a model never frees its id for a different model within the same run of the daemon.
- **Validation** runs in the Settings tab and again in the daemon (`apiModels.save`, `-32602` with a message naming the member).
- An `api:` id is **never** treated as a GPT id or a Claude id (FR.33.4, FR.16.1). Id matching is case-insensitive and returns the catalog form (FR.12.35).

**FR.34.3 — Endpoint URL and type.** The User pastes the URL the provider's documentation shows. Tessyn derives the Type and the URL it calls **from the URL only**. There is no special case for any provider: OpenRouter is OpenAI-type unless its URL says otherwise. (Architect decision A3.Q6, 2026-12-01: the translator is used as much as possible, because only real usage uncovers its issues.) The Type column shows the result and stays editable.

| The pasted URL (trailing `/` ignored) | Type | URL called |
|---|---|---|
| ends with `/chat/completions` | OpenAI | the URL as pasted |
| ends with `/v1/messages` | Anthropic | base = the URL without that suffix; `<base>/v1/messages` is called |
| ends with `/anthropic` | Anthropic | base = the URL; `<base>/v1/messages` is called |
| ends with `/api/chat` (Ollama's native API) | OpenAI | the same origin + `/v1/chat/completions` (Ollama serves an OpenAI-compatible API) |
| ends with `/v1` | OpenAI | the URL + `/chat/completions` |
| a bare host (no path) | OpenAI | the origin + `/v1/chat/completions` |
| anything else | OpenAI | the URL + `/chat/completions` |

- Rows are tested top to bottom; the first match wins.
- **Anthropic is chosen only when the URL says so** (`/v1/messages` or `/anthropic`).
- **Editing the Type by hand** keeps the pasted URL. Forcing Anthropic on a URL that is not an Anthropic row uses as base the URL with a trailing `/chat/completions`, `/v1/messages` or `/v1` removed. Forcing OpenAI uses the "anything else" row. Once the Type is set by hand, editing the URL no longer changes it.
- **Test (FR.34.8) only reports the outcome.** It never changes the Type or the URL.

**FR.34.4 — Key store.** Provider keys live in the **API key store** (`IApiKeyStore`), never in `appsettings.json`.
- **File.** `%AppData%\TessynDesktop\api-keys.dat`: one file, one DPAPI blob (`DataProtectionScope.CurrentUser`) holding a JSON object of `name` to `value`. Written to `api-keys.dat.tmp` and moved over the target. Reads and writes are serialised by one lock. A missing, corrupt or other-user file loads as empty and logs a Warning (the pattern of `TelegramTokenStore`, FR.21.6).
- **Names.** 1–64 characters from letters, digits, space, `.`, `_`, `-`. Unique case-insensitively. Leading and trailing spaces are not allowed.
- **Values.** Non-empty, at most 8,192 characters, no line breaks. The value is trimmed of surrounding spaces and line breaks when stored.
- **Write-only.** A client can set a value and delete a key. No method returns a value (FR.34.5, FR.34.26).
- **Delete is refused while a model uses the key.** The error names those models by display name. A model whose key is missing is reported by `hasKey: false` (FR.34.5) and fails its turns (FR.34.23).
- **No origin binding.** A key is stored by name, not by URL, so changing a model's endpoint does not clear its key (the origin rule of FR.20.10 is not applied). The gateway sends a key only to the host in the URL of the model that uses it.

**FR.34.5 — Remote API: administration.** All of these methods are **loopback only** (`remoteCallable: false`; the relay answers `-32601`). Wire: [tdcp-spec 10.A15](/docs/refactoring/tdcp-spec.md).

| Method | Does |
|---|---|
| `apiKeys.list` | Returns `[{ name, usedBy: [<model id>…] }]`. Never a value. |
| `apiKeys.set { name, value }` | Creates or replaces a key. The result is `{ name }`. |
| `apiKeys.delete { name }` | Deletes a key. Refused with `-32602` while a model uses it. |
| `apiModels.list` | Returns every definition with `hasKey`. |
| `apiModels.save { model }` | Creates (no `id`) or updates one definition. Returns the saved definition with its `id`. |
| `apiModels.delete { id }` | Deletes a definition. Sessions that name it keep the id (FR.34.23). |
| `apiModels.test { model }` | Runs the Test of FR.34.8 on the given (possibly unsaved) fields. |

- **Capability** `apiModels.admin`, announced on the **loopback** `client.hello` only.
- **Events.** A new event `apiModels.changed { reason: "models" | "keys" }` is published after every `apiKeys.set`, `apiKeys.delete`, `apiModels.save` and `apiModels.delete`. It is added to `RemoteProtocol.AdminLocalOnlyEvents`, so the relay does not forward it. `catalog.changed` (already local only) is published after every model save or delete, so the pickers reload (FR.34.9).
- The request of `apiKeys.set` is the only message that carries a key value. The client does not log it (FR.34.26).

**FR.34.6 — Settings tab "API Models".** A new tab after **Models and profiles**. It is a normal Settings editor (`ISettingsEditor`): its edits wait for the window's **Save**, count in `HasChanges` and in the unsaved-changes guard (FR.4.7), and the guard names it (`Unsaved changes in API Models.`).
- **Rows.** One row per model with: **Display name**, **Endpoint URL**, **Model name**, **API key** (a dropdown), **Type**, **Test** and a remove button. Below the rows: **Add model**.
- **API key dropdown.** The stored key names (from `apiKeys.list`), then **Create new…**. It shows names only.
- **Type column.** Shows `Anthropic` or `OpenAI`. It follows the URL until the User changes it (FR.34.3).
- **Advanced expander** on each row: **Context window**, **Max output tokens**, **Image input (vision)**, **Reasoning**, **Echo reasoning** (enabled only for Type OpenAI), **Orchestration tier** (required; a dropdown `0 Local`, `1 Haiku`, `2 Sonnet`, `3 Opus`, `4 Fable`, with no pre-selected value).
- **Stored keys list** under the rows: each key name with **Replace value…** and **Delete**. These act at once (like the Telegram token, FR.21.7). Delete shows the refusal text of FR.34.4 when a model uses the key.
- **Row errors.** An invalid field shows its message under the row. A Save with any invalid row writes nothing (FR.34.7).
- **A removed row** is deleted on Save.
- The tab shows a note instead of its controls when the daemon does not announce `apiModels.admin`.
- UI Automation names: `API Models tab`, `Display name`, `Endpoint URL`, `Model name`, `API key`, `Type`, `Test`, `Add model`.

**FR.34.7 — Save, and the key dialogs.** On the window's **Save**:
1. **Validate every row.** Any error stops the Save before anything is written.
2. **Collect the key dialogs.** For each row whose API key is **Create new…**, in row order, a **key dialog** opens. It asks for the **key name** (pre-filled with a suggestion from the endpoint host, for example `openrouter`; checked by the name rules and for uniqueness, also against the names given in earlier dialogs of this Save) and the **key value** (a masked box). Every such row gets its own dialog. To use one key on two rows, the User stores it first and picks its name in both.
3. **All dialogs are answered before anything is written.** **Cancelling any of them aborts the whole Save**: no key is stored, no model is saved, no row changes, and the tab keeps its edits.
4. **Then write**, in this order: every new key (`apiKeys.set`), every changed or new model (`apiModels.save`), every removed model (`apiModels.delete`). A failed call shows its error on its row, and the tab reloads the daemon's state. Keys already written stay stored.
5. The key value is cleared from the dialog's view model as soon as it is sent.

- **The dialog** is a new dialog kind of the dialog service (key name plus masked value), not a plain input dialog. The same dialog, with the name fixed and read-only, serves **Replace value…**.
- **E2E.** The key dialog can be answered in `--test-dialog` runs with a new script entry **`key:<name>=<value>`**: it sets the name and the value and accepts. `cancel` cancels it. A `key:` entry shown to any other dialog kind cancels that dialog (as `text:` and `choice:` do on the wrong kind). The log line for the answer names the key and never the value. Test keys are fake.

**FR.34.8 — Test button.** **Test** on a row checks the row as it is on screen, even unsaved.
- It runs through the **same gateway code path as turns** (FR.34.14–FR.34.16), not a copy of it, with the row's fields and its stored key.
- It sends two requests: **(1)** a request for one token of output; **(2)** a **tool-call probe**: a request that offers one small tool and asks for a result that needs it.
- **Outcomes** (shown as text on the row, with the measured time):

| Outcome | When |
|---|---|
| **Calls tools** | Request 1 answered and request 2 returned a tool call. |
| **Answers but no tool call** | Request 1 answered and request 2 answered with text and no tool call. |
| **Key rejected** | The provider answered 401 or 403. |
| **Model unknown** | The provider says the model does not exist (404, or 400 with the provider's "not a valid model" wording). |
| **Reachable** | Request 1 answered but request 2 failed with another error; the text says which. |
| **Unreachable** | A network failure, a TLS failure or a timeout; the text says which. |

- **Busy state.** The row's Test button is disabled while its Test runs and shows a busy mark. Each row has its own state. The call uses the **interactive request timeout** (`InteractiveRequestTimeout`, as `mcp.authorize`).
- **A row whose key is Create new…** cannot be tested (the key is not stored yet). The button is disabled with the tooltip `Save the new key first.`
- **Test only reports.** It never changes the Type or the URL (FR.34.3).
- Test sends no secret except through the gateway code. Its result never holds a key.

**FR.34.9 — Catalog and pickers.** (Amends FR.12.3, FR.18.7, FR.33.2.)
- **`ModelProvider` gains `Api`**, sent as `"api"`. Clients that do not know the value must treat it as an API model, not as Claude (the WPF and web pickers are updated in the same change).
- **Order in both pickers:** Default, Claude, GPT (ChatGPT plan), Local, **API**. The group header is **API**. A header is shown only when something other than Claude exists (as today).
- **`catalog.get`** lists each API model with `id`, `displayName`, `provider: "api"`, `engine: "claude"` and `efforts`. **It never carries the URL, the key name, the key, the Type or the provider model name.** No price member exists (FR.34.18).
- **Efforts.** A model with `SupportsReasoning` on offers the Claude list (Max, High, Medium, Low). With it off, `efforts` is empty and the picker shows only Default.
- **Source and cache.** The daemon merges the API models into the model list synchronously when it starts and again after every save or delete, then publishes `catalog.changed`. `models.refresh` (FR.12.34) also re-reads them. No provider is called to build the catalog.
- **Namespaced ids.** The `api:` prefix keeps an API id from colliding with a Codex id or an Anthropic id (FR.34.2).
- **Command line.** The id is passed as `--model api:<slug>`. It contains no space and needs no quoting.

**FR.34.10 — One route resolver.** One function turns a resolved model into a **route** for the CLI: `Anthropic`, `Ollama` (base URL) or `Api` (model definition, gateway base URL, token, environment values of FR.34.11). It replaces the three copies of the Ollama-only decision in `TurnSettingsResolver`, `SessionTurnService` and `SessionCompactionService`.
- The route is used by **every** way the CLI is launched: the interactive turn, the headless turn (scheduled, orchestrated, Telegram, web), compaction (Auto-Compact and Compact now), mid-run corrections, and the Streaming Session Mode spawn.
- The route record replaces `OllamaBaseUrl` in `TurnSettings`, `StreamingSpawnParams`, `IClaudeProcessManager.SendMessageAsync` and `ClaudeProcessLauncher.Start`. The model lookup is case-insensitive.
- The Local Tool Profile decision (FR.12.21) and `disableTools` come from the same resolver. **An API model has no tool-incapable gate** in version 1: it always runs with tools. The Test button (FR.34.8) tells the User when a model does not call tools.
- A route for an API model **cannot be built** when the model is not in the registry or its key is not stored. The turn is refused (FR.34.23).

**FR.34.11 — The CLI environment for an API turn.** The CLI process gets:

| Variable | Value |
|---|---|
| `ANTHROPIC_BASE_URL` | `http://127.0.0.1:{port}/api-models/{id}`, the port being the listener's live port at spawn time |
| `ANTHROPIC_AUTH_TOKEN` | the **gateway token** of this process (FR.34.14) |
| `ANTHROPIC_API_KEY` | `""` (empty) |
| `ANTHROPIC_SMALL_FAST_MODEL`, `ANTHROPIC_DEFAULT_HAIKU_MODEL`, `ANTHROPIC_DEFAULT_SONNET_MODEL`, `ANTHROPIC_DEFAULT_OPUS_MODEL`, `CLAUDE_CODE_SUBAGENT_MODEL` | the API model id, so background calls, WebFetch and subagents never ask for a Claude model |
| `CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC` | `1` |
| `CLAUDE_CODE_AUTO_COMPACT_WINDOW` | the model's context window, **only when set** (FR.34.19) |
| `CLAUDE_CODE_MAX_OUTPUT_TOKENS` | the model's max output, **only when set** (FR.34.19) |
| `NO_PROXY` | `127.0.0.1,localhost`, only when a proxy is configured (below) |
| `CLAUDE_CONFIG_DIR` | the session's profile folder (FR.34.12) |

- **`CLAUDE_CODE_DISABLE_EXPERIMENTAL_BETAS` is not set.** The spike measured that it turns off deferred tool loading and adds about 10,000 input tokens per request.
- **Inherited variables.** The launcher removes every inherited `ANTHROPIC_*` and `CLAUDE_CODE_*` variable that it does not set itself, so a stray key or base URL in the daemon's environment cannot reach the CLI. `CLAUDECODE` is removed as today.
- **Proxy.** The CLI's traffic to the gateway is loopback and must not use a proxy. When `AppSettings.HttpsProxy` is set, the CLI gets the proxy variables as an Anthropic session does (its tools and WebFetch need them) plus `NO_PROXY=127.0.0.1,localhost`. `NODE_TLS_REJECT_UNAUTHORIZED` is not set: the CLI makes no TLS connection to the provider.
- **No provider key is ever in the environment, the arguments or the logs** (FR.34.26). The gateway token is in the environment and nowhere else.
- The Ollama route (FR.12.14) keeps its environment, except for `CLAUDE_CONFIG_DIR` (FR.34.12).

**FR.34.12 — Profile and config folder.**
- An API session **keeps its Tessyn profile** (FR.12.6, FR.12.27 pins, FR.31.1 attachment `profileKey`). The CLI runs with `CLAUDE_CONFIG_DIR` set to the session's profile folder (not set for the Default profile, as for Anthropic sessions). The transcript (JSONL), settings, skills and MCP configuration therefore stay with the session.
- **The same change applies to Ollama sessions.** Today an Ollama turn runs without `CLAUDE_CONFIG_DIR`, so a model switch between Claude and Ollama looks for the conversation in the wrong folder and the session loses its context. With the change, `--resume` finds the conversation in the profile folder for every route.
- **The profile picker stays visible** for API models (and stays as it is for Ollama).
- The profile's OAuth credentials are not used for an API turn: `ANTHROPIC_AUTH_TOKEN` is the gateway token and `ANTHROPIC_API_KEY` is empty. **Evidence (spike A, runs R10–R12, `.apimodels-work\spike\anthropic\report.md`):**
  - **R10:** with a stored claude.ai login (a fake `.credentials.json`) in `CLAUDE_CONFIG_DIR`, the CLI sent only `ANTHROPIC_AUTH_TOKEN`. The login was never used.
  - **R11:** `--resume` across a model change **in the same config folder** kept the context (the model answered from the earlier turn; the history was replayed).
  - **R12:** the same `--resume` with a **different** config folder failed: `No conversation found with session ID: …`, exit code 1, result subtype `error_during_execution`. That is today's Ollama context loss, which this requirement fixes.
  - TC.AM.86 repeats the check as a manual test on a real profile.
- A profile pinned to the session that no longer exists fails the turn, as FR.12.27 says.

**FR.34.13 — A route change restarts a streaming session's process.** A Streaming Session Mode process (FR.19) is started with its route. When the resolved route of the session changes (Claude, local model, an API model, or another API model; or the same API model with a changed definition), the process is **stopped and started again** on the session's next turn, so the new route applies. Today such a change is ignored until the process dies.
- A change of model within the Claude route keeps today's behaviour (FR.19.8 locks the selectors while the process lives).
- A redirected headless turn (FR.19.13) uses the live process only when its route equals the process's route. Otherwise the process is restarted first.
- The restart mints a new gateway token and revokes the old one.

**FR.34.14 — The gateway.** The gateway runs on the daemon's existing loopback listener (`AgentMcpServer`, `127.0.0.1` only). It needs that listener: when agent tools are disabled and the listener does not run, an API turn fails with `API models need the daemon's local listener (Settings > General > Agent tools).`
- **Paths.** `POST /api-models/{id}/v1/messages` and `POST /api-models/{id}/v1/messages/count_tokens`. The id may arrive percent-encoded (`api%3Adeepseek`). **The query string is kept** (the CLI sends `?beta=true`). The route is tested before the `/mcp` prefix test. Any other path or method under `/api-models/` answers 404 or 405 in Anthropic's error shape.
- **No browser.** A request with an `Origin` header is refused with 403, even with a valid token.
- **Authentication.** The token is accepted as `Authorization: Bearer <token>` or `x-api-key: <token>`.
  - It is a **gateway token**, minted per CLI process, kept **in memory only**, bound to one session and one model id, and **revoked when the CLI process exits** (and when the process is restarted, FR.34.13). A token used on another model's path is refused (403).
  - It is compared in **constant time**. It is looked up through an in-memory index, not by scanning the session tree under the settings lock.
  - It is **not** the session's agent token (`AgentToken`): that one is stored in plain text in `appsettings.json` and grants the cmx tools.
  - A missing, wrong or revoked token answers 401 `authentication_error`.
- **Errors** are Anthropic's shape: the HTTP status and `{"type":"error","error":{"type":…,"message":…},"request_id":"req_…"}`; inside a stream, an `event: error` with the same JSON. They are never JSON-RPC errors. They never contain a key, a token or the upstream query.
- **Outbound.** Requests to the provider honour the `HttpsProxy` setting (`AppSettings.HttpsProxy`), use an HTTP client of their own (not the shared singleton), and send the stored key (FR.34.15, FR.34.16). The timeouts are `Constants.ApiModels`: connect 30 s, and no byte from the provider for 300 s ends the request with 504.
- **Streaming.** The response is flushed per chunk. When the CLI disconnects (Stop kills its process), the provider request is cancelled. `Stop()` of the server cancels every open gateway request.
- **`count_tokens`** is answered locally with `{"input_tokens": N}` (an estimate; [translation reference](/docs/business-analysis/API-Models_OpenAI-Translation.md) section 4). It is never forwarded.
- **Logging.** A request is logged at Debug with the model id, the Type and the status. Never a header, a body, a key or a token.

**FR.34.15 — Pass-through (Type Anthropic).**
1. **URL.** The request goes to `<Anthropic base>/v1/messages` (FR.34.3) with the query string as received.
2. **Body.** The body is forwarded with only two changes: **`model` is replaced by the provider model name**, and **`metadata.user_id` is removed** (the CLI's device id; a `metadata` object left empty is removed too). Every other member (`thinking`, `output_config`, `context_management`, `tools`, images) is forwarded unchanged.
3. **Headers.** All the CLI's headers are forwarded (`anthropic-version`, `anthropic-beta`, `x-app`, `User-Agent`, `X-Stainless-*`, the session id), **except** the client's authentication (`Authorization`, `x-api-key`), `Host`, `Content-Length`, `Origin` and the hop-by-hop headers. The stored key is added as **`Authorization: Bearer <key>` and `x-api-key: <key>`**.
4. **Response.** The status, headers and body are streamed back **unchanged**, except that `set-cookie` is dropped. Compression is decoded by the gateway and `Content-Encoding` is not forwarded.
5. **Errors from the provider** are forwarded with their status and body. A 401 is rewritten to `API model '<name>': the provider rejected the key. Check it in Settings > API Models.` in Anthropic's error shape.
- Extra members in the provider's stream (`provider`, `cost`, `is_byok`, `cost_details`) are passed through. The CLI ignores them. The gateway reads no usage and keeps no tally (FR.34.17).

**FR.34.16 — Translation (Type OpenAI).** The gateway translates Anthropic Messages requests into Chat Completions requests, and the answers back, **exactly as written in the [translation reference](/docs/business-analysis/API-Models_OpenAI-Translation.md)**. That document is normative. In short:
- The body, tools, tool choice, images, tool results and stop reasons follow its sections 1, 2 and 2.4.
- **Reasoning.** The CLI always sends `thinking: {"type":"adaptive"}` and `output_config.effort`. The gateway maps them to the provider's `reasoning` setting and **always sends an explicit setting**, because a model may have reasoning on by default and bill it as output (reference 1.5). A model with `SupportsReasoning` off always gets reasoning disabled.
- **Thinking blocks** carry an **empty signature** (the spike showed the CLI echoes empty signatures back and accepts them). A thinking block in the history is dropped by default.
- **Echo reasoning** (the per-model flag, default off) is **the only way** the provider's `reasoning_details` goes back to the provider: the details are carried in the block's signature and put back on assistant turns that have tool calls (reference 2.2). Providers that refuse a tool loop without their reasoning need it.
- **Errors** map as in reference section 3. **Usage** maps as in 2.5, because the CLI reads `output_tokens` and the context size from it. The provider's cost is dropped.
- **Images.** With `SupportsVision` off, images become a text placeholder (reference 1.1).
- The CLI's own tools and server tools: server tools (`web_search_*` and similar) are dropped from the request.

**FR.34.17 — No cost for API turns; tokens as the CLI reports them.** (Amends FR.17.1–FR.17.3.) **Showing usage and cost for API models is out of scope, deferred by the Architect (2026-12-01).**
- For an API turn Tessyn reports **no cost**: `TurnResultModel.CostUsd` is 0 and no cost is shown. The CLI's `total_cost_usd` is dropped for API turns because it is wrong for these models (spike A: about US$0.11 claimed against US$0.001–0.007 real).
- **Tokens pass through as the CLI reports them**, as for Ollama (FR.17.1): `InputTokens` and `OutputTokens` come from the CLI's result. They count against `budgetTokens` (FR.17.3).
- **The gateway does no usage or cost accounting.** It keeps no tally, no prices and no cost. (The translator still maps the provider's usage into the Anthropic response, because the CLI reads it, FR.34.16.)
- The definition and the catalog carry **no price members** (FR.34.2, FR.34.9).

**FR.34.18 — Status bar label.** (Amends FR.18.2.) The left side of the status bar shows an API model as `<display name>  ·  API`, the way Ollama shows `<id>  ·  local`. There is no price part. **The plan bars (FR.18.3) are not changed:** there is no hiding rule, and they show the session's profile as for any session.

**FR.34.19 — Context window and output limit.** The CLI assumes a 200,000-token window for a model it does not know (the spike model has 1,000,000), and would not compact before the provider refuses. Therefore:
- `CLAUDE_CODE_AUTO_COMPACT_WINDOW` is set to the model's `ContextWindow` and `CLAUDE_CODE_MAX_OUTPUT_TOKENS` to its `MaxOutputTokens`, each **only when the member is set** (FR.34.11).
- With no context window set the CLI's own default applies. The Advanced expander shows the hint `Unset: Claude Code assumes 200,000 tokens.`
- The translator keeps `max_tokens` above the reasoning budget (reference 1.5).

**FR.34.20 — Tiers.** (Amends FR.16.1, FR.16.4.)
- **Every API model has an explicit tier** (0 Local, 1 Haiku, 2 Sonnet, 3 Opus, 4 Fable), **required** at creation (FR.34.2). It **overrides FR.16's substring rule**: an OpenRouter id such as `anthropic/claude-opus-…` must not become tier 3 by its name.
- The tier resolver looks up the `api:` id in the registry first and returns its `Tier`. An `api:` id that is not in the registry has tier 0; the substring rule is never applied to it.
- The caller's tier (FR.16.4) for an API session is its model's configured tier. The checks of FR.16.2 and FR.16.6 use it unchanged.

**FR.34.21 — The Tools popup for API models.** (Amends FR.12.21–FR.12.23.)
- The Tools button (FR.12.22, FR.12.23) is shown when the directory's selected model is **local or an API model**.
- **Default for an API model: all tools** (every native tool, the cmx server and every enabled registry server), not the lean local set. With no saved selection the CLI runs without `--tools` and without `--strict-mcp-config`, as for Claude.
- **Per folder, kept separately.** A directory stores one selection for local models (`LocalToolProfile`, as today) and one for API models (`ApiToolProfile`). Switching a folder's model between a local and an API model shows each one's own selection and master switch.
- The popup, the master switch, the press-and-hold gesture and the CLI mapping are those of FR.12.21–FR.12.23, with the API selection read in place of the local one.
- WebSearch is a server-side Anthropic tool. It stays in the checklist but is not supported for API models (see Out of scope in version 1).

**FR.34.22 — Orchestration with API models.** (Amends FR.15.1, FR.15.10, FR.15.15, FR.16.)
- `spawn_session`, `orchestrate_parallel`, `orchestrate_pipeline`, `set_session_model` and `create_session` accept an **`api:` id**. The tier check uses FR.34.20.
- An `api:` id that is **not in the registry** is an error that lists the API models (`api:<slug>` and display name; the first 12, then `(+N more)`). Other ids keep today's behaviour.
- An API model whose key is missing is refused at the call: `API model '<name>': key '<key>' is not stored.` No session is created.
- **Profiles.** The child's profile follows the inherit rule of FR.15.14 (Claude profiles, FR.34.12).
- The tool descriptions add: `API models (ids starting with api:, from catalog.get) run through the Claude Code CLI on a hosted provider and bill the user's provider key.`
- API workers count in `MaxConcurrentWorkers` (FR.15.5) and `budgetTokens` (FR.34.17).

**FR.34.23 — A deleted model or a missing key fails the turn.** There is **no silent fallback to Claude** (this overrides the fallback behaviour of FR.12.4, FR.12.35 and FR.33.4 for `api:` ids).
- A turn whose resolved model is an `api:` id that is not in the registry is **refused** before any process starts, with `API model '<id>' no longer exists. Pick another model, or add it again in Settings > API Models.`
- A turn whose model's key is not stored is refused with `API model '<name>': key '<key>' is not stored. Set it in Settings > API Models.`
- The refusal is reported like a pin to a missing profile (FR.12.27): the turn ends as refused, nothing is written to the transcript, Telegram sends "Turn failed: …", the scheduler posts a mailbox note.
- **Pickers.** A session whose stored model is a deleted `api:` id shows Default, as FR.12.35 says for any model that left the catalog, and keeps the stored id. A `default` sent back leaves it as it is, so a send still fails with the message above until the User picks another model.
- **Schedules** (FR.14.13): a schedule pick of such a model is rejected at add time (`-32602`); a stored pick that stops resolving **refuses** the turn instead of running on the session's own settings.
- A key deleted while a CLI process is running makes the gateway answer 401 `authentication_error` with the missing-key message. (Deleting a key that a model uses is refused, FR.34.4; this covers a hand-edited or lost key file.)
- **If the listener is down** the turn fails as FR.34.14 says.

**FR.34.24 — Claude Assist and helper calls never use API models.** Titles, semantic search and every other Claude Assist call (FR.13.14) and helper job (FR.30 reserved) never use an API model, as they never use Ollama. `ClaudeAssistService`'s fallback order skips `api:` models. Compaction of an API session is the exception that is not a helper call: it runs on the session's own route (FR.34.10).

**FR.34.25 — Tessyn Web.**
- The model picker of the web client shows API models in an **API** group after Local, from `catalog.get` (FR.34.9). The profile and effort selects follow the model's engine (`claude`).
- **Keys and model definitions are managed only in the desktop app.** Every `apiKeys.*` and `apiModels.*` method is loopback only; the relay answers `-32601`. The relay's list of 21 remote-callable methods (FR.25.31) does not change. `apiModels.admin` and `apiModels.changed` never reach a browser.
- A web turn may carry an `api:` id as its per-turn model (FR.25.33): it is validated as in FR.34.22 and refused as in FR.34.23.

**FR.34.26 — Keys never leak.** (Amends FR.25.07.)
- A provider key **never** appears in: the CLI's environment, its arguments, any log line, a session JSONL or transcript, `catalog.get`, `settings.get`, `apiModels.list`, `apiKeys.list`, `apiModels.test` or any other client result, an event, or the Remote API's error text.
- The gateway token appears only in the CLI's environment and in daemon memory. It is written to no file and no log.
- **`api-keys.dat` joins the Focus-reference denied paths** (FileAccess, FR.26, `docs/features/focus-references-attachments-previews.md`): `file.read` and `file.preview` refuse it on every transport.
- The only message that carries a key value is `apiKeys.set` (loopback). The client library and the daemon do not log its parameters.
- A model that runs `env` in its Bash tool sees the gateway token (useless outside the process: bound to one model, revoked on exit) and **never the provider key**. That is why the key is not in the environment (the reason for the gateway).
- The text of every refusal and error names a key by its **name**, never by value.

**FR.34.27 — Testability.**
- **No real provider is needed in unit, integration or E2E tests.** The gateway's outbound client is created through an interface. Tests use **a fake Anthropic-type upstream** and **a fake OpenAI-type upstream** that run in the test process on a loopback port and play scripts of canned exchanges (the spike's recordings under `.apimodels-work\spike\` are the source): a streamed answer, a tool call, an error status, a slow stream, a dropped connection.
- **Fixtures.** The recorded Chat Completions streams and bodies (`.apimodels-work\spike\openai\fixtures\`) are copied into the tests as golden input; the translated Anthropic events are golden output.
- **A fake `claude` executable** (as the WPF E2E harness has) makes requests to the `ANTHROPIC_BASE_URL` it was given, so the whole path (launcher, gateway, fake upstream, transcript) is tested without the real CLI.
- **Test keys are fake** (`sk-test-…`). The test key store uses a temporary path.
- **Contract tests.** Golden files for `catalog.get` with API models, the `apiKeys.*` and `apiModels.*` results, the `client.hello` capability on loopback and on the relay, and the `AdminLocalOnlyEvents` list.
- Real-provider checks are **manual** test cases with the User's OpenRouter key (TC.AM.83–TC.AM.86).

**FR.34.28 — Well-known usage providers.** Tessyn tracks provider usage for a curated list of **well-known providers**. Each entry is identified by its endpoint host, decided the same way the Type rules read a URL (case-insensitive host, port-insensitive, any path):

| Provider | Host | The key used | Data source | Window is |
|---|---|---|---|---|
| Venice | `api.venice.ai` | the model's inference key, sent as `Authorization: Bearer` | `GET https://api.venice.ai/api/v1/api_keys/rate_limits` | the **billing epoch**: from `nextEpochBegins` (daily, UTC); the last full one runs from the present back to the previous `nextEpochBegins`. |
| OpenRouter | `openrouter.ai` (also a `*.openrouter.ai` subdomain) | the model's key | `GET https://openrouter.ai/api/v1/key`, merged with `GET https://openrouter.ai/api/v1/credits` for the **key limit** when `/key` has none | its own `usage_daily` (UTC day) and `usage_monthly` (UTC month) |

- The list lives in code (`Constants.ApiModels.Usage.Providers`); the **first** provider whose host matches the model's endpoint is the model's provider. A model on any other host is **untracked** and keeps FR.34.18 as-is.
- **The provider key is never returned by a method and never leaves the key store** (FR.34.4, FR.34.26): the usage service asks the key store to make the provider's GET, and RECEIVES ONLY THE RESPONSE BODY.
- A session's usage source is chosen by the **stored** model of the node, resolved case-insensitively with `api:` ids — not per turn (it would make the bar flip during a turn the instant a temporary reply runs on a different model).

**FR.34.29 — Venice usage: two utilisation percentages.** Venice reports balances, not utilisation, so Tessyn tracks a **baseline** and turns the balances into two percentages:

- **Baseline.** The first good reading of a model's key is remembered per model id: **`Bundle`** (bundled credits, the primary balance; fall back to `USD` when the credits are absent) and **`USD`** (the dollar balance). It is remembered only when it grows — a smaller `bundle` refreshes the credit side **without** raising the dollar side. The baseline has no "used" figure of its own: USD-used means "drawdown against the remembered amount".
- **Bottom bar — credits left.** Utilisation = `bundle / baselineBundle × 100`, `label: "Credits"`. `resetsAtUtc` = `data.nextEpochBegins` (the daily rollover; `isStale` reported as for any window, FR.18.8). Values at or above 100 % render as 100 %. The baseline "snaps down" to the balance on a drop (so a spent-then-topped-up balance does not show a permanently oversize figure).
- **Top bar — USD used.** Utilisation = `(baselineUsd − usd) / baselineUsd × 100` (0 when `baselineUsd` is 0), `label: "USD"`, `isCumulative: true` — **no "resets" suffix is shown** (the Architect's "used since tracking began", 2026-12-02).
- **Credits shown, USD absent:** a balance with a `bundle` but no `USD` shows the credit bar and omits the dollar bar. A balance with `USD` but no `bundle` shows the dollar bar and a zero-filled credit bar (the credits-left % cannot be computed past the USD drawdown).
- **A window's** `Utilization` is always clamped to `0.0–100.0`; `isStale` for the credit bar is `true` once `nextEpochBegins` has passed, so the bar re-reads on the next fetch (FR.18.8).

**FR.34.30 — OpenRouter usage: today and month in dollars.** The two bars carry **dollar amounts** (not a utilisation percentage):

- `/key` gives `usage_daily`, `usage_monthly`, `limit`, and `effective_budget` (`limit_usd`, `spend_usd`, `remaining_usd`, `reset_interval`, `resets_at`); `/credits` gives `total_credits`. When `/key` has no `limit` but `/credits` has `total_credits`, the **key limit is `total_credits`**.
- **Top bar — today.** `usedUsd = usage_daily` (0 when absent), `label: "Today"`. **Utilisation** = `usedUsd / limit × 100` when a limit exists, otherwise 0 %. `resetsAtUtc` = the next UTC-midnight.
- **Bottom bar — month.** `usedUsd = usage_monthly`, `label: "Month"`. **Utilisation** = `usedUsd / limit × 100` when a limit exists, otherwise 0 %. `resetsAtUtc` = `effective_budget.resets_at` when the effective budget's `reset_interval` is `monthly`, otherwise the end of the current UTC month.
- **Displays.** `apiModel.gateway.window` gets **`usedUsd`** and **`isCumulative`** (false here; a bar always shows a reset). A window **without a limit** shows its utilisation as 0 % and never colours "exhausted" (FR.34.32), so an unlimited key shows the amount with a full bar.

**FR.34.31 — The status-bar dollar mode and the label line.** When the open session's model is a tracked provider's API model, the WPF status-bar plan bars switch from the Claude profile bars to the provider's two windows (FR.18.3 as amended):

- The two slots are the same two `UsageWindowDto` slots; what changes is the **labeling** (`Credits`, `USD`, `Today`, `Month`) and an amount line. The bars still follow the running session, and switching back to a Claude/GPT/local session returns to the profile bars unchanged.
- **A dollars window shows its amount in its label** — `Today: $1.23 (used)`; **a cumulative window omits "resets <time>"** — `USD: 41%`.
- **`StatusBarViewModel` gains a `UsageText` line** (under or beside the two bars) showing the provider's **remaining balance**: Venice `Credits left <n> · USD left <n>`; with no credits, `USD left $<n>` (Architect decision A7, 2026-12-02); OpenRouter `Limit left $<n>` when a limit exists, `Confirm your limit on OpenRouter` when none. The daemon formats the line and sends it as `UsageResult.usageText` (a nullable string; omitted for a Claude or ChatGPT profile and for an untracked model); clients show it as given (Architect decision A6, 2026-12-02).
- On the wire each `UsageWindowDto` gains **`usedUsd`** (a nullable decimal) and **`isCumulative`** (nullable bool, omitted = false).

**FR.34.32 — When the provider data is fetched.** The provider usage cache is a **per-model** cache, kept in memory only (the Venice baseline lives only for the daemon run; it is not persisted):

- **Every human-prompt send** — `session.send`, and the WPF send path — invalidates the tracked-provider cache for the node's stored model and fetches fresh, **and**
- **every 5 minutes while a session with a tracked model is running**, on the existing usage-timer cadence.
- A fetch keeps the last good reading on a failed read (the FR.18.6 model); a 401 sets the state `unauthorized` and stops retrying for the daemon run, with the earlier reading frozen (FR.18.5). A parse of a changed shape yields "no data"; the earlier reading is kept.

**FR.34.33 — The `usage.get` model id and the web.** `usage.get` gains an optional **`modelId`** (`api:<slug>`) alongside `profileId` (§8.2). With a `modelId` the daemon resolves it to its tracked provider and answers the provider windows with `engine: "api"` and `profileName` = the model's display name; without it the call behaves exactly as today. The web client renders the provider windows from the same `UsageWindowDto` shape (dollars amount shown in the label, cumulative bars hiding the reset); no new capability, `protocolVersion` unchanged. `UsageResult` gains the additive `usageText` (FR.34.31, A6). Architect decision A4 (2026-12-02): a known `api:` model whose host is not a tracked provider answers the ordinary profile result unchanged (its provider is untracked, FR.34.28); an unknown model id is an invalid-params error (-32602).

**FR.34.34 — A provider 400 on a large request: one shortened retry.** (Architect decision A10, 2026-12-03.) Some providers refuse an oversized request with a bare HTTP 400 that does not say why (Venice answers `Invalid request parameters`). The CLI does not recognise such an answer as "prompt is too long", so it never compacts; it resends the same history and the session cannot recover (session `d8453657`, 2026-12-03). The gateway therefore handles a provider 400 to a session's `/v1/messages` request, on both Types, as follows:
- **Classification.** The gateway reads the provider's error body (at most 64 KB; the OpenRouter `metadata.raw` rule of FR.34.16 applies) and puts the 400 in one of three classes:
  - **Context:** the message names the context or the length (`context length`, `context window`, `too many tokens`, `maximum … tokens`, `prompt is too long`, `input is too long`, `exceeds … tokens`, `token limit`).
  - **Malformed:** the message names a part of the request: a tool call, tool use or tool result, the JSON, a schema, a role, an unknown or unsupported parameter, an image, the model. The request itself is wrong, and a shorter one would fail the same way.
  - **Unclear:** anything else, including an empty or unparsable body. It is treated as Context only when the request is **large**: its estimate is at least 32,000 tokens or half the model's window, whichever is smaller.
- **The window** is the limit the provider's message states, else the model's `ContextWindow` (FR.34.19), else the fallback **128,000 tokens** (`Constants.ApiModels.FallbackContextWindow`).
- **The retry.** A Context 400 (or a large Unclear one) is retried **once**, with a shortened conversation, before anything is sent to the CLI:
  - The target is the smaller of half the request's estimate and 60 % of the window. Estimates are characters / 4, an image or document block counts 800 tokens.
  - The gateway leaves out the **oldest whole exchanges**. The kept history starts at a user message that holds no `tool_result`, so **no `tool_use` loses its `tool_result` and no `tool_result` loses its `tool_use`**. The current exchange (from the last user message without a `tool_result`) is never cut. `system` and `tools` are unchanged.
  - The first user message (where Claude Code puts the session's context) is kept in front of the kept history when it is at most 10 % of the target.
  - The first kept user message starts with a note to the model: `[Tessyn: <n> earlier messages were left out of this request because it exceeded the model's context window.]`
  - When no earlier exchange can be left out, there is no retry.
- **At most one retry per user-visible turn.** A turn is identified by its last user message without a `tool_result`. After a successful retry, later requests of the same turn that are larger than the target are shortened the same way **before** they are sent: no extra round trip and no second retry. The next turn is sent in full again.
- **When the retry fails.** A retry answered with 400 again gives the CLI the **original** error, as without the guard. Any other answer of the retry (a success, a stream, 429, 5xx) is passed on as usual.
- **Not retried:** a Malformed or a small Unclear 400; any other status; an error inside a stream that already started; `count_tokens`; the Test button (FR.34.8, no session).
- **Logging.** Each classification and retry decision is logged with the model id, the request id, the class and the estimates: INF for a retry made or a turn shortened, WRN for a retry that failed or a request that cannot be shortened. Never the key, the gateway token or a body (FR.34.26).
- **Session notice.** A successful retry writes one SYSTEM entry to the session: `[API model] <display name>: the provider refused a request that was too large, so <n> earlier messages were left out of it. Compact the session (Compact now) to keep the full history.`
- **Why the gateway, and why shortening.** The gateway is the only place that sees the provider's answer and can retry inside the same request; the CLI only compacts by its own count against `CLAUDE_CODE_AUTO_COMPACT_WINDOW`, or after an error it recognises. Shortening keeps the turn alive. The CLI then sees the usage of the shortened request, so its own auto-compaction does not fire on it: that is why the notice asks the User to compact, which summarises the history instead of dropping it.
- **Prevention** is FR.34.19 unchanged: with `ContextWindow` set, the CLI gets `CLAUDE_CODE_AUTO_COMPACT_WINDOW` and compacts before the window. FR.34.34 is the recovery when the window is unset or wrong.

**FR.34.35 — A large tool set on a small window: one warning.** (Architect decision A10, 2026-12-03.) Tool definitions are sent with every request. Claude Code's 23 native tools are about 15,000 tokens (spike R5b); with the cmx server and registry servers the set reaches about 30,000 tokens, a large part of a 128,000-token window.
- The gateway estimates the `tools` of each `/v1/messages` request of a session as its JSON characters / 4.
- It warns when the estimate is at least **20 %** of the model's window (`ContextWindow`, else 128,000 tokens): `Constants.ApiModels.ToolLoadWarningRatio`. With the fallback window the threshold is 25,600 tokens.
- **Once per session and model** (node id and model id) for the daemon run: a WRN in the daemon log and one SYSTEM entry in the session: `[API model] <display name>: the tool definitions take about <n> tokens, <p> % of the model's <w>-token context window. Turn off tools you do not need (Tools button), or pick a model with a larger context window.`
- It is a warning only: the request is sent unchanged.

---

### Out of scope in version 1

- **WebSearch** and every other server-side Anthropic tool. A model may call them and fail. Search needs an MCP search server (FR.20).
- **claude.ai connectors** (Linear, Slack and so on): they depend on the claude.ai login and are not available to an API session.
- **Prompt-cache control** and any cache handling.
- **Using an API model for Claude Assist** and helper jobs (FR.34.24).
- **Discovering a provider's models** and listing them for the User, and **filling the Advanced fields automatically** (from OpenRouter's model list or any other source). The fields are entered by hand (Architect decision A3.Q7).
- **Usage and cost display for API models, prices, and any cost accounting** (deferred by the Architect, 2026-12-01; FR.34.17).
- **Several keys per model**, key rotation, per-provider rate limits and spend caps.
- **Editing keys or models from Tessyn Web, Telegram or the Remote API over the relay.**
- **Provider-specific features** of an OpenAI-type endpoint beyond the translation reference (structured outputs, `parallel_tool_calls: false`, PDF parts are written down but unproven).
- **A tool-incapable gate** for API models (Ollama has one, FR.12.13).

### Decisions for the Architect

| # | Question | Architect's answer |
|---|---|---|
| — | **Accepted by the Architect, 2026-12-01 (Focus A1):** a route inside the `claude` engine, both endpoint types in version 1, OpenRouter on day one, a daemon gateway that holds the keys, the Settings tab and its Save behaviour, a required tier, the Tools popup, the web group. | |
| A3.Q2 | Profile and `CLAUDE_CONFIG_DIR` of API sessions (FR.34.12). | **Accepted.** API sessions keep their profile and run with its folder as `CLAUDE_CONFIG_DIR`. The same fix for Ollama sessions. The profile picker stays visible. Evidence: spike runs R10–R12. |
| A3.Q3 | A streaming session whose route changes (FR.34.13). | **Accepted.** Restart the process so the new route applies. |
| A3.Q4 | A deleted API model or a missing key (FR.34.23). | **Accepted.** Fail the turn with a clear message naming the model. No silent fallback to Claude. |
| A3.Q5 | Tools selection (FR.34.21). | **Accepted.** Per folder, kept separately for local and for API models. API default: all tools. |
| A3.Q6 | OpenRouter's default Type (FR.34.3, FR.34.8). | **Rejected.** No OpenRouter special case, no fallback in Test, no switch offer. The Type comes only from the URL; Anthropic only when the URL says so. |
| A3.Q7 | Defaults for OpenRouter models. | **Rejected.** No auto-fill; the Advanced fields are entered by hand. |
| A3.Q8 | Cost source (FR.34.17). | **Rejected, and more:** no prices, no cost accounting. An API turn reports no cost. Usage and cost display for API models is deferred. |
| A3.Q9 | `metadata.user_id` (FR.34.15). | **Accepted.** Strip it. |
| A4 (2026-12-02) | `usage.get` with an untracked API model id (FR.34.33). | **Accepted.** The profile result, unchanged; an unknown id is -32602. |
| A6 (2026-12-02) | How clients get the remaining-balance line (FR.34.31). | **Accepted.** An additive `UsageResult.usageText`, formatted by the daemon; no new capability, `protocolVersion` unchanged. |
| A7 (2026-12-02) | The Venice balance line with USD but no credits (FR.34.31). | **Accepted.** `USD left $<n>`. |
| A10 (2026-12-03) | Guards after the Venice 400 incident (FR.34.34, FR.34.35). | **Accepted.** (a) A provider 400 gets one recovery attempt instead of only the raw error; (b) a warning when a small-window model gets a large tool set. |
