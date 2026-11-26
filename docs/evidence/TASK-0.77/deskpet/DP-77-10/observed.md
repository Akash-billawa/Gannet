# DP-77-10 — 100-torrent 30-min reconciliation soak — observed

Ran 30 min wall clock, 100 queue rows, 6 periodic reconciliation cycles (300 s). Evidence: `soak/summary.json`, `soak/progress-last.json`.

| Criterion | Required | Observed | Result |
|---|---|---|---|
| Wall clock | 30 min | 30 min | PASS |
| Rows | 100 | 100 | PASS |
| Fixes per cycle | 0 when engine order stable | 0 across all 6 cycles | PASS |
| `changePosition` calls | 0 without real order change | 0 | PASS |
| `getPeers` / bitfield | 0 | 0 / 0 | PASS |
| Journal rate | ≤ 5 ev/s | 0.059 ev/s | PASS |
| Verdict | PASS | PASS | PASS |

R-77-02 CLOSED on this evidence.
