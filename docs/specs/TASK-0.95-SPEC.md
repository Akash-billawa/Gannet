TASK 0.95 — Adaptive Responsive Toolbar (Foundation Slice)
Spec ID: TASK-0.95-SPEC · Version: 1.1 (re-frozen after AD-95-01 re-scope) · Author: Qwen · Date: 2026-11-23
Feature ID: F17 (Adaptive Responsive Toolbar), namespace A — title+namespace+task anchored; TASK 0.95. NOTE: F17 is occupied in namespace B (Peer / tracker inspector, 0.58) but free in namespace A; the supplied namespace+title+task anchor makes it unambiguous (unlike 0.94's F16, occupied in both namespaces).
Amendment AD-95-01 (APPROVED by Qwen, 2026-11-23, CR-95-01): size-based responsive toolbar density is ALREADY SHIPPED (`MainWindow.xaml.cs:213,1591-1629,2212,2233+` — `SizeChanged → UpdateHeaderResponsiveLayout → ToolbarDensityTier → ApplyToolbar`). 0.95 is re-scoped to ADDITIVE UI integration + proof: pin the shipped path, add ONLY a `DpiChanged` WPF event subscription that calls the existing adaptation path, reuse the existing density toggle/store, and add honest-limits disclosure. No new layout engine, no MainWindow rewrite, no polling. Governance record: docs/evidence/TASK-0.95/qwen/governance-adoption.txt.
Feature anchor: F17 = Adaptive Responsive Toolbar, namespace A per docs/engineering/FEATURE-ID-LEGEND.md. Anchor by title. Allocate PANEL-TOOLBAR.
Depends on: Existing MainWindow.xaml toolbar, "customize-toolbar" flow, CompactDensityMenuItem, WPF DPI/monitor topology awareness.
Platform scope: Windows only (upstream R5).
Soak posture: DEFERRED to final integrated validation per AD-82-02. Recorded once as RES-95-01 DEFERRED-BY-OWNER. See §9.
§0 — Freeze, binding, governance (MANDATORY FIRST STEP)
§0.1 Freeze
Record in docs/evidence/TASK-0.95/spec-freeze.txt: full 64-hex SHA256, char count, byte count. §5 IDs frozen. Deviations require CR-95-xx raised before code, adjudicated, appended as a dated amendment. Reduce scope by CR, never defer evidence for claimed scope.
§0.2 Binding pass (deliverable §0 of RESULTS.md)
Table: contract → file + line → confirmed shape → full 64-hex SHA256 of that source file.
B1 FEATURE-ID-LEGEND.md F17 row, namespace A — Title anchoring; allocate PANEL-TOOLBAR (F16 is occupied in both namespaces per §C)
B2 Existing toolbar infrastructure — MainWindow.xaml toolbar, "customize-toolbar" flow, CompactDensityMenuItem — Determines what is reused
B3 DPI/monitor topology — WPF DpiChanged / SizeChanged events, DeskPet environment topology — Determines responsive triggers
B4 No new layout engine — responsiveness relies on existing WPF layout mechanisms — Determines scope limitation
B5 No rewrite of MainWindow.xaml structure — additive responsive behavior only — Determines safety semantics
B6 No new polling loop — responsive behavior is strictly event-driven (window/DPI events) — 0.85-0.94 discipline
B7 No rebind of existing AutomationIds — AT-13 compliance strictly enforced — Determines UI safety
B8 User-initiated density toggle — if density is changed, it is user-initiated, not automatic — Determines safety semantics
B9 PRODUCTION COMPOSITION ROOT for 0.95 (GOV-83-03, mandatory) — Where the responsive toolbar logic is wired in the shipped app. Constructor + test usage is not a pass
B10 C1 — confirm 0.95 registers no contributor (UI integration, not caps) — 0.95 drives existing UI, does not set global caps
B11 Atomic versioned store + JournalRedactor — Reuse for density/config persistence
B12 Linter classes — F10 (LinterDomain/LinterRegistry/LinterRules), not F7/F9 — Reuse; new class ⇒ CR
B13 TorrentBuildOrder.Phases — 0.95 placement + deps — NOTE if absent
B14 AT-01 golden-map + exact-hint; AT-13 automation-id — Verbatim
B15 Test harness; TRX baseline 2766 Core + 4 Installer — Post-0.94 (2766 = 2717 + 49 Task094 methods)
B16 AD-82-02, GOV-83-03, GOV-85-03 verbatim — Soak deferral; wiring mandate; self-audit
B17 0.91-0.94 patterns (reuse existing path, user-initiated semantics, no new engine) — Mirror; do not re-invent
B18 Encoding integrity of the saved spec — §0.4
Conflict rule: any contradiction ⇒ STOP, raise CR-95-xx, await adjudication. Do not invent a new layout engine, a new polling loop, or rewrite the main window structure.
§0.3 Governance
GOV-95-01 author = classifier. GOV-95-02 selection without repo access; conditional on B2/B3/B9. GOV-83-03 (carried, mandatory) — B9 + wired-production DP DP-07. GOV-85-03 (carried, standing) — pre-post self-audit, §0.5.
§0.4 Encoding integrity (pre-freeze)
Scan for mojibake/tool artifacts (ΓÇö, ┬º, â€, \u00, \x1a, <system-reminder>, [Tool result]). Zero hits outside the fenced pattern definition. Archive output.
§0.5 Self-audit (GOV-85-03, standing)
§5: rows recounted = 50; declared = 50 (36 unit + 14 integration). Integration set enumerated in §5 header. Reconciled ✓.
§6: rows recounted = 20; declared = 20 (6 UI + 6 REAL-ENGINE + 8 API). CRITICAL CHECK: Declared split (6/6/8) EXACTLY matches enumerated rows (UI=6, RE=6, API=8). Match verified ✓.
Retained-unmapped: none anticipated; any at classification must be listed and reconciled.
§1 — Scope
§1.1 Ships-first-as slice
ADDITIVE UI integration + proof over the ALREADY-SHIPPED adaptive responsive toolbar (AD-95-01): size-based density adaptation (`SizeChanged → ToolbarDensityTier → ApplyToolbar`) is already in `MainWindow.xaml.cs`. 0.95 adds ONLY a `DpiChanged` WPF event subscription that calls the existing adaptation path, a user density affordance reusing the existing toggle/store, and honest evidence. No new layout engine, no MainWindow.xaml rewrite, no polling loop.
0.95 is UI integration, not actuation. It registers no C1 contributor, takes no Gate actions, and does not introduce a new layout engine or rewrite the main window structure. It drives existing UI mechanisms with responsive state.
§1.2 In scope
ToolbarResponsiveConfig: master enable, default density preference.
Responsive triggers: WPF SizeChanged and DpiChanged events driving layout updates.
User-initiated density toggle: explicit user control over compact/expanded density.
State persistence: reuse existing settings store for density preference (no new schema).
Customize-toolbar flow preservation: existing customization remains fully functional.
Production composition root (B9 / DP-07).
UI: density toggle, responsive layout adaptation, honest-limits text.
Doctor cases, journal, redaction, guards.
Evidence: 50 pins, 20 DPs, 2 §7 exchanges, bounded stress, TRX arithmetic.
§1.3 Non-goals
N1 New layout engine — Reuse existing WPF layout mechanisms (B4).
N2 Rewrite of MainWindow.xaml structure — Additive responsive behavior only (B5).
N3 New polling loop — Strictly event-driven (B6).
N4 New theme engine — Reuse existing WPF theming.
N5 Rebind of existing AutomationIds — AT-13 compliance strictly enforced (B7).
N6 C1 cap contribution — 0.95 is UI integration, not caps (B10).
N7 Changes to AT-01 maps, factory follow-torrent=mem, exact hint — Standing invariants.
§1.4 Measurement discipline
Responsive state is user/UI state, labelled as such. Layout adaptation is WPF-actual, labelled. A layout change that is not triggered by a valid WPF event or user action is never rendered as valid. 0.95 never claims to adapt what the existing WPF pipeline cannot handle.
§2 — Model and semantics
§2.1 Configuration
ToolbarResponsiveConfig {
  Version:int
  MasterEnabled:bool              // default true
  DefaultDensity:enum             // default Normal (Normal | Compact)
}
Validation: enums valid. Invalid config ⇒ inert + Doctor + journal, never a silent clamp.
§2.2 Responsive semantics (load-bearing)
Event-driven only: layout adaptation is triggered strictly by WPF SizeChanged (already shipped) or DpiChanged (AD-95-01 additive subscription) events. Both route to the existing `UpdateHeaderResponsiveLayout`/`ApplyToolbar` path — no new layout logic.
User-initiated density: density changes are explicitly user-initiated via the existing `OnToggleCompactDensity`/`CompactDensityMenuItem` path, not automatically inferred from arbitrary conditions.
No mid-operation mutation: layout updates do not interrupt active UI interactions (e.g., dragging, clicking).
Bounded adaptation: adaptation is limited to the existing toolbar's capacity (e.g., hiding text labels in compact mode, preserving core icons).
§2.3 Integration with existing path
Reuse: drives the existing MainWindow.xaml toolbar, CompactDensityMenuItem, `OnToggleCompactDensity`, and "customize-toolbar" flow. The shipped `SizeChanged → ToolbarDensityTier → ApplyToolbar` path is pinned, not reimplemented.
Output: standard WPF layout updates via the existing `ApplyToolbar`. No new layout engine.
State: persists density preference via existing settings store.
§2.4 State persistence
Reuse existing settings store to persist the density preference across restarts. No new schema fields.
§2.5 Honest limits
Size-based responsive density is ALREADY SHIPPED (`SizeChanged → ToolbarDensityTier → ApplyToolbar`); 0.95 adds only a DpiChanged subscription + affordance integration + proof, NOT a new layout engine (AD-95-01).
No new layout engine — reuses existing WPF layout mechanisms.
No rewrite of MainWindow.xaml structure — additive behavior only.
No continuous layout polling loop — strictly event-driven.
No new theme engine — relies on existing WPF theming.
No breaking of pinned UI — existing AutomationIds and customization flows are preserved (AT-13).
Runs only while Gannet runs (settled OQ7).
§3 — Gates and invariants
G1 No new layout engine. Reuse existing WPF layout mechanisms.
G2 No rewrite of MainWindow.xaml structure. Additive behavior only.
G3 No Git operations.
G4 Production profile untouched; disposable --test-mode --test-profile only.
G5 No fixture seeding, no fake UI state. Real-engine DPs use real UI interactions.
G6 AT-01 golden maps byte-identical; factory follow-torrent=mem; exact hint verbatim.
G7 DeskPet for every manual/UI test; per-DP tier + reason.
G8 Redaction: no passkeys, RPC secrets, magnet URIs, tracker tokens.
G9 No self-acceptance language.
G10 Release 0/0; full suite green; zero baseline tests missing (TRX diff).
G11 No new polling loop; responsive behavior is strictly event-driven.
G12 Frozen §5 IDs; deviations only via CR.
G13 Production composition root proven (B9 + DP-07). Harness-only wiring is a fail.
G14 Reuse existing toolbar/customize path; no new UI pipeline.
G15 Default behavior unchanged when responsive features are not invoked.
§4 — Contract (UI integration, no C1)
0.95 registers no C1 contributor and calls no GlobalApplier. It is UI integration: on WPF events or user invocation, it updates the toolbar layout state. MasterEnabled=false ⇒ responsive features are inert, existing behavior applies. Dispose unsubscribes. State attribution travels in the journal and the UI, not a new cause value.
§5 — Requirement list (FROZEN IDs, one pin each, 50 new pins)
Files: Task095ResponsiveToolbarTests.cs (36 unit) and Task095IntegrationTests.cs (14 integration).
Integration set = {06, 09, 12, 15, 18, 21, 24, 27, 30, 33, 36, 39, 42, 45} (14). Every pin states what break makes it fail and carries a wired-production / view-model-only / unit column.
5.1 Config & store
R-95-01 Round-trip ToolbarResponsiveConfig — Toolbar_Config_RoundTrips
R-95-02 Validate enums — Toolbar_ConfigValidated
R-95-03 Missing store ⇒ documented defaults — ToolbarStore_MissingAppliesDefaults
R-95-04 Persist via versioned atomic write — ToolbarStore_AtomicWriteVersioned
R-95-05 Reject corrupt store without throwing — ToolbarStore_CorruptRejectedNoThrow
R-95-06 Invalid config ⇒ inert + Doctor, never silent clamp — Toolbar_InvalidConfigInertNotClamped
R-95-07 Newer store version ⇒ inert + Doctor — ToolbarStore_NewerVersionInert
5.2 Responsive semantics
R-95-08 Layout adapts to window width (SizeChanged) — Toolbar_AdaptsToSizeChanged
R-95-09 ADDITIVE DpiChanged WPF subscription calls the EXISTING adaptation path (no new layout logic; SizeChanged path already shipped) — Toolbar_AdaptsToDpiChanged
R-95-10 Density toggle is user-initiated only — Toolbar_DensityUserInitiated
R-95-11 No automatic density mutation — Toolbar_NoAutomaticDensityMutation
R-95-12 No mid-operation layout mutation — Toolbar_NoMidOperationMutation
R-95-13 Bounded adaptation (preserves core icons) — Toolbar_BoundedAdaptation
R-95-14 State persisted in journal/store — Toolbar_StateJournaled
5.3 Integration with existing path
R-95-15 Reuse MainWindow.xaml toolbar — Toolbar_ReusesMainWindowToolbar
R-95-16 Reuse "customize-toolbar" flow — Toolbar_ReusesCustomizeFlow
R-95-17 Reuse CompactDensityMenuItem — Toolbar_ReusesCompactDensityMenuItem
R-95-18 Output via existing WPF layout — Toolbar_OutputViaWpfLayout
R-95-19 No new layout engine — Toolbar_NoNewLayoutEngine
R-95-20 No rewrite of MainWindow.xaml structure — Toolbar_NoMainWindowRewrite
R-95-21 State persisted via existing fields — Toolbar_StatePersistedExistingFields
5.4 UI safety and compliance
R-95-22 No rebind of existing AutomationIds (AT-13) — Toolbar_NoRebindAutomationIds
R-95-23 Existing customization remains functional — Toolbar_ExistingCustomizationFunctional
R-95-24 No breaking of pinned UI — Toolbar_NoBreakingPinnedUI
R-95-25 Honest-limits text displayed — Toolbar_HonestLimitsDisplayed
5.5 Production wiring & lifecycle
R-95-26 Be instantiated and subscribed in the production composition root — Toolbar_ProductionCompositionRootWired
R-95-27 Subscribe to WPF SizeChanged / DpiChanged events — Toolbar_SubscribesToWpfEvents
R-95-28 Master off ⇒ responsive features inert, existing behavior — Toolbar_MasterOffInert
R-95-29 Unsubscribe on dispose — Toolbar_DisposeUnsubscribes
R-95-30 Drive existing UI with responsive state — Toolbar_DrivesExistingUI
5.6 UI Affordances
R-95-31 Density toggle displayed — ToolbarPanel_DensityToggle
R-95-32 Responsive layout adaptation visible — ToolbarPanel_ResponsiveAdaptation
R-95-33 Honest-limits text (§2.5) — ToolbarPanel_HonestLimits
R-95-34 Master enable/disable toggle — ToolbarPanel_MasterToggle
R-95-35 Customize toolbar entry preserved — ToolbarPanel_CustomizeEntryPreserved
R-95-36 New automation ids only for new elements; no rebind (AT-13) — ToolbarPanel_At13NewIdsOnly
5.7 Doctor / journal / redaction / guards
R-95-37 Doctor cases name test/confidence/autonomy — Toolbar_DoctorCasesHaveTestConfidenceAutonomy
R-95-38 Journal events with required fields — Toolbar_JournalEventsRequiredFields
R-95-39 Journal change-only, no per-event flood — Toolbar_JournalChangeOnlyNoFlood
R-95-40 Redaction zero secret hits — Toolbar_JournalRedactionZeroHits
R-95-41 AT-01 golden maps byte-equal — Toolbar_Guards_At01GoldenMapsByteEqual
R-95-42 Preserve factory mem + exact hint — Toolbar_Guards_FactoryMemAndExactHint
R-95-43 No new hold reasons, no lane mutation — Toolbar_NoHoldReasonsNoLaneMutation
R-95-44 No new layout engine — Toolbar_NoNewLayoutEngine
R-95-45 No new polling loop — Toolbar_NoNewPollingLoop
R-95-46 Default behavior unchanged — Toolbar_DefaultBehaviorUnchanged
R-95-47 Never claim new theme engine — Toolbar_NoNewThemeEngineClaim
R-95-48 Never claim rewrite of MainWindow.xaml — Toolbar_NoMainWindowRewriteClaim
R-95-49 Never claim breaking of pinned UI — Toolbar_NoBreakingPinnedUIClaim
R-95-50 Never claim C1 contribution — Toolbar_NoC1ContributionClaim
§6 — DeskPet DP matrix (20 DPs, per-DP tier + reason)
UI where an affordance exists; API or REAL-ENGINE otherwise with a specific reason. "INJECTED" is a source, never a tier.
DP 01 Density toggle displayed — UI — Affordance exists
DP 02 Responsive layout adaptation visible — UI — Affordance exists
DP 03 Honest-limits text verbatim — UI — Affordance exists
DP 04 Master enable/disable toggle — UI — Affordance exists
DP 05 Customize toolbar entry preserved — UI — Affordance exists
DP 06 Existing AutomationIds preserved (AT-13) — UI — Affordance exists
DP 07 WIRED-PRODUCTION PROOF (GOV-83-03/G14): shipped app, real window resize / DPI change, toolbar adapts via existing WPF events, no new layout engine, no polling — REAL-ENGINE — Only shipped composition root + real UI integration proves wiring; harness is a fail
DP 08 Real density preference persists and applies — REAL-ENGINE — Requires real UI interaction
DP 09 Real customize-toolbar flow works — REAL-ENGINE — Requires real UI interaction
DP 10 Additive DpiChanged subscription drives EXISTING layout path on real DPI change (no polling, no new layout engine) — REAL-ENGINE — Requires real DPI change
DP 11 Real window width change triggers layout update (no polling) — REAL-ENGINE — Requires real window resize
DP 12 No new polling loop (verified via event tracing) — REAL-ENGINE — Requires runtime profiling/tracing
DP 13 State persists across restart — API — Controlled restart sequence
DP 14 Default behavior when responsive features not invoked — API — Controlled config
DP 15 Master disabled = inert — API — Controlled config
DP 16 No automatic density mutation — API — Controlled user-action simulation
DP 17 No mid-operation layout mutation — API — Controlled UI sequence
DP 18 Bounded stress: resize/DPI events — API — Injected clock over many events
DP 19 Guards: AT-01 / factory mem / hint / AT-13 — API — Byte/string equality
DP 20 Default behavior unchanged — API — Controlled config comparison
Totals: 6 UI / 6 REAL-ENGINE / 8 API = 20.
(CR-93-04 lesson applied: Declared split 6/6/8 EXACTLY matches enumerated rows 6/6/8.)
§7 — Exchanges (2 required)
Format: claim / manual_check / decision / expected_failure_class / transcript / journal. Oracle independence required.
Pre-run — semantics. Claim: responsive behavior is event-driven only; no automatic density mutation; no new layout engine; no rewrite of MainWindow.xaml; AT-13 compliance preserved.
expected_failure_class: automatic_density_mutation (secondary new_layout_engine, mainwindow_rewrite).
manual_check: R-95-10/11/19/20/22 pins + two discriminating cases — (a) window resize occurs but no user density toggle ⇒ existing layout adapts via WPF events, no automatic density mutation; (b) existing AutomationIds are preserved, no rebind.
Post-run — wiring and integration. Claim: the responsive toolbar logic is instantiated and subscribed in the shipped app; layout adaptation drives existing WPF events; no new polling loop occurs.
expected_failure_class: unwired_production_entry_point (secondary new_polling_loop, ui_not_driven).
manual_check: DP-07 (shipped composition root + real UI integration), DP-18 (0 background polling). A harness-only trace does not satisfy this exchange (G13).
§8 — Journal, Doctor, linter
Events (fields: ts, event, action, reason, density_state): toolbar.density_changed, toolbar.size_adapted, toolbar.dpi_adapted, toolbar.config_changed, toolbar.flag_changed, toolbar.recovered, toolbar.invalid_store. Change-only; no per-event flood.
Doctor cases (test, confidence basis, autonomy default; never auto-fix payload): layout adaptation failed; responsive features disabled while user expects them; newer store version.
Linter: reuse F10 classes (B12). New class ⇒ CR.
§9 — Soaks
DEFERRED to final integrated validation per AD-82-02 (owner directive, 2026-11-20). No per-task soak gate applies to 0.95. Recorded once as RES-95-01 (DEFERRED-BY-OWNER), rolled into the final system soak. Not waived. The deferral covers soaks only — not §6 functional DPs or UI observation.
Bounded stress required now (ordinary pins/integration, raw counts): 200 resize/DPI events ⇒ layout adaptation counts, 0 background polling; 200 config edits ⇒ debounce holds, ≤1 publish per settled value, trailing settle once.
§10 — Evidence and report format
docs/evidence/TASK-0.95/RESULTS.md, in order: status line; §0 binding table B1–B18 with anchors + hashes, B9 production composition root explicit; §5 manifest (50 rows, wired/view-model/unit column); §6 DP matrix (20 rows, 6/6/8, declared == enumerated); §7 exchanges; §9 bounded stress; guards; redaction (explicit pattern list, counts, archived output); counts arithmetic vs 2766 Core + 4 Installer; environment; ledger; G1–G15 attestation; records. Layout mirrors 0.94.
§11 — Definition of done
50/50 pins · 20/20 DPs with tiers/reasons, including DP-07 wired-production · 2/2 exchanges · bounded stress raw counts · guards green · redaction zero hits · Release 0/0 · TRX reconciled, zero baseline loss · §0 binding complete with B9 satisfied in the shipped app · §0.4 encoding clean · CRs resolved or logged · ledger updated · no self-acceptance. Soak deferred per AD-82-02, recorded not waived. Then: posted to reviewer; owner acceptance pending.
End of TASK-0.95-SPEC v1.1.
Implementer notes: (1) Run §0 before feature code; B2/B3 confirm what the existing toolbar exposes — if it lacks responsive mechanisms, raise CR-95-01. (2) 0.95 is UI integration, not actuation: the moment any path introduces a new layout engine or rewrites MainWindow.xaml, it violates G1/G2 — raise a CR. (3) Build R-95-10/11 (user-initiated density, no automatic mutation) and R-95-19/44 (reuse existing WPF layout, no new layout engine) first — they are the honesty cores.
