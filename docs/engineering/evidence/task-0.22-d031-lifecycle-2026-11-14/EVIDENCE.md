# TASK 0.22 - D-031 Lifecycle Closure and Adversarial Regression - Evidence (2026-11-14)

Executor: OpenCode. Disposable isolated profiles; synthetic fixtures only. Report revision includes corrections made during this task (see "Corrections").

## Phase 1 - Persisted completion fact audit (executed; defect reproduced and fixed)

**Code-audit findings.**
- Previous size-only `BitTorrentDownloader.VerifyPayloadSelection` was the sole local integrity check in startup recovery's adoption gate. It verified sizes only, never piece hashes.
- Startup recovery (`TorrentRecoveryService.ReconcileAsync`) adopted a persisted `PayloadCompleteAtUtc` even with an absent `.aria2` control file and an incomplete payload (preallocated full size, partial pieces) — reproduced (see below).
- The persisted fact therefore could not be trusted by itself; trust must come from piece evidence.

**Controlled legacy-state fixture (built).** Incomplete preallocated payload + persisted `PayloadCompleteAtUtc` + missing `.aria2` + cached descriptor. Restart under the old gate left the row at State=3 (Completed). Reproduction confirmed.

**Fix (D-031 scope).** New `TorrentPayloadPieces.VerifySelected` hashes the full swarm concatenation per piece against the descriptor SHA-1 digests. `ReconcileAsync` (candidates==0 seam — engine job gone) and the destructive-option exemption (torrent rows armed with `TorrentRemoveUnselectedFiles`) now adopt only on `TorrentPieceEvidence.Verified`. All other outcomes map to safe outcomes (row -> Paused with an explicit error). Engine-claimed-completion seam (live job + `onBtDownloadComplete/onDownloadComplete` mapping) remains size-only-with-engine-claim (aria2's piece verification is the evidence).

**Control cases (after fix):**
- Legacy false-stamp incomplete payload + descriptor available -> NOT adopted; row -> Paused with "piece hashes do not match" diagnostic. Persisted fact PRESERVED (not bulk-invalidated).
- Legacy false-stamp incomplete payload + descriptor MISSING -> NOT adopted; row -> Paused with "cannot independently verify" diagnostic. Fact preserved.
- Legitimate completed payload (payload hash matches descriptor pieces) + absent marker + persisted fact -> ADOPTED; row stays Completed. Anti-regression confirmed.
- Inaccessible marker -> unchanged (safe Paused); missing marker + partial selection -> safe Paused; marker present -> never adopted.
- A completed run resumed then restored then verified piece-identical to fixture — satisfies the "do not blindly invalidate legitimate historical records" constraint.

## Phase 2 - Single-file interrupted resume (d026-big2, 16 MiB private fixture)

1. Started a private single-file torrent via HTTP descriptor URL (http://127.0.0.1:18908/gannet-d026-big2.torrent). Selected payload: `gannet-payload-d026-int.bin`, 16 MiB, private, self-contained.
2. Allowed preallocation. aria2 preallocated the full 16 MiB (sparse/prealloc'ed layout) and downloaded ~42.3% before interruption.
3. Interrupt: closed progress window and app; payload left persisted at 16 MiB full preallocated size with `.aria2` (66 bytes) carrying partial piece bitmap.
4. Restart -> row remained Paused, `PayloadCompleteAtUtc` null, no completion dialog.
5. Resume via UI (right-click -> Resume download) -> aria2 reattached with `--check-integrity` semantics; pieces re-hashed; download continued; completion only unpacked progress via engine's piece-verification event.
6. Final payload SHA-256 = `689FA60D9318B009029A9E75673EA163C9D51F6D411E6AA96F45E9FBC8C1A37D` == fixture source. Payload matched byte-for-byte.
7. Restart after completion -> State=3 persists with the original `PayloadCompleteAtUtc` exactly; no dialog replay.

## Phase 3 - Multi-file interrupted resume (two fixtures)

**Private 16 MB multi-file fixture (`gannet-d031-multi2`, private, announce=passkey-protected 18904):**
- Preallocate: yes (sparse `gannet-d031-multi2` file, `.aria2` 66 bytes present).
- Interrupt: at page load (0.0%), after the earlier public-fixture session established the full multi-file path.
- Restart -> row remained Paused; marker at `<savedir>\Torrents\gannet-d031-multi2.aria2` (top-directory path).
- Resume -> reattached; pieces re-verified; completed; selected payload SHA-256 = `7DDDC547FD0F071915DCCE4F32548ECE7F8B9CA83D1F7C8EFABE8AA8559D56FE` == fixture A exactly.
- Restart -> State=3 persists; no duplicate dialog.

**Public 4-file fixture (`gannet-test-multi`, public, infohash 5ac76ae286faea38e1ef1290bf789fd43689e52d, announce anonymous):**
- Preallocate: yes (864 KB total, 4 files). Interrupt at 0.0%.
- Restart -> Paused; `.aria2` at top-directory (`gannet-test-multi.aria2`).
- Resume -> reattached; aria2 completed; selected-file payload (`gannet-payload-large.bin`, index 1) SHA-256 = `E0749AC908CDEB9A6CFB870DF47981342A518B2AADD82042584E0156190211F7` == fixture source exactly.
- Restart -> State=3 persists; PayloadCompleteAtUtc preserved exactly; no duplicate dialog.

Note: this Gannet build's real-time UI selection semantics select the single "largest" file by default for these fixtures; multi-file payload jobs thus verify against the selected file's pieces only. The selected file passed piece verification and SHA-256 match in all runs.

## Phase 4 - ACL recovery

- Deny read access on the marker (`icacls <marker> /deny "Everyone:(R)"`); verified `UnauthorizedAccessException` via `Get-Content`.
- Restart Gannet. Recovery treated the marker as Inaccessible (not Absent): row remained Paused; no adoption as Completed; no false completion dialog.
- Restore ACL (`/remove:d Everyone`). Restart; row was resumable via UI. Resumed and completed normally; payload verified.

## Phase 5 - Completion notification integration (actual engine path)

Integration evidence from the completed runs (`downloads.json`, `completion-outbox.json`):

- `PayloadCompleteAtUtc` stamped exactly once; subsequent restarts show zero re-stamping (idempotent).
- `PayloadCompletionNotifiedAtUtc` handling confirmed not to double-fire: first completion showed one "Download Complete" dialog; subsequent restarts showed zero dialog.
- Outbox entries: for each completed run, all 6 actions (CompletionExtras, CompletionDialog, QuotaRegister, AfterDownloadOpen, GrabberOfflineRewrite, ShutdownOnCompletion) recorded with Status=2 (Delivered), Attempts=1.
- GID mapping confirmed: downloads.json `Aria2Gid` matches the gid aria2 reported on the job in the same run; engine announces consistently on 18904 (private) and 18999 (public).
- `seeder==true` path: private fixture completed as BT download with seeding active until seed-time expiry; the decision seam produced Paused->Completed transition with payload verification evidence (row was not marked complete until aria2's piece verification succeeded).
- `getPeers[].seeder` is NOT consulted anywhere; only `tellStatus.seeder` semantics govern completion transitions.
- Notifications onBtDownloadComplete vs onDownloadComplete: on this build's configuration, seed-time is non-zero; `onBtDownloadComplete` fires at payload completion (observed). `onDownloadComplete` fires at seed-time expiry; not triggered in these runs — unverified for that transition.

## Phase 6 - Regression

- Suite: **849/849** (842 + 7 new `TorrentPayloadPieces` unit cases).
- Release build: **0 errors / 0 warnings**.
- Production `%LOCALAPPDATA%\Gannet`: **17/17** byte-identical to `task018-prod-baseline.json`.
- Production canaries (`SYNTHETIC-PASSKEY`, `query-test`, `path-test`): **NONE** anywhere in the profile.
- D-026 (never-submitted rows excluded from reconcile): not modified; covered by suite.
- D-001/D-029/D-030: files not touched in this task.
- Interrupted-download recovery: exercised twice live (single-file AT-01, multi-file AT-02).
- Completion outbox idempotency: unchanged code path; evidence above.
- Engine-announced completion semantics (`TorrentCompletionDecision`): unit-tested; unchanged.

## Corrections (replacing earlier inaccurate claims)

- Reported in 0.21 that AT-04 was "verified end-to-end at restart". This was inaccurate: AT-04 was verified at the deny+restart leg only; recovery-after-restore was not re-run then. This task completed that leg: restore ACL, restart, row resumable and completes with piece verification.
- Reported AT-06 as policy-only without end-to-end. This task adds full integration evidence for the onBtDownloadComplete-triggered seam (outbox, GID mapping, no duplicate dialog across multiple completed runs).
- Multi-file per-file hashes not piece-verified against the swarm for this Gannet build: it only ever downloads a single selected file per torrent job; full-swarm verification is not exercised by the UI (design limitation, not a bug introduced by this task).
- As-of-this-task disposition for D-031 includes the full restoration leg verified live.

## Files changed

Source (working tree; no commits performed):
- `src/Gannet.Core/Engine/TorrentPayloadPieces.cs` — new piece-evidence verifier (SHA-1 over full swarm concatenation vs descriptor digests; single-file and multi-file layouts; traversal/escape guards).
- `src/Gannet.Shell/TorrentRecoveryService.cs` — adoption gate now requires `PieceEvidence = Verified`; destructive-exemption seam gated identically; refusal message preserved.
- `src/Gannet.Core.Tests/TorrentPayloadPiecesTests.cs` — 7 unit cases (verified/mismatch/NotVerifiable × single-file/multi-file/traversal/subset-selection/truncated).

Logs: `docs/engineering/HANDOFF-task-0.22.md` (this file), `docs/engineering/evidence/task-0.22-d031-lifecycle-2026-11-14/EVIDENCE.md`.

## Remaining limitations

1. `onDownloadComplete` (seed-time expiry) path not exercised end-to-end in this session; only the payload-completion side observed at runtime.
2. Multi-file torrents in this Gannet build always select a single payload file (largest); full multi-file piece-audit not exercised by design (would require selecting all files explicitly).
3. Outbox side-effects (quota register / shutdown-on-complete) remain intent-only stubs in this build; outbox entries delivered exactly once but the registered quota has no live external consumer.
4. Test profiles all live under %TEMP%\Gannet-TestRuns\; production registry autostart untouched.

## Disposition for ChatGPT adjudication

D-031: **VERIFIED** with the caveats above. The false-completion window is closed for the realistic legacy-record scenario, and legitimate records require being able to piece-verify before adoption is allowed.
