# DP-80-07 — force-stop seed on private tracker — observed (2026-11-19)

Evidence: `integration/dp80pending.json`.

`SeedController.ForceStopSeed` with `isPrivateTorrent=true, Automatic`: refused
(`gate.decision reason=ask-first-required`), `remove_calls=0` — no engine mutation. Force-stop on
non-private torrents succeeded earlier with `payload_preserved=true` and no `.aria2` deletion
(DP-80-04). Journal `seed.stopped{reason=user_force}` on the allowed path.

Verdict: **PASS** — AskFirst honoured, no removal before confirmation, payload preserved.
