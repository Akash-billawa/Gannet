# ReaDM — Master Roadmap & Remaining Implementation Plan

**Target Architecture:** ReaDM (High-Performance Internet Download Manager & Hybrid Engine)  
**Current State Milestone:** TASK 0.82 (Smart Scheduler F19) Complete · Effective Caps Resolver (C1) Active · Test Suite: **1,939 tests passing** · Packaging: Release `SetupReaDM.exe` v1.0.0.  
**Reviewer & Governance Authority:** Qwen Architecture Reviewer (Spec-Freeze & Verification Protocol)  
**Downstream Executor:** OpenCode / Peer Agent Team  
**Date:** November 22, 2026  

---

## 1. Executive Summary & Current Foundation

ReaDM has successfully completed the foundation and hardening phases up through **TASK 0.82**:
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

## 2. Remaining Roadmap — Namespace A (Governance / Readiness Table)

The following capabilities are specified under **Namespace A** in `docs/engineering/FEATURE-ID-LEGEND.md` and are to be executed under Qwen's freeze-and-bind protocol.

```
+-----------------------------------------------------------------------------------+
|                           C1 Effective Caps Resolver                              |
+---------------------+-------------------------------+-----------------------------+
|   HARD Constraints  |      MEDIUM Contributors      |      SOFT Controllers       |
|  (User & Profiles)  |  - F19 Smart Scheduler (Done) |  - F4 Adaptive Peers (Next) |
|                     |  - F18 Rules Engine (Next)    |  - F25 Watchdog (Next)      |
+---------------------+-------------------------------+-----------------------------+
```

### Phase 1: Automation & Environmental Adaptability (Immediate Next Tasks)

#### Task 0.83: F18 Rules Engine (Automation / MEDIUM Cap Contributor)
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
* **Goal:** Prevent system freeze, disk saturation, memory exhaustion, or network degradation during heavy transfers.
* **Telemetry Monitored:**
  1. **Disk Free Space:** Target volume free-space tracking; triggers emergency hold (`HoldReason.DiskPressure`) when free space drops below user-configurable threshold (e.g., 500 MB).
  2. **Memory Working Set:** ReaDM and system RAM usage tracking; throttles chunk buffer pool if process memory spikes.
  3. **Gateway Round-Trip Time (RTT):** ICMP/TCP ping to local default gateway and DNS; if local bufferbloat/latency exceeds 150ms, injects gentle rate reduction (`SOFT` contributor).
* **Integration Seam:**
  - Implements `ICapContributorProvider` with `ContributorPriorityClass.SOFT`.
  - Operates emergency pause / resume state machine without corrupting active aria2 or stream jobs.

---

### Phase 2: Swarm Health, Intelligence & Piece Scheduling

#### Task 0.85: F4 Adaptive Peers (Swarm Latency & Choke Controller)
* **Goal:** Measure individual peer latency and throughput; proactively disconnect choked/stalled peers and reallocate slots to high-efficiency seeds.
* **Requirements:**
  - Real-time peer speed and piece delivery tracking via aria2 RPC `aria2.getPeers`.
  - RTT-weighted choking algorithm prioritizing low-latency, high-availability peers.
  - Automatic peer banning for corrupt hash piece transmissions.

#### Task 0.86: F12 Health Score & Swarm Analytics
* **Goal:** Provide a real-time 0–100% Health Score for every torrent in the queue before and during download.
* **Scoring Factors:**
  - Seed-to-peer ratio.
  - Tracker responsiveness and scrape consensus.
  - Piece availability distribution matrix (ensuring no missing pieces in swarm).
  - Swarm age and recent transfer activity.
* **UI Representation:** Health badge in the main download list and inspector.

#### Task 0.87: F6 Bitfield Tiers & Streaming Piece Prioritization
* **Goal:** Dynamic piece prioritization supporting in-progress media playback.
* **Features:**
  - **Sequential Mode:** Download pieces in ascending order for immediate video preview.
  - **Head & Tail Priority:** Prioritize first 2% and last 2% of the file (metadata headers, `moov` atom, index tables) to allow immediate VLC/MPC-HC playback while downloading.
  - **Rarest-First Default:** Standard BitTorrent piece picking for maximum swarm health when preview is not engaged.

---

### Phase 3: Swarm Resiliency & Security Safeguards

#### Task 0.88: F2 Self-Healing Swarm & Public DHT Recovery
* **Goal:** Ensure torrents survive dead trackers and tracker blocking.
* **Requirements:**
  - Mainline DHT bootstrap node rotation and routing table health checks.
  - Peer Exchange (PEX) and Local Peer Discovery (LSD) auto-fallback.
  - Auto-substituting unresponsive announce URLs with live public tracker lists.

#### Task 0.89: F23 VPN Guard & Network Interface Binding
* **Goal:** Prevent IP leakage during downloads by binding strictly to a chosen network interface.
* **Features:**
  - Bind aria2 and HTTP clients to a specific network interface (e.g. `wlan0`, `eth0`, `tun0`, WireGuard / OpenVPN adapter GUID).
  - **Killswitch:** If the bound interface goes down or drops, instantly abort/pause all active network sockets within 200ms.
  - Prevent reconnecting until the secure adapter re-establishes an IP.

#### Task 0.90: F24 Antivirus & Security Scanner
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

### 3.2 Main Window & Dialog UI Refinements
1. **Adaptive Responsive Toolbar:**
   - Responsive flex/wrap layout ensuring that on smaller screen widths, action buttons gracefully collapse into standard icon-only or overflow menus (`...`) without clipping text or controls.
2. **Real-Time Speed Graph & Visual Progress Bars:**
   - Render live per-connection segmented progress bars showing exact byte ranges downloaded by each concurrent thread.
   - 60-second historical speed graph in `DownloadProgressDialog`.
3. **Native Windows Toast Notifications:**
   - Integrate `Microsoft.Toolkit.Uwp.Notifications` for rich Windows 10/11 toast notifications upon completion, featuring "Open File", "Open Folder", and "Delete" action buttons.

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
*Document permanently stored on disk at `c:\REA\ReaDM\ROADMAP_REMAINING_TASKS.md`.*
