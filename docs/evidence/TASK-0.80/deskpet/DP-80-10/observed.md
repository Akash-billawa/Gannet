# DP-80-10 — Doctor sees seeding state — observed (2026-11-19)

Evidence: `integration/dp80pending.json`.

`DoctorEvaluator` with `State=Seeding`, `SeedingNoUploadFor=12 min` → diagnosis
`seeding_stalled` with `autonomySuggestion=Suggest`; no generic `swarm_tracker` stall diagnosis for
the completed payload, and F21 does not auto-pause on it (read-only).

Verdict: **PASS**.
