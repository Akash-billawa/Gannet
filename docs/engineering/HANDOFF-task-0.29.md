# HANDOFF — TASK 0.29: AT-01 Reset Clarification + AT-06 Duplicate Management Acceptance

Date: 2026-11-14 — Executor: OpenCode — Status: complete; control returned to ChatGPT. **Reviewer decision (2026-11-14): AT-06 — FAIL; not accepted for v1; release remains NO-GO. RELEASE-CHECKLIST / TEST-RESULTS updated to match.**

Restrictions honored: **no source files changed.** No installer rebuild. No Git operations. No production-profile modification. Working tree preserved (102 pre-existing entries; only docs/evidence added). Both audit instances used `--test-mode --test-profile` with the argvector verified at every launch (`87e77222a0406a0b90cdd41c37e95ee3`, harness `gannet-task-0.29-at06`; plus `62216748b8dbf57494a0fc0abd277734` and `7af7af8f099b34229453b80f0d31c1e6` for PHASE 1 sanity).

## Delivered

- **PHASE 1 — AT-01 individual Reset clarification.** The spec (original PDF page 4, rule 10) requires per-setting/section resets + page-scoped "Restore defaults". Live UIA enumeration of the Torrents pane (59 interactive elements) confirms **exactly one reset affordance exists**: page-scoped `TorrentResetBtn` "Restore torrent defaults" (`OnTorrentReset`). **No per-setting, no per-section Reset.** `OnTorrentReset` resets the dialog working copy to a fresh `TorrentSettings()`; persistence happens only on Save. Ordered option map returns to the golden baseline (golden facts 4/4 pass; Restore-then-Save round-trip previously verified persists `SeedGoal=0`). **Individual Reset = FAIL (not implemented)** — disposition recorded; no source change made. Restore-defaults leg remains **PASS**.
- **PHASE 2/3 — AT-06 duplicate management acceptance.** Exact AT-06 text reproduced verbatim (PDF page 22). Live with public fixture `gannet-test-single` (tracked to `127.0.0.1:18999`): one row walked **Queued → Running → Paused → Completed**; duplicate adds blocked in all four states; message always `Duplicate torrent: … (<State>). Gannet will not create a second payload.`; Start/Add Later disabled (UIA `IsEnabled=false`); **no second job** in any rejected leg (persisted rows stayed 1, engine/pid files consistent). **Restart persistence**: rows survived an unplanned app exit and relaunch; post-restart duplicate add blocked identically (screenshot `AT06-TEST-F-after-restart-completed.png`). Payload SHA-256 `E0749AC908CDEB9A6CFB870DF47981342A518B2AADD82042584E0156190211F7` == fixture.
- **Action surface (spec Pass criteria):** Open folder — **PASS**. Download again — **FAIL** (`Redownload`, completed-row menu, breaks: job GID `1369818f15af9766` ends `error`; row persisted Error; payload left intact → **D-033 filed**). Add trackers — **NOT IMPLEMENTED** in v1 anywhere. Benign Failed-row leg — **NOT TESTED** (blocked earlier by member-name preflight; that ordering masks the duplicate diagnostic → **D-034 filed**).
- **PHASE 4/6**: D-024 duplicate diagnostics re-verified (reason visible; Start cannot bypass; existing status presented; actions consistent; no stale dialog state across restart; no unintended engine submission). Suite **863/863**; focused regressions **38/38**; Release build **0 errors**; production **17/17 byte-identical**; canaries **NONE**; fixture infohashes **NONE** in production.

## Results per criterion (PASS/FAIL/NOT TESTED)

- TEST A Queued — PASS. TEST B Active/Running — PASS (no-peers 0% vector). TEST C Paused — PASS. TEST D Completed — PASS. TEST E Failed — NOT TESTED (benign-member failed row unattainable without source changes; shadowing documented). TEST F Restart persistence — PASS (Completed + Error rows survived). TEST G Open folder — PASS. TEST H Add trackers — NOT IMPLEMENTED. TEST I Download again — FAIL (D-033).
- AT-01 individual Reset — FAIL (not implemented). AT-06 composite — **FAIL** (spec's Pass bar requires the documented actions; surface fails).

## Evidence

`docs/engineering/evidence/task-0.29-2026-11-14/`: EVIDENCE.md + PNGs (`AT06-TEST-A/B/C/D`, `AT06-TEST-E-*` (4), `AT06-TEST-F-after-restart-completed.png`, `AT06-TEST-HI-row-menu.png`, `AT06-TEST-I-redownload-error.png`, `AT01-TORRENTS-BOTTOM-ONLY-RESTORE.png`). Disposable profiles kept outside the repo. 13 files.

## Incidents / honesty notes

1. **Unplanned app exit**: the audited test instance (pid 36840) disappeared from the desktop at ~14:41 local with no WER dump, engine gone cleanly, stores intact. The machine was concurrently hosting a `misterdownloadmanager` app this task does not own. Attribution impossible; profile preserved; instance relaunched (pid 21680) and used for the restart-persistence legs; closed cleanly on completion. The persistence verification therefore ran across an unplanned, not planned, restart — stronger for AT-06, noted honestly.
2. **File Explorer window** spawned by TEST G (parent `Other - File Explorer` pointing at the destination folder) could not be closed via DeskPet (approval-timeout, no further confirmation); left open by design, not by mistake.
3. **A mid-audit mistake** editing the private fixture's FileInfoDialog (filename field accidentally pasted into URL field in one earlier attempt) was self-inflicted, recovered by re-opening the dialog; no external state affected.
4. **Private tracker passkey mismatch**: the first private-leg probe stalled because the loopback auth tracker was started without `SYNTHETIC-PASSKEY-D030-query-test`; fixed by restarting the tracker with the fixture's passkey; the public seeder also needed a restart (it had died). Neither touches production.
5. The `%LOCALAPPDATA%\Gannet` store was never written by this task (prod aria2 pids untouched: 21064/28728/23384; production downloads.json/settings.json untouched with their 11:00–11:01 mtimes noted at TASK 0.28).

## Open items (for ChatGPT disposition)

- **D-033** — Redownload broken on a completed magnet row (explicit deliberate re-download; job ends `error`; row persisted Error; payload intact).
- **D-034** — member-name FileSystem preflight masks the duplicate diagnostic in the magnet dialog (ordering).
- **D-011** — duplicate UI actions gap: Open folder works; Add trackers absent; Download again broken (D-033).
- AT-06's Failed leg with a benign member fixture; AT-06 disposition (PARTIAL vs FAIL).
- AT-01 individual Reset = NOT IMPLEMENTED (feature gap; would need explicit authorization to add per-setting/per-section resets).
- **D-031 outstanding lifecycle debt (unchanged)**: (1) real onDownloadComplete after seed-time expiry; (2) genuine multi-file full-swarm verification; (3) live completion-outbox consumer integration; (4) remaining AT campaign legs (AT-07/AT-10/AT-12/AT-13/AT-14 PARTIAL; AT-11 BLOCKED). D-031 debt must not disappear from the release checklist.
- v1 release decision: **NOT GO** (no AT fully passed; D-033 blocks AT-06's Pass bar).

Control returned to ChatGPT.
