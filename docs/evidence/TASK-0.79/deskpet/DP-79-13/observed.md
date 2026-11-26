# DP-79-13 — queue regression (0.77) — observed

Specific per-DP reason (not a group residual): this regression was **replayed in this task** as
P-79-06 (R-77-03 re-verification), which is exactly the DP-77-01 sequence. Evidence:
`build/dp7701-reverify.json` and `build/P-79-06.md`.

- Real bundled aria2 1.37.0, 7 real torrent descriptors, `--max-concurrent-downloads=2`.
- Fixed `PositionRestorer` re-run: `from_pos=3`, `to_pos=3` (X=Y) — front jump not reproducible
  naturally on this engine/config. Mitigation primitive remains proven by DP-78-04's manual
  POS_SET 0→2 real restore.
- No queue-order regression from the F9 code: `Task079PinTests.Queue_OrderUnchangedAfterSwitch`
  asserts a switch emits no `queue.reordered` events; the 0.79 switch touches only F7 appliers.

Verdict: **CLOSED — PASS as regression check**; R-77-03 remains OPEN as the honest engine-behavior
caveat (owner acceptance carried), exactly as DeepSeek's verdict specified.
