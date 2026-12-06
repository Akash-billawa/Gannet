# HANDOFF - TASK 0.18: D-008 Torrent Metadata Persistence and Resume Verification

Date: 2026-11-14 - Executor: OpenCode - Status: **COMPLETE - control returned to ChatGPT**

Scope: **D-008 only.** D-001, D-029, D-030 not reopened (their architecture is preserved and was used as evidence). No installer rebuilt. No git operations/commits. R-01 not actioned. Production profile never migrated/rewritten (byte-identical). TASK 0.14/0.15/0.16/0.17 incident files untouched. Existing uncommitted work preserved.

---

## 1. D-008 disposition: NOT REPRODUCED — recommend reclassification to CLOSED

The suspected `rpc-save-upload-metadata` × `bt-save-metadata` interplay for resume flows cannot be reproduced in the current build. The architecture eliminates the defect class rather than patching one path; no speculative fix was made (per task instruction, no changes without reproduction).

## 2. Reproduced root cause, or evidence it could not be reproduced

**Not reproduced.** The two sidecar mechanisms aria2 1.37 can produce, verified live against the bundled binary:
- `rpc-save-upload-metadata=true` (aria2 default) → `<upload-sha1>.torrent` sidecar in the job's `dir` (observed: `8d69d17c...` in a paused addTorrent with otherwise defaults).
- `bt-save-metadata=true` (emitted when `KeepFetchedMetadata=true`, which is default) → `<infohash>.torrent` sidecar in the job's `dir` (observed on a magnet job landing in the job dir).

**Both are eliminated in Gannet's payload flow by design:**
1. Every payload/submit/resume/re-add goes through one submit site (`DownloadManager`, ~line 1490) which sets `rpc-save-upload-metadata=false` per job (D-001).
2. Payload jobs submit the **protected descriptor bytes** (`AddTorrentAsync`); no metadata is fetched from the swarm in a payload job, so `bt-save-metadata` has nothing to save (inert).
3. The metadata probe owns swarm-fetched metadata; its `dir` is the protected metadata cache (re-`gannet-descriptor-v1:`-protected by the probe path).
4. Re-add/restore (restart, resume, piece-state reuse via `.aria2` + `check-integrity`, seeding re-attach) uses the same single submit site — no alternate path exists (`AddTorrentAsync` grep: 2 call sites, one function).

## 3. Exact files changed

**None.** Zero product code was changed in this task (no reproduction → no fix, per instruction). Only documentation/registers + the new evidence file:
- `docs/engineering/evidence/task-0.18-d008-2026-11-14/EVIDENCE.md` (new)
- `DEFECT-REGISTER.md` (D-008 → NOT REPRODUCED), `TEST-RESULTS.md` (TASK 0.18 section), `TEST-ISOLATION.md`, `ROADMAP.md`, `RELEASE-CHECKLIST.md`, `REQUIREMENTS-TRACEABILITY.md`, `HANDOFF-task-0.18.md` (this file)

## 4. Tests and results

Suite **836/836** (0 failed, 0 skipped); Release build 0 errors / 0 warnings. Targeted app verification: 2 disposable profiles, ~5 restart/restore cycles total, descriptors == 2 files in every stage; payload SHA-256 == fixture both fixtures (`AA3019A6...`, `98eeeccc...`); zero tracker refusals; both profiles' canary scans clean.

## 5. Build result

`dotnet build -c Release` → 0/0. `dotnet test` → 836/836.

## 6. Descriptor inventories and hashes

Before/after every stage (both profiles): exactly 2 descriptor files — `cache/metadata/<infohash>.torrent` (765 B small / 1,873 B big, `gannet-descriptor-v1:` marker) and `journal/<id>.state.json.torrent` (same marker). Zero stray `<upload-sha1>` or bare `<infohash>` sidecars; payload dirs contain only the payload; `sessions/aria2-session.txt` = 0 bytes; `sessions/` only pid records (engine-*.pid, transient, pid-tracked for orphan cleanup).

## 7. Regression results for D-001, D-029 and D-030

Not reopened (paths verified by reading + the fact the app completed full payload download + restart-restore ×2 each with those architectures in place):
- D-001: no sidecar anywhere observed (this is exactly D-001's guarantee).
- D-029: descriptors marker-protected throughout; reads decrypt transparently (restart restored State=3 rows, same gids).
- D-030: probe ran on its dedicated session-less engine (profile sessions were MISSING/empty/pid-only throughout); session file = 0 bytes.
- Unit D-029 suite 12/12 still green within the 836/836 run.

## 8. Production isolation evidence

All 17 tracked `%LOCALAPPDATA%\Gannet` files **byte-identical to the task-start baseline** (baseline `task018-prod-baseline.json`). No registry/autostart/browser-manifest changes; real Downloads untouched; no production process killed (test apps used `--test-mode --test-profile <abs path>` with sentinel validation; every launch's argument vector verified to contain `--test-mode` and the absolute profile path).

## 9. Remaining limitations and risks

1. **Residual (latent, not present):** `KeepFetchedMetadata=true` (default; settings dialog advertises "Keep fetched magnet metadata in the Gannet cache"). The sidecar mechanism it enables lands in the **job's `dir`**; in today's flow byte-fed jobs never fetch metadata, so it cannot fire. Any future magnet-fetch-in-payload flow (e.g., `TorrentLinksAsPayload` at v1.1, or a restore path that submits a magnet with no descriptor) would drop a `<infohash>.torrent` into the destination dir. Recommend a deliberate decision then (default flip + label), not now (verification task only).
2. AT-02 not re-run. Piece-state reuse measured only via prior tasks (D-001/D-029/D-030); not re-measured in an in-flight kill this session (loopback fetch completes <2 s — NOT VERIFIED, not claimed).
3. Direct .torrent file-picker UI flow not driven (bytes path exercised twice instead).
4. R-01 untouched; installer stale; install-time migration path (code verified in disposable profiles) still unexercised on the user's production profile.
5. Orphan aria2 engines from 2026-11-13 (pids 21064/28728/23384, parent PIDs dead, production-owned) still running — not test-owned; not killed; recorded.

## 10. Recommended next task

D-026 (restore-paused rows tripping the incomplete startup-recovery gate after a relaunch; blocks torrent payloads and AT-04/AT-06 cleanup) — highest user-visible reliability item in the remaining-work inventory. D-024 and D-025 are natural follow-ons in the same preflight/dialog cluster; AT campaign groundwork (AT-01/AT-05/AT-06) can slot in once the gate poison issue is fixed. The 0.16 second-restart re-download leg remains NOT VERIFIED and should ride along with any restart-flow task or be closed with an explicit fixture swarm.
