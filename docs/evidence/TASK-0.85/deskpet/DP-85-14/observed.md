# DP-85-14 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **composition**: harness
- **timestamp (UTC)**: 2026-11-22T04:03:25.1453833+00:00
- **engine**: bundled aria2c 1.37.0
- **artifact**: docs/evidence/TASK-0.85/integration/Q85-engine-proofs.json
- **reason**: Flag semantics mirror the shipped apply gate; unchanged real engine read-back proves no direct fallback write.

## Claim
DP-14: UseCapResolver=false => the apply path is inert (mirrors SettingsService.TickResolvedCaps early return); no fallback direct write; real engine unchanged.

## Measured
- `UseCapResolver`: False
- `score`: Poor
- `contribution_published`: 3
- `change_global_calls`: 0

## Readback
- `max-concurrent-downloads_before`: 2
- `max-concurrent-downloads_after`: 2

## Honesty
- Low-quality narrow-key values and elapsed dwell are injected G5 setup / simulated time (disclosed); all engine option read-backs are real. Harness-composed Core service is NOT shipped wiring (see DP-85-09).
- Zero getPeers calls; zero per-torrent option writes (R-85-24).

**verdict**: PASS
