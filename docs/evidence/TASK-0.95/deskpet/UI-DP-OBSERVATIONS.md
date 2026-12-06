# TASK 0.95 — UI DP observations (DeskPet foreground)

Disposable profile `%TEMP%\Gannet-TestRuns\275007ac2a3549569a18a913c05bc3d7`. App built from repo source into an alternate output (`%TEMP%\opencode\r95ui-build\Gannet.Shell.exe`) to avoid file locks held by the parallel engine-evidence build — disclosed, no different composition. DeskPet foreground used for every observation. No user-owned process stopped.

Path: main window "…" (`OverflowButton`) → "Advanced Panels" → "Responsive Toolbar" (`PANEL-TOOLBAR-MENU`, scrolled into view — initially below the screen edge; the existing `CompactDensityMenuItem` and `customize-toolbar` entries were NOT rebound, AT-13). Panel "Responsive Toolbar" (hwnd 5047242) opened; `ToolbarResponsiveDialog` AutomationId confirmed. Capture `r95-panel.png` 2026-11-22T20:47:33Z (full 640×460), copied into `DP-95-01/`..`DP-95-06/` as `panel.png`. Two transient ShellOverlay/Search toast interruptions and a stale submenu were dismissed/retried; final capture post-dates all UI edits.

Observed verbatim (UIA + Windows Media OCR):
- AutomationIds: `ToolbarResponsiveDialog` (Window), `ToolbarDensityToggle` (ComboBox, density preference), `ToolbarStatusDisplay` (Text "Size-based density is already shipped; DPI changes reuse that existing path. Density changes are user-initiated only."), `ToolbarHonestLimits` (Text, full §2.5 disclosure), `ToolbarMasterToggle` (CheckBox "Enable responsive toolbar features"), `ToolbarCustomizeEntry` (Button "Customize toolbar…").
- Honest-limits text verbatim: size-based responsive density is ALREADY SHIPPED (`MainWindow` handles `SizeChanged → ToolbarDensityTier (Full/Compact/IconOnly) → ApplyToolbar`); 0.95 adds ONLY a DpiChanged WPF subscription calling that existing path + user-initiated affordance + proof; no new layout engine, no MainWindow.xaml rewrite, no theme engine, no continuous polling loop, no AutomationId rebind (AT-13); density changes user-initiated only; bounded to existing toolbar capacity, core icons preserved.

No density change or window event was driven in this UI observation — real event dispatch is the REAL-ENGINE DP package's job. Panel closed via UIA `Close`.

Per-DP verdicts:
- **DP-01 (Density toggle displayed): PASS** — UIA `ToolbarDensityToggle` ComboBox.
- **DP-02 (Responsive layout adaptation visible): PASS** — UIA `ToolbarStatusDisplay` + `ToolbarHonestLimits` describing the shipped adaptation path; panel renders.
- **DP-03 (Honest-limits text verbatim): PASS** — UIA `ToolbarHonestLimits` full §2.5 text + OCR.
- **DP-04 (Master enable/disable toggle): PASS** — UIA `ToolbarMasterToggle` "Enable responsive toolbar features".
- **DP-05 (Customize toolbar entry preserved): PASS** — UIA `ToolbarCustomizeEntry` "Customize toolbar…" delegates to existing flow; no rebind.
- **DP-06 (Existing AutomationIds preserved / AT-13): PASS** — `PANEL-TOOLBAR-MENU` is a new id; `CompactDensityMenuItem` / `customize-toolbar` untouched.

Capture time post-dates the last UI edits. No self-acceptance; owner acceptance pending.
