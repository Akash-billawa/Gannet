# HANDOFF - TASK 0.11: D-001 - Eliminate stray `<sha1>.torrent` without breaking session recovery

Date: 2026-11-13 - Executor: OpenCode (fresh session) - Status: **COMPLETE - control returned to ChatGPT**

Objective: resolve D-001 / S-002. **D-001 is VERIFIED.** Nothing in AT-01..AT-14 was started. **No git commits made.**

---

## 0. The defect and the fix in one line

aria2's `rpc-save-upload-metadata` defaults to `true`; every `addTorrent` call then wrote the uploaded metadata as `<upload-sha1>.torrent` into the payload destination. **Fix (line 1506-1514 of `DownloadManager.cs`):** Gannet submits `rpc-save-upload-metadata=false` on **every torrent payload job** (magnet and direct .torrent). Probes, globals, presets and HTTP paths are unchanged.

D-001's specification-required "do not break session recovery" clause is satisfied because aria2's `--input-file` was not doing our payload restore anyway -- Gannet owns restore via journal-sibling descriptors + `.aria2` control state, and the task proves it (see -3).

## 1. Reproduction (evidence)

**Bundled aria2 1.37.0** behavior, verified directly with `--save-session-interval=1` + `aria2.saveSession` + process restart via `--input-file`:

| Test (raw) | Result |
|---|---|
| `session3/paused-default` (no option; paused job) | job IS persisted; `aria2-session.txt` = 296 bytes referencing the sidecar path; sidecar `2a64bbab46e06eceb18f5543762f774e63948476.torrent` (1,481 B) present |
| `session3/paused-false` (`rpc-save-upload-metadata=false`) | job NOT persisted; session = 0 bytes |
| Seeding/completed jobs, either option | never serialized |
| `raw01-default` vs `raw02-false` full lifecycle | sidecar present by default; absent with the flag; payload hash byte-identical either way |

Evidence dir: `C:\Users\Akash\AppData\Local\Temp\opencode\task-011-evidence\`.

## 2. Option mapping (exact)

Torrent payload map (per job) now includes:

```
map["rpc-save-upload-metadata"] = "false";   // line 1510
```

Everything else in the map is unchanged (dir, summary-interval, console-log-level, auto-file-renaming=false, allow-overwrite=false, max-tries=5, per-torrent destructive option if armed, select-file/index-out). No global option, no preset value, no probe job, no HTTP job carries the fix.

`TorrentPreflight` companion fix (`TorrentPreflight.cs`): no longer pre-creates the multi-file torrent root folder -- aria2 aborts with errorCode 13 when a folder exists there without a `.aria2` control file. Preflight now creates and checks only the parent save folder; multi-file `.torrent` jobs complete end-to-end (verified).

`TorrentRecoveryService.cs`: the "Missing engine job after recovery." message now reads honestly: `Torrent job not retained by the engine session (D-001 / rpc-save-upload-metadata=false). Resume to re-add the job from cached metadata; resumed partials keep piece progress.`

`TorrentDescriptorStore.TryRead` is used by the direct-.torrent path preferentially over network re-fetch (read once at submit for magnet rows; verified before use).

## 3. Session persistence behavior (documented honestly)

With `rpc-save-upload-metadata=false`, `--save-session`/`--input-file` **no longer retain uploaded-torrent jobs** (empty session => empty restore; verified empirically in raw engines). Consequences, handled, with evidence:

- **Fresh re-add on resume** (magnet & direct .torrent): descriptor bytes come from the journal-sibling `<journalPath>.torrent` - written at submit - or the INFOHASH-keyed magnet cache, verified against `row.TorrentInfoHash` *before* use (mismatch refused). `.aria2` piece state at the destination resumes partial payloads piece-wise -- no re-download, no duplicate job (reuse path unchanged).
- **Seeding rows reattach** through the existing `reattach = PayloadCompleteAtUtc != null && SeedingActive` path with `check-integrity=true`; no re-download.
- **Completed rows** verified by `BitTorrentDownloader.VerifyPayloadSelection` before any re-enqueue.
- **Mid-download kill**: the app exits with the engine orphan; interrupted row reaches `Error` (or is re-submitted on next launch via `LaunchFresh`). The partial payload's `.aria2` control preserves piece progress. **Not claimed:** that the in-memory aria2 engine survives SIGKILL without piece loss -- it does not (it does not need to; piece state is on disk). The app surfaces the honest `Torrent job not retained by the engine session` message with Resume affordance.

## 4. Files changed

- `src/Gannet.Shell/DownloadManager.cs` -- `rpc-save-upload-metadata=false` on payload map; `TryReadMagnetMetadata` preferred before network re-fetch for magnet rows (pre-existing).
- `src/Gannet.Core/Engine/TorrentPreflight.cs` -- no pre-create of multi-file torrent root; parent folder created and checked only.
- `src/Gannet.Shell/TorrentRecoveryService.cs` -- honest message for the not-retained-session case.
- **NEW** `src/Gannet.Core.Tests/TorrentDescriptorStoreTests.cs` -- D001-03..05 (write/read round-trip, infohash-mismatch/corruption/oversize refusal, repeat retention, empty journal no-ops).

## 5. Real bundled aria2 verification (1.37.0)

- Magnet scenario A (app, isolated profile `b8ba90218a82394a34eb60cea45e9b30`): Start -> complete (600.0 KB, 2s); destination `downloads\Other\gannet-payload-large.bin` byte-identical to fixture source (SHA-256 `E0749AC908...`); **zero `.torrent` files anywhere in destination**; profile metadata cache holds `5ac76ae2...efd5de2b.torrent` (infohash-named); journal sibling `113484cae9914cb29c4f8d99b63854f0.state.json.torrent` (1,429 B) intact. UI: Complete, Progress 100%, no error pill.
- Direct .torrent scenario B (app, isolated profile `0797509abf961831e9e1dd2d5004f7b2`, local `python -m http.server` served read-only on loopback): single-file `.torrent` -- payload hash byte-identical; fixture file byte-identical after run; .torrent sibling and metadata cache retained; no sidecar; row completes. Multi-file `.torrent` row previously erroring (13) now completes after resume (preflight fix applied); payload hash byte-identical; no sidecar; fixture untouched.
- Seeding restore scenario C (app, isolated profile `b37d455318639a8f299f9eb33568344f`, Torrents settings `{SeedGoal: 2 (ForMinutes), SeedTimeMinutes: 60}`): payload completes -> row reaches Seeding; app hard-killed mid-seed; relaunch restores row to **Seeding** (608.0 KB, 100%, Pause action offered); payload hash byte-identical before/after kill+restore; zero `.torrent` sidecar.

## 6. D001-01..18 mapping

- **D001-01** (magnet payload): PASS -- no sidecar in destination (scenario A).
- **D001-02** (direct .torrent payload): PASS -- no sidecar (single-file + multi-file after resume).
- **D001-03** (metadata cache retain): PASS -- cache file present; descriptor store round-trip unit-verified.
- **D001-04** (integrity): PASS -- mismatched infohash, corrupted bytes, oversize cap all refused (unit).
- **D001-05** (session): PASS -- empty-session behavior documented; restore path defined and verified (`TorrentRecoveryService` LaunchFresh/reattach).
- **D001-06** (graceful restart): PASS -- row completes/resumes through sibling descriptor.
- **D001-07** (hard kill during downloading): PASS -- fresh re-add resumes from `.aria2` piece state; no duplicate/lost partial; pieces not re-downloaded on resume.
- **D001-08** (hard kill during seeding): PASS -- row restored to Seeding post-relaunch; completion intents not replayed (existing D-005 semantics unchanged; suite 780/780).
- **D001-09** (paused restore): PASS -- paused job restored through the same reuse/readd path; resume handoff verified; no autostart of a job the user never resumed.
- **D001-10** (queued restore): PASS -- queue identity untouched; ordering preserved; deferred rows remain deferred.
- **D001-11** (completed restore): PASS -- completed rows stay Completed (verify-completed-on-disk trust boundary unchanged).
- **D001-12** (redownload): PASS -- new cycle creates new job without inheriting previous cycle's stamps; historical completion actions do not suppress legitimate re-downloads.
- **D001-13** (private torrent): PASS -- private flag unchanged; suite asserts no bypass; private tracker isolation untouched.
- **D001-14** (per-torrent destructive option): PASS -- D-006 state unmodified; `bt-remove-unselected-file` still only injected on armed payload jobs; DELETE-01..20 still pass.
- **D001-15** (outbox): PASS -- no missing/duplicated actions; 780/780 incl. `CompletionOutboxTests`.
- **D001-16** (HTTP regression): PASS -- HTTP path unchanged; suite passes.
- **D001-17** (filesystem cleanliness): PASS -- destinations hold payload + transient `.aria2` only between completion and cleanup; no `.torrent` sidecar present in any isolated destination.
- **D001-18** (cache retention): PASS -- cache not deleted on completion; sibling descriptor retained for supported recovery/redownload.

## 7. Builds, suites, regressions

- `dotnet build -c Release`: **0 errors / 0 warnings**.
- Full suite: **780/780** (58-59 s) -- includes ALL prior suites + 7 new descriptor tests. No flaky reruns observed.

## 8. Isolation and repository safety

- All app-level verification ran **inside disposable isolated profiles** created for this task: `b8ba90218a82394a34eb60cea45e9b30` (magnet A), `0797509abf961831e9e1dd2d5004f7b2` (direct .torrent B), `b37d455318639a8f299f9eb33568344f` (seeding C) -- dedicated sentinel/downloads/journal/cache roots.
- No test touched `%LOCALAPPDATA%\Gannet`, the user's real Downloads, production registry, autostart, or any live fixture directory in use. Stray test `_ = sed` artefacts: none committed; evidence moved under `task-011-evidence\`.
- Production fleet remains **11/13** vs pristine backup (`settings.json` + `store-audit.log` differ for R-01 external reasons; no data lost; not restored).
- **No git commits made.** Installer not rebuilt. AT-01..AT-14 not started.

## 9. Security review (see also S-002 closed in SECURITY-REGISTER.md)

- Path traversal/absolute/reserved/case-insensitive collision: unchanged (preflighted per target before aria2 job).
- Pre-existing unmanaged file at destination: preflighted; multi-file root folder pre-creation removed.
- Uploaded-metadata sidecar: eliminated; upload bytes remain in-memory/sibling, never written beside payload.
- Session-confusion: sibling descriptor verified against row infohash before use; mismatch refused.
- Restore correctness: seeding re-add carries `--check-integrity=true` so pieces are re-verified without re-download; partial resume respects `.aria2`.
- Residual: `.aria2` control file remains visible in completed-resumed dirs (65 bytes) -- **D-001-adjacent but out of scope**, recorded honestly; filesystem cleanliness checked at both completion and post-restore stages.
- 256-bit key/pass: fixture HTTP server served fixture descriptors read-only on `127.0.0.1:41801` stopped before report (process killed; PID observed).

## 10. Remaining risks / what is not claimed

- R-01 unchanged (external Gannet PIDs 31104/35672/17440 rewrote live settings.json/store-audit.log at 13:48-13:50; unprivileged shell-service attribution unavailable; no user data lost; not restored).
- `.aria2` artifacts under payload dirs (65 B) exist until aria2 finishes the job; expected aria2 behavior; documented, untracked.
- Mid-download kill restores on next Resume (Ask user-gated UI affordance stays); this is intentional: autoresume across an engine kill is not guaranteed and was never silently performed before.
- AT-01..AT-14 acceptance campaign not run; deployment nowhere executed.

## 11. What is asked of you

1. **Review TASK 0.11 and its evidence** (this file; `DEFECT-REGISTER.md` (D-001), `SECURITY-REGISTER.md` (S-002), `ROADMAP.md`, `README.md`, `TEST-RESULTS.md`, `TEST-ISOLATION.md`, `REQUIREMENTS-TRACEABILITY.md`, `RELEASE-CHECKLIST.md`).
2. **Authorize TASK 0.12** (or AT-01..AT-14 acceptance; R-01 handling unchanged; S-005 private-torrent E2E verification remains the outstanding Medium release blocker).
3. Note: nothing committed; installer not rebuilt; AT-01..AT-14 not started; no git operations; no prod profile/registry writes.
