# DP-81-08 - HARD immediate apply - observed

Pin Debounce_HardImmediateNoStabilityWindow passes; live081.json shows the resolver-produced apply reached the real engine with read-back 1000000 and status=applied. Verdict: PASS (SYNTHETIC + real engine).
Tier normalization (Q-81-07): Evidence tier: REAL-ENGINE. Reason: HARD immediate apply is verifiable on the real bundled engine via getGlobalOption read-back (integration/live081.json, status=applied, readback=1000000).
