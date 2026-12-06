# DP-78-04 — queue order unchanged after RESTART-RESUME — observed

The first hard invariant (the queue invariant). Real-engine proof in `integration/real-engine.json`;
journal-field proof in the `DP7804_PositionRestorerJournalsRealPreRestorePosition` unit pin.

## DeepSeek 2026-11-19 clarification (a/b/c)

DeepSeek accepted DP-78-04 as "substantial but needs one clarification" because the report said
`from_pos=to_pos=2`. Answering the three questions directly:

- **(a) Was POS_SET called manually by the harness or produced by the RESTART-RESUME flow?**
  In the real-engine harness, the front jump was produced **manually via `changePosition(gid,0,POS_SET)`**
  to deterministically reproduce the T3 trap (aria2 1.37.0 does not reliably front-jump on pause in
  this config — the same finding as R-77-03). In production the equivalent POS_SET is issued by
  `PositionRestorer.Restore`, invoked after each RESTART-RESUME by `QueueService.RestoreAfterResume`.
- **(b) Was the actual engine position before the restorer = 0 or 2?**
  **0.** The harness asserted `front_jump_reproduced=true` (the target was at index 0 of
  `tellWaiting` before the restore), then POS_SET back to 2 restored order exactly
  (`order_restored=true`). The front-jump distance was real: 0 → 2.
- **(c) Does `settings.restart_resume{position_restored_count}` reflect torrents whose position
  actually changed or restarter runs?** It reflects successful restorer runs (one per eligible
  torrent), which is the correct batch count. But the **position.restored event's `from_pos` field
  was defective**: `PositionRestorer.Restore` read the engine position *after* calling
  `changePosition`, so `from_pos` always equalled `to_pos` and the journal could not distinguish a
  genuine restore from a no-op. This is DeepSeek's case **(c) — a real journal observation defect**.

## Fix applied

`src/Gannet.Core/Queue/QueueRules.cs` now captures the engine's actual position via `readWaiting()`
**before** the POS_SET, so the journal records the genuine front-jump distance. New unit pin
`DP7804_PositionRestorerJournalsRealPreRestorePosition` injects an engine order with the torrent at
index 0 (post-pause front) and asserts the journal emits `from_pos=0, to_pos=2`. Suite green.

## Outcome

Case (c) fixed → **DP-78-04 PASS**: the queue invariant holds (order unchanged after RESTART-RESUME),
and the audit trail now records the true `from_pos → to_pos` so future DPs can trust it.
