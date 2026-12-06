# Torrent v1 — Implementation Pass 7: Shared Engine Integration Verification

Date: 2026-11-12
Status: **IN PROGRESS / NOT RELEASE READY**

Pass 7 closes the active metadata-probe process-per-job gap in the Add URL dialog and documents the remaining process boundaries.

## Shared-engine migration

`MagnetMetadataProbe.ScanWithEngineAsync` now:
- creates/uses the Gannet metadata cache
- creates `bt-metadata-only=true`/`bt-save-metadata=true` option map
- submits the magnet through `SharedAria2Engine`
- polls `aria2.tellStatus` for the exact probe GID
- accepts only `complete` as a usable metadata response
- force-removes the exact probe GID after parsing
- validates the cached `.torrent` into `TorrentPreviewResult`

`FileInfoDialog.ProbeMagnetMetadataAsync` now:
- starts the shared engine if not already running
- calls `MagnetMetadataProbe.ScanWithEngineAsync(engine, _probeTarget, token)`
- uses the shared engine instead of spawning a per-probe `aria2c`
- preserves 45-second pending hint and the 5-minute hard watchdog
- keeps the Retry/Cancel semantics

No payload is requested by the metadata probe.

## Architecture-side verification

The bundled `publish_out\aria2c.exe` was exercised manually before choosing the probe RPC behavior:
- `aria2.addUri` accepts the real Defect magnet and returns a GID.
- `aria2.tellStatus` reports `status=active` then `complete`.
- `bt-metadata-only=true` allowed the magnet metadata to complete.
- `bt-save-metadata=true` wrote `dee309c89c2d38fc8fb4611f32eee5f5cb1a1794.torrent` to a valid writable directory.
- A 15 KB metadata dictionary was retrieved; payload was not downloaded.

## What changed in payload workflow

- magnet selection rows still submit to the same shared engine via `aria2.addUri`
- `.torrent` rows call the shared engine via `aria2.addTorrent` after parsing the descriptor
- GID mapping remains in `DownloadRow.Aria2Gid`
- payload verification still uses `BitTorrentDownloader.VerifyPayloadSelection`

## Verification this pass

- Release build: **PASS**, 0 errors / 0 warnings
- Core tests: **640/640 passing**
- No targeted shared-engine end-to-end download test was run in this pass.
- No packaged application was built.
- No payload was downloaded or stored.

## Remaining shared-engine gaps

- `.torrent` payload path uses shared engine but has not been verified end-to-end on packaged app.
- Persistent GID/row state across restarts is not implemented/reconciled.
- Payload complete vs seeding complete event split is not implemented.
- AT-01 through AT-14 remain NOT RUN.
- Packaged application verification not attempted.
- `.torrent` payload does not yet use cached metadata `.torrent` file path; it re-fetches descriptor/HTTP and sends base64 to RPC.

## Explicit limits of this pass

- No AT test was marked PASS.
- No duplicate-action UI was added.
- No installer was rebuilt.
- No commit was created.
- No user file was deleted.
