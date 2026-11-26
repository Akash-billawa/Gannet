# DP-84-15 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **timestamp (UTC)**: 2026-11-21T23:32:57.7502724+00:00
- **engine**: bundled aria2c 1.37.0
- **artifact**: docs/evidence/TASK-0.84/integration/Q84-engine-proofs.json
- **reason**: Registered and contribution value reported separately; engine option unchanged proves inertness.

## Claim
DP-15: master off => contributor unregistered AND contribution removed (reported SEPARATELY, 0.83 R-83-04); engine unchanged.

## Measured
- `Registered`: False
- `contribution_value`: (null)
- `contribution_object_null`: True
- `watchdog_in_resolver_contribution_snapshot`: False
- `status`: Idle
- `level`: Normal

## Readback
- `max-concurrent-downloads_before_master_off`: 2
- `max-concurrent-downloads_after_master_off`: 2

## Honesty
- Timing/dwell is injected (simulated); engine option read-back is real. Harness-composed Core service is NOT shipped wiring (see DP-09).

**verdict**: PASS
