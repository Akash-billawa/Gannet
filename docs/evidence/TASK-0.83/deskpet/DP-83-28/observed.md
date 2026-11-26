# DP-83-28 — Guards: AT-01 / factory mem / hint / AT-13

Tier + reason: **API** — byte- and string-equality assertions on source files and model constants; no affordance.

Verdict: **PASS** (after full-gate re-run). Pins R-83-68 (AT-01 golden maps byte-equal), R-83-69 (factory follow-torrent=mem + exact hint), R-83-72 (AT-13 no automation-id rebind: PANEL-RULES allocated a new id only), plus R-83-70 (no polling loop, 0 RPC) and R-83-71 (no new hold reasons / no lane mutation). Full 64-hex SHA256 list archived at build/binding-hashes.txt (D-83-05). Verbatim AT-01 hint: "Unlimited upload can slow your downloads. Consider capping it at about 70-80% of your line speed." Evidence: Task083RulesTests.cs. Timestamp 2026-11-22.
