# DP-83-26 — Snapshot immutability / single timestamp

Tier + reason: **API** — internal contract of the composite snapshot; no affordance.

Verdict: **PASS**. Pin R-83-09 verifies RuleSnapshot is an immutable frozen composite with a single BuiltAtUtc timestamp; the five auxiliary facts carry per-fact provenance (ratioAsOf, privacyAsOf, laneAsOf, holdReasonAsOf, engineRunning derived) and two-level staleness (core age > max ⇒ global no-action; auxiliary stale ⇒ that fact Unknown). Reviewer PC-83-03 fully encoded. Evidence: Task083RulesTests.cs, RuleSnapshot.cs. Timestamp 2026-11-22.
