# TASK 0.88 — UI DP observations (DeskPet foreground)

Disposable profile `%TEMP%\Gannet-TestRuns\327208dfd95c4f609b2b2c6de8a1cf14`. App built from the same source but launched from an alternate build output (`%TEMP%\opencode\r88ui-build\Gannet.Shell.exe`) to avoid file locks held by the engine-evidence run — disclosed, no different composition. A user-owned production Gannet process was present and was NOT touched. PANEL-SWARM opened via "…" → Advanced Panels → Swarm Recovery. Captures: `r88-panel.png` 2026-11-22T07:51:24Z, `r88-panel2.png` 07:52:16Z, copied into DP-88-01..06 folders.

Observed verbatim (OCR):
- Window title "Swarm Recovery"; header "Swarm Recovery — Gannet stall heuristic (Gate-routed actuation)"
- "Stall indicator: cannot determine"; "Recovery status: no recovery"; "Re-evaluate now"; "Private and Unknown-privacy torrents are never auto-recovered."
- "Recovery history (change-only)" DataGrid with columns Time / Action / Verdict / Reason (UIA `SwarmRecoveryHistory`)
- Master toggle "Disable swarm recovery" (UIA `SwarmMasterToggle`)
- Honest limits verbatim, including: "Stall detection is a Gannet heuristic over Observer narrow keys, not tracker-failure truth"; "Tracker recovery appends Gannet fallback trackers to the torrent's embedded announce list; it never removes embedded trackers"; "PEX/LSD are global add-time options and are advisory only — F2 never toggles them per torrent"; "Recovery is restart-scoped and Gate-budgeted (300 s cool-down, 6/day)"; and the DHT CANNOT advisory.

Interactions verified (DeskPet foreground): master toggle invoked → state moved (outcome `moved`, region hash delta) and label flipped; invoked again → state moved, label restored. "Re-evaluate now" invoked → state moved (display-only; no recovery triggered).

Per-DP verdicts:
- **DP-01 (stall indicator): PASS** — UIA/OCR "cannot determine" (Unknown never asserted as stalled).
- **DP-02 (recovery status + affordance): PASS** — UIA `SwarmRecoveryStatus` + `SwarmRefresh` (Invoke), invoked.
- **DP-03 (private restriction shown): PASS** — "Private and Unknown-privacy torrents are never auto-recovered" rendered verbatim.
- **DP-04 (honest-limits verbatim): PASS** — full §2.6 disclosure including AD-88-01/02 caveats and DHT CANNOT.
- **DP-05 (recovery history): PASS** — UIA `SwarmRecoveryHistory` DataGrid with four columns.
- **DP-06 (master toggle): PASS** — UIA `SwarmMasterToggle` invoked twice, both moves verified.

No separate live-row badge exists for this feature; stall indicator is in the PANEL-SWARM panel. Capture times post-date the last UI edits, per §6 rule.
