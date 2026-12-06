# TASK 0.97 — engine hook / evidence-run disclosure

Status: **evidence package produced; owner acceptance pending. No self-acceptance.**

## 1. Production files touched by this evidence run

**NONE.** The shipped test-mode hook was sufficient; no TEST-MODE-ONLY change was added to `src/Gannet.Shell/ToastPreferencesSmoke.cs` or `src/Gannet.Shell/App.xaml.cs`. No production file was created, edited, or deleted. All writes were confined to `docs/evidence/TASK-0.97/`.

The hook used as-is is the already-shipped one:

| File | Role (shipped, consumed unchanged) |
| --- | --- |
| `src/Gannet.Shell/ToastPreferencesSmoke.cs` | `MainWindow.AutoSmokeToastReport(report, eventArg, toggleArg)` — writes the measured report, runs the real dispatcher/gate probes, opens the panel, launches the close-probe child. Inert in a normal run. |
| `src/Gannet.Shell/App.xaml.cs` | Parses `--smoke-toast-report` / `--smoke-toast-event` / `--smoke-toast-toggle` (lines 499-502); dispatches `AutoSmokeToastReport` at `ApplicationIdle` only when `--test-mode` AND `--smoke-toast-report` are present AND `ProfileRoot.TestModeEnabled` holds (lines 606-619). |

F27 production files that make up the **shipped composition** exercised (all pre-existing in this working tree, unmodified by this run):

- `src/Gannet.Core/ToastPreferences/ToastPreferencesModel.cs`, `ToastPreferencesService.cs`, `ToastStore.cs`, `ToastDoctor.cs`
- `src/Gannet.Shell/ToastPreferencesHost.cs` (composition root wiring from `SettingsService.cs:209`)
- `src/Gannet.Shell/Views/ToastPreferencesPanel.xaml` / `.xaml.cs` (8 new AutomationIds)
- `src/Gannet.Shell/MainWindow.xaml` (`PANEL-TOAST-MENU`) / `MainWindow.xaml.cs` (3 gated `ShowToast` call sites, `ToastEventHook` subscribe/unsubscribe)
- `src/Gannet.Shell/CompletionActionDispatcher.cs` (pre-existing guarded `DispatcherTimer` + additive `ToastEventHook` after real `MarkDelivered`)
- `src/Gannet.Shell/SettingsService.cs` (`ToastPreferences` host property, dispose)

## 2. Test-mode switches actually used

All scenarios used disposable `--test-mode --test-profile <validated isolated root>` profiles created by the profile helper (`IsolationGuard.CreateIsolatedProfile`); the production profile (`%LOCALAPPDATA%\Gannet`) was never used. No `--smoke-url` or download was used; no C1/Gate action; no OS toast.

| Scenario | Switches | Disposable profile root |
| --- | --- | --- |
| A (baseline) | `--test-mode --test-profile <root> --smoke-toast-report <path> --smoke-toast-event completion` | `C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\f317dd82e0b24ffb9e3eee93001b9332` |
| B (warning enable) | same + `--smoke-toast-toggle warning:on` (and `--smoke-toast-event warning`) | `C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\e460f109465e42b2a9c6ec0714c02268` |
| C (error disable) | same + `--smoke-toast-toggle error:off` (and `--smoke-toast-event error`) | `C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\dd36dae6447d49739f3b174919109e9f` |

Child close-probe (internal, not a user switch): `GANNET_TOAST_SMOKE_CLOSE_PROBE=1`, set only on the second shipped process launched by the parent. Child profile roots were fresh isolated roots (scenario A child: `...\b30ad971764f473a864342868f7702a0`).

Switch grammar (shipped): `--smoke-toast-report <path>` (required to trigger), `--smoke-toast-event <completion|error|warning>` (labels the injected event id+type only), `--smoke-toast-toggle <type>:<on|off>` (per-event user-initiated toggle). Default toggle when omitted: `completion:on`.

## 3. Build / executable disclosure

- Toolchain: `C:\Users\Akash\.dotnet\dotnet.exe`, version `8.0.427`.
- Command: `dotnet build C:\REA\Gannet\src\Gannet.Shell\Gannet.Shell.csproj -c Release -o C:\Users\Akash\AppData\Local\Temp\opencode\q97-engine-build`.
- Result: **Build succeeded**, 0 errors, 4 pre-existing `CS8601` warnings in `DownloadManager.cs:4134-4135` (unrelated to F27).
- Executable: `...\q97-engine-build\Gannet.Shell.exe`, SHA-256 `8068AE074984A202A88673C22BC1D6C480EC921761031845DA120487F62FA606`.
- Core assembly: `...\q97-engine-build\Gannet.Core.dll`, SHA-256 `11400A154388649C1D9B39898D2715AF93F2F0962869B9DBFB9CCCB02F32DCF5`.
- Built only to a disposable temp output directory to avoid locking the user's / shell agent's builds. No process not started by this run was stopped.

## 4. Injection disclosure

- The smoke generates a unique `toast-smoke:injected-*` **id + event type** and passes it through the shipped `CompletionActionDispatcher.ToastEventHook` static edge. `INJECTED_SOURCE` labels this id+type only; **it is never a tier** and never converts a fabricated event into a real one.
- The real-engine probe uses a REAL `CompletionOutbox.EnqueuePayloadComplete` action claimed and `MarkDelivered` by the shipped `CompletionActionDispatcher.TickAsync`; `REAL_OUTBOX_STATUS=Delivered` and `REAL_DISPATCHER_PROCESSED_DELTA=1` were measured, not asserted.
- No real download was synthesized; no OS toast was issued; no new toast control, new rendering path, new framework or second polling loop was introduced.
- `POST_CLOSE_EVENT_ID` in the close-probe child is a REAL pending outbox action left by a real shipped process before a REAL app close; the parent's after-exit readback is a real on-disk observation (OQ7).

## 5. UI observation / process hygiene

- DeskPet was set to **foreground** mode (mandatory for UI DPs). UIA snapshots and full captures are in `deskpet/raw/`.
- Processes started by this run and stopped after capture: PID 25092 (A), 15016 (B), 25352 (C). The shell agent's separate Gannet process (PID 24824, `...\r97ui-build\Gannet.Shell.exe`) and all other pre-existing processes were **not** touched.
- No Git mutations: only read-only `git status --short` and `git diff --stat` were used; no commit, stage, checkout, or stash.

## 6. Frozen-scope disclosures (carried, not re-measured)

- Frozen pin-name/scope mismatches retained as IDs: `Toast_OutputViaWindowsToast`, `NoNewNotificationFramework` — documented as in-app scope (name/scope mismatch disclosed, 0.90 `HoldReason.Scan` precedent), never asserting an OS API.
- `Toast_OutputViaWindowsToast` naming notwithstanding: **native OS toast CANNOT / RES-97-02 (owner decision required)**; no Action Center / OS notification API is shipped.
- Core `2913 = 2864 + 49` Task097 methods, diff `+49/0`, zero new owner tests — context only, not re-measured.
- §6 split 20 DPs: 6 UI / 6 REAL-ENGINE / 8 API; this package covers DP-07..DP-12 (REAL-ENGINE) only.
- F27 title corrected to "In-App Toast Notification Preferences" (AD-97-01, load-bearing).
- Core default `ShowWarningToast=false`: duplicate-link Warning toast is gated off until the user enables it; Completion/Error defaults stay on (disclosed in every report via `DEFAULT_WARNING_NOTE`).

## 7. Verdict summary

6/6 REAL-ENGINE DPs PROVEN, composition qualifier `shipped`, measurement kind `measured+readback`. See `docs/evidence/TASK-0.97/integration/Q97-engine-proofs.json` and per-DP `docs/evidence/TASK-0.97/deskpet/DP-97-07/observed.md` … `DP-97-12/observed.md`. **No self-acceptance; owner acceptance pending.**
