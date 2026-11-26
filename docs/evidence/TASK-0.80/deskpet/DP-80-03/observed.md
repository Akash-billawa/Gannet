# DP-80-03 — ratio ledger correctness — observed (2026-11-19)

Real bundled aria2 1.37.0 + local tracker/seeder, self-contained harness `dp80live`.
Evidence: `integration/dp80live.json`, `build/P-80-02-lifecycle.json`.

- `tellStatus` during seeding: `seeder=true`, `completedLength=884777`, `uploadLength=0`.
- `RatioLedger.Sample` recorded uploaded/downloaded totals; `local_ratio=0` and
  `RatioCalculator.Compute(up, dl)` matched exactly (`formula_ok=true`).
- Ledger persists across sessions (pin `RatioCalculator_LedgerPersistsAcrossSessions`).

Verdict: **PASS — ledger matches tellStatus fields; local ratio uses aria2 formula.**
