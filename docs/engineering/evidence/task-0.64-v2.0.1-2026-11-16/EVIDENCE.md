# TASK 0.64 (v2.0.1 Hardening) - evidence (2026-11-16)

Scope (owner-pasted TASK 0.64, the v2.0.1 Maintenance & Hardening Roadmap): two post-release defects from AT-01 - (1) the installer destructively wipes the install root and breaks the machine when a running engine holds `app\aria2c.exe`; (2) a magnet submitted through the main-window Add URL path silently produced no row.

Protected orphans **21064 / 23384 / 28728** never touched (re-verified ALIVE after the production `--smoke-install`). No Git operations. No production profile `%LOCALAPPDATA%\Gannet` writes (the production install WAS updated, as the roadmap's Live Verification step explicitly orders, but the owner's downloads.json / settings were not). Disposable profiles only under `%TEMP%\Gannet-TestRuns\<runid>\` — runIds `5aeb2679a21d434eb02235d0f6f36440` (pre-fix investigation) and `09baff214f7e484eb4ce3a12f4986260` (post-fix verification).

Suite: **1164/1164 Core.Tests + 4/4 Installer.Tests = 1168** (dotnet test Gannet.sln -c Release --no-build). Build: **0 warnings / 0 errors** (incl. Installer + new Installer.Tests project).

## Fix 1 - InstallerOps non-destructive in-place upgrade (Locked-File Safety)

**Root cause:** `InstallerOps.Install` called `Directory.Delete(installRoot, true)` before copying the payload. When the three orphan engines held `app\aria2c.exe` open, the delete removed `Shell.exe`/`Core.dll`/`host\` and threw `UnauthorizedAccessException` on `aria2c.exe`, exiting 1 and leaving a broken install (observed AT-01: install root reduced to a single `aria2c.exe`).

**Fix (`src/Gannet.Installer/InstallerOps.cs`):**
- No `Directory.Delete(installRoot)` anywhere. Payload is staged file-by-file: `ComputeManifest` (no writes) → `SweepStaleFiles` → `DeployTree` (`DeployInto` recursion, `DeployFile` per file).
- Per-file fallback: on `IOException`/`UnauthorizedAccessException` from `File.Copy(overwrite)`, compute SHA-256 of src (plain read) and dst (`FileShare.ReadWrite | FileShare.Delete`). Identical → log `Skipped locked identical file: <rel> (SHA-256 match)` and continue (success). Different → `File.Move(dst, dst + ".old." + ticks)` (succeeds even for a mapped running image), `File.Copy(src, dst)`, log pending rename and swap; on failure → `InvalidOperationException` with the file name and instruction (hard fail, never silently ships wrong bytes).
- Sweep runs BEFORE deploy: deletes any non-payload file under installRoot (ignoring `IOException`/`UnauthorizedAccessException`, logs `Kept (locked): <rel>`), keeping the whitelist (`app/`, `host/`, `Gannet.Installer.exe`, `README-recovery.md`); drops emptied directories. `*.old.*` strays from a previous run are collected on the next install; strays produced by THIS run survive to the next.
- New test project `src/Gannet.Installer.Tests/` (added to `Gannet.sln`, targets net8.0-windows, `InternalsVisibleTo("Gannet.Installer.Tests")`): pins **identical-locked skip** (upgrade succeeds, files updated, `ObsoleteOldThing.dll` swept, log line asserted), **changed-locked rename-swap** (`.old.<ticks>` holds old bytes, canonical path holds new bytes), **second-pass collect of `.old.*`**, **fresh-install clean path**. All 4 green.

**Unit pins:** `InstallerLockedFileTests.Install_LockedIdenticalBinary_IsSkippedAndUpgradeSucceeds`, `..._LockedChangedBinary_IsRenameSwapped`, `..._SecondPassCollectsPreviousPendingRename`, `..._FreshProfile_InstallsCleanly`.

**Live verification (the AT-01 trap, closed):**
- Fresh installer built (`packaging\build-installer.ps1`): `dist\SetupGannet.exe` = **363,765,239 B**, mtime 2026-11-16 23:01, SHA-256 `405d3fd877028243d628c0996922db71e0b3aa6c5394f96602f64a4934d9181a`.
- With orphans 21064/23384/28728 holding `%LOCALAPPDATA%\Programs\Gannet\app\aria2c.exe` open, ran exactly the AT-01 invocation:
  `dist\SetupGannet.exe --smoke-install` → **exit code 0**.
  The log (`smoke-install-report.txt`) shows: `stopping running app for file refresh` → `1 deploy files` → **`Skipped locked identical file: app/aria2c.exe (SHA-256 match)`** → host manifest + NM registration + shortcuts + `INSTALL-OK`, every Verification PASS.
- Post-install byte audit vs the extracted fresh payload (`src\Gannet.Installer\payload.zip`): `Gannet.Shell.exe`, `Gannet.Core.dll`, `Gannet.Shell.dll`, `yt-dlp.exe`, `ffmpeg.exe`, `aria2c.exe`, `THIRD-PARTY-NOTICES.txt`, `host\Gannet.Host.exe` - **all IDENTICAL**. Locked `aria2c.exe` SHA-256 unchanged (`BE2099C214F63A3CB4954B09A0BECD6E2E34660B886D4C898D260FEBFE9D70C2`). app\ 476 files, host\ 190 files. NM manifest / Run key / uninstall entry / shortcuts intact. No `.old.*` strays (skip path, not swap path).
- The InstallerOps `--smoke-install` path against a previously locked install is no longer a trap.

## Fix 2 - Main-window Add URL magnet routing (swallowed magnet, AT-01.4)

**Root cause chain (traced):** `MainWindow.OnAddUrl` → `FileInfoDialog` → magnet pasted into `PART_EditableTextBox` → `TryDeriveFromUrl`/`BeginProbe` → `ApplyResolution` (magnet recognized; `_resolutionOk=false`; ephemeral metadata probe started) → probe completes (`DownloadResolver` returns magnet resolution; metadata fetched from the loopback swarm; `_resolutionOk=true`) → Start click → `CloseWithMode(true)` → `DialogResult=true` → `RunFileInfoResult` → `ApplyResultMeta` → `AddDownloadAsync` → **`WaitForTorrentRecoveryAsync` gate**: in the AT-01 production profile the store holds two unverifiable pre-existing magnet rows (no TorrentInfoHash / no PayloadCompleteAtUtc, payload targets under `C:\Users\Akash\Downloads\Videos`), so `TorrentRecoveryService.ReconcileAsync` reports `Completed=false`, every user magnet/torrent add returns null and the only trace is a transient StatusLine string — no row, no audit. The dialog path itself (preview → Start → row) was never broken: in a clean disposable profile the same flow lands the row.

**Fix (`MainWindow.xaml.cs` + new `Gannet.Core.Engine.MagnetSubmissionAudit`):**
- Deterministic audit line, always, for any submission whose URL is a magnet (or whose request StreamType is `torrent`): `DownloadStore.Audit(MagnetSubmissionAudit.Describe(url, MagnetSubmissionAudit.AddUrlMode))` → exactly `magnet-ui-submitted: infohash=<40-hex btih> mode=add-url`.
- When the torrent-recovery gate blocks the add, a second line with `mode=add-url-blocked-torrent-recovery` is written; status line keeps its visible message. Never silent in either branch.
- v1/hybrid magnets (btih, or btmh+btih): unchanged working path (metadata probe preview → TorrentEngine slot) — now always logged.
- v2-only (btmh-only) magnets (F4): `ProbeMagnetMetadataAsync` refuses with the exact spec message; surfaced visibly in the dialog: "Not supported by the download engine (BitTorrent v2-only torrent has meta version = 2 and no v1 pieces)." — verified live (screenshot `gannet-064-v2-only-refusal.png`). Start stays disabled, no row created, no metadata probe attempted. Audit emits `mode=add-url-v2-only-refused` when the add seam is reached.

**Unit pins (`MagnetSubmissionAuditTests`):** v1 magnet exact line; blocked-recovery mode line; hybrid magnet accepted as v1; v2-only refused (line + `BitTorrentV2Detector.IsV2OnlyMagnet` + `NotSupportedMessage` contains "Not supported by the download engine"); non-magnet/empty/null → null; scheme-magnet garbage → `infohash=unknown` (still audited).

**Live verification (disposable `--test-mode` profile, loopback tracker+seeder):**
1. Profile `%TEMP%\Gannet-TestRuns\09baff214f7e484eb4ce3a12f4986260` (fresh, main-window Add URL flow; tracker `local_tracker.py` on 127.0.0.1:18999; aria2c seeder `gannet-test-multi.torrent`).
2. Paste → metadata probe fetches the file list (`metadata-cache\5ac76...52d.torrent`), `Select all files` enabled, Start enabled after selection.
3. Start → `downloads.json` gains the row: State=Completed (`State=3`), `InfoHash=5ac76ae286faea38e1ef1290bf789fd43689e52d`, `FileName=gannet-test-multi`, `TorrentRootFolder=gannet-test-multi`, `TargetPath=<profile>\downloads\Other\gannet-test-multi`; payload bytes on disk = **884,777 B** (614,400+204,800+65,536+41 - exact match to the fixture manifest); journal written; engine spawned with correct args; clean exit flushed `torrent-engine.session` (0 B) and `engine-session.lock` removed.
4. `store-audit.log` contains: `magnet-ui-submitted: infohash=5ac76ae286faea38e1ef1290bf789fd43689e52d mode=add-url` immediately before the torrent-role engine spawn (see `disposable-store-audit.log`, `disposable-downloads.json`).
5. v2-only btmh magnet → visible refusal, **no row added**, Start disabled.
6. AT-01.4 therefore upgraded PARTIAL → **PASS/VERIFIED** (loopback resolution + row + resolve verified; the production-store magnet re-run was deliberately NOT done to avoid writing the owner's `downloads.json`).

**Not changed (and why):** the torrent-recovery gate itself is kept — it exists so a broken torrent store is never raced by new jobs; what it lacked was visibility, which the audit lines now guarantee. `dht.dat` does not materialize on a loopback swarm with no DHT traffic — the `--dht-file-path` argument points inside the isolated profile (verified in the engine args), which is the checkable part; real DHT traffic is out of scope.

## Files changed
`src/Gannet.Installer/InstallerOps.cs` (deploy/sweep/rename-swap + InternalsVisibleTo), `src/Gannet.Installer/InstallerOps.cs` helpers, `src/Gannet.Installer.Tests/Gannet.Installer.Tests.csproj` + `InstallerLockedFileTests.cs` (new project, added to `Gannet.sln`), `src/Gannet.Core/Engine/MagnetSubmissionAudit.cs`, `src/Gannet.Shell/MainWindow.xaml.cs` (audit wiring in `AddDownloadAsync`), `src/Gannet.Core.Tests/MagnetSubmissionAuditTests.cs`, `Gannet.sln`.

## Evidence index
`disposable-store-audit.log`, `disposable-downloads.json`, `smoke-install-report.txt`, `gannet-064-v2-only-refusal.png`; test-mode profiles `%TEMP%\Gannet-TestRuns\5aeb2679a21d434eb02235d0f6f36440` (pre-fix) and `%TEMP%\Gannet-TestRuns\09baff214f7e484eb4ce3a12f4986260` (post-fix) retained for inspection.
