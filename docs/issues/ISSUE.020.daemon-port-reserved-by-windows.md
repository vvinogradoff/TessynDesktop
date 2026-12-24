# ISSUE.020: The daemon runs without its listener when Windows has reserved the saved port

**Status:** Accepted (A11, 2026-12-24); fix on `fix/issue020-daemon-port`, merged with ISSUE.019 after the WPF E2E run. Opened 2026-12-23, worked around on the Architect's machine. The fix follows the FR.14.1 amendment and FR.14.14 ([FR.14](/docs/requirements/FR.14-Scheduled-Turns.md), end of the file).
**Affects:** the daemon's loopback listener (`AgentMcpPort`): TDCP for the WPF client, the agent MCP server and the API-model gateway.

## Symptom

After a PC restart, WPF alternates forever between "Daemon not found. Start TessynDesktop to connect." and "Connecting to the daemon...". The daemon's tray icon is there and its process runs. Restarting Tessyn does not help.

## Root cause

1. `AgentMcpPort` is saved once and reused for good. The saved value, 53316, is in the Windows dynamic port range (49152-65535), because `FindFreePort()` asks the system for an ephemeral port.
2. Windows reserves blocks of that range, which can differ after each boot. After this boot 53227-53326 was reserved. The likely owner is Hyper-V/WSL/Docker networking (`winnat` and `hns` were running); the owner was not proven.
3. `HttpListener` cannot start on a reserved port. `AgentMcpServer.Start()` (`code/TessynDesktop.Core/Services/AgentMcpServer.cs:146-161`) logs the error and returns. It picks a free port only when none is saved.
4. `_port` keeps the failed port, so `Port > 0` is still true and `DaemonHost.cs:103-104` publishes `daemon.json` with an address nobody listens on.
5. WPF finds a valid `daemon.json` with a live pid, is refused, and tries again about every 5 seconds.

The same leftover `_port` passes the `_port == 0` guards in `EnsureConfigFileAsync` (`AgentMcpServer.cs:192, 214`), so agent MCP configs would point at the dead port too.

## Evidence (2026-12-23)

- Daemon log, 18:26:46, 18:27:52 and 18:33:47: `AgentMcpServer: failed to start listener on port 53316`, `HttpListenerException (32): The process cannot access the file because it is being used by another process`. **The text is misleading:** no process was listening on the port.
- `netsh int ipv4 show excludedportrange protocol=tcp` listed 53227-53326.
- WPF log: `Connect attempt failed: ... actively refused it. (127.0.0.1:53316)`, repeated.

Bind test on the same machine, not elevated, after the `netsh` attempt below:

| Port | State | `HttpListener` | `TcpListener` |
|---|---|---|---|
| 53316, 50005 | administered exclusion (`*`) | fails, error 32 | works |
| 50100 | reserved range (no `*`) | fails, error 32 | fails, AccessDenied |
| 53400, 41873 | not reserved | works | works |

## Attempts

- **Did not work: reserving the port for Tessyn.** `net stop winnat`, `netsh int ipv4 add excludedportrange protocol=tcp startport=53316 numberofports=1 store=persistent`, `net start winnat`. The exclusion was added, but `HttpListener` cannot use an administered exclusion either (table above), so this keeps the port blocked. To undo it, elevated: `netsh int ipv4 delete excludedportrange protocol=tcp startport=53316 numberofports=1 store=persistent`.
- **Worked: `"AgentMcpPort": 0`** in `%AppData%\TessynDesktop\appsettings.json` while Tessyn is closed. The daemon chose and saved 54859 (18:35:25). That port is in the dynamic range as well, so a later boot can block it again.

## Proposed fix (for discussion)

1. `AgentMcpServer.Start()`: when the preferred port cannot be opened, log a warning and try other ports, a limited number of times. Save the port that opened. Test each candidate with `HttpListener` itself: a `TcpListener` probe succeeds on ports `HttpListener` cannot open.
2. Choose new ports below 49152, outside the default dynamic range, so that the reserved blocks do not reach them. Keep a saved port that still works.
3. `Port` is 0 unless the listener is up. Then `daemon.json` is not published and agent configs leave out `cmx`.
4. When no port opens, delete a `daemon.json` left by an earlier run and log an error that names the ports tried.

To check while fixing:
- Streaming `claude` processes and Codex threads that were given the old port. Configs are built from the current port for each spawn, so a full daemon restart should be enough.
- Any other place that keeps the port outside `appsettings.json`.

## Tests

- The saved port is taken by another `HttpListener`: the server starts on another port, saves it, and `daemon.json` names it.
- The saved port is free: it is kept.
- No port opens: `Port` is 0, `daemon.json` is absent (also when an old one existed), and agent configs have no `cmx` entry.
- A chosen port is below 49152.

A port taken by another `HttpListener` stands in for a reserved one, because reserving a port needs elevation.
