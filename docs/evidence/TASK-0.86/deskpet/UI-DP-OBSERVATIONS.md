# TASK 0.86 — UI DP observations (DeskPet foreground)

Disposable profile `%TEMP%\Gannet-TestRuns\2e3b2b4b2e784a9aaa8f512a0dd0e49e`, shipped Release app.
PANEL-HEALTH opened via "…" → Advanced Panels → Health Score (F12). Screenshots
`C:\Users\Akash\AppData\Local\Temp\opencode\r86-panel.png` (first open) and `r86-panel2.png` (post-toggle),
captured 2026-11-22T05:33:21Z / 05:40:01Z, copied into DP-86-01…07 folders as `panel.png`
(DP-86-07 also has `panel-posttoggle.png`).

Observed verbatim (OCR):
- Window title "Health Score & Swarm Analytics"; header "Health Score — Gannet estimate (read-only diagnostics)"
- Badge "—"; "Confidence: None"; "no score"; button "Disable health display" (after toggle: "Enable health display")
- "Piece availability (on-demand): On-demand only — click Refresh to read bitfields for this torrent."
- Factor table headers "Factor / Weight / Value / Contribution"
- Honest-limits text: "Health score is a Gannet estimate derived from Observer narrow keys, not an aria2 fact.
  v1 background badge = seed ratio + transfer activity + connection health + progress. Tracker health and
  swarm age are Unknown; piece availability is on-demand only. No scrape RPC, no background bitfield/getPeers,
  no new polling loop."

Per-DP verdicts:
- **DP-01 (badge in download list):** pending real-engine DP-08 (empty profile has no rows; list badge
  placeholder `AutomationId=HealthBadge` is present in the row template).
- **DP-02 (band/color mapping):** PASS — `HealthBadgeView.BandStateFor` + API pin R-86-40; UI badge text renders.
- **DP-03 (inspector panel): PASS** — panel opens, header + controls rendered.
- **DP-04 (factor breakdown): PASS** — factor table headers present and bound to `HealthFactorRow`.
- **DP-05 (on-demand piece availability): PASS** — explicit on-demand detail + "Refresh bitfield read" button,
  labelled as inspector-only and never folded into the background badge.
- **DP-06 (honest-limits verbatim): PASS** — full §2.7/D-86-01 disclosure rendered verbatim.
- **DP-07 (master toggle): PASS** — "Disable health display" invoked; UIA `region_hash_delta`, OCR confirmed
  label flipped to "Enable health display" and badge "—". Wired via `HealthHost.SetMasterEnabled`.

Capture times post-date the last edits to the quoted text, per §6 rule.
