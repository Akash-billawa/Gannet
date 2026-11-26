# DP-80-08 — bt-seed-unverified warning — observed (2026-11-19)

Evidence: `integration/dp80pending.json`.

`SeedUnverifiedGuard.Evaluate(..., true)` → `Warning=true` with the exact message
"Seeding without hash verification — the payload may be corrupt."; `seed.unverified_warning`
journaled once; no auto-disable (guard is read-only apart from the journal).

Verdict: **PASS**.
