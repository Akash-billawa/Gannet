# Torrent v1 — Implementation Pass 12: Recovered Job Reattachment & Intent

Date: 2026-11-12
Status: **IN PROGRESS / NOT RELEASE READY**

Pass 12 connects startup recovery to actual row execution rather than treating it as a separate concern.

## Implemented now

- Added `TorrentRecoveryIntent` enum and persisted `RecoveryIntent` on rows.
- Intent values are saved/restored with row persistence:
  - `Active`
  - `Waiting`
  - `UserPaused`
  - `Stopped`
  - `Failed`
  - `RecoveryRequired`
- Legacy rows with no persisted intent default to `RecoveryRequired`.
- `Pause(row, userInitiated)` maps user pause to `UserPaused`.
- `Resume(row)` maps explicit user resume to `Active`.
- `SetTerminated` maps the effective state to a recovery intent.
- Recovery service is retained to rebuild current GIDs to infohash matches.
- Shared torrent job startup flow now attempts to reuse a restored engine job before preflight submission/new payload delivery.

## Row reuse flow implemented

`TryReuseRestoredJobAsync`:

1. reads `row.Aria2Gid`,
2. snapshots engine state,
3. accepts jobs that are active/waiting/paused/complete,
4. keeps user-paused jobs paused,
5. keeps waiting jobs in Queued,
6. unpauses previously active jobs,
7. subscribes the row to the aria2 status polling loop without adding a duplicate payload job.

This is required for magnet resume semantics after an app restart.

## Verified this pass

- Release build: **PASS**, 0 errors / 0 warnings
- Core tests: **640/640 passing**
- No Deskpet use.
- No installer rebuilt.
- No commit created.
- No payload was downloaded.
- No user files were modified or deleted.

## Explicit limits

This does not prove restart recovery for a real magnet/.torrent download end-to-end.

- Recovery intent is persisted, but no app restart + download + restore test has been performed.
- Manual pause preservation is coded but not integration-tested.
- The resume path is not exercised through a real previous-session engine job.
- No engine jobs were restored and resumed under test in this pass.
- Payload/seeding completion distinction is not implemented.
- AT-01 through AT-14 remain NOT RUN.

## Remaining gaps

- Spawning a fresh resume after app shutdown is still possible if the restored job is missing or mismatched.
- No progress polling tests were added for reused restored jobs.
- No test fixture exists for a restored engine with a persisted active payload.
- Payload-complete vs seeding-complete semantics and notifications still absent.
- No .torrent restored-session end-to-end verification has been run.
