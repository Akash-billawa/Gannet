# HANDOFF — TASK 0.9: Fix D-022 — Windows Autostart Registration and Development-Build Isolation

Date: 2026-11-13 · Executor: OpenCode (Fresh session) · Status: **COMPLETE — control returned to ChatGPT**

Objective: resolve D-022 / S-017. **D-022 is CLOSED.** Residual open finding R-01 (external Gannet PID attribution) is retained as an open residual risk.

Nothing in the AT-01..AT-14 campaign was started. No installer rebuilt. **No git commits made.**

---

## 1. Root cause (confirmed in source)

Two defects compounded:

1. `SettingsDialog.ApplyAutoStart()` was called on **every** Settings save (`Save` validates the dialog, then unconditionally toggles autostart), with no change detection and no test-mode gate. `StartupRegistration.BuildCommand()` emitted `"Environment.ProcessPath"` — whatever build was running — into `HKCU\…\Run\Gannet`, REG_SZ.
2. No installed-vs-development exe distinction and no registry adapter, so nothing stopped the dev shell (`C:\REA\Gannet\src\Gannet.Shell\bin\Release\net8.0-windows\Gannet.Shell.exe`) from silently re-registering itself.

The `ApplySettings` browser-registration defect (D-021) had the same shape; this task closes the sibling.

## 2. Registry restoration (PART B)

Preconditions (below) all passed. Authorized selective restore performed (only `Run\Gannet`):

| | Value (REG_SZ, quoted) |
|---|---|
| **Before** | `"C:\REA\Gannet\src\Gannet.Shell\bin\Release\net8.0-windows\Gannet.Shell.exe"` |
| **After** | `"C:\Users\Akash\AppData\Local\Programs\Gannet\app\Gannet.Shell.exe"` |

- Backup of the full Run key taken before the change (`task-09-evidence\run-key-before.reg`, hash FF9E6435…, 3,582 B) and again after (`run-key-after-restore.reg`, 4F1F3AB5…). **Only the Gannet value changed; every other Run entry is byte-identical** (verified line-wise).
- Installed exe verified: exists at the candidate path (171,008 B), **byte-identical to `Gannet\publish_out\Gannet.Shell.exe`** (SHA-256 E9C78119A353C287…FA606), sits in a genuine installer layout (`Programs\Gannet\app\` self-contained .NET 8 + full framework, `host\Gannet.Host.exe` with `Gannet.Core.dll`/`Microsoft.DiaSymReader`, `aria2c.exe`, `ffmpeg.exe`, `yt-dlp.exe`, `Gannet.Installer.exe` + recovery README), FileVersion 1.0.0.0, unsigned (recorded honestly). The dev build's hash differs (8068AE07…).
- REG_SZ type preserved; value read back; executable exists and (via host-binary execution) works — see §7.
- **Honest blocker:** launching the *installed* shell is not safe in the current state — it predates test isolation (`--test-mode` unrecognized) and any launch would write the live production store. The installed HOST binary was executed and exits 0; the installed shell's identity is proven by byte-identity to the tested/published `publish_out` payload. The installed shell itself was **not** launched against the user's profile (safest option, reported per the "if restoration cannot be verified, leave existing untouched" rule — restoration itself completed and was re-verified: value read back, `.reg` export matches, app layout byte-identical to published payload).

## 3. Code changes (PART C)

- **NEW** `src/Gannet.Core/Engine/StartupRegistrationService.cs` — the authoritative service:
  - distinguishes preference (`bool preferredEnabled` argument) vs existing HKCU entry vs desired installed exe vs running exe vs test mode;
  - idempotent writes only (`Apply(true)` on an already-correct registration → `Unchanged`, zero writes);
  - explicit **enable**: refuses with a clear message if running exe != verified installed production exe (dev builds refused — STARTUP-05), refuses if installed exe missing (STARTUP-10) — never registers a dev build;
  - explicit **disable**: removes ONLY Gannet's Run value;
  - **test mode**: `TestModeSkipped` — no write, no removal, logged sanitized line (`startup-registration.log`) into the isolated profile;
  - registry access isolated behind `IStartupRegistrationStore` → tests never touch the real user registry.
- **Shell** `StartupRegistration.cs` — thin façade + Win32 HKCU adapter (`OpenSubKey`/`CreateSubKey`/`DeleteValue`, REG_SZ).
- **Shell** `SettingsDialog` — captures `_initialAutoStart` at load; `ApplyAutoStart` returns early (no registry call at all) when the preference is unchanged — **an unrelated settings save performs zero registry work**; otherwise calls the service and surfaces a clear message on refusal (dev build) or failure.
- `MainWindow` callers unchanged (read-only `IsEnabled` only).

## 4. Test-mode behavior (PART C/E)

- Isolated launch → every registration entry point returns `TestModeSkipped`; no registry read-through-writes; `LogsRoot\startup-registration.log` records `Windows startup registration skipped: application is running in test mode (D-022); the Windows registry is not modified`.
- Isolated end-to-end (DeskPet): unrelated save → registry byte-identical; explicit disable toggle + save → registry byte-identical (isolated settings flip to `false`, skip logged); explicit test-mode enable toggle + save → registry byte-identical (second skip line logged).
- Bad/missing sentinel launches (TASK 0.8 process-level checks) still exit 2 with no side effects (re-verified by build/suite).

## 5. Production-mode behavior (PART C)

- Normal production behavior preserved: explicit preference changes behave exactly as the installed app documents (enable registers installed exe; disable removes Gannet's entry); nothing else writes the Run key; already-correct registrations are never rewritten; installer keeps its own lifecycle; uninstall/repair of the Run key remains the installer's domain (out of scope).
- Self-healing opportunity for existing wrong registrations still exists **only** via explicit enable/disable toggles or the installer — deliberately not on every save.

## 6. STARTUP-01..12 (all pass; 12 facts, incl. extra registry-failure path)

01 already-correct → `Unchanged`, zero writes · 02 unrelated-save path performs no registry work (dialog gate + service idempotence) · 03 malformed current value with enable semantics → safe rewrite to installed command · 04 enable from installed build → registered (REG_SZ quoted) · 05 enable from dev build → `RefusedDevelopmentBuild` + clear diagnostic, no write · 06 explicit disable → only Gannet's value removed · 07/08 test-mode launch/save → registry untouched (both toggles), skip logged · 09 already correct → repeated enables are no-ops · 10 installed exe missing → `Unavailable` + diagnostic, no write · 11 malformed stored command → never executed; safely rewritten to installed command; disable removes entry · 12 shutdown sequence → manifests/registry intact.

## 7. DeskPet verification (PART F)

DeskPet 1.2.0, bridge connected (`deskpet_diag`). Isolated repo-build launch; Tip of the Day dismissed; window topology verified; **Settings → Save with an unrelated change → HKCU Run key byte-identical** (`.reg` before/after equal); **Settings → autostart OFF → Save → registry byte-identical** + isolated `startup-registration.log` gains the exact skip line; **Settings → autostart ON (test-mode) → Save → registry byte-identical** + second skip line; clean close via UI; fleet unchanged. Honest limit: the *installed* shell wasn't executed (it predates test isolation; a launch would write the live production store); the installed host Binary executed and exits 0; no browser round-trip attempted (out of scope).

## 8. Forensic / process investigation (PART D)

Evidence review (read-only): Security log 4688 reporting **not enabled/no events**; Sysmon **absent**; **no Gannet scheduled tasks** (213 visible tasks); nothing Gannet in the per-user or machine startup folder; **Prefetch has no Gannet entries** (machine appears Prefetch-disabled); live `store-audit.log` lines for pids 31104/35672/17440 at 13:48–13:50 (UTC 08:18–08:20) with no matching isolated instance of this session (29652 @ 13:46, 34276 @ 13:49). **Parentage cannot be conclusively determined.** Leading (unproven) hypothesis: a dev-exe instance launched near that window (plausibly via the Run key while it pointed at the dev exe — since corrected to the installed payload — or manually / via resume); alternate: the user's own action. **R-01 retained as open residual risk; no process was killed or removed; no scheduled task/startup entry changed; no live profile file modified by the investigation.**

## 9. Test & build totals

- `dotnet build -c Release`: **0 errors / 0 warnings**.
- Full suite: **750/750** (net8.0; includes REG-01..12, STARTUP-01..12, destination/isolation/outbox/torrent suites). Note: one unrelated flake (`DashManifestTests.PrepareDash_And_Run_Writes_Sidecar_Vtt`) failed once, then passed on the same machine in the immediate re-run — recorded honestly, not suppressed.

## 10. Fleet audit at close of TASK 0.9 (honest state)

- `com.gannet.host.json` / `com.gannet.host.firefox.json`: still byte-identical to pristine backup.
- **`settings.json` + `store-audit.log` still differ** (same fingerprint as TASK 0.6 incident: DPAPI re-encryption of the same `testuser@httpbin.org` fixture credential + 3 `skip-empty` lines). **11/13** — do not claim 13/13. No user settings/downloads lost; not restored (rule); snapshots preserved (`task-08/09-evidence`).
- HKCU Run key: restored to installed production exe; all other Run entries untouched.

## 11. Security & repository safety

- D-022 / S-017 closed (restore + code + tests + verification). D-017, D-021, D-002, D-005, D-007, D-013..D-016, D-018..D-020, isolation suites: preserved, green.
- ~87 status entries vs `HEAD b1aa8f5` on `master`; **nothing committed, reset or stashed**. Installer untouched (`dist\SetupGannet.exe` stale by policy). `%LOCALAPPDATA%\Gannet` modified only by the two authorized restore operations (0.8) and the one authorized Run-value correction (0.9).

## 12. What is asked of you

1. Review TASK 0.9 and its evidence (this file; DEFECT-REGISTER.md; SECURITY-REGISTER.md; TEST-RESULTS.md; TEST-ISOLATION.md; ROADMAP.md; REQUIREMENTS-TRACEABILITY.md; RELEASE-CHECKLIST.md; README.md).
2. Decide on R-01 handling: keep as open residual risk, or authorize a dedicated remediation pass (e.g., TASK 0.10) to build forensic attribution (requires enabling auditing or installing Sysmon with user approval).
3. Authorize TASK 0.10 or the AT-01..AT-14 campaign — noting that AT work still runs only under verified isolation, and R-01 does not block feature acceptance testing.
