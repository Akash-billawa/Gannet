# HANDOFF - TASK 0.64: v2.0.1 Maintenance & Hardening (InstallerOps locked-file safety + magnet Add-URL routing)

Date: 2026-11-16 - Executor: OpenCode (TASK 0.64 from the owner-pasted v2.0.1 Hardening Roadmap) - Status: both fixes implemented, unit-tested, and live-verified; production installer re-upgraded with orphans locked (exit 0).

Restrictions honored: protected orphan aria2 PIDs **21064 / 28728 / 23384** never touched (re-verified ALIVE after the production `--smoke-install`). No Git operations. No writes to the owner's `%LOCALAPPDATA%\Gannet` beyond the installer's own update of `%LOCALAPPDATA%\Programs\Gannet` and the profile-adjacent logs the installer performs on every install (NM manifest, Run key, uninstall entry, README-recovery.md - all re-verified intact and unchanged in target/path). The owner's `downloads.json`/settings were not modified. Disposable verification used `%TEMP%\Gannet-TestRuns\5aeb2679a21d434eb02235d0f6f36440` (pre-fix) and `...\09baff214f7e484eb4ce3a12f4986260` (post-fix, retained).

## 1. Fix 1 - InstallerOps non-destructive in-place upgrade (Locked-File Safety)

**AT-01 incident (TASK 0.63):** `Install()` wiped `%LOCALAPPDATA%\Programs\Gannet` via `Directory.Delete(installRoot, true)`; the three orphan engines held `app\aria2c.exe` open, deletion removed everything else, the copy threw `UnauthorizedAccessException`, exit 1, machine left broken.

**Fix (`src\Gannet.Installer\InstallerOps.cs`):** `Directory.Delete(installRoot, true)` is gone. Payload is staged file-by-file: `ComputeManifest` (walk, no writes) -> `SweepStaleFiles` (delete non-payload files, `Kept (locked):` logged, whitelist `app/` `host/` `Gannet.Installer.exe` `README-recovery.md`; empty dirs dropped) -> `DeployTree` (`DeployInto` recursion from the payload root) -> `DeployFile`. In `DeployFile`, when `File.Copy(overwrite)` throws `IOException`/`UnauthorizedAccessException`: SHA-256 compare (`dst` opened `FileShare.ReadWrite | FileShare.Delete`); identical -> log `Skipped locked identical file: <rel> (SHA-256 match)` and succeed; different -> `File.Move(dst, dst + ".old." + DateTime.UtcNow.Ticks)` + clean `File.Copy(src, dst)` (mapped running images can be renamed on Windows); if the swap fails -> throw `InvalidOperationException` naming the file (hard fail, never wrong bytes). Sweep runs BEFORE deploy so `.old.*` strays from this run are collected next install (they are not in any payload).

**Tests (`src\Gannet.Installer.Tests`, new project in `Gannet.sln`, net8.0-windows, `InternalsVisibleTo`):** 4/4 green — identical-locked skip with stale-file sweep + log-line assert; changed-locked rename-swap (old bytes in `.old.<ticks>`, new bytes at canonical path); second-pass collect of `.old.*`; fresh-install clean path. `Gannet.Installer.Tests` added to the suite: **1168 total green** (1164 Core + 4 Installer).

**Live (the AT-01 trap closed):** fresh `dist\SetupGannet.exe` (`405d3fd877028243d628c0996922db71e0b3aa6c5394f96602f64a4934d9181a`, 2026-11-16 23:01) run as `--smoke-install` with the orphans holding `app\aria2c.exe` -> **exit 0, INSTALL-OK**; log shows the SHA-256 skip of `app\aria2c.exe`; every installed file byte-identical to the fresh payload (aria2c.exe unchanged `BE2099...D70C2`); app\ 476 files, host\ 190 files; NM manifest/Run/uninstall/shortcuts intact.

## 2. Fix 2 - Main-window Add URL magnet routing (AT-01.4 swallowed magnet)

**Root cause (traced end-to-end):** magnet -> `FileInfoDialog` -> metadata probe (works) -> Start -> `CloseWithMode` -> `RunFileInfoResult` -> `ApplyResultMeta` -> `AddDownloadAsync` -> **`WaitForTorrentRecoveryAsync`** — in the AT-01 production profile two pre-existing magnet rows are unverifiable (no TorrentInfoHash, no PayloadCompleteAtUtc), so `TorrentRecoveryService.ReconcileAsync` reports `Completed=false` and every user magnet/torrent add returns null with only a transient StatusLine message: no row, no audit, ever. (In a clean disposable profile the same flow works — verified.)

**Fix (`src\Gannet.Core\Engine\MagnetSubmissionAudit.cs` + `src\Gannet.Shell\MainWindow.xaml.cs`):** the add seam now always logs a deterministic line: `magnet-ui-submitted: infohash=<btih> mode=<add-url|add-url-blocked-torrent-recovery|add-url-v2-only-refused>` (via `DownloadStore.Audit`). The recovery gate itself is kept (integrity by design) — the block is now loud in `store-audit.log` and keeps the StatusLine truth. v2-only (btmh-only) magnets keep the F4 visible refusal (verified live; screenshot in evidence) — never probed, never enqueued; hybrid (btmh+btih) accepted and audited as v1.

**Unit pins (`src\Gannet.Core.Tests\MagnetSubmissionAuditTests.cs`):** 5 pins (exact v1 line; blocked-recovery mode; hybrid as v1; v2-only refusal + `NotSupportedMessage` content; null/unknown for non-magnet/garbage — garbage still audited as `infohash=unknown`).

**Live (disposable test-mode, loopback tracker+seeder):** magnet pasted -> probe -> Select all -> Start -> row in `downloads.json` (State=Completed, InfoHash `5ac76ae286faea38e1ef1290bf789fd43689e52d`), payload 884,777 B exact, audit line precedes the torrent-role engine spawn (`evidence\task-0.64-v2.0.1-2026-11-16\disposable-store-audit.log`). **AT-01.4: PARTIAL -> PASS/VERIFIED.** v2-only btmh magnet: visible refusal, no row.

## 3. Docs updated
TEST-RESULTS.md (TASK 0.64 block), RELEASE-CHECKLIST.md (TASK 0.64 block; release-verification status now lists ... + 0.63 + 0.64; AT-01.4 PARTIAL -> PASS/VERIFIED; installer trap FIXED; AT-01 table row tail updated; release stays GO), REQUIREMENTS-TRACEABILITY.md (TASK 0.64 entry), evidence/task-0.64-v2.0.1-2026-11-16/ (EVIDENCE.md, smoke-install-report.txt, disposable-store-audit.log, disposable-downloads.json, gannet-064-v2-only-refusal.png).

## 4. Honest notes / follow-ups
1. The production magnet add was deliberately NOT re-run (it would write the owner's `downloads.json`); AT-01.4 closes on the disposable end-to-end verification, which exercises the identical code path (main-window Add URL -> probe -> Start -> row -> completion).
2. `dht.dat` does not materialize without real DHT traffic; the `--dht-file-path` argument correctly points inside the isolated/profile root (verified in the engine spawn args).
3. The metadata probe exposed environment fragility: the loopback tracker (`python local_tracker.py`) died silently twice (matching the machine's sleep/resume kills); a fresh tracker restored probe success. Nothing to fix in-app.
4. The machine kills processes silently at power events; both the Gannet app and test harness die without logs (known pattern from TASK 0.63).
5. The `.old.<ticks>` rename-swap path is unit-pinned but not yet exercised in production (the production aria2c.exe was byte-identical, so the skip path ran).
