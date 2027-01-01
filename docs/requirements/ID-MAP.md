# ID preservation map

IDs are never renumbered and never reused. This table is the contract of the restructure: where each existing section of `docs/requirements.md` (line numbers of heading rows at merge `97fdd0e`, the last commit before the split; the FR.25 text and the draft amendments were committed on master as `83ffe47` first) lives now. **Every ID keeps its exact text form.**

## Old sections → new files

State: **done** (the split is committed; `docs/requirements.md` is now the entry page). Verification output: `.wpf-work/486-docs.md`.

| Old heading (line) | ID range | New file |
|---|---|---|
| Project Overview (3), Anthropic T&C note (9) | — | `docs/requirements.md` entry page (stays) |
| FR.1 Session Tree (23) | FR.1.1–FR.1.16 (+ FR.1.17 from the draft) | FR.01-Session-Tree |
| FR.2 Session View (112) | FR.2.1–FR.2.5, FR.2.3.1–FR.2.3.5 | FR.02-Session-View |
| FR.3 Session Files (152) | FR.3.1–FR.3.6 | FR.03-Session-Files |
| FR.4 Application Configuration (184) | FR.4.1–FR.4.6 | FR.04-Application-Configuration |
| FR.5 Claude Code Process Management (208) | FR.5.1–FR.5.5 | FR.05-Claude-Process-Management |
| FR.6 Application Shell (222) | FR.6.1–FR.6.4 | FR.06-Application-Shell |
| **Non-Functional Requirements (239)**, which sits between FR.6 and FR.7 | NR.1–NR.5 | NR-Non-Functional |
| FR.7 Code Reference Autocomplete (259) | FR.7.x | FR.07-Code-Reference-Autocomplete |
| FR.8 Self-Update on Exit (307) | FR.8.x | FR.08-Self-Update |
| FR.9 Theme & Color Customization (321) | FR.9.1–FR.9.8 | FR.09-Theme-and-Colours |
| FR.10 Output Search (364) | FR.10.x | FR.10-Output-Search |
| FR.11 Session Instruction Toolbar (390) | FR.11.x | FR.11-Session-Instruction-Toolbar |
| FR.12 Input Command Bar & Model Selection (479) | FR.12.1–FR.12.29 | FR.12-Input-and-Composer |
| FR.13 Session Import (647) | FR.13.x | FR.13-Session-Import |
| FR.14 Scheduled Turns (750) | FR.14.x | FR.14-Scheduled-Turns |
| FR.15 Agent Orchestration (788) | FR.15.x | FR.15-Agent-Orchestration |
| FR.16 Model Tier Governance (917) | FR.16.x | FR.16-Model-Tier-Governance |
| FR.17 Token Capture in Non-Daemon Path (942) | FR.17.x | FR.17-Token-Capture |
| FR.18 Status Bar (952) | FR.18.x | FR.18-Status-Bar |
| FR.19 Streaming Session Mode (1002) | FR.19.x | FR.19-Streaming-Mode |
| FR.20 External MCP Server Registry (1039) | FR.20.x | FR.20-External-MCP-Registry |
| FR.21 Telegram Notification Bridge (1086) | FR.21.x | FR.21-Telegram-Bridge |
| FR.22 Session Completion Sound (1215) | FR.22.x | FR.22-Completion-Sound |
| FR.23 Focus View (1231) | FR.23.1–FR.23.19 | FR.23-Focus-View |
| FR.24 Session Tags (1465) | FR.24.1–FR.24.15 | FR.24-Session-Tags |
| FR.25 Web Client (1691) | FR.25.01–FR.25.40 | FR.25-Web-Client |
| FR.26 Link Fidelity… (1969) | FR.26.x | FR.26-Links-and-Previews |
| FR.31 Attachments (1986) | FR.31.x | FR.31-Attachments |
| Out of Scope (2011) | — | Out-of-Scope |
| Glossary Reference (2028) | — | `docs/requirements.md` entry page |

The amendment paragraphs of the FR.25 commit (FR.1.8 amendment, FR.1.17, FR.3.3 parse rule, the FR.11.6 compaction service text, FR.19.11 amendment) were already inside their areas in `requirements.md` and moved with them, unchanged.

## IDs reserved or newly allocated by this batch
| ID | Meaning | Note |
|---|---|---|
| FR.1.18–FR.1.27 | date switch, equal tabs, rows, worker count, squares, no dead space, tags scope, tree toolbar, resumable and husks, switch profile | FR.1.17 belongs to the draft |
| FR.2.6–FR.2.11 | input sources, assistant, system, user rows, selectable text, scrollbar | FR.2.6 was the number proposed in report 451 |
| FR.6.5–FR.6.8 | icon, version text, title bar, status bar | |
| FR.9.9–FR.9.11 | colours tab, recency (replaces FR.9.5), dropdown colours | |
| FR.9.12 | line spacing setting for the session output and the Focus view | 2026-11-17 |
| FR.1.28, FR.9.15, FR.9.16 | active workers badge; the closed dropdown keeps its colour on hover; badge colours | 2026-11-18 |
| FR.1.29, FR.9.17 | limits-error warning on session rows; its colour | 2026-11-18 |
| FR.11.14 | profile on the row | |
| FR.12.30–FR.12.34 | toggles, composer layout, Send later picks, pointer, catalogue refresh | |
| FR.14.13 | schedule picks | |
| FR.20.10, FR.21.25, FR.25.41 | settings through the Remote API | FR.25 ends at 25.40 |
| FR.23.20–FR.23.23 | selectable Focus text, Send answers placement, Ctrl+Enter, Closed in WPF | |
| FR.24.16–FR.24.18 | tag-area rule, Tags tab results, tag cloud font size | FR.24.16 was only a proposal in report 452, never in the docs |
| **FR.32.1–FR.32.8** | **new area** hosting and coexistence | FR.27–FR.30 reserved |
| FR.6.10 | monitor toggle in the title bar | 2026-11-18, amends FR.6.7 |
| **FR.27.1–FR.27.9** | **new area** embedded browser of the web preview windows (profile, navigation, new windows, controls, downloads, permissions, isolation, clear data, known limit) | 2026-11-18, reserved by the WPF plan |
| **FR.29.1–FR.29.13** | **new area** preview windows: monitor toggle, groups, patterns and matching, routing, group window, placement, chrome, pinned window, auto-close, monitors change, restart (windows reopen), file kinds, test seam | 2026-11-18, amends FR.23.18, FR.24.7, FR.26.3, FR.26.5, FR.26.6 |
| **FR.27.10** | typeable address in the browser bar | 2026-11-18, Architect feedback, amends FR.27.4 |
| **FR.29.14**, **FR.29.15** | file controls in the title bar; resizable edges | 2026-11-18, Architect feedback, amend FR.29.7 and FR.29.5 |
| UC/TC code PW | UC.PW.01–16, TC.PW.01–76 | no clash with the codes above |
| **FR.2.14** | readable Markdown tables (session output, preview pane and windows, Focus cards) | 2026-11-19, Architect feedback; UC.MT.01, TC.MT.01–05 (new code MT) |
| **FR.23.29** | references on expanded closed Focus items; a preview from a closed item is not tied to it | 2026-11-19, Architect feedback, amends FR.23.14, FR.23.18; UC.FC.04, TC.FC.11–13 |
| **FR.26.7** | relative paths in assistant entries are marked and open on Ctrl+click | 2026-11-19, Architect feedback, amends FR.26.5; UC.LK.07, TC.LK.26–35 |
| **FR.26.8** | HTML files are previewed rendered (static policy) with a Source toggle like markdown | 2026-11-19, Architect request, approved with option 1, Static (A31); amends FR.23.18, FR.29.5, FR.29.14, FR.29.18; UC.LK.08, TC.LK.36–54; A33 2026-11-20: Open in default app for html |
| **FR.26.9** | open a link in the system browser (Ctrl+click in Focus and on chips, Ctrl+Shift+click in the transcript, plus a right-click entry; never routed) | 2026-11-20, Architect request, approved with option 2 (A38); amends FR.26.6, FR.23.18, FR.23.30, FR.24.7, FR.29.4; UC.LK.09, TC.LK.55–67 |
| **FR.29.16** | placement with Snap (the actual rectangle) and monitor scaling | 2026-11-19, Architect feedback, amends FR.29.6, FR.29.11; TC.PW.71–76, UC.PW.04 A5 |
| UC/TC code MT | UC.MT.01, TC.MT.01–05 (Markdown tables) | no clash with the codes above |
| **FR.23.30** | file paths (absolute and relative) in Focus card titles and bodies are marked and open on Ctrl+click; `file.preview` with `itemId` (tdcp-spec 10.A11) | 2026-11-19, Architect feedback, amends FR.23.18, FR.23.25; UC.FX.03, TC.FX.23–32 |
| **FR.29.17–FR.29.26** | in-window docked previews on AvalonDock: docked mode, one panel per group and the default Preview panel, docking/tabs/floating/auto-hide, Pin and Auto-close, the `previewDock` layout per group, restart, mode changes, theme, the library, the test seam | 2026-11-19, Architect item 5, approved with six decisions; amends FR.29.1, FR.29.3, FR.29.4, FR.29.8–FR.29.11, FR.23.18, FR.27; UC.PW.17–24, TC.PW.77–103 (stage 1 built 2026-11-19, merge `6c1b968`) |
| **FR.6.11–FR.6.22** | the docked shell: the whole WPF UI as docked panels (Sessions, Recent, Tags, Session view, Focus, previews), default layout, compact chrome, the Panels menu, the chevron, Focus as a panel, composer, layout memory (`shellLayout`), Reset layout, keyboard, theme, test seam | 2026-11-19, Architect, option A, approved with seven decisions; amends FR.6.1–FR.6.3, FR.1.15, FR.1.19, FR.12.29, FR.23.12, FR.23.13, FR.23.21, FR.29.18, FR.29.19, FR.29.24; UC.DS.01–12, TC.DS.01–26 (new code DS) |
| **FR.6.23** | the Focus panel's header: the session's Delete, editable name, Running / Idle and star in the Focus panel's top row, same space as in the Session view header, 8 px bottom padding, Send answers at the right end, then a Session button; the Session command with Ctrl+1 and Focus with Ctrl+2 | 2026-11-20, Architect, approved (A34, keys A35); amends FR.6.16, FR.6.14, FR.23.21, FR.1.25, FR.9.7; UC.DS.13, TC.DS.27–40 |
| **FR.6.24** | the settings bar in the Focus panel: the Session view's `session.commandBar` slot (model, effort, profile, streaming, sound) at the bottom of Focus, one setting of one session; a Settings toggle between Send answers (n) and Session; visibility shared with the Session view's toggle (`CommandBarVisible`) | 2026-11-20, Architect, approved (A36; visibility shared, option b); amends FR.6.23, FR.12.11, FR.6.16 (note); UC.DS.14, TC.DS.41–47 |
| **FR.6.25** | back to the Session view when the shown session has no open Focus items: only right after a session switch, once the items loaded, when Focus is tabbed with and selected over the Session view; no open items = Focus badge count 0 (Decided not counted); selects the Session tab as Ctrl+1 does, no keyboard focus move, one log line; never the other way | 2026-11-20, Architect request, approved 2026-11-21 (A39); amends FR.6.16, FR.23.16; UC.DS.15, TC.DS.48–56 |
| **FR.1.33** | profile name on the closed Recent dropdown button, between the session name and the active workers badge, secondary colour, trims after the name | 2026-11-20, Architect, approved (A36); amends FR.1.28, FR.1.20; UC.RD.03, TC.RD.07–11 |
| **FR.7.13, FR.7.14** | the Code references setting (default off; new indexes skip C# symbols while off) and session suggestions for `#` (tiers, exclusions, `session "<name>" (<shortid>)`); tdcp-spec 10.A12 | 2026-11-19, Architect, approved (A4); amends FR.7.1, FR.7.3, FR.7.9, FR.7.10; UC.CR.01, TC.CR.01 |
| **FR.4.8** | the Code references checkbox on Settings > General | 2026-11-19, Architect, approved (A4); amends FR.4.4 |
| **FR.15.16-FR.15.20** | elevated runs requested by an agent: `request_elevated_run`, `cancel_elevated_run`, `list_elevated_runs`, lifecycle and records, execution and outcome turn, guidance; tdcp-spec 10.A13 | 2026-11-20, Architect, approved (A7, A8); amends FR.15.1, FR.15.3, FR.15.11, FR.15.12, FR.15.14; UC.ER.01, TC.ER.01 |
| **FR.15.21-FR.15.23** | orchestration context diet: `detail` = `brief` caps each result at 2,000 characters and files the full text under `.tessyn-results/` (P1), a 12,000-character budget on a merged Mailbox Delivery that files its oldest blocks (P2), the "results were filed" footer and the tail-first `read_session` description (P3) | 2026-12-03, Architect decision A12 (P1-P3 approved, P4 rejected); draft, awaiting review; amends FR.15.1, FR.15.3, FR.15.7, FR.15.8, FR.15.12 |
| **FR.12.38–FR.12.40, FR.15.25** | Stop ends everything a session has in flight: the running turn, the streaming process, every queued turn of any source, and the worker subtree; hold after Stop for deliveries and schedules; the queue strip with Remove and Send now; `stop_session` is Stop | 2026-12-19, ISSUE.018, decisions A1 and A2 (session 0d916d02); accepted 2026-12-19 (A2); amends FR.12.15, FR.12.29, FR.14.9, FR.14.10, FR.14.12, FR.15.1, FR.15.3, FR.15.8, FR.15.12, FR.15.19, FR.19.5, FR.23, FR.25 (Stop), FR.36.1 |
| **FR.23.31, FR.23.32** | the elevated-run Focus item (Ask with an action, mirrored to the top-level supervisor) and its WPF card | 2026-11-20, Architect, approved (A8); amends FR.23.1, FR.23.2, FR.23.6, FR.23.9, FR.23.14, FR.23.15, FR.23.25, FR.23.30 |
| **FR.23.33–FR.23.40** | questionnaires on a Focus item (yes/no, single, multi, text; up to 20 questions with recommended answers pre-filled) | 2026-11-22, Architect request; draft, awaiting review; amends FR.23.4, FR.23.5, FR.23.8, FR.23.9, FR.23.10, FR.23.11, FR.23.14, FR.23.15, FR.23.19, FR.23.24 |
| **FR.23.41–FR.23.43** | approved elevated runs leave the asks: in progress, not counted, a Running group at the top of Focus | 2026-11-23, Architect decision A4; draft, awaiting review; amends FR.23.11, FR.23.13, FR.23.14, FR.23.17, FR.23.21, FR.23.23, FR.23.31, FR.23.32 |
| **FR.32.16** | WPF starts approved elevated runs (`runas`), `IElevatedRunLauncher` and the test switch `--elevated-launcher=fake:<mode>` | 2026-11-20, Architect, approved (A8); amends FR.32.10, FR.32.11, NR.6 |
| **FR.33.1–FR.33.20** | **new area** session engines: the engine of a session, GPT models in the catalog, efforts per model, engine changes, ChatGPT (Codex) profiles, the app-server host, threads, turns, MCP per thread, plan usage, event mapping, compaction, errors, GPT tiers, orchestration, instructions, settings, out of scope, testability, the spike; tdcp-spec 10.A14 | 2026-11-22, Architect decision A1 (native app-server engine), approved (A2, D1–D7 as proposed); amends FR.1.29, FR.3.4, FR.5, FR.11.6, FR.11.8, FR.11.11, FR.11.13, FR.12.3, FR.12.6–12.10, FR.12.12, FR.12.16, FR.12.28, FR.12.35, FR.15.1, FR.15.11, FR.15.14, FR.15.15, FR.16, FR.17, FR.18, FR.19, FR.20.2, FR.4.4; UC.CX.01–06, TC.CX.01–45 (new code CX) |
| **FR.34.1–FR.34.27** | **new area** API models: a route inside the claude engine, the model definition, endpoint type from the URL, the key store, the Remote API, the Settings tab and its Save, Test, catalog, route resolver, CLI environment, profile folder, streaming route change, the gateway, pass-through, translation, no cost for API turns, status bar label, context window, tiers, the Tools popup, orchestration, failure rules, Claude Assist, Tessyn Web, secrets, testability (drafted 2026-12-01). **FR.34.28–FR.34.33** provider usage (2026-12-02). **FR.34.34–FR.34.35** a shortened retry after a provider 400, and the large-tool-set warning (2026-12-03) | |
| **FR.16.7–FR.16.17** | orchestration across model domains: model domains, the reach table, where reach is checked, the caller's model, a model required for every worker, local models must be available, refusals and their order, `list_models`, guidance to stay with your own provider, the Settings > General > Orchestration grid and its wire, testability (tdcp-spec 10.A14 `settings.general`) | 2026-12-03, Architect decisions A1 (Q1–Q12), supervisor's calls S1–S7 (Focus A2, closed without objection); draft, awaiting review; amends FR.15.1, FR.15.8, FR.15.10, FR.15.11, FR.16.2, FR.16.4, FR.33.14–FR.33.17, FR.34.22, FR.12.13, FR.4.4; UC.DOM.01, TC.DOM.01 (new code DOM) |
| **FR.36.1–FR.36.10** | **new area** interrupted turns: the turn journal, what a record holds, recovery at daemon start (orphans, reason, decisions, SYSTEM line, order), the resume prompts, results of resumed workers, streaming sessions, Settings > General > After a restart and its wire, the **Resumed** label, logging, testability (tdcp-spec 10.A17) | 2026-12-03, Architect decisions A11 (Q1–Q10), supervisor's calls S1–S7; draft, awaiting review; amends FR.14.7, FR.14.8, FR.15.3, FR.15.12, FR.15.18, FR.16.10, FR.19.6, FR.19.13, FR.32.7, FR.33.6, FR.33.8, FR.2.6, FR.4.4, FR.4.7, FR.11.7; UC.RCV.01, TC.RCV.01 (new code RCV) |
| **FR.14.15–FR.14.19** | no schedule or delivery is lost silently: repeating schedules carry on past 100 runs with a Focus ask, failed runs are retried for 7 days and reported once, schedules of a deleted session, `list_schedules` shows health | 2027-01-01, ISSUE.022, Architect, approved (A1); amends FR.14.4, FR.14.6, FR.14.13, FR.15.3, FR.15.5, FR.15.12, FR.15.19, FR.36.3; UC.SCH.01–04, TC.SCH.01–22 (new code SCH) |
| **FR.38.01–FR.38.13, FR.38.20–FR.38.24, FR.38.30–FR.38.34, FR.38.40–FR.38.43** | **new area** Tessyn Web with accounts: registration, confirmation, approval, administration, password reset, limits, relay separation and per-account limits, link token, site pages, address, mail, accounts file | 2026-12-30, Architect request; approved 2027-01-01; amends FR.25.01–FR.25.08, FR.25.28, FR.25.29, FR.25.31, FR.25.32, FR.25.35, FR.25.37–FR.25.39; UC.WA.01, TC.WA.01 (new code WA) |
| NR.8–NR.9 | secrets in the API-model path, gateway overhead | |
| NR.6, NR.7 | E2E running, stretching rule | |
| UC/TC codes | LP, TR, IN, CL, SH, TA, FC, HS | no clash with 15, 21, DL, FD, FV, IC, LC, RT, TG, WEB |

## Superseded
| ID | Status | By |
|---|---|---|
| FR.9.5 (three recency tiers 15/30/60 min) | **Superseded**; the ID stays with a pointer | FR.9.10 |
| FR.9.2 colour list (12 colours), FR.9.3 "palette dropped" sentence | **Amended / withdrawn** | FR.9.9 |
| FR.24.16 of report 452 (mini/full, persisted) | **Never entered; superseded before entry** | FR.24.16 (new rule) |
| FR.23.14 item 1 (Send answers in the list) | **Moved** | FR.23.21 |
| FR.23.14 "Not built yet" sentence for Closed and Decisions in WPF | **Obsolete** | FR.23.23 |
| FR.2.3.4 "You" label | **Amended** | FR.2.9 |
