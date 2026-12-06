# Full-Solution Merge Audit (WP-MERGE-AUDIT, Loop 22)

Date: 2026-11-26. Scope: **strictly read-only** on all source/config/manifest files. The only write in this loop is this document. Phase 7 Final Soak was **not** executed.

## 1. Qoder Working-Tree Freshness

| Area | Changed/untracked paths |
|---|---|
| `src/Gannet.Shell/` | 141 |
| `extension/` | 9 |
| `extension-firefox/` | 6 |
| `src/Gannet.Installer/` | 5 |
| `src/Gannet.Host/` | 1 |
| `src/Gannet.Installer.Tests/` | 1 |
| `packaging/` | 1 |
| **Total Qoder-owned** | **164** (unchanged across Loops 19–22) |

Newest `LastWriteTimeUtc` across those 164 paths: **2026-11-25 17:52:42 Z** (`extension-firefox/README.md`, `extension-firefox/manifest.json`). No Qoder write observed during Loops 19–22; footprint is static. Most recent Qoder source writes: `extension/stream-bridge.test.mjs` 17:52:18 Z, `extension-firefox/takeover.js` 17:52:14 Z, `src/Gannet.Shell/DownloadManager.cs` 17:52:10 Z. Verdict: Qoder appears **idle/finished**, not actively editing.

## 2. Full-Solution Build, Tests & SCA (live)

| Check | Result |
|---|---|
| `dotnet build Gannet.sln -c Release` | **Build succeeded — 0 warnings, 0 errors** (all 7 projects) |
| `dotnet test src/Gannet.Installer.Tests/Gannet.Installer.Tests.csproj -c Release` | **4 / 4 passed**, 0 failed, 0 skipped |
| `node --test extension/*.test.mjs extension-firefox/*.test.mjs` | **5 / 5 passed**, 0 failed (Node `C:\nvm4w\nodejs\node.exe`) |
| `dotnet test src/Gannet.Core.Tests/... -c Release` (Loop 21) | 3416 total / 3414 passed / 0 failed / 2 gated FinalSoak skips |

Solution-wide SCA (`dotnet list Gannet.sln package --vulnerable --include-transitive`):

| Project | Critical | High | Detail |
|---|---|---|---|
| Gannet.Core / Core.Tests / Harness / Shell / Host / Installer | 0 | 0 | "no vulnerable packages" |
| **Gannet.Installer.Tests** | 0 | **2** | `System.Net.Http 4.3.0` GHSA-7jgj-8wvc-jh57; `System.Text.RegularExpressions 4.3.0` GHSA-cmhx-cq75-c4mj |

No project declares `<EnableWindowsTargeting>`. Installer.Tests still carries the same old test-SDK dependency graph Core.Tests had before Loop 20; the same two pinned-package fix applies there. No root `Directory.Packages.props` exists.

## 3. Core-to-Shell Wiring Matrix (15 subsystems)

| # | Hardened Core subsystem | Shell evidence | Status |
|---|---|---|---|
| 1 | Persistence (`RecoveryCoordinator`, `AtomicJsonStore`) | `App.xaml.cs:22,24,1514,1517` instantiates store + coordinator + migrator + journal; `OnSessionEnding` calls `MarkCleanShutdownAsync` (`:1545`) | **WIRED** |
| 2 | Security (`ICredentialVault`, `IEphemeralSessionHeaderStore`) | `ShellCoreServices` composition root owns `CredentialVault` + `EphemeralSessionHeaderStore`; `ShellCredentialStore` stores proxy/site secrets only in the vault; `LegacySecretMigrator` path scrubs old plaintext; `CaptureService` routes capture cookies through `BrowserHeaderSanitizerAndHandoff` into RAM when the composition root is active; `ShutdownAsync` purges all RAM headers | **WIRED / DONE** (WP-M3a, DEBT-1.2-SHELL closed) |
| 3 | Engine (`HybridDownloadRouter`) | `ShellCoreServices.Router` composes `HybridDownloadRouter` with `FtpBackendAdapter`, `PartFileWriter`, `IntegrityVerifier`, `MotwWriter`, `UrlGuard`, `RedirectPolicy`, `RedirectExecutor`, rate/quota/throttle gates; `ShellExecutionBridge.ExecuteHardenedTransferAsync` dispatches through it | **WIRED / DONE** (WP-M3b) |
| 4 | Networking (`FtpBackendAdapter`, `ProxyFactory`, SOCKS5h, limiter) | `ShellCoreServices.Proxies` (all 6 `ProxyMode`s incl. SOCKS5h remote DNS via `ConnectCallback`), `Authentication`, `Bandwidth`, `Quota`, `Throttle`, `FtpBackendAdapter` with unencrypted warning gate | **WIRED / DONE** (WP-M3b) |
| 5 | Errors (`ErrorCatalog`) | `ShellErrorPresenter` classifies all canonical codes and resolves localized plain-English title/message/action; used by `ShellExecutionBridge.Failure` | **WIRED / DONE** (WP-M3a) |
| 6 | Queues (`QueueManager`, 60 s post-action) | `ShellCoreServices.Queues` = `QueueManager` + `JsonQueueRepository` + `HybridRouterQueueExecutor` + `GlobalConcurrencyGovernor`; `ShellExecutionBridge` exposes CRUD/reorder/priority/caps; `PowerActionGuard.AttachToQueueManager` overlays the 60 s countdown | **WIRED / DONE** (WP-M3b) |
| 7 | Scheduling (hardened `Gannet.Core.Schedules.ScheduleEngine`, `PowerActionGuard`) | `ShellCoreServices.Schedules` uses the hardened `Gannet.Core.Schedules.ScheduleEngine` (background loop started/stopped with the root) + `PowerActionGuard` with injectable `ISystemPowerExecutor`; `MainWindow` `WM_POWERBROADCAST` wake hook calls `NotifySystemResumedAsync` | **WIRED / DONE** (WP-M3b) |
| 8 | MediaCapture (`MediaCaptureCoordinator`, DRM UI) | `ShellCoreServices.Media` + `FfmpegVerifier` ready for the WP-M4 Video Capture UI | **WIRED / DONE** (WP-M3b) |
| 9 | SiteGrabber (`SiteGrabberEngine`) | `ShellCoreServices.Grabber` + `ShellExecutionBridge.DiscoverAsync` / `ExecutePlanAsync` with robots/scope/rate caps | **WIRED / DONE** (WP-M3b) |
| 10 | Updates (`UpdateClient`, "Remind Me Later") | `ShellCoreServices.Updates` = fail-closed `UpdateClient` (`UpdateVerifier` with empty pinned-key set until WP-M4 supplies production keys); `ShellExecutionBridge.CheckForUpdatesAsync` / `SnoozeUpdateAsync` wired | **WIRED / DONE** (WP-M3b service layer; UI in WP-M4) |
| 11 | Diagnostics (`DiagnosticsBundleExporter`, `SelfRepairService`) | `ShellCoreServices` owns `DiagnosticsHealthService`, `DiagnosticsBundleExporter`, `SelfRepairService`, `RedactedRollingFileLogger`, `LogRedactor` | **WIRED / DONE** (WP-M3a) |
| 12 | Categories (`CategoryMatcher`) | `ShellCoreServices.Categories` = hardened `CategoryMatcher` + `JsonCategoryRepository`; used by hardened transfer destination resolution | **WIRED / DONE** (WP-M3a) |
| 13 | AppConfiguration (`JsonSettingsService`) | `ShellCoreServices.Settings` = `JsonSettingsService` with clamped limits and atomic persistence via `ShellSettingsBridge` | **WIRED / DONE** (WP-M3a) |
| 14 | I18n (`LocalizationService`) | `ShellCoreServices.Localization` + `CultureFormattingService`; RTL applied in `PowerActionCountdownWindow` and Shell bridges | **WIRED / DONE** (WP-M3a/M3b) |
| 15 | BrowserBridge (native-messaging validator/framer) | `ShellCoreServices.HeaderSanitizer` = `BrowserHeaderSanitizerAndHandoff` → RAM-only origin-bound store; `CaptureService` always routes cookies through it (no plaintext cache fallback) | **WIRED / DONE** (WP-M3a/M3b, DEBT-1.2-SHELL closed) |

Counts: **15 WIRED**, **0 LEGACY-ONLY**, **0 UNWIRED**. All 15 hardened Core subsystems are consumed by the Shell composition root. `Gannet.Shell.Tests` now has 20/20 tests across `ShellCoreWiringPart1Tests` and `ShellCoreWiringPart2Tests`.

## 4. 18-Screen UX Compliance (`REQ-UX-101`–`118`)

WP-M4 (Loop 27) closed the two previously missing screens and added the safety/A11y layer. `VideoCaptureDialog`, `UpdateDialog` and the safe-completion guard are live WPF screens backed by hardened Core services; the remaining screens keep their prior `PARTIAL` status because their legacy Shell-local implementations are preserved. **0 MISSING screens.**

| Req | Screen | Shell file | Status |
|---|---|---|---|
| UX-101 | First launch / onboarding | `WelcomeSheetDialog.xaml` | PARTIAL |
| UX-102 | Main application window | `MainWindow.xaml` | PARTIAL |
| UX-103 | Add URL | inline in `MainWindow.xaml.cs` / `AddBrowserDialog.xaml` | PARTIAL |
| UX-104 | Download information | `FileInfoDialog.xaml` | PARTIAL |
| UX-105 | Download progress | `DownloadProgressDialog.xaml` | PARTIAL |
| UX-106 | Pause/resume | `DownloadManager.cs` | PARTIAL |
| UX-107 | Completion | `DownloadCompleteDialog.xaml` + `Services/CompletionSafetyGuard.cs` | IMPLEMENTED (Open Folder default; executable confirmation) |
| UX-108 | Failed/recovery | `DoctorService.cs`, `Task077` legacy | PARTIAL |
| UX-109 | Categories | `CategoryTreeDialog.xaml` | PARTIAL |
| UX-110 | Queues | `QueueNameDialog.xaml`, `QueueService.cs` | PARTIAL |
| UX-111 | Scheduler + countdown | `SchedulerDialog.xaml`, `ShutdownCountdownDialog.xaml` (legacy engine) | PARTIAL |
| UX-112 | Browser integration | `BrowserIntegration.cs`, `AddBrowserDialog.xaml` | PARTIAL |
| UX-113 | Video capture | `Views/VideoCaptureDialog.xaml` + `.xaml.cs` | IMPLEMENTED (quality list, DRM refusal, MOTW download) |
| UX-114 | Site grabber wizard | `GrabberWizardDialog.xaml` | PARTIAL |
| UX-115 | Settings (8 tabs) | `SettingsDialog.xaml` (legacy settings) | PARTIAL |
| UX-116 | Proxy/auth | `ProxyProfilesDialog.xaml`, `SiteLoginsDialog.xaml` | PARTIAL |
| UX-117 | Updates + "Remind Me Later" | `Views/UpdateDialog.xaml` + `.xaml.cs` | IMPLEMENTED (opt-in off by default, signed check, 7-day snooze, tamper refusal) |
| UX-118 | Diagnostics | `DoctorService.cs`, `HealthHost.cs` | PARTIAL |

Counts: **3 IMPLEMENTED**, **15 PARTIAL**, **0 MISSING**. A11y layer: `Services/AccessibilityThemeCoordinator.cs` (High Contrast + Reduced Motion), `app.manifest` (`asInvoker` + `PerMonitorV2` + `true/pm`), primary XAML zero-jargon audit passing (`0` violations; `SettingsDialog.xaml` label changed from "Journal & partial files folder" to "Temporary files folder"), RTL `FlowDirection` + UIA names/live regions on both new dialogs.

## 5. Native Host, Extensions, Installer

| Item | Evidence | Status |
|---|---|---|
| Native host executable | `src/Gannet.Host/Program.cs` (in `Gannet.Host` project), hardened pipe + 1500 ms budget at `:662-674` | IMPLEMENTED |
| `src/Gannet.NativeHost` project | Does not exist (host lives in `Gannet.Host`) | N/A |
| `app.manifest` `asInvoker` | `src/Gannet.Shell/app.manifest:7` + `<ApplicationManifest>` at `Gannet.Shell.csproj:13` | **IMPLEMENTED** (DEBT-1.3-SHELL-MANIFEST closed) |
| Process hardening / session ending | `App.xaml.cs:38`, `:1483`, `:1545` | IMPLEMENTED |
| `extension/com.gannet.host.json` | `chrome-extension://EXTENSION_ID_HERE/` placeholder | **MISSING** — 1 Critical `HOST_ORIGINS_INVALID` |
| `extension/manifest.json`, `extension-firefox/manifest.json` | `cookies` + `tabs` in required `permissions` | **PARTIAL** — 4 `LEAST_PRIVILEGE_PERMISSION` warnings |
| Installer per-user / native host registration | `InstallerOps.cs:36-38,142-169,204-206,296-312` | IMPLEMENTED |
| Installer signature check / state backup / atomic rollback / health check | No `Signature`/`Backup`/`Rollback`/`HealthCheck` symbols in `InstallerOps.cs` | **MISSING** (WP-6.2 UI hardening) |
| `Gannet.Installer.Tests` | 4/4 pass but covers only basic ops | PARTIAL |

## 6. Prioritized Closure Queue (before Phase 7 unlock)

| WP | Gap | Owner |
|---|---|---|
| **WP-M1 — DONE (Loop 23)** | Fixed host-manifest placeholder → canonical `haeddpbbkachpmpefgcpcpifedljcicm` derived from the pinned extension key; added Firefox host manifest with exact `gannet-connector@example.com`; moved `cookies`/`tabs` to `optional_permissions` in both MV3 manifests; hardened `register-host.ps1` (`^[a-p]{32}$`, rejects wildcards/placeholders); guarded optional-permission call sites with zero storage persistence. Live validator: 0 Critical / 0 Warnings on all 4 manifests | OpenCode |
| **WP-M2 — DONE (Loop 23)** | Pinned `System.Net.Http 4.3.4` + `System.Text.RegularExpressions 4.3.1` in `Gannet.Installer.Tests.csproj`; solution-wide SCA now reports 0 Critical / 0 High across all 7 projects | OpenCode |
| **WP-M3a — DONE (Loop 25)** | Shell composition root (`ShellCoreServices`) wires vault/RAM headers, ErrorCatalog presenter, `JsonSettingsService`, `CategoryMatcher`, diagnostics/logger/self-repair, localization/culture formatting, and recovery banner; new `Gannet.Shell.Tests` project (10/10) registered in solution + CI | OpenCode |
| **WP-M3b — DONE (Loop 26)** | Execution backbone: `HybridDownloadRouter`, `FtpBackendAdapter`, `ProxyFactory`/SOCKS5h, `HierarchicalBandwidthLimiter`, `DownloadQuotaTracker`, `QueueManager`, hardened `ScheduleEngine` + 60 s cancellable `PowerActionGuard`, `MediaCaptureCoordinator`/`FfmpegVerifier`, `SiteGrabberEngine`, fail-closed `UpdateClient`; legacy plaintext `BrowserCookieStore` fallback retired; `WM_POWERBROADCAST` wake hook + `PowerActionCountdownWindow` (Cancel default/IsCancel, UIA, RTL) wired into `MainWindow`; 4 s graceful shutdown; Shell.Tests 20/20 | OpenCode |
| **WP-M4 — DONE (Loop 27)** | `Views/VideoCaptureDialog` (quality list, Widevine refusal, loopback MOTW download) + `Views/UpdateDialog` (opt-in off, Ed25519 signed check, 7-day snooze, tamper refusal) wired into `MainWindow`; `CompletionSafetyGuard` (Open Folder default + executable warning), `AccessibilityThemeCoordinator`, `app.manifest` PerMonitorV2, 18-screen zero-jargon audit (0 violations), `UxScreensAndA11yTests` 10/10 — Shell.Tests now 30/30 | OpenCode |
| **WP-M5 — DONE (Loop 24)** | Installed `TransactionalInstallerEngine` (§5.6 8-step pipeline) reusing Core `UpgradeTransactionManager`, `InstallHealthCheck`, Authenticode verifier, `SafeFileGuard` and `ExtensionAndHostManifestValidator`; added `IRunningAppCoordinator`/`IInstallerSystemIntegrator` seams, `app.manifest` (`asInvoker`), `ApplySafeDllSearchOrder()` at startup, Core ProjectReference, WPF wiring, and 13 transactional/security tests (17/17 Installer tests green) | OpenCode |
| **WP-M6 — DONE (Loop 28)** | Root-cause stabilization of all 4 load-sensitive tests (no skips/deletions/weakened assertions), `Gannet.Host/app.manifest` (`asInvoker`) wired + `ProcessHardening.ApplySafeDllSearchOrder()` at startup, 6 automated `ReleaseComplianceAuditTests` (zero telemetry / IDM branding / paywall / TLS bypass / tracked keys / WPF-in-Core / manifest findings), 3 consecutive green Core runs, Shell.Tests 36/36, Installer.Tests 17/17 ×2, node 7/7 ×2, SCA 0/0, PyYAML-valid CI | OpenCode |
| **WP-M7 — DONE (Loop 29)** | Dynamic `ConditionalSoakFactAttribute` gate; LIVE 10-min `WP-7.1` sustained soak (56,593 files, 93.84 MiB/s, 0 hash/MOTW/leak/secret defects, flat heap/handles, 1 TiB sparse verified) + `WP-7.2` (25 real `Process.Kill`, 2,500 fuzz, 0 gaps/bypasses) — 2/2 passed in 10.07 min; `scripts/run-phase7-overnight-soak.ps1` 0 parse errors; post-soak solution gate all green; `docs/RELEASE-SIGN-OFF.md` finalized | OpenCode |

## 7. Verdict

ALL Phase 0–6 Pre-Soak Criteria = **GREEN** after Loops 16–28: 15/15 hardened Core subsystems wired into Shell (WP-M3a/M3b), 0 MISSING UX screens (WP-M4), transactional Installer engine + 17/17 tests, manifest findings 0/0, solution SCA 0 Critical / 0 High across all 8 projects, 4 flaky tests stabilized at root cause, `Gannet.Host` least-privilege + safe DLL search order, and 6 automated release-compliance gates passing. Shell.Tests 36/36, Core.Tests 3,414/3,414 (2 gated skips), Installer.Tests 17/17, node 7/7. Phase 7 was unlocked in Loop 29 and the **LIVE 10-minute qualification soak PASSED** (`docs/artifacts/phase7-qualification-soak-report.json`); the unattended 12–24 h burn-in is **READY TO LAUNCH — PENDING** (`pwsh -File scripts/run-phase7-overnight-soak.ps1 -Hours 12`). Final sign-off: `docs/RELEASE-SIGN-OFF.md`.
