# DP-83-15 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **timestamp (UTC)**: 2026-11-21T22:02:47.4693379+00:00
- **reason**: Held condition re-evaluated 20 times over ~500ms real time; Gate used its real 300s cooldown and blocked 19 of 20 requests, with one edge-triggered gate_blocked event.
- **artifact**: docs/evidence/TASK-0.83/integration/Q83-engine-proofs.json

## Measured
- `ruleset_saved`: True
- `gid`: 87e97cc9026ce3d0
- `real_wall_clock_ms`: 527.8
- `simulated_clock_advance_ms`: 527.8
- `live_gate_cooldown_seconds`: 300
- `evaluations`: 20
- `requested`: 20
- `applied`: 1
- `blocked`: 19
- `dry_run`: 0
- `gate_decisions_allowed`: 1
- `gate_decisions_denied`: 19
- `gate_reason_cooldown_active`: 19
- `rules_action_applied_journal_delta`: 1
- `rules_gate_blocked_journal_delta`: 1

## Readback
- `status_after_loop`: paused
- `engine_actions_via_applied_journal`: 1
- `edge_triggered_blocked_events`: 1
- `blocked_is_not_per_evaluation`: True

**verdict**: PASS
