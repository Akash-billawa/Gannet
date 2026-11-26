# DP-84-10 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **timestamp (UTC)**: 2026-11-21T23:32:57.6090163+00:00
- **engine**: bundled aria2c 1.37.0
- **artifact**: docs/evidence/TASK-0.84/integration/Q84-engine-proofs.json
- **reason**: Engine option value measured on bundled aria2c; snapshot dwell driven by injected clock (disclosed). Harness-composed Core service, NOT shipped wiring.

## Claim
DP-10: real connection pressure (budget below observed real connections) => SOFT -j contribution => C1 resolved => engine max-concurrent-downloads lowered, read back.

## Measured
- `observed_real_connections`: 4
- `configured_budget`: 3
- `engage_level`: Brake
- `connection_pressure`: True
- `brake_contribution`: 2
- `effective_concurrent_from_C1`: 2
- `binding_sources`: watchdog.f25
- `service_is_subscribed`: True
- `evaluation_count`: 2
- `contributor_is_registered`: True
- `change_global_calls`: 1
- `changed_options`: max-concurrent-downloads

## Readback
- `max-concurrent-downloads_before`: 16
- `max-concurrent-downloads_after`: 2
- `receipt_status`: applied
- `receipt_readback`: 2

## Honesty
- Timing/dwell is injected (simulated); engine option read-back is real. Harness-composed Core service is NOT shipped wiring (see DP-09).

**verdict**: PASS
