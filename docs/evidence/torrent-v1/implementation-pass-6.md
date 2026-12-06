# Torrent v1 — Implementation Pass 6: Shared Engine Application Integration

Date: 2026-11-12
Status: **IN PROGRESS / NOT RELEASE READY**

Pass 6 connects the owned `Aria2Engine` to the actual payload path. It does not
complete AT-01 through AT-14.

## What changed

- Added `src\Gannet.Shell\SharedAria2Engine.cs`.
  - One application-owned `Aria2Engine` for a Gannet app instance.
  - Lazy startup with lock.
  - Starts bundled `aria2c.exe` through `DownloadManager.ResolveAria2cPath()`.
  - Engine is preserved between torrent jobs.
  - No silent fallback to process-per-job for magnet or `.torrent` payload paths.
- Main window now shuts down the shared engine during `Closing` (owner `OnClosing`).
- `DownloadRow` gained an internal `Aria2Gid` property.
- Magnet and `.torrent` payload jobs were routed into the shared engine:
  - magnet Add URL: engine addJob via `aria2.addUri`
  - local `.torrent` HTTP: engine addJob via `aria2.addTorrent`
  - selected files and `index-out` are passed through the shared option map
  - engine resume/pause through `aria2.pause`
- Added:
  - `TorrentPreflight.CheckFileSystem` call from shared torrent path
  - duplicate infohash check before adding a payload job
  - payload verification through `BitTorrentDownloader.VerifyPayloadSelection`
- `BitTorrentDownloader.VerifyPayloadSelection` was added to centralize single-file
  and multi-file completion checks.

## Remaining architectural boundaries

- Magnet **metadata probes** still use the child process path in
  `MagnetMetadataProbe`, not the shared engine yet.
- `BitTorrentDownloader.RunAsync` remains in the codebase as a compatibility/legacy
  helper, but the normal magnet/.torrent payload path now goes through the shared
  engine.
- No new process-per-job **payload** is spawned for the primary paths.
- The P0 process-per-job section in `Application` still describes the historical
  implementation and is no longer the active payload path for those rows.

## Verified this pass

- Release build: **0 errors / 0 warnings**
- Core test suite: **640/640 passing**
- Row payload path moved into shared engine: implementation complete enough to
  compile and pass deterministic engine tests.

## Not verified

- Engine ownership/reuse across two simultaneous torrent rows in the UI.
- Migration of existing persisted rows to shared-engine GIDs after restart.
- GID-to-row persistence across rerun of the app.
- Restart/recovery of paused or stopped shared-engine jobs.
- Actual magnet or `.torrent` transfer through the shared engine to completion.
- Payload-complete vs seeding-complete events.
- Tracker tier verification.
- AT-01 through AT-14.
- Packaged application verification.

## Safety invariants preserved so far

- No payload download starts before explicit user Start or permitted auto-start.
- Magnet probe and payload jobs remain separate operations.
- No fallback trackers were injected into private torrents.
- `.torrent` descriptor handling still keeps payload bytes separate from descriptor bytes.
- Existing HTTP/HTTPS download path was not changed.

## Files created in this pass

- `src\Gannet.Shell\SharedAria2Engine.cs`
- `docs\evidence\torrent-v1\implementation-pass-6.md`

## Files changed

- `src\Gannet.Shell\DownloadManager.cs`
- `src\Gannet.Shell\DownloadModels.cs`
- `src\Gannet.Shell\MainWindow.xaml.cs`
- `src\Gannet.Core\Engine\BitTorrentDownloader.cs`
- `src\Gannet.Core\Engine\Aria2Engine.cs`
- plus existing earlier torrent work still in the working tree

## Honest status

- Shared-engine payload path: **Implemented, not verified end-to-end**
- App-owned shared process: **Implemented**
- Magnet probe via shared engine: **Not implemented**
- `.torrent` payload via shared engine: **Implemented, not packaged-verified**
- Duplicate and preflight guards: **preserved**
- v1 acceptance gates: **NOT RUN**
- Installer: **not rebuilt**
- Commit: **none**
