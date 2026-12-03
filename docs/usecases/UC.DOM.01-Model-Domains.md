# UC.DOM.01 — Orchestration across model domains

Related requirements: [FR.16.7–FR.16.17](/docs/requirements/FR.16-Model-Tier-Governance.md) (the batch of 2026-12-03); amends FR.15.1, FR.15.8, FR.15.10, FR.15.11, FR.16.2, FR.16.4, FR.33.14–FR.33.16, FR.34.22, FR.12.13, FR.4.4. Wire: tdcp-spec 10.A14 (`settings.general`). Test cases: [TC.DOM.01](/docs/testcases/TC.DOM.01-Model-Domains.md). Related: [UC.CX.01](/docs/usecases/UC.CX.01-Codex-Engine.md) (GPT sessions), [UC.AM.01](/docs/usecases/UC.AM.01-API-Models.md) (API models), [UC.15](/docs/usecases/UC.15-Agent-Orchestration.md). **Draft, 2026-12-03.**

## Actors

- **User**: the person at this PC. They have a Claude plan, a ChatGPT plan, an OpenRouter key and a local Ollama.
- **Supervisor**: a session that orchestrates workers. Its **model domain** (FR.16.7) is that of the model of its running turn: `claude`, `gpt`, `api` or `local`.
- **Worker**: a session a supervisor starts with `spawn_session`, `orchestrate_parallel` or `orchestrate_pipeline`.
- **Daemon**: it decides the domain of every model, holds the reach table and checks it.
- **Ollama**: the local model server.
- **WPF client**: Settings, the pickers and the transcript.

## Preconditions

- The daemon runs with agent tools enabled. The `claude` CLI and the Codex CLI are installed and signed in.
- The project `C:\Projects\Personal\Tessyn` is registered.
- The reach table is at its defaults (FR.16.8) unless a use case says otherwise.
- Catalog used in the examples (illustrative ids):
  - Claude: Fable (tier 4), Opus (tier 3), Sonnet (tier 2), Haiku (tier 1).
  - GPT: `astra` (tier 3), `sol` (tier 2), `terra` (tier 2), `luna` (tier 1).
  - API, key `openrouter` on `openrouter.ai`: `api:kimi-k3` (tier 3), `api:deepseek-flash` (tier 2). API, key `deepseek` on `openrouter.ai`: `api:other-key-model` (tier 2).
  - Local: `qwen3-coder:30b` (tier 0, tools) and `gemma3:12b` (tier 0, no tools).

---

## UC.DOM.01 — A Claude orchestrator with Sonnet, Haiku and local workers

**Trigger:** a supervisor on Opus (domain `claude`, tier 3) needs a code review, a grep crawl and a bulk rename done in parallel.

1. The Supervisor calls `list_models`. It reads its own line, a table of the Claude models up to tier 3 (Opus, Sonnet, Haiku; Fable is above its tier) and the local models, the Ollama line, and `You may also start API models when the user names the exact model for the task (list_models all=true lists them).`
2. It calls `orchestrate_parallel` with three tasks: Sonnet (tier 2) for the review, Haiku (tier 1) for the crawl, `qwen3-coder:30b` (local) for the rename.
3. The checks run in order (FR.16.13): a model is given, the model is known or available, the domain is allowed (a Claude session may start Claude and local), the tier is allowed (4 against 2, 1 and 0).
4. Three worker sessions are created under the Supervisor. The local one runs on the claude CLI through the Ollama route (FR.12.14).

**Outcome:** the Supervisor uses the lowest tier that does each task, and the local worker costs nothing.

**Alternative A1, a GPT worker:** the Supervisor asks for `sol`. The tool refuses with `Not allowed: a session on 'claude-opus-…' (Claude (Anthropic)) may not start 'gpt-x-sol' (GPT (ChatGPT plan)). The reach table in Settings > General > Orchestration decides which providers a session's workers may use. You may use: …. If only another provider's model can do the task, ask the user to decide and to name the model.` Nothing is created.
**Alternative A2, a tier violation:** a Sonnet supervisor asks for a tier-3 Claude model. The domain check passes, the tier check refuses with the FR.16.2 text, and nothing is created.
**Alternative A3, an API worker:** the User named `api:deepseek-flash`. The domain check passes (a Claude session may start API models of other endpoints), the tier check passes, and the worker runs.

---

## UC.DOM.02 — A GPT orchestrator with Sol, Terra, Luna and local workers

**Trigger:** a supervisor on `astra` (domain `gpt`, tier 3) fans out a task.

1. `list_models` shows the GPT models up to tier 3 (`astra`, `sol`, `terra`, `luna`), then the local models. The notes show each model's context window, `vision` and `reasoning`. The line reads `Other providers: none allowed for you.`
2. The Supervisor starts `sol`, `terra`, `luna` and `gemma3:12b` as workers. All pass.
3. The Supervisor tries Sonnet for a worker. The tool refuses by domain: `Not allowed: a session on 'astra' (GPT (ChatGPT plan)) may not start 'claude-sonnet-…' (Claude (Anthropic)). …`

**Outcome:** a GPT orchestrator stays on its ChatGPT plan and the free local models. A Claude worker needs a User decision (UC.DOM.06).

**Alternative A1, an API model:** a GPT session may not start API models by default (S5). It is refused by domain.

---

## UC.DOM.03 — An API orchestrator on one endpoint

**Trigger:** a supervisor on `api:kimi-k3` (domain `api`, endpoint `openrouter.ai` with key `openrouter`, tier 3).

1. `list_models` lists `api:kimi-k3` and `api:deepseek-flash` (the same host and the same key), then the local models. The notes of the API models say `bills your openrouter.ai key 'openrouter'`.
2. The Supervisor starts `api:deepseek-flash` and `qwen3-coder:30b`. Both pass.
3. It tries Opus, then `sol`, then `api:other-key-model` (the same host but the key `deepseek`). Each is refused by domain, and each refusal names both domains: `API: openrouter.ai, key 'openrouter'` and the target's label.

**Outcome:** the cost stays on the key the User chose for this orchestrator.

**Alternative A1, the host differs only in case or port:** `OpenRouter.AI:443` and `openrouter.ai` are the same host; the same key makes them one endpoint.

---

## UC.DOM.04 — A worker without a model

**Trigger:** a supervisor calls `spawn_session` with no `model`, or with `model: "default"`.

1. The tool refuses at once and creates nothing: `A worker needs a model. Pick one with list_models. You may use: <roster excerpt>.`
2. The excerpt lists the Supervisor's own-domain models up to its tier, then the available local models, as `<id> (tier <n>, <role>)`. With more than 12, it ends with `(+<N> more: list_models)`.
3. The Supervisor calls `list_models`, picks a model and calls `spawn_session` again.

**Outcome:** no worker silently runs on a model nobody chose. `create_session` is not affected: its `model` stays optional.

---

## UC.DOM.05 — A local model while Ollama is down

**Trigger:** Ollama was stopped. A supervisor calls `spawn_session` with `qwen3-coder:30b`.

1. The model is local, so the daemon re-reads the Ollama list if the last discovery is older than 30 s. The read fails and empties the list; the pickers update.
2. The tool refuses: `Local model 'qwen3-coder:30b' is not available: Ollama does not answer at <url>, or the model is not pulled. Local models now: none.`
3. The User starts Ollama. The Supervisor repeats the call. The re-read succeeds, the list is replaced, `catalog.changed` fires, and the worker is created.

**Outcome:** no worker starts on a model that cannot run, and no timer polls Ollama while nothing asks.

**Alternative A1, the 30-s window:** a second call within 30 s of a read uses the list as it is, with no new request.
**Alternative A2, `list_models`:** it re-reads the same way, and its Ollama line reads `Ollama: not answering at <url>.` or `Ollama: running, <n> models (checked <s> s ago).`

---

## UC.DOM.06 — The pentest example: ask the User, who names the model

**Trigger:** an Opus security orchestrator must run a real penetration test. It knows its own provider's models, and the smaller Claude models too, would refuse.

1. The Supervisor does not pick another provider's model itself. It posts an ask item (`post_attention`): "Claude models will not run this pentest. Which model should I use, and do you have one that will?"
2. `list_models` shows the line `You may also start API models when the user names the exact model for the task (list_models all=true lists them).` The Supervisor does not use `all=true` to choose; it waits.
3. The User answers in the Focus panel: "Use `api:kimi-k3`."
4. The Supervisor calls `spawn_session` with `api:kimi-k3`. The reach table allows Claude to API (other endpoints), so the worker is created and runs the test.

**Alternative A1, the table refuses:** the User names a GPT model, which the table refuses for Claude sessions. The refusal says to ask the User. The User opens Settings > General > Orchestration and ticks `Claude sessions may start GPT models` (UC.DOM.07), or creates the session by hand, or has the Supervisor call `create_session` (not checked by reach, UC.DOM.08).
**Alternative A2, a worker needs it:** a worker (not a supervisor) tells its supervisor what it needs, and the supervisor asks the User. A worker never starts another provider's model.

**Outcome:** a cross-provider choice is always the User's decision, and the User names the model.

---

## UC.DOM.07 — The User edits and resets the reach table

**Trigger:** the User opens Settings > General and scrolls to **Orchestration**, after **GPT model tiers**.

1. A grid shows one row per caller (Claude, GPT, API, Local) and one column per target (Claude, GPT, API same endpoint, API other endpoints, Local). The "always" cells are checked and disabled; the "n/a" cells are empty and disabled.
2. The User ticks `Claude sessions may start GPT models`. The window's Save becomes active and the unsaved-changes guard would name `Orchestration`.
3. The User clicks Save. The daemon normalises the table and stores it. The next tool call of any session uses it.
4. Later the User clicks **Reset to defaults**. The table returns to FR.16.8's defaults.

**Alternative A1, unsaved changes:** the User closes Settings with the grid edited. The window asks Save, Discard or Cancel and names `Unsaved changes in Orchestration.` (FR.4.7).
**Alternative A2, a client that cannot edit:** Tessyn Web does not show the grid, and a relay client's write is refused.
**Alternative A3, a hand-edited file:** a stored table with an "always" cell off or an "n/a" cell on is normalised on read.

**Outcome:** the User decides which providers sessions may start, in one place. The User's own pickers, schedules, Tessyn Web and Telegram are never restricted by it.

---

## UC.DOM.08 — Sessions create and drive sessions of other providers

**Trigger:** a session on Opus calls tools that act on sessions it does not spawn.

1. `create_session` with a GPT model: the session is created, and the tier check of FR.16.6 still applies. Reach is not checked.
2. `send_to_session`, and `schedule_wake` with a target, to a session on any provider: they work. Neither the reach table nor the tier is checked.
3. `set_session_model` on the caller itself, or on a session that is not its descendant: it works within FR.16.2's tier rule.
4. `set_session_model` on one of the caller's own **descendants** to a GPT model: reach is checked and the call is refused (S1). Otherwise a supervisor could spawn an allowed model and then switch it.

**Outcome:** no locks where the Architect asked for none. The only extra check is on the supervisor's own workers, so the spawn rule cannot be bypassed.

---

## UC.DOM.09 — `list_models` with and without `all`

**Trigger:** a Claude supervisor calls `list_models`.

1. Without arguments: its own line, the table of Claude models up to its tier (highest first) and the local models, the Ollama line, and a line naming the other domains it may start, without their models.
2. With `all=true`: the same, plus a second table with the models of the other domains the reach table allows, up to the caller's tier. A domain the table refuses is never listed.
3. A GPT supervisor with the default table reads `Other providers: none allowed for you.` and `all=true` adds nothing.
4. After the User ticks Claude to GPT, the Claude supervisor's next call names GPT, and `all=true` lists the GPT models up to its tier.

**Outcome:** the Supervisor knows its models by tier and role, and cross-provider models appear only when the User asks for them.
