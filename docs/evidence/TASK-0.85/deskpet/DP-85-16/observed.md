# DP-85-16 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **composition**: harness
- **timestamp (UTC)**: 2026-11-22T04:03:25.2163360+00:00
- **engine**: bundled aria2c 1.37.0
- **artifact**: docs/evidence/TASK-0.85/integration/Q85-engine-proofs.json
- **reason**: No replay: a fresh evaluation yields no contribution; real engine read-back shows the restriction was cleared, not re-applied.

## Claim
DP-16: restart with fresh state => no stale -j restriction replay; current (cleared) quality re-evaluated; real engine restored to current resolved value.

## Measured
- `fresh_service_evaluation_count`: 1
- `fresh_level`: Normal
- `fresh_contribution_count`: 0
- `fresh_contribution_value`: (null)
- `braked_effective_before_restart`: 3
- `effective_after_restart`: 16
- `simulation_note`: Restart simulated by a fresh BalanceService/BalanceContributor/CapResolver with fresh dwell state; production carries no persisted brake replay queue.

## Readback
- `max-concurrent-downloads_braked_before_restart`: 3
- `max-concurrent-downloads_after_restart`: 16

## Honesty
- Low-quality narrow-key values and elapsed dwell are injected G5 setup / simulated time (disclosed); all engine option read-backs are real. Harness-composed Core service is NOT shipped wiring (see DP-85-09).
- Zero getPeers calls; zero per-torrent option writes (R-85-24).

**verdict**: PASS
