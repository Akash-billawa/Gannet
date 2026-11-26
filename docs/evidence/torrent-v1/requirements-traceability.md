# Torrent v1 — Requirements Traceability

**This file was stale (frozen at Pass 2) and is superseded by
[`docs/engineering/REQUIREMENTS-TRACEABILITY.md`](../../engineering/REQUIREMENTS-TRACEABILITY.md)
(updated 2026-11-12, Task 0.1).**

The Pass 2 snapshot below is preserved for history only and must not be cited
as current state. Current release-gate status: Torrent v1 NOT RELEASE READY;
AT-01..AT-14 NOT RUN; engine-level lifecycle and fixture evidence recorded in
`results/` (session scratch) and summarized in `docs/engineering/TEST-RESULTS.md`.

## Historical Pass 2 snapshot (superseded, do not cite)

| Group | Status |
|---|---|
| Settings typed model | PASS |
| Option builder / golden | PARTIAL |
| Validator | PASS |
| Canonical .torrent infohash | PASS |
| Magnet infohash persistence | PASS |
| Probe cancellation | PARTIAL |
| 45 s/300 s watchdog | FAIL |
| Selection validity | PASS |
| Filesystem preflight | PARTIAL |
| Free-space reserve | PARTIAL |
| Duplicate infohash | PARTIAL |
| Auto-start gate | PARTIAL |
| Explicit Start default | PASS |
| Private magnet tracking flag | PARTIAL |
| Private .torrent tracker lock | PARTIAL |
| Tracker serialization | PASS |
| Payload vs seed completion | FAIL (engine/app since verified at binary level 2026-11-12; app still PARTIAL) |
| Engine restart / Live scopes | FAIL (→ PARTIAL: shared engine landed; scopes unverified) |
| AT-01 to AT-14 | NOT RUN |
| Existing app regressions | PASS (642/642, 2026-11-12) |
