# DP-80-04 — ratio/time goal met transition — observed (2026-11-19)

Real bundled aria2 1.37.0 harness `dp80live`. Evidence: `integration/dp80live.json`.

- Goal evaluated with a 0-minute time goal so it is achievable with zero upload on the
  loopback seeder (`uploadLength=0`): `goal_met=true`, `force_save=true`.
- A `.aria2` control file was present before the stop (`aria2_present=true`).
- Force-stop through the Gate succeeded; payload files remained on disk (`payload_preserved=true`).
- `seed.goal_met` journal carries `local_ratio` + `elapsed_minutes` (pin verified).

Verdict: **PASS — goal met sets force-save before stop; .aria2 and payload preserved.**

DeepSeek DP-80-15 review recorded `expected_failure_class=evaluator` (goal-met → force-save → stop
sequence is owned by `SeedGoalEvaluator`): `deepseek/review-DP-80-15.md`.
