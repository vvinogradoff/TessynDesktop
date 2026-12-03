# FR.35 — Releases and Distribution: GitHub releases, download-and-run, update from the banner

> **New requirement area** (Architect green light 2026-12-02; working plan `.release-work\plan.md`, not committed). Feature code **REL**. FR.28 and FR.30 stay reserved. Use cases: [UC.REL.01](/docs/usecases/UC.REL.01-Releases.md). Test cases: [TC.REL.01](/docs/testcases/TC.REL.01-Releases.md). Related: FR.32.3 (self-update from a source tree, **unchanged**), FR.32.5, FR.32.7, FR.32.9, FR.8.
>
> **Why.** Until now Tessyn runs only from a developer's source tree: `run-wpf.ps1` copies a build to `[Publish-WPF]` and WPF updates itself from newer builds under `SourceCodesLocation` (FR.32.3). A downloaded copy has no source tree, so it never updates. FR.35 adds a **release**: a self-contained zip published on GitHub, and a second update source for installs that have no source tree.
>
> **Status: Draft for the Architect. Not built.**

**Terms.** **Release:** a published GitHub release `v1.2.0.<n>` with its zip and checksum. **Release install:** a copy of Tessyn unzipped from a release, with no source tree. **Update source:** where an install looks for a newer version (a source tree, FR.32.3, or GitHub releases, this area). **Staging folder:** where a downloaded release is unpacked and verified before it is installed.

## Versioning

**FR.35.01 — Version scheme.** Every assembly carries the version **`1.2.0.<build>`**. `code/Directory.Build.props` holds `VersionPrefix` (`1.2.0`) and a `BuildNumber` property (default `0`); Version, AssemblyVersion and FileVersion are `$(VersionPrefix).$(BuildNumber)`. The informational version keeps the `+<commit>` suffix (FR.32.9 reads it). CI passes the workflow run number as `BuildNumber` (at most 65535, as Windows file versions require). A local build is `1.2.0.0`.

**FR.35.02 — The stale-daemon check keeps working.** FR.32.9 still finds the commit in the informational version. A daemon and a client of one release have equal versions (FR.35.18).

**FR.35.03 — Title-bar version.** The title bar shows **`v1.2.0.<n>`** when the build number is greater than 0; for a local build (`.0`) it shows the build stamp it shows today (the last-write time of the executable).

## The release workflow

**FR.35.04 — Manual trigger.** The GitHub Actions workflow runs by **manual dispatch only** (`workflow_dispatch`) with inputs `prerelease` (boolean, default false), `notes` (text) and `skipTests` (boolean, default false). It builds from the selected ref. A pushed tag does not start it: the build number is part of the tag, so CI creates the tag.

**FR.35.05 — Tag and release.** The workflow creates the tag **`v1.2.0.<run_number>`** and the release **`Tessyn 1.2.0.<run_number>`** (marked prerelease when asked), with the notes given. A failed gate (FR.35.07) creates neither.

**FR.35.06 — Artifacts.** `Tessyn-<version>-win-x64.zip` and `Tessyn-<version>-win-x64.zip.sha256` (the SHA-256 of the zip, in `<hash>  <file name>` form). Self-contained, win-x64, **not trimmed, not single-file**. The WPF client and the daemon host are published to separate folders, then assembled (FR.35.08).

**FR.35.07 — Test gate.** Before publishing, the workflow runs `dotnet test code/TessynDesktop.Tests` and `dotnet test code/Tessyn.Web.Tests`; a failure stops the release. `TessynDesktop.WPF.Tests` run but **do not gate** (clipboard and desktop dependencies are unreliable on a runner). WPF E2E and Web E2E do not run. `skipTests` skips the gate.

**FR.35.08 — Release layout.** The zip root holds the WPF client (`TessynDesktop.WPF.exe` and its files), `LICENSE` and `THIRD-PARTY-NOTICES.txt` (AvalonDock, Ms-PL, needs its notice). The daemon host is in `host\` (`host\TessynDesktop.exe`). This is the layout FR.32.5 already expects. The Tessyn Web server and the test projects are not part of it.

**FR.35.09 — Signing (optional).** The workflow has a signing step that runs **only when the signing secrets exist**; without them the executables are unsigned and the release is still published. The provider is not decided (Focus A1).

## Installing

**FR.35.10 — Install location.** A release install runs from any **user-writable folder**; the README recommends `%LocalAppData%\Programs\Tessyn`. Not from under `bin\Debug` or `bin\Release` (FR.32.3), and not from `C:\Program Files` (the update copy could not write there). WPF never runs elevated for this (FR.32.10–FR.32.15).

**FR.35.11 — Data root.** A release install uses `%AppData%\TessynDesktop` like any other; nothing machine-specific ships in the zip. `SourceCodesLocation` is empty for it.

**FR.35.12 — WebView2 missing.** When the WebView2 Evergreen runtime is not installed, the client shows a **friendly message with the download link** instead of failing with an exception, and stays otherwise usable or ends cleanly.

## The GitHub-releases update source

**FR.35.13 — Source selection (automatic, no setting).** The client uses the **source-tree updater** (FR.32.3) when `SourceCodesLocation` is set and holds a WPF build; otherwise it uses the **GitHub-releases updater**. Never both. Both are **off** with `--test-window`, `--data-root` or `--daemon-file`, and when WPF runs from a build output (the FR.32.3 rule). `--no-self-update` (passed by the restart script) skips only the start-up check; the live updater still runs, so a restarted client can finish the pending-release cleanup (FR.35.18). A developer machine keeps today's behaviour.

**FR.35.14 — Check cadence and request.** One check at start, then **every 6 hours**: `GET https://api.github.com/repos/vvinogradoff/TessynDesktop/releases/latest` (this ignores drafts and prereleases), with `If-None-Match` and the stored ETag (a `304` is "no change" and costs no rate limit), and the generic `User-Agent` **`Tessyn-Updater`** (no user data). **Network errors are silent** (logged only; the next check retries). The repository owner and name are fixed in code.

**FR.35.15 — Newer.** The release is newer when its version (the tag without `v`) is greater than the client's own assembly version, compared as four numeric parts. The file-time rule of FR.32.3 is **not** used for this source.

**FR.35.16 — Banner states.** The existing update banner (FR.32.3) has these states for a release:

| State | Text | Link |
|---|---|---|
| Available | **"A new release is available (<version>)."** | **[Download and Install]** |
| Downloading | **"Downloading <version>…"** | none |
| Failed | **"The download of <version> failed: <reason>."** | **[Retry]** |
| Ready | **"A newer build is ready — it is installed when you close Tessyn."** (the FR.32.3 text, verbatim) | **[Restart now]** |

The Ready state is the existing FR.32.3 banner and *Restart now* behaves as there. A release check never shows the banner while a download or a ready release is pending for the same or a newer version.

**FR.35.17 — Download, verification, staging.** On *Download and Install*, off the UI thread:
1. Download the zip asset (`Tessyn-*-win-x64.zip`) and the `.sha256` asset over HTTPS from GitHub to `%AppData%\TessynDesktop\updates\<version>\`.
2. **Verify the SHA-256** against the `.sha256` asset. A mismatch or a missing checksum **fails closed**: nothing is extracted, the Failed state shows the reason.
3. Extract into `...\updates\<version>\staging` after validating every entry path (no path outside the staging folder, no absolute paths). Require `TessynDesktop.WPF.exe` and `host\TessynDesktop.exe` in it; otherwise fail.
4. Delete the zip; the banner becomes the Ready state.
Nothing from the staging folder is run except through the install scripts (FR.35.19).

**FR.35.18 — Pending marker.** A **pending-release marker** in the `updates` folder names the staged version. The staging folder is kept until a copy has succeeded and is **deleted at the next start after a success** (the result file of FR.32.3). A failed copy keeps it, so the next start can retry. A staged release that is already installed or older than the running client is discarded.

**FR.35.19 — Install.** Installing reuses the FR.32.3 exit and restart scripts (`robocopy /E`, retries, the recorded result, restart with `--no-self-update`) with the **staging folder as the source**. *Restart now* restarts at once; otherwise the copy runs when the User closes Tessyn. A copy that fails is logged at the next start.

## The daemon host in an update

**FR.35.20 — Host not running.** The host files (`host\`) are copied together with the client.

**FR.35.21 — Host running (also elevated).** Its files are locked, so only the client is updated. The host folder is **refreshed from the staged release right before the next host start** (the launcher's host-folder update, FR.32.5, FR.32.11, takes the staging folder as a source for a release install).

**FR.35.22 — Stale-daemon banner by version.** For a release install the stale-daemon banner (FR.32.7) shows when the **daemon's version** (`client.hello`, `daemonVersion`) is **older than the client's**, with **Restart daemon** as in FR.32.7 (an elevated host is asked through the exit event, FR.32.14, and comes back the way it ran, FR.32.11). The git-based check of FR.32.9 needs a source tree and does not apply to a release install.

**FR.35.23 — Compatibility.** A new client with the previous release's daemon (until it is restarted) keeps working: releases keep the protocol additive (`protocolVersion` / `minProtocolVersion`). A protocol mismatch stays the terminal "incompatible" state of the existing rules.

## Documentation

**FR.35.24 — README.** The README at the repository root describes download-and-run: what Tessyn is, the download link, the install folder, prerequisites (Windows 10/11 x64, WebView2 Evergreen runtime, the Claude Code CLI signed in and/or Codex signed in with a ChatGPT plan; either is enough), the SmartScreen note while unsigned ("More info → Run anyway"), updates, the optional elevated daemon, and a short build-from-source section.

> **Out of scope.** Rollback to the previous release (the previous install files are not kept). A "skip this version" button. An update channel setting. Prereleases (the check ignores them). Authenticode signing (FR.35.09 is only the optional hook). A clean-machine fallback of the default engine to Codex when `claude` is missing (follow-up, to verify on a clean profile).
