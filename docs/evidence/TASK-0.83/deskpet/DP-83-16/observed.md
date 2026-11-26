# DP-83-16 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **timestamp (UTC)**: 2026-11-21T22:02:47.4885188+00:00
- **reason**: RuleDecision with Privacy=Unknown and Automatic autonomy was blocked by the Gate with reason ask-first-required; the real engine state was unchanged.
- **artifact**: docs/evidence/TASK-0.83/integration/Q83-engine-proofs.json

## Measured
- `gid`: c8e5601c2ed376e2
- `decision_privacy`: Unknown
- `decision_autonomy`: Automatic
- `privacy_to_gate_bool`: True
- `gate_allowed`: False
- `gate_reason`: ask-first-required
- `requested`: 1
- `applied`: 0
- `blocked`: 1
- `dry_run`: 0

## Readback
- `status_before_apply`: active
- `status_after_apply`: active
- `engine_state_unchanged`: True

**verdict**: PASS
