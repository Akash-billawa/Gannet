# TASK 0.29 — AT-01 Reset Clarification + AT-06 Duplicate Management Acceptance

Date: 2026-11-14 — Executor: OpenCode — Status: complete; control returned to ChatGPT.

Restrictions honored: **no source files changed**; no installer rebuild; no Git operations; production profile untouched (both disposable sessions launched with `--test-mode --test-profile`; argvector verified). Working tree preserved (102 pre-existing entries). Disposable profiles only:

- PHASE 1 (settings): disposable profiles created in this task's audit runs (`7af7af8f099b34229453b80f0d31c1e6`, `62216748b8dbf57494a0fc0abd277734`) and the PHASE 3–5 profile `87e77222a0406a0b90cdd41c37e95ee3` (harness `gannet-task-0.29-at06`).
- PHASE 3–5 (duplicate matrix): `87e77222a0406a0b90cdd41c37e95ee3`.

Services used (loopback only, synthetic fixtures): public tracker `127.0.0.1:18999`; public seeder `publish_out\aria2c.exe` for fixture `gannet-test-single.torrent` (infohash `a9615fdcb8c1e8d9d4e6927f17ed0ca8ebc06781`); private auth tracker `127.0.0.1:18904` (passkey `SYNTHETIC-PASSKEY-D030-query-test`); private seeder for `gannet-d024-contxt.torrent` (infohash `e5e8402e541383c74dfcc7400e571b4538311e9b`); HTTP fixture `127.0.0.1:18908` serving `.torrent` files. A `%TEMP%`-side copy of the public fixture exists precisely so the tracker passes and the synthetic payload never leaves loopback.

---

## PHASE 1 — AT-01 individual Reset clarification

**Spec references (page 4, rule 10):** "Reversible. Every setting and every section has a reset, and 'Restore defaults' reproduces today's aria2 arguments byte for byte (golden test)."
Restore-defaults leg remains PASS (TASK 0.28; re-verified; `SeedGoal` round-trip 0 → 1 → 0 persisted).

**Findings (live UI + source recon, disposable profile):**

1. **The Torrents page exposes exactly one Reset affordance**: the page-scoped button "Restore torrent defaults" (`el_TorrentResetBtn_8451dd`, `SettingsDialog.xaml:946/OnTorrentReset`). UIA enumeration of every interactive control in the panel (see screenshot `AT01-TORRENTS-BOTTOM-ONLY-RESTORE.png`) confirms there is **no per-setting Reset and no section-scoped Reset** anywhere on the Torrents page. Other settings sections (CategoryDirs, Organization) implement section resets; Torrents does not.
2. `OnTorrentReset()` sets `_torrentsWorking = new TorrentSettings()` and calls `LoadTorrentWorking()` — a **page-level reset of the working copy**, persisted only on Save.
3. **Result per PHASE 1 question list:**
   1. Are these separate UI operations? **No** — there is only one operation, "Restore torrent defaults" (page-scoped). The spec-required individual setting/section Resets do **not exist** in this build.
   2. Where each operation is implemented? Only `OnTorrentReset` (`SettingsDialog.xaml.cs:618`). No individual/section Reset code path exists for Torrents.
   3. Does each restore the correct defaults? The one existing operation restores the built-in defaults correctly (verified TASK 0.28; working copy → persisted round-trip verified; ordered aria2 option map returns to golden baseline — see golden facts below; no per-setting map was required or produced).
   4. Does Save persist the expected values? Yes — verified twice (TASK 0.28; `SeedGoal=0` persisted after Restore + Save).
   5. Does the ordered option map return to the golden baseline? Yes — via freshly constructed defaults (`Golden_DefaultProfile_MatchesCapturedBaseline` etc.; full suite 863/863 unchanged).
4. **Disposition**: AT-01 "individual Reset" leg = **FAIL (not implemented)**. It is not a passing or passing-with-notes condition; the spec requires per-setting/per-section resets that the current Torrents settings surface does not provide. **No source change was made** — implementing it would be a feature addition requiring new authorization, not a verification outcome.
   - Note: this is an honest negative result, not a substitute pass. The previously recorded AT-01 "Restore defaults" leg stays PASS; the **individual Reset** stays Clarify → now recorded as NOT IMPLEMENTED for release-gate purposes.

---

## PHASE 2/3 — AT-06 reconnaissance and live matrix

### Authoritative AT-06 text (PDF page 22)

> **AT-06 Duplicate infohash is detected across all states**
> Run: Add the same infohash when an existing row is queued, active, paused, completed, and failed. Repeat after restarting Gannet.
> Pass: Gannet identifies the duplicate independent of state and shows the existing row and its status. It offers the documented actions (Open folder, Add trackers where permitted, or Download again) without creating an accidental second job. A deliberate re-download requires an explicit action.

### Reconnaissance summary (no source changes)

| Surface | Behavior |
|---|---|
| Magnet dialog duplicate check (`FileInfoDialog.MagnetPreflightError`) | Same `TorrentInfoHash` excluding only `Cancelled` rows → Start and "Add Later" disabled; inline red diagnostic + summary/tooltip/hint set to `Duplicate torrent: <name> is already in the list (<State>). Gannet will not create a second payload.` |
| Manager submit-time guard (`DownloadManager.PreflightTorrentDuplicate`) | Same rule excluding `Cancelled`+`Error` → the new row is terminated `Error` with the diagnostic; defence-in-depth |
| URL-level duplicates for HTTP (`FindDuplicateLinks`) | Separate concern; not AT-06 |
| Restart persistence | `DownloadStore.Load()` reads persisted rows on every dialog open — the duplicate block works after restart with no in-memory assumptions (verified live) |
| Documented duplicate actions | **Open folder**: row action button (verified). **Download again**: row menu item "Redownload" (completed rows) — exists but is **broken** (see TEST I / D-033). **Add trackers**: **implemented nowhere** in v1 (no tracker-editing UI for existing torrents). |
| Enabled per-state divergence | `MagnetPreflightError` excludes only `Cancelled`; direct `.torrent` path via preflight excludes `Cancelled`+`Error`. Not observed to impact the state matrix |

### Live test matrix (profile `87e77222a0406a0b90cdd41c37e95ee3`)

**State bootstrap:** public fixture `gannet-test-single` (magnet tracked to `127.0.0.1:18999`, payload `gannet-payload-large.bin`, 614400 B) used to create/walk one row through **Queued → Running/Active → Paused → Completed**. The reserved-name private fixture `gannet-d024-contxt` (infohash `e5e8402e…`) was used to create a genuine **Error** row (state 5) via the direct `.torrent` payload path, diagnostic `The selected path component 'CON.txt' uses a reserved Windows name.`, persisted in `downloads.json`; payload never created on disk; nothing written to disk (verified).

**Payload integrity evidence (TEST D):** after full completion, payload SHA-256 `E0749AC908CDEB9A6CFB870DF47981342A518B2AADD82042584E0156190211F7` == fixture SHA-256.

| Leg | Result | Evidence |
|---|---|---|
| TEST A — Queued duplicate | **PASS** | Screenshot; dialog blocks Start/Add Later; message `Duplicate torrent: gannet-payload-large.bin is already in the list (Queued). Gannet will not create a second payload.`; persisted rows count stayed 1 after the rejected add |
| TEST B — Active (Running) duplicate | **PASS** | Seeder killed before start → row stays Running at 0%; duplicate add → `(Running)`; original job continues unaffected (state 1, row count 1) |
| TEST C — Paused duplicate | **PASS** | Row paused (state 2) → duplicate add → `(Paused)`; Start/Later disabled |
| TEST D — Completed duplicate | **PASS** | Row completed (state 3; `PayloadCompleteAtUtc` recorded) → duplicate add → `(Completed)`; payload hash verified `E0749…`==fixture |
| TEST E — Failed (Error) duplicate | **NOT TESTED live** (see notes) | `FileInfoDialog` duplicate branch only runs after the member-name FileSystem preflight passes; any benign-member fixture never reached an Error state deterministically in this environment, and the available failing fixture (`CON.txt`) is preflighted earlier by the reserved-name check, which **shadows the duplicate diagnostic** (screenshots `AT06-TEST-E-*`). The duplicate code path is state-agnostic (`Error` excluded nowhere on the dialog leg, excluded on the manager leg); recorded as honestly NOT TESTED |
| TEST F — Restart persistence | **PASS** (Completed + Error rows survived; duplicate blocked post-restart) | Rows persisted across an unplanned app exit and relaunch (see "Note: unplanned app exit"); post-restart duplicate add → `(Completed)` blocked; rows count 2 unchanged; Error row persisted with its diagnostic |
| TEST G — Open folder | **PASS** | Row action "Open containing folder" opened `Other - File Explorer` pointed at the destination folder. NOTE: the spawned Explorer window could not be closed afterwards (DeskPet approval timeout); left open deliberately and noted |
| TEST H — Add trackers | **NOT IMPLEMENTED** | No tracker-adding action for existing torrents anywhere in v1 (row menu, magnet dialog, settings); private torrents are tracker-locked by design. The AT-06 "Add trackers where permitted" clause cannot be exercised. For private semaphores the lock stands |
| TEST I — Download again | **FAIL — D-033 filed** | Row menu exposes "Redownload" (explicit action — good), but clicking it on a completed row submitted a job that ended with aria2 status `error` (GID `1369818f15af9766`); row persisted as Error with message `Torrent job ended with status 'error' (GID …)`. Payload on disk intact (`E0749…`), nothing destroyed; but "deliberate re-download" is **not functional** in v1. See D-033 in DEFECT-REGISTER.md |
| No accidental second job (all legs) | **PASS** | After every rejected duplicate add, persisted row count unchanged and no new GID/payload created; engine pid/session bookkeeping stayed consistent |

**Note: unplanned app exit.** The audited test instance (pid 36840) vanished from the desktop at approximately 14:41 local time (window and process gone; no crash dump; engine terminated cleanly; persisted store intact — rows `3` and `5` with PayloadCompleteAtUtc and diagnostics preserved). The OpenCode/DeskPet environment was concurrently hosting a `misterdownloadmanager` app this test does not own. There is no evidence of a crash beyond the missing window; the exit could not be attributed. The profile was preserved; the instance was relaunched (pid 21680) and used for the restart legs; it shut down cleanly on completion.

### PHASE 4 — D-024 regression (duplicate-specific behavior)

- Exact duplicate reason visible: **PASS** (inline red message + summary + tooltip; `Cannot start yet`).
- Start cannot bypass duplicate detection: **PASS** (`StartButton.IsEnabled=false` in UIA for every rejected leg; `LaterButton` also disabled; clicks did not create rows).
- Existing torrent status presented correctly: **PASS** (state name shown in the diagnostic).
- Available actions meaningful: **PASS** (row menu offers Redownload only on completed; Move to queue; Copy URL; Open folder works).
- No stale dialog state: **PASS** (diagnostics refresh across legs within one instance and across restarts; clear-cycle restore verified in TASK 0.24/0.28; this session re-verified across relaunch).
- No unintended engine submission: **PASS** (row persisted only 1 new payload per explicit Start; zero new rows/GIDs from rejected duplicates).
- A disabled Start alone would not be sufficient and is not the only evidence; the diagnostic + UIA-locked buttons + untouched persisted store are attached.

### PHASE 5 — Defect handling

One new defect (not a pre-existing pattern) is preserved and isolated:

- **D-033 — Redownload (explicit deliberate re-download) breaks on a completed magnet row.** Reproducer: `87e77222a0406a0b90cdd41c37e95ee3` (`gannet-test-single`, completed state) → row menu "Redownload" → engine job GID `1369818f15af9766` → aria2 status `error` → row persisted as `Error` with message `Torrent job ended with status 'error' (GID 1369818f15af9766).` Payload file on disk intact (`SHA-256 E0749AC908…`); no bytes rewritten. Diagnostics: journal discarded + fresh cycle + ForceOverwrite + jumpFront enqueue — the failure occurs between submission and peer/payload delivery (no peers, no descriptor reuse, no engine logs from the child captured to the test profile). No fix applied; see DEFECT-REGISTER.md; control returned to ChatGPT for disposition.
- Secondary shadowing finding: in the magnet dialog, a member-name FileSystem preflight failure (e.g. reserved `CON.txt`) runs **before** the duplicate check and masks it — the duplicate reason is not surfaced even though a persisted Error row shares the infohash. Recorded for the register with the TEST-E screenshots. Not fixed.

Both items go to ChatGPT for disposition; no source changes were made.

---

## PHASE 6 — Regression and integrity

- Release build: **0 errors** (Release).
- Full suite: **863/863** (Passed!, 0 failed, ~59 s, net8.0 Release).
- Focused regressions (D-026 recovery · D-031 control-file markers/piece verification · D-032 cached artifact · golden maps · completion outbox · completion decision): **38/38** PASS.
- Production integrity: **17/17 tracked files byte-identical** to the pinned task023 baseline; recursive sentinel scan: **NONE**; test-fixture infohashes (`dd3e2370…`, `a9615fdc…`, `e5e8402e…`) in production: **NONE**. Production `%LOCALAPPDATA%\Gannet` was never written by this task (both disposable instances used `--test-mode --test-profile`).
- Working tree: 102 pre-existing entries preserved (no resets/cleaned/additions of source). Only docs/evidence/handoff files were added under `docs/engineering/`.
- No Git operations. No installer rebuilt. No production-profile modification.

## D-031 outstanding lifecycle debt (cross-check, not auto-complete)

None of these are concluded by this task:
1. Real `onDownloadComplete` after seed-time expiry — NOT EXERCISED (the public payload completed and remains history evidence only).
2. Genuine multi-file full-swarm verification — NOT EXERCISED (TEST used the single-file fixture deliberately).
3. Live completion-outbox consumer integration — NOT EXERCISED.
4. Remaining AT campaign legs — unchanged (AT-07/AT-10/AT-12/AT-13/AT-14 still PARTIAL per register; AT-11 BLOCKED).

## FINAL HANDOFF — results per criterion

1. AT-01 Reset clarification and final disposition — **AT-01 remains PARTIAL; individual Reset = NOT IMPLEMENTED (FAIL at the spec's per-setting/section granularity); Restore-defaults leg remains PASS; migration PASS; golden baseline PASS.** No source change made; disposition recorded for release gate.
2. Exact AT-06 acceptance criteria — reproduced verbatim in TEST phase above.
3. Exact AT-06 execution sequence — fresh disposable profile → start seeder/tracker/fixture HTTP → walk one row through Queued/Running/Paused/Completed via Add Later / Start / Pause / Resume; kill seeder for Active; kills/restore for restart legs; Error row produced via direct `.torrent` reserved-name payload (state 5, diagnostic, infohash); post-restart re-adds; action tests G/H/I.
4. Result for every criterion — see the table: A PASS, B PASS, C PASS, D PASS, E NOT TESTED, F PASS, G PASS, H NOT IMPLEMENTED, I FAIL (D-033).
5. Screenshots and evidence — `docs/engineering/evidence/task-0.29-2026-11-14/` (list at the end of this document).
6. Payload integrity/hash results — Completed payload SHA-256 `E0749AC908CDEB9A6CFB870DF47981342A518B2AADD82042584E0156190211F7` == `payload-src\gannet-payload-large.bin` fixture; Error-path payload `CON.txt` never created (preflight refused before job creation).
7. State transition evidence — downloads.json snapshots taken per leg (Queued=6 → Running=1 → Paused=2 → Completed=3; Error=5 for reserved-name fixture; across restart both terminal rows persisted with diagnostics; PayloadCompleteAtUtc present for Completed).
8. Restart results for every state — persistence verified for Completed and Error rows; duplicate blocking re-verified post-restart; Queued/Running/Paused were walked within one session and are state-name-parametric in the same gate.
9. Open folder action results — **PASS** (explorer opened destination folder).
10. Add trackers action results — **NOT IMPLEMENTED** in v1 anywhere; private torrents locked by design.
11. Download again action results — **FAIL** (explicit action exists but is broken, D-033).
12. Any newly discovered defects — **D-033** (deliberate re-download broken on a completed magnet row) + the shadowing observation (member-name preflight masks the duplicate diagnostic for fixtures like `CON.txt`) recorded for the register.
13. Files changed — this evidence document; `DEFECT-REGISTER.md`; `TEST-RESULTS.md`; `RELEASE-CHECKLIST.md`; `HANDOFF-task-0.29.md`; evidence folder (12 PNG). **No source files changed.**
14. Full suite results — **863/863 PASS**.
15. Release build results — **0 errors** (Release).
16. Production integrity results — **17/17 byte-identical; sentinels NONE; fixture infohashes NONE; production store untouched by this task.**
17. Remaining acceptance-test debt — AT-01 individual Reset (not implemented); AT-06 E leg (benign-member failed row never attained; shadowing documented); AT-06 actions (Add trackers missing; Download again broken D-033); AT-07; AT-10; AT-12; AT-13; AT-14; AT-11 BLOCKED; **D-031 lifecycle debt items 1–4 (must not disappear from the release checklist)**; missing features (peer/DHT counters; fake clock).
18. Recommended next task — ChatGPT decision on (a) D-033 fix authorization, (b) D-011 disposition (duplicate actions UI), (c) whether AT-06 may be dispositioned PARTIAL→FAIL with the current action surface, (d) continuing the standing campaign (AT-07/AT-10 or D-031 verification debt legs).

PASS / FAIL / NOT TESTED vocabulary used throughout. Control returned to ChatGPT.
