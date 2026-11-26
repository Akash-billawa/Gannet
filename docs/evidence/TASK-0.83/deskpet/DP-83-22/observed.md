# DP-83-22 — Kleene truth tables + Unknown never fires

Tier + reason: **API** — pure three-valued logic with no UI affordance and no engine state; the honest tier is the pin suite.

Verdict: **PASS**. Pins R-83-15 (All truth table), R-83-16 (Any), R-83-17 (Not(Unknown)=Unknown), R-83-18 (fire only on True, Unknown → no fire with reason `unknown_fact`) verify Kleene.All/Any/Not and the fail-safe combination. Reviewer constraint: "absence of evidence is Unknown, never a permission and never a zero" — encoded in TriBool/Kleene (Core/Rules/TriBool.cs). Evidence: Task083RulesTests.cs (44 pins). Timestamp 2026-11-22.
