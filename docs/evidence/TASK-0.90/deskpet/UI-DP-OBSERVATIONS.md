# TASK 0.90 — UI DP observations (DeskPet foreground)

Disposable profile `%TEMP%\Gannet-TestRuns\0bed2017383545148579a9de8683d3b3`. App built from the same source but launched from an alternate build output (`%TEMP%\opencode\r90ui-build\Gannet.Shell.exe`) to avoid file locks held by the engine-evidence run — disclosed, no different composition. A user-owned production Gannet process was present and was NOT touched. PANEL-SCANNER opened via "…" → Advanced Panels → Antivirus Scanner (the menu item is scrolled below the visible area; it was located by its UIA `AutomationId=PANEL-SCANNER-MENU` and invoked at the item's top edge). Captures: `r90-panel.png` 2026-11-22T10:38:06Z, `r90-panel2.png` 10:38:42Z, copied into DP-90-01..06 folders.

Observed verbatim (OCR):
- Window title "Antivirus Scanner"; header "Antivirus Scanner — post-completion, Gate-routed actuation"
- "Quarantine: none"; "Restore selected"; "Custom command:"; "Quarantine dir."; "Disable scanner"; "Approve quarantine for selected torrent"
- Honest limits verbatim: "F24 scans post-completion, not on-access — there is no real-time engine hook"; "Quarantine is a MOVE, never a delete: the file leaves its original path but remains recoverable through user-initiated restore"; "Quarantine requires a recorded per-torrent opt-in; it is never automatic"; "The shared Gate governs (daily cap 6, cool-down 300 s): config values are advisory hints that may only tighten it"; "Custom commands use an allowlist of tokens and ProcessStartInfo.ArgumentList with no shell; only & | < > are rejected"; "An Unknown scan result (timeout/error) is never clean, and the file stays held".

Interaction verified: master toggle invoked via UIA `ScannerMasterToggle` → outcome `moved`, label flipped to "Enable scanner" and status changed to "disabled" (OCR).

Per-DP verdicts:
- **DP-01 (scan status): PASS** — UIA `ScannerScanStatus` rendered; "no scan" / status field present.
- **DP-02 (quarantine status + restore affordance): PASS** — UIA `ScannerQuarantineStatusRestore` + `ScannerRestoreButton` (Invoke).
- **DP-03 (custom scanner config): PASS** — UIA `ScannerCustomScannerConfig` Edit rendered.
- **DP-04 (honest-limits verbatim): PASS** — full §2.6/§2.9 disclosure incl. MOVE-only, opt-in, Gate limits, allowlist, no real-time hook.
- **DP-05 (master toggle): PASS** — UIA `ScannerMasterToggle` invoked twice-state verified (label + status flipped).
- **DP-06 (quarantine directory config): PASS** — UIA `ScannerQuarantineDirectoryConfig` Edit rendered.

Capture times post-date the last UI edits, per §6 rule.
