# DP-85-12 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **composition**: harness
- **timestamp (UTC)**: 2026-11-22T04:03:25.1058737+00:00
- **engine**: bundled aria2c 1.37.0
- **artifact**: docs/evidence/TASK-0.85/integration/Q85-engine-proofs.json
- **reason**: Cross-class composition (HARD < SOFT) proven on the real engine with an independent GetGlobalOptionAsync read-back.

## Claim
DP-12: SOFT never raises. A user HARD -j below the Cautious SOFT value wins C1 min-of-constraints; real engine read-back stays at HARD.

## Measured
- `soft_cautious_value`: 3
- `user_hard_value`: 2
- `effective_concurrent_from_C1`: 2
- `binding_sources`: user-explicit
- `hard_provider`: user-explicit

## Readback
- `max-concurrent-downloads_after`: 2
- `expected_hard`: 2

## Honesty
- Low-quality narrow-key values and elapsed dwell are injected G5 setup / simulated time (disclosed); all engine option read-backs are real. Harness-composed Core service is NOT shipped wiring (see DP-85-09).
- Zero getPeers calls; zero per-torrent option writes (R-85-24).

**verdict**: PASS
