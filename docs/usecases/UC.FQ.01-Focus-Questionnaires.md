# UC.FQ.01 — Focus Questionnaires

Related requirements: FR.23.33 to FR.23.40 in [FR.23-Focus-View.md](/docs/requirements/FR.23-Focus-View.md) (also FR.23.4, FR.23.8, FR.23.9, FR.23.11, FR.23.14, FR.23.15, FR.23.19, FR.23.21, FR.23.22). Related: [UC.FV.01](/docs/usecases/UC.FV.01-Focus-View.md), [UC.FD.01](/docs/usecases/UC.FD.01-Focus-Reply-Drafts.md).

## Actors

- **Session** — a Claude session that calls the `post_attention` MCP tool.
- **User** — answers in a Focus card (WPF or Tessyn Web).
- **Client** — the WPF app or Tessyn Web (browser, also on a phone).
- **Tessyn** — the daemon: keeps the items, formats the answers, sends the prompt to the session.

## Preconditions (common)

- Session S exists and is running; the Focus view is available (FR.23).
- "Q-card" below means the Focus card of an open `ask` item that carries a questionnaire (FR.23.33).

---

## UC.FQ.01 — A session posts a questionnaire

**Main flow:**
1. S calls `post_attention` with one `ask` item: `title`, a `body` with the plan, and `questions`:
   - Q1 `yes_no` "Run the migration now?", `recommended: "yes"`;
   - Q2 `single` "Which store?", choices `Postgres`, `SQLite`, `recommended: "sqlite"`;
   - Q3 `multi` "Which clients?", choices `WPF`, `Web`, `Telegram`, `recommended_choices: ["WPF", "Web"]`;
   - Q4 `text` "Any naming constraints?" (no recommendation).
2. Tessyn stores the item with four questions numbered 1 to 4. The `sqlite` recommendation is stored with the choice's own spelling, `SQLite`.
3. The tool result line is `A12 posted (ask) with 4 questions.`
4. The Focus card of `A12` shows the body, then `Q1` to `Q4`, each with its control, pre-filled with the recommendation (FR.23.35); the recommended value carries the `recommended` marker; Q4 starts empty. The `Note (optional)` reply box follows the questions.

**Alternative flows:**
- **A1 — `critical` item:** the same, with the critical styling.
- **A2 — Several items in one call:** an item without `questions` is posted as before; the result line of the questionnaire item ends with ` with <n> questions`, the others are unchanged.
- **A3 — Other lists show it:** see UC.FQ.09.

**Covers:** FR.23.33, FR.23.34, FR.23.35, FR.23.39.

---

## UC.FQ.02 — The User keeps the recommendations and sends

**Preconditions:** the card of UC.FQ.01 is open, no answer changed.

**Main flow:**
1. The User presses Reply. The note is empty; Reply is enabled anyway, because the answers are the reply (FR.23.35).
2. The Client sends the current value of every question.
3. Tessyn formats them with the shared formatter and sends the prompt to S. The item's entry reads:
   ```
   - A12 (<title>):
     Q1 Run the migration now?: Yes (as recommended)
     Q2 Which store?: B SQLite (as recommended)
     Q3 Which clients?: A WPF, B Web (as recommended)
     Q4 Any naming constraints?: no answer
   ```
4. The item becomes `Answered`; its `Answer` is the entry minus the leading `- A12 (<title>): `. The card closes and its draft is deleted.

**Alternative flows:**
- **A1 — With a note:** the note text follows `- A12 (<title>): ` on the first line.
- **A2 — Send answers:** several cards, some questionnaires, are sent in one prompt (FR.23.21); each questionnaire entry is formatted as above.
- **A3 — Ctrl+Enter:** pressed in any text box of the card (Q4 or the note), it sends as the Reply button does (FR.23.22).
- **A4 — Closed card:** the questionnaire is not shown; the outcome line shows the answer text, collapsed (FR.23.35).

**Covers:** FR.23.35, FR.23.36, FR.23.15, FR.23.21, FR.23.22.

---

## UC.FQ.03 — The User overrides answers

**Preconditions:** the card of UC.FQ.01 is open.

**Main flow:**
1. The User clicks **No** on Q1. A `Reset` link appears on Q1; the `recommended` marker stays on **Yes**.
2. The User clicks `A  Postgres` on Q2. The radio group moves to Postgres; `Reset` appears.
3. The User switches off `B  Web` on Q3. `Reset` appears.
4. The User types "use snake_case" in Q4. Q4 had no recommendation, so no marker and no `Reset`.
5. The User presses Reply. The entry reads:
   ```
   Q1 ...: No (changed; recommended: Yes)
   Q2 ...: A Postgres (changed; recommended: B SQLite)
   Q3 ...: A WPF (changed; recommended: A WPF, B Web)
   Q4 ...: use snake_case
   ```
   (Q4 has no mark: there was no recommendation.)

**Alternative flows:**
- **A1 — Clear a Single:** the User clicks the selected choice of Q2 again; the selection is cleared and the answer reads `no answer` with `(changed; recommended: B SQLite)`.
- **A2 — Empty Multi:** the User switches off every choice of Q3; the answer reads `none selected (changed; recommended: A WPF, B Web)`. An empty Multi is a valid answer.
- **A3 — Edit a Text with a recommendation:** a Text question recommended "kebab-case": while the box equals it, the marker shows under the box; once edited the marker goes, `Reset` appears and the answer reads `<text> (changed)`. Emptying the box reads `no answer (changed)`.
- **A4 — Reset:** the User presses `Reset` on a question; the control returns to the recommendation, the link disappears, the marker shows again, and the answer reads `(as recommended)`. On a question without a recommendation there is no `Reset`.
- **A5 — Multi-line:** a multi-line question text or Text answer is joined onto one line with ` / `.
- **A6 — Answering back to the recommendation:** changing a value and changing it back to the recommended one removes `Reset` and gives `(as recommended)`.

**Covers:** FR.23.35, FR.23.36.

---

## UC.FQ.04 — A post is rejected for an invalid questionnaire

**Main flow:**
1. S calls `post_attention` with `items[0]` carrying a questionnaire in which question 4 (index 3) is invalid, e.g. a `single` with one choice.
2. Tessyn rejects the whole call with a tool error `items[0].questions[3]: ...` naming the item and the question.
3. Nothing is posted, no item changes, no notification is sent (as for the other FR.23.4 checks).

**Alternative flows (each rejected the same way):**
- **A1 — More than 20 questions**, or an empty `questions` array.
- **A2 — Unknown `type`** (not `yes_no | single | multi | text`).
- **A3 — Empty question** or longer than 500 characters after trimming.
- **A4 — `choices`:** missing for `single`/`multi`; fewer than 2 or more than 4; duplicate within the question (case-insensitive); a label longer than 100 characters; present on `yes_no` or `text`.
- **A5 — `recommended`:** not `yes`/`no` for `yes_no`; not one of the choices for `single`; longer than 1,000 characters for `text`; present on `multi`.
- **A6 — `recommended_choices`:** not a subset of `choices`; present on a type other than `multi`.
- **A7 — Questionnaire on another kind:** `info` or `alert` item with `questions` (FR.23.33).
- **A8 — Item-level `options` or `recommendation` together with `questions`** (FR.23.33).
- **A9 — Case-insensitive match:** `recommended: " sqlite "` is accepted and stored as `SQLite`.

**Covers:** FR.23.33, FR.23.34, FR.23.39, FR.23.4.

---

## UC.FQ.05 — Re-posting replaces the questionnaire

**Main flow:**
1. Item `A12` is open with questions Q1 to Q4; the User has changed Q1 and typed a note. A draft exists (UC.FQ.06).
2. S re-posts the same open item (FR.23.4 dedupe) with a different questionnaire (e.g. three other questions).
3. Tessyn replaces the whole questionnaire; the item keeps its id.
4. The stale draft no longer fits and is dropped (FR.23.37). The card starts again from the new recommendations.

**Alternative flows:**
- **A1 — Re-post without `questions`:** the item becomes a plain `ask`; the questionnaire and its draft are gone.
- **A2 — Same questions again:** the draft still fits the questionnaire; the User's values are kept.
- **A3 — Draft shape check:** a draft is dropped when a question number is out of range, the type does not match or a saved choice is not among the choices.

**Covers:** FR.23.33, FR.23.37, FR.23.4.

---

## UC.FQ.06 — Drafts survive a restart (WPF) and a reload (Web)

**Main flow (WPF):**
1. The User changes Q1 and types a note on the card of `A12`, and does not send.
2. After the debounce the Client saves the note and the question values with `draft.set { nodeId, itemId, text, questions }` (FR.23.37).
3. The User closes the app (unsaved changes are flushed first), starts it and opens S in the Focus view.
4. The card shows the changed Q1, the other questions at their recommendations, and the note.

**Alternative flows:**
- **A1 — Web reload:** the Client keeps the values in the browser's local storage per (session, item). After a reload the card shows them. The Web client does not use the daemon draft API.
- **A2 — Cleared on send or close:** sending the reply, dismissing the item, or the session closing it deletes the draft (WPF: daemon draft; Web: the local-storage entry).
- **A3 — Back at the recommendations:** if every value equals its recommendation and the note is empty, there is nothing to keep and the draft is removed.
- **A4 — Several cards:** each card keeps its own draft; the composer draft of S is untouched.
- **A5 — Stale draft:** see UC.FQ.05.

**Covers:** FR.23.37, FR.23.19.

---

## UC.FQ.07 — A text-only reply from an old client

**Main flow:**
1. An older client (or a caller of `attention.reply`) answers the questionnaire item `A12` with text only: `{ itemId: "A12", text: "go ahead" }`, no `questions`.
2. Tessyn sends the prompt with every question as `no answer` (FR.23.36):
   ```
   - A12 (<title>): go ahead
     Q1 ...: no answer
     Q2 ...: no answer
     Q3 ...: none selected
     Q4 ...: no answer
   ```
3. The item becomes `Answered`.

**Alternative flows:**
- **A1 — Item without a questionnaire:** a text-only reply works exactly as before (FR.23.15).
- **A2 — New fields ignored by old clients:** an older client that does not know `questions` on `AttentionItemDto` still renders the card with its body and reply box.

**Covers:** FR.23.36, FR.23.38 (wire).

---

## UC.FQ.08 — Answering from the phone (Tessyn Web)

**Main flow:**
1. The User opens Tessyn Web on the phone, enters session S and the Focus items.
2. The card of `A12` shows the questions pre-filled as on the desktop (FR.23.35).
3. The User changes a value and taps Reply. The Web client calls `attention.reply` with `questions` (`{ number, value?, choices? }`).
4. Tessyn formats the prompt with the same formatter as for WPF; the text is identical for the same values.

**Alternative flows:**
- **A1 — Offline reload:** the page is reloaded before sending; the values return from local storage (UC.FQ.06 A1).
- **A2 — Answered on the desktop meanwhile:** the card closes on the phone; the local-storage entry is cleared.
- **A3 — Telegram:** a questionnaire cannot be answered from Telegram; a Telegram reply is free text (FR.23.40, FR.21.4) and is treated as in UC.FQ.07.

**Covers:** FR.23.35, FR.23.36, FR.23.37, FR.23.40, FR.25.

---

## UC.FQ.09 — A questionnaire elsewhere in the product

**Main flow:**
1. S posts the questionnaire of UC.FQ.01.
2. **Pinned list** (FR.23.11): the item's line ends with ` (questionnaire, 4 questions)`.
3. **Session file** (FR.23.8): the entry lists the questions after the body, one per line, e.g. `Q1 [yes/no] Run the migration now? (recommended: yes)` and `Q4 [text] Any naming constraints?`.
4. **Notification** (FR.23.9): for a single created item the message adds `4 questions: `, the first three question texts, then `...`.
5. **`list_attention`** (FR.23.5): the open item's line ends with ` - 4 questions`.
6. **Wire:** `AttentionItemDto.questions` carries number, type, text, choices, recommended and recommendedChoices.

**Alternative flows:**
- **A1 — Answered item:** `list_attention` shows its answer as before, not the question count.
- **A2 — Fewer than four questions:** the notification lists only the questions that exist, with no `...` when there are three or fewer.

**Covers:** FR.23.38.

---

## UC.FQ.10 — A remote answer that does not fit is rejected

**Main flow:**
1. A client calls `attention.reply` with `questions` where Q2 `value` is `"Oracle"`, which is not one of its choices.
2. Tessyn answers `-32602`. Nothing is sent to S and the item stays open.

**Alternative flows (each `-32602`):**
- **A1 — Number out of range** or duplicated.
- **A2 — Wrong shape:** `choices` on a `Single`, or `value` on a `Multi`, or `value` other than `yes`/`no` for a `YesNo`.
- **A3 — Case and spelling:** `"sqlite"` for `SQLite` is accepted and normalised to the stored spelling.
- **A4 — Missing values:** a missing `value` (Multi: missing `choices`) means no answer; an empty `choices` array means none selected.
- **A5 — Questions for an item without a questionnaire:** rejected with `-32602`.

**Covers:** FR.23.36.
