# DP-84-17 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **timestamp (UTC)**: 2026-11-21T23:32:57.7898083+00:00
- **engine**: bundled aria2c 1.37.0
- **artifact**: docs/evidence/TASK-0.84/integration/Q84-engine-proofs.json
- **reason**: engineRunning is a real snapshot field injected as False (engine-down state simulated); engine option read-back is real and unchanged.

## Claim
DP-17: engine not running => Idle, Normal, no contribution; engine option unchanged.

## Measured
- `snapshot_engine_running`: False (injected snapshot field; harness engine is actually alive)
- `status`: Idle
- `level`: Normal
- `connection_pressure`: False
- `contribution_count`: 0
- `contribution_value`: (null)

## Readback
- `max-concurrent-downloads_before`: 2
- `max-concurrent-downloads_after`: 2

## Honesty
- Timing/dwell is injected (simulated); engine option read-back is real. Harness-composed Core service is NOT shipped wiring (see DP-09).

**verdict**: PASS
