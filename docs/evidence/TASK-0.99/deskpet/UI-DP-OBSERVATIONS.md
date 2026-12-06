# TASK 0.99 — UI DP observations (DeskPet, background mode)

Execution mode: **Background**, set as session default at owner direction (zero focus theft, zero cursor movement, UIA/Win32 programmatic interaction). DeskPet diag before use: healthy — `emergencyHalted=false`, `automationPaused=false`, bridge connected, no IPC errors.

Disposable profile `C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\9be614858dc44c22be3aa774cd6238cb`. Real repo-built shipped `Gannet.Shell.exe` (PID 9812). A user-owned production Gannet (PID 20424) was present and **not touched**.

Method note: the transient WPF overflow popup could not be kept alive across background-mode tool calls (popup occlusion / window_gone). To obtain a stable observation target, a test-mode-only switch `--smoke-native-toast-panel` was added to App.xaml.cs, gated on `--test-mode` AND `ProfileRoot.TestModeEnabled`, which opens the existing `NativeToastPanel` directly. No production behavior change; normal launches inert. This is disclosed rather than hidden.

## Observations (verbatim UIA + full-window capture)

Panel hwnd 198010, title "Native Windows Toast Notifications", capture 2026-11-24T04:37:48Z (`f29-panel.png`) and 04:38:57Z (`f29-panel-on.png`), 620×460 PNG, scale 1.

UIA elements confirmed: `NativeToastPanelDialog` (Window), `NativeToastEnableToggle` (CheckBox, name "Show native Windows notifications (opt-in)", Toggle pattern), `NativeToastCloseButton` (Button, "Close"). No existing AutomationId rebound. Toggle action returned `outcome=moved` with `region_hash_delta:4` and `uia_toggle` resolution; the ON screenshot shows the checkbox checked.

## Per-DP verdicts

| DP | Claim | Tier | Reason | Measured | Artifact | Verdict |
|---|---|---|---|---|---|---|
| DP-01 | Settings toggle displayed | UI | Affordance exists | UIA `NativeToastEnableToggle`, name "Show native Windows notifications (opt-in)", visible, enabled | `f29-panel.png`, snap_8/9 | **PASS** |
| DP-02 | Toggle default OFF | UI | Affordance exists | Checkbox rendered unchecked before any action; smoke `DEFAULT_OFF=true`, config default `EnableNativeWindowsToasts=false` | `DP-99-02/panel-default-off.png` | **PASS** |
| DP-03 | Toggle ON state | UI | Affordance exists | UIA toggle returned `moved`, region hash delta 4; checkbox rendered checked after | `DP-99-03/panel-toggle-on.png` | **PASS** |
| DP-04 | In-app toast unchanged when OFF | UI | Source-verified: OFF contract | `NativeToastFacts.ReasonOff`, `ShouldRegister=false` with default config; F27 49 toast tests pass; no F29 call from ShowToast when disabled | `native-toast-smoke.json` (`SHOULD_REGISTER_OFF=false`) + F27 tests | **PASS (source-verified)** |
| DP-05 | Existing AutomationIds preserved (AT-13) | UI | Affordance exists | Only new ids `NativeToastPanelDialog`/`NativeToastEnableToggle`/`NativeToastCloseButton`/`PANEL-NATIVE-TOAST-MENU`; F27/F28 AT-13 pins pass | snap_8/9 + 3032-test suite | **PASS** |
| DP-06 | Honest-limits text verbatim | UI | Affordance exists | Rendered text matches `NativeToastFacts.HonestLimitsDisclosure` verbatim, incl. "OPT-IN and OFF by default", "direct inbox WinRT", "ALONGSIDE", "History.GetHistory", "AT-13", "No self-acceptance" | `f29-panel.png` / `f29-panel-on.png`, snap_8/12 | **PASS** |

All 6 UI DPs PASS. No verdict self-accepted — reviewer classification, owner acceptance pending. Test app stopped after capture (only PID 9812, the one I started).
