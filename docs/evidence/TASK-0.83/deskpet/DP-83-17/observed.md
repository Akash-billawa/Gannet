# DP-83-17 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **timestamp (UTC)**: 2026-11-21T22:17:03.3463077+00:00
- **reason**: Stale snapshot forced via BuiltAtUtc older than the production maxFactAge; evaluator emitted stale_facts with no action, Apply applied zero, Doctor case present.
- **artifact**: docs/evidence/TASK-0.83/integration/Q83-engine-proofs-v2.json

## Measured
- `ruleset_saved`: True
- `gid`: fe0a052f6a8c9095
- `snapshot_built_utc`: 2026-11-21T22:15:53.3329704+00:00
- `evaluated_now_utc`: 2026-11-21T22:17:03.3329704+00:00
- `max_fact_age_seconds`: 10
- `snapshot_is_stale`: True
- `decisions`: 1
- `stale_facts_reasons`: 1
- `action_requests`: 0
- `requested`: 0
- `applied`: 0
- `doctor_case_id`: stale_facts
- `doctor_case_test`: Snapshot age vs maxFactAge
- `doctor_case_autonomy_default`: AskFirst

## Readback
- `status_before_apply`: active
- `status_after_apply`: active
- `engine_unchanged`: True

**verdict**: PASS
