# HANDOFF — TASK 0.68: Two-Stage Completion Events, Goal Actions & Zero-Byte Ratio Guard

Date: 2026-11-17 — Status: code and unit tests COMPLETE (build 0/0, suite 1202/1202); live two-stage reproduction NOT ACHIEVED — reported honestly. Protected-orphan status changed by an environment restart (disclosed). No Git operations; no production writes.

## Done
- `TorrentSeedingLifecycle` (Core): ratio guard (0 when nothing complete, no NaN/Infinity), two-stage transition record, goal-action enum/mapping, 1e-9 epsilon.
- `TorrentCompletionDecision.OnPayloadComplete`: 4-arg overload so a configured seeding goal keeps Event A in `StaySeeding` when aria2's seeder flag lags.
- `TorrentEngineCoordinator`: Stage 1 audit `torrent-payload-complete: ...` (idempotent); Event B hook invocation.
- `DownloadManager`: Stage 2 audit `torrent-seeding-complete: ... action=...`; `RemoveFromListAndKeepFiles` removes the row, keeps payload files, audits `torrent-seed-goal-reached-removed: ... payloadPreserved=true`; seeding-goal fallback when the per-job snapshot is not yet persisted; poll path honors configured seeding goal.
- 11 unit pins (`TorrentSeedingLifecycleTests.cs`), full suite 1198 Core + 4 Installer = 1202 green.

## Not achieved / open
- Live `Seeding` label + 30-second stage + Stage 2 audits + `RemoveFromListAndKeepFiles` file-preservation were NOT reproduced end-to-end. Multiple fresh disposable profiles were tried; the payload-complete audit fired but the row went straight to Completed with no seed-time option on the live job, then a stuck-0% row with GID divergence, then a server restart killed the session. See EVIDENCE.md.
- Therefore TASK 0.68 live acceptance is OPEN; do not claim acceptance without a clean live run.

## Environment incident
- Code Mode server restart terminated test app, tracker and seeders; window/PID topology changed. Original orphan aria2c PIDs 21064 and 28728 are no longer running; PID 23384 now belongs to `ShellHost.exe` (reuse). I never stopped or touched them. Production downloads.json still has 13 rows and was untouched by this task.

## Evidence: `docs/engineering/evidence/task-0.68-2026-11-17/`
