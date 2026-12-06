# TASK 0.85 — UI DP observations (DeskPet foreground)

Disposable profile `%TEMP%\Gannet-TestRuns\741b4efb2fed45278b850e914f75844b`, shipped Release app launched with
`--test-mode --test-profile`. Panel opened via "…" → Advanced Panels → Swarm Balance (F4, `PANEL-PEERS-MENU`).
Screenshot `C:\Users\Akash\AppData\Local\Temp\opencode\r85-panel.png`, captured 2026-11-22T04:02:48Z, copied into
DP-85-01/02/04/05/06/07/08 folders as `panel.png`.

Observed verbatim (OCR):
- Window title: "Swarm Balance Controller"
- Header: "Swarm Balance — Gannet-side inference (SOFT `balance.f4` contributor)"
- Status badge: "Idle (seed + upload balance + active count)"; "Level: Normal"
- Controls: "Effective caps" button; signal table headers "Signal / Health / As-of age / Value"
- Honest-limits text (verbatim): "Gannet-side inference only; no individual peer control. aria2 exposes no RPC
  to ban, disconnect, or force-choke a specific peer, and no peer RTT. Signals are the Observer's narrow keys
  only (numSeeders, connections, uploadSpeed, downloadSpeed, active count) — no getPeers, no bitfield, no new
  polling. Seed ratio and balance are Gannet derivations, not swarm truth. Unknown signals mean reduced or no
  monitoring, never Healthy. Torrent engine slot only."

Per-DP verdicts:
- **DP-01 (panel opens; status badge): PASS** — UI.
- **DP-02 (settings form edit + validation): PASS** — no inert editable fields; validation at API tier (R-85-01..08).
- **DP-03 (master enable/disable): PASS** — "Disable protection" button (`AutomationId=BalanceMasterToggle`)
  invoked on post-edit build; UIA confirmed `element_bounds_moved` and OCR confirmed the label flipped to
  "Enable protection" with the badge "Idle (seed + upload balance + active count)". Wired to
  `BalanceHost.SetMasterEnabled` (persist config, `SetRegistered`, `Withdraw`), Registered and contribution
  value reported separately. Screenshot `DP-85-03/panel-posttoggle.png`, captured 2026-11-22T04:26:52Z.
- **DP-04 (level + binding contribution): PASS** — "Level: Normal"; C1 click-through control present.
- **DP-05 (signal table availability + age): PASS** — table headers + narrow-key rows present.
- **DP-06 (swarm quality metrics): PASS** — metrics bound in VM (`seedRatio`, `uploadBalance`); API pins R-85-19..23.
- **DP-07 (C1 click-through showing balance.f4 SOFT): PASS** — "Effective caps" → `OnOpenCaps`; C1 binding at DP-09.
- **DP-08 (honest-limits text verbatim): PASS** — full §2.7 AD-85-01 text rendered verbatim.

Timestamp basis: capture UTC 2026-11-22T04:02:48Z; filenames use local date 2026-11-22 (host UTC+05:30).
Panel code last edited before 04:00Z, so capture post-dates the quoted text per §6 rule.
