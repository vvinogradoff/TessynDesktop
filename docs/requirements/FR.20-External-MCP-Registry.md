> Area file of the requirements (index: [README](README.md); old IDs and where they went: [ID-MAP](ID-MAP.md)). The text below is the unchanged existing text of this area; the batch of 2026-11-17 is at the end.

### FR.20 — External MCP Server Registry

A user-managed registry of MCP servers, independent from the in-process `cmx` orchestration server (FR.14.1) and **not** a bridge to claude.ai's own connector registrations. Registry entries are merged into every session's `--mcp-config` (One-shot and Streaming Session Mode alike) alongside `cmx`, so any Claude Code session — running against Anthropic or against a local Ollama model — can reach the same set of tools. An entry registered here is also the shared source of truth for a future in-process MCP client (a claude-CLI-free execution path, tracked in the Backlog) — registered once, reachable from either path.

**FR.20.1 — Registry data model:** `AppSettingsModel.ExternalMcpServers`: `List<ExternalMcpServerModel>`. Each entry:

| Field | Type | Notes |
|---|---|---|
| `Id` | string | stable identifier; used as the token-store filename and the `mcpServers` key |
| `DisplayName` | string | shown in Settings |
| `Enabled` | bool | disabled entries are omitted from `--mcp-config` entirely |
| `Transport` | enum: `Stdio`, `Http` | `Stdio` for a local process (e.g. a future VS/Roslyn server); `Http` for a remote server |
| `Command` / `Arguments` / `WorkingDirectory` | string(s) | `Stdio` only |
| `Url` | string | `Http` only |
| `AuthType` | enum: `None`, `StaticHeader`, `OAuth2` | `Http` only |
| `StaticHeaderName` / `StaticHeaderValue` | string | `AuthType = StaticHeader` only (e.g. a fixed bearer token) |
| `OAuth` | `McpOAuthConfig?` | `AuthType = OAuth2` only — see FR.20.3 |

**FR.20.2 — Merge into `--mcp-config`:** The method that currently builds the CLI's `--mcp-config` (today `AgentMcpServer.BuildMcpConfigJson`, `cmx`-only) is extended to append one `mcpServers` entry per **enabled** registry entry, alongside the always-present `cmx` entry. `Stdio` entries emit `{type:"stdio", command, args}`; `Http` entries emit `{type:"http", url, headers}`, with `headers` populated from `StaticHeaderValue` or a freshly-resolved OAuth bearer token (FR.20.6). This reuses the existing tool-capability gate (Ollama tool-incapable models, FR.16-adjacent existing behavior) — when tools are disabled for a turn, `--mcp-config` is omitted entirely; `cmx` and all registry entries are included together, never selectively.

**FR.20.3 — OAuth 2.1 client role:** For `AuthType = OAuth2` entries, Tessyn acts as its own OAuth client — no dependency on claude.ai's connector authentication — per the MCP Authorization specification:
- **Discovery:** probe `{Url}/.well-known/oauth-protected-resource` and/or `/.well-known/oauth-authorization-server` for `authorization_endpoint`, `token_endpoint`, and (if present) `registration_endpoint`. If discovery fails or is unsupported, fall back to endpoints entered manually in the registry entry (`McpOAuthConfig.AuthorizationEndpoint` / `TokenEndpoint`).
- **Client registration:** attempt Dynamic Client Registration (RFC 7591) against `registration_endpoint` if present; otherwise the registry entry carries a manually-provisioned `ClientId` (and `ClientSecret`, if the server requires one).
- **Scopes / redirect:** `McpOAuthConfig.Scopes` (space-delimited string); the redirect URI is always a loopback address on an ephemeral port chosen at authorization time — never a fixed port, to avoid collisions with FR.14.1's agent MCP port or other loopback services.

**FR.20.4 — Interactive authorization flow:** An "Authorize" action (Settings UI, FR.20.7) triggers: generate a PKCE `code_verifier`/`code_challenge` (S256); start a temporary loopback `HttpListener` on an ephemeral port; open the system's default browser at the authorization endpoint with the `code_challenge`, `redirect_uri`, and `scope`; on receiving the redirect with an authorization `code`, exchange it at the token endpoint for an access token and (if issued) a refresh token; stop the listener. Failure at any step (user cancels, server error, timeout) leaves the entry in a "Not connected" state — no partial or invalid token is stored.

**FR.20.5 — Token storage:** Tokens are never written to `appsettings.json`. Each OAuth-authorized entry's access/refresh tokens (plus expiry) are serialized and encrypted via Windows DPAPI (`ProtectedData.Protect`, `DataProtectionScope.CurrentUser`) to `%AppData%\TessynDesktop\mcp-tokens\<Id>.token`.

**FR.20.6 — Transparent refresh:** Before any `--mcp-config` build (FR.20.2) needs a bearer token for an `OAuth2` entry, the stored access token's expiry is checked; if expired or near-expiry, a refresh-token exchange is attempted first. If refresh also fails (revoked/expired refresh token), the entry is marked "Needs re-authorization" (surfaced in Settings, FR.20.7) and is **omitted** from that turn's `--mcp-config` rather than sending a stale/invalid token — a session simply proceeds without that server's tools rather than failing the whole turn.

**FR.20.7 — Settings UI:** A new registry management panel (Settings window) lists all entries with: enable/disable toggle, transport/auth-type summary, connection status (`Not connected` / `Connected as <identity, if known>` / `Needs re-authorization`), and per-entry Add/Edit/Remove/Authorize actions. Only `Http` + `OAuth2` entries show the "Authorize" button (FR.20.4).

**FR.20.8 — Scope boundary:** This registry is entirely independent of claude.ai's own MCP connector configuration. Servers that exist **only** as claude.ai connectors (e.g. a shared/third-party server not owned by the user) are left untouched — Claude Code sessions running against Anthropic continue to benefit from them exactly as today. Tessyn never reads, writes, or proxies claude.ai's connector settings. A server the user wants reachable by **any** Tessyn session — including ones on local Ollama models — must be registered here explicitly, even if it is already usable via claude.ai for Anthropic-routed sessions.

**FR.20.9 — Shared foundation:** Registry entries (and their live/refreshed OAuth tokens) are the single source of truth for every MCP-tool execution path Tessyn offers. The CLI `--mcp-config` merge (FR.20.2) is the first consumer; a planned in-process MCP client (a claude-CLI-free execution path, tracked in the Backlog) is expected to consume the same registry and token store rather than re-implementing OAuth.

**Implementation notes (Settings UI, FR.20.7):**
- Registry Add/Edit/Remove and the per-row Enable toggle persist immediately (`appsettings.json` write on every action) — unlike the rest of the Settings window's fields, which are held in copied ViewModel state and only committed on the window's main Save button. This is deliberate: the Authorize action (FR.20.4) already performs an immediate side effect (a network round-trip and a token-store write) regardless of the main Save button, so gating the rest of the registry's edits behind a separate, easily-forgotten Save click would create an inconsistent, partially-applied state.
- Editing an already-authorized `OAuth2` entry preserves its live discovery/connection state (`DiscoveryCompleted`, `NeedsReauthorization`, `ConnectedIdentity`) — changing the display name or an endpoint field does not silently invalidate an existing authorization.
- Discovery (FR.20.3) probes `.well-known/oauth-protected-resource` first; if it lists `authorization_servers`, the first entry's base URL is what's then probed for `.well-known/oauth-authorization-server` metadata, since some MCP servers separate the protected resource from its authorization server (RFC 9728). Falls back to probing the resource's own base URL directly when the protected-resource document is absent or has no such list.
- **Discovery-on-blur auto-fill:** the Add/Edit dialog's URL field triggers `IMcpOAuthService.DiscoverAsync` on `LostFocus` (not just when Authorize is clicked) for any `Http` transport, regardless of the currently-selected `AuthType` — so the Authorization/Token/Registration Endpoint fields in the `OAuth2` panel are already populated by the time the user switches Auth Type to `OAuth2`, whichever order they fill the form in. Never overwrites an endpoint the user already typed. `IMcpOAuthService.DiscoverAsync` is the same discovery logic `AuthorizeInteractiveAsync` uses internally, exposed as a standalone public method for this purpose. Silent on failure (network log only) — this is a convenience, not a requirement, and the user can still fill endpoints manually or retry via Authorize.
- **Bounded discovery + busy-state UI:** `DiscoverAsync` runs under its own short timeout (`Constants.ExternalMcp.DiscoveryTimeoutMs`, 8s), independent of the shared `HttpClient`'s 100s default — without this, a server that doesn't 404 unknown paths (e.g. one that routes every GET, including the `.well-known/...` probes, into its streamable-HTTP MCP handler) could hold the connection open and let `GetStringAsync` buffer an unbounded response body in memory for the full 100s. The Add/Edit dialog also cancels any prior in-flight discovery before starting a new one on the next `LostFocus` (and on dialog close), and disables the URL and OAuth endpoint fields it actually overwrites (`McpServerEditViewModel.IsDiscovering`) while a probe is running — so repeatedly tabbing in and out of the URL field can no longer stack up multiple concurrent unbounded probes, which previously manifested as the Settings window becoming unresponsive with climbing memory usage. `IsDiscovering`'s `IsEnabled` bindings deliberately stop at the fields discovery actually writes (URL, Authorization/Token/Registration Endpoint) rather than every OAuth2 field — disabling the Authentication `ComboBox` too (an always-visible, tab-adjacent control never written by discovery) was found to trigger the focus manager reentrantly, since `OnUrlLostFocus` set `IsDiscovering` synchronously while that same handler's `LostFocus` dispatch was still on the call stack; `OnUrlLostFocus` now `await Task.Yield()`s first so the disabling happens on the next UI-thread turn instead.
- The registry-to-`--mcp-config` merge logic (FR.20.2) lives in `IMcpConfigMerger`/`McpConfigMerger`, extracted from `AgentMcpServer` specifically so it depends on nothing but `IMcpOAuthService` and is unit-testable without the rest of `AgentMcpServer`'s dependency graph (scheduler, session registry, TDCP server, etc.).

---

---

## Amendments and additions (batch 2026-11-17)

**FR.20.10 — Registry through the Remote API.** The External MCP Server Registry is a daemon service shared by every client. A client lists, adds, edits, removes, enables, discovers and authorises servers through the Remote API (`mcp.*`) without ever reading a secret back. Secrets (header values, OAuth client secrets and tokens) are **write-only**: results carry `hasStaticHeaderValue`, `hasClientSecret`, `hasToken`. Changing a server's **origin** (URL or OAuth token endpoint) deletes its stored token and requires the secrets to be sent again.

**Import of the previous client's settings (decision A23 Q8) — WITHDRAWN 2026-11-17 (decision A47).** The daemon no longer serves the read-only `avalonia-ui` settings section (`settings.sections` lists `general`, `notifications`, `telegram`); asking for it is an unknown section (`-32602`). The registry rules above are unchanged.

---

## Amendments and additions (API Models, 2026-12-01)

| Existing | Amended by | Change |
|---|---|---|
| FR.20.5 Token storage, FR.20.10 Registry through the Remote API | FR.34.4, FR.34.5 | Provider API keys use the same patterns (DPAPI `CurrentUser`, write-only, `has…` flags, loopback only) in their own store `api-keys.dat`. They are **not** MCP registry entries and not `StaticHeader` values. |
| FR.20.7 Settings UI | FR.34.6 | The API Models tab follows this panel's layout. Unlike the registry, its row edits wait for the window Save (FR.34.6); only the stored-keys actions act at once. |
