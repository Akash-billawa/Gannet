# deepseek.review — DP-80-15 (pre-run design review)

- claim: Without `force-save=true` before `aria2.remove`, the `.aria2` control file and the session
  entry are lost; the single failing assertion is control-file existence after restart.
- manual_check: DP-80-04 live run via `dp80live` harness — `force_save=true`, `.aria2` present,
  payload preserved, Gate stop allowed (`integration/dp80live.json`).
- decision: CONFIRMED. `expected_failure_class=evaluator` — `SeedGoalEvaluator` owns the
  goal-met → force-save → stop sequence; a missing force-save is an evaluator bug, not controller.
