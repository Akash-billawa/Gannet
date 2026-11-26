# DP-83-11 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **timestamp (UTC)**: 2026-11-21T22:17:03.1832793+00:00
- **reason**: Frozen §6 DP-11: real job paused by the production actuator and read back over JSON-RPC (v1 mislabelled this DP-13).
- **artifact**: docs/evidence/TASK-0.83/integration/Q83-engine-proofs-v2.json

## Measured
- `ruleset_saved`: True
- `gid`: 72aa99c8f58d8244
- `real_status_before_rule`: active
- `decision_action`: Pause
- `decision_autonomy`: Automatic
- `decision_privacy`: False
- `requested`: 1
- `applied`: 1
- `blocked`: 0
- `dry_run`: 0
- `receipts`: System.String[]

## Readback
- `status_before_apply`: active
- `status_after_apply`: paused

**verdict**: PASS
