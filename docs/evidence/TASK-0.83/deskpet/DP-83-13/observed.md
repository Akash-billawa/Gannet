# DP-83-13 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **timestamp (UTC)**: 2026-11-21T22:17:03.2365240+00:00
- **reason**: Frozen §6 DP-13 (per-torrent limit): real option changed by the actuator and read back; v1 mislabelled this DP-14.
- **artifact**: docs/evidence/TASK-0.83/integration/Q83-engine-proofs-v2.json

## Measured
- `ruleset_saved`: True
- `gid`: c62ebe0fc3ac7e38
- `real_status_before_rule`: active
- `decision_action`: SetTorrentDownloadLimit
- `requested_param_value`: 12345
- `requested`: 1
- `applied`: 1
- `blocked`: 0
- `dry_run`: 0
- `receipts`: System.String[]

## Readback
- `max-download-limit_before`: 0
- `max-download-limit_after`: 12345

**verdict**: PASS
