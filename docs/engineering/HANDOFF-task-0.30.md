# HANDOFF — TASK 0.30: D-033 Redownload Failure + D-034 Duplicate Diagnostic Ordering

Date: 2026-11-14 — Executor: OpenCode — Status: complete; control returned to ChatGPT.

Restrictions honored: **in-scope source edits only** (`DownloadManager.cs`, `FileInfoDialog.xaml.cs`); no installer rebuild; no Git operations; no production-profile modification; all audit instances launched with `--test-mode --test-profile` (argvector verified). Production untouched (17/17 byte-identical; canaries NONE; fixture infohashes NONE). Production aria2 pids 21064/28728/23384 never touched. Working tree preserved.

## 1. Task ID and disposition

TASK 0.30 — D-033 completed-torrent Redownload failure + D-034 duplicate diagnostic ordering and Error-state duplicate protection. **Both defects root-caused, implemented and live-verified; full suite green; working tree preserved.** Both remain **OPEN** in the register from ChatGPT's perspective until they review (the implementation report is mine to write; the acceptance decision is ChatGPT's).

## 2. Objective and acceptance (implicit criteria of the assigned task)

| Criterion | Result |
|---|---|
| D-033 reproduced on request | PASS (reproduced exactly as reported: graceful close + relaunch → Redownload → job `error`; preserved profile `ebeb2b9407ea…`) |
| D-033 root cause established | PASS (two compound defects; see root-cause section) |
| D-033 fixed without scope creep | PASS (3 narrow edits + diagnostics-only logging addition, none touching D-024/25/26/31/32 paths) |
| D-033 live-verified both session paths | PASS (same-session: re-fetch observed; restored-session: re-fetch observed; payload SHA-256 == fixture twice; rows ended Completed) |
| D-034 duplicate ordering fixed | PASS (all three sites now evaluate duplicate before the member-name FileSystem preflight) |
| D-034 Error twins refused with truthful diagnostic | PASS (magnet leg + direct `.torrent` leg; live UI screenshot saved; persisted rows show exact diagnostic) |
| No unrelated behavior change | PASS (Cancelled re-add retained; queued/active/paused/completed duplicate blocking unchanged; D-024 highlight surfaces unchanged) |
| Suite / build / production integrity | PASS (863/863; 0 errors; 17/17 byte-identical; canaries NONE; fixture-infohash scan NONE) |

## 3. Root cause

**D-033 (compound):**

1. **Magnet payload jobs submitted `allow-overwrite=false`.** The `.torrent` fresh-payload path consumes `row.ForceOverwrite` into `allowOverwrite`; the magnet path never passed it (default false). After an engine restart the restored-reuse branch finds no in-memory job for the persisted GID (`tellStatus` shows nothing), the job is submitted cold with `allow-overwrite=false, auto-file-renaming=false, select-file=1`, and aria2 refuses to write over the existing payload — status `error`, row persisted Error (message previously: "Torrent job ended with status 'error' (GID …)" with no aria2 error detail).
2. **The deliberate re-download short-circuited to adoption.** `RedownloadRow` resets the journal/cycle/ForceOverwrite but not `PayloadCompleteAtUtc`/`SeedingActive`. On re-dispatch, `RunMagnetRowAsync`'s `reattach` gate evaluates those facts; same-session engine memory still holds the completed job so `TryReuseRestoredJobAsync` returned `complete`, the on-disk file verified, and the row was silently re-marked Completed with a fresh stamp — no re-fetch at all. So Redownload meant "nothing" in-session and "broken" across restart.

**D-034:** member-name `CheckFileSystem` ran before `PreflightTorrentDuplicate` in all three submission paths (magnet dialog; `RunSharedTorrentJobAsync`; direct `.torrent` fresh-start path), and the duplicate guard excluded `Error` twins, so the operator never saw the duplicate's name/status in that branch and Error twins were re-submitted as fresh jobs.

## 4. Implementation details

- `src/Gannet.Shell/DownloadManager.cs`
  - `RunMagnetRowAsync`: `var allowOverwrite = row.ForceOverwrite; if (allowOverwrite) row.ForceOverwrite = false;` → passes `allowOverwrite` into `RunSharedTorrentJobAsync`.
  - `TryReuseRestoredJobAsync`: `if (row.NeedsFreshProbe) return false;` — deliberate re-download never adopts the stale completed job; ordinary restore/resume paths unchanged.
  - `DescribeAria2JobError(JsonNode statusNode)` (new static): extracts aria2 `errorCode`/`errorMessage`; both status-`'error'`/`'removed'` termination sites now persist `$"Torrent job ended with status '{status}' (GID {gid}){detail}."`
  - `RunSharedTorrentJobAsync` and the direct `.torrent` site: duplicate (`PreflightTorrentDuplicate`) evaluated **before** `CheckFileSystem`.
  - `PreflightTorrentDuplicate`: `State is not Cancelled` (Error twins count as duplicates).
- `src/Gannet.Shell/FileInfoDialog.xaml.cs`
  - `MagnetPreflightError()`: duplicate infohash check evaluated **before** `CheckFileSystem`; selection/save-dir/file-name gates stay ahead; message unchanged.

## 5. Exact source files changed

`src/Gannet.Shell/DownloadManager.cs`, `src/Gannet.Shell/FileInfoDialog.xaml.cs` (+ engineering docs/evidence/handoff as listed).

## 6. Tests added

**None.** Shell (`DownloadManager` / `FileInfoDialog`) is not referenced by `Gannet.Core.Tests`; regression evidence is the live battery + the unchanged 863-test suite. Flagged to ChatGPT as a build-structure decision, not something this task expanded into.

## 7. Live verification evidence

- Leg A (same-session): Redownload → progress popover → completed in seconds; fresh `PayloadCompleteAtUtc` 10:48:23; payload SHA-256 == fixture.
- Leg B (restored-session; the reported failing condition): graceful close → relaunch → Redownload → re-fetch → Completed; fresh `PayloadCompleteAtUtc` 10:51:22; payload SHA-256 == fixture.
- Leg D (D-034): magnet vs Error twin → **"Duplicate torrent: CON.txt is already in the list (Error). Gannet will not create a second payload."** summary + inline hint; Start/Later disabled (screenshot `D034-magnet-error-twin-diagnostic.png`); direct `.torrent` twin → row persists Error with "Duplicate torrent: the same infohash is already in the list as 'CON.txt' (Error)."; re-add attempts created zero payload bytes and nothing unrelated to the operator's deliberate actions.
- Profiles `ebeb2b9407ea0e924e90a51e0ddea6d8` (pre-fix repro evidence) and `244bee7eccddfa7d42e9fddc5c94ff04` (all verification).

## 8. PASS / FAIL / NOT TESTED for every criterion — see section 2 table.

## 9. Full test-suite results

863/863 passed, 0 failed, 0 skipped (~59 s), net8.0 Release.

## 10. Release build results

0 errors, 0 warnings (Release).

## 11. Production integrity results

17/17 tracked files byte-identical to the task023 pinned baseline; recursive sentinel scan NONE; fixture infohashes NONE in production; both audit instances closed cleanly before the build lock expired; no production file written by this task (production `downloads.json`/`settings.json` retain their 11:00–11:01 user/app mtimes as recorded).

## 12. Regressions and risks

- Behavior change for a deliberate re-download: it now genuinely re-downloads (payload bytes are re-written). This matches the menu's documented purpose ("Redownload from scratch … rewrites the target file completely"). Disclosed for ChatGPT review in both legs; ChatGPT may reject this if adoption-on-RED was the intended product behavior (it is not, by the contract).
- The reuse-skip is gated strictly on `NeedsFreshProbe`, so resume/restore flows cannot regress into fresh re-downloads.
- `.torrent` path preflight ordering moved equally (same D-034 principle); no behavior change for non-duplicate rows.
- One risk explicitly accepted: redownloading a large torrent intentionally re-reads full bytes from seeders.

## 13. Remaining open defects

- **D-011** — Add trackers requirement unmet (v1 has no per-torrent tracker editing; private torrents locked) — AT-06 re-verification blocked until resolved or waived.
- AT-06 re-verification itself (step 2 of ChatGPT's sequence) pending authorization.
- Open AT campaign legs (AT-01 individual Reset NOT IMPLEMENTED; AT-07, AT-10, AT-12, AT-13, AT-14 PARTIAL; AT-11 BLOCKED).
- **D-031 lifecycle verification debt (1–4) — NOT EXERCISED, NOT completed:** (1) onDownloadComplete after seed-time expiry; (2) genuine multi-file full-swarm verification; (3) live completion-outbox consumer integration; (4) remaining AT campaign legs. These travel with the release checklist.
- v1 release decision: **NOT GO**.

## 14. Recommended next task

TASK 0.31 = AT-06 complete re-verification (ChatGPT's step 2): full campaign matrix, failed row via a benign-member fixture (not reserved-name), all five states, restart persistence, deliberate re-download semantics including a large multi-file fixture; then D-011 Add trackers (product decision) and AT-01 Reset authorization; then AT-07/AT-10/AT-12/AT-13/AT-14; then D-031 lifecycle verification debt.

Control returned to ChatGPT.
