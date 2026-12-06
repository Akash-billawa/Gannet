# Canonical feature-ID legend (closes R-81-04)

Date: 2026-11-20. Owner directive: "Don't wait for my acceptance. Do best for this software. 0% compromise." This legend resolves the F-number namespace collisions the reviewer flagged in R-81-04 so that every F-reference in the hardening loop is unambiguous. **Policy: a bare F-number is never sufficient — always anchor with (namespace, feature title, task).** Two distinct namespaces exist; neither is deprecated because both are load-bearing in different doc sets.

## Namespace A — Readiness-table / reviewer F-IDs (F1…F25)
Source of truth: the 25-feature readiness table and the C1/C2 specs (`docs/specs/TASK-0.7x/8x-SPEC.md`, `docs/engineering/SPEC-25-P0-FOUNDATION.md`). This is the namespace the DeepSeek→Qwen review loop uses. Anchors verified on disk:

| F-ID | Feature title | Task / status |
|---|---|---|
| F1 | Doctor / health diagnosis source | 0.76 (casebook) |
| F2 | Self-Healing Swarm & Public DHT Recovery | v1 additive tracker-substitution + PEX/LSD global advisory; per-torrent PEX/LSD toggle deferred - TASK 0.88 (legend amended per CR-88-03 APPROVED) |
| F3 | Smart Magnet Resolver + metadata cache | 0.73 / 0.70 |
| F4 | Swarm Balance Controller (formerly "Adaptive Peers"; Gannet-derived seed/upload balance, SOFT cap contributor `balance.f4`; no peer-level control) | TASK 0.85 foundation slice per AD-85-01; title-anchored — NOT built before 0.85 |
| F5 | Queue / lane of record | 0.77 |
| F6 | Bitfield Tiers & Streaming Piece Prioritization | v1 head/tail-only; strict Sequential unavailable in aria2 1.37.0, but the labelled head-heavy approximation is delivered in the panel (never claimed as strict) - TASK 0.87 (legend amended per CR-87-02 APPROVED) |
| F7 | Live Settings (global apply paths) | 0.78 |
| F8 | Per-torrent override store | 0.74 → 0.76 |
| F9 | Configuration Profiles | 0.79 |
| F10 | Linter | 0.75 |
| F11 | Rollback / speed schedule (namespace-A usage verified in 0.74/0.52 specs) | 0.52 / forward |
| F12 | Health Score | v1 narrow-key-only diagnostics; bitfield analytics deferred to v2/F6 - TASK 0.87 (legend amended per CR-86-01 APPROVED; task ref corrected per CR-87-02 APPROVED) |
| F13 | Interactive Stream Variant Picker | v1 pre-download DASH/HLS audio/subtitle selection via read-only metadata helper + existing audio-only path - TASK 0.91 (legend amended per CR-91-02 APPROVED; no F-ID collision — F13 free in both namespaces) |
| F14 | Direct Audio Track Extraction | v1 UI shortcut to the existing audio-only path; no new muxer/probe - TASK 0.92 (legend amended per AD-92-01 / CR-92-01 APPROVED; F14 free in both namespaces; title-anchored — the F14 keyboard-shortcut label at MainWindow.xaml:439 is unrelated) |
| F15 | Live Stream DVR Recorder | v1 foundation slice, bounded one-shot HLS playlist snapshot capture via existing segment path; no rolling DVR, no live DASH - TASK 0.93 (legend amended per AD-93-01 / CR-93-01 APPROVED; F15 free in namespace A) |
| F17 | Adaptive Responsive Toolbar | v1 additive UI integration over the already-shipped SizeChanged/ToolbarDensityTier/ApplyToolbar path; adds DpiChanged subscription + user affordance + proof; no new layout engine - TASK 0.95 (legend amended per AD-95-01 / CR-95-01 APPROVED; title+namespace+task anchored — F17 occupied in namespace B as Peer/tracker inspector, free in namespace A) |
| F22 | Site Grabber Recursive Crawler | v1 foundation slice, bounded recursive crawl via existing GrabberCrawler engine + GrabberProjectStore; no new crawler engine - TASK 0.94 (legend amended per AD-94-01 / CR-94-01 APPROVED; F16 rejected — occupied in both namespaces per §C note #1; F22 free in both) |
| F26 | Real-Time Speed Graph & Visual Progress Bars | v1 additive event-driven speed sampling from DownloadRow.PropertyChanged("SpeedText") + bounded ring buffer + built-in WPF shapes; no new charting engine/polling - TASK 0.96 (legend amended per AD-96-01 / CR-96-01 APPROVED; F18 rejected — occupied in both namespaces; F26 free in both) |
| F27 | In-App Toast Notification Preferences | v1 additive per-event-type gating over shipped ShowToast/CompletionOutbox; native OS toast CANNOT (RES-97-02) - TASK 0.97 (legend amended per AD-97-01 / CR-97-01 APPROVED; F27 free in both namespaces; title corrected from "Native Windows Toast Notifications") |
| F28 | Final System Soak Integration | concluding bounded validation harness over shipped app + disposable profiles; discharges RES-82-01..RES-97-01, RES-97-02 excluded - TASK 0.98 (legend added per §0.2 B1; F28 free in both namespaces) |
| F29 | Native Windows Toast Notifications (Opt-In) | opt-in native OS toasts via direct inbox WinRT (AD-F29-04 resolves RES-97-02); default OFF, alongside in-app ShowToast - TASK 0.99 (legend added per §0.2 B1; F29 free in both namespaces) |
| F16 | Seeding panel / log-tap surface (reviewer's "F16" in the 0.80 window) | 0.80-era naming; see collision note §C |
| F18 | Rules (MEDIUM cap contributor) | foundation (snapshot-only) UNBLOCKED — TASK 0.83; replay/history evaluation BLOCKED on environment replay store (see D-83-01) |
| F19 | Smart Scheduler (window contributes caps; MEDIUM cap contributor) | COMPLETE — TASK 0.82 (reviewer classification; owner acceptance pending) |
| F21 | Intelligent Seeding Manager | 0.80 (C1-independent) |
| F23 | VPN Guard & Network Interface Binding | v1 engine-restart binding + event-driven pause; 200ms killswitch CANNOT - TASK 0.89 (legend amended per CR-89-03 APPROVED; 0.71 12-step adapter recovery is the foundation) |
| F24 | Antivirus & Security Scanner | v1 post-completion scan + MOVE quarantine + restore; legacy AV scanner superseded - TASK 0.90 (legend amended per CR-90-06 APPROVED) |
| F25 | Watchdog (SOFT emergency-brake cap contributor) | C1 spec (0.81) naming — TASK 0.84 foundation slice; three-way collision (0.80 "Resource Protection" / 0.81 "Watchdog" / upstream "resource budget") — ANCHOR BY TITLE, see §C |

## Namespace B — Spec-Complete loop F-IDs (F1…F21)
Source of truth: the original 27-page upgraded spec's feature-by-feature implementation loop (HANDOFF-task-0.42…0.62, SPEC-GAP-INVENTORY). All F1…F21 are complete and evidence-linked (TASK 0.62). In this namespace:

| F-ID | Feature title | Task |
|---|---|---|
| F16 | Separate torrent engine process (dual-slot) | 0.57 (C1 meaning — unrelated to caps) |
| F17 | Peer / tracker inspector | 0.58 |
| F18 | Watch folder for `.torrent` files | 0.59 |
| F19 | Seed-existing-files flow (hash verify before seeding) | 0.60 |
| F20 | Redacted settings export / import | 0.61 |
| F21 | SegmentSizeProbe flake fix + final closure | 0.62 |

## §C — Collisions and their resolution (the R-81-04 payload)
1. **F16** — namespace B "Separate torrent engine process" (0.57) vs reviewer's namespace-A "seeding panel / log-tap". Resolution: when the text says "F16 forward" in a 0.81 context it is always the seeding-surface name; the engine-process meaning is pinned with its own title. The stale "F16 forward" forward note was removed from the effective-cap popover in 0.81 (Q-81-02).
2. **F25** — three meanings: (a) namespace-A 0.80 spec "Resource Protection" (cross-torrent seeding budget); (b) namespace-A 0.81 C1 spec "Watchdog" (SOFT emergency brake); (c) upstream resource-budget forward ref. Resolution: the watchdog contributor owner is the F25 named in the 0.81 C1 spec; the resource-budget meaning is a separate forward ref and is always written as "resource budget (F25/Resource Protection, 0.80 naming)".
3. **F18 / F19** — namespace B "Watch folder" / "Seed-existing-files" (0.59/0.60, complete) vs namespace-A "Rules" / "Smart Scheduler" (blocked / next). Resolution: task number disambiguates (0.5x vs 0.8x); never write bare "F19" without "Scheduler (0.82)" or "seed-existing-files (0.60)".
4. **F6** — namespace-A "Bitfield Tiers & Streaming Piece Prioritization" (TASK 0.87, piece-priority actuation) vs the TASK 0.47 code label "Feature F6 / A6 ... Five explicit warning triggers" (`src/Gannet.Core/Engine/TorrentWarningCopyHelper.cs:3`). Resolution: the 0.87 feature is always written by title + TASK 0.87, never bare "F6"; the warning-trigger meaning is a task-0.47 code label only. Legend row and panel allocation amended per CR-87-02 APPROVED.
5. **F2** — namespace-A "Self-Healing Swarm & Public DHT Recovery" (TASK 0.88, stall-heuristic recovery) vs the upstream spec's F2 "resume re-announce / tracker-flap backoff" (`SPEC-25-P0-FOUNDATION.md:78,117`). Resolution: always title + TASK 0.88 for the self-healing feature; never bare "F2". Legend row and `PANEL-SWARM` allocation amended per CR-88-03 APPROVED.

## Panel-ID allocations (namespace B panel slots)
- `PANEL-SCHED` = F19 Smart Scheduler panel (allocated TASK 0.82 per spec §0.2 B16). Free before 0.82.
- `PANEL-RULES` = F18 Rules engine panel (allocated TASK 0.83 per spec §0.2 B16). Free before 0.83 (D-83-01).
- `PANEL-WATCHDOG` = F25 Resource Protection / Watchdog panel (allocated TASK 0.84 per spec §0.2 B1). Free before 0.84.
- `PANEL-PEERS` = F4 Swarm Balance Controller panel (allocated TASK 0.85 per spec §0.2 B1; id kept per AD-85-01 to avoid AT-13 rebind). Free before 0.85.
- `PANEL-HEALTH` = F12 Health Score & Swarm Analytics panel (allocated TASK 0.86 per spec §0.2 B1). Free before 0.86.
- `PANEL-PIECE` = F6 Bitfield Tiers & Streaming Piece Prioritization panel (allocated TASK 0.87 per spec §0.2 B1). Free before 0.87.
- `PANEL-SWARM` = F2 Self-Healing Swarm & Public DHT Recovery panel (allocated TASK 0.88 per spec §0.2 B1). Free before 0.88.
- `PANEL-VPN` = F23 VPN Guard & Network Interface Binding panel (allocated TASK 0.89 per spec §0.2 B1). Free before 0.89.
- `PANEL-SCANNER` = F24 Antivirus & Security Scanner panel (allocated TASK 0.90 per spec §0.2 B1). Free before 0.90.
- `PANEL-VARIANT-PICKER` = F13 Interactive Stream Variant Picker panel (allocated TASK 0.91 per spec §0.2 B1). Free before 0.91.
- `PANEL-AUDIO-EXTRACT` = F14 Direct Audio Track Extraction panel (allocated TASK 0.92 per spec §0.2 B1 / AD-92-01). Free before 0.92.
- `PANEL-DVR` = F15 Live Stream DVR Recorder panel (allocated TASK 0.93 per spec §0.2 B1 / AD-93-01). Free before 0.93.
- `PANEL-GRABBER` = F22 Site Grabber Recursive Crawler panel (allocated TASK 0.94 per spec §0.2 B1 / AD-94-01). Free before 0.94.
- `PANEL-TOOLBAR` = F17 Adaptive Responsive Toolbar panel (allocated TASK 0.95 per spec §0.2 B1 / AD-95-01). Free before 0.95.
- `PANEL-SPEED-GRAPH` = F26 Real-Time Speed Graph & Visual Progress Bars panel (allocated TASK 0.96 per spec §0.2 B1 / AD-96-01). Free before 0.96.
- `PANEL-TOAST` = F27 In-App Toast Notification Preferences panel (allocated TASK 0.97 per spec §0.2 B1 / AD-97-01). Free before 0.97.
- `PANEL-SOAK` = F28 Final System Soak Integration panel (allocated TASK 0.98 per spec §0.2 B1). Free before 0.98.
- `PANEL-NATIVE-TOAST` = F29 Native Windows Toast Notifications (Opt-In) panel (allocated TASK 0.99 per spec §0.2 B1 / AD-F29-04). Free before 0.99.
- (Existing panels keep their own AutomationIds; no rebind — AT-13 invariant.)

## Adoption
- This legend is the canonical disambiguation for the R1-vocabulary P0 gate; it feeds the upstream review's R1 vocabulary item and must ride along with the 0.82 F19 status-line check.
- The four C1 consumers are always written with titles: F4 Adaptive Peers, F12 Health Score, F19 Smart Scheduler, F25 Watchdog — never as bare numbers.
- The effective-cap popover forward note (0.81) already names all four by title; no code change required.
