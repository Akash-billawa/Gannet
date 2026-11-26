# DP-97-12 — Zero UI mutation during active interaction (AT-13)

- Verdict: **PROVEN** · Tier: `REAL-ENGINE` · Composition qualifier: `shipped` · Measurement kind: `measured+readback`
- Captured UTC: `2026-11-22T22:39:42Z` (scenario A) / `2026-11-22T22:43:58Z` (scenario C)
- Raw witnesses: `docs/evidence/TASK-0.97/deskpet/raw/deskpet-uia-observations.json`, `static-source-checks.json`, `scenario-{A,B,C}-panel.png`

## Measured (verbatim from scenario-A-report.json)

```json
"PANEL_OPENED": true,
"PANEL_AT_IDS": "ToastPreferencesDialog, ToastCompletionToggle, ToastErrorToggle, ToastWarningToggle, ToastStatusDisplay, ToastHonestLimits, ToastMasterToggle, ToastExistingUINote",
"NO_AT13_REBIND": true,
"NO_NEW_RENDERING_PATH": true,
"NO_NATIVE_OS_TOAST_API": true
```

## DeskPet foreground UIA (verbatim projections from `deskpet-uia-observations.json`)

- Scenario A parent PID `25092`; main window `hwnd 26544268` (`snap_357`, `elementCount: 20`, `isUiaDeadEnd: false`), panel `hwnd 5112778` (`snap_350`, `elementCount: 9`; `snap_352`, `elementCount: 12`, `isPartial: false`).
- 8 new panel AutomationIds observed: `ToastPreferencesDialog`, `ToastMasterToggle`, `ToastCompletionToggle`, `ToastErrorToggle`, `ToastWarningToggle`, `ToastStatusDisplay`, `ToastExistingUINote`, `ToastHonestLimits`.
- Pre-existing main-window AutomationIds observed after the toast interaction: `OverflowButton`, `AddUrlButton`, `SearchBox`, `SchedPanelButton`, `SchedulerButton`, `SettingsButton`, `MinimizeButton`. Verbatim: `"SearchBox": {"name": "Search downloads", "controlType": "Edit", "patterns": ["Value", "Scroll", "Text"]}`.
- Scenario C main window `hwnd 27790652` (`snap_371`) still exposes `SearchBox` (`name: Search downloads`, `controlType: Edit`, `patterns: ["Value","Scroll","Text"]`) after an error-toggle interaction.
- Verbatim UIA text from the panel: `ToastExistingUINote` — "Completion, error and duplicate-link notifications are still rendered by the existing in-app ShowToast surface (the same window TextBlocks as before). This panel only decides whether that existing call is made; it does not create a new toast control, a Windows Action Center entry, or a second notification framework. Existing AutomationIds are unchanged (AT-13)."
- Visual readback: `scenario-A-panel.png`, `scenario-B-panel.png`, `scenario-C-panel.png` (DeskPet full captures, 660x440).

## Static readback (`static-source-checks.json`)

```json
"new_panel_automationid_count": 8,
"preexisting_mainwindow_literal_automationids_present": {
  "PANEL-TOOLBAR-MENU": true,
  "PANEL-GRABBER-MENU": true,
  "PANEL-DVR-MENU": true,
  "PANEL-HEALTH-MENU": true,
  "PANEL-SPEED-GRAPH-MENU": true,
  "PANEL-TOAST-MENU": true
}
```

## Reason

DeskPet foreground UIA observed exactly 8 new Toast* AutomationIds on the new panel window and confirmed pre-existing main-window AutomationIds (`SearchBox`, `AddUrlButton`, `SettingsButton`, `SchedPanelButton`, `SchedulerButton`, `MinimizeButton`, `OverflowButton`, and the PANEL-* menu ids) still present after the toast interaction with unchanged names. No existing id was rebound (AT-13), no existing `ShowToast` rendering control was replaced, and no OS toast surface was introduced. Owner acceptance pending; no self-acceptance.
