# UC.AM.02 — Provider usage: tracked Venice and OpenRouter usage in the status bar

Related requirements: [FR.34.28–FR.34.33](/docs/requirements/FR.34-API-Models.md) (amends FR.18.3). Use cases: [UC.AM.01](/docs/usecases/UC.AM.01-API-Models.md). Wire: [tdcp-spec 10.A15](/docs/refactoring/tdcp-spec.md). Test cases: [TC.AM.02](/docs/testcases/TC.AM.02-Provider-Usage.md). **Draft, 2026-12-02.**

## Actors

- **User** — the person at this PC; they hold a Venice key, an OpenRouter key, and a Claude plan.
- **Daemon** — holds the keys in the API key store and polls the providers.
- **Provider** — Venice (`api.venice.ai`) or OpenRouter (`openrouter.ai`).
- **WPF client** and **Tessyn Web** — show the status-bar plan bars.

## Preconditions

- The daemon runs with agent tools enabled. `Settings > API Models` holds a model whose endpoint host is a tracked provider (FR.34.28) and whose key is stored.
- The open session's stored model is that API model.

---

## UC.AM.02.01 — Venice shows credits left and USD used

**Trigger:** the User opens a session whose model is a Venice API model (`api:<slug>`, endpoint at `api.venice.ai`).

1. The daemon fetches `GET https://api.venice.ai/api/v1/api_keys/rate_limits` with the model's key and remembers the first `bundle` and `USD` balances as the baseline.
2. On the status bar, the bottom bar shows **Credits** — bundled credits remaining against the baseline, with the daily reset (`resets 00:00` or the local short form).
3. The top bar shows **USD** — the dollar drawdown since tracking began (`(baseline − now) / baseline`), with **no reset suffix**.
4. Sending a message refetches; the bars move to the new balances at once.

**Outcome:** the User sees, at a glance, how many credits are left and how much USD they have drawn since the app started.

**Alternative A1, USD top-up:** the balance grows (the User bought credits). The baseline rises so the bars recover instead of showing a stuck oversize figure.
**Alternative A2, credits only:** the account has no `USD` balance. Only the credit bar shows.
**Alternative A3, a bad key:** the provider answers 401. The bars show the last reading and stop retrying for the daemon run (FR.18.5).

---

## UC.AM.02.02 — OpenRouter shows today and month in dollars

**Trigger:** the User opens a session whose model is an OpenRouter API model.

1. The daemon fetches `GET https://openrouter.ai/api/v1/key` (and `/credits` for the limit) with the model's key.
2. The top bar shows **Today** — today's spend in dollars, filled against the key's limit.
3. The bottom bar shows **Month** — this month's spend, filled against the limit, with the reset at the budget's `resets_at` (or the month end).
4. The label line under the bars shows `Limit left $<n>` (or `Confirm your limit on OpenRouter` when there is no limit).

**Outcome:** the User sees today's and this month's OpenRouter spend without opening the dashboard.

**Alternative A1, no key limit:** the key has no `limit`. The bars show the dollar amounts and never colour "exhausted"; the line asks the User to confirm the limit.
**Alternative A2, a bad key:** as Venice A3.

---

## UC.AM.02.03 — Switching back to a Claude session

**Trigger:** the User switches to a Claude, GPT or local session.

1. The status bar returns to the Claude profile bars (5-hour / 7-day) exactly as before.

**Outcome:** provider usage is only shown for a tracked provider's API session; nothing else changes.
