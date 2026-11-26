# DP-84-16 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **timestamp (UTC)**: 2026-11-21T23:32:57.7680477+00:00
- **engine**: bundled aria2c 1.37.0
- **artifact**: docs/evidence/TASK-0.84/integration/Q84-engine-proofs.json
- **reason**: Flag semantics mirror the shipped apply gate; engine read-back proves no direct fallback write.

## Claim
DP-16: UseCapResolver=false => the apply path is inert (mirrors SettingsService.TickResolvedCaps early return); no fallback direct write; engine unchanged.

## Measured
- `UseCapResolver`: False
- `connection_pressure`: True
- `contribution_published`: 2
- `change_global_calls`: 0

## Readback
- `max-concurrent-downloads_before`: 2
- `max-concurrent-downloads_after`: 2

## Honesty
- Timing/dwell is injected (simulated); engine option read-back is real. Harness-composed Core service is NOT shipped wiring (see DP-09).

**verdict**: PASS
