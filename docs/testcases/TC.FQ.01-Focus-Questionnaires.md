# TC.FQ.01 — Focus Questionnaires

Related requirements: FR.23.33 to FR.23.40 in [FR.23-Focus-View.md](/docs/requirements/FR.23-Focus-View.md). Related use cases: [UC.FQ.01](/docs/usecases/UC.FQ.01-Focus-Questionnaires.md).

**Legend.** AUTOMATED = a test in the named project. MANUAL = checked by hand. Test projects:

- `TessynDesktop.Tests` — Core, protocol, MCP tool, RPC module (xUnit, no UI).
- `TessynDesktop.WPF.Tests` — WPF view models (xUnit, fake daemon client, fake clock).
- `TessynDesktop.WPF.E2E.Tests` — the WPF client end to end, run through `tools\e2e\Run-WpfE2E.ps1` (NR.6).
- `Tessyn.Web.E2E.Tests` — the browser client against a test daemon.
- SPA tests — the unit tests in `code/Tessyn.Web/ClientApp` (Vitest).

Class names below are the planned ones; the implementing worker may adjust them, but the test project and the behaviour checked are fixed by this document.

## Summary

| TC | Title | Kind | Test project and class | UC | FR |
|---|---|---|---|---|---|
| TC.FQ.01 | Post: a questionnaire is stored, numbered 1..n, result line `with <n> questions` | AUTOMATED | TessynDesktop.Tests `AttentionQuestionnairePostTests` | UC.FQ.01 | FR.23.33, FR.23.34 |
| TC.FQ.02 | Post: choices and recommendations match case-insensitively, stored with the choice's spelling | AUTOMATED | TessynDesktop.Tests `AttentionQuestionnairePostTests` | UC.FQ.01, UC.FQ.04 | FR.23.34 |
| TC.FQ.03 | Post: all four question types accepted with their recommendation shapes | AUTOMATED | TessynDesktop.Tests `AttentionQuestionnairePostTests` | UC.FQ.01 | FR.23.33, FR.23.34 |
| TC.FQ.04 | Post: 0 or more than 20 questions rejected | AUTOMATED | TessynDesktop.Tests `AttentionQuestionnaireValidationTests` | UC.FQ.04 | FR.23.33, FR.23.39 |
| TC.FQ.05 | Post: unknown type, empty or over-500 question rejected | AUTOMATED | TessynDesktop.Tests `AttentionQuestionnaireValidationTests` | UC.FQ.04 | FR.23.34, FR.23.39 |
| TC.FQ.06 | Post: choices rules (count 2-4, unique, <= 100 chars, only for single/multi) | AUTOMATED | TessynDesktop.Tests `AttentionQuestionnaireValidationTests` | UC.FQ.04 | FR.23.33, FR.23.34, FR.23.39 |
| TC.FQ.07 | Post: recommendation rules per type, `recommended_choices` a subset, none for multi `recommended` | AUTOMATED | TessynDesktop.Tests `AttentionQuestionnaireValidationTests` | UC.FQ.04 | FR.23.33, FR.23.34 |
| TC.FQ.08 | Post: questionnaire on `info`/`alert`, or with item `options`/`recommendation`, rejected | AUTOMATED | TessynDesktop.Tests `AttentionQuestionnaireValidationTests` | UC.FQ.04 | FR.23.33 |
| TC.FQ.09 | Post: error names `items[i].questions[j]`; nothing posted | AUTOMATED | TessynDesktop.Tests `AttentionQuestionnaireValidationTests` | UC.FQ.04 | FR.23.34 |
| TC.FQ.10 | Post: tool description and `AttentionGuidance` contain the specified texts | AUTOMATED | TessynDesktop.Tests `AttentionGuidanceTests` | UC.FQ.01 | FR.23.34 |
| TC.FQ.11 | Limits and type names are constants (`Constants.cs`) | AUTOMATED | TessynDesktop.Tests `AttentionQuestionnaireConstantsTests` | UC.FQ.04 | FR.23.39 |
| TC.FQ.12 | Re-post replaces the whole questionnaire | AUTOMATED | TessynDesktop.Tests `AttentionQuestionnaireRepostTests` | UC.FQ.05 | FR.23.33, FR.23.4 |
| TC.FQ.13 | Re-post without `questions` turns the item into a plain ask | AUTOMATED | TessynDesktop.Tests `AttentionQuestionnaireRepostTests` | UC.FQ.05 | FR.23.33 |
| TC.FQ.14 | Formatter: `(as recommended)` for every type | AUTOMATED | TessynDesktop.Tests `AttentionAnswerFormatterTests` | UC.FQ.02 | FR.23.36 |
| TC.FQ.15 | Formatter: `(changed; recommended: ...)` for YesNo, Single, Multi; `(changed)` for Text | AUTOMATED | TessynDesktop.Tests `AttentionAnswerFormatterTests` | UC.FQ.03 | FR.23.36 |
| TC.FQ.16 | Formatter: no mark without a recommendation | AUTOMATED | TessynDesktop.Tests `AttentionAnswerFormatterTests` | UC.FQ.03 | FR.23.36 |
| TC.FQ.17 | Formatter: unanswered = `no answer`; empty Multi = `none selected` | AUTOMATED | TessynDesktop.Tests `AttentionAnswerFormatterTests` | UC.FQ.03 | FR.23.36 |
| TC.FQ.18 | Formatter: multi-line question or answer joined with ` / ` | AUTOMATED | TessynDesktop.Tests `AttentionAnswerFormatterTests` | UC.FQ.03 | FR.23.36 |
| TC.FQ.19 | Formatter: letters A-D follow the choice order; Multi lists in choice order | AUTOMATED | TessynDesktop.Tests `AttentionAnswerFormatterTests` | UC.FQ.02 | FR.23.35, FR.23.36 |
| TC.FQ.20 | Reply: item `Answered`, `Answer` = entry minus the leading `- A12 (<title>): ` | AUTOMATED | TessynDesktop.Tests `AttentionQuestionnaireReplyTests` | UC.FQ.02 | FR.23.36, FR.23.15 |
| TC.FQ.21 | Reply: note text on the first line; Send answers mixes questionnaire and plain cards | AUTOMATED | TessynDesktop.Tests `AttentionQuestionnaireReplyTests` | UC.FQ.02 | FR.23.36, FR.23.21 |
| TC.FQ.22 | Reply: text-only reply to a questionnaire item sends every question as `no answer` | AUTOMATED | TessynDesktop.Tests `AttentionQuestionnaireReplyTests` | UC.FQ.07 | FR.23.36 |
| TC.FQ.23 | Reply: text-only reply to a plain item unchanged | AUTOMATED | TessynDesktop.Tests `AttentionQuestionnaireReplyTests` | UC.FQ.07 | FR.23.36 |
| TC.FQ.24 | RPC `attention.reply`: values that do not fit give `-32602`, nothing sent | AUTOMATED | TessynDesktop.Tests `AttentionReplyQuestionsRpcTests` | UC.FQ.10 | FR.23.36 |
| TC.FQ.25 | RPC `attention.reply`: spelling normalised; missing `value`/`choices` = no answer; empty `choices` = none selected | AUTOMATED | TessynDesktop.Tests `AttentionReplyQuestionsRpcTests` | UC.FQ.10 | FR.23.36 |
| TC.FQ.26 | RPC golden JSON: `AttentionItemDto.questions` and `AttentionQuestionAnswerParams` shapes (camelCase, `yesNo`) | AUTOMATED | TessynDesktop.Tests `AttentionQuestionnaireGoldenShapeTests` | UC.FQ.09, UC.FQ.08 | FR.23.36, FR.23.38 |
| TC.FQ.27 | Pinned list line ends ` (questionnaire, <n> questions)` | AUTOMATED | TessynDesktop.Tests `AttentionQuestionnaireRenderingTests` | UC.FQ.09 | FR.23.38, FR.23.11 |
| TC.FQ.28 | Session file entry lists `Q<n> [...]` lines per type | AUTOMATED | TessynDesktop.Tests `AttentionQuestionnaireRenderingTests` | UC.FQ.09 | FR.23.38, FR.23.8 |
| TC.FQ.29 | Notification adds `<n> questions: ` and the first three texts, then `...` | AUTOMATED | TessynDesktop.Tests `AttentionQuestionnaireRenderingTests` | UC.FQ.09 | FR.23.38, FR.23.9 |
| TC.FQ.30 | `list_attention`: open line ends ` - <n> questions`; answered line shows the answer | AUTOMATED | TessynDesktop.Tests `AttentionQuestionnaireRenderingTests` | UC.FQ.09 | FR.23.38, FR.23.5 |
| TC.FQ.31 | Draft store: `draft.set/get` with `itemId` carries `questions`; round trip | AUTOMATED | TessynDesktop.Tests `QuestionnaireDraftStoreTests` | UC.FQ.06 | FR.23.37, FR.23.19 |
| TC.FQ.32 | Draft: deleted on reply, dismiss, resolve, session delete | AUTOMATED | TessynDesktop.Tests `QuestionnaireDraftStoreTests` | UC.FQ.06 | FR.23.37, FR.23.19 |
| TC.FQ.33 | Draft: re-post with other questions drops the stale draft; same questions keep it | AUTOMATED | TessynDesktop.Tests `QuestionnaireDraftStoreTests` | UC.FQ.05 | FR.23.37 |
| TC.FQ.34 | Draft: older callers without `questions` unchanged | AUTOMATED | TessynDesktop.Tests `QuestionnaireDraftStoreTests` | UC.FQ.06 | FR.23.37, FR.23.19 |
| TC.FQ.35 | WPF VM: controls pre-filled with the recommendations; markers on recommended values | AUTOMATED | TessynDesktop.WPF.Tests `QuestionnaireCardViewModelTests` | UC.FQ.01 | FR.23.35 |
| TC.FQ.36 | WPF VM: YesNo and Single behave as radio groups; clicking the selected Single clears it | AUTOMATED | TessynDesktop.WPF.Tests `QuestionnaireCardViewModelTests` | UC.FQ.03 | FR.23.35 |
| TC.FQ.37 | WPF VM: Multi toggles independently; all off is a valid answer | AUTOMATED | TessynDesktop.WPF.Tests `QuestionnaireCardViewModelTests` | UC.FQ.03 | FR.23.35 |
| TC.FQ.38 | WPF VM: `Reset` visible only when the answer differs from the recommendation; restores it | AUTOMATED | TessynDesktop.WPF.Tests `QuestionnaireCardViewModelTests` | UC.FQ.03 | FR.23.35 |
| TC.FQ.39 | WPF VM: Text marker shows only while the text equals the recommendation | AUTOMATED | TessynDesktop.WPF.Tests `QuestionnaireCardViewModelTests` | UC.FQ.03 | FR.23.35 |
| TC.FQ.40 | WPF VM: Reply and Send answers enabled with an empty note; payload carries every question | AUTOMATED | TessynDesktop.WPF.Tests `QuestionnaireCardViewModelTests` | UC.FQ.02 | FR.23.35, FR.23.36 |
| TC.FQ.41 | WPF VM: draft saved on change (debounced), restored on show, flushed on close, deleted on send | AUTOMATED | TessynDesktop.WPF.Tests `QuestionnaireDraftViewModelTests` | UC.FQ.06 | FR.23.37 |
| TC.FQ.42 | WPF VM: draft that no longer fits is dropped; card starts at the recommendations | AUTOMATED | TessynDesktop.WPF.Tests `QuestionnaireDraftViewModelTests` | UC.FQ.05 | FR.23.37 |
| TC.FQ.43 | WPF VM: closed card shows no questionnaire, only the answer text | AUTOMATED | TessynDesktop.WPF.Tests `QuestionnaireCardViewModelTests` | UC.FQ.02 | FR.23.35 |
| TC.FQ.44 | WPF E2E: post, keep recommendations, send; the fake `claude` receives the formatted prompt | AUTOMATED | TessynDesktop.WPF.E2E.Tests `FocusQuestionnaireE2ETests` | UC.FQ.01, UC.FQ.02 | FR.23.33, FR.23.35, FR.23.36 |
| TC.FQ.45 | WPF E2E: override answers (clear Single, empty Multi, edit Text), Reset, send | AUTOMATED | TessynDesktop.WPF.E2E.Tests `FocusQuestionnaireE2ETests` | UC.FQ.03 | FR.23.35, FR.23.36 |
| TC.FQ.46 | WPF E2E: Ctrl+Enter in a Text box sends | AUTOMATED | TessynDesktop.WPF.E2E.Tests `FocusQuestionnaireE2ETests` | UC.FQ.02 | FR.23.22, FR.23.35 |
| TC.FQ.47 | WPF E2E: restart keeps the draft; send then restart shows no card | AUTOMATED | TessynDesktop.WPF.E2E.Tests `FocusQuestionnaireE2ETests` | UC.FQ.06 | FR.23.37 |
| TC.FQ.48 | SPA: card renders the controls, pre-fill, markers, Reset; same labels `A  <choice>` | AUTOMATED | SPA tests `QuestionnaireCard.test.tsx` | UC.FQ.01, UC.FQ.03 | FR.23.35 |
| TC.FQ.49 | SPA: radio and toggle behaviour, clearing a Single, empty Multi | AUTOMATED | SPA tests `QuestionnaireCard.test.tsx` | UC.FQ.03 | FR.23.35 |
| TC.FQ.50 | SPA: reply payload `{ itemId, text, questions: [{ number, value?, choices? }] }` | AUTOMATED | SPA tests `QuestionnaireAnswers.test.ts` | UC.FQ.08 | FR.23.36 |
| TC.FQ.51 | SPA: local-storage draft per (session, item), restored on reload, cleared on send or close, dropped when stale | AUTOMATED | SPA tests `QuestionnaireDraftStore.test.ts` | UC.FQ.06 | FR.23.37 |
| TC.FQ.52 | Web E2E: answer a questionnaire in the browser; the fake `claude` gets the same prompt as WPF | AUTOMATED | Tessyn.Web.E2E.Tests `FocusQuestionnaireTests` | UC.FQ.08, UC.FQ.02 | FR.23.35, FR.23.36 |
| TC.FQ.53 | Web E2E: reload keeps the entered values | AUTOMATED | Tessyn.Web.E2E.Tests `FocusQuestionnaireTests` | UC.FQ.06 | FR.23.37 |
| TC.FQ.54 | Web E2E: phone viewport layout, controls usable by touch | MANUAL | — | UC.FQ.08 | FR.23.35 |
| TC.FQ.55 | Old client: item with `questions` still renders (body, reply box) when the field is ignored | MANUAL | — | UC.FQ.07 | FR.23.38 |
| TC.FQ.56 | Telegram: a questionnaire item is announced; a reply is free text and is handled as in TC.FQ.22 | MANUAL | — | UC.FQ.08 | FR.23.40 |
| TC.FQ.57 | Visual check of the card in WPF and Web (spacing, marker, Reset, Note label) | MANUAL | — | UC.FQ.01 | FR.23.35 |

## Cases

**Post (Core, `TessynDesktop.Tests`)**

- **TC.FQ.01** — Post one `ask` item with four questions. The item has `Questions` numbered 1 to 4. The result line is exactly `A12 posted (ask) with 4 questions.`; an item without `questions` in the same call keeps its old line.
- **TC.FQ.02** — Post `recommended: " sqlite "` for choices `Postgres`, `SQLite`: stored `SQLite`. The same for `recommended_choices: ["wpf"]` stored as `WPF`. Duplicate detection is case-insensitive.
- **TC.FQ.03** — `yes_no` (`yes`/`no`), `single` (a choice), `multi` (`recommended_choices` subset, including empty), `text` (up to 1,000 chars). A question without a recommendation is accepted for each type.
- **TC.FQ.04** — `questions: []` and 21 questions give a tool error; 20 questions are accepted.
- **TC.FQ.05** — `type: "number"` rejected; empty or whitespace-only `question` rejected; 500 characters after trimming accepted, 501 rejected.
- **TC.FQ.06** — `single` with 1 or 5 choices, a duplicate choice (`a` and `A`), a 101-character label: rejected. 2 and 4 choices, a 100-character label: accepted. `choices` on `yes_no` or `text`: rejected. `choices` missing on `single`/`multi`: rejected.
- **TC.FQ.07** — `yes_no` with `recommended: "maybe"`; `single` with a recommendation that is not a choice; `text` recommendation of 1,001 characters; `recommended` on `multi`; `recommended_choices` with an unknown choice or on a non-multi: each rejected.
- **TC.FQ.08** — `info` and `alert` items carrying `questions` rejected; an `ask` with `options` or `recommendation` plus `questions` rejected; `critical` accepted.
- **TC.FQ.09** — With `items[0].questions[3]` invalid the error text starts with `items[0].questions[3]:`; the store has no new item, no session file entry, no notification.
- **TC.FQ.10** — The `post_attention` tool description contains, verbatim: "An ask can carry a questionnaire: up to 20 questions, each yes_no, single (2-4 choices), multi (2-4 choices) or text, with your recommended answer filled in; the user keeps or overrides each one and answers them all in one reply. Use it whenever you need several decisions at once — put the context in body and the questions in questions, not in body." `AttentionGuidance` contains, verbatim: "When you need several decisions at once, post one ask with a questionnaire (questions, each with your recommended answer) instead of listing the questions in the body."
- **TC.FQ.11** — The limits (20 questions, 2-4 choices, 500/100/1,000 character caps) and the type names `yes_no`, `single`, `multi`, `text` are read from `Constants.cs`; no literal repeats them in the validator.
- **TC.FQ.12** — Re-post an open item with three other questions: the item id is unchanged, `Questions` has exactly the new three.
- **TC.FQ.13** — Re-post the same open item without `questions`: `Questions` is null or empty; the item behaves as a plain ask.

**Formatter and reply (Core)**

- **TC.FQ.14** — Values equal to the recommendations give `Q1 <q>: Yes (as recommended)`, `Q2 <q>: B <choice> (as recommended)`, `Q3 <q>: A <choice>, C <choice> (as recommended)`, and for Text `<text> (as recommended)`.
- **TC.FQ.15** — `Q1 <q>: No (changed; recommended: Yes)`; `Q2 <q>: B <choice> (changed; recommended: A <choice>)`; `Q4 <q>: none selected (changed; recommended: B <choice>)`; `Q5 <q>: <text> (changed)`.
- **TC.FQ.16** — A question without a recommendation prints its answer with no mark, for every type.
- **TC.FQ.17** — Unanswered YesNo, Single, Text read `no answer`; an empty Multi reads `none selected`. With a recommendation present the mark is `(changed; recommended: ...)`, for Text `(changed)`.
- **TC.FQ.18** — A question text and a Text answer containing `\n` are printed on one line with ` / `.
- **TC.FQ.19** — Letters A-D are assigned by position in `Choices`; a Multi answer lists its choices in choice order regardless of the order sent.
- **TC.FQ.20** — After a reply the item is `Answered` and `Answer` equals the entry without the `- A12 (<title>): ` prefix.
- **TC.FQ.21** — With a note, the first line is `- A12 (<title>): <note>`; one Send answers prompt holds a questionnaire entry and a plain entry in FR.23.15 form.
- **TC.FQ.22** — `{ itemId, text }` with no `questions` on a questionnaire item sends every question as `no answer` (Multi: `none selected`); the item is `Answered`.
- **TC.FQ.23** — A text-only reply on an item without a questionnaire produces exactly the FR.23.15 prompt as before.

**RPC and wire (Core)**

- **TC.FQ.24** — Unknown choice, `choices` on a Single, `value` on a Multi, a `value` other than `yes`/`no` for a YesNo, a number out of range or duplicated, `questions` for an item without a questionnaire: each returns `-32602` and the session receives no prompt; the item stays open.
- **TC.FQ.25** — `"sqlite"` is accepted and printed as the stored `SQLite`; missing `value` reads `no answer`; missing Multi `choices` reads `no answer`/`none selected` per FR.23.36; `choices: []` reads `none selected`.
- **TC.FQ.26** — Golden JSON for `AttentionItemDto.questions` (`number`, `type` as `yesNo|single|multi|text`, `text`, `choices`, `recommended`, `recommendedChoices`) and for `AttentionQuestionAnswerParams` (`number`, `value`, `choices`); an item without a questionnaire omits or nulls `questions`; an older payload without `questions` still deserializes.

**Elsewhere (Core)**

- **TC.FQ.27** — The pinned list line of the open item ends with ` (questionnaire, 4 questions)`.
- **TC.FQ.28** — Session file lines: `Q1 [yes/no] <question> (recommended: yes)`, `Q2 [single: A <c> | B <c>] <question> (recommended: A)`, `Q3 [multi: A <c> | B <c> | C <c>] <question> (recommended: A, C)`, `Q4 [text] <question>`; the lines follow the body.
- **TC.FQ.29** — Single created item with five questions: the message adds `5 questions: `, the first three question texts, then `...`. With three or fewer, no `...`.
- **TC.FQ.30** — `list_attention` open line ends ` - 4 questions`; after an answer the line shows the answer as for any answered item.

**Drafts (Core)**

- **TC.FQ.31** — `draft.set { nodeId, itemId, text, questions }` then `draft.get` returns the same note and questions; a `draft.changed` event is raised; the existing `-32602`/`-32000` rules of FR.23.19 still hold.
- **TC.FQ.32** — The draft is removed on Reply, Send answers, Dismiss, `resolve_attention` and session delete; a draft of another item stays.
- **TC.FQ.33** — A draft with a question number out of range, a type mismatch or a choice not in the new questionnaire is dropped on re-post; a draft that still fits stays.
- **TC.FQ.34** — `draft.set`/`draft.get` with `itemId` and no `questions` behave exactly as in TC.FD.08.

**WPF view models (`TessynDesktop.WPF.Tests`)**

- **TC.FQ.35** — Each control starts at the recommendation; a question without one starts empty; the `recommended` marker is on the recommended button, and under the Text box.
- **TC.FQ.36** — Selecting Yes then No leaves one selected; selecting `B` then `A` leaves one; clicking the selected Single again clears it.
- **TC.FQ.37** — Toggling each Multi choice is independent; switching all off yields an empty selection and is sendable.
- **TC.FQ.38** — `Reset` is hidden at the recommendation, shown after a change, hidden again after changing back or pressing it; hidden for a question without a recommendation.
- **TC.FQ.39** — Text marker visible while text equals the recommendation, hidden after an edit.
- **TC.FQ.40** — Reply and Send answers can execute with an empty note on a questionnaire card; the payload holds one entry per question; a plain card still needs text.
- **TC.FQ.41** — As FD.12 to FD.15, with the question values in the draft; fake clock for the debounce.
- **TC.FQ.42** — A draft saved for the old questionnaire is ignored after a re-post with other questions; the card shows the recommendations and the draft is deleted.
- **TC.FQ.43** — A closed card has no question controls; the outcome line shows the answer text, collapsed.

**WPF E2E (`TessynDesktop.WPF.E2E.Tests`)**

- **TC.FQ.44** — Post the questionnaire of UC.FQ.01 through the MCP tool; the card shows Q1 to Q4 pre-filled; Reply; the fake `claude` input contains `Q1 Run the migration now?: Yes (as recommended)` and the other expected lines.
- **TC.FQ.45** — Click No on Q1, click the selected choice of Q2 to clear it, switch off every choice of Q3, edit Q4, press `Reset` on Q1; send; the prompt reads `Q1 ...: Yes (as recommended)`, `Q2 ...: no answer (changed; recommended: B SQLite)`, `Q3 ...: none selected (changed; recommended: ...)`, `Q4 ...: <text>`.
- **TC.FQ.46** — Focus a Text box, press Ctrl+Enter: the reply is sent.
- **TC.FQ.47** — Change an answer, close the app, start it, open the Focus view: the answer is back. Send, restart: the card is gone and no draft remains.

**SPA and Web E2E**

- **TC.FQ.48** — Rendering: labels `A  <choice>`, `Yes`/`No`, `recommended` marker, `Reset`, `Note (optional)`.
- **TC.FQ.49** — The same behaviours as TC.FQ.36 and TC.FQ.37.
- **TC.FQ.50** — The payload built from the card equals the contract: `value` `"yes"`/`"no"` or the stored choice spelling, `choices` for Multi, `choices: []` for none selected.
- **TC.FQ.51** — Entry key per (session, item); saved on change, debounced; restored after a reload; removed on send or close; ignored when it no longer fits.
- **TC.FQ.52** — Post, open the browser, send; the prompt text received by the fake `claude` equals the WPF one for the same values (TC.FQ.44).
- **TC.FQ.53** — Change values, reload the page: the values are back; send, reload: the card is gone.

**Manual**

- **TC.FQ.54** — On a phone viewport the buttons are tappable, the text box grows, the page does not scroll sideways.
- **TC.FQ.55** — With a client from before this feature (or `questions` stripped) the item shows body and reply box; text answer works (TC.FQ.22).
- **TC.FQ.56** — Post a questionnaire with Telegram connected: the message arrives; a reply there is free text, and the session sees the question lines as `no answer`.
- **TC.FQ.57** — Compare the card in WPF and Web against the FR.23.35 description and the existing card styling.

## FR → TC coverage

| FR | Test cases |
|---|---|
| FR.23.33 | TC.FQ.01, 03, 04, 06, 07, 08, 12, 13, 44 |
| FR.23.34 | TC.FQ.01, 02, 03, 05, 06, 07, 09, 10 |
| FR.23.35 | TC.FQ.19, 35 to 40, 43 to 46, 48, 49, 52, 54, 57 |
| FR.23.36 | TC.FQ.14 to 26, 40, 44, 45, 50, 52 |
| FR.23.37 | TC.FQ.31 to 34, 41, 42, 47, 51, 53 |
| FR.23.38 | TC.FQ.26 to 30, 55 |
| FR.23.39 | TC.FQ.04, 05, 06, 11 |
| FR.23.40 | TC.FQ.56 (out of scope: Telegram answers are free text; the other items are not built, so no test) |

Supporting FRs: FR.23.4 (TC.FQ.12), FR.23.5 (TC.FQ.30), FR.23.8 (TC.FQ.28), FR.23.9 (TC.FQ.29), FR.23.11 (TC.FQ.27), FR.23.15 and FR.23.21 (TC.FQ.20, 21), FR.23.19 (TC.FQ.31, 32, 34), FR.23.22 (TC.FQ.46).

## UC → TC coverage

| UC | Test cases |
|---|---|
| UC.FQ.01 | TC.FQ.01 to 03, 10, 35, 44, 48, 57 |
| UC.FQ.02 | TC.FQ.14, 19, 20, 21, 40, 43, 44, 46, 52 |
| UC.FQ.03 | TC.FQ.15 to 18, 36 to 39, 45, 48, 49 |
| UC.FQ.04 | TC.FQ.02, 04 to 09, 11 |
| UC.FQ.05 | TC.FQ.12, 13, 33, 42 |
| UC.FQ.06 | TC.FQ.31, 32, 34, 41, 47, 51, 53 |
| UC.FQ.07 | TC.FQ.22, 23, 55 |
| UC.FQ.08 | TC.FQ.26, 50, 52, 54, 56 |
| UC.FQ.09 | TC.FQ.26 to 30 |
| UC.FQ.10 | TC.FQ.24, 25 |
