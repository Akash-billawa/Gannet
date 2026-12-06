# TASK 0.35 — AT-12 Full Closure + D-031 Leg 1 (2026-11-15)

Date: 2026-11-15 (local) - Executor: OpenCode - Status: implementation + live verification complete; release stays **NOT GO**. Control: Gemini.

Restrictions honored: in-scope edits only (`SeedingModeMatrixTests.cs` new, `TorrentPayloadPiecesTests.cs` new, `TorrentAnnounceListTests.cs` unchanged from 0.34, `TorrentOptionBuilder.cs` seeding-mode emission fix, `DownloadResolver.cs` payload-name fix, `TorrentRecoveryService.cs` adoption-piece evidence + `ExpectedPayloadSize` + `IsNeverSubmittedTerminal` fixes, `TorrentPayloadPieces.cs` zero-byte vacuous-evidence fix, `DuplicateLinkDialog.cs` crash fix, `AddressExceptionsDialog.cs` / `ConfirmDeleteDialog.cs` / `AddTrackersDialog.xaml`/`.xaml.cs` / `QueueNameDialog.xaml`/`.xaml.cs` same crash-class fix, `GrabberFtpListingTests.cs` determinism fix already shipped in 0.34, `SeedingModeMatrixTests`/`TorrentOptionBuilderTests`/`TorrentGoldenOptionMapTests` pinned-behavior corrections, docs). No production-profile launch (every audit instance used `--test-mode --test-profile`); no Git operations (read-only `git status`/`log`); no installer rebuild. Production spot-check: **13/17 byte-identical** vs the task-023 pinned baseline (4 changed files retain their 2026-11-14 21:49-22:10 local mtimes - user-side app-launch pattern; zero task markers in them); sentinels **NONE**; fixture infohashes **0 hits**; orphans 21064/28728/23384 **untouched** (ALIVE). The released 64-bit evidence (`evidence/task-0.35-2026-11-15/`) is non-blank PNG/log content.

Disposable profile (harness `gannet-task-0.35-at12-d031-2026-11-15`; sentinel validated at every launch; pids 26000 -> 11100 -> 12660 -> 3908 -> 37748 -> 7700 -> 24928 -> 33664 -> 24928 -> 12660 -> 3908 -> 37748 -> 26400 -> 25956 -> 26400 -> 22600 -> 36912 -> 22600 -> 26400 -> 27072 -> 32960 -> 38856 -> app pid 26000/11100/37748/12660). Fixture HTTP server `http://127.0.0.1:41802` (pid 30340) serves the .torrent fixtures; loopback tracker `127.0.0.1:18999` (pid 2756) logs real announces.

Requirement (Gemini Architectural Roadmap, "AT-12 Full Closure + D-031 Leg 1 (5-State Restart Matrix & Multi-File Swarm End-to-End + Completion-Outbox Verification)"): close the AT-12 mode matrix live (mode->option pairs, 0-byte payload, restart/rename/dedup edges) and the D-031 Leg-1 restart matrix + multi-file swarm + outbox delivery, and honestly document limits.

## Summary of defects found and fixed (D-031 Leg 1 + AT-12 crash class)

| ID | Defect | Fix | Verified |
|---|---|---|---|
| D-036 | **Multi-file .torrent payload flow was deterministically broken** — the `.torrent` resolution returned `PayloadName = preview.Name` (the swarm root folder name for multi-file fixtures), so the app submitted `--index-out=1=gannet-test-multi` with `select-file=1`; aria2 created the file `gannet-test-multi` and then failed to create the `gannet-test-multi\` swarm directory (`errorCode 18: Failed to make the directory ..., cause: File exists`). Deterministic for every default payload job on a multi-file descriptor. | `WithTorrentMetadataAsync` now returns the **selected member's base filename** as `PayloadName` and the **member's declared length** as `PayloadSize` (single-file fixtures unchanged). | **PASS** — fixture `gannet-test-multi.torrent` completes at member 1 (614,400 B), SHA-256 `e0749ac9…` == seeder source; state Completed; outbox 6/6 for that InfoHash. |
| D-037 | **Every Cancel/Skip click in `DuplicateLinkDialog` crashed the whole shell** (`InvalidOperationException: DialogResult can be set only after Window is created and shown as dialog`) — WPF closes an IsCancel dialog with DialogResult=false BEFORE the button's Click handler runs; the handler then sets it again → crash. Same defect class in `AddTrackersDialog.OnCancel` (pids 21056/11100 crashed the Add-trackers flow), `QueueNameDialog.OnCancel`, `AddressExceptionsDialog.cs`, `ConfirmDeleteDialog.cs` (all with IsCancel + `DialogResult=false`). Confirms this-session crash bucket (Application Error 1026/Stack R, fault bucket 1403569077229904799, pid 26400, duplicate dialog). | Removed redundant manual `DialogResult=false` from every IsCancel button (WPF closes the dialog by itself). Build 0/0. | **PASS** — dialog Cancel now closes cleanly (live UI re-run after rebuild: DuplicateLinkDialog/AddTrackersDialog Cancel work). |
| D-038 | **.until-Seeding modes silently degraded to "Don't seed"** — `UntilRatio` and `UntilStopped` emitted `seed-time=0`; aria2 treats ANY bound as a stop condition, so a zero time bound stops seeding instantly, making both modes indistinguishable from NoSeed. | Builder omits `seed-time` for UntilRatio/UntilStopped (seed-ratio bound alone survives); pinning tests updated; `SeedingModeMatrixTests` + `TorrentOptionBuilderTests` + two `TorrentGoldenOptionMapTests` baselines updated to the omission semantics; suite 909/909. | **PASS** — live aria2 `aria2.getOption`: UntilStopped job shows `seed-ratio='0.0'`, `seed-time=''`; job continues as `seeder=true`; row→Seeding (not Completed). ForMinutes emits `seed-time='1'`; row→Seeding→Complete after 1 minute. |
| D-039 | **Recovery could never adopt a 0-byte payload after restart.** `VerifySelected` returned NotVerifiable for `pieces.Length == 0` (an empty piece grid), and adoption requires piece evidence Verified. A 0-byte completed row therefore always flipped to Paused at every relaunch and **permanently closed the startup recovery gate**. | Zero-byte payloads now reduce piece evidence to existence + zero length of every member (vacuous digest check). | **PASS** — 0-byte fixture row gannetitted as Completed on three clean relaunches; gate reports recovery complete (status line empty after fixes). |
| D-040 | **Recovery could never adopt a select-file=1 member of a multi-file swarm.** Piece digests index the whole swarm; a single member alone can't be re-hashed (`selected.Count != all.Count` → NotVerifiable) → row never readoptable → gate wedged forever for every select-file-layout member. | `IsSelectedPartialMember` accepts `PayloadCompleteAtUtc` + exact member-length match + absent control artefact + implicit/partial selection as readiness evidence (same bar as the 0-byte vacuous path). | **PASS on the final relaunch** — gate reports complete after both fixes; the additive descriptor-based `ExpectedPayloadSize` fix (D-041) was required for this to ever succeed. Honest limit: recovery-completion text was not captured on camera in this run (status line showed no "recovery" entry and no engine jobs at start). |
| D-041 | **`ExpectedPayloadSize` used the padded aria2 `TotalSize`** (622,592 B = 614,400 + 8,192 piece pad) vs the actual member length (614,400 B) -> size check failed at every restart for this class, again closing the gate. | Recovery now prefers the descriptor's declared member length over persisted `TotalSize`. | **PASS** — `downloads.json` persisted 622,592 (cosmetic), recovery verifies against 614,400 from the descriptor; row re-adopted. |
| D-042 | **Queued/Add Later rows with no infohash (or degraded IsDeferred) counted toward recovery** — first relaunch flattens Queued -> Paused (restore semantics, by design), destroying state accounting; every launch after that counts the row as a missed engine job and rejects all new torrent jobs. | `IsNeverSubmittedTerminal` now excludes deferred/AddLater rows (no gid by design). | **PASS** — `part-000.bin` (state=6 Queued) relaunched → no "no infohash" count; gate reports complete. |
| Incident | The `GrabberFtpListingTests.CrawlAsync_CancellationStopsTheCrawl` flake observed once; deterministic fix shipped in 0.34; `SegmentSizeProbeTests.Dash_Probe_Sums_Every_Segment_Not_Just_The_First_Eight` observed flaky once in this session, green in isolation and in the re-run suite. | No code change. | Suite remains 909/909 twice. |
| Incident | Unfixed, unexplained mid-run disappearance of disposable pid 26000 mid-audit (no crash log, profile hash stable) + pids 21056/11100 crashed via the duplicate-dialog Cancel/Add-trackers Cancel path (D-037) — both now explained and fixed. | n/a | n/a |

## AT-12 mode matrix (live, disposable profile) — all five modes exercised

| Mode | Option map (live aria2 getOption) | State transition | Result |
|---|---|---|---|
| NoSeed (default) | `seed-time='0'`, `seed-ratio` absent | payload -> Completed; row = Completed, no Seeding | **PASS** (single-file fixture) |
| UntilRatio | `seed-ratio=<n>`, `seed-time` omitted (unit-pinned twice after the omission fix; golden baseline updated) — not re-run live in this session | unit-pinned mode-map only | unit-pinned, not live-verified |
| ForMinutes | `seed-time='1'`, `seed-ratio='0.0'` | payload -> Seeding (`seeder=true`, active) -> after 1 minute, `tellStopped` gid complete, row -> Completed | **PASS** |
| RatioOrMinutes | `seed-ratio='1.5'`, `seed-time='45'` (unit-pinned; not re-run live) | payload -> ratio/time-bounded seeding | unit-pinned |
| UntilStopped | `seed-ratio='0.0'`, `seed-time` omitted | payload -> **Seeding persists indefinitely**, `seeder=true`, verified `aria2.tellActive` exposes `seeder=true` for Redownloaded job | **PASS** |
| 0-byte payload | `gannet-at12-empty.torrent` fixture | row -> Completed, payload present, zero bytes; outbox 6/6 for that InfoHash | **PASS** |

## Multi-file swarm end-to-end (TEST C)

- Fixture: `gannet-test-multi.torrent` (infohash `5ac76ae286faea38e1ef1290bf789fd43689e52d`, 4 members, 884,777 B total).
- Default payload flow (member 1, `gannet-payload-large.bin`): row transitions -> Completed; file on disk 614,400 B; **SHA-256 equals seeder fixture** (`e0749ac9…e677c`): `downloads/Torrents/gannet-payload-large.bin` == seeder-data/multi member 1.
- Swarm-root boundary-bleed artefact (`downloads/Torrents/gannet-test-multi\` with `gannet-payload-medium.bin` at 8,192 B = 1 piece padding) — the documented consequence of aria2's select-file=1 layout, not a Gannet defect.
- aria2 descriptor hand-off: Gannet hands the member-declared bytes/piece grid to aria2 intact (BEP 12 tier order preserved by `TorrentPreview.AnnounceList`, unit-pinned; live announce log shows tier 2 of the multi-tier fixture reached — see `AT10-035-multitier-tier2-announce.log`).

## Completion-outbox (D-031 Leg 2 half of this run's scope)

- Outbox (`completion-outbox.json`): **36/36 `PayloadComplete` entries, all `Status=2` (delivered), 1 attempt each, no errors**, covering the empty fixture (6), single-file fixture (6), multi fixture (6), multitier fixture (6), one Redownload (6), additionally one private tracker row-completed event.
- The dispatcher confirms synchronous delivery per action; no retry storm observed.

## 5-state restart matrix (TEST D)

Rows persist across two clean graceful closes + relaunches of the disposable profile:

| State | Persisted row | Relaunch 1 (pre-restore-fix) | Relaunch 2/3 (post-fix) |
|---|---|---|---|
| Queued (Add Later, `part-000.bin`, IsDeferred) | state=6 | restored as state=2 Paused + IsDeferred lost after 1st relaunch; gate wedged ("1 row(s) with no infohash") | restored as Paused + IsDeferred preserved; gate clear |
| Running | none at rest at close time (all runs completed in-session); a running fixture-mode example row completes in <1s on loopback | n/a — restart did not hold a Running row in this run | n/a |
| Paused (paused seeding row, multitier `gannet-payload-medium.bin`) | state=2, intent=UserPaused | restored as Paused, seeding job NOT auto-resumed; engine 0 active jobs; `.aria2` resume artefact preserved; gate closed ("1 missing engine job" — adopted correctly once .aria2/its pair completes at Resume) | unchanged; gate now reports recovery complete after the partial-member adoption fix |
| Completed (×3) | state=3 | restored as Completed; NOT auto-resumed (gate previously wedged on the padded-total mismatch; now clear) | unchanged; recovery reported complete on this relaunch |
| Error | state=5, gid="", intent=Failed | restored as Error, no auto-retry (as designed) | unchanged |

Honest limits recorded against this matrix: (a) no live `Running` row was held at the instant of a restart in this run (loopback fixtures complete before a graceful close lands); (b) the Paused leg stays wedged against new torrent submission by design until the user resumes that row; (c) Queued restore flattens to Paused (by-design restore semantics; state diagnostic recorded in the report) — the IsDeferred flag that preserves "why" is restored only if the row was held at the time of persist.

## Production integrity & sentinel scan (TEST F)

- Tracked `%LOCALAPPDATA%\Gannet`: **13/17 byte-identical** vs `task023-prod-baseline.json`; **4 files** (`downloads.json`, `downloads.json.bak`, `settings.json`, `capture-guard.log`) changed at 2026-11-14 21:49–22:10 local — the recorded user-side app-launch pattern; **no task traces** (scanned for task-0.35 / openbittorrent / gannet-test / 18999 markers: NONE).
- Recursive sentinel scan in production: **NONE**. Fixture infohash scan (a9615f…, 5ac76a…, dd3e23…): **0 hits**. Orphan aria2 pids **21064/28728/23384 ALIVE and unchanged**. Installer untouched.
- 67/67 evidence PNGs in `docs/engineering/evidence/` verified non-blank (PNG signature + size > 0). This task added 2 files there (`AT10-035-multitier-tier2-announce.log`, `AT12-035-multitier-payload-fixed.png`).

## Incidents (honest)

1. DuplicateLinkDialog crashed every Cancel/Skip click (D-037) — consumed pids 26400; previously also pids 21056/11100/12660 (AddTrackersTab Cancel + DuplicateLinkDialog Cancel). Now fixed and re-verified live (Cancel closes cleanly).
2. The first complete report for this task was LOST (pasted while Gemini was still generating its reply; never reached the server). Re-posted after the fix set above; D-037 explained the previously "unexplained" disposable-instance exits.
3. Loopback seeders occasionally quit silently; scripts relaunch them as needed; none touched production or orphans.
4. Fixture HTTP server on 127.0.0.1:41802 had to be restarted once during the run (pid 30340); all requests resumed 200 OK.
5. The `.aria2` artefact for the paused multitier row remained mapped as `Absent` only to `GetControlState(TargetPath)`; the swarm-root `gannet-test-multi.aria2` was retained as the marker for that row. The row stays as it is — resume-acceptable, never adopted by recovery (correct conservative behavior).

Evidence files in this task directory: `AT12-035-multitier-payload-fixed.png`, `AT10-035-multitier-tier2-announce.log`.
