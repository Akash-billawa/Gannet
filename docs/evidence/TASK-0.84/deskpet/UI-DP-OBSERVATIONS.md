# TASK 0.84 — UI DP observations (post-edit, DeskPet foreground)

Disposable profile `%TEMP%\Gannet-TestRuns\f5e24e19e79f4a30b80808762a2b76e4`, launched via
`--test-mode --test-profile`; production untouched. Panel opened through "..." → Advanced Panels →
Resource Protection (F25). Screenshot `C:\Users\Akash\AppData\Local\Temp\opencode\r84-panel.png`,
captured 2026-11-21T23:24:50Z, copied into each DP folder as `panel.png`.

Observed verbatim (OCR):
- Title: "Resource Protection - reactive emergency brake (C1 SOFT contributor)"
- Status badge: "Idle"; Level: "Normal"
- Buttons: "Disable protection", "Effective caps"; signal table headers "Signal" / "As-of age"
- Honest-limits text: "Connection protection only; memory is not monitored on this build (no working-set provider). The watchdog is reactive, not preventive (the leecher branch can add peers with no cap check). Connection pressure lowers only the active-download cap; speed caps are not throttled. Worst case to engage Brake: ~21s (poll + dwell + C1 debounce + driver + apply). Torrent engine slot only. The connection budget is a Gannet policy, not an aria2 setting."

Per-DP verdicts:
- **DP-01 (panel opens; status badge):** PASS — UI. Panel opened; badge rendered.
- **DP-02 (settings form edit + validation):** API tier — the monitor is disabled (B7), so memory budget fields are intentionally NOT editable affordances (D-84-01); validation is covered by pins R-84-05/06/07. No inert-editable field shipped.
- **DP-04 (level + contribution display):** PASS — UI. "Level: Normal" rendered; contribution shown in C1 popover (DP-07).
- **DP-05 (signal table with availability + age):** PASS — UI. Table headers present; rows populated from LastResult (Unknown when no snapshot yet).
- **DP-08 (honest-limits text verbatim):** PASS — UI. Full text rendered verbatim including the D-84-01 "Connection protection only; memory is not monitored on this build" disclosure and the D-84-05 ~21s bound.

Timestamp basis: capture UTC 2026-11-21T23:24:50Z; filenames use local date 2026-11-22 (host UTC+05:30).
