# TC.REL.01 — Releases and Distribution

Related requirements: FR.35.01–FR.35.24. Use cases: [UC.REL.01](/docs/usecases/UC.REL.01-Releases.md).

**Legend.** AUTOMATED = unit / integration (WPF.Tests, Core tests) using a **fake HTTP handler** for the GitHub API and the asset download, a **temp zip** on disk, and the real PowerShell install script in a temp folder. MANUAL = checked by hand against a **real GitHub release** and, where noted, on a **clean machine or user profile**. **The WPF E2E tests cannot cover the self-update:** the self-update and the host start are off with `--test-window`, `--data-root` and `--daemon-file` (FR.32.3), which every E2E instance uses, so the update paths are covered by unit tests and the manual cases only.

| TC | Title | Kind | UC | FR |
|---|---|---|---|---|
| TC.REL.01 | `Directory.Build.props`: Version, AssemblyVersion, FileVersion = `1.2.0.<BuildNumber>`; default build number 0; the informational version keeps `+<commit>`; the daemon's `daemonVersion` has no `+commit` | AUTOMATED | UC.REL.01 | FR.35.01, FR.35.02 |
| TC.REL.02 | Title bar: `v1.2.0.<n>` for a build number above 0, the build stamp for `.0` | AUTOMATED | UC.REL.02 | FR.35.03 |
| TC.REL.03 | Workflow file: dispatch-only trigger with inputs `prerelease`, `notes`, `skipTests`; tag `v1.2.0.<run_number>`; release name; no push-tag trigger (a lint of the YAML) | AUTOMATED | UC.REL.01 | FR.35.04, FR.35.05 |
| TC.REL.04 | Real dispatch of the workflow on a test branch: the gate runs, the tag, the release, the zip and the `.sha256` appear; the checksum matches the zip | MANUAL | UC.REL.01 | FR.35.04–FR.35.07 |
| TC.REL.05 | A failing gate test (a deliberately red test on a scratch branch) creates no tag and no release; `skipTests` skips the gate | MANUAL | UC.REL.01 | FR.35.05, FR.35.07 |
| TC.REL.06 | Release layout: the zip has `TessynDesktop.WPF.exe` at the root, `host\TessynDesktop.exe`, `LICENSE`, `THIRD-PARTY-NOTICES.txt`, no web server, no test assemblies; not trimmed, not single-file | MANUAL | UC.REL.01 | FR.35.06, FR.35.08 |
| TC.REL.07 | The signing step is skipped without secrets and the release is still published | MANUAL | UC.REL.01 | FR.35.09 |
| TC.REL.08 | Clean machine: unzip to `%LocalAppData%\Programs\Tessyn`, run the client; SmartScreen note; the host starts from `host\`; the title bar shows the version | MANUAL | UC.REL.02 | FR.35.03, FR.35.10, FR.35.11 |
| TC.REL.09 | A machine without the WebView2 runtime shows the message with the download link, no crash | MANUAL | UC.REL.02 | FR.35.12 |
| TC.REL.10 | Source selection: a set `SourceCodesLocation` with a WPF build selects the source-tree updater; empty, missing directory or no build selects the releases updater; never both; both off for `--test-window`, `--data-root`, `--daemon-file` and a build output; `--no-self-update` skips only the start-up check | AUTOMATED | UC.REL.03 | FR.35.13 |
| TC.REL.11 | Check: fixed URL, `User-Agent: Tessyn-Updater`, `If-None-Match` after the first answer, `304` leaves the state alone, a prerelease/draft is never offered; a network error or a non-success status is silent (logged) | AUTOMATED | UC.REL.03 | FR.35.14 |
| TC.REL.12 | Cadence: a check at start and again after 6 h (fake clock); no timer in a test environment | AUTOMATED | UC.REL.03 | FR.35.14 |
| TC.REL.13 | Newer: four-part numeric compare (`1.2.0.9` < `1.2.0.10`; equal and older are not offered); a tag that does not parse is ignored | AUTOMATED | UC.REL.03 | FR.35.15 |
| TC.REL.14 | Banner states and texts: Available (with the version and *Download and Install*), Downloading, Failed (with the reason and *Retry*), Ready (the FR.32.3 text verbatim and *Restart now*); the transitions between them | AUTOMATED | UC.REL.03 | FR.35.16 |
| TC.REL.15 | Download with a fake handler and a temp zip: the zip and the checksum are fetched, the digest matches, the zip is extracted into `updates\<version>\staging`, the zip is deleted, the state is Ready | AUTOMATED | UC.REL.03 | FR.35.17 |
| TC.REL.16 | Fail closed: a wrong digest, a missing `.sha256` asset, a missing `TessynDesktop.WPF.exe` or `host\TessynDesktop.exe`, a truncated zip: the Failed state with a reason, nothing extracted into the install, *Retry* tries again | AUTOMATED | UC.REL.03 | FR.35.17 |
| TC.REL.17 | A zip with an entry outside the staging folder (`..\evil.txt`, an absolute path) is refused and nothing is written outside it | AUTOMATED | UC.REL.03 | FR.35.17 |
| TC.REL.18 | Pending marker: it names the staged version; a failed copy keeps the staging folder and the marker; after a successful copy the next start deletes both; an older or installed staged version is discarded | AUTOMATED | UC.REL.03 | FR.35.18 |
| TC.REL.19 | Install script (real PowerShell, temp install folder named like `[Publish-WPF]`): the staging folder is copied over the install, nothing is deleted, `host\` handled per TC.REL.20, the result is recorded, the client restarts with `--no-self-update` | AUTOMATED | UC.REL.03 | FR.35.19 |
| TC.REL.20 | Host not running: the host files are copied with the client; host running: `host\` is left alone by the install copy | AUTOMATED | UC.REL.04 | FR.35.20, FR.35.21 |
| TC.REL.21 | The launcher's host-folder update uses the staged release before the next host start, and the old `host\` is replaced only then | AUTOMATED | UC.REL.04 | FR.35.21 |
| TC.REL.22 | Stale banner by version: daemon version older than the client shows "The daemon is older than the build." with *Restart daemon*; equal or newer shows nothing; the git check is not used for a release install | AUTOMATED | UC.REL.04 | FR.35.22 |
| TC.REL.23 | A new client against the previous release's daemon connects and works until the daemon is restarted; an incompatible protocol shows the incompatible state | AUTOMATED | UC.REL.04 | FR.35.23 |
| TC.REL.24 | Real update, normal host: install release N, publish N+1, the banner appears, download and install, restart, the title bar shows N+1, the host is refreshed and the stale banner/restart works | MANUAL | UC.REL.03, UC.REL.04 | FR.35.13–FR.35.22 |
| TC.REL.25 | Real update with an elevated host: the client is updated, the stale banner appears, *Restart daemon* shows the administrator prompt and the daemon returns elevated at the new version | MANUAL | UC.REL.04 | FR.35.21, FR.35.22 |
| TC.REL.26 | Real failure paths: offline (no banner), a corrupted download (Failed banner and *Retry*), the install folder under `C:\Program Files` (the copy fails and is logged) | MANUAL | UC.REL.03 | FR.35.14, FR.35.17, FR.35.19 |
| TC.REL.27 | The README has the download link, install folder, prerequisites, SmartScreen note, updates, elevated daemon note and the build-from-source section, and no npm `tessyn` instructions | MANUAL | UC.REL.02 | FR.35.24 |

## FR → TC coverage
| FR | Test cases |
|---|---|
| FR.35.01 | TC.REL.01 |
| FR.35.02 | TC.REL.01 |
| FR.35.03 | TC.REL.02, 08 |
| FR.35.04 | TC.REL.03, 04 |
| FR.35.05 | TC.REL.03, 04, 05 |
| FR.35.06 | TC.REL.04, 06 |
| FR.35.07 | TC.REL.04, 05 |
| FR.35.08 | TC.REL.06 |
| FR.35.09 | TC.REL.07 |
| FR.35.10 | TC.REL.08 |
| FR.35.11 | TC.REL.08 |
| FR.35.12 | TC.REL.09 |
| FR.35.13 | TC.REL.10, 24 |
| FR.35.14 | TC.REL.11, 12, 26 |
| FR.35.15 | TC.REL.13 |
| FR.35.16 | TC.REL.14 |
| FR.35.17 | TC.REL.15, 16, 17, 26 |
| FR.35.18 | TC.REL.18 |
| FR.35.19 | TC.REL.19, 26 |
| FR.35.20 | TC.REL.20 |
| FR.35.21 | TC.REL.20, 21, 25 |
| FR.35.22 | TC.REL.22, 25 |
| FR.35.23 | TC.REL.23 |
| FR.35.24 | TC.REL.27 |
