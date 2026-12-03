# TC.AM.02 — Provider usage: tracked Venice and OpenRouter usage in the status bar

Related requirements: [FR.34.28–FR.34.33](/docs/requirements/FR.34-API-Models.md). Use cases: [UC.AM.02](/docs/usecases/UC.AM.02-Provider-Usage.md). Wire: [tdcp-spec 10.A15](/docs/refactoring/tdcp-spec.md). **Draft, 2026-12-02.**

**Legend.**
- UNIT: xUnit tests in `TessynDesktop.Tests` and the WPF view-model tests in `TessynDesktop.WPF.Tests`.
- INTEGRATION: tests in which the daemon runs in the test process against **fake provider** HTTP services (`FakeVenice`/`FakeOpenRouter` on loopback ports) with fake keys.
- E2E: WPF end-to-end through `tools\e2e\Run-WpfE2E.ps1` with the fake providers.
- MANUAL: tests against the real providers with the User's keys.

**Fixture P.**
- **Models:** `api:venice-4` (host `api.venice.ai`, key `venice-test`) and `api:opr-deepseek` (host `openrouter.ai`, key `or-test`). Their `ApiKeyName` resolves to the fake provider's outbound path.
- **Fake providers** answer `GET /v1/api_keys/rate_limits` (Venice) and `GET /v1/key` + `GET /v1/credits` (OpenRouter) from scripted bodies; the key store's recipient gets *only* the body, never the key.

| TC | Title | Kind | UC | FR |
|---|---|---|---|---|
| TC.AM.87 | Provider detection by host: `api.venice.ai` → `venice`; `openrouter.ai` and `eu.openrouter.ai` → `openrouter`; a provider on any other host is untracked (no provider bars). Port and path do not matter. One list (`Constants.ApiModels.Usage.Providers`) with the first host match winning. | UNIT | UC.AM.02 | FR.34.28 |
| TC.AM.88 | The provider key is never returned: the poll goes through the key store's recipient; the service receives the body; no test method takes a key value. A fake key store records that it made the GET and no value left it. | UNIT | UC.AM.02 | FR.34.4, FR.34.26, FR.34.28 |
| TC.AM.89 | Venice baseline: the first good reading remembers `bundle` and `USD`; a grow-only baseline (a larger bundle raises it; a smaller one does not); the bottom bar utilisation = `bundle / baseline × 100`, clamped. | UNIT | UC.AM.02.01 | FR.34.29 |
| TC.AM.90 | Venice windows: credit bar `label: "Credits"`, `resetsAtUtc` = `nextEpochBegins`; USD bar `label: "USD"`, `isCumulative: true` (no reset); `(baselineUsd − usd) / baselineUsd` (0 when `baselineUsd` = 0); a balance with no `USD` omits the dollar bar; a balance with no bundle shows a zero-filled credit bar. | UNIT, INTEGRATION | UC.AM.02.01 A2 | FR.34.29, FR.34.31 |
| TC.AM.91 | Venice recovery: after a spend `bundle` drops and `USD` falls — the bottom bar drops and the top bar **rises**, no reset suffix. A later top-up with a higher `bundle` raises the baseline and recovers the bottom bar without moving the dollar bar. | UNIT | UC.AM.02.01 A1 | FR.34.29 |
| TC.AM.92 | OpenRouter windows: `usage_daily` → today (`utilization` = `used / limit`, `resetsAtUtc` = next UTC midnight); `usage_monthly` → month (reset = `effective_budget.resets_at` when monthly, else UTC month end); a missing `limit` with `/credits` `total_credits` uses it. | UNIT, INTEGRATION | UC.AM.02.02 | FR.34.30 |
| TC.AM.93 | OpenRouter no limit: no `limit` and no `total_credits` → both bars show `usedUsd`, `utilization` 0 %, never "exhausted", and the line asks the User to confirm the limit. | UNIT | UC.AM.02.02 A1 | FR.34.30, FR.34.31 |
| TC.AM.94 | `UsageWindowDto` wire: `usedUsd` (nullable decimal) and `isCumulative` (nullable bool, absent = false) round-trip; an older daemon's window lacks both and does not throw. | UNIT, INTEGRATION | UC.AM.02 | FR.34.31 |
| TC.AM.95 | `usage.get` with `modelId` (`api:<slug>`) answers `engine: "api"`, `profileName` = the display name, and the two provider windows; without `modelId` the Claude profile result is unchanged. | INTEGRATION | UC.AM.02 | FR.34.33 |
| TC.AM.96 | Fetch-on-input: `session.send` on a tracked-provider session invalidates that model's cache and refetches; the WPF send path does the same through the shared service; a send on a Claude session does not call the provider. | INTEGRATION | UC.AM.02.01 | FR.34.32 |
| TC.AM.97 | Five-minute poll while a tracked session runs; no poll for an idle session and no poll for an untracked provider. A failed read keeps the last reading; a 401 stops retries and freezes the earlier reading. | UNIT, INTEGRATION | UC.AM.02.01 A3 | FR.34.32, FR.18.5 |
| TC.AM.98 | WPF status bar: for `api:venice-4` it shows `Credits` and `USD` (the second without a reset) and the line `Credits left <n> · USD left <n>`; switching to a Claude session returns the profile bars. | UNIT | UC.AM.02.01, UC.AM.02.03 | FR.34.31, FR.18.3 |
| TC.AM.99 | WPF amount label: `Today: $1.23 (used)` and `Month: $2.10 (used) / Limit left $<n>` format from `usedUsd`; a null `usedUsd` shows no dollar amount. | UNIT | UC.AM.02.02 | FR.34.31 |
| TC.AM.100 | Web (mock `usage.get`): a `usage.get` result with `engine: "api"`, `usedUsd` and `isCumulative` renders the amount in the bar label and hides the reset for the cumulative bar; no new capability in `client.hello`. | E2E | UC.AM.02 | FR.34.33, FR.34.31 |
| TC.AM.101 | Real Venice, manual: as TC.AM.89–91 but against `api.venice.ai` with the User's inference key; the bars track a real spend and the baseline recovers on a top-up. | MANUAL | UC.AM.02.01 | FR.34.29 |
| TC.AM.102 | Real OpenRouter, manual: as TC.AM.92–93 against `openrouter.ai` with the User's key; today/month match the dashboard. | MANUAL | UC.AM.02.02 | FR.34.30 |
