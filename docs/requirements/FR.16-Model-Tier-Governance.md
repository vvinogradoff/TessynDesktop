> Area file of the requirements (index: [README](README.md); old IDs and where they went: [ID-MAP](ID-MAP.md)). The text below is the unchanged existing text of this area; the batch of 2026-11-17 is at the end.

### FR.16 — Model Tier Governance

A session may only create or configure worker sessions using models at or below its own capability tier.

**FR.16.1 — Tier table:**
| Tier | Matches (substring in model ID) |
|---|---|
| 4 — Fable | `fable` |
| 3 — Opus | `opus` |
| 2 — Sonnet | `sonnet` |
| 1 — Haiku | `haiku` |
| 0 — Local | anything else (Ollama / unknown) |

Matching is case-insensitive substring search on the model ID string. If multiple substrings match, the highest-tier match wins.

**FR.16.2 — Enforcement:** The `ModelTierService.GetTier(string? modelId)` method computes the tier. Enforcement is applied in `AgentMcpServer` before processing `spawn_session`, `set_session_model`, `orchestrate_parallel`, and `orchestrate_pipeline`. A clear error is returned if `callerTier < requestedTier`. `send_to_session` does not take a model arg and therefore requires no tier check; the target session's tier is already fixed at spawn time.

**FR.16.3 — Per-session model persistence:** `SessionNodeModel` persists a `ModelId` (string, nullable). This is the model used for all turns (user-initiated, scheduled, and orchestrated) on that session. When `ModelId` is null or empty, the session inherits the effective model from the per-directory `SelectedModelId`, then the global app `SelectedModelId`.

**FR.16.4 — Caller tier resolution:** The caller node's tier is derived from its effective model: `callerNode.ModelId` → directory `SelectedModelId` → app `SelectedModelId`. An unconfigured session (all null/empty) falls back to `Constants.Agent.DefaultModelTier` (default: 2, Sonnet). This prevents unset sessions from being unable to spawn any workers.

**FR.16.5 — Turn model resolution (bug fix):** `SessionTurnService.RunTurnAsync` previously always passed `model: null` to `SendMessageAsync`, causing all headless turns (scheduled and orchestrated) to run on the CLI's default model regardless of the session's configured model. After this fix, `RunTurnAsync` resolves the effective model from `SessionNodeModel.ModelId` (falling back to directory/app selection), determines `ollamaBaseUrl` and `disableTools` from model provider, and passes these to `SendMessageAsync`.

---
## Amendments and additions (2026-11-18)

### Amendments to existing requirements

| Existing | Amended by | Change |
|---|---|---|
| FR.16.2 Enforcement | FR.16.6 | Also enforced on `create_session` (FR.15.15). |
| FR.16.3 Per-session model persistence | FR.12.35 | `ModelId` is also written by a sticky pick and by `create_session`. It may hold `default` (no `--model` flag, no fallback). |
| FR.16.4 Caller tier resolution | FR.16.6 | The caller's model is resolved by the shared rule of FR.12.35. |
| FR.16.1 Tier table ("Matching is case-insensitive substring search on the model ID string.") | FR.34.20 | An `api:` model has an **explicit, required tier** from its definition. The substring rule is never applied to it: an OpenRouter id such as `anthropic/claude-opus-…` is not tier 3 by its name. An `api:` id that is not in the registry is tier 0. |
| FR.16.2 Enforcement, FR.16.6 | FR.34.20 | Same call sites. The tier of an API model comes from the registry through the tier resolver. |
| FR.16.4 Caller tier resolution | FR.34.20 | The tier of an API-model session is its model's configured tier. |
| FR.16.5 Turn model resolution ("determines `ollamaBaseUrl` and `disableTools` from model provider") | FR.34.10 | The route (Anthropic, Ollama or API) comes from the one route resolver. |

### New requirements

**FR.16.6 — Tier check on `create_session`, and the caller's model.** `create_session` with a `model` is refused when the caller's tier is below that model's tier: `Tier violation: a <caller tier> session cannot create a <model tier> session. Caller model: '<id>', requested: '<id>'.` The caller's model comes from the shared rule of FR.12.35 without a pick: its `ModelId`, else the directory's, else the app's `SelectedModelId`. A `default` model or no model gives `Constants.Agent.DefaultModelTier`, as in FR.16.4.

---
## Amendments and additions (2026-12-03)

> **Why.** Sessions now run on four kinds of model: Claude, GPT (FR.33), API models (FR.34) and local Ollama models. The tier rule alone does not say which of them a session may hand to its workers. A Claude Opus orchestrator would start GPT workers, and an API orchestrator would start Opus workers on the Claude plan, only because their tiers allow it. This batch adds the **model domain** and a **reach table** (editable in Settings) that decides which domains a session's workers may use. It also makes the model of every worker required, checks local models for availability, and gives sessions the tool `list_models` and the guidance to stay with their own provider. Use cases: [UC.DOM.01](/docs/usecases/UC.DOM.01-Model-Domains.md). Test cases: [TC.DOM.01](/docs/testcases/TC.DOM.01-Model-Domains.md). Wire: [tdcp-spec 10.A14](/docs/refactoring/tdcp-spec.md) (the `settings.general` members).

### Amendments to existing requirements

| Existing | Amended by | Change |
|---|---|---|
| FR.15.1 tool table | FR.16.11, FR.16.14, FR.16.15 | Adds `list_models`; `spawn_session`'s `model` is required; the description texts. |
| FR.15.8 `orchestrate_*` | FR.16.11 | `model` is required. |
| FR.15.10 `set_session_model` | FR.16.9 | Checks reach for the caller's own descendants. |
| FR.15.11 skill | FR.16.15 | Adds the "Choosing worker models" section. |
| FR.16.2 Enforcement | FR.16.9, FR.16.13 | Adds the reach check at the FR.16.9 sites and fixes the order of the checks. |
| FR.16.4 Caller tier resolution | FR.16.10 | The caller's model is the model of its running turn. |
| FR.33.14 the examples "An Opus caller (3) can therefore start every GPT model …" and "A GPT `sol` session (2) can start Sonnet, Haiku, local and GPT tier-2 workers" | FR.16.8 | By default a Claude session starts no GPT workers and a GPT session starts no Claude workers. The tier examples apply only where the reach table allows. |
| FR.33.15 Orchestration with GPT sessions | FR.16.8, FR.16.15 | GPT workers of a Claude supervisor only where the reach table allows it. A GPT supervisor's Claude workers are refused by default. The description sentence points at `list_models`. |
| FR.33.16 Codex instructions and skill | FR.16.15 | The Codex skill gets the new section. |
| FR.34.22 Orchestration with API models | FR.16.8, FR.16.15 | By default a Claude caller may start API workers. An API caller may start only models on its own endpoint (host and key) and local models. A GPT caller starts none. The description sentence points at `list_models`. |
| FR.12.13 Ollama discovery | FR.16.12 | On-demand re-read (30 s) when a local model is named or `list_models` runs. |
| FR.4.4 Settings window, FR.33.17 Settings > General | FR.16.16 | The **Orchestration** section. |
| tdcp-spec §10.A14 `settings.general` | FR.16.16 | `orchestrationReach`, `orchestrationReachAreDefaults`, `resetOrchestrationReach`. |

### New requirements

**FR.16.7 — Model domains.** Every model id belongs to exactly one **model domain**: the provider its turns run on and bill to.
- `claude`: the Anthropic models of the curated catalog (FR.18.7); `default` while it runs on the Claude engine; an id in no catalog (FR.33.4: such an id runs on Claude).
- `gpt`: a model of the GPT catalog (FR.33.2); a GPT-looking id while the GPT list has not loaded (the FR.33.4 exception); `default` in the Codex default state (FR.33.21).
- `local`: a model of the Ollama list (FR.12.13). An id with an Ollama tag (`name:tag`, and not `api:`) that no catalog lists is a local model that is not available (FR.16.12).
- `api`: an API model (FR.34.2), split further by **endpoint**. An endpoint is the host of its `EndpointUrl` (lower case, port ignored) **together with** its key name (`ApiKeyName`). Two API models share an endpoint only when both match (A1.Q4).
  - Shown as `API: <host>, key '<key name>'`.
  - Logged as `api:<host>#<key name>`.
- **One function decides it** (`ISessionModelCatalog.DomainOf`, the single source of truth), with catalog membership first, as in FR.33.15. The order is:
  1. `api:` → api;
  2. in the GPT list → gpt;
  3. in the Ollama list → local;
  4. in the Anthropic list → claude;
  5. GPT-looking → gpt;
  6. `name:tag` → local (not available);
  7. anything else → claude.
- **Labels** for texts:
  - `Claude (Anthropic)`;
  - `GPT (ChatGPT plan)`;
  - `Local (Ollama)`;
  - `API: <host>, key '<key name>'`.
- A model domain is not the `ModelProvider` enum (FR.34.9): that enum has no endpoint.

**FR.16.8 — The reach table.** For each domain, the reach table says which domains a session's **workers** may use. The tier rule (FR.16.1–FR.16.6, FR.33.14, FR.34.20) applies in addition and is unchanged.
- **Stored** in `AppSettingsModel.OrchestrationReach` (`null` = the defaults). Edited in Settings (FR.16.16). A change applies from the next tool call, as FR.33.14's table does.
- **Defaults** (A1, 2026-12-03):

| A session on | may start Claude | GPT | API, same endpoint | API, other endpoints | Local |
|---|---|---|---|---|---|
| Claude | always | no | n/a | yes | yes |
| GPT | no | always | n/a | no | yes |
| API | no | no | always | no | yes |
| Local | no | no | n/a | no | always |

- **always:** a session may always use its own domain. The cell cannot be turned off (S4).
- **n/a:** only an API session has an endpoint. For a Claude, GPT or local session, every API model counts as "other endpoints".
- **The User is never restricted.** The model pickers, the User's own schedules, Tessyn Web and Telegram are unaffected. Only a session's cmx tool calls are governed.

**FR.16.9 — Where reach is checked.** (Amends FR.16.2; A1.Q5–Q7, S1.)
- **Checked:**
  - `spawn_session`, `orchestrate_parallel` and `orchestrate_pipeline`: the model of every worker;
  - `set_session_model` when its target is one of the caller's own descendants: the requested model.
- **Not checked** (the Architect: no locks when a session creates or drives other sessions):
  - `create_session`;
  - `send_to_session`;
  - `schedule_wake` with a target;
  - `set_session_model` on the caller itself, or on a session that is not its descendant.
- **The existing tier checks stay as they are:** FR.16.2 on `set_session_model` and FR.16.6 on `create_session`. These tools rely on the guidance of FR.16.15.

**FR.16.10 — The caller's model.** (Amends FR.16.4.)
- **The caller's domain and tier come from the model of its running turn.** Both turn paths record the resolved model of a turn when it starts and clear it when it ends, in memory only: the interactive path, and the headless path including the streaming redirect, FR.19.13. A schedule's model pick (FR.14.13) is therefore honoured: an API-model turn on a session stored as Opus is governed as an API caller.
- **Without a running turn,** they come from the session's resolved model (FR.12.35).
- **`default`** is resolved as its turn would be. In the FR.33.21 Codex default state that is the default GPT model (domain gpt, its tier from the GPT table, FR.33.14). Otherwise `default` is domain claude with tier `DefaultModelTier` (FR.16.4).

**FR.16.11 — Every worker needs a model.** (Amends FR.15.1 and FR.15.8; A1.Q8, S2.)
- `model` is **required** for `spawn_session`, `orchestrate_parallel` and `orchestrate_pipeline`.
- A missing or empty model, or `default`, is refused and nothing is created: `A worker needs a model. Pick one with list_models. You may use: <roster excerpt>.`
- `create_session` keeps `model` optional (FR.15.15).
- **Roster excerpt:**
  - the caller's own-domain models up to its tier, then the available local models;
  - each written `<id> (tier <n>, <role>)`, separated by `, `;
  - at most 12, then `(+<N> more: list_models)`.

**FR.16.12 — Local models must be available.** (Amends FR.12.13; A1.Q10.)
- **On-demand re-read.** When a tool of FR.16.9 names a local model, or an id with an Ollama tag, or when `list_models` runs, the daemon re-reads the Ollama list if the last discovery is older than **30 s** (`Constants.Ollama.AvailabilityMaxAgeSeconds`).
  - A successful read replaces the list; when the list of local models changed, the pickers update (`catalog.changed`).
  - A failed read empties the list, as discovery does today.
  - There is no timer: idle CPU and network stay as they are (ISSUE.016).
- **Refusal.** A local model that is still not in the list is refused: `Local model '<id>' is not available: Ollama does not answer at <url>, or the model is not pulled. Local models now: <ids, or none>.`
- **The claude CLI is needed too.** Local models run on the claude CLI (FR.12.14). When the Claude CLI is not installed (the probe of FR.33.21, `IClaudeCliAvailability`, cached for 15 s), no local model can run:
  - a named local model is refused, before any Ollama read: `Local model '<id>' is not available: local models run through Claude Code, which is not installed.` (`Constants.Orchestration.LocalNeedsClaudeFormat`);
  - the roster excerpt and `list_models` list no local models;
  - line 3 of `list_models` is `Local models: not available, because Claude Code is not installed.` (`Constants.Orchestration.ListLocalNeedsClaude`). Ollama is not read.

**FR.16.13 — Refusals and their order.** (S6.)
- **Order of the checks:**
  1. a model is given (FR.16.11);
  2. the model is known or available (FR.34.22 API registry and key, FR.33.15 GPT catalog, FR.16.12 local);
  3. domain (FR.16.8);
  4. tier (FR.16.2, unchanged text);
  5. depth, concurrency and budget, as today.
- **Domain refusal:** `Not allowed: a session on '<caller model>' (<caller domain label>) may not start '<id>' (<model domain label>). The reach table in Settings > General > Orchestration decides which providers a session's workers may use. You may use: <roster excerpt>. If only another provider's model can do the task, ask the user to decide and to name the model.`
- **Unknown model, for a caller that is not on Claude:** an id that is in no catalog and is not an `api:` id, not GPT-looking and has no Ollama tag (those get the refusals of FR.34.22, FR.33.15 and FR.16.12, for every caller) is refused: `Unknown model '<id>'. You may use: <roster excerpt>.` For a Claude caller such an id is still stored as given (FR.15.1, unchanged).
- **Logging.** Every refusal is logged at Information level with the caller's node, model and domain, the requested model and domain, and the reason.

**FR.16.14 — `list_models`.** (A new cmx tool; amends FR.15.1; A1.Q9, S3.)
- **Arguments.** None are required. `all` is an optional boolean, default false.
- **Description:** `List the models you may give your workers, with their tier and role. Your own provider's models and local models come first; all=true adds the models of other providers you may start - use those only when the user named one.`
- **The result is markdown:**
  1. `You: <model id> (<display name>), <domain label>, tier <n> (<role>).` A caller with no model of its own (it runs on `default` in the normal state): `You: default, <domain label>, tier <n> (<role>).`
  2. A table `| Model | Name | Provider | Tier and role | Notes |` listing:
     - the caller's own-domain models up to its tier, highest tier first;
     - then the local models.

     The **notes** are:
     - for API and GPT models: the context window, `vision` and `reasoning` when the definition or catalog says so;
     - for local models: `free`, and `tools` or `no tools: put everything in the prompt`;
     - for API models: `bills your <host> key '<key name>'`.
  3. `Ollama: running, <n> models (checked <s> s ago).` or `Ollama: not answering at <url>.` or, when Claude Code is not installed (FR.16.12), `Local models: not available, because Claude Code is not installed.`
  4. One line naming the other domains the reach table allows for the caller, without their models: `You may also start <labels> models when the user names the exact model for the task (list_models all=true lists them).` When there are none: `Other providers: none allowed for you.`
  5. With `all=true`, a second table with those other domains' models up to the caller's tier. A domain the table refuses is never listed.
- **Example** (API session, illustrative ids):

```
You: api:kimi-k3 (Kimi K3), API: openrouter.ai, key 'openrouter', tier 3 (orchestrator).
| Model | Name | Provider | Tier and role | Notes |
|---|---|---|---|---|
| api:kimi-k3 | Kimi K3 | API: openrouter.ai, key 'openrouter' | 3 orchestrator | 256k context, reasoning; bills your openrouter.ai key 'openrouter' |
| api:deepseek-flash | DeepSeek Flash | API: openrouter.ai, key 'openrouter' | 2 worker | 1M context, vision; bills your openrouter.ai key 'openrouter' |
| qwen3-coder:30b | qwen3-coder:30b | Local (Ollama) | 0 simplest tasks | free, tools |
| gemma3:12b | gemma3:12b | Local (Ollama) | 0 simplest tasks | free, no tools: put everything in the prompt |
Ollama: running, 2 models (checked 12 s ago).
Other providers: none allowed for you.
```

**FR.16.15 — Guidance: stick to your own provider.** (Amends FR.15.11, FR.33.15, FR.33.16, FR.34.22; A1 comment and Q9.)
- **Tool descriptions.**
  - The descriptions of `spawn_session`, `orchestrate_parallel`, `orchestrate_pipeline`, `set_session_model` and `create_session` all end with the same text, `Constants.Agent.ProviderGuidance`: `Choose models with list_models. Stay with your own provider's models, and local models, whenever they can do the task. If only another provider's model can do it (for example, your provider's models would refuse the task), do not choose one yourself: ask the user to decide and to name the exact model (post_attention; a worker tells its supervisor), then use that model.`
  - The descriptions are the same for every caller. There are no per-caller lists and no line at session start (A1.Q9).
  - The GPT sentence (FR.33.15) and the API sentence (FR.34.22) say `from list_models` instead of `from catalog.get`, because a session cannot call `catalog.get`.
  - The `model` parameter of the three worker tools: `Required. A model id from list_models; checked against your provider and tier (FR.16).`
- **The skill.** Both `cmx-orchestration` skills (the Claude wording `Constants.Agent.OrchestrationSkillMarkdown` and the Codex wording) get this section after "As a supervisor":

```
## Choosing worker models

Every worker needs a model: call `list_models` and pick from it.

| Tier | Use it for |
|---|---|
| 4 | The hardest problems, architecture, final review (mastermind) |
| 3 | Orchestration: plans, briefs, reviews, decisions, hard debugging |
| 2 | Coding, docs, code-reading maps, tests (the default worker) |
| 1 | Grep-and-list crawls, inventories, mechanical edits, short summaries |
| 0 | The simplest tasks; local models are free |

- Pick the lowest tier that does the task well. Local models cost nothing: use them for simple or bulk work. A local model marked `no tools` cannot read files: put everything it needs into the prompt and ask for text back.
- Stay with your own provider's models, and local models, whenever they can do the task. If only another provider's model can do it (for example, your provider's models would refuse the task), do not choose one yourself, even when `list_models all=true` shows some: ask the user (`post_attention`, kind ask) to decide and to name the exact model, then use that model.
- As a worker, never start another provider's model: tell your supervisor what you need.
```

- **Tier roles** (the role names used by `list_models` and the roster excerpt): 4 `mastermind`, 3 `orchestrator`, 2 `worker`, 1 `light worker`, 0 `simplest tasks`.

**FR.16.16 — Settings.** (Amends FR.4.4 and FR.33.17; A1.Q12.)
- **Where.** Settings > General, section **Orchestration**, after **GPT model tiers**.
- **The grid.** One row per domain of the calling session (Claude, GPT, API, Local); one column per target (Claude, GPT, API same endpoint, API other endpoints, Local); a check box in each cell.
  - The "always" cells are checked and disabled.
  - The "n/a" cells are hidden and disabled.
- **Reset to defaults** restores the table of FR.16.8.
- **Save.** It is an `ISettingsEditor` of the window's Save: it counts in `HasChanges`, and the unsaved-changes guard (FR.4.7) names it, `Unsaved changes in Orchestration.`
- **UI Automation names:**
  - `Orchestration reach` for the grid;
  - `<row> sessions may start <column> models` for each cell (for example `GPT sessions may start Local models`);
  - `Reset orchestration reach`.
- **Wire** (tdcp-spec, the `codexModelTiers` pattern at §10.A14):
  - `settings.general` gains `orchestrationReach` (`[{ caller: "claude"|"gpt"|"api"|"local", targets: ["claude"|"gpt"|"apiSameEndpoint"|"apiOtherEndpoints"|"local", ...] }]`), `orchestrationReachAreDefaults`, and the patch member `resetOrchestrationReach: true`.
  - The daemon **normalises** a written table: it adds the "always" cells and drops the "n/a" cells.
  - Editing is loopback only (the FR.20.10 pattern). Tessyn Web does not show the table.

**FR.16.17 — Testability.**
- **Unit tests:**
  - domain resolution for every kind: `default`, an unknown id, `name:tag`, host case and port, the same host with another key;
  - the reach table with the defaults, with edited tables, and with normalisation;
  - the caller's model taken from the running turn;
  - the refusal texts.
- **Integration tests** (the `AgentMcpServer` tests with fake catalogs, a fake Ollama discovery and a fake API registry):
  - every tool of FR.16.9, allowed and refused;
  - the unchecked tools unchanged;
  - model required;
  - local availability with the 30-s re-read;
  - golden texts for the `list_models` output, the tool descriptions and both skill texts;
  - the settings wire.
- **E2E:**
  - daemon-level, over the loopback MCP endpoint with real agent tokens;
  - WPF E2E for the Settings grid.
- **Manual:**
  - a real GPT Astra orchestrator spawning Sol, Luna and a local model, then refused Sonnet;
  - a real OpenRouter orchestrator spawning a same-key OpenRouter model and a local model, then refused Opus;
  - Ollama stopped and then started;
  - the pentest-style ask: an Opus session asks the user, who names an API model, and the session starts it.

### Out of scope in this batch

- Ownership checks on `read_session`, `stop_session` and `cancel_schedule`.
- Per-caller tool descriptions.
- A cap on concurrent local turns.
- "Use for" notes on models.
- Reach checks on `create_session`, `send_to_session` and `schedule_wake` (A1).
- Re-checking a cross-session schedule when it fires (a schedule does not record its creator).

### Decisions

**Architect, Focus A1 of session e17b5207, 2026-12-03:**

| # | Question | Answer |
|---|---|---|
| Q1 | May Claude orchestrators start GPT workers? | **No** (by default; the reach table can allow it) |
| Q2 | May Claude orchestrators start API-model workers? | **Yes**, but guidance says only after the user names the model |
| Q3 | May GPT orchestrators start Claude workers? | **No** |
| Q4 | Which API models count as the same endpoint? | **The same host and the same key** |
| Q5 | Should reach be checked when a session drives an existing session (`send_to_session`, `schedule_wake` with a target, `set_session_model` on another session)? | **No** |
| Q6 | Should the tier be checked there? | **No** (nothing is added there) |
| Q7 | Should reach be checked on `create_session`? | **No** |
| Q8 | Which model does a worker spawned without one get? | **None: it is refused, a model is required** |
| Q9 | How do sessions learn their models? | **The `list_models` tool and a skill section on choosing models by tier role.** Not per-caller tool descriptions; no line at session start. |
| Q10 | Should Ollama be checked on demand, refusing unavailable local models at spawn time? | **Yes** |
| Q11 | Where do the requirements go? | **A new batch in FR.16** (Model Tier Governance), not a new area |
| Q12 | Is the reach table fixed in code or editable? | **Editable in Settings** |

The Architect's comment, verbatim:

> Speaking of sessions creating other sessions - no locks, if a session must create another one running a different provider then let it do so. But instruct sessions via cmx_* MCP tools description to always stick to their own provider as long as they can. I.e. when a session knows it won't do things requested (let's say an Opus security QA orchestrator needs a pentest over a product it works on, Opus knows as a matter of foact it won't be performing a real pentest and neither sonnet/haiku would, so it can reach out for an uncensored model but got to explicilty ask for human decision on that, and I should tell Opus what model to use exactly and whether I have an uncensored model at all)

**Supervisor's calls** (posted as Focus A2 of session e17b5207 on 2026-12-03; the Architect closed it without objection; still open to change in this review):

| # | Call |
|---|---|
| S1 | `set_session_model` checks reach when its target is one of the caller's own descendants. Otherwise the spawn rule could be bypassed by spawning an allowed model and then switching it. It does not check reach on the caller itself or on any other session (Q5). |
| S2 | A worker `model` of `default` counts as no model (FR.16.11), because it does not name a model. |
| S3 | By default, `list_models` lists only the caller's own domain and local models. Other domains that the reach table allows are named, but their models appear only with `all=true`. That way the user names the cross-provider model, as the Architect's comment asks. |
| S4 | A session may always use its own domain. That cell of the reach table cannot be turned off. |
| S5 | GPT sessions may not start API models by default. This follows "own provider plus local"; it was not asked. |
| S6 | The checks run in this order: model given, then model known or available, then domain, then tier. A refusal therefore names the real reason. |
| S7 | Terms and names: "model domain" in the requirements, "provider" in the texts shown to sessions; the use and test case code is `DOM`; the Settings section is "Orchestration" in Settings > General. |

---
## Amendments and additions (Interrupted turns, 2026-12-03)

| Existing | Amended by | Change |
|---|---|---|
| FR.16.10 The caller's model is the model of its running turn | FR.36.1 | The running-turn model comes from the journal's in-memory index. |
