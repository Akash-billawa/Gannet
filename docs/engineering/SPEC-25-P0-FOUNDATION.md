# SPEC-25-P0-FOUNDATION - 25-Feature Map & P0 Review Blocker Closure

Date: 2026-11-17. Authoritative spec on disk: `C:\Users\Akash\Downloads\Documents\Gannet 25 torrent features, checked and upgraded.pdf` (35 pages) and the repo copy `docs/Gannet_Torrents_Upgraded_Spec_Complete.pdf` (27 PDF pages / "Page N of 20" internal numbering, "Gannet Options › Torrents: upgraded spec", Nov 12 2026, checked against aria2 master 9e72735 / 1.37.0). Review findings source on disk: `C:\Users\Akash\Downloads\Gannet_Specification_Review_Report.pdf` (12 pages; also uploaded in the Gemini chat). Both were located in the user Downloads directory (they are NOT in the git repo). This document is the machine-readable companion that closes the P0 review blockers R1/R2/R3/R5/R6/R7 and lays the shared-system foundation phases 2-7 build on.

## Part 0 - Gemini acceptance chain
- TASK 0.70 (90-day metadata eviction, 3-mode follow-torrent, one-time seeding hint) - **ACCEPTED** by Gemini on 2026-11-17 (1,232/1,232, live eviction + hint verified). TASK 0.71 assigned immediately after.
- TASK 0.71 - this document + shared vocabulary + aria2c build-output fix + live `follow-torrent=mem` RPC readback.

## Part 1 - P0 review blockers (R1 / R2 / R3) and their closure

### R1 (W1) - Core vocabulary & extended hold-reason list (High Priority)
The review flagged: "Lane" governs queue behavior in features 5/10/20/22 without being defined; "Needs attention" used as a torrent destination without being listed in shared states; "Scan" used as a hold reason in the security feature but missing from the canonical list; "parked" undefined.
Closure: `TorrentSharedVocabulary.cs` + `TorrentPostureClassifier.cs` + `TorrentLaneManager.cs` implement the canonical 14-value `TorrentHoldReason` (adds `Scan=9`, `GateCooldown=13`), `TorrentOperationalPosture` (Parked / NeedsAttention defined), pure `Classify(...)`, and `TorrentQueueLane`/`TorrentLaneManager.HoldLane/ReleaseLane`. §Part 3 has the full tables.

### R2 (W2) - Machine-readable 7-phase build order & 12-step VPN story (High Priority)
The review flagged the 7-phase/7-gate order and the 12-step VPN recovery sequence existed only in low-resolution raster screenshots. Closure: `TorrentBuildOrder.Phases` (7 phases, machine-readable) + §Part 4 (this doc) for the 12-step VPN table with the forcePauseAll/forceShutdown rationale.

### R3 (W1) - Open questions gating the Observer (P0)
Review questions 1,2,3,4,7 about engine process topology, notification transport, live-vs-restart options and exit behavior. Closure grounded in Gannet's actual dual-process architecture: `TorrentObserverContract` in `TorrentSharedVocabulary.cs` (1500/5000 ms HTTP polling, 6 live per-torrent options, live globals minus disk-cache, stops managed aria2c on exit). §Part 5 has the settled answers.

## Part 2 - The 25 features (ordered map)
The upgraded spec is organized by settings sections rather than numeric F-IDs. The 25 named capability areas of the reviewed upgrade (the "25 torrent features, checked and upgraded"), in spec order, and their implementation status in this repo as of TASK 0.71:

| # | Capability (spec section) | Status |
|---|---|---|
| 1 | Connection encryption (plain / obfuscation / require-encrypted-payload) | implemented (TASK 0.x) |
| 2 | DHT / IPv6-DHT / peer exchange / LPD switches + UDP-tracker warning | implemented |
| 3 | Fallback trackers + excluded trackers (import, private-safe) | implemented (0.34/0.61) |
| 4 | Seed goals (5 modes: Don't seed / ratio / time / both / until-stop) | implemented |
| 5 | Seeding completion action (keep / remove-and-keep-files) | implemented (0.67/0.69) |
| 6 | Seeding detach-from-queue | implemented |
| 7 | Magnet metadata probe (45 s hint / 300 s cancel) + metadata cache | implemented (0.44/0.70) |
| 8 | Keep fetched metadata (`bt-save-metadata` / `bt-load-saved-metadata`) | implemented (0.70) |
| 9 | `.torrent` link handling 3-mode `follow-torrent` true/false/mem | implemented (0.70) |
| 10 | Presets (Default/Fast/Private/Seeder/Background) + line-speed | implemented (v1.1) |
| 11 | Per-torrent overrides + bulk edit | implemented (v1.1) |
| 12 | Apply-scope model (live / new-torrents / engine-restart detectors F1/F2) | implemented (0.42/0.43) |
| 13 | Speed schedule (weekday windows, alternate override) | implemented (0.52) |
| 14 | Adapter binding + Privacy Guard (`--interface`) | implemented (v2) |
| 15 | Disk cache + DHT routing-table path | implemented (v1.1) |
| 16 | Disk reserve / low-disk guard | implemented (v1.1) |
| 17 | Orphaned `.aria2` control-file tool | implemented |
| 18 | Watch folder for `.torrent` files | implemented (0.59) |
| 19 | Seed-existing-files (hash-verify before seeding) | implemented (0.60) |
| 20 | Redacted settings export / import | implemented (0.61) |
| 21 | Diagnostics Copy / health score | implemented |
| 22 | Preflight checks & destination guard (7 checks) | implemented (0.36/0.37) |
| 23 | Security/VPN guard + 12-step adapter recovery | shared foundation now (R3); full guard in F23 |
| 24 | Filename/path/content security scan hold (`Scan`) | shared reason now (R1); F24 scanner in Phase 6 |
| 25 | Resource budget (peer/RAM/open-file lint) + Gate | shared policy now (R1/R3); F25 lint in Phase 6 |

The shared-system foundation delivered in TASK 0.71 (hold reasons, posture, lane, gate, observer contract, build order) is the reusable substrate that features 23-25 build on; no existing feature's behavior was changed.

## Part 3 - Canonical 14-value TorrentHoldReason (R1)
```
None=0, UserPaused=1, QueueSlotWait=2, ScheduleHold=3, LowDiskReserve=4,
DiskFullError=5, VpnAdapterDown=6, ResourceBudgetHold=7, MetadataProbeWait=8,
Scan=9, TrackerFailureBackoff=10, IntegrityVerifyPending=11,
DoctorQuarantine=12, GateCooldown=13
```
Posture mapping (`TorrentPostureClassifier.Classify`):
- **Parked** (automatic, recoverable): QueueSlotWait, ScheduleHold, LowDiskReserve, ResourceBudgetHold, MetadataProbeWait, TrackerFailureBackoff, IntegrityVerifyPending, GateCooldown.
- **NeedsAttention** (user/hardware/security): DiskFullError, VpnAdapterDown, DoctorQuarantine, Scan (when flagged), any explicit `requiresUserIntervention`.
- Terminal states: Completed, Error, Stalled (and Cancelled→Completed). `isSeeding`→Seeding; `UserPaused`→PausedByUser.

## Part 4 - Machine-readable 7-phase build order (R2) & 12-step VPN recovery
7 phases (`TorrentBuildOrder.Phases`): 1 Shared System (Observer, Journal, HoldReason, Gate) → 2 Engine & Doctor Casebook (F1-F6) → 3 Configuration, Lineage & Linter (F7-F11) → 4 Diagnostics & Health Score (F12-F17) → 5 Automation, Rules & Storage Manager (F18-F22) → 6 Security, VPN Guard, Scanner & Resource Budget (F23-F25) → 7 End-to-End Verification.
Spec release phases (PDF p19-20): v1 corrected core (golden tests + acceptance 1-14), v1.1 power features (acceptance 15, preset switches never restart engine), v2 engine & inspection (two independent engines, export has no secret).

12-step VPN adapter-drop recovery (machine-readable):
1. Detect bound adapter IP lost (F23).
2. `forcePauseAll` (NOT plain pause) - skips tracker unregister while the interface is gone.
3. Set hold reason `VpnAdapterDown` on affected torrents.
4. Park affected lanes via `LaneManager.HoldLane(lane, VpnAdapterDown)`.
5. Wait for adapter rebind with backoff; do not delete payload.
6. Re-read adapter IP; verify it matches the configured bind.
7. Re-bind engine `--interface` on the torrent engine only (HTTP slot unaffected - R3 Q1/Q2).
8. Re-announce to trackers (fresh `event=started`).
9. Resume paused torrents via `LaneManager.ReleaseLane`.
10. Clear `VpnAdapterDown` hold; classifier returns Downloading/Parked.
11. If adapter stays down past threshold → escalate to `NeedsAttention` (AskFirst).
12. Audit one deterministic recovery line; never auto-delete payload files (Gate invariant).

`forcePauseAll`/`forceShutdown` are used instead of plain `aria2.pause` because a plain pause still performs tracker `event=stopped` unregister over a dead interface, which leaks the session to the tracker; the forced variant suspends without that unregister.

## Part 5 - Settled Observer questions (R3)
- **Q1/Q2** (one engine or several; do HTTP downloads share it?): dual-slot `SharedAria2Engine` - `Aria2EngineRole.Http` vs `Aria2EngineRole.Torrent`; the torrent slot carries F25 connection budget and F23 `--interface` bind without disturbing HTTP.
- **Q3** (WebSocket vs HTTP polling): aria2 pushes notifications over WebSocket only; Gannet's RPC client is loopback HTTP JSON-RPC (POST `/jsonrpc`, `system.multicall`). Observer uses explicit HTTP polling: 1500 ms active tick / 5000 ms idle tick.
- **Q4** (live vs restart options): exactly six per-torrent options change live without restart - `bt-max-peers`, `bt-request-peer-speed-limit`, `bt-remove-unselected-file`, `force-save`, `max-download-limit`, `max-upload-limit`. Live globals: `max-concurrent-downloads`, `max-overall-download-limit`, `max-overall-upload-limit`, `bt-max-open-files`, `log-level`. `disk-cache` is startup-only.
- **Q7** (does aria2 keep running when Gannet closes?): no - Gannet flushes `torrent-engine.session` and stops its managed child `aria2c.exe` on exit; rules/schedules/seeding/watchdog run while Gannet runs and reconcile on startup.

## Part 6 - Gate safety invariants (Section 4 / R3)
- `TorrentAutonomyLevel`: Off=0, AdviseOnly=1, AskFirst=2 (mandatory default for private torrents & destructive/restart), Automatic=3 (safe reversible actions only).
- `TorrentActionGatePolicy`: ≤1 automatic action per cool-down (default 300 s); daily cap 6/torrent/day; flap guard ≥3 oscillations in 600 s trips circuit breaker → NeedsAttention; private torrent downgrades Automatic to AskFirst; unconditional `CanDeletePayloadFiles == false`.

## Part 7 - Live RPC closure of the TASK 0.70 blocked leg
The `follow-torrent=mem` live readback that was environment-blocked in TASK 0.70 is now **closed**: `Gannet.Shell.csproj` stages `aria2c.exe`/`yt-dlp.exe`/`ffmpeg.exe` from `publish_out\` into the build output so a locally-built Shell always has the engine beside it. In a fresh disposable `--test-mode --test-profile` profile, a loopback `.torrent` job returned `aria2.getOption(gid)` → `follow-torrent='mem'` (gid `fff7a5ae77afcaf9`). Transcript: `evidence/task-0.71-2026-11-17/aria2-getOption-readback.txt`.

## Part 8 - R5 / R6 / R7 closures (authoritative TASK 0.71 spec)

### R5 (P1) - Windows-only v1 scope
"Gannet targets Windows; macOS and Linux are out of scope for v1." Windows-specific mechanisms per feature: Windows notification/overlay state API, NTFS hardlinks and `Zone.Identifier` alternate data stream, `MAX_PATH` handling, Windows `WIN_INVALID_PATH_CHARS` percent-encoding in tracker URLs, Windows Firewall rules for the local RPC listener, and process working-set / memory queries. These are deliberately not abstracted behind a cross-platform layer in v1.

### R6 (P1) - Journal sizing & polling-budget appendix (codified in `TorrentObserverSizingBudget`)
- Observer polling: `ActivePollIntervalMs = 1500`, `IdlePollIntervalMs = 5000` (HTTP JSON-RPC `system.multicall`, no WebSocket push).
- Journal database: `MaxJournalBytesPerTorrentPerDay = 65_536` (64 KiB) at default sampling; `MaxJournalDatabaseBytes = 50 * 1024 * 1024` (50 MiB) hard cap.
- Retention: `ThinAfterDays = 7` (per-event detail thinned to summaries after 7 days), `RetainSummaryDays = 30` (summaries kept 30 days).
- Live per-torrent `changeOption` whitelist (Section 3 Table 2, exact 6): `bt-max-peers`, `bt-request-peer-speed-limit`, `bt-remove-unselected-file`, `force-save`, `max-download-limit`, `max-upload-limit`.

### R7 (P2) - Consolidated 14-parameter starting-values tuning table
The spec's 14 "starting values" (design choices to tune on real swarms, not measurements), consolidated:

| Parameter | Starting value | Feature | Tune on |
|---|---|---|---|
| Metadata hint timeout | 45 s | F7 probe | slow trackers |
| Metadata hard cancel | 300 s | F7 probe | dead swarms |
| Backoff ladder | 1/5/30 min, 2 h, then daily | F2/F16 | tracker flaps |
| VPN adapter poll | 2 s | F23 | drop-detection latency |
| Preview cap | 4 MiB | F14 preflight | memory |
| Max files | 100,000 | F14 preflight | add latency |
| Max pieces | 2,000,000 | F14 preflight | aria2 memory |
| Peer-count high threshold | 30 | F15 | health signal |
| Choke detection window | 5 min | F15 | swarm behaviour |
| Dead-swarm idle | 24 h | F22 | stale rows |
| Speed-limit proximity | 5% for 60 s | F15 | user-cap feedback |
| Gate cool-down | 300 s | Gate | action frequency |
| Gate daily cap | 6 / torrent / day | Gate | runaway fixes |
| Flap guard | 3 in 600 s | Gate | oscillation |

## Honest notes
- Both authoritative PDFs were located on disk in `C:\Users\Akash\Downloads` and `C:\Users\Akash\Downloads\Documents\`: `Gannet_Specification_Review_Report.pdf` (12 pages) and `Gannet 25 torrent features, checked and upgraded.pdf` (35 pages). A repo copy of the upgraded spec lives in `docs/`. An earlier session note that only the chat copy existed is corrected here.
- The numeric F-IDs (F1..F25) are the review report's labeling; the on-disk spec uses section names. Part 2 maps the 25 capability areas in spec order.
- `TorrentPostureClassifier.Classify` takes the Core `TorrentLifecycleState` mirror of Shell's `DownloadState` (same integer values 0..8) so Core never depends on Shell; the Shell boundary maps by value.
- Suite after TASK 0.71: Core 1269/1269 + Installer 4/4, build 0 warnings/0 errors; production 13 rows, zero task-0.71 sentinel; no Git operations.
