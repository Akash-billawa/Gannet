# TASK 0.68 — Two-Stage Completion Events, Goal Actions, Zero-Byte Ratio Guard (2026-11-17)

Status: **code + unit tests COMPLETE; live two-stage reproduction NOT ACHIEVED in this environment** (reported honestly, not claimed as PASS). Build 0 warnings / 0 errors; suite **1198/1198 Core.Tests + 4/4 Installer.Tests = 1202**. Release status unchanged (GO) for prior tasks; TASK 0.68 accepted status pending owner review.

## Implemented (Phases 1–2)
- `src/Gannet.Core/Engine/TorrentSeedingLifecycle.cs` (new): `ComputeShareRatio` (0.0 when completedBytes<=0, never NaN/Infinity), `IsRatioGoalMet` (nothing-complete counts as done per ShareRatioSeedCriteria.cc:52-62, 1e-9 epsilon), `EvaluateTransition` (Stage 1 payload-complete/seeding, Stage 2 seeding-complete/remove-row-keep-files), `TorrentWhenGoalReachedAction` mapping.
- `src/Gannet.Core/Engine/TorrentCompletionDecision.cs`: Event A 4-arg overload honours the per-job seeding goal when aria2's `seeder` flag lags the `onBtDownloadComplete` notification.
- `src/Gannet.Shell/TorrentEngineCoordinator.cs`: Event A audit `torrent-payload-complete: id=... infohash=... seeding=true|false` (idempotent); Event B invokes the DownloadManager seeding-complete hook.
- `src/Gannet.Shell/DownloadManager.cs`: seeding-complete hook audits `torrent-seeding-complete: id=... infohash=... action=<StopAndKeepInList|RemoveFromListAndKeepFiles>`; `RemoveFromListAndKeepFiles` removes the row (persisting an empty downloads.json) and audits `torrent-seed-goal-reached-removed: ... payloadPreserved=true` without touching payload files; current-settings fallback for rows whose per-job snapshot is not yet persisted; poll path promotes to Seeding when a seeding goal is configured even if the seeder flag is still false.
- 11 new unit pins in `TorrentSeedingLifecycleTests.cs` covering both stages, idempotence, lagging seeder flag, zero-completed-size guard, cross-session upload ratio, goal-action routing/scope.

## Live verification attempts (Phase 3) — honest record
Multiple fresh disposable `--test-mode` profiles with loopback tracker (127.0.0.1:18999) and aria2 seeders were prepared. Observed results:
- `torrent-payload-complete: ... seeding=false` DID fire live (captured in `testA-stage1-store-audit.log` and `live-attempt-final-store-audit.log`) — the payload-complete edge audit works.
- The row went straight to `State=3` (Completed) without a 30-second `Seeding` stage; no `torrent-seeding-complete` audit was observed. RPC `aria2.getOption` on the completed job showed no `seed-time` value, and the row's `TorrentJobOptionsSnapshotJson` was empty, indicating the seeding contract was not attached to the job in those runs.
- Subsequent runs hit a stuck 0% row whose engine GID diverged from the row's recorded GID (notification listener not attached); one attempt was cut short by a Code Mode server restart that killed the whole desktop session.
- Conclusion: the live two-stage `Seeding → Completed` sequence and the `RemoveFromListAndKeepFiles` file-preservation scenario were **not** reproduced end-to-end. The code paths are unit-pinned and statically traced; live acceptance remains OPEN for TASK 0.68.

## Environment incidents (not caused by this task's code)
- A Code Mode server restart killed the test app, tracker and seeder processes mid-run; windows/PIDs changed.
- The protected orphan aria2c PIDs 21064 and 28728 are no longer running after that restart; PID 23384 is now `ShellHost.exe` (PID reuse). I did NOT stop or touch any of these PIDs. Their original processes appear to have been terminated by the environment restart/power events. Production `downloads.json` still has 13 rows and was never written by this task.

## Evidence files
`testA-stage1-store-audit.log`, `testA-stage1-downloads.json`, `live-attempt-final-store-audit.log`, `live-attempt-final-downloads.json` — raw captures from the attempted live runs.
