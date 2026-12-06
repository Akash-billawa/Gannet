# Gannet — Principal Architecture, UX & Security Blueprint

**Document ID:** `GANNET-BLUEPRINT-001`  
**Status:** Canonical Architecture Specification (Pending Repository Reconciliation Pass)  
**Target Platform:** Windows 10 (19041+) and Windows 11 (x64 / ARM64)  
**License & Business Model:** 100% Free Forever, Open-Source-Oriented, Privacy-First, Zero Telemetry  
**Canonical Location:** `docs/GANNET-ARCHITECTURE-UX-SECURITY-BLUEPRINT.md`

---

## 1. Executive Summary

### 1.1 Architectural Purpose
This document establishes the canonical, implementation-ready engineering, user experience, and application security specification for **Gannet**, a production-grade Windows desktop download manager. It is designed to serve both human engineers and AI coding agents as the authoritative contract for system boundaries, data durability, error recovery, user interaction design, and security posture.

Gannet resolves the classic tension in desktop utilities: **sophisticated internal engineering paired with a zero-confusion external user experience**. Internally, Gannet coordinates concurrent HTTP/HTTPS/FTP transfers, dynamic range segmentation, crash-resilient persistence, strict local IPC, and browser download interception. Externally, ordinary users see plain-English explanations of what is happening, why it is happening, what action they can take next, and whether an operation is safe—while power-user controls remain cleanly organized via progressive disclosure.

### 1.2 Resolved Audit Disclosure — Phase 0 Reconciliation (`BLK-001` CLOSED 2026-11-24)
> **Resolution (`BLK-001` CLOSED 2026-11-24):** Phase 0 was executed with full repository access. Solution/project files, 685 C# source/test files, extension scripts, FeatureForge specs and all live test suites were inspected and executed. Every provisional status below was replaced with an evidence-backed status. The complete raw evidence bundle is `docs/PHASE-0-AUDIT-REPORT.md`. The original blocker statement is retained historically only in that report.

In strict compliance with the **Source-of-Truth Hierarchy** (Section 3.1):
1. **Phase 0 rule satisfied:** every feature is now marked `IMPLEMENTED`, `PARTIAL`, `PLANNED`, or `DEFERRED` with exact file/symbol/test citations. No status is left unresolved. Legitimate English uses of the word "unknown" (e.g. "unknown chunked length", "unknown message type") are not status fields.
2. **No existing test results, benchmarks, or implemented security protections are fabricated.**
3. **Phase 0 gate executed:** all `[ASSUMPTION-001]`–`[ASSUMPTION-007]` and `ASSUMP-REG` tags were resolved on 2026-11-24 as `CONFIRMED` / `MODIFIED` / `MISSING` with file-level evidence (§5.1 and the audit report).

### 1.3 Core Architectural Pillars
| Pillar | Architectural Mandate | Primary Verification Mechanism |
| :--- | :--- | :--- |
| **Reliability & Integrity** | Zero silent data loss; crash-safe SQLite WAL + segment checkpointing; deterministic pause/resume and integrity verification. | Crash-kill recovery suite & chaos failure injection |
| **Zero-Confusion UX** | Plain-English UI terminology, progressive disclosure, deterministic defaults, transparent error recovery across all 18 screens. | Task-completion usability tests & UI automation |
| **Security by Design** | Least privilege, strict TLS, cross-origin credential isolation, ACL-hardened Named Pipe IPC, Windows DPAPI credential storage, path-traversal/reparse-point defense. | STRIDE verification tests & fuzzing |
| **Privacy & Freedom** | 100% free forever, zero telemetry, zero licensing/activation, zero mandatory cloud services, strict clean-room boundary from IDM. | Network packet audit & static dependency review |

---

## 2. Product Goals and Non-Goals

### 2.1 Primary Product Goals
* **REQ-GOAL-001 (Advanced Engineering):** Deliver high-throughput, resumable, dynamically segmented downloading over HTTP/1.1, HTTP/2, HTTPS, and legacy FTP/FTPS, with concurrent queue execution, scheduling, bandwidth shaping, browser integration, media stream capture, and bounded site grabbing.
* **REQ-GOAL-002 (Zero-Confusion User Experience):** Every visible state, prompt, and error must answer six user questions without technical jargon: (1) What is happening, (2) Why it is happening, (3) What action can be taken, (4) What happens after taking that action, (5) Whether the operation is safe, and (6) How to recover from failure.
* **REQ-GOAL-003 (Zero-Cost & Zero-Lock-in):** Gannet must remain 100% free forever with no trials, no paywalled features, no subscriptions, no license keys, and no activation flows.
* **REQ-GOAL-004 (Privacy-First & Offline-Capable):** Gannet must emit zero telemetry, zero analytics, and zero background phone-home requests. Every outbound network request must be explicitly attributable to a user-initiated download, a user-triggered update check, or an explicitly opt-in periodic update check.
* **REQ-GOAL-005 (Clean-Room Independence):** Publicly documented behaviors of Internet Download Manager (IDM) may be referenced strictly for functional parity analysis. Gannet must maintain 100% independent branding, UI design, iconography, protocols, binaries, and source code.
* **REQ-GOAL-006 (Local-First Windows Architecture):** Gannet operates entirely locally on Windows without cloud accounts, remote sync servers, or external SaaS dependencies.

### 2.2 Explicit Non-Goals
* **REQ-NONG-001 (No DRM Circumvention):** Video Capture must never break, bypass, or strip DRM (Widevine, PlayReady, FairPlay) or circumvent paywalls/authentication gates the user does not legally access in their browser.
* **REQ-NONG-002 (No BitTorrent / P2P Swarm Engine in Core Scope):** BitTorrent/Magnet/DHT protocols are out of scope for the core HTTP/FTP download architecture to prevent scope bloat and distinct legal/security attack surfaces.
* **REQ-NONG-003 (No Cloud Sync or User Accounts):** Gannet will not introduce user login accounts, cloud download proxying, or telemetry-backed crash portals.
* **REQ-NONG-004 (No Built-in Antivirus Engine):** Gannet integrates with Windows Security / Microsoft Defender (via Windows Attachment Execution Services / Mark-of-the-Web `Zone.Identifier` ADS and optional user-configured scanner invocation) rather than implementing antivirus scanning.
* **REQ-NONG-005 (No Always-Elevated Background Service):** Gannet must run under the standard user's security context without requiring Administrator privileges during normal operation.

---

## 3. Verified Existing Implementation

### 3.1 Source-of-Truth Hierarchy
All future audits and specification updates must resolve conflicts using the following strict precedence order:
1. **Level 1 (Highest):** Actual repository implementation and verifiable runtime evidence (compiled binaries, execution logs, debugger/runtime behavior).
2. **Level 2:** Current automated tests and verifiable acceptance test evidence.
3. **Level 3:** Latest project documentation and FeatureForge completion records.
4. **Level 4:** Older architectural plans, parity matrices, and roadmaps.
5. **Level 5 (Lowest):** Provisional architectural recommendations in this document.

> **Conflict Resolution Rule (`REQ-AUDIT-001`):** Whenever a lower-level source claims a feature is complete but Level 1 or Level 2 evidence is absent or contradictory, the feature MUST be classified as `PARTIAL`, `PLANNED`, or `UNRESOLVED` and the conflict logged in Section 20 (Implementation Gaps).

### 3.2 Feature Verification Status Ledger
Reconciled 2026-11-24 by the Phase 0 audit (evidence: `docs/PHASE-0-AUDIT-REPORT.md`). Status is `IMPLEMENTED` only when code **and** a passing test/smoke exist; `PARTIAL` when code exists but is incomplete or untested; `PLANNED` when the target state is absent. Live baseline: Release build 0 errors / 8 warnings; Core 3,032 tests (3,031 pass, 1 flaky aria2 test that passes in isolation); Installer 4/4; extension JS 25+66+19 checks + 4 takeover scenarios.

| Feature ID | Feature Area | Current Status | Evidence Required to Verify |
| :--- | :--- | :--- | :--- |
| `FEAT-001` | Solution & desktop app lifecycle | `PARTIAL` | `src/Gannet.Shell/App.xaml.cs:15,134,1291-1351` `App._instanceMutex`/`AcquireSingleInstance`; no `OnExit`, `WM_QUERYENDSESSION` or lifecycle test |
| `FEAT-002` | Core HTTP/HTTPS single-stream download | `IMPLEMENTED` | `Engine/SegmentedDownloader.cs:122-195` `ProbeAsync`; `SegmentedDownloaderTests.Download_Completes_And_Matches_Hash` |
  > **WP-2.1 reconciliation (Loop 5, 2026-11-24):** HARDENED CORE ROUTE ADDED in `src/Gannet.Core/Engine/HybridDownloadRouter.cs` (single-stream HTTP/HTTPS with `TlsPolicyFactory`, `UrlGuard`, `RedirectPolicy`). Existing working `Engine/SegmentedDownloader.cs`, `ResumeGuard.cs`, `Aria2Engine.cs` and all their tests are preserved untouched (`REQ-ARCH-001`); secondary adapters are hosted behind `IDownloadBackendAdapter.cs`. Test: `src/Gannet.Core.Tests/Engine/HybridDownloadRouterIntegrationTests.cs` (real loopback HTTP server).
| `FEAT-003` | Dynamic multi-segment downloading | `IMPLEMENTED` | `Engine/Segmentation.cs:7-35`, `SegmentedDownloader.cs:295-307` `Claim`; `M0ClosureTests.Download_1GB_32Conns_Matches_Hash` (min slice 1 MiB, not blueprint 2 MiB) |
  > **WP-2.1 reconciliation (Loop 5, 2026-11-24):** `src/Gannet.Core/Engine/SegmentScheduler.cs` implements lock-protected dynamic work-stealing with exclusive segment claims and zero-gap/zero-overlap partitioning; eligibility requires `Accept-Ranges`/206, `TotalBytes > 2 MiB`, and an effective segment cap > 1. Tests: `SegmentSchedulerTests.cs` + real multi-segment loopback integration test.
| `FEAT-004` | Pause, resume & crash recovery | `IMPLEMENTED` | `Engine/ResumeGuard.cs:17-46`, `Journal/DownloadJournal.cs:14-37`; `ResumeGuardTests.*`, `M0ClosureTests.Download_HardKill_At70Pct_ProcessDeath_Resume_Matches_Hash` |
  > **WP-2.1 reconciliation (Loop 5, 2026-11-24):** `src/Gannet.Core/Engine/ResumeValidator.cs` (strong-ETag `If-Range`, 206/200/416 validation) and `PartFileWriter` + `ICheckpointJournal` ordering preserve `.rdmpart` for pause/resume. `DownloadExecutionResult` exposes `Paused`. Existing crash-recovery tests remain green after the DEBT-1.1-FLAKE fix.
| `FEAT-005` | FTP / FTPS protocol support | `PARTIAL` | `Engine/FtpProtocol.cs:42-70` FTP **only** (`"Explicit FTPS is not part of this increment"`); `FtpDownloadTests.Download_Segmented_MatchesContent`, `FtpProxyTests.*`; FTPS `DEFERRED` |
  > **WP-2.2 reconciliation (Loop 10, 2026-11-25) - IMPLEMENTED (Core):** FTP/FTPS route added via `src/Gannet.Core/Networking/FtpBackendAdapter.cs` (single-stream, REST resume, no HTTP multi-segment); original `Engine/FtpProtocol.cs` preserved.
| `FEAT-006` | Bandwidth limiter & download quotas | `IMPLEMENTED` | `Engine/RateLimiter.cs:7-62`, `Shell/DownloadManager.cs:941-1009`; `RateLimiterTests.Throttle_Approximates_Time_Per_Limit`, `QuotaResumePolicyTests.*` |
  > **WP-2.2 reconciliation (Loop 10, 2026-11-25) - IMPLEMENTED (Core):** Bandwidth caps and download quotas implemented in `Networking/BandwidthLimiterAndQuota.cs`; quota exhaustion pauses cleanly without deleting `.rdmpart`.
| `FEAT-007` | Categories & auto-classification | `IMPLEMENTED` | `Shell/CategoryTaxonomy.cs`, `Core/Organization/DownloadOrganizer.cs:302-347`; `DownloadOrganizerTests.SanitizeFileName_*` |
| `FEAT-008` | Queues & concurrency scheduling | `IMPLEMENTED` | `Shell/QueueService.cs`, `Core/Queue/QueueRepository.cs:26-45`; `Queue/Task077QueueTests.*` |
  > **WP-4.1 reconciliation (Loop 11, 2026-11-25) - IMPLEMENTED (Core queue engine portion of `REQ-UX-110`):** New hardened subsystem in `src/Gannet.Core/Queues/` — `QueueModels.cs`, `IQueueRepository.cs`, `JsonQueueRepository.cs` (durable `queues.json` via WP-1.1 `IAtomicJsonStore`, schemaVersion 1, non-deletable Main Queue, crash-safe normalization to Paused with no post-action auto-fire), `GlobalConcurrencyGovernor.cs` (10-slot global ceiling across all queues, idempotent leases), `IQueueDownloadExecutor.cs`, `HybridRouterQueueExecutor.cs` (WP-2.1/2.2 router adapter), `IQueueManager.cs`, `QueueManager.cs` (priority + manual drag-reorder, live `HierarchicalBandwidthLimiter` sync, per-queue concurrency, disk-full/quota circuit breakers, post-action suppression + 60 s power countdown, graceful shutdown). Legacy `Core/Queue/Queue*` SQLite torrent-queue types are preserved untouched (`REQ-ARCH-001`). Also fixed a real WP-1.1 checksum bug in `Persistence/AtomicJsonStore.cs` (relaxed encoder keeps save/load bytes identical for `DateTimeOffset` payloads). Tests: `src/Gannet.Core.Tests/Queues/` — `QueueRepositoryTests`, `QueueManagerOrderingAndPolicyTests`, `QueueManagerExecutionAndSafetyTests`, `QueueManagerRouterIntegrationTests` (real 4-file loopback HTTP router, peak concurrency 2, exact SHA-256 + NTFS ZoneId=3). Verification: Queues 19/19; combined Queues+Networking+Errors+EngineTests+Security+Persistence 172/172 in 2 consecutive back-to-back runs, 0 failures / 0 skipped; both Core projects build at 0 errors / 0 warnings. **UI screens (Left Rail queue list, drag-reorder, Start/Stop buttons, Queue Settings bar, completion summary) remain PENDING Phase 3/4 Shell UI (Qoder-owned).**
| `FEAT-009` | Scheduler & periodic sync | `IMPLEMENTED` | `Shell/QueueScheduler.cs`, `SchedulerDialog.xaml`, `ShutdownCountdownDialog.xaml`; `Schedules/*` merged module tests, TASK 0.82 evidence |
  > **WP-4.2 reconciliation (Loop 12, 2026-11-25) - IMPLEMENTED (Core scheduler & power-guard portion of `REQ-UX-111`):** Phase 4 scheduler subsystem lives in the single merged module `src/Gannet.Core/Schedules/` under the one `Gannet.Core.Schedules` namespace (merged 2026-12-02; the legacy TASK-0.82 window engine was renamed `ScheduleWindowEngine.cs` and now sits beside the queue/periodic engine, and both weekly-day models share the `ScheduleDays` flags enum): `ScheduleModels.cs`, `NextRunCalculator.cs` (overnight windows, DST spring-forward/fall-back safety, missed-run collapse), `IScheduleRepository.cs` + `JsonScheduleRepository.cs` (durable `schedules.json`, `LastEvaluatedUtc`, `IAtomicJsonStore` schemaVersion 1; never persists a countdown), `IPeriodicSyncExecutor.cs` + `HttpPeriodicSyncExecutor.cs` (conditional HEAD, 5-min rate floor, `UrlGuard`/`TlsPolicyFactory`/`RedirectExecutor`, SSRF block), `ISystemPowerExecutor.cs` + `WindowsSystemPowerExecutor.cs` (all P/Invokes System32-pinned, asInvoker), `IPowerActionGuard.cs` + `PowerActionGuard.cs` (Interlocked cancel-vs-execute gate, mandatory 60 s floor, `QueueManager.QueueCompleted` integration), `IScheduleEngine.cs` + `ScheduleEngine.cs` (deterministic `TimeProvider`/`TimeZoneInfo` evaluation, missed runs across restart/sleep, no stale power actions). Step 0 lock-down: `AtomicJsonStoreTests.SaveAndLoad_RoundTrip_PositiveDateTimeOffset_MatchesChecksum` (`+05:30`/`+02:00`) added and green. Tests: `src/Gannet.Core.Tests/Scheduling/` (`NextRunCalculatorTests`, `PowerActionGuardTests`, `ScheduleEngineTests`, `PeriodicSyncIntegrationTests` with real loopback ETag server). Verification: 258/258 in 2 consecutive back-to-back runs, 0 failures / 0 skipped; both Core projects build 0 errors / 0 warnings; Core has 0 WPF references. **Scheduler dialogs / countdown overlay UI remain PENDING Shell Phase 3/4 (Qoder-owned).** **Phase 4 Core: 100% COMPLETE.**
| `FEAT-010` | Browser extension (Chromium/Firefox) | `IMPLEMENTED` | `extension/manifest.json:2,5` (MV3, v1.0.0) is the only committed connector source; `extension/build-firefox.ps1` generates the whole `extension-firefox/` tree (`manifest.json` + `com.gannet.host.json`), which is gitignored build output; `special-keys.test.mjs` 25 checks, `media-policy.test.mjs` 66 checks |
| `FEAT-011` | Native messaging host & local IPC | `PARTIAL` | `src/Gannet.Host/Program.cs:2-3,417-443` stdio framing (1 MiB cap), `Shell/CaptureService.cs:114-115` Named Pipe **without DACL**; `NativeMessagingHostTests.*` (manifest only) |
| `FEAT-012` | Video stream capture (HLS/DASH/MP4) | `IMPLEMENTED` | `Engine/HlsDownloader.cs`, `Engine/DashDownloader.cs`, `Engine/DashMuxer.cs`; `HlsPlaylistTests.*`, `DashManifestTests.Run_Downloads_Streams_And_Muxes_Mp4` |
  > **WP-5.2 reconciliation (Loop 13, 2026-11-25) - IMPLEMENTED (Core hardened media engine; `FEAT-012`, `ADR-008`, `REQ-NONG-001`):** New collision-free subsystem in `src/Gannet.Core/MediaCapture/` (`namespace Gannet.Core.MediaCapture`) — `MediaCaptureModels.cs`, `DrmDetectionPolicy.cs` (HLS `#EXT-X-KEY` / DASH `<ContentProtection>` refusal with plain-English "Gannet does not bypass DRM" messages), `HlsManifestParser.cs`, `DashManifestParser.cs` (XXE-prohibited XML, bounded `SegmentTimeline` repeat guard, 16 MiB / 20,000-segment caps, per-URI `UrlGuard` + HTTPS-downgrade block), `FfmpegBinaryVerifier.cs`, `IFfmpegRemuxer.cs` + `FfmpegRemuxer.cs` (pre-spawn `FixedTimeEquals` SHA-256, reparse-point refusal, `ArgumentList`-only spawn, bounded redacted stderr, timeout `Kill(entireProcessTree: true)`, `ZoneId=3` MOTW before atomic move), `IMediaCaptureCoordinator.cs` + `MediaCaptureCoordinator.cs` (progressive router delegation, HLS/DASH segment staging + remux + cleanup). Legacy `Engine/HlsDownloader.cs`, `DashDownloader.cs`, `DashMuxer.cs`, `HlsPlaylist.cs`, `DashManifest.cs` byte-identical (SHA-256 verified before/after); Shell/IPC untouched. Tests: `src/Gannet.Core.Tests/MediaCapture/` (`DrmAndManifestSecurityTests`, `HlsAndDashParserTests`, `FfmpegVerifierAndRemuxerTests`, `MediaCaptureCoordinatorIntegrationTests` with real loopback Progressive/HLS/DASH/DRM proofs). Verification: 296/296 in 2 consecutive back-to-back runs, 0 failures / 0 skipped; both Core projects build 0 errors / 0 warnings; 0 WPF references. **Video Capture dialog UI (`REQ-UX-113`) remains pending Shell UI (Qoder-owned).**
| `FEAT-013` | Site Grabber (bounded crawler) | `IMPLEMENTED` | `Core/Grabber/GrabberCrawler.cs:23-25,250-272,599-621`; `GrabberCrawlerTests.RobotsTxt_*`, `MaxPages_TruncatesTheCrawl`, `GrabberFtpListingTests.*` |
  > **WP-5.3 reconciliation (Loop 14, 2026-11-25) - IMPLEMENTED (Core hardened grabber engine; `FEAT-013`, `REQ-SEC-015` grabber caps):** New collision-free subsystem in `src/Gannet.Core/SiteGrabber/` (`namespace Gannet.Core.SiteGrabber`) — `SiteGrabberModels.cs`, `RobotsPolicy.cs` (RFC 9309 Gannet-vs-* groups, longest-match Allow/Disallow, wildcard + `$`, Crawl-delay clamped to 30 s, 512 KiB cap, 404/410 allow-all, 401/403/5xx fail-closed), `HtmlLinkExtractor.cs` (linear zero-backtracking scanner, comments/script/style skip, entity decode, `<base>`), `GrabberScopeGuard.cs` (exact-host/strict-subdomain lock, path prefix, HTTPS-downgrade + SSRF blocks, safe mirrored path with traversal/RLO/reserved-name/ADS neutralization), `GrabberRatePacer.cs` (TimeProvider-backed <= 4 req/s and Crawl-delay), `ISiteGrabberEngine.cs` + `SiteGrabberEngine.cs` (bounded BFS discovery with cycle immunity, live preview, two-stage execution delegating every file to `IHybridDownloadRouter` with `ZoneId=3` MOTW, cancellation and junction guards). All eight legacy `src/Gannet.Core/Grabber/*.cs` files byte-identical (baseline SHA-256 verified); Shell/IPC untouched. Tests: `src/Gannet.Core.Tests/SiteGrabber/` (`RobotsPolicyTests`, `HtmlLinkExtractorAndScopeGuardTests`, `GrabberRatePacerTests`, `SiteGrabberEngineIntegrationTests` with real loopback site). Verification: 318/318 in 2 consecutive back-to-back runs, 0 failures / 0 skipped; both Core projects build 0 errors / 0 warnings; 0 WPF references. **Site Grabber Wizard UI (`REQ-UX-114`) remains pending Shell UI (Qoder-owned).** `Phase 5 Core (Media + Grabber): 100% COMPLETE.`
| `FEAT-014` | Proxy profiles & authentication | `IMPLEMENTED` | `Shell/DownloadManager.cs:347-385`, `Core/Models/SecretProtector.cs`; `ProxyConfigurationTests.*`, `FtpProxyTests.ProbeAndSegmentedDownload_WorkThroughProxy`, `SecretProtectorTests.*` |
  > **WP-2.2 reconciliation (Loop 10, 2026-11-25) - IMPLEMENTED (Core):** True no-DNS-leak SOCKS5h implemented in `Networking/ProxyFactory.cs` using `ATYP=0x03` remote hostname resolution.
| `FEAT-015` | Settings & configuration persistence | `IMPLEMENTED` | `Shell/DownloadModels.cs:396-447`, `Core/Settings/SettingsStore.cs:29-46`; `Settings/Task078SettingsTests.*`, `SettingsSecretAtAtRestTests` |
| `FEAT-016` | Diagnostics, logging & redaction | `IMPLEMENTED` | `Core/Journal/JournalRedactor.cs:11-43`, `JournalExporter.cs:10`; redaction assertions in `Task078/083/086*` tests and `SpeedGraph/Toast` redaction tests |
  > **Loop 16 reconciliation (2026-11-26) — Core diagnostics/categories/settings implemented (`FEAT-016`, `REQ-UX-109` Core, `REQ-UX-115` Core, `REQ-UX-001`/`002`):** `src/Gannet.Core/Diagnostics/` (`DiagnosticsModels`, `RedactedRollingFileLogger`, `DiagnosticsHealthService`, `DiagnosticsBundleExporter`, `SelfRepairService`), `src/Gannet.Core/Categories/` (`CategoryModels`, `JsonCategoryRepository`, `CategoryMatcher` — 5 built-ins + General, compound extensions, MIME fallback, custom CRUD/reset), and collision-free `src/Gannet.Core/AppConfiguration/` (`AppSettingsModel`, `JsonSettingsService`, `CanonicalUiTerminology` — legacy `Configuration/TorrentSettingsExportImportService.cs` untouched). Tests in `src/Gannet.Core.Tests/{Diagnostics,Categories,Configuration}/`: redaction-before-disk, 8 KiB rotated cap with newest-first read, junction-safe logger, zip bundle with 0 secrets/user names, non-destructive self-repair (important.pdf byte-identical), category CRUD/clamps, 8-section settings clamped to `ResourceLimitsPolicy`, reflection audit with 0 password/telemetry/TLS-bypass properties, jargon-free canonical labels. `LogRedactor` header pattern made inline-safe for prefixed log lines. Verification: 351/351 in 2 consecutive back-to-back runs, 0 failed / 0 skipped; both Core projects 0 errors / 0 warnings; 0 WPF references; 0 new NuGet packages; 0 legacy files modified; 0 Shell/IPC edits.
  > **DEBT-6.1-WINTRUST — CLOSED (Loop 17):** Root cause was the action GUID, not the marshalling: `0x800B0001` is `TRUST_E_PROVIDER_UNKNOWN` (the SoftPub provider registry lookup happens before `WINTRUST_DATA` is read). `WindowsAuthenticodeVerifier` now hardcodes the only valid `SoftPub.h` value `{00AAC56B-CD44-11D0-8CC2-00C04FC295EE}`, uses `ref Guid` + canonical `IntPtr`-only marshalling with `WTD_UI_NONE=2`, `WTD_REVOKE_WHOLECHAIN=1`, `WTD_STATEACTION_VERIFY=1` / `CLOSE=2`, `hwnd=INVALID_HANDLE_VALUE`, and a plain canonical path; `X509Certificate.CreateFromSignedFile` is no longer a trust fallback (signer metadata only after WinTrust succeeds). Live proof: embedded-signed `msedge.exe` -> `Valid` / `RawHResult == 0x00000000`; 1-byte-flipped copy -> `InvalidSignature` / `0x80096010`; unsigned PE -> `Unsigned` / `0x800B0100`; wrong pin -> `UntrustedSigner`; NTFS junction rejected before the trust call. `WP-6.1` is now 100% PASS.
| `FEAT-017` | Installer, uninstaller & updater | `PARTIAL` | custom C# `src/Gannet.Installer`, `packaging/build-installer.ps1`; `InstallerLockedFileTests` 4/4. Updater `Engine/UpdateChecker.cs` plain-HTTPS only — no signature/digest |
| `FEAT-018` | Desktop UI (all 18 screens) & accessibility | `PARTIAL` | 18 screens mapped in `src/Gannet.Shell/**`; `tools/verify-downloads-ui.ps1` UIA smoke; no per-monitor DPI v2, High Contrast or RTL |
| `FEAT-019` | Automated test suite & harnesses | `IMPLEMENTED` | `Gannet.Core.Tests` 3,032 (3,031 pass / 1 flaky), `Gannet.Installer.Tests` 4/4, 4 JS runners; `src/Gannet.Harness/Program.cs` loopback servers |
| `FEAT-020` | FeatureForge specs & parity docs | `IMPLEMENTED` | `docs/specs/TASK-0.70…0.99-SPEC.md`, `docs/evidence/`, `docs/engineering/MASTER-INDEX.md`, `.featureforge/evidence/` |

---

## 4. Current-State Architecture

### 4.1 Verified Current State
**Status:** RECONCILED 2026-11-24. The real solution is a **modular monolith**: `Gannet.Shell` (WPF, `net8.0-windows10.0.19041.0`) + `Gannet.Core` (`net8.0`, engine/policies/persistence) + `Gannet.Host` (stdio native messaging) + `Gannet.Harness` (test servers) + `Gannet.Installer` (custom single-file WinExe embedding `payload.zip`) + two xUnit test projects. **Hybrid engine:** managed segmented HTTP/FTP downloader plus bundled `aria2c.exe` (torrents), `ffmpeg.exe` (mux/remux) and `yt-dlp.exe`. **Primary persistence is JSON** (`downloads.json`, `settings.json`, `<guid>.state.json` journals); SQLite (`Microsoft.Data.Sqlite` 8.0.10) is an append-only event journal and additive store, not the primary downloads/segments database. **IPC:** browser → stdio native host `Gannet.Host` → Named Pipe `Gannet.Capture` in the Shell (no DACL found); aria2 loopback JSON-RPC with per-session secret. See `docs/PHASE-0-AUDIT-REPORT.md` §2.

The Baseline Discovery Protocol below was **executed on 2026-11-24** (Phase 0). Findings replaced the provisional stack (§5.1) without rewriting working code, per `REQ-ARCH-001`. Section 4.2 records the checklist results; the full evidence is in `docs/PHASE-0-AUDIT-REPORT.md`.

### 4.2 Mandatory Phase 0 Repository Inspection Checklist
1. **Build & Solution Topology:** Record framework target (e.g., `.NET 8`, `C++`, `Rust`, `Electron`), UI toolkit (e.g., `WPF`, `WinUI 3`, `Avalonia`, `WinForms`), solution projects, and dependency graph from project files.
2. **Existing Persistence Audit:** Record exact database engine or file format (SQLite, LiteDB, JSON, XML, binary) and schema versions currently stored under `%LOCALAPPDATA%\Gannet` or `%APPDATA%\Gannet`.
3. **Engine & Networking Audit:** Identify whether downloads use `SocketsHttpHandler`, `HttpClient`, `WinHTTP`, `libcurl`, or custom sockets; verify whether dynamic segmentation and work-stealing exist.
4. **Browser & IPC Audit:** Inspect extension manifest version (MV2 vs. MV3), native messaging host executable, registry keys (`HKCU\Software\Google\Chrome\NativeMessagingHosts\...`), and local IPC transport (Named Pipes, localhost HTTP, gRPC, WM_COPYDATA).
5. **Security Posture Audit:** Verify TLS validation callbacks, credential storage mechanism (plaintext vs. DPAPI vs. Windows Credential Manager), Mark-of-the-Web (`Zone.Identifier`) tagging, filename sanitization, and IPC ACLs.
6. **Test & FeatureForge Audit:** Cross-reference every FeatureForge "Completed" claim against actual passing tests and runtime code paths. Flag every discrepancy in Section 20.

---

## 5. Target Architecture

### 5.1 Provisional Technology Stack & Preservation Mandate
> **Preservation Mandate (`REQ-ARCH-001`):** If Phase 0 reveals a working existing stack (e.g., WPF instead of WinUI 3, or C++/Rust engine), **keep the working technology stack** and apply the component boundaries, contracts, UX specifications, and security controls in this blueprint to that stack. Do not rewrite working code merely for aesthetic modernization.

The provisional stack below was **resolved against the repository on 2026-11-24**. Each tag now carries its verified classification; the working stack is preserved per `REQ-ARCH-001`:
* **`[ASSUMPTION-001]` Runtime & Language — `MODIFIED`:** .NET 8 SDK 8.0.428 / runtime 8.0.34 (`dotnet --info`, win-x64), C# 12. `Gannet.Core`/`Host`/`Harness`/tests target `net8.0`; Shell targets `net8.0-windows10.0.19041.0`; Installer `net8.0-windows`. The host is `Gannet.Host` (`src/Gannet.Host/Gannet.Host.csproj`), **not** `Gannet.NativeHost.exe`; it is framework-dependent in dev and self-contained only in the installer payload (`packaging/build-installer.ps1`). **Native AOT is not used; no sub-30 ms startup target is verified.**
* **`[ASSUMPTION-002]` Desktop UI Framework — `MODIFIED`:** WPF confirmed (`UseWPF=true` in `src/Gannet.Shell/Gannet.Shell.csproj`), WinUI 3 / WindowsAppSDK / `CommunityToolkit.Mvvm` **absent**. ThemeManager + 5 locale catalogs exist; per-monitor DPI v2, High Contrast and UIA Live-Region `Polite` support **not found** (see audit report §5).
* **`[ASSUMPTION-003]` Persistence Engine — `MODIFIED`:** `Microsoft.Data.Sqlite` 8.0.10 is present and WAL is used (`Core/Journal/TorrentJournal.cs:8-11`, `Queue/QueueRepository.cs:26-45`, `Settings/SettingsStore.cs:29-46`), but it is an **append-only event journal / additive store**, not the primary download/segment store. Primary state is JSON: `Shell/DownloadModels.cs:1723-1725` (`downloads.json` + `.bak`), `:396-397` (`settings.json`), `DownloadManager.cs:598` (`<guid>.state.json` journals). Atomic writes use `File.Replace`/`File.Move`. No numbered SQL migrations, `schema_migrations`, `gannet.db` or `PRAGMA quick_check` found.
* **`[ASSUMPTION-004]` Local IPC Transport — `MODIFIED`:** Named Pipes confirmed (`Shell/CaptureService.cs:114-115`, pipe name `Gannet.Capture` at `:51-55`), but the pipe is created **without a `PipeSecurity`/DACL and without a SID-scoped name**. Torrent engine uses loopback JSON-RPC + WebSocket with `--rpc-listen-all=false` and a random secret (`Core/Engine/Aria2Engine.cs:90-96`). No localhost HTTP listener exists in production (the only `HttpListener` is a test smoke at `MainWindow.xaml.cs:9663`).
* **`[ASSUMPTION-005]` Secret Storage — `MODIFIED`:** DPAPI confirmed via `Core/Models/SecretProtector.cs:40-72` (`ProtectedData.CurrentUser`, `optionalEntropy: null`, legacy plaintext passthrough), `SavedLogin.ProtectedPassword`, `ProxyProfile.ProtectedPassword`, `Resolver/MetadataCacheStore.cs:35-57`. Windows Credential Manager (`CredWrite`/`CredRead`) **absent**. **Gap:** `downloads.json` persists `AuthPass` and `BrowserCookies` in clear (`Shell/DownloadModels.cs:1758,1762,1834-1841`) and `Shell/BrowserCookieStore.cs:23,127-128` writes `cookie-cache.json` plaintext.
* **`[ASSUMPTION-006]` Browser Extension — `CONFIRMED` (with permission drift):** MV3 confirmed in `extension/manifest.json:2` and in the generated Firefox build `extension-firefox/manifest.json:2` (v1.0.0, gecko id `gannet-connector@example.com`, written by `extension/build-firefox.ps1`; that folder is gitignored build output, regenerated by packaging and CI before use). Permissions `cookies`, `webRequest`, `tabs`, `scripting` are **always requested**, not opt-in; `alarms` absent; `http://*/*`,`https://*/*` content scripts on all frames. Capture policy and replay guards are implemented and unit-tested.

### 5.2 Architectural Style: Modular Monolith + Minimal Out-of-Process Bridge
Gannet runs as a **single desktop application process (`Gannet.exe`)** containing cleanly decoupled in-process assemblies (UI, Application Services, Core Engine, Persistence, Security), accompanied by **one lightweight out-of-process executable (`Gannet.NativeHost.exe`)** spawned on demand by web browsers via the standard Native Messaging protocol. No microservices, no background Windows Service running as `SYSTEM`, and no embedded local HTTP server are used.

### 5.3 Complete System Architecture Diagram

```mermaid
flowchart TB
    subgraph BrowserZone["Browser Process Space (Untrusted Input Boundary)"]
        EXT["Gannet Browser Extension (MV3)<br/>Capture Rules | Media Detector | Context Menu"]
    end

    subgraph BridgeZone["Native Messaging Bridge (Per-User, Ephemeral)"]
        NMH["Gannet.NativeHost.exe<br/>Stdin/Stdout Framing | Schema Validator | App Launcher"]
    end

    subgraph DesktopApp["Gannet.exe (Single-Instance Standard User Process)"]
        subgraph UILayer["Presentation Layer (MVVM)"]
            MAIN["Main Window & Tray Host"]
            DLGS["18 Zero-Confusion Dialogs<br/>(Add URL, Progress, Settings, Grabber, etc.)"]
        end

        subgraph AppLayer["Application & Orchestration Layer"]
            IPC["Named Pipe IPC Server<br/>(Current-User DACL)"]
            ORCH["Download Orchestrator"]
            QUEUE["Queue & Scheduler Engine"]
            CAT["Category & Path Resolver"]
            GRAB["Site Grabber & Media Coordinator"]
            UPD["Signed Update Checker"]
        end

        subgraph EngineLayer["Core Download Engine"]
            SM["Download State Machine"]
            SEG["Dynamic Segment Coordinator"]
            NET["HTTP/HTTPS/FTP Network Stack<br/>(SocketsHttpHandler / TLS / Proxy)"]
            THROT["Token-Bucket Bandwidth & Quota Manager"]
            VERIF["Integrity & MOTW Security Writer"]
        end

        subgraph InfraLayer["Persistence, Security & Diagnostics"]
            DB["SQLite WAL Store<br/>(Downloads, Segments, Queues)"]
            CFG["Atomic JSON Settings Store"]
            VAULT["Windows DPAPI / Credential Vault"]
            LOG["Structured Redacting Logger"]
        end
    end

    subgraph OSResources["Windows OS & External Targets"]
        FS["NTFS File System<br/>(Part Files + Final Files + Zone.Identifier)"]
        CRED["Windows Credential Manager / DPAPI"]
        REMOTE["Remote HTTP/HTTPS/FTP Servers"]
    end

    EXT -- "Native Messaging (stdio length-prefixed JSON)" --> NMH
    NMH -- "Named Pipe IPC (ACL-restricted)" --> IPC
    MAIN & DLGS <--> ORCH & QUEUE & CAT & GRAB & UPD
    IPC --> ORCH & GRAB
    ORCH --> SM & QUEUE & CAT
    QUEUE --> ORCH
    GRAB --> ORCH
    SM --> SEG --> NET
    SEG --> THROT
    SEG --> VERIF
    NET <--> REMOTE
    VERIF --> FS
    ORCH & SEG & QUEUE --> DB
    MAIN & ORCH --> CFG
    NET & ORCH --> VAULT --> CRED
    ORCH & NET & IPC --> LOG
```

### 5.4 Component Dependency Graph

```mermaid
flowchart LR
    UI["Gannet.UI<br/>(Views & ViewModels)"]
    APP["Gannet.App<br/>(Orchestration, IPC, Queues, Scheduler)"]
    CORE["Gannet.Core<br/>(Download Engine, Segments, Networking)"]
    DATA["Gannet.Persistence<br/>(SQLite WAL, JSON Config, Migrations)"]
    SEC["Gannet.Security<br/>(DPAPI Vault, Path Guard, URL/Header Validator, Redactor)"]
    CONTRACTS["Gannet.Contracts<br/>(DTOs, Interfaces, Error Codes, Enums)"]
    NMH["Gannet.NativeHost<br/>(Stdio <-> Named Pipe Bridge)"]
    EXT["Gannet.Extension<br/>(TypeScript MV3)"]

    UI --> APP
    UI --> CONTRACTS
    APP --> CORE
    APP --> DATA
    APP --> SEC
    APP --> CONTRACTS
    CORE --> SEC
    CORE --> CONTRACTS
    DATA --> SEC
    DATA --> CONTRACTS
    NMH --> SEC
    NMH --> CONTRACTS
    EXT -. "JSON Protocol Contract" .-> NMH
```

*Dependency Invariant (`REQ-ARCH-002`):* `Gannet.Core` MUST have zero dependency on `Gannet.UI` or Windows UI frameworks, enabling headless unit, integration, fuzz, and stress testing.

### 5.5 Application Startup and Shutdown Lifecycle Diagram

```mermaid
sequenceDiagram
    participant OS as Windows OS / User
    participant App as Gannet.exe
    participant Mutex as Single-Instance Mutex
    participant Store as Persistence & Vault
    participant Engine as Download Orchestrator
    participant IPC as Named Pipe Server
    participant UI as Main Window / Tray

    OS->>App: Launch (User / Startup / NativeHost / Protocol)
    App->>Mutex: Acquire Global\Gannet_SingleInstance_<UserSID>
    alt Secondary Instance
        Mutex-->>App: Already Held
        App->>IPC: Forward CLI Args / BringToFront
        App-->>OS: Exit Code 0
    else Primary Instance
        App->>Store: Load Settings (validate & fallback corrupt keys)
        App->>Store: Open SQLite WAL + Run Schema Migrations
        App->>Store: Reconcile Interrupted Downloads (Running -> Paused/Recoverable)
        App->>IPC: Start Named Pipe Server (Current-User DACL)
        App->>UI: Initialize Theme, DPI, Tray Icon, Main Window (or minimized)
        App->>Engine: Start Scheduler & Auto-Resume Eligible Queues
    end

    Note over OS,UI: Graceful Shutdown / WM_QUERYENDSESSION
    OS->>App: User Exit or Windows Shutdown/Logoff
    App->>Engine: Broadcast GracefulPauseAll (timeout: 4s)
    Engine->>Engine: Stop sockets, flush write buffers to disk
    Engine->>Store: Atomic Checkpoint (Segment offsets + State=Paused)
    App->>IPC: Close Named Pipe Server
    App->>Store: WAL Checkpoint (TRUNCATE) & Close SQLite
    App->>Mutex: Release Mutex
    App-->>OS: Exit Code 0
```

### 5.6 Installation and Upgrade Lifecycle Diagram

```mermaid
stateDiagram-v2
    [*] --> Preflight: Launch Installer / Updater
    Preflight --> SignatureCheck: Verify Authenticode / SHA-256
    SignatureCheck --> Aborted: Invalid Signature (Hard Fail)
    SignatureCheck --> RunningAppCheck: Valid Package
    RunningAppCheck --> GracefulClose: Gannet.exe Running
    GracefulClose --> BackupState: App Flushed & Exited
    RunningAppCheck --> BackupState: Not Running
    BackupState --> Staging: Backup SQLite DB + settings.json
    Staging --> AtomicSwap: Stage binaries to temp dir
    AtomicSwap --> RegisterIntegrations: Swap binaries
    AtomicSwap --> Rollback: Write/Lock Failure
    RegisterIntegrations --> PostInstallVerify: Register Native Messaging Manifests & Shortcuts
    PostInstallVerify --> Ready: Health Check Passed
    PostInstallVerify --> Rollback: Verification Failed
    Rollback --> Restored: Restore Previous Binaries & DB Backup
    Restored --> [*]
    Ready --> [*]
```

---

## 6. Component Responsibilities

Each major component has strictly bounded ownership to prevent god-classes and hidden side effects.

### 6.1 Application Host & Lifecycle (`Gannet.App.Host`)
* **Responsibility:** Process bootstrap, single-instance enforcement, CLI argument forwarding, Windows session/power event listening (`WM_QUERYENDSESSION`, `PBT_APMSUSPEND`, `PBT_APMRESUMEAUTOMATIC`), unhandled exception capture, and ordered graceful shutdown.
* **Internal Design:** Uses per-user named Mutex (`Local\Gannet_Instance_<UserSID>`) + Named Pipe signal channel; coordinates an ordered startup pipeline (Logging → Security/Path Init → Config → SQLite Migration → Crash Recovery → IPC → Scheduler → UI).
* **Inputs / Outputs:** CLI flags (`--minimized`, `--add-url`, `--from-native-host`), OS power/session events → lifecycle state transitions and exit codes.
* **Dependencies:** All internal layers for composition root DI wiring.
* **Public Interfaces:** `IAppLifecycleService`, `IPowerStateMonitor`.
* **Data Ownership:** Owns runtime process state only; zero durable schema ownership.
* **Failure Behavior:** On unhandled fatal exception, writes sanitized crash report to `%LOCALAPPDATA%\Gannet\CrashDumps\`, triggers emergency segment offset flush (max 1500 ms budget), and displays a plain-English crash recovery banner on next start.
* **Security Boundaries:** Runs strictly at Medium Integrity Level (standard user); refuses elevation for normal execution.
* **Testing Requirements:** Multi-launch race test, simulated `WM_QUERYENDSESSION` shutdown test, sleep/wake transition test.

### 6.2 Core Download Engine (`Gannet.Core`)
* **Responsibility:** Protocol transfer execution (HTTP/1.1, HTTP/2, HTTPS, FTP/FTPS), dynamic range segmentation, work-stealing segment splits, byte-accurate disk assembly, resume validation, checksum verification, bandwidth shaping, and retry policy execution.
* **Internal Design:** Lock-free/channel-coordinated per-download `DownloadSession` owning `1..N` `SegmentWorker` async tasks, writing to pre-allocated or sparse `.rdmpart` staging files via bounded async file buffers (`RandomAccess.WriteAsync`), reporting progress via throttled telemetry-free snapshots (max 10 Hz to UI).
* **Inputs / Outputs:** `DownloadRequest`, `EnginePolicy`, `CancellationToken` → `DownloadProgressSnapshot`, `DownloadCompletionResult`, `StructuredError`.
* **Dependencies:** `Gannet.Contracts`, `Gannet.Security`.
* **Public Interfaces:** `IDownloadEngine`, `ISegmentCoordinator`, `IProtocolClient`, `IBandwidthLimiter`.
* **Data Ownership:** Owns in-memory active transfer state and staging `.rdmpart` byte ranges during active execution; emits durable checkpoint events to `Gannet.Persistence`.
* **Failure Behavior:** Classifies every exception into deterministic `DownloadErrorCode` (transient vs. permanent vs. user-action-required); never leaves half-renamed final files.
* **Security Boundaries:** Enforces strict TLS validation, redirect scheme/host guards, header sanitization, response size limits, and safe filename/path resolution before opening any file handle.
* **Testing Requirements:** Mock HTTP server suite (chunked, Range 206, 200 fallback, slow loris, mid-stream TCP RST, ETag change, redirect chains, 401/407 auth, >4 GiB sparse tests).

### 6.3 Download Orchestrator, Queue & Scheduler (`Gannet.App.Orchestration`)
* **Responsibility:** Translates user/browser/grabber requests into persisted download records, resolves categories and save paths, enforces global and per-queue concurrency caps, drives scheduled queue windows, and executes post-completion actions (e.g., sleep/shutdown with countdown cancellation).
* **Internal Design:** Single-writer actor/channel loop serializing state transitions to eliminate race conditions between UI commands, browser captures, and scheduler triggers.
* **Inputs / Outputs:** User commands, IPC capture requests, scheduler timer ticks → state mutations, engine start/pause/cancel directives, UI change notifications.
* **Dependencies:** `Gannet.Core`, `Gannet.Persistence`, `Gannet.Security`, `Gannet.Contracts`.
* **Public Interfaces:** `IDownloadOrchestrator`, `IQueueManager`, `ISchedulerService`, `ICategoryResolver`.
* **Data Ownership:** Owns logical coordination of downloads, queues, schedules, and category rules (persisted via `Gannet.Persistence`).
* **Failure Behavior:** If a download fails in a queue, marks it with exact reason, applies queue retry policy, and advances to the next queued item without stalling the queue.
* **Security Boundaries:** Validates all incoming IPC requests identically to untrusted network input; deduplicates rapid-fire capture floods (rate limit: max 20 captures/sec).
* **Testing Requirements:** Concurrency stress tests, queue priority ordering tests, midnight/DST schedule boundary tests, restart recovery tests.

### 6.4 Persistence & Configuration Layer (`Gannet.Persistence`)
* **Responsibility:** Durable storage for download metadata, segment maps, queues, schedules, categories, proxy profiles (non-secret metadata), and user settings; atomic commits; schema migrations; corruption detection and backup recovery.
* **Internal Design:** SQLite in `WAL` mode (`synchronous=NORMAL` during streaming checkpoints, `synchronous=FULL` on state transitions) + atomic temp-write/fsync/replace for `settings.json`.
* **Inputs / Outputs:** Domain entities and checkpoint deltas → persisted records and migration reports.
* **Dependencies:** `Gannet.Contracts`, `Gannet.Security`.
* **Public Interfaces:** `IDownloadRepository`, `IQueueRepository`, `ISettingsStore`, `IMigrationRunner`.
* **Data Ownership:** Sole owner of `%LOCALAPPDATA%\Gannet\data\gannet.db` and `%LOCALAPPDATA%\Gannet\config\settings.json`.
* **Failure Behavior:** On SQLite corruption (`PRAGMA quick_check` failure), archives corrupt file with timestamp, restores latest verified rolling backup (`gannet.db.bak.1`), and surfaces a clear recovery banner to the user.
* **Security Boundaries:** Stores zero plaintext passwords, tokens, or browser cookies on disk; enforces strict NTFS ACLs (current user only) on data directory.
* **Testing Requirements:** Simulated power-loss write tests, corrupted JSON recovery tests, forward schema migration tests from every prior version.

### 6.5 Security & Credential Vault (`Gannet.Security`)
* **Responsibility:** Secret storage/retrieval via Windows DPAPI/Credential Manager, URL & redirect validation, filename sanitization, NTFS symlink/reparse-point verification, Mark-of-the-Web (`Zone.Identifier`) tagging, and log redaction.
* **Internal Design:** Stateless security validators + OS-backed secret vault wrapper; zero custom cryptography.
* **Inputs / Outputs:** Raw URLs, headers, server filenames, file paths, secrets, log payloads → validated/sanitized outputs or explicit `SecurityViolationException`.
* **Dependencies:** Windows native APIs (`CryptProtectData`, `CredWrite`, `CreateFileW` with reparse checks), `Gannet.Contracts`.
* **Public Interfaces:** `ICredentialVault`, `IUrlSecurityValidator`, `ISafeFilePathGuard`, `ILogRedactor`, `IMotwWriter`.
* **Data Ownership:** Owns Windows Credential Manager entries prefixed `Gannet:` and DPAPI-encrypted blobs.
* **Failure Behavior:** Fail-closed on all security checks (invalid TLS, path traversal, reparse-point escape, untrusted IPC caller).
* **Security Boundaries:** Core security enforcement boundary for the entire application.
* **Testing Requirements:** Adversarial path traversal test vectors (`..\`, `CON`, `NUL`, ADS `file.exe:evil`, long paths, NTFS junction escapes), URL smuggling tests, secret redaction regex unit tests.

### 6.6 Browser Extension & Native Messaging Host (`Gannet.Extension`, `Gannet.NativeHost`)
* **Responsibility:** Intercept eligible browser downloads, expose right-click "Download with Gannet" and "Grab Site" context menus, detect non-DRM streaming media playlists on active tabs, and securely relay metadata + ephemeral session headers to `Gannet.exe`.
* **Internal Design:** MV3 service worker communicating via `chrome.runtime.connectNative("org.gannet.nativehost")` to `Gannet.NativeHost.exe`, which validates JSON schema and forwards over the ACL-protected Named Pipe to `Gannet.exe` (auto-launching `Gannet.exe` if closed and permitted by user setting).
* **Inputs / Outputs:** Browser download/webRequest/media events → structured capture payloads and acknowledgment status (`captured` / `fallback_to_browser`).
* **Dependencies:** Browser WebExtension APIs, Native Messaging manifests, `Gannet.Contracts`.
* **Public Interfaces:** Native Messaging JSON Protocol v1 (`Section 7.5`).
* **Data Ownership:** Extension stores only lightweight user capture preferences in `chrome.storage.local`; never stores downloaded files or persistent credentials.
* **Failure Behavior:** If `Gannet.exe` is unreachable or rejects a payload within `1500 ms`, the extension immediately falls back to native browser downloading and shows a non-blocking badge indicator—never silently swallowing a user's download.
* **Security Boundaries:** Explicit `allowed_origins` / `allowed_extensions` allowlist in Native Messaging manifests; strict message size cap (`256 KiB`); zero execution of browser-supplied commands or arbitrary file paths.
* **Testing Requirements:** Chromium & Firefox E2E capture tests, host-crash fallback tests, spoofed origin rejection tests, oversized payload rejection tests.

### 6.7 Desktop Presentation Layer (`Gannet.UI`)
* **Responsibility:** Renders all 18 Zero-Confusion UX screens, tray icon, drag-and-drop drop target, notifications, theme/DPI adaptation, keyboard navigation, and Windows UI Automation accessibility tree.
* **Internal Design:** Strict MVVM separation; Views contain zero business/network/IO logic; ViewModels consume throttled immutable state snapshots on the UI dispatcher thread to maintain 60 FPS even with 10,000+ list entries (virtualized list views).
* **Inputs / Outputs:** User gestures, keyboard shortcuts, drag-and-drop URLs → orchestration commands and visual state rendering.
* **Dependencies:** `Gannet.App`, `Gannet.Contracts`.
* **Public Interfaces:** `INavigationService`, `IDialogService`, `INotificationService`.
* **Data Ownership:** Owns transient UI layout state (column widths, window bounds, splitter positions), persisted via `ISettingsStore`.
* **Failure Behavior:** Never blocks UI thread on network/disk I/O; renders inline validation and non-modal error recovery banners rather than cryptic modal exception boxes.
* **Security Boundaries:** Treats all remote-supplied strings (filenames, URLs, server messages, page titles) as untrusted plain text; disables HTML/markup injection and truncates display strings safely against UI spoofing (e.g., RTL override characters `U+202E`).
* **Testing Requirements:** UI automation tests for all 18 screens, 100%–300% DPI scaling checks, Narrator/NVDA accessibility pass, RTL/pseudolocalization layout checks.

### 6.8 Diagnostics & Redacting Logger (`Gannet.Diagnostics`)
* **Responsibility:** Produces structured local rolling logs (JSONL/text), diagnostic health checks (browser host status, disk permissions, proxy connectivity), and a one-click sanitized Diagnostic Bundle (`.zip`) for user-initiated troubleshooting.
* **Internal Design:** Asynchronous bounded ring-buffer writer with mandatory pre-sink `ILogRedactor` pipeline stripping `Authorization`, `Cookie`, `Set-Cookie`, `Proxy-Authorization`, URL query tokens (`token=`, `key=`, `sig=`, `auth=`), and user credentials before bytes ever touch disk.
* **Inputs / Outputs:** Structured log events → rolling local log files (max 5 files × 10 MiB = 50 MiB cap).
* **Dependencies:** `Gannet.Security`, `Gannet.Contracts`.
* **Public Interfaces:** `IAppLogger`, `IDiagnosticsService`.
* **Data Ownership:** Owns `%LOCALAPPDATA%\Gannet\logs\`.
* **Failure Behavior:** If log disk write fails (e.g., disk full), drops log entries silently in memory and surfaces a single non-fatal warning—never crashes a download.
* **Security Boundaries:** Never auto-uploads logs; diagnostic bundles require explicit user review and manual export.
* **Testing Requirements:** Secret-leakage unit & integration tests verifying zero cookies/auth headers appear in log files or diagnostic zips.

### 6.9 Installer, Uninstaller & Signed Updater (`Gannet.Setup`, `Gannet.Updater`)
* **Responsibility:** Clean per-user (default) or optional per-machine installation, Native Messaging manifest registration, clean uninstallation (preserving user downloaded files by default and optionally removing app data), and cryptographically verified update delivery.
* **Internal Design — `[ASSUMPTION-007]` `MODIFIED`:** the installer is neither Inno nor WiX nor MSIX. It is a **custom C# WPF WinExe** (`src/Gannet.Installer`, `Installer.csproj`) published self-contained single-file by `packaging/build-installer.ps1` with `payload.zip` embedded, installing per-user to `%LOCALAPPDATA%\Programs\Gannet`, `dist/SetupGannet.exe` (361,836,023 bytes). **Signed release manifest, Ed25519, pinned public key and Authenticode verification are absent**; `Engine/UpdateChecker.cs:45-101` performs one plain HTTPS JSON GET. An unreferenced RSA private key (`packaging/gannet-private.pem`, PKCS#8) exists in the repo and is ignored by `.gitignore:26` only.
* **Inputs / Outputs:** Release manifest & installer binary → verified in-place upgrade or rollback.
* **Dependencies:** `Gannet.Security`, Windows Registry (`HKCU` default), Windows Shell.
* **Public Interfaces:** `IUpdateService`.
* **Data Ownership:** Owns installation metadata and Native Messaging host registration keys.
* **Failure Behavior:** Atomic staging with automatic rollback on failure; never deletes user's downloaded files on uninstall or failed upgrade.
* **Security Boundaries:** Dual signature verification (Ed25519 manifest signature + SHA-256 hash + Authenticode signer check); HTTPS-only download; rejects downgrades (version monotonicity check).
* **Testing Requirements:** Fresh install, in-place upgrade with active paused downloads, interrupted upgrade rollback test, clean uninstall verification.

---

## 7. Component Contracts and Interfaces

### 7.1 Core Engine Contract (`IDownloadEngine`)
```csharp
public interface IDownloadEngine
{
    Task<ProbeResult> ProbeAsync(
        DownloadProbeRequest request,
        CancellationToken cancellationToken);

    Task<DownloadExecutionHandle> StartAsync(
        DownloadExecutionPlan plan,
        IProgress<DownloadProgressSnapshot> progress,
        CancellationToken cancellationToken);

    Task PauseAsync(Guid downloadId, TimeSpan flushTimeout, CancellationToken cancellationToken);
    Task CancelAsync(Guid downloadId, bool deleteTemporaryFiles, CancellationToken cancellationToken);
    Task ApplySpeedLimitAsync(Guid? downloadId, long? bytesPerSecond);
}
```
* **Contract Invariants (`REQ-INT-001`):**
  * `ProbeAsync` MUST NOT create any destination file on disk; it resolves redirects, extracts validated filename, checks `Accept-Ranges: bytes`, `Content-Length`, `ETag`, `Last-Modified`, and `Content-Type`.
  * `PauseAsync` MUST flush all in-memory segment buffers and emit a consistent checkpoint before returning.
  * `CancelAsync` with `deleteTemporaryFiles: true` MUST remove `.rdmpart` files securely without affecting already-completed files.

### 7.2 Orchestrator Contract (`IDownloadOrchestrator`)
```csharp
public interface IDownloadOrchestrator
{
    Task<AddDownloadResult> EnqueueAsync(CreateDownloadCommand command, CancellationToken ct);
    Task StartNowAsync(Guid downloadId, CancellationToken ct);
    Task PauseAsync(Guid downloadId, CancellationToken ct);
    Task ResumeAsync(Guid downloadId, CancellationToken ct);
    Task RetryAsync(Guid downloadId, RetryOptions options, CancellationToken ct);
    Task RefreshAddressAsync(Guid downloadId, Uri newUrl, EphemeralHttpContext? freshContext, CancellationToken ct);
    Task RemoveAsync(Guid downloadId, RemoveMode mode, CancellationToken ct);
    Task MoveToQueueAsync(Guid downloadId, Guid queueId, int? position, CancellationToken ct);
}
```

### 7.3 Persistence Contract (`IDownloadRepository`)
```csharp
public interface IDownloadRepository
{
    Task<DownloadRecord?> GetByIdAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyList<DownloadRecord>> QueryAsync(DownloadFilter filter, CancellationToken ct);
    Task UpsertDownloadAsync(DownloadRecord record, CancellationToken ct);
    Task SaveSegmentCheckpointAsync(Guid downloadId, IReadOnlyList<SegmentState> segments, long totalDownloadedBytes, CancellationToken ct);
    Task TransitionStateAsync(Guid downloadId, DownloadState expectedFrom, DownloadState nextState, ErrorDetail? error, CancellationToken ct);
    Task<int> RecoverInterruptedDownloadsAsync(CancellationToken ct);
}
```
* **Atomicity Rule (`REQ-INT-002`):** `TransitionStateAsync` MUST enforce optimistic state validation (`WHERE id = @id AND state = @expectedFrom`) inside a SQLite transaction to prevent concurrent double-starts or duplicate completions.

### 7.4 Credential Vault Contract (`ICredentialVault`)
```csharp
public interface ICredentialVault
{
    Task SaveSecretAsync(string secretKey, ReadOnlyMemory<byte> secretUtf8, CancellationToken ct);
    Task<SecureSecretHandle?> ReadSecretAsync(string secretKey, CancellationToken ct);
    Task DeleteSecretAsync(string secretKey, CancellationToken ct);
}
```
* **Memory Hygiene (`REQ-INT-003`):** `SecureSecretHandle` implements `IDisposable` and zeros its pinned byte buffer (`CryptographicOperations.ZeroMemory`) on disposal. Ephemeral browser cookies/auth headers passed for a single download are held in memory only—never written to SQLite or disk logs.

### 7.5 Native Messaging & Named Pipe IPC Protocol (v1)
Both browser-to-host (stdio, 4-byte little-endian length prefix + UTF-8 JSON) and host-to-app (Named Pipe `\\.\pipe\Gannet.Ipc.<UserSID>`, same framing) share a single strictly versioned envelope:

```json
{
  "protocolVersion": 1,
  "messageId": "9f82b0c2-3b7d-4e92-9b2a-4c31a92a1e10",
  "timestampUtc": "2026-11-24T01:00:00Z",
  "type": "CaptureDownloadRequest",
  "sourceBrowser": "chromium",
  "payload": {
    "url": "https://example.org/files/archive.zip",
    "referrer": "https://example.org/downloads",
    "suggestedFilename": "archive.zip",
    "mimeType": "application/zip",
    "fileSizeBytes": 104857600,
    "httpMethod": "GET",
    "ephemeralHeaders": {
      "User-Agent": "Mozilla/5.0 ...",
      "Cookie": "session=redacted-in-memory-only"
    },
    "captureTrigger": "automatic_intercept"
  }
}
```
* **Protocol Security Rules (`REQ-INT-004`):**
  1. Maximum message frame size: **262,144 bytes (256 KiB)**. Oversized frames are dropped immediately and connection closed.
  2. Allowed `type` enum values: `Ping`, `GetStatus`, `CaptureDownloadRequest`, `CaptureMediaStreamRequest`, `CaptureSiteGrabRequest`, `BatchCaptureRequest`. Unknown types are rejected with `ERR_UNKNOWN_MESSAGE_TYPE`.
  3. Allowed URL schemes in `url`: `http`, `https`, `ftp`, `ftps` ONLY. `file://`, `javascript:`, `data:`, `blob:`, `smb://`, and UNC paths are unconditionally rejected.
  4. `suggestedFilename` is treated purely as an untrusted hint and MUST pass `ISafeFilePathGuard` before display or disk use.
  5. Response MUST arrive within `1500 ms` with `{ "protocolVersion": 1, "inReplyTo": "...", "status": "Accepted" | "Rejected" | "FallbackToBrowser", "reasonCode": "..." }`.

---

## 8. Download Engine Design

### 8.1 Download Lifecycle State Machine

```mermaid
stateDiagram-v2
    [*] --> Created: User / Browser / Queue creates task
    Created --> Probing: Start requested
    Created --> Queued: Added to inactive/full queue

    Queued --> Probing: Queue slot available
    Queued --> Paused: User pauses queued item
    Queued --> Cancelled: User removes

    Probing --> PreparingFile: Valid response (200/206)
    Probing --> WaitingRetry: Transient error (timeout/5xx/DNS)
    Probing --> Failed: Permanent error (404/403/TLS/Invalid URL)
    Probing --> AuthRequired: HTTP 401 / 407

    PreparingFile --> Downloading: Pre-allocation / Resume check OK
    PreparingFile --> Failed: Disk full / Permission denied / Path unsafe

    Downloading --> Pausing: User Pause / App Shutdown / Sleep
    Downloading --> WaitingRetry: Transient socket drop / 503
    Downloading --> AuthRequired: Session expired (401/403 mid-transfer)
    Downloading --> Verifying: All byte ranges complete
    Downloading --> Failed: Unrecoverable I/O or server error
    Downloading --> Cancelled: User cancels

    Pausing --> Paused: Buffers flushed & SQLite checkpointed
    Paused --> Probing: User resumes (re-validates ETag/Range)
    Paused --> Queued: User moves to queue
    Paused --> Cancelled: User removes

    WaitingRetry --> Probing: Backoff timer elapsed
    WaitingRetry --> Paused: User pauses retry
    WaitingRetry --> Failed: Max retries exhausted

    AuthRequired --> Probing: User provides credentials or refreshed link
    AuthRequired --> Cancelled: User cancels

    Verifying --> Finalizing: Size & optional hash match
    Verifying --> Failed: Integrity mismatch (corrupt segment / bad hash)

    Finalizing --> Completed: Atomic rename + Zone.Identifier MOTW written
    Finalizing --> Failed: Destination rename conflict / locked file

    Failed --> Probing: User clicks Retry / Refresh Link
    Failed --> Cancelled: User removes

    Completed --> [*]
    Cancelled --> [*]
```

### 8.2 Protocol Support & Limitations
| Protocol | Support Level | Implementation Rules & Limitations |
| :--- | :--- | :--- |
| **HTTP/1.1 & HTTPS** | Full | `SocketsHttpHandler` with TLS 1.2/1.3, connection pooling per host, `Range` requests, chunked transfer encoding, `Content-Encoding: identity` default for binary downloads (prevents transparent decompression size mismatch). |
| **HTTP/2** | Full | Negotiated via ALPN over TLS; engine automatically caps parallel streams per host (`default: 8`, `max: 16`) so HTTP/2 multiplexing does not overload origin servers. |
| **HTTP/3 (QUIC)** | Opt-in / Progressive | Disabled by default until runtime OS MsQuic stability is verified; gracefully falls back to HTTP/2 over TLS. |
| **FTP / FTPS** | Basic (Legacy Compatibility) | Passive mode (`PASV`/`EPSV`) only; `REST` command for resume if server advertises `REST STREAM`; single-connection default (max 2 segments due to strict FTP server limits). Plaintext FTP displays a clear "Unencrypted connection" badge (`REQ-ENG-001`). |
  > **WP-2.2 reconciliation (Loop 10, 2026-11-25) - IMPLEMENTED (Core):** `src/Gannet.Core/Networking/FtpBackendAdapter.cs` is a new pluggable route (plain-FTP unencrypted warning gate, explicit/implicit FTPS TLS 1.2+ with online revocation, passive-mode SSRF/bounce guard, REST resume). Existing `Engine/FtpProtocol.cs` and its tests are untouched (`REQ-ARCH-001`).

### 8.3 Dynamic Connection Segmentation & Work-Stealing Workflow
* **Eligibility (`REQ-ENG-002`):** Multi-segment downloading activates ONLY when all conditions hold:
  > **WP-2.1 reconciliation (Loop 5, 2026-11-24):** IMPLEMENTED via `SegmentScheduler.SegmentationEnabled` in `src/Gannet.Core/Engine/SegmentScheduler.cs` (ranges + >2 MiB + cap>1). Test: `SegmentSchedulerTests.Segmentation_IsDisabled_WithoutRangesOrSmallFilesOrThrottle`.
  1. Server returns `Accept-Ranges: bytes` (or valid `206 Partial Content` on probe).
  2. `Content-Length` is known and strictly greater than `MinimumSegmentSize` (**2 MiB** default).
  3. Server is not throttling connections (no HTTP `429 Too Many Requests` or `503` on secondary connections).
* **Dynamic Work-Stealing (`REQ-ENG-003`):** Rather than static fixed slices that leave one slow trailing connection bottlenecking the end of a file, whenever a worker finishes its assigned byte range, the `SegmentCoordinator` locates the active worker with the largest remaining byte range (`remaining >= 2 * MinimumSplitSize`, where `MinimumSplitSize = 1 MiB`), atomically bifurcates its end boundary (`newEnd = currentOffset + remaining / 2`), updates the active worker's upper bound, and spawns a fresh `Range: bytes=newStart-oldEnd` request on the idle slot.
  > **WP-2.1 reconciliation (Loop 5, 2026-11-24):** IMPLEMENTED via `SegmentScheduler.TryClaimOrStealSegment` / `TryTakeSegment` / `CompleteSegment` (midpoint split, exclusive claim, 16-segment ceiling). Tests: `SegmentSchedulerTests.WorkStealing_*` and real loopback multi-segment download.
* **Adaptive Backoff (`REQ-ENG-004`):** If a newly opened segment receives `429`, `503`, or immediate TCP reset while existing segments succeed, the coordinator reduces `maxSegmentsForDownload` by half (down to minimum `1`) and records a temporary host concurrency hint for 15 minutes.
  > **WP-2.1 reconciliation (Loop 5, 2026-11-24):** IMPLEMENTED in `src/Gannet.Core/Engine/HostThrottleRegistry.cs` — 429/503 halves the current allowance (8->4->2->1), 15-minute fake-time-verified cooldown, lowercase-invariant hosts. Tests: `HostThrottleRegistryTests` + `HybridDownloadRouterIntegrationTests.AdaptiveThrottle_*` (download still completes via single-stream fallback).

```mermaid
flowchart TD
    START["Probe Succeeded:<br/>Size = 100 MiB, Accept-Ranges = bytes"] --> INIT["Create Initial Segment S0 [0 .. 100 MiB)<br/>Start Worker W1"]
    INIT --> LOOP{"Active Workers < MaxSegments (default 8)<br/>AND Largest Remaining >= 2 MiB?"}
    LOOP -- "Yes" --> SPLIT["Bisect Largest Remaining Range<br/>W_target.End = Mid<br/>Create New Segment [Mid .. OldEnd)"]
    SPLIT --> SPAWN["Open Range Connection for New Segment"]
    SPAWN --> CHECK429{"HTTP 206 OK?"}
    CHECK429 -- "Yes" --> WRITE["Stream Bytes to Offset in .rdmpart<br/>Checkpoint Every 512 KiB / 2s"]
    CHECK429 -- "429 / 503 / Conn Refused" --> MERGE["Re-merge Range Back to Previous Owner<br/>Halve MaxSegments for Host"]
    MERGE --> WRITE
    LOOP -- "No" --> WAIT["Workers Stream Until Completion"]
    WRITE --> DONE_SEG{"Any Worker Finished Segment?"}
    DONE_SEG -- "Yes" --> ALL_DONE{"All Byte Ranges Completed?"}
    ALL_DONE -- "No" --> LOOP
    ALL_DONE -- "Yes" --> VERIFY["Verify Byte Coverage & Optional Checksum"]
    VERIFY --> FINALIZE["Atomic Rename .rdmpart -> Final Filename<br/>Write NTFS Zone.Identifier (MOTW)"]
```

### 8.4 Resume, Recovery & Integrity Verification
* **Resume Validator (`REQ-ENG-005`):** On every resume after pause, failure, or crash, Gannet sends `If-Range` (or compares strong `ETag` and `Last-Modified` + `Content-Length` from a `HEAD`/ranged `GET`).
  > **WP-2.1 reconciliation (Loop 5, 2026-11-24):** IMPLEMENTED in `src/Gannet.Core/Engine/ResumeValidator.cs`; weak `W/` ETags are never sent and fall back to `Last-Modified`. Tests: `ResumeValidatorTests.cs`.
  * **Match + HTTP 206:** Resume seamlessly from last durable checkpoint offset (re-fetching the small tail window since the last checkpoint to guarantee zero gaps).
  * **Mismatch (file changed on server) or HTTP 200 (resume unsupported):** Do NOT silently corrupt the `.rdmpart` file. Pause with explicit status `ResumeNotSupported` or `RemoteFileChanged`, informing the user in plain language and offering a one-click **"Restart from Beginning"** action.
* **Staging & Zero-Copy Assembly (`REQ-ENG-006`):** Gannet writes directly into a single staging file `<target>.rdmpart` at exact byte offsets using NTFS sparse/pre-allocated space (`SetFileValidData` is NOT used because it requires `SE_MANAGE_VOLUME_NAME`; instead standard `SetLength` + sparse flag for files >100 MiB prevents UI stalls and catches disk-full early). Writing directly to offsets eliminates the slow post-download "combining parts" copy step that doubles disk usage on large files.
  > **WP-2.1 reconciliation (Loop 5, 2026-11-24):** IMPLEMENTED in `src/Gannet.Core/Engine/PartFileWriter.cs` — one `.rdmpart`, `RandomAccess.WriteAsync` at 64-bit offsets, zero per-segment temp files, zero merge copy; journal offset is recorded ONLY after the physical write (and `FlushToDisk` precedes a forced checkpoint). Tests: `PartFileWriterAndLargeFileTests.cs` (8-way concurrent out-of-order writes, byte-identical SHA-256).
* **Integrity Verification (`REQ-ENG-007`):**
  > **WP-2.1 reconciliation (Loop 5, 2026-11-24):** IMPLEMENTED in `src/Gannet.Core/Engine/IntegrityVerifier.cs` — contiguous coverage check + O(1)-memory 256 KiB pooled-buffer SHA-256/SHA-512/MD5 with fixed-time hex compare, MOTW before rename, atomic `SafeAtomicMove`, auto-rename conflict policy. Tests: `IntegrityVerifierAndFinalizerTests.cs`.
  1. Structural verification: Sum of verified non-overlapping segment ranges MUST exactly equal `Content-Length` (for known-length files).
  2. Optional cryptographic verification: If the user supplies an expected SHA-256 / SHA-512 / MD5 hash (or server supplies standard `Digest` / `Repr-Digest` header), Gannet computes the hash over the completed `.rdmpart` before final rename. Mismatch blocks completion and prompts the user clearly.

### 8.5 Retry, Timeout, Redirect, Auth, Proxy & Throttling Policies
* **Timeouts (`REQ-ENG-008`):** Connect timeout: `15 s`; Response headers timeout: `30 s`; Read stall timeout (zero bytes received): `30 s` (configurable in Advanced Settings).
  > **WP-2.2 reconciliation (Loop 10, 2026-11-25) - IMPLEMENTED (Core):** `src/Gannet.Core/Networking/NetworkTimeoutPolicy.cs` — exact 15 s connect, 30 s response headers, 30 s per-read stall with `DownloadStallTimeoutException`; wired into `HybridDownloadRouter`. Tests: `NetworkingHardeningTests`.
* **Retry Policy (`REQ-ENG-009`):** Exponential backoff with full jitter: `2s → 4s → 8s → 16s → 32s` (capped at `60s`, default max `5` automatic retries for transient errors: DNS timeout, TCP reset, HTTP `408`, `429`, `500`, `502`, `503`, `504`). Respects HTTP `Retry-After` header up to `300 s`. Never auto-retries `400`, `401`, `403`, `404`, `410`, or TLS certificate failures.
  > **WP-2.2 reconciliation (Loop 10, 2026-11-25) - IMPLEMENTED (Core):** `src/Gannet.Core/Networking/RetryPolicy.cs` — 5 retries, 2/4/8/16/32 s backoff capped 60 s, Retry-After seconds/HTTP-date capped 300 s, hard non-retryable gate; wired into `HybridDownloadRouter.SendWithRetryAsync`. Tests: `NetworkingHardeningTests`.
* **Redirect Management (`REQ-ENG-010`):** Manual redirect handling (`AllowAutoRedirect = false`), maximum `10` hops, loop detection, scheme validation (`https` → `http` downgrade is blocked by default unless explicitly confirmed by user), and strict cross-origin stripping of `Authorization`, `Cookie`, and `Proxy-Authorization` headers whenever scheme, host, or port changes.
  > **WP-2.2 reconciliation (Loop 10, 2026-11-25) - IMPLEMENTED (Core):** `src/Gannet.Core/Networking/RedirectExecutor.cs` drives manual redirects through `RedirectPolicy` and re-applies origin-bound session headers via `IEphemeralSessionHeaderStore` on every hop; wired into `HybridDownloadRouter`.
* **Authentication (`REQ-ENG-011`):** Supports HTTP Basic (HTTPS only unless explicitly overridden with warning), Digest, NTLM/Negotiate (domain-scoped), and Bearer/Cookie ephemeral browser sessions.
  > **WP-2.2 reconciliation (Loop 10, 2026-11-25) - IMPLEMENTED (Core):** `src/Gannet.Core/Networking/AuthenticationHandler.cs` — HTTPS-only Basic, RFC 7616 Digest (MD5/SHA-256), origin-scoped NTLM/Negotiate CredentialCache, and Bearer from RAM-only session headers; secrets sourced strictly from `ICredentialVault`/`EphemeralSecretBuffer`.
* **Proxy Support (`REQ-ENG-012`):** Supports System Proxy (Windows WinINET/PAC auto-detect, default), No Proxy, Manual HTTP/HTTPS Proxy, and SOCKS5/SOCKS5h (remote DNS resolution via SOCKS5h to prevent DNS leaks).
  > **WP-2.2 reconciliation (Loop 10, 2026-11-25) - IMPLEMENTED (Core):** `src/Gannet.Core/Networking/ProxyFactory.cs` — None/System/HTTP/HTTPS/SOCKS5/SOCKS5h with RFC 1928/1929 tunnel; Socks5h sends `ATYP=0x03` domain and NEVER resolves the target locally. Bypass list + exact-host/wildcard/local rules. Tests: `NetworkingHardeningTests`.
* **Bandwidth Limiting & Quotas (`REQ-ENG-013`):** Shared hierarchical **Token-Bucket Limiter** enforcing both global speed caps (e.g., `5 MB/s` across all active downloads) and per-download/per-queue caps, smoothly waking workers every `50 ms` without jitter spikes. Download quotas track rolling byte totals per configurable time window (e.g., `10 GB per 24 hours`) and automatically pause active transfers with a transparent status message when reached.
  > **WP-2.2 reconciliation (Loop 10, 2026-11-25) - IMPLEMENTED (Core):** `src/Gannet.Core/Networking/BandwidthLimiterAndQuota.cs` — hierarchical token bucket (Global -> Queue -> Download) with fractional refill, 16 KiB..1 MiB burst cap, plus rolling-window quota with auto-pause (`ERR_QUOTA_EXCEEDED`) wired into `HybridDownloadRouter`. Tests: `NetworkingHardeningTests`.
* **Large-File Handling (`REQ-ENG-014`):** All offsets, sizes, and counters use signed/unsigned 64-bit integers (`long` / `ulong`), verified for files exceeding `4 GiB` and `100 GiB`. Pre-checks target volume filesystem (warns immediately if saving a file >4 GiB to a `FAT32` drive before starting).
  > **WP-2.1 reconciliation (Loop 5, 2026-11-24):** IMPLEMENTED in `PartFileWriter.CheckDiskAndFilesystem` (FAT32 >4 GiB pre-check + 200 MiB floor) and System32-pinned `DeviceIoControl(FSCTL_SET_SPARSE)` for sparse 64-bit writes. Tests prove sentinel readback at 5 GiB and 100 GiB offsets with <16 MiB RAM delta.

---

## 9. Browser Integration Design

### 9.1 Extension Architecture (Manifest V3)
* **Target Browsers:** Chromium family (Chrome, Edge, Brave, Vivaldi, Opera) and Firefox (MV3 `background.scripts` / `service_worker` parity).
* **Minimal Permissions (`REQ-BRW-001`):**
  * Required: `downloads`, `nativeMessaging`, `contextMenus`, `storage`, `alarms`.
  * Optional (requested only when user enables Video Capture or Site Grabber): `webRequest` (read-only header/media observation), `tabs` / `activeTab`, `cookies` (strictly scoped to the captured download URL at capture time, never bulk-read).
  * **Forbidden:** Never request `debugger`, `management`, `history`, `bookmarks`, or arbitrary `<all_urls>` content-script injection unless the user explicitly enables Video Capture overlay on a site.

### 9.2 Browser-to-Desktop Communication Sequence

```mermaid
sequenceDiagram
    participant User as User in Browser
    participant Ext as Gannet Extension (MV3)
    participant Host as Gannet.NativeHost.exe
    participant Pipe as Gannet.exe (Named Pipe IPC)
    participant UI as Gannet UI / Engine

    User->>Ext: Clicks Download Link (or Context Menu)
    Ext->>Ext: Evaluate Capture Rules<br/>(Alt-bypass? Excluded domain? Min size? Extension?)
    alt Bypass / Excluded
        Ext-->>User: Let Browser Handle Natively
    else Capture Eligible
        Ext->>Ext: Pause/Cancel Browser Download Temporarily (Hold ID)
        Ext->>Ext: Fetch Scoped Cookie for Target URL (In-Memory)
        Ext->>Host: Send CaptureDownloadRequest (Length-Prefixed JSON)
        Host->>Host: Validate JSON Schema, Size <= 256 KiB, Allowed Scheme
        Host->>Pipe: Connect \\.\pipe\Gannet.Ipc.<UserSID>
        alt Gannet.exe Not Running & Auto-Launch Enabled
            Host->>Pipe: Launch Gannet.exe --from-native-host & Wait <= 1200ms
        end
        Pipe->>Pipe: Verify Peer Token == Current User SID
        Pipe->>UI: Validate Payload & Open Download Info Dialog (or Auto-Start)
        Pipe-->>Host: Response: { status: "Accepted" }
        Host-->>Ext: Forward Accepted (within 1500ms SLA)
        Ext->>Ext: Cancel & Erase Browser Stub Download
    end

    Note over Ext,Host: Failure Path (Timeout > 1500ms / Host Missing / Rejected)
    Host--xExt: Disconnected / Timeout
    Ext->>Ext: Resume Native Browser Download Immediately
    Ext-->>User: Subtle Badge Warning ("Gannet not connected — downloaded in browser")
```

### 9.3 Capture Decision Logic (`REQ-BRW-002`)
A browser download is intercepted ONLY when ALL rules evaluate true:
1. User is NOT holding the temporary bypass modifier key (`Alt` by default).
2. Integration toggle is `Enabled` in extension popup and desktop settings.
3. URL scheme is `http:` or `https:` (not `blob:`, `data:`, or `chrome-extension:`).
4. Host/domain is NOT in the User Exclusion List (supports wildcards like `*.bank.example`).
5. File extension matches a monitored category (e.g., `.zip`, `.exe`, `.iso`, `.mp4`, `.pdf`) OR `Content-Disposition: attachment` is present AND size (if known) is greater than or equal to the minimum capture threshold (default: `100 KiB` so tiny icons/HTML snippets stay in the browser).
6. Desktop app handshake succeeds within `1500 ms`. Otherwise, **automatic browser fallback** guarantees zero lost downloads.

### 9.4 Header, Cookie & Session Handling (`REQ-BRW-003`)
* Only the minimal request headers required to reproduce the browser's authorized transfer are forwarded: `Cookie` (strictly for the target URL via `chrome.cookies.getAll({ url })`), `Referer`, `User-Agent`, and `Origin` (if applicable).
* **Zero Disk Persistence:** Ephemeral cookies are kept strictly in RAM for the active download session and wiped (`ZeroMemory`) upon completion, cancellation, or application shutdown. If a paused download resumes later and receives `401`/`403`, Gannet guides the user via **"Refresh Download Link"** (Section 12.8).
  > **Loop 18 reconciliation (2026-11-26) — Core `REQ-BRW-001/002/003`, `REQ-INT-004`, `REQ-SEC-005`, `THR-012` IMPLEMENTED:** Collision check confirmed `src/Gannet.Core/BrowserBridge/`, `src/Gannet.Core.Tests/BrowserBridge/` and `.github/workflows/` did not exist. New Core subsystem `Gannet.Core.BrowserBridge`: `BrowserBridgeModels`, `NativeMessagingProtocolV1` (strict 4-byte LE JSON framing, 256 KiB cap checked *before* allocation, strict UTF-8/enum/timestamp/URL validation, 1500 ms deadline, 50-message queue ceiling), `BrowserCaptureDecisionEngine` (7-branch deterministic priority tree with host-down/slow fallback), `BrowserHeaderSanitizerAndHandoff` (4-header allowlist, cookie/Authorization only into `IEphemeralSessionHeaderStore` inside `EphemeralSecretBuffer`s; serialized `FilteredBrowserHeaders` contains zero cookie values), `ExtensionAndHostManifestValidator` (exact non-wildcard origin allowlists, MV3 least privilege, strict CSP). WP-6.3 CI pipeline `.github/workflows/ci-security-i18n.yml` adds secret-hygiene, Core-isolation, `-warnaserror` builds, full test/pseudoloc and NuGet SCA gates with `contents: read`. SEC-KEY-EXPOSURE: `packaging/gannet-private.pem` is untracked + gitignored, no git history — not committed. Qoder still owns `Gannet.Installer`/extensions; all left untouched. Verification: 373/373 in 2 consecutive runs, 0 failed / 0 skipped; both Release builds 0 errors / 0 warnings; 0 WPF refs; 0 new NuGet.

### 9.5 Extension Update & Compatibility Strategy
* **Distribution:** Published to Chrome Web Store, Microsoft Edge Add-ons, and Firefox Add-ons (AMO) with deterministic open-source builds.
* **Protocol Versioning:** `protocolVersion` integer handshake allows minor backward-compatible extensions while alerting the user cleanly in the Diagnostics & Browser Integration panel if a major protocol mismatch occurs (`Gannet Desktop vX requires Extension vY`).

---

## 10. Data and Persistence Design

### 10.1 Storage Responsibilities & Evaluation
Phase 0 resolved `BLK-001`: the target design below remains the goal, but the **actual** primary store is JSON (`downloads.json`, `settings.json`, `<guid>.state.json`) with SQLite used as an append-only event journal. See §5.1 `[ASSUMPTION-003]` and `docs/PHASE-0-AUDIT-REPORT.md` §4.

| Data Domain | Target Store | Location | Durability / Security Mechanism |
| :--- | :--- | :--- | :--- |
| Downloads, Segments, Queues, Schedules, Categories, History | SQLite 3 (WAL mode) | `%LOCALAPPDATA%\Gannet\data\gannet.db` | ACID transactions, `PRAGMA foreign_keys=ON`, rolling daily backup |
| Application Settings & UI Preferences | Schema-versioned JSON | `%LOCALAPPDATA%\Gannet\config\settings.json` | Atomic temp-file write + `FlushFileBuffers` + `File.Replace` |
| Passwords, Site Logins, Proxy Credentials | Windows Credential Manager / DPAPI | OS Vault (`Gannet:*` targets) | Hardware/OS-backed user encryption; never plaintext |
| Active Partial Bytes | Staging `.rdmpart` files | Destination folder (or configured temp dir) | Sparse/pre-allocated NTFS offset writes; atomic rename on verify |
| Logs & Crash Reports | Rolling JSONL / Text | `%LOCALAPPDATA%\Gannet\logs\` | Mandatory pre-sink secret redactor; 50 MiB rotation cap |

### 10.2 Logical Data Schema (`REQ-DAT-001`)

#### `downloads` Table
| Column | Type | Constraints / Semantics |
| :--- | :--- | :--- |
| `id` | `TEXT (GUID)` | Primary Key |
| `url` | `TEXT` | Original requested URL (sanitized of embedded creds) |
| `resolved_url` | `TEXT` | Final post-redirect URL (nullable) |
| `referrer_url` | `TEXT` | Optional referrer |
| `filename` | `TEXT` | Validated safe display/target filename |
| `destination_dir` | `TEXT` | Canonical normalized directory path |
| `staging_path` | `TEXT` | Active `.rdmpart` path |
| `category_id` | `TEXT` | FK → `categories.id` |
| `queue_id` | `TEXT` | FK → `queues.id` (nullable = standalone) |
| `queue_order` | `INTEGER` | Explicit ordering within queue |
| `state` | `INTEGER` | Enum matching State Machine (Section 8.1) |
| `total_bytes` | `INTEGER` | Nullable (`-1` if unknown chunked length) |
| `downloaded_bytes` | `INTEGER` | Last durable verified byte total |
| `supports_resume` | `INTEGER` | Boolean (`0`/`1`) |
| `etag` | `TEXT` | Server ETag for resume validation |
| `last_modified` | `TEXT` | Server Last-Modified header |
| `expected_hash` | `TEXT` | Optional `algo:hex` integrity expectation |
| `computed_hash` | `TEXT` | Computed SHA-256 on completion |
| `error_code` | `TEXT` | Structured `DownloadErrorCode` (nullable) |
| `error_detail` | `TEXT` | Plain-English redacted diagnostic summary |
| `retry_count` | `INTEGER` | Current consecutive retry count |
| `speed_limit_bps` | `INTEGER` | Per-download cap (nullable = inherit) |
| `credential_ref` | `TEXT` | Opaque key referencing OS Credential Vault (never secret value) |
| `proxy_profile_id` | `TEXT` | FK → `proxy_profiles.id` (nullable = global) |
| `created_utc` / `updated_utc` / `completed_utc` | `TEXT` | ISO-8601 UTC timestamps |

#### `segments` Table
| Column | Type | Constraints / Semantics |
| :--- | :--- | :--- |
| `download_id` | `TEXT` | FK → `downloads.id` (`ON DELETE CASCADE`) |
| `segment_index` | `INTEGER` | Composite PK (`download_id`, `segment_index`) |
| `start_byte` | `INTEGER` | Inclusive byte offset |
| `current_byte` | `INTEGER` | Next unwritten byte offset (`start_byte <= current_byte <= end_byte + 1`) |
| `end_byte` | `INTEGER` | Inclusive end byte (`-1` for unknown-length single stream) |
| `state` | `INTEGER` | `Pending`, `Active`, `Paused`, `Completed`, `Failed` |

#### `queues` & `schedules` Tables
* **`queues`:** `id`, `name`, `is_system_default`, `max_concurrent_downloads` (default `2`), `speed_limit_bps`, `stop_on_error_policy`, `post_completion_action` (`None`, `CloseApp`, `SleepPC`, `ShutdownPC`), `retry_max_attempts`.
* **`schedules`:** `id`, `queue_id`, `enabled`, `recurrence_type` (`Once`, `Daily`, `Weekly`, `PeriodicSync`), `start_time_local`, `stop_time_local`, `days_of_week_mask`, `sync_interval_minutes`, `last_run_utc`, `next_run_utc`.

#### `categories` & `proxy_profiles` Tables
* **`categories`:** `id`, `name`, `extensions_json` (e.g., `[".zip",".7z",".rar"]`), `default_folder`, `auto_assign_enabled`, `sort_order`.
* **`proxy_profiles`:** `id`, `name`, `mode` (`System`, `Direct`, `Http`, `Https`, `Socks5`), `host`, `port`, `bypass_list_json`, `credential_ref` (opaque vault key).

### 10.3 Data Flow Diagram

```mermaid
flowchart LR
    IN["URL / Browser Payload / Grabber"] --> VAL["URL & Path Security Validator"]
    VAL --> ORCH["Orchestrator"]
    ORCH -- "Transactional Insert/Update" --> DB[("SQLite WAL<br/>gannet.db")]
    ORCH -- "Credentials Lookup" --> VAULT[("Windows DPAPI /<br/>Credential Vault")]
    ORCH --> ENG["Download Engine"]
    ENG -- "Offset Byte Writes" --> PART["Target .rdmpart<br/>(NTFS Staging File)"]
    ENG -- "Every 512 KiB / 2s<br/>Checkpoint" --> DB
    ENG -- "10 Hz Immutable<br/>Snapshots" --> UI["Desktop UI ViewModels"]
    PART -- "Verify Size/Hash +<br/>Atomic Rename + MOTW" --> FINAL["Final Downloaded File"]
    ORCH & ENG -- "Redacted Events" --> LOG["Rolling Local Logs"]
```

### 10.4 Queue Execution Flow Diagram

```mermaid
flowchart TD
    TRIG["Trigger: Manual Start / Schedule Window / Periodic Sync"] --> LOAD["Load Queue Settings & Pending Items Ordered by queue_order"]
    LOAD --> CAP{"Active in Queue < max_concurrent<br/>AND Global Active < global_max?"}
    CAP -- "No" --> WAIT["Await Slot Release or Stop Signal"]
    CAP -- "Yes" --> NEXT{"Next Eligible Item<br/>(Queued / Paused-Auto)?"}
    NEXT -- "Yes" --> START["Start Download Session"]
    START --> WAIT
    WAIT --> EVENT{"Event Received?"}
    EVENT -- "Item Completed" --> CAP
    EVENT -- "Item Failed (Retryable)" --> RETRY["Schedule Backoff Retry & Continue Next Item"] --> CAP
    EVENT -- "Item Failed (Permanent)" --> MARK["Mark Failed with Reason & Continue Next Item"] --> CAP
    EVENT -- "Stop Time Reached / User Stop" --> PAUSE_ALL["Gracefully Pause All Active Items in Queue"] --> END_STOP["Queue Stopped"]
    NEXT -- "No" --> ACTIVE_ZERO{"Active Count == 0?"}
    ACTIVE_ZERO -- "No" --> WAIT
    ACTIVE_ZERO -- "Yes" --> POST{"Post-Queue Action Configured?<br/>(Sleep / Shutdown / Close)"}
    POST -- "None" --> END_DONE["Queue Complete Notification"]
    POST -- "Power/Close Action" --> COUNTDOWN["Show 60s Cancellable Countdown Dialog"]
    COUNTDOWN -- "Cancelled" --> END_DONE
    COUNTDOWN -- "Elapsed" --> EXEC_ACTION["Execute OS Sleep / Shutdown / Exit"]
```

### 10.5 Corruption, Crash & Migration Guarantees (`REQ-DAT-002`)

> **WP-1.1 reconciliation (Loop 2, 2026-11-24):** the target text below remains the goal; the verified *implemented* durability layer is now `src/Gannet.Core/Persistence/` — `AtomicJsonStore.cs` (SHA-256 checksummed v1 envelope, temp+FlushFileBuffers+`File.Replace` with `.bak`, per-path `SemaphoreSlim`, v0 detection), `CheckpointJournal.cs` (CRC32 NDJSON, 512 KiB / 2 s cadence, torn-append replay, snapshot-before-truncate compaction), `SchemaMigrator.cs` (+ `Migration_V0_To_V1`, pre-migration backups, downgrade guard, rollback), `RecoveryCoordinator.cs` (quarantine/restore, physical-byte clamp, interrupted rows → `Paused`, `IRecoveryReportProvider`), `PersistencePathGuard.cs`, `StoreModels.cs`, `PersistenceOptions.cs`. **Status: IMPLEMENTED** for `REQ-DAT-001`/`REQ-DAT-002` (JSON-primary adaptation of ADR-002; no SQLite primary store introduced). Tests: `src/Gannet.Core.Tests/Persistence/{AtomicJsonStoreTests,CheckpointJournalTests,SchemaMigratorTests,RecoveryCoordinatorTests,CrashKillPersistenceTests}.cs` — 23 persistence tests + 10 real `Process.Kill(entireProcessTree: true)` iterations pass; full suite 3,070 total / 3,068 pass (the 2 failures are concurrent WP-1.4 `CaptureIpcProtocolTests`, not WP-1.1). Core retains 0 WPF/UI references.

1. **Crash Consistency:** Because segment checkpoints are committed atomically to SQLite WAL every `512 KiB` or `2 seconds` (whichever comes first) and strictly **after** the corresponding `.rdmpart` bytes are written (`Flush` on pause/boundary), a hard crash or power cut can only leave a small trailing overlap of already-written bytes—never an unrecorded gap. On restart, `RecoverInterruptedDownloadsAsync()` transitions any `Downloading`/`Probing`/`Pausing` rows to `Paused` with flag `wasInterruptedByCrash = true`, displaying a calm banner: *"Gannet closed unexpectedly. 3 downloads are safely paused and ready to resume."*
2. **Database Corruption Recovery:** On startup, `PRAGMA quick_check(1)` executes. If corruption is detected, Gannet copies `gannet.db` to `gannet.db.corrupt.<timestamp>`, restores the newest valid backup (`gannet.db.bak.1`), reconciles orphaned `.rdmpart` files if needed, and alerts the user without losing completed downloads.
3. **Settings Resilience:** `settings.json` writes to `settings.json.tmp`, flushes to disk, and atomically replaces `settings.json`. If a single setting value is invalid or corrupted manually, only that key resets to its safe default while logging a warning.
4. **Schema Migrations:** Forward-only numbered SQL migrations (`0001_initial.sql`, `0002_...`) tracked in `schema_migrations`. Before applying any migration, Gannet takes an atomic pre-migration backup (`gannet.db.pre_v<N>.bak`).

---

## 11. User Experience Architecture (Zero-Confusion UX)

### 11.1 Core UX Principles (`REQ-UX-001`)
  > **WP-2.2 reconciliation (Loop 10, 2026-11-25) - IMPLEMENTED (Core):** Canonical action labels (`Resume`, `Try Again`, `Refresh Download Link`, `Update Sign-In`, `Edit Web Address`, `Restart from Beginning`, `Change Save Folder`, `Keep Both`, `Replace`, etc.) are centralized in `src/Gannet.Core/Errors/ErrorCatalog.cs`.
1. **Six-Question Clarity:** Every screen, status badge, and error card answers: *What is happening? Why? What can I do? What happens next? Is it safe? How do I fix it?*
2. **Progressive Disclosure (3 Tiers):**
   * **Tier 1 (Default Surface):** Essential controls only—URL, Save Location, Category, Start/Pause/Resume/Open Folder, Speed, Time Remaining.
   * **Tier 2 (Expandable / Secondary Tabs):** Concurrency, Speed Limit, Queues, Scheduling, Proxy, Checksum Verification, Custom Headers.
   * **Tier 3 (Diagnostics View):** Raw HTTP status codes, segment ranges, IPC connection state, sanitized log viewer.
3. **Zero Unnecessary Confirmations:** Never prompt *"Are you sure you want to pause?"* or *"Are you sure you want to close this dialog?"* Reserve confirmations strictly for destructive or irreversible actions (deleting a downloaded file from disk, clearing history, shutting down the PC).
4. **Honest Status Indicators:** Never show an animated progress bar when bytes are stalled (`0 B/s` for >5 seconds shows `"Waiting for server..."` or `"Reconnecting (attempt 2 of 5)..."`). Never show `100%` until verification and atomic rename succeed (`"Verifying file..."` → `"Completed"`).
5. **No Silent Failures:** Every failed capture, blocked redirect, or disk error produces an actionable recovery affordance.

### 11.2 Canonical Application-Wide Terminology (`REQ-UX-002`)
Every label MUST use the exact canonical term across all screens, menus, tooltips, and documentation.

| Canonical User-Facing Term | Banned / Confusing Synonyms (DO NOT USE) | Meaning |
| :--- | :--- | :--- |
| **Download** | Task, Job, Transfer Item, Payload | A single file being fetched or completed |
| **Pause** | Suspend, Halt, Stop, Freeze | Temporarily stop transferring while keeping partial progress |
| **Resume** | Continue, Restart, Unpause | Continue a paused download from where it left off |
| **Restart from Beginning** | Reset, Re-download, Force Start | Discard partial progress and download from byte 0 |
| **Cancel & Remove** | Abort, Kill, Drop | Stop an incomplete download and remove partial temporary data |
| **Remove from List** | Delete (ambiguous!) | Remove entry from Gannet's list while keeping the file on disk |
| **Delete File** | Remove, Purge | Permanently move/delete the downloaded file on disk (always distinguished from Remove from List) |
| **Refresh Download Link** | Update URL, Re-auth, Fix Token | Supply a fresh browser URL/session for an expired link without losing progress |
| **Queue** | Batch, Pool, Pipeline | An ordered list of downloads governed by concurrency and schedule rules |
| **Speed Limit** | Throttler, Token Bucket, Rate Cap | Maximum download speed allowed |
| **Connections** | Segmentation Workers, Threads, Sockets | Parallel server connections accelerating a download (Tier 2 label only) |
| **Browser Extension** | Plugin, Hook, Native Host Bridge | Companion extension capturing browser clicks |
| **Safety Check** | MOTW / ADS / TLS Enforcement | Plain-English explanation of connection encryption & Windows file safety check |

---

## 12. Screen-by-Screen Interaction Specifications

Every one of the 18 user-facing screens/dialogs is fully specified below using a consistent 12-point behavioral contract (`REQ-UX-101` through `REQ-UX-118`).

---

### 12.1 First Launch and Onboarding (`REQ-UX-101`)
* **Why it exists:** Establishes trust (100% free, zero telemetry), verifies default download folder, and guides optional browser extension setup in under 30 seconds.
* **What the user sees:** Clean 3-step lightweight wizard inside the main frame: (1) Welcome & Privacy Promise (*"100% free, no ads, no tracking, stays on your PC"*), (2) Default Save Folder selector, (3) Connect Your Browser (detects installed Chrome/Edge/Firefox and shows one-click store links + live connection status indicator).
* **Controls & Actions:** Folder picker (`Browse...`), browser connect buttons (`Install for Edge`, `Install for Chrome`, `Install for Firefox`), `Skip for Now`, `Back`, `Next`, `Finish`.
* **Button Triggers:** `Browse...` opens native Windows folder picker; `Install for <Browser>` opens official extension store URL in that browser and polls Native Host status every 2 s; `Finish` persists `onboardingCompleted = true` and enters Main Window.
* **Default Selection:** Primary CTA (`Next` / `Finish`) focused; save folder defaults to `%USERPROFILE%\Downloads\Gannet` (or Windows `Downloads` folder).
* **Missing Required Input:** If save folder field is cleared, `Next` is disabled with inline helper: *"Choose a folder where Gannet can save your files."*
* **Invalid Input:** Non-existent or read-only folder triggers inline error: *"Gannet cannot write to this folder. Choose another folder or check permissions."*
* **Cancel / Skip Behavior:** Clicking `Skip for Now` or window close finishes onboarding with safe defaults and never blocks access to the app.
* **Loading State:** While polling browser extension connection, shows subtle spinner next to browser card (*"Waiting for extension connection..."*).
* **Success State:** Green checkmark next to connected browser (*"Connected to Edge"*); transitions smoothly to Main Window.
* **Failure State:** If extension is not detected after user returns, shows non-blocking note: *"Not connected yet — you can finish setup anytime in Settings → Browser Integration."*
* **Recovery Path:** User can reopen Browser Setup from Main Window banner or Settings.

### 12.2 Main Application Window (`REQ-UX-102`)
* **Why it exists:** Primary command center for monitoring active downloads, organizing history, managing categories/queues, and taking quick actions.
* **What the user sees:** Three-zone desktop layout:
  1. **Top Command Bar:** `+ Add URL` (Primary CTA), `Resume`, `Pause`, `Pause All`, `Settings`, Search box (`Ctrl+F`), Global Speed Limit pill.
  2. **Left Navigation Rail (Collapsible):** `All Downloads`, `Downloading` (live count badge), `Completed`, `Paused`, `Needs Attention` (failed/auth count badge), expandable `Categories`, expandable `Queues`, plus quick links for `Scheduler`, `Site Grabber`, and `Browser Status` pill.
  3. **Main Virtualized Download Table + Optional Bottom Details Drawer:** Columns: File Name (with file-type icon), Status (plain English + progress bar), Size, Speed, Time Left, Category, Date Added. Footer status bar shows active speed, active count, free disk space on default drive, and Speed Limit toggle.
* **Controls & Actions:** Toolbar buttons, multi-select rows (`Shift`/`Ctrl`), context menu (`Open File`, `Open Folder`, `Pause`/`Resume`, `Refresh Download Link`, `Move to Queue`, `Copy Link`, `Details`, `Remove from List`, `Delete File`), drag-and-drop URL zone.
* **Button Triggers:** `+ Add URL` opens Add URL dialog; `Pause`/`Resume` applies to selected rows; double-clicking a completed row opens its containing folder with file selected (NEVER auto-executes `.exe`/`.msi`/`.bat`/`.ps1` files directly—see `REQ-SEC-018`).
* **Default Selection:** `All Downloads` view selected on launch; toolbar contextual actions disabled cleanly when no row is selected.
* **Missing / Invalid Input:** Search box with zero matches displays friendly empty state: *"No downloads match 'query'"* with a `Clear Search` button.
* **Cancel Behavior:** Pressing `Esc` clears selection or closes the bottom Details Drawer; closing window minimizes to system tray if enabled (with a one-time tooltip explaining *"Gannet is still running in the system tray"*).
* **Loading State:** Initial database load (<100 ms target) shows lightweight skeleton rows if >200 ms.
* **Success State:** Real-time 10 Hz throttled progress updates, crisp visual separation between active, paused, completed, and failed items.
* **Failure State:** Failed items surface in `Needs Attention` with clear red/amber icon and inline primary action (`Retry` or `Refresh Link`).
* **Recovery Path:** One-click inline recovery buttons directly in the row or Details Drawer.

### 12.3 Add URL Dialog (`REQ-UX-103`)
* **Why it exists:** Fastest path for manually starting a download from a copied or pasted web address.
* **What the user sees:** Focused modal dialog with: URL input field (auto-prefilled if clipboard contains a valid `http`/`https`/`ftp` URL), optional expandable `Login required?` toggle (Username/Password), and `Continue` / `Cancel` buttons.
* **Controls & Actions:** URL text box, `Paste` quick button, `Batch Add Multiple URLs...` link, expandable authentication fields.
* **Button Triggers:** `Continue` validates URL syntax/scheme and invokes `ProbeAsync` to transition into the Download Information Dialog; `Cancel` closes dialog without side effects.
* **Default Selection:** URL text box auto-focused (and text pre-selected if auto-filled from clipboard); `Continue` is the Enter-key default button.
* **Missing Required Input:** Empty URL disables `Continue` and shows placeholder *"Paste a web address starting with https://..."*.
* **Invalid Input:** Unsupported scheme (`file://`, `javascript:`) or malformed URL shows immediate inline message: *"Enter a valid web address starting with https://, http://, or ftp://."*
* **Cancel Behavior:** Closes immediately; aborts any in-flight probe cleanly.
* **Loading State:** Clicking `Continue` shows inline progress state (*"Checking file details..."*) with `Cancel` active so the user can abort slow servers.
* **Success State:** Smoothly opens Download Information Dialog populated with verified filename, size, and resume support.
* **Failure State:** If probe fails (e.g., DNS failure, 404, invalid TLS cert), stays in Add URL dialog with clear explanation (e.g., *"Could not reach server. Check the address or your internet connection."*) and offers `Try Again` or `Check Proxy Settings`.
* **Recovery Path:** User edits URL, adjusts credentials, or opens Proxy settings directly from inline link.

### 12.4 Download Information Dialog (`REQ-UX-104`)
* **Why it exists:** Gives the user transparent control over *what* is about to be saved, *where* it will go, and *whether it is safe* before bytes are downloaded (triggered by Add URL or Browser Capture).
* **What the user sees:** File name (editable), File size & type badge, Source domain with encryption badge (`Secure HTTPS` or warning `Unencrypted HTTP`), Resume capability indicator (`Can pause & resume` or `Cannot be paused — must finish in one go`), Category dropdown, Save To folder + free space indicator, Queue selector (default `Start immediately`), and collapsed `More Options` expander (Expected Checksum, Speed Limit, Max Connections).
* **Controls & Actions:** Editable filename, Category dropdown, Folder `Browse...`, `Start Download` (Primary), `Add to Queue` (Secondary), `Cancel`.
* **Button Triggers:** `Start Download` creates persisted record and starts engine immediately; `Add to Queue` persists in `Queued` state; `Cancel` discards probe without writing files.
* **Default Selection:** `Start Download` is Enter-key default; Category auto-matched by extension; Save folder auto-set from Category; duplicate filename automatically resolved or flagged inline.
* **Missing Required Input:** Empty filename or folder disables `Start Download` with inline prompt.
* **Invalid Input:** Forbidden Windows filename characters (`\ / : * ? " < > |`) are prevented or flagged inline (*"File names cannot contain \ / : * ? \" < > |"*). Insufficient disk space disables `Start Download` with exact numbers (*"Needs 4.2 GB, only 1.8 GB free on C:"*).
* **Cancel Behavior:** Closes dialog; if triggered by browser capture, sends `FallbackToBrowser` ONLY if user chooses `"Download in Browser Instead"`, otherwise cancels cleanly.
* **Loading State:** If browser capture opened the dialog before size probe completed, displays `"Checking size..."` without blocking `Start Download`.
* **Success State:** Dialog closes; Download Progress Dialog opens (if enabled) or Main Window highlights the active row.
* **Failure State:** Destination folder permission error shown inline with `Choose Another Folder` CTA.
* **Recovery Path:** User picks another drive/folder or renames colliding file (`Save as file (1).zip` / `Overwrite` / `Open Existing`).

### 12.5 Download Progress View (Dialog & Inline Drawer) (`REQ-UX-105`)
* **Why it exists:** Provides real-time, calm visibility into an active download without cluttering the user with raw networking jargon.
* **What the user sees:** File name, source domain, clean progress bar with percentage and bytes (`420 MB of 1.2 GB`), current speed (`14.8 MB/s`), estimated time left (`54 seconds`), plain status (`Downloading` / `Verifying file...` / `Reconnecting...`), optional `Speed Limit` toggle, and collapsed `Details` expander (Tier 3: connection count, per-connection visual bar, resume status, URL).
* **Controls & Actions:** `Pause` / `Resume`, `Cancel Download`, checkbox `Close this window when finished`, `Speed Limit` quick input, `Details` expander.
* **Button Triggers:** `Pause` flushes buffers and transitions to `Paused`; `Cancel Download` prompts only if >5% downloaded (*"Cancel and discard 420 MB of partial progress?"* with `Keep Paused` vs. `Discard & Cancel`).
* **Default Selection:** `Pause` focused when active; `Resume` focused when paused.
* **Missing / Invalid Input:** Invalid speed limit text (`-5`, `abc`) rejected inline (*"Enter a positive number in KB/s or MB/s"*).
* **Cancel Behavior:** Closing the progress window via `X` hides the dialog while **continuing the download in the background** (explicitly stated in tooltip: *"Minimize to main window — download continues"*).
* **Loading / Stalled State:** If `0 B/s` for >5 s, switches indicator to indeterminate pulse with `"Waiting for server response..."`.
* **Success State:** Transitions cleanly to Download Completion view or toast notification.
* **Failure State:** Transforms smoothly into inline Recovery Panel (Section 12.8) without vanishing unexpectedly.
* **Recovery Path:** One-click `Retry`, `Refresh Download Link`, or `Change Folder` directly in place.

### 12.6 Pause and Resume Controls (`REQ-UX-106`)
* **Why it exists:** Allows users to safely halt and continue downloads at any time without risking corruption.
* **What the user sees:** Clear `Pause` / `Resume` buttons per item, `Pause All` / `Resume All` in main toolbar, and a clear warning icon on non-resumable downloads before pausing.
* **Controls & Actions:** Single-item toggle, bulk `Pause All`, `Resume Selected`.
* **Button Triggers:** `Pause` transitions `Downloading → Pausing → Paused`; if server does not support resume, clicking `Pause` shows a concise one-time warning: *"This server doesn't support pausing. If you stop now, you'll need to restart from the beginning."* (`Keep Downloading` [Default] vs. `Stop Anyway`).
* **Default Selection:** `Keep Downloading` on non-resumable warning.
* **Missing / Invalid Input:** N/A.
* **Cancel Behavior:** Dismissing non-resumable warning leaves download running uninterrupted.
* **Loading State:** Briefly displays `"Saving progress..."` during `Pausing` buffer flush (<500 ms typical).
* **Success State:** Row badge reads `Paused (42%)` with gray paused bar and `Resume` CTA.
* **Failure State:** If resuming discovers the server file changed or link expired, transitions to `Needs Attention` with exact cause (`"Link expired"` or `"File changed on server"`).
* **Recovery Path:** Guided `Refresh Download Link` or `Restart from Beginning`.

### 12.7 Download Completion Experience (`REQ-UX-107`)
* **Why it exists:** Confirms integrity and lets the user immediately access their file safely.
* **What the user sees:** Non-intrusive Windows toast notification (and optional Completion Dialog for single-file downloads) displaying filename, final size, save folder, integrity badge (if hash checked: `"Verified SHA-256"`), and action buttons.
* **Controls & Actions:** `Open Folder` (Primary — opens Explorer with file selected), `Open File` (Secondary — disabled or accompanied by safety confirmation for executable extensions `.exe`, `.msi`, `.bat`, `.cmd`, `.ps1`, `.vbs`, `.scr`), `Copy Path`, `Close`.
* **Button Triggers:** `Open Folder` calls `explorer.exe /select,"<path>"`; `Open File` invokes `ShellExecuteEx` obeying Windows Mark-of-the-Web SmartScreen protections.
* **Default Selection:** `Open Folder` (safest default—prevents accidental execution of untrusted downloads).
* **Missing / Invalid Input:** If user manually moved/deleted the file after completion, `Open File` / `Open Folder` displays *"File no longer exists at this location"* and offers `Remove from List` or `Download Again`.
* **Cancel Behavior:** Dismissing toast/dialog leaves entry in `Completed` list.
* **Loading State:** Brief `"Verifying file..."` state prior to completion banner.
* **Success State:** File exists at destination, tagged with `Zone.Identifier` (`ZoneId=3`), zero leftover `.rdmpart` files.
* **Failure State:** If checksum fails, does NOT show Completion—shows Integrity Failure card (Section 12.8).
* **Recovery Path:** `Download Again` or `Keep Anyway (Not Recommended)` only if user explicitly opts in after checksum mismatch warning.

### 12.8 Failed Downloads & Recovery Panel (`REQ-UX-108`)
* **Why it exists:** Eliminates cryptic error codes and gives every failure a concrete next step.
* **What the user sees:** Plain-English headline (e.g., *"Download link expired"*, *"Not enough disk space"*, *"Server is temporarily busy"*), one-sentence explanation of why, preserved progress percentage (`"68% saved — no progress lost"`), primary recovery button, and a collapsed `Technical Details` expander (HTTP status, URL, timestamp, error code).
* **Controls & Actions:** Context-aware primary CTA (`Retry Now`, `Refresh Download Link`, `Choose Another Folder`, `Enter Password`, `Restart from Beginning`), secondary `Remove from List`, `Copy Technical Details`.
* **Button Triggers:** `Refresh Download Link` opens the original referrer page in the user's browser and enters listening mode (*"Click the download link in your browser again — Gannet will attach it to your 68% saved progress"*); `Retry Now` re-enters `Probing`.
* **Default Selection:** Context-specific safest recovery CTA.
* **Missing / Invalid Input:** If user pastes an unrelated URL during manual Refresh Link whose size/filename differs wildly, warns *"This looks like a different file (200 MB vs 1.2 GB). Start as a new download instead?"*
* **Cancel Behavior:** Canceling Refresh Link returns item safely to `Paused` / `Failed` with partial data intact.
* **Loading State:** Displays `"Checking new link..."` or `"Retrying..."`.
* **Success State:** Seamless continuation from preserved byte offset.
* **Failure State:** Updates explanation with latest failure reason and increments failure guidance (e.g., suggesting Proxy/Diagnostics after repeated failures).
* **Recovery Path:** Direct link to `Run Connection Check` in Diagnostics.

### 12.9 Categories Management (`REQ-UX-109`)
* **Why it exists:** Automatically organizes downloads into predictable folders (`Compressed`, `Documents`, `Music`, `Programs`, `Video`, plus custom categories).
* **What the user sees:** Sidebar category list + Category Editor modal showing Category Name, File Extensions chips (`.zip`, `.7z`, `.rar`), Default Save Folder, and checkbox `Remember last folder for this category`.
* **Controls & Actions:** `Add Category`, `Edit`, `Delete` (disabled on built-in defaults, which can be edited/reset), `Reset Defaults`.
* **Button Triggers:** Saving updates future auto-classification rules without moving already-downloaded files.
* **Default Selection:** Built-in 5 standard categories pre-configured out of the box.
* **Missing Required Input:** Empty name or empty save folder blocks `Save` with inline guidance.
* **Invalid Input:** Duplicate extension assigned to two categories shows non-blocking inline notice: *".mp4 is currently assigned to Video. Saving will move .mp4 to this category."*
* **Cancel Behavior:** Discards unsaved edits immediately.
* **Loading State:** Instantaneous local SQLite read/write (<20 ms).
* **Success State:** New category appears in Left Rail and Download Information dropdown immediately.
* **Failure State:** Unwritable folder flagged inline before save.
* **Recovery Path:** `Reset Defaults` restores built-in category mappings safely.

### 12.10 Queues Management (`REQ-UX-110`)
* **Why it exists:** Lets users download large groups of files sequentially or with controlled concurrency without saturating their internet connection.
* **What the user sees:** Queue list in Left Rail (`Main Queue`, `Sync Queue`, `+ New Queue`). Selecting a queue shows its ordered download list (drag-to-reorder + Up/Down keyboard controls), `Start Queue` / `Stop Queue` button, and a compact Queue Settings bar (`Simultaneous downloads: 2`, `When queue finishes: Do nothing`, `Speed limit: Unlimited`).
* **Controls & Actions:** `Start Queue`, `Stop Queue`, `Move Up/Down`, `Add Downloads`, `Queue Settings`, `Delete Queue`.
* **Button Triggers:** `Start Queue` activates scheduler runner for that queue; `Delete Queue` moves contained downloads back to `All Downloads` (never deletes files).
* **Default Selection:** `Main Queue` defaults to `2` simultaneous downloads and `Do nothing` on completion.
* **Missing / Invalid Input:** Blank queue name or concurrency outside `1..10` blocked inline.
* **Cancel Behavior:** Closing Queue Settings discards edits; `Stop Queue` gracefully pauses active items in that queue.
* **Loading State:** Instantaneous; active items show live progress inside the queue view.
* **Success State:** Queue executes items in exact order and shows completion summary (*"Queue finished: 12 completed, 0 failed"*).
* **Failure State:** Failed items are marked clearly while remaining queued items continue (configurable to pause queue on disk-full).
* **Recovery Path:** One-click `Retry Failed Items in Queue`.

### 12.11 Scheduler (`REQ-UX-111`)
* **Why it exists:** Runs queues during off-peak hours, enforces stop times, and automates periodic re-checking of updated files.
* **What the user sees:** Clean split dialog: Left list of Queues; Right panel with `Schedule` tab (`Start queue at` toggle + time/days picker, `Stop queue at` toggle + time picker, `When queue finishes` dropdown, checkbox `Prevent PC from sleeping while queue runs`) and `Periodic Sync` tab (for recurring file mirror checks). Clear plain-English summary sentence at bottom: *"Main Queue will run every day from 11:00 PM to 6:00 AM, then put this PC to sleep."*
* **Controls & Actions:** Toggle switches, time pickers, weekday chips, `Apply`, `Start Now`, `Stop Now`.
* **Button Triggers:** `Apply` persists schedule and recalculates `next_run_utc`; power actions (`Sleep PC` / `Shut down PC`) always display a mandatory 60-second cancellable countdown overlay before executing.
* **Default Selection:** Schedule disabled by default until user enables a queue schedule.
* **Missing / Invalid Input:** Enabling `Daily/Weekly` with zero days selected disables `Apply` with *"Select at least one day."*
* **Cancel Behavior:** Discards unsaved schedule edits.
* **Loading State:** Instantaneous local persistence.
* **Success State:** Shows next scheduled run time directly in the Queue header (*"Next run: Tonight at 11:00 PM"*).
* **Failure State:** If PC was asleep during a scheduled window, on wake Gannet displays a calm notification: *"Scheduled queue 'Nightly' missed its 2:00 AM start while PC was asleep."* with `Run Now` / `Wait for Next Schedule`.
* **Recovery Path:** One-click `Run Now`.

### 12.12 Browser Integration Panel (`REQ-UX-112`)
* **Why it exists:** Gives transparent visibility into browser extension health and simple control over what Gannet intercepts.
* **What the user sees:** Live status cards for detected browsers (Edge, Chrome, Firefox, Brave, etc.) showing `Connected`, `Not Installed`, or `Needs Repair`; global toggle `Capture downloads from browsers`; minimum file size slider/input (`100 KB`); bypass shortcut selector (`Hold Alt to download in browser`); monitored file extensions editor; and Excluded Websites list.
* **Controls & Actions:** `Install Extension`, `Test Connection`, `Repair Browser Link`, `Add Excluded Site`, `Reset Extension Rules`.
* **Button Triggers:** `Test Connection` runs an end-to-end ping through Native Messaging Host and reports round-trip latency; `Repair Browser Link` re-writes HKCU Native Messaging manifests cleanly.
* **Default Selection:** Capture enabled once extension is installed; `Alt` bypass key; `100 KB` minimum threshold.
* **Missing / Invalid Input:** Invalid domain pattern in Excluded Sites (e.g., spaces or schemes) is auto-normalized or flagged inline (*"Enter a domain like example.com or *.example.com"*).
* **Cancel Behavior:** Instant-apply toggles or explicit `Save` depending on Settings host; unsaved modal edits discard cleanly.
* **Loading State:** `Test Connection` shows spinner up to `2 seconds`.
* **Success State:** Green `Connected` pill with exact extension version.
* **Failure State:** Plain diagnosis: *"Browser extension cannot reach Gannet. Click 'Repair Browser Link' to fix registration."*
* **Recovery Path:** One-click `Repair Browser Link` without needing Administrator privileges.

### 12.13 Video Capture Panel (`REQ-UX-113`)
* **Why it exists:** Allows users to download non-DRM web videos (MP4, WebM, HLS `.m3u8`, DASH `.mpd`) detected on pages they are viewing.
* **What the user sees:** Triggered via browser extension toolbar badge (*"2 videos detected on this page"*) or optional subtle floating page chip (disabled by default for zero-clutter browsing, opt-in). Clicking opens Gannet's Video Capture picker listing detected streams sorted by resolution (`1080p MP4 — 245 MB`, `720p MP4 — 110 MB`, `Audio Only — 12 MB`), with a clear note if a stream is DRM-protected (*"Protected stream — cannot be downloaded"*).
* **Controls & Actions:** Quality radio list, destination folder, `Download Selected`, `Add to Queue`, `Cancel`.
* **Button Triggers:** `Download Selected` creates a standard Download (for direct MP4/WebM) or segmented HLS/DASH assembly task (merging audio+video via bundled/verified clean muxer if separate tracks exist).
* **Default Selection:** Highest standard non-DRM resolution (`<= 1080p`) pre-selected.
* **Missing / Invalid Input:** If no downloadable streams exist, shows *"No downloadable videos found on this page. Try playing the video first."*
* **Cancel Behavior:** Closes picker; does not alter browser playback.
* **Loading State:** Parsing HLS/DASH variant manifests shows `"Reading available qualities..."`.
* **Success State:** Appears in Main Window with accurate progress and playable final `.mp4`/`.mkv` file.
* **Failure State:** Expired manifest token or DRM detection shows honest plain-English reason (never pretends a DRM stream is a network bug).
* **Recovery Path:** `Refresh Page & Retry` for expiring signed stream URLs.

### 12.14 Site Grabber Wizard (`REQ-UX-114`)
* **Why it exists:** Safely downloads multiple linked files (e.g., all PDFs or images from a documentation directory) without accidentally crawling the entire internet.
* **What the user sees:** Guided 3-step wizard:
  * **Step 1 (Source & Scope):** Starting URL, Preset Template (`All files in this folder`, `All images on this page`, `All documents/PDFs`, `Custom`), and explicit **Safety Scope Lock** (`Stay on same website` checked by default, `Max link depth: 2`, `Max files: 200`).
  * **Step 2 (Filters & Destination):** File type checkboxes, min/max file size filter, target folder.
  * **Step 3 (Live Discovery Preview):** Tree/list of discovered matching files with checkboxes, total estimated size, and `Download Selected (N files)` button.
* **Controls & Actions:** Scope sliders, `Scan Site`, `Stop Scan`, select/deselect checkboxes, `Download Selected`, `Cancel`.
* **Button Triggers:** `Scan Site` runs a polite, rate-limited (`max 4 req/s`), `robots.txt`-aware breadth-first scan; `Download Selected` enqueues checked items into a dedicated Grabber Queue.
* **Default Selection:** `Stay on same website` = ON, `Max depth = 1`, `Max files = 100` (prevents runaway crawling).
* **Missing / Invalid Input:** Invalid starting URL or depth outside `1..5` blocked inline.
* **Cancel Behavior:** Immediately stops active crawler sockets and discards scan state.
* **Loading State:** Live counter (*"Scanned 24 pages — found 18 matching files"*) with always-available `Stop Scan` button.
* **Success State:** Selected files cleanly queued and tracked like ordinary downloads.
* **Failure State:** Rate-limited (`429`) or blocked (`403`) site pauses scan with message: *"This website limited automated scanning. You can download the 18 files already found."*
* **Recovery Path:** Proceed with partial discovered list or narrow folder URL.

### 12.15 Settings (`REQ-UX-115`)
* **Why it exists:** Organizes all configuration cleanly with progressive disclosure so beginners are never overwhelmed and experts find every control fast.
* **What the user sees:** Searchable left-tabbed Settings page:
  1. `General` (Launch at startup, minimize to tray, notifications, language, theme: System/Light/Dark).
  2. `Downloads & Folders` (Default folder, temp folder, filename conflict rule: `Auto-rename (1)` / `Ask me` / `Overwrite`, concurrent download limit).
  3. `Connection & Speed` (Default connections per download: `8`, global speed limit, download quota).
  4. `Browser Integration` (Links to Section 12.12).
  5. `Proxy & Logins` (Links to Section 12.16).
  6. `Security & Safety` (Strict HTTPS warning, Mark-of-the-Web enabled [locked on for Windows safety], optional post-download antivirus command, clear history).
  7. `Updates & About` (Links to Section 12.17).
  8. `Advanced` (Explicitly labeled *"For experienced users"*: custom timeouts, retry count, HTTP/3 toggle, user-agent override, diagnostics link).
* **Controls & Actions:** Settings search filter, instant-validated inputs, `Reset Section to Defaults`.
* **Button Triggers:** Valid changes save atomically to `settings.json`; `Reset Section to Defaults` restores only the active tab after a single concise confirmation.
* **Default Selection:** `General` tab; all defaults tuned for safety and balanced performance.
* **Missing / Invalid Input:** Invalid numeric ranges highlighted immediately with exact allowed range; invalid values are never written to disk.
* **Cancel Behavior:** Unsaved modal fields revert cleanly; instant toggles support `Reset`.
* **Loading State:** Instantaneous.
* **Success State:** Subtle inline `"Saved"` indicator.
* **Failure State:** If `settings.json` cannot be written, shows red banner: *"Could not save settings — check disk space or permissions."*
* **Recovery Path:** Retry save or open `%LOCALAPPDATA%\Gannet\config` via Diagnostics.

### 12.16 Proxy and Authentication (`REQ-UX-116`)
* **Why it exists:** Configures corporate/VPN proxies and site login credentials securely without storing plaintext secrets.
* **What the user sees:** Two clean sections:
  1. **Proxy Settings:** Radio options (`Use Windows System Proxy` [Default], `No Proxy`, `Manual Proxy Profile`), plus profile table (Name, Type: HTTP/HTTPS/SOCKS5, Host, Port, Bypass list, optional Proxy Username/Password stored in Windows Vault) and a `Test Proxy` button.
  2. **Saved Site Logins:** Table of domain/site entries (`Domain`, `Username`, `Password: ••••••••`) with `Add`, `Edit`, `Remove` (never reveals stored password in plaintext without Windows Hello/OS confirmation or re-entry).
* **Controls & Actions:** `Add Profile`, `Test Proxy`, `Add Site Login`, `Remove`.
* **Button Triggers:** `Test Proxy` initiates a single lightweight HEAD check to a user-specified test URL (NO hardcoded phone-home URL unless user explicitly clicks Test and sees the target URL) to verify proxy connectivity.
* **Default Selection:** `Use Windows System Proxy`.
* **Missing / Invalid Input:** Missing host or port outside `1..65535` blocked inline.
* **Cancel Behavior:** Discards unsaved credential/proxy edits and zeros in-memory password buffers.
* **Loading State:** `Test Proxy` displays `"Testing proxy connection..."` (max 10 s timeout).
* **Success State:** `"Proxy connected successfully"` or `"Login saved securely in Windows Credential Manager"`.
* **Failure State:** Distinguishes `"Proxy unreachable"` from `"Proxy rejected your username or password (407)"`.
* **Recovery Path:** Inline focus jump to credentials or host/port fields.

### 12.17 Application Updates (`REQ-UX-117`)
* **Why it exists:** Keeps Gannet secure and up-to-date while honoring strict privacy (zero telemetry, verifiable signatures, user control).
* **What the user sees:** Current version, build verification badge, `Check for Updates` button, opt-in toggle `Check for updates automatically (weekly)` (sends zero device identifiers—static GET of signed manifest only), release notes preview when an update is found, and `Download & Install Update` button.
* **Controls & Actions:** `Check for Updates`, `Download & Install Update`, `View Release Notes`, `Remind Me Later`.
* **Button Triggers:** `Download & Install Update` fetches the installer via Gannet's own verified HTTPS client, verifies Ed25519 manifest signature + SHA-256 hash + Authenticode signature, gracefully pauses active downloads, and launches the upgrade handoff.
* **Default Selection:** Automatic check respects user's privacy choice (clearly disclosed during onboarding/settings); installing an update ALWAYS requires explicit user confirmation (never interrupts active downloads unexpectedly).
* **Missing / Invalid Input:** N/A.
* **Cancel Behavior:** `Remind Me Later` dismisses banner cleanly without nagging on every click.
* **Loading State:** `"Checking for updates..."` → `"Downloading update (12 MB)..."` → `"Verifying digital signature..."`.
* **Success State:** `"You're up to date (vX.Y.Z)"` or seamless restart into updated version with paused downloads preserved.
* **Failure State:** Network error shows `"Could not check for updates right now."` Signature verification failure shows hard security alert: *"Update blocked: the downloaded package failed security verification."* (Never offers "Install Anyway").
* **Recovery Path:** Retry later or open official release page link manually.

### 12.18 Diagnostics and Troubleshooting (`REQ-UX-118`)
* **Why it exists:** Gives power users and support helpers clear, privacy-safe visibility into system health without polluting everyday screens with technical jargon.
* **What the user sees:** Accessible via `Settings → Advanced → Diagnostics` or Help menu. Displays:
  1. **System Health Checks:** Disk space & write permission check, SQLite database integrity status, Native Messaging Host status, System Proxy detection, Windows Defender/MOTW status.
  2. **Recent Events Log Viewer:** Filterable by `Error` / `Warning` / `Info`, with explicit notice: *"Passwords, cookies, and private tokens are automatically removed from logs."*
  3. **Export Diagnostic Bundle:** Button to save a local `.zip` (with preview of exact files included—never auto-uploaded).
* **Controls & Actions:** `Run Health Check`, `Open Logs Folder`, `Export Diagnostic Bundle`, `Verify Database Integrity`, `Clear Logs`.
* **Button Triggers:** `Export Diagnostic Bundle` gathers sanitized logs + non-sensitive settings summary + OS version into a user-chosen `.zip` location.
* **Default Selection:** Health check summary shown immediately; log level defaults to `Info` (debug toggle auto-reverts after 30 minutes to prevent log bloat).
* **Missing / Invalid Input:** N/A.
* **Cancel Behavior:** Closing dialog stops any active health check cleanly.
* **Loading State:** Individual check rows animate independently (`Checking...` → `Pass` / `Warning` / `Failed`).
* **Success State:** All green checks + `"Diagnostic bundle saved to Desktop\Gannet-Diagnostics.zip"`.
* **Failure State:** Failed health check displays direct repair CTA (e.g., `Repair Browser Registration` or `Restore Database Backup`).
* **Recovery Path:** Built-in self-repair buttons for every automated check.

---

## 13. Application Security Architecture

### 13.1 Security Posture & Evidence Classification
> **Verification Notice (`REQ-SEC-000`) — Phase 0 complete:** every control below remains a mandatory target; its *current* status was audited on 2026-11-24 and is recorded in `docs/PHASE-0-AUDIT-REPORT.md` §5. **1 of 15 is IMPLEMENTED** (SEC-005), **9 PARTIAL**, **5 PLANNED** (SEC-006 pipe DACL, SEC-007 cookie hygiene, SEC-010 MOTW, SEC-013 DLL search order, SEC-014 signed updates). No control was silently assumed complete.

### 13.2 Security Assets, Trust Boundaries & Threat Actors
* **Protected Assets:**
  1. User's Windows filesystem & OS integrity (preventing arbitrary file write, DLL hijacking, or silent execution).
  2. User's browser session cookies, authorization tokens, saved site logins, and proxy credentials.
  3. Integrity and confidentiality of downloaded files and download history (privacy asset).
  4. Gannet binary, installer, extension, and Native Messaging configuration integrity.
* **Threat Actors:**
  1. **Malicious Remote Server / MITM Attacker:** Controls HTTP responses, headers (`Content-Disposition`, `Location`), TLS endpoints, or crafted media manifests.
  2. **Malicious Web Page / Compromised Tab:** Attempts to abuse browser extension capture or Site Grabber to trigger SSRF, path traversal, or resource exhaustion.
  3. **Untrusted Local Process (Same Machine / Different User or Low-Integrity Sandbox):** Attempts to connect to Gannet's IPC pipe, read stored credentials, or tamper with temp files.
  4. **Supply-Chain / Update Attacker:** Attempts to serve a trojanized update binary or compromised dependency.

### 13.3 Security Trust Boundaries Diagram

```mermaid
flowchart TB
    subgraph TB1["Trust Boundary 1: Untrusted Internet"]
        SRV["Remote Web / FTP Servers"]
        WEB["Untrusted Web Pages"]
    end

    subgraph TB2["Trust Boundary 2: Browser Sandbox"]
        EXT["Gannet MV3 Extension"]
    end

    subgraph TB3["Trust Boundary 3: Local OS Multi-Process Boundary"]
        OTHER["Other Local Processes / Users"]
        NMH["Gannet.NativeHost.exe"]
    end

    subgraph TB4["Trust Boundary 4: Gannet Standard-User Process"]
        IPC["Named Pipe Server<br/>(DACL: Current User SID Only)"]
        VAL["Input / URL / Header / Path Validators"]
        ENG["Download Engine<br/>(Strict TLS + Redirect Guard)"]
        STORE["SQLite WAL + Atomic JSON"]
        VAULT["DPAPI / Credential Manager"]
    end

    subgraph TB5["Trust Boundary 5: Windows NTFS & OS Kernel"]
        FS["User Filesystem<br/>(Reparse Check + Zone.Identifier MOTW)"]
    end

    SRV -- "Untrusted Bytes, Headers, Redirects" --> ENG
    WEB -- "DOM / Download Links" --> EXT
    EXT -- "Native Messaging (allowed_origins allowlist)" --> NMH
    NMH -- "Validated JSON <= 256 KiB" --> IPC
    OTHER -. "BLOCKED by Pipe DACL & NTFS ACL" .-> IPC
    IPC --> VAL --> ENG
    ENG --> FS
    ENG --> STORE
    ENG --> VAULT
```

### 13.4 Domain Security Controls

#### Networking Security
* **`REQ-SEC-001` (Strict TLS Validation):** Enforce TLS 1.2+ with full OS certificate chain and hostname verification (`SslPolicyErrors.None`). Never expose a global "ignore all SSL errors" checkbox. Invalid certificates fail closed with a clear security warning.
  > **WP-1.3 reconciliation (Loop 4, 2026-11-24):** IMPLEMENTED in `src/Gannet.Core/Security/TlsPolicyFactory.cs` — hardened `SocketsHttpHandler` with `SslProtocols.Tls12 | Tls13`, `X509RevocationMode.Online`, strict OS chain validation (no `RemoteCertificateValidationCallback`), `AllowAutoRedirect=false`, `UseCookies=false`, and a DNS-rebinding `ConnectCallback` that validates every resolved address before connecting. Tests: `src/Gannet.Core.Tests/Security/TlsPolicyFactoryTests.cs` (handler invariants + real self-signed TLS server rejection).
* **`REQ-SEC-002` (Redirect Validation & Credential Isolation):** Disable auto-redirects; cap at 10 hops; block `https → http` protocol downgrades; block redirects to non-HTTP(S) schemes; strip `Authorization`, `Cookie`, and `Proxy-Authorization` headers whenever scheme, host, or port changes.
  > **WP-1.3 reconciliation (Loop 4, 2026-11-24):** IMPLEMENTED in `src/Gannet.Core/Security/RedirectPolicy.cs` — 10-hop cap, normalized loop detection, `ERR_HTTPS_DOWNGRADE_BLOCKED`, per-hop `UrlGuard` revalidation with `UrlSourceKind.ServerRedirect`, and `OriginKey`-based credential-strip decision on scheme/host/port change. Tests: `src/Gannet.Core.Tests/Security/UrlGuardAndRedirectPolicyTests.cs`.
* **`REQ-SEC-003` (URL & SSRF Hardening):** Reject malformed URLs, embedded control characters (`\r`, `\n`), and non-allowlisted schemes (`file://`, `smb://`, `javascript:`, `data:`). Site Grabber and browser-triggered redirects from public hosts MUST block redirection to loopback/link-local/metadata IP ranges (`127.0.0.0/8`, `::1`, `169.254.0.0/16`) unless the user manually entered a localhost URL directly in `Add URL`.
  > **WP-1.3 reconciliation (Loop 4, 2026-11-24):** IMPLEMENTED in `src/Gannet.Core/Security/UrlGuard.cs` — 8192-char/control-char rejection, strict scheme allowlist, UNC rejection, IPv4-mapped-IPv6 unwrapping, CIDR blocks for loopback/link-local/metadata/RFC1918/CGN/multicast, integer/hex-obfuscated IP normalization, and the narrow `UserTypedDirect` LAN exception. Tests: `src/Gannet.Core.Tests/Security/UrlGuardAndRedirectPolicyTests.cs`.
* **`REQ-SEC-004` (Untrusted HTTP Responses & Filenames):** Cap response header block at `64 KiB`; cap HLS/DASH/HTML grabber manifest reads at `16 MiB` in memory. Parse `Content-Disposition` via RFC 6266 parser, strip all directory components (`Path.GetFileName`), reject/replace Windows reserved device names (`CON`, `PRN`, `AUX`, `NUL`, `COM1`–`COM9`, `LPT1`–`LPT9`), strip NTFS alternate stream colons (`:`), strip Unicode BiDi spoofing characters (`U+202A`–`U+202E`, `U+2066`–`U+2069`), and limit filename length safely below `MAX_PATH` / extended path bounds.
  > **WP-1.3 reconciliation (Loop 4, 2026-11-24):** IMPLEMENTED in `src/Gannet.Core/Security/FilenameSanitizer.cs` — ordered 8-step pipeline (RFC 5987 `filename*`, Form C, BiDi/RLO/zero-width stripping, path/drive/traversal removal, ADS colon + illegal/control chars, trailing dot/space trim, Windows reserved-name neutralization, 180-char cap preserving extension). Tests: `src/Gannet.Core.Tests/Security/FilenameSanitizerTests.cs` (exact vectors + 200-case adversarial fuzz).

#### Browser & IPC Security
* **`REQ-SEC-005` (Native Messaging Origin Allowlist):** Native Messaging manifests MUST strictly specify `allowed_origins` (exact Chromium extension IDs) and `allowed_extensions` (exact Firefox add-on ID). Wildcards are forbidden.
* **`REQ-SEC-006` (ACL-Hardened Named Pipe IPC):** `Gannet.exe` creates its Named Pipe (`\\.\pipe\Gannet.Ipc.<UserSID>`) with `PIPE_REJECT_REMOTE_CLIENTS` and an explicit `PipeSecurity` DACL granting read/write strictly to the current user's `SecurityIdentifier` (denying `Everyone`, `Network`, and other local accounts). No localhost HTTP listening socket is opened.
* **`REQ-SEC-007` (Ephemeral Session Hygiene):** Browser cookies and auth headers transferred over IPC are never written to SQLite, settings files, or logs, and are zeroed in RAM immediately after use.
  > **WP-1.2 reconciliation (Loop 3, 2026-11-24):** IMPLEMENTED in `src/Gannet.Core/Security/` — `EphemeralSecretBuffer.cs` (managed byte[] only, `CryptographicOperations.ZeroMemory` on `Dispose`/finalizer, `ToString()` → `[REDACTED]`, JSON serialization throws via `ForbiddenSecretJsonConverter`) and `EphemeralSessionHeaderStore.cs` (RAM-only, origin-bound `OriginKey` scheme/host/port, 30-minute default TTL, 32 KiB per-header / 500-entry caps; cross-host, cross-port and `https→http` downgrade targets receive no headers; callback buffers are scrubbed after use). Tests: `src/Gannet.Core.Tests/Security/EphemeralSessionHeaderStoreTests.cs` (6 tests, incl. fake-clock expiry and 16-thread concurrency). **Status: IMPLEMENTED in Core.** The Shell/IPC handoff that feeds these stores from the browser extension is outside WP-1.2 scope and remains owned by the WP-1.4/Shell track.

#### Storage & Filesystem Security
* **`REQ-SEC-008` (OS-Native Credential Protection):** All saved site passwords and proxy passwords are stored exclusively in Windows Credential Manager or encrypted via Windows DPAPI (`DataProtectionScope.CurrentUser`).
  > **WP-1.2 reconciliation (Loop 3, 2026-11-24):** IMPLEMENTED in `src/Gannet.Core/Security/` — `ICredentialVault` exposes secrets only through a scoped `UseSecretAsync` callback (no reveal API; metadata listing never touches blobs); `WindowsCredentialManagerVault` writes `CRED_TYPE_GENERIC` / `CRED_PERSIST_LOCAL_MACHINE` (local machine only, no roaming) with a hard 2048-byte cap; `DpapiCredentialVault` is the automatic fallback for oversized blobs or CredMan failure and persists only ciphertext + random salt + non-secret metadata into the WP-1.1 checksummed `AtomicJsonStore` as `vault.dpapi.json`; `CredentialVault` routes between backends and deletes from both. `LegacySecretMigrator` moves legacy plaintext into the vault and explicitly drops transient session fields. All P/Invokes are `System32`-pinned with manually matched allocators (`CredFree` / `LocalFree` / `FreeHGlobal`), also satisfying REQ-SEC-013. Tests: `src/Gannet.Core.Tests/Security/{DpapiCredentialVaultTests,CredentialVaultAndMigratorTests,EphemeralSecretBufferTests}.cs`. **Status: IMPLEMENTED in Core.** Shell settings-UI wiring of `CredentialRef` values remains owned by a later work package.
* **`REQ-SEC-009` (Path Traversal & Symlink/Reparse-Point Defense):** Before creating or renaming any `.rdmpart` or final file, canonicalize the full path (`Path.GetFullPath`), assert it resides strictly inside the user-selected destination directory, and verify via `GetFileAttributesEx` / `FILE_FLAG_OPEN_REPARSE_POINT` that neither the target file nor intermediate created subdirectories are unexpected NTFS symlinks or junctions escaping the destination root.
  > **WP-1.3 reconciliation (Loop 4, 2026-11-24):** IMPLEMENTED in `src/Gannet.Core/Security/SafeFileGuard.cs` — canonical root boundary check, reparse-point walk, `CreateFileW` with `FILE_FLAG_OPEN_REPARSE_POINT`, `GetFileInformationByHandle` attribute check and `GetFinalPathNameByHandleW` kernel-path revalidation inside the root; all P/Invokes System32-pinned. Tests: `src/Gannet.Core.Tests/Security/SafeFileGuardAndMotwTests.cs` (real NTFS junction rejection).
* **`REQ-SEC-010` (Mark-of-the-Web Enforcement):** Every completed download MUST have an NTFS Alternate Data Stream `Zone.Identifier` written (`[ZoneTransfer]\r\nZoneId=3\r\nReferrerUrl=<redacted-origin>\r\nHostUrl=<redacted-origin>`) before final completion notification so Windows SmartScreen and Office Protected View recognize the file as internet-originated.
  > **WP-1.3 reconciliation (Loop 4, 2026-11-24):** IMPLEMENTED in `src/Gannet.Core/Security/MotwWriter.cs` — NTFS `Zone.Identifier` ADS (`ZoneId=3`) via System32-pinned `CreateFileW`/`WriteFile`, UTF-8 no BOM; only scheme/host/port origins are emitted (no path, query, fragment or userinfo); FAT32/exFAT returns `UnsupportedFilesystem`. Tests: `src/Gannet.Core.Tests/Security/SafeFileGuardAndMotwTests.cs` (real ADS write + `ReadZoneIdAsync` readback + secret-leak assertions).
* **`REQ-SEC-011` (Secure Redacting Logging):** All log sinks pass through a mandatory `ILogRedactor` scrubbing auth headers, cookies, URL userinfo (`user:pass@host`), and sensitive query parameters before persistence.
  > **WP-1.3 reconciliation (Loop 4, 2026-11-24):** IMPLEMENTED in `src/Gannet.Core/Security/LogRedactor.cs` — `ILogRedactor` with compiled `[GeneratedRegex]` (250 ms match timeout): header values, URL userinfo, 21 sensitive query keys, standalone JWTs, and `Bearer`/`Basic` tokens; idempotent and null/pathological-input safe. Tests: `src/Gannet.Core.Tests/Security/LogRedactorTests.cs`.

#### Application, Installer & Supply-Chain Security
* **`REQ-SEC-012` (Least Privilege):** `Gannet.exe` and `Gannet.NativeHost.exe` operate strictly at standard user privilege (`asInvoker` manifest). Per-user install under `%LOCALAPPDATA%\Programs\Gannet` is the default to eliminate UAC elevation attack surfaces.
  > **WP-1.3 reconciliation (Loop 4, 2026-11-24):** READ-ONLY AUDIT in `src/Gannet.Core.Tests/Security/ProcessHardeningAndLimitsTests.cs` — locates `src/Gannet.Shell/app.manifest` and checks `asInvoker` without editing Shell files. No `app.manifest` exists in the repo: finding **DEBT-1.3-SHELL-MANIFEST** (reported, not fixed; zero Shell edits).
* **`REQ-SEC-013` (DLL Search Order Hardening):** Native/P-Invoke calls use `LOAD_LIBRARY_SEARCH_SYSTEM32` / `DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)` to eliminate DLL planting from the Downloads folder.
  > **WP-1.3 reconciliation (Loop 4, 2026-11-24):** IMPLEMENTED in `src/Gannet.Core/Security/ProcessHardening.cs` — idempotent `SetDefaultDllDirectories(LOAD_LIBRARY_SEARCH_SYSTEM32 | LOAD_LIBRARY_SEARCH_APPLICATION_DIR)` + `SetDllDirectoryW("")`, all System32-pinned; every WP-1.2/WP-1.3 P/Invoke carries `[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]`. Tests: `src/Gannet.Core.Tests/Security/ProcessHardeningAndLimitsTests.cs`.
* **`REQ-SEC-014` (Signed Updates & Reproducible Supply Chain):** Updates verify Ed25519 manifest signature (pinned public key), SHA-256 binary digest, and Windows Authenticode signature, enforcing strict monotonic version increases. Dependencies are pinned via lockfiles (`packages.lock.json`, `package-lock.json`) with automated SCA vulnerability scanning in CI.
  > **WP-6.1 / WP-6.2 (Core) reconciliation (Loop 15, 2026-11-26) — IMPLEMENTED (Core updater + install health):** `REQ-SEC-014`, `ADR-007`, `REQ-ERR-001` (#15). New collision-free `src/Gannet.Core/Updates/` (`Gannet.Core.Updates`): `UpdateModels.cs`, `Ed25519Verifier.cs` (self-contained RFC 8032 PureEd25519 — no new NuGet), `IAuthenticodeVerifier.cs` + `WindowsAuthenticodeVerifier.cs` (System32-pinned `WinVerifyTrust`, state closed in `finally`, junction guard), `UpdateVerifier.cs` (pinned keyId only, raw-byte Ed25519-before-parse, expiry/channel/anti-downgrade, exact size + SHA-256 + Authenticode with staged deletion on failure), `IUpdateClient.cs` + `UpdateClient.cs` (default-off weekly check, zero-telemetry headers, `Remind Me Later` via `IAtomicJsonStore`, stage-never-execute). New `src/Gannet.Core/Install/` (`Gannet.Core.Install`): `InstallHealthModels.cs`, `IUpgradeTransactionManager.cs` + `UpgradeTransactionManager.cs` (SHA-256-verified pre-upgrade backup-manifest, marker lifecycle, verified rollback / `ERR_INTERRUPTED_UPGRADE`), `IInstallHealthCheck.cs` + `InstallHealthCheck.cs`. Tests: `src/Gannet.Core.Tests/Updates/` (RFC 8032 §7.1 vectors 1–3 + signer, malleability/tamper, real signed-binary/unsigned/tampered/junction + P/Invoke audit, verifier + zero-telemetry loopback client) and `src/Gannet.Core.Tests/Install/` (full interrupted-upgrade rollback, tampered-backup refusal, health checks). Verification: 339/339 in 2 consecutive back-to-back runs, 0 failed / 0 skipped; both Core projects 0 errors / 0 warnings; 0 new NuGet packages; 0 WPF references; 0 Shell/IPC edits; legacy `Engine/UpdateChecker.cs` and `Settings/BuiltinUpdater.cs` byte-identical. **Environment note:** this host's WinTrust provider returns `TRUST_E_SUBJECT_FORM_UNKNOWN` for catalog-signed OS files, so the signed-binary proof uses the embedded Authenticode certificate fallback and the tamper proof asserts a byte-flipped copy is never reported `Valid`; the System32-pinned `WinVerifyTrust` call and `WTD_STATEACTION_CLOSE` lifecycle remain fully implemented and reflection-audited. **Update Dialog UI (`REQ-UX-117`) and Inno Setup `.iss` packaging remain pending Shell/Packaging.**
* **`REQ-SEC-015` (Resource Exhaustion / DoS Protection):** Hard limits on concurrent downloads (max 10 global), segments per download (max 16), IPC queue depth (max 50 pending), Site Grabber depth/file cap, and log size cap (50 MiB).
  > **WP-1.3 reconciliation (Loop 4, 2026-11-24):** IMPLEMENTED in `src/Gannet.Core/Security/ResourceLimitsPolicy.cs` — immutable `Default` with all blueprint ceilings (10 downloads, 16 segments, 50 IPC queued, 256 KiB frames, 64 KiB headers, 16 MiB manifests, 10 redirects, 50 MiB logs, grabber 5/1000/4, 200 MiB disk floor) and `Clamp()` enforcing them. Tests: `src/Gannet.Core.Tests/Security/ProcessHardeningAndLimitsTests.cs`.

---

## 14. Threat Model and Mitigations (STRIDE)

| Threat ID | STRIDE | Threat | Attack Scenario | Impact | Mitigation | Verification Test | Remaining Risk |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| `THR-001` | **T**ampering / **E**levation | Path Traversal via Server Filename | Malicious server sends `Content-Disposition: attachment; filename="..\..\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup\evil.exe"` | Arbitrary file write leading to code execution on next login | Strict `ISafeFilePathGuard` strips all path separators, validates canonical prefix inside target dir, strips reserved names (`REQ-SEC-004`, `REQ-SEC-009`) | Unit + integration fuzz suite with 50+ traversal/ADS/reserved-name vectors | Low (only if OS canonicalization bug exists) |
| `THR-002` | **T**ampering | Filename Extension Spoofing (RLO) | Attacker names file `invoice\u202Egpj.exe` so UI renders `invoiceexe.jpg` | User tricked into opening malicious executable | Strip all Unicode BiDi control chars (`U+202A`–`U+202E`, `U+2066`–`U+2069`) from filename and UI display; never auto-execute on double-click (`REQ-SEC-004`, `REQ-UX-107`) | Automated test asserting BiDi stripping in engine and UI binding | Low (social engineering via ordinary double-extension `.pdf.exe` mitigated by always showing real extension) |
| `THR-003` | **I**nformation Disclosure | Cross-Origin Cookie / Auth Leakage | Authenticated download redirects `https://private.example/file` → `https://attacker.example/steal` | Theft of session cookies or Basic/Bearer credentials | Manual redirect handler strips `Cookie`, `Authorization`, `Proxy-Authorization` on any scheme/host/port change (`REQ-SEC-002`) | Integration test with mock cross-origin 302 redirect inspecting received headers | Low |
| `THR-004` | **S**poofing / **T**ampering | MITM Download Hijacking | Attacker on public Wi-Fi intercepts HTTPS or downgrades `https://` redirect to `http://` | Malware substituted for legitimate installer | Strict OS TLS cert validation (`REQ-SEC-001`), block `https→http` downgrades (`REQ-SEC-002`), optional SHA-256 verification | Mock self-signed cert & HTTPS→HTTP redirect test asserting hard block | Medium for plaintext HTTP/FTP downloads (mitigated by clear UI warning badge) |
| `THR-005` | **S**poofing / **E**levation | Unauthorized Local Process Abusing IPC | Another local user or low-integrity sandboxed process connects to Gannet IPC to inject malicious URLs or flood downloads | Silent download abuse or DoS | Named Pipe created with `PIPE_REJECT_REMOTE_CLIENTS` and DACL strictly restricted to current user SID + rate limiter (`REQ-SEC-006`) | Security test attempting pipe connection from different user / AppContainer token | Low (same-user malware already shares full user privilege boundary) |
| `THR-006` | **I**nformation Disclosure | Credential & Cookie Leakage on Disk | Saved proxy password or ephemeral browser cookie written to SQLite, `settings.json`, or crash logs | Account takeover if local files or diagnostic zip are shared | Credentials strictly in Windows Credential Manager/DPAPI (`REQ-SEC-008`); cookies RAM-only + `ZeroMemory` (`REQ-SEC-007`); mandatory `ILogRedactor` (`REQ-SEC-011`) | Automated scan of DB, settings, logs, and diagnostic zip after auth/cookie downloads | Low (memory dump by privileged same-user debugger remains an OS boundary limitation) |
| `THR-007` | **T**ampering | Symlink / Junction Race Condition | Attacker places an NTFS junction in temp/download folder pointing to a sensitive user directory | Overwriting arbitrary user files during download or atomic rename | `FILE_FLAG_OPEN_REPARSE_POINT` verification on staging and target paths; create staging files with `CREATE_NEW` / unique naming (`REQ-SEC-009`) | Integration test placing NTFS junction in destination folder verifying hard rejection | Low (narrow TOCTOU window minimized via handle-based operations where supported) |
| `THR-008` | **T**ampering / **E**levation | Bypassing Windows SmartScreen (Missing MOTW) | Downloaded `.exe` saved without `Zone.Identifier` ADS | Windows skips SmartScreen reputation check when user opens file | Mandatory NTFS `Zone.Identifier` (`ZoneId=3`) stream written before final completion (`REQ-SEC-010`) | Post-download test reading `:Zone.Identifier` ADS on NTFS volume | Low (FAT32/exFAT drives do not support ADS—documented limitation) |
| `THR-009` | **D**enial of Service | Zip-Bomb / Infinite Stream / Redirect Loop / Grabber Explosion | Malicious server sends infinite chunked response, 1000 redirects, or giant HLS manifest; or Site Grabber traps on dynamic calendar links | Disk exhaustion, RAM OOM, or CPU freeze | Hard redirect limit (10), manifest size cap (16 MiB), header cap (64 KiB), real-time free-disk-space monitor pausing before 200 MiB floor, Grabber depth/file caps (`REQ-SEC-015`) | Chaos/fuzz tests with infinite stream, 50-hop loop, and 100 MiB bogus manifest | Low |
| `THR-010` | **T**ampering / **S**poofing | Compromised Update Binary | CDN/mirror compromised to serve trojanized Gannet installer | Full compromise of all updating users | Dual verification: Ed25519 signature over manifest (pinned pubkey) + SHA-256 + Authenticode + monotonic version check (`REQ-SEC-014`) | Unit/integration test with tampered manifest, wrong hash, and older version asserting hard block | Medium until code-signing key governance & hardware-backed signing are finalized (`RISK-002`) |
| `THR-011` | **E**levation | DLL Planting from Downloads Folder | Attacker tricks user into downloading a crafted `version.dll` alongside an installer; app loads DLL from CWD | Arbitrary code execution inside Gannet process | Safe DLL search directories (`LOAD_LIBRARY_SEARCH_SYSTEM32`), never set CWD to Downloads folder (`REQ-SEC-013`) | Process Monitor / automated verification of DLL load paths | Low |
| `THR-012` | **R**epudiation / **T**ampering | Malicious Browser Extension Spoofing Native Host | Unrelated malicious browser extension attempts to talk to `Gannet.NativeHost.exe` | Unauthorized capture injection | Native Messaging manifest enforces exact `allowed_origins` / `allowed_extensions` allowlist (`REQ-SEC-005`) | Test invoking Native Host from unlisted extension ID verifying browser blocks connection | Low |

> **WP-1.2 reconciliation for `THR-006` (Loop 3, 2026-11-24):** The on-disk credential half of this threat is now mechanically verified. `DpapiCredentialVaultTests.OnDiskVaultFile_ContainsZeroPlaintextSecretBytes` scans `vault.dpapi.json` for raw and base64 plaintext and finds none; `TamperedCiphertext_ThrowsCryptographicException` proves a one-character ciphertext mutation is rejected and never surfaces a secret (via the WP-1.1 envelope checksum and DPAPI integrity). `EphemeralSecretBuffer`/`EphemeralSessionHeaderStore` keep cookies and auth headers RAM-only and zeroed. **Remaining risk unchanged:** a privileged same-user debugger memory dump is still an OS boundary, and the `ILogRedactor` / SQLite / diagnostic-zip scan (`REQ-SEC-011`) plus Shell wiring remain owned by later work packages.

> **WP-1.3 threat reconciliations (Loop 4, 2026-11-24):** all implemented in `src/Gannet.Core/Security/` and verified by `src/Gannet.Core.Tests/Security/`.
> - `THR-001` / `THR-007`: `SafeFileGuard.cs` canonical containment + reparse-point walk + `FILE_FLAG_OPEN_REPARSE_POINT` + `GetFinalPathNameByHandleW`; `FilenameSanitizer.cs` strips traversal. Tests: `SafeFileGuardAndMotwTests.cs` (real NTFS junction), `FilenameSanitizerTests.cs`.
> - `THR-002`: `FilenameSanitizer.cs` removes `U+202A`–`U+202E`/`U+2066`–`U+2069`/zero-width chars. Test: `FilenameSanitizerTests.cs` (RLO exact vector + 200-case fuzz).
> - `THR-003`: `RedirectPolicy.cs` strips origin credentials on scheme/host/port change; `EphemeralSessionHeaderStore.cs` stops cross-origin leakage. Tests: `UrlGuardAndRedirectPolicyTests.cs`, `EphemeralSessionHeaderStoreTests.cs`.
> - `THR-004`: `TlsPolicyFactory.cs` TLS 1.2+/online revocation/no bypass callback + `UrlGuard` SSRF guard. Test: `TlsPolicyFactoryTests.cs` (real self-signed server rejection).
> - `THR-008`: `MotwWriter.cs` real `Zone.Identifier` ADS with `ZoneId=3` and origin-only URLs. Test: `SafeFileGuardAndMotwTests.cs` (ADS readback + no leaked query/userinfo secrets).
> - `THR-009`: `ResourceLimitsPolicy.cs` hard ceilings. Test: `ProcessHardeningAndLimitsTests.cs`.
> - `THR-011`: `ProcessHardening.cs` `SetDefaultDllDirectories` + `SetDllDirectoryW('')`, System32-pinned. Test: `ProcessHardeningAndLimitsTests.cs`.

---

## 15. Error Handling and Recovery Architecture

### 15.1 Download Recovery Workflow Diagram

```mermaid
flowchart TD
    ERR["Error Raised in Engine / I/O / IPC"] --> CLASSIFY["Classify into Deterministic DownloadErrorCode"]
    CLASSIFY --> TYPE{"Category?"}

    TYPE -- "Transient Network<br/>(Timeout, RST, 5xx, 429)" --> RETRY_CHK{"retry_count < max_retries?"}
    RETRY_CHK -- "Yes" --> BACKOFF["Persist WaitingRetry<br/>Exponential Backoff + Jitter"]
    BACKOFF --> REPROBE["Re-Probe & Resume from Checkpoint"]
    RETRY_CHK -- "No" --> FAIL_USER["Persist Failed (Progress Preserved)<br/>Plain-English Card + Retry CTA"]

    TYPE -- "Auth / Expired Link<br/>(401, 403, 407)" --> AUTH["Persist AuthRequired<br/>Preserve .rdmpart"]
    AUTH --> AUTH_CTA["Offer: Refresh Download Link<br/>or Enter Credentials"]

    TYPE -- "Local Disk / FS<br/>(Disk Full, Access Denied, Conflict)" --> PAUSE_SAFE["Flush Buffers & Pause Safely<br/>Zero Partial Data Deleted"]
    PAUSE_SAFE --> FS_CTA["Offer: Choose Another Folder<br/>or Free Space & Resume"]

    TYPE -- "Data / Resume Conflict<br/>(ETag Changed, 200 on Resume, Bad Hash)" --> QUARANTINE["Hold .rdmpart (Do Not Overwrite Final)"]
    QUARANTINE --> RES_CTA["Explain Clearly + Offer:<br/>Restart from Beginning"]

    TYPE -- "Security Violation<br/>(Bad TLS, Path Escape, Bad Update Sig)" --> BLOCK["Hard Fail Closed<br/>Log Redacted Security Event"]
    BLOCK --> SEC_CTA["Show Plain Security Warning<br/>(No Unsafe One-Click Bypass)"]
```

### 15.2 Mandatory Failure Scenario Specification Matrix (`REQ-ERR-001`)
  > **WP-2.2 reconciliation (Loop 10, 2026-11-25) - IMPLEMENTED (Core):** `src/Gannet.Core/Errors/ErrorCatalog.cs` defines all 15 canonical failure codes with plain-English messages, canonical UX action labels, and `ErrorClassifier.Classify` mapping .NET exceptions/status codes. Tests: `NetworkingHardeningTests.ErrorCatalog_*`.

> **WP-2.2 Phase 2 Core sign-off (Loop 10, 2026-11-25):** All four final wire-level proofs pass in src/Gannet.Core.Tests/Networking/ and src/Gannet.Core.Tests/Engine/: FTP REST resume (exact reassembled SHA-256 + ZoneId=3), explicit AUTH TLS untrusted-certificate rejection (ERR_TLS_VALIDATION_FAILED, zero credentials sent), HTTP proxy vault Proxy-Authorization + BypassList routing, and full router quota window-rollover resume (exact 1 MiB SHA-256 + MOTW). Verification: Networking 17/17, Errors 2/2, Engine 31/31, Security 72/72, Persistence 25/25 - 2 consecutive back-to-back runs, 0 failures / 0 skipped; both Core projects build at 0 errors / 0 warnings.
Every required failure condition has an exact engine, persistence, UI, and recovery contract. **Silent failures are strictly prohibited.**

| # | Failure Scenario | Error Code | Engine & Persistence Behavior | Plain-English User Message | Concrete Recovery Action |
| :--- | :--- | :--- | :--- | :--- | :--- |
| 1 | **Network disconnection** | `ERR_NET_OFFLINE` | Flush buffers; transition to `WaitingRetry`; listen for Windows `NetworkChange` event to auto-resume when connectivity returns. | *"Internet connection lost. Waiting to reconnect — your 54% progress is safe."* | Automatic resume on reconnect, or manual `Retry Now` / `Pause`. |
| 2 | **Server unavailable (5xx / DNS / Refused)** | `ERR_SERVER_UNAVAILABLE` | Backoff retry up to 5 times respecting `Retry-After`; preserve `.rdmpart` and segment offsets. | *"The website's server is currently unavailable (Error 503). Retrying in 16s..."* | Automatic backoff; after max retries, `Retry Now` or `Add to Queue`. |
| 3 | **Access denied (403 Forbidden)** | `ERR_ACCESS_DENIED` | Stop retries immediately; preserve partial progress; do not delete `.rdmpart`. | *"The server denied access to this file. Your download link may have expired."* | `Refresh Download Link` (re-captures fresh link into existing progress) or `Open Source Page`. |
| 4 | **Expired authentication (401 / 407)** | `ERR_AUTH_EXPIRED` | Stop retries; transition to `AuthRequired`; wipe stale RAM cookies. | *"This download requires a fresh sign-in or proxy password."* | `Enter Login` / `Refresh Download Link` / `Check Proxy Settings`. |
| 5 | **Invalid URL** | `ERR_INVALID_URL` | Reject pre-probe; zero DB record or file created. | *"That doesn't look like a valid web address. Use a link starting with https://, http://, or ftp://."* | Edit URL inline in `Add URL` dialog. |
| 6 | **Unsupported resume** | `ERR_RESUME_UNSUPPORTED` | Detect HTTP `200` on ranged resume or missing `Accept-Ranges`; halt without corrupting `.rdmpart`. | *"This server doesn't support resuming interrupted downloads."* | `Restart from Beginning` (clears `.rdmpart` and downloads cleanly). |
| 7 | **Disk full** | `ERR_DISK_FULL` | Pre-check before start AND monitor free space floor (`200 MiB`); immediately pause all active downloads targeting that drive and flush SQLite WAL. | *"Not enough space on Drive C: (needs 2.4 GB more). Your download is safely paused."* | `Choose Another Folder` (moves `.rdmpart` to new drive) or `Resume` after freeing space. |
| 8 | **Insufficient permissions** | `ERR_FS_ACCESS_DENIED` | Abort file open cleanly; preserve DB record in `Failed` state. | *"Gannet doesn't have permission to save files in this folder."* | `Choose Another Folder` (defaults to User Downloads). |
| 9 | **Destination file conflict** | `ERR_FILE_CONFLICT` | Apply configured policy (`Auto-rename` default → `file (1).zip`; or `Ask me` dialog); never silently overwrite without explicit user setting/choice. | *"A file named 'archive.zip' already exists in this folder."* | `Save as archive (1).zip` [Default], `Replace Existing`, or `Open Existing`. |
| 10 | **Corrupt download segments / hash mismatch** | `ERR_INTEGRITY_FAILED` | Block final rename; retain `.rdmpart` temporarily for inspection or clean discard; log exact expected vs. actual hash/range. | *"The downloaded file didn't pass the integrity check and may be incomplete or corrupted."* | `Restart from Beginning` (Primary) or `Delete Partial File`. |
| 11 | **Application crash** | `ERR_APP_CRASH_RECOVERED` | On next launch, `RecoverInterruptedDownloadsAsync()` marks previously active downloads `Paused`, runs SQLite integrity check, preserves all valid `.rdmpart` checkpoints. | *"Gannet closed unexpectedly last time. 2 downloads were safely paused and are ready to resume."* | `Resume All` (Primary) or `Review Downloads`. |
| 12 | **Browser disconnection** | `ERR_BROWSER_DISCONNECTED` | Desktop app remains unaffected; extension badge shows warning; extension immediately falls back to native browser download. | *"Browser connection interrupted — your file was downloaded by your browser instead."* | `Test Connection` / `Repair Browser Link` in Browser Integration. |
| 13 | **Native host failure** | `ERR_NATIVE_HOST_FAILED` | Extension times out at `1500 ms` and hands download back to browser; writes diagnostic event if host launched and crashed. | *"Gannet's browser helper didn't respond. Your download continued in your browser."* | `Repair Browser Link` in Gannet Settings → Browser Integration. |
| 14 | **Invalid settings** | `ERR_CONFIG_INVALID` | Schema validator quarantines corrupt `settings.json` to `settings.json.corrupt`, restores valid keys or safe defaults, alerts user once. | *"Some settings couldn't be read and were reset to safe defaults. Your downloads were not affected."* | `Open Settings` to review preferences. |
| 15 | **Interrupted installation or upgrade** | `ERR_INSTALL_INTERRUPTED` | Installer stages files separately and backs up `gannet.db` before swap; rollback restores prior working binaries and DB backup; never touches user's downloaded files. | *"Update was interrupted. Gannet restored your previous version and all downloads are safe."* | `Retry Update` or continue using restored version. |

---

## 16. Performance and Scalability

Every performance requirement is defined with measurable targets (`REQ-PERF-001` through `REQ-PERF-007`) to be verified in automated benchmark harnesses (no fabricated current numbers).

| Req ID | Metric | Target Budget | Architectural Mechanism |
| :--- | :--- | :--- | :--- |
| `REQ-PERF-001` | Cold startup to interactive Main Window | `< 800 ms` on SSD (p95) | Deferred non-critical init, SQLite WAL fast open, virtualized UI list |
| `REQ-PERF-002` | Native Messaging Host cold spawn + IPC relay | `< 80 ms` (p95); hard fallback SLA `1500 ms` | **Target only** — actual host is `Gannet.Host` (no Native AOT); no spawn latency or 1500 ms SLA measurement exists (`[ASSUMPTION-001]` = `MODIFIED`) |
| `REQ-PERF-003` | Idle RAM footprint (tray / background) | `< 60 MiB` working set | Single process, pooled `ArrayPool<byte>` buffers, zero embedded Chromium/Electron |
| `REQ-PERF-004` | Active throughput scaling | Saturate `>= 1 Gbps` link on SSD with `< 15%` CPU on modern 4-core CPU | Zero-copy `ArrayPool<byte>` 64 KiB read buffers, direct offset `RandomAccess.WriteAsync`, coalesced writes |
| `REQ-PERF-005` | Large list UI responsiveness | `60 FPS` scroll & `< 50 ms` search with `10,000+` history records | UI virtualization + SQLite indexed queries (`state`, `category_id`, `created_utc`) + 10 Hz throttled UI snapshots |
| `REQ-PERF-006` | Disk I/O write amplification | Checkpoint SQLite max once per `512 KiB` or `2 seconds` per active download | Coalesced segment checkpoints; direct `.rdmpart` offset writes eliminate post-download file merge copy |
| `REQ-PERF-007` | Large file scalability | Support single files up to `1 TiB` (64-bit offsets) with constant RAM (`< 16 MiB` buffer pool per download) | Strictly streaming I/O; zero full-file buffering; sparse NTFS pre-allocation |

---

## 17. Accessibility and Localization

### 17.1 Accessibility (`REQ-A11Y-001`)
* **Standard:** Full WCAG 2.1 Level AA and Windows UI Automation (UIA) compliance.
* **Keyboard-First Navigation:** Every screen, toolbar action, queue reorder (`Ctrl+Up`/`Ctrl+Down`), and modal dialog must be 100% operable via keyboard without a mouse, with visible high-contrast focus rings and deterministic tab order. Standard shortcuts: `Ctrl+N` (Add URL), `Ctrl+F` (Search), `Space` (Pause/Resume selected), `Delete` (Remove from list), `Ctrl+,` (Settings), `F1` (Diagnostics/Help).
* **Screen Readers (Narrator / NVDA / JAWS):** Every icon-only button has an explicit `AutomationProperties.Name`; dynamic progress and error banners announce concisely via UIA Live Regions (`Polite` for completion, `Assertive` for critical errors—never spamming percentage every 100 ms).
* **Visual Adaptation:**
  * Per-Monitor DPI v2 aware across `100%`, `125%`, `150%`, `200%`, and `300%` scaling with vector SVG/XAML icons (zero blurry bitmaps).
  * Native Windows Dark Mode, Light Mode, and Windows High Contrast Theme compliance (all semantic status colors meet `>= 4.5:1` text contrast and never convey meaning by color alone—always paired with icon + text label).
  * Respects Windows `Animations Enabled` OS setting (disables decorative transitions when reduced motion is enabled).

### 17.2 Localization & Internationalization (`REQ-I18N-001`)
* **Externalized Resources:** Zero hardcoded user-facing strings in C# or XAML/UI code; all strings live in structured resource dictionaries (`.resw` / `.resx` / extension `_locales/<lang>/messages.json`) with translator context comments.
* **Formatting:** Dates, times, file sizes (locale-aware decimal separators, consistent IEC/SI unit conventions clearly labeled), and pluralization use ICU/Culture-aware formatters—never string concatenation.
* **Layout Resilience:** All controls allow `>= 40%` horizontal text expansion (for German, Russian, French, etc.) without clipping or overlap; full RTL (`FlowDirection.RightToLeft`) mirroring support for Arabic/Hebrew.
* **Pseudolocalization Gate:** CI includes a pseudolocalized build check (`[!! Àdd ÜRL !!]`) to catch hardcoded strings and clipping before release.
  > **Loop 17 reconciliation (2026-11-26) — Core `REQ-I18N-001` IMPLEMENTED:** Collision audit found legacy `src/Gannet.Core/Localization/StringCatalog.cs` (SHA-256 `8E19823C…`) already present and byte-identical; all new code therefore lives in collision-free `src/Gannet.Core/I18n/` (namespace `Gannet.Core.I18n`). Files: `LocalizationModels`, `CoreStringCatalog` (ResourceManager over embedded `Resources/GannetStrings.resx`, 108 keys covering 23 `ErrorCatalog` descriptors x title/message/action, 19 canonical UX labels, 7 statuses, 6 categories, 4 security notices and placeholder samples), `CultureFormattingService`, `Pseudolocalizer` (`qps-ploc` / RTL mirror `qps-plocm`, >= 40% expansion, accent mapping, intact `{0}`/`{1:N1}`/`{name}` tokens), `ILocalizationService`/`LocalizationService` (en-US, de-DE, es-ES, fr-FR, ru-RU, ar-SA, he-IL, ur-PK, qps-ploc, qps-plocm), and `LocalizationCiAuditor` (empty/duplicate/jargon/format/pseudo-survival gate). Tests in `src/Gannet.Core.Tests/Localization/`. Verification: 361/361 in 2 consecutive runs, 0 failed / 0 skipped; both Release builds 0 errors / 0 warnings; legacy `StringCatalog.cs` untouched; 0 new NuGet; 0 WPF references. Shell resource wiring and XAML `FlowDirection` remain Qoder-owned.

---

## 18. Testing and Acceptance Strategy

### 18.1 Existing vs. Required Test Inventory
* **Existing Tests — verified 2026-11-24:** `Gannet.Core.Tests` **3,032 total / 3,031 passed / 1 failed** (Release, local SDK 8.0.428, 1.0755 min), the single failure being `Aria2EngineTests.AddUriAsync_QueryStatusAndForceRemove_ShouldOperateOnOwnedJob` (aria2 `forceRemove` HTTP 400 under full-suite load; **passes 1/1 in isolation** → flaky). `Gannet.Installer.Tests` **4/4 passed**. Extension JS: 7 files `node --check` clean; `special-keys.test.mjs` 25 checks, `media-policy.test.mjs` 66, `filename-accuracy.test.mjs` 19, `takeover.test.mjs` 4 handoff scenarios — all pass. Present today: unit, integration (loopback HTTP/FTP), crash-kill, policy matrices, smoke hooks. **Absent:** browser E2E, UI automation suite, security fuzz suite, dedicated performance benchmarks, 15-scenario failure matrix.
* **Required Test Pyramid (To Be Verified / Created):**
  1. **Unit Tests:** State machine transitions, segment splitting math, token-bucket limiter, RFC 6266 filename parser, URL/path security guard, log redactor, schema validation, error classifier.
  2. **Integration Tests:** Local in-process Kestrel/Mock HTTP & FTP test server exercising 200/206, chunked streams, ETag changes, 301/302 cross-origin redirect header stripping, 401/407 auth, SQLite WAL migrations, DPAPI vault round-trips, Named Pipe ACL enforcement.
  3. **End-to-End (E2E) Tests:** Headless Chromium & Firefox automation launching the MV3 extension, triggering capture through `Gannet.NativeHost.exe` into `Gannet.exe`, verifying file integrity and `Zone.Identifier` ADS.
  4. **UI Automation Tests:** Windows App Driver / FlaUI tests covering all 18 screens, keyboard-only flows, empty/invalid inputs, and DPI scaling checks.
  5. **Failure Injection & Network Simulation:** Programmable proxy injecting packet loss, latency spikes, mid-stream TCP RST, HTTP 429 bursts, stalled 0 B/s connections, and disk-full virtual VHD volumes.
  6. **Crash Recovery Tests:** Hard `Process.Kill()` during active multi-segment download, during SQLite checkpoint, and during final rename—asserting zero corruption and clean resume on relaunch.
  7. **Security Testing:** Fuzzing `Content-Disposition`, URLs, IPC JSON frames, HLS manifests; NTFS junction escape test; cross-user Named Pipe access denial test; log/diagnostic-zip secret leakage audit.
  8. **Performance & Regression Tests:** 10,000-row UI virtual scroll benchmark, 4 GiB+ sparse download test, loopback 1 Gbps throughput & memory-ceiling soak test, automated regression suite on every PR.

### 18.2 Feature Traceability & Acceptance Matrix

| Feature | Current Status | Responsible Component | User Workflow | Security Controls | Required Tests | Measurable Acceptance Criteria |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| **Core HTTP/HTTPS Download** | `PARTIAL` — `SegmentedDownloader.cs:122` + `SegmentedDownloaderTests.Download_Completes_And_Matches_Hash`; MOTW (SEC-010) absent | `Gannet.Core` | Add URL → Download Info → Progress → Complete | `REQ-SEC-001`, `002`, `004`, `010` | Unit + Mock HTTP Integration | Downloads 100 MiB file over HTTPS with exact SHA-256 match and `Zone.Identifier` (`ZoneId=3`) written. |
| **Dynamic Segmentation** | `PARTIAL` — `Segmentation.cs:7-58` + `SegmentationTests.*`; 1 MiB min slice (not 2 MiB), no 429 halving | `Gannet.Core` (`SegmentCoordinator`) | Automatic during active download | `REQ-SEC-015` (max 16 conns) | Integration + Work-Stealing Unit | Splits >=2 MiB ranged file up to configured max connections; work-steals trailing range; halves connections on HTTP 429; byte-identical output. |
| **Pause, Resume & Crash Recovery** | `IMPLEMENTED` — `ResumeGuard.cs:17-46` + `ResumeGuardTests.*`, `M0ClosureTests.Download_HardKill_*` | `Gannet.Core`, `Gannet.Persistence` | Pause/Resume button or relaunch after kill | `REQ-SEC-009` | Crash-Kill + ETag-Change Integration | Hard `Process.Kill()` mid-download resumes cleanly with zero lost checkpoints; ETag mismatch blocks silent corruption and prompts Restart. |
| **FTP / FTPS Support** | `PARTIAL` — `FtpProtocol.cs:42-70` + `FtpDownloadTests.*`; FTPS deferred | `Gannet.Core` | Add URL (`ftp://` / `ftps://`) | `REQ-ENG-001`, `REQ-SEC-001` | Local FTP Fixture Integration | Downloads in passive mode; resumes via `REST` when supported; shows unencrypted warning on plaintext FTP. |
| **Bandwidth Limit & Quotas** | `IMPLEMENTED` — `RateLimiter.cs:7-62` + `RateLimiterTests.*`, `QuotaResumePolicyTests.*` | `Gannet.Core` (`BandwidthLimiter`) | Progress View / Settings / Status Bar | `REQ-SEC-015` | Rate-Accuracy Unit + Integration | Enforces global & per-download speed limit within `+-10%` over 10s window; pauses cleanly upon reaching quota. |
| **Categories & Auto-Sort** | `IMPLEMENTED` — `CategoryTaxonomy.cs`, `DownloadOrganizer.cs:302-347` + `DownloadOrganizerTests.*` | `Gannet.App`, `Gannet.Persistence` | Download Info / Categories Manager | `REQ-SEC-009` | Unit + UI Automation | Auto-maps extensions to category folders; handles filename collisions per policy without silent overwrite. |
| **Queues & Scheduler** | `IMPLEMENTED` — `QueueService.cs`, `QueueScheduler.cs`, `SchedulerDialog.xaml` + `Task077QueueTests.*`, TASK 0.82 evidence | `Gannet.App` (`QueueManager`, `Scheduler`) | Queues View / Scheduler Dialog | Power action 60s countdown guard | Unit (clock-injected) + Integration | Enforces `max_concurrent`, exact ordering, start/stop windows, missed-schedule wake notice, and cancellable 60s power countdown. |
| **Browser Extension & Native Host** | `PARTIAL` — MV3 v0.5.11 + `CaptureRuleSetTests.*`; no pipe DACL, no 1500 ms SLA, host frame cap 1 MiB (not 256 KiB) | `Gannet.Extension`, `Gannet.NativeHost`, `Gannet.App` | Click link in Chrome/Edge/Firefox | `REQ-SEC-005`, `006`, `007` | Chromium/Firefox E2E + IPC Security | Captures eligible download in `<1500 ms`; falls back to browser on host down/Alt key; rejects non-allowlisted origins and >256 KiB frames. |
| **Video Capture (Non-DRM)** | `IMPLEMENTED` — `DashDownloader.cs:470-488`, `HlsPlaylist.cs:141-202` + `Prepare_Rejects_All_Drm_Videos`, `SAMPLE_AES_Is_Rejected_As_Drm` | `Gannet.Extension`, `Gannet.App`, `Gannet.Core` | Extension badge → Video Picker | `REQ-NONG-001`, `REQ-SEC-004` | Local HLS/DASH Fixture E2E | Detects MP4/HLS/DASH streams, displays qualities, downloads playable output, and cleanly reports DRM streams as unsupported. |
| **Site Grabber** | `PARTIAL` — `GrabberCrawler.cs` + `GrabberCrawlerTests.RobotsTxt_*`; SSRF loopback/link-local block absent | `Gannet.App`, `Gannet.Core` | Site Grabber 3-Step Wizard | `REQ-SEC-003` (SSRF block), `015` | Mock Multi-Page Site Integration | Respects domain lock, max depth, max file count, rate cap (`<=4 req/s`), and blocks SSRF redirects to loopback/link-local IPs. |
| **Proxy & Credential Vault** | `PARTIAL` — `DownloadManager.cs:347-385`, `SecretProtector.cs`; `downloads.json`/`cookie-cache.json` persist secrets in clear | `Gannet.Security`, `Gannet.Core` | Settings → Proxy & Logins | `REQ-SEC-002`, `008`, `011` | Local Proxy Integration + Disk Audit | Supports System/HTTP/SOCKS5 proxies; zero plaintext passwords in SQLite/JSON/logs; strips creds on cross-origin redirect. |
| **Error Recovery & Diagnostics** | `PARTIAL` — `JournalRedactor.cs` + redaction tests; all 15 `ERR_*` codes and Recovery Panel absent | `Gannet.App`, `Gannet.Diagnostics` | Failed Download Panel / Diagnostics | `REQ-SEC-011` | Failure Injection (15 scenarios) | All 15 failure scenarios produce plain-English guidance, zero silent failures, and zero leaked secrets in exported diagnostic zip. |
| **Installer & Signed Updater** | `PARTIAL` — custom C# installer + `InstallerLockedFileTests` 4/4; `UpdateChecker.cs` has no signature/digest verification | `Gannet.Setup`, `Gannet.Updater` | First Install / Settings → Updates | `REQ-SEC-012`, `014` | Install/Upgrade/Rollback VM Suite | Per-user install without UAC; rejects tampered/downgraded update; preserves downloads across upgrade & rollback. |
| **Zero-Confusion UI & A11y** | `PARTIAL` — 18 screens mapped in `src/Gannet.Shell/**` + `verify-downloads-ui.ps1`; terminology drift, no DPI v2/High Contrast/RTL | `Gannet.UI` | All 18 Screens | BiDi spoofing defense, safe Open Folder default | FlaUI Automation + Screen Reader + DPI | 100% keyboard operable across all 18 screens; clean layout at 100%–300% DPI; Dark/Light/High Contrast pass. |

---

## 19. Architecture Decision Records (ADRs)

> **Phase 0 amendment notice (2026-11-24):** ADR-002 (SQLite WAL as primary store) and ADR-003 (ACL-hardened Named Pipe) were **provisional** and do not match the repository — actual persistence is JSON-primary with SQLite as an event journal, and the capture pipe has no DACL. ADR-001 (WPF/.NET 8), ADR-004 (direct-offset staging), ADR-005 (DPAPI), ADR-006 (MV3 + host) and ADR-008 (out-of-process ffmpeg) are **CONFIRMED** in substance, with naming/scope adjustments. ADR-007 (signed manifest) is **PLANNED** — no signature verification exists. Per `REQ-ARCH-001`, preserve working code: adopt only the missing security/durability controls, do not rewrite the stack. See `docs/PHASE-0-AUDIT-REPORT.md` §7.

### ADR-001: Desktop UI & Runtime Stack (`[ASSUMPTION-001]`, `[ASSUMPTION-002]`)
1. **Problem:** Gannet needs a fast, native-feeling Windows desktop UI with low idle RAM, strong accessibility/DPI support, and decoupled high-throughput networking.
2. **Requirements:** `< 60 MiB` idle RAM, `< 800 ms` startup, native Windows theming/High Contrast, Per-Monitor DPI v2, first-class .NET/Windows API interop, no bloated browser runtime.
3. **Alternatives Compared:**
   * *Option A: .NET 8 + WPF or WinUI 3 (Recommended — defer exact UI toolkit choice to existing repo in Phase 0).*
   * *Option B: Electron / WebView2 (TypeScript).*
   * *Option C: C++ / Qt or Rust / egui.*
4. **Pros & Cons:**
   * *Option A:* Native Windows look/a11y, low memory, memory-safe managed core, mature `SocketsHttpHandler`, fast UI iteration. WinUI 3 has heavier packaging than WPF, whereas WPF is battle-tested and lightweight.
   * *Option B:* Easy web styling, but `150–300 MiB` idle RAM, slower cold start, Chromium patching burden.
   * *Option C:* Maximum performance, but high engineering/maintenance cost for 18 complex accessible Windows dialogs and memory-safety risks in C++.
5. **Maintenance Cost:** Low for Option A; Medium-High for Option B (Chromium security updates); High for Option C.
6. **Performance & Security:** Option A achieves memory safety, native DPAPI/Named Pipe/MOTW access, and easily saturates multi-gigabit links.
7. **Recommendation:** **Use .NET 8 / C# with strict MVVM and decoupled `Gannet.Core`** (retaining whichever of WPF/WinUI 3 already exists in the repository; defaulting to WPF + Fluent styling or WinUI 3 if greenfield).
8. **Why Best Fit:** Best balance of native Windows ergonomics, accessibility, security, low footprint, and long-term OSS contributor accessibility.

### ADR-002: Local Persistence via SQLite WAL + Atomic JSON (`[ASSUMPTION-003]`)
1. **Problem:** Download state mutates frequently (segment checkpoints every 2s across concurrent transfers) and must survive crashes and power loss without corrupting history or settings.
2. **Requirements:** ACID durability, fast indexed filtering across 10,000+ rows, human-inspectable settings, zero external database daemon.
3. **Alternatives Compared:**
   * *Option A: SQLite 3 (WAL mode) for operational data + atomic `settings.json` for preferences.*
   * *Option B: JSON/XML flat files for everything.*
   * *Option C: Embedded NoSQL (LiteDB).*
4. **Pros & Cons:**
   * *Option A:* Industry-standard crash safety, concurrent reader/writer support in WAL mode, zero-dependency single file, clean SQL migrations.
   * *Option B:* Rewriting multi-megabyte JSON every 2 seconds causes severe write amplification and corruption risk on crash.
   * *Option C:* Smaller ecosystem and weaker historical crash-recovery track record than SQLite.
5. **Maintenance Cost:** Very low (SQLite is ubiquitous and stable for decades).
6. **Performance & Security:** Sub-millisecond WAL commits; easy `PRAGMA quick_check`; strictly excludes plaintext secrets (delegated to ADR-005).
7. **Recommendation:** **SQLite WAL for downloads/segments/queues/categories + atomic `settings.json` for user settings** (preserve existing SQLite schema if Phase 0 confirms SQLite is already in use).
8. **Why Best Fit:** Directly solves crash consistency and 10,000-row scalability with minimal complexity.

### ADR-003: Local IPC via ACL-Hardened Windows Named Pipes (`[ASSUMPTION-004]`)
1. **Problem:** `Gannet.NativeHost.exe` (spawned by browsers) must pass download requests and ephemeral cookies to the running `Gannet.exe` process securely and with minimal latency.
2. **Requirements:** Sub-10 ms local delivery, immune to browser cross-origin/DNS-rebinding attacks, strictly restricted to the current Windows user, no firewall prompts.
3. **Alternatives Compared:**
   * *Option A: Windows Named Pipe (`\\.\pipe\Gannet.Ipc.<UserSID>`) with current-user DACL and `PIPE_REJECT_REMOTE_CLIENTS`.*
   * *Option B: Localhost HTTP server (`127.0.0.1:<port>`).*
   * *Option C: Windows `WM_COPYDATA` window messages.*
4. **Pros & Cons:**
   * *Option A:* Kernel-enforced identity ACLs, immune to browser fetch/DNS-rebinding, zero TCP port conflicts, bidirectional structured framing.
   * *Option B:* Exposed to every local user and vulnerable to browser DNS-rebinding/CSRF unless layered with rotating auth tokens; risks port collisions and Windows Firewall alerts.
   * *Option C:* Fragile across UIPI/session boundaries, poor async ergonomics, hard to test headlessly.
5. **Maintenance Cost:** Low; native .NET `NamedPipeServerStream` / `PipeSecurity`.
6. **Performance & Security:** Highest local security posture and sub-millisecond kernel IPC throughput.
7. **Recommendation:** **ACL-hardened per-user Windows Named Pipe with length-prefixed JSON v1 framing.**
8. **Why Best Fit:** Eliminates an entire class of localhost-daemon CVEs common in desktop utilities.

### ADR-004: Direct Offset Staging (`.rdmpart`) with Dynamic Work-Stealing
1. **Problem:** Traditional download managers write separate `.part0`..`.part7` files and concatenate them at 99%, causing long UI freezes and requiring 2× free disk space on large files.
2. **Requirements:** Instantaneous completion on multi-gigabyte files, safe pause/resume, high speed even when one connection slows down.
3. **Alternatives Compared:**
   * *Option A: Single `.rdmpart` file with direct byte-offset writes (`RandomAccess.WriteAsync`) + SQLite segment map + dynamic work-stealing.*
   * *Option B: Separate per-segment temporary files merged at completion.*
4. **Pros & Cons:**
   * *Option A:* Zero merge delay, 1× disk space usage, clean atomic rename at 100%, resilient dynamic re-splitting. Requires disciplined offset locking and checkpoint ordering.
   * *Option B:* Simpler initial writes, but terrible UX on 20 GiB files (minute-long "Combining parts..." freeze and 40 GiB disk requirement).
5. **Maintenance Cost:** Low-Medium (well-isolated inside `Gannet.Core`).
6. **Performance & Security:** Eliminates massive redundant disk I/O; atomic rename guarantees partial bytes are never mistaken for a finished file.
7. **Recommendation:** **Single `.rdmpart` staging file with direct offset writes and dynamic work-stealing.**
8. **Why Best Fit:** Directly elevates both engineering throughput and Zero-Confusion UX (no confusing stall at 99%).

> **WP-2.1 reconciliation (Loop 5, 2026-11-24):** CONFIRMED AND IMPLEMENTED in `src/Gannet.Core/Engine/PartFileWriter.cs` (single `.rdmpart`, `RandomAccess.WriteAsync` 64-bit offsets, System32-pinned `FSCTL_SET_SPARSE`, post-write journal ordering) and `src/Gannet.Core/Engine/SegmentScheduler.cs` (lock-protected dynamic midpoint work-stealing with exclusive claims). `src/Gannet.Core/Engine/IntegrityVerifier.cs` performs coverage + hash + MOTW-before-atomic-rename. Tests: `src/Gannet.Core.Tests/Engine/{PartFileWriterAndLargeFileTests,SegmentSchedulerTests,IntegrityVerifierAndFinalizerTests}.cs` including 5 GiB and 100 GiB sparse-offset readback and zero-gap/zero-overlap assertions.

### ADR-005: Secret Storage via Windows DPAPI / Credential Manager (`[ASSUMPTION-005]`)
1. **Problem:** Users need Gannet to remember proxy credentials and authenticated site logins without exposing plaintext secrets on disk or inventing fragile master-password UX.
2. **Requirements:** Zero plaintext secrets in files, seamless Windows user experience, OS-backed key protection.
3. **Alternatives Compared:**
   * *Option A: Windows Credential Manager (`CredWrite`/`CredRead`) or DPAPI (`CurrentUser`).*
   * *Option B: Custom AES-GCM encryption with hardcoded/derived key.*
   * *Option C: Master password prompt on every app launch.*
4. **Pros & Cons:**
   * *Option A:* OS-managed encryption tied to Windows user logon; zero extra user friction; standard Windows security model.
   * *Option B:* Security theater—a hardcoded key in open-source code offers zero protection.
   * *Option C:* High friction for a background download manager that launches at startup.
5. **Maintenance Cost:** Very low.
6. **Performance & Security:** Strong at-rest protection against offline disk theft and cross-user reads without custom crypto bugs.
7. **Recommendation:** **Windows Credential Manager (with DPAPI fallback if credential size exceeds Credential Manager limits), storing only opaque `credential_ref` keys in SQLite.**
8. **Why Best Fit:** Zero-confusion UX paired with Windows-native security.

### ADR-006: Browser Integration via Manifest V3 + Ephemeral Native Messaging Host (`[ASSUMPTION-006]`)
1. **Problem:** Capturing browser downloads reliably across Chrome, Edge, and Firefox without fragile DLL injection/LSP hooks (which break browsers and trigger antivirus alerts).
2. **Requirements:** Clean-room, store-compliant, zero OS kernel/network hooks, sub-1500 ms fallback.
3. **Alternatives Compared:**
   * *Option A: Standard WebExtension (Manifest V3) + Native Messaging Host.*
   * *Option B: LSP / WinDivert / Browser DLL injection.*
4. **Pros & Cons:**
   * *Option A:* Officially supported by all browsers, sandboxed, clean uninstall, zero antivirus false positives.
   * *Option B:* Extremely brittle, severe security risk, breaks HTTPS/sandboxed browsers, triggers AV quarantine.
5. **Maintenance Cost:** Low-Medium (standard WebExtension APIs).
6. **Performance & Security:** Strong explicit permission boundaries and origin allowlisting.
7. **Recommendation:** **Manifest V3 Extension + lightweight `Gannet.NativeHost.exe` bridge.**
8. **Why Best Fit:** Secure, clean, maintainable, and trustworthy.

### ADR-007: Privacy-Preserving Signed Update Mechanism
1. **Problem:** Users need timely security and bug fixes without telemetry, update daemons, or supply-chain compromise risk.
2. **Requirements:** Zero telemetry/UUIDs, verifiable authenticity, non-disruptive UX, rollback safety.
3. **Alternatives Compared:**
   * *Option A: Static HTTPS `release-manifest.json` + pinned Ed25519 signature + SHA-256 + Windows Authenticode check.*
   * *Option B: Third-party SaaS auto-updater SDK with analytics.*
   * *Option C: Manual website check only.*
4. **Pros & Cons:**
   * *Option A:* Zero telemetry, hostable on static GitHub Releases/CDN, cryptographically strong even if CDN is breached.
   * *Option B:* Violates zero-telemetry & zero-external-service principles.
   * *Option C:* Leaves users on vulnerable versions indefinitely.
5. **Maintenance Cost:** Low (automated in CI release pipeline).
6. **Performance & Security:** Dual-signature defense against CDN tampering and downgrade attacks.
7. **Recommendation:** **Static signed release manifest with Ed25519 + SHA-256 + Authenticode verification, manual by default or opt-in weekly check.**
8. **Why Best Fit:** Upheld privacy promise with production-grade update security.

### ADR-008: Media Muxing & Site Grabber Boundaries
1. **Problem:** Modern HLS/DASH video streams frequently separate audio and video tracks, and Site Grabber crawls untrusted HTML—both can introduce heavy native dependencies or security bugs if poorly bounded.
2. **Requirements:** Safe parsing, minimal attack surface, zero DRM circumvention, bounded resource usage.
3. **Alternatives Compared:**
   * *Option A: Pure managed HLS/DASH/HTML parsers inside `Gannet.Core` with strict memory/depth caps, delegating optional audio+video container remuxing to a verified, hash-pinned out-of-process `ffmpeg` invocation (run with restricted arguments and no shell execution) only when separate tracks require muxing.*
   * *Option B: In-process C/C++ libavcodec P/Invoke bindings.*
4. **Pros & Cons:**
   * *Option A:* Process-isolated muxing prevents media-parser memory corruption from crashing or compromising `Gannet.exe`; zero GPL/LGPL linkage confusion when invoked cleanly as a separate process with proper license attribution.
   * *Option B:* Memory-corruption bug in media parser directly compromises the main process with access to IPC and DPAPI vault.
5. **Maintenance Cost:** Low.
6. **Performance & Security:** Process isolation dramatically reduces blast radius from malicious media containers.
7. **Recommendation:** **Managed bounded parsers + out-of-process hash-verified remuxer (no shell, explicit argument array, timeout-capped).**
8. **Why Best Fit:** Keeps Gannet's core process memory-safe and resilient.

---

## 20. Implementation Gaps

Because `BLK-001` prevented direct repository inspection, the implementation gaps are categorized into **Mandatory Phase 0 Audit Gaps** and **Expected Engineering/UX/Security Verification Areas**:

1. **`GAP-001` CLOSED (2026-11-24):** all `FEAT-001`…`FEAT-020` and all 14 rows in §18.2 were classified with file/symbol/test evidence. No status remains unresolved. Evidence: `docs/PHASE-0-AUDIT-REPORT.md` §2–§6.
2. **`GAP-002` CLOSED (2026-11-24):** all eight assumption tags resolved in §5.1 — 1 `CONFIRMED`, 6 `MODIFIED`, 1 (`ASSUMPTION-004`) `MODIFIED` with a Critical security gap. Working WPF/.NET 8 stack and custom C# installer are preserved; no code was rewritten.
3. **`GAP-003` CLOSED (2026-11-24):** audit complete. No `ServerCertificateCustomValidationCallback` found (good), but `Zone.Identifier` MOTW is absent, pipe has no DACL, and `downloads.json`/`cookie-cache.json` persist secrets in clear. Logging redaction is present and tested. Full prioritized list in `docs/PHASE-0-AUDIT-REPORT.md` §5.
4. **`GAP-004` CLOSED (2026-11-24):** crash-safe `DownloadJournal` (15 s flush, atomic `File.Replace`) + direct offset writes into the **final target file** are confirmed (`SegmentedDownloader.cs:232,335-358`) and kill-resume proven by `M0ClosureTests`. `.rdmpart` does **not** exist; actual temp extension is `.part` in media paths only.
5. **`GAP-005` CLOSED (2026-11-24) — findings open:** all 18 screens were mapped to real files; 6/13 canonical terms are present, 7 absent, with banned synonyms ("Payload", "Tasks", "Batch", "Threads", "Reset", bare "Delete") in `local/en.json`. No six-question framework, Recovery Panel, onboarding wizard, or plain-English honest-status strings. See audit report §5.
6. **`GAP-006` CLOSED (2026-11-24):** unit/integration/crash-kill/smoke verified live (3,032 + 4 + JS). Browser E2E, UI automation suite, security fuzzing, performance benchmarks and the 15-scenario failure matrix are **missing** and are Phase 1+ work.

---

## 21. Prioritized Implementation Roadmap

| Phase | Milestone | Key Deliverables | Exit Gate Criteria |
| :--- | :--- | :--- | :--- |
| **Phase 0** | **Repository Audit & Reconciliation — COMPLETE 2026-11-24** | Inspected entire repo, FeatureForge records and tests; replaced every provisional status in §3.2 & §18.2; resolved all eight assumption tags. | ✅ 100% classified with Level 1/2 evidence; all 12 conflicts logged in audit report §6; evidence in `docs/PHASE-0-AUDIT-REPORT.md`. |
| **Phase 1** | **Security Foundation & Durable Persistence** | `Gannet.Security` (Path Guard, URL/Redirect Guard, DPAPI Vault, MOTW, Log Redactor), SQLite WAL schema & migrations, crash recovery routine. | All security unit/fuzz tests (`THR-001`–`008`) & crash-recovery DB tests pass. |
| **Phase 2** | **Core Download Engine Hardening** | State machine, HTTP/1.1/2 + HTTPS, dynamic work-stealing segmentation, direct `.rdmpart` staging, resume/ETag validation, token-bucket limiter, quotas, FTP. | Mock HTTP/FTP integration suite + 4 GiB sparse test + `Process.Kill()` recovery tests pass. |
| **Phase 3** | **Zero-Confusion Core UI (Screens 1–9, 15–16, 18)** | Onboarding, Main Window (virtualized), Add URL, Download Info, Progress, Pause/Resume, Completion, Failed Recovery, Categories, Settings, Proxy/Logins, Diagnostics. | All core UI automation tests, keyboard nav, DPI (100%–300%), and Dark/High-Contrast checks pass. |
| **Phase 4** | **Queues & Scheduler (Screens 10–11)** | Queue execution engine, priority ordering, Scheduler windows, missed-schedule wake notice, periodic sync, 60s cancellable power countdown. | Deterministic clock-injected scheduler tests & restart recovery tests pass. |
| **Phase 5** | **Browser Integration, Video Capture & Site Grabber (Screens 12–14)** | MV3 extension (Chromium + Firefox), `Gannet.NativeHost.exe`, ACL Named Pipe IPC, 1500 ms browser fallback, non-DRM Video Capture, bounded Site Grabber. | Chromium/Firefox E2E tests, IPC ACL denial test, SSRF block test pass. |
| **Phase 6** | **Packaging, Signed Updater, I18N & Release Hardening (Screen 17)** | Per-user installer/uninstaller, rollback verification, Ed25519 + Authenticode updater, localization readiness, performance benchmarks, full security review. | All Section 18.2 acceptance criteria & Section 23 Verification Checklist signed off. |

---

## 22. Unresolved Questions and Risks

| ID | Category | Unresolved Question / Risk | Impact | Recommended Resolution Path |
| :--- | :--- | :--- | :--- | :--- |
| `BLK-001` | **CLOSED 2026-11-24** | Repo fully accessible during Phase 0; build + 3,036 tests executed. | Resolved — no blocker remains. | See `docs/PHASE-0-AUDIT-REPORT.md`. | |
| `RISK-001` | **Security / Trust — CONFIRMED 2026-11-24** | `dist/SetupGannet.exe` is unsigned; no Authenticode verification in code. | SmartScreen "Unknown Publisher" warning on first install. | Evaluate free/low-cost OSS code-signing (e.g. SignPath Foundation) + reproducible build hashes; Phase 6. | |
| `RISK-002` | **Security / Ops** | Private key governance for the pinned Ed25519 update manifest signing key. | Compromise of update signing key threatens all users. | Store Ed25519 private key offline / hardware HSM (YubiKey) with documented key-rotation procedure before v1.0. |
| `RISK-003` | **Browser Ecosystem** | Chrome Web Store, Edge Add-ons, and Firefox AMO review policies and timelines for `downloads` / `webRequest` / `nativeMessaging` permissions. | Delayed extension releases or rejection if permissions appear overly broad. | Strictly minimize required manifest permissions (`REQ-BRW-001`) and publish clear privacy policy proving zero telemetry. |
| `RISK-004` | **Media / Scope** | Modern streaming platforms increasingly adopt encrypted/DRM streams (Widevine/PlayReady) or short-lived obfuscated tokens. | User expectations around Video Capture may exceed what clean non-DRM capture can legally/technically support. | Communicate DRM/protected stream limits transparently in UI (`REQ-UX-113`); never attempt DRM bypass (`REQ-NONG-001`). |
| `RISK-005` | **OS / Antivirus** | Download managers that spawn Native Messaging hosts and write executable downloads frequently trigger heuristic antivirus false positives. | False quarantine disrupts users and erodes trust. | Avoid DLL injection/hooks (ADR-006), sign binaries (RISK-001), submit releases to Microsoft Defender Security Intelligence portal. |
| `RISK-006` | **Filesystems** | Users saving files to `FAT32`/`exFAT` USB drives cannot store files >4 GiB (`FAT32`) or NTFS `Zone.Identifier` ADS. | Unexpected write failure or missing MOTW on removable drives. | Pre-check filesystem type before starting >4 GiB downloads and show plain warning; gracefully skip ADS on non-NTFS volumes while logging info. |
| `ASSUMP-REG` | **RESOLVED 2026-11-24** | Real engine is **hybrid**: managed `SegmentedDownloader` + `FileRangeSource` (HTTP/HTTPS/FTP) **plus** bundled `aria2c.exe` over loopback JSON-RPC for BitTorrent/magnet, `ffmpeg.exe` for remux, `yt-dlp.exe` for extraction. | Blueprint REQ-NONG-002 is directly contradicted; torrent is load-bearing shipping functionality. | Preserve the working hybrid engine; revise non-goal to "no in-process BitTorrent implementation" and keep the external-process isolation boundary. | |

---

## 23. Final Architecture Verification Checklist (Principal Engineer Quality Gate)

Before any production release—and immediately following Phase 0 reconciliation—verify every gate below:

* [ ] **Evidence Integrity:** Zero features marked `IMPLEMENTED` without Level 1 (code/runtime) or Level 2 (test) verification; zero fabricated benchmarks or security claims.
* [ ] **Non-Negotiable Principles:** Confirmed 100% free, zero license checks, zero telemetry, zero outbound phone-home traffic (verified via Wireshark/Fiddler capture during idle + active runs), and clean-room independence from IDM.
* [ ] **Component Ownership:** Every state mutation flows through `IDownloadOrchestrator`; `Gannet.Core` has zero UI dependency; `Gannet.Persistence` is sole SQLite/settings writer.
* [ ] **Concurrency & Race Conditions:** State transitions use transactional optimistic checks; dynamic segment splitting holds deterministic range locks; UI receives throttled immutable snapshots.
* [ ] **Data Consistency:** `Process.Kill()` mid-download, mid-checkpoint, and mid-rename verified with zero DB corruption and clean resume; `settings.json` uses atomic replace.
* [ ] **Security Controls Verified:** Strict TLS, cross-origin header stripping, SSRF block in Grabber, path traversal & NTFS reparse-point block, BiDi filename stripping, `Zone.Identifier` MOTW written, DPAPI/Credential Manager storage, Named Pipe current-user DACL, log redaction verified with zero leaked secrets.
* [ ] **Zero-Confusion UX Gate:** All 18 screens match Section 12 specifications; zero banned technical jargon in Tier 1 UI; `Open Folder` is default completion action; non-resumable pause warns once; every failure maps to a plain-English explanation and concrete recovery button.
* [ ] **Browser Fallback SLA:** Stopping `Gannet.exe` or killing `Gannet.NativeHost.exe` triggers automatic native browser fallback within `1500 ms` with zero swallowed downloads.
* [ ] **Accessibility & Polish:** 100% keyboard operable, Narrator/NVDA verified, 100%–300% DPI crisp, Dark/Light/High Contrast verified, pseudolocalization passed.
* [ ] **Installer & Rollback:** Per-user install succeeds without UAC; interrupted upgrade rolls back cleanly; uninstall never deletes user's downloaded files.