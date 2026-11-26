# DP-84-11 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **timestamp (UTC)**: 2026-11-21T23:32:57.6386361+00:00
- **engine**: bundled aria2c 1.37.0
- **artifact**: docs/evidence/TASK-0.84/integration/Q84-engine-proofs.json
- **reason**: Active withdrawal proven by contributor state and engine read-back; release dwell driven by injected clock (disclosed).

## Claim
DP-11: pressure cleared => watchdog actively withdraws (no expiry reliance) => C1 resolves unconstrained HARD -j => engine restored, read back.

## Measured
- `observed_real_connections`: 4
- `release_budget`: 400
- `level_after_release`: Normal
- `contribution_after_release_null`: True
- `effective_concurrent_after_release`: 16
- `contributor_is_registered`: True
- `contribution_value`: (null)

## Readback
- `max-concurrent-downloads_braked`: 2
- `max-concurrent-downloads_restored`: 16

## Honesty
- Timing/dwell is injected (simulated); engine option read-back is real. Harness-composed Core service is NOT shipped wiring (see DP-09).

**verdict**: PASS
