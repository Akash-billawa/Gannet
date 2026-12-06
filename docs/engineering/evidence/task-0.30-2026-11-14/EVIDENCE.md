# TASK 0.30 — D-033 Redownload failure + D-034 duplicate diagnostic ordering (2026-11-14)

Date: 2026-11-14 — Executor: OpenCode — Status: complete; control returned to ChatGPT.

Restrictions honored: **no changes outside the authorized D-033/D-034 scope**; no installer rebuild; no Git operations; no production-profile modification; all audit instances launched with `--test-mode --test-profile` (argvector verified at every launch); working tree preserved (102 pre-existing entries; only docs/evidence added and in-scope source files modified). D-024/D-025/D-026/D-031/D-032 fixes untouched.

Disposable profiles used:
- `ebeb2b9407ea0e924e90a51e0ddea6d8` (harness `gannet-task-0.30-d033`) — D-033 reproduction + reproduction evidence.
- `244bee7eccddfa7d42e9fddc5c94ff04` (harness `gannet-task-0.30-d033-verify`) — all verification legs A–D.

Loopback fixtures only (tracker 127.0.0.1:18999 + HTTP fixture 18908 + private auth tracker 18904; fixtures `gannet-test-single.torrent` a9615fdcb8…, `gannet-d024-contxt.torrent` e5e8402e…, payload-src gannet-payload-large.bin).

---

## D-033 — Completed torrent Redownload failure

### Symptom
On a completed row, the row menu action **Redownload** (explicit deliberate re-download, template-A action added for completed rows) ended the new engine job in aria2 status `error`; Gannet persisted the row as Error with message "Torrent job ended with status 'error' (GID …)". Payload left intact (SHA-256 unchanged). Observed in restore/restart conditions (the process ran, then closed gracefully at 14:41 on 2026-11-14 and relaunched) — after every relaunch the row reliably ends Error.

### Root cause (two compound defects)

1. **Magnet payload jobs submit `allow-overwrite=false`.** Fresh `.torrent`-payload jobs carry `allowOverwrite` (consumed from `row.ForceOverwrite`) in the direct path; the magnet path (`RunMagnetRowAsync` → `RunSharedTorrentJobAsync`) never passed it (default false). After a restart, the reused-restored-job path reports status empty (the fresh engine has no in-memory record of the completed job), so the job is re-submitted cold with the same map — including `allow-overwrite=false` and `select-file=1, index-out=1=gannet-payload-large.bin`. aria2 refuses to write over the existing file → `errorCode 13` → status `error` → row Error.
2. **Deliberate re-download silently adopted the existing payload instead of re-fetching.** `RedownloadRow` resets journal/cycle/ForceOverwrite but NOT the payload-completion facts (`PayloadCompleteAtUtc`/`SeedingActive`). On the next dispatch `ResetTorrentLifecycleFacts` clears `PayloadCompleteAtUtc`, so the submission itself is honest, but the reuse leg `TryReuseRestoredJobAsync` short-circuits FIRST: on the in-memory engine the completed job still exists, `tellStatus` says `complete`, the on-disk file verifies, and the row is silently re-marked Completed with a fresh stamp — **no re-fetch ever happened**. So Redownload meant "nothing" in-session and "broken" across restart.

### Fix (D-033-scoped only)

1. `DownloadManager.RunMagnetRowAsync`: reads `row.ForceOverwrite` into `allowOverwrite` **before** the dispatch (consume via the flag, so semantics mirror the `.torrent` path), passes it to `RunSharedTorrentJobAsync(..., allowOverwrite)` → map carries `allow-overwrite=true` for a deliberate re-download; aria2 replaces the payload file, the job completes, `ApplyTorrentPayloadFinal` re-stamps `PayloadCompleteAtUtc`.
2. `DownloadManager.TryReuseRestoredJobAsync`: if `row.NeedsFreshProbe` (Set by `RedownloadRow`), return false — never adopt a stale completed job for a deliberate re-download; always re-fetch on a fresh engine. (Ordinary restore/resume flows keep `NeedsFreshProbe=false` → the reuse path is unchanged.)
3. Diagnostics (no behavior change otherwise): both status-`'error'`/`'removed'` termination sites now persist aria2's own `errorCode`/`errorMessage` from the engine's `tellStatus` response via new `DescribeAria2JobError()`, e.g. `Torrent job ended with status 'error' (GID xx) (errorCode 13: …)` — the previously swallowed engine reason is now reported to the operator.
4. Note: the `.torrent` fresh-submission path already consumed `ForceOverwrite` correctly; untouched.

### Live verification (disposable profile `244bee7eccddfa7d42e9fddc5c94ff04`, fixture `gannet-test-single`, 636,400 B payload)

- **Leg A — same-session deliberate re-download (fixed):** Completed row → menu **Redownload** → engine job re-fetched the payload (peaked at 0%, progress popover opened, completed in seconds); payload re-written (mtime 16:17→16:18); SHA-256 **E0749AC908CDEB9A6CFB870DF47981342A518B2AADD82042584E0156190211F7** == fixture; row ended Completed with a FRESH `PayloadCompleteAtUtc` (10:48:23).
- **Leg B — restored-session deliberate re-download (the originally reported leg):** Completed row → graceful close → relaunch → menu **Redownload** → engine job re-fetched; payload re-written (mtime 16:21:20); SHA-256 == fixture; row ended **Completed** with a fresh `PayloadCompleteAtUtc` (10:51:22). **PASS** (was State=5/Error before the fix; reproduced on profile `ebeb2b9407ea…` with the same binary path post-fix).
- **Engine payload evidence:** new GIDs (`bd1711fa6d2f126f` leg B, `6c252d8420ec8984` leg A) submitted and completed; no `error` state reached; persisted store consistent; zero attempts touched production data.
- Both legs used the public loopback fixture only.

## D-034 — Duplicate diagnostic ordering + Error-state duplicate protection

### Symptom

In the magnet dialog, the member-name FileSystem preflight (`CON.txt` reserved) ran before the duplicate-infohash check, so the operator saw the reserved-name reason instead of the persisted duplicate's name and status — the spec's Pass criterion ("shows the existing row and its status") was not met in that branch. Additionally, the manager-side duplicate guard excluded `Error` rows from the duplicate outcome on the direct `.torrent` path, so an Error twin was re-submitted (and re-failed) as a fresh job rather than refused with a truthful duplicate diagnostic.

### Root cause

Ordering: `FileInfoDialog.MagnetPreflightError()` and the two `DownloadManager` sites both placed `TorrentPreflight.CheckFileSystem` ahead of `PreflightTorrentDuplicate`. Exclusion: `PreflightTorrentDuplicate` excluded `Cancelled` **and `Error`** — the opposite of what "Error-state duplicate protection" requires.

### Fix (D-034-scoped only)

1. `FileInfoDialog.MagnetPreflightError()`: duplicate evaluation moved **before** the `CheckFileSystem` call (the selection/save-dir/file-name gates stay in front); the message is byte-identical to before (`Duplicate torrent: <name> is already in the list (<State>). Gannet will not create a second payload.`).
2. `DownloadManager.PreflightTorrentDuplicate()`: excludes only `Cancelled` now (Error twins are refused with the truthful `(Error)` diagnostic, same as magnet legs).
3. `DownloadManager` both `RunSharedTorrentJobAsync` + direct `.torrent` sites: same reorder as site (1) — duplicate checked before `CheckFileSystem`.
4. Restore/`.aria2` re-add semantics unchanged; `Cancelled` rows still re-add.

### Live verification

- **Magnet leg vs Error twin (profile `244bee7e…`, reserved-name private fixture `e5e8402e…`, row persisted State=5 with its reserved-name diagnostic):** after re-adding the matching magnet, the dialog shows **"Duplicate torrent: CON.txt is already in the list (Error). Gannet will not create a second payload."** on the summary line AND inline; Start / Add Later disabled (UIA `IsEnabled=false`); the previous reserved-name reason is no longer surfaced.
- **Direct `.torrent` leg vs Error twin:** re-adding `http://127.0.0.1:18908/gannet-d024-contxt.torrent` creates a row terminated **Error** with **"Duplicate torrent: the same infohash is already in the list as 'CON.txt' (Error)."** (was: the reserved-name diagnostic).
- **No accidental second job in any new-submission leg.** Persisted row count stayed at exactly the operator-created rows (3 after the two re-add attempts + 1 unchanged completed row; all screenshots/pairs kept).
- Regression-adjacent behavior checks (queued/active/paused/completed duplicate blocking, D-024 diagnostics) unchanged — the magnet dialog blocks `Duplicate torrent … (Queued|Running|Paused|Completed|Error)` as before, with the same summary/tooltip/inline-hint surfaces.

## PHASE 6 — Regression and integrity

- Release build: **0 errors**, 0 warnings (final binary).
- Full suite: **863/863** (net8.0 Release).
- Focused regressions (D-026 recovery / D-031 control markers + decision policy / D-032 artifact reuse / golden maps / completion outbox): **38/38** PASS.
- Production integrity: **17/17 tracked files byte-identical** to the pinned task023 baseline; sentinel scan **NONE**; test-fixture infohashes **NONE** in production; both test instances closed cleanly this session; no production aria2 pids touched (21064/28728/23384); no production file written by this task.
- Working tree: **102 pre-existing entries preserved** (no cleans/resets); in-scope source edits only.
- No Git operations. No installer rebuild. Production profile untouched.

## Honest notes & non-goals

- **Direct `.torrent` twin after the earliest member-name refusal:** the duplicate reason is now shown before the member-name check; for a wholly benign `.torrent` the duplicate behavior is unchanged.
- The `payloadComplete` check-integrity branch of the payload path is untouched (a completed row that Rapid-Start re-submits an honest fresh payload without the file-existence test is out of scope).
- D-034 is D-033's sibling, not a general refactor: no changes to AT-06 legs, no redesign of recovery, no duplicate-dialog redesign.
- **No unit tests added** — Shell (`DownloadManager` / `FileInfoDialog`) is not referenced by the Core test project in this repo; regression evidence is the live battery above, plus the 863-test suite unchanged from before the fix. Flagged for ChatGPT: if Shell-side unit coverage becomes a requirement, that is a build-structure decision, not this task's.
- Engine child diagnostics are now persisted end-to-end; if the engine refuses a job at submission time (e.g. descriptor problems), the row's error names it — the previously swallowed `errorCode 13` class is now visible to support.

## D-031 outstanding lifecycle debt (NOT concluded by this task; unchanged)

1. Real onDownloadComplete after seed-time expiry — NOT EXERCISED.
2. Genuine multi-file full-swarm verification — NOT EXERCISED (out of scope; AT-02 territory).
3. Live completion-outbox consumer integration — NOT EXERCISED.
4. Remaining AT campaign legs (AT-07, AT-10, AT-12, AT-13, AT-14; AT-11 BLOCKED; AT-06 re-verification authorized as step 2 of ChatGPT's sequence) — unchanged.

## FINAL QUESTION TO CHATGPT

AT-06's step 2 (complete re-verification) is the obvious next task once you authorize it — the action surface now works end-to-end (Redownload re-fetches in both session paths; duplicates identified in all five states; no accidental second job). D-033/D-034 are closed from the implementation/verification side; both await your review, then AT-06 re-verification.

Control returned to ChatGPT.
