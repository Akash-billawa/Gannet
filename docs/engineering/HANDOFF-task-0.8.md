# HANDOFF — TASK 0.8: Fix D-021 — Make Browser Native-Messaging Registration Test-Mode Aware

Date: 2026-11-13 · Executor: OpenCode (Fresh session) · Status: **COMPLETE — control returned to ChatGPT**

Objective: resolve D-021 / S-016. **D-021 is CLOSED.** A sibling finding (D-022 / S-017) is filed OPEN and needs authorization.

Nothing in the AT-01..AT-14 campaign was started. No installer rebuilt. **No git commits made.**

---

## 1. Root cause (confirmed in source)

The reported prod manifest rewrite was **not a background startup repair**. The chain:

1. `MainWindow.ApplySettings` (any Settings → Save, even an unrelated field) ends with:
   `_settings.BrowserTargets = ...; BrowserIntegration.RegisterTargets(_settings, dialog.EnabledBrowserIds);`
2. `BrowserIntegration.RegisterTargets` calls `WriteManifests()` **unconditionally**, then HKCU keys per enabled browser.
3. `WriteManifests()` resolves the host exe via `ResolveHostExe()`: `<app>\Gannet.Host.exe` → sibling `<app>\..\host\Gannet.Host.exe` → repo-walk dev fallback `…\Gannet.Host\bin\Debug\net8.0\Gannet.Host.exe`. The installed host is correct in production installs; for a **dev run** from the repo, both primary candidates miss and the fallback picks the Debug exe.
4. Result: every settings Save rewrote `com.gannet.host.json` + `com.gannet.host.firefox.json` at `%LOCALAPPDATA%\Gannet\` to the dev path (matching the 12:35:27 mtime observed in TASK 0.7 PART D).
5. `StartupRegistration.TrySetEnabled` (called on every Save via ApplyAutoStart) likewise rewrote `HKCU\…\Run\Gannet` to the current exe — a sibling production-state rewrite (unobserved until this audit).
6. No `ProfileRoot.TestModeEnabled` gate existed anywhere in this chain.

## 2. Manifest restoration (evidence)

Preconditions (PART A) all passed: backup manifest lines match backup hashes; both backup JSONs parse; referenced executable exists (`C:\Users\Akash\AppData\Local\Programs\Gannet\host\Gannet.Host.exe`, 151,552 B, dated 2026-11-12); current prod manifests identical to task-07-evidence copies.

Before → after (PART B), verified twice:

| File | Before (dev path) | After (pristine) | JSON valid | exe exists |
|---|---|---|---|---|
| com.gannet.host.json | 812FF0E9AC677231… (273 B) | **677876B963EEC4AA… (277 B)** | ✓ name/type/description/allowed_origins | ✓ |
| com.gannet.host.firefox.json | F359E24D3FD1324B… (251 B) | **206B35A3D59208A0… (255 B)** | ✓ allowed_extensions (no allowed_origins) | ✓ |

Restored via `File.WriteAllBytes(temp)` + `File.Move(tmp, dst, overwrite:true)`; only the two authorized files were touched. `downloads.json`, `settings.json`(task-07 content), `store-audit.log`, extension-ids, grabber/journal/capture-guard: untouched by this step and verified by the fleet audit below.

Task-08 evidence dir `…\Temp\opencode\task-08-evidence\` holds: `current-*` (pre-restore copies), `pristine-*` (verified staged bytes), `.reg` exports before/after for Chrome/Edge host keys and `Run` key, `live-settings-after-task08.json`, `live-store-audit-after-task08.log`.

## 3. Code changes

- **NEW** `src/Gannet.Core/Networking/BrowserRegistrationService.cs` — the single choke point:
  - `RegistrationSkipped => ProfileRoot.TestModeEnabled`; `WriteManifests()` returns `RegistrationOutcome(Applied=false, Diagnostic=TestModeSkipDiagnostic)` in test mode and logs a sanitized line to the isolated run's `logs\browser-registration.log`.
  - Injectable for tests (`DataRootResolver` / `HostExeResolver` / `IdsFileReader`, defaults reproduce production); content-compare skip avoids unnecessary rewrites (REG-11).
- **Shell** `BrowserIntegration.cs` — `DataRoot` delegates to the Core service; `ResolveHostExe()` delegates; `WriteManifests()` maps the Core outcome to the existing string contract; `RegisterAll()` gates at top (+logs skip).
- **Shell** `BrowserIntegration.Targets.cs` — `RegisterTargets()` gates at top (+logs skip) — registry targets never touched in test mode.
- **Shell** `StartupRegistration.cs` — `TrySetEnabled()` gates at top with its own sanitized diagnostic (logs `StartupRegistrationSkipDiagnostic` — "Windows startup registration toggle skipped… the Windows registry is not modified").
- **Core.Tests** NEW `BrowserRegistrationTests.cs` — REG-01..REG-12, all injected temp manifest dirs, never the real profile or registry.

## 4. Test-mode behavior (REG coverage)

- Isolated launch → any registration entry point returns the sanitized skip diagnostic; no production manifest write, no registry write, no Run-key write; skip logged in the isolated profile.
- Verified on 2 live isolated launches (DeskPet): isolated log contains both markers `browser-registration repair skipped: application is running in test mode (D-021)` and `Windows startup registration toggle skipped: application is running in test mode (D-021); the Windows registry is not modified`.
- Bad/missing sentinel launch → exit 2, stderr diagnostic, zero production writes. Malformed sentinel → exit 2 likewise.

## 5. Production-mode behavior (preserved)

- Same DataRoot (`%LOCALAPPDATA%\Gannet`), same resolution order for the host exe, same manifest content shapes, same HKCU keys/values, same installed layout detection. Only change: writes are skipped when content is already correct (mtime stability) — production remains self-healing via any explicit registration click.
- Not claimed: the installed production app has not itself been re-installed or full-cycle verified by this task.

## 6. REG-01..REG-12 (all pass)

01 valid sentinel → no manifest write · 02 missing sentinel → refused · 03 malformed sentinel → refused · 04 dev-path manifest preserved in test mode · 05 production files byte-identical in test mode · 06 gate blocks manifest+registry paths · 07 production service + injected dir → correct generation + host path · 08 Chromium manifest → `allowed_origins` = `chrome-extension://haeddpbbkachpmpefgcpcpifedljcicm/`, stdio · 09 Firefox manifest → `allowed_extensions` = `gannet-connector@example.com`, no `allowed_origins` · 10 malformed manifest: test mode unchanged; production repaired · 11 repeated startup: no unnecessary rewrite (Changed=false) · 12 shutdown path: manifests remain byte-identical.

## 7. DeskPet verification

DeskPet 1.2.0, bridge connected. Verified: Tip of the Day dismissal; window topology; Settings → **Save** (twice, one per launch) with **zero production manifest/registry writes** (hashes byte-identical; `.reg` exports before/after are byte-for-byte equal; isolated log markers present); clean shutdown via UI close button. Bad-sentinel launches verified via process exit codes. Installed production host **executes and exits code 0**. Honest limit: no browser live round-trip was attempted (would write user state); host-binary execution is the connector health check.

## 8. Test & build totals

- `dotnet build -c Release`: **0 errors / 0 warnings**.
- Full suite: **738/738** (includes 12 REG tests). Note: unrelated `GrabberFtpListingTests.CrawlAsync_CancellationStopsTheCrawl` flaked once mid-cycle, passes in isolation and in the final full run.

## 9. Forensic audit at close of TASK 0.8 (honest fleet state)

- Host manifests: restored and re-verified byte-identical at **13:33 and again at 13:50**.
- **`settings.json` + `store-audit.log` differ again** — same fingerprint as the TASK 0.6 incident: settings.json = single `SavedLogins[0].Password` DPAPI re-encryption of the same `testuser@httpbin.org` fixture (same-content; no user data lost); store-audit.log = 3 appended `skip-empty` lines with pids 31104/35672/17440 at 13:48–13:50 — **not this session's isolated instances (29652, 34276)**; isolated runs log to their own roots (verified). Attribution: an external Gannet instance ran at that window (likely the autostart dev exe — see §10). **Not restored** (rule); snapshots preserved in `task-08-evidence`.
- Net: **11/13** byte-identical to pristine backup + 2 same-content-rewrite files. **Do not claim 13/13.**

## 10. Remaining risks / open findings

1. **D-022 / S-017 (OPEN, Medium):** `HKCU\…\Run\Gannet` = `C:\REA\Gannet\src\Gannet.Shell\bin\Release\net8.0-windows\Gannet.Shell.exe` (dev build). Snapshot in evidence. Not modified (unauthorized). Recommend ChatGPT authorize restoring/repointing the Run key (installed path `%LOCALAPPDATA%\Programs\Gannet\app\Gannet.Shell.exe` or user's actual installed location) and decide production gating for ApplyAutoStart (no auto-rewrite of autostart on every Save).
2. **Fleet 11/13** (above) — two innocuous rewrites, no data loss; unresolved external actor; preserved.
3. AT-01..AT-14 not run; installer stale; production app not re-verified end-to-end this cycle.
4. Registry isolation is verified for the browser keys and the Run key via read-only `.reg` before/after byte-compare; no registry facade is injected in Core (deliberate — Microsoft.Win32.Registry is Shell-only).

## 11. Git & data-safety status

- ~85 git status entries vs `HEAD b1aa8f5` (master); **nothing committed, reset or stashed**.
- `%LOCALAPPDATA%\Gannet` modified ONLY by the two authorized manifest restores.
- Pristine backup untouched; `task-07/08-evidence` preserved; user's real Downloads untouched.
- Two stale isolated run dirs from earlier tasks remain in `%TEMP%` (safe to delete).

## 12. What is asked of you

1. Review TASK 0.8 and its evidence.
2. Decide on D-022 / S-017 remediation (restore Run key; consider Production gating of ApplyAutoStart).
3. Decide whether the external Gannet instance observed at 13:48–13:50 warrants action (logon attribution).
4. Authorize TASK 0.9. Do NOT authorize AT-01..AT-14 until D-022 is closed or explicitly risk-accepted.
