# DP-76-05 — 30-minute periodic-Linter wall-clock soak — observed

Ran 2026-11-18T02:05:39Z → 02:35:40Z (30 min wall clock), 6 periodic Linter cycles at 300 s. Evidence: `soak/summary.json`, `soak/progress-last.json`.

| Criterion | Required | Observed | Result |
|---|---|---|---|
| Wall clock | 30 min | 30 min | PASS |
| Cycles | ≥6 | 6 | PASS |
| Finding count per cycle | stable, no storm | `Warn:1,Info:3` on **all six** cycles (4 findings/cycle) | PASS |
| Journal rate | ≤ 5 ev/s | 0.023 ev/s (42 events / 1800 s) | PASS |
| Engine mutations from Linter | 0 changeOption | 0 | PASS |
| getPeers from Linter | 0 | 0 | PASS |
| bitfield from Linter | 0 | 0 | PASS |

**Harness flag note.** `summary.json` records `"finding_counts_stable": false, "verdict": "REVIEW"` because the harness's stability predicate was hard-coded to expect `Warn:2`, while the Linter's default snapshot produces `Warn:1,Info:3`. The observed cycle log shows the *identical* finding-count string `Warn:1,Info:3` on all six cycles — i.e. the counts are stable and there is no finding storm. This is a harness expectation bug, the same class as the 0.73 soak's 99-vs-100 off-by-one; the substantive budget criteria all pass. R-74-03 CLOSED on the observed metrics, with the harness flag documented here rather than silently edited.
