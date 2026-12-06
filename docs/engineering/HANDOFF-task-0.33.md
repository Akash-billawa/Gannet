# HANDOFF - TASK 0.33: D-011 - per-Torrent "Add Trackers"

Date: 2026-11-14/15 - Executor: OpenCode - Status: implementation + live verification complete; control returned to Gemini for re-acceptance.

Restrictions honored: in-scope edits only (`src/Gannet.Shell/AddTrackersDialog.xaml[.cs]` new; `src/Gannet.Core/Engine/TorrentTrackers.cs` new; `src/Gannet.Core.Tests/TorrentTrackersTests.cs` new; `Aria2Engine.GetOptionsAsync` added; `DownloadModels.cs` (`DownloadRow.TorrentTrackers` -> `PersistedDownload.TorrentTrackers`, store save/load); `DownloadManager.cs` (submit-time `bt-tracker` merge, private rows skipped); `MainWindow.xaml.cs` (restore mapping, row-menu action + handler + engine propagation helper, `RowMenuItem` optional tooltip parameter); `FileInfoDialog.xaml.cs` (direct-.torrent private-flag fix); docs). No touch to D-033/D-034/D-035. No production-profile launch, no Git commits, no installer rebuild. Production: 13/17 byte-identical vs the task-023 pinned baseline (4 files changed by user-side app launches 2026-11-14 21:49-22:10 local, zero task markers in them); sentinels NONE; fixture infohashes NONE; orphan aria2 pids 21064/28728/23384 untouched.

Requirement: AT-06 (spec page 22) - documented actions incl. "Add trackers where permitted". Gemini's Architectural Roadmap order of 2026-11-14: per-Torrent Add trackers; propagate to the live engine handle AND persistent state; working-copy safety (D-035 lesson); deterministic UI-Automation surface (trigger name "Add Trackers", multi-line wrapped/scrolling "Tracker URLs" input, **Add**/**Cancel** accessible buttons); DeskPet verification matrix; private rows excluded from every merge; doc updates; completion report posted to the Gemini chat.

## 1. What was delivered (Add trackers only)

- `src/Gannet.Core/Engine/TorrentTrackers.cs` - `IsValidAnnounce` (http/https/udp; absolute; no commas/spaces/controls - the aria2 `bt-tracker` contract); `Merge(existing, added)` (existing first, case-insensitive dedup, invalid entries skipped).
- `src/Gannet.Core.Tests/TorrentTrackersTests.cs` - 14 test cases (validation table, merge order/dedup, invalid-skip, null-sources).
- `src/Gannet.Shell/AddTrackersDialog.xaml[.cs]` - Window AutomationProperties.Name **"Add trackers"**; label "Tracker URLs (one per line):"; `TrackersBox` (name **"Tracker URLs"**, `AcceptsReturn`, `TextWrapping=Wrap`, `VerticalScrollBarVisibility=Auto`, min/max height, `MonoFontFamily`); `ErrorLine` (`LiveSetting=Assertive`, **`CrimsonBrush`** after defect fix F1); buttons **Add** (`IsDefault`) / **Cancel** (`IsCancel`), named; reject -> inline error + `TrackersBox.Focus()`; returns trimmed, validated list or null.
- `src/Gannet.Shell/MainWindow.xaml.cs` - both row-menu templates get "Add trackers…" after "Properties…" - AutomationProperties.Name **"Add Trackers"**; torrent rows only (`row.StreamType == "torrent" || MagnetLink.IsMagnet(row.Url)`); private rows render disabled with ToolTip "Private torrents do not receive tracker overrides."; handler re-checks the guard, merges into the targeted row only, `Persist()`, then fire-and-forget `PropagateTrackersToEngineAsync` (live `aria2.getOption` -> `TorrentTrackers.Merge` -> `aria2.changeOption`; best-effort; never blocks UI). `RowMenuItem` gained an optional `tooltip`.
- `src/Gannet.Shell/DownloadModels.cs` - `DownloadRow.TorrentTrackers` / `PersistedDownload.TorrentTrackers`; store save copies the list; OnLoaded restore maps it (legacy rows -> null).
- `src/Gannet.Shell/DownloadManager.cs` - `RunSharedTorrentJobAsync` merges operator trackers into `bt-tracker` at submit time (existing fallbacks + operator list, case-insensitive dedup); private rows never merge.
- `src/Gannet.Shell/FileInfoDialog.xaml.cs` - **F2 fix**: `isPrivateTorrent = _isMagnet && _magnetIsPrivate` -> `_magnetIsPrivate` (both resolution paths already set it); direct `.torrent` rows keep the private flag end-to-end.
- `Aria2Engine.GetOptionsAsync(gid)` added (`aria2.getOption`).

## 2. Verification results (live + unit)

| Test | Result |
|---|---|
| TEST 1 trigger discoverable | **PASS** - `el_MenuItem_AddTrackers_fdd303`, UIA name "Add Trackers", Invoke, torrent rows only |
| TEST 2 controls enumerated | **PASS** - `TrackersBox` "Tracker URLs" (multiline/wrap/scroll), Add/Cancel/X named; error line collapsed until validation |
| TEST 3 Cancel no-op | **PASS** - store MD5 `4CFBDFD12A3E21BE9949D092E0190AD0` unchanged (profile A); engine `bt-tracker` unchanged |
| TEST 4 invalid-scheme reject | **PASS** - `ftp://...` rejected, error line **visible** ("Only http, https and udp announce URLs are supported: ..."), dialog stayed open, focus back to `TrackersBox`, nothing persisted |
| TEST 5 add + engine propagation | **PASS** - live loopback RPC on disposable job: `bt-tracker` '' -> 'udp://tracker.openbittorrent.com:80/announce'; `downloads.json` persisted `TorrentTrackers`; status line "Trackers saved for this torrent (1 listed)." |
| TEST 6 persistence across restart | **PASS** - graceful close + relaunch; resume re-attached under fresh GID; `bt-tracker` at job creation already contained the operator tracker (submit-time merge); `TorrentTrackers` intact in the store |
| TEST 7 private refusal (Profile B, seeded fallback trackers) | **PASS** - amber "Private torrent notice" pre-start; persisted `IsPrivateTorrent=true`; engine job `bt-tracker = ''` (zero injected trackers; `enable-peer-exchange=false`, `bt-enable-lpd=false`); Add Trackers `isEnabled=false` (dimmed); click refused; handler + propagation also private-guarded |
| TEST 8 suite | **894/894** (+14 tracker tests over the 880 TASK-0.32 baseline) |
| TEST 9 build | **PASS** 0 errors / 0 warnings (twice) |
| TEST 10 direct .torrent private-flag regression | **PASS** (F2 fix) - amber notice, persisted flag, empty engine `bt-tracker` with seeded fallbacks, disabled menu item; previously the flag was silently dropped (`_isMagnet &&` gate) |
| TEST 11 error-line invisibility (F1 fix) | **PASS** - bound nonexistent `DangerBrush` -> `CrimsonBrush`; rejection text now visible (screenshot `AT06-033-invalid-scheme-rejected.png`) |

Incidents this task (honest record in `docs/engineering/evidence/task-0.33-2026-11-14/EVIDENCE.md`): F1 `DangerBrush` invisible error text (fixed, live-verified); F2 direct-.torrent private-flag loss (fixed, live-verified, restores AT-08/AT-09 for that path); unexplained disappearance of disposable pid 21056 mid-audit (not root-caused, not reproduced across four relaunches, store hash stable, no Application-log crash, disposable profile only); `aria2.getOption` elides `enable-dht=false` for private rows (aria2 reporting behavior; emission unit-covered); profile-B seed refused by the fail-closed seeded-destination guard (correct behavior; corrected seed); one flaky FTP-listings cancellation test (green on re-runs; unrelated).

## 3. Production integrity

- 13/17 tracked files byte-identical to the task-023 pinned baseline. 4 files changed by the user side 2026-11-14 21:49-22:10 local (`downloads.json`, `downloads.json.bak`, `settings.json`, `capture-guard.log`) - same user-app-launch pattern documented in TASK 0.23; scanned for any task markers (`task-0.33`, `openbittorrent`, `gannet-test`, `18999`): **none**; no task trace present.
- Sentinel scan `test-run.json` in production: **NONE**. Fixture infohash scan (a9615f..., dd3e23..., 5ac76a...): **0 hits**. Orphan aria2 pids 21064/28728/23384: untouched, still present.
- Installer untouched. No Git operations beyond read-only inspection.

## 4. AT-06 / release posture (unchanged, honest)

**AT-06 remains FAIL / not accepted for v1** - this task implements and live-verifies the missing Add-trackers capability only; detection/Redownload/Open-folder legs verified earlier (TASK 0.29/0.30/0.31). Reviewer re-acceptance pending. AT-01 remains PARTIAL (install leg NOT TESTED); AT-07/AT-10/AT-12/AT-13/AT-14 unverified; AT-11 BLOCKED (installer leg); AT-15 NOT RUN. D-031 lifecycle debt open. **Suite 894/894; release stays NOT GO.**

## 5. Remaining Add-trackers limitations (honest)

- Live `changeOption` applies only to the disposable engine's attached jobs in this verification (correct for the feature); no claim about other aria2 processes or production.
- The announce path is loopback-proven for the fixture swarm only; no external swarm proof.
- Persistence re-attach across a hard kill was not separately exercised this task (graceful close only); D-031 resume-matrix debt remains.
- Persisted rows created by the pre-fix build (Profile A's row with `IsPrivateTorrent=false`) were NOT migrated (out of scope, no authorization); Profile B proves the fixed path.
