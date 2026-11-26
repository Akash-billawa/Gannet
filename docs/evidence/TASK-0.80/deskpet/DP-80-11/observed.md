# DP-80-11 — profile switch preserves Locked seed goal — observed (2026-11-19)

Evidence: `integration/dp80pending.json`.

Locked per-torrent goal ratio=3.0 via F8 store; profile default ratio=1.0 set; profile-driven
`Set` refused (`refused=true`); `Resolve("a", "builtin-full-speed")` stayed at 3.0. F8 precedence
`Locked > Set(user) > Rule > Profile > Default` holds for seed goals.

Verdict: **PASS**.
