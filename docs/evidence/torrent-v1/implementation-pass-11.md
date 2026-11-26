# Torrent v1 — Implementation Pass 11: Startup Recovery & Runtime Integration

Date: 2026-11-12
Status: **IN PROGRESS / NOT RELEASE READY**

Pass 11 integrates reconciliation into application startup and blocks torrent submissions until the recovery result is known.

## Implemented in this pass

- Added `TorrentRecoveryService.ReconcileAsync` in previous pass and invoked it here as a startup operation.
- Application now performs recovery asynchronously during `OnLoaded`:
  - candidate torrent rows are selected,
  - `_torrentsReady` is cleared,
  - `_torrentRecovery` is started,
  - restored rows call `RefreshUi()` after reconciliation,
  - `StatusLine` is updated with completed/incomplete outcome.
- `AddDownloadAsync` now refuses a torrent/magnet payload start until torrent recovery has finished:
  - new torrent URLs are blocked if recovery is still pending,
  - user is given explicit status instead of starting an unsafe job.
- `RunTorrentRecoveryAsync()` and `WaitForTorrentRecoveryAsync(TimeSpan)` were added.
- The recovery path now runs before duplicate-link evaluation/new payload submission for torrent/magnet URLs.

## Verified bundled binary behaviour

Unmodified `publish_out\aria2c.exe` was used for the documented CLI inspections:
- `tellActive`, `tellWaiting`, `tellStopped` are authenticated RPC methods used by the implementation.
- `infoHash` field is available in job state responses.
- Restored jobs remain paused with `--pause=true`.

## Verified this pass

- Release build: **PASS**, 0 errors / 0 warnings
- Core tests: **640/640 passing**
- No Deskpet was used.
- No installer rebuilt.
- No commit created.
- No payload was downloaded.
- No user files were modified or deleted.

## Honest criteria

| Requirement | Status |
|---|---|
| Startup recovery entry point | PASS/now integrated |
| Recovery before new submissions | PASS/local UI path |
| GID reconciliation | PARTIAL |
| Resume active recovered jobs | FAIL |
| Manual pause preserved across restart | PARTIAL |
| Progress reconnection for recovered jobs | FAIL |
| Payload-complete vs seeding-complete split | FAIL |
| Recovery result UI | PARTIAL (status line only) |
| AT-01 to AT-14 | NOT RUN |

## What remains incomplete

- recovered rows do not yet resume automatically after restore;
- persisted intent is still approximated by candidate row state;
- recovered active jobs are not reattached to progress polling;
- `continueInput`/`input-file` restored jobs are not reconciled by GID after app restart;
- payload-complete vs seeding lifecycle distinction is not implemented;
- no packaged end-to-end recovery run has been performed;
- no acceptance tests were marked passing.
