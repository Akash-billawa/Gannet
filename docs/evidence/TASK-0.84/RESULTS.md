# TASK 0.84 — F25 Resource Protection / Watchdog — evidence & report

## Status line
**COMPLETE (Qwen reviewer classification, spec v1.2)** — owner acceptance pending. 64/64 pins, 10/10 DPs
(DP-09 REAL-ENGINE PASS with shipped-composition-root qualifier), §7 2/2 CONFIRMED, S1/S1b/S2/S3 PASS, Release
0/0. E-84-01…12 closed; AD-84-02 issued → spec re-frozen v1.2 (SHA in `spec-freeze.txt`). Final classification in
`qwen/final-classification.txt`. Soak deferred per AD-82-02 (RES-84-01). The agent does not self-accept.

## Freeze
- Spec: `docs/specs/TASK-0.84-SPEC.md` **v1.2** (AD-84-02 reviewer-issued; re-freeze SHA256
  `1244B721964CB781180DB5DA4EC77D7C30471C2C9BB596EE0CB9F45CC6D24AAC`), v1.0 SHA256
  `492D9917BF6805E0FD6B859F03CA9F31EBCCE24721DB2BFCD1049DFFE5AC3CB5`, 39,715 chars / 40,110 bytes.
- Amendment AD-84-01 (2026-11-22, CR-84-02 reviewer-raised + APPROVED): residuals move to `RES-84-nn`;
  requirements keep `R-84-nn`, §5 frozen at **64**. v1.1 SHA256
  `BFDBCD1F6FFADE4E850D70E58556858D5FF67F9E33A7D93D4EDF3D89891266AF`. Both SHAs in `spec-freeze.txt`.
- Capture: DeskPet foreground copy icon → `qwen/spec-capture-raw.txt`; §0 acceptance → `qwen/s0-acceptance.txt`.
- §0.4 encoding scan: 0 hits, U+FFFD = 0.
- §0 binding pass: B1–B25 complete, anchored file:line + 37 full 64-hex source hashes in `build/binding-hashes.txt`;
  posted `qwen/s0-binding-post.txt`; §0 ACCEPTED by Qwen with six binding directives D-84-01…06.
- Soak deferred to final integrated validation per AD-82-02 → **RES-84-01 DEFERRED-BY-OWNER** (recorded, not waived;
  applies to §9 only, not functional/UI DPs). B4 bundled-divergence → **RES-84-05**; latency-filter fragility →
  **RES-84-06 NOTE (inherited, C1)**. CR-84-01 not needed; CR-84-02 approved.

## Go/no-go (bound §0)
- B7: no Windows working-set provider → memory ladder ships **disabled-and-disclosed**; `workingSetBytes = Unknown`,
  never zero/Healthy.
- B12: `-j` latency-ignore is `SourceId.Contains("latency")`-specific → GO, no CR; `watchdog.f25` can lower `-j`.
- B4: bundled aria2 C++ source absent → behaviour-only real-engine check; residual RES-84-05.
- B13: production root = `SettingsService` ctor; DP-09 wired-production proof mandatory (GOV-83-03/G14).

## Implementation
- **Core** (`src/Gannet.Core/Watchdog/`): `WatchdogModel` (config + signal health + coverage scope + timing bound),
  `ResourceSnapshot` (frozen composite, two-level staleness, provenance), `BrakeEvaluator` (pure, injected
  clock/state, connection ladder always on, memory ladder disabled-and-disclosed, §2.5 lever selection:
  connection pressure ⇒ `-j` only, speed contributions suppressed), `WatchdogStore` (versioned atomic write),
  `WatchdogContributor` (SOFT `watchdog.f25`, active withdrawal, registered/value reported separately),
  `WatchdogDoctor`, `WatchdogService` (Core composition root, subscribes to `IResourceSnapshotSource`, no timer/RPC).
- **Shell** (production, B13): `WatchdogHost.cs` — shipped composition root instantiated in `SettingsService` ctor,
  registers the SOFT contributor into the live C1 resolver, driven by the **existing** refresh cadence via
  `IResourceSnapshotSource` (no new timer/RPC). `PANEL-WATCHDOG` (`ViewModels/WatchdogPanelViewModel.cs`,
  `Views/WatchdogPanel.xaml{,.cs}`, menu item `PANEL-WATCHDOG-MENU`). `DownloadRow.ObservedConnections` is fed
  from the existing `TellStatusAsync` poll so pressure uses **observed**, never nominal, connections
  (FIX-84-02). `MainWindow.OnRefreshTick` feeds only real observed values; no observation ⇒ Unknown.
- **Defects found and fixed** (owner-visible): `FIXES.md` — FIX-84-01 (C1 concurrent-cap `BindingSource` was
  empty since 0.81; found by DP-10/14), FIX-84-02 (shipped host consumed nominal connections).

## Gates
- **64/64 pins** (40 Core + 24 Integration), exact frozen §5 pin names. Honesty core built first:
  `Watchdog_UnknownNeverHealthy`, `Watchdog_NoHealthyWithMissingCoverage`,
  `Watchdog_ConnectionPressureNeverBrakesSpeed` (the last also asserts `-j` reaches effective through the REAL
  `CapResolver`, D-84-04).
- Full suite: **Core 2075/2075** (= 2011 baseline + 64 new), **Installer 4/4**, Release **0 warning / 0 error**.
  TRX: `build/TASK-084-core.trx`, `build/TASK-084-installer.trx`. Zero baseline loss.
- Redaction: `Watchdog_JournalRedactionZeroHits` PASS, 0 hits, explicit pattern list in the pin.
- Guards: `Watchdog_Guards_At01GoldenMapsByteEqual`, `Watchdog_Guards_FactoryMemAndExactHint`,
  `Watchdog_Guards_At13NoAutomationIdRebound` PASS.

## DPs (26 = 8 UI + 10 REAL-ENGINE + 8 API)
Tier vocabulary is exactly §6's: **UI / API / REAL-ENGINE**. DP-09's tier is `REAL-ENGINE` with the qualifier
"shipped composition root" (E-84-05 correction — no new tier, totals stay 8/10/8 = 26).
- UI (01–08): `deskpet/UI-DP-OBSERVATIONS.md` (01,02,04,05,08 — panel screenshot `panel.png`),
  `deskpet/DP-84-03-06-07.md` (03,06,07 — affordances present + code-wired + behavior at API/REAL-ENGINE tier;
  no fabricated live interaction claim where `Shell_SystemDim` blocked re-capture).
- REAL-ENGINE (09–18): `integration/Q84-engine-proofs.json` (`overall_verdict=PASS`, 10/10), real bundled aria2c
  **1.37.0**, real loopback transfer, observed connections from real `TellStatusAsync`, pressure induced by lowering
  the budget below observed (G5, never fabricated). DP-10/11/12/13/14/15/16/17/18 **PASS**; engine read-backs
  measured (e.g. `-j` 16→2 under pressure, 2→16 on release; speed caps unchanged; SOFT never raises past HARD).
  **DP-09: PASS, tier `REAL-ENGINE` (shipped composition root).** Real bencoded `.torrent` (web seed + stub tracker,
  sha256 `C0C940C2…6789`) loaded via the shipped app's `--smoke-info` path → real torrent row, real aria2 gid
  `323fb5932e83b2f0`, real observed `connections=1` from the shipped engine's own JSON-RPC `aria2.tellActive`;
  seeded `ConnectionBudget=1` ⇒ pressure (G5, config-only setup). All three evidence classes captured from the
  shipped app's own journal/engine: `caps.computed` `concurrent=2 binding_concurrent=["watchdog.f25"]`,
  `caps.applied option=max-concurrent-downloads new=2 cause=resolver`, and
  `settings.global_applied ... read_back=2 status=applied`, corroborated by 20 direct RPC samples showing
  `max-concurrent-downloads` **5 → 2**. No harness composition substituted. **Scope (E-84-06 note):** the web-seed
  transfer with `connections=1` validates wiring/budget comparison/read-back; it does NOT exercise multi-peer
  growth or overshoot, which remain documentation-derived per D-84-03. Full evidence in
  `deskpet/DP-84-09/observed.md` and `integration/Q84-engine-proofs.json`.
- API (19–26): `deskpet/API-DP-MAPPING.md` — each DP mapped to covering pins + raw stress counts; all PASS.

## §7 exchanges (2 required) — reviewer ruling filed
Filed to Qwen (`qwen/s7-exchanges.txt`, captured via the message-level copy icon). Ruling: **Exchange 1 CONFIRMED;
Exchange 2 DEFERRED** with six filing corrections E-84-01…06, resolved below and in the §10 report.
- Exchange 1 semantics: three discriminating cases (a) `-j` present / speed caps absent (R-84-35, DP-12),
  (b) Unknown ⇒ Degraded (**R-84-11/12/16/17**, DP-12/13 — E-84-01: R-84-20 is over-subscription, not signal
  health), (c) unset 55 vs read-failure Unknown (R-84-19/DP-22). D-84-03 epistemic qualification recorded:
  failure classes **not observed**; they name design risks, not empirically excluded behaviour on bundled 1.37.0.
- Exchange 2 wiring/liveness: DP-09 **REAL-ENGINE PASS (shipped composition root)** — real torrent, real connections,
  shipped-journal binding + apply + engine read-back 5→2; DP-11 (release read-back 2→16); DP-12 (absence of speed
  writes); DP-24 (jitter trace). G14 satisfied: no harness-only substitution.

## §9 bounded stress (raw counts)
`integration/Q84-stress-S1.json`, `Q84-stress-S2.json`, `Q84-stress-S3.json`,
`Q84-stress-S1b.json`, `Q84-stress-S3-reconciled.json`:
- **S1**: 500 evals around engage threshold, transitions **0** (independent expected bound 2), journal events **0**,
  RPC **0** (structural). Jitter disclosure (E-84-02): tick 1500 ms, values 420/360 alternating each tick (full
  period 3000 ms, +20/−40 vs budget 400); both dwell windows 10000 ms ⇒ no value sustained ⇒ 0 transitions.
- **S1b** (E-84-02 companion): sustained pressure produced exactly the independent expected 4-transition sequence
  `Normal→Brake → Emergency → Brake → Normal` (timestamps and reasons in `Q84-stress-S1b.json`). Confirms
  R-84-26/27/28/29 engage Brake, engage Emergency, and stepwise Emergency→Brake→Normal with real transitions.
  The pair (jitter suppresses, sustained pressure transitions) is what makes the bound of 2 auditable.
- **S2**: 200 rapid config edits, rapid-phase emits **0**, debounce-hold events **200**, trailing-settle emits **1**,
  applies per settled value **1**, final value persisted and read back from store. PASS.
- **S3**: 200 coverage evals Available→Unknown→Available, status transitions **134**, journal events **67**,
  Healthy-while-Unknown **0**. Reconciliation (E-84-04): a "status transition" is any Healthy↔Degraded flip (two
  per Unknown episode: 67 × 2 = 134); a "journal event" is change-only edge emission — one `watchdog.signal_unknown`
  on Unknown entry (66) plus one `watchdog.level_changed` (1) = 67. Recovery is deduped by idempotency key, so the
  absence of a second event is correct per R-84-57, not a gap. `Q84-stress-S3-reconciled.json` has definitions and
  the kind histogram.
- **E-84-06 subscription driver**: one evaluation per published snapshot, no timer — R-84-44
  `Watchdog_RidesObserverCadenceNoNewLoop` asserts `EvaluationCount == 2` after two published snapshots; the shipped
  `WatchdogHost` implements `IResourceSnapshotSource` and is driven from `MainWindow.OnRefreshTick` (existing
  DispatcherTimer), with no timer/polling loop in `WatchdogService` or `WatchdogHost`.

## §10 defect resolutions (E-84-01…06, reviewer-raised)
- **E-84-01** pin mis-citation: case (b) now cites R-84-11/12/16/17 (not R-84-20). Corrected in §7 and API mapping.
- **E-84-02** S1 bound auditable: jitter period/amplitude disclosed; S1b proves real stepwise transitions.
- **E-84-03** `-j` baseline provenance (substantive): DP-09 (5→2, shipped engine default) and DP-11 (2→16, harness
  `FixedHardProvider` HARD=16, `NewScenario(hardJ:16, fixedHard:true)`) are **separate runs with different
  baselines**, not one sequence. Each release restored its own prior effective; the two must not be composed into
  `5→2→16`. Anchored in `Q84-engine-proofs.json` DP-11 `baseline_provenance`.
- **E-84-04** S3 arithmetic reconciled above (134 = 2 × 67, definitions explicit).
- **E-84-05** tier vocabulary: DP-09 tier `REAL-ENGINE` + "shipped composition root" qualifier; totals 8/10/8.
- **E-84-06** subscription driver: evidence above; web-seed scope note added to DP-09 observed.md.
- **Not re-opened**: memory ladder disabled-and-disclosed, Unknown-never-Healthy, unset-55-vs-read-failure, and
  -j-only lever choice stand. `Registered=true` on **release** is correct; R-84-45/DP-15 separately prove
  unregistration on **master-off** (a different state, not conflated with release).

## §10 round 2 (E-84-07…10, reviewer round 2)
- **E-84-07 (substantive, FIXED):** production driver was a free-running 250 ms UI `DispatcherTimer`
  (`MainWindow.OnRefreshTick`), not the accepted B13 Observer cadence. Now driven from the REAL background
  engine poll completion: `DownloadManager.EnginePollHook` fires after `TellStatusAsync`+
  `NoteObservedConnections`; `WatchdogHost.OnEnginePollObserved` is wired in the `SettingsService` ctor;
  the UI timer no longer drives protection. Runs on the `ConfigureAwait(false)` continuation (off UI thread),
  so a minimised/hidden window or blocked UI thread cannot stop protection. No new timer/RPC. Build 0/0.
- **E-84-08 (spec ambiguity, AD-84-02 requested):** S1b config `engage=1.00 / release=0.85 / emergency=1.50`,
  dwells 10 s / 5 s / 60 s. Implemented semantics: **dwell stays satisfied** — after the release dwell elapses,
  stepwise release proceeds one level per evaluation until Normal (`releaseSince` preserved). Hence 67 s to
  Emergency→Brake but 1 s to Brake→Normal. `pressure_clear` is the generic Normal reason, not an immediate-clear
  path (engine-down is the separate inert path, R-84-15/DP-17). Re-engagement still needs the engage dwell.
- **E-84-09 (reviewer's gap, implemented pending AD-84-02):** `watchdog.signal_restored` emitted when a
  previously-Unknown required signal becomes Available; registered in `WatchdogJournalKinds.All`. 66 vs 67
  signal_unknown explained: evaluation 7's Unknown entry coincided with Brake engage, so `level_changed` took
  precedence. Dedup key `kind:level:reason` distinguishes repeats from new states. Reconciliation updated:
  134 status transitions = 133 journaled (66 unknown + 66 restored + 1 level_changed) + 1 startup Idle→Healthy.
- **E-84-10 (labelled):** DP-10…18 carry `composition: harness` (REAL-ENGINE tier); DP-09 alone carries the
  shipped composition-root qualifier. G14 binds DP-09 only.
- **§10 bundle filed** in `build/`: `pin-manifest.md` (64 rows), `dp-matrix.md` (26 rows), `guards.md`,
  `redaction.md`, `ledger.md`, `g1-g14-attestation.md`, `conformance.md`; records `CHANGELOG.md`,
  `ROADMAP.md`, `MASTER-INDEX.md`, `FEATURE-ID-LEGEND.md` updated.

Soak deferral recorded (RES-84-01), not waived; applies to §9 only.

## Directives / records
- D-84-01 memory fields hidden/unavailable, honest panel text — implemented (no inert editable affordance).
- D-84-02 Healthy scoped to enabled ladders + coverage badge; R-84-34/36 logic-only — implemented.
- D-84-03 §2.5 epistemic status in §2.9 + exchange 1 — filed (no speed_brake overclaim).
- D-84-04 RES-84-06 latency-filter fragility; R-84-35 real-resolver -j assertion — implemented.
- D-84-05 ~21s end-to-end latency bound disclosed (panel + `WatchdogTiming`) — implemented.
- D-84-06 Phase 6 dependency: C1/Observer/Gate/store satisfied; F20/F22 storage unbuilt — **owner-visible
  out-of-order build ordering deviation** recorded here.
- 0.82/0.83 ledgers retroactively disambiguated (`RES-82-01`, `RES-83-01`) per AD-84-01.

## §10 round 3 (final four items, reviewer pre-committed COMPLETE)
- **E-84-11 (confirm-only) — CLOSED:** `DownloadManager.EnginePollHook` rebuilds the full aggregate from all
  running rows on every `TellStatusAsync` completion (full replace, no accumulation); `WatchdogHost` sums it
  into one committed snapshot; repeated identical evaluations emit nothing (`Publish` is change-only).
  Anchor: `build/e84-11-confirm.md`. No torn reads, no cross-poll accumulation.
- **E-84-12 (redaction scope) — CLOSED:** the earlier "file=1" was the unit pin's single journal row, not the
  evidence scope. Full tree scanned: **46 files / 3,041,535 bytes / 0 hits**, explicit 4-family pattern list,
  archived at `build/redaction-scan.txt`; report `build/redaction.md` sanitized to avoid self-contamination.
- **AD-84-02 ¶3 — CLOSED:** R-84-29 (`Watchdog_StepwiseReleaseOnly`) now feeds the actual `NextState` one tick
  after Emergency→Brake and asserts Normal — persist-dwell one-level-per-evaluation is asserted, not merely
  compatible. A reset-per-step flip fails the pin.
- **AD-84-02 ¶4 — CLOSED:** coincident `level_changed` + `signal_unknown` are both emitted via new
  `WatchdogResult.JournalEventKinds`; singular `JournalEventKind` kept for older consumers. S3 reconciliation
  now **134 status transitions = 134 journal events** (67 signal_unknown + 66 signal_restored + 1
  level_changed); no event is dropped. `Q84-stress-S3-reconciled.json` verdict PASS.
- Gates after round 3: 64/64 pins, Core 2075/2075, Installer 4/4, Release 0/0 (unchanged).

## Next
Four closing items posted to reviewer for the pre-committed COMPLETE classification; owner acceptance pending.
Production `%LOCALAPPDATA%\Gannet` untouched (all runs `--test-mode --test-profile`).

## §10 report posting
`qwen/s10-report-post.txt` — implementer filing of the six corrections with pointers to the corrected evidence.
Reviewer response captured to `qwen/s10-review.txt`. No self-acceptance.
