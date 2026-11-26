# DP-81-07 - MEDIUM oscillation debounce - observed

soak/DP-81-13.json: 200 oscillations over 100 simulated seconds produced 0 applied events and 200 debounce_hold events - no apply storm. Verdict: PASS (SYNTHETIC).

DeepSeek post-run review (deepseek/review-transcript.txt): expected_failure_class = debounce_vs_throttle. Debounce signature (applies=0, debounce_holds=200); throttle signature (~20, 0). Any nonzero caps.applied with debounce_holds=0 is the throttle tell.

Tier normalization (Q-81-07): Evidence tier: API (injectable-clock soak). Reason: debounce stability is not directly user-observable; proven by the 200-oscillation / 100 s soak (soak/DP-81-13.json) + the trailing-emit harness (integration/DP-81-07-convergence.json).
