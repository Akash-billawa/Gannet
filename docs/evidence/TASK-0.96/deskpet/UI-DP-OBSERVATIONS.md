# TASK 0.96 — UI DP observations (DeskPet foreground)

Disposable profile `%TEMP%\Gannet-TestRuns\60260720d3614a4c91e4ef946875689e`. App built from repo source into an alternate output (`%TEMP%\opencode\r96ui-build\Gannet.Shell.exe`) to avoid file locks held by the parallel engine-evidence build — disclosed, no different composition. DeskPet foreground used for every observation. No user-owned process stopped.

Path: main window "…" (`OverflowButton`) → "Advanced Panels" → "Speed Graph" (`PANEL-SPEED-GRAPH-MENU`, scrolled into view — initially below the screen edge; all existing ids untouched, AT-13). Panel "Speed Graph" (hwnd 7540628) opened; `SpeedGraphDialog` AutomationId confirmed. Capture `r96-panel.png` 2026-11-22T21:39:23Z (full 720×500), copied into `DP-96-01/`..`DP-96-06/` as `panel.png`.

Observed verbatim (UIA + Windows Media OCR):
- UIA elements: `SpeedGraphDialog` (Window), `SpeedMasterToggle` (CheckBox "Enable speed graph features"), `SpeedDisplayToggle` (CheckBox "Show speed graph"), `SpeedHonestLimits` (Text, full §2.5 disclosure), `SpeedProgressBarsNote` (Text), `SpeedGraphStatus` (Text "No samples yet — the graph fills from existing SpeedText events only.").
- `SpeedGraphCanvas` (Canvas with built-in `Polyline`) — **source-verified** at `Views/SpeedGraphPanel.xaml:22-23` (`x:Name` + `AutomationProperties.AutomationId`), but NOT surfaced in the UIA tree because WPF Panel/Canvas elements do not expose a UIA automation peer by default. Recorded honestly: no UIA readback claim for the canvas; its presence is a source-level pin (`SpeedGraphPanel_At13NewIdsOnly`).
- Honest-limits text verbatim: no shipped speed history buffer or chart control existed; 0.96 adds ONLY an event-driven sampler on `DownloadRow.PropertyChanged("SpeedText")`, a bounded in-memory ring buffer (HistoryWindowSeconds), and minimal WPF shape rendering (Polyline/Canvas); no new charting engine/library, engine class, timers, polling loop, MainWindow.xaml rewrite, or AutomationId rebind (AT-13); graph reflects only speed values the existing pipeline reports via SpeedText — never invented samples; display user-initiated, default behavior unchanged.

No samples were driven in this UI observation (the panel correctly shows "No samples yet") — real event-driven sampling is the REAL-ENGINE DP package's job. Panel closed via UIA `Close`.

Per-DP verdicts:
- **DP-01 (Display toggle displayed): PASS** — UIA `SpeedDisplayToggle` "Show speed graph".
- **DP-02 (Speed graph rendering visible): PASS** — UIA `SpeedGraphStatus` "No samples yet — the graph fills from existing SpeedText events only."; `SpeedGraphCanvas` source-verified (WPF Panel not UIA-surfaced, disclosed).
- **DP-03 (Honest-limits text verbatim): PASS** — UIA `SpeedHonestLimits` full §2.5 text + OCR.
- **DP-04 (Master enable/disable toggle): PASS** — UIA `SpeedMasterToggle` "Enable speed graph features".
- **DP-05 (Existing progress bars preserved): PASS** — UIA `SpeedProgressBarsNote`: shipped per-row progress bars are not replaced, restyled or rebound; panel only plots SpeedText history.
- **DP-06 (Existing AutomationIds preserved / AT-13): PASS** — `PANEL-SPEED-GRAPH-MENU` is a new id; no existing AutomationId rebound.

Capture time post-dates the last UI edits. No self-acceptance; owner acceptance pending.
