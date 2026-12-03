# API Models: Anthropic Messages to OpenAI Chat Completions (normative translation reference)

Normative technical reference for [FR.34.16](/docs/requirements/FR.34-API-Models.md). **Draft for the Architect.** It is adapted from the spike map `C:\Projects\Personal\Tessyn\.apimodels-work\spike\openai\translation-map.md`. Recordings: `C:\Projects\Personal\Tessyn\.apimodels-work\spike\openai\fixtures\` (named `<case>.<stream|nostream>.{request.json,response.json|sse,meta.json}`; the case ids `C1` to `C10` are used below). Where a recording and the vendor documentation disagree, the recording wins (section 7).

**Direction.** The `claude` CLI speaks Anthropic Messages to the gateway. The gateway speaks Chat Completions to the provider (FR.34.14, FR.34.16). The tests of TC.AM.52–TC.AM.60 use the fixtures as golden input and output.

**Words.** "Must" is a requirement. "Drop" means the member is not sent. "Provider" means the host behind the endpoint. OpenRouter spreads one model over many hosting providers; tool-call id format, reasoning text and token counts vary per request, so the translator is defensive.

**Differences from the spike map (decided in the Architect's brief).**
- Thinking blocks carry an **empty signature** by default (the spike showed the CLI echoes empty signatures back and accepts them). The map's `tg1:` signature is used **only** when the model's Echo reasoning flag is on (section 2.2).
- Reasoning and the key follow FR.34.16 and FR.34.4. The provider's cost is dropped (FR.34.17).

---

## 1. Request: Anthropic to OpenAI

**Headers.** Drop `x-api-key`, `Authorization` (the gateway token), `anthropic-version`, `anthropic-beta`, `anthropic-dangerous-direct-browser-access`, `x-app`, `X-Stainless-*`. Send `Authorization: Bearer <provider key>`, `Content-Type: application/json` and `Accept: text/event-stream` (stream) or `application/json`.

| Anthropic | OpenAI | Rule |
|---|---|---|
| `model` | `model` = the configured provider model name | The CLI's value (the `api:<slug>` id) is ignored. |
| `stream` | `stream` | The gateway may stream upstream when the CLI did not ask for it, then buffer. Not required. |
| `max_tokens` | `max_tokens` | Always present. Reasoning tokens count against it (`C7`: `max_tokens: 5` ended with `finish_reason: "length"`, only reasoning text, `content: null`). |
| `system` string | `messages[0]` `{"role":"system","content":s}` | |
| `system` blocks | one system message, texts joined with `"\n\n"` | Drop `cache_control`. Drop a leading block whose text starts with `x-anthropic-billing-header` (to be confirmed by TC.AM.85). |
| `temperature`, `top_p`, `top_k` | same names | OpenRouter ignores unsupported parameters without an error. Do not rely on them. |
| `stop_sequences` | `stop` (array) | At most 4; truncate. The response cannot say which one fired. |
| `metadata` | dropped | `metadata.user_id` holds the CLI's device, account and session ids (FR.34.15 rule 2 applies to the translation too). |
| `thinking`, `output_config.effort` | `reasoning` | Section 1.5. |
| `output_config.format` | `response_format` `{type:"json_schema",json_schema:{name,schema,strict}}` | Not recorded; the CLI rarely uses it. |
| `context_management`, `container`, `service_tier`, `speed`, `mcp_servers`, any beta-only member | dropped | |
| `tools`, `tool_choice` | `tools`, `tool_choice` | Section 1.4. |
| `cache_control` on any block | dropped | OpenRouter honours it on content parts only for some model families. The recorded model reported `cached_tokens: 0` always. |

### 1.1 Message content

- `user`, string: `{"role":"user","content":string}`.
- `user`, blocks:
  1. Each `tool_result` block, in order, becomes `{"role":"tool","tool_call_id":<tool_use_id>,"content":<text>}`. These come **first**.
  2. The remaining `text`, `image` and `document` blocks become one `{"role":"user","content":[parts]}` message **after** the tool messages (a plain string for a single text part).
  - `text`: `{"type":"text","text":…}`.
  - `image`, `source.type: "base64"`: `{"type":"image_url","image_url":{"url":"data:<media_type>;base64,<data>"}}` (recorded: `C6b`, a blue 128×128 PNG was read as "Blue").
  - `image`, `source.type: "url"`: `{"type":"image_url","image_url":{"url":<url>}}` (not recorded).
  - `document` (PDF): `{"type":"file","file":{"filename":…,"file_data":"data:application/pdf;base64,…"}}` (not recorded). A plain-text document source becomes a text part. If the model has no file support, use a text placeholder.
  - **Vision off** (the model's `SupportsVision` is false, FR.34.2): every image, in a user message or in a tool result, becomes the text part `[image omitted: this model has no image input]`.
- `assistant`, string: `{"role":"assistant","content":string}`.
- `assistant`, blocks: **one** assistant message.
  - The `text` blocks concatenated are `content`; `null` when there is no text (recorded: `C5b`; an empty string was also accepted in `C4` follow-ups).
  - Each `tool_use{id,name,input}` is `tool_calls[i] = {"id":id,"type":"function","function":{"name":name,"arguments":<compact JSON string>}}`. Empty input is `"{}"`.
  - `thinking` and `redacted_thinking` blocks: section 1.3.
- Adjacent messages of the same role are merged for `user` (stricter providers answer 400 otherwise).

### 1.2 Tool results

- A string `content` is the tool message text.
- An array: the `text` blocks are joined with `"\n"`. An `image` block inside a tool result (the Read tool returning a screenshot) cannot be in a `tool` message. It moves to the **next user message** as an `image_url` part, preceded by the text part `[image returned by tool call <id>]`. It is never dropped silently (vision off: the placeholder above).
- `is_error: true`: prefix the text with `Error: ` unless it already starts with it (recorded: `C4` error follow-up; plain text was enough).
- Empty content: `"(no output)"`.
- A `tool_result` with no matching `tool_use`: pass it as it is (OpenRouter answered 200, `C9f`). A direct provider may answer 400; then drop the orphan tool message and log a Warning.

### 1.3 Thinking blocks in history

- **Default (Echo reasoning off): drop `thinking` and `redacted_thinking` blocks.** Recorded on the spike model: a tool loop answered correctly with no reasoning sent (`C5e`), with `reasoning` sent (`C5f`) and with `reasoning_details` sent (`C5g`).
- **Echo reasoning on:** a `thinking` block whose `signature` starts with `tg1:` is decoded (section 2.2) and its `reasoning_details` array is put back, unmodified, on the assistant message **that has `tool_calls`**. OpenRouter's rule is to pass `reasoning_details` back unchanged. A block with an empty or foreign signature is dropped. Never forward a `tg1:` signature to an Anthropic-type endpoint.

### 1.4 Tools and tool_choice

`tools[i]` `{name, description, input_schema, …}` becomes `{"type":"function","function":{"name":name,"description":description,"parameters":input_schema}}`.
- Drop `cache_control`, `type: "custom"`, `strict`, `defer_loading`, `input_examples`, `eager_input_streaming` and any other Anthropic-only member.
- **Drop server tools** (`web_search_*`, `web_fetch_*`, `code_execution_*`, `bash_*`, `text_editor_*`, `computer_*`): the provider cannot run them. Log once per request.
- Remove `$schema` from `input_schema`. Keep everything else (`format: "uri"` and `$ref` are a known risk with some providers).
- Names such as `mcp__cmx__post_attention` (letters, digits, `_`, `-`, at most 64) are valid unchanged.
- If no tool is left, omit `tools` and `tool_choice`.

| `tool_choice` | OpenAI | Recorded |
|---|---|---|
| `{type:"auto"}` or absent | `"auto"` | `C2`, `C3` |
| `{type:"any"}` | `"required"` | `C8b`: two calls |
| `{type:"tool",name:N}` | `{"type":"function","function":{"name":N}}` | `C8`: forced even on "Hi there"; the arguments were made up |
| `{type:"none"}` | `"none"` | `C8c` |
| `disable_parallel_tool_use: true` | also `"parallel_tool_calls": false` | not recorded |

### 1.5 Reasoning

The recorded model has reasoning **on by default** (`default_enabled: true`, `default_effort: "high"`), and bills it as output. The gateway must therefore send an explicit setting on every request. The CLI always sends `thinking: {"type":"adaptive"}` and `output_config.effort` (spike A).

| Anthropic | OpenRouter `reasoning` |
|---|---|
| model with Reasoning support off (FR.34.2) | `{"enabled":false}` whatever the request says |
| `thinking: {"type":"disabled"}`, or no `thinking` and no `effort` | `{"enabled":false}` (recorded `C5c`: `reasoning_tokens: 0`) |
| `thinking: {"type":"adaptive"}` and no `effort` | `{"enabled":true}` |
| `output_config.effort` `low`, `medium`, `high`, `xhigh`, `max` | `{"effort":"<same word>"}` (all returned 200, including `medium` and `xhigh`, which the model's list did not name: `C5h`, `C5i`, `C5k`) |
| `thinking: {"type":"enabled","budget_tokens":B}` | `{"max_tokens":B}` when the model's metadata says `supports_max_tokens`; else an effort bucket: B < 2,000 `low`, < 10,000 `medium`, < 24,000 `high`, else `max` |

Use the object form only. Never send `reasoning_effort` as well. An effort word outside `max|xhigh|high|medium|low|minimal|none` answers 400 (`C5l`). Effort did not visibly change cost on a trivial prompt; the docs make no such promise.

---

## 2. Response: OpenAI to Anthropic

### 2.1 Non-streaming

An OpenAI body `{id, model, provider, choices:[{finish_reason, message{content, refusal, reasoning, reasoning_details, tool_calls}}], usage}` becomes:

```json
{"id":"msg_<id after 'gen-'>","type":"message","role":"assistant","model":"<configured model name>",
 "content":[ thinking?, text?, tool_use* ],
 "stop_reason":"…","stop_sequence":null,
 "usage":{"input_tokens":…,"output_tokens":…,"cache_read_input_tokens":…,"cache_creation_input_tokens":…}}
```

- **Order:** `thinking` (when `message.reasoning` is not empty), `text` (when `content` is not null or empty), then one `tool_use` per `tool_calls[i]`.
- `tool_use.id` is `tool_calls[i].id` as given (formats seen: `chatcmpl-tool-<hex>`, `call_<hex>`, `call-<uuid>`, `call_0_<hex>`). If it is missing or empty, make `toolu_<guid>`.
- `tool_use.input` is the parsed `function.arguments`. Empty or whitespace gives `{}`. Unparseable arguments are sent as an object the tool will reject, so the model sees an error and retries (`{"_invalid_arguments":"<raw string>"}`), and a Warning is logged.
- The body can start with whitespace before the JSON (`C9f`). The parser must tolerate it.
- A `refusal` string with empty `content` becomes a `text` block and `stop_reason: "refusal"`.
- A `content` array (never seen): concatenate its text parts.

### 2.2 Reasoning and the signature

Where reasoning arrives (recorded):
- Non-stream: `message.reasoning` (string) and `message.reasoning_details` (`[{type:"reasoning.text", text, format, index}]`), the same text twice.
- Stream: each reasoning chunk has `delta.reasoning` and `delta.reasoning_details[].text`, the same fragment twice. Use `delta.reasoning`. Fall back to the `reasoning_details` texts when it is absent, and to `delta.reasoning_content` for DeepSeek-style endpoints. A chunk's `reasoning: null` and `content: ""` are not content.

The Anthropic thinking block is `{"type":"thinking","thinking":"<text>","signature":"<signature>"}`.
- **Echo reasoning off (default): `signature` is `""`.** The CLI echoes it back and accepts it (spike A: replayed thinking blocks with `signature: ""` were accepted).
- **Echo reasoning on:** `signature` is `"tg1:" + base64url(UTF-8 JSON of the reasoning_details array, or "[]")`, sent as one `signature_delta` just before the block closes. Above 8 KB use `"tg1:"` plus the SHA-256 hex (the echo is then lost for that message). The signature survives a daemon restart and a resume from the JSONL, because it is stored in the transcript with the block.
- Whether the CLI accepts a non-empty foreign signature is **not proven** (TC.AM.85).

### 2.3 Streaming: chunks to events

Recorded stream (`C1`, `C2`, `C3`, `C5a`, `C7`, `C10a`):
- Lines are `data: {chunk}` separated by blank lines, ending with `data: [DONE]`. There is no `event:` line.
- Every chunk has `choices[0].delta.role: "assistant"` and `content` (`""`, `null` or text). The role repeats on every chunk. It does not start a new message.
- **Two terminal chunks.** The first has `finish_reason` and no usage. The second repeats it with an empty delta and carries `usage`. Send `message_delta` and `message_stop` **once**, after the usage chunk or `[DONE]`, whichever comes first. Use the stop reason of the first finish chunk. If `[DONE]` comes with no usage chunk, send usage zeros and log it.
- **Comment lines** `: OPENROUTER PROCESSING` come between chunks, also between `data:` lines. Ignore them. They may be turned into `event: ping` with `{"type":"ping"}`.
- Output is `event: <type>\ndata: <json>\n\n`.

State: `msgStarted`, the open block (`index`, `kind`), `toolBlocks` (OpenAI index to Anthropic index), `nextIndex`.

1. **First chunk with a `choices` entry:** `message_start` `{"type":"message_start","message":{"id":"msg_<gen id>","type":"message","role":"assistant","model":<name>,"content":[],"stop_reason":null,"stop_sequence":null,"usage":{"input_tokens":<estimate or 0>,"output_tokens":1}}}`. The true counts arrive in the final `message_delta`.
2. **`delta.reasoning` not empty:** if the open block is not `thinking`, close it (`content_block_stop`) and open `{"type":"thinking","thinking":"","signature":""}` at a new index. Then `thinking_delta` with the fragment.
3. **`delta.content` a non-empty string:** if the open block is not `text`, close it and open `{"type":"text","text":""}`. Then `text_delta`.
4. **`delta.tool_calls[k]`:**
   - With an `id` (first fragment of that `index`): close the open block and open `{"type":"tool_use","id":id,"name":name,"input":{}}` at a new index. Remember `toolBlocks[k.index]`.
   - Every fragment with a non-empty `function.arguments` is an `input_json_delta` `partial_json` on that block. Continuation fragments carry only `index` and the argument text, and split mid-string (`C3`).
   - Recorded parallel calls arrive one after the other. If fragments interleave, buffer each tool's arguments and emit each block whole at the end. Anthropic allows one open block at a time.
   - A tool call with no argument fragments gets one `partial_json: "{}"`.
   - Text may come before the tool calls in the same message (`C2`, `C3`). Text first, then tool blocks.
5. **Reasoning after text or between tool calls:** each switch is a stop plus a start with a fresh index.
6. **Finish** (usage chunk or `[DONE]`): if a thinking block is open and Echo reasoning is on, send its `signature_delta`. Close the open block. Send `message_delta` with `{"stop_reason":…,"stop_sequence":null}` and the usage of section 2.5, then `message_stop`.
7. **Empty stream** (only `[DONE]`) or **a stream that ends without any `finish_reason`:** send `event: error` `{"type":"error","error":{"type":"api_error","message":"upstream stream ended unexpectedly"}}` and end. No fake `end_turn`.
8. **A chunk with `error` set**, a `choices[0].error`, or `finish_reason: "error"` (OpenRouter sends mid-stream errors with HTTP 200; not reproduced): close the open block, send `event: error` with the mapped type (section 3), end the response, send no `message_stop`.

### 2.4 finish_reason to stop_reason

| `finish_reason` | `stop_reason` | Recorded |
|---|---|---|
| `stop` | `end_turn` | `C1`, `C4`, `C10` |
| `tool_calls` | `tool_use` | `C2`, `C3`, `C8` |
| `length` | `max_tokens` | `C7` |
| `content_filter` | `refusal` | not seen |
| `function_call` | `tool_use` | not seen |
| `stop`, but `tool_calls` present | `tool_use` | not seen (check `tool_calls` first) |
| `error` | an Anthropic error (2.3 item 8) | not seen |
| missing at the end | an Anthropic error (2.3 item 7) | not seen |

Use `finish_reason`, never `native_finish_reason`. `stop_sequence` cannot be produced. `C7` (`content: null`, only reasoning): send the thinking block, `stop_reason: "max_tokens"` and no text block, and log that reasoning used the budget (`reasoning_tokens == completion_tokens`).

### 2.5 Usage

OpenRouter always returns usage (opt-in flags change nothing). In a stream it is on the second finish chunk.

| Anthropic usage | From OpenAI usage |
|---|---|
| `cache_read_input_tokens` | `prompt_tokens_details.cached_tokens` |
| `cache_creation_input_tokens` | `prompt_tokens_details.cache_write_tokens` |
| `input_tokens` | `prompt_tokens` minus both of the above (Anthropic excludes cache reads and writes) |
| `output_tokens` | `completion_tokens` (it already includes reasoning; `reasoning_tokens` is a subset) |

`usage.cost` (US dollars) is **not** an Anthropic member and is **not** sent to the CLI. The gateway drops it: Tessyn reports no cost for API turns (FR.34.17). Missing usage gives zeros and a log line. Token counts differ per hosting provider (section 7).

---

## 3. Errors

Upstream errors arrive **before** streaming, with the real HTTP status and a plain JSON body even for `stream: true` (`C9a`). The gateway answers the CLI in Anthropic's shape: the HTTP status and `{"type":"error","error":{"type":"<type>","message":"<text>"},"request_id":"req_<…>"}`. In a stream the same JSON is sent as `event: error`.

| Upstream | Anthropic status and `error.type` | Notes |
|---|---|---|
| 400 | 400 `invalid_request_error` | If the message matches `context (length\|window)\|too many tokens\|maximum.*tokens\|prompt is too long` (case-insensitive), rewrite it to `prompt is too long: <n> tokens > <limit> maximum`, the wording the CLI recognises to compact. Not recorded. |
| 400 with `… is not a valid model ID` | **404** `not_found_error` | OpenRouter uses 400, Anthropic 404 (`C9a`). |
| 401 | 401 `authentication_error` | The message is `API model '<display name>': the provider rejected the key. Check it in Settings > API Models.` (`C9b`: a bad key answers "Missing Authentication header".) The gateway's own token failure is a separate 401 (FR.34.14). |
| 402 | 402 `billing_error` | `insufficient credits`. |
| 403 | 403 `permission_error` | |
| 408 | 408 `timeout_error` | |
| 413 | 413 `request_too_large` | |
| 429 | 429 `rate_limit_error` | Forward `Retry-After`. |
| 500, 502 | same, `api_error` | |
| 503 | 529 `overloaded_error` | Forward `Retry-After`. The CLI backs off on 529. |
| other 4xx / 5xx | same status, `invalid_request_error` / `api_error` | |
| network failure or timeout to the provider | 502 `api_error` / 504 `timeout_error` | |

**Message text.** Use `error.message`. When it is `Provider returned error` and `metadata.raw` parses as JSON, use that JSON's `error.message` and append ` (provider: <metadata.provider_name>)`. Truncate to 500 characters. Drop `metadata.previous_errors` (21 KB in `C9e`) and the top-level `user_id` (an account id). Never echo request headers, the key or the upstream URL's query.

---

## 4. `/v1/messages/count_tokens`

The gateway answers **locally** with `200 {"input_tokens": N}`. It never forwards and never answers 404. OpenRouter has no token endpoint and counts differ by hosting provider.

Estimator: serialise the translated request compactly and take `N = ceil(utf8_bytes / 3.0)`, plus a fixed 250 when `tools` is present, plus 800 per image. Calibration: compact JSON with tool schemas ran 1.2–2.2 characters per prompt token, plain chat 3.3. Better and cheap: keep a per-model ratio `last_real_prompt_tokens / last_estimate` from the previous response and apply it. Expect about ±30 %. The compaction window (FR.34.19) is set with headroom for that.

## 5. What is dropped (summary)

`metadata`, `cache_control`, the `anthropic-*` headers, `context_management`, `container`, `service_tier`, `speed`, `mcp_servers`, server tools, `redacted_thinking`, `thinking` blocks in history (unless Echo reasoning is on), the tool members `strict`, `defer_loading`, `input_examples` and `type`, `$schema` in schemas, stop sequences beyond 4, `cost` in usage, `provider`, a null `refusal`, `logprobs`, `system_fingerprint`, `native_finish_reason`, `reasoning_details` (except through the signature of section 2.2).

## 6. Known risks (not recorded)

A mid-stream error, 402 and 429 responses, prompt-too-long, an image by URL, a PDF part, `parallel_tool_calls: false`, structured output. Their handling comes from OpenRouter's documentation. TC.AM.57 tests them with synthetic fixtures and marks them unproven.

## 7. Recorded behaviour that differs from the documentation

1. Reasoning is on by default and eats `max_tokens` (`C1`: 73 of 77 completion tokens; `C7`).
2. Two terminal chunks, usage on the second (`C2`). A naive translator sends `message_delta` twice.
3. Reasoning text twice per chunk (`C5a`). Doubling the thinking text is the obvious bug.
4. The role and `content: ""` repeat on every chunk; `content: null` on tool-call chunks.
5. Comment keep-alives in the middle of a stream (`C5a`, `C10b`).
6. A non-stream body can start with whitespace (`C9f`).
7. The tool-call id format varies per hosting provider inside one model. Never require `call_` or `toolu_`.
8. Argument formatting varies (`{"city": "Paris"}` against `{"city":"Paris"}`) and fragments split mid-string. Concatenate raw, parse at the end.
9. Reasoning is not needed for a tool loop on this model (`C5e`, `C5f`, `C5g`). Other families (Anthropic, Gemini, o-series) differ, hence Echo reasoning.
10. `finish_reason: "length"` with `content: null` (`C7`).
11. A forced `tool_choice` invents arguments (`C8`). `required` allowed two calls (`C8b`).
12. A tiny image is not rejected but may be misread (`C6`: 16×16 red read as "White"; `C6b`: 128×128 blue read as "Blue").
13. An unknown model is HTTP 400 (`C9a`). A bad key answers 401 "Missing Authentication header" (`C9b`). Invalid JSON gets the same 400 as a missing `messages` (`C9d`).
14. A provider's 400 is wrapped as `Provider returned error` with a 21 KB `previous_errors` (`C9e`).
15. An orphan `tool` message is accepted (`C9f`).
16. `usage: {include: true}` and `stream_options: {include_usage: true}` change nothing (`C10a`, `C10b`). `cost` is US dollars as a float.
17. `prompt_tokens` for one text differs per host: 49 (`C1`), 24 (`C10a`), 11 (`C5j`); with tools and `tool_choice: "none"`, 49 against about 340 (`C8c`, `C8`).
18. `medium` and `xhigh` efforts are accepted although the model's list did not name them (`C5h`, `C5i`). `none` disables reasoning (`C5j`). A bogus word answers 400 (`C5l`).
19. `user_id` at the top level of error bodies (`C9a`, `C9c`, `C9d`). The fixtures hold `user_REDACTED`. Do not forward it.
