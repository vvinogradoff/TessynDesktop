# API Models: what the two spikes proved (OpenRouter)

Backs [FR.34](/docs/requirements/FR.34-API-Models.md). Spikes run on 2026-12-01 against OpenRouter with the model `deepseek/deepseek-v4.1-flash-1017`. **Draft for the Architect.** Raw material (not committed, in the main tree): `C:\Projects\Personal\Tessyn\.apimodels-work\`.

## 1. Spike A: the claude CLI straight at OpenRouter's Anthropic endpoint

Report: `C:\Projects\Personal\Tessyn\.apimodels-work\spike\anthropic\report.md`. Captures: `C:\Projects\Personal\Tessyn\.apimodels-work\spike\anthropic\captures\`. Harness: `...\spike\anthropic\harness.py` (a local proxy that recorded every request and swapped in the key).

**Question.** Can the `claude` CLI use a hosted model through a gateway that only forwards?

**Answer.** Yes. Pure pass-through works for OpenRouter.

| Fact | Number |
|---|---|
| CLI runs | 10 (R1–R9, R5 twice), all passed |
| Upstream requests | 33, all HTTP 200, no 4xx or 5xx |
| Paths used | only `POST /v1/messages?beta=true`; no `count_tokens` |
| Request headers needing removal for acceptance | none |
| Real spend of the whole spike | about US$0.028 (limit was US$0.50) |

**What worked (each in a real CLI run).**
- Plain answer, a coding task (6 turns, file fixed on disk and verified), a multi-step build (7 turns, 8 tests pass).
- An MCP tool through ToolSearch (`mcp__spike__secret_word`).
- An image read (a base64 `image` block inside a `tool_result`; answer "Red.").
- A Task subagent and WebFetch (the summariser request went to the same model).
- `--effort high` (the CLI sends `output_config.effort` even without the flag).

**What the CLI sends.**
- `thinking: {"type":"adaptive","display":"updates"}` (subagents `"display":"omitted"`), `output_config.effort`, `context_management`, `stream: true`, `max_tokens: 32000`.
- `metadata.user_id`: a JSON string with the CLI's device id, account uuid and session id.
- A long `anthropic-beta` header. OpenRouter accepted all of it.
- Thinking blocks replayed on later requests with `signature: ""`. OpenRouter accepted the empty signature.

**Environment that works** (the child process): `ANTHROPIC_BASE_URL` (the gateway), `ANTHROPIC_AUTH_TOKEN` (sent as `Authorization: Bearer`), `ANTHROPIC_API_KEY=""`, the model variables, `CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC=1`, a fresh `CLAUDE_CONFIG_DIR`. No login was needed.

**Findings that shape FR.34.**
1. **Do not set `CLAUDE_CODE_DISABLE_EXPERIMENTAL_BETAS`.** With it, 23 tools are sent eagerly instead of 14 deferred ones, the request grows by about 10k input tokens (28.5k against 18k), and ToolSearch disappears. Both modes work; the default is cheaper (FR.34.11).
2. **Usage is in `message_delta`.** `message_start.usage` is all zeros on OpenRouter. The real counts (`input_tokens`, `output_tokens`, `cache_read_input_tokens`) and OpenRouter's `usage.cost` come in `message_delta.usage`. The CLI reads the counts itself; the gateway reads none (FR.34.15, FR.34.17).
3. **The CLI's own cost is wrong.** It reported about US$0.11 per run (`costBasis: unknown`) against US$0.001–0.007 real. Tessyn therefore reports no cost for API turns. Usage and cost display is deferred by the Architect (FR.34.17).
4. **The CLI assumes a 200,000-token window** for an unknown model (this one has 1M). `CLAUDE_CODE_AUTO_COMPACT_WINDOW` fixes it (FR.34.19).
5. **The CLI made no Haiku or background call** in any run with `CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC=1` (33 of 33 requests carried the one model name). The `DEFAULT_*_MODEL` variables are kept anyway; the runs did not exercise every background path.
6. **Response extras to tolerate:** `message_start.message.provider`, `usage.cost`, `is_byok`, `cost_details`, `set-cookie` (dropped), `X-Generation-Id`. No `ping` events were seen.
7. **About 18k input tokens** of system prompt and tools go out on the first request of every run. Later turns showed cache reads.
8. **Not proven:** only one model was tried; WebSearch, claude.ai connectors and prompt-cache control were not tried.

## 2. Spike B: Anthropic Messages to OpenAI Chat Completions

Reference: `C:\Projects\Personal\Tessyn\.apimodels-work\spike\openai\translation-map.md` (the source of [API-Models_OpenAI-Translation.md](/docs/business-analysis/API-Models_OpenAI-Translation.md)). Fixtures: `C:\Projects\Personal\Tessyn\.apimodels-work\spike\openai\fixtures\` (160 files, 32 cases, each as request, response and meta). Scripts: `...\spike\openai\run1.py` to `run5.py`.

**Question.** What does a translator between the two protocols need to handle?

**Answer.** It is feasible. The recordings fix the rules, and they disagree with the vendor documentation in 20 places that the reference lists.

Recorded cases: plain text, one tool call, parallel tool calls, tool-result follow-ups (including an error result), reasoning on and off, effort values, forced and disabled tool choice, image input, `finish_reason: length`, errors (unknown model, bad key, malformed body, bad role), an orphan tool result, usage opt-ins.

**Findings that shape FR.34.**
1. **Reasoning is on by default and eats `max_tokens`.** 73 of 77 completion tokens were reasoning for "say hello in three words". With `max_tokens: 5` the answer was empty and `finish_reason: "length"`. The gateway must always send an explicit reasoning setting (FR.34.16).
2. **A stream has two terminal chunks.** The first has `finish_reason`, the second carries `usage`. `message_delta` must be sent once.
3. **Reasoning text arrives twice** per chunk (`delta.reasoning` and `delta.reasoning_details`). Use one.
4. **Keep-alives** `: OPENROUTER PROCESSING` appear between data lines. Non-streamed bodies can start with whitespace.
5. **Tool-call ids differ per hosting provider** inside one model (`chatcmpl-tool-…`, `call_…`, `call-<uuid>`). Pass them through.
6. **Reasoning is not needed for a tool loop on this model** (three variants all answered correctly: none sent, `reasoning` sent, `reasoning_details` sent). Other model families may need it, hence the per-model "Echo reasoning" flag.
7. **Usage and cost are always returned** (`usage.cost`, split in `cost_details`). The opt-in flags change nothing. Tessyn uses the token counts (the CLI reads them) and drops the cost (FR.34.17).
8. **Token counts differ per hosting provider.** The same 163-character prompt counted 49, 24 and 11 prompt tokens on three hosts. `count_tokens` is therefore a local estimate.
9. **A small image is not rejected but may be read wrong** (a 16×16 red PNG was read as "White"; a 128×128 blue PNG as "Blue"). The Test button and screenshot flows must use real-size images.
10. **Errors** arrive before streaming as plain JSON with the HTTP status, even for `stream: true`. An unknown model is HTTP 400 (Anthropic uses 404). The useful text of a wrapped provider error is in `metadata.raw`.
11. **Not recorded** (handled from OpenRouter's documentation only): a mid-stream error, 402 and 429 responses, prompt-too-long, an image by URL, a PDF part, `parallel_tool_calls: false`. TC.AM.* marks these as unproven.

## 3. Follow-up runs R10–R12: login, resume and config folder

Source: `C:\Projects\Personal\Tessyn\.apimodels-work\spike\anthropic\report.md`, section "R10–R12". Captures `11-R10`, `12-R11a`, `13-R11b`, `14-R12`. Spend about US$0.004.

| Run | Setup | Result |
|---|---|---|
| R10 | A fake claude.ai login (`.credentials.json`) in `CLAUDE_CONFIG_DIR`, plus `ANTHROPIC_AUTH_TOKEN` | Exit 0, one request, HTTP 200. Only `ANTHROPIC_AUTH_TOKEN` reached the proxy (as `Authorization`; no `x-api-key`). The fake login was never sent. |
| R11a | "Remember the number 7291", config folder A | Exit 0, answered, session id `d9d03e33-1a3d-42a5-a2f1-b3d7ec478aeb`. |
| R11b | `--resume <id>` with another `--model`, **same** config folder and directory | Exit 0, "You asked me to remember 7291." The history was replayed (5 messages). The session id did not change. |
| R12 | The same `--resume`, **different** config folder, same directory | Exit 1, no upstream request. `No conversation found with session ID: …`, result subtype `error_during_execution`, `num_turns: 0`. |

**What it proves for FR.34.**
- A profile folder that holds a Claude login does not take over from `ANTHROPIC_AUTH_TOKEN` (R10). API sessions can therefore run in their profile folder (FR.34.12).
- A model change keeps the conversation when the config folder stays the same (R11).
- The conversation lives under `CLAUDE_CONFIG_DIR\projects\<cwd>\`. A different folder loses it (R12). That is today's context loss on Claude-to-Ollama switches, because the Ollama route sets no `CLAUDE_CONFIG_DIR`. FR.34.12 fixes it for Ollama and API sessions.
- Every successful run's stderr carried `[claude-code:unrecognized_model]` for the non-Claude model name. It is harmless.
- R10 used a fake login. TC.AM.86 repeats the check on a real profile.

## 4. What is still open after the spikes

- The CLI was never run against the **translator** (the spike recorded fixtures only). Whether it accepts the translated stream, and a non-empty signature on a thinking block, is a manual test (TC.AM.85).
- Section 3 answered the login question with a **fake** login. A real profile is a manual test (TC.AM.86).
- The model id seen by the CLI was the provider's name, not `api:<slug>`. Ollama ids with `:` already work, so a risk is low, but TC.AM.86 covers it.
