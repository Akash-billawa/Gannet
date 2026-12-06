# TASK 0.98 — §0 binding table (B1–B19), spec v1.0

Spec v1.0 SHA `00995096BAFE6932FF1175694EEB93D838FB2DFBAD96B72AFC2853F9E1D92895`. Binding pass executed 2026-11-23 BEFORE feature code. No contradictions → no CR.

| # | Contract | File + line (confirmed) | Shape confirmed | Verdict |
|---|---|---|---|---|
| B1 | FEATURE-ID-LEGEND.md F28 row + PANEL-SOAK | `docs/engineering/FEATURE-ID-LEGEND.md` (last row F27) | F28 free in both namespaces (F16/F18 occupied both, F17 namespace B); F28 row + PANEL-TOAST-style allocation to be added at code time; namespace+title+task anchored. | **PASS (free; row to add)** |
| B2 | Accumulated deferred-soak obligations RES-82-01…RES-97-01 | Task specs §9 (`TASK-0.82-SPEC.md` Q-82-11, `TASK-0.84-SPEC.md:448-453` AD-84-01 restatement, 0.85–0.97 §9 lines) + task ledgers' carried residual rows (`docs/evidence/TASK-0.82..0.97/build/ledger.md`) | 16 obligations confirmed in BOTH specs and ledgers, all "DEFERRED-BY-OWNER per AD-82-02, rolled into final system soak, not waived". Real scope, not invented. | **PASS** |
| B3 | Soak/harness infrastructure | 11 shipped `src/Gannet.Shell/*Smoke.cs` hooks + `--test-mode --test-profile` dispatch (`App.xaml.cs`) + `mkprofile` / `%TEMP%\Gannet-TestRuns` disposable profiles + real shipped app entry points | **DISCLOSURE**: no literal class named `TestHarness` exists; the actual harness infrastructure is the 11 smoke hooks + disposable profile tooling. Reuse these; no new validation engine. | **PASS (generic reference disclosed)** |
| B4 | Bounded soak semantics | Spec §2.1/§2.2: `MaxDurationMinutes` (default 30) + workload completion; no unbounded 24h runs | Bounded by time OR workload, harness-controlled. | **PASS** |
| B5 | No new polling in production code | Event-driven/harness-controlled; no `Timer`/`DispatcherTimer` added to production by soak | Consistent with 0.82–0.97 discipline. | **PASS** |
| B6 | Real shipped app + disposable profiles only | Real built `Gannet.Shell.exe`; `--test-mode --test-profile <disposable>`; production `%LOCALAPPDATA%\Gannet` untouched | Safety semantics confirmed. | **PASS** |
| B7 | No fabricated engine/stream/torrent state | Real components/pipelines; harness state labelled as such; `INJECTED_SOURCE` for any injected value (source, never tier) | Honesty discipline. | **PASS** |
| B8 | Aggregate soak matrix (DISCHARGED/PARTIAL/DEFERRED + reason) | Spec §2.4 / R-98-22..26; one matrix row per RES obligation with explicit disposition | Validation output, no self-acceptance. | **PASS** |
| B9 | RES-97-02 excluded | `TASK-0.97-SPEC.md:213` — native OS toast DEFERRED, owner decision (package identity/COM activation + dependency) | Scope boundary confirmed; not part of soak. | **PASS** |
| B10 | PRODUCTION COMPOSITION ROOT (GOV-83-03) | Shipped app test-mode smoke dispatch (`App.xaml.cs`) + new reporting host; runtime DP-07 proves | Harness-only wiring is a fail; real shipped app execution required. | **PASS at design; DP-07 runtime pending** |
| B11 | C1 no contributor | Validation harness, no `ICapContributor`, no `GlobalApplier`, no caps registration | UI/harness integration only. | **PASS** |
| B12 | Atomic versioned store + JournalRedactor | New `SoakStore.cs` (mirrors prior task stores); `JournalRedactor.cs` | Reused pattern. | **PASS** |
| B13 | Linter classes F10 | `src/Gannet.Core/Linter/{LinterDomain,LinterRegistry,LinterRules}.cs` | F10 present; no new class. | **PASS** |
| B14 | TorrentBuildOrder.Phases | `TorrentSharedVocabulary.cs:126-130` (7 phases) | Present; validation adds no phase. | **PASS (NOTE)** |
| B15 | AT-01 golden-map + exact hint; AT-13 | Standing invariants; new UI uses new ids only | Pins R-98-37/42/43 assert verbatim. | **PASS (pins pending)** |
| B16 | Test harness / baseline | TRX `TASK-097-core.trx` = **2913/2913**, installer **4/4** | Baseline confirmed (2913 = 2864 + 49 Task097 methods, diff +49/0, zero new owner tests — carried as pre-existing non-Task098). Post-0.98 expected 2913 + 49 Task098 methods = 2962. | **PASS** |
| B17 | AD-82-02 / GOV-83-03 / GOV-85-03 verbatim | Carried governance; spec §0.3/§9; task ledgers | Soak EXECUTED mandate (0.98 IS the final soak); wiring mandate, self-audit held. | **PASS** |
| B18 | 0.82–0.97 patterns | Reuse existing path, user-initiated semantics, no new engine | Mirrored: harness over shipped smoke hooks, bounded workloads, new reporting affordance. | **PASS** |
| B19 | Encoding integrity | §0.4 scan, `spec-freeze.txt` | CLEAN — all 7 pattern hits confined to definition line 35. | **PASS** |

Self-audit (GOV-85-03, v1.0): §5 = 50 pins (36 unit + 14 integration, set `{06,09,12,15,18,21,24,27,30,33,36,39,42,45}`); §6 = 20 DPs, declared 6 UI / 6 REAL-ENGINE / 8 API matching enumerated rows (ui=6, re=6, api=8 — CR-93-04 lesson applied); retained-unmapped none. Frozen duplicate name `Soak_NoNewValidationEngine` at R-98-18/45 — one method covers both (disclosed, 0.91–0.97 precedent).
