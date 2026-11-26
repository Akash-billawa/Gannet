# DP-81-12 - crash recovery reconciliation - observed

Pins Recovery_OnStartMatchedNoOp / MismatchReapplies / JournaledReconciled pass; live081.json shows reconcile matched after apply. Verdict: PASS (SYNTHETIC + pins).
Tier normalization (Q-81-07): Evidence tier: REAL-ENGINE + API. Reason: crash-recovery reconciliation is read back from the engine/persisted last_applied; proven by reconcile pins + live081.json reconcile=matched.
