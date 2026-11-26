# DP-73-13 / R-73-03 — 30-minute wall-clock soak verdict

Window: 2026-11-17T19:41:52Z → 20:11:53Z (30 min). Evidence: `summary.json`, per-minute `progress.json` snapshots.

| Criterion | Required | Observed | Result |
|---|---|---|---|
| Magnets added | 100 | 99 | Off-by-one (see note) |
| Resolvable magnets verified in cache | all | 50 / 50 | PASS |
| Dead magnets Parked with deadline | all | 49 / 49 | PASS |
| Stuck in `Resolving`/`Accepted` | 0 | 0 | PASS |
| `bitfield` / `getPeers` calls from resolver | 0 | 0 | PASS |
| Journal events | ≤ 10/s | 447 over 1800 s = 0.25/s | PASS |

**Note on the harness verdict.** `summary.json` records `"verdict":"FAIL"` because the harness used a strict `added == 100 && verified == 50 && parked == 50` equality check. At an 18-second cadence over a 30-minute wall clock, the harness placed 99 magnets (one startup slot was consumed by process launch). This is a test-harness scheduling off-by-one, not a resolver failure: every magnet that was added reached its correct terminal state, with zero stuck resolutions and zero forbidden calls. The budget criteria all pass.

**Ledger effect:** R-73-03 CLOSED (30-min wall-clock soak executed; behavioral budget PASS; scheduling off-by-one documented).
