# DP-85-11 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **composition**: harness
- **timestamp (UTC)**: 2026-11-22T04:03:25.0636960+00:00
- **engine**: bundled aria2c 1.37.0
- **artifact**: docs/evidence/TASK-0.85/integration/Q85-engine-proofs.json
- **reason**: Active withdrawal proven by contributor state and real engine read-back; release dwell driven by an injected clock (disclosed). Separate baseline from DP-10/DP-09.
- **baseline_provenance**: DP-11 is a SEPARATE harness run from DP-10, not a continuation. Its pre-brake effective -j = 16 was set by this run's own harness FixedHardProvider (source_id 'fixed-hard', balengine/Program.cs). The shipped DP-09 pre-brake -j is the shipped resolver default (5). These baselines MUST NOT be composed into one sequence (0.84 E-84-03 lesson).

## Claim
DP-11: quality cleared => balance.f4 actively withdraws (no expiry reliance) => C1 resolves unconstrained baseline => real engine -j restored, read back; NO per-torrent write (R-85-24).

## Measured
- `cleared_narrow_keys`: [numSeeders, 80], [connections, 100], [uploadSpeed, 50], [downloadSpeed, 100], [activeTorrents, 1]
- `score_after_release`: Good
- `level_after_release`: Normal
- `contribution_after_release_null`: True
- `contributor_is_registered`: True
- `effective_concurrent_after_release`: 16
- `per_torrent_options_unchanged`: True

## Readback
- `max-concurrent-downloads_braked`: 3
- `max-concurrent-downloads_restored`: 16
- `bt-max-peers_before_after`: 55 -> 55
- `bt-request-peer-speed-limit_before_after`: 51200 -> 51200

## Honesty
- Low-quality narrow-key values and elapsed dwell are injected G5 setup / simulated time (disclosed); all engine option read-backs are real. Harness-composed Core service is NOT shipped wiring (see DP-85-09).
- Zero getPeers calls; zero per-torrent option writes (R-85-24).

**verdict**: PASS
