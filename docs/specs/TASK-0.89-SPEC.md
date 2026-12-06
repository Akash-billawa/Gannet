TASK 0.89 — F23 VPN Guard & Network Interface Binding (Foundation Slice)
Spec ID: TASK-0.89-SPEC · Version: 1.1 (re-frozen after §0 CR adjudication) · Author: Qwen · Date: 2026-11-22
Amendments AD-89-01..06 (all APPROVED by Qwen, 2026-11-22): pin count 62 (48 unit + 14 integration), Gate-routed FULL engine restart for global options, legend F23 + PANEL-VPN, event-driven NOTE, 200 ms killswitch CANNOT, AllGlobalOptions records NOTE. Governance record: docs/evidence/TASK-0.89/qwen/governance-adoption.txt.
Feature anchor: F23 = VPN Guard & Network Interface Binding, namespace A per docs/engineering/FEATURE-ID-LEGEND.md. Anchor by title. Allocate PANEL-VPN.
Depends on: 0.88 F2 (restart path), 0.87 F6 (restart path), 0.86 F12 (Unknown handling), 0.85 F4 (narrow-key discipline), 0.83 F18 (Gate-routed actions), 0.70–0.77 Observer/Journal/Gate/Doctor.
Platform scope: Windows only (upstream R5). macOS/Linux out of scope for v1.
Soak posture: DEFERRED to final integrated validation per AD-82-02. Recorded once as RES-89-01 DEFERRED-BY-OWNER. See §9.
§0 — Freeze, binding, governance (MANDATORY FIRST STEP)
§0.1 Freeze
Record in docs/evidence/TASK-0.89/spec-freeze.txt: full 64-hex SHA256, char count, byte count. §5 IDs frozen. Deviations require CR-89-xx raised before code, adjudicated, appended as a dated amendment. Reduce scope by CR, never defer evidence for claimed scope.
§0.2 Binding pass (deliverable §0 of RESULTS.md)
Table: contract → file + line → confirmed shape → full 64-hex SHA256 of that source file.
Load-bearing capability questions (§0.2 B2/B3/B4): These decide whether F23 can deliver the roadmap's "200ms killswitch" or must honestly disclose it as a CANNOT. Verify on bundled aria2 1.37.0, not documentation alone.

B1 FEATURE-ID-LEGEND.md F23 row, namespace A — Title anchoring; allocate PANEL-VPN
B2 aria2 --interface option — live or restart-scope? Verify on bundled 1.37.0. If restart-scope, F23 uses the shipped RestartTorrentRowAsync path (0.87/0.88 precedent). — Determines apply mechanism
B3 Socket-close capability — can aria2 close active sockets on interface change, or must F23 kill the aria2 process? Verify via RPC inspection / manual. If no RPC exists, the "200ms killswitch" is a CANNOT — disclose honestly. — Determines killswitch feasibility
B4 Windows adapter enumeration and state monitoring — NetworkInterface.GetAllNetworkInterfaces(), NetworkChange.NetworkAvailabilityChanged event. Confirm availability and reliability. — Event-driven, no polling
B5 aria2 disable-ipv6 — live or restart-scope? — Determines apply mechanism
B6 aria2 listen port — restart-scope (expected) — Confirms restart path
B7 Observer narrow keys — confirm F23 adds no new polling loop, no background bitfield/getPeers — 0.85/0.86/0.87/0.88 discipline. AD-89-04 NOTE: FOUNDATION.md:118 prescribes a 2 s VPN poll; v1 is strictly event-driven (`NetworkChange.NetworkAvailabilityChanged`) with 0 RPC. If Windows events prove unreliable, raise a follow-up CR before any polling fallback.
B8 Adapter state tri-state — Bound (adapter up + bound) / Unbound (adapter down) / Unknown (enumeration failed)
B9 Gate API: Evaluate, cool-down 300 s, daily cap 6, flap guard, autonomy — Applies to every pause/resume/restart
B10 Restart path — reuse 0.87/0.88's RestartTorrentRowAsync (persist + Gate-reconnect) — No new restart mechanism
B11 PRODUCTION COMPOSITION ROOT for F23 (GOV-83-03, mandatory) — Where the VPN guard is instantiated and subscribed in the shipped app; what drives adapter-state evaluation; where pause/resume/restart requests go. Constructor + test usage is not a pass
B12 C1 — confirm F23 registers no contributor (actuation, not caps) — F23 pauses/resumes/restarts, does not set global caps
B13 Atomic versioned store + JournalRedactor — Reuse
B14 Linter classes — F10 (LinterDomain/LinterRegistry/LinterRules), not F7/F9 — Reuse; new class ⇒ CR
B15 TorrentBuildOrder.Phases — F23 placement + deps — records NOTE (AD-89-05 precedent): code places F23 in Phase 6 "Security, VPN Guard, Scanner & Resource Budget" (TorrentSharedVocabulary.cs:137); ROADMAP "Phase 3" is a sequencing label, no code change
B16 AT-01 golden-map + exact-hint; AT-13 automation-id — Verbatim
B17 Test harness; TRX baseline 2312 Core + 4 Installer — Post-0.88
B18 AD-82-02, GOV-83-03, GOV-85-03 verbatim — Soak deferral; wiring mandate; self-audit
B19 0.87/0.88 patterns (restart path, actuation-not-caps, narrow-key discipline, Unknown handling) — Mirror; do not re-invent
B20 Encoding integrity of the saved spec — §0.4
Conflict rule: any contradiction ⇒ STOP, raise CR-89-xx, await adjudication. Do not invent a parallel apply path, a new polling loop, a new hold reason, or a socket-close capability the platform does not expose.
§0.3 Governance
GOV-89-01 author = classifier. GOV-89-02 selection without repo access; conditional on B2/B3/B4/B11. GOV-83-03 (carried, mandatory) — B11 + wired-production DP DP-07. GOV-85-03 (carried, standing) — pre-post self-audit, §0.5.
§0.4 Encoding integrity (pre-freeze)
Scan for mojibake/tool artifacts (ΓÇö, ┬º, â€, \u00, \x1a, <system-reminder>, [Tool result]). Zero hits outside the fenced pattern definition. Archive output.
§0.5 Self-audit (GOV-85-03, standing)
§5: rows recounted = **62**; declared = **62 (48 unit + 14 integration)** per AD-89-01. Integration set enumerated in §5 header {08,11,15,18,19,22,23,26,27,29,30,33,34,35} (14), frozen unchanged. Reconciled ✓.
§6: rows recounted = 20; declared = 20 (6 UI + 6 REAL-ENGINE / 8 API). Reconciled ✓.
Retained-unmapped: none anticipated; any at classification must be listed and reconciled.
§1 — Scope
§1.1 Ships-first-as slice
A VPN/network-interface guard that binds aria2 to a user-selected adapter, detects adapter loss or change, and fails safely by pausing all torrents and preventing new starts until the adapter is restored. Restart-scoped aria2 options (--interface, disable-ipv6, listen port) are applied via the shipped restart path.
F23 registers no C1 contributor. It is actuation: Gate-routed pause/resume/restart, not cap contribution. It takes no payload-deleting action.
§1.2 In scope
VpnGuardConfig: bound adapter GUID, auto-pause on loss, auto-resume on restore, IPv6 disable.
Adapter binding: aria2 --interface (restart-scope), disable-ipv6 (restart-scope), listen port (restart-scope).
Adapter state monitoring: Windows NetworkChange.NetworkAvailabilityChanged event, tri-state (Bound/Unbound/Unknown).
Fail-safe semantics: adapter loss ⇒ pause all torrents (Gate-routed), prevent new starts; adapter restore ⇒ resume (Gate-routed).
Killswitch feasibility: per B3 — if aria2 cannot close sockets, disclose honestly (no 200ms guarantee).
Production composition root (B11 / DP-07).
UI: adapter selector, bound status, auto-pause/resume toggles, honest-limits text, adapter history.
Doctor cases, journal, redaction, guards.
Evidence: **62 pins (48 unit + 14 integration)**, 20 DPs, 2 §7 exchanges, bounded stress, TRX arithmetic.
§1.3 Non-goals
N1 Per-torrent interface binding — aria2 CANNOT — --interface is global.
N2 Real-time traffic monitoring / IP-leak detection — aria2 CANNOT — no RPC exposes per-connection interface.
N3 Automatic VPN selection — User chooses the adapter; F23 binds to the chosen one.
N4 200ms killswitch if aria2 cannot close sockets — Per B3 — if CANNOT, disclose honestly.
N5 Background bitfield/getPeers polling — Narrow-key discipline (0.85 B6).
N6 C1 cap contribution — F23 is pause/resume/restart actuation, not caps (B12).
N7 New TorrentHoldReason, lane mutation — Not applicable; need one ⇒ CR.
N8 Payload deletion — Never. Restart preserves files.
N9 Changes to AT-01 maps, factory follow-torrent=mem, exact hint — Standing invariants.
§1.4 Measurement discipline
Adapter state is a Windows OS measurement, labelled as such. Bound/unbound status is engine-actual and read-back-labelled. A state that is Unknown is never rendered as bound, healthy, or "all clear". F23 never claims to have closed sockets it has not — if the killswitch is not achievable, it says so.
§2 — Model and semantics
§2.1 Configuration
VpnGuardConfig {
  Version:int
  MasterEnabled:bool              // default true
  BoundAdapterGuid:string         // user-selected, or null (no binding)
  AutoPauseOnLoss:bool            // default true
  AutoResumeOnRestore:bool        // default true
  DisableIpv6:bool                // default false
  ListenPort:int                  // default 6881 (aria2 default)
}
Validation: adapter GUID well-formed or null; port 1–65535. Invalid config ⇒ inert + Doctor + journal, never a silent clamp.
§2.2 Adapter binding (AD-89-02: GLOBAL options → full engine restart)
--interface, disable-ipv6 and listen-port are **global engine-startup options**, not per-torrent. They are applied via the Gate-routed **full engine restart** (`DownloadManager.RestartTorrentEngineAsync`), which stops the aria2 process, respawns with updated startup args, reattaches the rows and produces a **new PID**. `RestartTorrentRowAsync` is reserved for per-torrent options (F6/F8 precedent) and is NOT used for F23. Journal `restart_required=true` with `engine_restart=true` and both PIDs. A full engine restart takes **>1 s** (not instant) and pauses all torrents while it runs; disclosed honestly. 0.49 live proof (`task-0.49…/EVIDENCE.md:25,34`) confirms `getGlobalOption` shows the new `interface` only after `engine-restart: oldPid→newPid` (B2 NOTE, AD-89-06: readback anchors on engine `getGlobalOption`, not the `AllGlobalOptions` inventory array).
§2.3 Adapter state monitoring (event-driven)
Bound: adapter GUID is set, adapter is up, aria2 is bound to it.
Unbound: adapter is down or GUID is null.
Unknown: adapter enumeration failed.
Monitoring: Windows NetworkChange.NetworkAvailabilityChanged event (B4). No polling loop. On event:
If adapter goes down ⇒ state = Unbound.
If adapter comes up ⇒ state = Bound (if GUID matches) or Unknown (if enumeration fails).
§2.4 Fail-safe semantics (load-bearing)
Adapter loss (Unbound):
If AutoPauseOnLoss = true ⇒ pause all active torrents (Gate-routed, one action per torrent, subject to cool-down).
Prevent new torrent starts until adapter is restored.
Journal vpn.adapter_lost, vpn.torrents_paused.
Adapter restore (Bound):
If AutoResumeOnRestore = true ⇒ resume all paused torrents (Gate-routed).
Journal vpn.adapter_restored, vpn.torrents_resumed.
Unknown state:
Treat as Unbound (fail-safe). Do not allow new starts. Do not auto-resume.
Killswitch feasibility (B3):
If aria2 can close sockets on interface change ⇒ 200ms killswitch is achievable.
If aria2 cannot close sockets ⇒ must kill the aria2 process to force socket closure. This is slower (>200ms) and disruptive. Disclose honestly in §2.6 and the UI.
§2.5 Narrow-key compatibility
F23 is event-driven (adapter state change), not cadence-driven. It issues zero background bitfield/getPeers RPC (G-narrow). If F23 is found to need background adapter polling, raise CR-89-01 before code — do not silently add a polling loop.
§2.6 Honest limits
--interface is a GLOBAL engine-startup option — changing it requires a FULL engine restart (`RestartTorrentEngineAsync`, new PID), which pauses all torrents and takes >1 s. Not instant (AD-89-02).
The 200 ms killswitch is **NOT achievable in v1** (AD-89-05): aria2 1.37.0 has no socket-close RPC (no `forcePauseAll` wrapper either); closure is process-level via the Gate-routed engine restart, which is slower (>1 s) and disruptive. Never claim a socket closure not achieved.
No per-torrent interface binding — --interface is global.
No real-time traffic monitoring — aria2 has no RPC to expose per-connection interface.
Adapter state is a Windows OS measurement — if Windows fails to report adapter state, F23 is blind.
Unknown state fails safe — treated as Unbound, no auto-resume.
Runs only while Gannet runs (settled OQ7); torrent-slot-only (inherited).
§3 — Gates and invariants
G1 Payload files never deleted; restart preserves files.
G2 Every pause/resume/restart routes through the Gate. Zero direct engine writes bypassing it.
G3 No Git operations.
G4 Production profile untouched; disposable --test-mode --test-profile only.
G5 No fixture seeding, no fake torrent state. Real-engine DPs use real torrents.
G6 AT-01 golden maps byte-identical; factory follow-torrent=mem; exact hint verbatim.
G7 DeskPet for every manual/UI test; per-DP tier + reason.
G8 Redaction: no passkeys, RPC secrets, magnet URIs, tracker tokens.
G9 No self-acceptance language.
G10 Release 0/0; full suite green; zero baseline tests missing (TRX diff).
G11 No new polling loop; no background bitfield/getPeers; adapter monitoring is event-driven.
G12 Frozen §5 IDs; deviations only via CR.
G13 Gate cool-down, daily cap, circuit breaker, flap guard, autonomy never bypassed.
G14 Production composition root proven (B11 + DP-07). Harness-only wiring is a fail.
G15 Unknown adapter state fails safe (treated as Unbound).
§4 — Contract (actuation, no C1)
F23 registers no C1 contributor and calls no GlobalApplier. It is a Gate-routed actuator: on adapter state change it requests pause/resume/engine-restart, which the Gate adjudicates and the shipped `RestartTorrentEngineAsync` executes for global binding options (AD-89-02; new PID, >1 s). `RestartTorrentRowAsync` is NOT used by F23. MasterEnabled=false ⇒ no monitoring, no actions. Dispose unsubscribes. Action attribution travels in the journal and the UI, not a new cause value.
§5 — Requirement list (FROZEN IDs, one pin each, 62 new pins — AD-89-01)
Files: Task089VpnGuardTests.cs (**48 unit**) and Task089IntegrationTests.cs (14 integration).
Integration set = {08, 11, 15, 18, 19, 22, 23, 26, 27, 29, 30, 33, 34, 35} (14). Every pin states what break makes it fail and carries a wired-production / view-model-only / unit column.
5.1 Config & store
R-89-01 Round-trip VpnGuardConfig — Vpn_Config_RoundTrips
R-89-02 Validate adapter GUID and port — Vpn_ConfigValidated
R-89-03 Missing store ⇒ documented defaults — VpnStore_MissingAppliesDefaults
R-89-04 Persist via versioned atomic write — VpnStore_AtomicWriteVersioned
R-89-05 Reject corrupt store without throwing — VpnStore_CorruptRejectedNoThrow
R-89-06 Invalid config ⇒ inert + Doctor, never silent clamp — Vpn_InvalidConfigInertNotClamped
R-89-07 Newer store version ⇒ inert + Doctor — VpnStore_NewerVersionInert
R-89-08 Enforce port bounds (1–65535) — Vpn_PortBoundsEnforced
5.2 Adapter binding (restart-scope)
R-89-09 Apply --interface via restart — Vpn_InterfaceAppliedViaRestart
R-89-10 Apply disable-ipv6 via restart — Vpn_DisableIpv6AppliedViaRestart
R-89-11 Apply listen port via restart — Vpn_ListenPortAppliedViaRestart
R-89-12 Global binding options applied via shipped Gate-routed FULL engine restart (`RestartTorrentEngineAsync`, new PID); NOT the single-row path (AD-89-02) — Vpn_RestartUsesShippedPath
R-89-13 Restart preserves payload — Vpn_RestartPreservesPayload
R-89-14 Journal restart_required=true — Vpn_RestartJournaled
R-89-15 Read-back confirms applied options — Vpn_ReadbackConfirmsOptions
R-89-16 No per-torrent interface binding — Vpn_NoPerTorrentBinding
5.3 Adapter state monitoring (event-driven)
R-89-17 Monitor adapter state via NetworkChange.NetworkAvailabilityChanged — Vpn_MonitorsAdapterStateEventDriven
R-89-18 Tri-state: Bound / Unbound / Unknown — Vpn_TriStateAdapterState
R-89-19 Adapter down ⇒ Unbound — Vpn_AdapterDownUnbound
R-89-20 Adapter up + GUID match ⇒ Bound — Vpn_AdapterUpBound
R-89-21 Enumeration failure ⇒ Unknown — Vpn_EnumerationFailureUnknown
R-89-22 No polling loop; event-driven only — Vpn_NoPollingEventDriven
R-89-23 Journal adapter state changes — Vpn_AdapterStateChangesJournaled
R-89-24 Unknown state fails safe (treated as Unbound) — Vpn_UnknownFailsSafe
5.4 Fail-safe semantics
R-89-25 Adapter loss ⇒ pause all torrents (if AutoPauseOnLoss) — Vpn_AdapterLossPausesTorrents
R-89-26 Prevent new starts when Unbound/Unknown — Vpn_PreventNewStartsWhenUnbound
R-89-27 Adapter restore ⇒ resume all torrents (if AutoResumeOnRestore) — Vpn_AdapterRestoreResumesTorrents
R-89-28 All pause/resume routed through Gate — Vpn_AllActionsThroughGate
R-89-29 Respect Gate cool-down — Vpn_GateCooldownRespected
R-89-30 Respect Gate daily cap — Vpn_GateDailyCapRespected
R-89-31 Journal vpn.adapter_lost, vpn.torrents_paused — Vpn_AdapterLossJournaled
R-89-32 Journal vpn.adapter_restored, vpn.torrents_resumed — Vpn_AdapterRestoreJournaled
5.5 Killswitch feasibility
R-89-33 AD-89-05: NO 200 ms claim — aria2 has no socket-close RPC and forcePauseAll is not wrapped; never claim socket closure not achieved — Vpn_Killswitch200msIfPossible
R-89-34 v1 killswitch = Gate-routed full engine restart (process-level closure, >1 s) — Vpn_KillProcessIfCannotCloseSockets
R-89-35 Disclose killswitch latency honestly (>1 s engine restart; 200 ms NOT achievable in v1) — Vpn_KillswitchLatencyDisclosed
R-89-36 Never claim socket closure not achieved — Vpn_NoFalseSocketClosureClaim
R-89-37 Killswitch action routed through Gate — Vpn_KillswitchThroughGate
R-89-38 Killswitch preserves payload — Vpn_KillswitchPreservesPayload
R-89-39 Journal killswitch action — Vpn_KillswitchJournaled
R-89-40 No real-time traffic monitoring — Vpn_NoRealTimeTrafficMonitoring
5.6 Production wiring & lifecycle
R-89-41 Be instantiated and subscribed in the production composition root — Vpn_ProductionCompositionRootWired
R-89-42 Subscribe to NetworkChange.NetworkAvailabilityChanged — Vpn_SubscribesToAdapterChangeEvent
R-89-43 Master off ⇒ no monitoring, no actions, engine unchanged — Vpn_MasterOffInert
R-89-44 Unsubscribe on dispose — Vpn_DisposeUnsubscribes
R-89-45 Zero engine writes bypassing the Gate — Vpn_NoBypassGateWrites
R-89-46 Zero background RPC — Vpn_ZeroBackgroundRpc
5.7 UI
R-89-47 Adapter selector (dropdown of available adapters) — VpnPanel_AdapterSelector
R-89-48 Bound status indicator — VpnPanel_BoundStatusIndicator
R-89-49 Auto-pause/resume toggles — VpnPanel_AutoPauseResumeToggles
R-89-50 Honest-limits text (§2.6) — VpnPanel_HonestLimits
R-89-51 Adapter history view — VpnPanel_AdapterHistory
R-89-52 New automation ids only; no rebind (AT-13) — VpnPanel_At13NewIdsOnly
5.8 Doctor / journal / redaction / guards
R-89-53 Doctor cases name test/confidence/autonomy — Vpn_DoctorCasesHaveTestConfidenceAutonomy
R-89-54 Journal events with required fields — Vpn_JournalEventsRequiredFields
R-89-55 Journal change-only, no per-event flood — Vpn_JournalChangeOnlyNoFlood
R-89-56 Redaction zero secret hits — Vpn_JournalRedactionZeroHits
R-89-57 AT-01 golden maps byte-equal — Vpn_Guards_At01GoldenMapsByteEqual
R-89-58 Preserve factory mem + exact hint — Vpn_Guards_FactoryMemAndExactHint
R-89-59 No new hold reasons, no lane mutation — Vpn_NoHoldReasonsNoLaneMutation
R-89-60 No payload deletion — Vpn_NoPayloadDeletion
R-89-61 No new polling; event-driven only — Vpn_NoNewPollingEventDriven
R-89-62 Never claim adapter bound when Unknown — Vpn_NoFalseBoundClaimWhenUnknown
§6 — DeskPet DP matrix (20 DPs, per-DP tier + reason)
DP01 Adapter selector dropdown — UI — Affordance exists
DP02 Bound status indicator — UI — Affordance exists
DP03 Auto-pause/resume toggles — UI — Affordance exists
DP04 Honest-limits text verbatim — UI — Affordance exists
DP05 Adapter history view — UI — Affordance exists
DP06 Master enable/disable toggle — UI — Affordance exists
DP07 WIRED-PRODUCTION PROOF (GOV-83-03/G14): shipped app, Gate-routed FULL engine restart (new PID, AD-89-02), engine `getGlobalOption` read-back of --interface, payload preserved — REAL-ENGINE — Only shipped composition root + engine read-back proves wiring; harness is a fail
DP08 Adapter loss ⇒ pause all torrents — REAL-ENGINE — Requires real adapter down event
DP09 Adapter restore ⇒ resume all torrents — REAL-ENGINE — Requires real adapter up event
DP10 Unknown state ⇒ no auto-resume — REAL-ENGINE — Requires controlled enumeration failure
DP11 Gate cool-down suppression (rapid adapter changes ⇒ ≤1 restart) — REAL-ENGINE — Suppression proven by absence of restarts
DP12 Engine-down ⇒ inert — REAL-ENGINE — Requires real engine-down state
DP13 Tri-state adapter state — API — Controlled adapter-state simulation
DP14 Restart-scope options applied via restart — API — Injected restart sequence
DP15 No background adapter polling (0 RPC) — API — RPC-count assertion
DP16 Killswitch feasibility (AD-89-05) — API — Documented absence of socket-close RPC + measured engine-restart latency, payload preserved; no positive socket-close claim
DP17 Bounded stress: adapter changes, restart counts — API — Injected clock over many events
DP18 Redaction byte scan — API — Byte-level
DP19 Guards: AT-01 / factory mem / hint / AT-13 — API — Byte/string equality
DP20 Restart preserves payload — API — File-presence assertion
Totals: 6 UI / 6 REAL-ENGINE / 8 API = 20.
§7 — Exchanges (2 required)
Pre-run — semantics. Claim: F23 monitors adapter state via Windows events (no polling); adapter loss fails safe (pauses torrents, prevents new starts); Unknown state is treated as Unbound.
expected_failure_class: adapter_loss_does_not_pause (secondary unknown_state_treated_as_bound, new_polling_loop_added).
manual_check: R-89-17/22/24/25 pins + two discriminating cases — (a) adapter down event ⇒ all torrents paused, no new starts allowed; (b) enumeration failure ⇒ Unknown ⇒ treated as Unbound, no auto-resume.
Post-run — wiring and budget. Claim: the guard is instantiated and subscribed in the shipped app; adapter state changes reach the engine only through the Gate via the shipped restart path; cool-down bounds restarts; no background adapter polling occurs.
expected_failure_class: unwired_production_entry_point (secondary gate_bypass_restart, background_adapter_poll).
manual_check: DP-07 (shipped composition root + read-back + gid change), DP-11 (cool-down suppression), DP-15 (0 background RPC). A harness-only trace does not satisfy this exchange (G14).
§8 — Journal, Doctor, linter
Events (fields: ts, event, adapter_guid, adapter_state, action, gate_verdict, restart_required, reason): vpn.adapter_state_changed, vpn.adapter_lost, vpn.adapter_restored, vpn.torrents_paused, vpn.torrents_resumed, vpn.restart_pending, vpn.config_changed, vpn.flag_changed, vpn.recovered, vpn.invalid_store. Change-only; no per-event flood.
Doctor cases (test, confidence basis, autonomy default; never auto-fix payload): adapter enumeration failure; adapter loss with torrents still active; restart failed; VPN guard disabled while user expects protection; newer store version.
Linter: reuse F10 classes (B14). New class ⇒ CR.
§9 — Soaks
DEFERRED to final integrated validation per AD-82-02 (owner directive, 2026-11-20). No per-task soak gate applies to 0.89. Recorded once as RES-89-01 (DEFERRED-BY-OWNER), rolled into the final system soak. Not waived. The deferral covers soaks only — not §6 functional DPs or UI observation.
Bounded stress required now (ordinary pins/integration, raw counts): 200 rapid adapter changes ⇒ Gate holds reported, restarts ≤ budget, journal counts bounded, 0 background RPC; 200 config edits ⇒ debounce holds, ≤1 publish per settled value, trailing settle once.
§10 — Evidence and report format
docs/evidence/TASK-0.89/RESULTS.md, in order: status line; §0 binding table B1–B20 with anchors + hashes, B2/B3/B4 capability verdicts and B11 production composition root explicit; §5 manifest (**62 rows**, wired/view-model/unit column); §6 DP matrix (20 rows, 6/6/8); §7 exchanges; §9 bounded stress; guards; redaction (explicit pattern list, counts, archived output); counts arithmetic vs 2312 Core + 4 Installer; environment; ledger; G1–G15 attestation; records. Layout mirrors 0.88.
§11 — Definition of done
**62/62 pins (48 unit + 14 integration)** · 20/20 DPs with tiers/reasons, including DP-07 wired-production · 2/2 exchanges · bounded stress raw counts · guards green · redaction zero hits · Release 0/0 · TRX reconciled, zero baseline loss · §0 binding complete with B11 satisfied in the shipped app and B2/B3/B4 capability verdicts recorded · §0.4 encoding clean · CRs resolved or logged · ledger updated · no self-acceptance. Soak deferred per AD-82-02, recorded not waived. Then: posted to reviewer; owner acceptance pending.
End of TASK-0.89-SPEC v1.1.

## Amendment log (v1.0 → v1.1)
- **AD-89-01** (CR-89-01 APPROVED): 62 pins retained; declared counts corrected to 62 = 48 unit + 14 integration; integration set unchanged. Applied to §0.5, §1.2, §5, §10, §11.
- **AD-89-02** (CR-89-02 APPROVED): global binding options require Gate-routed FULL engine restart (`RestartTorrentEngineAsync`, new PID, >1 s); `RestartTorrentRowAsync` reserved for per-torrent options. Applied to §2.2, §4, R-89-12, DP-07.
- **AD-89-03** (CR-89-03 APPROVED): legend F23 row re-scoped, `PANEL-VPN` allocated — applied to FEATURE-ID-LEGEND.md.
- **AD-89-04** (CR-89-04 APPROVED): B7 NOTE — v1 strictly event-driven, 0 RPC; follow-up CR before any polling fallback.
- **AD-89-05** (CR-89-05 APPROVED): 200 ms killswitch retired as CANNOT; R-89-33/DP-16 re-scoped; R-89-34 is the real process-level mechanism; B15 records NOTE.
- **AD-89-06** (CR-89-06 APPROVED): B2 NOTE — DP-07 anchors on engine `getGlobalOption`, not the `AllGlobalOptions` inventory array.
- Frozen §6 unchanged (20 DPs; 6 UI / 6 REAL-ENGINE / 8 API). Integration set unchanged.

Implementer notes: (1) §0 complete — six CRs raised and adjudicated before code; B2/B3/B4 verdicts recorded. (2) F23 is actuation: every action routes through the Gate and the shipped engine-restart path; no global PEX-style write outside the Gate. (3) Build R-89-24/25 (Unknown fails safe, adapter loss pauses torrents) and R-89-22/46 (no polling, event-driven only) first — safety and cost-model cores.

Feature code authorized after v1.1 SHA and GOV-85-03 self-audit are posted. Owner acceptance pending; no self-acceptance.
