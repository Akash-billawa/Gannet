# TASK 0.91 — UI DP observations (DeskPet foreground)

Disposable profile `%TEMP%\Gannet-TestRuns\b3099b08c2184134b9bc41dee2f5e827`. App built from the same source but launched from an alternate build output (`%TEMP%\opencode\r91ui-build\Gannet.Shell.exe`) to avoid file locks held by the engine-evidence run — disclosed, no different composition. A user-owned production Gannet process was present and was NOT touched. PANEL-VARIANT-PICKER opened via "…" → Advanced Panels → Stream Variant Picker; the menu item was scrolled below the visible area on first attempts and was finally invoked by its UIA `AutomationId=PANEL-VARIANT-PICKER-MENU` once it was in view. Capture: `r91-panel.png` 2026-11-22T12:32:46Z, copied into DP-91-01..06 folders.

Observed verbatim (OCR):
- Window title "Choose stream variants"; AutomationId `PickerDialog`
- "Audio tracks" / "Subtitle tracks" lists; "Direct audio extraction (reuses existing path)"; "no selection"; "Use selection"; "Use default"
- Honest limits: "Variant selection is user-initiated and pre-download only — there is no automatic selection and no mid-download switching (aria2/yt-dlp cannot switch a running stream)"; "The picker reads only metadata the existing DASH/HLS parser exposes: DASH audio has no language/label in the current model, and HLS exposes no TYPE=SUBTITLES/NAME/LANGUAGE/AUTOSELECT".

Interaction verified: "Use default" invoked via UIA `PickerDefaultButton` → outcome `dismissed` (window closed, modal removed); this is the no-selection path that applies existing default behavior. A DeskPet emergency stop from an external Pause keypress was resumed with explicit safety acknowledgment before UI work.

Per-DP verdicts:
- **DP-01 (picker dialog shown): PASS** — UIA `PickerDialog` rendered.
- **DP-02 (audio track list): PASS** — UIA `PickerAudioTrackList` List rendered.
- **DP-03 (subtitle track list): PASS** — UIA `PickerSubtitleTrackList` List rendered.
- **DP-04 (selection display): PASS** — UIA `PickerSelectionDisplay` "no selection".
- **DP-05 (audio extraction toggle): PASS** — UIA `PickerAudioExtractionToggle` CheckBox, label "reuses existing path".
- **DP-06 (honest-limits verbatim): PASS** — §2.7 disclosure incl. no auto-selection, no mid-download switching, DASH/HLS metadata limits.

Capture time post-dates the last UI edits, per §6 rule.
