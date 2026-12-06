# TASK 0.65 (v2.0.2 Hardening) - evidence (2026-11-16)

Scope: three items from the owner's v2.0.2 roadmap - (1) actually unblock new magnet/.torrent submissions when legacy unverifiable rows exist (v2.0.1 only logged the block), (2) live exercise of the compiled installer's `.old.<ticks>` rename-swap, (3) remove the retained disposable test profiles. Protected orphan PIDs 21064/23384/28728 never touched (re-verified ALIVE after all work). No Git operations. Production `%LOCALAPPDATA%\Gannet` was not written during this task (13 downloads rows unchanged; the local differences vs the AT-01 backup predate this task).

Build: 0 warnings / 0 errors. Suite: **1169/1169 Core.Tests + 4/4 Installer.Tests = 1173** (`dotnet test Gannet.sln -c Release --no-build`). Fresh installer `dist\SetupGannet.exe` 363,765,239 B, SHA-256 `28b34a3ea1a13a65744c47531dbbb646ec314e9aa6706bc296a3ff03c664159d`.

## Fix 1 - scoped recovery gate (new adds are no longer swallowed)

**Root cause (the part v2.0.1 missed):** `MainWindow.AddDownloadAsync` waited on `WaitForTorrentRecoveryAsync`, which returned `report.Completed` — false forever while an unrelated legacy row lacked `TorrentInfoHash`/`PayloadCompleteAtUtc`. The v2.0.1 audit line made the failure visible but still returned null. A SECOND identical gate in `DownloadManager.RunTorrentJobAsync` (line ~1608) then terminated the newly-created row with `Error: "Startup recovery is incomplete: ..."`.

**Fix:**
- `Gannet.Core.Engine.TorrentAddRecoveryGate` (new, pure policy): `Decide(recoveryPassFinished, engineAvailable, infoHashCollidesWithActive)` → `Wait` / `Allow` / `BlockEngineUnavailable`. `AllowsNewAdd(...)` convenience. Unit pinned: pass-not-finished waits; finished+engine-available allows (both magnet and .torrent); engine-unavailable still blocks; active infohash collision waits.
- `EngineRecoveryReport` gains `EngineAvailable` (default true; false only on engine-start / reconciliation failure). `TorrentRecoveryService.ReconcileAsync` now quarantines each unverifiable legacy row on ITS OWN row (State=Error + honest diagnostic) and clears its stale `Aria2Gid` so it becomes never-submitted-terminal and stops contributing to future verdicts.
- `MainWindow`: `_torrentRecoveryPassFinished` / `_torrentRecoveryEngineAvailable` tracked separately from `report.Completed`; `WaitForTorrentRecoveryAsync` uses the Core policy; status line says quarantined legacy rows do not block new downloads.
- `DownloadManager.RunTorrentJobAsync`: the job-start gate now blocks only on `!recovery.Completed && !recovery.EngineAvailable` (genuine engine failure), never on per-row quarantine.

**Live TEST A (disposable `--test-mode` profile, loopback tracker+seeder):** seeded `downloads.json` with one legacy magnet row (`TorrentInfoHash=""`, no `PayloadCompleteAtUtc`, gid present). Main-window Add URL → metadata probe → Select all → Start:
- legacy row: **State=Error**, `Error="Legacy torrent row could not be verified at startup (no infohash / payload-completion evidence). Quarantined; it does not block new downloads."`
- new magnet row: **State=Completed**, `InfoHash=5ac76ae286faea38e1ef1290bf789fd43689e52d`, no error; payload **884,777 B** exact (41 + 65,536 + 204,800 + 614,400).
- `store-audit.log`: `magnet-ui-submitted: infohash=5ac76ae286faea38e1ef1290bf789fd43689e52d mode=add-url` (no blocked mode), followed by the torrent-role engine spawn.
Artifacts: `testA-downloads.json`, `testA-store-audit.log`.

An earlier TEST A attempt (before the `DownloadManager` second-gate fix) correctly failed with `State=Error, Error="Startup recovery is incomplete: ..."` — that failure led directly to finding and fixing the second gate; the final run above is the PASS.

## Fix 2 - live `.old.<ticks>` rename-swap (compiled installer)

New installer entrypoint `--smoke-install-dir=<temp>` (App.xaml.cs) runs the exact compiled `InstallerOps.Install` + `VerifyInstall` pipeline against `<temp>\Gannet-Installer-Swap-Test` with process-kill and shell/registry effects skipped. Seeded `app\Gannet.Core.dll` with differing bytes and held an OS read handle (`FileShare.Read|Delete`) during PASS 1:
- PASS 1 exit **0**: `Renamed locked file to pending: app/Gannet.Core.dll.old.<ticks>` + `Swapped in new file: app/Gannet.Core.dll` + `INSTALL-OK (sandbox)`; `.old.639304483096940899` (43 B) SHA-256 exactly equals the seeded legacy bytes; canonical file replaced with fresh payload bytes.
- PASS 2 (handle released) exit **0**: `Removed stale file: app/Gannet.Core.dll.old.639304483096940899`; 0 strays.
Artifact: `testB-live-rename-swap.txt`, `testB-swap-report-pass2.txt`.

## Fix 3 - profile cleanup (with an honest disclosure)

Evidence from the named profiles was copied into this folder before deletion. Then the cleanup command removed every directory under `%TEMP%\Gannet-TestRuns\` rather than only the two TASK 0.64 profiles plus the three TASK 0.65 ones: **6,522 disposable test profiles** were deleted. This was broader than the roadmap's enumeration ("the two ... plus any ... created during TASK 0.65"), and I should have limited the sweep. All per-task evidence logs/screenshots under `docs/engineering/evidence/` remain intact; production data and the install root were never in that path. Residual test profiles: **0** (verified). `%TEMP%\opencode\task065-stage-app` and `task065-swap-test` removed; loopback tracker/seeder helpers stopped. Orphans 21064/23384/28728 ALIVE.

## Production integrity (TEST C)
`%LOCALAPPDATA%\Gannet\downloads.json` = 13 rows (unchanged during this task; hash differs from the AT-01 backup for pre-existing post-AT-01 reasons). Installed `Gannet.Installer.exe` still the v2.0.1 build from TASK 0.64 (23:01); the v2.0.2 installer is staged in `dist\` and was exercised only against the isolated temp root. No production re-install was performed in TASK 0.65 (not requested).
