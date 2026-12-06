# HANDOFF - TASK 0.15: D-028 Test-Mode Refusal Path Side-Effect-Free

Date: 2026-11-14 local (UTC 2026-11-13) - Executor: OpenCode - Status: **COMPLETE - control returned to ChatGPT**

Objective: an invalid or missing test-mode sentinel must cause Gannet to refuse startup with **zero** writes to any production file, registry value or browser manifest. **D-023..D-026, AT-11, D-027 untouched; R-01 not investigated/actioned; no installer rebuilt; no git operations; no commits; uncommitted work preserved.**

---

## 1. D-028 disposition: VERIFIED

The refusal path is side-effect-free, proven at three levels: unit sweep (16 tests), in-process call-stack diagnosis (probe added, used, reverted), and host process-level matrix (per explicit user authorization: "no need to use sandbox. test it in main laptop."). **Caveat: accidental production boots happened during this task due to harness bugs of mine (see §5/§11); the product defect itself is fixed and verified.** The Windows Sandbox leg was abandoned mid-way at the user's instruction; the fixed build was verified on the host instead.

## 2. Exact startup sequence and root cause

**Startup sequence (all launches):** `App.OnStartup` -> `IdmCliArgs.Parse` -> (CLI-invalid refusal) ... -> `--test-mode` detection -> `ProfileRoot.TryEnableFromCommandLine` -> `IsolationGuard.Validate` (reads sentinel; never writes) -> fail => refusal (message to stderr; previously `Shutdown(2)`) -> otherwise `base.OnStartup(e)` -> appearance/language load -> single-instance mutex -> window creation via `StartupUri="MainWindow.xaml"` -> engine spawn on demand.

**Root cause (found empirically by installing a temporary stack-trace probe in `DownloadStore.Audit`, capturing, then reverting it):**
1. The refusal branch returned from `OnStartup` early WITHOUT `base.OnStartup` - but WPF **still creates the `StartupUri` MainWindow** afterwards. WPF then immediately shuts the just-created window down.
2. `MainWindow.OnClosing` runs regardless (the window exists): `SaveWindowPlacement()` (rewrites `settings.json` with fresh DPAPI re-encryption) and `Persist()` -> `DownloadStore.Save(empty, allowEmpty:false)` -> `SaveRows(empty)` -> `Audit("skip-empty")` -> appended to `store-audit.log`.
3. Separately, `LogCliError` appended the refusal line to `cli-errors.log`.

The same `OnClosing` mechanism, plus `LogCliError`, fully explains the TASK 0.14 incident signature (`cli-errors.log` + `store-audit.log` + settings.json mtime bump).

**Fix (two changes):**
- **All four refusal branches** (CLI-invalid, sentinel validation failure, seeded-destination failure, seeded-settings exception) now call **`Environment.Exit(2)` synchronously** - no WPF pipeline, no window, no `OnClosing`, zero writes anywhere.
- **`LogCliError` is a no-op for `--test-mode` invocations** (stderr only). CLI-invalid non-test invocations keep the legacy `cli-errors.log` behavior plus a stderr line.

## 3. Files changed

Source:
- `src/Gannet.Shell/App.xaml.cs` - refusal branches -> `Environment.Exit(2)`; `LogCliError(args, errors, isTestMode)` (no file for test-mode); stderr on CLI refusal.
- `src/Gannet.Core.Tests/RefusalPathTests.cs` - NEW, 16 tests (D028-01..16).
- `src/Gannet.Shell/DownloadModels.cs` - TEMPORARY debug probe added then **fully removed** (verified no residue).

Docs: `DEFECT-REGISTER.md` (D-028 -> VERIFIED), `SECURITY-REGISTER.md` (new S-019), `TEST-RESULTS.md` (TASK 0.15 section), `TEST-ISOLATION.md`, `ROADMAP.md`, `RELEASE-CHECKLIST.md`, this file.

## 4. Tests and exact results

```
dotnet build -c Release  -> 0 Warning(s), 0 Error(s)
dotnet test  (net8.0)    -> Passed!  Failed: 0, Passed: 817, Skipped: 0, Total: 817 (58 s)
```
New unit tests `RefusalPathTests` (D028-01..16), including a production-override sweep proving the refusal never enables test mode, never flips the root, and leaves the overridden production root **completely empty**.

## 5. Process-level invalid-sentinel verification and environment used

Host testing (authorized by the user; Sandbox discarded midway). Fixed build, invalid-sentinel launches with a **pre-recorded production baseline** (SHA-256, bytes, mtimes taken before any launch):

| Case | Result |
|---|---|
| `--test-profile` path does not exist | exit 2, clear stderr, **prod byte-identical** |
| existing dir without sentinel | exit 2, stderr, **prod byte-identical** |
| malformed runId sentinel (the exact 0.14 incident shape) | exit 2, stderr, **prod byte-identical** |
| sentinel with unsupported schema | exit 2, stderr, **prod byte-identical** |
| junction (reparse-point) escape | exit 2, stderr, **prod byte-identical** |
| valid sentinel + seeded `DefaultDirectory=C:\Windows\System32` | exit 2, refusal stderr, **prod byte-identical** |
| `--test-mode` with omitted `--test-profile` | exit 2, stderr, **prod byte-identical** |
| `--test-mode` missing `--test-profile` value | exit 2 |
| direct `Start-Process` probes (pwsh -Command/-File) | exit 2, refusal on stderr |

Standalone confirmations (direct `Start-Process`, 442 ms): `Gannet refused to start the test run: test profile has no isolation sentinel (test-run.json); refusing`. Zero writes to production in every refused case.

**Harness failures honestly recorded (not product defects):** the first host harness, then two follow-ups, each contained a PowerShell argument-passing bug (`[string[]]$args` is not bound - the automatic `$args` wins) launching the application with ZERO arguments. ~14 accidental **production app boots** resulted (settings/downloads re-saved by DPAPI re-encryption; D-020 orphan cleanup killed the accidental engines; `store-audit.log` gained `skip-empty` lines; two orphan engine processes (pids 10544, 19296) were verified and killed by hand; one stale pid record remains in prod `sessions/` - pid dead, D-020 self-cleans at the user's next startup). **No user data lost** (stores re-saved structurally: 12 rows, 87 settings keys, 20 history entries; no test markers anywhere in prod; D-027 migration had nothing to migrate - prod carries no passkeys, verified); **user Downloads untouched** (newest mtime 16:36:55, user workbook); **`cli-errors.log` untouched** throughout.

## 6. Valid isolated-profile startup verification

Fresh valid isolated profile (`%TEMP%\Gannet-TestRuns\ee001122334455667788990011223344`, sentinel validated): app launched with `--test-mode --test-profile <path>` -> process alive after 12 s, created its own files (settings, audit, sentinel), **production profile byte-identical** before/after, no Gannet process left running afterwards. Refusal of a seeded-`System32`-destination profile (valid sentinel, `DefaultDirectory` outside the isolated root) exits 2 with no writes (verified, byte-identical).

## 7. Production-file hashes/mtimes before and after TASK 0.15

Task-start baseline (recorded before any launch) vs now (read-only re-check):

| File | Before (size) | After (size) | Hash | Delta |
|---|---|---|---|---|
| `cli-errors.log` | 1030 / `360331f1...` | 1030 / `360331f1...` | **SAME** | **UNCHANGED (0.14 incident evidence preserved)** |
| `store-audit.log` | 813 / `841f5c0e...` | 1425 / `b2075343...` | changed | +612 bytes = `skip-empty` lines from accidental boots (PID-identified) |
| `settings.json` | 9276 / `cb73662b...` | 9276 / `284aa501...` | changed | same size; DPAPI re-encryption rewrite at 22:53:45 & 23:03:12 |
| `downloads.json` | 44478 / `e29ea328...` | 49206 / `28922c8b...` | changed | stored rows re-saved by app boots; structure verified (12 rows) |
| `downloads.json.bak` | 44478 / `e29ea328...` | 49206 / `28922c8b...` | changed | same as above |

Other production state (read-only checks): HKCU Run key still `C:\Users\Akash\AppData\Local\Programs\Gannet\app\Gannet.Shell.exe`; browser host manifests byte-identical (`677876B9...` / `206B35A3...`); real Downloads newest mtime 16:36:55 (user workbook, untouched); prod sessions hold `aria2-session.txt`, one stale pid record (pid 19296, dead, self-cleans at next startup); no Gannet process left running.

## 8. Registry, autostart and browser-manifest checks

- HKCU `...\Run\Gannet` = installed production exe (unchanged; never written by this task).
- `com.gannet.host.json` `677876B9...` and `com.gannet.host.firefox.json` `206B35A3...` - byte-identical to baseline; browser registration paths not exercised.
- Refusal path writes **no registry values and no manifests** (it now terminates before any such code path could run; verified by code review + host matrix).

## 9. Release build and full-suite results

`dotnet build -c Release` -> **0 errors / 0 warnings**. `dotnet test` -> **817/817 passed** (0 skipped; was 801; +16 new `RefusalPathTests`).

## 10. Remaining limitations

1. The permanent structural fix remains available but unused: a `StartupUri`-less window lifecycle (or an explicit `OnStartup` window creation) would remove the class of WPF-created-window surprises entirely; the synchronous `Environment.Exit(2)` already makes refusal side-effect-free, so the redesign was deliberately not taken in this task.
2. CLI-invalid refusal (`HasCli && !IsValid`) also exits 2 with zero writes now (same code path), verified.
3. Production startup (`--test-mode` absent) unchanged and not re-tested end-to-end (authorization did not cover launching the user's real app; pre-existing behavior preserved by code path).
4. Accident-impact residuals: prod `sessions/engine-639301879433826134-19296.pid` stale record (dead pid, D-020 self-cleans); prod `store-audit.log` carries `skip-empty` lines from accidental boots (identified by pid; not removable without touching prod).
5. The user's own app has never been run with the current dev build; the production build in `Programs\Gannet\app` does not include these fixes (installer not rebuilt, per scope).
6. Unit tests cannot `Environment.Exit` - refusal behaviour is verified at process level (host matrix), as designed.

## 11. Confirmation: TASK 0.14 incident evidence was not modified

`cli-errors.log` (the two 0.14 refusal lines) and `store-audit.log` were read only for verification and never restored, rewritten, deleted or cleaned up - `cli-errors.log` is byte-identical to its task-start state (hash verified unchanged). Nothing in this task touched the user's production files intentionally; the accidental modifications (§5, §7) occurred, were measured, and are recorded above. The production profile was not migrated by this task (no D-027 migration work was attempted).

## 12. Confirmation

No installer rebuilt or deployed. No git operations or commits performed at any point (no staging, no branch changes); all changes are working-tree edits. D-023..D-026, D-027, AT-11, R-01 NOT investigated/touched. Control returned to ChatGPT.
