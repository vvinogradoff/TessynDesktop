# TC.DS.01 — Docked Shell

Related requirements: FR.6.11–FR.6.25, FR.29.19, FR.23.12, FR.23.13, FR.12.29. Use cases: [UC.DS.01](/docs/usecases/UC.DS.01-Docked-Shell.md). Status: draft, not built.

**Legend.** AUTOMATED = unit / STA view test; E2E = WPF end-to-end through the test hook (NR.6, FR.6.22); MANUAL = done by hand (mouse drags of tabs, the look).

| TC | Title | Kind | UC | FR |
|---|---|---|---|---|
| TC.DS.01 | First start: left pane Sessions/Recent/Tags (Sessions selected, 320 px), Session view alone in the centre with no tab row, Focus in the right pane at 35 % | E2E | UC.DS.01 | FR.6.11, FR.6.12 |
| TC.DS.02 | No panel has a caption bar; a single-panel pane shows one tab | MANUAL | UC.DS.01 | FR.6.13 |
| TC.DS.03 | Hook: dock Recent to the bottom, stack Tags on it as a tab; the state report matches (side, pane, tab index) | E2E | UC.DS.02 | FR.6.13 |
| TC.DS.04 | Drag a tab to another side, onto another pane's tab row, out to float; the drop guides appear | MANUAL | UC.DS.02 | FR.6.13 |
| TC.DS.05 | Right-click on a tab: Float, Dock, Auto-hide, Close; Close and Float are absent for the Session view | MANUAL | UC.DS.02 | FR.6.13, FR.6.14 |
| TC.DS.06 | The Session view cannot be closed or floated (hook calls are refused, state unchanged); it can be tabbed | E2E | UC.DS.02 | FR.6.14 |
| TC.DS.07 | Hook: float Focus; it is owned by the main window, not in the taskbar, never activated; the transcript widens; Send answers still works | E2E | UC.DS.03 | FR.6.14, FR.6.22 |
| TC.DS.08 | Drag Focus to the second monitor; it minimizes with the main window; hidden while the screensaver covers the window | MANUAL | UC.DS.03 | FR.6.14 |
| TC.DS.09 | A floating panel's monitor is removed (`--test-monitors`): it is clamped and the forced move is not saved | AUTOMATED (unit tests of the placement rules), MANUAL (a real monitor removal: under `--test-window` a floating rectangle is neither saved nor kept on screen, so the hook has nothing to clamp) | UC.DS.03 | FR.6.18, FR.29.16 |
| TC.DS.10 | Chevron: auto-hides the pane holding Sessions, icon flips, a second click restores it; state remembered after a restart; disabled while Sessions is closed or floating | E2E | UC.DS.04 | FR.6.15, FR.6.18 |
| TC.DS.11 | Slide-out of the auto-hidden left pane closes on Esc, on its edge tab and on its collapse button; it is drawn above a WebView2 | MANUAL | UC.DS.04 | FR.6.13 |
| TC.DS.12 | Hook: close Sessions; the Panels group shows it unchecked; picking it shows it at its last place; picking an open panel brings it forward | E2E | UC.DS.05 | FR.6.14 |
| TC.DS.13 | The Focus button with the badge shows a closed Focus panel, slides out an auto-hidden one, selects a tabbed one; the badge on the button and the Focus tab shows count and colour while the count is > 0 | E2E | UC.DS.06 | FR.6.16, FR.23.13 |
| TC.DS.14 | Hook: tab Focus into the session area: a tab row appears, Focus fills the area; move it back: the tab row disappears | E2E | UC.DS.06 | FR.6.16, FR.29.19 |
| TC.DS.15 | Focus content unchanged in the panel: cards, reply boxes, Send answers (n) at the top, Ctrl+Enter, Closed and Decisions, drafts; follows the session shown | E2E | UC.DS.06 | FR.6.16, FR.23.21, FR.23.22 |
| TC.DS.16 | Composer belongs to the Session view: text, collapse state and height survive every panel move | E2E | UC.DS.06 | FR.6.17, FR.12.36 |
| TC.DS.17 | Restart with a `shellLayout` in the test data root restores panes, sides, sizes, tab order, selected tabs, auto-hide, floating rectangles and closed panels; a layout saved 500 ms after the last change | E2E | UC.DS.07 | FR.6.18 |
| TC.DS.18 | An unreadable or newer-version `shellLayout` is ignored: the default layout shows and the log names the reason; an unknown panel id is skipped | AUTOMATED | UC.DS.07 | FR.6.18 |
| TC.DS.19 | Reset layout asks first; confirming restores the defaults and keeps the session, the composer text and open preview panels; cancelling changes nothing | E2E | UC.DS.08 | FR.6.19 |
| TC.DS.20 | Update from the old settings: tree width 400 px becomes the left pane width; a collapsed tree becomes an auto-hidden left pane; the old values are kept | AUTOMATED, E2E (the collapsed case) | UC.DS.09 | FR.6.18 |
| TC.DS.21 | A shell shortcut works with the focus in the composer, the Sessions search box, a Focus reply box and a floating panel | MANUAL (real key presses and focus; the hook cannot send keys) | UC.DS.10 | FR.6.20 |
| TC.DS.22 | Docking, floating, closing and auto-hiding a panel while the composer has the focus leave the focus in the composer; a click into the panel moves it | MANUAL (real key presses and focus; the hook cannot send keys) | UC.DS.10 | FR.6.20 |
| TC.DS.23 | Day/night recolours tabs, borders, splitters, edge tabs, the slide-out and floating frames at once; no WebView2 reloads | E2E (no reload, `WpfDockingThemeE2ETests`) + MANUAL (the colours) | UC.DS.11 | FR.6.21 |
| TC.DS.24 | Theme brushes: the docking resources resolve to Tessyn's tokens in both themes and change on a theme switch (resource check) | AUTOMATED | UC.DS.11 | FR.6.21 |
| TC.DS.25 | Under `--test-window` nothing is read from or saved to the user's data; the hook's state report covers every panel | E2E | UC.DS.12 | FR.6.22 |
| TC.DS.26 | A preview panel opens the first time as a tab in the pane holding Focus; with Focus closed or floating, docked right at 40 % | E2E | UC.DS.01 | FR.6.12, FR.29.18, FR.29.21 |
| TC.DS.27 | Focus header shows Delete, name, Running / Idle, star and Send answers (n) at its right end, bound to the session of the Session view; not Back, tag chips, profile switch, Send later, Focus button, MD/JSONL, search | E2E | UC.DS.13 | FR.6.23.1 |
| TC.DS.28 | Double-click the name in Focus: Enter renames; the Session view header and the tree show the new name; no text box opens in the Session view header | AUTOMATED (view) + MANUAL (the double-click) | UC.DS.13 | FR.6.23.1, FR.6.23.2 |
| TC.DS.29 | Esc, leaving the box, an empty or an unchanged name in the Focus rename box change nothing; a refusal shows a notice | AUTOMATED | UC.DS.13 | FR.6.23.1 |
| TC.DS.30 | Delete in Focus asks first; Cancel keeps the session; confirming removes it, like the Session view header | E2E | UC.DS.13 | FR.6.23.1, FR.6.23.2 |
| TC.DS.31 | The star in Focus toggles the same favourite flag as the Session view's star and the tree's; all three agree after each click | E2E | UC.DS.13 | FR.6.23.1, FR.6.23.2 |
| TC.DS.32 | Running / Idle in Focus follows a turn (Running while it runs, Idle after), same as the Session view | AUTOMATED (binding) | UC.DS.13 | FR.6.23.1 |
| TC.DS.33 | No session shown: Delete, name, Running / Idle and star are hidden; Send answers (n) unchanged | AUTOMATED | UC.DS.13 | FR.6.23.5 |
| TC.DS.34 | Row height, margins (16,10,16,8), name font size and control sizes equal the Session view header's first row (view test comparing both) | AUTOMATED | UC.DS.13 | FR.6.23.3 |
| TC.DS.35 | The header row has an 8 px bottom padding above the first card or the error line | AUTOMATED | UC.DS.13 | FR.6.23.4 |
| TC.DS.36 | Send answers (n) in the header: enabling rule and Ctrl+Enter unchanged | AUTOMATED | UC.DS.13 | FR.6.23.1, FR.23.21, FR.23.22 |
| TC.DS.37 | The header works with Focus floating, tabbed beside or over the Session view, and in the auto-hide slide-out; it takes the keyboard focus only by a click | E2E (tabbed over the Session view) + MANUAL (floating, slide-out, keyboard focus) | UC.DS.13 | FR.6.23.6, FR.6.20 |
| TC.DS.38 | A narrow panel trims the name with an ellipsis and keeps the buttons in place; the two rows line up when Focus is docked beside the Session view (look) | MANUAL | UC.DS.13 | FR.6.23.3 |
| TC.DS.39 | The Session button sits right of Send answers (n); with Focus tabbed over the session area a click selects the Session view's tab; with Focus floating it leaves the Session view shown; it never takes the keyboard focus | E2E | UC.DS.13 | FR.6.23.7 |
| TC.DS.40 | Ctrl+1 brings the Session view forward and Ctrl+2 the Focus panel, from the composer, the Sessions panel and a floating Focus; Settings → Keyboard shortcuts lists Session and Focus with these defaults, and a changed key works and shows in the buttons' tooltips | AUTOMATED (commands, defaults, tooltips) + MANUAL (real key presses) | UC.DS.13 | FR.6.23.8 |
| TC.DS.41 | The Focus panel shows the settings bar at its bottom: the same controls as the Session view's bar (model, effort, profile, streaming, sound), in the same order; a control contributed to `session.commandBar` appears in both | AUTOMATED (slot contents) + E2E | UC.DS.14 | FR.6.24.1 |
| TC.DS.42 | A pick in one bar (model, effort, profile, a toggle) shows in the other bar at once, and Send answers / a Focus reply then use it | E2E | UC.DS.14 | FR.6.24.2, FR.6.16 |
| TC.DS.43 | The Settings toggle sits between Send answers (n) and Session, has the composer's gear, tooltip and automation name "Settings", and shows or hides both bars (shared flag); it is shown also with no session | E2E | UC.DS.14 | FR.6.24.3, FR.6.24.5 |
| TC.DS.44 | One shared flag (`CommandBarVisible`): toggling in Focus hides or shows both bars, and toggling the composer's gear does the same; both toggles always show the same checked state; the state survives a restart; no new setting is written | E2E | UC.DS.14 | FR.6.24.4 |
| TC.DS.45 | No session shown: the bar is shown as the Session view's bar is without a session | E2E | UC.DS.14 | FR.6.24.5 |
| TC.DS.46 | The bar works with Focus floating, tabbed beside or over the Session view and in the slide-out; neither the toggle nor the panel takes the keyboard focus except by a click | E2E | UC.DS.14 | FR.6.24.6, FR.6.20 |
| TC.DS.47 | A narrow panel wraps the bar's controls; the cards area stretches and scrolls above it; the header buttons keep their places (look) | MANUAL | UC.DS.14 | FR.6.24.7 |
| TC.DS.48 | Focus tabbed with the Session view and selected; switching to a session with 0 open items (loaded) selects the Session view's tab | E2E | UC.DS.15 | FR.6.25.1, FR.6.25.2, FR.6.25.4 |
| TC.DS.49 | Same setup; the new session has open items: Focus stays selected and shows them | E2E | UC.DS.15 | FR.6.25.1, FR.6.25.5 |
| TC.DS.50 | Focus as a side panel, floating or auto-hidden: switching to a session with 0 open items changes nothing | E2E | UC.DS.15 | FR.6.25.2 |
| TC.DS.51 | The last open item is answered, dismissed or closed while reading Focus: no switch; later item changes do not switch | AUTOMATED | UC.DS.15 | FR.6.25.1 |
| TC.DS.52 | Items of the new session are still loading: no switch until loaded, then the switch happens; a failed load never switches | AUTOMATED | UC.DS.15 | FR.6.25.1 |
| TC.DS.53 | The keyboard focus is the same control before and after the automatic switch; exactly one log line with the reason is written | E2E | UC.DS.15 | FR.6.25.4, FR.6.20 |
| TC.DS.54 | *(Amended 2026-11-25, FR.6.25.5 to 6.25.9)* Session view's tab selected: opening a session with open items now selects Focus once, one log line; switching to a session without items does not; items arriving later never switch | E2E | UC.DS.15, UC.DS.16 | FR.6.25.5, FR.6.25.6 |
| TC.DS.55 | Badge rule: a session whose only open items are Decided (badge 0) switches; closed items only also switches; one open Ask does not | AUTOMATED | UC.DS.15 | FR.6.25.3, FR.23.13 |
| TC.DS.56 | Every route of switching counts: tree, Recent, Tags, the Recent drop-down and a session reference each trigger the check | AUTOMATED | UC.DS.15 | FR.6.25.1 |
| TC.DS.57 | A session opened by a click in the tree puts the keyboard focus in the input box once it loaded; in a window that is not active (the `--test-window` instance) the input box gets the logical focus of its focus scope instead, which WPF turns into keyboard focus on activation (log `input box focus on open (logical, window inactive)`) | E2E | UC.DS.16 | FR.6.20 |
| TC.DS.58 | Every user route requests the input focus: tree click or key selection, Recent tab, Recent drop-down, Tags tab, a session created from the tree | AUTOMATED | UC.DS.16 | FR.6.20 |
| TC.DS.59 | No input focus for a session an agent created in the background, nor for a jump to an entry or Back, nor for the same session reopened | AUTOMATED | UC.DS.16 | FR.6.20 |
| TC.DS.60 | No input focus while the input area is collapsed or hidden | AUTOMATED | UC.DS.16 | FR.6.20, FR.12.29 |
| TC.DS.61 | Start-up restore: no input focus unless the window is active; no switch to Focus | AUTOMATED | UC.DS.16 | FR.6.20, FR.6.25.6 |
| TC.DS.62 | A dialog or the Recent popup still open: the input focus waits until it closes | AUTOMATED | UC.DS.16 | FR.6.20 |
| TC.DS.63 | A session with an open Ask/Critical/Todo/Alert and Focus tabbed with the Session view: Focus comes forward once the items loaded, one log line, no input focus | E2E | UC.DS.16 | FR.6.25.6, FR.6.25.8 |
| TC.DS.64 | Each counted kind (critical, ask, todo, alert) triggers the switch; decided only, running only and closed only do not, and the input box takes the focus | AUTOMATED | UC.DS.16 | FR.6.25.6, FR.23.13 |
| TC.DS.65 | Items arriving after the load, an answer or a refresh never switch the view | AUTOMATED | UC.DS.16 | FR.6.25.1, FR.6.25.6 |
| TC.DS.66 | Focus docked beside the Session view, floating, auto-hidden or closed: no switch to Focus; the input box takes the focus | AUTOMATED | UC.DS.16 | FR.6.25.7 |
| TC.DS.67 | Session with only decided items: stays on the Session view and the input box has the focus | E2E | UC.DS.16 | FR.6.25.6, FR.6.20 |
| TC.DS.68 | While the items load nothing happens, then the switch happens once; a failed load never switches; a stale session never switches | AUTOMATED | UC.DS.16 | FR.6.25.6 |
| TC.DS.69 | The Focus tab selected and the session has no open item: Session view comes forward (FR.6.25.4) and the input box takes the focus | AUTOMATED | UC.DS.16 | FR.6.25.9 |
| TC.DS.70 | Jump to an entry or Back never switches to Focus | AUTOMATED | UC.DS.16 | FR.6.25.6 |
| TC.DS.71 | Focus not selected, Session tab selected, items open: the switch selects Focus once, a second open of another session with items re-checks | AUTOMATED | UC.DS.16 | FR.6.25.6 |
| TC.DS.72 | A session created from the tree takes the input focus after the dialog closed | AUTOMATED | UC.DS.16 | FR.6.20 |
| TC.DS.73 | Reopening the shown session is not an open: nothing is requested | AUTOMATED | UC.DS.16 | FR.6.25.6 |
| TC.DS.74 | The injected guidance, the `post_attention` description and schema tell agents to give paths relative to the working directory or absolute, never a bare name | AUTOMATED | UC.DS.17 | FR.23.4, FR.23.10 |
| TC.DS.75 | The `cmx-orchestration` skill (Claude and Codex) tells workers to return paths relative to the working directory or absolute | AUTOMATED | UC.DS.17 | FR.23.10 |
| TC.DS.76 | The wording agrees with what the client marks (a relative path needs a separator, a bare name only in backticks) | AUTOMATED | UC.DS.17 | FR.26.7 |
| TC.DS.77 | Arming rule: armed only with the setting on, a guarded input (composer, Focus reply box, questionnaire text answer) focused and a Tessyn window in front; disarms on a focus move to another control, minimise, screensaver, setting off; an unexplained takeover keeps it armed | AUTOMATED (guard state machine with fake focus/foreground events) | UC.DS.18 | FR.6.26.1, FR.6.26.2 |
| TC.DS.78 | Arming calls the lock and disarming the unlock, exactly once each; re-arming after the focus comes back locks again | AUTOMATED (fake native layer) | UC.DS.18 | FR.6.26.3 |
| TC.DS.79 | A foreground change to a foreign window with no user input in the last 1 000 ms is taken back; a change 1 001 ms after a click is taken back, 999 ms after is not | AUTOMATED (fake clock) | UC.DS.18, UC.DS.19 | FR.6.26.4, FR.6.26.5 |
| TC.DS.80 | User switches: a click, pen or touch tap outside Tessyn, Alt, Win, Ctrl+Esc and a Tessyn "open outside" action each make the change the user's and disarm; a click inside Tessyn does not count; injected input does not count | AUTOMATED | UC.DS.19 | FR.6.26.5 |
| TC.DS.81 | Tessyn's own windows (floating panel, preview window, dialog, popup) and processes (daemon host, a process it started) are never taken back from | AUTOMATED | UC.DS.18 | FR.6.26.4 |
| TC.DS.82 | After a take-back the same input has the keyboard focus with the same caret position and selection | AUTOMATED (view) + MANUAL | UC.DS.18 | FR.6.26.4 |
| TC.DS.83 | Held keys: keys pressed while a foreign window is in front after an unexplained change are held and replayed in order after the take-back; keys of a user switch are never held; after 500 ms without a take-back they are released to the window in front and logged | AUTOMATED (fake hook events and clock) | UC.DS.18 | FR.6.26.6 |
| TC.DS.84 | Limits: an elevated foreign window is not fought (log, disarm); 3 takeovers by the same window within 5 s stop the fight for 60 s (log), a fourth window is still taken back | AUTOMATED | UC.DS.18 | FR.6.26.7 |
| TC.DS.85 | Settings: both toggles default on, the second disabled while the first is off, both survive a restart and apply at once (first off: no hook installed) | E2E (toggles and persistence) + AUTOMATED (hooks) | UC.DS.20 | FR.6.26.8, FR.6.26.10 |
| TC.DS.86 | One log line per blocked takeover with process name, window title, outcome, time and held-key count; nothing is shown in the window | AUTOMATED | UC.DS.18 | FR.6.26.9 |
| TC.DS.87 | Hooks are installed only while armed and removed on disarming | AUTOMATED (fake native layer) | UC.DS.20 | FR.6.26.10 |
| TC.DS.88 | Real takeover: type in the composer while `tools\focus-thief.ps1` brings a Notepad window to the front after 3 s (plain `SetForegroundWindow`, then `AttachThreadInput`, then an injected Alt): the composer keeps every typed character, Notepad gets none; the same with a Focus reply box and with Focus floating | MANUAL (needs a real active window; `--test-window` never arms) | UC.DS.18 | FR.6.26.3, FR.6.26.4, FR.6.26.6 |
| TC.DS.89 | Real switches: click Notepad, Alt+Tab, Win+number, a toast click, a touch tap, Ctrl+click a link in Tessyn: each switch happens and is not taken back | MANUAL | UC.DS.19 | FR.6.26.5 |
| TC.DS.90 | An elevated window (an admin PowerShell started by the thief script) comes up: Tessyn does not fight it and logs | MANUAL | UC.DS.18 | FR.6.26.7 |

## FR → TC coverage
| FR | Test cases |
|---|---|
| FR.6.11 | TC.DS.01 |
| FR.6.12 | TC.DS.01, 26 |
| FR.6.13 | TC.DS.02–05, 11 |
| FR.6.14 | TC.DS.05–08, 12 |
| FR.6.15 | TC.DS.10 |
| FR.6.16 | TC.DS.13–15 |
| FR.6.17 | TC.DS.16 |
| FR.6.18 | TC.DS.09, 10, 17, 18, 20 |
| FR.6.19 | TC.DS.19 |
| FR.6.20 | TC.DS.21, 22 |
| FR.6.21 | TC.DS.23, 24 |
| FR.6.22 | TC.DS.07, 25 |
| FR.6.23 | TC.DS.27–40 |
| FR.6.24 | TC.DS.41–47 |
| FR.6.25 | TC.DS.48–56, 57–73 |
| FR.6.20 (open focus) | TC.DS.57–66 |
| FR.23.4, FR.23.10 (paths) | TC.DS.74–76 |
| FR.6.26 (focus guard) | TC.DS.77–90 |
