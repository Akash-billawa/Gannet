# DP-80-06 — pause/resume seed with queue restoration — observed (2026-11-19)

Real bundled aria2 1.37.0 harness `dp80live`. Evidence: `integration/dp80live.json`.

- Pause seed through Gate: `paused=true`; `seed.paused` journaled.
- Resume seed through Gate with PositionRestorer seam: `resumed=true`,
  `position_restored=true`; `seed.resumed{position_restored}` journaled.
- `tellWaiting` order before and after the pause/resume was identical (`order_unchanged=true`) —
  the seed did not jump ahead of the queue (T3 trap mitigated).

Verdict: **PASS — pause/resume through Gate, PositionRestorer fires, queue order stable.**

DeepSeek DP-80-16 review recorded `expected_failure_class=controller` (F21 wiring of F5's
`PositionRestorer`) and the missing event `position.restored{from_pos,to_pos,cause=seed_resume}`:
`deepseek/review-DP-80-16.md`.
