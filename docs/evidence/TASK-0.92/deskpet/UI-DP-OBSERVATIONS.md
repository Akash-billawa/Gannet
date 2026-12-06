# TASK 0.92 — UI DP observations (DeskPet foreground)

Disposable profile `%TEMP%\Gannet-TestRuns\d4b39f5faa214900a6caf186a93dc491`. App built from repo source into an alternate output (`%TEMP%\opencode\r92ui-build\Gannet.Shell.exe`) to avoid file locks held by the parallel engine-evidence build — disclosed, no different composition. A user-owned production Gannet was present and NOT touched. DeskPet foreground mode used for every observation.

Path: main window "…" (`OverflowButton`) → "Advanced Panels" → "Audio Extraction" (`PANEL-AUDIO-EXTRACT-MENU`, scrolled into view — it was initially below the screen edge). Panel "Direct audio extraction" (hwnd 8519798) opened; `AudioExtractDialog` UIA AutomationId confirmed.

Captures (full-resolution, 620×420): `r92-panel.png` 2026-11-22T17:09:05Z (M4A default) and `r92-panel-mp3.png` 2026-11-22T17:10:10Z (MP3 selected). Copied into `DP-92-01/`..`DP-92-06/` as `panel.png`.

Observed verbatim (UIA + Windows Media OCR):
- AutomationIds present: `AudioExtractDialog` (Window), `AudioUrlInput` (Edit), `AudioFormatSelector` (ComboBox), `AudioMasterToggle` (CheckBox "Enable audio quick action"), `AudioQuickActionButton` (Button "Extract audio"), `AudioStatusDisplay` (Text "Ready — choose a format, then Extract audio."), `AudioHonestLimits` (Text, full §2.5 disclosure).
- Format selector expanded: items `M4A (.m4a)` (`M4aOption`) and `MP3 (.mp3)` (`Mp3Option`) — both enabled, consistent with bundled ffmpeg. Selecting `Mp3Option` updated the selector to "MP3 (.mp3)" (OCR).
- Honest-limits text verbatim includes: user-initiated/pre-download only, no automatic extraction, UI shortcut to existing audio-only state / shipped download path, no new muxer/probe/download path, conversion already shipped via bundled ffmpeg + DashMuxer.ExtractAudio, the m4a-bytes-to-.mp3 filename limitation when ffmpeg is unavailable, DRM refusal with no bypass, no mid-download switching, default behavior when not invoked or master off.

Interaction verified: format selector opened and MP3 selected via UIA item; panel closed via UIA `Close` button (`dismissed`, window closed). No download was started in this UI observation — invocation with a real stream is the REAL-ENGINE DP package's job.

Per-DP verdicts:
- **DP-01 (quick-action button displayed): PASS** — UIA `AudioQuickActionButton` "Extract audio".
- **DP-02 (format selector displayed): PASS** — UIA `AudioFormatSelector`, M4A/MP3 items both selectable.
- **DP-03 (status display): PASS** — UIA `AudioStatusDisplay` "Ready — choose a format, then Extract audio."
- **DP-04 (honest-limits text verbatim): PASS** — UIA `AudioHonestLimits` full §2.5 text + OCR.
- **DP-05 (master enable/disable toggle): PASS** — UIA `AudioMasterToggle` CheckBox "Enable audio quick action".
- **DP-06 (context-menu entry): PASS** — `PANEL-AUDIO-EXTRACT-MENU` invoked from Advanced Panels opened the panel.

Capture time post-dates the last UI edits. No self-acceptance; owner acceptance pending.
