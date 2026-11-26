# DP-85-15 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **composition**: harness
- **timestamp (UTC)**: 2026-11-22T04:03:25.1653696+00:00
- **engine**: bundled aria2c 1.37.0
- **artifact**: docs/evidence/TASK-0.85/integration/Q85-engine-proofs.json
- **reason**: engineRunning is a real narrow-key snapshot field injected as False (engine-down state simulated); the real engine option read-back is unchanged.

## Claim
DP-15: engine not running => Idle, Normal, no contribution; real engine option unchanged.

## Measured
- `snapshot_engine_running`: False (injected narrow-key engine state; harness engine is actually alive)
- `status`: Idle
- `level`: Normal
- `score`: Mixed
- `contribution_count`: 0
- `contribution_value`: (null)

## Readback
- `max-concurrent-downloads_before`: 2
- `max-concurrent-downloads_after`: 2

## Honesty
- Low-quality narrow-key values and elapsed dwell are injected G5 setup / simulated time (disclosed); all engine option read-backs are real. Harness-composed Core service is NOT shipped wiring (see DP-85-09).
- Zero getPeers calls; zero per-torrent option writes (R-85-24).

**verdict**: PASS
