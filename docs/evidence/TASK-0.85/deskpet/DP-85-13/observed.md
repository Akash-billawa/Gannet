# DP-85-13 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **composition**: harness
- **timestamp (UTC)**: 2026-11-22T04:03:25.1263239+00:00
- **engine**: bundled aria2c 1.37.0
- **artifact**: docs/evidence/TASK-0.85/integration/Q85-engine-proofs.json
- **reason**: Registered and contribution value reported separately; unchanged real engine read-back proves inertness.

## Claim
DP-13: master off => contributor UNREGISTERED and contribution REMOVED, reported SEPARATELY (0.83 R-83-04); real engine option unchanged.

## Measured
- `Registered`: False
- `contribution_value`: (null)
- `contribution_object_null`: True
- `balance_in_resolver_contribution_snapshot`: False
- `status`: Idle
- `level`: Normal

## Readback
- `max-concurrent-downloads_before_master_off`: 2
- `max-concurrent-downloads_after_master_off`: 2

## Honesty
- Low-quality narrow-key values and elapsed dwell are injected G5 setup / simulated time (disclosed); all engine option read-backs are real. Harness-composed Core service is NOT shipped wiring (see DP-85-09).
- Zero getPeers calls; zero per-torrent option writes (R-85-24).

**verdict**: PASS
