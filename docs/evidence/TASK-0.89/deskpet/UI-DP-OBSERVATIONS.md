# TASK 0.89 — UI DP observations (DeskPet foreground)

Disposable profile `%TEMP%\Gannet-TestRuns\02c8f80de2054e06b5cf5507ed093b92`. App built from the same source but launched from an alternate build output (`%TEMP%\opencode\r89ui-build\Gannet.Shell.exe`) to avoid file locks held by the engine-evidence run — disclosed, no different composition. PANEL-VPN opened via "…" → Advanced Panels → VPN Guard. Captures: `r89-panel.png` 2026-11-22T09:00:41Z, `r89-panel2.png` 09:01:06Z, copied into DP-89-01..06 folders.

Observed verbatim (OCR):
- Window title "VPN Guard"; header "VPN Guard — event-driven adapter binding (Gate-routed actuation)"
- "cannot determine" status; "Auto-pause on adapter loss"; "Auto-resume on restore"; "Adapter history"; "Disable VPN guard"; "Apply binding (engine restart)"
- Honest limits verbatim: "Unknown state fails safe as Unbound: no auto-resume, no new starts, never presented as bound"; "--interface, disable-ipv6 and listen-port are GLOBAL engine-startup options; changing one requires a Gate-routed FULL engine restart (new PID, >1 s), which pauses all torrents — not instant"; "The 200 ms killswitch is NOT achievable in v1: aria2 1.37.0 exposes no socket-close RPC and Gannet does not wrap forcePauseAll; closure is process-level via the engine restart"; "No per-torrent interface binding and no real-time traffic or IP-leak monitoring".

Interaction verified: master toggle invoked via UIA `VpnMasterToggle` → outcome `moved`, label flipped to "Enable VPN guard" and status changed to "disabled" (OCR).

Per-DP verdicts:
- **DP-01 (adapter selector): PASS** — UIA `VpnAdapterSelector` ComboBox rendered (adapter list from SystemNetworkAdapterInspector).
- **DP-02 (bound status indicator): PASS** — UIA `VpnBoundStatus`, "cannot determine" (Unknown never rendered as bound).
- **DP-03 (auto-pause/resume toggles): PASS** — UIA `VpnAutoPauseResume` / `VpnAutoResumeCheck` CheckBoxes rendered.
- **DP-04 (honest-limits verbatim): PASS** — full §2.6 disclosure incl. 200 ms CANNOT and >1 s engine restart.
- **DP-05 (adapter history): PASS** — UIA `VpnAdapterHistory` DataGrid with Time / Adapter / State / Action columns.
- **DP-06 (master toggle): PASS** — UIA `VpnMasterToggle` invoked, state moved, label + status verified post-interaction.

Capture times post-date the last UI edits, per §6 rule.
