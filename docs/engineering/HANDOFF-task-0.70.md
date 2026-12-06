# HANDOFF - TASK 0.70: 90-Day Metadata Cache Eviction, 3-Mode follow-torrent, One-Time Unlimited Upload Hint

Date: 2026-11-17 - Status: **code + unit + live UI COMPLETE** (build 0 warnings / 0 errors; suite 1228 Core + 4 Installer = 1232 passed). Clause A and Clause C fully live-verified; Clause B mapping/UI live-verified, single `aria2.getOption(gid)` readback leg environment-blocked (unit-pinned), stated honestly. Release stays **GO**. No Git operations; production `%LOCALAPPDATA%\Gannet` untouched (13 rows).

## Implemented

### Clause A - metadata cache 90-day eviction
- `TorrentStoragePathResolver.cs`: `MetadataCacheCleaner.PruneUnusedEntries(cacheDirectory, activeInfoHashes, utcNow, maxUnusedDays=90)` -> `MetadataCacheCleanupResult(ScannedCount, EvictedCount, EvictedFiles)`; `Max(LastWriteTimeUtc, LastAccessTimeUtc)`, case-insensitive active-hash guard, injectable `utcNow`, safe empty result for missing dir / non-positive days. `TouchCacheEntry(path, utcNow)` refreshes last-write on hit/save.
- `MetadataCacheCleanup.cs`: single spec-shaped pass; audit `metadata-cache-evicted: count={n} maxAgeDays=90` iff n > 0.
- `DownloadManager.cs`: `TryReadMagnetMetadata` touches the cache entry on hit.

### Clause B - three-state follow-torrent
- `TorrentSettings.cs`: `enum TorrentLinkFollowMode { Payload, TorrentFileOnly, PayloadInMemory }` + `.ToAria2Value()` -> `true`/`false`/`mem`. `LinkFollowMode` persisted (default `PayloadInMemory` -> golden `mem`); `TorrentLinksAsPayload` sync'd compatibility view. `TorrentOptionBuilder.Build` emits `LinkFollowMode.ToAria2Value()` (factory default byte-identical to AT-01).
- `SettingsDialog.xaml[.cs]`: `Torrent links` combo with all three labelled choices under Downloads and metadata; legacy checkbox hidden but retained; load mirrors effective mode, read maps tag -> `LinkFollowMode`. Local `.torrent` files still parsed directly by Gannet (unchanged).

### Clause C - one-time hint (Safety Invariant 8)
- `TorrentWarningCopyHelper`: exact copy string unchanged; new `ShouldShowUnlimitedUploadHintOnce` + `UnlimitedUploadSeedingHintState` (process-local, non-settings).
- `SettingsDialog.xaml[.cs]`: `Warn_UnlimitedUploadWhileSeeding` bar (text + `Got it` button `Dismiss_UnlimitedUploadSeedingHint`), gated by the one-time evaluator; `OnDismiss...` hides; `OnTorrentReset` / `OnTorrentSettingReset(SeedGoal)` re-arm.

## Tests
- New `TorrentMetadataCacheAndFollowModeTests.cs` (30 pins across the three clauses incl. theories + JSON round-trip). Full suite 1232/1232 green; golden option maps byte-identical.

## Live (disposable `--test-mode --test-profile` only)
- **TEST A PASS:** 100-day cache entry evicted, 5-day entry kept, `metadata-cache-evicted: count=1 maxAgeDays=90` in `store-audit.log`.
- **TEST B:** 3-mode combo enumerated + `mem` selected (UIA); hint appeared with exact copy and hid on `Got it` (screenshots). RPC readback of `follow-torrent=mem` on a live job **BLOCKED** - rebuilt Shell bin has no `aria2c.exe` (only `publish_out`), no loopback fixture wired this session. Unit-pinned instead.
- **TEST C PASS:** app closed gracefully; disposable profile retained for evidence; production 13 rows, no sentinel.

## Open / notes
- RPC readback leg remains the only unverified live item; needs a stable session with `aria2c.exe` staged into the Shell bin dir + a loopback torrent fixture.
- XAML was recovered this session from the 11-12 Release copy + g.cs field validation after a bad broad script truncated it; verified 167 fields / 42 handlers / 0 dupes before continuing. Bad script not re-run.

## Evidence
`docs/engineering/evidence/task-0.70-2026-11-17/` (EVIDENCE.md, store-audit.log, hint-shown/hint-dismissed screenshots, tip-of-day screenshot).
