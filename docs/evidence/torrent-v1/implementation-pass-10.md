# Torrent v1 — Implementation Pass 10: Startup Reconciliation & Safe Recovery

Date: 2026-11-12
Status: **IN PROGRESS / NOT RELEASE READY**

Pass 10 implements the initial reconciliation layer between the shared aria2 session and Gannet row state.

## Implemented now

- Added `Aria2Engine.TellActiveAsync`.
- Added `Aria2Engine.TellWaitingAsync(offset, count)`.
- Added `Aria2Engine.TellStoppedAsync(offset, count)`.

All three use authenticated loopback-only JSON-RPC against the owned shared engine.

- Engine is auto-loaded from the session with `--pause=true`, so restored jobs do
  not resume without Gannet setting state.
- Added `TorrentRecoveryService.ReconcileAsync`:
  - enumerates active, waiting and stopped engine jobs,
  - matches torrent rows by canonical infohash,
  - rebuilds GID for matched rows,
  - detects duplicate matching jobs,
  - detects missing rows,
  - detects orphan jobs,
  - reports rows with torrent stream but no infohash,
  - maps engine status to row state:
    - active → Running
    - waiting → Queued
    - paused → Paused
    - complete → Completed
    - removed → Cancelled
    - error → Error
- `RunSharedTorrentJobAsync` invokes reconciliation before an Add-URL payload job is submitted, ensuring submitted fresh jobs are not accidentally treated as missing pre-existing jobs.
- Fresh rows whose state is `Probing`/`Queued` and without `.aria2` resume files are skipped during reconciliation, so new Add URL jobs can still start.

## Important limits and Whats missing

This pass does **not** produce a complete recovery system yet.

- SQL/persistence recovery intent is not separately re-stored before shutdown. Existing `ManualPause` persistence is used as intended-state signal, but not all states are modelled.
- Recovered jobs are not automatically resumed by Gannet after reconciliation.
- Recovered rows are not re-queried after submission changes.
- Progress polling for recovered rows is not wired through the app lifecycle yet.
- Payload/seeding state distinction is not complete.
- Pause manual intent is still approximated by row state.
- UI does not surface orphan/missing job decisions.
- No automatic resubmission is performed after unresolved recovery.
- No test suite proves real session restoration against the bundled binary.
- No end-to-end download recovery run was performed.

## Verified this pass

- Release build: **PASS**, 0 errors / 0 warnings
- Core tests: **640/640 passing**
- No Deskpet was used.
- No installer was rebuilt.
- No commit was created.
- No payload was downloaded.
- No user files were modified or deleted.

## Honest criteria

| Requirement | Status |
|---|---|
| Startup reconciliation runs before new submissions | PARTIAL |
| Engine jobs enumerated | PARTIAL |
| Infohash matching | PARTIAL |
| GID mapping rebuild | PARTIAL |
| Missing jobs detected | PARTIAL |
| Orphan jobs detected | PARTIAL |
| Duplicate jobs detected | PARTIAL |
| Manual pause preserved | PARTIAL |
| Recovered rows resumed by intent | FAIL |
| Payload completion vs seeding completion | FAIL |
| AT-01 to AT-14 | NOT RUN |
