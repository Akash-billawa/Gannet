# TASK 0.85 — F4 Adaptive Peers (Foundation Slice)
Spec ID: TASK-0.85-SPEC · Version: 1.0 (freeze on capture) · Author: Qwen · Date: 2026-11-22
Feature anchor: F4 = Adaptive Peers, namespace A per docs/engineering/FEATURE-ID-LEGEND.md. Anchor by title — F4 is swarm latency & peer quality inference.
Depends on: 0.84 F25 (production wiring pattern), 0.83 F18 (rules infrastructure), 0.82 F19 (C1 production wiring), 0.81 C1 (SOFT semantics), 0.70–0.77 Observer/Gate/Doctor.
Platform scope: Windows only (upstream R5). macOS/Linux out of scope for v1.
Soak posture: DEFERRED to final integrated validation per AD-82-02 (owner directive, 2026-11-20). Recorded once as RES-85-01 DEFERRED-BY-OWNER. See §9.
§0 — Freeze, binding, governance (MANDATORY FIRST STEP)
§0.1 Freeze
Record in docs/evidence/TASK-0.85/spec-freeze.txt: full 64-hex SHA256 of the saved file, char count and byte count. §5 IDs are frozen. Deviations require CR-85-xx raised before code, adjudicated by the reviewer, appended as a dated amendment. Never a silent reinterpretation.
§0.2 Binding pass (deliverable §0 of RESULTS.md)
Table: contract → file + line → confirmed shape → full 64-hex SHA256 of that source file. Hash every anchored file. Current-only hashes are acceptable if labelled current-only; no baseline pair claim without a pair.
#
	Contract
	Must confirm


B1
	FEATURE-ID-LEGEND.md F4 row, namespace A
	Title anchoring; allocate PANEL-PEERS


B2
	aria2.getPeers RPC — keys available (peerId, ip, port, uploadSpeed, downloadSpeed, bitfield, amChoking, peerChoking, seeder), cadence, per-torrent
	Confirm on bundled aria2 1.37.0; no new polling


B3
	bt-max-peers — per-torrent, default 55, live via changeOption
	Confirm on bundled aria2 1.37.0


B4
	bt-request-peer-speed-limit — per-torrent, default 50K, live via changeOption
	Confirm wording and default on bundled aria2 1.37.0


B5
	aria2 CANNOT: no peer ban, no forced choke, no individual peer disconnect, no peer RTT measurement
	Per Z.ai review Table 2, confirmed against manual/source at 9e72735. Hard blocker — scope around Gannet-side inference + torrent-level levers only


B6
	Observer snapshot: per-torrent peer list availability, cadence 1500/5000 ms
	Aggregate is Gannet-side; no new polling


B7
	ICapContributorProvider, ContributionChanged, ExpiresAt, SOFT class and semantics (SOFT only lowers; 0 = no contribution)
	Post-0.81 shape


B8
	C1 composition: min-of-constraints, HARD ceiling, tie-break by priority class
	SOFT never raises


B9
	C1 production chain live: SettingsService.OnEffectiveCapsChanged, 1s TickResolvedCaps, gated by UseCapResolver (not a feature flag), CapApplyService → Gate → GlobalApplier + read-back, SharedAria2Engine.TryGet() default Torrent
	The 0.82 Q-82-12 fix still holds


B10
	PRODUCTION COMPOSITION ROOT for F4 (GOV-83-03, mandatory)
	Where the adaptive peers controller is instantiated and subscribed in the shipped app; what drives its evaluation; where it publishes to C1. A constructor plus test usage is not a pass


B11
	Gate API surface (for the negative assertion R-85-48)
	Adaptive peers makes zero direct Gate calls


B12
	TorrentHoldReason 14 values; TorrentLaneManager
	Read-only; no additions, no lane mutation


B13
	Six live per-torrent options
	Adaptive peers writes none of them in v1 (§1.3 N4)


B14
	Atomic versioned store mechanics + JournalRedactor
	Reuse (ScheduleStore pattern)


B15
	Journal Append/Create, idempotency-key support, retention
	Edge-triggered emission (§8)


B16
	Linter classes (F7/F9)
	Reuse; new class ⇒ CR


B17
	TorrentBuildOrder.Phases — F4 phase + satisfied deps
	Placement


B18
	AT-01 golden-map + exact-hint text; AT-13 automation-id text
	Verbatim


B19
	Test harness; TRX baseline 2075 Core + 4 Installer
	Post-0.84


B20
	AD-82-02 verbatim; GOV-83-03 verbatim
	Soak deferral authority; production-wiring mandate


B21
	0.82/0.83/0.84 contributor patterns (ordered fall-through, withdrawal by re-evaluation, ExpiresAt as belt-and-braces)
	Mirror; do not re-invent


B22
	Encoding integrity of the saved spec
	§0.4
Conflict rule: any contradiction ⇒ STOP, raise CR-85-xx with the anchor, await adjudication. Do not invent a parallel apply path, a second polling loop, a new hold reason, or a peer-level write path.
§0.3 Governance
GOV-85-01 — author and classifier are the same agent; controls: frozen IDs, binding before code, classification only against frozen IDs with per-DP tiers, public CRs, owner may commission independent cross-review.
GOV-85-02 — feature selection made without repo access; conditional on B2/B5/B10.
GOV-83-03 (carried, mandatory) — production composition-root binding row B10 plus at least one wired-production DP (DP-85-09). The 0.82/0.83/0.84 pattern holds: harness-only wiring is a fail.
§0.4 Encoding integrity (pre-freeze)
Scan the saved spec for mojibake and tool artifacts. Pattern list (fenced so the scanner does not flag its own definition):
```
ΓÇö, ┬º, â€, \u00, \x1a, <system-reminder>, [Tool result]
```
Zero hits required before freezing; the fenced definition line itself is excluded. Archive full output.
§1 — Scope
§1.1 Ships-first-as slice
A Gannet-side swarm quality inference system that publishes a single SOFT contribution to C1 based on aggregate peer health across all active torrents.
The adaptive peers controller reads a frozen composite of per-torrent peer lists from aria2.getPeers, computes a swarm quality score (seed-to-peer ratio, piece availability, upload/download balance), and publishes a graduated SOFT contribution on the three live global levers: max-overall-download-limit, max-overall-upload-limit, max-concurrent-downloads (-j). C1 composes, debounces, gates and applies with read-back. The adaptive peers controller never touches a specific peer, never forces a choke, never bans an IP, and never measures RTT.
This completes C1's contributor model: HARD user-explicit, MEDIUM profile / scheduler / rules, SOFT watchdog / adaptive peers.
§1.2 In scope
Swarm quality scoring: seed ratio, piece availability, upload/download balance.
Signal health: Available / Unknown / Stale per torrent's peer list, surfaced honestly (§2.3).
Graduated response ladder Normal / Cautious / Restricted with hysteresis and dwell.
SOFT contribution contract; active withdrawal; short ExpiresAt as belt-and-braces.
Production composition root and subscription (B10 / DP-09).
PANEL-PEERS: status, level, swarm quality display, C1 click-through, honest-limits text, minimal settings form.
Doctor cases, journal, redaction, guards.
Evidence: 64 pins, 24 DPs, 2 §7 exchanges, bounded stress, TRX arithmetic.
§1.3 Non-goals
#
	Non-goal
	Reason


N1
	Individual peer banning
	aria2 CANNOT — no RPC to disconnect a specific peer (B5). Gannet-side inference only.


N2
	Forced choking / unchoking
	aria2 CANNOT — no RPC to drive peer selection (B5).


N3
	Peer RTT measurement
	aria2 CANNOT — no RPC exposes latency to a specific peer (B5).


N4
	Per-torrent bt-max-peers adjustment
	Would require per-torrent writes subject to Gate cool-down 300s and daily cap 6 — unusable for reactive swarm tuning. v1 writes no per-torrent option.


N5
	Piece-level prioritization
	F6 territory; F4 observes only aggregate availability.


N6
	DHT node count / swarm size estimation
	aria2 CANNOT — no RPC exposes DHT routing table size (B5).


N7
	New polling loops or timers against aria2
	Rides the Observer cadence (B6). Adaptive peers issues 0 RPC.


N8
	New TorrentHoldReason values, lane mutation
	Gate/Observer own these. Need one ⇒ CR.


N9
	Changes to AT-01 maps, factory follow-torrent=mem, exact seeding hint
	Standing invariants.


N10
	Fixing R-81-03 (event-gated staleness) or R-82-01 (clock-domain apply delay) for other contributors
	Owner-accepted limitations. The adaptive peers controller guarantees liveness for its own contribution only.


N11
	Protecting the HTTP engine slot
	Inherited torrent-slot-only targeting (0.82 PC-82-01). Disclosed, not silently widened.
§1.4 Measurement discipline
Never present a Gannet measurement or derivation as an aria2 fact. Specifically: seed ratio is a Gannet computation over connected peers, not swarm truth; piece availability is among observed bitfields, not guaranteed; upload/download balance is per-torrent aggregate, not per-peer guarantee. Engine-actual values shown anywhere must be read-back and labelled as read-back. A signal that is Unknown must never be rendered as healthy, zero, or "all clear".
§2 — Model and semantics
§2.1 Configuration
AdaptivePeersConfig {
  Version:int
  MasterEnabled:bool            // default true
  GoodSeedRatio:double          // default 0.20 (20% of peers are seeders)
  PoorSeedRatio:double          // default 0.05 (5% of peers are seeders)
  PieceAvailabilityThreshold:double // default 0.90 (90% of pieces available across swarm)
  EngageDwellMs:int             // default 10000
  ReleaseDwellMs:int            // default 60000
  CautiousMaxConcurrent:int     // default 3, >=1
  RestrictedMaxConcurrent:int   // default 1, >=1
  StaleHoldMs:int               // default 60000
  ContributionExpiryMs:int      // default 15000
}
Validation: PoorSeedRatio < GoodSeedRatio strictly; all dwells ≥ 0; restricted -j values ≥ 1. Invalid config ⇒ inert + Doctor + journal, never a silent clamp.
§2.2 Signals
Signal
	
Source
	
Class


seeders
	
Gannet count of seeder=true peers across all active torrents
	
derived, no RPC


totalPeers
	
Gannet count of all connected peers
	
derived


pieceAvailability
	
Gannet computation: % of pieces with at least one copy in observed bitfields
	
derived


uploadBalance
	
Gannet aggregate: total upload speed / total download speed
	
derived


activeTorrents
	
Gannet count of active downloads
	
derived


engineRunning
	
engine slot state
	
provider
Only signals confirmed at B2/B6 may be used. Adding a signal requires an existing provider — no new polling.
§2.3 Signal health — the safety core
Every signal carries Available | Unknown | Stale plus an as-of timestamp.
Absence of evidence is Unknown, never a permission and never a clean bill of health.
Rules:
An Unknown signal contributes no brake pressure (it cannot be compared).
If any signal required for an enabled ladder is Unknown, overall status is Degraded (partial coverage) or NotMonitoring (no coverage) — never Healthy. Doctor case raised; panel badge shows which signal is missing.
engineRunning == false ⇒ status Idle, level Normal, no contribution.
Core snapshot stale beyond maxFactAge ⇒ hold the current level for StaleHoldMs, then release to Normal with reason stale_release + Doctor case. Bounded, deterministic, and disclosed.
Status vocabulary: Healthy | Degraded | NotMonitoring | Idle.
§2.4 Swarm quality scoring
Seed ratio: seeders / totalPeers. Below PoorSeedRatio ⇒ poor quality. Above GoodSeedRatio ⇒ good quality.
Piece availability: % of pieces with at least one copy in observed bitfields. Below PieceAvailabilityThreshold ⇒ poor quality.
Upload balance: aggregate upload / aggregate download. Below 0.10 ⇒ leecher-heavy swarm (poor quality for long-term health).
Score: poor if any metric below threshold; good if all metrics above threshold; mixed otherwise.
§2.5 Response ladder, hysteresis, dwell
Levels exactly Normal | Cautious | Restricted.
Engage Cautious when poor quality sustained ≥ EngageDwellMs.
Engage Restricted when poor quality and activeTorrents > 3 sustained ≥ EngageDwellMs.
Release one step when good quality sustained ≥ ReleaseDwellMs.
Stepwise release only: Restricted → Cautious → Normal. Never skip a level on release.
PoorSeedRatio < GoodSeedRatio strictly, so boundary jitter cannot flap.
Dwell counters are injected state, passed in and returned; the evaluator remains a pure function of (snapshot, config, state, now).
Normal ⇒ no contribution (0/omit, SOFT semantics).
§2.6 C1 SOFT contract
Contributor id adaptive.f4, class SOFT, raw bytes / integer, no suffix strings. 0/omit = no contribution. SOFT only lowers — C1's min-of-constraints guarantees the adaptive peers controller can never raise above user HARD or profile/scheduler/rules MEDIUM values. ContributionChanged raised only on value change. ExpiresAt = now + ContributionExpiryMs as belt-and-braces exclusion at resolve time; withdrawal on release happens by active re-evaluation and emission, never by relying on expiry (R-81-03: expiry alone triggers no re-resolve).
§2.7 Honest limits
No individual peer control. aria2 has no RPC to ban, disconnect, or force-choke a specific peer (B5). F4 is Gannet-side inference only.
No RTT measurement. aria2 does not expose peer latency (B5). Quality is inferred from speed/availability, not latency.
Aggregate only. Per-torrent bt-max-peers adjustment would require per-torrent writes subject to Gate cool-down (N4). v1 adjusts only global -j.
Unknown signals mean reduced or no monitoring, surfaced as Degraded / NotMonitoring. The adaptive peers controller never implies coverage it does not have.
Torrent engine slot only, at full value; the HTTP slot is unaffected (inherited).
Runs only while Gannet runs (settled OQ7: Gannet stops its managed aria2c.exe on exit).
Inherits R-81-03 (event-gated staleness, no time bound) and R-82-01 (apply delay under backward wall-clock jumps).
§3 — Gates and invariants
ID
	
Invariant


G1
	
Payload files never deleted. No file mutation. Adaptive peers takes zero torrent actions.


G2
	
All cap effects route C1 → debounce → Gate → GlobalApplier + read-back. Adaptive peers issues 0 RPC, 0 direct engine/Gate calls.


G3
	
No Git operations.


G4
	
Production profile untouched; disposable --test-mode --test-profile only; list every path used.


G5
	
No fixture seeding, no fake torrent state. Injected snapshots are legitimate for pure-evaluator/API tests. Real-engine DPs use real transfers and real peer lists; pressure is induced by seeding low-quality peer data, never by fabricating counts.


G6
	
AT-01 golden maps byte-identical; factory follow-torrent=mem; exact hint verbatim: Unlimited upload can slow your downloads. Consider capping it at about 70-80% of your line speed.


G7
	
DeskPet for every manual/UI test; per-DP tier + reason.


G8
	
Redaction: no passkeys, RPC secrets, magnet URIs, tracker tokens in any artifact, journal line, export or UI string.


G9
	
No self-acceptance language.


G10
	
Release 0 warnings / 0 errors; full suite green; zero baseline tests missing (TRX diff).


G11
	
No second debounce, no new polling loop/timer against aria2, no new hold reasons, no lane mutation, no per-torrent writes, no parallel apply path.


G12
	
Frozen §5 IDs; deviations only via CR adjudicated before code.


G13
	
Gate cool-down, daily caps, circuit breaker, flap guard, autonomy are never bypassed — adaptive peers takes no Gate actions at all.


G14
	
Production composition root proven (B10 + DP-09). Harness-only wiring is a fail, not a pass.
§4 — Contract with C1
Register one SOFT contributor adaptive.f4 via the existing provider (B7). The production chain fixed in 0.82 (B9) carries the effect; adaptive peers adds no new apply path. UseCapResolver=false ⇒ contribution inert with no fallback direct write. MasterEnabled=false ⇒ unregister and remove the contribution (state which, explicitly — the 0.83 R-83-04 ambiguity must not recur: report Registered and the contribution value separately). Apply cause remains resolver; adaptive peers attribution travels in the journal and the panel, not a new cause value.
§5 — Requirement list (FROZEN IDs, one pin each, 64 new pins)
Files: Task085AdaptivePeersTests.cs (40) and Task085IntegrationTests.cs (24).
Integration set = 09–15, 19, 20, 22, 23, 24, 35–46 (7+5+12 = 24). Every pin states in the manifest what break makes it fail, and carries a wired-production / view-model-only / unit column (0.83 Q-83-08).
5.1 Configuration & store
ID
	
SHALL
	
Pin


R-85-01
	
Round-trip every config field
	
AdaptivePeers_Config_RoundTripsAllFields


R-85-02
	
Persist via versioned atomic write
	
AdaptivePeersStore_AtomicWriteVersioned


R-85-03
	
Reject corrupt store without throwing; journal + Doctor
	
AdaptivePeersStore_CorruptRejectedNoThrow


R-85-04
	
Missing store ⇒ documented defaults, master enabled
	
AdaptivePeersStore_MissingAppliesDefaults


R-85-05
	
Enforce numeric bounds (ratios 0..1, dwells ≥0, -j ≥1)
	
AdaptivePeers_Config_BoundsEnforced


R-85-06
	
Reject non-strict ratio ordering
	
AdaptivePeers_Config_RatioOrderStrict


R-85-07
	
Invalid config ⇒ inert + Doctor, never silent clamp
	
AdaptivePeers_InvalidConfigInertNotClamped


R-85-08
	
Newer store version ⇒ inert + Doctor
	
AdaptivePeersStore_NewerVersionInert
5.2 Snapshot & signal health
ID
	
SHALL
	
Pin


R-85-09
	
Build one frozen composite with core + per-signal as-of
	
AdaptivePeers_FrozenCompositeWithProvenance


R-85-10
	
Evaluate purely and deterministically; no live external reads
	
AdaptivePeers_EvaluatorIsPureDeterministic


R-85-11
	
Unknown signal ⇒ no pressure from it and status ≠ Healthy
	
AdaptivePeers_UnknownNeverHealthy


R-85-12
	
Peer list unavailable ⇒ Unknown + Degraded + Doctor
	
AdaptivePeers_PeerListUnknownDegrades


R-85-13
	
Count seeders/peers from snapshot; add no RPC
	
AdaptivePeers_AggregateCountsFromSnapshot


R-85-14
	
Stale core ⇒ hold StaleHoldMs then release with stale_release
	
AdaptivePeers_StaleHoldThenRelease


R-85-15
	
Engine not running ⇒ Normal, no contribution, Idle
	
AdaptivePeers_EngineDownIdleNoContribution


R-85-16
	
Report health per signal as Available/Unknown/Stale
	
AdaptivePeers_PerSignalHealthReported


R-85-17
	
Never report Healthy when a required signal is Unknown
	
AdaptivePeers_NoHealthyWithMissingCoverage


R-85-18
	
Never mutate the snapshot during evaluation
	
AdaptivePeers_SnapshotImmutable
5.3 Swarm quality scoring
ID
	
SHALL
	
Pin


R-85-19
	
Compute seed ratio as seeders/totalPeers
	
AdaptivePeers_SeedRatioComputed


R-85-20
	
Compute piece availability as % pieces with ≥1 copy
	
AdaptivePeers_PieceAvailabilityComputed


R-85-21
	
Compute upload balance as aggregate upload/download
	
AdaptivePeers_UploadBalanceComputed


R-85-22
	
Score poor if any metric below threshold
	
AdaptivePeers_PoorScoreIfAnyBelowThreshold


R-85-23
	
Score good if all metrics above threshold
	
AdaptivePeers_GoodScoreIfAllAboveThreshold


R-85-24
	
Read peer lists only; write no per-torrent option
	
AdaptivePeers_PeerListsReadOnly
5.4 Ladder, hysteresis, dwell
ID
	
SHALL
	
Pin


R-85-25
	
Expose exactly Normal/Cautious/Restricted
	
AdaptivePeers_LevelsExact


R-85-26
	
Engage Cautious at poor quality sustained ≥ engage dwell
	
AdaptivePeers_EngageCautiousDwell


R-85-27
	
Engage Restricted at poor quality + many torrents sustained ≥ engage dwell
	
AdaptivePeers_EngageRestrictedDwell


R-85-28
	
Release only at good quality sustained ≥ release dwell
	
AdaptivePeers_ReleaseDwell


R-85-29
	
Release stepwise, never skipping a level
	
AdaptivePeers_StepwiseReleaseOnly


R-85-30
	
Not flap at the boundary (release strictly below engage)
	
AdaptivePeers_HysteresisNoBoundaryFlap


R-85-31
	
Carry dwell counters as injected state; stay deterministic
	
AdaptivePeers_DwellStateInjectedDeterministic


R-85-32
	
Bound level transitions under sustained jitter
	
AdaptivePeers_JitterTransitionsBounded


R-85-33
	
Journal transitions with reason and signal values
	
AdaptivePeers_TransitionsJournaledWithReasons


R-85-34
	
Ladder behaves analogously with its own thresholds
	
AdaptivePeers_LadderAnalogous
5.5 SOFT semantics
ID
	
SHALL
	
Pin


R-85-35
	
Register once as SOFT adaptive.f4
	
AdaptivePeers_RegistersAsSoftContributor


R-85-36
	
Normal ⇒ 0/omit, no contribution
	
AdaptivePeers_NormalNoContribution


R-85-37
	
Emit raw bytes / integer, no suffix
	
AdaptivePeers_EmitsRawBytesNoSuffix


R-85-38
	
Never raise above effective (SOFT only lowers)
	
AdaptivePeers_SoftNeverRaises


R-85-39
	
Raise ContributionChanged only on value change
	
AdaptivePeers_EmitsChangeOnlyOnValueChange


R-85-40
	
Set short ExpiresAt and withdraw actively on release
	
AdaptivePeers_ActiveWithdrawalNotExpiryDependent
5.6 Production wiring & lifecycle
ID
	
SHALL
	
Pin


R-85-41
	
Be instantiated and subscribed in the production composition root
	
AdaptivePeers_ProductionCompositionRootWired


R-85-42
	
Evaluate on Observer cadence; add no timer or polling loop
	
AdaptivePeers_RidesObserverCadenceNoNewLoop


R-85-43
	
Master off ⇒ unregistered and contribution removed; engine unchanged
	
AdaptivePeers_MasterOffUnregisteredAndRemoved


R-85-44
	
UseCapResolver=false ⇒ inert, no direct path
	
AdaptivePeers_InertWhenResolverFlagOff


R-85-45
	
Unsubscribe on dispose
	
AdaptivePeers_DisposeUnsubscribes


R-85-46
	
Make zero direct engine/Gate/RPC calls
	
AdaptivePeers_NoDirectEngineOrGateCalls
5.7 UI (view-model pins; affordances observed via DeskPet)
ID
	
SHALL
	
Pin


R-85-47
	
Render status badge; never Healthy on Unknown
	
AdaptivePeersPanel_StatusBadgeNeverHealthyOnUnknown


R-85-48
	
Show level and per-option binding contribution
	
AdaptivePeersPanel_LevelAndContribution


R-85-49
	
Show signal table with availability and as-of age
	
AdaptivePeersPanel_SignalTableAvailability


R-85-50
	
Show swarm quality metrics
	
AdaptivePeersPanel_SwarmQualityMetrics


R-85-51
	
Click through to C1 popover showing adaptive.f4 SOFT; labels per §1.4
	
AdaptivePeersPanel_EffectiveClickThroughToC1


R-85-52
	
Show honest-limits text (§2.7 items 1–5) and settings form validation
	
AdaptivePeersPanel_HonestLimitsAndSettingsValidation
5.8 Doctor / journal / redaction / guards
ID
	
SHALL
	
Pin


R-85-53
	
Doctor cases each name test, confidence basis, autonomy default
	
AdaptivePeers_DoctorCasesHaveTestConfidenceAutonomy


R-85-54
	
Emit journal events with §8 fields
	
AdaptivePeers_JournalEventsRequiredFields


R-85-55
	
Journal change-only; no per-evaluation flood
	
AdaptivePeers_JournalChangeOnlyNoFlood


R-85-56
	
Produce zero secret hits in journal/export byte scan
	
AdaptivePeers_JournalRedactionZeroHits


R-85-57
	
Leave AT-01 golden maps byte-equal
	
AdaptivePeers_Guards_At01GoldenMapsByteEqual


R-85-58
	
Preserve factory follow-torrent=mem and the exact hint
	
AdaptivePeers_Guards_FactoryMemAndExactHint


R-85-59
	
Add no hold reasons, mutate no lane, write no per-torrent option
	
AdaptivePeers_NoHoldReasonsNoLaneNoPerTorrentWrites


R-85-60
	
Rebind no existing automation id; add new ids only (AT-13)
	
AdaptivePeers_Guards_At13NoAutomationIdRebound


R-85-61
	
Delete no payload files and take no torrent actions
	
AdaptivePeers_NoPayloadDeletionNoTorrentActions


R-85-62
	
Add no polling loop; issue 0 RPC
	
AdaptivePeers_NoNewPollingZeroRpc
§6 — DeskPet DP matrix (24 DPs, per-DP tier + reason)
UI where an affordance exists (DeskPet, fg/bg per owner; screenshot + verbatim text + verdict in deskpet/DP-85-xx/observed.md). API or REAL-ENGINE otherwise with a specific per-DP reason. "INJECTED" is a fact source, never a tier. Every UI note's timestamp must post-date the last edit to the text it quotes.
DP
	
Subject
	
Tier
	
Reason


01
	
Panel opens; status badge
	
UI
	
Affordance exists


02
	
Settings form edit + validation messages
	
UI
	
Affordance exists


03
	
Master enable/disable
	
UI
	
Affordance exists


04
	
Level + binding contribution display
	
UI
	
Affordance exists


05
	
Signal table with availability + age
	
UI
	
Affordance exists


06
	
Swarm quality metrics display
	
UI
	
Affordance exists


07
	
C1 click-through showing adaptive.f4 SOFT
	
UI
	
Affordance exists


08
	
Honest-limits text verbatim
	
UI
	
Affordance exists


09
	
WIRED-PRODUCTION PROOF (GOV-83-03/G14): shipped app, disposable profile — adaptive peers instantiated and subscribed, contributor visible in C1, real poor-quality peer data induced ⇒ engine read-back changes
	
REAL-ENGINE
	
Only the shipped composition root plus engine read-back can prove wiring; harness composition is a fail


10
	
Poor quality ⇒ -j lowered, read-back
	
REAL-ENGINE
	
Value must be observed on the engine


11
	
Release ⇒ -j restored, read-back
	
REAL-ENGINE
	
Withdrawal proven by engine state


12
	
SOFT never raises: user HARD lower than cautious ⇒ read-back stays at HARD
	
REAL-ENGINE
	
Cross-class composition needs engine proof


13
	
Master off ⇒ unregistered, contribution removed, engine unchanged
	
REAL-ENGINE
	
Inertness proven by unchanged options


14
	
UseCapResolver=false ⇒ inert
	
REAL-ENGINE
	
No fallback direct write


15
	
Engine not running ⇒ no contribution, Idle
	
REAL-ENGINE
	
Requires real engine-down state


16
	
Restart ⇒ no stale restriction replay; current quality re-evaluated
	
REAL-ENGINE
	
Requires real restart


17
	
Ladder/hysteresis/dwell determinism
	
API
	
Pure evaluator; injected clock/state is the honest tier


18
	
Unknown ⇒ never Healthy; Degraded/NotMonitoring
	
API
	
Requires controlled provider absence


19
	
Stale hold-then-release
	
API
	
Requires injected snapshot aging


20
	
Bounded stress: jitter, transitions, journal counts
	
API
	
Injected clock over many evaluations


21
	
Redaction byte scan
	
API
	
Byte-level, no affordance


22
	
Guards: AT-01 / factory mem / hint / AT-13
	
API
	
Byte- and string-equality assertions
Totals: 8 UI, 7 REAL-ENGINE, 9 API = 24.
§7 — Exchanges (2 required)
Format: claim / manual_check / decision / expected_failure_class / transcript / journal. Reviewer records decisions; implementer files them. Oracle independence: any "expected" count must be derived independently of the code under test.
Pre-run — semantics. Claim: poor swarm quality lowers -j only, because per-torrent bt-max-peers adjustment would require Gate-routed writes subject to cool-down; an Unknown signal never yields Healthy.
expected_failure_class: per_torrent_write_bypasses_gate (secondary unknown_signal_reported_healthy).
manual_check: R-85-24/11/17 pins plus two discriminating cases — (a) poor quality with many active torrents ⇒ -j contribution present, no per-torrent writes (assert bt-max-peers unchanged); (b) peer list unavailable ⇒ status Degraded, not Healthy.
Post-run — wiring and liveness. Claim: the adaptive peers controller is instantiated and subscribed in the shipped app and its SOFT contribution reaches the engine through C1; release withdraws actively without relying on expiry; boundary jitter does not flap.
expected_failure_class: unwired_production_entry_point (secondary restriction_stuck_after_release, boundary_flap).
manual_check: DP-09 (shipped composition root + read-back), DP-11 (release read-back), DP-20 jitter trace with transition counts. A harness-only trace does not satisfy this exchange (G14).
§8 — Journal, Doctor, linter
Events (fields: ts, event, level_from, level_to, signal, signal_health, observed, threshold, option, old, new, reason, snapshot_age_ms, expiry_ms):
adaptive.level_changed, adaptive.contribution_changed, adaptive.signal_unknown, adaptive.signal_stale, adaptive.stale_release, adaptive.config_changed, adaptive.flag_changed, adaptive.recovered, adaptive.invalid_store.
Change-only / edge-triggered. No event per evaluation. With a 1500 ms cadence, a sustained condition must not emit per tick — use the idempotency-key dedup pattern proven in 0.83 (D-83-02). Report event counts in the bounded stress.
Doctor cases (each: test, confidence basis, autonomy default; never auto-fix payload): required signal unavailable (degraded monitoring); snapshots stale; invalid config/store; adaptive peers disabled while user expects monitoring; UseCapResolver=false inertness; restriction held at non-Normal beyond a bounded window with no observed poor quality; newer store version.
Linter: reuse F7/F9 classes (B16). New class ⇒ CR.
§9 — Soaks
DEFERRED to final integrated validation per AD-82-02 (owner directive, 2026-11-20). No per-task soak gate applies to 0.85. Recorded once as RES-85-01 (DEFERRED-BY-OWNER) and rolled into the final system soak. Not waived. The deferral covers soaks only — it does not cover §6 functional DPs or UI observation (0.83 Q-83-02 ruling).
Bounded stress required now, as ordinary pins/integration, with raw counts:
S1 jitter: 500 evaluations oscillating around the poor-quality threshold ⇒ level transitions bounded (report the count and the independent expected bound), no per-evaluation journal flood, 0 RPC.
S2 config flap: 200 rapid config edits ⇒ C1 debounce holds reported, ≤1 apply per settled value, trailing settle exactly once, final value persisted and read back from the store.
S3 coverage: signal Available→Unknown→Available across 200 evaluations ⇒ status transitions correct, never Healthy while Unknown, event counts bounded.
Report snapshot-build cost.
§10 — Evidence and report format
docs/evidence/TASK-0.85/RESULTS.md, in order:
Status line: IN PROGRESS — posted to Qwen; owner acceptance pending. The agent does not self-accept.
§0 binding table B1–B22 with file+line and full 64-hex SHA256 per source file; B10 production composition root explicit; freeze hash + char/byte counts; §0.4 encoding scan; CR list.
§5 manifest — 64 rows: ID → pin → file → what break makes it fail → wired-production / view-model-only / unit → result. Totals 40 + 24; integration set exactly as frozen.
§6 DP matrix — 24 rows, tiers 8 / 7 / 9, per-DP reasons, artifacts, timestamps, DeskPet mode. DP-09 must name the production entry point and show read-back.
§7 exchanges — both, with expected_failure_class, the discriminating cases verbatim, decision.
§9 bounded stress — S1/S2/S3 raw counts; deferral note.
Guards — AT-01 byte-equality, factory mem, exact hint, AT-13; full 64-hex hashes if quoted.
Redaction — scope, explicit pattern list, file count, byte count, archived full zero-hit output.
Counts arithmetic — fresh TRX vs 2075 Core + 4 Installer: 2075 + 64 + Δ = N; name every non-Task085 addition by method; assert zero baseline tests missing. If requirements are later removed by CR, state whether their tests were retained-unmapped or deleted, and reconcile (0.83 Q-83-10).
Environment — Release 0/0; every disposable profile path; production-untouched attestation.
Ledger — RES-85-01 DEFERRED-BY-OWNER; new RES-85-xx; GOV-85-01/02; carried RES-84-01/05/06, R-83-01/02/03/04, R-82-01/02/04, R-81-02/03/04, R-77-03, R-73-01, R-76-04/05/06.
G1–G14 attestation, each explicitly confirmed.
Records — CHANGELOG, MASTER-INDEX row 0.85, ROADMAP, FEATURE-ID-LEGEND.md PANEL-PEERS allocation.
Layout mirrors 0.84: deskpet/DP-85-xx/, integration/, build/, qwen/.
§11 — Definition of done
64/64 pins · 24/24 DPs with tiers and reasons, including DP-09 wired-production · 2/2 exchanges with discriminating cases · S1/S2/S3 raw counts · guards green · redaction zero hits with explicit pattern list · Release 0/0 · TRX arithmetic reconciled with zero baseline loss · §0 binding complete with anchors and hashes, B10 satisfied in the shipped app · §0.4 encoding scan clean · CRs resolved or logged · ledger updated · no self-acceptance language. Soak deferred per AD-82-02, recorded not waived. Then: posted to reviewer; owner acceptance pending.
End of TASK-0.85-SPEC v1.0.
Two implementer notes. (1) Run §0 before feature code; B2 decides whether getPeers is available at the cadence needed, and B5 is the hard blocker — if aria2 exposes any peer-level control I'm unaware of, raise CR-85-01 rather than building around a false CANNOT. (2) Build R-85-11/17 (Unknown never Healthy) and R-85-24 (no per-torrent writes) first — one is the honesty core, the other is the design decision that keeps F4 within aria2's actual surface.

---

## AD-85-01 — dated amendment (2026-11-22): CR-85-01 re-scope (reviewer-approved → spec v1.1)

**Origin.** Implementer raised CR-85-01 during the §0 binding pass: B6 requires per-torrent peer lists on the
Observer cadence with zero new RPC, but `ObserverPollScheduler.cs:7,21-24` forbids `bitfield`/`getPeers` and
`TorrentObserver.OnPoll` carries no peer data. Reviewer adjudicated **APPROVED as Option 1 (Re-scope)**; all
other options rejected. Feature code was not written before adjudication.

**¶1 Rename.** F4 is **Swarm Balance Controller** (namespace A, title-anchored in FEATURE-ID-LEGEND.md), SOFT
contributor id **`balance.f4`**. `PANEL-PEERS` remains the allocated panel id (no AT-13 rebind); the legend
anchors the new title.

**¶2 Drop `pieceAvailability`.** Bitfield is in `RequestsForbiddenKey()` (`ObserverPollScheduler.cs:22`). Removed
from §2.2 signals and §2.4 scoring.

**¶3 Seed ratio retained.** `numSeeders` IS in `ObserverPollScheduler.NarrowKeys` (`:13`); seed ratio =
connected seeders / connected peers, Gannet-derived (§1.4), zero new RPC.

**¶4 Signals now:** `numSeeders` + `connections` → seedRatio; `uploadSpeed`/`downloadSpeed` → uploadBalance;
active running-row count → activeTorrents; engine slot state → engineRunning. All narrow keys / existing providers.

**¶5 N7/G11 amended:** "F4 uses only Observer narrow keys; no bitfield, no getPeers. Zero new RPC."

**¶6 §2.4 scoring:** poor if `uploadBalance < 0.10` OR `activeTorrents > threshold` OR `seedRatio < PoorSeedRatio`;
good if all three above thresholds; mixed otherwise. Strict `PoorSeedRatio < GoodSeedRatio` hysteresis retained.

**§0.4 self-reference:** pattern list fenced in v1.1; scanner excludes fenced definition blocks. No encoding
defect.

**Pin mapping (reviewer-approved):** §5 IDs stay frozen at 64. R-85-20
(`AdaptivePeers_PieceAvailabilityComputed`) is **retained-unmapped** (0.83 Q-83-10 precedent), not deleted.
Arithmetic target 2075 + 64 = 2139 with the retained-unmapped test present. Any other pin made inapplicable by
the re-scope is listed in the manifest before implementation.

**Gate state:** §0 ACCEPTED with AD-85-01 applied; feature code authorized on posting the v1.1 SHA. Build
R-85-11/17 (Unknown never Healthy) and R-85-24 (no per-torrent writes) first. DP-09 remains the load-bearing
shipped-composition-root proof. Soak deferred RES-85-01 per AD-82-02. No self-acceptance; owner acceptance pending.

---

## AD-85-02 — dated amendment (2026-11-22): reviewer-issued after §7 exchange decisions

**Origin.** Reviewer Qwen confirmed §7 2/2 CONFIRMED and adjudicated its own §5/§6 arithmetic defects, plus
two Exchange-2 provenance notes. Spec → **v1.2**. Implementer did not self-amend.

**¶1 CR-85-02 APPROVED.** R-85-63 and R-85-64 are added as unit re-scope guards. R-85-64's assertion is
explicit: `AdaptivePeers_OnlyNarrowKeysNoBitfieldNoGetPeers` — the controller consumes only
`numSeeders / connections / uploadSpeed / downloadSpeed / status` from the Observer narrow-key set; it issues
**zero** `getPeers` RPC and requests **no** bitfield, and writes no per-torrent option. Verified on the real
engine in DP-09 (`shipped_getPeers_calls=0`, `per_torrent_options_unchanged=true`).

**¶2 Integration set stays exactly the frozen 24** (09–15, 19, 20, 22, 23, 24, 35–46). R-85-63/64 are unit,
bringing unit to 40. **64 pins = 40 unit + 24 integration**, Core target **2139 = 2075 + 64**. R-85-20
`AdaptivePeers_PieceAvailabilityComputed` stays **retained-unmapped** (0.83 Q-83-10 precedent). Zero baseline
tests missing.

**¶3 §6 DP count corrected to match evidence.** The authored §6 declared 24 DPs (8 UI / 7 REAL-ENGINE / 9 API)
but its table enumerated only 22 rows (8 UI / 8 REAL-ENGINE / 6 API). The number follows the evidence: the
frozen 22 subjects are retained at **22 DPs = 8 UI / 8 REAL-ENGINE / 6 API**, with all eight REAL-ENGINE DPs
traced in `Q85-engine-proofs.json` (DP-09 shipped composition root; DP-10…16 harness composition). No DP was
invented to hit a number. §11 definition-of-done count is amended accordingly (24 → 22).

**¶4 Exchange-2 provenance one-liners.**
- DP-09 `-j` read-back 2: the shipped build's `balance.json` was seeded with `CautiousMaxConcurrent=2`
  (G5 config setup, disclosed in the artifact's `seeded_balance_config`); `activeTorrents=1` ⇒ **Cautious**,
  not Restricted (which would be 1). No unexplained value.
- S3 reconciliation: `level_changed` **does** count as a status transition (the Brake engage coincides with a
  Healthy→Degraded flip), so 134 status transitions = 134 journal events (67 `signal_unknown` + 66
  `signal_restored` + 1 `level_changed`); the one missing restoration is the Unknown episode at evaluation 199
  whose recovery lies outside the 200-evaluation window (same accounting as 0.84).

**Gate state:** §7 2/2 CONFIRMED; §5 frozen at 64 with R-85-20 retained-unmapped; §6 at 22/8/8/6; AD-85-01+02
applied. Soak deferred RES-85-01 per AD-82-02. No self-acceptance; owner acceptance pending.
