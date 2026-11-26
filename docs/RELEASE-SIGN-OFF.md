# ReaDM §23 Architecture & Release Sign-Off Ledger

Status date: 2026-11-26 (Loop 29 / `WP-M7`). **Phase 7 Final Qualification Soak: PASS (executed live).**
The unattended 12–24 h production burn-in is **READY TO LAUNCH — PENDING UNATTENDED 12H WALL-CLOCK RUN**. No claim is made that an overnight run completed.

## 1. Phase 0–6 completion evidence (all GREEN)

| Area / requirement | Evidence | Status |
|---|---|---|
| WP-1.x persistence, secrets, URL/TLS/redaction/MOTW | `ReaDM.Core.Tests` 3,414 passed / 0 failed (2 gated FinalSoak skips); SCA 0/0 | VERIFIED |
| WP-2.x segmented router / integrity / flaps | loopback 32 MiB 4-segment + SHA-256 + ZoneId=3; 16-worker flap storm in live soak | VERIFIED |
| WP-3.x diagnostics, categories, settings, i18n | redacted rolling logs, safe zip bundle, self-repair, 8-section settings, 108-key resx | VERIFIED |
| WP-4.x queues, schedules, 60 s cancellable PowerGuard | hardened `ReaDM.Core.Schedules.ScheduleEngine` + `PowerActionGuard`; STA countdown test | VERIFIED |
| WP-5.x BrowserBridge / MediaCapture / SiteGrabber | 0 Critical/0 Warning on all 4 manifests; DRM refusal proven | VERIFIED |
| WP-6.x signed updater, Authenticode, transactional Installer | `ReaDM.Installer.Tests` 17/17 ×2; Ed25519 signed + tamper-refused in `UxScreensAndA11yTests` | VERIFIED |
| WP-M3a/M3b Shell wiring | 15/15 hardened Core subsystems wired; `ReaDM.Shell.Tests` 20/20 | VERIFIED |
| WP-M4 UX / A11y / DPI | 0 MISSING screens; `UxScreensAndA11yTests` 10/10; PerMonitorV2 + zero-jargon audit | VERIFIED |
| WP-M6 release gate | 3 consecutive zero-failure Core runs; 6/6 `ReleaseComplianceAuditTests`; Host hardened | VERIFIED |

## 2. Final full-solution post-soak gate (env var cleared)

| Gate | Result |
|---|---|
| `dotnet build ReaDM.sln -c Release -warnaserror` | 0 errors / 0 warnings, all 8 projects |
| `dotnet test src/ReaDM.Core.Tests` | 3,416 total / **3,414 passed / 0 failed / 2 gated FinalSoak skips** |
| `dotnet test src/ReaDM.Shell.Tests` | **36/36 passed**, 0 failed, 0 skipped |
| `dotnet test src/ReaDM.Installer.Tests` | **17/17 passed**, 0 failed |
| `node --test extension/*.test.mjs extension-firefox/*.test.mjs` | **7/7 passed**, 0 failed |
| `dotnet list ReaDM.sln package --vulnerable --include-transitive` | **0 Critical / 0 High**, 8/8 projects clean |
| `.github/workflows/ci-security-i18n.yml` | PyYAML-valid, 12 steps, `permissions: contents: read` |
| Core WPF references / tracked private keys | 0 / 0 |

## 3. Phase 7 live qualification soak — PASS

Evidence file: `docs/artifacts/phase7-qualification-soak-report.json`
Command: `READM_RUN_FINAL_SOAK=1 READM_SOAK_MINUTES=10 READM_CHAOS_KILLS=25 READM_FUZZ_ITERATIONS=2500 dotnet test src/ReaDM.Core.Tests/ReaDM.Core.Tests.csproj -c Release --no-build --filter "Category=FinalSoak"` → **2/2 passed in 10.0725 minutes, exit code 0**.

### WP-7.1 — 10-minute sustained throughput + chaos

| Metric | Value |
|---|---|
| Requested / actual soak | 10 min / 603.05 s (wall clock 603.43 s) |
| Completed files | 56,593 (1 MiB each = 56,593 MiB) |
| Sustained throughput | **93.844988 MiB/s** (derived from `completedFiles / soakElapsedSeconds`; harness int-overflow value `-1.2453` retained as `throughputMibPerSecRawHarness` for audit transparency) |
| Chaos recoveries / 429 / retries | 3 / 1 / 1 |
| Benign incomplete transfers (shutdown cancels / RST / pause / I/O) | 4 — all in allowed transient classes |
| Hash mismatches / MOTW mismatches | **0 / 0** |
| Cross-origin cookie / auth leaks | **0 / 0** |
| Unredacted log secrets | **0** |
| Final active session headers / concurrency slots | **0 / 0** |
| Sparse >1 TiB offset verification | **true** |
| Heap start / mid / end / peak (MiB) | 172.47 / 128.51 / 15.92 / 172.47 |
| Working set start / end (MiB) | 441.42 / 93.99 |
| OS handles start / end / delta | 696 / 571 / **-125** (no monotonic growth across 21 snapshots) |

### WP-7.2 — repeated real kill + fuzz storm

| Metric | Value |
|---|---|
| `Process.Kill(entireProcessTree: true)` iterations | **25** |
| Replay gaps / spurious power actions | **0 / 0** (final power state `Idle`) |
| 16-transfer flap storm responses handled | 64 (429/reset/stall/ETag) |
| 200 MiB disk-full fixture + circuit breaker | 209,715,200 bytes / **engaged** |
| Fuzz iterations (`THR-001`..`012`) | **2,500** |
| Fuzz bypasses / unhandled exceptions | **0 / 0** |
| Auth leak on redirect | false |

### Production defects found and fixed during qualification
No production defect was exposed by the soak. Two **test-harness** defects were found and fixed, then the full 10-minute soak was re-run from scratch both times: (1) `SetLength(1 TiB)` required `FSCTL_SET_SPARSE`; (2) verified soak files were not deleted, causing 72,979 disk-full failures over 10 minutes. A third telemetry defect (32-bit throughput overflow) was corrected and the derived value recomputed transparently from raw machine-generated counts.

## 4. Unattended 12–24 h production burn-in — READY TO LAUNCH

Launcher: `scripts/run-phase7-overnight-soak.ps1` — PowerShell parse errors: **0**.
Exact launch command:

```powershell
pwsh -File scripts/run-phase7-overnight-soak.ps1 -Hours 12
```

Defaults: `-ChaosKills 100`, `-FuzzIterations 10000`, `-ReportDir docs/artifacts`. The launcher builds `ReaDM.sln -c Release -warnaserror`, sets `READM_RUN_FINAL_SOAK=1`, `READM_SOAK_HOURS=12`, and runs the identical `Category=FinalSoak` codepath with `console;verbosity=normal`, propagating the exact exit code. Status: **READY TO LAUNCH — PENDING UNATTENDED 12H WALL-CLOCK BURN-IN**.

## 5. Commit / working tree summary

The former 537 uncommitted entries (138 modified, 399 untracked) were committed locally in four logical commits (user-authorized):

| Commit | Scope |
|---|---|
| `6bd115c` | Core hardening, engine, persistence and test harness (Phases 0–6, WP-7) |
| `2e322fe` | Shell UX wiring, Host hardening and browser extensions (WP-M1, M3a/b, M4) |
| `7b84098` | Transactional installer engine, rollback hardening and installer tests (WP-M5) |
| `44857cf` | CI gate, release documentation, soak evidence and repo tooling (WP-M6/M7) |

Secret hygiene: `0` tracked private keys; `packaging/readm-private.pem` remains ignored and was never staged. Post-commit `git status --short`: clean. No git remote is configured, so no push / CI trigger was possible; the commits are local only. The unattended overnight burn-in will add its JSON artifact and a small sign-off update after completion.

## 6. Sign-Off Block

| Role | Name | Signature | Date |
|---|---|---|---|
| Principal Architect (Gemini) | - | - | - |
| Core Implementer (OpenCode) | - | - | - |
| Shell/Installer Owner (merged) | - | - | - |
| Release Manager | - | - | - |

Release qualification is complete for the live 10-minute soak; the unattended overnight burn-in remains a separate, explicitly pending operation.

**Post-rename verification (Gannet branding):** after the application rename commit `8bfc953`, the full gate was re-run: `ReaDM.sln -c Release -warnaserror` 0 errors / 0 warnings (8 projects; `src/ReaDM.Host/AssemblyInfo.cs` declares the Windows-only native-messaging host to resolve CA1416 in the new `TrySendShellPipeOnceAsync` helper), Core.Tests 3,414 passed / 0 failed / 2 gated skips, Shell.Tests 36/36, Installer.Tests 17/17, node 7/7, SCA 0 Critical / 0 High, CI YAML valid. The unattended 12-hour burn-in was terminated by user decision after an unbounded soak overrun; its evidence file contains only the `wp72` PASS section and no claim of a completed 12-hour run.
