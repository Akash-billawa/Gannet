# DP-84-13 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **timestamp (UTC)**: 2026-11-21T23:32:57.7108538+00:00
- **engine**: bundled aria2c 1.37.0
- **artifact**: docs/evidence/TASK-0.84/integration/Q84-engine-proofs.json
- **reason**: Signal-health honesty is evaluated against the real API; engine read-back confirms no memory speed write occurred.

## Claim
DP-13: B7 absent => no working-set provider. Memory ladder configured-but-unknown => Degraded (never Healthy) and no memory speed-write; default config ships the ladder disabled-and-disclosed (connection-only coverage).

## Measured
- `configured_unknown_status`: Degraded
- `configured_unknown_signals`: workingSetBytes:unknown
- `configured_enabled_ladders`: connection, memory
- `configured_memory_speed_contribution_present`: False
- `default_enabled_ladders`: connection
- `default_status`: Healthy
- `default_working_set_reported`: Unknown (not monitored on this build)

## Readback
- `note`: No engine option is written by the memory ladder under Unknown pressure; connection ladder read-back is evidenced in DP-10..12.
- `max-overall-download-limit`: 123456

## Honesty
- Timing/dwell is injected (simulated); engine option read-back is real. Harness-composed Core service is NOT shipped wiring (see DP-09).

**verdict**: PASS
