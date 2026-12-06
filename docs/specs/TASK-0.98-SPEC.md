TASK 0.98 — Final System Soak Integration (Concluding Validation)
Spec ID: TASK-0.98-SPEC · Version: 1.1 (re-freeze per AD-98-01) · Author: Qwen · Date: 2026-11-23
Feature anchor: F28 = Final System Soak Integration, namespace A per docs/engineering/FEATURE-ID-LEGEND.md. Anchor by title (F16/F18 occupied in both namespaces; F17 occupied in namespace B; F28 is free in namespace A). Allocate PANEL-SOAK.
Depends on: All shipped components from 0.82–0.97, existing soak/harness infrastructure, accumulated deferred-soak obligations (RES-82-01 through RES-97-01).
Platform scope: Windows only (upstream R5).
Soak posture: EXECUTED. 0.98 IS the final soak. Its own soak obligation is satisfied by its execution. Disclosed explicitly in §9.
§0 — Freeze, binding, governance (MANDATORY FIRST STEP)
§0.1 Freeze
Record in docs/evidence/TASK-0.98/spec-freeze.txt: full 64-hex SHA256, char count, byte count. §5 IDs frozen. Deviations require CR-98-xx raised before code, adjudicated, appended as a dated amendment. Reduce scope by CR, never defer evidence for claimed scope.
§0.2 Binding pass (deliverable §0 of RESULTS.md)
Table: contract → file + line → confirmed shape → full 64-hex SHA256 of that source file.
B1 FEATURE-ID-LEGEND.md F28 row, namespace A — Title anchoring; allocate PANEL-SOAK
B2 Accumulated deferred-soak obligations — RES-82-01 through RES-97-01 identified in ledger — Determines soak matrix scope
B3 Existing soak/harness infrastructure — TestHarness, disposable profile paths, real shipped app entry points — Determines what is reused
B4 Bounded soak semantics — max duration (e.g., 30 min) or specific event count; no unbounded 24h runs — Determines scope limitation
B5 No new polling in production code — soak is event-driven or harness-controlled — 0.82-0.97 discipline
B6 Real shipped app + disposable profiles only — production profile strictly untouched — Determines safety semantics
B7 No fabricated engine/stream/torrent state — real components, real pipelines — Determines honesty
B8 Aggregate soak matrix — per-RES disposition (DISCHARGED / PARTIAL / DEFERRED with reason) — Determines validation output
B9 RES-97-02 explicitly excluded — native OS toast deferred for owner decision, not part of this soak — Determines scope boundary
B10 PRODUCTION COMPOSITION ROOT for 0.98 (GOV-83-03, mandatory) — Where the soak harness is invoked/wired in the shipped app. Constructor + test usage is not a pass
B11 C1 — confirm 0.98 registers no contributor (validation harness, not caps) — 0.98 validates existing UI/engine, does not set global caps
B12 Atomic versioned store + JournalRedactor — Reuse for soak config/reporting
B13 Linter classes — F10 (LinterDomain/LinterRegistry/LinterRules), not F7/F9 — Reuse; new class ⇒ CR
B14 TorrentBuildOrder.Phases — 0.98 placement + deps — NOTE if absent
B15 AT-01 golden-map + exact-hint; AT-13 automation-id — Verbatim
B16 Test harness; TRX baseline 2913 Core + 4 Installer — Post-0.97 (2913 = 2864 + 49 Task097 methods)
B17 AD-82-02, GOV-83-03, GOV-85-03 verbatim — Soak execution mandate; wiring mandate; self-audit
B18 0.82-0.97 patterns (reuse existing path, user-initiated semantics, no new engine) — Mirror; do not re-invent
B19 Encoding integrity of the saved spec — §0.4
Conflict rule: any contradiction ⇒ STOP, raise CR-98-xx, await adjudication. Do not invent unbounded soak runs, production profile mutation, or fabricated state.
§0.3 Governance
GOV-98-01 author = classifier. GOV-98-02 selection without repo access; conditional on B2/B3/B10. GOV-83-03 (carried, mandatory) — B10 + wired-production DP DP-07. GOV-85-03 (carried, standing) — pre-post self-audit, §0.5.
§0.4 Encoding integrity (pre-freeze)
Scan for mojibake/tool artifacts (ΓÇö, ┬º, â€, \u00, \x1a, <system-reminder>, [Tool result]). Zero hits outside the fenced pattern definition. Archive output.
§0.5 Self-audit (GOV-85-03, standing)
§5: rows recounted = 50; declared = 50 (36 unit + 14 integration). Integration set enumerated in §5 header. Reconciled ✓.
§6: rows recounted = 20; declared = 20 (6 UI + 6 REAL-ENGINE + 8 API). CRITICAL CHECK: Declared split (6/6/8) EXACTLY matches enumerated rows (UI=6, RE=6, API=8). Match verified ✓.
Retained-unmapped: none anticipated; any at classification must be listed and reconciled.
§1 — Scope
§1.1 Ships-first-as slice
A bounded, deterministic, event-driven soak harness that executes a synthesized workload covering the accumulated deferred-soak obligations (RES-82-01 through RES-97-01) against the real shipped app, using disposable profiles, and producing an aggregate soak matrix with per-RES disposition.
0.98 is validation integration, not actuation. It registers no C1 contributor, takes no Gate actions, and does not introduce new polling or fabricated state. It drives existing UI/engine mechanisms with bounded soak workloads.
§1.2 In scope
SoakConfig: max duration (e.g., 30 min), workload multiplier, disposable profile path.
Bounded execution: strictly limited by time or event count; no unbounded 24h runs.
Real shipped app: executes against the actual shipped binaries, not mocks.
Disposable profiles only: production profile strictly untouched.
Aggregate soak matrix: explicit per-RES disposition (DISCHARGED / PARTIAL / DEFERRED with reason).
Production composition root (B10 / DP-07).
UI/Reporting: soak dashboard, final matrix report, honest-limits text.
Doctor cases, journal, redaction, guards.
Evidence: 50 pins, 20 DPs, 2 §7 exchanges, bounded stress, TRX arithmetic.
§1.3 Non-goals
N1 Unbounded 24h runs — Bounded soak semantics only (B4).
N2 Production profile mutation — Disposable profiles only (B6).
N3 New polling in production code — Soak is event-driven or harness-controlled (B5).
N4 Fabricated engine/stream/torrent state — Real components, real pipelines (B7).
N5 RES-97-02 inclusion — Native OS toast explicitly excluded (B9).
N6 C1 cap contribution — 0.98 is validation harness, not caps (B11).
N7 Changes to AT-01 maps, factory follow-torrent=mem, exact hint — Standing invariants.
§1.4 Measurement discipline
Soak state is harness state, labelled as such. Component behavior is engine-actual, labelled. A soak result that is not derived from real shipped app execution is never rendered as valid. 0.98 never claims to validate what the existing pipeline cannot handle.
§2 — Model and semantics
§2.1 Configuration
SoakConfig {
  Version:int
  MaxDurationMinutes:int        // default 30
  WorkloadMultiplier:float      // default 1.0
  DisposableProfilePath:string  // default %TEMP%\Gannet\SoakProfile
}
Validation: duration > 0, multiplier > 0, path well-formed. Invalid config ⇒ inert + Doctor + journal, never a silent clamp.
§2.2 Soak semantics (load-bearing)
Bounded execution: soak terminates strictly when MaxDurationMinutes is reached or the synthesized workload completes. No unbounded runs.
Event-driven: workload generation is driven by harness events, not production polling loops.
Real shipped app: all validation occurs against the actual shipped binaries.
Disposable profiles: all state changes are confined to the disposable profile path.
§2.3 Integration with existing path
Reuse: drives the existing TestHarness, real shipped app entry points, and existing soak infrastructure.
Output: standard soak report and aggregate matrix. No new validation engine.
State: no persistent state outside the disposable profile.
§2.4 Aggregate soak matrix (clarified v1.1 per AD-98-01)
DISCHARGED: RES obligation fully met by bounded soak execution AND supported by a distinct, named, feature-exercising evidence anchor for that specific obligation, with the row reason derived from that anchor's readback. A shared generic loop is NOT a discharge.
PARTIAL: RES obligation partially met — e.g. only the shared generic soak loop ran without a distinct per-obligation anchor — disposition `aggregate_soak_only` with explicit reason.
DEFERRED: RES obligation explicitly deferred (e.g. RES-97-02 native OS toast), with explicit reason.
`BuildMatrix` MUST write per-RES reasons from each row's own segment evidence, never a blanket string. This clarification restates the frozen intent of §1.1 ("a synthesized workload covering the accumulated deferred-soak obligations"); it is not a scope change. §5 IDs unchanged (50 pins); §6 unchanged (20 DPs, 6/6/8).
§2.5 Honest limits
No unbounded 24h runs — strictly bounded by MaxDurationMinutes.
No production profile mutation — strictly disposable profiles.
No new polling in production code — harness-controlled only.
No fabricated state — real components, real pipelines.
RES-97-02 excluded — native OS toast deferred for owner decision.
Runs only while Gannet runs (settled OQ7).
§3 — Gates and invariants
G1 No unbounded runs. Strictly bounded by MaxDurationMinutes.
G2 No production profile mutation. Disposable profiles only.
G3 No Git operations.
G4 Production profile untouched; disposable --test-mode --test-profile only.
G5 No fixture seeding, no fake engine/stream/torrent state. Real-engine DPs use real components.
G6 AT-01 golden maps byte-identical; factory follow-torrent=mem; exact hint verbatim.
G7 DeskPet for every manual/UI test; per-DP tier + reason.
G8 Redaction: no passkeys, RPC secrets, magnet URIs, tracker tokens.
G9 No self-acceptance language.
G10 Release 0/0; full suite green; zero baseline tests missing (TRX diff).
G11 No new polling loop in production code; soak is harness-controlled.
G12 Frozen §5 IDs; deviations only via CR.
G13 Production composition root proven (B10 + DP-07). Harness-only wiring is a fail.
G14 Reuse existing soak/harness path; no new validation engine.
G15 Default behavior unchanged when soak features are not invoked.
§4 — Contract (Validation integration, no C1)
0.98 registers no C1 contributor and calls no GlobalApplier. It is validation integration: on harness invocation, it executes the bounded soak workload and produces the aggregate matrix. Dispose unsubscribes. State attribution travels in the journal and the report, not a new cause value.
§5 — Requirement list (FROZEN IDs, one pin each, 50 new pins)
Files: Task098SoakIntegrationTests.cs (36 unit) and Task098IntegrationTests.cs (14 integration).
Integration set = {06, 09, 12, 15, 18, 21, 24, 27, 30, 33, 36, 39, 42, 45} (14). Every pin states what break makes it fail and carries a wired-production / view-model-only / unit column.
5.1 Config & store
R-98-01 Round-trip SoakConfig — Soak_Config_RoundTrips
R-98-02 Validate duration/multiplier/path — Soak_ConfigValidated
R-98-03 Missing store ⇒ documented defaults — SoakStore_MissingAppliesDefaults
R-98-04 Persist via versioned atomic write — SoakStore_AtomicWriteVersioned
R-98-05 Reject corrupt store without throwing — SoakStore_CorruptRejectedNoThrow
R-98-06 Invalid config ⇒ inert + Doctor, never silent clamp — Soak_InvalidConfigInertNotClamped
R-98-07 Newer store version ⇒ inert + Doctor — SoakStore_NewerVersionInert
5.2 Soak semantics
R-98-08 Soak terminates at MaxDurationMinutes — Soak_BoundedByDuration
R-98-09 Soak terminates at workload completion — Soak_BoundedByWorkload
R-98-10 No unbounded 24h runs — Soak_NoUnboundedRuns
R-98-11 Event-driven workload generation — Soak_EventDrivenWorkload
R-98-12 No new polling in production code — Soak_NoProductionPolling
R-98-13 State persisted in journal/report — Soak_StateJournaled
R-98-14 No mid-soak production mutation — Soak_NoMidSoakMutation
5.3 Integration with existing path
R-98-15 Reuse existing TestHarness — Soak_ReusesTestHarness
R-98-16 Reuse real shipped app entry points — Soak_ReusesShippedApp
R-98-17 Output via existing soak reporting — Soak_OutputViaExistingReporting
R-98-18 No new validation engine — Soak_NoNewValidationEngine
R-98-19 No fabricated engine/stream/torrent state — Soak_NoFabricatedState
R-98-20 State confined to disposable profile — Soak_StateConfinedToDisposable
R-98-21 Production profile strictly untouched — Soak_ProductionProfileUntouched
5.4 Aggregate soak matrix
R-98-22 Matrix includes RES-82-01 through RES-97-01 — Soak_MatrixIncludesAllRES
R-98-23 Per-RES disposition is DISCHARGED / PARTIAL / DEFERRED — Soak_PerRESDisposition
R-98-24 PARTIAL/DEFERRED includes explicit reason — Soak_DispositionIncludesReason
R-98-25 RES-97-02 explicitly excluded (owner decision) — Soak_RES9702Excluded
R-98-26 Matrix generated at soak completion — Soak_MatrixGeneratedAtCompletion
5.5 Production wiring & lifecycle
R-98-27 Be instantiated and subscribed in the production composition root — Soak_ProductionCompositionRootWired
R-98-28 Subscribe to harness invocation events — Soak_SubscribesToHarnessEvents
R-98-29 Master off ⇒ soak features inert, existing behavior — Soak_MasterOffInert
R-98-30 Unsubscribe on dispose — Soak_DisposeUnsubscribes
R-98-31 Drive existing reporting with soak state — Soak_DrivesExistingReporting
5.6 UI / Reporting Affordances
R-98-32 Soak dashboard displayed — SoakPanel_Dashboard
R-98-33 Aggregate matrix report visible — SoakPanel_MatrixReport
R-98-34 Honest-limits text (§2.5) — SoakPanel_HonestLimits
R-98-35 Master enable/disable toggle — SoakPanel_MasterToggle
R-98-36 Existing UI flows preserved — SoakPanel_ExistingUIPreserved
R-98-37 New automation ids only for new elements; no rebind (AT-13) — SoakPanel_At13NewIdsOnly
5.7 Doctor / journal / redaction / guards
R-98-38 Doctor cases name test/confidence/autonomy — Soak_DoctorCasesHaveTestConfidenceAutonomy
R-98-39 Journal events with required fields — Soak_JournalEventsRequiredFields
R-98-40 Journal change-only, no per-event flood — Soak_JournalChangeOnlyNoFlood
R-98-41 Redaction zero secret hits — Soak_JournalRedactionZeroHits
R-98-42 AT-01 golden maps byte-equal — Soak_Guards_At01GoldenMapsByteEqual
R-98-43 Preserve factory mem + exact hint — Soak_Guards_FactoryMemAndExactHint
R-98-44 No new hold reasons, no lane mutation — Soak_NoHoldReasonsNoLaneMutation
R-98-45 No new validation engine — Soak_NoNewValidationEngine
R-98-46 No new polling loop — Soak_NoNewPollingLoop
R-98-47 Default behavior unchanged — Soak_DefaultBehaviorUnchanged
R-98-48 Never claim unbounded runs — Soak_NoUnboundedRunsClaim
R-98-49 Never claim production profile mutation — Soak_NoProductionProfileMutationClaim
R-98-50 Never claim C1 contribution — Soak_NoC1ContributionClaim
§6 — DeskPet DP matrix (20 DPs, per-DP tier + reason)
UI where an affordance exists; API or REAL-ENGINE otherwise with a specific reason. "INJECTED" is a source, never a tier.
DP 01 Soak dashboard displayed — UI — Affordance exists
DP 02 Aggregate matrix report visible — UI — Affordance exists
DP 03 Honest-limits text verbatim — UI — Affordance exists
DP 04 Master enable/disable toggle — UI — Affordance exists
DP 05 Existing UI flows preserved — UI — Affordance exists
DP 06 Existing AutomationIds preserved (AT-13) — UI — Affordance exists
DP 07 WIRED-PRODUCTION PROOF (GOV-83-03/G14): shipped app, real soak execution, bounded duration, disposable profile, aggregate matrix generated, no new validation engine — REAL-ENGINE — Only shipped composition root + real soak execution proves wiring; harness is a fail
DP 08 Real bounded duration enforcement — REAL-ENGINE — Requires real time progression
DP 09 Real workload completion enforcement — REAL-ENGINE — Requires real workload progression
DP 10 Real disposable profile confinement — REAL-ENGINE — Requires real file system observation
DP 11 Real production profile untouched — REAL-ENGINE — Requires real file system observation
DP 12 No new polling in production code — REAL-ENGINE — Requires runtime profiling/tracing
DP 13 State persists across restart (harness config) — API — Controlled restart sequence
DP 14 Default behavior when soak features not invoked — API — Controlled config
DP 15 Master disabled = inert — API — Controlled config
DP 16 No mid-soak production mutation — API — Controlled soak sequence
DP 17 Bounded stress: soak events — API — Injected clock over many events
DP 18 Guards: AT-01 / factory mem / hint / AT-13 — API — Byte/string equality
DP 19 Redaction byte scan — API — Byte-level
DP 20 Default behavior unchanged — API — Controlled config comparison
Totals: 6 UI / 6 REAL-ENGINE / 8 API = 20.
(CR-93-04 lesson applied: Declared split 6/6/8 EXACTLY matches enumerated rows 6/6/8.)
§7 — Exchanges (2 required)
Format: claim / manual_check / decision / expected_failure_class / transcript / journal. Oracle independence required.
Pre-run — semantics. Claim: soak execution is bounded and event-driven; no unbounded runs; no production profile mutation; no new polling in production code; RES-97-02 excluded.
expected_failure_class: unbounded_soak_run (secondary production_profile_mutation, new_polling_in_production).
manual_check: R-98-08/10/12/18/21 pins + two discriminating cases — (a) soak terminates strictly at MaxDurationMinutes or workload completion, no unbounded runs; (b) production profile remains strictly untouched, all state confined to disposable profile.
Post-run — wiring and integration. Claim: the soak harness is instantiated and subscribed in the shipped app; soak execution drives existing reporting from real components; aggregate matrix includes all RES-82-01 through RES-97-01 with explicit dispositions.
expected_failure_class: unwired_production_entry_point (secondary new_polling_loop, matrix_incomplete).
manual_check: DP-07 (shipped composition root + real soak execution), DP-17 (0 background polling). A harness-only trace does not satisfy this exchange (G13).
§8 — Journal, Doctor, linter
Events (fields: ts, event, action, reason, disposition): soak.started, soak.completed, soak.duration_reached, soak.workload_completed, soak.matrix_generated, soak.config_changed, soak.flag_changed, soak.recovered, soak.invalid_store. Change-only; no per-event flood.
Doctor cases (test, confidence basis, autonomy default; never auto-fix payload): soak terminated unexpectedly; soak features disabled while user expects them; newer store version.
Linter: reuse F10 classes (B13). New class ⇒ CR.
§9 — Soaks
EXECUTED. 0.98 IS the final system soak. Its own soak obligation is satisfied by its execution. This task aggregates and discharges the accumulated deferred-soak obligations (RES-82-01 through RES-97-01) from tasks 0.82–0.97. RES-97-02 (native OS toast) remains explicitly DEFERRED for owner decision, not part of this soak.
Bounded stress required now (ordinary pins/integration, raw counts): 200 soak events ⇒ soak execution counts, 0 background polling; 200 config edits ⇒ debounce holds, ≤1 publish per settled value, trailing settle once.
§10 — Evidence and report format
docs/evidence/TASK-0.98/RESULTS.md, in order: status line; §0 binding table B1–B19 with anchors + hashes, B10 production composition root explicit; §5 manifest (50 rows, wired/view-model/unit column); §6 DP matrix (20 rows, 6/6/8, declared == enumerated); §7 exchanges; §9 soak execution disclosure; guards; redaction (explicit pattern list, counts, archived output); counts arithmetic vs 2913 Core + 4 Installer; environment; ledger; G1–G15 attestation; records. Layout mirrors 0.97.
§11 — Definition of done
50/50 pins · 20/20 DPs with tiers/reasons, including DP-07 wired-production · 2/2 exchanges · bounded stress raw counts · guards green · redaction zero hits · Release 0/0 · TRX reconciled, zero baseline loss · §0 binding complete with B10 satisfied in the shipped app · §0.4 encoding clean · CRs resolved or logged · ledger updated · no self-acceptance. Soak obligation satisfied by execution. Then: posted to reviewer; owner acceptance pending.
End of TASK-0.98-SPEC v1.1.

## Amendment A-98-01 (v1.0 → v1.1, 2026-11-23, per AD-98-01 / CR-98-01 APPROVED Option 1)

Qwen adjudicated CR-98-01 APPROVED Option 1 and issued AD-98-01. Applied here as a dated amendment before implementation:
1. §2.4 clarified: DISCHARGED requires a distinct, named, feature-exercising evidence anchor per RES obligation with a per-row reason from that anchor's readback; a shared generic loop is PARTIAL (`aggregate_soak_only`). `BuildMatrix` writes per-RES reasons, never a blanket string.
2. Implement 16 distinct named workload segments — one per RES-82-01…RES-97-01 — each exercising that obligation's real shipped feature path. RES-96-01 keeps its existing `SpeedGraphSmoke` anchor. RES-97-01 gets a real toast-preference segment (no longer "DISCHARGED BY EXECUTION" alone).
3. Test-mode only, gated on `--test-mode` AND `ProfileRoot.TestModeEnabled`; no production behavior change; bounded by MaxDurationMinutes/workload.
4. Self-audit unchanged: §5 = 50 pins (36 unit + 14 integration), §6 = 20 DPs (6 UI / 6 REAL-ENGINE / 8 API, declared == enumerated). Raw interim witness (`res-disposition-matrix.json` 14-PARTIAL state) retained unaltered; re-measure after segments land.
5. RES-97-02 (native OS toast) remains EXCLUDED — owner decision (reviewer recommendation: keep in v1.1 backlog), not waived, never a matrix row.

This amendment restates frozen intent, not scope expansion. No self-acceptance; reviewer adjudicates exchanges and issues classification against the per-obligation anchors.
Implementer notes: (1) Run §0 before feature code; B2/B3 confirm the accumulated deferred-soak obligations and existing soak infrastructure — if missing, raise CR-98-01. (2) 0.98 is validation integration, not actuation: the moment any path introduces unbounded runs or production profile mutation, it violates G1/G2 — raise a CR. (3) Build R-98-08/10 (bounded duration, no unbounded runs) and R-98-18/45 (reuse existing reporting, no new validation engine) first — they are the honesty cores.
