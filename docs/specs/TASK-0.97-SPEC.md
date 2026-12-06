TASK 0.97 — In-App Toast Notification Preferences (Foundation Slice)
Spec ID: TASK-0.97-SPEC · Version: 1.1 (re-frozen after AD-97-01 re-scope + load-bearing title correction) · Author: Qwen · Date: 2026-11-23
Feature ID: F27 (In-App Toast Notification Preferences), namespace A — namespace+title+task anchored; TASK 0.97. F27 free in both namespaces. PANEL-TOAST stands.
Amendment AD-97-01 (APPROVED 2026-11-23, CR-97-01): no native Windows toast framework is shipped (ShowToast is in-app TextBlocks at MainWindow.xaml.cs:6299-6311; full-repo grep for Windows.UI.Notifications/Microsoft.Toolkit.Uwp.Notifications/DesktopNotificationManagerCompat/ToastNotification → ZERO). Re-scoped to an ADDITIVE in-app toast preference layer over the shipped `ShowToast` + `CompletionOutbox`/`CompletionActionDispatcher` path; hook the existing dispatcher timer (no new loop); no native OS notification, no new framework, no fabricated toasts, no post-close delivery (OQ7). Title correction is load-bearing: spec/§1.1/F27 legend row changed from "Native Windows Toast Notifications" to "In-App Toast Notification Preferences". Native OS toast recorded as CANNOT / RES-97-02 DEFERRED (owner decision required: package identity/COM activation + new dependency). Governance record: docs/evidence/TASK-0.97/qwen/governance-adoption.txt.
Feature anchor: F27 = In-App Toast Notification Preferences, namespace A per docs/engineering/FEATURE-ID-LEGEND.md. Anchor by title. Allocate PANEL-TOAST.
Depends on: Existing CompletionOutbox, CompletionActionPolicy, F25 effective-cap popover toast, ShowToast in MainWindow, any Windows toast integration.
Platform scope: Windows only (upstream R5).
Soak posture: DEFERRED to final integrated validation per AD-82-02. Recorded once as RES-97-01 DEFERRED-BY-OWNER. See §9.
Phase context: This is the final item in Section 3 of Modern IDM Parity & UI/UX Polish (0.91 variant picker, 0.92 audio extraction, 0.93 DVR snapshot, 0.94 site grabber, 0.95 responsive toolbar, 0.96 speed graph all COMPLETE).
§0 — Freeze, binding, governance (MANDATORY FIRST STEP)
§0.1 Freeze
Record in docs/evidence/TASK-0.97/spec-freeze.txt: full 64-hex SHA256, char count, byte count. §5 IDs frozen. Deviations require CR-97-xx raised before code, adjudicated, appended as a dated amendment. Reduce scope by CR, never defer evidence for claimed scope.
§0.2 Binding pass (deliverable §0 of RESULTS.md)
Table: contract → file + line → confirmed shape → full 64-hex SHA256 of that source file.
B1 FEATURE-ID-LEGEND.md F27 row, namespace A — Title anchoring; allocate PANEL-TOAST (F27 free in namespace A; verify F25 status)
B2 Existing notification infrastructure — CompletionOutbox, CompletionActionPolicy, F25 effective-cap popover toast, ShowToast in MainWindow — Determines what is reused
B3 No new notification framework — CORRECTED by AD-97-01: no native Windows toast API shipped (grep ZERO); reuse existing in-app `ShowToast` + `CompletionOutbox`/`CompletionActionDispatcher` (pre-existing DispatcherTimer — hook it, no second loop). Native OS toast CANNOT / RES-97-02 — Determines scope limitation
B4 No new polling loop — toast delivery strictly event-driven from existing completion/outbox events — 0.85-0.96 discipline
B5 No bypass of OQ7 "runs only while Gannet runs" — no post-close delivery — Determines safety semantics
B6 User-initiated display preference only — toast visibility is explicitly toggled, not automatic — Determines safety semantics
B7 No AT-13 rebind — existing AutomationIds preserved — Determines UI safety
B8 No fabricated notification state — toasts reflect only real events — Determines honesty
B9 PRODUCTION COMPOSITION ROOT for 0.97 (GOV-83-03, mandatory) — Where the toast logic is wired in the shipped app. Constructor + test usage is not a pass
B10 C1 — confirm 0.97 registers no contributor (UI integration, not caps) — 0.97 drives existing UI, does not set global caps
B11 Atomic versioned store + JournalRedactor — Reuse for display config persistence
B12 Linter classes — F10 (LinterDomain/LinterRegistry/LinterRules), not F7/F9 — Reuse; new class ⇒ CR
B13 TorrentBuildOrder.Phases — 0.97 placement + deps — NOTE if absent
B14 AT-01 golden-map + exact-hint; AT-13 automation-id — Verbatim
B15 Test harness; TRX baseline 2864 Core + 4 Installer — Post-0.96 (2864 = 2815 + 49 Task096 methods)
B16 AD-82-02, GOV-83-03, GOV-85-03 verbatim — Soak deferral; wiring mandate; self-audit
B17 0.91-0.96 patterns (reuse existing path, user-initiated semantics, no new engine) — Mirror; do not re-invent
B18 Encoding integrity of the saved spec — §0.4
Conflict rule: any contradiction ⇒ STOP, raise CR-97-xx, await adjudication. Do not invent a new notification framework, a new polling loop, or bypass OQ7.
§0.3 Governance
GOV-97-01 author = classifier. GOV-97-02 selection without repo access; conditional on B2/B3/B9. GOV-83-03 (carried, mandatory) — B9 + wired-production DP DP-07. GOV-85-03 (carried, standing) — pre-post self-audit, §0.5.
§0.4 Encoding integrity (pre-freeze)
Scan for mojibake/tool artifacts (ΓÇö, ┬º, â€, \u00, \x1a, <system-reminder>, [Tool result]). Zero hits outside the fenced pattern definition. Archive output.
§0.5 Self-audit (GOV-85-03, standing)
§5: rows recounted = 50; declared = 50 (36 unit + 14 integration). Integration set enumerated in §5 header. Reconciled ✓.
§6: rows recounted = 20; declared = 20 (6 UI + 6 REAL-ENGINE + 8 API). CRITICAL CHECK: Declared split (6/6/8) EXACTLY matches enumerated rows (UI=6, RE=6, API=8). Match verified ✓.
Retained-unmapped: none anticipated; any at classification must be listed and reconciled.
§1 — Scope
§1.1 Ships-first-as slice
An additive UI affordance to gate the EXISTING in-app `ShowToast` notifications for download completion, errors, and warnings via per-event-type user preferences, driven by the shipped `CompletionOutbox` / `CompletionActionDispatcher` path (hook the existing dispatcher timer — no new loop). NOT native Windows/OS toasts (CANNOT — RES-97-02).
0.97 is UI integration, not actuation. It registers no C1 contributor, takes no Gate actions, and does not introduce a new notification framework or polling loop. It drives existing UI mechanisms with event-driven in-app toast preferences.
§1.2 In scope
ToastNotificationConfig: master enable, per-event-type toggles (completion, error, warning).
Event-driven delivery: toasts dispatched strictly on existing CompletionOutbox / CompletionActionPolicy events.
User-initiated display preference: explicit user control over per-event-type toast visibility.
State persistence: reuse existing settings store for display preferences (no new schema).
No post-close delivery: toasts only delivered while Gannet runs (OQ7).
Production composition root (B9 / DP-07).
UI: per-event-type toggles, toast rendering, honest-limits text.
Doctor cases, journal, redaction, guards.
Evidence: 50 pins, 20 DPs, 2 §7 exchanges, bounded stress, TRX arithmetic.
§1.3 Non-goals
N1 New notification framework — Reuse existing toast infrastructure (B3).
N2 New polling loop — Strictly event-driven from existing events (B4).
N3 Post-close delivery — OQ7 limit — runs only while Gannet runs (B5).
N4 Automatic display mutation — User-initiated toggles only (B6).
N5 Rebind of existing AutomationIds — AT-13 compliance strictly enforced (B7).
N6 Fabricated notification state — Toasts reflect only real events (B8).
N7 C1 cap contribution — 0.97 is UI integration, not caps (B10).
N8 Changes to AT-01 maps, factory follow-torrent=mem, exact hint — Standing invariants.
§1.4 Measurement discipline
Toast state is user/UI state, labelled as such. Toast delivery is event-actual, labelled. A toast that is not triggered by a valid completion/outbox event is never rendered as valid. 0.97 never claims to deliver toasts the existing pipeline does not produce.
§2 — Model and semantics
§2.1 Configuration
ToastNotificationConfig {
  Version:int
  MasterEnabled:bool              // default true
  ShowCompletionToast:bool        // default true
  ShowErrorToast:bool             // default true
  ShowWarningToast:bool           // default false
}
Validation: enums valid. Invalid config ⇒ inert + Doctor + journal, never a silent clamp.
§2.2 Toast semantics (load-bearing)
Event-driven only: toast delivery is triggered strictly by existing CompletionOutbox / CompletionActionPolicy events. No timers or polling loops.
User-initiated visibility: per-event-type toast display is explicitly toggled by the user.
No post-close delivery: toasts are only delivered while Gannet runs. If Gannet closes, no further toasts are queued or delivered.
No fabricated state: toasts reflect only real events from the existing pipeline.
§2.3 Integration with existing path
Reuse: hooks the existing `CompletionOutbox` / `CompletionActionDispatcher` delivery (pre-existing guarded `DispatcherTimer`, no new loop) and gates the existing in-app `ShowToast` (MainWindow.xaml.cs:6299-6311) per event type.
Output: standard in-app `ShowToast` surface (window TextBlocks). No native OS notification, no new rendering path, no new framework.
State: persists display preferences via existing settings store.
§2.4 State persistence
Reuse existing settings store to persist the per-event-type display preferences across restarts. No new schema fields.
§2.5 Honest limits
On the in-app path — and in the default state where the F29 native-toast opt-in is OFF — no native Windows toast framework is shipped. 0.97 adds preferences over the existing in-app toast/outbox path only. Notifications on that path appear inside Gannet, not in the Windows Action Center, and are never delivered after Gannet closes. (AD-97-01 / RES-97-02 — native OS toast was a v1 CANNOT: package identity/COM activation + new dependency. Owner subsequently authorized implementation as F29 / TASK 0.99; see amendment A-97-02 below.)
No new notification framework — reuses the existing in-app `ShowToast` surface.
No continuous polling loop — strictly event-driven from existing completion/outbox events.
No post-close delivery — toasts only delivered while Gannet runs (OQ7).
No fabricated notification state — toasts reflect only real events.
No breaking of pinned UI — existing AutomationIds and customization flows are preserved (AT-13).
Runs only while Gannet runs (settled OQ7).
§3 — Gates and invariants
G1 No new notification framework. Reuse existing toast infrastructure or Windows toast API.
G2 No post-close delivery. OQ7 limit strictly enforced.
G3 No Git operations.
G4 Production profile untouched; disposable --test-mode --test-profile only.
G5 No fixture seeding, no fake UI state. Real-engine DPs use real UI interactions.
G6 AT-01 golden maps byte-identical; factory follow-torrent=mem; exact hint verbatim.
G7 DeskPet for every manual/UI test; per-DP tier + reason.
G8 Redaction: no passkeys, RPC secrets, magnet URIs, tracker tokens.
G9 No self-acceptance language.
G10 Release 0/0; full suite green; zero baseline tests missing (TRX diff).
G11 No new polling loop; toast delivery is strictly event-driven.
G12 Frozen §5 IDs; deviations only via CR.
G13 Production composition root proven (B9 + DP-07). Harness-only wiring is a fail.
G14 Reuse existing toast/completion path; no new UI pipeline.
G15 Default behavior unchanged when toast features are not invoked.
§4 — Contract (UI integration, no C1)
0.97 registers no C1 contributor and calls no GlobalApplier. It is UI integration: on completion/outbox events or user invocation, it updates the toast display state. MasterEnabled=false ⇒ toast features are inert, existing behavior applies. Dispose unsubscribes. State attribution travels in the journal and the UI, not a new cause value.
§5 — Requirement list (FROZEN IDs, one pin each, 50 new pins)
Files: Task097ToastNotificationTests.cs (36 unit) and Task097IntegrationTests.cs (14 integration).
Integration set = {06, 09, 12, 15, 18, 21, 24, 27, 30, 33, 36, 39, 42, 45} (14). Every pin states what break makes it fail and carries a wired-production / view-model-only / unit column.
5.1 Config & store
R-97-01 Round-trip ToastNotificationConfig — Toast_Config_RoundTrips
R-97-02 Validate per-event-type toggles — Toast_ConfigValidated
R-97-03 Missing store ⇒ documented defaults — ToastStore_MissingAppliesDefaults
R-97-04 Persist via versioned atomic write — ToastStore_AtomicWriteVersioned
R-97-05 Reject corrupt store without throwing — ToastStore_CorruptRejectedNoThrow
R-97-06 Invalid config ⇒ inert + Doctor, never silent clamp — Toast_InvalidConfigInertNotClamped
R-97-07 Newer store version ⇒ inert + Doctor — ToastStore_NewerVersionInert
5.2 Toast semantics
R-97-08 Toast delivery strictly on completion/outbox events — Toast_EventDrivenDelivery
R-97-09 Per-event-type display toggle is user-initiated only — Toast_DisplayUserInitiated
R-97-10 No automatic display mutation — Toast_NoAutomaticDisplayMutation
R-97-11 No post-close delivery (OQ7) — Toast_NoPostCloseDelivery
R-97-12 No fabricated notification state — Toast_NoFabricatedState
R-97-13 State persisted in journal/store — Toast_StateJournaled
R-97-14 No mid-operation UI mutation — Toast_NoMidOperationMutation
5.3 Integration with existing path
R-97-15 Reuse existing CompletionOutbox — Toast_ReusesCompletionOutbox
R-97-16 Reuse existing CompletionActionPolicy — Toast_ReusesCompletionActionPolicy
R-97-17 Reuse existing in-app ShowToast in MainWindow ( MainWindow.xaml.cs:6299-6311) — Toast_ReusesShowToast
R-97-18 Output via existing in-app ShowToast surface (window TextBlocks; NOT an OS API) — Toast_OutputViaWindowsToast
NOTE (AD-97-01): frozen pin name `Toast_OutputViaWindowsToast` overstates the scope — it is retained as the frozen ID (no silent rename, 0.90 HoldReason.Scan precedent); the name/scope mismatch is disclosed here and in the pin manifest.
R-97-19 No new notification framework (no OS toast API/dependency; in-app path only) — Toast_NoNewNotificationFramework
R-97-20 State persisted via existing fields — Toast_StatePersistedExistingFields
R-97-21 Toasts reflect only what pipeline reports — Toast_ReflectsPipelineOnly
5.4 UI safety and compliance
R-97-22 No rebind of existing AutomationIds (AT-13) — Toast_NoRebindAutomationIds
R-97-23 Existing UI flows remain functional — Toast_ExistingUIFunctional
R-97-24 No breaking of pinned UI — Toast_NoBreakingPinnedUI
R-97-25 Honest-limits text displayed — Toast_HonestLimitsDisplayed
5.5 Production wiring & lifecycle
R-97-26 Be instantiated and subscribed in the production composition root — Toast_ProductionCompositionRootWired
R-97-27 Subscribe to existing completion/outbox events — Toast_SubscribesToCompletionEvents
R-97-28 Master off ⇒ toast features inert, existing behavior — Toast_MasterOffInert
R-97-29 Unsubscribe on dispose — Toast_DisposeUnsubscribes
R-97-30 Drive existing UI with toast state — Toast_DrivesExistingUI
5.6 UI Affordances
R-97-31 Per-event-type toggles displayed — ToastPanel_EventTypeToggles
R-97-32 Toast rendering visible when enabled — ToastPanel_ToastRendering
R-97-33 Honest-limits text (§2.5) — ToastPanel_HonestLimits
R-97-34 Master enable/disable toggle — ToastPanel_MasterToggle
R-97-35 Existing notification UI preserved — ToastPanel_ExistingNotificationUIPreserved
R-97-36 New automation ids only for new elements; no rebind (AT-13) — ToastPanel_At13NewIdsOnly
5.7 Doctor / journal / redaction / guards
R-97-37 Doctor cases name test/confidence/autonomy — Toast_DoctorCasesHaveTestConfidenceAutonomy
R-97-38 Journal events with required fields — Toast_JournalEventsRequiredFields
R-97-39 Journal change-only, no per-event flood — Toast_JournalChangeOnlyNoFlood
R-97-40 Redaction zero secret hits — Toast_JournalRedactionZeroHits
R-97-41 AT-01 golden maps byte-equal — Toast_Guards_At01GoldenMapsByteEqual
R-97-42 Preserve factory mem + exact hint — Toast_Guards_FactoryMemAndExactHint
R-97-43 No new hold reasons, no lane mutation — Toast_NoHoldReasonsNoLaneMutation
R-97-44 No new notification framework — Toast_NoNewNotificationFramework
R-97-45 No new polling loop — Toast_NoNewPollingLoop
R-97-46 Default behavior unchanged — Toast_DefaultBehaviorUnchanged
R-97-47 Never claim new notification framework — Toast_NoNewNotificationFrameworkClaim
R-97-48 Never claim post-close delivery — Toast_NoPostCloseDeliveryClaim
R-97-49 Never claim breaking of pinned UI — Toast_NoBreakingPinnedUIClaim
R-97-50 Never claim C1 contribution — Toast_NoC1ContributionClaim
§6 — DeskPet DP matrix (20 DPs, per-DP tier + reason)
UI where an affordance exists; API or REAL-ENGINE otherwise with a specific reason. "INJECTED" is a source, never a tier.
DP 01 Per-event-type toggles displayed — UI — Affordance exists
DP 02 Toast rendering visible — UI — Affordance exists
DP 03 Honest-limits text verbatim — UI — Affordance exists
DP 04 Master enable/disable toggle — UI — Affordance exists
DP 05 Existing notification UI preserved — UI — Affordance exists
DP 06 Existing AutomationIds preserved (AT-13) — UI — Affordance exists
DP 07 WIRED-PRODUCTION PROOF (GOV-83-03/G14): shipped app, real completion/outbox event hooked via existing dispatcher, in-app ShowToast actually gated by per-event toggle, no new framework/loop — REAL-ENGINE — Only shipped composition root + real UI integration proves wiring; harness is a fail
DP 08 Real display preference persists and applies — REAL-ENGINE — Requires real UI interaction
DP 09 Real completion event triggers in-app ShowToast (no fabricated toast) — REAL-ENGINE — Requires real completion event
DP 10 Real no-post-close delivery (OQ7) — REAL-ENGINE — Requires REAL app-close observation, not the trivial in-app consequence (AD-97-01 emphasis)
DP 11 No new polling loop (verified via event tracing) — REAL-ENGINE — Requires runtime profiling/tracing
DP 12 Zero UI mutation during active interaction — REAL-ENGINE — Requires real UI interaction
DP 13 State persists across restart — API — Controlled restart sequence
DP 14 Default behavior when toast features not invoked — API — Controlled config
DP 15 Master disabled = inert — API — Controlled config
DP 16 No automatic display mutation — API — Controlled user-action simulation
DP 17 No mid-operation UI mutation — API — Controlled UI sequence
DP 18 Bounded stress: completion events — API — Injected clock over many events
DP 19 Guards: AT-01 / factory mem / hint / AT-13 — API — Byte/string equality
DP 20 Default behavior unchanged — API — Controlled config comparison
Totals: 6 UI / 6 REAL-ENGINE / 8 API = 20.
(CR-93-04 lesson applied: Declared split 6/6/8 EXACTLY matches enumerated rows 6/6/8.)
§7 — Exchanges (2 required)
Format: claim / manual_check / decision / expected_failure_class / transcript / journal. Oracle independence required.
Pre-run — semantics. Claim: toast delivery is event-driven only; no automatic display mutation; no new notification framework; no post-close delivery; AT-13 compliance preserved.
expected_failure_class: automatic_display_mutation (secondary new_notification_framework, post_close_delivery).
manual_check: R-97-09/10/11/19/22 pins + two discriminating cases — (a) completion events arrive but no user display toggle ⇒ existing UI continues, no automatic display mutation; (b) existing AutomationIds are preserved, no rebind; (c) Gannet closes ⇒ no post-close toast delivery.
Post-run — wiring and integration. Claim: the toast logic is instantiated and subscribed in the shipped app; toast delivery drives existing Windows toast rendering from completion/outbox events; no new polling loop occurs.
expected_failure_class: unwired_production_entry_point (secondary new_polling_loop, ui_not_driven).
manual_check: DP-07 (shipped composition root + real UI integration), DP-18 (0 background polling). A harness-only trace does not satisfy this exchange (G13).
§8 — Journal, Doctor, linter
Events (fields: ts, event, action, reason, display_state): toast.display_toggled, toast.event_processed, toast.delivered, toast.config_changed, toast.flag_changed, toast.recovered, toast.invalid_store. Change-only; no per-event flood.
Doctor cases (test, confidence basis, autonomy default; never auto-fix payload): toast rendering failed; toast features disabled while user expects them; newer store version.
Linter: reuse F10 classes (B12). New class ⇒ CR.
§9 — Soaks
DEFERRED to final integrated validation per AD-82-02 (owner directive, 2026-11-20). No per-task soak gate applies to 0.97. Recorded once as RES-97-01 (DEFERRED-BY-OWNER), rolled into the final system soak. Not waived. The deferral covers soaks only — not §6 functional DPs or UI observation.
RES-97-02 (native OS toast — DEFERRED, OWNER DECISION REQUIRED): true Windows Action Center toasts are a CANNOT in this task — blocked on package identity / COM activator registration + a new notification dependency, none authorized. Distinct from RES-97-01 (soak). Neither is waived.
Bounded stress required now (ordinary pins/integration, raw counts): 200 completion events ⇒ toast delivery counts, 0 background polling; 200 config edits ⇒ debounce holds, ≤1 publish per settled value, trailing settle once.
§10 — Evidence and report format
docs/evidence/TASK-0.97/RESULTS.md, in order: status line; §0 binding table B1–B18 with anchors + hashes, B9 production composition root explicit; §5 manifest (50 rows, wired/view-model/unit column); §6 DP matrix (20 rows, 6/6/8, declared == enumerated); §7 exchanges; §9 bounded stress; guards; redaction (explicit pattern list, counts, archived output); counts arithmetic vs 2864 Core + 4 Installer; environment; ledger; G1–G15 attestation; records. Layout mirrors 0.96.
§11 — Definition of done
50/50 pins · 20/20 DPs with tiers/reasons, including DP-07 wired-production · 2/2 exchanges · bounded stress raw counts · guards green · redaction zero hits · Release 0/0 · TRX reconciled, zero baseline loss · §0 binding complete with B9 satisfied in the shipped app · §0.4 encoding clean · CRs resolved or logged · ledger updated · no self-acceptance. Soak deferred per AD-82-02, recorded not waived. Then: posted to reviewer; owner acceptance pending.
End of TASK-0.97-SPEC v1.1.
Implementer notes: (1) Run §0 before feature code; B2/B3 confirm what the existing notification infrastructure exposes — if CompletionOutbox / CompletionActionPolicy / ShowToast do not exist as described, raise CR-97-01. (2) 0.97 is UI integration, not actuation: the moment any path introduces a new notification framework or bypasses OQ7, it violates G1/G2 — raise a CR. (3) Build R-97-09/10/11 (user-initiated display, no automatic mutation, no post-close delivery) and R-97-19/45 (reuse existing Windows toast rendering, no new notification framework) first — they are the honesty cores.

## Amendment A-97-02 (2026-11-23, per AD-F29-03 / CR-F29-03 APPROVED Option 1)

The owner accepted the backlog through TASK 0.98 and explicitly authorized implementing native Windows toast notifications as F29 / TASK 0.99, overturning the earlier deferral of RES-97-02. To keep the spec corpus truthful, the four previously absolute assertions ("no new notification framework", "not in the Windows Action Center", "never delivered after Gannet closes", "no new rendering path") are now explicitly scoped to the in-app toast path and to the default state where the F29 opt-in is OFF. A matching amendment was applied to `ToastFacts.HonestLimitsDisclosure`; all frozen F27 pin substrings are preserved verbatim and the 49 toast tests still pass. F29 carries its own honest-limits disclosure and is off by default. No F27 verdict or acceptance is changed by this amendment.
