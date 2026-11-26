# HANDOFF - TASK 0.74: Per-Torrent Overrides (F8)

Date 2026-11-18. Status: PARTIAL (Core override stack + UI + 62 pins + live DP-74-01/04/06/13 + regressions). Build 0/0; suite 1423 green. No Git ops; production profile untouched.

Spec: docs/specs/TASK-0.74-SPEC.md (38.6k, obtained via Copy button). Implemented: Core/Overrides/* (classification, row, SQLite repo/store, identity keys, applier+receipt, add builder, locked guard, lineage, drift), OverrideJournalKinds, Shell OverrideService + OverridePanelWindow + OverridePanelViewModel (F6), capability probe evidence.

Deviations: live apply uses in-memory engine mirror seam (production per-GID wiring is F7 / R-74-01); F6 shortcut; a live seam bug (inverted isLocked delegate) was found and fixed. R-73-01/02 remain FORWARD to V-73. Residuals R-74-01..03.

Handshake: report at docs/evidence/TASK-0.74/RESULTS.md posted to DeepSeek; awaiting acceptance. Loop continues; no new task number until confirmed.
