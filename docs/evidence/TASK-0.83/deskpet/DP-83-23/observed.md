# DP-83-23 — errorCode Unknown while running

Tier + reason: **API** — requires controlled fact absence; an injected snapshot is the honest tier (no per-torrent engine state needed to prove the fact-resolution rule).

Verdict: **PASS**. Pin R-83-12 verifies `RuleSnapshotBuilder.ErrorCodeAvailability`: only raw aria2 status ∈ {paused,error,complete,removed} grants True; "active","waiting","stalled","probing" and null ⇒ Unknown. Includes the reviewer's discriminating "stalled but still active in aria2" case (C-83-02): a derived `stalled` label never grants availability on its own. Evidence: Task083RulesTests.cs. Timestamp 2026-11-22.
