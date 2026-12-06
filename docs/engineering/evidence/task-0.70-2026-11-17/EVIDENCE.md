# TASK 0.70 - 90-Day Metadata Cache Eviction, 3-Mode `follow-torrent`, One-Time Unlimited Upload Hint - EVIDENCE

**Date:** 2026-11-17
**Executor:** OpenCode (autonomous Gemini loop)
**Profile:** disposable `%TEMP%\Gannet-TestRuns\a1b2c3d4e5f60718293a4b5c6d7e8f90` (sentinel `test-run.json`, harness `task-0.70-deskpet`), launched **only** with `--test-mode --test-profile <abs>` (argument vector verified via `Win32_Process.CommandLine`). Production `%LOCALAPPDATA%\Gannet` never written. No Git operations. No installer rebuild.
**Build:** Release net8.0 + net8.0-windows - **0 warnings / 0 errors**.
**Suite:** Release `dotnet test --no-build` - **Core.Tests 1228/1228**, **Installer.Tests 4/4** (total **1232**), up from the 1202/1202 pre-task baseline (+30 new/expanded pins). AT-01 golden option maps remain byte-identical (default `follow-torrent=mem`).

## Incidents (honest record)

1. **XAML recovery.** A broad PowerShell line-range edit (`fix070-xaml.ps1`, authored this session) over-matched and truncated `src\Gannet.Shell\SettingsDialog.xaml` to 1412 lines (leaving only `</Window>` after the new hint block). The file was **recovered** from the 2026-11-12 Release build copy (`%TEMP%\opencode\Gannet-build\src\Gannet.Shell\SettingsDialog.xaml`) plus a 42-field reconstruction validated against the authoritative pre-corruption generated `obj\Release\net8.0-windows\SettingsDialog.g.cs` (167 fields) and the code-behind Click-handler set (42 handlers). All 167 fields present, 0 duplicates, 1 `</Window>`, all Click handlers resolve. The bad script was **not** re-run. The single-time hint XAML was then reapplied with narrow `edit` calls only.
2. **SDK path.** The default `dotnet` on PATH has no SDK (`DOTNET_ROOT=C:\Users\Akash\.dotnet`); all builds/tests used `C:\Users\Akash\.dotnet\dotnet.exe` (SDK 8.0.427).
3. **Build lock.** First post-persistence-edit build hit MSB3027 because the disposable app (pid 5040) still held `Gannet.Core.dll`. Closed the app gracefully, rebuild went 0/0.

## Clause A - 90-day metadata cache eviction

**Code:**
- `src\Gannet.Core\Engine\TorrentStoragePathResolver.cs` - `MetadataCacheCleaner.PruneUnusedEntries(cacheDirectory, activeInfoHashes, utcNow, maxUnusedDays = 90)` returns `MetadataCacheCleanupResult(ScannedCount, EvictedCount, EvictedFiles)`; uses `Max(LastWriteTimeUtc, LastAccessTimeUtc)`, case-insensitive active-infohash guard, deterministic `utcNow` injection; `TouchCacheEntry(path, utcNow)` refreshes last-write on a cache hit. Returns `(0,0,[])` for missing dir / non-positive days.
- `src\Gannet.Shell\MetadataCacheCleanup.cs` - single spec-shaped pass; writes `metadata-cache-evicted: count={n} maxAgeDays=90` iff `n > 0`.
- `src\Gannet.Shell\DownloadManager.cs` - `TryReadMagnetMetadata` calls `TouchCacheEntry` on a cache hit.

**TEST A (live, disposable profile) - PASS.**
Pre-seeded `<profile>\metadata-cache\` with `1111...1111.torrent` (LWT/LAT = 100 days ago) and `2222...2222.torrent` (5 days ago). Launched with the verified argvector. After startup:
- `1111...1111.torrent` **evicted** (file absent).
- `2222...2222.torrent` **intact**.
- `store-audit.log` (`store-audit.log`, copied to evidence) records verbatim:
  - `metadata-cache-cleanup: dir=...\metadata-cache removed=1 keptActive=0 thresholdDays=90`
  - `metadata-cache-evicted: count=1 maxAgeDays=90`

**Unit pins** (`TorrentMetadataCacheAndFollowModeTests.cs`): 91-day evicted; 89-day kept; 120-day-but-active kept; Max(write,access) semantics; `TouchCacheEntry` refreshes so entry survives + missing file no-op; missing dir returns empty. All green.

## Clause B - three-mode `follow-torrent` (`true` / `false` / `mem`)

**Code:**
- `TorrentSettings.cs` - `enum TorrentLinkFollowMode { Payload=0, TorrentFileOnly=1, PayloadInMemory=2 }`, `.ToAria2Value()` → `true` / `false` / `mem`. `LinkFollowMode` is a **persisted** property (default `PayloadInMemory` → golden `mem`). `TorrentLinksAsPayload` is a sync'd compatibility view (true for both payload modes, false for file-only).
- `TorrentOptionBuilder.Build` now emits `settings.LinkFollowMode.ToAria2Value()`. **Factory default still emits `follow-torrent=mem`** (AT-01 golden unchanged).
- `SettingsDialog.xaml[.cs]` - "Downloads and metadata" exposes a `Torrent links` combo (`TorrentLinkFollowModeCombo`) with all three labelled choices; the legacy checkbox row is hidden but kept for code-behind compatibility. Load mirrors the effective mode; Read maps the chosen tag back to `LinkFollowMode`. Local `.torrent` files continue to be parsed directly by Gannet (descriptor path unchanged) - this selector governs `.torrent` **URLs** only.

**TEST B (live, disposable profile) - UI legs PASS, RPC leg environment-blocked.**
- (1) UIA inspection of the expanded combo showed exactly the three options: `Download payload (follow-torrent=true)`, `Download .torrent file only (follow-torrent=false)`, `Download payload, keep .torrent in memory (follow-torrent=mem)`. Selected the `mem` option via UIA (`dismissed` verification). PASS.
- (3) `aria2.getOption(gid)` readback of a live loopback torrent job: **BLOCKED** in this environment - the rebuilt Shell output directory has no `aria2c.exe` (only `publish_out\aria2c.exe` exists), so the disposable app cannot start its BitTorrent engine from that build path; no loopback torrent/tracker fixture was wired in this session. The mapping is fully pinned by unit tests (`OptionBuilder_*` three modes + `ToAria2Value` theory + JSON round-trip theory). Stated honestly; not claimed as live-verified.

**Unit pins:** `ToAria2Value` theory (3 rows); factory default `mem`; explicit Payload → `true`; file-only → `false` (+ `TorrentLinksAsPayload=false`); mem → `mem`; `LinkFollowMode` JSON round-trip for all three modes; factory default resolves to `PayloadInMemory`; file-only change triggers F2 (`TorrentLinksAsPayload`) and never F1.

## Clause C - one-time unlimited upload seeding hint

**Code:**
- `TorrentWarningCopyHelper.UnlimitedUploadWhileSeedingWarning` = exact copy `Unlimited upload can slow your downloads. Consider capping it at about 70-80% of your line speed.` (unchanged, byte-exact).
- New `ShouldShowUnlimitedUploadHintOnce(warningApplies, hintDismissed)` and `UnlimitedUploadSeedingHintState` (Dismiss/ReArm) - process-local, **not** a settings field, so settings.json / export-import golden shape is untouched.
- `SettingsDialog.xaml` - hint bar `Warn_UnlimitedUploadWhileSeeding` wraps the exact text + a `Got it` button `Dismiss_UnlimitedUploadSeedingHint`. `SettingsDialog.xaml.cs` - `RefreshTorrentWarningBanners` gates the bar with `ShouldShowUnlimitedUploadHintOnce`; `OnDismissUnlimitedUploadSeedingHint` hides it; `OnTorrentReset` (Restore defaults) and `OnTorrentSettingReset` (`SeedGoal`) re-arm it.

**TEST B (live) - PASS (screenshots `test-b-hint-shown.png`, `test-b-hint-dismissed.png`).**
Switched `Seeding goal` to `Seed until ratio` with `Overall upload limit` at default `0` (Unlimited). The exact warning text and `Got it` button appeared in amber (screenshot). Clicked `Got it`; the whole bar collapsed (scrollMax shrank 2752 -> 2717 px and text/button disappeared in the follow-up screenshot). One-time dismissal confirmed live. Re-arm is unit-pinned (`Hint_OnceDismissed_SuppressedUntilReArm`).

**Unit pins:** exact-copy assertion; theory over seed goal + upload limits (only active seeding with both caps `0` surfaces); one-time dismiss/re-arm state machine.

## TEST C - cleanup & production integrity - PASS

- Disposable app closed gracefully via DeskPet (pid 5040 exited; no crash telemetry). No loopback fixtures were started (RPC leg blocked before any engine launch), so none to stop.
- Disposable profile left under `%TEMP%\Gannet-TestRuns\a1b2c3d4e5f60718293a4b5c6d7e8f90` (not deleted, so the audit log/cache evidence remains inspectable; contains only the 5-day-old fixture after the eviction). No production profile writes.
- Production `%LOCALAPPDATA%\Gannet\downloads.json` = **13 rows** (unchanged), mtime predates this task's live session; recursive sentinel scan for `a1b2c3d4...` / `task-0.70` in production: **NONE**.
- No Git operations performed.

## Release gates

Release remains **GO** (inherited from accepted TASK 0.69). No regression observed: build 0/0, suite 1232/1232, AT-01 golden byte-identical, production integrity intact. Clause A and Clause C fully verified live; Clause B mapping/UI fully verified live with the single RPC readback leg environment-blocked (unit-pinned).
