TASK 0.87 — F6 Bitfield Tiers & Streaming Piece Prioritization (Foundation Slice)
Spec ID: TASK-0.87-SPEC · Version: 1.1 (re-frozen after §0 CR adjudication) · Author: Qwen · Date: 2026-11-22
Amendments (all APPROVED Option 1 by Qwen, 2026-11-22): AD-87-01 (CR-87-01 capability re-scope), AD-87-02 (CR-87-02 F6 legend identity), AD-87-03 (CR-87-03 binding-label disclosures). Applied below; governance record at docs/evidence/TASK-0.87/qwen/governance-adoption.txt.
Feature anchor: F6 = Bitfield Tiers & Streaming Piece Prioritization, namespace A per docs/engineering/FEATURE-ID-LEGEND.md. Group 1 Engine. Allocate PANEL-PIECE.
Depends on: 0.86 F12 (on-demand bitfield inspector precedent), 0.85 F4 (narrow-key discipline), 0.83 F18 (Gate-routed per-torrent actions), 0.78 F7 (apply scopes), 0.70–0.77 Observer/Journal/Gate/Doctor.
Platform scope: Windows only (upstream R5).
Soak posture: DEFERRED to final integrated validation per AD-82-02. Recorded once as RES-87-01 DEFERRED-BY-OWNER. See §9.
§0 — Freeze, binding, governance (MANDATORY FIRST STEP)
§0.1 Freeze
Record in docs/evidence/TASK-0.87/spec-freeze.txt: full 64-hex SHA256, char count, byte count. §5 IDs frozen. Deviations require CR-87-xx raised before code, adjudicated, appended as a dated amendment. If scope must shrink, shrink the claim by CR — never defer evidence for claimed scope.
§0.2 Binding pass (deliverable §0 of RESULTS.md)
Table: contract → file + line → confirmed shape → full 64-hex SHA256 of that source file.
#
	Contract
	Must confirm


B1
	FEATURE-ID-LEGEND.md F6 row, namespace A
	Title anchoring; allocate PANEL-PIECE


B2
	bt-prioritize-piece capability — THE critical row. Live (in changeOption exception list) or restart-scope? Supports head/tail with byte SIZE? Supports strict ascending/sequential at all? Verify on bundled aria2 1.37.0, not only the review/master. If restart-scope and/or head-tail-only, that reshapes §2.2 and §2.3 — raise CR-87-01 rather than assume.
	Decide live-vs-restart and sequential support from observed/manual evidence


B3
	bt-prioritize-piece format and default (e.g. head[=SIZE],tail[=SIZE]; default SIZE)
	Confirm exact syntax and default sizing


B4
	select-file all-or-nothing; no per-file priority levels
	Confirm; drives §1.3 N2


B5
	getFiles availability at apply time for file-size computation
	Needed to convert percent→bytes


B6
	Observer narrow keys — confirm bitfield remains forbidden; F6 must NOT widen the cadence
	0.85 B6 / CR-86-01 precedent


B7
	On-demand bitfield read path (F12 inspector precedent) for preview-ready
	Not background


B8
	Gate API: Evaluate, cool-down 300 s, daily cap 6, flap guard, autonomy, private→AskFirst
	Applies to every priority-change


B9
	changeOption pending-option / restart semantics (AD-87-03: resolved to persist + Gate-reconnect via RestartTorrentRowAsync, journal restart_required=true; no auto-restart from SettingsService)
	If restart-scope, how the option queues and applies


B10
	PRODUCTION COMPOSITION ROOT for F6 (GOV-83-03, mandatory)
	Where the piece-priority controller is instantiated and subscribed in the shipped app; what triggers applies; where it writes via Gate. Constructor + test usage is not a pass


B11
	C1 — confirm F6 registers no contributor (actuation, not caps)
	F6 writes per-torrent options, not global caps


B12
	aria2 CANNOT list: no per-file priority, no strict sequential if B2 confirms
	Per Z.ai Table 2 (AD-87-03: documentation-derived, corroborated by bundled aria2 --help live-probe; NOT repo-anchored, same posture as 0.85/0.86)


B13
	Atomic versioned store + JournalRedactor
	Reuse


B14
	Linter classes (F10 per legend; spec v1.0 said F7/F9 — mislabel corrected by AD-87-03; actual classes LinterDomain/LinterRegistry/LinterRules, no new class)
	Reuse; new class ⇒ CR


B15
	TorrentBuildOrder.Phases — F6 phase (Group 1 Engine) + deps
	Placement


B16
	AT-01 golden-map + exact-hint; AT-13 automation-id
	Verbatim


B17
	Test harness; TRX baseline 2200 Core + 4 Installer
	Post-0.86


B18
	AD-82-02, GOV-83-03, GOV-85-03 verbatim
	Soak deferral; wiring mandate; self-audit


B19
	0.84/0.85/0.86 patterns (frozen snapshot, Unknown-never-healthy, poll-hook/event driver, read-only vs actuation distinction)
	Mirror; do not re-invent


B20
	Encoding integrity of the saved spec
	§0.4
Conflict rule: any contradiction ⇒ STOP, raise CR-87-xx, await adjudication. Do not invent a parallel apply path, a new polling loop, a new hold reason, or a live reactive piece-picker the platform does not expose.
§0.3 Governance
GOV-87-01 author = classifier. GOV-87-02 selection without repo access; conditional on B2/B4/B9/B10. GOV-83-03 (carried, mandatory) — B10 + wired-production DP DP-07. GOV-85-03 (carried, standing) — pre-post self-audit, §0.5.
§0.4 Encoding integrity (pre-freeze)
Scan for mojibake/tool artifacts (ΓÇö, ┬º, â€, \u00, \x1a, <system-reminder>, [Tool result]). Zero hits outside the fenced pattern definition. Archive output.
§0.5 Self-audit (GOV-85-03, standing)
§5: rows recounted = 56; declared = 56 (42 unit + 14 integration). Integration set enumerated in §5 header. Reconciled ✓.
§6: rows recounted = 20; declared = 20 (6 UI + 6 REAL-ENGINE + 8 API). Reconciled ✓.
Retained-unmapped: none anticipated; any at classification must be listed and reconciled.
§1 — Scope
§1.1 Ships-first-as slice
A user-initiated piece-priority controller that sets aria2's piece-prioritization mode per torrent at or near download start, routed through the Gate, with an honest latency and capability profile.
F6 registers no C1 contributor. Unlike F12 (read-only), F6 is actuation: it writes a per-torrent option (bt-prioritize-piece) and, if that option is restart-scope (per B2), performs a Gate-routed restart. It takes no other torrent actions and never deletes payload.
Shipped modes are exactly {RarestFirst, HeadTail}: RarestFirst (default; aria2 default, no bt-prioritize-piece) and HeadTail (head+tail at tunable %). Per AD-87-01 (B2 confirmed on bundled aria2 1.37.0: `--bt-prioritize-piece=head[=SIZE],tail[=SIZE]`, no ascending form; `stream-piece-selector=inorder` is HTTP/FTP-only), a strict Sequential mode does NOT exist in aria2 and is DEFERRED: it is delivered only as a labelled head-heavy approximation (raise HeadPercent into 10–20%) or in v2, and is never claimed as strict ascending. See N3 and §2.6.
§1.2 In scope
PiecePriorityConfig: mode + tunable head/tail percentages with validated bounds.
Mode translation to bt-prioritize-piece (percent→bytes via getFiles at apply time).
Preview engagement: explicit user action only; source recorded; journaled; never inferred automatically.
Gate routing for every apply; cool-down, daily cap, flap guard, private Ask-first.
Narrow-key compatibility: no background bitfield polling; preview-ready via on-demand read or completedLength approximation.
Production composition root (B10 / DP-07).
UI: mode selector (New Download), preview toggle, percent editor, mode badge, preview-ready indicator, honest-limits text.
Doctor cases, journal, redaction, guards.
Evidence: 56 pins, 20 DPs, 2 §7 exchanges, bounded stress, TRX arithmetic.
§1.3 Non-goals
#
	Non-goal
	Reason


N1
	Reactive per-piece tuning / continuous piece re-prioritization
	Gate cool-down (300 s) + daily cap (6) + restart-scope make this infeasible. Disclose latency instead.


N2
	Per-file priority levels
	select-file is all-or-nothing; aria2 has no per-file priority (B4/B12).


N3
	Strict ascending sequential (AD-87-01: aria2 1.37.0 lacks it; deferred to labelled head-heavy approx/v2 — B2 confirmed)
	Contingent on B2; else head-heavy approximation or defer. Do not promise.


N4
	Background bitfield/getPeers polling
	Narrow-key discipline (0.85 B6). F6 is event-driven, not cadence-driven.


N5
	C1 cap contribution
	F6 is per-torrent actuation, not a global-cap contributor (B11).


N6
	New TorrentHoldReason, lane mutation
	Not applicable; need one ⇒ CR.


N7
	Payload deletion
	Never. Restart preserves files.


N8
	Changes to AT-01 maps, factory follow-torrent=mem, exact hint
	Standing invariants.
§1.4 Measurement discipline
bt-prioritize-piece read-back is engine-actual and labelled as read-back. File sizes and percent→bytes are Gannet derivations, labelled. Preview-ready is an estimate (on-demand bitfield or completedLength), labelled as such, never shown as guaranteed playable. A capability aria2 lacks (sequential, live per-piece) must never be presented as available.
§2 — Model and semantics
§2.1 Configuration
PiecePriorityConfig {
  Version:int
  MasterEnabled:bool            // default true
  DefaultMode:enum              // default RarestFirst
  HeadPercent:double            // default 2.0
  TailPercent:double            // default 2.0
  PercentMax:double             // default 25.0 (bound)
  PreviewDefault:bool           // default false
}
Modes = { RarestFirst, HeadTail }   // AD-87-01: Sequential deferred (head-heavy approx labelled, not a shipped mode)
Validation: 0 < HeadPercent ≤ PercentMax, 0 < TailPercent ≤ PercentMax; PercentMax ≤ 50. Invalid config ⇒ inert + Doctor + journal, never a silent clamp.
§2.2 Mode translation
RarestFirst ⇒ no bt-prioritize-piece (aria2 default behaviour). Read-back confirms option absent/default.
HeadTail ⇒ bt-prioritize-piece=head=H,tail=T where H = round(HeadPercent/100 × fileSize), T = round(TailPercent/100 × fileSize), fileSize from getFiles at apply time.
Sequential (DEFERRED — AD-87-01): aria2 1.37.0 has no strict ascending form for bt-prioritize-piece. A user selecting "Sequential" gets a labelled head-heavy approximation (HeadPercent raised into 10–20%) with honest-limits disclosure, or the selection is deferred to v2. Never presented as true sequential.
Metadata-pending downloads (magnets): file sizes unknown at start ⇒ use aria2's `SIZE=1M` default (AD-87-01), journal `piece.size_deferred`, and recompute head/tail bytes on metadata completion via the existing metadata-completion event. Disclosed: one-restart latency.
§2.3 Preview engagement — user-initiated only
Preview is never inferred automatically. Engagement is a discrete user action on a named UI affordance (a "Stream / Preview" control in the New Download dialog and/or the download context menu). On engagement:
the source is recorded (affordance id, user gesture, timestamp);
preview.engaged is journaled; engagement persisted per-torrent;
engagement selects the preview-appropriate mode (HeadTail or Sequential) unless the user explicitly overrode the mode;
disengagement journals preview.disengaged.
A torrent with no recorded user engagement is RarestFirst and must never be switched by the system.
§2.4 Gate routing and budget (load-bearing)
Every piece-priority apply is a per-torrent write routed through the Gate:
cool-down 300 s, daily cap 6, flap guard, circuit breaker all respected;
if the apply is restart-scope (B2), the restart is itself the gated action and must preserve payload (no deletion);
private-tracker torrents ⇒ Ask-first for any restart-based apply;
latency is disclosed honestly: a mode change is not instant; it is bounded by the Gate cool-down and, for restart-scope, by restart time. The UI must state this rather than imply immediate effect.
§2.5 Narrow-key compatibility
F6 is event-driven, not cadence-driven: applies fire on download-added and on explicit user toggle, not on a polling loop. F6 issues zero background bitfield/getPeers RPC (G-narrow). Preview-ready is computed on-demand (inspector, the F12 B7 path) or approximated from completedLength, labelled as an estimate. If F6 is found to need background piece state, raise CR-87-02 before code — do not silently widen the Observer cost model (CR-86-01 precedent).
§2.6 Honest limits
No reactive per-piece tuning. Mode changes are rare, user-initiated, Gate-budgeted.
Mode-change latency is bounded by Gate cool-down (300 s) and, for restart-scope applies, by restart time. Not instant.
Sequential is contingent on B2. If aria2 lacks strict ascending, F6 ships head-heavy approximation or defers; it never claims sequential it cannot deliver.
No per-file priority levels (select-file is all-or-nothing).
Preview-ready is an estimate, not a playback guarantee.
bt-prioritize-piece is CONFIRMED restart-scope (AD-87-01): classified RESTART_RESUME at OptionClassification.cs:140-144, absent from the six live per-torrent options (`:23-27`); applied via persist + Gate-reconnect (RestartTorrentRowAsync), journal restart_required=true — not a live changeOption.
Runs only while Gannet runs (settled OQ7); torrent-slot-only (inherited).
§3 — Gates and invariants
ID
	
Invariant


G1
	
Payload files never deleted; restart preserves files.


G2
	
Every piece-priority write routes through the Gate. Zero direct engine writes bypassing it.


G3
	
No Git operations.


G4
	
Production profile untouched; disposable --test-mode --test-profile only.


G5
	
No fixture seeding, no fake torrent state. Real-engine DPs use real torrents.


G6
	
AT-01 golden maps byte-identical; factory follow-torrent=mem; exact hint verbatim.


G7
	
DeskPet for every manual/UI test; per-DP tier + reason.


G8
	
Redaction: no passkeys, RPC secrets, magnet URIs, tracker tokens.


G9
	
No self-acceptance language.


G10
	
Release 0/0; full suite green; zero baseline tests missing (TRX diff).


G11
	
No background bitfield/getPeers polling; no new polling loop. Event-driven applies only.


G12
	
Frozen §5 IDs; deviations only via CR.


G13
	
Gate cool-down, daily cap, circuit breaker, flap guard, autonomy never bypassed.


G14
	
Production composition root proven (B10 + DP-07). Harness-only wiring is a fail.


G15
	
Only bt-prioritize-piece (and restart) is written; no other per-torrent option mutated.
§4 — Contract (actuation, no C1)
F6 registers no C1 contributor and calls no GlobalApplier. It is a Gate-routed per-torrent actuator: on a user-initiated event it computes the target mode, translates to bt-prioritize-piece (with getFiles sizing), and applies via the Gate — restarting if the option is restart-scope (B2/B9). MasterEnabled=false ⇒ no applies. Dispose unsubscribes. Apply attribution travels in the journal and the UI badge.
§5 — Requirement list (FROZEN IDs, one pin each, 56 new pins)
Files: Task087PiecePriorityTests.cs (42 unit) and Task087IntegrationTests.cs (14 integration).
Integration set = {10, 12, 13, 14, 19, 24, 25, 26, 27, 29, 32, 36, 37, 38} (14). Every pin states what break makes it fail and carries a wired-production / view-model-only / unit column.
5.1 Mode model & config
ID
	
SHALL
	
Pin


R-87-01
	
Round-trip PiecePriorityConfig
	
Piece_Config_RoundTrips


R-87-02
	
Expose modes exactly {RarestFirst, HeadTail, Sequential-or-Approx}
	
Piece_ModesExact


R-87-03
	
Validate head/tail percent bounds
	
Piece_PercentBoundsEnforced


R-87-04
	
Default mode = RarestFirst
	
Piece_DefaultRarestFirst


R-87-05
	
Persist via versioned atomic write
	
PieceStore_AtomicWriteVersioned


R-87-06
	
Reject corrupt store without throwing
	
PieceStore_CorruptRejectedNoThrow


R-87-07
	
Missing store ⇒ defaults
	
PieceStore_MissingAppliesDefaults


R-87-08
	
Invalid config ⇒ inert + Doctor, never silent clamp
	
Piece_InvalidConfigInertNotClamped
5.2 Mode translation & application
ID
	
SHALL
	
Pin


R-87-09
	
RarestFirst ⇒ no bt-prioritize-piece
	
Piece_RarestFirstOmitsOption


R-87-10
	
HeadTail ⇒ bt-prioritize-piece=head,tail from percent×filesize
	
Piece_HeadTailTranslates


R-87-11
	
R-87-11: Sequential deferred per AD-87-01 ⇒ labelled head-heavy approximation (HeadPercent 10-20%), never claimed strict ascending; disclose in honest-limits
	
Piece_SequentialPerBinding


R-87-12
	
Read file sizes on-demand at apply time (getFiles), not background
	
Piece_FileSizesOnDemandAtApply


R-87-13
	
Apply respects B2 live/restart semantics
	
Piece_ApplyRespectsLiveOrRestart


R-87-14
	
Restart-scope apply records pending + restart intent
	
Piece_RestartApplyRecordsPending


R-87-15
	
Never promise reactive per-piece tuning
	
Piece_NoReactivePerPiece


R-87-16
	
Percent→bytes exact, no off-by-one at boundaries
	
Piece_PercentToBytesExact
5.3 Preview engagement & recording
ID
	
SHALL
	
Pin


R-87-17
	
Preview engaged only by explicit user action
	
Piece_PreviewUserInitiatedOnly


R-87-18
	
Record engagement source (affordance id + timestamp)
	
Piece_EngagementSourceRecorded


R-87-19
	
Journal preview.engaged
	
Piece_EngagementJournaled


R-87-20
	
Journal preview.disengaged
	
Piece_DisengagementJournaled


R-87-21
	
Persist engagement per-torrent
	
Piece_EngagementPersisted


R-87-22
	
Engagement selects preview mode unless user overrides
	
Piece_EngagementSelectsMode


R-87-23
	
Never auto-infer preview intent
	
Piece_NoAutoInferPreview
5.4 Gate routing & budget
ID
	
SHALL
	
Pin


R-87-24
	
Route every piece-priority apply through the Gate
	
Piece_AllAppliesThroughGate


R-87-25
	
Respect Gate cool-down (≤1 per torrent per 300 s)
	
Piece_GateCooldownRespected


R-87-26
	
Respect Gate daily cap (≤6/day)
	
Piece_GateDailyCapRespected


R-87-27
	
Respect Gate flap guard
	
Piece_GateFlapGuardRespected


R-87-28
	
Disclose apply latency honestly (not instant)
	
Piece_ApplyLatencyDisclosed


R-87-29
	
Private tracker ⇒ Ask-first for restart applies
	
Piece_PrivateAskFirstOnRestart


R-87-30
	
Restart preserves payload; no deletion
	
Piece_RestartPreservesPayload
5.5 Narrow-key discipline & bitfield
ID
	
SHALL
	
Pin


R-87-31
	
No background bitfield polling
	
Piece_NoBackgroundBitfieldPolling


R-87-32
	
Bitfield read on-demand only (inspector/preview-ready)
	
Piece_BitfieldOnDemandOnly


R-87-33
	
Preview-ready from on-demand bitfield OR completedLength, labelled estimate
	
Piece_PreviewReadyLabelledEstimate


R-87-34
	
Zero new RPC on background cadence
	
Piece_ZeroBackgroundRpc


R-87-35
	
Mode state readable without bitfield
	
Piece_ModeStateWithoutBitfield
5.6 Production wiring & lifecycle
ID
	
SHALL
	
Pin


R-87-36
	
Be instantiated and subscribed in the production composition root
	
Piece_ProductionCompositionRootWired


R-87-37
	
Apply only on event trigger; no new polling loop
	
Piece_EventDrivenNoNewLoop


R-87-38
	
Master off ⇒ no applies, inert, engine unchanged
	
Piece_MasterOffInert


R-87-39
	
Unsubscribe on dispose
	
Piece_DisposeUnsubscribes


R-87-40
	
Zero engine writes bypassing the Gate
	
Piece_NoBypassGateWrites
5.7 UI
ID
	
SHALL
	
Pin


R-87-41
	
Mode selector in New Download dialog (default RarestFirst)
	
PiecePanel_ModeSelectorDefaultRarest


R-87-42
	
Preview toggle affordance (user-initiated)
	
PiecePanel_PreviewToggleUserInitiated


R-87-43
	
Head/tail percent editor with validation messages
	
PiecePanel_PercentEditorValidation


R-87-44
	
Preview-ready indicator in inspector (on-demand)
	
PiecePanel_PreviewReadyOnDemand


R-87-45
	
Mode badge in download list
	
PiecePanel_ModeBadgeInList


R-87-46
	
Honest-limits text (no reactive per-piece; latency; sequential caveat)
	
PiecePanel_HonestLimits


R-87-47
	
New automation ids only; no rebind (AT-13)
	
PiecePanel_At13NewIdsOnly
5.8 Doctor / journal / redaction / guards
ID
	
SHALL
	
Pin


R-87-48
	
Doctor cases name test/confidence/autonomy
	
Piece_DoctorCasesHaveTestConfidenceAutonomy


R-87-49
	
Journal events with required fields
	
Piece_JournalEventsRequiredFields


R-87-50
	
Journal change-only
	
Piece_JournalChangeOnly


R-87-51
	
Redaction zero secret hits
	
Piece_JournalRedactionZeroHits


R-87-52
	
AT-01 golden maps byte-equal
	
Piece_Guards_At01GoldenMapsByteEqual


R-87-53
	
Preserve factory mem + exact hint
	
Piece_Guards_FactoryMemAndExactHint


R-87-54
	
No new hold reasons, no lane mutation
	
Piece_NoHoldReasonsNoLaneMutation


R-87-55
	
Restart preserves payload (no deletion)
	
Piece_NoPayloadDeletion


R-87-56
	
Only bt-prioritize-piece written; no other per-torrent mutation
	
Piece_OnlyPrioritizePieceWritten
§6 — DeskPet DP matrix (20 DPs, per-DP tier + reason)
UI where an affordance exists; API or REAL-ENGINE otherwise with a specific reason. "INJECTED" is a source, never a tier.
DP
	
Subject
	
Tier
	
Reason


01
	
New Download dialog mode selector (default RarestFirst)
	
UI
	
Affordance exists


02
	
Preview toggle affordance
	
UI
	
Affordance exists


03
	
Head/tail percent editor + validation
	
UI
	
Affordance exists


04
	
Mode badge in download list
	
UI
	
Affordance exists


05
	
Preview-ready indicator (inspector)
	
UI
	
Affordance exists


06
	
Honest-limits text verbatim
	
UI
	
Affordance exists


07
	
WIRED-PRODUCTION PROOF (GOV-83-03/G14): shipped app, real torrent, mode applied via Gate, engine read-back of bt-prioritize-piece
	
REAL-ENGINE
	
Only shipped composition root + engine read-back proves wiring; harness is a fail


08
	
HeadTail ⇒ bt-prioritize-piece read-back correct
	
REAL-ENGINE
	
Value must be observed on the engine


09
	
RarestFirst ⇒ option absent/default
	
REAL-ENGINE
	
Absence proven by read-back


10
	
Gate cool-down suppression (rapid toggle ⇒ ≤1 apply)
	
REAL-ENGINE
	
Suppression proven by absence of writes


11
	
Private tracker ⇒ Ask-first, no auto restart
	
REAL-ENGINE
	
Safety default needs engine proof


12
	
Engine-down ⇒ inert
	
REAL-ENGINE
	
Requires real engine-down state


13
	
Percent→bytes conversion + bounds
	
API
	
Pure conversion


14
	
Preview engagement recording (never automatic)
	
API
	
Controlled user-action simulation


15
	
No background bitfield polling (0 RPC)
	
API
	
RPC-count assertion


16
	
On-demand bitfield read (inspector only)
	
API
	
Requires controlled on-demand trigger


17
	
Bounded stress: mode changes, journal counts
	
API
	
Injected clock over many events


18
	
Redaction byte scan
	
API
	
Byte-level


19
	
Guards: AT-01 / factory mem / hint / AT-13
	
API
	
Byte/string equality


20
	
Restart preserves payload (no deletion)
	
API
	
File-presence assertion
Totals: 6 UI / 6 REAL-ENGINE / 8 API = 20.
§7 — Exchanges (2 required)
Format: claim / manual_check / decision / expected_failure_class / transcript / journal. Oracle independence required.
Pre-run — semantics. Claim: piece priority is user-initiated and Gate-budgeted, not reactive; an unengaged torrent stays RarestFirst; preview engagement is recorded with source and never inferred.
expected_failure_class: automatic_preview_engagement (secondary reactive_per_piece_tuning, unengaged_torrent_mode_changed).
manual_check: R-87-17/23/04 pins + two discriminating cases — (a) a torrent with no engagement stays RarestFirst across evaluations; (b) engagement records source + timestamp and journals preview.engaged, never firing without a user gesture.
Post-run — wiring and budget. Claim: the controller is instantiated and subscribed in the shipped app, applies reach the engine only through the Gate, the cool-down bounds applies to ≤1 per torrent per 300 s, and no background bitfield RPC occurs.
expected_failure_class: unwired_production_entry_point (secondary gate_bypass_piece_write, background_bitfield_poll).
manual_check: DP-07 (shipped composition root + read-back), DP-10 (cool-down suppression), DP-15 (0 background RPC). A harness-only trace does not satisfy this exchange (G14).
§8 — Journal, Doctor, linter
Events (fields: ts, event, torrent_id, mode_from, mode_to, head_bytes, tail_bytes, gate_verdict, restart_required, reason, engagement_source): piece.mode_changed, piece.apply_requested, piece.gate_blocked, piece.restart_pending, piece.preview_engaged, piece.preview_disengaged, piece.config_changed, piece.flag_changed, piece.recovered, piece.invalid_store. Change-only; no per-event flood.
Doctor cases (test, confidence basis, autonomy default; never auto-fix payload): apply blocked repeatedly by Gate budget; private-tracker restart requested; metadata-pending download can't size head/tail; invalid config/store; piece-priority disabled while user expects it; newer store version.
Linter: reuse F7/F9 classes (B14). New class ⇒ CR.
§9 — Soaks
DEFERRED to final integrated validation per AD-82-02 (owner directive, 2026-11-20). No per-task soak gate applies to 0.87. Recorded once as RES-87-01 (DEFERRED-BY-OWNER), rolled into the final system soak. Not waived. The deferral covers soaks only — not §6 functional DPs or UI observation.
Bounded stress required now (ordinary pins/integration, raw counts): 200 rapid mode toggles ⇒ Gate holds reported, ≤1 apply per cool-down, trailing settle once, final mode persisted and read back; 200 preview engage/disengage cycles ⇒ journal counts bounded, no flood, engagement never auto-inferred.
§10 — Evidence and report format
docs/evidence/TASK-0.87/RESULTS.md, in order: status line; §0 binding table B1–B20 with anchors + hashes and B10 production composition root explicit, plus B2's bt-prioritize-piece capability verdict stated plainly (live/restart; sequential yes/no); §5 manifest (56 rows, wired/view-model/unit column); §6 DP matrix (20 rows, 6/6/8); §7 exchanges; §9 bounded stress; guards; redaction (explicit pattern list, counts, archived output); counts arithmetic vs 2200 Core + 4 Installer; environment; ledger; G1–G15 attestation; records. Layout mirrors 0.86.
§11 — Definition of done
56/56 pins · 20/20 DPs with tiers/reasons, including DP-07 wired-production · 2/2 exchanges · bounded stress raw counts · guards green · redaction zero hits · Release 0/0 · TRX reconciled, zero baseline loss · §0 binding complete with B10 satisfied in the shipped app and B2 capability verdict recorded · §0.4 encoding clean · CRs resolved or logged · ledger updated · no self-acceptance. Soak deferred per AD-82-02, recorded not waived. Then: posted to reviewer; owner acceptance pending.
End of TASK-0.87-SPEC v1.1.

## Amendment log (v1.0 → v1.1)
- **AD-87-01** (CR-87-01 APPROVED): shipped modes {RarestFirst, HeadTail}; Sequential deferred to labelled head-heavy approximation/v2; confirmed restart-scope (`RESTART_RESUME`, OptionClassification.cs:140-144); metadata-pending = aria2 SIZE=1M + `piece.size_deferred` + recompute on metadata completion; restart path = `RestartTorrentRowAsync` persist + Gate-reconnect, journal `restart_required=true`. Applied to §1.1, §2.1, §2.2, §2.6, N3, R-87-11.
- **AD-87-02** (CR-87-02 APPROVED): legend F6 row title re-scoped, `:21` task ref corrected to 0.87, `PANEL-PIECE` allocated, F6 collision added to §C — applied to FEATURE-ID-LEGEND.md.
- **AD-87-03** (CR-87-03 APPROVED): B14 linter classes F7/F9 → F10; B12 CANNOT list recorded documentation-derived + live-probe; B9 restart path resolved to persist + Gate-reconnect. Applied to §0.2 rows B9/B12/B14.
- Frozen §5 IDs unchanged (56 pins; integration set {10,12,13,14,19,24,25,26,27,29,32,36,37,38}). Frozen §6 unchanged (20 DPs; 6 UI / 6 REAL-ENGINE / 8 API).

Implementer notes: (1) §0 is complete — B2 verdict: restart-scope, head/tail-only, NO strict sequential; CR-87-01/02/03 raised and adjudicated before code. (2) F6 is actuation, not F12-style read-only: the moment any path writes an engine option outside the Gate, it violates G2 — raise a CR. (3) Build R-87-17/23 (preview never auto-engaged) and R-87-31/34 (no background bitfield, 0 RPC) first — they are the honesty and cost-model cores. (4) R-87-13/14 (apply respects restart, records pending) and R-87-30 (restart preserves payload) load-bearing now that restart-scope is confirmed.

Feature code authorized after v1.1 SHA posted to reviewer. Owner acceptance pending; no self-acceptance.
