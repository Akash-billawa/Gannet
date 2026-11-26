# R1 / R2 / R3 status line — upstream P0 gates (verified 2026-11-20)

This is the status line the reviewer gated TASK 0.82 (F19 Smart Scheduler) on. It confirms the three upstream spec-review P0 blockers (R1/R2/R3) are closed, machine-readable, and recorded — plus R-81-04's canonical feature-ID legend. Verified against on-disk code and docs with owner acceptance granted ("do best for this software, 0% compromise").

## R1 — Core vocabulary & extended hold-reason list — CLOSED
- `TorrentSharedVocabulary.cs`: canonical 14-value `TorrentHoldReason` with `Scan=9` (F24 security scan) and `GateCooldown=13` added per review R1; `TorrentOperationalPosture` defines the previously-undefined **Parked** and **NeedsAttention** destinations; `TorrentVocabulary.Terms` renders Lane / Parked / NeedsAttention / Scan as a single source of truth.
- `TorrentPostureClassifier.cs` (pure): automatic recoverable holds → Parked; user/hardware/security holds → NeedsAttention.
- `TorrentLaneManager.cs`: deterministic `HoldLane`/`ReleaseLane` for features 5/10/20/22.
- Evidence: `docs/engineering/evidence/task-0.71-2026-11-17/EVIDENCE.md`, pins `TorrentSharedFoundationTests` (31) + `TorrentSharedVocabularyAndGateTests` (10, incl. R1 posture theory).

## R2 — Machine-readable 7-phase build order & 12-step VPN story — CLOSED
- `TorrentSharedVocabulary.cs` `TorrentBuildOrder.Phases`: 7 phases (1 Shared System → 2 Engine & Doctor F1-F6 → 3 Config/Lineage/Linter F7-F11 → 4 Diagnostics/Health F12-F17 → 5 Automation/Rules/Storage F18-F22 → 6 Security/VPN/Scanner/Budget F23-F25 → 7 E2E Verification).
- 12-step VPN adapter-drop recovery with `forcePauseAll` rationale is machine-readable in `docs/engineering/SPEC-25-P0-FOUNDATION.md` Part 4 (text, not raster).
- Evidence: same TASK 0.71 evidence, `TorrentSharedVocabularyAndGateTests` 7-phase pin; RELEASE-CHECKLIST TASK 0.71 sign-off.

## R3 — Settled Observer open questions 1/2/3/4/7 — CLOSED
- `TorrentObserverContract` in `TorrentSharedVocabulary.cs`: dual-slot engine (Q1/Q2: `Http` vs `Torrent`, torrent slot carries F25 budget + F23 `--interface`), explicit HTTP polling (Q3: 1500/5000 ms), exactly six live per-torrent options + live globals (Q4: `bt-max-peers`, `bt-request-peer-speed-limit`, `bt-remove-unselected-file`, `force-save`, `max-download-limit`, `max-upload-limit`; globals minus disk-cache), stops managed aria2c on exit (Q7). Recorded verbatim in `SPEC-25-P0-FOUNDATION.md` Part 5.
- Gate safety invariants (Section 4 / R3) in `SPEC-25-P0-FOUNDATION.md` Part 6; `TorrentActionGatePolicy` pins.
- Evidence: `docs/engineering/REQUIREMENTS-TRACEABILITY.md` OQ-07, TASK 0.71 entry; `TorrentSharedVocabularyAndGateTests`.

## R-81-04 — Canonical feature-ID legend — CLOSED (records)
- `docs/engineering/FEATURE-ID-LEGEND.md` defines two namespaces (A: readiness-table/reviewer F1…F25; B: spec-complete F1…F21) and resolves the F16 / F25 / F18 / F19 collisions by always anchoring (namespace, title, task). Feeds upstream R1 vocabulary P0; rides along with the 0.82 F19 check. No code change (popover note already title-anchored).

## Status-line summary (one line)
`R1=CLOSED (14-value hold reasons+Scan/GateCooldown, Parked/NeedsAttention, lane manager) | R2=CLOSED (7-phase TorrentBuildOrder + 12-step VPN text) | R3=CLOSED (OQ 1/2/3/4/7 settled in TorrentObserverContract + SPEC-25 Part 5/6) | R-81-04=CLOSED (FEATURE-ID-LEGEND.md, two namespaces, collisions resolved) — all machine-readable + evidence-linked; 0.82 F19 unblocked.`
