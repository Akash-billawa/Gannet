# Gannet — Master Roadmap & Remaining Implementation Plan

**Target Architecture:** Gannet (High-Performance Internet Download Manager & Hybrid Engine)  
**Current State Milestone:** TASK 0.82 (Smart Scheduler F19) Complete · Effective Caps Resolver (C1) Active · Test Suite: **1,939 tests passing** · Packaging: Release `SetupGannet.exe` v1.0.0.  
**Reviewer & Governance Authority:** Qwen Architecture Reviewer (Spec-Freeze & Verification Protocol)  
**Downstream Executor:** OpenCode / Peer Agent Team  
**Code Audit:** November 29, 2026 — source-only audit; 12 tasks were partially implemented. Four are now resolved/implemented on 2026-11-29 (0.90, 0.91, 0.93, 0.99); 8 remain partial (§1A).  
**Date:** November 22, 2026  

---

## 1. Executive Summary & Current Foundation

Gannet has successfully completed the foundation and hardening phases up through **TASK 0.82**:
1. **Core Download Engine:** Multi-segment HTTP/HTTPS/FTP chunking, dynamic connection splitting, resume support, bandwidth limiter, and thread-pool pacing.
2. **Streaming Media Pipeline:**
   - **DASH (MPD / fMP4):** Pure ISO-BMFF fragmented MP4 remuxing + Media Foundation fallback, automatic token/query string stripping on CDN rate-limiting (503/403 fallback to clean segment URLs), wildcard session cookie support, and connection pacing.
   - **HLS (M3U8 / TS & fMP4):** AES-128 segment decryption, fragmented MP4 and MPEG-TS stream-copy auto-remuxing to standard `.mp4` via bundled `ffmpeg.exe`, and clean URL fallback.
   - **Category Routing:** Strict isolation ensuring all video streams land in `C:\Users\<User>\Downloads\Videos` (resolving the dictionary collision between TypeScript `.ts` and MPEG transport stream `.ts`).
3. **BitTorrent Subsystem (Spec-Complete):** Dual-slot aria2 engine architecture, metadata probing, peer/tracker inspector, magnet link resolver, selective file download, priority piece selection, and durable journal recovery.
4. **Intelligent Queue & Governance Layer:**
   - **F5 Queue:** SQLite-backed queue manager with lane management and score prioritization.
   - **F7 Live Settings & F9 Profiles:** Atomic versioned configuration store, live engine option appliers, and profile switching with crash hysteresis.
   - **C1 Effective Caps Resolver:** Multi-tier contributor model (`HARD`, `MEDIUM`, `SOFT`) resolving minimum constraints with trailing debouncing and restart reconciliation.
   - **F21 Seeding Manager:** Ratio-based and time-based seeding goals with zero-compromise stop conditions.
   - **F19 Smart Scheduler:** Time-windowed cap contributor with DST-safe evaluation (spring forward / fall back idempotency) and power-resume re-evaluation.

---

## 1A. Half-Completed Tasks — Code Audit (November 29, 2026)

This list was derived from source code only (no `.md` or evidence files were used). A task is listed as **half-completed** when its model/store/service/panel/actuator exists in `src/` but at least one required runtime path is unwired, stubbed, or a specified capability is absent. Tasks whose code is wired end-to-end for their shipped scope are deliberately omitted (per request).

| # | Task / Feature | What exists in code | What is missing / non-functional |
|---|---|---|---|
| 0.82 | F19 Smart Scheduler | `ScheduleEngine`, `ScheduleStore`, `SchedulerCapContributor`, `SchedulePanel`, `ScheduleWindowEditor` | **Driver wired 2026-11-30:** `SettingsService` sets `Scheduler.Enabled = true` and runs `OnTick()` on a 60 s timer; add/edit window ships. `SchedulerDriverWiringTests` + `ScheduleEditorUiTests` green. Remaining: verify power-resume/on-power event coverage in a live soak |
| 0.83 | F18 Rules Engine | `RuleEvaluator`, `RuleStore`, `RulesContributor`, `RulesService.Apply` actuator, `RulesPanel` + `RuleEditorWindow` | **Driver wired 2026-11-30:** `RulesHost` evaluates/applies on the existing engine poll, `WindowsEnvironmentFactProvider` supplies adapter/metered/battery/foreground facts, and the persisted master now activates at startup. Lane/hold wired 2026-12-05: the observation now carries the row queue and a known `None` hold for active jobs. Remaining gap: evaluation only runs while a torrent is being polled |
| 0.84 | F25 System Watchdog | Connection-budget brake, SOFT contributor, engine-poll wiring, working-set sampler | **Memory ladder wired 2026-11-30 (Cycle 1 P1-3):** `WatchdogHost` samples live `Environment.WorkingSet` bytes with exception-safe fallback; `WatchdogHostTests` cover escalation and safe degradation. Disk-free telemetry/advisory wired 2026-12-05 (profile volume, `watchdog.disk_pressure`, no brake/hold). Remaining: gateway RTT and a real disk policy |
| 0.85 | F4 Adaptive Peers | Seed-ratio/upload-balance concurrency ladder, SOFT contributor | No per-peer RTT measurement, choke/disconnect, slot reallocation, or hash-ban; global throttle only |
| 0.86 | F12 Health Score | Score evaluator, badge, panel, on-demand piece availability | Tracker health/scrape consensus and swarm-age factors are always `Unknown` |
| 0.87 | F6 Piece Priority | RarestFirst + HeadTail `bt-prioritize-piece` apply through Gate | Strict Sequential mode not implemented (deferred) |
| 0.88 | F2 Self-Healing Swarm | Stall detection, tracker substitution, circuit break | No DHT bootstrap rotation / routing-table checks; PEX/LSD advisory only, no recovery action |
| 0.89 | F23 VPN Guard | Adapter-loss detection, Gate-routed pause/resume/full restart | 200 ms killswitch not implemented (full engine restart >1 s); no socket/interface-level binding. Always-visible latency badge added 2026-12-05 |
| 0.90 | F24 Antivirus Scanner | Gate-routed scan/quarantine, custom-command execution, real process host | **Resolved 2026-11-29:** Defender runs — `ScanRequest.ExecutablePath` carries the resolved `MpCmdRun.exe` and the host starts it with `ArgumentList` `-Scan -ScanType 3 -File <path>`; a real local invocation returned exit 0 |
| 0.91 | F13 Variant Picker | Pre-download picker, selection persistence in `Dash*Id` fields | **Implemented 2026-11-29:** video-rendition list; DASH language/label read from the MPD; HLS `EXT-X-MEDIA` audio/subtitle metadata + subtitle sidecar download; picker shown on the held row; changing a variant on a running row is an explicit restart. In-place mid-stream switching stays impossible (aria2 cannot swap a stream) |
| 0.93 | F15 DVR Recorder | Live HLS + live DASH recorder | **Implemented 2026-11-29:** rolling recording — bounded manifest refresh, new segments appended to one file, Record / Stop & Save, ENDLIST / manifest-static / max-duration stops. DASH records dynamic-MPD window segments as fMP4 and muxes video+default audio once at Stop & Save through the shipped `DashMuxer`; fixed-rendition, first Period, explicit-timeline only |
| 0.99 | F29 Native Toast | Real WinRT toast emission, registration/history readback | **Verified 2026-11-30:** four real OS buttons clicked (Open in Gannet / Open File / Open Folder / Delete); args read from `Windows.UI.Notifications.ToastActivatedEventArgs.Arguments` and validated against emitted ids. Unpackaged delivery needs a Start Menu shortcut with the AUMID and an explicit process AUMID; the installer now stamps it, and `packaging/register-test-toast-shortcut.ps1` does the same for debug builds |

### Code evidence and required follow-up

1. **0.82 F19 Smart Scheduler (DRIVER WIRED 2026-11-30)** — `src/Gannet.Shell/SettingsService.cs:99-102` sets `Scheduler.Enabled = true` and drives `ScheduleEngine.OnTick()` on a 60 s timer in the shipped composition root; `ScheduleWindowEditor` ships and `SchedulerDriverWiringTests` / `ScheduleEditorUiTests` pass (38/38 with the rules tests). Outstanding soak verification: power-resume re-evaluation under a real sleep/wake cycle.
2. **0.83 F18 Rules Engine (DRIVER WIRED 2026-11-30)** — `RulesHost` is constructed by `SettingsService` and driven from `DownloadManager.RulesPollHook` (the existing narrow-key `TellStatusAsync` poll, no new RPC or timer); it runs `Evaluate` → `Apply` → `PublishContribution` on a serialized worker behind a 5 s settle gate. `WindowsEnvironmentFactProvider` supplies adapter type, metered, AC/battery and foreground-process facts with a 5 s cache. `RulesService.ActivatePersistedIfEnabled()` re-enables a persisted master at startup (a missing `rules.json` stays OFF). `RulesPanel` opens the shipped `RuleEditorWindow` for create/edit. Journal kinds now include `rules.evaluation`, `rules.triggered`, `rules.cleared`, `rules.decision` alongside flag/gate/dry-run rows. Lane/hold wired 2026-12-05: the poll observation now passes `LaneId: row.Queue` and a known `None` hold for active jobs; the provider remains a fallback. Remaining gap: evaluation only happens while a torrent poll is running, so an environment-only rule cannot fire with no active transfer.
3. **0.84 F25 Watchdog (MEMORY + DISK SIGNAL 2026-12-05)** — `src/Gannet.Shell/WatchdogHost.cs` now supplies live working-set bytes via an injectable sampler defaulting to `Environment.WorkingSet`, with exception-safe `null` fallback and no leaked handles; `WatchdogHostTests` prove escalation above threshold and safe degradation. Disk-free telemetry/advisory wired 2026-12-05: `ResourceSnapshot.AvailableDiskBytes`, a panel signal, and `watchdog.disk_pressure` when below `DiskReserveBytes`; it deliberately does not brake or hold. Remaining: gateway-RTT signal and a real disk policy; `WatchdogConfig.MemoryBudgetBytes` threshold tuning remains owner-configured.
4. **0.85 F4 Adaptive Peers (PARTIAL)** — `src/Gannet.Core/Balance/BalanceModel.cs:117` discloses "no peer ban, no forced choke, no RTT, no per-torrent writes"; the implemented ladder is seed ratio + upload balance + active count, contributing only `max-concurrent-downloads`.
5. **0.86 F12 Health Score (PARTIAL)** — `src/Gannet.Core/Health/HealthModel.cs:173-176` states tracker health and swarm age are `Unknown`; only seed, transfer, connection, and progress factors are measured.
6. **0.87 F6 Piece Priority (PARTIAL)** — `src/Gannet.Core/PiecePriority/PiecePriorityModel.cs:135` and `PieceMode` contain only `RarestFirst` and `HeadTail`; strict Sequential is deferred.
7. **0.88 F2 Self-Healing Swarm (PARTIAL)** — `src/Gannet.Core/SwarmRecovery/SwarmRecoveryModel.cs:134` declares DHT routing-table/bootstrap rotation an aria2 CANNOT and advisory-only; `RecoveryAction` has only `SubstituteTrackers` and `CircuitBreak` (no PEX/LSD action).
8. **0.89 F23 VPN Guard (PARTIAL)** — `src/Gannet.Core/VpnGuard/VpnGuardModel.cs:81-86` states the 200 ms killswitch is not achievable in v1 and closure is a full process restart; no per-connection/interface binding exists. The panel now carries an always-visible latency badge and the tool catalog repeats the >1 s disclosure (2026-12-05).
9. **0.90 F24 Scanner (RESOLVED 2026-11-29)** — `ScanRequest.ExecutablePath` carries the resolved `MpCmdRun.exe` (`src/Gannet.Core/Scanner/ScannerService.cs:81-90`) and `RunScannerProcessAsync` starts that path with `ProcessStartInfo.ArgumentList` (`src/Gannet.Shell/DownloadManager.cs:4605`). Verified against the real executable (`MpCmdRun.exe -Scan -ScanType 3 -File <file>` → exit 0) and by `Scanner_DefenderInvocation`.
10. **0.91 F13 Variant Picker (IMPLEMENTED 2026-11-29)** — `VariantEnumeration.Videos` + a video list in `VariantPickerPanel`; `DashManifestParser` now passes `lang`/`label` through; `VariantMetadataHelper` enumerates HLS `EXT-X-MEDIA` audio/subtitle entries with NAME/LANGUAGE/DEFAULT and the panel lists display labels. The File Info flow does one bounded manifest read and shows the picker on the held row; a switch on a running row restarts the stream (`DownloadManager.SwitchStreamVariantAsync`) because aria2 cannot swap a live stream. HLS subtitle ids are downloaded as a sidecar through the text-track row path.
11. **0.93 F15 DVR (IMPLEMENTED 2026-11-29)** — `HlsDownloader.RecordLiveAsync` re-reads the live media playlist on a bounded interval and appends new segments to one file; `DashLiveRecorder` does the same for a dynamic MPD through `DashManifestParser.Parse(..., allowDynamic: true)`, using Number/Time segment identity to append only new window entries into an fMP4 track and muxing video+default audio once at Stop & Save with the shipped `DashMuxer`. `DvrHost` picks the recorder by URL, owns the session, and `StopRollingAsync` implements Stop & Save. Journal records `rolling` and the real stop reason (`user_stop` / `playlist_ended` / `manifest_static` / `max_duration`). Limits: fixed rendition, first Period only, explicit SegmentTimeline (r>=0) or SegmentList; open-ended r=-1 and DRM are refused.
12. **0.99 F29 Native Toast (LIVE-VERIFIED 2026-11-30)** — `WinRtToastService.BuildToastXml` emits four foreground actions (Open in Gannet, Open File, Open Folder, Delete). A real Notification Center click supplies `Windows.UI.Notifications.ToastActivatedEventArgs.Arguments` (not the app-model `Argument`; the old cast dropped every button), validated by `NativeToastFacts.ParseActivation` against ids this run emitted before `MainWindow` opens or deletes the row's own `TargetPath`. Windows 11 renders unpackaged toasts only with a Start Menu shortcut carrying `Gannet.DesktopApp` plus `SetCurrentProcessExplicitAppUserModelID`; the installer stamps both app shortcuts, and `packaging/register-test-toast-shortcut.ps1` stamps a debug exe. Emitted toasts are rooted until activation or dismissal so the handler is not collected and dead entries do not accumulate. All four buttons were re-verified on the installed production build 2026-11-30, and the installer's smoke/verify pass now asserts the stamped AUMID.

**Not listed (no partial state found in code):** 0.92 F14 audio extraction, 0.94 F22 site grabber, 0.95 F17 responsive toolbar, 0.96 F26 speed graph, 0.97 toast preferences, 0.98 soak harness — each is wired end-to-end for its current declared scope.

---

## 2. Remaining Roadmap — Namespace A (Governance / Readiness Table)

The following capabilities are specified under **Namespace A** in `docs/engineering/FEATURE-ID-LEGEND.md` and are to be executed under Qwen's freeze-and-bind protocol.

```
+-----------------------------------------------------------------------------------+
|                           C1 Effective Caps Resolver                              |
+---------------------+-------------------------------+-----------------------------+
|   HARD Constraints  |      MEDIUM Contributors      |      SOFT Controllers       |
|  (User & Profiles)  |  - F19 Scheduler (Partial)    |  - F4 Adaptive Peers (Partial) |
|                     |  - F18 Rules Engine (Partial) |  - F25 Watchdog (Partial)   |
+---------------------+-------------------------------+-----------------------------+
```

### Phase 1: Automation & Environmental Adaptability (Immediate Next Tasks)

#### Task 0.83: F18 Rules Engine (Automation / MEDIUM Cap Contributor)
* **Code status (2026-12-05): DRIVER WIRED + LANE/HOLD** — evaluator/store/contributor/actuator, production `RulesHost`, in-app editor, environmental facts, startup activation and evaluation journal rows are present. The live poll now supplies the row lane and a known `None` hold for active jobs. Remaining limit is poll-only evaluation. See §1A item 2.
* **Goal:** Dynamically throttle, pause, or adjust download speed and connection limits based on system and network environmental telemetry.
* **Trigger Conditions:**
  1. **Network Adapter Type:** Ethernet vs. Wi-Fi vs. Cellular / Hotspot.
  2. **Metered Connection State:** Windows `NetworkInformation.GetInternetConnectionProfile().GetConnectionCost()` detection.
  3. **Power State:** AC power vs. Battery mode (`SystemInformation.PowerStatus`).
  4. **Active Application Interference:** Detect foreground high-bandwidth applications (e.g. gaming, Zoom, Discord, streaming) and yield network bandwidth.
* **Integration Seam:**
  - Implements `ICapContributorProvider` with `ContributorPriorityClass.MEDIUM`.
  - Contributes `max-overall-download-limit`, `max-overall-upload-limit`, and `max-concurrent-downloads`.
  - Reuses the 0.81 shared `Debouncer` (5-second trailing settle).
  - Emits `rules.evaluation`, `rules.triggered`, and `rules.cleared` journal events.

#### Task 0.84: F25 System Watchdog (Emergency Brake / SOFT Cap Contributor)
* **Code status (2026-12-05): MEMORY + DISK SIGNAL** — connection-budget ladder, live working-set bytes, and profile-volume free space with a `watchdog.disk_pressure` advisory. Disk is not a brake/hold yet, and gateway RTT is still absent. See §1A item 3.
* **Goal:** Prevent system freeze, disk saturation, memory exhaustion, or network degradation during heavy transfers.
* **Telemetry Monitored:**
  1. **Disk Free Space:** Target volume free-space tracking; triggers emergency hold (`HoldReason.DiskPressure`) when free space drops below user-configurable threshold (e.g., 500 MB).
  2. **Memory Working Set:** Gannet and system RAM usage tracking; throttles chunk buffer pool if process memory spikes.
  3. **Gateway Round-Trip Time (RTT):** ICMP/TCP ping to local default gateway and DNS; if local bufferbloat/latency exceeds 150ms, injects gentle rate reduction (`SOFT` contributor).
* **Integration Seam:**
  - Implements `ICapContributorProvider` with `ContributorPriorityClass.SOFT`.
  - Operates emergency pause / resume state machine without corrupting active aria2 or stream jobs.

---

### Phase 2: Swarm Health, Intelligence & Piece Scheduling

#### Task 0.85: F4 Adaptive Peers (Swarm Latency & Choke Controller)
* **Code status (2026-11-29): PARTIAL** — implemented as a global concurrency/seed-ratio balance contributor; no per-peer RTT, choke, disconnect, or hash-ban. See §1A item 4.
* **Goal:** Measure individual peer latency and throughput; proactively disconnect choked/stalled peers and reallocate slots to high-efficiency seeds.
* **Requirements:**
  - Real-time peer speed and piece delivery tracking via aria2 RPC `aria2.getPeers`.
  - RTT-weighted choking algorithm prioritizing low-latency, high-availability peers.
  - Automatic peer banning for corrupt hash piece transmissions.

#### Task 0.86: F12 Health Score & Swarm Analytics
* **Code status (2026-11-29): PARTIAL** — tracker/scrape and swarm-age factors are always Unknown. See §1A item 5.
* **Goal:** Provide a real-time 0–100% Health Score for every torrent in the queue before and during download.
* **Scoring Factors:**
  - Seed-to-peer ratio.
  - Tracker responsiveness and scrape consensus.
  - Piece availability distribution matrix (ensuring no missing pieces in swarm).
  - Swarm age and recent transfer activity.
* **UI Representation:** Health badge in the main download list and inspector.

#### Task 0.87: F6 Bitfield Tiers & Streaming Piece Prioritization
* **Code status (2026-11-29): PARTIAL** — RarestFirst and HeadTail ship; strict Sequential is deferred. See §1A item 6.
* **Goal:** Dynamic piece prioritization supporting in-progress media playback.
* **Features:**
  - **Sequential Mode:** Download pieces in ascending order for immediate video preview.
  - **Head & Tail Priority:** Prioritize first 2% and last 2% of the file (metadata headers, `moov` atom, index tables) to allow immediate VLC/MPC-HC playback while downloading.
  - **Rarest-First Default:** Standard BitTorrent piece picking for maximum swarm health when preview is not engaged.

---

### Phase 3: Swarm Resiliency & Security Safeguards

#### Task 0.88: F2 Self-Healing Swarm & Public DHT Recovery
* **Code status (2026-11-29): PARTIAL** — tracker substitution and circuit break only; DHT bootstrap rotation/routing health and PEX/LSD actions are advisory-only. See §1A item 7.
* **Goal:** Ensure torrents survive dead trackers and tracker blocking.
* **Requirements:**
  - Mainline DHT bootstrap node rotation and routing table health checks.
  - Peer Exchange (PEX) and Local Peer Discovery (LSD) auto-fallback.
  - Auto-substituting unresponsive announce URLs with live public tracker lists.

#### Task 0.89: F23 VPN Guard & Network Interface Binding
* **Code status (2026-12-05): PARTIAL** — restart-based guard; the 200 ms killswitch and per-interface socket binding are not implemented. The panel badge and tool-card description now state the >1 s restart explicitly. See §1A item 8.
* **Goal:** Prevent IP leakage during downloads by binding strictly to a chosen network interface.
* **Features:**
  - Bind aria2 and HTTP clients to a specific network interface (e.g. `wlan0`, `eth0`, `tun0`, WireGuard / OpenVPN adapter GUID).
  - **Killswitch:** If the bound interface goes down or drops, instantly abort/pause all active network sockets within 200ms.
  - Prevent reconnecting until the secure adapter re-establishes an IP.

#### Task 0.90: F24 Antivirus & Security Scanner
* **Code status (2026-11-29): PARTIAL** — Gate/quarantine/custom-command path works, but the default Defender path cannot start a process (no `MpCmdRun.exe`). See §1A item 9.
* **Goal:** Automated malware inspection upon file completion.
* **Features:**
  - Pre-completion file hold (`HoldReason.Scan`).
  - Native integration with Windows Defender (`MpCmdRun.exe -Scan -ScanType 3 -File "<path>"`).
  - Custom command-line scanner execution for third-party AVs (Kaspersky, Bitdefender, ESET).
  - Automatic quarantine and UI alerting if a threat is detected.

---

## 3. Remaining Roadmap — Modern IDM Parity & UI/UX Polish

In addition to the BitTorrent and Core governance tasks, the user experience requires standard high-productivity IDM parity features:

### 3.1 Media Grabber & Stream Sniffer Polish
1. **Interactive Stream Variant Picker:**
   - When multiple audio streams (languages/commentary) or subtitle tracks (SRT/VTT) exist in DASH/HLS, provide a pre-download selection dialog allowing the user to pick desired video resolution, language audio tracks, and subtitles to mux together.
2. **Direct Audio Track Extraction:**
   - Quick action to download only the audio stream of any video (converted automatically to `.m4a` or `.mp3`).
3. **Live Stream DVR Recorder:**
   - For live HLS/DASH streams, introduce a "Record" button allowing users to record live broadcasts with a dedicated "Stop & Save" control.
4. **Site Grabber Recursive HTTP/HTTPS Crawler:**
   - Multi-depth crawler to scrape and download entire website directories, photo galleries, or document archives with file extension and size filters.

**Code status (2026-11-29):** 3.1.1 F13/0.91 **implemented** (video list, DASH language/label, HLS audio/subtitle metadata and sidecar, restart-based variant switch); 3.1.2 F14/0.92 implemented; 3.1.3 F15/0.93 **implemented** (rolling live HLS and dynamic-MPD DASH recording with Stop & Save); 3.1.4 F22/0.94 implemented (`GrabberCrawler` depth/breadth, size and include filters, robots policy).

### 3.2 Main Window & Dialog UI Refinements
1. **Adaptive Responsive Toolbar:**
   - Responsive flex/wrap layout ensuring that on smaller screen widths, action buttons gracefully collapse into standard icon-only or overflow menus (`...`) without clipping text or controls.
2. **Real-Time Speed Graph & Visual Progress Bars:**
   - Render live per-connection segmented progress bars showing exact byte ranges downloaded by each concurrent thread.
   - 60-second historical speed graph in `DownloadProgressDialog`.
3. **Native Windows Toast Notifications:**
   - Integrate `Microsoft.Toolkit.Uwp.Notifications` for rich Windows 10/11 toast notifications upon completion, featuring "Open File", "Open Folder", and "Delete" action buttons.

**Code status (2026-11-29):** 3.2.1 F17/0.95 implemented; 3.2.2 F26/0.96 implemented — per-connection `SegmentProgressBar` is in `DownloadProgressDialog`, and the 60 s graph ships as a standalone `SpeedGraphPanel` rather than inside that dialog; 3.2.3 F29/0.99 **verified live 2026-11-30** — real WinRT toasts emit and all four OS buttons were clicked end-to-end with a registered test profile: Delete removed the payload, Open File launched Notepad on it, Open Folder opened its folder, and Open in Gannet focused the app; each produced a `native_toast.activation` journal row. OS delivery requires Windows notifications to be enabled.

---

## 4. Production-Readiness Gate: The Final Integrated Soak (AD-82-02 / R-82-04)

Per Owner Process Directive **AD-82-02** recorded in `docs/evidence/TASK-0.82/qwen/final-classification.txt`:
* Individual per-task soak tests are deferred and consolidated into a **Final Integrated System Soak** prior to v1 release.
* **Mandatory Soak Criteria:**
  - $\ge 6$ hours continuous wall-clock execution under real engine workloads.
  - **1s driver active** across all boundary transitions.
  - Zero idle RPC calls across driver ticks.
  - CPU utilization $\le 0.10\%$ at steady-state idle.
  - Journal growth strictly within the 256 KiB/day budget with no runaway leak.
  - Working-set memory stability with zero unbounded memory growth.

---

## 5. Direct Instructions for Qwen & Downstream Agent (OpenCode)

### To Qwen (Architecture & Spec Reviewer):
1. **Next Task Assignment:** Please formulate and issue the frozen specification for **TASK 0.83 — F18 Rules Engine (Foundation Slice)** as the natural peer to the Smart Scheduler in closing the Automation group.
2. **Governance:**
   - Maintain the frozen requirement IDs (`§5 R-83-xx`).
   - Retain the `§0 Contract Binding Table` convention verifying Core/Caps, Debouncer, and SettingsService seams.
   - Defer the soak requirement to the final integration milestone as established in **AD-82-02**.
3. **Downstream Directives:** Provide clear contract boundaries and failure break assertions for the executor agent to implement.

### To OpenCode / Peer Executor Agent:
1. **Adherence to Contract:** Implement features strictly conforming to the anchors laid out in Qwen's specifications. Do not duplicate existing utilities (e.g. reuse the shared `Debouncer`, `RateLimiter`, and `StreamWorkStore`).
2. **Zero Regressions:** Maintain 100% green status across all existing **1,939 tests**. Add dedicated isolated tests for every new `R-xx` requirement.
3. **Honest Evidence Logging:** File verified real-engine and UI evidence under `docs/evidence/` with zero simulated or fabricated read-backs.

---
*Document permanently stored on disk at `c:\REA\Gannet\ROADMAP_REMAINING_TASKS.md`.*
