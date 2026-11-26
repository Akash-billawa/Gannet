# DP-79-04 — RESTART-FRESH refused on active — observed

Real bundled aria2 1.37.0 available; this leg is API-level (no UI affordance for a `dir`-changing
profile in the single F15 panel). Disposable profile. Evidence: `integration/closure079b.json`.

Switch to a profile with `dir=C:\fresh-only` (RESTART_FRESH by F7 classification):
- `dp79_04_applied=0`, `dp79_04_deferred=1`, `dp79_04_changed_keys=[]` — the path option was never
  sent to the active engine, routed to next-add instead.

Verdict: **CLOSED — PASS**.
