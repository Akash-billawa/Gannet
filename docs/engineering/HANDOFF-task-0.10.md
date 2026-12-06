# HANDOFF - TASK 0.10: D-006 - Safe per-torrent `bt-remove-unselected-file`

Date: 2026-11-13 - Executor: OpenCode (fresh session) - Status: **COMPLETE - control returned to ChatGPT**

Objective: resolve D-006 (P1) -- the specification's destructive per-torrent option for removing unselected torrent files at completion, with pre-existing-file protection. **D-006 is VERIFIED.** Nothing in AT-01..AT-14 was started. **No git commits made.**

---

## 0. What the spec demanded and what now exists

The spec (`docs/Gannet_Torrents_Upgraded_Spec_Complete.pdf`, page 17) says one BitTorrent piece can span files, and `bt-remove-unselected-file` deletes unselected target paths at completion **without checking provenance**. Pre-existing user files at those paths must never be deleted silently, so Gannet ships a destructive-option implementation with its own enable/job/restore-time safety boundary; aria2 remains the executor at completion.

Now guaranteed by code + tests + app-level evidence:

- The option is **per-torrent, OFF by default, absent from global defaults, all 5 presets, global option-builder output, metadata-only probe jobs, and every bulk/preset write path** (except when the only writer is the armed dialog checkbox).
- Enabling requires an **explicit per-torrent user decision** plus a confirmation with the **actual** count and size: *"When this torrent finishes, Gannet will delete N files (X GB) that you did not select."* (Implemented as OK/Cancel dialog; Cancel is the default-focused button; count/size computed from real metadata.)
- Before enabling, at payload-job creation, and at restore, Gannet resolves **canonical target paths** -- validating traversal, absolute paths, reserved Windows device names (first-dot rule, e.g. `nul .txt`), invalid characters, reparse-point ancestors, case-insensitive collisions -- and **refuses the option when ANY unselected target already exists** (file, directory or any other filesystem object; unreliable ancestor inspection also refuses). It fails closed on unreadable state.
- Armed rows restored from the interrupted application are **re-validated at restore**; a destructive row whose unselected targets appeared while the app was closed is terminated to **Error** and never resumed into a deleting job. Strictly-terminal armed rows (State=Completed with a verified on-disk payload) restore to **Complete** -- torrent state is never lost for the safe case.
- Cancel confirms zero persistence of the destructive bit; it never reaches aria2.
- Selected files are never affected. Payload completion/seeding lifecycle (D-002), durable outbox (D-005) and history integrity are untouched.

## 1. Architecture

`Gannet.Core/Engine/TorrentUnselectedFileGuard.cs` (**NEW**, pure, no aria2/network):

- `EffectiveRoot(jobDirectory, multiFileFolder, multiFile)` -- aria2 lays multi-file torrent contents under the metadata's root folder (`<jobdir>\<name>`), single-file torrents at the job dir.
- `Evaluate(effectiveRoot, allFiles, selectedIndices)` -> `TorrentUnselectedGuardResult{Ok, Diagnostic, UnselectedCount, UnselectedBytes, Targets[]}`:
  - splits the torrent-relative path per segment; rejects empty components, `..`, rooted/drive/UNC-absolute components, components with leading/trailing dots/spaces, invalid characters, reserved device names (`CON/PRN/AUX/NUL`, `COM1-9`, `LPT1-9`; first-dot rule incl. `nul .txt`),
  - canonicalizes; containment must hold strictly inside the effective root (case-insensitive);
  - rejects reparse-point/junction ancestors (fail-closed when an ancestor cannot be inspected);
  - rejects case-insensitive collisions between two torrent files;
  - if ANY unselected target already exists (file/dir/other object), returns **NOT OK** with a diagnostic listing the offending paths;
  - `AllFiles` unknown/unavailable -> NOT OK (fail-closed).
- Used at three boundaries (identical evaluation): enable (dialog), payload-job creation (`RunSharedTorrentJobAsync` preflight, before any engine interaction / reuse decision), restore (`TorrentRecoveryService.ReconcileAsync`, before any resume/verify/match).

**Persistence (per row / cycle), all mirrored into the persisted store + restore mapping**
- `TorrentRemoveUnselectedFiles` (bool, `internal set`) -- armed only via the dialog flow.
- `TorrentAllFiles` (`List<PersistedTorrentFile>?`) -- full file list captured at add time.
- `TorrentRootFolder` (string) -- sanitized info-dict name persisted on the row; without it multi-file armed rows refuse to run (fail-closed).

**Option mapping (per-torrent, payload jobs only)**
- `map["bt-remove-unselected-file"] = "true"` set inside `RunSharedTorrentJobAsync` *after* the guard passes -- never in `TorrentOptionBuilder` output, never in presets (`TorrentPresetKind`), never in `MagnetMetadataProbe` (`bt-metadata-only` hand-built map), never in HTTP downloads.

## 2. Confirmation UI flow (magnet File Info, per-torrent)

1. Magnet metadata fetch -> file list rendered; largest-file default selection unchanged; **piece-boundary notice** shown beside the list: *"One BitTorrent piece may span multiple files; adjacent bytes outside your selection may be downloaded with it."* (informational only).
2. New **"Delete unselected files when this torrent finishes"** checkbox appears only when >=1 unselected file exists; disabled + "Not offered ..." status when the torrent's metadata name is not filesystem-safe (aria2 layout vs guard mismatch refused).
3. Click -> guard runs. **If any unselected target exists or resolves unsafely, the checkbox returns to unchecked and an amber diagnostic is shown** with the offending paths (e.g. `enabling the destructive option is refused: 2 unsafe condition(s) ...`). No confirmation dialog is shown.
4. If guard passes -> confirmation dialog: *"When this torrent finishes, Gannet will delete N files (X GB) that you did not select. ... Continue?"* (Warning icon; OK/Cancel; Cancel default). The dialog reports the ACTUAL count/size -- nothing fabricated.
5. Cancel -> checkbox unchecked, destructive bit NOT persisted, aria2 never receives the option.
6. OK -> armed; status text: *"Enabled for this torrent: 3 files (264.0 KB) will be deleted when it completes."* Start consumes the same values.

## 3. Files changed (TASK 0.10)

- **NEW** `src/Gannet.Core/Engine/TorrentUnselectedFileGuard.cs` -- guard (this task).
- **NEW** `src/Gannet.Core.Tests/TorrentUnselectedFileGuardTests.cs` -- DELETE-01..20 (see -5).
- `src/Gannet.Core/Engine/TorrentUnselectedFileGuard.cs` + tests are the only Core changes.
- `src/Gannet.Shell/DownloadModels.cs` -- `DownloadRow.TorrentRemoveUnselectedFiles` / `TorrentAllFiles` / `TorrentRootFolder`; mirrored into `PersistedDownload` + save round-trip.
- `src/Gannet.Shell/FileInfoDialog.xaml` (control panel: magnet border height, piece-notice Text, destructive CheckBox, amber status Text) and `.xaml.cs` (`CurrentSaveDir`, `RefreshDeleteUnselectedState`, `OnMagnetRemoveUnselectedChecked`/`Unchecked` with an explicit `_suppressRemoveUnselectedHandler` re-entrancy guard, per-magnet reset/timeout paths, `Result` record + `TryGetResult` plumbing, `_magnetRawName`, `_removeUnselectedArmed`).
- `src/Gannet.Shell/DownloadManager.cs` -- `AddPendingRow`/`AddFromUrlAsync`/`AddFromUrlDeferredAsync`/`AddFromUrlHeldAsync` accept `removeUnselectedFiles`, `allFiles`, `torrentRootFolder`; `TorrentRootFolder` persisted on the row; destructive guard at payload-job preflight (fail-closed, row -> Error) before any engine interaction/reuse decision; map injection for the authorized job only.
- `src/Gannet.Shell/MainWindow.xaml.cs` -- `AddDownloadRequest.TorrentRootFolder`, restore mapping, call-site pass-through.
- `src/Gannet.Shell/TorrentRecoveryService.cs` -- restore-time destructive re-validation with fail-closed row -> Error; strictly-terminal verified-complete armed rows exempt (Complete preserved).
- Docs: DEFECT-REGISTER (D-006 VERIFIED), SECURITY-REGISTER (S-018 NEW), README, ROADMAP, REQUIREMENTS-TRACEABILITY, TEST-RESULTS, RELEASE-CHECKLIST, TEST-ISOLATION, HANDOFF-task-0.10.md.

## 4. Implementation findings (honest, found by real testing)

1. **UIA `Click` is NOT raised for UIA-toggled WPF CheckBoxes.** The first build wired the destructive checkbox to `Click="..."`; DeskPet's semantic toggle flipped `IsChecked` but the handler never ran (no confirmation, no state, no status). **Fixed** by wiring `Checked=`/`Unchecked=` with a re-entrancy suppression flag. Real mouse users would have hit the same path (the handler only ran for `Click`), so this was a shipped-in-task bug, caught and fixed before handoff.
2. **aria2 root-folder semantics differ by selection count.** Single-pick rows: `TargetPath` is `<jobDir>\<fileName>` and aria2 lays the torrent under `<jobDir>\<info-name>\` with `--index-out`; multi-pick rows: `TargetPath` is `<jobDir>\<info-name>`. One formula does not fit both. **Fixed** by persisting `TorrentRootFolder` on the row (fail-closed when absent) and computing the effective root as `<jobDir>\<rootFolder>` for multi-file torrents.
3. **Terminal-row exemption hole found by a live test.** First refinement exempted any `State == Completed` row from the restore-time guard. A row whose payload vanished after completion then re-entered as Paused/"Resumable" with the armed flag persisted. **Fixed:** the exemption now applies strictly to rows whose payload still verifies (`VerifyPayloadSelection().Completed`); anything else armed is treated as re-armable and guarded.
4. Raw aria2 refuses to write into a pre-existing folder without `.aria2` control: **error 13**; pre-existing unselected/files/folder carry unchanged hashes (verified repeatedly).

## 5. Automated tests -- DELETE-01..20 (all pass)

`TorrentUnselectedFileGuardTests.cs` (23 facts): DELETE-01 default-disabled; 02 no global option; 03 all 5 presets exclude; 04 count/size accurate before arming; 05 cancel persists nothing (dialog-level verified via DeskPet); 06 existing unselected file refuses + hash preserved; 07 multiple existing files refuse + ALL preserved; 08 existing directory conflict refuses; 09 reparse-point escape refuses (junction attempt; refused regardless of host privilege); 10 traversal/unsafe names/absolute escapes refused (10b/10c); 11 valid selected/unselected separation (guard resolves 3 unselected; 11b clean dest allowed); 12 metadata probe never carries option; 13 destination change forces re-evaluation; 14 selection change recomputes count/bytes; 15 retry re-evaluates; 16 recovery with new conflict refuses; 17 clean destination authorized flow resolution; 18 concurrent modification between preflight and job submission; 19 failed validations never touch existing files (4-file hash matrix); 20 HTTP downloads unaffected.

## 6. Real bundled aria2 1.37.0 verification

Fixtures: loopback HTTP tracker `127.0.0.1:18999`, `gannet-test-multi` (4 files: 614,400 / 204,800 / 65,536 / 41 B), seeders on 51231/local, SHA-256 fixture `E0749AC908CDEB9A6CFB870DF47981342A518B2AADD82042584E0156190211F7`.

- **Raw Scenario A** (clean dest): job `status=complete`; only the selected file present; hash matches source.
- **Raw Scenario B** (pre-created unselected files): job `status=error`, `completedLength=0`; pre-created files **byte-identical** (aria2 error 13). Documented as engine behavior; Gannet's guard refuses at enable time **before** this can matter.
- **App Scenario A (isolated)**: magnet -> largest pre-selected -> confirmation shows **3 files (264.0 KB)**; arm -> Start; row **Complete** (608.0 KB UI readout); payload SHA-256 equal to fixture; the 3 unselected paths were never created; aria2 ran with `select-file=1`, `index-out=1=gannet-payload-large.bin`, `bt-remove-unselected-file=true` on **this payload job only**.
- **App Scenario B (isolated)**: pre-created medium/small at unselected paths (SHA-256 logged) -> clicking the destructive checkbox shows the refusal (`2 unsafe condition(s) -- an existing file or folder is in the way at 'gannet-payload-medium.bin'; an existing file or folder is in the way at 'gannet-payload-small.bin'`); no confirmation; Start proceeds **disarmed**; aria2 job `errorCode 13` (pre-existing root folder, no `.aria2`); user files **byte-identical**; `bt-remove-unselected-file` absent from the island session's aria2 options.
- **App Scenario C (isolated)**: armed row completes -> app killed -> first relaunch restores **Complete**; payload damaged; conflict planted at unselected `gannet-payload-medium.bin` (SHA-256 `B9F543ED...`) -> second relaunch: row **Error** with guard diagnostic; conflict **byte-identical**; destructive job never resumed.

## 7. DeskPet verification (actual application, not backend stand-ins)

Launches under `--test-mode --test-profile`, repo-built (Release): `%TEMP%\Gannet-TestRuns\{37b676,30ef2bec,a4a4cf3,347bb072}` -- all disposable.

- Dialog states: file list renders; count/size shown; **"Destructive option not enabled."** after Cancel; armed state **"Enabled for this torrent: 3 files (264.0 KB) will be deleted when it completes."** after OK; piece-boundary notice visible; checkbox visible only with >=1 unselected file; enabling blocked with safe names only (`rawSafe`).
- Confirmation dialog `#32770` (UIA-dead; verified by coordinates + screenshots): spec wording + actual numbers; Cancel default; both paths exercised.
- Refusal UI (Scenario B): amber diagnostic visible, screenshot stored.
- Row states captured: Complete (A), Error + diagnostic (B disarm path, C restore), the prior Paused/Resumable mis-state found and fixed (-4.3) with a rebuilt binary; final state Error with diagnostic.
- Two transient UIA dead-end reports immediately after `#32770`/window-resize events recovers within seconds; visual grounding used for the modal; functionality unaffected.
- Note: Scenario C "mid-download kill" is timing-limited at LAN speeds; the armed/destructive restore block was proven with a damaged payload (the restore gate is identical -- armed + conflict -> fail closed).

Evidence dir: `C:\Users\Akash\AppData\Local\Temp\opencode\task-010-evidence\{scenarioA,scenarioB,scenarioC}\` (screenshots, JSON results, precondition/integrity manifests).

## 8. Builds, suites and regressions

- `dotnet build -c Release`: **0 errors / 0 warnings** (verified at every intermediate state after fixes).
- Full suite: **773/773** (59 s) -- includes ALL prior regression suites: D-002 (TorrentCompletionDecision/...), D-005 (outbox), D-007 (startup recovery), D-013/D-016/D-018/D-019 (engine lifecycle), D-017 (DestinationGuard, 17 tests), D-021 (REG-01..12), D-022 (STARTUP-01..12). HTTP downloads unaffected (DELETE-20 + golden map tests).
- Totals journey: 750 -> 773 (23 new DELETE tests).

## 9. Isolation and production safety (this task)

- Production profile (`%LOCALAPPDATA%\Gannet`) **not read or written** by any TASK 0.10 activity. Fleet remains **11/13** vs the pristine backup (`settings.json` + `store-audit.log` differ -- externally rewritten, R-01, no user data lost; not restored).
- No production registry writes were performed or authorized (REG state identical to TASK 0.9 close: Run\Gannet -> installed exe; manifests untouched).
- No user Downloads touched; the user's `Downloads/Other` real files were never launched, read or modified.
- All destructive behavior ran only against disposable isolated profiles + disposable loopback fixtures.

## 10. Security review (see S-018 for the register entry)

- Path traversal/absolute/UNC/ADS -> refused; reserved names incl. `nul .txt` -> refused; reparse escape -> refused; case-insensitive collisions -> refused; destination change -> re-guarded; destination containment re-used via existing canonicalizer (DestinationGuard covers effective roots).
- Pre-existing file deletion: impossible at enable/job/restore boundaries (all three fail closed); user-like files byte-preserved (three scenarios).
- Race conditions: preflight->job re-check exists; **completion-time race is not claimed zero** (deletion is delegated to aria2 at completion; the guard cannot intercept it). Documented honestly; mitigations are structural (only files that never existed are created by aria2; pre-existing targets are refused at every boundary).
- Duplicate/Torrent identity: per-row `CycleId` + `TorrentInfoHash` persisted; the row is the unit of destructive authorization; restore does not consult new authority inputs; probe jobs never receive the option.
- Malformed metadata: file list unavailable -> NOT OK; index/offset/length invalid -> refused; empty file path components -> refused.
- Private-flag/torrent-identity behavior unchanged (D-002/D-005 semantics preserved).

**Caveats / not claimed**: AT-13 campaign not run; zero-race not claimed; journal is DPAPI-encrypted at rest (not greppable); deletion happens inside aria2 (cannot be intercepted); only piece boundary evidence is documentary.

## 11. Remaining risks

- R-01 (external Gannet PIDs rewriting live settings/store-audit) -- unchanged, open, unattributed.
- aria2 leaves a 65-byte `<name>.aria2` control file on complete (D-001-class artifact, untracked, spec page 17 context).
- Fleet 11/13 (settings.json/store-audit.log divergence, R-01); not touched.

## 12. What is asked of you

1. **Review TASK 0.10 and its evidence** (this file; `DEFECT-REGISTER.md`; `SECURITY-REGISTER.md` (S-018); `TEST-RESULTS.md`; `TEST-ISOLATION.md`; `README.md`; `ROADMAP.md`; `REQUIREMENTS-TRACEABILITY.md`; `RELEASE-CHECKLIST.md`).
2. **Authorize TASK 0.11** (or AT-01..AT-14 acceptance; note AT-13 is now engine+app verified but still not acceptance-run; R-01 remains open).
3. Note: nothing is committed; installer not rebuilt; AT-01..AT-14 not started; no prod writes; no external sources used.
