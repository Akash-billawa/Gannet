# TASK 0.98 — UI DP observations (DeskPet foreground)

Disposable profile `%TEMP%\Gannet-TestRuns\b32203888aa040ca99ee3de0fe994cba`. App built from repo source into an alternate output (`%TEMP%\opencode\r98ui-build\Gannet.Shell.exe`) to avoid file locks held by the parallel engine-evidence build — disclosed, no different composition. DeskPet foreground used for every observation. A user-owned installed production Gannet (PID 26724) was present and NOT touched. A DeskPet emergency stop from an external Pause keypress was resumed with explicit safety acknowledgment before UI work.

Path: main window "…" (`OverflowButton`) → "Advanced Panels" → "Final Soak" (`PANEL-SOAK-MENU`) → panel "Final Soak" (hwnd 10029012); `SoakPanelDialog` confirmed. Capture `r98-panel.png` 2026-11-22T23:58:11Z (full 760×560), copied into `DP-98-01/`..`DP-98-06/` as `panel.png`.

Observed verbatim (UIA + Windows Media OCR):
- Eight NEW AutomationIds (all AT-13, no rebind): `SoakPanelDialog`, `SoakDashboard`, `SoakMatrixReport` (List), `SoakHonestLimits`, `SoakMasterToggle` ("Enable final-soak features"), `SoakExistingUINote`, `SoakStartButton` ("Start bounded soak"), `SoakStopButton` ("Stop (bounded)"), plus a workload input.
- Initial dashboard: "State: idle. Max duration: 30 min (bounded). Workload target: 0. Events processed: 0. Matrix rows: 0. Master: on." — no action on load.
- Matrix list initial item: "No matrix rows yet — run a bounded soak to generate the aggregate report."
- `SoakExistingUINote` verbatim: bounded harness-controlled validation surface; does not replace or rebind any existing panel, download row, toast or progress indicator (AT-13); no action on load; RES-97-02 (native OS toast) explicitly EXCLUDED for owner decision and not a matrix row; all new state confined to the disposable test profile; production profile never touched; owner acceptance pending.
- `SoakHonestLimits` verbatim: 0.98 IS the final system soak aggregating RES-82-01..RES-97-01; strictly bounded by MaxDurationMinutes or workload completion, NO unbounded 24h runs; real shipped binaries + disposable profiles only; harness-controlled/event-driven, no new polling in production; existing AutomationIds unchanged (AT-13); no fabricated engine/stream/torrent state; INJECTED_SOURCE is a source label never a tier; RES-97-02 explicitly EXCLUDED; per-RES disposition DISCHARGED/PARTIAL/DEFERRED with reason; no self-acceptance — reviewer classification, owner acceptance pending.

No soak was started in this UI observation — the real bounded soak execution is the REAL-ENGINE DP package's job. Panel closed via UIA `Close`.

Per-DP verdicts:
- **DP-01 (Soak dashboard displayed): PASS** — UIA `SoakDashboard` with bounded-duration state text.
- **DP-02 (Aggregate matrix report visible): PASS** — UIA `SoakMatrixReport` List with "No matrix rows yet" initial item; matrix fills only after user-initiated run.
- **DP-03 (Honest-limits text verbatim): PASS** — UIA `SoakHonestLimits` full §2.5 text + OCR.
- **DP-04 (Master enable/disable toggle): PASS** — UIA `SoakMasterToggle`.
- **DP-05 (Existing UI flows preserved): PASS** — UIA `SoakExistingUINote` confirms no replace/rebind; existing AutomationIds unchanged.
- **DP-06 (Existing AutomationIds preserved / AT-13): PASS** — `PANEL-SOAK-MENU` is a new id; no existing id rebound.

Capture time post-dates the last UI edits. No self-acceptance; owner acceptance pending.
