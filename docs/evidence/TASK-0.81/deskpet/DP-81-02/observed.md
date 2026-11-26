# DP-81-02 - user explicit is a ceiling - observed

Resolver pins Resolver_HardCeilingAppliesBelowCombined / DoesNotRaiseAboveCombined; real-engine harness live081.json composed HARD=4M + MEDIUM=2M + SOFT=1M -> effective 1M with binding=watchdog (SOFT). Hard-as-ceiling semantics verified by pins. Verdict: PASS (SYNTHETIC + pins).

DeepSeek pre-run review (deepseek/review-transcript.txt): expected_failure_class = semantics_hard_zero_or_soft_raise. Failing assertions: getGlobalOption(max-overall-upload-limit)==0 after HARD 2M->0 with no other contributors; caps.computed{effective=2097152,binding=MEDIUM} for MEDIUM=2M / SOFT=4M.

Tier normalization (Q-81-07): Evidence tier: API. Reason: weighted HARD/MEDIUM composition has no standalone user input control; semantics proven by resolver pins + real-engine harness (integration/live081.json), using the spec-defined SyntheticContributorProvider (spec 1.1/P-81-07), not a fixture fake.
