# Provider Usage — Venice and OpenRouter usage endpoints

Live-call findings behind [FR.34.28–FR.34.33](/docs/requirements/FR.34-API-Models.md) (drafted 2026-12-02). Observations were taken 2026-12-02 with the keys in `docs/credentials.md` (gitignored).

## Venice.ai

Base: `https://api.venice.ai/api/v1`.

### `GET /api_keys/rate_limits` — the inference-key call the feature uses
Works with a plain **inference** key (`Authorization: Bearer <key>`), not only the admin key. This is the only call the usage feature needs.

Observed shape:
```json
{
  "data": {
    "accessPermitted": true,
    "apiTier": { "id": "paid", "isCharged": true },
    "balances": { "USD": 0, "DIEM": 0, "BUNDLED_CREDITS": 49.65961082 },
    "keyExpiration": null,
    "nextEpochBegins": "2026-12-03T00:00:00.000Z",
    "rateLimits": [ { "apiModelId": "...", "rateLimits": [ { "amount": 1000, "type": "RPM" } ] } ]
  }
}
```
Notes:
- `balances` are **absolute**, not utilisation. `BUNDLED_CREDITS` is the subscription credit balance the User mostly draws from; `USD` the paid balance.
- `nextEpochBegins` is the only reset anchor — a **daily** UTC rollover (the billing epoch). That is where the credit-bar reset comes from.
- The huge `rateLimits` array is irrelevant to usage tracking; only `balances` + `nextEpochBegins` are read.

### Admin-only endpoints (NOT used by the feature; noted for completeness)
`GET /billing/balance` and `GET /billing/usage-analytics` need the **admin** key. `usage-analytics` returns `byDate`/`byModel`/`byKey` over a `lookback` (`7d` default; `<n>d` — `30d` works, `1m` is rejected). Shape previews are saved under the profile tool-results (this session). They are deliberately out of scope because the Architect chose the inference-key + local-baseline design.

## OpenRouter

Base: `https://openrouter.ai/api/v1`.

### `GET /key` — the key's usage and limit
Observed shape (`Authorization: Bearer <key>`):
```json
{
  "data": {
    "label": "sk-or-v1-015...78a",
    "limit": 100,
    "limit_reset": null,
    "limit_remaining": 99.577761966,
    "usage": 0.422238034,
    "usage_daily": 0.296454598,
    "usage_weekly": 0.422238034,
    "usage_monthly": 0.422238034,
    "byok_usage": 0, "..._daily/weekly/monthly": 0,
    "is_free_tier": false,
    "expires_at": "2027-05-30T07:49:42.202Z",
    "effective_budget": {
      "scope": "key_limit", "limit_usd": 100, "spend_usd": 0.422238034,
      "remaining_usd": 99.577761966, "reset_interval": null, "resets_at": null
    },
    "budgets": [ ... ],
    "free_model_daily_requests": { "used": 0, "limit": 50, "remaining": 50 }
  }
}
```
Notes:
- Windows are **dollar amounts**: `usage_daily` (UTC day), `usage_weekly` (Mon UTC), `usage_monthly` (UTC month), plus all-time `usage`. There is no utilisation %.
- The **key limit** is `limit` (per-key credit limit). `effective_budget` is the budget that would block first, with `limit_usd`/`spend_usd`/`remaining_usd`/`reset_interval`/`resets_at`. `reset_interval` can be daily/weekly/monthly/null.

### `GET /credits` — account credit balance
```json
{ "data": { "total_credits": 5, "total_usage": 0.422238034 } }
```
The feature uses `total_credits` as the key-limit fallback **only** when `/key` has no `limit`.

## Mapping to Tessyn's two bars

| | Top bar | Bottom bar |
|---|---|---|
| Claude (today) | 5-hour utilisation % | 7-day utilisation % |
| Codex (today) | primary window % | secondary window % |
| **Venice** (new) | USD used % (cumulative, no reset) | Credits left % (daily `nextEpochBegins` reset) |
| **OpenRouter** (new) | Today $ (fill vs key limit) | Month $ (fill vs key limit, budget/month reset) |

The wire is already generic (`UsageWindowDto` has `label`, `durationMinutes`, `isStale`); the two new members are `usedUsd` (dollars-mode label) and `isCumulative` (omit the reset suffix).
