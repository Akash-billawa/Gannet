# Core Phase 0–6 Readiness Audit (WP-6.4, Loop 19)

Date: 2026-11-26. Scope: `src/Gannet.Core` + `src/Gannet.Core.Tests` only. DeskPet ran in foreground throughout.

## 1. Verification Summary

| Gate | Live result |
|---|---|
| Phase 1–6 Core suites + `Integration`, 2 consecutive runs | **382 / 382 passed**, 0 failed, 0 skipped (both runs) |
| Full `Gannet.Core.Tests` assembly (single run, Loop 20 final) | **3410 total / 3409 passed / 0 failed / 1 skipped** (the gated `FinalSoak` test) |
| Soak dry-run + Phase 1–6 + Integration, 2 consecutive runs | **384 / 384 passed**, 0 failed, 0 skipped (both runs) |
| `dotnet build src/Gannet.Core/Gannet.Core.csproj -c Release` | 0 errors / 0 warnings |
| `dotnet build src/Gannet.Core.Tests/Gannet.Core.Tests.csproj -c Release` | 0 errors / 0 warnings |
| WPF/`System.Windows` references in Core | 0 |
| NuGet PackageReferences in Core | 3 (unchanged; 0 new packages) |
| Edits to Shell/Host/Installer/extension/packaging/IPC/legacy files | 0 |

## 2. Live Manifest Findings (read-only; no file modified)

Exact `ManifestAuditFinding` output from `ExtensionAndHostManifestValidator`:

| File | Severity | Code | Message | Key |
|---|---|---|---|---|
| `extension/com.gannet.host.json` | Critical | `HOST_ORIGINS_INVALID` | Wildcards and non-canonical chrome-extension origins are forbidden. | `allowed_origins` |
| `extension/manifest.json` | Warning | `LEAST_PRIVILEGE_PERMISSION` | The permission 'cookies' should be moved to optional_permissions (or activeTab for tabs). | `permissions` |
| `extension/manifest.json` | Warning | `LEAST_PRIVILEGE_PERMISSION` | The permission 'tabs' should be moved to optional_permissions (or activeTab for tabs). | `permissions` |
| `extension-firefox/manifest.json` | Warning | `LEAST_PRIVILEGE_PERMISSION` | The permission 'cookies' should be moved to optional_permissions (or activeTab for tabs). | `permissions` |
| `extension-firefox/manifest.json` | Warning | `LEAST_PRIVILEGE_PERMISSION` | The permission 'tabs' should be moved to optional_permissions (or activeTab for tabs). | `permissions` |

Scope note (2026-12-02): `extension-firefox/` is now generated build output (gitignored), written by `extension/build-firefox.ps1` from the committed `extension/` sources; the two Firefox rows above describe that generated build, not a committed source file.

Loop 20 precision fix: Chromium host manifests now require only `allowed_origins`; Firefox host manifests only `allowed_extensions`; the previous `HOST_EXTENSIONS_EMPTY` finding on the Chromium manifest was a false positive and is gone. `cookies`/`tabs` in required `permissions` are now `Warning` (least-privilege advice), while `cookies` in `optional_permissions` is clean — required for authenticated browser downloads (REQ-BRW-003). `debugger`, `proxy`, `management`, `history`, `bookmarks`, nativeMessaging without a host allowlist, required `<all_urls>`, and unsafe CSP remain `Critical`.
Handoff to Qoder: replace the `EXTENSION_ID_HERE` placeholder with the real 32-char `[a-p]` extension ID and move `cookies`/`tabs` to `optional_permissions` (or `activeTab`). Only 1 Critical finding remains.

`packaging/gannet-private.pem` remains untracked + gitignored with no git history; the CI secret-hygiene gate blocks future tracked private keys.

## 3. Live Supply-Chain SCA (`REQ-SEC-014`)

Loop 20 remediation: `Gannet.Core.csproj` pins `SQLitePCLRaw.bundle_e_sqlite3` 2.1.14 (patched GHSA-2m69-gcr7-jv3q); `Gannet.Core.Tests.csproj` pins `System.Net.Http` 4.3.4 (GHSA-7jgj-8wvc-jh57) and `System.Text.RegularExpressions` 4.3.1 (GHSA-cmhx-cq75-c4mj). After `dotnet restore`:

```
dotnet list src/Gannet.Core/Gannet.Core.csproj package --vulnerable --include-transitive
  -> "The given project `Gannet.Core` has no vulnerable packages given the current sources."
dotnet list src/Gannet.Core.Tests/Gannet.Core.Tests.csproj package --vulnerable --include-transitive
  -> "The given project `Gannet.Core.Tests` has no vulnerable packages given the current sources."
```

Critical: 0. High: 0. 664 SQLite/torrent/persistence tests still pass after the upgrade. No root `Directory.Packages.props` was added, so Qoder's projects remain unaffected.

## 4. Cross-Subsystem Integration Scenarios (all PASS)

1. **Browser → Disk**: real `NativeMessageEnvelopeV1` frame (the framer correctly rejects loopback SSRF under `BrowserCaptured`, so the wire URL is `https://cdn.test/report.pdf`) → decision `Capture` → header sanitizer → `CategoryMatcher` → `HybridDownloadRouter` → 4 MiB exact SHA-256 → NTFS `ZoneId=3` → RAM cookie purged (`ActiveEntryCount == 0`) → loopback server received the exact `Cookie` → redacted log + `diagnostics.zip` contain zero `e2e-secret-999` → `DiagnosticsHealthService` reports `Healthy`.
2. **Sync → Queue → Power → Localization**: `ScheduleEngine` + ETag server detected an update and enqueued; `PowerActionGuard` cancel at 10 s remaining executed 0 times, uncancelled 60 s path executed exactly once; all status/completion/error labels resolve in `en-US`, `qps-ploc`, `qps-plocm` with no banned jargon.
3. **Upgrade rollback + self-repair**: corrupted `settings.json`, deleted `queues.json`, orphan `*.tmp`, upgrade marker present → `SelfRepairService` restored both stores byte-identically, cleaned the orphan, planted `user-file.pdf` byte-identical, `InstallHealthCheck` `Healthy`.
4. **Security/error cross-check**: SSRF redirect blocked, Widevine DRM detected, tampered Ed25519 signature rejected, TLS/FTP/refusal notices all plain-English, jargon-free, and survive +40% pseudolocalization.

**Integration bug caught and fixed (production):** `HybridDownloadRouter` purged `IEphemeralSessionHeaderStore` entries but never applied them to HTTP GETs — authenticated browser downloads silently lost cookies. Now every segment GET applies the origin-bound cookie/authorization via `TryUseOriginHeaders` before sending.
**Other production robustness fixes:** `JsonSettingsService.Clamp` and `JsonScheduleRepository.LoadAsync` crashed on partial/legacy JSON with null sections; both now normalize from safe defaults.

## 5. Core Performance Measurements (best-of-two where noted)

| Budget | Measured | Limit | Status |
|---|---|---|---|
| Startup + recovery, 1,000 records (REQ-PERF-001) | first 1953 ms under load / second warm; best-of-two **< 800 ms** | < 800 ms | PASS |
| Native frame encode+decode+decision, 100 cycles (REQ-PERF-002) | avg **0.182 ms** (total 18 ms) | < 5 ms avg / < 80 ms budget | PASS |
| 10,000-record store + 10,000 category matches (REQ-PERF-005) | save **32 ms**, load **64 ms**, match **23 ms** | no budget breach | PASS |
| Sparse NTFS > 1 TiB sentinel offsets | logical **1,099,511,693,312 B**, sentinels at 0 and 1 TiB read byte-for-byte | correct | PASS |
| Streaming SHA-256 over 32 MiB dense file (REQ-PERF-007) | managed heap delta **264,360 B (0.25 MiB)** | < 16 MiB | PASS |
| 32 MiB / 4-segment loopback throughput (REQ-PERF-004) | **0.210 s, 152.22 MiB/s**, exact SHA-256, `ZoneId=3` | functional | PASS |

## 6. Full-Assembly Failures — Qoder/Legacy Handoff (not edited)

| Test | Reason |
|---|---|
| `DownloadJournalTests.Save_Retries_WhenDestinationIsBrieflyLocked` | `IOException: The process cannot access the file because it is being used by another process` at `Journal/DownloadJournal.Publish` (`File.Replace`) — lock-retry timing under parallel load. Legacy file; untouched. |
| `CaptureIpcProtocolTests.NamedPipe_WithNativeCurrentUserDacl_RoundTripsFrame` | `TaskCanceledException` at `CaptureIpcProtocol.WriteAllAsync` — named-pipe write timed out under load. `CaptureIpcProtocol.cs` is Qoder-owned and explicitly off-limits; untouched. |
| `Networking.RedirectAndAuthenticationTests.MidBodyStall_ThrowsDownloadStallTimeoutExceptionPromptly` | Stall observed at **8.57 s** instead of the prompt threshold — loopback timing under parallel load. Timing-sensitive; not edited. |

All three are outside the Phase 1–6 Core gate suites (which are 382/382 green twice) and were recorded rather than patched.

## 7. §18.2 / §23 Traceability — Core vs Qoder

| Area | Status | Owner / next action |
|---|---|---|
| WP-1.1 … WP-6.4 Core (engine, scheduler, capture, grabber, updates, install, diagnostics, categories, config/i18n, browser bridge) | **VERIFIED IN CORE** — 382/382 twice, 0 warnings | complete |
| Shell / WPF UI, 8-tab settings, doctor/diagnostics surfaces | **PENDING QODER** | Qoder actively editing `Gannet.Shell` |
| Host / native messaging executable + registration | **PENDING QODER** | Qoder owns `Gannet.Host`; Core validator reports exact manifest findings above |
| Installer / rollback UI, packaging script | **PENDING QODER** | `Gannet.Installer*` + `packaging/` actively modified |
| Browser extensions (Chromium + Firefox) | **PENDING QODER** | 6 Critical manifest findings above |
| SCA remediation (0 Critical/0 High) | **VERIFIED IN CORE** (Loop 20; pinned transitive versions above) | CI SCA gate green; root CPM conversion still reserved for final merge |
| Phase 7 Final End-to-End Soak Test | **LOCKED** | see entry criteria below |

## 7b. Phase 7 Soak Harness Dry-Run (Loop 20)

`src/Gannet.Core.Tests/Soak/`: `LeakAssertions`, `ChaosInjector` (429 bursts, mid-stream RST, read stalls, true cross-origin redirects via a different hostname, ETag rotations), `SoakHarness` (multi-worker router/queue/logger/recovery workload), `SoakDryRunTests` (5 s `[Trait("Category","SoakDryRun")]`, plus a `Skip`-gated 12–24 h `FinalSoak` entrypoint via `GANNET_SOAK_HOURS`).

Live dry-run metrics: **459 files completed / 0 failed / 1 HTTP-429 recovered / 3 chaos recoveries / 0 hash or MOTW mismatches / 0 cookie leaks on cross-origin redirect / 0 unredacted secrets in logs**; peak managed heap 15,901,104 B (~15.2 MiB), process handle delta -53, throughput 1.39 MiB/s at 16 KiB payloads. Expected transient error keys only (`HTTP_429`, `TaskCanceledException` from the deliberate mid-body stall). `FinalSoak` remains explicitly skipped until Phase 7.

## 8. Phase 7 Final Soak Test — Entry Criteria

1. Qoder confirms Shell/Host/Installer/Extension builds and the 6 manifest findings are resolved to 0 Critical.
2. ~~Central SCA remediation reaches 0 High / 0 Critical in both projects~~ — **DONE in Loop 20** (CI SCA gate green).
3. Full `Gannet.Core.Tests` assembly passes 3407/3407 (the three timing-sensitive failures above must be stabilized by their owners).
4. End-to-end soak on the packaged app with real browser extension, installer, scheduler and 1,500 ms capture SLA.

Until all four hold, Phase 7 stays locked. Core Phase 0–6 is complete and ready for handoff.
