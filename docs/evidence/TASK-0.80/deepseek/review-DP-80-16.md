# deepseek.review — DP-80-16 (post-run log gap + classification)

- claim: If `PositionRestorer` does not fire after seed-resume, `position.restored` is absent and
  `seed.resumed{position_restored=false}`; `tellWaiting` order changes (T3 applies to seeds).
- manual_check: DP-80-06 live run — `position_restored=true`, `tellWaiting` order unchanged
  (`integration/dp80live.json`).
- decision: CONFIRMED. `expected_failure_class=controller` — a missing F5 restorer call in
  `SeedController.ResumeSeed` is F21 wiring; restorer-to-wrong-index would be queue (F5).
