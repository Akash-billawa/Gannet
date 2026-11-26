# HANDOFF — TASK 0.69: Poll Premature Completion, Cross-Session Uploads, No Stray .torrent

Date: 2026-11-17 — Status: code + unit COMPLETE (build 0/0, suite 1206/1206); live two-stage flow still environment-blocked (unchanged from TASK 0.68). No Git operations; no production writes; orphan PID changes caused by environment restart, not by this task.

## Implemented
- Seam 1: `TorrentSeedingLifecycle.MustRemainSeeding` pure helper + wired into `TryApplyTorrentSeedingFromPoll` (completed>=total while active/seeder => stay Seeding, never finalize).
- Seam 2: `PriorSessionUploadedBytes` persisted on DownloadRow/PersistedDownload and restored; `RollUploadedIntoPrior` + `ComputeShareRatioAcrossSessions` pure helpers for cross-session ratio.
- Seam 3: verified `rpc-save-upload-metadata=false` already prevents stray <sha1>.torrent sidecars; pinned; golden maps unchanged.
- 4 new unit pins (`TorrentSeedingCrossSessionTests.cs`).

## Open
- Live end-to-end two-stage 30s seeding window not reproduced (environment instability); TASK 0.68/TASK 0.69 live acceptance remains OPEN for a stable session.
- Production orphan PIDs changed externally (21064/28728 gone, 23384 reused) — never stopped by this task.

## Evidence: `docs/engineering/evidence/task-0.69-2026-11-17/`
