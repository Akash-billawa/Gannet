# TASK 0.93 — UI DP observations (DeskPet foreground)

Disposable profile `%TEMP%\Gannet-TestRuns\97592146e0f54d04b90ac84f9b886c84`. App built from repo source into an alternate output (`%TEMP%\opencode\r93ui-build\Gannet.Shell.exe`) to avoid file locks held by the parallel engine-evidence build — disclosed, no different composition. DeskPet foreground used for every observation. No user-owned process stopped.

Path: main window "…" (`OverflowButton`) → "Advanced Panels" → "DVR Snapshot Recorder" (`PANEL-DVR-MENU`, scrolled into view — initially below the screen edge). Panel "DVR Snapshot Recorder" (hwnd 16450924) opened; `DvrDialog` AutomationId confirmed. Capture `r93-panel.png` 2026-11-22T18:49:38Z (full resolution 640×480), copied into `DP-93-01/`..`DP-93-06/` as `panel.png`.

Observed verbatim (UIA + Windows Media OCR):
- AutomationIds present: `DvrDialog` (Window), `DvrUrlInput` (Edit), `DvrVariantHint` (Text), `DvrMasterToggle` (CheckBox "Enable DVR snapshot recorder"), `DvrRecordStopButton` (Button "Record snapshot"), `DvrStatusDisplay` (Text "Ready — paste a live HLS URL, then Record snapshot. Press Stop to end the capture."), `DvrHonestLimits` (Text, full §2.5 disclosure).
- Variant hint: "Variant selection reuses the Stream Variant Picker added in 0.91 before the download is added — this panel adds no new picker. Capture covers only the finite segment list present when you start."
- Honest-limits text verbatim includes: ONE-SHOT capture of current HLS playlist snapshot, NOT a true/rolling DVR; no rolling buffer, no playlist refresh/re-fetch loop, no EXT-X-ENDLIST handling; ends on finite-list exhaustion (snapshot-exhaustion event, NOT stream-end signal) or user Stop; live DASH (dynamic MPD) NOT supported — shipped parser rejects type="dynamic", no new parser path or bypass; no new muxer/probe/download path/background polling; no automatic capture; no mid-capture switching; no capture after Gannet closes; non-live HLS (with EXT-X-ENDLIST) refused.

No capture was started in this UI observation — invocation with a real live stream is the REAL-ENGINE DP package's job. Panel was closed via UIA `Close`.

Per-DP verdicts:
- **DP-01 (Record/Stop button displayed): PASS** — UIA `DvrRecordStopButton` "Record snapshot".
- **DP-02 (Status display): PASS** — UIA `DvrStatusDisplay` with ready text.
- **DP-03 (Honest-limits text verbatim): PASS** — UIA `DvrHonestLimits` full §2.5 text + OCR.
- **DP-04 (Master enable/disable toggle): PASS** — UIA `DvrMasterToggle` "Enable DVR snapshot recorder".
- **DP-05 (Pre-recording variant picker integration): PASS** — UIA `DvrVariantHint` reuses 0.91 picker, no new picker.
- **DP-06 (Context-menu entry): PASS** — `PANEL-DVR-MENU` invoked from Advanced Panels opened the panel.

Capture time post-dates the last UI edits. No self-acceptance; owner acceptance pending.
