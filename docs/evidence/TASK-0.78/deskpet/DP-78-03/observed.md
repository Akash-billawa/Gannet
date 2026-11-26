# DP-78-03 — apply-to-running count is real — observed

The second hard invariant. Proven on a real aria2c 1.37.0 engine (`integration/real-engine.json`).

- 6 torrents added; `--pause=true` so jobs sit in `tellWaiting` (deterministic enumeration).
- `count_is_enumeration = true`: waiting (5) + active (0) == total added (6).
- Eligible set enumerated from the waiting list with exclusions:
  - Locked skipped = 1
  - in-flight magnet skipped = 1
  - paused skipped = 1
  - eligible count = 2
- `count_not_heuristic = true`: eligible == (waiting − locked ∪ inflight ∪ paused).

Unit pins: `RestartResume_CountExcludesLockedOverrides`, `RestartResume_CountExcludesInflightMagnets`,
`RestartResume_CountsSeedingForSeedOptions`, `BatchApply_CountPreviewMatchesActual`.

The count is an enumeration from `tellActive`/`tellWaiting`, never an estimate.
