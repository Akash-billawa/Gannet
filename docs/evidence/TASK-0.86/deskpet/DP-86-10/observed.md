# DP-86-10 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **tier_qualifier**: harness composition (real engine narrow keys; Core scorer composed in harness)
- **composition**: harness
- **timestamp (UTC)**: 2026-11-22T05:43:39.1547671+00:00
- **engine**: bundled aria2c 1.37.0
- **artifact**: docs/evidence/TASK-0.86/integration/Q86-engine-proofs.json
- **verdict**: PASS

## Claim
DP-10: real engine stopped (process exited, RPC refused) => no score published; badge shows idle/unknown, never a number.

## measured
- `engine_pid`: 10996
- `engine_process_exited`: True
- `rpc_after_stop`: refused
- `snapshot_engine_running`: False
- `published_count_before`: 4
- `published_count_after`: 4
- `last_result_null`: True
- `latest_by_torrent_count`: 0
- `badge_idle_text`: —
- `confidence_idle_text`: None
- `age_idle_text`: no score

## readback
- `source`: REAL bundled aria2c process actually stopped; RPC probe refused
- `note`: EngineRunning=False is the real observation field; harness-composed host (disclosed).

## Reason (honest)
Real engine-down state measured; scorer published nothing and the badge renders idle/unknown.

