# UC.REL.01 — Releases and Distribution

Related requirements: FR.35.01–FR.35.24 (see `docs/requirements/FR.35-Releases-and-Distribution.md`). Test cases: [TC.REL.01](/docs/testcases/TC.REL.01-Releases.md).

## Actors
- **Architect** (publishes). **New user** (downloads and runs). **WPF client**, **Background host** (the daemon host, `TessynDesktop.exe --background`), **GitHub** (releases).

---

## UC.REL.01 — Publish a release
**Actor:** the Architect. **Precondition:** the code to release is on a branch pushed to GitHub.
**Main flow:** 1. The Architect opens the *Release* workflow on GitHub and runs it for the branch, with `prerelease` off and notes. 2. The workflow builds with `BuildNumber` = the run number, runs the test gate (`TessynDesktop.Tests`, `Tessyn.Web.Tests`), publishes the client and the host self-contained, and assembles `Tessyn-1.2.0.<n>-win-x64.zip` (client at the root, `host\`, LICENSE, THIRD-PARTY-NOTICES.txt) with its `.sha256`. 3. It signs the executables when signing secrets exist. 4. It creates the tag `v1.2.0.<n>` and the release `Tessyn 1.2.0.<n>` with the two files.
**Alternative flows:** **A1** — A gate test fails: no tag, no release. **A2** — `skipTests` is on: the gate is skipped. **A3** — `prerelease` is on: the release is marked prerelease; install updaters ignore it (FR.35.14). **A4** — No signing secrets: the files are unsigned.
**Covers:** FR.35.01, FR.35.04–FR.35.09.

## UC.REL.02 — Download and run a release
**Actor:** a new user. **Precondition:** Windows 10/11 x64, the WebView2 runtime, the Claude Code CLI signed in and/or Codex signed in.
**Main flow:** 1. The user opens https://github.com/vvinogradoff/TessynDesktop/releases/latest and downloads the zip. 2. They unzip it to `%LocalAppData%\Programs\Tessyn`. 3. They run `TessynDesktop.WPF.exe`; SmartScreen warns while it is unsigned: *More info → Run anyway*. 4. No daemon is found, so WPF starts `host\TessynDesktop.exe --background` (FR.32.5). 5. The title bar shows `v1.2.0.<n>`.
**Alternative flows:** **A1** — The WebView2 runtime is missing: a message with the download link appears (FR.35.12). **A2** — The folder is under `bin\Debug|Release`: self-update stays off (FR.32.3). **A3** — Neither `claude` nor Codex is installed: the sessions report it when a turn starts (existing behaviour).
**Covers:** FR.35.03, FR.35.08, FR.35.10–FR.35.12, FR.35.24.

## UC.REL.03 — Update a release install from the banner
**Actor:** the user. **Precondition:** a release install, no `SourceCodesLocation`, no daemon running from elsewhere.
**Main flow:** 1. A newer release is published. At the next check (start or every 6 h) the banner shows "A new release is available (1.2.0.<n>). [Download and Install]". 2. The user clicks it: "Downloading 1.2.0.<n>…". 3. Tessyn verifies the SHA-256, extracts into the staging folder and checks the layout. 4. The banner becomes "A newer build is ready — it is installed when you close Tessyn. [Restart now]". 5. The user clicks *Restart now* (or closes Tessyn): the install script copies the staging folder over the install folder, and WPF restarts with `--no-self-update`. 6. At the next start the staging folder is deleted; the title bar shows the new version.
**Alternative flows:** **A1** — The checksum differs or the download fails: "The download of 1.2.0.<n> failed: <reason>. [Retry]"; nothing is installed. **A2** — No network: nothing shows; the next check retries. **A3** — The copy fails: the staging folder stays and the failure is logged at the next start. **A4** — The machine is a developer machine with `SourceCodesLocation` set: this source is not used (FR.32.3 applies).
**Covers:** FR.35.13–FR.35.19.

## UC.REL.04 — Update while the daemon runs (also elevated)
**Actor:** the user. **Precondition:** a release install; the host runs, normally or elevated (FR.32.10).
**Main flow:** 1. The user installs a release as in UC.REL.03. 2. The host's files are locked, so only the client is copied. 3. WPF restarts and reconnects to the old daemon; the banner "The daemon is older than the build." appears because the daemon's version is older than the client's. 4. The user presses **Restart daemon** and confirms (running sessions named). 5. The host exits (an elevated one through the exit event), the host folder is refreshed from the staged release, and the new host starts the way the old one ran.
**Alternative flows:** **A1** — The host is not running at install time: its files are copied with the client and no banner appears (FR.35.20). **A2** — The user ignores the banner: the new client keeps working with the old daemon (FR.35.23).
**Covers:** FR.35.20–FR.35.23.
