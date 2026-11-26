# DP-83-20 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **timestamp (UTC)**: 2026-11-21T22:17:03.4434949+00:00
- **reason**: Fresh RulesService after simulated restart applied exactly one current-state action; the five missed pre-restart evaluations were not replayed.
- **artifact**: docs/evidence/TASK-0.83/integration/Q83-engine-proofs-v2.json

## Measured
- `ruleset_saved`: True
- `gid`: f5f6103957a22901
- `pre_restart_evaluations`: 5
- `pre_restart_action_requests`: 5
- `pre_restart_engine_actions`: 0
- `fresh_service_ruleset_saved`: True
- `current_action_requests`: 1
- `requested`: 1
- `applied`: 1
- `total_engine_actions_after_restart`: 1

## Readback
- `status_before_restart`: active
- `status_before_apply`: active
- `status_after_apply`: paused
- `backlog_replayed`: False

**verdict**: PASS
