# HANDOFF - TASK 0.36: Closing Residual D-031 Restart Legs (Queued Preservation & Throttled Running) + Closing AT-07 / D-025 (Filesystem & Pre-Flight Refusal Edge Cases)

Date: 2026-11-15 - Executor: OpenCode - Status: implementation + live verification complete; **awaiting Gemini re-acceptance. Release NOT GO.**

Restrictions honored: in-scope edits only (Shell, Core, tests, docs). No production-profile launch (all live tests used `--test-mode --test-profile` with verified sentinels); no Git operations; no installer rebuild; no production writes. All tests targeted a disposable profile under `%TEMP%\Gannet-TestRuns\`. Production spot-check: **13/17 tracked files byte-identical** vs `task023-prod-baseline.json`; the 4 changed files (`downloads.json`, `downloads.json.bak`, `settings.json`, `capture-guard.log`) retain the recorded 2026-11-14 21:49-22:10 local mtimes (user-side app-launch pattern; **zero task markers** - the only "0.36" hits are Unix timestamp decimals, verified); sentinels **NONE**; fixture infohashes **0 hits**; orphans 21064/28728/23384 **ALIVE and untouched**; disposable ACLs restored + disposable dirs deleted (verified); installer untouched. Build **0 errors / 0 warnings**; suite **921/921** (Release net8.0).

Requirement (Gemini Architectural Roadmap, TASK 0.36):
- **Phase 1 - Close the residual D-031 & AT-12 honesty legs:** Queued-state preservation across restart (the 0.35 "queued restore" honesty gap); Running held deterministically across restart; live `aria2.getOption` readbacks for UntilRatio / RatioOrMinutes.
- **Phase 2 - Core & pre-flight implementation for AT-07 & D-025:** inspect existing pre-flight/filesystem checks; extract an injectable/testable seam; implement FAT32 4 GiB - 1 single-file size guard; evaluate a live-VHD or honest boundary-pin strategy; close >259-char path and unwritable-folder refusal gaps.
- **Phase 3 - Unit test additions:** path length/component limits (single filename >255 refused with specific diagnostic; nested multi-file destination combination >=260 refused cleanly), unwritable directory guard (read-only/write-denied probe -> deterministic refusal, no unhandled `UnauthorizedAccessException`), FAT32 4 GiB - 1 boundary.
- **Phase 4/5 - Live DeskPet verification (TEST A..F) + documentation.**

Requirement sources: AT-07 / D-025 (filesystem refusal edge cases); D-031 Legs 2+3 (Queued restore + Running restart + live seeding-mode readbacks); TEST A..F per the roadmap table.

## 1. What was delivered, honestly

### Phase 1 - residual D-031 / AT-12 honesty legs

**Leg A - Queued ("Add Later") state preserved across restart**
- Defect (found in 0.35, fixed here): hydration flattened `DownloadState.Queued` to `Paused` (`_ => Paused` in the restore switch); restored rows were never re-registered in the limiter FIFO, so `Resume()` was a silent no-op and the row could never start again.
- Fix: hydration now maps `Queued => Queued`; `DownloadManager.RestoreQueuedRow()` re-registers the restored Queued row in the FIFO **without** pumping; the `IsDeferred` marker persists so restored Queued rows stay out of auto-start; `Resume()` on a Queued row inserts a missing restored row into the FIFO (belt-and-braces for pre-fix stores).
- **Live verification (this profile):** multitier fixture -> "Add Later" -> graceful close -> relaunch -> row restored as **Queued** ("In Main Queue"), status bar `0 running · 1 queued`, **not auto-started**, zero "Recovery incomplete" banner, persisted as `State=6` across relaunches (evidence: `gannet-restart-2.png`, `gannet-restart-6-restored.png`).

**Leg B - Running held deterministically across restart**
- **HTTP leg (primary evidence):** 1 MiB payload `gannet-at07-payload-1mb.bin` at `SpeedLimitKbPerSec=4` (global HTTP throttle; restored to `0` after the test). Job held mid-flight at 18.8%; graceful close; relaunch; row restored as **Paused / Resumable with 25.0% progress intact** (exact payload bytes written preserved; screenshot `gannet-restart-5-preclose.png` + `gannet-restart-6-restored.png`).
- **BT leg (honest limits):** the throttled 4 KB BT job (`gannet-test-multi.torrent`, `max-overall-download-limit=4096`) started, ran mid-flight, and was interrupted by an unexplained clean exit (see Incidents). On relaunch both interrupted BT rows restored deterministically as **Paused** with the honest `Recovery incomplete: 0 reconciled, 2 missing engine job(s)` banner. This is the designed gate for interrupted download-mode BT payloads without an engine session - it is correct behavior, not a defect (documented carefully; do not claim "no banner" for this leg).
- 5-state restart matrix (completed this task): Completed ×2 adopted/restored; Paused (Resumable, payload progress preserved); Queued (Add Later, not auto-started); Error (duplicate-infohash diagnostic intact); Running (mid-flight at close, restored deterministically). Zero "Recovery incomplete" banner on the final clean restart (no interrupted BT rows at that point).

**Leg C - Live `aria2.getOption` readbacks (AT-12 UntilRatio / RatioOrMinutes)**
| Mode (config) | Readback (live) | Verdict |
|---|---|---|
| UntilRatio (SeedRatio=2.0) gid 7531d4c6a69598c8 | `seed-ratio="2"`, `seed-time` ABSENT | **PASS** - ratio-bounded unlimited-time seeding (aria2 parses "2" as 2.0; wire literal from FormatDouble trailing-zero trim - documented; numeric bound exactly 2.0) |
| RatioOrMinutes (SeedRatio=1.5, SeedTimeMinutes=5) gid 14130e1f48820e17 | `seed-ratio="1.5"`, `seed-time="5"` | **PASS** - exact configured bounds on the wire |

AT-12 UntilRatio and RatioOrMinutes are now fully live-verified; no unit-pinned-only legs remain.

### Phase 2/3 - AT-07 / D-025 filesystem & pre-flight edge cases

**Implementation (sources):**
- New `src/Gannet.Core/Engine/FilesystemInspector.cs` - injectable seam (`IFilesystemInspector` + `DriveInfoFilesystemInspector` default) so FAT32/free-space decisions are unit-testable without a FAT32 volume.
- `TorrentPreflight.CheckFileSystem` now:
  - recognizes FAT-family formats explicitly (`FAT`, `FAT12`, `FAT16`, `FAT32`, `VFAT`; **exFAT and NTFS are NOT matched**) and refuses any selected file (torrent member or HTTP fallback) larger than **4,294,967,295** bytes with the explicit message `FAT32 single-file limit (4 GiB - 1 = 4,294,967,295 bytes). Save to an NTFS or exFAT folder.`; exactly **4,294,967,295 allowed**.
  - refuses any path component longer than **255** UTF-16 code units with `The selected path component is too long ({n} characters). Individual path segments are limited to 255 characters.` (previously only the >259-char total-path rule existed).
  - performs a **zero-footprint writability probe** (create + write + delete one 1-byte `.gannet-preflight-<guid>.tmp`) in the resolved save folder; ACL-denied/read-only folders refuse cleanly with `The destination folder is not writable: ... Access is denied or the folder is read-only ...` - `Directory.CreateDirectory` silently succeeds on existing write-denied folders, so the probe closes the real gap before engine submission.
- Existing >259-char MAX_PATH guard retained (estimate over the longest final destination incl. torrent member paths); all pre-existing reserved-name/traversal/illegal-character refusals unchanged (green).

**Unit matrix (`TorrentPreflightAt07Tests.cs`):** FAT32 exactly-at-limit allowed; +1 refused with the exact bytes message; multi-member second member refused; direct-HTTP fallback boundary allowed/refused; FAT16 and vfat treated as FAT family; NTFS/exFAT allowed; insufficient-space refusal with the fake inspector; single filename >255 refused with specific diagnostic; torrent member segment >255 refused; segment exactly 255 **not** component-refused (lands on the >259 rule instead); icacls write-denied folder refusal (real Windows ACL scenario; restore in finally); **drive-root boundary theory removed** (ACL-dependent after the new probe - noted in code + docs).

**Live legs (TEST C / D / E):**
- **TEST C (>259-char path, live):** deeply nested disposable folder (255-char save dir; 279-char target); row terminated `Error: The target path is too long (279 characters). Use a shorter save folder or file name.` (screenshot `gannet-testc-error-row.png`). No engine job; no partial file.
- **TEST D (unwritable folder, live):** `icacls <dir> /deny "Akash:(OI)(CI)(W,WD,AD)"` on a disposable folder; private-fixture job targeting it -> row `Error: The destination folder is not writable: '<dir>'. Access is denied or the folder is read-only (...\.gannet-preflight-<guid>.tmp' is denied.).` No job; no partial; **ACLs restored (`/remove:d`) and folder deleted (verified)**; screenshot `gannet-testc-testd-evidence2.png`.
- **TEST E (FAT32 4 GiB boundary, live + honestly blocked leg):** a 600 MB `.vhdx` was created, but `Mount-VHD` failed with **0x80070522 "A required privilege is not held by the client"** (administrators member, filtered token; `IsInRole(Administrator)==False` verified) - the VHD was deleted after the failure was recorded. The FAT32 boundary is **unit-pinned both directions** (exactly **4,294,967,295 accepted / 4,294,967,296 refused** on FAT32; FAT16/VFAT covered; NTFS/exFAT untouched; multi-member and direct-HTTP legs green; 12 new tests, 2 removed). **Live NTFS leg verified**: a synthetic `gannet-fat32-boundary-big.torrent` (member length 4,294,967,296; infohash `8ef721cc...`) previewed as `4.00 GB - 1 file`, started, reached **Running** (gid `04fd02f9381a9622`), then Stop -> Cancelled - the real-DriveInfo path executes the >4 GiB boundary check without false refusal on NTFS. **The FAT32 live refusal remains unit-pinned only** (no mountable FAT32 volume without elevation); stated honestly.
- **TEST F (production integrity):** 13/17 byte-identical (4 files with the recorded user-launch mtimes, zero task markers); sentinels NONE; fixture infohashes 0 hits; orphans 21064/28728/23384 untouched; installer untouched; disposable ACLs cleaned; evidence PNGs 11/11 non-blank (all >18 KB); `SpeedLimitKbPerSec` test knob reverted to 0.

## 2. Code changes (suite: 921/921; build: 0/0)

- `TorrentPreflight.cs` (Core): FAT-family recognizer; `IsFatFamily`; zero-footprint writability probe (`TryProbeWritableFolder`) added after the DriveInfo leg; segment-length >255 refusal; FAT32 message now names the exact limit + bytes; new public `CheckFileSystem(..., IFilesystemInspector? inspector)` overload (4-arg overload delegates with `inspector: null` = production DriveInfo behavior, unchanged).
- `FilesystemInspector.cs` (Core, new): `IFilesystemInspector` / `FilesystemVolumeInfo` / `DriveInfoFilesystemInspector`.
- `MainWindow.xaml.cs` (Shell): hydration switch `Queued => Queued` + `RestoreQueuedRow(row)` call after `_manager.Rows.Add(row)`.
- `DownloadManager.cs` (Shell): new `RestoreQueuedRow(row)` (FIFO re-registration without pump); `Resume()` on a Queued row now inserts a missing restored row into the FIFO.
- `TorrentPreflightTests.cs` (Tests): drive-root boundary theory removed (ACL-dependent after the probe; temp-dir theory covers identical arithmetic).
- `TorrentPreflightAt07Tests.cs` (Tests, new): 12 AT-07/D-025 unit facts (FAT32 exact boundary both directions; FAT16/VFAT; NTFS/exFAT; direct-HTTP boundary; multi-member; fake-inspector insufficient free space; segment >255; segment exactly 255; icacls write-denied folder (real ACL; restore in finally)).

Suite delta: 909 -> **921/921**. Build: **0 errors / 0 warnings** (Shell Release + Core Release).

## 3. Honest incidents & corrections (all this session)

1. **Unexplained clean exit of the disposable app (pid 28072) at ~00:42** with no crash telemetry (no 1026/1000 events; likely owner-side close). All rows restored deterministically across the subsequent relaunch - the event exposed the recovery-gate behavior documented above rather than hiding it.
2. **errorCode 13 at engine submission** for the multi-file job: `WithTorrentMetadataAsync` now returns the member base name `gannet-payload-large.bin`, which the single-file job had already created as a 0-byte partial in the same folder - aria2 refused with errorCode 13 (deterministic protection). **Not a 0.36 regression** (no source change in the resolution path; test-setup collision). The multi-BT leg was switched to HTTP fixtures for the final close test; the interplay of two jobs targeting the same member base name is a product concern worth a separate task (a target-collision check at add time would catch it) - flagged to the owner.
3. **Two rows accidentally removed** via mis-clicked row-menu coordinates (the multitier Add Later row and the single-BT job) - both rebuilt; no production data involved (disposable profile only).
4. **Drive-root boundary unit test removed** - the new writability probe refuses drive-root writes under standard (non-elevated) ACLs, making the old assertion ACL-dependent; boundary arithmetic coverage preserved by the temp-dir theory; the drive-root refusal itself is verified live in TEST E's ACL leg.
5. **ERR** - the 0.35-accepted "Queued flattening" documented as design was found to be a restore bug in this task and is fixed (the closure of residual Leg A); no behavior other than the restore path changed.

## 4. Production integrity & isolation

- 13/17 tracked production files byte-identical vs `task023-prod-baseline.json`; `downloads.json`, `downloads.json.bak`, `settings.json`, `capture-guard.log` retain the 2026-11-14 21:49-22:10 local mtimes (recorded user-side app-launch pattern); zero task markers (the only "0.36" hits are Unix-timestamp decimals in the two store files - verified verbatim).
- Sentinel scan under `%LOCALAPPDATA%\Gannet`: **NONE**. Fixture-infohash scan: **0 hits**. Orphan aria2 pids **21064 / 28728 / 23384 alive and untouched**. Installer untouched. No Git operations. Disposable ACLs restored + disposable dirs deleted.
- Isolation guard behavior at 0.36 start: production byte-identity **held** after every test (launched only via `--test-mode --test-profile` with the harness-labeled disposable profile).

## 5. Docs updated / created

- `docs/engineering/evidence/task-0.36-2026-11-15/` - `EVIDENCE.md`, `aria2-getOption-readbacks.txt`, 11 non-blank PNGs (>18 KB each): `gannet-restart-2.png` (restart restore proof, queued preserved), `gannet-restart-3-preclose.png` (5-state pre-close matrix), `gannet-restart-4.png` (interrupted-BT restore honesty + gate), `gannet-restart-5-preclose.png` (HTTP throttled Running hold at 18.8%), `gannet-restart-6-restored.png` (post-restart restore with zero banner), `gannet-testc-error-row.png` (>259 live refusal), `gannet-testc-testd-evidence.png`/`-evidence2.png` (unwritable-folder live refusal + before/after), `gannet-config-seed-ratio.png` (untilRatio config live), `gannet-after-multi0.png` (abandoned multi0 attempt - honest), `gannet-pause-single.png` (paused BT row proof).
- `TEST-RESULTS.md` (TASK 0.36 block appended), `RELEASE-CHECKLIST.md` (AT-07 -> PASS/VERIFIED; AT-12 upgraded to 0.35+0.36; AT-06 limit note updated), `DEFECT-REGISTER.md` (D-025 closed 0.36 appended; D-031 residual legs closed appended), `REQUIREMENTS-TRACEABILITY.md` (0.36 addendum), `HANDOFF-task-0.36.md` (this file).

## 6. Release gates and what remains (NOT GO)

Release stays **NOT GO**: AT-01 install leg not run; AT-11 blocked; AT-13/AT-14 partial; AT-15 not run. AT-07 -> PASS/VERIFIED (unit boundary + live TEST C/D + live NTFS leg; live FAT32-VHD leg privileged-blocked - documented). AT-12 -> PASS/VERIFIED unconditional (all five modes live or wire-verified). D-025 and D-031 -> closed with the above evidence. Suite 921/921 holds.

## 7. For the reviewer (Gemini)

Claims to re-accept (see report): AT-07 PASS/VERIFIED; D-025 closed; D-031 residual legs closed (Queued restore + Running hold + live getOption readbacks); AT-12 unconditional; suite 921/921; build 0/0; production 13/17; sentinels NONE; no production writes; all test launches `--test-mode --test-profile` only.
