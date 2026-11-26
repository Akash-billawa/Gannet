# v1 Release-Readiness Dossier — DRAFT

> **STATUS UPDATE (2026-11-23):** the owner has accepted the backlog TASK 0.82–0.98 in writing (`docs/evidence/TASK-0.98/owner-acceptance.md`) and has decided to implement native Windows toast notifications rather than defer them. The release-gating table below is retained as the historical record of what was outstanding at draft time; the two owner decisions (acceptance and RES-97-02) are now settled. This document still does not itself declare release readiness — that remains for the final release decision once the new toast task and its governance are complete.

## Gate state (honest)

| Gate | State |
|---|---|
| TASK 0.82–0.97 reviewer classification | COMPLETE (Qwen), filed per task — **owner acceptance pending** |
| TASK 0.98 §7 exchanges + §10 report | Filed against the v1.1 re-measured evidence — **reviewer adjudication pending**; no verdict issued |
| Accumulated soak obligations RES-82-01…RES-97-01 | DISCHARGED at the final soak (16 distinct named per-obligation anchors, 16/16 passed, `no_blanket_reason=true`) — discharge is a validation fact, **not** task acceptance |
| RES-97-02 (native OS toast) | EXCLUDED — **owner decision required** (reviewer recommendation: keep in v1.1 backlog; recommendation only, not a decision) |
| Owner acceptance of 0.82–0.98 backlog | **GIVEN 2026-11-23** (`docs/evidence/TASK-0.98/owner-acceptance.md`) |
| RES-97-02 native OS toast | **Owner decided to implement** — new task, full spec/CR discipline (was: deferred) |

## Task index (suite baseline after each task)

| Task | Feature | Reviewer status | Suite |
|---|---|---|---|
| 0.82 | F19 Smart Scheduler | COMPLETE / owner acceptance pending | 1936 |
| 0.83 | F18 Rules Engine (Foundation) | COMPLETE / owner acceptance pending | 2011 |
| 0.84 | F25 Resource Protection / Watchdog | COMPLETE / owner acceptance pending | 2075 |
| 0.85 | F4 Swarm Balance Controller | COMPLETE / owner acceptance pending | 2139 |
| 0.86 | F12 Health Score & Swarm Analytics | COMPLETE / owner acceptance pending | 2200 |
| 0.87 | F6 Bitfield Tiers & Piece Prioritization | COMPLETE / owner acceptance pending | 2256 |
| 0.88 | F2 Self-Healing Swarm & DHT Recovery | COMPLETE / owner acceptance pending | 2312 |
| 0.89 | F23 VPN Guard & Interface Binding | COMPLETE / owner acceptance pending | 2374 |
| 0.90 | F24 Antivirus & Security Scanner | COMPLETE / owner acceptance pending | 2429 |
| 0.91 | F13 Stream Variant Picker | COMPLETE / owner acceptance pending | 2519 |
| 0.92 | F14 Audio Track Extraction | COMPLETE / owner acceptance pending | 2609 |
| 0.93 | F15 Live Stream DVR Recorder | COMPLETE / owner acceptance pending | 2717 |
| 0.94 | F22 Site Grabber Recursive Crawler | COMPLETE / owner acceptance pending | 2766 |
| 0.95 | F17 Adaptive Responsive Toolbar | COMPLETE / owner acceptance pending | 2815 |
| 0.96 | F26 Real-Time Speed Graph | COMPLETE / owner acceptance pending | 2864 |
| 0.97 | F27 In-App Toast Preferences | COMPLETE / owner acceptance pending | 2913 |
| 0.98 | F28 Final System Soak Integration | **IN PROGRESS — reviewer adjudication pending** | 2975 |

Current measured state: Core **2976/2976**, Installer **4/4**, Release 0/0; build 0 errors. The +1 since 0.98 is a late owner test; disclosed in `docs/evidence/TASK-0.98/RESULTS.md`.

## Cross-cutting facts

- **Soak**: the accumulated deferrals RES-82-01…RES-97-01 were discharged by the concluding final soak, re-measured under AD-98-01 with 16 distinct named feature anchors (14 pure shipped Core evaluators + 2 shipped test-mode hooks, Toolbar and SpeedGraph), each with its own readback. Raw v1.0 blanket witness retained unaltered. RES-97-02 remains excluded for the owner.
- **Localization**: a subsequent owner-directed sweep routed all Shell UI strings through the existing catalog system (58 XAML files, 12 C# files, five 1,409-key catalogs). Verified by build, tests, and the shipped app's `--smoke-localization` hook (`RESULT=pass`, zero literals, complete coverage, locale switching). Evidence: `docs/evidence/LOCALIZATION/RESULTS.md`. **This change has no task spec or reviewer classification yet** — recorded here for governance, not claimed as accepted.
- **Arithmetic integrity**: every task's TRX diff is documented; the 0.98 diff (+73/−11) and the redaction-count errata (`docs/evidence/REDACTION-COUNT-ERRATA.md`) are cross-referenced from the affected task records.
- **Safety discipline throughout**: no Git operations used for changes, disposable `--test-mode --test-profile` profiles only, production profile untouched by this work, no fabricated engine/stream/torrent state, no self-acceptance.

## What is required before this draft can become a release decision

1. Reviewer adjudication of the 0.98 §7 exchanges and classification against the per-obligation anchors.
2. An explicit owner decision on RES-97-02.
3. Owner acceptance of the 0.82–0.98 backlog.
4. Governance disposition for the post-0.98 localization change (spec/CR/classification or an owner waiver recorded as such).

Until all four hold, this document remains a DRAFT and the loop does not advance.
