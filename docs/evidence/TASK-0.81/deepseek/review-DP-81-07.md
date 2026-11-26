# deepseek.review — DP-81-07 (post-run, debounce vs throttle)

Transcript: `review-transcript.txt`.

- claim: debounce signature `(applies=0, debounce_holds=200)`; throttle signature `(~20, 0)`.
- manual_check: `soak/DP-81-13.json` — 200 oscillations, applied_events=0, debounce_holds=200.
- decision: CONFIRMED. `expected_failure_class = debounce_vs_throttle` recorded in
  `deskpet/DP-81-07/observed.md`.
