# deepseek.review — DP-81-02 (pre-run, HARD ceiling + SOFT-lowers)

Transcript: `review-transcript.txt`.

- claim: HARD 0 = no ceiling (not no contribution); SOFT cannot raise above MEDIUM.
- manual_check: pins `Semantics_ZeroDistinction_HardIsNoCeiling`, `Resolver_SoftCannotRaiseAboveMedium`,
  `Resolver_HardCeilingAppliesBelowCombined` pass; `integration/live081.json` composed 1M with SOFT binding.
- decision: CONFIRMED. `expected_failure_class = semantics_hard_zero_or_soft_raise` recorded in
  `deskpet/DP-81-02/observed.md`.
