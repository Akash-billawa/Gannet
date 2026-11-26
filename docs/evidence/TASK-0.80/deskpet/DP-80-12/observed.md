# DP-80-12 — unlimited seeding warning — observed (2026-11-19)

Evidence: `integration/dp80pending.json`.

Added goal `SeedUntilIStop` (ratio=0.0, seed-time=0): warning required on first evaluation
(`first=true`), not repeated after acknowledgement (`repeat=false`) — the flag persists in the
`seed_goals` row. Exact message: "This torrent will seed indefinitely. Private trackers may require
a minimum ratio — check your tracker rules." Journal `seed.unlimited_warning`.

Verdict: **PASS**.
