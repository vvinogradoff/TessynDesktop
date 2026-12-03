> Area file of the requirements (index: [README](README.md); old IDs and where they went: [ID-MAP](ID-MAP.md)). The text below is the unchanged existing text of this area; the batch of 2026-11-17 is at the end.

### FR.8 — Self-Update on Exit

> **Sunset note (2026-11-17).** FR.8.1–8.5 described the self-update of the earlier desktop client. The WPF client does the same job and its rules are **FR.32.3** (run folder `[Publish-WPF]`, hidden copy script, the daemon host's `host\` folder kept, results logged at the next start). Where FR.8.2–8.4 name the `bin/Debug/net9.0/` output, `TessynDesktop.dll` and the title-bar warning, read the WPF equivalent: the newest build under `SourceCodesLocation`, and no update when WPF runs from a build output. The retry schedule of FR.8.4 and the empty-`SourceCodesLocation` rule of FR.8.5 stand. **Update 2026-12-02: the daemon host's own legacy self-update is removed** (`SelfUpdateService`: the copy at start-up, the copy script at exit, the `SourceCodesLocation` auto-detection). It raced with the WPF launcher's copy during **Restart daemon**; only the WPF launcher writes `host\` now ([FR.32.17](FR.32-Client-Hosting.md)). FR.8.1 (auto-detection by the host), FR.8.3 and FR.8.4 no longer apply to the host.

**FR.8.1 — Source codes location:** The application stores a `SourceCodesLocation` setting (the solution root directory) in `appsettings.json`. On startup, if the setting is empty, the app auto-detects it by walking up the directory tree from its base directory looking for a `*.sln` file. If found, the path is persisted. The setting is also editable in the Settings window.

**FR.8.2 — Build output detection:** On startup, the app checks whether it is running from the project's build output directory (`bin/Debug/net9.0/` under the source location). If so, an internal `IsRunningFromBuildOutput` flag is set and the self-update is disabled for that session. A warning icon (⚠) is displayed in the title bar with a tooltip explaining that the app will not be updated on restart.

**FR.8.3 — Update on exit:** On application exit, if `SourceCodesLocation` is set and the app is NOT running from build output, the app checks `bin/Debug/net9.0/` for a newer `TessynDesktop.dll` (by comparing file timestamps against the running copy). If a newer build is found, a PowerShell script is spawned as a visible console process to copy the updated files into the running directory after the app exits.

**FR.8.4** The copy script retries with progressive backoff delays of 1, 2, 4, 8, 16, 32, and 64 seconds (7 attempts total). If all attempts fail, the script exits silently.

**FR.8.5** If `SourceCodesLocation` is empty and auto-detection fails, the update check is silently skipped.

---
