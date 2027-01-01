# TessynDesktop — TODO

## Phase 1 — Shell & Tree ✓ DONE

### P1.1 Solution scaffold ✓
- [DONE] `ClaudeMaximus.sln` + project structure under `code/`
- [DONE] Avalonia MVVM app project (net9.0, ReactiveUI)
- [DONE] xUnit test project
- [DONE] NuGet packages + `NuGet.config` scoped to nuget.org

### P1.2 Configuration & persistence (FR.4) ✓
- [DONE] `AppSettingsModel`, tree node models, `WindowStateModel`
- [DONE] `IAppSettingsService` / `AppSettingsService` — atomic JSON load/save
- [DONE] Unit tests: load/save round-trip, atomic write

### P1.3 Session tree UI (FR.1) ✓
- [DONE] `SessionTreeViewModel` — Add/Rename/Delete for all node types
- [DONE] `DirectoryNodeViewModel`, `GroupNodeViewModel`, `SessionNodeViewModel`
- [DONE] Tree panel with search box bound to `SearchText`
- [DONE] Add Directory (folder picker), Add Group, Add Session (via context menus + InputDialog)
- [DONE] Rename Group / Session
- [DONE] Delete rules enforced (session: file must be gone; node: must be empty)
- [DONE] Running session indicator (`IsRunning` on `SessionNodeViewModel`)
- [DONE] git-root label resolution for Directory nodes (trailing separator bug fixed)
- [DONE] `x:CompileBindings="False"` on tree DataTemplates (Avalonia compiled binding gotcha)
- [DONE] Unit tests: git-root label logic incl. trailing separator case

### P1.4 Application shell (FR.6) ✓
- [DONE] Two-panel `MainWindow` with resizable splitter
- [DONE] Window state persisted/restored via `AppSettingsService`
- [DONE] Settings window (session root dir + claude path)
- [DONE] Empty right-panel placeholder

---

## Phase 2 — Session Storage & Display ✓ DONE

### P2.1 Session file service ✓
- [DONE] `ISessionFileService` / `SessionFileService`
- [DONE] File naming: `YYYY-MM-dd-HHmm-xxxxxx.txt`
- [DONE] Append USER / ASSISTANT / SYSTEM entries (immediate flush)
- [DONE] Append `[COMPACTION]` separator
- [DONE] Read and parse all entries
- [DONE] Unit tests: create, append, compaction, round-trip, multi-line

### P2.2 Session view ✓
- [DONE] `SessionViewModel` — loads file, observable `Messages` list
- [DONE] `MessageEntryViewModel` with role booleans
- [DONE] `SessionView` — per-role visual styles (user/assistant/system/compaction)
- [DONE] Compaction separator displayed inline; full history preserved above
- [DONE] Multi-line input, Ctrl+Enter send, Send button
- [DONE] Busy state disables input; "Claude is thinking…" indicator
- [DONE] Auto-scroll to bottom on new messages
- [DONE] Session name header

### P2.3 Search (FR.1.9) ✓
- [DONE] `ISessionSearchService` + `SessionSearchService` — linear scan over session `.txt` files
- [DONE] Wire `SessionTreeViewModel.SearchText` changes to filter tree (300ms debounce, async file scan)
- [DONE] Sessions not matching query hidden; ancestor nodes of matches expanded
- [DONE] `IsVisible` property on all node ViewModels, bound via `ReflectionBinding` on `TreeViewItem` style
- [ ] Unit tests: match / no-match / ancestor expansion

### P2.4 UI polish
- [DONE] Date shown above time on user and assistant message bubbles (`FormattedDate` property)
- [DONE] Last user prompt date/time shown on session tree nodes (small grey text, bottom-right)

### P2.5 Tree search: project scope + searching indicator (FR.1.9, FR.1.10, FR.1.11)
- [DONE] `IClaudeSessionIndexService.SearchMatchingSessionIdsAsync` / `IDaemonClient` / `InProcDaemonClient` / `WireDaemonClient` take an optional `projectSlug` to scope the membership query to one project
- [DONE] `SessionTreeViewModel.IsScopedToProject` (default ON when a session is selected) + `IsProjectScopeEnabled` (off/disabled with no session selected); toggling, or switching the selected session while enabled, re-runs the active search
- [DONE] `SessionTreeViewModel.IsSearching` set while a query runs against the index; cleared on completion, cancellation (superseded by a newer search), or when the query is cleared
- [DONE] `SessionTreeView.axaml` — folder-icon `ToggleButton` next to the search box; animated spinner glyph inside the search box's `InnerRightContent`, bound to `IsSearching`
- [DONE] Core/Tests: `ClaudeSessionIndexServiceTests` project-scoped matching-ids test; `InProcDaemonClientTests` passthrough tests for the new `projectSlug` parameter


### P2.6 Tree search: speed, relevance ordering, live indexing (FR.1.9, FR.1.11–FR.1.13, FR.13.15, ISSUE.015)
- [DONE] Package A (Core): safe FTS5 query building; `SearchSessionScoresAsync`; `IndexSessionAsync` + serialized index writes; fallback matches message bodies only, `FileShare.ReadWrite`, skips unreadable files; tests
- [DONE] Package B (Core): `SessionIndexUpdater` — `TurnCompleted` → debounced single-session reindex; `SessionIndexed` event; tests
- [DONE] Package C (UI): relevance ordering (view-only, restore on clear); sub-session matching; move/drag disabled while searching; `IsSearching` always reset; re-run search on `SessionIndexed`
- [DONE] Exact Search toggle (FR.1.14): `IsExactSearch` hides loose-only matches; auto-on for `https://` and queries under 8 chars (`Constants.TreeSearch`); unchecking holds until the text changes
- [ ] Manual UI pass of the ISSUE.015 checklist after the next app restart (email/path queries, ordering, restore on clear, sub-session match, moves blocked, spinner clears, live refresh)
---

## Phase 3 — Claude Code Process Integration ✓ DONE

### P3.1 Process management ✓
- [DONE] `IClaudeProcessManager` / `ClaudeProcessManager`
- [DONE] Spawn `claude --output-format stream-json [--resume <id>]` per message
- [DONE] Pipe user input via stdin (EOF triggers processing)
- [DONE] Parse `assistant` / `system` / `result` stream-json events
- [DONE] Capture `session_id` from result → store in `appsettings.json` → used for `--resume`
- [DONE] Process launch errors surface as SYSTEM messages

### P3.2 Wired to session view & storage ✓
- [DONE] Send → file append → `Messages` list update → auto-scroll
- [DONE] Compaction event → file separator + inline UI separator
- [DONE] `IsRunning` flag on `SessionNodeViewModel` set while process is active
- [ ] Integration tests with mock process (fake stdout stream) — deferred

---

## Phase 4 — Code Reference Autocomplete (FR.7)

### P4.1 Background Code Indexer (FR.7.1, FR.7.9, FR.7.10, FR.7.11) ✓
- [DONE] `CodeSymbolKind` enum, `CodeSymbolModel`, `IndexedFileModel` models
- [DONE] `ICodeIndexService` / `CodeIndexService` — singleton, per-directory indexes, reference-counted
- [DONE] `CodeIndex` — background scan, Roslyn syntax-only parsing, FileSystemWatcher, debounced reindex
- [DONE] Constants for debounce, max suggestions, triggers, extensions, excluded dirs
- [DONE] DI registration + Roslyn NuGet package

### P4.2 Trigger Detection (FR.7.2, FR.7.3, FR.7.4) ✓
- [DONE] `AutocompleteMode` enum, `AutocompleteTriggerModel`
- [DONE] `AutocompleteTriggerParser` — scans backward from caret for `#` / `##` triggers

### P4.3 Autocomplete ViewModel (FR.7.4, FR.7.5, FR.7.6, FR.7.7) ✓
- [DONE] `AutocompleteSuggestionModel`
- [DONE] `AutocompleteViewModel` — suggestions collection, selection, accept/dismiss
- [DONE] 4-tier search: case-sensitive starts-with, case-insensitive starts-with, case-sensitive contains, case-insensitive contains
- [DONE] Wired into `SessionViewModel` + `MainWindowViewModel`

### P4.4 Autocomplete UI (FR.7.5, FR.7.6, FR.7.8) ✓
- [DONE] `AutocompletePopup.axaml` + `.cs` — ListBox with symbol icon, display text, secondary text
- [DONE] `SymbolKindConverter` + `SymbolKindColorConverter` (VS Code-style colors)
- [DONE] Popup in `SessionView.axaml` positioned above InputBox
- [DONE] Keyboard handling in `SessionView.axaml.cs` — Up/Down/Tab/Enter/Escape
- [DONE] Trigger detection on text/caret change
- [DONE] Insertion removes `#`/`##` trigger and inserts FQN (symbols) or relative path (files)
- [ ] Unit tests for `AutocompleteTriggerParser`
- [ ] Unit tests for `CodeIndexService` tiered search

### P4.5 Filesystem Path Autocomplete (FR.7.12) ✓
- [DONE] `AutocompleteMode.Path` enum value
- [DONE] `AutocompleteTriggerParser` detects drive letter patterns (C:\, D:\, etc.)
- [DONE] `AutocompleteViewModel.PopulatePathSuggestions` — lists dirs first, then files, filtered by partial name
- [DONE] Accepting a directory appends `\` for continued drilling; accepting a file inserts full path

---

## Phase 5 — State Persistence & UI Polish

### P5.1 Session State Persistence
- [DONE] Persist active session selection (`ActiveSessionFileName` in appsettings.json)
- [DONE] Persist tree expand/collapse state (`IsExpanded` on DirectoryNodeModel/GroupNodeModel)
- [DONE] Persist scroll position per session (`ScrollOffset` on SessionNodeModel)

### P5.2 Title Bar Redesign
- [DONE] Replace File menu with hamburger icon (settings flyout menu)
- [DONE] Add chevron left/right to toggle tree panel auto-hide
- [DONE] Add day/night theme toggle icon (sun/moon)
- [DONE] Tree panel collapse state persisted in `IsTreePanelCollapsed`

### P5.3 Theme & Color Customization
- [DONE] Wire `ThemeApplicator` on startup (App.axaml.cs)
- [DONE] Theme toggle from title bar updates Avalonia ThemeVariant + custom colors
- [DONE] Settings window: theme selection (Dark/Light radio buttons)
- [DONE] Settings window: color customization for selected theme (input box bg/fg, user bubble bg/fg, code block bg/fg, inline code bg/fg, system bubble bg)
- [DONE] SessionView uses DynamicResource for user bubble, system bubble, input box colors
- [DONE] MarkdownView uses ThemeApplicator resource keys for code block/inline code colors

---

## Phase 6 — Output Search (FR.10)

### P6.1 Output Search
- [DONE] `OutputSearchViewModel` — case-insensitive search, match navigation, dismiss (FR.10.1–10.5)
- [DONE] Search TextBox in SessionView header (left of MD toggle)
- [DONE] Floating overlay in top-right of output area (yellow stroke/fill, match count, prev/next/close)
- [DONE] Keyboard: Enter=search/next, Ctrl+Enter=prev, Escape=dismiss (preserves search text)
- [DONE] Scroll-to-match via `BringIntoView` on matched message container
- [DONE] Yellow text highlighting: `HighlightTextBlock` for plain text, `MarkdownView.HighlightTerm` for markdown (FR.10.4)
- [DONE] Orange highlight for current match message to distinguish from other matches (FR.10.4)
- [DONE] Precise scroll positioning: match text positioned at 25% from viewport top (FR.10.5)
- [DONE] Re-search on text change: Enter with modified text performs new search (FR.10.6)

---

## Phase 7 — Session Recency Bars (FR.9.5)

### P7.1 Recency Bars
- [DONE] 3 recency color properties in `ThemeColorsModel` with dark/light defaults
- [DONE] `CmxRecency15Min`/`CmxRecency30Min`/`CmxRecency60Min` resource keys in `ThemeApplicator`
- [DONE] `LastPromptTimestamp` + `RecencyBrush` on `SessionNodeViewModel`
- [DONE] Tree session node background bound to `RecencyBrush`
- [DONE] 60-second refresh timer in `SessionTreeView` to keep recency current
- [DONE] Recency color settings in `SettingsViewModel` + `SettingsWindow.axaml`

---

## Phase 8 — Session Instruction Toolbar (FR.11) ✓ DONE

### P8.1 Models & Persistence ✓
- [DONE] Add `IsAutoCommit` (bool) and `IsAutoDocument` (bool) to `SessionNodeModel` — per-session sticky toggles
- [DONE] Persist in `appsettings.json` via existing tree serialization

### P8.2 SessionViewModel — Toggle Properties & Instruction Building ✓
- [DONE] Add properties: `IsAutoCommit`, `IsNewBranch`, `IsAutoDocument`, `IsAutoCompact` (bool, reactive)
- [DONE] `IsAutoCommit`/`IsAutoDocument` two-way synced with `SessionNodeModel`
- [DONE] `IsNewBranch`/`IsAutoCompact` runtime-only, default false
- [DONE] `BuildInstructionBlock()` — reads toggle states, returns `---` delimited instruction text
- [DONE] Always includes auto-commit instruction (ON or OFF)

### P8.6 Auto-Commit tri-state rework (FR.11.2, FR.11.3, FR.11.9, FR.11.10, FR.11.12)
- [ ] `SessionNodeModel.IsAutoCommit`: `bool` → `bool?` (`true`=Commit, `false`=Do-not-commit, `null`=No preference; new sessions default `false`)
- [ ] `InstructionOptionsModel.IsAutoCommit` → `bool?`; `InstructionBlockBuilder.Build` emits Commit/Do-not-commit/nothing accordingly, returns `""` when the block would otherwise be empty
- [ ] Reword `Constants.Instructions.Delimiter` to an honest preamble (no "do not acknowledge"); keep matching the old delimiter for stripping back-compat on existing JSONL sessions
- [ ] `SessionViewModel`/`MainWindowViewModel` `IsAutoCommit` proxies → `bool?`; mid-run correction covers the silent transition
- [ ] `MainWindow.axaml` Auto-Commit `ToggleButton` → `IsThreeState="True"` with three distinct visuals/tooltips
- [ ] Verify txt/MD render still strips the block while raw JSONL view keeps it

### P8.3 SessionViewModel — SendAsync Modifications ✓
- [DONE] Separate clean message (stored in file + shown in UI) from augmented message (sent to claude stdin)
- [DONE] After send: auto-reset `IsNewBranch` to false
- [DONE] After response: if `IsAutoCompact` was set, fire compaction follow-up (P8.5)
- [DONE] After response: if Clear was triggered, nullify `ClaudeSessionId`
- [DONE] Proactive context reload (FR.11.10): if session file has history but `ClaudeSessionId` is null, wrap message with `BuildContextPreamble`

### P8.4 Session File Rewrite ✓
- [DONE] Add `RewriteSessionFile(string fileName, string content)` to `ISessionFileService`
- [DONE] Atomic write (write .tmp then rename) matching existing pattern

### P8.5 Auto-Compact Follow-up ✓
- [DONE] `SendCompactionPromptAsync()` — sends compaction prompt, captures response, rewrites file, reloads UI

### P8.6 Clear Session Command ✓
- [DONE] `ClearCommand` sets `_pendingClear` flag consumed by `SendAsync` post-response
- [DONE] Post-response: nullify `ClaudeSessionId`, save settings, raise `CanClear` changed

### P8.7 Title Bar UI — Instruction Buttons ✓
- [DONE] 4 ToggleButtons + 1 Button in `MainWindow.axaml` title bar, right of theme toggle with separator
- [DONE] Bound to `MainWindowViewModel` forwarding properties
- [DONE] Disabled when no session selected (`IsEnabled="{Binding HasActiveSession}"`)
- [DONE] Tooltips on each button

### P8.8 Cross-profile session adoption (FR.11.13) ✓
- [DONE] `IClaudeSessionStatusService.TryAdoptSessionFromOtherProfile` — locates a session's JSONL under any other profile (Default + every profile dir, including removed ones) and moves (not copies) it into the active profile's store
- [DONE] Wired into interactive send (`TurnController.SendAsyncCore`) and headless/orchestrated turns (`SessionTurnService.RunTurnAsync`, replacing the old Default-only resumability preflight). No longer used by Auto-Compact as of P8.10 below — its compaction call is stateless and needs no `--resume` lookup at all.

### P8.9 Auto-Compact failure safety (FR.11.6) ✓
- [DONE] `SendCompactionPromptAsync` now tracks `evt.IsError` across the compaction turn's stream events; any error (auth/reauth failure, non-zero exit code, etc.) or a wholly empty result aborts applying the result — no file rewrite, no JSONL detach — even if partial assistant text was captured first
- [DONE] Fixes bug: a reauth request mid-compaction was previously treated as a successful (empty) compaction, clearing the session
- [DONE] Failure surfaces a system message in the Output Panel; an invalid-credentials failure also sets `HasAuthError`

### P8.10 Embed transcript directly into compaction, drop --resume (FR.11.6) ✓
- [DONE] `SessionPromptComposer.BuildCompactionTranscript()` — reads the text Session File, takes USER/ASSISTANT entries since the last `[COMPACTION]` marker (or the whole file if none), formats each as `[timestamp] ROLE` + content
- [DONE] `Constants.Instructions.CompactionPromptTemplate` extended with a `SESSION TRANSCRIPT TO COMPACT:` section (`{1}` placeholder)
- [DONE] `TurnController.SendCompactionPromptAsync` now sends the compaction call statelessly (`sessionId: null`); removed the now-pointless cross-profile-adoption pre-call (P8.8) since nothing is resumed anymore
- [DONE] `BuildCompactionPrompt()` returns `null` when there's nothing to compact yet; caller shows `[Nothing to compact]` and skips the CLI call entirely instead of making a wasted request
- [DONE] Fixes bug: compaction previously relied on Claude's own resumed JSONL memory, which is incomplete when a session has been resumed under different profiles (Cross-Profile Session Adoption only relocates whichever single JSONL currently exists) or when Anthropic and local Ollama turns are mixed within one session — both silently compacted only part of what the user saw in the Output Panel

### P8.8 MainWindowViewModel — Forwarding ✓
- [DONE] Forwarding properties delegate to `ActiveSession`
- [DONE] `RaiseInstructionToolbarChanged()` on session switch
- [DONE] `ClearSessionCommand` delegates to `ActiveSession.ClearCommand`

---

## Bug Fixes

### Self-Update on Exit (FR.8)
- [DONE] Fix `FindBuildOutputDir` — was filtering for `bin\Debug` in path, missing builds in `Tempcmx-build/`
- [DONE] Replace with `FindNewestBuildOutputDir` — finds newest DLL anywhere under solution root
- [DONE] Fix PS script retry logic — use `$delays[$i]` directly, `exit 0` on success
- [DONE] Update FR.8.1/FR.8.2 in requirements.md

---

## Phase 9 — Session Drag-and-Drop & Move

### P9.1 Git Origin Detection
- [DONE] `IGitOriginService` / `GitOriginService` — reads `.git/config` remote origin URL, handles worktrees
- [DONE] `DirectoryNodeViewModel.GitOrigin` property resolved on startup
- [DONE] Refresh button (↻) left of "Search sessions…" textbox to re-read git origins

### P9.2 Drag-and-Drop Sessions
- [DONE] Mouse drag initiation from session nodes
- [DONE] Git origin restriction: sessions from git repos can only drop on same-origin directories/groups
- [DONE] Non-git sessions can be dragged anywhere
- [DONE] DragOver visual feedback (cursor changes)

### P9.3 F2 Inline Rename
- [DONE] F2 starts inline rename for sessions and groups (Enter = confirm, Esc = cancel)

### P9.4 F6 / Right-Click Move Mode
- [DONE] F6 or context menu "Move" starts move mode
- [DONE] Session being moved: semi-transparent background, grey text
- [DONE] Keyboard navigation: session follows selection (below sessions, first in folders)
- [DONE] Git origin restrictions: invalid targets restore session to original position
- [DONE] Enter confirms, Esc cancels
- [DONE] "Move" added to session context menu

---

## Phase 10 — Input Command Bar & Model Selection (FR.12)

### P10.1 Model Selection & Command Bar ✓
- [DONE] Settings toggle button (gear icon) below Send button in input area (FR.12.1)
- [DONE] Collapsible command bar beneath text input with model ComboBox (FR.12.2, FR.12.3)
- [DONE] `SelectedModelIndex` persisted per directory in `DirectoryNodeModel` (FR.12.4)
- [DONE] `--model` flag passed to all `SendMessageAsync` calls when non-default model selected (FR.12.5)
- [DONE] `IClaudeProcessManager.SendMessageAsync` accepts optional `model` parameter
- [DONE] `ClaudeProcessManager.BuildArguments` appends `--model` when provided

### P10.2 Profile Selection (FR.12.6–12.10) ✓
- [DONE] `ClaudeProfileModel` — ProfileId + DisplayName (FR.12.8)
- [DONE] `IClaudeProfileService` / `ClaudeProfileService` — auth status queries + interactive auth login (FR.12.7)
- [DONE] Profile list in `AppSettingsModel`, `SelectedProfileIndex` persisted per directory in `DirectoryNodeModel` (FR.12.8)
- [DONE] Profile ComboBox in command bar (right of model selector) with Default + stored profiles + "New..." (FR.12.6)
- [DONE] "New..." triggers visible-terminal auth login, resolves email, adds profile (FR.12.7)
- [DONE] `--profile` flag passed to all `SendMessageAsync` calls when non-default profile selected (FR.12.9)
- [DONE] Default profile email resolved on first session load (FR.12.10)

### P10.3 Effort Level Selection (FR.12.12) ✓
- [DONE] Effort ComboBox in command bar (Default/Max/High/Medium/Low)
- [DONE] `SelectedEffortIndex` persisted per directory in `DirectoryNodeModel`
- [DONE] `--effort` flag passed to all `SendMessageAsync` calls when non-default effort selected
- [DONE] `IClaudeProcessManager.SendMessageAsync` + `BuildArguments` accept optional `effort` parameter

### P10.4 Per-Directory Command Bar Persistence (FR.12.11) ✓
- [DONE] `IsCommandBarVisible`, `SelectedModelIndex`, `SelectedProfileIndex` added to `DirectoryNodeModel`
- [DONE] `SessionViewModel` resolves parent `DirectoryNodeModel` by matching `WorkingDirectory` path
- [DONE] Command bar visibility, model, and profile selections restored from directory model on session switch
- [DONE] Changes persisted to directory model on user interaction

### P10.5 Profile Re-authenticate & Remove (FR.12.16–12.18)
- [DONE] Detect `"Invalid authentication credentials"` in result/system error events, set `HasAuthError` (FR.12.16)
- [DONE] `HasAuthError` cleared on request success, profile selection change, or completed reauth/remove
- [DONE] `IClaudeProfileService.LaunchAuthLoginAsync` accepts nullable configDir (Default profile reauth) (FR.12.17)
- [DONE] "Re-authenticate" button in command bar, right-docked, visible when `HasAuthError` (FR.12.17)
- [DONE] "Remove" (✕) button in command bar, right-docked, visible when `HasAuthError` and non-Default profile selected (FR.12.18)
- [DONE] Remove: strips profile from settings list, renames config dir to `<ProfileId>_rem` (collision-safe), resets selection to Default (FR.12.18)

### P10.6 Profile Rename/Delete (FR.12.19)
- [DONE] `ProfileListItemModel` (DisplayName + ProfileId) backs `AvailableProfiles` so rename/delete target a specific profile, not by display-name matching
- [DONE] ~~ComboBox ItemTemplate context menu~~ — implemented, then found never reliably testable/used (nested `ContextMenu`-inside-`ComboBox`-`Popup` is a known-fragile Avalonia pattern); replaced with plain "Rename"/"Delete" command-bar buttons acting on the current selection
- [DONE] `ProfileController.CanManageSelectedProfile` — true when a stored (non-Default) profile is selected; drives the new buttons' visibility, independent of `HasAuthError`
- [DONE] `SessionViewModel.RenameProfile` — updates stored `DisplayName` via input dialog
- [DONE] `SessionViewModel.DeleteProfile` — same removal as FR.12.18 Remove button, usable without an active auth error; `HandleRemoveProfile` (✕ button) still uses it for the auth-error-gated path, now alongside the always-visible Delete button
- [DONE] `ProfileListItemModel.IsSystem` flag; Default entry prefixed `"[Sys] "` and rendered dark grey (`BoolToSystemProfileForegroundConverter`), stored profiles stay black
- [DONE] Re-authenticate/Rename/Delete buttons switched from text labels to icons (🔑/✏/🗑), with `ToolTip.Tip` retained for discoverability; ✕ Remove kept its existing icon
- [DONE] ✕ Remove button now confirms before deleting (previously fired immediately) — both it and Delete route through a shared `ConfirmAndDeleteSelectedProfileAsync` in `SessionView.axaml.cs`
- [DONE] Re-authenticate button visibility has gone back and forth (always-visible ↔ `IsVisible="{Binding HasAuthError}"`) while the ISSUE.004 fix awaited a real deployment to test against; currently **always-visible** per explicit request — see ISSUE.004 for why the running app couldn't yet reflect the fix (stale `[Publish]` build, unrelated to this binding)
- [DONE] Fixed root cause of `HasAuthError` never firing: `ParseResultEvent` only read `"errors"`/`"error"` JSON fields; auth-failure text lives in `"result"` (ISSUE.004)
- [DONE] Confirmed after restart onto a fresh build: right-click on a Profile dropdown row indeed does not open a context menu — validates the ISSUE.005 nested-popup hypothesis. Not urgent (buttons cover the functionality); no fix attempted this round.
- [DONE] Buttons moved out of the always-visible command bar into a flyout `Popup`, opened by clicking a "Profile: ▾" toggle label (`ProfileActionsToggle`) — was crowding the bar. Buttons shrunk (`Padding="4,2"`). Popup uses `IsLightDismissEnabled="False"` + one-way `IsOpen` binding to `ProfileActionsToggle.IsChecked` (mirrors the existing `AutocompletePopup` pattern in this file) rather than light-dismiss, to avoid the toggle visually desyncing from the popup's open state.
- [DONE] Fixed: a removed (`_rem`) profile's tree sessions kept their name/compact log (never depended on the profile), but every feature that reads the *live Claude CLI JSONL* directly — resumability dot, raw "Claude Session View" toggle + its file watcher, and the Import picker's cross-project discovery — hardcoded `~/.claude/projects/<slug>/`, so they went blind for any session run under a non-Default profile once that profile could no longer be found there (worse after removal, but really any non-Default profile, active or `_rem`). Added `Constants.ClaudeSessions.GetAllProjectsDirs()`/`FindExistingJsonlPath(...)` (Default + every directory under `profiles/`, active or `_rem`, mirroring the ISSUE.003 index fix) and switched `ClaudeSessionStatusService.IsSessionResumable`, `SessionContentViewModel.BuildJsonlPathForSessionId`/`StartJsonlWatcher`, and `ClaudeSessionImportService.DiscoverSessions` (now takes an optional `projectsDirsOverride` for testing) to use it.

---

## Phase 11 — Session Import (FR.13)

### P11.1 JSONL Discovery & Parsing Service (FR.13.2, FR.13.3, FR.13.7) ✓
- [DONE] `ClaudeSessionSummaryModel` model (SessionId, JsonlPath, Created, LastUsed, MessageCount, FirstUserPrompt, GeneratedTitle)
- [DONE] `IClaudeSessionImportService` / `ClaudeSessionImportService`
- [DONE] `DiscoverSessions(workingDirectory)` — derive slug, scan `~/.claude/projects/<slug>/` for `.jsonl` files, extract metadata
- [DONE] `ParseJsonlSession(jsonlPath)` — line-by-line streaming parse, per-line try/catch, FileShare.ReadWrite
- [DONE] Handle user events (string content), assistant events (text blocks + tool_use summaries), skip all other types
- [DONE] Extract `BuildProjectSlug` to `Constants.ClaudeSessions` (shared with `ClaudeSessionStatusService`)
- [DONE] Unit tests: parse happy path, corrupt lines, thinking blocks, non-conversation events, empty file, timestamps, tool_use with/without description, user content as array, slug building (12 tests)

### P11.2 Claude Assist Service (FR.13.8, FR.13.9, FR.13.14) ✓
- [DONE] `IClaudeAssistService` / `ClaudeAssistService`
- [DONE] Add `RunPrintModeAsync` to `IClaudeProcessManager` — shared infrastructure for non-interactive `claude -p` calls with timeout and stderr handling
- [DONE] `GenerateTitlesAsync(summaries)` — batch up to 20 per call, explicit ID→title JSON mapping in prompt
- [DONE] `SearchSessionsAsync(summaries, query)` — semantic search, returns ranked session IDs
- [DONE] Model fallback order: haiku → user's selected model → CLI default (FR.13.14)
- [DONE] Fallback: local substring match when CLI unavailable (handled in ImportPickerViewModel)
- [DONE] Unit tests: title response parsing, search response parsing, model fallback logic (15 tests)

### P11.3 Import Picker UI (FR.13.4, FR.13.5, FR.13.6) ✓
- [DONE] Import picker dialog (ImportPickerWindow) — scrollable session list with checkboxes
- [DONE] Display: title (progressive via Claude), date range, message count, already-imported indicator
- [DONE] Search box with Enter-to-search, spinner during async operations
- [DONE] Multi-select with "Import Selected" button
- [DONE] Empty state when no sessions found (FR.13.13)
- [DONE] Already-imported sessions greyed out and not selectable
- [DONE] Empty JSONL sessions greyed out and not selectable (FR.13.13)
- [DONE] Safe DateTimeOffset handling for empty sessions (codex review fix)
- [DONE] Search result deduplication and validation (codex review fix)

### P11.4 Tree Integration & Import Execution (FR.13.1, FR.13.10, FR.13.11, FR.13.12) ✓
- [DONE] Context menu "Import Claude Session" on Directory and Group nodes
- [DONE] `SessionTreeViewModel.ImportSession()` / `ImportSessionToGroup()` — accepts pre-populated file + ClaudeSessionId
- [DONE] `ISessionFileService.WriteSessionFile(fileName, entries)` — write complete session from parsed entries
- [DONE] Duplicate detection: `CollectAllClaudeSessionIds()` collects all values from tree before showing picker
- [DONE] Import creates session file, session node, saves appsettings.json
- [DONE] Error handling: try/catch around I/O in ExecuteImport (codex review fix)
- [DONE] Resumability preserved: original ClaudeSessionId stored on imported session node (FR.13.12)

---

---

## Phase 12 — Scheduled Turns & Agent Orchestration (FR.14, FR.15)

### P12.1 Turn execution core (FR.14.9)
- [ ] Add `NodeId` (GUID) and `AgentToken` (secret) to `SessionNodeModel` — backfill on load
- [ ] `Models/TurnSource.cs` — enum: User, Scheduled, Orchestrated
- [ ] `Models/TurnResultModel.cs` — record: AssistantText, SessionId
- [ ] `Models/InstructionOptionsModel.cs` — record: IsAutoCommit, IsNewBranch, IsAutoDocument
- [ ] `Services/InstructionBlockBuilder.cs` — shared static builder extracted from SessionViewModel
- [ ] `Services/ISessionTurnService.cs` + `SessionTurnService.cs` — headless turn runner with per-node SemaphoreSlim
- [ ] Wire turn lock into `SessionViewModel.SendAsync` to prevent concurrent turns per node

### P12.2 In-process MCP server (FR.14.1–3)
- [ ] Add `AgentMcpPort` (int) and `AgentToolsEnabled` (bool) to `AppSettingsModel`
- [ ] `Services/IAgentMcpServer.cs` + `AgentMcpServer.cs` — HttpListener on loopback, JSON-RPC 2.0
- [ ] Thread `mcpConfigPath` through `IClaudeProcessManager.SendMessageAsync` and `BuildArguments`
- [ ] `AgentMcpServer.EnsureConfigFileAsync(nodeId, token)` — writes per-node `--mcp-config` JSON file
- [ ] `SessionTreeViewModel`: backfill NodeId/AgentToken on load; add `FindNodeByNodeId` + `FindModelByNodeId`
- [ ] Register `IAgentMcpServer` singleton; start on app startup in `App.axaml.cs`
- [ ] `Constants.Agent` nested class — MaxOrchestrationDepth, MaxConcurrentWorkers, MaxTurnsPerLoop

### P12.3 Scheduling tools (FR.14.4–8)
- [ ] `Models/ScheduleModel.cs`, `Models/ScheduleKind.cs`, `Models/MissedFirePolicy.cs`
- [ ] `Models/Agent/ScheduleWakeArgs.cs`, `ListSchedulesArgs.cs`, `CancelScheduleArgs.cs`
- [ ] Add `List<ScheduleModel> Schedules` to `AppSettingsModel`
- [ ] `Services/ISchedulerService.cs` + `SchedulerService.cs` — timer-based scheduler, cron support, missed-fire handling
- [ ] Register `ISchedulerService` singleton; start on app startup; arm timers on load
- [ ] Register `schedule_wake`, `list_schedules`, `cancel_schedule` tools on `AgentMcpServer`

### P12.4 Orchestration tools (FR.15.1–4)
- [ ] `Models/Agent/SessionSummaryModel.cs`, `SpawnResultModel.cs`, `SendToSessionArgs.cs`, `SpawnSessionArgs.cs`, `ReadSessionArgs.cs`, `StopSessionArgs.cs`
- [ ] Register `list_sessions`, `spawn_session`, `send_to_session`, `read_session`, `stop_session` tools on `AgentMcpServer`
- [ ] Async mailbox: on worker turn complete → delay-0 schedule back to supervisor

### P12.5 Native scheduling redirect (FR.14.11)
- [DONE] Add `Constants.Instructions.NativeSchedulingRedirect` referencing `Agent.McpServerName`
- [DONE] Add `IsAgentToolsEnabled` to `InstructionOptionsModel`
- [DONE] Emit the redirect line from `InstructionBlockBuilder.Build` and `SessionViewModel.BuildInstructionBlock` when `AgentToolsEnabled`
- [DONE] Pass `AppSettings.AgentToolsEnabled` from `SessionTurnService` to the options record

---

## Phase 13 — Local Model Support via Ollama (FR.12.13, FR.12.14)

### P13.1 Model infrastructure
- [DONE] `Models/ModelProvider.cs` — `enum ModelProvider { Anthropic, Ollama }`
- [DONE] `Models/ClaudeModelInfo.cs` — add `Provider` parameter (default `Anthropic`)
- [DONE] `Models/AppSettingsModel.cs` — add `OllamaBaseUrl` (default `http://localhost:11434`); replace `SelectedModelIndex: int` with `SelectedModelId: string`
- [DONE] `Models/DirectoryNodeModel.cs` — replace `SelectedModelIndex: int` with `SelectedModelId: string`
- [DONE] `Constants.cs` — add `Ollama` nested class with `AuthToken`, `TagsPath`, `DiscoveryTimeoutMs`

### P13.2 Ollama discovery service (FR.12.13)
- [DONE] `Services/IOllamaModelService.cs` — interface
- [DONE] `Services/OllamaModelService.cs` — `GET {baseUrl}/api/tags`, 2.5s timeout, silent fail on any error
- [DONE] `Services/ClaudeModelService.cs` — inject `IOllamaModelService` + `IAppSettingsService`; fetch Anthropic + Ollama in parallel on startup; merge (Anthropic first)
- [DONE] `App.axaml.cs` — register `IOllamaModelService → OllamaModelService`

### P13.3 Local model routing (FR.12.14)
- [DONE] `Services/IClaudeProcessManager.cs` — add `ollamaBaseUrl` param to `SendMessageAsync` and `RunPrintModeAsync`
- [DONE] `Services/ClaudeProcessManager.cs` — when `ollamaBaseUrl != null`: set `ANTHROPIC_BASE_URL`, `ANTHROPIC_AUTH_TOKEN`, `ANTHROPIC_API_KEY`; skip profile/proxy

### P13.4 ViewModel & assist updates
- [DONE] `Services/ClaudeAssistService.cs` — skip Ollama models in fallback; update to use `SelectedModelId` string
- [DONE] `ViewModels/SessionViewModel.cs` — string ID persistence; `RebuildModelList` shows model IDs; `SelectedLocalBaseUrl`; pass `ollamaBaseUrl` at all 4 `SendMessageAsync` sites; re-select by ID in `OnModelsUpdated`
- [DONE] Tests updated for new `GetModelFallbackOrderFromId` method signature

---

## Phase 16 — Orchestration Enhancements (FR.15.5–FR.15.10, FR.16, FR.17) ✓ DONE

### [DONE] P16.1 Per-session model plumbing & bug fix (FR.16.3, FR.16.5)
- [DONE] Add `ModelId` (string?), `OrchestrationDepth` (int), `SupervisorNodeId` (string?) to `SessionNodeModel`
- [DONE] `SessionTurnService`: inject `IClaudeModelService`; resolve effective model + ollamaBaseUrl + disableTools from `node.ModelId` → dir setting → app setting; pass to `SendMessageAsync` (bug fix: scheduled turns were running on CLI default model instead of session model)
- [DONE] `SessionTreeViewModel.CreateSessionForAgent`: accept `depth` and `supervisorNodeId` params; set them on the new node

### [DONE] P16.2 Model Tier Governance (FR.16)
- [DONE] `Services/ModelTierService.cs` — static `GetTier(string? modelId)` (case-insensitive substring: fable=4, opus=3, sonnet=2, haiku=1, else=0)
- [DONE] `Constants.Agent.DefaultModelTier = 2` (Sonnet) and `MaxSchemaRetries = 3`
- [DONE] `AgentMcpServer`: enforce tier in `spawn_session`, `set_session_model`, `orchestrate_parallel`, `orchestrate_pipeline`
- [DONE] `AgentMcpServer`: add `set_session_model` tool
- [DONE] `AgentMcpServer`: enforce depth in `spawn_session`, `orchestrate_parallel`, `orchestrate_pipeline`
- [DONE] `AgentMcpServer`: enforce `MaxConcurrentWorkers` via global `SemaphoreSlim`

### [DONE] P16.3 Token capture (FR.17)
- [DONE] `Models/ClaudeStreamEvent.cs` — add `InputTokens`, `OutputTokens`, `CostUsd`
- [DONE] `Models/TurnResultModel.cs` — add `InputTokens`, `OutputTokens`, `CostUsd`
- [DONE] `ClaudeProcessManager.ParseResultEvent` — extract `usage.input_tokens`, `usage.output_tokens`, `total_cost_usd`
- [DONE] `SessionTurnService.HandleEvent` — capture usage from result event into `TurnResultModel`

### [DONE] P16.4 Orchestration Budget (FR.15.6)
- [DONE] In-memory `ConcurrentDictionary<string, BudgetEntry>` in `AgentMcpServer` for active budgets
- [DONE] `get_budget` MCP tool
- [DONE] Accrue tokens per worker turn in `orchestrate_parallel` / `orchestrate_pipeline`
- [DONE] Block new worker spawns when budget exhausted

### [DONE] P16.5 Schema-enforced output (FR.15.7)
- [DONE] Add `JsonSchema.Net` NuGet to `ClaudeMaximus.csproj`
- [DONE] Schema validation helper in `AgentMcpServer`: validate response, build re-prompt instruction, retry up to `MaxSchemaRetries`
- [DONE] Wire into `spawn_session`, `send_to_session`, fan-out tools

### [DONE] P16.6 Fan-out primitives (FR.15.8)
- [DONE] `orchestrate_parallel` MCP tool + schema + tool registration
- [DONE] `orchestrate_pipeline` MCP tool + schema + tool registration

### [DONE] P16.7 Progress tracking + misc (FR.15.9, FR.15.10)
- [DONE] `workflow_phase` MCP tool
- [DONE] `workflow_log` MCP tool
- [DONE] Wire all new tools into `HandleToolsList` and `HandleToolCallAsync`
- [DONE] `Constants.Instructions.NoWorkflowTool` — updated to mention all new CMX fan-out tools

---

## Phase 18 — Status Bar: Usage & Model Pricing (FR.18)

### P18.1 Model catalog — curated static list (FR.18.7)
- [DONE] `Models/ClaudeModelInfo.cs` — add `InputPricePerMillion` and `OutputPricePerMillion` decimal fields
- [DONE] `Services/IClaudeModelService.cs` — simplify `EnsureModelsLoadedAsync` (no CLI params needed)
- [DONE] `Services/ClaudeModelService.cs` — replace dynamic CLI fetch with curated static catalog; keep live Ollama discovery
- [DONE] `Constants.cs` — add `Usage` nested class

### P18.2 Usage service (FR.18.4–18.6)
- [DONE] `Models/ClaudeUsageData.cs` — record: FiveHourUtilization, FiveHourResetsAt, FiveHourSeverity, SevenDay…
- [DONE] `Services/IClaudeUsageService.cs` — interface with CachedUsage, UsageUpdated event, SetActiveProfile
- [DONE] `Services/ClaudeUsageService.cs` — HTTP GET /api/oauth/usage; reads token from .credentials.json; 5-min polling
- [DONE] `App.axaml.cs` — register IOllamaUsageService (sic IClaudeUsageService) singleton

### P18.3 Status bar UI (FR.18.1–18.3)
- [DONE] `ViewModels/MainWindowViewModel.cs` — StatusBarModelText, FiveHourUtilization, SevenDayUtilization, labels, HasUsageData; subscribe to ModelsUpdated + UsageUpdated; call SetActiveProfile on session switch
- [DONE] `Views/MainWindow.axaml` — DockPanel.Dock="Bottom" status bar with model label + 2 stacked ProgressBars

---

## Phase 19 — Session View Toolbar: Sub-Session Stop + Schedule Indicator (FR.14, FR.15)

### P19.1 Stop button for sub-sessions (FR.15) ✓ DONE
- [DONE] `ViewModels/SessionViewModel.cs` — `IsNodeRunning` mirrors `SessionNodeViewModel.IsRunning`; `CanStop` combines `IsBusy || IsNodeRunning`
- [DONE] `StopCommand` — cancels `_sendCts` for user sends, or calls `ISessionTurnService.CancelTurn(nodeId)` for orchestrated turns
- [DONE] `Views/SessionView.axaml` — Stop button `IsVisible` bound to `CanStop` instead of `IsBusy`

### P19.2 Schedule indicator button (FR.14) ✓ DONE
- [DONE] `Services/ISchedulerService.cs` / `SchedulerService.cs` — add `ScheduleChanged` event, raised on add/remove/fire
- [DONE] `ViewModels/SessionViewModel.cs` — inject `ISchedulerService`; `HasActiveSchedule`, `ScheduleTooltip`, `CancelScheduleCommand`, `RefreshScheduleState()`, `CancelAllSchedules()`
- [DONE] `ViewModels/MainWindowViewModel.cs` — thread `ISchedulerService` through to `SessionViewModel`
- [DONE] `Views/SessionView.axaml` — clock button (row between Stop and Settings), visible only when `HasActiveSchedule`, tooltip shows schedule details
- [DONE] `Views/SessionView.axaml.cs` — `OnCancelScheduleRequested` shows `ShowConfirmOverlayAsync` confirmation, then cancels all schedules for the node

---

## Phase 20 — Instruction-Block Injection Timing + /deep-research Ban (FR.14, FR.15)

### P20.1 Fix scheduled-turn profile mismatch (ISSUE.001) — DONE
- [DONE] `Services/SessionTurnService.cs` — `ResolveProfileConfigDir` now scans the session's own history for the last recorded `ProfileName` (same as `SessionViewModel.RestoreLastUsedSettings`), instead of reading the shared per-directory `SelectedProfileIndex` — fixes scheduled/orchestrated turns authenticating as the wrong account and getting 401s

### P20.2 Ban /deep-research skill alongside Workflow/Agent — DONE
- [DONE] `Constants.cs` — `NoWorkflowTool` text extended to also ban the `/deep-research` skill, redirecting to ClaudeMaximus MCP orchestration tools

### P20.3 Inject tool-usage bans once per fresh session instead of every turn — DONE
- [DONE] `Models/InstructionOptionsModel.cs` — add `IsNewSession` flag
- [DONE] `Services/InstructionBlockBuilder.cs` — gate `NativeSchedulingRedirect`/`NoWorkflowTool` on `IsAgentToolsEnabled && IsNewSession` (auto-commit/branch/document toggles remain per-turn, unaffected)
- [DONE] `Services/SessionTurnService.cs` — compute `IsNewSession = node.ClaudeSessionId == null`, evaluated after the resumability check so a context reset re-injects the bans
- [DONE] `ViewModels/SessionViewModel.cs` — `BuildInstructionBlock` now delegates to the shared `InstructionBlockBuilder` (previously a separate, drifted copy missing `NoWorkflowTool` entirely) with `IsNewSession` from `ClaudeSessionId`/`ExternalId == null`
- Confirmed no change needed for txt-view/JSONL-view separation — already correct: `.txt` session files only ever store the clean prompt (never the instruction block), and `ClaudeSessionImportService.ExtractUserContent` already strips the instruction block unless `raw: true` (used by the JSONL toggle), which is the existing mechanism for "cut it out in txt view, show everything in JSONL view"

---

## Phase 21 — Orchestrated Child Profile Inheritance (ISSUE.002) — DONE

### P21.1 Fix spawned children falling back to Default profile — DONE
- [DONE] `Models/SessionNodeModel.cs` — add persisted `ProfileName` (pinned profile for a session's headless turns; null = resolve from history, then Default)
- [DONE] `Services/ISessionTurnService.cs` / `SessionTurnService.cs` — add `ResolveProfileName(node)` (returns pinned `ProfileName` if set, else last profile from history); `ResolveProfileConfigDir` now builds on it
- [DONE] `Services/AgentMcpServer.cs` — `InheritSupervisorProfile(child, supervisor)`, called in `spawn_session`, `orchestrate_parallel`, and `orchestrate_pipeline` right after child creation, pinning the supervisor's resolved profile onto the child so it authenticates with the same account instead of falling back to a possibly-revoked Default
- Documented as `docs/issues/ISSUE.002.orchestrated-child-profile-inheritance.md`; `ISSUE.001` marked fixed with a pointer to this follow-on

---

## Phase 22 — Markdown-Centric Orchestration I/O + CMX Orchestration Skill (FR.15.7, FR.15.8, FR.15.11)

### P22.1 Replace JSON-Schema output validation with advisory markdown guidance (FR.15.7) — DONE
- [DONE] `Services/AgentMcpServer.cs` — `spawn_session`, `send_to_session`, `orchestrate_parallel`, `orchestrate_pipeline` now accept `outputFormat` (free-text/markdown shape hint) instead of `schema` (JSON Schema)
- [DONE] `ApplyOutputFormat` helper appends the hint as advisory prompt guidance (plus the file-artifact convention for large/structured results); applied to every worker's prompt for `orchestrate_parallel`, and to the **last stage's** prompt only for `orchestrate_pipeline`
- [DONE] Removed `ValidateAndRetryAsync`, the `JsonSchema.Net` (`Json.Schema`) usage, and `Constants.Agent.MaxSchemaRetries` — no retry loop, no `[schema-invalid]` prefix
- [DONE] All four tool input schemas + `HandleToolsList` descriptions updated; `Constants.Instructions.NoWorkflowTool` reworded (`schema` args → `outputFormat`)

### P22.2 Markdown aggregation for fan-out tools (FR.15.8) — DONE
- [DONE] `orchestrate_parallel` / `orchestrate_pipeline` no longer return a JSON array — `BuildWorkerResultsMarkdown` / `BuildPipelineResultsMarkdown` assemble one markdown document, one `## name`/`## item` section per result with a trailing `_tokens: in=… out=…_` line

### P22.3 CMX Orchestration Skill, provisioned into every profile (FR.15.11) — DONE
- [DONE] `Constants.cs` — `Agent.OrchestrationSkillName` (`cmx-orchestration`), `SkillsFolderName`, `SkillFileName`, and the `OrchestrationSkillMarkdown` body (supervisor guidance + worker guidance sections)
- [DONE] `Services/ISkillProvisioningService.cs` / `SkillProvisioningService.cs` — new service; `ProvisionAll()` writes `SKILL.md` into every registered profile's `skills/cmx-orchestration/` folder, write-if-changed (mirrors `AgentMcpServer.EnsureConfigFileAsync`), gated on `AgentToolsEnabled`, skips the Default profile (no dedicated config dir)
- [DONE] `App.axaml.cs` — registered the service; `ProvisionAll()` called at startup alongside `AgentMcpServer.Start()`
- [DONE] Skill pointer folded into `Constants.Instructions.NoWorkflowTool` — surfaced once per fresh session under the existing `IsAgentToolsEnabled && IsNewSession` gate, not repeated every turn
- [DONE] Provisioned immediately into all 7 currently-registered profiles by hand (the running app instance hosting this session can't be restarted to pick up the new build without severing it) — verified byte-identical across all 7 against the un-indented `Constants.cs` source

## Phase 23 — Favorite Sessions (FR.9.7)

### P23.1 Model & persistence
- [ ] `SessionNodeModel.IsFavorite` (bool), persisted via existing tree serialization
- [ ] `SessionNodeViewModel.IsFavorite` — reactive, writes through to `Model.IsFavorite`
- [ ] `SessionViewModel.IsFavorite` passthrough (persists via `_appSettings.Save()`)

### P23.2 Recent-dropdown inclusion + affordance
- [ ] `MainWindowViewModel.RefreshRecentDropdown` — favorites always included regardless of recency/hidden state; sort order unchanged
- [ ] Extracted, unit-tested predicate for dropdown inclusion
- [ ] `MainWindowViewModel.SetFavorite(session, value)`
- [ ] Dropdown row: star (favorited, click to un-favorite) vs hide icon (not favorited, click to hide) — mutually exclusive by `IsFavorite`
- [ ] Replace hide icon glyph (👁) with monochrome ⦸ (U+29B8)

### P23.3 UI
- [ ] Shared star `StreamGeometry` resource in `App.axaml`
- [ ] Command-bar star `ToggleButton` in `SessionView.axaml`, left of Model selector (grey/transparent unchecked, black/gold checked)
- [ ] Display-only favorite star in `SessionTreeView.axaml` and `RecentSessionsView.axaml` top row, right side, above last-activity date/time

### P23.4 Tests
- [ ] Unit tests for the recent-dropdown inclusion predicate (favorite+stale+hidden included; non-favorite+stale excluded; non-favorite+hidden excluded; non-favorite+recent+not-hidden included)

---

## Phase 24 — Streaming Session Mode (FR.19) ✓ DONE

### [DONE] P24.0 Spike — verify `--input-format stream-json` against the installed CLI (gate before any other P24 work)
- [DONE] Confirmed exact spawn args and stdin-message JSON schema empirically: one JSON object per line, `{"type":"user","message":{"role":"user","content":[{"type":"text","text":"..."}]}}`, stdin never closed. `claude` does not exit after a turn's `result` event under `--input-format stream-json` — confirmed via a standalone Node harness, not assumed from `--help` text.
- [DONE] Confirmed a `run_in_background` bash task survives across turns: the process spontaneously emitted an unprompted `task_notification` → `assistant` message reporting the background task's completion mid-way between two explicit sends, with no app-side polling.

### [DONE] P24.1 Persistent process lifecycle (FR.19.2, FR.19.3, FR.19.4, FR.19.5)
- [DONE] `Services/ClaudeStreamEventParser.cs` — extracted from `ClaudeProcessManager` (same static parsing logic, now shared)
- [DONE] `Services/ClaudeProcessLauncher.cs` — extracted the `ProcessStartInfo` build + Windows cmd.exe retry + profile/Ollama/proxy env-var setup from `ClaudeProcessManager.TryStartProcess`, shared by both One-shot and Streaming managers
- [DONE] `Services/IClaudeStreamingSessionManager.cs` + `ClaudeStreamingSessionManager.cs` — `EnsureStarted`, `SendTurnAsync` (turn-boundary via the next `result` event), `IsAlive`, `Stop` (kills process tree), `TerminateAll`, `ProcessExited` event
- [DONE] `MainWindowViewModel.TerminateAllSessions` calls `IClaudeStreamingSessionManager.TerminateAll()` alongside the existing one-shot `TerminateAll()`
- [DONE] **Bug found and fixed during verification**: `Encoding.UTF8` (used for `StandardInputEncoding`/`StandardOutputEncoding`/`StandardErrorEncoding` in the launcher) writes a BOM preamble on the first write to a redirected stream. One-shot Mode's `--input-format text` silently tolerated the stray BOM character at the start of every prompt ever sent; `--input-format stream-json`'s strict per-line JSON parser rejected it outright ("Unrecognized token"). Fixed by switching to `new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)` for all three streams — benefits both modes.

### [DONE] P24.2 Model & persistence (FR.19.6)
- [DONE] `SessionNodeModel.IsStreamingMode` (bool, default false), persisted via existing tree serialization

### [DONE] P24.3 Turn routing + Stop semantics (FR.19.1, FR.19.4, FR.19.5, FR.19.7, FR.19.8)
- [DONE] `TurnController.SendAsyncCore` branches between One-shot Mode (existing path, now also passing `disallowNativeScheduling`) and Streaming Session Mode (`SendViaStreamingAsync`, new manager)
- [DONE] `CanStop` extended: `IsBusy || IsNodeRunning || IsStreamingProcessAlive`
- [DONE] `Stop()` kills the streaming process first when one is alive (takes priority over the one-shot cancel/orchestrated-cancel paths)
- [DONE] `IsStreamingMode` setter defers to a confirmation dialog (`StreamingDisableConfirmationRequested` event, mirroring `CancelScheduleRequested`) when turning off while a process is alive; `SessionView.axaml.cs` wires it to `ShowConfirmOverlayAsync`
- [DONE] Model/Profile/Effort `ComboBox`es bound `IsEnabled="{Binding !IsStreamingProcessAlive}"` in `SessionView.axaml`

### [DONE] P24.4 Steering gating (FR.19.9, FR.19.10; amends FR.11.2, FR.14.11)
- [DONE] `InstructionOptionsModel.IsStreamingMode`; `InstructionBlockBuilder.Build` omits `NativeSchedulingRedirect` when `IsStreamingMode` is true, keeps `NoWorkflowTool` unconditional on mode
- [DONE] Threaded through both call sites: `SessionPromptComposer.BuildInstructionBlock` (from `_node.Model.IsStreamingMode`) and `SessionTurnService.RunTurnAsync` (hardcoded `false` — headless turns are always one-shot, FR.19.11)
- [DONE] `Constants.Instructions.NativeSchedulingToolNames` array; `ClaudeProcessManager.BuildArguments` appends `--disallowed-tools` from it when `disallowNativeScheduling` is true; all One-shot Mode call sites (main send, context retry, compaction, mid-run corrections) pass `AgentToolsEnabled` for this flag. Streaming spawns never pass it.

### [DONE] P24.5 Headless-turn limitation (FR.19.11) — documentation only, no code change planned for v1
- [DONE] Confirmed `SessionTurnService` routes scheduled/orchestrated turns through the existing one-shot `--resume` path unconditionally, unaffected by the target session's `IsStreamingMode`

### [DONE] P24.6 UI (FR.19.1)
- [DONE] Streaming `ToggleButton` (📡) in `SessionView.axaml`, beside the existing `--chrome` toggle in the command bar

### P24.7 Tests
- [DONE] `InstructionBlockBuilder` gating unit tests (mode × `AgentToolsEnabled` × `IsNewSession` matrix) — `InstructionBlockBuilderTests.cs`, 5 tests
- [DONE] Streaming manager lifecycle verified end-to-end against the real CLI via a throwaway harness project (not committed as an automated test — this codebase has no precedent for mocking `Process`; `ClaudeProcessManager` itself has never had unit tests, see the deferred backlog item below): confirmed single spawn reused across two turns, correct turn-boundary detection, `Stop` kills the process and fires `ProcessExited`, and `SendTurnAsync` throws after Stop
- [ ] `CanStop`/toggle-confirmation tests — deferred; no existing test precedent for ViewModel-layer classes in this codebase (`TurnController`/`SessionViewModel` live in the `TessynDesktop` project, not `.Core`, and pull in Avalonia/ReactiveUI)
- [ ] E2E use case for Streaming Session Mode — deferred, needs Architect sign-off on whether it belongs in the existing E2E harness

---

## Phase 25 — Usage Cache Staleness on Profile Selection (FR.18.8) ✓ DONE

### P25.1 Staleness policy & wiring
- [DONE] `Services/ClaudeUsageStalenessService.cs` — static `IsFiveHourStale`/`IsSevenDayStale`/`ZeroStaleWindows`, mirroring the existing `ModelTierService` pure-utility pattern (no interface, no DI registration)
- [DONE] `Constants.Usage.NormalSeverity`; replaced the 4 inline `"normal"` literals in `ClaudeUsageService.ParseUsage`
- [DONE] `ClaudeUsageService.SetActiveProfile` — cache-restore path now runs through `ZeroStaleWindows` before being shown
- [DONE] `MainWindowViewModel.UpdateStatusBarUsage` — reuses `IsFiveHourStale`/`IsSevenDayStale` to suppress the "resets …" suffix for whichever window was just zeroed

### P25.2 Tests
- [DONE] `ClaudeUsageStalenessServiceTests.cs` — fresh/five-hour-stale/seven-day-stale/both-stale/exact-boundary cases, 9 tests

### P25.3 Docs
- [DONE] `docs/requirements.md` — FR.18.8

---

## Phase 26 — External MCP Server Registry & Background Model Routing (FR.20, FR.12.20) ✓ DONE

### [DONE] P26.1 Background ("small-fast") model routing (FR.12.20)
- [DONE] `ClaudeProcessLauncher.TryStartProcess` — sets `ANTHROPIC_SMALL_FAST_MODEL` to the curated Haiku catalog entry (FR.18.7, `Constants.ClaudeAssist.PreferredModelId`) for Anthropic-routed sessions only
- [DONE] Confirmed Ollama-routed sessions never set `ANTHROPIC_SMALL_FAST_MODEL` — the line lives in the Anthropic-routing `else` branch, never the Ollama `if` branch

### [DONE] P26.2 Registry data model & persistence (FR.20.1)
- [DONE] `Models/ExternalMcpServerModel.cs` — Id, DisplayName, Enabled, Transport (Stdio/Http), Command/Arguments/WorkingDirectory, Url, AuthType (None/StaticHeader/OAuth2), StaticHeaderName/Value, OAuth config
- [DONE] `Models/McpOAuthConfig.cs`, `McpServerTransport.cs`, `McpServerAuthType.cs`, `McpTokenRecord.cs`, `McpAuthorizeResult.cs`
- [DONE] `AppSettingsModel.ExternalMcpServers` (`List<ExternalMcpServerModel>`)

### [DONE] P26.3 OAuth client (FR.20.3–FR.20.6)
- [DONE] `Services/IMcpOAuthService.cs` / `McpOAuthService.cs` — endpoint discovery (`.well-known/oauth-protected-resource` resolves the authorization-server base, then `.well-known/oauth-authorization-server` for the actual endpoints), fallback to manual config
- [DONE] Dynamic Client Registration (RFC 7591) attempt when `registration_endpoint` is present
- [DONE] Interactive authorization: PKCE (S256) + ephemeral loopback `HttpListener` + system browser + code exchange
- [DONE] Token storage: DPAPI-protected (`ProtectedData`, `CurrentUser`) files under `%AppData%\TessynDesktop\mcp-tokens\<Id>.token` (`McpTokenStore`)
- [DONE] Transparent refresh (`GetValidAccessTokenAsync`) before each `--mcp-config` build; marks entry "Needs re-authorization" and omits it from that turn's config on refresh failure

### [DONE] P26.4 CLI merge (FR.20.2)
- [DONE] `Services/IMcpConfigMerger.cs` / `McpConfigMerger.cs` — extracted from `AgentMcpServer` (single `IMcpOAuthService` dependency, independently unit-testable) to build the registry-derived `mcpServers` entries; `AgentMcpServer.BuildMcpConfigJsonAsync` merges its output alongside the always-present `cmx` entry
- [DONE] Stdio → `type:"stdio"` + split args; Http → `type:"http"` + resolved bearer/static header; disabled entries and unauthorized/refresh-failed OAuth2 entries omitted entirely
- [DONE] Reuses the existing tool-capability gate — tool-incapable Ollama models still skip `--mcp-config` entirely (verified at both the interactive send path in `TurnController` and the headless path in `SessionTurnService`)

### [DONE] P26.5 Settings UI (FR.20.7)
- [DONE] New "MCP Servers" tab in `SettingsWindow.axaml` — list (enable checkbox, transport/auth summary, live status) + Add/Edit/Remove/Authorize buttons acting on the current selection (mirrors the P10.6 profile-management pattern)
- [DONE] `McpServerRowViewModel` — per-row display + status (`Not connected` / `Connected as <identity>` / `Needs re-authorization` / `—` for non-OAuth2 entries), computed from `IMcpTokenStore.Load` + `McpOAuthConfig` flags
- [DONE] `McpServerEditViewModel` + `Views/McpServerEditDialog` — full Add/Edit form covering Stdio and Http × None/StaticHeader/OAuth2, with conditional field visibility; preserves `DiscoveryCompleted`/`NeedsReauthorization`/`ConnectedIdentity` across an edit of an already-authorized entry
- [DONE] `Views/ConfirmDialog` — new generic Yes/No dialog (reusable from any owner `Window`, unlike `MainWindow.ShowConfirmOverlayAsync` which only renders into `MainWindow`'s own visual tree); used for the destructive Remove action
- **Implementation note:** registry Add/Edit/Remove/Enable-toggle persist immediately (`_appSettings.Save()` on each action), independent of the Settings window's main Save button which continues to govern the window's other (copied-field) settings — chosen because Authorize already has its own immediate side effect (network call + token write), so gating the rest of the registry behind a separate Save click would be an inconsistent, partial undo story

### [DONE] P26.6 Tests
- [DONE] `McpConfigMergerTests.cs` — enabled/disabled entries, Stdio vs Http shape, None/StaticHeader/OAuth2 header resolution, unauthorized OAuth2 entry omitted, mixed-entry filtering (9 tests)
- [DONE] `McpOAuthServiceTests.cs` — non-OAuth entry, never-authorized, valid non-expiring token (no HTTP call), far-from-expiry (no refresh), near-expiry (triggers refresh), successful refresh + persistence, refresh response omitting `refresh_token`, no-refresh-token failure, refresh-endpoint-error failure, refresh-endpoint-throws failure, `NeedsReauthorization` cleared on subsequent success (11 tests), via a hand-rolled `FakeHttpMessageHandler` (no mocking library, matching this project's existing test conventions)
- [DONE] `McpTokenStoreTests.cs` — DPAPI round-trip (all fields, null refresh/expiry), overwrite, delete, no-file, independent per-server-id storage (6 tests)
- Full suite: 266 passing, 0 failing

### [DONE] P26.7 Bug fix — unbounded discovery-on-blur could hang Settings with climbing memory (FR.20.3)
- [DONE] `Constants.ExternalMcp.DiscoveryTimeoutMs` (8s) — `McpOAuthService.DiscoverAsync` now bounds its `.well-known/...` probes to this internal timeout via a linked `CancellationTokenSource`, independent of the shared `HttpClient`'s 100s default; without it, a server that doesn't 404 unknown paths could hold the connection open and let `GetStringAsync` buffer an unbounded response body in memory
- [DONE] `McpServerEditDialog` cancels any in-flight discovery before starting a new one on the next URL-field `LostFocus`, and on dialog close — previously every focus loss fired an un-cancelled, un-de-duped discovery request, so repeatedly tabbing in/out of the URL field could stack up multiple concurrent unbounded probes
- [DONE] `McpServerEditViewModel.IsDiscovering` — bound in `McpServerEditDialog.axaml` to disable the URL and OAuth endpoint fields (and show a "Discovering…" label) while a probe is running, per the Architect's request
- [DONE] `McpOAuthServiceTests` (15 tests) still green after the timeout change
- [DONE] Follow-up: the 8s timeout was verified correct against a real hung socket (a throwaway probe using a non-responding `HttpListener` confirmed `DiscoverAsync` returns in ~8.1s), so the *network* side wasn't the residual freeze the Architect reported on **reopening** (not first-opening) the dialog. Root cause was `IsDiscovering`'s `IsEnabled` bindings disabling still-tab-adjacent, focusable controls (the Authentication `ComboBox`, `ClientId`) synchronously from within the `LostFocus` handler that was still mid-dispatch — reentrant focus-manager territory, and exactly the kind of bug that manifests as a hang on a second/later open rather than the first. Fix: `IsEnabled="{Binding !IsDiscovering}"` trimmed to only the fields `DiscoverAsync` actually overwrites (URL, Authorization/Token/Registration Endpoint), and `OnUrlLostFocus` now `await Task.Yield()`s before touching `IsDiscovering`, so the disabling happens on the next UI-thread turn, after the originating `LostFocus` dispatch has fully unwound.

---

## Phase 27 — UI-Initiated Delayed Send (FR.14.12) ✓ DONE

### P27.1 Schedule-on-right-click
- [DONE] `Constants.Agent.DelayedSendNote` — note text recorded on UI-created schedules
- [DONE] `TurnController.ScheduleSend(inputText, delay)` — builds a `Delay`-kind self-wake `ScheduleModel` (same shape as `AgentMcpServer.ScheduleWakeAsync`) and calls `IDaemonClient.AddSchedule`; clears the input box/draft and posts a UI-only confirmation system message with the fire time
- [DONE] `SessionViewModel.ScheduleSend(delay)` — thin forwarding method (mirrors `DetachSession`)
- [DONE] `MainWindow` — new `ScheduleDelayCard` overlay (amount TextBox + Minutes/Hours/Days ComboBox) and `ShowScheduleDelayOverlayAsync()`, following the existing `ShowConfirmOverlayAsync`/`ShowInputOverlayAsync` TaskCompletionSource pattern
- [DONE] `SessionView` — Send button gets `PointerPressed` right-click detection (mirrors `OnMenuBarPointerPressed`'s button-discrimination pattern); no-ops when the input box is empty
- [DONE] No changes needed to `SchedulerService`, `ScheduleModel`, or `SessionTurnService` — the feature is pure UI wiring onto the existing, already-tested scheduling engine
- Build green; full suite 270 passing, 0 failing (no new automated tests: the scheduling engine itself is unchanged and already covered by `SchedulerServiceTests`, and `TurnController`/`SessionViewModel`/`MainWindow` are Avalonia-bound ViewModel/View-layer classes with no existing test precedent in this codebase, per the P24.7 note)

---

## Phase 28 — Telegram Notification Bridge (FR.21)

### P28.1 Data model & constants ✓ DONE
- [DONE] `AppSettingsModel`: `TelegramEnabled`, `TelegramChatId`, `TelegramAllowedUserIds`, `TelegramTopicThreadIdsByNodeId`, `TelegramUpdateOffset` (FR.21.1)
- [DONE] `Constants.Telegram` (API base URL, long-poll timeout, token file name)
- [DONE] `TurnSource.Telegram` new enum value
- [DONE] `SessionSummaryModel` gains `IsFavorite`, `LastActivityUtc`; `SessionRegistry.BuildSummary` populates both (FR.21.8)
- [DONE] `InstructionOptionsModel` gains `IsTelegramEnabled`; `Constants.Instructions.TelegramNotifyGuidance`; `InstructionBlockBuilder` emits it once per fresh session when agent tools + Telegram are both enabled (FR.21.3)

### P28.2 Core services ✓ DONE
- [DONE] `ITelegramTokenStore` / `TelegramTokenStore` — DPAPI single-file bot token store (FR.21.6)
- [DONE] `ITelegramClient` / `TelegramClient` — raw Bot API HTTP wrapper (sendMessage, createForumTopic, getUpdates)
- [DONE] `ITelegramBridgeService` / `TelegramBridgeService` — Start/Stop long-poll loop, `EnsureTopicForSessionAsync`, `NotifyAsync`, inbound routing + `/sessions` + `/open` (FR.21.2, FR.21.4)
- [DONE] Hook `EnsureTopicForSessionAsync` into `SessionTurnService.RunTurnAsync` (headless: scheduled/orchestrated/Telegram-triggered) and `TurnController.SendAsyncCore` (interactive)
- [DONE] `mcp__cmx__notify_user` tool on `AgentMcpServer` (FR.21.3)
- [DONE] `CompositeNotificationService` (app project) wraps `WindowsNotificationService` + `ITelegramBridgeService.NotifyAsync`, registered as `INotificationService` (FR.21.5)
- [DONE] DI wiring in `App.axaml.cs`: token store, client, bridge service (+ `Lazy<>` pair with `SessionTurnService` to avoid a DI cycle), Start/Stop alongside `AgentMcpServer`/`SchedulerService`, gated on `TelegramEnabled`

### P28.3 Settings UI ✓ DONE
- [DONE] Telegram panel: enable toggle, bot token field + immediate-save action, chat ID field, allowed-user-IDs field (FR.21.7)

### P28.4 Tests (see `docs/testcases/TC.21-Telegram-Bridge.md`) ✓ DONE (automated)
- [DONE] `TelegramTokenStoreTests`, `TelegramClientTests`, `TelegramBridgeServiceTests`
- [DONE] `SessionRegistryTests` / `InstructionBlockBuilderTests` additions
- [DONE] Full suite green (300 passing, 0 failing)
- [ ] Manual E2E checklist run against a real bot/supergroup (requires the Architect to provision a bot per FR.21's setup steps) before marking FR.21 fully verified end-to-end
  - [DONE] UC.21.1 (notify_user → topic auto-created, message delivered) — verified 2026-08-20 against `@VitalyTessynBot` / "Tessyn Desktop" supergroup
  - [DONE] UC.21.2/UC.21.3 (reply in topic → routed back as a turn on the correct session, response posted back to the topic) — verified 2026-08-20; confirmed the per-node turn lock correctly queues a Telegram-routed turn behind an in-flight interactive turn on the same session
  - [ ] UC.21.4 (`/sessions`), UC.21.5 (`/open`), UC.21.6 (unauthorized sender dropped), and update-offset persistence across an app restart — not yet exercised live

---

## Phase 29 — Telegram as a Daemon Client (FR.21.9–FR.21.11)

Reworks the Telegram Bridge from a notification-only channel into a full mirror of every session's conversation, and moves it onto the `IDaemonClient` boundary instead of Core service internals. Long polling only (D1) — the webhook/S3 relay (`tdcp-spec.md` §3) stays parked, see requirements.md Out of Scope.

### P29.1 Universal I/O mirror (FR.21.9)
- [DONE] `SessionEntryAppendedEventArgs` model; `ISessionFileService.EntryAppended` raised by `AppendMessage`/`AppendCompactionSeparator` (not by the bulk `RewriteSessionFile`/`WriteSessionFile` paths)
- [DONE] `ISessionRegistry.FindModelByFileName` / `IDaemonClient.FindSessionByFileName` — resolves an appended entry's session for topic lookup
- [DONE] `IDaemonClient.EntryAppended` relayed by `InProcDaemonClient` from `ISessionFileService`, same pattern as `TreeChanged`/`ScheduleChanged`
- [DONE] `TelegramBridgeService` subscribes on `Start()`: role-based prefixes (`USER:`, `⚙️`, none for assistant), skips empty `COMPACTION` entries, chunks over ~4096 chars on newline boundaries, echo-suppresses the `ROLE=USER` entry a `TurnSource.Telegram` turn appends for its own routed message

### P29.2 Bridge as a daemon client (FR.21.10)
- [DONE] `TelegramBridgeService` constructor swapped from `ISessionRegistry`/`Lazy<ISessionTurnService>`/`ISessionFileService` to `IDaemonClient` (`IDirectoryLabelService`/`IAppSettingsService`/`ITelegramClient` remain direct — stateless utilities outside the daemon domain)
- [DONE] `AppSettingsModel.TelegramMentionHandle`; `TelegramBridgeService.NotifyAsync` prefixes it onto outbound pings (`notify_user`, scheduled/orchestrated completion)
- [DONE] `CompositeNotificationService.ShowResult` posts a short completion ping instead of the full assistant text (mirror already streamed it)
- [DONE] Settings UI: mention-handle field alongside chat ID / allowed-user-IDs (FR.21.7)

### P29.3 Telegram-driven turn control (FR.21.11)
- [DONE] `/stop` inside a session's own topic calls `IDaemonClient.CancelTurn`

### P29.4 Tests
- [DONE] `SessionFileServiceTests`, `SessionRegistryTests`, `InProcDaemonClientTests` additions for the new event/lookup
- [DONE] `TelegramBridgeServiceTests` rewritten onto a fake `IDaemonClient`; new coverage for mirror prefixes/chunking/echo-suppression, mention-ping prefix, and `/stop`
- [ ] Manual E2E re-run against a real bot/supergroup (extends the Phase 28 checklist) — not yet exercised live

### P29.5 Duplicate entries in the session pane (fix)
Reported by the Architect against a Telegram-bridged session right after a machine restart: the user message and the assistant reply both appeared twice in the pane. Root cause was a pre-existing race between `SessionContentViewModel`'s two file watchers (`.txt` and JSONL), which only became load-bearing once daemon-orchestrated turns (this phase) kept both watchers armed for a turn's full duration — see `docs/issues/ISSUE.009.jsonl-watcher-txt-writeback-duplicate-entries.md` for the full writeup.
- [DONE] `SessionContentViewModel.RefreshFromJsonl` now writes new entries to the `.txt` file inside the same `Dispatcher.UIThread.Post` callback that adds them to `Messages`, after the `Messages.Add` loop — closing the async gap the `.txt` watcher's own debounced refresh could race
- [DONE] `docs/issues/ISSUE.009.jsonl-watcher-txt-writeback-duplicate-entries.md` — investigation/resolution writeup
- [ ] Manual re-verification against a live Telegram-bridged session under load (e.g. right after a restart) — not yet exercised live post-fix

**Follow-up (2026-09-14):** first fix only closed the *display*-only variant. A second, distinct race duplicated an assistant reply for real on disk in a Streaming Session Mode (FR.19) session ("VPN test stand") sent through the normal UI — unrelated to Telegram. Root cause: `TurnController`'s pre-`IsBusy=false` JSONL-entry-count snapshot can go stale when a persistent process's transcript JSONL flush lands after the snapshot but before the "turn complete" signal, letting the JSONL watcher replay the last entry. See the "Follow-up (2026-09-14)" section of `docs/issues/ISSUE.009...md`.
- [DONE] `RefreshFromJsonl` now skips any candidate entry matching the current tail of `Messages` (role + content), checked live inside the `Dispatcher.UIThread.Post` callback
- [DONE] `RefreshFromFile` restructured so its "is this new" decision also runs inside the post, against `Messages.Count` read at execution time, closing the same class of race for symmetry
- [ ] Manual re-verification against a live Streaming Session Mode turn — not yet exercised live post-fix

---

## Phase 30 — Streaming/Headless Context Divergence Fix (FR.19.13)

Confirmed live bug (reported by the Architect against the "LoRA training of LLM" session, 2026-08-26): a headless turn (Telegram/scheduled/orchestrated) against a session with an alive Streaming Session Mode process used to spawn a competing one-shot `--resume` process, silently diverging from the persistent process's own in-memory context — see `docs/issues/ISSUE.006.streaming-headless-context-divergence.md` for the full incident writeup.

- [DONE] `IClaudeStreamingSessionManager.SendTurnAsync` gains an optional, additive `onTurnEvent` observer param — delivered alongside (not instead of) the process's existing primary `onEvent` callback, so a second caller can observe a turn's outcome without disturbing the UI's own file/UI writes (`ClaudeStreamingSessionManager`'s `Handle.TurnObserver`)
- [DONE] `SessionTurnService.RunTurnAsync` checks `IClaudeStreamingSessionManager.IsAlive(nodeId)` before the one-shot path; when alive, routes via the new `RunTurnViaStreamingAsync` (sends through the persistent process, observes events only to build `TurnResultModel`, does not append assistant/system content itself)
- [DONE] `InstructionOptionsModel`/`SessionTurnService` doc comments updated to match (`IsStreamingMode: true` on the redirected path)
- [DONE] `docs/requirements.md` FR.19.11 rewritten (no longer describes headless-vs-streaming as an unsolved limitation), new FR.19.13 added; `docs/glossary.md` "Persistent Session Process" updated + new "Streaming Redirect" term
- [DONE] `docs/issues/ISSUE.006.streaming-headless-context-divergence.md` — full investigation/resolution writeup (first entry in `/docs/issues/`)
- [DONE] `SessionTurnServiceTests.cs` (new) — one-shot fallback baseline + streaming-redirect coverage (routes correctly, does not double-append assistant content, propagates errors/tokens, sends the augmented prompt, running-state set/unset)
- [ ] Manual re-verification against the actual "LoRA training of LLM" session (or any Streaming Session Mode session) — send a Telegram message while a desktop tab is open on the same session, confirm the next desktop-typed turn has full context — not yet exercised live post-fix

---

## Phase 31 — Local Tool Profile (FR.12.21, FR.12.22)

Curates the native tool + MCP surface handed to the claude CLI for local (Ollama) model turns, since weak/quantized/abliterated local models mis-call tools out of the full ~30-tool surface even though the Ollama-served Anthropic `/v1/messages` protocol itself correctly handles `tools`/`tool_use`. See `docs/business-analysis/Local-Models_Agentic-Coding-Findings.md` for the empirical findings behind this phase.

### P31.1 Data model & persistence (FR.12.21)
- [DONE] `Models/LocalToolProfileModel.cs` — `List<string> NativeTools`, `bool IncludeCmxMcp`, `List<string> IncludedExternalMcpServerIds`
- [DONE] `Models/DirectoryNodeModel.cs` — add nullable `LocalToolProfile` property; `null` = default lean profile (backward-compatible, no migration needed)
- [DONE] `Constants.cs` — `Constants.LocalTools` with `DefaultNativeTools` (`Read`/`Write`/`Edit`/`Bash`/`Glob`/`Grep`/`LS`) + full selectable `Catalog` (core + `WebFetch`/`WebSearch`/`NotebookEdit`/`TodoWrite`/`Task`)

### P31.2 CLI argument/config wiring (FR.12.21)
- [DONE] `Services/LocalToolProfileResolver.cs` — single source of truth: `DirectoryNodeModel.LocalToolProfile` (or default lean) → `LocalToolProfileResolution`, only when the session's model is `ModelProvider.Ollama` and `SupportsTools = true` (returns `null` otherwise). Shared by headless + interactive paths.
- [DONE] `ClaudeProcessManager.BuildArguments` (+ `StreamingSpawnParams`/`ClaudeStreamingSessionManager`) — append `--tools "<space-separated names>"` (or `""` for empty) per the resolved `LocalToolSpec`
- [DONE] `--mcp-config` build for local turns — `AgentMcpServer.EnsureConfigFileAsync` overload filters to `cmx` (if `IncludeCmxMcp`) + matching `IncludedExternalMcpServerIds`; append `--strict-mcp-config`; omit `--mcp-config` when nothing selected
- [DONE] Tool-incapable local models (`SupportsTools = false`) continue to get `--tools ""` and no `--mcp-config` regardless of any saved profile (resolver returns `null`; existing `disableTools` path unchanged)
- [DONE] Anthropic-routed sessions unaffected — resolver returns `null`, no `--tools`/`--strict-mcp-config` emitted (covered by a regression test)

### P31.3 Command bar UI (FR.12.22)
- [DONE] Model/Profile/Effort selector boxes fixed to 120px via `ComboBox.cmxCompact`; dropdown flyouts keep natural width (template-part `Width` overrides on `PART_Popup`/`PART_ItemsPresenter`)
- [DONE] `Converters/LeftEllipsisConverter.cs` — left-truncating converter wired to the Model box via `SelectionBoxItemTemplate` (right-aligned; `ConverterParameter=8`)
- [DONE] Local Tool Profile selector: `ToolProfileToggle` toggle-label + `Popup` checkbox list (native tools + `cmx` + external MCP servers), matching the existing `ProfileActionsToggle`/`Popup` pattern — visible only when the directory's selected model is local; disabled w/ tooltip when tool-incapable

### P31.4 Tests
- [DONE] `LocalToolProfileResolverTests.cs` (7) + `ClaudeProcessManagerBuildArgumentsTests.cs` (6) — resolver decision (Anthropic/tool-incapable/null → `null`, default-lean, custom echo, empty selection) and `--tools`/`--strict-mcp-config` arg assembly (`BuildArguments` made `internal` + `InternalsVisibleTo`). Full suite: 362/362 pass.
- [DONE] `AgentMcpServerLocalConfigTests.cs` (5) — filtered `--mcp-config` JSON via the extracted `internal AgentMcpServer.BuildMcpConfigJson`: subset of external ids, `cmx` present w/ token header, `cmx`-only, `null`=all registry servers, empty=empty map.
- See `docs/testcases/TC.LC.01-Local-Tool-Profile.md` for the full integration test list.

### P31.5 Docs
- [DONE] `docs/requirements.md` — FR.12.21, FR.12.22; FR.12.14 bare-host bug fix
- [DONE] `docs/glossary.md` — Local Tool Profile entry; ANTHROPIC_BASE_URL/Local Model/Model Provider updated
- [DONE] `docs/usecases/UC.LC.01-Local-Tool-Profile.md`, `docs/testcases/TC.LC.01-Local-Tool-Profile.md`
- [DONE] `docs/business-analysis/Local-Models_Agentic-Coding-Findings.md`

### P31.6 — Local Tools master switch + command-bar refinements (FR.12.22 amendment, FR.12.23)
- [DONE] Model/Profile/Effort `.cmxCompact` local `Width` overrides changed to Model ~120px / Profile ~100px / Effort ~60px (dropdown flyouts still open at natural width)
- [DONE] `:latest` stripped from the Model box's *displayed* text only (closed-box label + open dropdown list) — `ModelDisplayText` helper + `OllamaLatestSuffixConverter` (list) + `LeftEllipsisConverter` extended to strip-then-truncate (closed box); underlying `SelectedModelId` string, `--model` flag, and `LocalToolProfileResolver` matching untouched
- [DONE] `LocalToolProfileModel.Enabled` (bool, default `true`, backward-compatible deserialization for profiles saved before this field existed)
- [DONE] `LocalToolProfileResolver.Resolve` — returns `null` when `Enabled == false`, regardless of saved `NativeTools`/`IncludeCmxMcp`/`IncludedExternalMcpServerIds`; saved selection left untouched for when re-enabled; covered by a new resolver test
- [DONE] Relocated the Local Tool Profile control out of the selector row to a 26×26 icon-style button (🔧) next to the Session Completion Sound button (FR.22); visible only for local models, disabled (existing tooltip) when the model doesn't support tools
- [DONE] Short-click vs press-and-hold (~450ms `DispatcherTimer`) gesture on the relocated button, implemented via manual `PointerPressed`/`PointerReleased`/`PointerCaptureLost` handlers (plain `Button`, not `ToggleButton`): short click toggles+persists `Enabled`; hold opens the native-tools/`cmx`/external-MCP checkbox popup (`IsOpen` bound `TwoWay`, `IsLightDismissEnabled=True`) without touching `Enabled`; clicking away or clicking the button again while open just closes the popup; checkbox/label clicks inside the popup toggle+persist that tool immediately and keep the popup open. Dimmed via a bound `Classes.toolsOff` + `Button.toolsOff` style when the master switch is off. Verified: build 0 errors, full suite 368/368 (was 367, +1 for the `Enabled=false` bypass test). Not run in the live app — hold-timing feel and dim opacity worth a manual check.
- [ ] Dimmed-opacity visual state when `Enabled` is false, full opacity when true (FR.11.9 convention)
- [ ] Resolver test: `LocalToolProfileResolver_Resolve_EnabledFalse_ReturnsNullRegardlessOfSavedSelection`

### Bugfix — Concurrent `appsettings.json` Save lost updates (ISSUE.008)
- [DONE] Root cause: `AppSettingsService.Save()` was a completely unsynchronized full-graph serialize + atomic rename; concurrent Saves from multiple threads (orchestration workers, Streaming Session Mode, per-turn Saves) could race, with a stale-snapshot Save landing last and silently overwriting a newer one (e.g. one that had just added an orchestrated sub-agent session node) — confirmed cause of orchestrated worker sessions vanishing from the tree (NR.3)
- [DONE] Fix: `IAppSettingsService.SyncRoot` (backed by `AppSettingsService`'s private `_gate`) now guards the full bodies of `Save()`/`Load()`; `SessionRegistry`'s tree-mutation methods now take that same lock (its own private `_lock` removed — reentrant `lock`, no deadlock) instead of a separate one, so a registry mutation and its Save can never be split by a concurrent Save from another thread
- [DONE] `AppSettingsServiceConcurrencyTests.cs` (3 tests) — many-threads lost-update repro (mutate+Save under `SyncRoot`, fresh `Load()` confirms every node survived), concurrent mutate-vs-redundant-Save (no `InvalidOperationException`), and bare unsynchronized `Save()` calls from multiple threads with no caller-side lock (mirrors `SessionTurnService`/UI-toggle call sites) — manually verified this last test fails (reproducible `IOException` on the shared `.tmp` path) with the lock removed from `Save()`, passes with it restored. Full suite: 371/371 pass.
- [DONE] `docs/requirements.md` NR.3 amended; `docs/issues/ISSUE.008.concurrent-settings-save-lost-update.md` written
- Known residual (not addressed this round): a background Save is only serialized against a *UI-thread* mutation if that UI code path also takes `SyncRoot` — most UI toggles currently call `Save()` bare (now safe against torn writes/lost Saves thanks to the internal lock) but don't wrap their own field mutation in the lock. Not the data-loss path that caused this issue (that was registry-mutation-vs-Save, now fully closed); flagged as a minor follow-up.

---

## Phase 32 — Short directory labels & Telegram topic renaming (FR.1.3, FR.21.2, FR.21.18)

Replaces the `.git`-root directory label with a short last-segment rule (well-known project folders stripped), shows the full path as a tooltip, and renames existing Telegram topics in the background to the new naming. Use cases: `UC.DL.01`, `UC.21.8`; test cases: `TC.DL.01`, `TC.21.9`, `TC.21.10`.

- [DONE] Constants (`Constants` well-known project folder list; `Telegram.TopicRenameIntervalMs` = 6000, `TopicRenameNoOpIntervalMs` = 1000) + new `DirectoryLabelService.GetLabel` rule (FR.1.3)
- [DONE] Directory node tooltip with the full path in the session tree (FR.1.3)
- [DONE] `DirectoryLabelServiceTests` — label cases per TC.DL.01.1 (FR.1.3)
- [DONE] `ITelegramClient.EditForumTopicAsync` + `TelegramClient` implementation + new `TelegramApiException` (FR.21.18)
- [DONE] `AppSettingsModel.TelegramTopicNamesByNodeId`; record name at topic creation (FR.21.1, FR.21.2); no code path removes mappings today
- [DONE] Background topic name reconciliation on bridge `Start()` — shared `BuildTopicName`, outcome handling, throttle, progress saves (FR.21.18)
- [DONE] Telegram tests — `EditForumTopicAsync` (TC.21.9) and reconciliation (TC.21.10)
- [DONE] Docs — FR.1.3, FR.21.1/21.2/21.18, glossary, UC.DL.01, UC.21.8, TC.DL.01, TC.21.9–21.10, business-analysis notes (written; awaiting Architect review)
- Full suite: 476/476 pass (run twice). Business analysis: `docs/business-analysis/Session-Tree_Directory-Label-derivation.md`, `docs/business-analysis/Telegram-Bridge_Topic-Name-Reconciliation.md`.

---

## Phase 33 — Orchestrated Children Excluded from the Telegram Bridge (FR.21.19) ✓ DONE

Stops Worker Sessions (`OrchestrationDepth > 0`) from ever reaching Telegram — no topic creation, no Universal I/O Mirror entries, no `notify_user` pings, excluded from `/sessions` — so a Supervisor Session fanning out many workers only ever shows its own topic. Cleans up topics already created for existing worker sessions.

- [DONE] `ITelegramClient.DeleteForumTopicAsync` + `TelegramClient` implementation (Bot API `deleteForumTopic`; `TOPIC_ID_INVALID` counts as success)
- [DONE] `TelegramBridgeService`: worker-session guard in `EnsureTopicForSessionAsync`, `OnEntryAppended`, `NotifyAsync`; `BuildSessionsList` excludes worker sessions
- [DONE] `TelegramBridgeService.Start()`: cleanup pass over `TelegramTopicThreadIdsByNodeId` deletes worker-session topics and removes their mappings, chained before topic name reconciliation (FR.21.18)
- [DONE] `SessionSummaryModel.OrchestrationDepth`; `SessionRegistry.BuildSummary` populates it
- [DONE] Tests: `TelegramBridgeServiceTests` additions for the three guards, `/sessions` exclusion, and startup cleanup (success + retry-on-failure)
- [DONE] Tests: `TelegramClientTests` additions for `DeleteForumTopicAsync` (success, `TOPIC_ID_INVALID`, other error, rate limit) — TC.21.11
- [DONE] Docs — FR.21.19, glossary Telegram Bridge entry, UC.21.9/UC.21.10, TC.21.11/TC.21.12, manual E2E item 8 (written; awaiting Architect review)
- Full suite: 486/486 pass (482 + 4 new `DeleteForumTopicAsync` client tests).

---

## Phase 34 — Discourage notify_user Misuse by Workers and Subagents (FR.21.20)

Architect reported getting notified too often from subagents, even though FR.21.19 already blocks `notify_user` server-side for genuine Worker Sessions (distinct `NodeId`/token). The remaining gap: a Claude-Code-native `Task`-tool subagent shares its parent session's token entirely, so Tessyn has no server-side signal to block it — only prompt-level discouragement is possible there.

- [DONE] `notify_user` tool's MCP description (`AgentMcpServer`) rewritten: top-level session only, never from a worker/subagent, one message per need the user must act on, not progress updates
- [DONE] `Constants.Instructions.TelegramNotifyGuidance` carries the same restraint wording
- [DONE] `cmx-orchestration` skill's "As a worker" section gains an explicit "don't call notify_user" line (previously said nothing about it)
- [DONE] `InstructionOptionsModel.IsWorkerSession` (true when `OrchestrationDepth > 0`); `InstructionBlockBuilder.Build` suppresses `TelegramNotifyGuidance` entirely for a Worker Session — stacks with FR.21.19's runtime no-op so a worker is never even told the tool exists
- [DONE] Wired at both `SessionTurnService.RunTurnAsync` call sites (one-shot + FR.19.13 streaming redirect) and `SessionPromptComposer.BuildInstructionBlock` (interactive path)
- [DONE] Tests: `InstructionBlockBuilderTests` (worker-session suppression), `SessionTurnServiceTests` (end-to-end: top-level includes the guidance, worker omits it)
- [DONE] Docs: FR.21.20, glossary `notify_user tool` entry updated
- Accepted residual limitation: a Task-tool subagent can still technically call `notify_user` if it disregards the description/skill guidance — not enforceable server-side the way genuine Worker Sessions are.

---

## Phase 35 — Notification noise (ISSUE.012) ✓ DONE (pending manual E2E items 9–10 of TC.21 and item 1 of TC.15)

The Architect's phone rang about once a minute on 2026-10-28: 22 automatic `✅ finished` pings (18 noise) plus 209 audible mirror messages, against 2 genuine `notify_user` pings. Only `notify_user` may make a sound from now on. Use cases: `UC.21.1`, `UC.21.11`, `UC.21.12`, `UC.15.1`; test cases: `TC.21.2`, `TC.21.13`–`TC.21.17`, `TC.15.1`. Implemented by four parallel worker sessions (3× Sonnet, 1× Haiku) in separate git worktrees, after the shared Turn Completed plumbing landed on master first.

- [DONE] Docs — ISSUE.012; FR.14.9, FR.15.1/15.3/15.11, new FR.15.12; FR.21 intro, FR.21.1/21.3/21.4/21.7/21.9/21.10, FR.21.5 (changed), new FR.21.21–FR.21.24; FR.22 intro; out-of-scope list; glossary; UC.21, new UC.15; TC.21, new TC.15 (accepted by the Architect)
- [DONE] Notification channels (FR.21.5): `SchedulerService` drops `INotificationService` and reports nothing; `INotificationService.ShowResult` → `ShowUserNotification(nodeId, title, message)`; `WindowsNotificationService` shows the `notify_user` message titled `{directory label} / {session name}`; delete `CompositeNotificationService` and register `WindowsNotificationService` as `INotificationService` in `App.axaml.cs`; `AgentMcpServer.NotifyUserAsync` drops Worker Sessions, then fans out to the Telegram Bridge and the toast and names the delivering channels in its result; relabel the Settings checkbox and hint
- [DONE] Silent delivery — `ITelegramClient.SendMessageAsync(…, disableNotification)`; only `NotifyAsync` sends with sound (FR.21.21)
- [DONE] Turn Completed event (with `cancelled` flag and the turn's error text) — `ISessionFileService.NotifyTurnCompleted`/`TurnCompleted`, relayed as `IDaemonClient.TurnCompleted` (`InProcDaemonClient` relay, `WireDaemonClient` declaration like `EntryAppended`); raised by `SessionTurnService.RunTurnAsync` and `TurnController.SendAsyncCore` (FR.21.22). A desktop send stopped while still queued behind another turn reports nothing, so it can't drop the running turn's pending answer.
- [DONE] Mirror modes — `TelegramMirrorMode` setting (default `AnswersOnly`) + Settings → Telegram dropdown; per-session pending-answer logic in `TelegramBridgeService`, plus posting the turn's error text (usage limits must stay visible) unless it repeats the answer (FR.21.22)
- [DONE] Full-mode Mailbox Delivery one-liner (FR.21.23)
- [DONE] `InstructionOptionsModel.IsScheduledTurn` + `Constants.Instructions.ScheduledTurnNotifyReminder` + builder gating; set at both `RunTurnAsync` call sites (FR.21.24)
- [DONE] `cmx-orchestration` skill — supervisor guidance on delivery turns, self-wakes and `notify_user` (FR.15.11)
- [DONE] Mailbox coalescing — `ScheduleModel.IsMailboxDelivery`, `SchedulerService.AddOrMergeMailboxDelivery`, hold-while-busy in `Poll`, async `send_to_session` path switched to it, `mode` description updated (FR.15.3, FR.15.12)
- [DONE] Tests per TC.21.2, TC.21.13–TC.21.17 and TC.15.1 — full suite 547/547 (491 before + 56 new)
- [ ] Manual E2E — TC.21 items 9–10 (silent answers-only topic, usage-limit text, toast for `notify_user`, no completion signal for headless turns) and TC.15 item 1 (merged delivery); needs the app restarted on the new build

---

## Phase 36 — Session Listing: Scope, Filters, Paging & Cost (FR.15.13) ✓ DONE (pending manual UC.15.2/UC.15.3 after an app restart)

Bounds `list_sessions` output by default to the caller's project with its own workers nested under its row, avoiding 340KB unfiltered trees and settings-lock contention. Split out of ISSUE.013 (R8); test cases: TC.15.2–TC.15.7. Use cases: UC.15.2–UC.15.3.

Data layer (snapshot under the settings lock, file I/O outside it; Last Activity from last-write time; resumability only for page rows with one projects-dir list; `SessionListPageBuilder`; `QueryAgentSessions`; `ResolveNodeId`; `BuildAgentSessionSummaries` rewrite; `LastPrompt` removed — FR.15.13, FR.21.8):
- [DONE] Data structures and builder (FR.15.13, FR.21.8)
- [DONE] Settings lock / file I/O separation (FR.15.13)
- [DONE] Last Activity from file timestamp (FR.15.13)
- [DONE] Resumability check on page rows only (FR.15.13)

Text formatter `SessionListFormatter` (FR.15.13):
- [DONE] Format You line, section headers, rows, footer (FR.15.13)
- [DONE] Age bucketing and display (FR.15.13)
- [DONE] Row flags in specified order (FR.15.13)
- [DONE] ASCII listing text; names printed as they are, control characters become spaces (FR.15.13)

MCP layer (`list_sessions` arguments, schema and description; Short Node Id resolution in every tool argument that takes a session id; skill and start-of-session hint text — FR.15.13, FR.15.11):
- [DONE] `list_sessions` tool arguments, schema and description (FR.15.13)
- [DONE] Short Node Id resolution in session-id tool arguments (FR.15.13)
- [DONE] Skill text and start-of-session hint (FR.15.11)
- [DONE] Error cases (ambiguous prefix, too short, unknown nodeId — FR.15.13)

Tests TC.15.2–TC.15.7 (integration with `SessionListPageBuilder` and `SessionListFormatter` snapshots; cost verification; tool surface check):
- [DONE] TC.15.2 — listing scope, order and paging (FR.15.13)
- [DONE] TC.15.3 — listing filters (FR.15.13)
- [DONE] TC.15.4 — listing text format (FR.15.13)
- [DONE] TC.15.5 — listing cost (FR.15.13, FR.21.8)
- [DONE] TC.15.6 — Short Node Ids (FR.15.13)
- [DONE] TC.15.7 — `list_sessions` tool surface (FR.15.13, FR.15.11)

Manual verification UC.15.2/UC.15.3 after an app restart:
- [ ] UC.15.2 — Supervisor finds its own workers again (FR.15.13)
- [ ] UC.15.3 — A session finds another session by name (FR.15.13)

---

## Phase 37 — Usage Parsing: Capless Window Returned as JSON Null (FR.18.4) ✓ DONE

Bug: on a plan with no 5-hour session cap (e.g. Ultra), the Anthropic usage endpoint reports
`"five_hour": null` rather than omitting the key. `ClaudeUsageService.ParseUsage` called
`JsonElement.TryGetProperty` directly on that null element, which throws — caught by the
method's outer `catch`, discarding the *entire* parse including an otherwise-valid `seven_day`
reading. Net effect: usage polling for such profiles never produced an update after the first
poll, so the weekly bar froze (at 0%, if nothing had ever been cached) instead of tracking the
real percentage.

- [DONE] `ClaudeUsageService.ParseUsage` — presence of `five_hour`/`seven_day` now checked
  independently via `ParseWindow`, which treats a missing key or a JSON `null` value as
  "0%, no limit" for that window alone, instead of failing the whole parse. Only returns `null`
  if *neither* key is present at all (malformed/error response).
- [DONE] `ParseUsage` changed from `private` to `internal` (mirrors the existing
  `ClaudeProcessManager.BuildArguments` pattern) so it's directly unit-testable via the
  `TessynDesktop.Core` → `TessynDesktop.Tests` `InternalsVisibleTo`.
- [DONE] `ClaudeUsageServiceParseUsageTests.cs` — 5 tests: both windows present; `five_hour: null`;
  `five_hour` key missing entirely; `seven_day: null`; neither key present (→ `null`).

---

## Backlog / Future

- [ ] **Visual Studio / Roslyn MCP server (planned after Phase 26)** — standalone Roslyn (`MSBuildWorkspace` or the published `roslyn-language-server`) core for rename/find-references/go-to-def/call-hierarchy/symbol-search, no running VS required; optional thin VSIX bridge (named-pipe) only for unsaved editor buffers + Build/Error List when VS happens to be running. Registered as a `Stdio` entry in the FR.20 registry once built. Research written to `docs/business-analysis/RESEARCH.01.VS-MCP-Server-Automation-Approaches.md`. Requirements not yet drafted — needs Architect sign-off before an FR group is added.
- [ ] **Claude-CLI-free agent loop (planned after the VS/Roslyn server)** — in-process C# agentic loop (Microsoft.Extensions.AI `IChatClient`/`FunctionInvokingChatClient` + OllamaSharp + official Anthropic SDK + official MCP C# SDK as an MCP client) replacing the `claude` subprocess for Ollama (and optionally direct-Anthropic) turns; consumes the same FR.20 registry + token store instead of re-implementing OAuth. Requirements not yet drafted — needs Architect sign-off before an FR group is added.

- [ ] **Investigate whether Claude Code's own context compaction silently drops the once-per-fresh-process instruction steering** — `InstructionOptionsModel.IsNewSession` currently gates `NativeSchedulingRedirect`/`NoWorkflowTool` on `ClaudeSessionId == null`, so within a *resumed* (never-detached) session the redirects are sent once and never again; if Claude Code internally compacts context mid-session, the steering may fall out of context and never return, even though `ClaudeSessionId` stays non-null throughout. We already parse `system`/`compact` stream events (`TurnController.HandleStreamEvent`, `SessionTurnService.HandleEvent`) — a fix, if the hypothesis is confirmed, would re-inject the redirects on the next turn after a `compact` event. Raised while investigating unreliable native-scheduling steering; not yet confirmed or scheduled.

- [ ] **P2.3 Search unit tests** — match / no-match / ancestor expansion
- [ ] Session file watcher (detect disk deletion so tree delete button becomes available)
- [ ] Integration tests for `ClaudeProcessManager` with a mock process
- [ ] **Touchscreen UX review** — Review all UI interactions for touchscreen compatibility, plan touch-friendly gestures (long-press for context menu, swipe for move, tap-and-hold for drag), review hit target sizes, consider touch-specific affordances

---

## FR.23 — Focus View

Requirements: FR.23 in `docs/requirements.md` (design approved by the Architect 2026-11-04). Code: commit b83d0bc, 823 tests green. Use cases / test cases: `docs/usecases/`, `docs/testcases/`.

- [DONE] Docs: FR.23 requirements, amendments to FR.15.11 / FR.21.3 / FR.21.5 / FR.21.24, glossary terms (FR.23.1–FR.23.16)
- [DONE] Core model, ledger store and `IAttentionService` (Singleton): models, ordering, summary, atomic sidecar storage, dedupe, ids (FR.23.1, FR.23.2, FR.23.3)
- [DONE] MCP tools `post_attention`, `resolve_attention`, `list_attention`, worker refusal, notification fan-out helper shared with `notify_user` (FR.23.4, FR.23.5, FR.23.6, FR.23.9)
- [DONE] `notify_user` capture as an Ask item with result suffix (FR.23.7)
- [DONE] Tool-line text in `ExtractToolDescription` and SYSTEM entries in the session file (FR.23.8)
- [DONE] Instruction block changes: `AttentionGuidance`, amended `TelegramNotifyGuidance` / `ScheduledTurnNotifyReminder` / `cmx-orchestration` skill, Pinned list, `InstructionOptionsModel` plumbing (FR.23.10, FR.23.11)
- [DONE] Daemon client: `IDaemonClient` additions, `InProcDaemonClient` delegation and `AttentionChanged` relay (FR.23.16)
- [DONE] Core tests: ledger store, service, MCP tools, `InstructionBlockBuilder`, `ExtractToolDescription`, `AttentionPromptBuilder`, `InProcDaemonClient`
- [DONE] UI: Session/Focus switch and Focus badge (FR.23.12, FR.23.13)
- [DONE] UI: Focus view cards, expanders, empty state (FR.23.14)
- [DONE] UI: answering and closing, `TurnController` skip-clear option, `AttentionPromptBuilder.BuildAnswersPrompt` (FR.23.15)
- [DONE] Follow-up from first use: per-card Reply button, Dismiss (was Done) on the far right, every user close is Dismissed, Closed history collapsed by default with compact cards (FR.23.14, FR.23.15; commit 41b8959, 825 tests green)
- [ ] Manual UI pass TC.FV.20–TC.FV.35 in the running app (needs an app restart to load 41b8959). Watch for: toggle re-pull, badge re-colour on theme switch, option button clicks, Focus view background seam, Enter-in-search scroll.
- [DONE] Session-row badge in the tree and the Recent dropdown: every open item, Decided included, coloured by the most severe kind (`AttentionSummaryModel.AllOpenCount` / `AllOpenTopKind`, live via `AttentionChanged`); every count badge, the Focus switch's included, is now a rounded rectangle — kind chips keep the pill (FR.23.13 follow-up; 997 tests green)
- [DONE] Recent dropdown also lists sessions with open Focus items or schedules; like favorites they ignore Hide and their row has no ⦸ (`RecentSessionVisibilityService.IsPinnedInRecentDropdown`) (FR.9.6, FR.9.7 follow-up)
- [DONE] Docs for the two items above: FR.9.8 and FR.23.17 added; FR.9.6, FR.9.7, FR.23.1, FR.23.13, FR.23.16 and the FR.23 out-of-scope list amended; glossary (Pinned Session, Session-row badge); UC.FV.18; TC.FV.36–TC.FV.40
- [ ] Manual UI pass TC.FV.38–TC.FV.40 after an app restart: badge on tree and dropdown rows, live update on post/dismiss, pinned rows without ⦸ keep the columns aligned, badge shape

---

## Issues

- [DONE] ISSUE.014 — duplicate entries from JSONL write-back vs headless turns: fixed in commit 311fc76 (JsonlWriteBackPlanner). Historical duplicates in existing session files are left as they are.
- [DONE] ISSUE.018 — Stop ends everything a session has in flight (FR.12.38–FR.12.40, FR.15.25; UC.ST.01, TC.ST.01): queued turns not sent and listed, Focus items reopened, deliveries and schedules held, cascade to workers, queue strip with Send now (injection into a streaming turn), `stop_session` parity. Merged to master `6e84094b` (2026-12-21); full WPF E2E 229/229 (`8b2f27d3`), then 228/229 with `TC_PW_98` a load flake that passed alone. Follow-up in the same merge: Tessyn Web reads Focus reply drafts (`draft.get` with `itemId`) and the notice says "N held until your next message".
  - [DONE] Tessyn Web deploy (web server allowlist and SPA) 2026-12-21; the desktop daemon picks up the change after the WPF restart (FR.32.3).
  - [ ] FR.25.06 / FR.25.31: the remote method count (the web server allowlist now has 31 entries, `draft.get` with `itemId` among them) — for the Architect.
- [DONE] ISSUE.019 — streaming mode reports the process's running cost per turn instead of the turn's own (FR.17.1, FR.19). Fixed in the streaming manager (per-process baseline, injected turns summed once); merged to master `72faeb6b` (2026-12-24). Past session data not corrected.
- [DONE] ISSUE.020 — the daemon ran without its listener when Windows had reserved the saved port (FR.14.1 amendment, FR.14.14): preferred port first, up to 20 fallbacks below 49152, `Port` 0 and no `daemon.json` when none opens. Merged to master `72faeb6b` (2026-12-24); WPF E2E 229/229 (`963abcc6`).

---

## FR.24 — Session Tags

Requirements: FR.24 in `docs/requirements.md` (Architect request 2026-11-04). Phase 1 = show and open tags (commit 6e4b927, 983 tests green); Phase 2 = status colours.

- [DONE] Docs: FR.24 requirements, glossary terms, use cases and test cases (FR.24.1–FR.24.10)
- [DONE] Core: models, `SessionTagParser`, Linear workspace map, `SessionTagStore`, `ISessionTagService` (Singleton), `SessionTagUrlPolicy` (FR.24.1, FR.24.2, FR.24.3, FR.24.5, FR.24.7)
- [DONE] `tag_session` MCP tool with exact result lines and `[Tags]` SYSTEM entry (FR.24.4)
- [DONE] Guidance line `SessionTagGuidance`, `IsTagGuidanceDue` / `SessionTags` plumbing at the three call sites (FR.24.6)
- [DONE] Daemon client: `IDaemonClient` additions, `InProcDaemonClient` delegation and `SessionTagsChanged` relay, `WireDaemonClient` stubs (FR.24.8)
- [DONE] Core tests: parser, workspace map, service, `tag_session`, `InstructionBlockBuilder`, `SessionTagUrlPolicy`, `InProcDaemonClient`
- [DONE] UI: Tag row in the session header, chips, tooltip, click-to-open, live refresh (FR.24.7)
- [DONE] Manual UI pass TC.TG.19–TC.TG.27 — the Architect confirmed in the running app on 2026-11-06 that tags show and open correctly (originally: needs an app restart to load 6e4b927): chip look/hover in both themes, wrapping, tooltip, browser opening, rename refresh (FR.24.7)
- [ ] FR.24.9 Phase 2: status colours — decide the Linear access route (options a/b/c in FR.24.9) — NOT STARTED

## Phase 38 — Runtime diagnostics for memory growth and UI freezes (perf D1/D2; plan in `.perf-diag/00-plan.md`)
- [DONE] D1.1 Global exception handlers (AppDomain, TaskScheduler, Avalonia dispatcher)
- [DONE] D1.2 Logging: Information by default (`Diagnostics.VerboseLogging` for Debug), 50 MB roll on size, ThreadId and `|UI` marker
- [DONE] D1.3 `MEM` metrics line every 60 s (`ProcessMetricsSampler`)
- [DONE] D1.4 UI hang watchdog: WRN at 1 s or more, ClrMD stack capture to `%AppData%\TessynDesktop\diag\hang-*.txt` at 5 s or more
- [DONE] D1.5 `IOperationTimer` scopes on known UI hotspots; `SLOW-SAVE` breakdown in `AppSettingsService.Save`
- [DONE] D1.6 Heap histogram captured automatically above 4 GB private bytes
- [DONE] D1.7 MCP tools `diag_snapshot`, `diag_heap`, `diag_dump` (dumps off by default)
- [DONE] D2.1 Resumability sweep off the UI thread, one directory listing per sweep
- [DONE] D2.2 JSONL entry-count baseline computed off the UI thread (ISSUE.009/014 ordering preserved)
- D1.x `diag_*` tools still authenticate through `SessionRegistry.FindModelByAgentToken`, which takes `SyncRoot`, so they block during a SyncRoot convoy; needs a lock-free token check
- [DONE] Collect `MEM` / `SLOW-UI` / hang data and file ISSUE.016 (measured causes; follow-up 2026-11-15)
- [DONE] Startup compaction repair off the UI thread, one read per file (bf44890, ISSUE.016)
- [DONE] Code index built lazily on the first `#` / `##` autocomplete (Architect chose option 1, cap unchanged; ISSUE.016)
- [DONE] D2.3 (ruled out in ISSUE.016: the view already unsubscribes; the leak was on the VM side, fixed in 36b7286) `SessionView` unsubscribes from VM events when detached (suspected transcript visual-tree leak per switch); confirm with `diag_heap` first
- [DONE] D2.4 (36b7286) Bounded session VM cache (LRU 5) with Dispose (WPF plan 0.4)
- [DONE] D2.5 (db8913d, 11.3.23) Avalonia 11.3.9 → latest 11.3.x (ItemsControl leak fixes in 11.3.13); csproj change, needs the Architect's approval
- Docs: FR section for diagnostics + settings keys (docs-first waived; document after the fact on request)

## Phase 39 — Tags tab and Recent-tab collapse (FR.1.15–FR.1.16, FR.24.11–FR.24.14)

Brief: `.tagsearch-work/00-brief.md` (Architect request 2026-11-11).

- [DONE] Docs: requirements (FR.1.15–FR.1.16, FR.24.11–FR.24.14), glossary, use cases and test cases (UC.TG.14–23, TC.TG.29–48, UC.RT.01–07, TC.RT.01–10); reviewed by the Architect on 2026-11-12
- [DONE] Core: `SessionTagUsageModel` (FR.24.13)
- [DONE] Core: pure index builder with Worker Session roll-up and scope by Directory path (FR.24.13)
- [DONE] Core: `SessionTagSearch` — `Matches`, `SessionsWithAnyTag`, `Order` (FR.24.11, FR.24.12)
- [DONE] Core: `IDaemonClient.GetSessionTagIndex`, `InProcDaemonClient` implementation, `WireDaemonClient` throws `NotSupportedException` (FR.24.13)
- [DONE] Core: `RecentSessionVisibilityService.IsGroupExpandedOnRecentTabSwitch` (FR.1.16)
- [DONE] Core tests: search, index builder, registry snapshot, daemon clients, visibility service (TC.TG.29–36, TC.RT.01; 1130 tests green)
- [DONE] UI: Tags tab view and `TagSearchViewModel` / `TagSearchChipViewModel` (FR.24.11, FR.24.12)
- [DONE] UI: shared tag chip styles in `App.axaml`, plus the selected-chip style (FR.24.7, FR.24.12)
- [DONE] UI: shared session-group list control and group builder, used by Recent and Tags (FR.1.16, FR.24.12)
- [DONE] UI: Recent collapsible groups and collapse on tab switch (FR.1.16)
- [DONE] UI: fix the re-click on a Recent row that doesn't select the session (FR.1.16)
- [DONE] Manual UI pass TC.TG.37–47 and TC.RT.02–10 — the Architect confirmed in the running app on 2026-11-12 that the Tags tab and the Recent collapse work as expected (FR.1.16, FR.24.11–FR.24.13)
- [ ] FR.24.14 Related tags (ticket ↔ PR): decide the route (a/b/c in FR.24.14) — NOT STARTED

## Phase 40 — Web client (FR.25)

Brief and plan: `.web-work/00-plan.md`, binding contract `.web-work/10-contract.md` (Architect request 2026-11-12). Code work happens in the worktree `Tessyn-web` (branch `web-client`). Docs: `docs/requirements.md` FR.25, `docs/usecases/UC.WEB.01-Web-Client.md`, `docs/testcases/TC.WEB.01-Web-Client.md`, `docs/refactoring/tdcp-spec.md` §8, `docs/features/web-client.md`.

- [ ] Docs: FR.25 and amendments (FR.1.8, FR.1.17, FR.3.3, FR.11.6, FR.19.11, Out of Scope), glossary, UC.WEB.01–24, TC.WEB.01–105, tdcp-spec §8, operations guide — drafted 2026-11-12, **synced with the built system 2026-11-13** (DOC-SYNC: cookies and revocation, trusted device, body limits, healthz, CSP, service user and sandbox, queued, Default profile label, usage pending, compact outcomes, insert position rule, FR.25.40); awaiting Architect review (not committed)
- [DONE] CORE-A foundation (FR.25.06, FR.25.07, FR.25.31–FR.25.34, FR.1.8, FR.1.17, FR.3.3)
  - [DONE] `TdcpDispatcher` extracted from `TdcpServer`, remote-callable flag, `TdcpTransport`, `IRemoteRpcModule`, shared JSON options, `client.hello`
  - [DONE] `IRemoteEventBus` (publish, coalesce) and `RemoteNotificationPublisher`, `ITreeVersionTracker`
  - [DONE] Stable `NodeId` for Directory and Group nodes (FR.1.17)
  - [DONE] Parser fix: only real headers end an entry (FR.3.3 amended); `JsonlWriteBackPlanner` tests unchanged and green
  - [DONE] Reference-counted running flag, `TurnController` reports desktop turns (FR.1.8 amended) — the two `TurnController` calls are not unit-tested; see the manual desktop checks below
  - [DONE] `ISessionActivityService`, `ISessionStateBuilder`, state DTOs
  - [DONE] `SessionFileRewritten`, `ISessionEpochTracker`, `IDaemonClient.SessionSettingsChanged`
  - [DONE] `Constants.Remote`, DI in `App.axaml.cs` (minimal, never throws at start)
- [DONE] Tree and lists (FR.25.09–FR.25.15): `tree.snapshot`, `tree.workers`, `tree.search`, `tree.createSession` (placement, one save, desktop inserts after the preceding session), `recent.list`, `recent.hide`, `tags.search`
- [DONE] Session and turns (FR.25.16–FR.25.25, FR.25.33): `session.get` (`lastUsed`), `session.entries`, `session.entry`, `session.send`, `session.stop`, `session.setFavorite`, `session.setStreaming`, `attention.list/reply/dismiss` (service moved to Core), `catalog.get`, `usage.get`; `TurnSource.Web`, per-turn model/effort/profile, profile stamp on every headless USER entry
- [DONE] Compaction to Core (FR.25.26, FR.11.6): `ISessionCompactionService` moved out of `TurnController`, `session.compact`, desktop Auto-Compact uses it; behaviour unchanged
- [DONE] Relay Connector (FR.25.35–FR.25.37): `RelayConnectorService`, `IRelayConfigStore` (DPAPI `web-relay.dat`), status, Settings section "Web access", start/stop without restart
- [DONE] Tessyn.Web server (FR.25.03–FR.25.06, FR.25.28, FR.25.29, FR.25.35, FR.25.38): auth, throttling, CSRF header, allowlist, `DaemonLinkHub`, `/api/rpc`, `/api/events`, link endpoints, headers, `/healthz`, CLI verbs, `Tessyn.Web.Tests`, `deploy/` assets
- [DONE] SPA (FR.25.08–FR.25.30): React app, mock mode, Tree/Recent/Tags tabs, Session and Focus views, Settings sheet, usage strip, offline and resync, PWA; Vitest and Playwright tests, screenshots
- [DONE] E2E tests (TC.WEB.69–TC.WEB.71, TC.WEB.96): `code/Tessyn.Web.E2E.Tests` (real connector, real server, real Core, fake `claude`; full-stack UI run with `TESSYN_FULLSTACK=1`); the three web projects added to `TessynDesktop.sln`
- [DONE] Deployment (FR.25.38): DNS A record, nginx vhost, certbot (expires 2027-02-10), directories, systemd unit, first publish and upload, health check; fleet `server-matrix.md` updated
- [DONE] Security review and hardening (FR.25.03–FR.25.05, FR.25.38; review `96-review-security`): login/logout CSRF header fix, dedicated `tessyn-web` service user and unit sandbox, markdown/CSP hardening, `__Host-` cookies with 14-day idle and 30-day absolute lifetime, security stamp and logout-everywhere, trusted-device cookie, atomic throttle, body limits, public vs loopback `/healthz`, nginx `X-Forwarded-For` overwrite and 4 MB limit, drafts cleared on logout, https-only tag links; redeployed and verified (95/95 server tests)
- [DONE] Core review (`97-review-core`) and its fixes (`101-core-fix`): activity cache parses only new bytes (cold parse capped at 4 MB), draft stamp cache, `turn.completed` flushes pending session notifications, `OpenDaemonRunning` moved before the `try`, dispatcher no longer maps stray Format/Json/Cast exceptions to `-32602`, `recent.hide` refreshes the desktop dropdown, `session.compact` uses `ITurnOptionsResolver` (unknown model `-32602`); six flaky tests made deterministic; 1,640 core tests green, 12 loaded runs stable
- [DONE] Merge the `web-client` branch work (Core, `Tessyn.Web`, `Tessyn.Web.Tests`, `Tessyn.Web.E2E.Tests`, ClientApp, deploy assets) into master — merged locally 2026-11-13 (`46d5e9d`, not pushed) so the next app restart picks the build up; done before the Architect's review of these docs, which is still open below
- [DONE] Final redeploy of the server and SPA (after the polish pass); live site serves the final bundle
- [DONE] Desktop restarted by the Architect 2026-11-13; relay link online; web app confirmed working
- [DONE] Portrait overflow on iPhone (Architect's report 2026-11-13; FR.25.08): WebKit grids grew to their widest child (tag chips, long URLs, wide blocks) and the settings sheet took its selects' width — `minmax(0,1fr)` columns + `min-width: 0`, wrapping, self-scrolling code/tables, one-row scrolling tag strip under 600 px, sheet fits the screen; Playwright webkit 390/375 + chromium 390 projects assert no horizontal overflow after every step (`a718eab`); live check over 52 real sessions at 390 and 375 px: no overflow
- [ ] Review of these documents by the Architect (FR.25, UC.WEB.01, TC.WEB.01, tdcp-spec §8, operations guide, glossary)
- [ ] Desktop restart with the connector (full suite green; web access is pre-provisioned in `%AppData%\TessynDesktop\web-relay.dat`, so nothing needs enabling — Settings → Web access should show "Connected since …")
- [ ] Manual desktop checks of the UI-project changes that have no unit tests (TC.WEB.101–TC.WEB.105): favourite and streaming refresh, tree insert position, interactive turn running flag (also two queued sends), profile name on scheduled/Telegram USER bubbles, Focus Reply/Send answers, Settings → Web access, auto-compact
- [ ] Manual pass on the iPhone (TC.WEB.72–TC.WEB.83, TC.WEB.97–TC.WEB.100) against the deployed site, including the first positive login on the live site, logout-everywhere and the device cookie
- [ ] Follow-ups to decide with the Architect: second factor (TOTP) at login (FR.25.39); push notifications to the phone; wrap the SPA as an iOS app
- [ ] Follow-up: nginx `limit_req` on `/api/auth/login` and `/link/` (needs an `http`-level zone in the shared nginx config)
- [ ] Follow-up: encrypt the Data Protection keys at rest (today only `tessyn-web` can read them; startup warns "No XML encryptor configured")
- [ ] Follow-up: write-back of tool lines in Core (the TXT/JSONL write-back stays desktop-side)
- [ ] Follow-up: stop a desktop-interactive one-shot turn from the web (`session.stop` cannot cancel it; its cancellation lives in `TurnController`)
- [ ] Follow-up: virtualise long transcripts in the SPA (today 50-entry pages with **Load earlier**)
- [ ] Manual check of the UI-project parts of the core fix (not unit-tested): hide a session in the web Recent and confirm the desktop's Recent dropdown updates (`SessionNodeViewModel.RefreshSettingsFromModel`); the `TurnController` move of `OpenDaemonRunning` (TC.WEB.103)
- [ ] Follow-up: a coalesced `session.changed` already firing while `turn.completed` flushes can still land just after it (small known gap; clients handle it, FR.25.32)
- [ ] Follow-up: add `InternalsVisibleTo Tessyn.Web.E2E.Tests` to `Tessyn.Web.csproj` (the E2E project reaches `Program` through `PasswordHasher`); decide on `RaiseSessionSettingsChanged` for desktop-UI favourite/streaming changes (today only the daemon setters and `recent.hide` raise it)

## Phase 41 — Tag search for sessions as cmx MCP tools (FR.24.15, FR.15.13)

Sessions get the Tags tab's flow: `search_tags` finds tags (FR.24.11 matching and order, FR.24.13 roll-up and scope), and `list_sessions` gains a `tags` filter (OR) for the sessions carrying them. Reuses `SessionTagSearch` and the tag index builder. Use cases UC.TG.24–UC.TG.25; test cases TC.TG.49–TC.TG.54.

- [ ] `ISessionTagService.Parse` — FR.24.4 forms to canonical keys with the current workspace map, no learning (FR.24.15)
- [ ] `search_tags` tool: arguments, rows, order, carriers, output text, description (FR.24.15)
- [ ] `list_sessions` `tags` argument: parse, OR filter by top-level carrier, errors (FR.15.13, FR.24.15)
- [ ] Tests TC.TG.49–TC.TG.53 (FR.24.15, FR.15.13)
- [ ] Manual TC.TG.54 against the Tags tab after an app restart (FR.24.15)

## Phase 42 — WPF programme (plan: `docs/refactoring/wpf-programme-plan.md`)

Status copied from the plan and the worker reports in `.wpf-work/` as of 2026-11-15 (evening, after the merges up to `dc2493b`). The plan holds the ids (0.x, P1.A-K, 2.x ...) and the decisions P1-P13 and A2-A20; this section only tracks what is done and what is next. Requirements: NR.1, NR.2, NR.4, NR.5 (amended 2026-11-15), FR.12.27-12.28, FR.13.15, FR.15.14, FR.23.18, FR.26, FR.31. NR.3 changes when the persistence split (P1.K) is built.

### Done
- [DONE] Phase 0 relief and baseline: .NET 10 (0.1), logging (0.2), sweep off the UI thread (0.3), bounded session cache (0.4), tail-read on switch (0.5), robustness fixes (0.6), instrumentation (0.7), link fidelity (0.8, FR.26.1), ISSUE.016 (0.9), startup scans (0.10)
- [DONE] P1.A local SSE push parity; P1.B event log with resume; P1.C hello capabilities, `daemon.json`, DPAPI token, Origin and 401 checks; P1.D contract tests (reports 60, 120-122)
- [DONE] P1.E content store with persisted entry ids (report 90); P1.F entry ids, `seq`, `entries.appended`; P1.G O(1) `session.get` and loopback `session.headers` (report 170)
- [DONE] P2.A `TessynDesktop.Protocol` and `TessynDesktop.Client` (report 130)
- [DONE] WPF MVP on master: shell, virtualized tree, WebView2 transcript, send/stop, client state, `run-wpf.ps1`, WPF E2E project with `--test-window` (reports 140, 220)
- [DONE] Focus references step 1: refs on Focus items, quote resolution, file handles, `file.read`, `file.preview`, FileAccess policy, `aroundEntryId` (FR.23.18; report 230, review 250)
- [DONE] Native Windows 11 Fluent look for the WPF client, merged `a2d4698` (report 240)
- [DONE] Docs applied for decision A10 (this phase section, NR.1/2/4/5, FR.26, FR.31, glossary, `tdcp-spec.md`, `claude.md`), merge `5d12bff`
- [DONE] P1.I turn engine in Core (rollout 2), merged to master after the final review (reports 180, 210). The live restart and the stop-ship checks B.1 stay with the Architect (Focus item A15, see In progress)
- [DONE] Attachments, daemon side and web upload (FR.31.1, FR.31.3, FR.31.5-31.9): per-profile storage, `attachment.import`, `attachment.list`, `attachment.fetch`, one-time link blobs, limits (2 concurrent uploads, blob quota, timeouts), the A11 working-directory default with the one-time `ModeRevision` migration (A16), `mediaPreviewHosts` (A13), CSP; merge `98fa1f4` (reports 300, 300b, 310b)
- [DONE] Tessyn Web refs UI: Focus refs with jump and Back, file preview sheet, gated media previews, local-path chips, the attach button (FR.23.18, FR.26.4, FR.26.5, FR.31.3); merge `b59b14f` (reports 290, 290b)
- [DONE] Web deploy (A19): master `405feef` live on tessyn.vvinogradoff.com, nginx `/api/attachments` block applied (repo `12de7fb`); uploads answer a clear error until the desktop runs rollout 3
- [DONE] ISSUE.013 daemon side (A3, A18): ProfileId pins, resolver, `profile.switch` (loopback), `send_to_session` `migrate`, R3 migration, R7, R9; merge `9fa7cd6` (reports 320, 320b, 320c). Open parts are under Next
- [DONE] Session search index upkeep (FR.13.15, A5, A16, A17): rowid map, immediate transactions, map audit, orphan purge that keeps tree sessions with guards and a 50% cap, optimize, vacuum and checkpoint policy, throttled startup pass; merge `f57d404` (reports 330-330d)
- [DONE] WPF Focus view with references (jump, Back), preview pane, transcript media previews with a host-side media proxy, local-path chips, allowlisted external open (FR.23, FR.23.18, FR.26.4, FR.26.5; A9, A13); merge `dc2493b` (reports 340-340c)
- [DONE] Docs for the 2026-11-15 merged work (decision A20: FR.31, FR.13.15, FR.12.27-12.28, FR.15.14, FR.23.18, FR.26.4-26.5, `tdcp-spec.md` section 9.8, glossary, ISSUE.013 status, this section); branch `docs/2026-11-15-merged-work`, report 370, merge is the Architect's

### In progress
- [ ] Restart into rollout 2 and the B.1 stop-ship checks (Focus item A15); smoke checklist and rollback in plan Appendix B. Rollout 3 (attachments, ISSUE.013, index upkeep) follows in one more restart (plan Appendix C)
- [DONE] Rollout 1 live check by the Architect (restarted onto rollout 1 on 2026-11-15; works)
- [DONE] WPF drag-and-drop and file mode for attachments (FR.31.2, FR.31.4 desktop part; worker 350): drop or paste inserts full paths, file mode copies through `attachment.import` (merge `f139a19`)
- [DONE] Low-findings batch from the reviews (worker 360, merge `e05a957`), plus AngleSharp 1.5.0 for GHSA-pgww-w46g-26qg (`830c88e`). The web-server and SPA parts go live with the next web deploy

### Next
- [ ] P1.H selection as client state (docs only)
- [ ] P1.J complete the wire: tree mutation, global search and import, profiles incl. ISSUE.013 `profile.switch`, settings sections, schedules, drafts, `attention.listAll`, `daemon.health`
- [ ] P1.K persistence split (P6, P7): then amend NR.3
- [ ] ISSUE.013 remainder: R4 shared project memory, R6 connector diff, the R1 cascade dialog and the R5 tree badge in WPF (with a `profile.switch` wrapper in `ITessynClient`), `ProfileId` read in the WPF profile dropdown; a `claude auth status` pre-flight is an open question
- [ ] Index upkeep: the WPF host starts the upkeep and registers `ITreeSessionIdSource` (X9, with Phase 4); incremental append for growing JSONL is a possible follow-up
- [ ] FR.25 amendment for `file.read`, `file.preview`, `aroundEntryId` and the attachment methods (the web contract is 24 methods since 2026-11-15; the FR.25 draft is the other session's)
- [ ] Previews, follow-ups: a Settings screen for `MediaPreviewHosts`; a cancel control and progress for video downloads; a visual check of previews on an unlocked screen, also in dark mode and behind a proxy (the media proxy uses no system proxy)
- [ ] WPF Focus view, remainder: the Closed history and the Decisions expander (FR.23.14), a cross-session Focus list, the attach UI (FR.31.2, see In progress)
- [ ] Phase 2 remainder: prompt input, streaming, drafts, selectors (2.6); own run folder (2.3)
- [ ] Phase 3 parity (3.1, keeping the screensaver and Recent tab and dropping the items listed in A8), browser pane (3.2), link chips (3.3, FR.26.2-26.3)
- [ ] Phase 4 daemon out of process, a per-user process at logon (A6); remove Avalonia (4.1-4.5)
- [ ] Phase 5: multi-screen (A7), output modes, helper LLM, agent-driven browser pane

## Requirements batch and restructure (2026-11-17, branch `docs/requirements-batch`)
- [DONE] Requirements split into `docs/requirements/` (index, ID-MAP, one file per area); `requirements.md` is the entry page; every existing ID and paragraph preserved (script output in `.wpf-work/486-docs.md`)
- [DONE] Batch text: FR.1.18-1.27, FR.2.6-2.11, FR.6.5-6.8, FR.9.9-9.11 (FR.9.5 superseded), FR.11.14, FR.12.30-12.34, FR.14.13, FR.20.10, FR.21.25, FR.23.20-23.23, FR.24.16-24.18, FR.25.41, FR.32 (new area), NR.6-7; tdcp-spec section 10; glossary terms
- [DONE] Use cases and test cases: LP, TR, IN, CL, SH, TA, FC, HS
- [ ] Architect review and merge of the branch
- [DONE] FR.24.18 range (8-40), defaults (WPF 14, Avalonia 11), where and when it applies, import not carried; FR.24.16 and TC.TA.01 aligned with the built tag area (branch `docs/tag-font-size`)
- [ ] Open questions (see `.wpf-work/486-docs-plan.md` section 4): dropdown project placement, automated-input label, colours per theme, FR.24.16 number
- [ ] Copy NR.6 (E2E running) into `CLAUDE.md` if wanted (Architect's file)

## Sunset of the previous desktop client (2026-11-17, branch `docs/sunset-avalonia`)

- [DONE] Requirements, use cases, test cases, glossary and features reworded: WPF is the desktop client; `code/TessynDesktop` is described only as the daemon host (`TessynDesktop.exe --background`)
- [DONE] Dropped items listed in `docs/requirements/Out-of-Scope.md`; withdrawn IDs marked: UC.HS.02, TC.HS.08, TC.TA.10, TC.TA.14, TC.FC.10, TC.FV.20, TC.TG.19, TC.TG.20, TC.TG.21 (no ID renumbered)
- [DONE] Sunset notes added to `docs/refactoring/wpf-programme-plan.md`, `refactoring-plan.md`, `structure-notes.md`, `tdcp-spec.md`
- [ ] Architect: confirm the dropped list (the `--chrome` toggle, host takeover, key bindings without a WPF command, tag cloud default 11, Send answers placement)
- [ ] Architect: take the proposed `CLAUDE.md` text from `.wpf-work/494-sunset-docs.md` (E2E section, build and run-folder notes, `[Publish-WPF]`)
- [DONE] Architect decided (A47): the one-time settings import (FR.32.4, UC.HS.05, TC.HS.11) and the `avalonia-ui` section are removed; branch `chore/remove-avalonia-window`
- [ ] Manual list for WPF: Ctrl+Enter in Decisions cards and the narrow-window title check (was TC.FC.10); the tooltip wording of TC.TG.21 steps 3–5; confirm the carried-over manual steps of TC.FV.21–40, TC.TG.22–54 and TC.RT.02–10 against WPF
- [ ] Code follow-ups (not done here): tests that still assert the second tag cloud default (TC.TA.16) or the host takeover (TC.HS.08); retire `TessynDesktop.Tests` cases of the previous window; `docs/session_resume_notes.md`, `docs/shell_commands.md` and `docs/issues/*` still carry the old UI's name as history
## Phase 43 — Top-level sessions created by a session; the session's model and effort (FR.15.15, FR.12.35, FR.16.6)

Plan: `.wpf-work/root-sessions-plan.md`, approved 2026-11-18 (Focus A1–A3; A3 folds sticky picks into this work). Branch `feat/create-session`, worktree `../Tessyn-wt-rootsess`.

- [DONE] Docs: FR.15.15, FR.12.35, FR.16.6, the FR.25.24 row, tdcp-spec 10.A9, glossary (Top-level Session, Session model and effort, Sticky pick), UC.15.4, UC.ME.01–ME.03, TC.15.8–15.9, TC.ME.01–ME.05
- [DONE] `SessionNodeModel.Effort`; the shared model and effort rule with sticky picks (`ISessionModelSettings`) in the engine turn, headless turns, compaction, `lastUsed` and the caller's tier (FR.12.35, FR.16.6)
- [DONE] Registry: create a top-level session right after an anchor or last in a container, with its settings, in one step (FR.15.15)
- [DONE] `create_session` tool: arguments, placement, settings, guardrails, first prompt, result text; the tool in `NoWorkflowTool` and the `cmx-orchestration` skill (FR.15.15)
- [DONE] Tests: TC.15.8 and TC.ME.01–ME.04 (Core), TC.15.9 and TC.ME.05 (WPF E2E)
- [DONE] Review (`.wpf-work/rootsess-review.md`: SHIP; M1 sticky-pick reset, L1-L3, L5, L6 fixed), merge `f4df779`, all suites green: Core 3964, WPF 1812, Web 146, Web E2E 24 (+1 skipped), WPF E2E 103/103
- [DONE] After the restart onto the build (2026-11-19): created "Root level sessions" (Opus, Max, Default profile, streaming, sound) right under "Load session output" (manual UC.15.4)

## Phase 44 — Multi-monitor preview windows (FR.27, FR.29)

Plan: `.mm-work/00-plan.md` (session "Multi Monitor Support"). Docs approved by the Architect 2026-11-18 (`a777289`); built on branch `wpf/preview-windows`, merged to master as `1d07de9` and built in the main tree 2026-11-18.

- [DONE] Docs: FR.27, FR.29, FR.6.10, amendment rows in FR.23, FR.24, FR.26, glossary, UC.PW.01, TC.PW.01 (FR.27, FR.29, FR.6.10) — approved and committed
- [DONE] Core: `previews` and `previewWindows` settings with the defaults, pattern matcher, monitor watcher with the scripted seam, placement planner (FR.29.2, FR.29.3, FR.29.5, FR.29.6, FR.29.10, FR.29.13)
- [DONE] Embedded browser: persistent profile, navigation policy, popups, controls, permissions, downloads, clear data (FR.27.1–27.9)
- [DONE] Router and preview windows: router with the launcher decorator, group and pinned windows, window chrome with Pin and Auto-close, placement save and restore (FR.29.4, FR.29.5, FR.29.6, FR.29.7, FR.29.8, FR.29.9, FR.29.11)
- [DONE] Reopen preview windows with their items after a restart (FR.29.11): save the list of open windows in `previewWindows`, reopen group and pinned windows once connected, `file.preview` for transcript paths (TC.PW.41, TC.PW.55–TC.PW.63)
- [DONE] Title bar Monitor toggle (FR.6.10, FR.29.1)
- [DONE] Settings → Previews tab: groups list, validation, Reset to defaults, Forget window positions, Clear browser data, close guard (FR.29.2, FR.27.8, FR.4.7)
- [DONE] Wiring: transcript paths and links, Focus file and url references, session tag chips, links in markdown previews and Focus card text, session switch and Focus item closing (FR.29.4, FR.29.9)
- [DONE] TIFF decoding for pane and windows; CSV keeps the text view (FR.29.12)
- [DONE] Unit tests: matcher, placement planner, monitor watcher, router with a fake window factory, navigation policy, view models (TC.PW.03, TC.PW.06–TC.PW.10, TC.PW.17–TC.PW.19, TC.PW.27, TC.PW.28, TC.PW.30, TC.PW.35, TC.PW.38, TC.PW.40, TC.PW.47, TC.PW.51, TC.PW.52)
- [DONE] E2E with `--test-monitors <n>` through `tools\e2e\Run-WpfE2E.ps1` (TC.PW.01, TC.PW.02, TC.PW.05, TC.PW.07, TC.PW.08, TC.PW.11, TC.PW.12, TC.PW.14–TC.PW.16, TC.PW.20–TC.PW.22, TC.PW.25, TC.PW.26, TC.PW.31–TC.PW.34, TC.PW.36, TC.PW.37, TC.PW.41, TC.PW.42, TC.PW.44, TC.PW.49) (FR.29.13)
- [DONE] Manual list for the Architect: real second monitor and display changes, real Slack sign-in, downloads, popups (TC.PW.04, TC.PW.23, TC.PW.29, TC.PW.39, TC.PW.46, TC.PW.48, TC.PW.50, TC.PW.53, TC.PW.54)
- [DONE] Review (separate reviewer), fixes
- [DONE] Merge master into the branch, build, run all five suites (TessynDesktop 3964, Web 146, Web E2E 24 + 1 skipped, WPF 2215, WPF E2E 126), merge to master (`1d07de9`), main-tree build
- [DONE] Architect feedback: typeable address, file controls in the title bar, resizable edges (FR.27.10, FR.29.14, FR.29.15; TC.PW.68–70; branch `wpf/preview-window-polish`)
- [DONE] The Architect restarted WPF into both builds (`1d07de9`, then `cd82193`) and accepted the feature in use on two monitors (2026-11-18)
- [DONE] Feature summary `docs/features/preview-windows.md` (approved 2026-11-18)
- [ ] Tick the MANUAL rows of TC.PW.01 one by one (sign-in persistence across restarts, popups, downloads, unplugging a monitor, mixed DPI; list in `.mm-work/07-review.md` 'Manual checks')
- [ ] E2E for TC.PW.11, 21, 26, 31, 34, 49 and the remaining TC.PW.16 sources (tag chip, markdown-preview link, Focus-card-text link)

### Round 2 — preview improvements (Architect feedback 2026-11-19; branch `wpf/preview-improvements`)
- [DONE] Relative paths in the session output are Ctrl+clickable, with inline image and video previews; the daemon resolves them against the working directory (FR.26.7; UC.LK.07, TC.LK.26–35; branch `wpf/relative-paths`)
- [DONE] Readable Markdown tables: no column narrower than its longest word, wide tables scroll in their own box, Focus column widths follow the content (FR.2.14; UC.MT.01, TC.MT.01–05; branch `wpf/tables-closed-refs`)
- [DONE] Expanded closed Focus items show and open their references; a preview from a closed item is not tied to it (FR.23.29; UC.FC.04, TC.FC.11–13; branch `wpf/tables-closed-refs`)
- [DONE] Preview windows remember their actual (snapped) rectangle and keep their size across monitor scales (FR.29.16; TC.PW.71–76; branch `wpf/preview-placement-snap-dpi`)
- [DONE] Separate review (`.mm-work/30-review.md`) and fixes on all three branches
- [ ] Manual checks: Snap to a half, quarter and a Snap layout, then reopen (TC.PW.71); a window saved on a 100 % monitor reopened on a 150 % one (TC.PW.72); a Focus card with one very long cell
- [DONE] File paths in Focus card text are Ctrl+clickable; the daemon checks the path against the item's title and body (`file.preview` with `itemId`, tdcp-spec 10.A11) (FR.23.30; UC.FX.03, TC.FX.23–32; branch `wpf/focus-card-paths`, merge `66d826e`; needs a daemon restart)
- [DONE] AvalonDock spike: WebView2 works docked, tabbed, floating and auto-hidden, 54/54 checks (`.mm-work/40-spike.md`, branch `spike/avalondock`)
- [DONE] Docked previews: requirements FR.29.17–FR.29.26 approved with the AvalonDock dependency and six decisions (2026-11-19)
- [DONE] Docked previews, stage 1: AvalonDock in the main window (the session pane as the central document, the side preview pane replaced by the default Preview panel in both modes), the `previewDock` settings, the router's docked target, one panel per group with Pin and Auto-close (FR.29.17–FR.29.21, FR.29.25; merge `6c1b968`); the session area's tab strip shows while a panel shares it (TC.PW.104, merge `dc41941`)
- [DONE] The whole WPF UI as docked panels: option A chosen (A26), requirements FR.6.11–FR.6.22 approved with seven decisions (A28)
- [DONE] Docked shell, stage 1: the left panels, the Session view, Focus as a panel, layout memory, Reset layout, the Panels menu, the chevron, compact chrome, keyboard, test seam (FR.6.11–FR.6.20, FR.6.22; branch `wpf/docked-shell`, merge `5c91a24`; review fixes F1–F9; all five suites green, WPF E2E 144/144 with `WpfDockedShellE2ETests`). The test seam reports the panels' state in the log; the programmatic test hook of FR.6.22 (dock, tab, float, auto-hide, slide-out by calls) moves to stage 3 together with FR.29.26
  - [ ] Manual checks (TC.DS MANUAL rows): click into the transcript right after a layout change, Ctrl+F from every panel, the Recent dropdown, a small window, the slide-out (Esc, edge tab), a floating Focus (reply box, Ctrl+Enter, raise over other apps), theme switch, screensaver with a floating panel, idle CPU against the perf baseline
  - [DONE] Panel tabs have no UI Automation name (`AvalonDock.Layout.LayoutAnchorable`); name them after the panel (stage 3: bound to the panel title in the tab styles)
- [DONE] Docked shell, stage 2: Tessyn's light and dark colours for the docking chrome (FR.6.21; takes over FR.29.24): one docking theme set once, per-mode colour dictionaries swapped with the app theme, flat tabs with the accent line (branch `wpf/shell-theme`; integrated on `wpf/docked-shell-23`)
- [DONE] Docked shell, stage 3: the remaining docked-preview items (restart of panels, auto-hide behaviours, floating panels across scales; FR.29.19, FR.29.22, FR.29.23), the programmatic test hook (FR.6.22, FR.29.26) and the test-window guard for floating panels (branches `wpf/dock-panels`, `wpf/dock-testhook`; QA and review fixes 1–9 on `wpf/docked-shell-23`; all five suites green, WPF E2E 175/175; the WPF unit clipboard test `TC_FX_02` failed only because Windows was locked; rerun unlocked 2026-11-20: green)
  - [ ] Manual checks: two monitors at 100 % and 150 % (float Sessions and a preview, restart, same monitor and size; then with the second monitor unplugged); Esc and click-away over a web page in a slide-out; a new item for an auto-hidden panel keeps the composer's focus; day/night with a floating panel, the slide-out, the drop guides and the tab overflow menu open; the screensaver cover with a floating panel; idle CPU 2 minutes after dragging panels
  - [DONE] FR.6.18 wording: preview panels' places are kept in `previewDock` (Focus A32; merge `d0ef165`)
- [DONE] The Focus panel's header (FR.6.23; UC.DS.13, TC.DS.27–40): Delete, the editable name, Running / Idle and the star in the Send answers bar, the same space as the Session view header's first row, 8 px bottom padding; a Session button right of Send answers; Ctrl+1 Session, Ctrl+2 Focus (Architect request 2026-11-20 after using the docked shell; branch `docs/focus-header`, integrated on `wpf/focus-header-int`)
  - [DONE] Docs: FR.6.23 approved (A34) with the Session button and the Session shortcut; default keys A35
  - [DONE] Code: one identity view shared by both headers (`Views/SessionIdentity`), rename state per header, Send answers and Session at the right end, `view.showSession` / `view.showFocus` keys with tooltips that follow a rebinding
  - [DONE] Tests: TC.DS.27–40 (view tests, E2E `WpfFocusHeaderE2ETests`); MANUAL: double-click rename, real Ctrl+1 / Ctrl+2 presses, the look in a floating Focus
- [DONE] Fix: links in Focus card text did nothing (the docking focus guard and the slide-out closer threw on a `Hyperlink`; reported with https://linear.app/hardstop/issue/HSE-233 on 2026-11-20); one ContentElement-safe tree walk, handlers never throw (branch `wpf/fix-hyperlink-focus`)
- [DONE] Tests: the WPF unit run could hang on a dead `Application` dispatcher (AvalonDock's `FocusElementManager`); one pumping `Application` for the run and a 2-minute limit per STA run; the pipe ACL test expects the token owner (elevated: Administrators)
- [DONE] The settings bar in the Focus panel (FR.6.24; visibility shared with the Session view's toggle, A36 option b) and the profile name in the closed Recent dropdown (FR.1.33; badge and chevron keep their places at any width); per-view checklist popup state (branch `docs/focus-settingsbar`, integrated on `wpf/round5-int`)
- [DONE] Open a link in the system browser (FR.26.9, A38 option 2): Ctrl+click on Focus card links, url references and session tag chips; Ctrl+Shift+click on transcript links; right-click "Open in system browser"; the Tags panel's "Open in browser" never routed (branch `docs/force-system-browser`; worker B1 stopped on a usage limit, B2 finished it; TC.DS.23 cold-run race fixed in the test)
- [ ] Back to the Session view when the newly shown session has no open Focus items (FR.6.25, A39): built and merged 2026-11-21 (branch `docs/focus-autoswitch`; unit tests `FocusAutoSwitchTests`, WPF unit suite 2739 green); merged before its WPF E2E run by the Architect's choice (A41, option 3)
  - [ ] Run the WPF E2E (`WpfFocusAutoSwitchE2ETests`, TC.DS.48–50, 53, 54, and the whole project) once the daemon runs elevated again (Settings → Startup → Restart daemon elevated; the daemon has run normally since 2026-11-20 23:42, FR.32.10 default off)
  - [ ] Rerun the 14 Core junction tests (`FocusRefsRecheckTests`, `FocusRefsPlansTests`, `FocusRefsSecurityTests`, `AttachmentHardeningTests`) elevated: they need the right to create links and fail with access denied in a normal shell (master too)
- [DONE] Docked previews, stage 2: restart, mode changes, auto-hide behaviour (slide-out on a new item, Esc and edge-tab close), floating panels with the FR.29.16 scale rules (FR.29.19, FR.29.22, FR.29.23) — built as docked shell stage 3
- [DONE] Docked previews, stage 3: Tessyn light/dark theme for the docking area (FR.29.24); review, E2E, manual checks (TC.PW.77–102) — built as docked shell stage 2; the manual checks are listed under stage 3 above

### Round 3 — HTML previews (Architect request 2026-11-19; branch `docs/html-preview`)
- [DONE] HTML previews rendered with a Source toggle (FR.26.8; UC.LK.08, TC.LK.36–53; branch `wpf/html-preview`, review A2 and fixes A3, integrated on `wpf/docked-shell-23`)
  - [DONE] Docs: FR.26.8 approved with option 1, Static (A31)
  - [DONE] Code: render `.html`/`.htm`/`text/html` isolated in the preview pane's renderer (sandboxed frame with its own CSP), Source toggle, link routing, `CanToggleSource` for html
  - [DONE] Tests: TC.LK.36–53 (unit/view, E2E `WpfHtmlPreviewE2ETests`; MANUAL: look and selection)
  - [DONE] Open in default app offered for html and htm (decision A33, amends the FR.23.18 allow-list: the cache copy opens in the default browser, where its scripts run); the preview pane has no Ctrl+wheel zoom (FR.26.8, UC.LK.08, TC.LK.51, TC.LK.52, TC.LK.54; branch `wpf/html-open-default`)

## Phase 45 — The daemon elevated, WPF normal (FR.32.10–FR.32.14); paste of Explorer files (FR.31.2)

Architect decision 2026-11-19 (Focus A1): WPF always runs normally; the daemon host runs elevated only on request. Docs approved by the Architect 2026-11-19 (Focus A3): FR.32.10–FR.32.14, UC.HS.08, TC.HS.23–TC.HS.30, tdcp-spec 10.A10.

- [DONE] Ctrl+V of files copied in Explorer did nothing (FR.31.2): a TextBox turns Paste off without text on the clipboard, so `DataObject.Pasting` never came; the input now takes over the Paste command for a file list without text
- [DONE] Docs approved by the Architect (FR.32.10–FR.32.14, UC.HS.08, TC.HS.23–TC.HS.30, tdcp-spec 10.A10)
- [DONE] Daemon: `client.hello` `elevated`; the exit event can be signalled by the User's normal processes; the tray messages pass UIPI on an elevated host (FR.32.12, FR.32.14)
- [DONE] WPF: setting *Start daemon elevated* in Settings → Startup; the launcher starts the host through the administrator prompt; declined or failed prompt starts it normally once, with the notice (FR.32.10, FR.32.13)
- [DONE] WPF: Restart daemon elevated and Restart daemon normal; the stale banner keeps the daemon's way; the status text and the "runs normally" banner; the build check of an elevated host (FR.32.11, FR.32.12, FR.32.14)
- [DONE] Tests TC.HS.23–TC.HS.29 (`DaemonElevationTests`, `UserSignalledEventTests`, `HelloTests`); built on branch `wpf/elevated-daemon`, merged to master as `4b979ef`; all five suites green
- [ ] Manual TC.HS.30 by the Architect (the administrator prompt cannot be scripted): a normal WPF with an elevated daemon confirmed 2026-11-19; still to check Restart daemon normal and elevated, the prompt, a decline and the tray
- [DONE] Feature summary `docs/features/elevated-daemon.md` (approved by the Architect 2026-11-19)
- [DONE] FR.32.15 banner when WPF itself runs elevated (decision A8, banner only): docs approved 2026-11-19 (A9); built on branch `wpf/elevated-wpf-banner`, merged as `60286f4`; all five suites green
- [DONE] Manual TC.HS.32 by the Architect, 2026-11-19 (an elevated start showed the banner, a normal start did not; both logged at 12:57)

## Phase 46 — Code references setting and session suggestions for `#` (FR.7.13, FR.7.14, FR.4.8)

Architect decision 2026-11-19. Docs: FR.7.13, FR.7.14, FR.4.8, tdcp-spec 10.A12, UC.CR.01-UC.CR.05, TC.CR.01-TC.CR.24 (draft, to be approved by the Architect). The query-with-spaces rule (FR.7.14) was confirmed by the Architect (Focus A2). Web client unaffected.

- [ ] Docs approved by the Architect (FR.7.13, FR.7.14, FR.4.8, tdcp-spec 10.A12, UC.CR.01, TC.CR.01, glossary rows)
- [x] [DONE] Setting plumbing: `CodeReferencesEnabled` in `AppSettingsModel` (default false), `GeneralSettingsDto` / `GeneralSettingsPatch` / `GeneralSettingsSection`, Settings > General checkbox "Code references" with hint (FR.4.8, FR.7.13)
- [x] [DONE] Daemon: `AutocompleteRpcModule` reads the setting per request; OFF: mode `session` from the session registry (tiers, 10-result threshold, workers and current session excluded, 15 max, short id, no lease or index wait); ON: unchanged (FR.7.14, FR.7.13)
- [x] [DONE] Daemon: `AutocompleteTriggerParser` session query rule (from `#` to the caret on the line, spaces allowed, not `##`) (FR.7.14)
- [x] [DONE] Daemon: `CodeIndex` skips symbol parsing for indexes created while OFF; existing indexes keep symbols until released; `##` and drive paths untouched (FR.7.13)
- [x] [DONE] WPF: the pre-filter lets an earlier `#` on the line through; popup shows `session` rows; accept inserts `session "<name>" (<shortid>)` (FR.7.14)
- [ ] (unit, contract, WPF VM tests DONE; WPF E2E TC.CR.23/TC.CR.24 written in WpfCodeReferencesE2ETests, compile, run pending) Tests TC.CR.01-TC.CR.24: parser, tiers and threshold, exclusions, spaces, no-match closes, ON keeps symbols, OFF keeps `##` and drive paths, setting persists and applies without restart, insert format, contract golden, WPF unit and E2E (UC.CR.01-UC.CR.05)
- [x] [DONE] Update `ComposerWireEnv` / `WpfComposerCompletionE2ETests` construction of `AutocompleteRpcModule` for the new constructor argument; update the settings enumeration tests for the new `general` member

## Phase 47 — Elevated runs requested by an agent (FR.15.16–FR.15.20, FR.23.31, FR.23.32, FR.32.16)

Architect decision 2026-11-20. Docs: FR.15.16–FR.15.20, FR.23.31, FR.23.32, FR.32.16, tdcp-spec 10.A13, UC.ER.01, TC.ER.01–TC.ER.65, glossary rows (draft, to be approved by the Architect). Motivation: `tools\e2e\Run-WpfE2E.ps1` needs an elevated caller (NR.6). WPF stays normal and the daemon stays as the User chose (FR.32.10).

- [DONE] Docs approved by the Architect 2026-11-21 (Focus A8), including the open questions (any command, no allowlist; test switch `--elevated-launcher=fake:<mode>`; the `ElevatedRunId` field in the attention ledger JSON; relay shows folder name, not path; agent cancels pending runs only; sibling worktrees by name only)
- [DONE] Core: `ElevatedRunService` (request record store under `elevated-runs\<id>\`, statuses and transitions under one lock, limits 3 per session and 10 total, 24 h expiry sweep, restart reconciliation, run-folder watcher, log lines) with `TimeProvider` and the root in the constructor (FR.15.18, FR.15.19)
- [DONE] Core: the workingDir rule (own dir, registered project, sibling `<project>-wt-*` worktree, real path, relative resolved) (FR.15.16)
- [DONE] Core: the fixed wrapper script (`Constants.ElevatedRuns.WrapperScript`) and the launch line (`powershell -EncodedCommand`; command, dir, seconds, run folder as data; `cmd.exe /d /s /c`; `output.log` cap 20 MB; `started.json`, `result.json`, `stop` marker, kill tree) (FR.15.19)
- [DONE] MCP: `request_elevated_run`, `cancel_elevated_run`, `list_elevated_runs` in `AgentMcpServer`; worker allowed; refusal when the daemon runs elevated (FR.15.16, FR.15.17)
- [DONE] Outcome delivery as a mailbox-style delivery with the `[Elevated run <id> ...]` header (generalise `AddOrMergeMailboxDelivery`), tail of 200 lines (FR.15.19)
- [DONE] Attention: `Ask` item with `ElevatedRunId` and `AttentionSource.ElevatedRun`; mirroring to the top-level supervisor; resolve all items on a final status; `resolve_attention` refusal; notification incl. worker request; ledger JSON field is additive (FR.23.31)
- [DONE] Guidance: `Constants.Instructions.ElevatedRunGuidance`, the `cmx-orchestration` skill paragraph, tool descriptions (FR.15.20)
- [DONE] TDCP: `elevated.*` methods and `elevated.changed` (loopback only), `attention.list` `action`, relay variant without paths, `elevatedRuns` capability, golden files (tdcp-spec 10.A13)
- [DONE] WPF: the card (facts, verbatim monospace command block, Copy, Run as administrator, Decline with note, launching, running with Stop and Output, closed outcome lines), deliberate-click rules, UIA names (FR.23.32)
- [DONE] WPF: `IElevatedRunLauncher`, `ShellExecuteElevatedRunLauncher` (runas), `FakeElevatedRunLauncher` (accept, decline, fail, hang); the test-only switch `--elevated-launcher=fake:<mode>` only with `--test-window` (FR.32.16; after the Architect's approval)
- [DONE] Web: the card read-only with "Approve on the PC" (FR.23.31)
- [ ] Tests TC.ER.01–TC.ER.63: unit, wrapper (real PowerShell, unelevated), contract, view model, WPF E2E, Web E2E (UC.ER.01–UC.ER.09) - worker 1 DONE: unit, wrapper, contract and client tests (TC.ER.01-TC.ER.50, 63; 146 tests); worker 2 DONE: VM and view tests (TC.ER.51-55), Web E2E over the full stack plus web unit tests (TC.ER.62), short id of the requester as list_sessions computes it; open: WPF E2E (TC.ER.56-61: written and compiled, not yet run; needs an elevated shell, `tools\e2e\Run-WpfE2E.ps1 --no-build --filter "FullyQualifiedName~WpfElevatedRunE2ETests"`)
- [ ] Manual TC.ER.64 and TC.ER.65 by the Architect (real prompt, stop, the E2E suite from a worktree)
- [ ] Proposal to the Architect: the `CLAUDE.md` E2E paragraph (wording in FR.15.20); `CLAUDE.md` is not edited by this phase
- [ ] Summary document `docs/features/elevated-runs.md` after the build (offered, not drafted)

## FR.33 — GPT sessions through the Codex CLI (draft 2026-11-22, Architect decision A1: native app-server engine)

- [DONE] Architect review of FR.33, UC.CX.01, TC.CX.01, tdcp-spec 10.A14 and the glossary rows; decisions D1–D7 in FR.33
- [DONE] User: install Codex 0.171.x and sign in with ChatGPT (winget `OpenAI.Codex`, ChatGPT Plus)
- [DONE] Spike FR.33.20 items 1–11 against a real Codex; FR.33 corrected with the answers (TC.CX.45; report `.codex-work/spike-report.md`). Open: npm and official-installer paths
- [DONE] Archive the 10 spike threads in `%USERPROFILE%\.codex` (Architect A7; `thread/archive`, now in `archived_sessions\`)
- [ ] Phase 1: the `ISessionEngine` seam with today's Claude code behind it, no behaviour change (FR.33.1, TC.CX.02). Built on `feat/fr33-engine-seam` (`9325f13`, review fixes `2a62e43`; review 0 blocker/0 major/3 minor, all fixed); pipelines not merged (not needed). **WPF E2E owed.**
- [ ] Phase 2a: Codex app-server client, DTOs, host, turn mapper, locator, in-process fake. Built on `feat/fr33-codex-client` (`413c0f9`, 89 tests); merged with phase 1 into `feat/fr33-codex` (`4c4ad9a`, worktree `Tessyn-wt-codex`)
- [ ] Phase 2b built on `feat/fr33-codex` (`15e6846`, 54 new tests, one live GPT turn OK); singletons `CodexHostPool` and `CodexSessionEngine` approved by the Architect (A8), config builder to Transient
- [ ] Phase 3 built on `feat/fr33-codex` (`0e6b9bd`, 60 new tests; live read check OK); singletons `CodexProfileService`, `CodexModelCatalog`, `CodexUsageService` approved by the Architect (A9); review of 2b+3: 0 blocker / 5 major / 9 minor, fixes running on `feat/fr33-codex-fixes` (worktree `Tessyn-wt-codexfix`), to be merged with 5a
- [ ] Phase 5a (TDCP 10.A14 daemon side, typed client API) built `747240f`; review fixes merged into `feat/fr33-codex` as `e1bd512` (Core 4304 + 14 junction, WPF 2739, Web 146, Web E2E 24/1 skip). tdcp-spec 10.A14 "As built" updated; `client.hello` `codex` status decided for all clients
- [ ] Phase 5b WPF built on `feat/fr33-wpf` (`1107c8b`, E2E `a7058f5`; WPF 2785, 46 new); merged with 5c into `feat/fr33-codex` as `e16706f`. Integration round `081d00c`: ChatGPT "Sign in again" in the status-bar flyout and the composer auth banner (FR.33.13); merged branch green (Core 4307 + 14 junction, WPF 2796, Web 156, Web E2E 33/1, ClientApp build + vitest 124). WPF E2E pinned for the Architect (elevated): quick Codex pass green (A10, 2026-11-23), full run in progress
- [ ] Merge master into FR.33: done on `feat/fr33-master-merge` (`fd456fa` + golden fix `643f595`; Core 4603 + 14 junction, WPF 2855, Web 157, Web E2E 37/1, vitest 157). WPF E2E on the merge: 192/201; the merge adds no failures. 5 flaky, 2 fail on master alone (`TCCR24`, `TC_DS_49_54`), 2 fail on FR.33 alone (`TC_CX_40` no tool lines in the live row, `TC_CX_41`). Fixed (`65ca66c`, `f949010`, `1cbf8a7`, `348e4fc`, `f4dabfd`, `ec1186c`, `87f115c`); final full run `da1a99e5` 199/201 (2 timing-flaky). Latest master `31ef9cc` merged as `524274f` (clean; non-E2E suites green). [DONE] master fast-forwarded to `524274f` (A20, 2026-11-23). [DONE] main-tree build at `524274f` (A21; the app installs on next close). [DONE] Tessyn Web deployed 2026-11-23 from master `524274f` (agents run the npm build, Architect decision A23); health OK, link online. Open: Architect commits the FR.33 docs drafts; manual TC.CX.43/44 with the real plan after the app restart
- [ ] Phase 5c Web built on `feat/fr33-web` (`9574bcf`; daemon `client.hello.codex` `7f4fcb0`; E2E harness `2f7a123`): Web 156, Web E2E 33/1 skip, vitest 124, Playwright 57. Note: the in-process fake app-server is copied into `Tessyn.Web.E2E.Tests/Harness/Codex/` (no csproj reference allowed) and must be kept in step. Deploy after the master merge (ask the Architect)
- [ ] WPF E2E for phases 1–5 (one elevated run by the Architect), then merge to master
- [ ] Phase 2 (overall): Codex engine: app-server host per profile, handshake, threads, turns, event mapping, stop, server requests, crash handling; fake app-server for tests (FR.33.6–FR.33.8, FR.33.11, FR.33.19)
- [ ] Phase 3: catalog (model/list, efforts per model), ChatGPT profiles (sign-in, pins, inherit rule, switch), plan usage, errors, GPT tiers (FR.33.2–FR.33.5, FR.33.10, FR.33.13, FR.33.14)
- [ ] Phase 4: MCP per thread (cmx and registry), instructions per engine, skill provisioning, orchestration rules, compaction (FR.33.9, FR.33.12, FR.33.15, FR.33.16)
- [ ] Phase 5: TDCP 10.A14, WPF (pickers, hidden toggles, Settings Codex and ChatGPT profiles), Web (FR.33.17)
- [ ] Tests TC.CX.01–TC.CX.42 (unit, fake, contract, VM, WPF and web E2E); manual TC.CX.43–TC.CX.44 with the real plan
- [ ] Summary document `docs/features/codex-engine.md` after the build (offer)

## Open in the OS default app (FR.26.10, branch wpf/open-default, 2026-11-25)
- [DONE] FR.26.10 Daemon: `AbsolutePath` on `FilePreviewResult` and on the Focus file reference (loopback only), tiff in the type map, relay refuses tiff
- [DONE] FR.26.10 Open policy as deny-list with group override; original launcher (checks, folder-select, fallback to the cache copy), logging variant for `--test-window`
- [DONE] FR.26.10 Preview groups: OS default option (model, settings row, router)
- [DONE] FR.26.10 Gestures: transcript Ctrl+Shift+click and path menu, Focus card text and file reference, preview buttons
- [DONE] FR.26.10 Tests TC.LK.68-TC.LK.85 (unit, page script; WPF E2E WpfOpenDefault* passed 2026-11-25, run 221415fc)
- [ ] Architect: approve the FR.26.10 docs amendments (FR.26, FR.23.18, FR.29, glossary, UC.LK.10, TC.LK.68-85)

## Phase — Session open: input focus, auto-Focus, path wording (FR.6.20, FR.6.25.6-9, FR.23.4, FR.23.10; Architect decisions 2026-11-25)

Branch `wpf/session-open-focus`. Docs (draft, uncommitted): FR.6.20 and FR.6.25 amendments, FR.23.4/23.10 wording, UC.DS.16-17, TC.DS.57-76.

- [DONE] WPF: the input box takes the keyboard focus after the user opens a session (tree, Recent, Tags, Recent drop-down, new session); deferred while a dialog or the Recent popup is open; not for agent-created, jump/Back, collapsed input, start-up restore unless the window is active (FR.6.20)
- [DONE] WPF: Focus comes forward once when the opened session has open critical/ask/todo/alert items and Focus is tabbed with the Session view; log line (FR.6.25.6-9)
- [DONE] Core: path wording in the guidance, the post_attention description and schema, the cmx-orchestration skill (Claude and Codex) (FR.23.4, FR.23.10)
- [DONE] Unit tests: SessionOpenFocusTests (TC.DS.57-73), AttentionPathWordingTests (TC.DS.74-76)
- [DONE] WPF E2E TC.DS.54, 57, 63, 67 in WpfFocusAutoSwitchE2ETests (passed 2026-11-26, run 91d627f1)
- [ ] Architect: approve the docs amendments; FR.6.25 header status line and the FR.6.16 note still say "not the other way"


## Focus guard: keep the typing focus in Tessyn (FR.6.26; Architect A1, A2 2026-11-26)

Docs (draft, uncommitted): FR.6.26 in FR.06, UC.DS.18-20, TC.DS.77-90, glossary "Focus guard".

- [DONE] FR.6.26.2 Arming: setting on, guarded input focused (composer, Focus reply box, questionnaire text answer), Tessyn in front; deactivation is not a focus move
- [DONE] FR.6.26.3 Layer 1: LockSetForegroundWindow while armed, again after each take-back
- [DONE] FR.6.26.4-5 Layer 2: foreground hook, take-back via AttachThreadInput; user switch = real click outside, Alt, Win, Ctrl+Esc, Tessyn launches, minimise/close (1 000 ms)
- [DONE] FR.6.26.6 Layer 3: low-level keyboard hook holds keys, replays them in order after the take-back; 500 ms timeout releases them
- [DONE] FR.6.26.7 Limits: elevated / no window not fought; 3 takeovers in 5 s = 60 s pause
- [DONE] FR.6.26.8 Settings tab "Typing focus" (two switches, default on); FR.6.26.9 one log line per blocked takeover; FR.6.26.10 hooks only while armed, own thread
- [DONE] Unit tests: FocusGuardPolicyTests, FocusGuardControllerTests, FocusGuardSectionViewModelTests (TC.DS.77-87)
- [DONE] tools\focus-thief.ps1 for the manual checks
- [ ] Manual TC.DS.82, TC.DS.88-90 in the real app (needs the installed build after the A15 restart)
- [DONE] WPF E2E for the Typing focus tab (TC.DS.85, WpfSettingsE2ETests; passed in full run 08ef2796, 203/211; 7 of the 8 failures passed on rerun d195d098, HostProcessE2ETests also failed before this branch)
- [DONE] Architect approved the FR.6.26 docs (A2); status line updated
- [ ] Architect: commit the FR.6.26 docs and merge branch wpf/focus-guard

## API Models (FR.34)

Architect decisions A1 and A3 of 2026-12-01 are in. Docs (applied to `docs\` 2026-12-01, awaiting commit): FR.34, UC.AM.01, TC.AM.01, the two business-analysis documents, and the amendments to the area files. Spikes done: `.apimodels-work\spike\` (pass-through, translation fixtures, R10–R12). Phase 1: OpenRouter first, OpenAI translation included. Usage and cost display for API models is deferred (FR.34.17).

- [DONE] Architect: approve the FR.34 docs and the amendments, including the removal of prices from FR.18.7 and FR.18.2 (Focus A4, 2026-12-01).
- [ ] Architect: commit the applied FR.34 docs and amendments.
- [DONE] Translator library: Anthropic Messages to and from OpenAI Chat Completions, against the recorded fixtures (FR.34.16). Commit 35e45f7.
- [DONE] Key store, admin methods and Settings tab: `ApiModelDefinition`, `IApiKeyStore`, `apiKeys.*`, `apiModels.*`, `apiModels.admin`, `apiModels.changed`, the tab, the key dialog and its `key:` script entry, the Save flow, Test (FR.34.2–FR.34.8, FR.34.26).
- [DONE] Route resolver, CLI environment and profile folder, including the Ollama `CLAUDE_CONFIG_DIR` fix (FR.34.10–FR.34.12, FR.34.19).
- [DONE] Gateway: the listener route, tokens, Origin, errors, `count_tokens`, proxy, pass-through, and the translation wiring (FR.34.14–FR.34.17).
- [DONE] Catalog, pickers, tiers, Tools popup, orchestration, failure rules, Claude Assist exclusion, web group; remove the price dead code (FR.34.9, FR.34.18, FR.34.20–FR.34.25).
- [DONE] Streaming restart on a route change (FR.34.13).
- [DONE] E2E and manual OpenRouter checks (FR.34.27):
  - Fake upstreams, fake `claude` and TC.AM.01–TC.AM.82 are all green on `feat/api-models`.
  - The WPF E2E suite passed across three elevated rounds (2026-12-01/02).
  - Manual TC.AM.83–TC.AM.86 with the real OpenRouter key passed, including a vision re-check.
- [DONE] Merged into master (`8a4b1ef`) and master into `wpf/focus-guard` (`5c285e0`). The main tree is built for self-update; the suites are green apart from the known baseline. The API worktrees and branches are removed, and the E2E logs are kept in `.apimodels-work\e2e` (Architect decision A9, 2026-12-02).
- [DONE] "Image input" (`SupportsVision`) defaults to on for new API models (A9, 2026-12-02). FR.34.2 is updated.
- [ ] Proposal (Architect A25, 2026-12-09; nothing built): an API session must not outgrow its provider's context window.
  - **Why:** the `claude` CLI does not know an API model's window (`unrecognized_model` in its stderr), so it never auto-compacts in time.
  - **The case:** "DNS Penetration Testing" (13ed91cf, `api:venice-deepseek`) reached ~130,700 tokens against Venice's 128,000. Every turn then ended with `400 Invalid request parameters`, and the context guard's one shortened retry (~93,600 tokens) failed too.
  - **Options to specify:**
    - Tessyn compacts an API session by itself before the gateway's token count reaches the model's window, or the CLI is told the real window.
    - The guard's shortened retry must fit, output reserve included.
  - **The way out today:** Compact now, then Reload session (FR.11.15).
- [ ] Proposal (Architect A26, 2026-12-09; nothing built): the gateway logs the real upstream exception and labels it honestly (FR.34).
  - **Why:** an upstream failure is logged only at Debug and without the exception, and every exception that is not TLS or a timeout is reported as "could not reach the provider (connection failed)". On 2026-12-09 the cause was a `FileNotFoundException` in the response decompression (next item); finding it took a heap snapshot.
  - **Change:** log the exception type and message at Warning, never a header value or a body. A non-network exception becomes an internal error, not "connection failed".
- [ ] Proposal (Architect A26, 2026-12-09; nothing built): the daemon and WPF notice when the .NET runtime they run on is removed (FR.32).
  - **Why:** an update installed .NET 10.0.16 on 2026-12-09 at 18:56 and removed 10.0.15, which the running daemon and WPF (started 2026-12-08) were loaded from. From then on neither could load an assembly it had not used yet, and every Venice request failed until Tessyn was restarted.
  - **Change:** check `RuntimeEnvironment.GetRuntimeDirectory()` periodically. When it is gone, show "The .NET runtime was updated; restart Tessyn" with a Restart action. FR.36 makes a restart cheap: running turns resume.

### Provider usage (FR.34.28–FR.34.33)

Architect direction of 2026-12-02 (Focus A2): a well-known-provider list (Venice, OpenRouter); Venice polls `GET /api_keys/rate_limits` with the inference key, on human-prompt send + every 5 min while a tracked session runs; bottom bar = credits-left %, top bar = USD-used % (cumulative, no reset). OpenRouter = today/month in dollars, fill vs the key limit. Source of truth = the open session's API model (not a standalone setting). Docs-first.

Architect decision A4 (2026-12-02): an untracked API model answers `usage.get` with the ordinary profile result; an unknown id is -32602. Architect decisions A6 (usageText on the wire) and A7 (Venice `USD left $<n>`), 2026-12-02.

- [DONE] Architect: review and approve FR.34.28–FR.34.33, UC.AM.02, TC.AM.02, the tdcp-spec 10.A15 additions, the glossary terms and the business-analysis note (approved 2026-12-02: 'go ahead and implement').
- [ ] Architect: commit the provider-usage docs (FR.34.28–FR.34.33, UC.AM.02, TC.AM.02, tdcp-spec 10.A15, business-analysis note).
- [DONE] Implement provider usage: the provider list + host detection, the key-store recipient that polls without returning the key, the two-tracked-provider readers (Venice baseline + OpenRouter windows), `UsageWindowDto.usedUsd`/`isCumulative`, the fetch-on-`session.send` + 5-min timer, and `usage.get` with `modelId` (commit 48a5666).
- [DONE] WPF status bar: dollars-mode labels (`Today: $1.23`), the cumulative window without a reset suffix, and switching bars on a tracked-provider API session.
- [DONE] Remaining-balance line (UsageText) in WPF and web — FR.34.31, Architect decision A6: additive UsageResult.usageText. (48a5666; Venice USD-only line A7 in 05b5694)
- [DONE] Web: render `engine: "api"` usage bars with the amount label and cumulative reset hidden.
- [DONE] Tests TC.AM.87–TC.AM.100 (105 daemon, WPF view-model, web vitest; full WPF E2E 216/216 on 2026-12-02)
- [ ] Manual TC.AM.101–TC.AM.102 with the real Venice and OpenRouter keys

## FR.16 batch 2026-12-03 — Orchestration across model domains

Architect decisions A1 (Q1–Q12) of 2026-12-03 are in the docs: FR.16.7–FR.16.17, UC.DOM.01, TC.DOM.01 and the amendments to FR.4, FR.12, FR.15, FR.33, FR.34 and TC.CX/TC.AM. Approved (A3) and committed; built on `feat/orch-domains` (integration `578876f`).

- [DONE] Architect: review the docs, including the supervisor's calls S1–S7 of FR.16, and commit them (committed as `10da9da`).
- [DONE] Domain resolver (`ISessionModelCatalog.DomainOf`) and the API host helper (FR.16.7).
- [DONE] Reach table settings model `OrchestrationReach` and its defaults (FR.16.8).
- [DONE] Policy service: reach check, normalisation, roster excerpt (FR.16.8, FR.16.11, FR.16.13).
- [DONE] Running-turn model registry on both turn paths (FR.16.10).
- [DONE] On-demand Ollama re-read, 30 s (FR.16.12).
- [DONE] Enforcement in `AgentMcpServer`: model required, order of checks, refusal texts and logging (FR.16.9, FR.16.11, FR.16.13).
- [DONE] `list_models` tool (FR.16.14).
- [DONE] Guidance texts: tool descriptions (`Constants.Agent.ProviderGuidance`) and both `cmx-orchestration` skills (FR.16.15).
- [DONE] WPF Settings grid, Settings > General > Orchestration (FR.16.16).
- [DONE] TDCP settings wire: `orchestrationReach`, `orchestrationReachAreDefaults`, `resetOrchestrationReach` (FR.16.16).
- [DONE] Unit, integration and E2E tests (FR.16.17, TC.DOM.01; TC.DOM.24 covered after the FR.33.21 follow-up, TC.DOM.10 has no code path to test).
  - Unit, integration and Web E2E suites pass on `feat/orch-domains` (baseline failures only).
  - WPF E2E: full run 8d077dd4 211/217 (TC.DOM.42 passed); the 6 failures (load and timing) all passed on rerun 1470299b, and on the unchanged baseline too.
- [DONE] FR.33.21 follow-up: default resolved like a turn, local models need Claude Code (TC.DOM.18, TC.DOM.24); A6 doc wordings (FR.16.10, FR.16.12, FR.16.14, FR.16.16)
- [ ] Manual checks of FR.16.17.
  - [DONE] TC.DOM.43 (2026-12-04): a real `gpt-6.2-astra` session listed its GPT models and the local ones ("Other providers: none allowed for you."), started Sol, Luna and `ornith:9b`, and was refused Sonnet with the FR.16.13 text (the tool's usual `Error: ` prefix in front).
  - [DONE] TC.DOM.44 (2026-12-04): an `api:venice-deepseek` worker started `api:venice-glm-5-3` and `ornith:9b`, and was refused Opus and `api:or-glm-5-3` with the FR.16.13 texts.
  - [ ] TC.DOM.45: stop and start Ollama, and check that `list_models` follows within 30 s (the User).
  - [ ] TC.DOM.46: a fresh Opus session asks the User before it uses another provider's model (the User, Focus A7).
  - Observations, follow-ups not yet proposed:
    - `list_models` offers `nomic-embed-text` (an embedding model) as a worker. Filter embedding-only Ollama models by capability.
    - Small local models (`ornith:9b`) answer the long instruction block rather than the one-line task. A lean instruction block for local models may help.

## FR.36 — Interrupted turns: journal and recovery

Architect decisions A11 (Q1–Q10) of 2026-12-03 and the supervisor's calls S1–S7 are in the docs: FR.36.1–FR.36.10, UC.RCV.01, TC.RCV.01, tdcp-spec 10.A17, glossary and the amendment rows (FR.2, FR.4, FR.11, FR.14, FR.15, FR.16, FR.19, FR.32, FR.33). Approved (A13) and committed in `3b632bb`. Built 2026-12-04 by Sonnet workers and merged to master as `351fcac1`. Summary: `docs/features/turn-recovery.md`. Clarified after the build (A18): FR.36.1 (a Windows session end) and FR.36.3 step 7 (the profile).

- [DONE] Architect: review the FR.36 docs, including the supervisor's calls S1–S7, and commit them (FR.36, A13, `3b632bb`).
- [DONE] The turn journal: records, atomic writes, created and deleted at every start and end point, `stoppedBy: "restart"` at an orderly stop; a Windows session end freezes it (FR.36.1, FR.36.2)
- [DONE] The orphan wait: Claude 120 s, Codex 5 s, pid plus process start time (FR.36.3)
- [DONE] Recovery and the decisions: reason, the four "not resumed" texts, the SYSTEM line, order and concurrency (FR.36.3)
- [DONE] The resume prompts in `Constants.TurnRecovery` (FR.36.4)
- [DONE] Mailbox routing of resumed workers and the remaining stages of a pipeline item (FR.36.5)
- [DONE] Streaming background tasks: the `backgroundTasks` record and the background-task turns (FR.36.6)
- [DONE] Settings > General > After a restart and the `settings.general` wire (FR.36.7)
- [DONE] The `resumed` source and the teal **Resumed** label in WPF and the web; Telegram treats it as scheduled (FR.36.8)
- [DONE] FR.16.10 consolidation: the journal's in-memory index replaces the turn-model registry (FR.36.1)
- [DONE] Tests: unit, integration, daemon E2E (fake `claude` that hangs, kill and restart) and WPF E2E (FR.36.10, TC.RCV.01).
  - Core, WPF and web suites are green.
  - WPF E2E: run `0fd2e889` 219/222 (a harness bug in the host tests, fixed; one known TC_CX_40 flake), rerun `e8fa1a5e` 3/3.
- [DONE] An independent code review (0 high, 5 medium, 6 low). The mediums and L1, L2, L5 are fixed; M5 is unchanged on purpose; L3, L4 and L6 are known limits in the summary.
- [DONE] Manual check TC.RCV.53 (2026-12-07): a real PC restart while two Haiku workers of a supervisor ran a 9-minute command.
  - At 14:48:09 the journal froze at the shutdown query.
  - About 16 s after the 14:51:23 start, recovery decided both workers with the reason "the PC restarted" and resumed them as attempt 1.
  - Both transcripts got the SYSTEM line and a `[Resumed]` USER entry with `source="resumed"`.
  - Both results reached the supervisor with the note "Worker '...' result (resumed after a restart)", and the journal was empty afterwards.
  - The freeze line was logged twice, 19 ms apart. That is harmless: the freeze is idempotent.
- [ ] The manual checks TC.RCV.54 (a streaming session with a background task) and TC.RCV.55 (a Codex worker) (FR.36.10)
- [ ] The web client deploy: the **Resumed** label of Tessyn Web goes live with the next deploy of the web client

## ISSUE.017 — Tests that fail only under full-suite load

Approved by the Architect (A15, 2026-12-04): fix in parallel with FR.36, one worker, test-only changes. See `docs/issues/ISSUE.017.load-flaky-tests.md`.

Fixed 2026-12-04, test-only, and merged with FR.36 as `351fcac1`. Three clean runs per unit suite. The WPF E2E changes pass in the full run `0fd2e889`.

- [DONE] Diagnostic: the Defender Operational log at the time of a `TC_ER_33` Access-denied. The cause is Defender's ML detection `Trojan:Win32/Commando.B!ml` on the test's encoded `echo xxxx...` command line. The fix is a varied payload; a retry that changed the command line was tried and reverted.
- [DONE] Process-spawning test classes in a serial xUnit collection (ElevatedRunWrapperTests, ApiRouteStreamingTests)
- [DONE] Deadlines with polling instead of fixed sleeps, or a fake clock (CronRearm, SessionLastActivityScanOrderTests, X6, TC_ER_35). PassThroughTests: the fake listeners rebind on a fresh port, because the 1 ms failures were a port race.
- [DONE] Tolerant reads of files that are being written (FileShare.ReadWrite with retry; TC_AM_81)
- [DONE] WPF E2E render and startup waits with load-tolerant deadlines (TC_LK_45_46, inline video, TC_PW_90, TC_CX_40, Colours tab). TC_CX_40 still fails now and then in its "live row tool lines" mode, which predates FR.36.
- [DONE] The clipboard test skips its copy checks, with an output line, when the clipboard stays closed (TC_FX_02). xUnit 2.9 has no run-time skip.
- [DONE] WPF view tests shut their dispatcher down before the STA thread ends (the ceemain.cpp host crash; unproven, it never reproduced)
- [DONE] A local "rerun the failed tests once" wrapper, like the release gate (`tools\test\Invoke-TestsWithRerun.ps1`)
- [ ] Still open: the notification-ack timeout under load (`NotificationWireTests`, one run), see ISSUE.017

## Follow-ups found during FR.36 and ISSUE.017 (proposals, approved for the list in A18, 2026-12-04; nothing built)

- [ ] `PendingReleaseStore.Read()` keeps the pending-release marker on a transient `IOException`. Today any `IOException` deletes it, so a short lock by a scanner or indexer loses a pending release. Delete only on an empty marker or a JSON error, and retry the read on an `IOException` (FR.35).
- [DONE] `AgentMcpServer.Start` reports a failed port bind instead of keeping `Port` set and returning silently. Expose the listening state or throw; better, bind port 0 and read the port back (FR.15).
- [ ] `list_models` hides embedding-only Ollama models (for example `nomic-embed-text`), which are offered as workers today. Filter by the model's capabilities (FR.16.14).
- [ ] A lean instruction block for small local models. `ornith:9b` answered the instruction block instead of a one-line task in TC.DOM.43 and TC.DOM.44 (FR.11, FR.16).

## ISSUE.022 — Schedules and deliveries are never lost silently (FR.14.15 to FR.14.19, FR.15.5)

- [DONE] Scheduler: review marks and explicit limits (FR.14.16), retry and one alert (FR.14.17), safety net for missing sessions (FR.14.18)
- [DONE] `list_schedules` and the 2-minute minimum of `schedule_wake` (FR.14.16, FR.14.19)
- [DONE] WPF: the delete confirmation lists the schedules (FR.14.18)
- [DONE] Merge to `master`
- [DONE] Install the merged build (2027-01-01, `ddfae308`)
- [ ] Tests that fail now and then because they read a state just before it is complete: `ElevatedRunE2EEnvTests` (reads the delivery right after the status `Completed`), `SessionOptionsMidRunWireTests.ResetConversation_IsRefusedWhileTheTurnRuns_AndWorksAfterStop` (the turn lock is released after the engine is idle), `ConnectionViewModelTests.ConnectFailure_ShowsDaemonUnreachableAndRetries` (100 ms limit)
- [ ] Found on the way, not part of this fix: `SessionTurnService.CancelTurn` can throw `ObjectDisposedException` when a Stop meets the end of the turn (seen once in `StopSession_DoesWhatStopDoes`)
- [ ] Found on the way, needs a decision: an interrupted scheduled turn that FR.36 does not resume (too old, resuming off, interrupted twice) is only named in a SYSTEM line of its session (FR.36.3)

## Phase 49: Web accounts (FR.38)

Requirements: `docs/requirements/FR.38-Web-Accounts.md`. Use cases: `UC.WA.01`. Test cases: `TC.WA.01`. Address: https://tessyn.pro.

- [DONE] Review of FR.38, the amendments to FR.25, UC.WA.01, TC.WA.01 and the operations guide by the Architect (approved 2027-01-01)
- [DONE] Server: accounts, registration, confirmation, approval, password reset, account and administration endpoints, mail, limits (FR.38.01–FR.38.13, FR.38.41–FR.38.43; TC.WA.01–13, 20–25, 40)
- [DONE] Relay: one relay per account, upload ownership, per-account limits, housekeeping, push service list (FR.38.20–FR.38.24; TC.WA.30–39, 50)
- [DONE] Web client: start page, register, password, connect desktop, account, administration, privacy, terms (FR.38.30–FR.38.34; TC.WA.60–69)
- [DONE] Desktop: Settings > Web access names the site (FR.38.33); unit tests and the WPF end-to-end tests passed (2027-01-01)
- [DONE] Privacy and terms text approved; contact address and operator name configured
- [DONE] Security review and all web test suites; rehearsal of the deployment and the rollback on a copy of the server layout
- [DONE] Deploy to tessyn.pro with mail and registration settings (FR.38.40, FR.38.42), 2027-01-01
- [ ] Manual checks on the live server (TC.WA.80–85). Done: TC.WA.80, 81, 84 and 85. Open: a second person's PC (TC.WA.82), notifications on the phone (TC.WA.83)
- [DONE] Phone and desktop moved to https://tessyn.pro, old address switched off: nginx site, certificate, DNS record, its file in `deploy/` (2027-01-01)
- [DONE] Mail comes from an address of tessyn.pro; the domain is authenticated at the mail provider (2027-01-01)
- [DONE] A restart of the site takes seconds instead of half a minute: open streams end at once (TC.WEB.106)
- [ ] Found on the way, not part of this work: `NotificationPresenceTests.ASoundAcknowledgedWithinTheTimeout_AfterTheCall_IsNotPlayedByTheHost` can fail on a busy computer (it waits a quarter of the time limit and then acknowledges; seen once on 2027-01-01, then six clean runs)
