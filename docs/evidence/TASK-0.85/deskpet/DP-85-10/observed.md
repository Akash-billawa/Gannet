# DP-85-10 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **composition**: harness
- **timestamp (UTC)**: 2026-11-22T04:03:25.0249854+00:00
- **engine**: bundled aria2c 1.37.0
- **artifact**: docs/evidence/TASK-0.85/integration/Q85-engine-proofs.json
- **reason**: Engine option value measured on bundled aria2c; low-quality narrow keys are seeded G5 setup and dwell is driven by an injected clock (both disclosed). Harness-composed Core service, NOT shipped wiring.

## Claim
DP-10: low-quality narrow-key snapshot (poor seedRatio AND uploadBalance) => SOFT balance.f4 contribution => C1 resolves => real engine max-concurrent-downloads lowered, read back; NO per-torrent write (R-85-24).

## Measured
- `seeded_narrow_keys`: [numSeeders, 0], [connections, 4], [uploadSpeed, 0], [downloadSpeed, 682666], [activeTorrents, 1]
- `derived_seedRatio`: 0
- `derived_uploadBalance`: 0
- `score`: Poor
- `status`: Healthy
- `engage_level`: Cautious
- `contribution_j`: 3
- `effective_concurrent_from_C1`: 3
- `binding_sources`: balance.f4
- `contributor_is_registered`: True
- `evaluation_count`: 2
- `service_is_subscribed`: True
- `change_global_calls`: 1
- `changed_options`: max-concurrent-downloads
- `per_torrent_options_unchanged`: True
- `per_torrent_options_after`: [bt-max-peers, 55], [bt-request-peer-speed-limit, 51200]

## Readback
- `max-concurrent-downloads_before`: 16
- `max-concurrent-downloads_after`: 3
- `receipt_status`: applied
- `receipt_readback`: 3
- `bt-max-peers_before_after`: 55 -> 55
- `bt-request-peer-speed-limit_before_after`: 51200 -> 51200

## Honesty
- Low-quality narrow-key values and elapsed dwell are injected G5 setup / simulated time (disclosed); all engine option read-backs are real. Harness-composed Core service is NOT shipped wiring (see DP-85-09).
- Zero getPeers calls; zero per-torrent option writes (R-85-24).

**verdict**: PASS
