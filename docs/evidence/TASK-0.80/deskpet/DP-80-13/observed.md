# DP-80-13 — 100-seed-goal soak — observed (2026-11-19)

Evidence: `soak/DP-80-13.json`.

100 torrents, 25 each with goals ratio 1.0 / ratio 2.0 / time 60 min / unlimited; 20 evaluation
cycles over the same state machine. `met_by_mode = {Ratio: 500, Time: 500}`, `goal_met_events=500`,
`ratio_ledger_rows=100`, unlimited torrents never completed (no spurious stops).

This is a deterministic soak of the evaluator + ledger state machine rather than a 30-minute
wall-clock run; CPU and RPC byte-rate were not measured and are not claimed.

Verdict: **PASS (deterministic state-machine soak)**.
