# DP-84-14 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **timestamp (UTC)**: 2026-11-21T23:32:57.7325583+00:00
- **engine**: bundled aria2c 1.37.0
- **artifact**: docs/evidence/TASK-0.84/integration/Q84-engine-proofs.json
- **reason**: Cross-class composition proven on the real engine with HARD < SOFT brake value.

## Claim
DP-14: SOFT never raises. A user HARD -j cap lower than the brake value wins C1 min-of-constraints; engine read-back stays at HARD.

## Measured
- `soft_brake_value`: 4
- `user_hard_value`: 2
- `effective_concurrent_from_C1`: 2
- `binding_sources`: user-explicit
- `hard_provider`: user-explicit

## Readback
- `max-concurrent-downloads_after`: 2
- `expected_hard`: 2

## Honesty
- Timing/dwell is injected (simulated); engine option read-back is real. Harness-composed Core service is NOT shipped wiring (see DP-09).

**verdict**: PASS
