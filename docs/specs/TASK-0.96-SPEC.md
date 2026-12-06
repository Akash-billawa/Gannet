TASK 0.96 — Real-Time Speed Graph & Visual Progress Bars (Foundation Slice)
Spec ID: TASK-0.96-SPEC · Version: 1.1 (re-frozen after AD-96-01/02) · Author: Qwen · Date: 2026-11-23
Feature ID: F26 (Real-Time Speed Graph & Visual Progress Bars), namespace A — title+namespace+task anchored; TASK 0.96. F18 was rejected: occupied in BOTH legend namespaces (namespace A Rules 0.83; namespace B Watch folder 0.59); F26 is free in both (precedent: 0.94 F16 → F22).
Amendment AD-96-01 (APPROVED 2026-11-23, CR-96-01): F18 → F26 in header + B1; legend namespace-A F26 row + PANEL-SPEED-GRAPH added on disk.
Amendment AD-96-02 (APPROVED 2026-11-23, CR-96-02): no shipped speed history/chart control — re-scoped to ADDITIVE event-driven sampling over the existing `DownloadRow.PropertyChanged("SpeedText")` event (DownloadModels.cs:539,1243,1314,1423-1424), a bounded ring buffer of `HistoryWindowSeconds` samples (no timers/polling), and minimal built-in WPF shape rendering (Polyline/Canvas — NOT a new charting engine/library). Governance record: docs/evidence/TASK-0.96/qwen/governance-adoption.txt.
Feature anchor: F26 = Real-Time Speed Graph & Visual Progress Bars, namespace A per docs/engineering/FEATURE-ID-LEGEND.md. Anchor by title. Allocate PANEL-SPEED-GRAPH.
Depends on: Existing MainWindow speed labels, progress bars, TorrentLiveOptions / observer speed history, existing WPF chart/graph controls (if any shipped).
Platform scope: Windows only (upstream R5).
Soak posture: DEFERRED to final integrated validation per AD-82-02. Recorded once as RES-96-01 DEFERRED-BY-OWNER. See §9.
§0 — Freeze, binding, governance (MANDATORY FIRST STEP)
§0.1 Freeze
Record in docs/evidence/TASK-0.96/spec-freeze.txt: full 64-hex SHA256, char count, byte count. §5 IDs frozen. Deviations require CR-96-xx raised before code, adjudicated, appended as a dated amendment. Reduce scope by CR, never defer evidence for claimed scope.
§0.2 Binding pass (deliverable §0 of RESULTS.md)
Table: contract → file + line → confirmed shape → full 64-hex SHA256 of that source file.
B1 FEATURE-ID-LEGEND.md F26 row, namespace A — CONFIRMED after AD-96-01: F26 allocated (F18 occupied in BOTH namespaces per §C class; F26 free in both); legend row + PANEL-SPEED-GRAPH added on disk; title-anchored.
B2 Existing speed/progress UI — CORRECTED by AD-96-02: `DownloadRow.SpeedText` (DownloadModels.cs:1243) + `PropertyChanged("SpeedText")` (`:1314,1423-1424`) fed by existing `NoteProgress` calls (DownloadManager.cs:636,702,1495,1544,1550,1571,1577,1842 etc.); NO shipped history buffer or chart control (grep zero matches) — additive bounded ring buffer required.
B3 No new polling loop — event-driven from the existing `PropertyChanged("SpeedText")` event; the F11 Speed schedule `DispatcherTimer` (MainWindow.xaml.cs:209-211) is NOT a sample feed — 0.85-0.95 discipline.
B4 No new charting engine — minimal built-in WPF shapes (Polyline/Canvas) are NOT a charting engine/library (AD-96-02); no third-party chart package, no engine class.
B5 No rewrite of MainWindow.xaml structure — additive UI behavior only — Determines safety semantics
B6 Bounded history window — graph reflects only a bounded window (e.g., last 60s) of existing samples — Determines memory/performance bounds
B7 User-initiated display toggle only — graph visibility is explicitly toggled, not automatic — Determines safety semantics
B8 No AT-13 rebind — existing AutomationIds preserved — Determines UI safety
B9 PRODUCTION COMPOSITION ROOT for 0.96 (GOV-83-03, mandatory) — Where the speed graph logic is wired in the shipped app. Constructor + test usage is not a pass
B10 C1 — confirm 0.96 registers no contributor (UI integration, not caps) — 0.96 drives existing UI, does not set global caps
B11 Atomic versioned store + JournalRedactor — Reuse for display config persistence
B12 Linter classes — F10 (LinterDomain/LinterRegistry/LinterRules), not F7/F9 — Reuse; new class ⇒ CR
B13 TorrentBuildOrder.Phases — 0.96 placement + deps — NOTE if absent
B14 AT-01 golden-map + exact-hint; AT-13 automation-id — Verbatim
B15 Test harness; TRX baseline 2815 Core + 4 Installer — Post-0.95 (2815 = 2766 + 49 Task095 methods)
B16 AD-82-02, GOV-83-03, GOV-85-03 verbatim — Soak deferral; wiring mandate; self-audit
B17 0.91-0.95 patterns (reuse existing path, user-initiated semantics, no new engine) — Mirror; do not re-invent
B18 Encoding integrity of the saved spec — §0.4
Conflict rule: any contradiction ⇒ STOP, raise CR-96-xx, await adjudication. Do not invent a new charting engine, a new polling loop, or rewrite the main window structure.
§0.3 Governance
GOV-96-01 author = classifier. GOV-96-02 selection without repo access; conditional on B2/B3/B9. GOV-83-03 (carried, mandatory) — B9 + wired-production DP DP-07. GOV-85-03 (carried, standing) — pre-post self-audit, §0.5.
§0.4 Encoding integrity (pre-freeze)
Scan for mojibake/tool artifacts (ΓÇö, ┬º, â€, \u00, \x1a, <system-reminder>, [Tool result]). Zero hits outside the fenced pattern definition. Archive output.
§0.5 Self-audit (GOV-85-03, standing)
§5: rows recounted = 50; declared = 50 (36 unit + 14 integration). Integration set enumerated in §5 header. Reconciled ✓.
§6: rows recounted = 20; declared = 20 (6 UI + 6 REAL-ENGINE + 8 API). CRITICAL CHECK: Declared split (6/6/8) EXACTLY matches enumerated rows (UI=6, RE=6, API=8). Match verified ✓.
Retained-unmapped: none anticipated; any at classification must be listed and reconciled.
§1 — Scope
§1.1 Ships-first-as slice
An additive UI affordance to toggle a real-time speed graph and enhanced visual progress bars, driven strictly by the existing `DownloadRow.PropertyChanged("SpeedText")` event (AD-96-02) with a bounded in-memory ring buffer and minimal built-in WPF shape rendering. No shipped speed history or chart control existed — this is additive event-driven sampling, not reuse of a missing mechanism.
0.96 is UI integration, not actuation. It registers no C1 contributor, takes no Gate actions, and does not introduce a new charting engine or polling loop. It drives existing UI mechanisms with event-driven speed data.
§1.2 In scope
SpeedGraphConfig: master enable, default visibility toggle, history window bounds.
Event-driven data: graph updates strictly on existing observer speed sample events.
User-initiated display toggle: explicit user control over graph visibility.
State persistence: reuse existing settings store for display preference (no new schema).
Bounded history: graph reflects only a bounded window (e.g., last 60 seconds) of samples.
Production composition root (B9 / DP-07).
UI: display toggle, speed graph rendering, honest-limits text.
Doctor cases, journal, redaction, guards.
Evidence: 50 pins, 20 DPs, 2 §7 exchanges, bounded stress, TRX arithmetic.
§1.3 Non-goals
N1 New polling loop — Strictly event-driven from existing samples (B3).
N2 New charting engine — Reuse existing WPF controls/shipped mechanisms (B4).
N3 Rewrite of MainWindow.xaml structure — Additive UI behavior only (B5).
N4 Unbounded history — Bounded history window enforced (B6).
N5 Automatic display mutation — User-initiated toggle only (B7).
N6 Rebind of existing AutomationIds — AT-13 compliance strictly enforced (B8).
N7 C1 cap contribution — 0.96 is UI integration, not caps (B10).
N8 Changes to AT-01 maps, factory follow-torrent=mem, exact hint — Standing invariants.
§1.4 Measurement discipline
Graph state is user/UI state, labelled as such. Speed data is observer-actual, labelled. A graph update that is not triggered by a valid observer sample event is never rendered as valid. 0.96 never claims to display speed data the existing pipeline does not report.
§2 — Model and semantics
§2.1 Configuration
SpeedGraphConfig {
  Version:int
  MasterEnabled:bool              // default true
  ShowSpeedGraph:bool             // default false (user must toggle on)
  HistoryWindowSeconds:int        // default 60
}
Validation: HistoryWindowSeconds > 0. Invalid config ⇒ inert + Doctor + journal, never a silent clamp.
§2.2 Graph semantics (load-bearing, AD-96-02 re-scope)
Event-driven only: graph updates are triggered strictly by the existing `DownloadRow.PropertyChanged("SpeedText")` event (DownloadModels.cs:1314,1423-1424), fed by shipped `NoteProgress` calls. No timers or polling loops. A bounded ring buffer holds the last `HistoryWindowSeconds` samples; older samples are discarded.
User-initiated visibility: graph display is explicitly toggled by the user, not automatically inferred.
Bounded history: only the last HistoryWindowSeconds of samples are retained and rendered. Older samples are discarded.
No mid-operation mutation: graph updates do not interrupt active UI interactions.
§2.3 Integration with existing path
Reuse: subscribes to the existing `DownloadRow.PropertyChanged("SpeedText")` event and drives the existing MainWindow speed labels/progress bars. No shipped history buffer existed — an additive bounded ring buffer is held by the host.
Output: standard WPF rendering with built-in shapes (Polyline/Canvas) via the shipped visual tree. No charting engine/library, no new engine class (AD-96-02).
State: persists display preference via existing settings store.
§2.4 State persistence
Reuse existing settings store to persist the ShowSpeedGraph preference across restarts. No new schema fields.
§2.5 Honest limits
No shipped speed history or chart control existed; 0.96 adds additive event-driven sampling (from `PropertyChanged("SpeedText")`), a bounded ring buffer, and minimal WPF primitives (Polyline/Canvas) — NOT a new charting engine/library (AD-96-02).
No new charting engine — reuses built-in WPF shape rendering.
No rewrite of MainWindow.xaml structure — additive behavior only.
No continuous polling loop — strictly event-driven from existing observer samples.
Bounded history — graph reflects only the configured window of existing samples.
No breaking of pinned UI — existing AutomationIds and customization flows are preserved (AT-13).
Runs only while Gannet runs (settled OQ7).
§3 — Gates and invariants
G1 No new charting engine. Reuse existing WPF controls/shipped mechanisms.
G2 No rewrite of MainWindow.xaml structure. Additive behavior only.
G3 No Git operations.
G4 Production profile untouched; disposable --test-mode --test-profile only.
G5 No fixture seeding, no fake UI state. Real-engine DPs use real UI interactions.
G6 AT-01 golden maps byte-identical; factory follow-torrent=mem; exact hint verbatim.
G7 DeskPet for every manual/UI test; per-DP tier + reason.
G8 Redaction: no passkeys, RPC secrets, magnet URIs, tracker tokens.
G9 No self-acceptance language.
G10 Release 0/0; full suite green; zero baseline tests missing (TRX diff).
G11 No new polling loop; graph updates are strictly event-driven.
G12 Frozen §5 IDs; deviations only via CR.
G13 Production composition root proven (B9 + DP-07). Harness-only wiring is a fail.
G14 Reuse existing speed/progress path; no new UI pipeline.
G15 Default behavior unchanged when graph features are not invoked.
§4 — Contract (UI integration, no C1)
0.96 registers no C1 contributor and calls no GlobalApplier. It is UI integration: on observer sample events or user invocation, it updates the graph display state. MasterEnabled=false ⇒ graph features are inert, existing behavior applies. Dispose unsubscribes. State attribution travels in the journal and the UI, not a new cause value.
§5 — Requirement list (FROZEN IDs, one pin each, 50 new pins)
Files: Task096SpeedGraphTests.cs (36 unit) and Task096IntegrationTests.cs (14 integration).
Integration set = {06, 09, 12, 15, 18, 21, 24, 27, 30, 33, 36, 39, 42, 45} (14). Every pin states what break makes it fail and carries a wired-production / view-model-only / unit column.
5.1 Config & store
R-96-01 Round-trip SpeedGraphConfig — SpeedGraph_Config_RoundTrips
R-96-02 Validate history window bounds — SpeedGraph_ConfigValidated
R-96-03 Missing store ⇒ documented defaults — SpeedGraphStore_MissingAppliesDefaults
R-96-04 Persist via versioned atomic write — SpeedGraphStore_AtomicWriteVersioned
R-96-05 Reject corrupt store without throwing — SpeedGraphStore_CorruptRejectedNoThrow
R-96-06 Invalid config ⇒ inert + Doctor, never silent clamp — SpeedGraph_InvalidConfigInertNotClamped
R-96-07 Newer store version ⇒ inert + Doctor — SpeedGraphStore_NewerVersionInert
5.2 Graph semantics
R-96-08 Graph updates strictly on existing `PropertyChanged("SpeedText")` events (no polling, no new sample source) — SpeedGraph_EventDrivenUpdates
R-96-09 Display toggle is user-initiated only — SpeedGraph_DisplayUserInitiated
R-96-10 No automatic display mutation — SpeedGraph_NoAutomaticDisplayMutation
R-96-11 Bounded history window enforced — SpeedGraph_BoundedHistoryEnforced
R-96-12 Older samples discarded beyond window — SpeedGraph_OlderSamplesDiscarded
R-96-13 State persisted in journal/store — SpeedGraph_StateJournaled
R-96-14 No mid-operation UI mutation — SpeedGraph_NoMidOperationMutation
5.3 Integration with existing path
R-96-15 Reuse existing MainWindow speed labels/progress bars — SpeedGraph_ReusesExistingLabels
R-96-16 Reuse existing `PropertyChanged("SpeedText")` event source (no shipped history buffer; additive bounded ring buffer) — SpeedGraph_ReusesObserverHistory
R-96-17 Output via existing WPF rendering — SpeedGraph_OutputViaWpfRendering
R-96-18 No new charting engine — SpeedGraph_NoNewChartingEngine
R-96-19 No rewrite of MainWindow.xaml structure — SpeedGraph_NoMainWindowRewrite
R-96-20 State persisted via existing fields — SpeedGraph_StatePersistedExistingFields
R-96-21 Graph reflects only what pipeline reports — SpeedGraph_ReflectsPipelineOnly
5.4 UI safety and compliance
R-96-22 No rebind of existing AutomationIds (AT-13) — SpeedGraph_NoRebindAutomationIds
R-96-23 Existing UI flows remain functional — SpeedGraph_ExistingUIFunctional
R-96-24 No breaking of pinned UI — SpeedGraph_NoBreakingPinnedUI
R-96-25 Honest-limits text displayed — SpeedGraph_HonestLimitsDisplayed
5.5 Production wiring & lifecycle
R-96-26 Be instantiated and subscribed in the production composition root — SpeedGraph_ProductionCompositionRootWired
R-96-27 Subscribe to existing observer sample events — SpeedGraph_SubscribesToObserverEvents
R-96-28 Master off ⇒ graph features inert, existing behavior — SpeedGraph_MasterOffInert
R-96-29 Unsubscribe on dispose — SpeedGraph_DisposeUnsubscribes
R-96-30 Drive existing UI with graph state — SpeedGraph_DrivesExistingUI
5.6 UI Affordances
R-96-31 Display toggle displayed — SpeedGraphPanel_DisplayToggle
R-96-32 Speed graph rendering visible when toggled — SpeedGraphPanel_GraphRendering
R-96-33 Honest-limits text (§2.5) — SpeedGraphPanel_HonestLimits
R-96-34 Master enable/disable toggle — SpeedGraphPanel_MasterToggle
R-96-35 Existing progress bars preserved — SpeedGraphPanel_ProgressBarsPreserved
R-96-36 New automation ids only for new elements; no rebind (AT-13) — SpeedGraphPanel_At13NewIdsOnly
5.7 Doctor / journal / redaction / guards
R-96-37 Doctor cases name test/confidence/autonomy — SpeedGraph_DoctorCasesHaveTestConfidenceAutonomy
R-96-38 Journal events with required fields — SpeedGraph_JournalEventsRequiredFields
R-96-39 Journal change-only, no per-event flood — SpeedGraph_JournalChangeOnlyNoFlood
R-96-40 Redaction zero secret hits — SpeedGraph_JournalRedactionZeroHits
R-96-41 AT-01 golden maps byte-equal — SpeedGraph_Guards_At01GoldenMapsByteEqual
R-96-42 Preserve factory mem + exact hint — SpeedGraph_Guards_FactoryMemAndExactHint
R-96-43 No new hold reasons, no lane mutation — SpeedGraph_NoHoldReasonsNoLaneMutation
R-96-44 No new charting engine — SpeedGraph_NoNewChartingEngine
R-96-45 No new polling loop — SpeedGraph_NoNewPollingLoop
R-96-46 Default behavior unchanged — SpeedGraph_DefaultBehaviorUnchanged
R-96-47 Never claim new chart engine — SpeedGraph_NoNewChartEngineClaim
R-96-48 Never claim rewrite of MainWindow.xaml — SpeedGraph_NoMainWindowRewriteClaim
R-96-49 Never claim breaking of pinned UI — SpeedGraph_NoBreakingPinnedUIClaim
R-96-50 Never claim C1 contribution — SpeedGraph_NoC1ContributionClaim
§6 — DeskPet DP matrix (20 DPs, per-DP tier + reason)
UI where an affordance exists; API or REAL-ENGINE otherwise with a specific reason. "INJECTED" is a source, never a tier.
DP 01 Display toggle displayed — UI — Affordance exists
DP 02 Speed graph rendering visible — UI — Affordance exists
DP 03 Honest-limits text verbatim — UI — Affordance exists
DP 04 Master enable/disable toggle — UI — Affordance exists
DP 05 Existing progress bars preserved — UI — Affordance exists
DP 06 Existing AutomationIds preserved (AT-13) — UI — Affordance exists
DP 07 WIRED-PRODUCTION PROOF (GOV-83-03/G14): shipped app, real `PropertyChanged("SpeedText")` samples from existing NoteProgress, graph via built-in WPF shapes, no new charting engine, no polling — REAL-ENGINE — Only shipped composition root + real UI integration proves wiring; harness is a fail
DP 08 Real display preference persists and applies — REAL-ENGINE — Requires real UI interaction
DP 09 Real `PropertyChanged("SpeedText")` event triggers graph update — REAL-ENGINE — Requires real observer event
DP 10 Real bounded history window enforced — REAL-ENGINE — Requires real time/sample progression
DP 11 No new polling loop (verified via event tracing) — REAL-ENGINE — Requires runtime profiling/tracing
DP 12 Zero UI mutation during active interaction — REAL-ENGINE — Requires real UI interaction
DP 13 State persists across restart — API — Controlled restart sequence
DP 14 Default behavior when graph features not invoked — API — Controlled config
DP 15 Master disabled = inert — API — Controlled config
DP 16 No automatic display mutation — API — Controlled user-action simulation
DP 17 No mid-operation UI mutation — API — Controlled UI sequence
DP 18 Bounded stress: observer events — API — Injected clock over many events
DP 19 Guards: AT-01 / factory mem / hint / AT-13 — API — Byte/string equality
DP 20 Default behavior unchanged — API — Controlled config comparison
Totals: 6 UI / 6 REAL-ENGINE / 8 API = 20.
(CR-93-04 lesson applied: Declared split 6/6/8 EXACTLY matches enumerated rows 6/6/8.)
§7 — Exchanges (2 required)
Format: claim / manual_check / decision / expected_failure_class / transcript / journal. Oracle independence required.
Pre-run — semantics. Claim: graph updates are event-driven only; no automatic display mutation; no new charting engine; no rewrite of MainWindow.xaml; AT-13 compliance preserved.
expected_failure_class: automatic_display_mutation (secondary new_charting_engine, mainwindow_rewrite).
manual_check: R-96-09/10/18/19/22 pins + two discriminating cases — (a) observer speed samples arrive but no user display toggle ⇒ existing UI adapts via WPF events, no automatic display mutation; (b) existing AutomationIds are preserved, no rebind.
Post-run — wiring and integration. Claim: the speed graph logic is instantiated and subscribed in the shipped app; graph updates drive existing WPF rendering from observer events; no new polling loop occurs.
expected_failure_class: unwired_production_entry_point (secondary new_polling_loop, ui_not_driven).
manual_check: DP-07 (shipped composition root + real UI integration), DP-18 (0 background polling). A harness-only trace does not satisfy this exchange (G13).
§8 — Journal, Doctor, linter
Events (fields: ts, event, action, reason, display_state): speedgraph.display_toggled, speedgraph.sample_processed, speedgraph.history_pruned, speedgraph.config_changed, speedgraph.flag_changed, speedgraph.recovered, speedgraph.invalid_store. Change-only; no per-event flood.
Doctor cases (test, confidence basis, autonomy default; never auto-fix payload): graph rendering failed; graph features disabled while user expects them; newer store version.
Linter: reuse F10 classes (B12). New class ⇒ CR.
§9 — Soaks
DEFERRED to final integrated validation per AD-82-02 (owner directive, 2026-11-20). No per-task soak gate applies to 0.96. Recorded once as RES-96-01 (DEFERRED-BY-OWNER), rolled into the final system soak. Not waived. The deferral covers soaks only — not §6 functional DPs or UI observation.
Bounded stress required now (ordinary pins/integration, raw counts): 200 observer sample events ⇒ graph update counts, 0 background polling; 200 config edits ⇒ debounce holds, ≤1 publish per settled value, trailing settle once.
§10 — Evidence and report format
docs/evidence/TASK-0.96/RESULTS.md, in order: status line; §0 binding table B1–B18 with anchors + hashes, B9 production composition root explicit; §5 manifest (50 rows, wired/view-model/unit column); §6 DP matrix (20 rows, 6/6/8, declared == enumerated); §7 exchanges; §9 bounded stress; guards; redaction (explicit pattern list, counts, archived output); counts arithmetic vs 2815 Core + 4 Installer; environment; ledger; G1–G15 attestation; records. Layout mirrors 0.95.
§11 — Definition of done
50/50 pins · 20/20 DPs with tiers/reasons, including DP-07 wired-production · 2/2 exchanges · bounded stress raw counts · guards green · redaction zero hits · Release 0/0 · TRX reconciled, zero baseline loss · §0 binding complete with B9 satisfied in the shipped app · §0.4 encoding clean · CRs resolved or logged · ledger updated · no self-acceptance. Soak deferred per AD-82-02, recorded not waived. Then: posted to reviewer; owner acceptance pending.
End of TASK-0.96-SPEC v1.1.
Implementer notes: (1) Run §0 before feature code; B2/B3 confirm what the existing speed/progress UI exposes — if it lacks observer speed history, raise CR-96-01. (2) 0.96 is UI integration, not actuation: the moment any path introduces a new charting engine or rewrites MainWindow.xaml, it violates G1/G2 — raise a CR. (3) Build R-96-09/10 (user-initiated display, no automatic mutation) and R-96-18/45 (reuse existing WPF rendering, no new charting engine) first — they are the honesty cores.
