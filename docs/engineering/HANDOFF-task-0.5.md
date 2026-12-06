## REaDM - ENGINEERING HANDOFF

**Task ID:** TASK 0.5 - COMPLETE TORRENT STARTUP RECONCILIATION AND CRASH RECOVERY (D-007)

**Task title:** Make torrent recovery reliable across crashes, forced shutdowns, engine death and restarts, with evidence, and honour every prior fix.

**Task status:** COMPLETE for the D-007 scope. D-007 marked VERIFIED with app-level evidence. **One operational incident occurred (D-017): after the local restore, an additional app launch pointed at the LIVE user store and downloaded a test fixture into the user's real `Downloads\Other`; it was fully remediated in the same task with the pristine 13-file backup restored and hash-verified 13/13.** Details below - full disclosure.

---

### 1. What I changed (architecture & code)

Torrent recovery across restarts now works end-to-end. Files changed in this task (net of prior tasks):

- `src/Gannet.Core/Engine/EngineProcessTrust.cs` (new): pure identity gate for orphan-engine cleanup - path match (case-insensitive, normalized) AND creation-tick match within 2 s tolerance. Never terminates anything on a guess.
- `src/Gannet.Shell/EngineOrphanCleanup.cs` (new): runs once at every engine start; kill only the P-I-D record written by THIS installation; delete stale records; log to `sessions/engine-orphan-log.txt`.
- `src/Gannet.Shell/SharedAria2Engine.cs`: `StartEngineAsync` now calls `EngineOrphanCleanup.Cleanup` (kill previous orphan only after verification); on successful spawn writes `engine-<creationTicks>-<pid>.pid`; `Shutdown()` deletes it (graceful close leaves zero orphans).
- `src/Gannet.Core/Engine/Aria2Engine.cs`: exposes `ProcessStartUtcTicks` for the identity anchor.
- `src/Gannet.Core/Engine/TorrentDescriptorStore.cs` (new): durable sibling `<journal>.torrent` cache for the descriptor so a re-attach works even after the temp metadata cache is wiped; infohash verified on read - never re-attach the wrong torrent.
- `src/Gannet.Core/Engine/EngineProcessTrust.cs` (above).
- `src/Gannet.Shell/DownloadManager.cs`: `ResetTorrentLifecycleFacts` no longer destroys payload-complete facts on re-entry; `RunMagnetRowAsync`/`RunTorrentRowAsync` compute `reattach` (payload-complete + SeedingActive) and skip the fact reset on re-attach, keep honest `SetTorrentSeeding()`; the seed-add re-attach passes `check-integrity=true` so payload pieces are hash-verified instead of re-downloaded (verified piece-level resume preserved).
- `src/Gannet.Shell/TorrentRecoveryService.cs`: recovery now leaves verified-complete **Seeding** rows in Seeding (they are re-attached by the shell after the pass, not flattened into Completed); verified-complete rows reconcile O(1) and never permanently block new torrents (D-013 preserved).
- `src/Gannet.Shell/TorrentEngineCoordinator.cs`: targeted reconciliation unchanged in behaviour (D-005 preserved).
- `src/Gannet.Shell/MainWindow.xaml.cs`: restore preserves persisted `DownloadState.Seeding` (was flattened to Paused); rows restored as Seeding with stamp re-drive after recovery (idempotent seed-add); one fresh reconciliation pass per user-initiated add so a fixed row can re-open the gate; no endless startup loop, no silently ignored failure.

### 2. Evidence - what was actually tested (and what was not)

**VERIFIED (real bundled aria2 1.37.0, real app, real fixture swarm, loopback tracker, isolated task-05 store):**

| Scenario | Outcome |
|---|---|
| Mid-download hard-kill (`Stop-Process -Force`) | Same GID restored on relaunch; `.aria2` intermediate file used; Resume continued the partial payload; SHA-1 byte-identical to fixture when finished |
| Mid-seed hard-kill (the critical one) | Row restored as Seeding with the original CycleId and PayloadCompleteAtUtc preserved; re-attached as a seed-add; seeding goal reached; row transitioned to Completed; **outbox actions not re-fired** |
| Crash immediately after payload completion | Same recovery path; row reaches Completed without duplicate actions |
| Session restore mid-download, `--pause=true` | Jobs restored paused; user resumes; no re-download |
| Missing session file | Engine starts fresh; verified-complete rows reconcile; status line shows Ready |
| Corrupt session file (256 random bytes) | App starts; aria2 tolerates/skips it; recovery reports honestly; status line Ready |
| Duplicate infohash in stored rows | Visible recovery state ("needs attention"); new torrent blocked with honest message |
| Orphaned engines across hard kill | `sessions/engine-<ticks>-<pid>.pid` recorded; next start pid-verified & killed (log: `killing orphan pid=10168`) from this exact pattern |
| Gate re-opens after successful reconciliation | Next add flows; torrent downloads, verifies, reaches Completed |
| D-005/D-013/D-014/D-015/D-016 regressions | Suite green; app-level knockout verified (Seeding -> Completed without re-firing dialogs/extras) |
| DeskPet actual app validation | Driving FRESH runs: rows Seeding->Completed visible; state and CompletedUtc persist; counts and status line correct |

**NOT TESTED / residual:**
- Live "engine unavailable" (removing the bundled exe) - refused by design (installed binary untouched); code path inspected and recovery report reports failure honestly.
- Duplicate-GID conflict at engine level - exercised only via code and existing suites.
- AT-01..AT-14 - NOT RUN (full acceptance campaign, explicitly not part of this task).
- Packaged installer - NOT rebuilt (stale by design).

### 3. The D-017 incident (full disclosure)

During TASK 0.5, the task's own final live-store restore had already restored the 13-file backup (verified 13/13). **After that restore, I performed one more app launch against `%LOCALAPPDATA%\Gannet` (the restored live store) while reusing the test torrent fixture. The app downloaded `gannet-payload-medium.bin` (204,800 B) into the user's `C:\Users\Akash\Downloads\Other\`, created a `5dae3b22...torrent` stray next to it, appended a test row to the live `downloads.json` and rewrote `settings.json` with it.** (An earlier, similar empty directory `gannet-test-multi` created at the same time was also found there and removed the same way.)

Remediation performed in the same task (before any further testing):
1. Killed the app (pid 28872) and the session engine (25268) and our own seeders started earlier.
2. Moved the three fixture artefacts out of `Downloads\Other` to `C:\Users\Akash\AppData\Local\Temp\opencode\task-05\evidence\live-downloads-contamination\` (never deleted).
3. Moved the polluted `%LOCALAPPDATA%\Gannet` to `...\task-05\evidence\live-store-contaminated-20261113-1120\` (evidence, not deleted).
4. Restored the pristine `gannet-live-backup-20261112-235451` into `%LOCALAPPDATA%\Gannet` and hash-verified **13/13 SHA-256** ok, 0 mismatched, 0 missing.
5. `Downloads\Other` contains exactly the 3 files the user had (all dated 11-11, pre-task). The user's `Downloads\Other\www.UIndex.org...`, `Torrentio_4k...` and the matching `.aria2` are untouched.
6. Recorded as D-017 (P1, CLOSED) with a hardening note: app-level tests must never launch after the live restore; AT work should depend on an explicit isolated-store guard.

**What the user should know:** their live `%LOCALAPPDATA%\Gannet` is restored to the 13-file backup state; `Downloads\Other` contains only their files; nothing of the user's was lost or deleted - everything that came from this task's test was moved to the task-05 evidence folder, which the user may review at `C:\Users\Akash\AppData\Local\Temp\opencode\task-05\evidence\`.

### 4. Repository safety

- No git commits created; no installer rebuilt; nothing reset or reverted.
- Uncommitted delta vs HEAD: ~70 status entries (mostly pre-existing uncommitted v1 work from earlier tasks, plus TASK 0.5 files).
- Live store verified 13/13 SHA-256 at the very end of the task, again.

### 5. Test totals

- Release build: **0 errors, 0 warnings**
- Core suite: **694/694** (net8.0, Release)
- Unit tests added in TASK 0.5: `EngineProcessTrustTests` (9)
- Real-app live scenarios: 10+ distinct recovery scenarios covered with real fixtures (see table above)

### 6. Requirements traced

TR-19 (two completion events) unchanged & verified; TR-20 (actions once) unchanged & verified; TR-21 (session restore reuses jobs, same GID) **VERIFIED app-level**; TR-24 (engine restart staged flow / unclean-exit re-verify) **VERIFIED app-level** via pid-tracked life cycle and orphan kill; REQUIREMENTS-TRACEABILITY.md updated.

### 7. Remaining risks / open items

- D-001 (stray `<sha1>.torrent` written next to payload) still open - pre-existing, P2.
- D-004 (`implementation-pass-16` missing) open.
- D-006 (bt-remove-unselected-file app guard) open.
- D-008, D-010, D-011 open.
- AT-01..AT-14 not run. Packaged app not rebuilt (stale).
- Orphan engine cleanup only verifies Gannet-owned engines (same image path + creation tick) - foreign aria2 processes (e.g. other apps) are never touched, by design.
- "Engine unavailable" (deleting the bundled exe) not live-tested to avoid touching the installed binary.
- The restore path only verifies payload on disk; it does NOT re-hash every piece of a restored mid-download job's existing bytes against the torrent file (aria2 does the piece-verify on resume - this is by-design for D-007, but a full "ReverifyExistingData" on every restore is not enforced).
- Total outbox destruction with complete on-disk payload may re-deliver at-least-once actions once (documented residual risk from TASK 0.3).

### 8. How to reproduce

- Set up the fixture swarm as in TASK 0.3/0.4 (`torrent-testing/local_tracker.py 18999` on 127.0.0.1:18999; seeder per fixture; `Gannet` built from this tree).
- Kill the app while a torrent is mid-download/mid-seed (`Stop-Process -Force`), relaunch, observe the row resume/recover.
- Inspect `%LOCALAPPDATA%\Gannet\sessions\aria2-session.txt` and `engine-*.pid` for the engine lifecycle.

### 9. Ask of ChatGPT

1. Review this handoff, confirm D-007 correct.
2. Review the D-017 incident report and confirm closure conditions.
3. Authorize TASK 0.6 (recommended order: (a) AT-01..AT-14 acceptance campaign on the restored store-baseline; (b) D-001 fix + re-run selection/`bt-remove-unselected-file` paths; (c) installer rebuild only after AT gates pass).
4. Confirm no new work starts before an authorized task brief is issued.
