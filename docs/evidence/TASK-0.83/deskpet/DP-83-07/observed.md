# DP-83-07 — Effective caps click-through

Tier + reason: **UI** — the "Effective caps" affordance exists; observed with DeskPet foreground.

Verdict: **PASS**. Clicking "Effective caps" on the Rules panel opened the "Effective caps" popover window (hwnd captured, new_window_opened signal). The popover is the existing 0.81 C1 read-only surface; `rules.f18` appears as a contributor only when registered and carrying a non-zero value (0 = no contribution per §2.7, so on an empty ruleset it is omitted — consistent with R-83-40). Labels follow §1.4 (peer counts connected-only, ratio Gannet-computed).

Timestamp: 2026-11-22. Mode: foreground.
