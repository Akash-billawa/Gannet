TASK 0.86 — F12 Health Score & Swarm Analytics (Foundation Slice)
Spec ID: TASK-0.86-SPEC · Version: 1.0 (freeze on capture) · Author: Qwen · Date: 2026-11-22
Feature anchor: F12 = Health Score & Swarm Analytics, namespace A per docs/engineering/FEATURE-ID-LEGEND.md. Group 3 Diagnostics. Allocate PANEL-HEALTH.
Depends on: 0.85 F4 (narrow-key discipline), 0.84 F25 / 0.83 F18 (frozen-snapshot + Unknown handling), 0.82 F19, 0.70–0.77 Observer/Journal/Doctor.
Platform scope: Windows only (upstream R5).
Soak posture: DEFERRED to final integrated validation per AD-82-02. Recorded once as RES-86-01 DEFERRED-BY-OWNER. See §9.
§0 — Freeze, binding, governance (MANDATORY FIRST STEP)
§0.1 Freeze
Record in docs/evidence/TASK-0.86/spec-freeze.txt: full 64-hex SHA256 of the saved file, char count, byte count. §5 IDs frozen. Deviations require CR-86-xx raised before code, adjudicated, appended as a dated amendment. If a scope reduction is needed, reduce the claim by CR — do not defer evidence for claimed scope.
§0.2 Binding pass (deliverable §0 of RESULTS.md)
Table: contract → file + line → confirmed shape → full 64-hex SHA256 of that source file.
#
	Contract
	Must confirm


B1
	FEATURE-ID-LEGEND.md F12 row, namespace A
	Title anchoring; allocate PANEL-HEALTH


B2
	Observer narrow keys available for health: numSeeders, connections, seeder, status, downloadSpeed, uploadSpeed, completedLength, totalLength
	All present at Observer cadence; no new RPC


B3
	bitfield availability — forbidden in background narrow keys (RequestsForbiddenKey); confirm an on-demand read path exists for the inspector (0.85 precedent: on-demand inspector reads)
	Background must NOT fetch bitfield


B4
	getPeers — forbidden in background; on-demand only (TorrentInspectorDialog precedent)
	Peer-level analytics on-demand only, if at all


B5
	Tracker announce result availability — is announce success/failure observable from narrow keys / events? aria2 has no scrape RPC
	Confirm scrape is a CANNOT


B6
	aria2 CANNOT: no scrape, no swarm-age field, no DHT node count
	Per Z.ai Table 2 + manual


B7
	Swarm age derivation — Gannet-side torrent-added timestamp, or CANNOT
	If absent ⇒ factor Unknown


B8
	Observer cadence 1500/5000 ms; snapshot immutability
	No new polling loop


B9
	PRODUCTION COMPOSITION ROOT for F12 (GOV-83-03, mandatory)
	Where the Health Score engine is instantiated and subscribed in the shipped app; what drives it; where it publishes to the UI. Constructor + test usage is not a pass


B10
	Journal Append/Create, idempotency, JournalRedactor, atomic store
	Reuse


B11
	Linter classes (F7/F9)
	Reuse; new class ⇒ CR


B12
	TorrentBuildOrder.Phases — F12 phase (Group 3 Diagnostics) + deps
	Placement


B13
	AT-01 golden-map + exact-hint text; AT-13 automation-id text
	Verbatim


B14
	Test harness; TRX baseline 2139 Core + 4 Installer
	Post-0.85


B15
	AD-82-02, GOV-83-03, GOV-85-03 verbatim
	Soak deferral; wiring mandate; self-audit mandate


B16
	0.84/0.85 patterns (frozen snapshot, Unknown-never-healthy, poll-hook driver)
	Mirror; do not re-invent


B17
	Encoding integrity of the saved spec
	§0.4
Conflict rule: any contradiction ⇒ STOP, raise CR-86-xx, await adjudication.
§0.3 Governance
GOV-86-01 author = classifier. GOV-86-02 selection made without repo access; conditional on B2/B3/B5. GOV-83-03 (carried, mandatory) — B9 + wired-production DP DP-08. GOV-85-03 (carried, standing) — pre-post self-audit, recorded in §0.5.
§0.4 Encoding integrity (pre-freeze)
Scan for mojibake/tool artifacts (ΓÇö, ┬º, â€, \u00, \x1a, <system-reminder>, [Tool result]). Zero hits required outside the fenced pattern definition. Archive output.
§0.5 Self-audit (GOV-85-03, standing)
Run before posting and again at classification:
§5: rows recounted = 56; declared = 56 (40 unit + 16 integration). Integration set enumerated in §5 header. Reconciled ✓.
§6: rows recounted = 20; declared = 20 (7 UI + 5 REAL-ENGINE + 8 API). Reconciled ✓.
Retained-unmapped: none anticipated at authoring; any at classification must be listed and reconciled (0.83 Q-83-10 precedent).
§1 — Scope
§1.1 Ships-first-as slice
A read-only Health Score engine that computes a 0–100% health score + factor breakdown + confidence level for every torrent from Observer narrow keys, and renders it as a Health badge in the download list and inspector.
F12 registers no C1 contributor, takes no Gate actions, takes no torrent actions, and writes no engine option. The background path issues 0 RPC. Detailed piece-availability analytics are on-demand (inspector), not background. This is diagnostics, not actuation.
§1.2 In scope
Frozen composite HealthSnapshot per torrent; pure deterministic scorer.
Factors from narrow keys: seed ratio, transfer activity, connection health, tracker health, progress/integrity, swarm age (if derivable).
Weighted composite 0–100 score + band + confidence level.
Measurement discipline: every figure labelled; numSeeders always "among connected peers"; score never presented as an aria2 fact (§1.4).
Health badge in download list; inspector health panel with factor breakdown.
On-demand piece-availability detail in the inspector (bounded read, not background).
Production composition root (B9 / DP-08).
Doctor cases, journal, redaction, guards.
Evidence: 56 pins, 20 DPs, 2 §7 exchanges, bounded stress, TRX arithmetic.
§1.3 Non-goals
#
	Non-goal
	Reason


N1
	C1 cap contribution / Gate actions / torrent actions
	F12 is read-only diagnostics.


N2
	Tracker scrape consensus
	aria2 CANNOT — no scrape RPC (B5/B6). Dropped, disclosed.


N3
	Background bitfield/getPeers polling
	Forbidden in narrow keys (0.85 B6); would break the Observer cost model.


N4
	Piece availability in the background badge number
	Requires bitfield; kept on-demand-only and separate from the badge cadence (v2 may fold it via CR).


N5
	DHT node count / swarm-size estimation
	aria2 CANNOT (B6).


N6
	Per-peer analytics in the badge
	Peer-level detail is inspector/on-demand only, if surfaced.


N7
	New polling loops / timers against aria2
	Rides Observer cadence. Background 0 RPC.


N8
	New TorrentHoldReason, lane mutation, per-torrent writes
	Not applicable to read-only diagnostics; need one ⇒ CR.


N9
	Changes to AT-01 maps, factory follow-torrent=mem, exact hint
	Standing invariants.
§1.4 Measurement discipline
Never present a Gannet measurement or derivation as an aria2 fact. numSeeders is among connected peers, never swarm truth. Availability figures are among observed, not guaranteed. The health score is a Gannet estimate, labelled as such, never shown with false precision. Engine-actual values shown anywhere must be read-back and labelled. A factor that is Unknown must never be rendered as zero, healthy, or "all clear".
§2 — Model and semantics
§2.1 Health score model
HealthScoreResult {
  TorrentId:string
  Score:int                 // 0..100
  Band:enum                 // Good|Fair|Poor|Critical
  Confidence:enum           // Full|Partial|None
  Factors:[{Name, Weight, NormalizedValue:0..1|Unknown, Contribution}]
  AsOf:timestamp
  StaleAfterMs:int
}
§2.2 Factors and starting weights (tunable; weights sum to 1.00)
Factor
	
Source
	
Starting weight


Seed availability
	
numSeeders/connections (among connected)
	
0.30


Transfer activity
	
downloadSpeed/uploadSpeed
	
0.20


Tracker health
	
announce result (Unknown if unavailable)
	
0.20


Progress / integrity
	
completedLength/totalLength, not errored
	
0.15


Connection health
	
connections + status
	
0.15
Swarm age (B7) is reported as context if derivable; if not derivable it is Unknown and excluded, not fabricated. Piece availability is not a background factor (N4); it is an on-demand inspector detail (§2.6).
§2.3 Scoring and bands
Each available factor is normalized to 0..1, weighted, and summed. Score = clamp(round(Σ weight × value), 0, 100). Unknown factors are excluded from the numerator and re-weight the available factors, and lower Confidence — never silently read as zero. Bands: Good ≥70, Fair 40–69, Poor 15–39, Critical <15 (thresholds tunable, strictly ordered). Confidence = Full if all factors Available; Partial if ≥1 Unknown and ≥1 Available; None if all Unknown (score not meaningful — badge shows "—" or a distinct unknown state, not 0).
§2.4 Signal health — the safety core
Absence of evidence is Unknown, never zero and never a clean bill of health. This is the 0.84/0.85 principle: an Unknown factor must never be rendered as healthy/zero/all-clear, and a torrent with Confidence = None must never display a numeric score as though it were measured. connections = 0 ⇒ seed ratio Unknown (no division by zero), not 0. totalLength = 0 ⇒ progress Unknown, not 0.
§2.5 Cadence and staleness
The scorer rides the Observer cadence (poll-hook, off UI thread, no new loop). Each result carries AsOf; if older than StaleAfterMs, the badge shows stale/unknown rather than a fresh number. Engine not running ⇒ no scores published; UI shows idle/unknown.
§2.6 On-demand piece availability (inspector only)
When the user opens the inspector (or an explicit refresh), a bounded on-demand read (the 0.85 B3/B4 pattern) computes piece availability and displays it as a separate analytics detail with its own as-of age. It is not polled in the background and is not folded into the background badge number in v1 (N4). It must never be presented as guaranteed swarm coverage.
§2.7 Honest limits
Background badge uses narrow keys only; 0 RPC. No bitfield/getPeers in the cadence.
Scrape consensus is unavailable (aria2 CANNOT); "tracker health" uses announce results only, and may be Unknown.
numSeeders is among connected peers, not swarm truth; a torrent can be healthy-connected yet swarm-poor.
Piece availability is on-demand and among observed peers, not guaranteed.
Health score is a Gannet estimate, weights are starting values, not a ground truth.
Runs only while Gannet runs (settled OQ7).
Torrent engine slot only; HTTP slot unaffected (inherited).
§3 — Gates and invariants
ID
	
Invariant


G1
	
Payload files never deleted; F12 takes zero torrent actions.


G2
	
F12 writes no engine option, calls no Gate, contributes no C1 cap.


G3
	
No Git operations.


G4
	
Production profile untouched; disposable --test-mode --test-profile only.


G5
	
No fixture seeding, no fake torrent state. Injected snapshots for pure-evaluator/API tests; real-engine DPs use real transfers.


G6
	
AT-01 golden maps byte-identical; factory follow-torrent=mem; exact hint verbatim.


G7
	
DeskPet for every manual/UI test; per-DP tier + reason.


G8
	
Redaction: no passkeys, RPC secrets, magnet URIs, tracker tokens in artifacts/journal/export/UI.


G9
	
No self-acceptance language.


G10
	
Release 0/0; full suite green; zero baseline tests missing (TRX diff).


G11
	
No new polling loop/timer against aria2; background 0 RPC; on-demand reads are inspector-initiated and labelled.


G12
	
Frozen §5 IDs; deviations only via CR.


G13
	
No bitfield/getPeers on the background cadence (N3).


G14
	
Production composition root proven (B9 + DP-08). Harness-only wiring is a fail.
§4 — Contract (read-only)
F12 does not register a C1 contributor and does not call Gate or GlobalApplier. It subscribes to Observer snapshots in the production composition root (B9), evaluates purely, and publishes HealthScoreResults to the UI layer. MasterEnabled=false ⇒ no scores published, badge shows unknown/idle. Dispose unsubscribes. Apply cause values, contribution semantics, and cap routing are not touched by this feature.
§5 — Requirement list (FROZEN IDs, one pin each, 56 new pins)
Files: Task086HealthTests.cs (40 unit) and Task086IntegrationTests.cs (16 integration).
Integration set = {02, 09, 11, 13, 14, 16, 18, 26, 33, 34, 35, 36, 37, 38, 42, 55} (16). Every pin states what break makes it fail and carries a wired-production / view-model-only / unit column.
5.1 Model & snapshot
ID
	
SHALL
	
Pin


R-86-01
	
Round-trip HealthScoreResult
	
Health_Result_RoundTrips


R-86-02
	
Build one frozen composite HealthSnapshot with per-factor provenance
	
Health_FrozenCompositeWithProvenance


R-86-03
	
Evaluate purely and deterministically
	
Health_EvaluatorPureDeterministic


R-86-04
	
Produce a per-torrent score
	
Health_PerTorrentScoreProduced


R-86-05
	
Clamp score to 0..100
	
Health_ScoreClamped


R-86-06
	
Carry factor breakdown with weights
	
Health_FactorBreakdownCarried


R-86-07
	
Compute confidence level
	
Health_ConfidenceComputed


R-86-08
	
Never mutate the snapshot during evaluation
	
Health_SnapshotImmutable
5.2 Factor computation
ID
	
SHALL
	
Pin


R-86-09
	
Compute seed ratio = numSeeders/connections, labelled among-connected
	
Health_SeedRatioAmongConnected


R-86-10
	
Seed ratio Unknown when connections=0 (no div-by-zero)
	
Health_SeedRatioUnknownAtZeroConnections


R-86-11
	
Compute transfer activity from speeds
	
Health_TransferActivityFromSpeeds


R-86-12
	
Compute connection health from connections+status
	
Health_ConnectionHealthFromStatus


R-86-13
	
Compute tracker health from announce result; Unknown if unavailable
	
Health_TrackerHealthUnknownIfUnavailable


R-86-14
	
Compute progress = completedLength/totalLength
	
Health_ProgressComputed


R-86-15
	
Progress Unknown when totalLength=0
	
Health_ProgressUnknownAtZeroTotal


R-86-16
	
Derive swarm age from Gannet-side timestamp; Unknown if absent
	
Health_SwarmAgeDerivedOrUnknown


R-86-17
	
Never compute piece availability on the background cadence
	
Health_NoBackgroundPieceAvailability


R-86-18
	
Compute piece availability on-demand only (inspector)
	
Health_PieceAvailabilityOnDemandOnly


R-86-19
	
Normalize each available factor to 0..1 before weighting
	
Health_FactorsNormalized


R-86-20
	
Apply weights and sum to raw score
	
Health_WeightedSum
5.3 Scoring & bands
ID
	
SHALL
	
Pin


R-86-21
	
Validate weights sum to 1.00
	
Health_WeightsSumToOne


R-86-22
	
Define bands Good/Fair/Poor/Critical
	
Health_BandsDefined


R-86-23
	
Band thresholds strictly ordered
	
Health_BandThresholdsOrdered


R-86-24
	
Map score→band deterministically
	
Health_BandMappingDeterministic


R-86-25
	
Unknown factors reduce confidence, never silently zeroed
	
Health_UnknownReducesConfidenceNotZeroed


R-86-26
	
Emit score + confidence + band together
	
Health_EmitsScoreConfidenceBandTogether
5.4 Measurement discipline
ID
	
SHALL
	
Pin


R-86-27
	
Label numSeeders "among connected peers"
	
Health_NumSeedersLabelledAmongConnected


R-86-28
	
Label score as Gannet derivation, never aria2 fact
	
Health_ScoreLabelledGannetDerivation


R-86-29
	
Never present availability as swarm truth
	
Health_AvailabilityNotSwarmTruth


R-86-30
	
Show engine-actual values only as read-back-labelled
	
Health_EngineActualReadbackLabelled


R-86-31
	
No false precision; score disclosed as estimate
	
Health_NoFalsePrecision


R-86-32
	
Surface honest-limits text
	
Health_HonestLimitsSurfaced
5.5 Production wiring & lifecycle
ID
	
SHALL
	
Pin


R-86-33
	
Be instantiated and subscribed in the production composition root
	
Health_ProductionCompositionRootWired


R-86-34
	
Ride Observer cadence / poll hook; no new polling loop
	
Health_RidesObserverCadenceNoNewLoop


R-86-35
	
Master off ⇒ no scores published, inert
	
Health_MasterOffInert


R-86-36
	
Unsubscribe on dispose
	
Health_DisposeUnsubscribes


R-86-37
	
Make zero engine writes and zero Gate calls
	
Health_ZeroEngineWritesZeroGateCalls


R-86-38
	
Background path issues 0 RPC; on-demand reads separate & labelled
	
Health_BackgroundZeroRpcOnDemandLabelled
5.6 UI
ID
	
SHALL
	
Pin


R-86-39
	
Render Health badge in the download list
	
HealthPanel_BadgeInList


R-86-40
	
Map band→badge color/state
	
HealthPanel_BadgeBandColor


R-86-41
	
Inspector health panel with factor breakdown
	
HealthPanel_InspectorFactorBreakdown


R-86-42
	
Inspector on-demand piece-availability view
	
HealthPanel_InspectorOnDemandPieceAvailability


R-86-43
	
Show score age/staleness
	
HealthPanel_ScoreAgeShown


R-86-44
	
Click-through labels per §1.4
	
HealthPanel_ClickThroughLabels


R-86-45
	
Master enable/disable toggle for health display
	
HealthPanel_MasterToggle
5.7 Doctor / journal / redaction / guards
ID
	
SHALL
	
Pin


R-86-46
	
Doctor cases name test/confidence/autonomy
	
Health_DoctorCasesHaveTestConfidenceAutonomy


R-86-47
	
Emit journal events with required fields
	
Health_JournalEventsRequiredFields


R-86-48
	
Journal change-only, no per-eval flood
	
Health_JournalChangeOnlyNoFlood


R-86-49
	
Zero secret hits in journal/export scan
	
Health_JournalRedactionZeroHits


R-86-50
	
AT-01 golden maps byte-equal
	
Health_Guards_At01GoldenMapsByteEqual


R-86-51
	
Preserve factory mem + exact hint
	
Health_Guards_FactoryMemAndExactHint


R-86-52
	
No hold reasons, no lane mutation, no per-torrent writes
	
Health_NoHoldReasonsNoLaneNoPerTorrentWrites


R-86-53
	
No automation-id rebind; new ids only (AT-13)
	
Health_Guards_At13NoAutomationIdRebound


R-86-54
	
No payload deletion, no torrent actions
	
Health_NoPayloadDeletionNoTorrentActions


R-86-55
	
No new polling loop; background 0 RPC
	
Health_NoNewPollingBackgroundZeroRpc


R-86-56
	
Never persist/write score back to aria2 as engine truth
	
Health_ScoreNeverWrittenBackToEngine
§6 — DeskPet DP matrix (20 DPs, per-DP tier + reason)
UI where an affordance exists; API or REAL-ENGINE otherwise with a specific reason. "INJECTED" is a source, never a tier.
DP
	
Subject
	
Tier
	
Reason


01
	
Health badge in download list
	
UI
	
Affordance exists


02
	
Badge band/color mapping
	
UI
	
Affordance exists


03
	
Inspector health panel
	
UI
	
Affordance exists


04
	
Inspector factor breakdown
	
UI
	
Affordance exists


05
	
Inspector on-demand piece availability
	
UI
	
Affordance exists


06
	
Honest-limits text verbatim
	
UI
	
Affordance exists


07
	
Master enable/disable toggle
	
UI
	
Affordance exists


08
	
WIRED-PRODUCTION PROOF (GOV-83-03/G14): shipped app, disposable profile, real torrent — score computed from real Observer narrow keys, badge shows it
	
REAL-ENGINE
	
Only shipped composition root + real data can prove wiring; harness is a fail


09
	
Real torrent seed ratio reflected in score
	
REAL-ENGINE
	
Requires real Observer data


10
	
Engine-down ⇒ no score / idle
	
REAL-ENGINE
	
Requires real engine-down state


11
	
On-demand bitfield read in inspector (not background)
	
REAL-ENGINE
	
Requires real on-demand read


12
	
Tracker announce reflected in score
	
REAL-ENGINE
	
Requires real announce


13
	
Factor math determinism
	
API
	
Pure evaluator


14
	
Unknown factor ⇒ partial confidence, not zero
	
API
	
Controlled factor absence


15
	
connections=0 ⇒ seed ratio Unknown (no div-by-zero)
	
API
	
Controlled edge


16
	
Band mapping
	
API
	
Pure mapping


17
	
Stale snapshot ⇒ stale/unknown display
	
API
	
Injected aging


18
	
Bounded stress: many evaluations, journal counts, 0 RPC
	
API
	
Injected clock


19
	
Redaction byte scan
	
API
	
Byte-level


20
	
Guards: AT-01 / factory mem / hint / AT-13
	
API
	
Byte/string equality
Totals: 7 UI / 5 REAL-ENGINE / 8 API = 20.
§7 — Exchanges (2 required)
Format: claim / manual_check / decision / expected_failure_class / transcript / journal. Oracle independence required.
Pre-run — semantics. Claim: the background score uses only Observer narrow keys; an unavailable factor yields partial confidence, never zero or "healthy"; numSeeders is always among connected peers.
expected_failure_class: unavailable_factor_reported_as_zero (secondary seed_count_presented_as_swarm_truth, background_path_fetches_bitfield).
manual_check: R-86-10/13/25/27 pins + two discriminating cases — (a) connections=0 ⇒ seed ratio Unknown, badge not 0; (b) tracker health unavailable ⇒ Partial confidence, never "healthy".
Post-run — wiring and honesty. Claim: the engine is instantiated and subscribed in the shipped app, the badge reflects a real score from real Observer data, the background path issues 0 RPC, and the score is labelled as a Gannet estimate.
expected_failure_class: unwired_production_entry_point (secondary background_bitfield_poll, score_presented_as_aria2_fact).
manual_check: DP-08 (shipped composition root + real score), DP-11 (on-demand read only), R-86-38/55 (background 0 RPC). A harness-only trace does not satisfy this exchange (G14).
§8 — Journal, Doctor, linter
Events (fields: ts, event, torrent_id, score, band, confidence, factor, reason, snapshot_age_ms): health.score_changed, health.band_changed, health.factor_unknown, health.stale, health.flag_changed, health.recovered, health.invalid_store. Change-only; no per-evaluation flood.
Doctor cases (test, confidence basis, autonomy default; never auto-fix): score Unknown for many torrents (Observer degraded); persistent stale snapshots; tracker health unavailable; health disabled while user expects badges; newer store version.
Linter: reuse F7/F9 classes (B11). New class ⇒ CR.
§9 — Soaks
DEFERRED to final integrated validation per AD-82-02 (owner directive, 2026-11-20). No per-task soak gate applies to 0.86. Recorded once as RES-86-01 (DEFERRED-BY-OWNER), rolled into the final system soak. Not waived. The deferral covers soaks only — not §6 functional DPs or UI observation.
Bounded stress required now (ordinary pins/integration, raw counts): 500 evaluations with varying factor availability ⇒ journal counts bounded, 0 RPC, no per-eval flood; 200 config/weight edits ⇒ debounce holds, ≤1 publish per settled value, trailing settle once.
§10 — Evidence and report format
docs/evidence/TASK-0.86/RESULTS.md, in order: status line; §0 binding table B1–B17 with anchors + hashes and B9 production composition root explicit; §5 manifest (56 rows, wired/view-model/unit column); §6 DP matrix (20 rows, 7/5/8); §7 exchanges; §9 bounded stress; guards; redaction (explicit pattern list, counts, archived output); counts arithmetic vs 2139 Core + 4 Installer; environment; ledger; G1–G14 attestation; records. Layout mirrors 0.85.
§11 — Definition of done
56/56 pins · 20/20 DPs with tiers/reasons, including DP-08 wired-production · 2/2 exchanges · bounded stress raw counts · guards green · redaction zero hits · Release 0/0 · TRX reconciled, zero baseline loss · §0 binding complete with B9 satisfied in the shipped app · §0.4 encoding clean · CRs resolved or logged · ledger updated · no self-acceptance. Soak deferred per AD-82-02, recorded not waived. Then: posted to reviewer; owner acceptance pending.
End of TASK-0.86-SPEC v1.0.
Implementer notes: (1) Run §0 before feature code; B3/B5/B6 decide whether piece-availability and tracker-health ship as Available or Unknown — do not assume either. (2) F12 is read-only: the moment any pin implies an engine write, Gate call, or C1 contribution, it is out of scope — raise a CR. (3) Build R-86-10/25 (Unknown never zero) and R-86-17/38 (no background bitfield, background 0 RPC) first — they are the honesty and cost-model cores.
Polling for the §0 binding pass.

---

## D-86-01 — dated directive (2026-11-22): v1 factor-availability disclosure (reviewer-issued, CR-86-01 Option 1)

**Origin.** Reviewer adjudicated CR-86-01 APPROVED (legend stale): F12's original "BLOCKED on F6 bitfields"
label predates the v1 re-scope to narrow-key-only diagnostics. §0 ACCEPTED conditional on the legend
amendment (done) and this disclosure. Feature code authorized on confirmation of both.

**§2.2 factor availability in v1 (annotated, not a scope change):**
- Seed availability (`numSeeders`/`connections`, among connected): **Available**.
- Transfer activity (`downloadSpeed`/`uploadSpeed`): **Available**.
- Connection health (`connections`/`status`): **Available**.
- Progress/integrity (`completedLength`/`totalLength`, not errored): **Available**.
- Tracker health (announce result): **Unknown in v1** — per-tracker announce success/failure is not observable
  from narrow keys; needs the F16 log tap (B5 CANNOT). Factor is retained (not dropped) ready for v2/F16.
- Piece availability distribution: **on-demand / v2** — requires bitfield, forbidden on the cadence (N3/N4).
- Swarm age: **Unknown in v1** — no Gannet-added timestamp on the torrent row / Observer snapshot (B7).

**§2.7 honest-limits addition:** The v1 background badge is therefore seed ratio + transfer activity +
connection health + progress, with tracker health, piece availability and swarm age deferred or Unknown.
"Partial" confidence in v1 is **expected** and is the honest signal, not a defect. Graceful degradation stays:
Unknown → excluded from numerator → available factors re-weighted → Confidence lowered. Unknown is never
rendered as zero, healthy, or all-clear. The score is a Gannet estimate with labelled starting weights.

**Records:** F12 placement in `TorrentBuildOrder.Phases` (B12) is a one-line records NOTE, not a blocker.

No self-acceptance; owner acceptance pending.
