# DP-80-09 — queue regression (0.77) with F21 present — observed (2026-11-19)

Real bundled aria2 1.37.0, 5 torrents, `-j=2`. Evidence: `integration/dp80pending.json`.

- Paused a waiting torrent, resumed, ran F5 `PositionRestorer` through the same seam F21 uses.
- `position.restored {reaadm_id=reaadm-1, from_pos=1, to_pos=1, cause=resume_restore}` journaled.
- `tellWaiting` order before/after identical (`order_unchanged=true`); no spurious `changePosition`
  calls from F21 outside the seed-resume path (pin `F21_NoChangePositionOutsideSeedResume`).

Verdict: **PASS** — F21 did not regress 0.77's T3 queue invariant.
