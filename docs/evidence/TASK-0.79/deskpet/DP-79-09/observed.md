# DP-79-09 — active profile survives restart — observed

Active profile set to `imp-ok`, `ProfileStore` disposed, a fresh `ProfileStore` opened on the same
SQLite file (simulated process restart). Evidence: `integration/closure079b.json`.

- `dp79_09_active_after_restart=imp-ok`.

Unit pin `ProfileStore_SurvivesRestart` covers the same seam deterministically.

Verdict: **CLOSED — PASS**.
