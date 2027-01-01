# Tessyn

Tessyn is a Windows desktop client for **Claude Code** and **Codex** sessions. It keeps all your sessions in one tree, lets sessions orchestrate worker sessions, collects their questions and alerts in a **Focus** view, and has a **web client** for your phone.

- **Session tree**: directories, groups and sessions, with full-text search and import of existing Claude Code sessions.
- **Conversation view**: Markdown with syntax highlighting, links and previews, attachments.
- **Orchestration**: sessions spawn and supervise worker sessions, schedule turns and wake themselves up.
- **Focus view**: questions, decisions and alerts from all sessions in one place.
- **Engines**: Claude (Claude Code CLI), GPT (Codex, ChatGPT plan) and hosted API models.
- **Tessyn Web**: a phone client for your running sessions, at https://tessyn.pro. Register there with your name and email; the account works after you have confirmed your address and it has been approved. Then copy your link token from the site into Tessyn (Settings → Web access).
- **Themes**: dark and light.

## Download

Get the latest release: https://github.com/vvinogradoff/TessynDesktop/releases/latest

Download `Tessyn-<version>-win-x64.zip` (the `.sha256` file next to it is its checksum).

## Install

1. Unzip to `%LocalAppData%\Programs\Tessyn`, or any other folder you can write to. Not under `bin\Debug` or `bin\Release`, and not under `C:\Program Files` (updates could not be written there).
2. Run `TessynDesktop.WPF.exe`.
3. Releases are not signed yet, so Windows SmartScreen may warn: choose **More info → Run anyway**.

Tessyn starts its background daemon (`host\TessynDesktop.exe --background`) by itself. Your data lives in `%AppData%\TessynDesktop`.

## Prerequisites

- Windows 10 or 11, x64.
- The [WebView2 Evergreen runtime](https://developer.microsoft.com/microsoft-edge/webview2/) (already present on current Windows 11 and updated Windows 10). If it is missing, Tessyn shows a message with the download link instead of starting.
- At least one engine, signed in. Either is enough:
  - the [Claude Code CLI](https://docs.anthropic.com/en/docs/claude-code), or
  - Codex, signed in with a ChatGPT plan.

No .NET installation is needed: the release is self-contained.

## Updates

When a newer release exists, a banner appears: **"A new release is available (<version>). [Download and Install]"**. Tessyn downloads it, checks the SHA-256, and installs it when you close Tessyn, or at once with **Restart now**. It checks at start and every 6 hours. Developer installs with a source tree (`SourceCodesLocation`) update from their own builds instead.

## Elevated daemon (optional)

Tessyn itself always runs as a normal user. If sessions must run administrator commands, you can start the daemon elevated in Settings → Startup; Windows then shows its administrator (UAC) prompt. Leave it off otherwise: every session turn would run as administrator.

## Build from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
git clone https://github.com/vvinogradoff/TessynDesktop.git
cd TessynDesktop
dotnet build code/TessynDesktop.sln
Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass
.\run-wpf.ps1
```

`run-wpf.ps1` builds the client and the host, copies them to `[Publish-WPF]` and starts the client from there. Documentation is in `docs/`.

## License

MIT, see [LICENSE](LICENSE).

## Disclaimer

Tessyn is an independent local tool. It is not affiliated with, sponsored by, or endorsed by Anthropic or OpenAI. It launches the `claude` and `codex` CLI processes already installed on your machine, like a custom terminal or IDE plugin.
