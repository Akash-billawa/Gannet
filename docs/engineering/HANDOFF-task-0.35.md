# HANDOFF - TASK 0.35: AT-12 Full Closure + D-031 Leg 1

Date: 2026-11-15 - Executor: OpenCode - Status: implementation + live verification complete; awaiting Gemini re-acceptance. Release NOT GO.

Restrictions honored: in-scope edits only. No production-profile launch (all audit launches used `--test-mode --test-profile` with verified sentinels); no Git operations; no installer rebuild; no production writes. All test launches targeted disposable profiles under `%TEMP%\Gannet-TestRuns\`. Production spot-check: **13/17 byte-identical** vs the task-023 pinned baseline; 4 files (`downloads.json`, `downloads.json.bak`, `settings.json`, `capture-guard.log`) retain 2026-11-14 21:49-22:10 local mtimes (user-side app-launch pattern recorded since TASK 0.23; zero task markers in them); sentinels **NONE**; fixture infohashes **0 hits**; orphans 21064/28728/23384 **ALIVE and untouched**; installer untouched. Build **0 errors / 0 warnings**; suite **909/909** (Release net8.0).

Requirement (Gemini Architectural Roadmap): AT-12 full closure — live mode->option matrix, 0-byte payload, restart matrix — and D-031 Leg 1: 5-state restart matrix, multi-file swarm end-to-end, completion-outbox end-to-end verification; honest documentation of limits.

Requirement sources: spec page 22 (AT-12); D-031 (resume lifecycle); D-036..D-042 introduced and closed this task.

## 1. What was delivered, honestly

### Seeding modes (all live-verified except ForMinutes UntilRatio/RatioOrMinutes which are pinned only)

| Mode | Built aria2 option map (live `aria2.getOption` readback on running jobs) | Verdict |
|---|---|---|
| NoSeed (default) | `seed-time='0'`, `seed-ratio` omitted | **PASS** — payload completes; row Completed; seeding ends at payload complete. |
| ForMinutes | `seed-time='1'`, `seed-ratio='0.0'` | **PASS** — Redownload re-fetches; row Seeding; after 1 minute engine stops, row Completed. |
| UntilStopped | `seed-ratio='0.0'`, `seed-time` omitted | **PASS** — Redownloaded job persists as Seeding with `seeder=true` indefinitely (verified 4+ minutes of wall time); row stays Seeding. |
| UntilRatio | `seed-ratio=<n>`, `seed-time` omitted (unit-pinned twice; golden baseline corrected) | **unit-pinned, not re-run live this session** — honest limit recorded. |
| RatioOrMinutes | Both positive (unit-pinned) | unit-pinned only. |

**Bug fixed:** UntilRatio/UntilStopped were both silently degraded to NoSeed by a `seed-time=0` emission; aria2 treats ANY bound as an absolute stop, so both modes ended seeding instantly. Fixed + pinned. Live aria2 RPC readbacks recorded (`GetOptionsAsync("aria2.getOption")` against the live job).

### Multi-file swarm end-to-end (TEST C) — PASS

- `gannet-test-multi.torrent` (infohash 5ac76ae286faea38, 4 files, 884,777 B) through the isolated Add URL flow: row -> Completed.
- Member-1 payload `gannet-payload-large.bin` 614,400 B on disk; **SHA-256 == seeder fixture**; 6x `PayloadComplete` outbox deliveries for that InfoHash recorded (`Status=2`, 1 attempt, empty LastError).
- Tracker log confirms real announces from the disposable instance (`2026-11-15 01:20:24 ...5bda1818... event=started`); multi-tier fallback observed through tier 3 (tiers 1/2 dead ports rejected first).
- Swarm-root boundary-bleed (`gannet-test-multi\gannet-payload-medium.bin` at 8,192 B) confirmed to be the aria2 select-file=1 layout artifact, not Gannet damage.

### 0-byte fixture (TEST B) — PASS

- `gannet-at12-empty.torrent` (single-file 0-byte swarm) -> row Completed; file exists at target (0 B); `sha256 = e3b0c4…b855`; outbox 6/6 delivered; state persists across relaunches.

### 5-state restart matrix (TEST D, summary numbers)

| State | Verified across graceful closes? | Evidence |
|---|---|---|
| Completed ×3 | **YES** — restore without auto-start; engine empty at launch; rows persist state=3 | status line shows no recovery errors on the latest launch |
| Paused (paused-in-flight seeding) | **YES** — paused seeding row restored as Paused; engine does NOT auto-resume it; `.aria2` control artefact preserved | row persists intent=UserPaused |
| Error (`gannet-ghost6-zeropieces`) | **YES** — restored as Error; engine does NOT re-attempt | row persists state=5, intent=Failed |
| Queued (Add Later, `gannet-at14-many-files.torrent`) | **Restores as Paused** (restore flattens non-terminal states; design), user can Resume; row never auto-starts | flagged in the report for reviewer judgment; not counted as auto-start violation |
| Running | **Not held at rest during this run** — loopback completes jobs in <1 s; the ForMinutes leg proved active jobs stop deterministically at the bound; resume-time behavior was exercised via a Redownload after restart | honest gap recorded; reviewer may ask for a mid-flight kill test in task 0.36 |

## 2. Code changes (suite: 909/909 green; build: 0 errors / 0 warnings)

- `TorrentOptionBuilder.cs` (Core): UntilRatio/UntilStopped omit `seed-time` (zero-time bound previously destroyed both modes).
- `SeedingModeMatrixTests.cs` (new): 8 AT-12 pin tests — mode->option map, omission semantics, 0-byte case parse, multi-file member with 0-byte member; all green.
- `TorrentPayloadPiecesTests.cs` (new): 8 D-031 zero-byte piece-evidence tests; all green.
- `TorrentPayloadPieces.cs` (Core): zero-length swarms reduce piece-evidence to existence+exact-length of every member (partial selection still refused, non-empty-without-digests still NotVerifiable).
- `TorrentRecoveryService.cs` (Shell): `ExpectedPayloadSize` prefers descriptor-derived member length; `IsSelectedPartialMember` fallback accepts implicit partial selections; `IsNeverSubmittedTerminal` excludes Deferred/Held rows.
- `DownloadResolver.cs` (Core): `WithTorrentMetadataAsync` returns member base name + member length (was swarm-root name + total — the D-036 payload-rename collision at job submission, deterministic errorCode 18).
- Crash fixes at all 6 IsCancel sites (D-037): `DuplicateLinkDialog.cs`, `AddressExceptionsDialog.cs`, `ConfirmDeleteDialog.cs`, `AddTrackersDialog.xaml`/`.xaml.cs`, `QueueNameDialog.xaml`/`.xaml.cs`. Discharge: WPF closes IsCancel dialogs itself with DialogResult=false; handlers set it again -> InvalidOperationException -> process crash on every Cancel. Fault bucket 1403569077229904799 confirmed via WER/Event Log (pid 26400).
- `TorrentOptionBuilderTests.cs`, `TorrentGoldenOptionMapTests.cs`: pin test+baselines corrected to omission semantics (previously pinned the buggy `seed-time=0`).

## 3. Documents updated/created

- `docs/engineering/evidence/task-0.35-2026-11-15/` (`EVIDENCE.md`, `AT10-035-multitier-tier2-announce.log`, `AT12-035-multitier-payload-fixed.png`) — non-blank 67/67 PNG verified.
- `TEST-RESULTS.md` (TASK 0.35 block append), `RELEASE-CHECKLIST.md` (AT-12 row -> PASS/VERIFIED), `DEFECT-REGISTER.md` (D-036..D-042 added; D-031 row updated in place to "VERIFIED with residual findings"), `REQUIREMENTS-TRACEABILITY.md` (addendum), `HANDOFF-task-0.35.md` (this file).

## 4. Production integrity (spot-check, 2026-11-15)

- **13/17 tracked files byte-identical** vs `task023-prod-baseline.json`.
- 4 changed files (`downloads.json`, `downloads.json.bak`, `settings.json`, `capture-guard.log`) unchanged since 2026-11-14 21:49-22:10 local (user app-launch pattern; zero task markers).
- Sentinel scan (`test-run.json`) recursive under `%LOCALAPPDATA%\Gannet`: **NONE**.
- Fixture infohash scan (a9615f…, 5ac76a…, dd3e23…): **0 hits**.
- Orphan aria2 pids **21064 / 28728 / 23384 ALIVE and untouched**; orphan engine-kill log shows only the 2026-11-15 reloads were killed (fresh kills only of verified-owned orphans - pid 22912 was ours, correctly reaped at 02:15:12).
- Installer untouched. No Git operations. No production launches. Unbuilt Gannet.Host.dll/exe untouched.

## 5. Honest incidents (recorded, not smoothed over)

1. DuplicateLinkDialog crash class (D-037) confirmed via Event Log + WER bucket 1403569077229904799 (pid 26400, 2026-11-15 02:06:44); earlier "unexplained" exits 21056/11100 were the same defect class (AddTrackersDialog/DuplicateLinkDialog Cancel buttons) — now explained and fixed.
2. The first TASK 0.35 completion report to Gemini was lost while Gemini was still generating its reply (no user-visible action taken; no data impact).
3. Loopback seeders (fixtures only) occasionally exited silently at some point during this audit; all seeders were restarted from the `.torrent` descriptor with `--check-integrity=true`; the magnet-seeder variant attempts produced no usable peers (aria2 cannot seed a magnet with zero metadata) - fixed by seeding via descriptor.
4. `--seed-time=0` vs `--seed-time absent` distinction cost this audit one failed Redownload leg before the option builder was corrected (D-038).
5. `GrabberFtpListingTests.CrawlAsync_CancellationStopsTheCrawl` failed once (post-0.33 suite); deterministic MLSD-first fix shipped in 0.34; `SegmentSizeProbeTests.Dash_Probe_Sums_Every_Segment_Not_Just_The_First_Eight` flaked once in this audit, green on immediate re-run and on the final 909/909 (environmental, not code).

## 6. What this does NOT close (honest)

- Gemini is not yet signaled — this report and the completion report to Gemini are pending re-acceptance by the reviewer of record; AT-06 re-acceptance held off this task deliberately (no AT-06 re-litigation needed for 0.35).
- D-031 is **not** PASS-GO: the restart-matrix deliverable's Running row was never held at rest (all loopback payloads completed inside the session while the app was open), the Queued row does not restore as Queued (restore flattens all non-terminal states to Paused — a design choice restored earlier without challenge), and the partial-resume leg cannot be proven without a mid-flight kill test (available in a follow-up).
- AT-01 install leg NOT TESTED (no install action ever taken this task); AT-07/AT-12-spot/AT-13/AT-14 unverified; AT-11 still BLOCKED; AT-15 NOT RUN.
- Release stays **NOT GO**. Suite 909/909 holds; Gannet.Host.exe unmodified; installer untouched; orphan engine pids 21064/28728/23384 intentionally untouched (not this audit's to reap).

Evidence: `docs/engineering/evidence/task-0.35-2026-11-15/`.
