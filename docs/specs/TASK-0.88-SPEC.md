TASK 0.88 — F2 Self-Healing Swarm & Public DHT Recovery (Foundation Slice)
Spec ID: TASK-0.88-SPEC · Version: 1.1 (re-frozen after §0 CR adjudication) · Author: Qwen · Date: 2026-11-22
Amendments (all APPROVED Option 1 by Qwen, 2026-11-22 under Qwen3.7-Plus after Qwen3.8-Max daily-limit switch, disclosed): AD-88-01 (PEX/LSD advisory only; ladder {SubstituteTrackers, CircuitBreak}), AD-88-02 (tracker substitution is additive), AD-88-03 (legend F2 + PANEL-SWARM), AD-88-04 (F2-local TorrentPrivacy tri-state), AD-88-05 (Phase 2 records NOTE). Governance record: docs/evidence/TASK-0.88/qwen/governance-adoption.txt.
Feature anchor: F2 = Self-Healing Swarm & Public DHT Recovery, namespace A per docs/engineering/FEATURE-ID-LEGEND.md. Anchor by title; B1 checks the collision with the upstream spec's F2 (resume re-announce). Allocate PANEL-SWARM.
Depends on: 0.87 F6 (restart path), 0.86 F12 (Unknown/tracker-health finding), 0.85 F4 (narrow-key discipline), 0.83 F18 (Gate-routed actions), 0.70–0.77 Observer/Journal/Gate/Doctor.
Platform scope: Windows only (upstream R5).
Soak posture: DEFERRED to final integrated validation per AD-82-02. Recorded once as RES-88-01 DEFERRED-BY-OWNER. See §9.
§0 — Freeze, binding, governance (MANDATORY FIRST STEP)
§0.1 Freeze
Record in docs/evidence/TASK-0.88/spec-freeze.txt: full 64-hex SHA256, char count, byte count. §5 IDs frozen. Deviations require CR-88-xx raised before code, adjudicated, appended as a dated amendment. Reduce scope by CR, never defer evidence for claimed scope.
§0.2 Binding pass (deliverable §0 of RESULTS.md)
Table: contract → file + line → confirmed shape → full 64-hex SHA256 of that source file.
Detection-path decision (option b): F2 uses a stall heuristic derivable from Observer narrow keys. It does not use announce success/failure or a tracker-error counter (both unobservable via narrow keys, per 0.86 B5). Precise tracker-failure detection requires the F16 log-tap, which is gated on its own privacy review — so F16 is not a prerequisite and is not shipped here. If B2 below shows the stall heuristic is inadequate for the recovery actions to be safe/useful, raise CR-88-01 before code.

B1 FEATURE-ID-LEGEND.md F2 row, namespace A; collision check with upstream F2 (resume re-announce) — Title anchoring; allocate PANEL-SWARM
B2 Detection path (load-bearing). Confirm announce success/failure and tracker-error count are absent from Observer narrow keys; confirm the stall signals (status, completedLength, downloadSpeed, connections, numSeeders) are present. Validates option (b). — The heuristic's inputs exist; the precise signal does not
B3 Stall signals available at Observer cadence, no new RPC — Narrow keys only
B4 PEX/LSD options — real keys `enable-peer-exchange` / `bt-enable-lpd` (spec v1.0 names `bt-enable-peer-exchange`/`bt-enable-lsd` do not exist on aria2 1.37.0; AD-88-01 correction). Both are global ADD_ONLY (OptionClassification.cs:40-46,93-101), no per-torrent slot — Determines the apply mechanism: advisory/Doctor only, not a per-torrent recovery action
B5 Tracker substitution (bt-tracker) — RESTART_RESUME confirmed (OptionClassification.cs:140-144). aria2 help: `bt-tracker` appends to embedded announce URIs; AD-88-02: "substitute" = append the Gannet fallback list, never remove embedded URIs — Determines the apply mechanism via RestartTorrentRowAsync
B6 DHT visibility — confirm no RPC exposes DHT routing table / bootstrap nodes / node count (CANNOT) — Per Z.ai Table 2; scopes §2.4
B7 Private-torrent detection (isPrivate) source — For the safety gate (§2.3)
B8 Gate API: Evaluate, cool-down 300 s, daily cap 6, flap guard, autonomy, private→AskFirst — Applies to every recovery restart
B9 Restart path — reuse 0.87's RestartTorrentRowAsync (persist + Gate-reconnect) — No new restart mechanism
B10 PRODUCTION COMPOSITION ROOT for F2 (GOV-83-03, mandatory) — Where the swarm-recovery engine is instantiated and subscribed in the shipped app; what drives stall evaluation; where recovery requests go. Constructor + test usage is not a pass
B11 C1 — confirm F2 registers no contributor (actuation, not caps) — F2 restarts torrents, does not set global caps
B12 Observer narrow keys — confirm F2 adds no new polling loop, no background bitfield/getPeers — 0.85/0.86 discipline
B13 Atomic versioned store + JournalRedactor — Reuse
B14 Linter classes — F10 (LinterDomain/LinterRegistry/LinterRules), not F7/F9 — Reuse; new class ⇒ CR
B15 TorrentBuildOrder.Phases — F2 placement + deps — AD-88-05 NOTE: Phase 2 by code range "F1-F6" (TorrentSharedVocabulary.cs:133), matching F6 in 0.87; ROADMAP "Phase 3" label corrected to a sequencing label, no code change
B16 AT-01 golden-map + exact-hint; AT-13 automation-id — Verbatim
B17 Test harness; TRX baseline 2256 Core + 4 Installer — Post-0.87
B18 AD-82-02, GOV-83-03, GOV-85-03 verbatim — Soak deferral; wiring mandate; self-audit
B19 0.86/0.87 patterns (Unknown-never-healthy, restart path, actuation-not-caps, narrow-key discipline) — Mirror; do not re-invent
B20 Encoding integrity of the saved spec — §0.4
Conflict rule: any contradiction ⇒ STOP, raise CR-88-xx, await adjudication. Do not invent a parallel apply path, a new polling loop, a new hold reason, or a tracker-failure signal the platform does not expose.
§0.3 Governance
GOV-88-01 author = classifier. GOV-88-02 selection without repo access; conditional on B2/B4/B5/B6/B10. GOV-83-03 (carried, mandatory) — B10 + wired-production DP DP-07. GOV-85-03 (carried, standing) — pre-post self-audit, §0.5.
§0.4 Encoding integrity (pre-freeze)
Scan for mojibake/tool artifacts (ΓÇö, ┬º, â€, \u00, \x1a, <system-reminder>, [Tool result]). Zero hits outside the fenced pattern definition. Archive output.
§0.5 Self-audit (GOV-85-03, standing)
§5: rows recounted = 56; declared = 56 (42 unit + 14 integration). Integration set enumerated in §5 header. Reconciled ✓.
§6: rows recounted = 20; declared = 20 (6 UI + 6 REAL-ENGINE + 8 API). Reconciled ✓.
Retained-unmapped: none anticipated; any at classification must be listed and reconciled.
§1 — Scope
§1.1 Ships-first-as slice
A swarm-recovery engine that detects stalled non-complete torrents from Observer narrow keys and, through the Gate, applies conservative recovery actions (enable PEX/LSD, substitute public trackers) via the shipped restart path. Private torrents are never auto-recovered.
F2 registers no C1 contributor. It is actuation: gated, restart-scoped recovery, not cap contribution. It takes no payload-deleting action and never substitutes trackers on private torrents.
§1.2 In scope
SwarmRecoveryConfig: stall thresholds, dwell, recovery budget, substitute-tracker list.
Stall detection: pure evaluator over a frozen narrow-key snapshot with injected per-torrent progress state.
Private/public safety: private torrents ⇒ no PEX/LSD, no tracker substitution, Ask-first.
Recovery action ladder (AD-88-01): {SubstituteTrackers (additive), CircuitBreak} only — both Gate-routed restarts. Per-torrent PEX/LSD toggling is explicitly out of v1: the real options are global ADD_ONLY (`enable-peer-exchange`, `bt-enable-lpd`), so F2 surfaces them only as a global advisory/Doctor case, never writes them.
DHT enable-check (global) with the runtime-rotation CANNOT disclosed.
Production composition root (B10 / DP-07).
UI: swarm-health indicator, recovery status/affordance, private restriction, honest-limits text, recovery history.
Doctor cases, journal, redaction, guards.
Evidence: 56 pins, 20 DPs, 2 §7 exchanges, bounded stress, TRX arithmetic.
§1.3 Non-goals
N1 Precise tracker-failure detection — Announce success/failure not in narrow keys (0.86 B5). Requires F16 log-tap, which is privacy-gated. F2 uses the stall heuristic.
N2 DHT routing-table inspection / bootstrap-node rotation — aria2 CANNOT — no RPC node visibility (B6). F2 checks/recommends DHT-enabled only.
N3 Restarting the aria2 process itself to enable DHT — Global startup option; a much larger action. Out of scope; surfaced as advisory/Doctor.
N4 Tracker substitution on private torrents — Privacy + tracker ToS. Never.
N5 Per-torrent PEX/LSD enablement (AD-88-01) — Real options are global ADD_ONLY with no per-torrent slot; F2 only advises, never toggles. Private torrents additionally forbid PEX by policy.

N11 Precise tracker-failure detection (carried from N1) — needs F16 log-tap (privacy-gated); v1 uses stall heuristic.
N6 Background bitfield/getPeers polling — Narrow-key discipline (0.85 B6).
N7 C1 cap contribution — F2 is restart actuation, not caps (B11).
N8 New TorrentHoldReason, lane mutation — Not applicable; need one ⇒ CR.
N9 Payload deletion — Never. Restart preserves files.
N10 Changes to AT-01 maps, factory follow-torrent=mem, exact hint — Standing invariants.
§1.4 Measurement discipline
Stall detection is a Gannet heuristic over narrow keys, labelled as such, never presented as ground-truth swarm health. numSeeders/connections are among connected peers, not swarm truth. Recovery outcomes are engine-actual and read-back-labelled. A signal that is Unknown is never rendered as healthy, stalled, or "all clear". F2 never claims to know a specific tracker failed — it knows the torrent stopped making progress.
§2 — Model and semantics
§2.1 Configuration
SwarmRecoveryConfig {
  Version:int
  MasterEnabled:bool              // default true
  StallSpeedThresholdBps:long     // default 1024 (1 KiB/s)
  StallDwellMs:int                // default 60000
  ProgressWindowMs:int            // default 120000 (window to measure "no progress")
  MaxRecoveryAttempts:int         // default 2 (circuit breaker)
  RecoveryCooldownMs:int          // default 600000 (min gap between recoveries per torrent)
  SubstituteTrackerList:[string]  // bundled default + user-configurable, validated
  EnablePexLsdAdvisory:bool       // default true (AD-88-01: advisory/Doctor only, NOT an action)
  EnableTrackerSubstitution:bool  // default true (recovery action 1, public only, ADDITIVE per AD-88-02)
}
Validation: thresholds ≥ 0; dwells ≥ 0; MaxRecoveryAttempts ≥ 1; tracker URIs well-formed. Invalid config ⇒ inert + Doctor + journal, never a silent clamp.
§2.2 Stall detection (pure evaluator)
A torrent is a candidate when: status is active/downloading, not complete, and over ProgressWindowMs its completedLength has not advanced while downloadSpeed < StallSpeedThresholdBps, sustained for StallDwellMs. Sub-signals recorded for diagnosis (never as sole triggers): numSeeders == 0, connections == 0. Per-torrent progress state (last completedLength, timestamps) is injected state; the evaluator is a pure function of (snapshot, config, recoveryState, now). Unknown factors never assert stall — a missing signal degrades to "cannot determine", not "stalled".
§2.3 Private / public safety (load-bearing)
isPrivate is detected from torrent metadata (B7), labelled as metadata-derived. For private torrents: no PEX/LSD enablement (private trackers forbid it), no tracker substitution (privacy + ToS), and any recovery is Ask-first. For public torrents: the recovery ladder applies. A torrent whose privacy status is Unknown is treated as private for safety (fail-safe), never auto-recovered.
§2.4 Recovery action ladder
Escalation per stalled public torrent, each step a Gate-routed restart via RestartTorrentRowAsync (B9), with restart_required=true journaled:
Step 1 — Substitute trackers (AD-88-02): replace Gannet's fallback announce list with the validated substitute list; aria2 `bt-tracker` APPENDS these to the torrent's embedded announce URIs. It never removes embedded trackers (full removal via `bt-exclude-tracker=*` is out of scope).
Step 2 — Circuit-break: after MaxRecoveryAttempts with no improvement, stop auto-recovery and raise a Doctor case.
PEX/LSD (AD-88-01): advisory/Doctor only ("PEX/LSD is disabled globally; enabling it may improve swarm health"), never a per-torrent action — the real options are global ADD_ONLY with no per-torrent slot.
DHT: F2 checks whether DHT is enabled globally; if disabled it surfaces an advisory/Doctor case recommending enablement. It does not restart aria2 to enable DHT and does not rotate bootstrap nodes (B6 CANNOT).
Budget: every recovery restart is subject to Gate cool-down (300 s), daily cap (6), flap guard, and F2's own RecoveryCooldownMs + MaxRecoveryAttempts. F2 never restarts aggressively; latency is bounded and disclosed.
§2.5 Narrow-key compatibility
Stall detection rides the Observer cadence using narrow keys only — no new polling loop, no background bitfield/getPeers, 0 new RPC. Recovery actions are event-driven (stall confirmed ⇒ gated restart), not cadence-driven. If F2 is found to need wider signals, raise CR-88-02 before code — do not widen the Observer cost model (CR-86-01 precedent).
§2.6 Honest limits
Detection is a stall heuristic, not tracker-failure truth. Precise announce-failure detection needs F16 (deferred, privacy-gated).
DHT rotation/inspection is an aria2 CANNOT; F2 only checks/recommends DHT-enabled state.
Recovery is restart-scoped — a restart resets peer connections; latency bounded by Gate cool-down (300 s) + restart time. Not instant, not reactive-per-second.
Tracker substitution is public-torrent-only; never applied to private or Unknown-privacy torrents. "Substitution" is additive: Gannet fallback trackers are appended to the torrent's embedded announce list; embedded trackers are never removed (AD-88-02). PEX/LSD are global add-time options and are advisory only — F2 never toggles them per torrent (AD-88-01).
Recovery is rate-limited by the Gate and by F2's circuit breaker; a genuinely dead swarm will exhaust attempts and surface a Doctor case, not loop.
False positives are possible (a slow-but-healthy swarm can look stalled); mitigated by dwell + multi-signal, disclosed rather than hidden.
Runs only while Gannet runs (settled OQ7); torrent-slot-only (inherited).
The substitute-tracker list is policy/data — user-configurable with a bundled default, well-formedness validated, never injected on private torrents.
§3 — Gates and invariants
G1 Payload files never deleted; restart preserves files.
G2 Every recovery write/restart routes through the Gate. Zero direct engine writes bypassing it.
G3 No Git operations.
G4 Production profile untouched; disposable --test-mode --test-profile only.
G5 No fixture seeding, no fake torrent state. Real-engine DPs use real torrents.
G6 AT-01 golden maps byte-identical; factory follow-torrent=mem; exact hint verbatim.
G7 DeskPet for every manual/UI test; per-DP tier + reason.
G8 Redaction: no passkeys, RPC secrets, magnet URIs, tracker tokens.
G9 No self-acceptance language.
G10 Release 0/0; full suite green; zero baseline tests missing (TRX diff).
G11 No new polling loop; no background bitfield/getPeers; stall detection rides Observer cadence with 0 new RPC.
G12 Frozen §5 IDs; deviations only via CR.
G13 Gate cool-down, daily cap, circuit breaker, flap guard, autonomy never bypassed.
G14 Production composition root proven (B10 + DP-07). Harness-only wiring is a fail.
G15 Never apply PEX/LSD or tracker substitution to a private or Unknown-privacy torrent.
§4 — Contract (actuation, no C1)
F2 registers no C1 contributor and calls no GlobalApplier. It is a Gate-routed recovery actuator: stall detection rides Observer snapshots; on a confirmed stall of a public torrent it requests a recovery action, which the Gate adjudicates and the shipped RestartTorrentRowAsync executes. MasterEnabled=false ⇒ no detection, no recovery. Dispose unsubscribes. Recovery attribution travels in the journal and the UI, not a new cause value.
§5 — Requirement list (FROZEN IDs, one pin each, 56 new pins)
Files: Task088SwarmRecoveryTests.cs (42 unit) and Task088IntegrationTests.cs (14 integration).
Integration set = {09, 13, 17, 23, 24, 25, 28, 29, 31, 32, 36, 37, 38, 55} (14). Every pin states what break makes it fail and carries a wired-production / view-model-only / unit column.
5.1 Detection model & config
R-88-01 Round-trip SwarmRecoveryConfig — Swarm_Config_RoundTrips
R-88-02 Validate stall thresholds and dwells — Swarm_StallThresholdsValidated
R-88-03 Missing store ⇒ documented defaults — SwarmStore_MissingAppliesDefaults
R-88-04 Persist via versioned atomic write — SwarmStore_AtomicWriteVersioned
R-88-05 Reject corrupt store without throwing — SwarmStore_CorruptRejectedNoThrow
R-88-06 Validate substitute-tracker URIs — Swarm_SubstituteTrackerUrisValidated
R-88-07 Invalid config ⇒ inert + Doctor, never silent clamp — Swarm_InvalidConfigInertNotClamped
R-88-08 Enforce MaxRecoveryAttempts ≥ 1 and cooldown bounds — Swarm_RecoveryBudgetBoundsEnforced
5.2 Stall detection (pure evaluator)
R-88-09 Build one frozen composite snapshot per torrent — Swarm_FrozenCompositeSnapshot
R-88-10 Evaluate purely and deterministically — Swarm_EvaluatorPureDeterministic
R-88-11 Detect stall = active + non-complete + no progress + low speed — Swarm_StallDetectionCriteria
R-88-12 Track completedLength over the progress window via injected state — Swarm_ProgressStateInjected
R-88-13 Record sub-signals (numSeeders=0, connections=0) for diagnosis — Swarm_SubSignalsRecorded
R-88-14 Evaluate only non-complete torrents — Swarm_OnlyNonCompleteEvaluated
R-88-15 Require sustained dwell; no flapping — Swarm_StallRequiresSustainedDwell
R-88-16 Unknown factor ⇒ "cannot determine", never "stalled" — Swarm_UnknownNeverAssertsStall
5.3 Private / public safety
R-88-17 Detect privacy as F2-local TorrentPrivacy {Public, Private, Unknown} (AD-88-04): metadata-derived; absent metadata ⇒ Unknown — Swarm_PrivateDetected
R-88-18 Private ⇒ no PEX/LSD enablement — Swarm_PrivateNoPexLsd
R-88-19 Private ⇒ no tracker substitution — Swarm_PrivateNoTrackerSubstitution
R-88-20 Private ⇒ Ask-first for any recovery — Swarm_PrivateAskFirst
R-88-21 Unknown privacy ⇒ treated as private (fail-safe), never auto-recovered, Ask-first only (AD-88-04 tri-state) — Swarm_UnknownPrivacyFailsSafe
5.4 Recovery actions & Gate
R-88-22 Expose recovery actions exactly {SubstituteTrackers, CircuitBreak} (AD-88-01: PEX/LSD advisory only, not an action) — Swarm_RecoveryActionsExact
R-88-23 Route every recovery through the Gate — Swarm_AllRecoveryThroughGate
R-88-24 Respect Gate cool-down — Swarm_GateCooldownRespected
R-88-25 Respect Gate daily cap — Swarm_GateDailyCapRespected
R-88-26 Escalate in order PEX/LSD → trackers → circuit-break — Swarm_RecoveryEscalationOrder
R-88-27 Enforce MaxRecoveryAttempts circuit breaker — Swarm_CircuitBreakerEnforced
R-88-28 Restart preserves payload — Swarm_RestartPreservesPayload
R-88-29 Restart uses shipped RestartTorrentRowAsync — Swarm_RestartUsesShippedPath
R-88-30 Journal every recovery with reason — Swarm_RecoveryJournaledWithReason
5.5 PEX/LSD & tracker substitution & DHT
R-88-31 PEX/LSD advisory only (AD-88-01): real keys `enable-peer-exchange` / `bt-enable-lpd` are global ADD_ONLY; never auto-enabled, never a per-torrent write — Swarm_PexLsdPerBinding
R-88-32 Substitute trackers via bt-tracker per B5, public only; ADDITIVE (AD-88-02: append Gannet fallback list to embedded URIs, never remove embedded) — Swarm_TrackerSubstitutionPerBinding
R-88-33 Use validated substitute-tracker list (bundled + user); appended semantics disclosed (AD-88-02) — Swarm_SubstituteListValidated
R-88-34 Check DHT-enabled; advise if disabled; never rotate/inspect routing — Swarm_DhtCheckAndAdviseOnly
R-88-35 Never claim runtime DHT rotation — Swarm_NoDhtRotationClaim
5.6 Production wiring & lifecycle
R-88-36 Be instantiated and subscribed in the production composition root — Swarm_ProductionCompositionRootWired
R-88-37 Stall detection rides Observer cadence; no new polling loop — Swarm_RidesObserverCadenceNoNewLoop
R-88-38 Master off ⇒ no detection, no recovery, engine unchanged — Swarm_MasterOffInert
R-88-39 Unsubscribe on dispose — Swarm_DisposeUnsubscribes
R-88-40 Zero engine writes bypassing the Gate — Swarm_NoBypassGateWrites
5.7 UI
R-88-41 Render swarm-health / stall indicator — SwarmPanel_StallIndicator
R-88-42 Show recovery status and affordance — SwarmPanel_RecoveryStatusAffordance
R-88-43 Show private-torrent recovery restriction — SwarmPanel_PrivateRestrictionShown
R-88-44 Show honest-limits text (§2.6) — SwarmPanel_HonestLimits
R-88-45 Show recovery history per torrent — SwarmPanel_RecoveryHistory
R-88-46 New automation ids only; no rebind (AT-13) — SwarmPanel_At13NewIdsOnly
5.8 Doctor / journal / redaction / guards
R-88-47 Doctor cases name test/confidence/autonomy — Swarm_DoctorCasesHaveTestConfidenceAutonomy
R-88-48 Journal events with required fields — Swarm_JournalEventsRequiredFields
R-88-49 Journal change-only, no per-eval flood — Swarm_JournalChangeOnlyNoFlood
R-88-50 Redaction zero secret hits — Swarm_JournalRedactionZeroHits
R-88-51 AT-01 golden maps byte-equal — Swarm_Guards_At01GoldenMapsByteEqual
R-88-52 Preserve factory mem + exact hint — Swarm_Guards_FactoryMemAndExactHint
R-88-53 No new hold reasons, no lane mutation — Swarm_NoHoldReasonsNoLaneMutation
R-88-54 No payload deletion — Swarm_NoPayloadDeletion
R-88-55 No new polling; background 0 RPC; no bitfield/getPeers — Swarm_NoNewPollingBackgroundZeroRpc
R-88-56 Never fabricate a tracker-failure signal — Swarm_NoFabricatedTrackerFailureSignal
§6 — DeskPet DP matrix (20 DPs, per-DP tier + reason)
DP01 Swarm-health / stall indicator — UI — Affordance exists
DP02 Recovery status + affordance — UI — Affordance exists
DP03 Private-torrent restriction shown — UI — Affordance exists
DP04 Honest-limits text verbatim — UI — Affordance exists
DP05 Recovery history view — UI — Affordance exists
DP06 Master enable/disable toggle — UI — Affordance exists
DP07 WIRED-PRODUCTION PROOF (GOV-83-03/G14): shipped app, real stalled torrent, recovery via Gate, engine read-back of PEX/LSD or bt-tracker change, restart gid change, payload preserved — REAL-ENGINE — Only shipped composition root + engine read-back proves wiring; harness is a fail
DP08 PEX/LSD enable ⇒ restart ⇒ read-back — REAL-ENGINE — Value must be observed on the engine
DP09 Tracker substitution ⇒ restart ⇒ read-back (public) — REAL-ENGINE — Value must be observed on the engine
DP10 Private torrent ⇒ Ask-first, no auto recovery — REAL-ENGINE — Safety default needs engine proof
DP11 Gate cool-down suppression (rapid stalls ⇒ ≤1 recovery) — REAL-ENGINE — Suppression proven by absence of restarts
DP12 Engine-down ⇒ inert — REAL-ENGINE — Requires real engine-down state
DP13 Stall detection determinism — API — Pure evaluator
DP14 Unknown privacy ⇒ treated private, never auto-recovered — API — Controlled privacy-state absence
DP15 No background bitfield/getPeers (0 RPC) — API — RPC-count assertion
DP16 Recovery escalation order — API — Injected stall sequence
DP17 Bounded stress: stall cycles, recovery counts — API — Injected clock over many events
DP18 Redaction byte scan — API — Byte-level
DP19 Guards: AT-01 / factory mem / hint / AT-13 — API — Byte/string equality
DP20 Restart preserves payload — API — File-presence assertion
Totals: 6 UI / 6 REAL-ENGINE / 8 API = 20.
§7 — Exchanges (2 required)
Format: claim / manual_check / decision / expected_failure_class / transcript / journal. Oracle independence required.
Pre-run — semantics. Claim: F2 detects stalls from narrow keys only (never a fabricated tracker-failure signal); private and Unknown-privacy torrents are never auto-recovered; recovery is Gate-budgeted.
expected_failure_class: private_torrent_auto_recovered (secondary tracker_failure_signal_fabricated, recovery_bypasses_gate).
manual_check: R-88-16/17/20/21/56 pins + two discriminating cases — (a) a stalled private torrent ⇒ Ask-first, zero auto restarts; (b) stall asserted only from completedLength/downloadSpeed narrow keys, with no tracker-error input anywhere in the decision.
Post-run — wiring and budget. Claim: the engine is instantiated and subscribed in the shipped app; recovery reaches the engine only through the Gate via the shipped restart path; cool-down bounds recoveries; no background bitfield/getPeers RPC occurs.
expected_failure_class: unwired_production_entry_point (secondary gate_bypass_recovery, background_bitfield_poll).
manual_check: DP-07 (shipped composition root + read-back + gid change), DP-11 (cool-down suppression), DP-15 (0 background RPC). A harness-only trace does not satisfy this exchange (G14).
§8 — Journal, Doctor, linter
Events (fields: ts, event, torrent_id, stall_reason, sub_signals, privacy, action, gate_verdict, restart_required, attempt, reason): swarm.stall_detected, swarm.recovery_requested, swarm.gate_blocked, swarm.restart_pending, swarm.pexlsd_enabled, swarm.trackers_substituted, swarm.circuit_broken, swarm.config_changed, swarm.flag_changed, swarm.recovered, swarm.invalid_store. Change-only; no per-evaluation flood.
Doctor cases (test, confidence basis, autonomy default; never auto-fix payload): repeated stall with exhausted recovery attempts; private torrent stalled (advisory only); DHT disabled; substitute-tracker list empty/invalid; swarm-recovery disabled while user expects it; newer store version.
Linter: reuse F10 classes (B14). New class ⇒ CR.
§9 — Soaks
DEFERRED to final integrated validation per AD-82-02 (owner directive, 2026-11-20). No per-task soak gate applies to 0.88. Recorded once as RES-88-01 (DEFERRED-BY-OWNER), rolled into the final system soak. Not waived. The deferral covers soaks only — not §6 functional DPs or UI observation.
Bounded stress required now (ordinary pins/integration, raw counts): 300 stall/recovery cycles ⇒ Gate holds reported, recoveries ≤ budget, circuit-breaker fires at MaxRecoveryAttempts, journal counts bounded, 0 background RPC; 200 config edits ⇒ debounce holds, ≤1 publish per settled value, trailing settle once.
§10 — Evidence and report format
docs/evidence/TASK-0.88/RESULTS.md, in order: status line; §0 binding table B1–B20 with anchors + hashes, B2 detection-path verdict and B10 production composition root explicit; §5 manifest (56 rows, wired/view-model/unit column); §6 DP matrix (20 rows, 6/6/8); §7 exchanges; §9 bounded stress; guards; redaction (explicit pattern list, counts, archived output); counts arithmetic vs 2256 Core + 4 Installer; environment; ledger; G1–G15 attestation; records. Layout mirrors 0.87.
§11 — Definition of done
56/56 pins · 20/20 DPs with tiers/reasons, including DP-07 wired-production · 2/2 exchanges · bounded stress raw counts · guards green · redaction zero hits · Release 0/0 · TRX reconciled, zero baseline loss · §0 binding complete with B10 satisfied in the shipped app and B2 detection path recorded · §0.4 encoding clean · CRs resolved or logged · ledger updated · no self-acceptance. Soak deferred per AD-82-02, recorded not waived. Then: posted to reviewer; owner acceptance pending.
End of TASK-0.88-SPEC v1.1.

## Amendment log (v1.0 → v1.1)
- **AD-88-01** (CR-88-01 APPROVED): real PEX/LSD keys `enable-peer-exchange` / `bt-enable-lpd` are global ADD_ONLY with no per-torrent slot. PEX/LSD become advisory/Doctor only; v1 ladder = {SubstituteTrackers, CircuitBreak}. Applied to B4, §1.2, N5, §2.1, §2.4, R-88-22/31.
- **AD-88-02** (CR-88-02 APPROVED): `bt-tracker` is additive — append Gannet's validated fallback list to the torrent's embedded announce URIs; never remove embedded trackers; `bt-exclude-tracker=*` out of scope. Applied to B5, §2.4, §2.6, R-88-32/33.
- **AD-88-03** (CR-88-03 APPROVED): legend F2 re-scoped, `PANEL-SWARM` allocated, §C upstream-F2 collision added — applied to FEATURE-ID-LEGEND.md.
- **AD-88-04** (CR-88-04 APPROVED): F2-local `TorrentPrivacy {Public, Private, Unknown}`; absent metadata ⇒ Unknown ⇒ fail-safe private (no auto recovery, Ask-first); Unknown also degrades stall to "cannot determine". Applied to B7, §2.3, R-88-16/17/21.
- **AD-88-05** (CR-88-05 APPROVED): B15 NOTE — Phase 2 by code range; ROADMAP label corrected; no code impact.
- Frozen §5 IDs unchanged (56 pins; integration set {09,13,17,23,24,25,28,29,31,32,36,37,38,55}). Frozen §6 unchanged (20 DPs; 6 UI / 6 REAL-ENGINE / 8 API).

Implementer notes: (1) §0 complete — B2 validated option (b): stall inputs exist, tracker-failure signal does not; five CRs raised and adjudicated before code. (2) F2 is actuation: every recovery restart routes through the Gate and the shipped `RestartTorrentRowAsync` path; no global PEX/LSD write, no new polling loop. (3) Build R-88-16/21/56 and R-88-18/19 first — Unknown-never-asserts-stall, Unknown-privacy fail-safe, no fabricated tracker signal, and private never gets tracker substitution are the safety cores.

Feature code authorized after v1.1 SHA and GOV-85-03 self-audit are posted to reviewer. Owner acceptance pending; no self-acceptance.
