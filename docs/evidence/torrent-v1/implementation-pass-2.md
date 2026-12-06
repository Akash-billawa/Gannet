# Torrent v1 — Implementation Pass 2

Date: 2026-11-12
Status: **IN PROGRESS / NOT RELEASE READY**

This pass adds the next functional layer after the foundation. It does not close
AT-01 through AT-14.

## Baseline reached at the start of this pass

The repository already contained:
- canonical `.torrent` infohash calculation
- `MagnetLinkInfo.InfoHash` persistence
- typed torrent settings, validator and option builder
- torrent page in Gannet Configuration
- initial preflight and duplicate infohash detection
- core tests: 628 passing
- release build: 0 errors / 0 warnings

Current pass baseline after changes:
- Core tests: **635/635 passing**
- Release build: **0 errors / 0 warnings**
- Existing test baseline preserved

## Files changed for this pass

Primary:
- `src\Gannet.Shell\FileInfoDialog.xaml.cs`
- `src\Gannet.Shell\FileInfoDialog.xaml`
- `src\Gannet.Shell\SettingsDialog.xaml`
- `src\Gannet.Shell\SettingsDialog.xaml.cs`
- `src\Gannet.Shell\MainWindow.xaml.cs`
- `src\Gannet.Shell\DownloadManager.cs`
- `src\Gannet.Shell\DownloadModels.cs`
- `src\Gannet.Core\Engine\TorrentPreview.cs`
- `src\Gannet.Core\Engine\TorrentOptionBuilder.cs`
- `src\Gannet.Core\Engine\TorrentSettings.cs`
- `src\Gannet.Core\Engine\TorrentSettingsValidator.cs`
- `src\Gannet.Core\Engine\TorrentPreflight.cs`
- `src\Gannet.Core.Tests\TorrentPreflightTests.cs`
- `src\Gannet.Core.Tests\TorrentOptionBuilderTests.cs`
- `src\Gannet.Core.Tests\TorrentGoldenOptionMapTests.cs`
- `src\Gannet.Core.Tests\TorrentSettingsValidatorTests.cs`
- `src\Gannet.Core.Tests\TorrentOptionBuilderTests.cs`
- `docs\evidence\torrent-v1\code-check-audit.md`
- `docs\evidence\torrent-v1\requirements-traceability.md`

## What is implemented now

### Executable preflight gate

For magnet rows, the Add URL dialog does **not** enable Start until:

- a magnet is resolved,
- metadata has been fetched,
- at least one file is selected,
- the selection is nonempty,
- save folder is nonempty,
- the target can be constructed,
- free space, FAT32, reserved-name and illegal-path checks pass.

`FileInfoDialog` checks preflight before Start/Add Later and keeps Start disabled
when the torrent cannot be safely created. `TryGetResult` also refuses to return a
composed row when magnet preflight fails.

### Preflight service

`TorrentPreflight.CheckFileSystem` enforces:
- empty/root folder detection,
- folder creation availability,
- free space against selected bytes plus configured reserve,
- FAT32 4 GiB blocking,
- traversal components,
- illegal Windows component names,
- reserved component names,
- empty path component rejection.

Focused tests are added in `TorrentPreflightTests.cs`.

### Probe cancellation ownership

Magnet probes now have a dedicated `CancellationTokenSource`.

Behavior:

- new pending resolution cancels the prior probe token,
- the prior probe receives a linked cancellation token,
- closing the dialog cancels it,
- the probe is invalidated before it starts the child process,
- stale results do not reach the UI after the probe tick changes,
- the next attempt gets its own attempt identity.

The metadata probe itself still uses the existing child-process task, not a
shared aria2 RPC process.

### Auto-start behavior

`AutoStartAfterSelection` is wired into the magnet selection path.

It is:
- default off,
- limited by `AutoStartSizeLimitBytes` (default 2 GB),
- subject to magnet preflight,
- subject to selection being nonempty,
- not allowed to start when preflight fails.

Explicit Start remains the default path.

### Tracker serialization

The option builder now serializes multiple fallback trackers as one comma-separated
list, matching aria2's split-on-comma semantics. Exclusion entries remain on the
`bt-exclude-tracker` option and are omitted for private torrents.

### Verification run

- Core tests: **635/635 pass**
- Release build: **PASS**, 0 warnings, 0 errors

## What remains incomplete

Do not mark v1 PASS. Open/blocked items:

- AT-01 to AT-14 against packaged app: **NOT RUN**
- Duplicate actions, Open folder, Add trackers, Download again: **NOT IMPLEMENTED**
- Safe path helper in completion engine: PARTIAL/verification path still uses direct
  `Path.Combine`, though calls are bounded under target root.
- Payload-vs-seeding `.onBtDownloadComplete` / `.onDownloadComplete` split: **NOT IMPLEMENTED**
- Engine restart with same-job resume: **BLOCKED** by child-process architecture;
  app currently spawns one aria2 process per job.
- Global Live applies limits: **NOT IMPLEMENTED** for running jobs
- Apply-scope badges and restart bar: **NOT IMPLEMENTED**
- Metadata cache/`bt-load-saved-metadata` flow: **NOT IMPLEMENTED**
- Metadata hint at 45 s with live peer/DHT count display: **NOT IMPLEMENTED**
- `bt-remove-unselected-file` per-torrent opt-in with refusal/confirmation UI: **NOT IMPLEMENTED**
- Redaction of tracker/account/token strings: **NOT IMPLEMENTED**
- Packaged-app evidence bundle: **NOT ATTEMPTED**

## Release candidate

The latest `dist\SetupGannet.exe` in this repository does **not** contain this pass.
It was produced before these changes. Do not report any current installer as
package-verified until the solution is rebuilt and acceptance tests are executed.

## Safety statement

- No payload was started or downloaded in this pass.
- No user files were deleted.
- No repository history was rewritten.
- No completion gate was closed.
