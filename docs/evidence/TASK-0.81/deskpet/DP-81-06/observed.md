# DP-81-06 - latency ignored for -j - observed

Pin ResolverMaxConcurrent_LatencyIgnoredJournalsSkipped verifies a latency SOFT provider contributing -j is ignored and caps.ignored_contributor is journaled. Verdict: PASS (SYNTHETIC + pin).
Tier normalization (Q-81-07): Evidence tier: API. Reason: latency-ignored-for -j is not user-observable; proven by the resolver pin + caps.ignored_contributor journal entry.
