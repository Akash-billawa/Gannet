# DP-84-12 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **timestamp (UTC)**: 2026-11-21T23:32:57.6791427+00:00
- **engine**: bundled aria2c 1.37.0
- **artifact**: docs/evidence/TASK-0.84/integration/Q84-engine-proofs.json
- **reason**: Absence of writes proven by unchanged engine read-back and by the exact option name passed to changeGlobalOption.

## Claim
DP-12: under connection pressure the §2.5 -j-only decision holds: NO write to max-overall-download-limit/upload-limit (proven by engine read-back).

## Measured
- `connection_pressure`: True
- `download_contribution_present`: False
- `upload_contribution_present`: False
- `changed_options_during_brake_apply`: max-concurrent-downloads
- `change_global_calls`: 1

## Readback
- `max-overall-download-limit_before`: 123456
- `max-overall-download-limit_after`: 123456
- `max-overall-upload-limit_before`: 654321
- `max-overall-upload-limit_after`: 654321

## Honesty
- Timing/dwell is injected (simulated); engine option read-back is real. Harness-composed Core service is NOT shipped wiring (see DP-09).

**verdict**: PASS
