# DP-83-12 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **timestamp (UTC)**: 2026-11-21T22:17:03.2096053+00:00
- **reason**: Real paused job resumed by the production actuator; TellStatusAsync read-back = active.
- **artifact**: docs/evidence/TASK-0.83/integration/Q83-engine-proofs-v2.json

## Measured
- `ruleset_saved`: True
- `gid`: c8e027cabe4172c3
- `initial_status`: active
- `setup_status_after_real_pause`: paused
- `decision_action`: Resume
- `requested`: 1
- `applied`: 1
- `blocked`: 0
- `dry_run`: 0
- `receipts`: System.String[]

## Readback
- `status_before_apply`: paused
- `status_after_apply`: active

**verdict**: PASS
