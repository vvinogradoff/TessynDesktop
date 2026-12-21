# ISSUE.019: In streaming mode each turn reports the process's running cost, not its own

**Status:** Draft, opened at the Architect's request (A7.Q3, 2026-12-21). To fix after ISSUE.018 lands. Nothing is fixed yet.
**Affects:** streaming mode (FR.19) of the Claude engine; turn cost (FR.17.1) and everything that adds turn costs up.

## Summary

In streaming mode one `claude -p --input-format stream-json` process serves many turns. Each turn ends with a `result` event, and Tessyn takes that event's `total_cost_usd` as the cost of the turn. In a long-lived process that field is the **running total of the process**, not the cost of the turn. So every turn after the first reports too much. Any sum of turn costs counts the earlier turns again and again.

`usage.input_tokens` and `usage.output_tokens` in the same event are per turn, so token counts are right. Only the cost is wrong.

## Evidence

From the ISSUE.018 spike on CLI 2.1.353 (`.st-work/spike-018-report.md`, "Side observation"): one streaming process, two turns. The first `result` reported `total_cost_usd` 0.00308. The second, a 6-token turn, reported 0.00361. That is the total so far, not about 0.0005 for the second turn.

One-shot turns (`claude -p` per turn) are not affected: one process, one turn, so the running total is the turn's cost.

## Where the code takes it

- `code/TessynDesktop.Core/Services/ClaudeStreamEventParser.cs:183`: reads `total_cost_usd` into `ClaudeStreamEvent.CostUsd`.
- `code/TessynDesktop.Core/Services/Engines/ClaudeEventTranslator.cs:48`: passes it on as the turn's cost (0 for API models, FR.34.17).
- `code/TessynDesktop.Core/Services/HeadlessTurnSink.cs:158` and `code/TessynDesktop.Core/Services/Turns/TurnRun.cs:149`: report it as the turn's usage.
- `code/TessynDesktop.Core/Services/SessionTurnService.cs:382, 471`: write it into the turn result.

Still to check: which totals add turn costs up (session cost, budget `get_budget`, usage views) and how much past data is inflated.

## Proposed fix (for discussion)

1. The streaming engine keeps the last `total_cost_usd` it saw per process. A turn's cost is the new value minus that one. A new process starts again from 0.
2. A turn that injected messages (FR.12.40) and so spans several `result` events gets the difference across all of them.
3. If the value ever goes down (a new process the engine didn't notice), take the value as is and log it.
4. Tests: a fake CLI that reports a running total over three turns; the turn costs and the session total must equal the per-turn costs.
5. Past session data is not corrected, unless the Architect wants that.
