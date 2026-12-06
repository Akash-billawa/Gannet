# TASK 0.88 — F2 Self-Healing Swarm & Public DHT Recovery — evidence & report

## Status line

**COMPLETE (Qwen reviewer classification, spec v1.1, Qwen3.7-Plus)** — owner acceptance pending. **§0 ACCEPTED (v1.1)** — five CRs raised before code, all APPROVED Option 1 → AD-88-01..05. 56/56 pins; **20/20 DPs** (6 UI / 6 REAL-ENGINE / 8 API), DP-07 shipped-root PASS. Core **2312 = 2256 + 56**, Installer **4/4**, Release **0/0**; TRX name-set diff **+56 / 0 removed**. Stress S1 300/1/299/circuit 1 and S2 200/1/1 PASS. Redaction 45 files / 3,761,396 B / 0 secret hits. §7 2/2 filed to reviewer; soak deferred (RES-88-01, AD-82-02, recorded not waived). The agent does not self-accept.

## Freeze

- Spec **v1.1 (authoritative)**: SHA `CEBE71E871BBAA533938DBEEDCF1FBE5A2D6689D1A463709E3FA822012905C79`, 29,156 B / 28,631 chars. v1.0 SHA `43A0208D1992FD307B97A06E0EC651F26F01005498A32C4303FC3E8C98E3D228` (25,479 B / 24,981 chars). `spec-freeze.txt`.
- Amendments AD-88-01..05, all APPROVED Option 1; §0.4 encode scan `build/encoding-scan.txt` CLEAN (7 raw hits, all on the pattern-definition line).
- Model-switch disclosure: Qwen3.8-Max daily limit → Qwen3.7-Plus adjudication, disclosed and acknowledged (`spec-freeze.txt:6`, `qwen/governance-adoption.txt:3`).

## §0 binding pass (B1–B20)

Full table with anchors and full 64-hex SHA256 in `binding-table.md`; full hashes of anchored files in `build/binding-hashes.txt`. Summary verdicts:

| Row | Contract | Verdict |
|---|---|---|
| B1 | Legend F2 row / `PANEL-SWARM` / upstream collision | GO after AD-88-03 — title-anchored, new id, no rebind |
| **B2** | **Detection path (load-bearing)** | **OPTION (b) VALIDATED** — all five stall inputs (`status`, `completedLength`, `downloadSpeed`, `connections`, `numSeeders`) are Observer narrow keys (`ObserverPollScheduler.cs:10-15`); announce success/failure and tracker-error count are **absent** (`errorCode`/`errorMessage` are generic download errors). Precise detection needs F16 log-tap (privacy-gated), not shipped |
| B3 | Stall signals at cadence | GO — narrow keys only, no new RPC |
| **B4** | **PEX/LSD keys** | **GLOBAL ADD_ONLY, no per-torrent slot** (AD-88-01) — real keys `enable-peer-exchange` / `bt-enable-lpd`; advisory/Doctor only |
| **B5** | **Tracker substitution** | **RESTART_RESUME + ADDITIVE** (AD-88-02) — append Gannet fallback list, never remove embedded URIs |
| B6 | DHT visibility | **CANNOT** — documentation-derived + live-probe, not repo-anchored |
| B7 | isPrivate source | GO after AD-88-04 — metadata-derived F2-local tri-state; Unknown fails safe |
| B8 | Gate API | GO — cool-down 300 s, cap 6, flap guard, private→AskFirst |
| B9 | Restart path | GO — shipped `RestartTorrentRowAsync`, no new mechanism |
| **B10** | **Production composition root** | **`SettingsService` ctor (`:139`) + `SwarmRecoveryHost` (`:30`)** — runtime proof is DP-07 (G14); constructor/test usage alone is not a pass |
| B11 | C1 | GO — zero contributor |
| B12 | Narrow keys / no new loop | GO |
| B13 | Atomic store + redactor | GO — reused |
| B14 | Linter classes | GO — F10, no new class |
| B15 | Build-order phase | **Phase 2 by code range** "F1-F6" (`TorrentSharedVocabulary.cs:133`) per AD-88-05 — records NOTE |
| B16 | AT-01 / exact hint / AT-13 | GO |
| B17 | Harness / TRX baseline | GO — arithmetic verified |
| B18 | Governance verbatim | GO |
| B19 | 0.86/0.87 patterns | GO — mirrored |
| B20 | Encoding integrity | CLEAN |

Conflict rule honored: five CRs raised before code, all adjudicated before implementation. No parallel apply path, new polling loop, new hold reason, or fabricated tracker-failure signal introduced.

## §5 pins (56 rows; wired / view-model-only / unit column)

Abbreviations: **U** = `src/Gannet.Core.Tests/SwarmRecovery/Task088SwarmRecoveryTests.cs`; **I** = `src/Gannet.Core.Tests/SwarmRecovery/Task088IntegrationTests.cs`. Column per §5: `unit` / `view-model-only` / `wired-production`. Full manifest also at `build/pin-manifest.md`. Integration set exactly {09,13,17,23,24,25,28,29,31,32,36,37,38,55}.

| ID | Pin (SHALL) | Anchor | Column | Result | Break ⇒ pin fails |
|---|---|---|---|---|---|
| R-88-01 | Swarm_Config_RoundTrips | U:71 | unit | PASS | config field lost/reordered on JSON round-trip |
| R-88-02 | Swarm_StallThresholdsValidated | U:84 | unit | PASS | invalid threshold accepted |
| R-88-03 | SwarmStore_MissingAppliesDefaults | U:93 | unit | PASS | missing store not yielding defaults |
| R-88-04 | SwarmStore_AtomicWriteVersioned | U:100 | unit | PASS | write not atomic / version not bumped |
| R-88-05 | SwarmStore_CorruptRejectedNoThrow | U:112 | unit | PASS | corrupt store throws or silently accepted |
| R-88-06 | Swarm_SubstituteTrackerUrisValidated | U:122 | unit | PASS | malformed tracker URI accepted |
| R-88-07 | Swarm_InvalidConfigInertNotClamped | U:133 | unit | PASS | invalid config silently clamped instead of inert |
| R-88-08 | Swarm_RecoveryBudgetBoundsEnforced | U:144 | unit | PASS | MaxRecoveryAttempts < 1 or bad cooldown accepted |
| R-88-09 | Swarm_FrozenCompositeSnapshot | I:63 | wired-production | PASS | snapshot not frozen/composite |
| R-88-10 | Swarm_EvaluatorPureDeterministic | U:154 | unit | PASS | evaluator impure/non-deterministic |
| R-88-11 | Swarm_StallDetectionCriteria | U:167 | unit | PASS | stall criteria wrong |
| R-88-12 | Swarm_ProgressStateInjected | U:178 | unit | PASS | progress state not injected |
| R-88-13 | Swarm_SubSignalsRecorded | I:72 | wired-production | PASS | sub-signals missing |
| R-88-14 | Swarm_OnlyNonCompleteEvaluated | U:187 | unit | PASS | complete torrent evaluated |
| R-88-15 | Swarm_StallRequiresSustainedDwell | U:196 | unit | PASS | dwell requirement absent |
| R-88-16 | Swarm_UnknownNeverAssertsStall | U:207 | unit | PASS | Unknown asserted as stalled |
| R-88-17 | Swarm_PrivateDetected | I:84 | wired-production | PASS | privacy not detected from metadata |
| R-88-18 | Swarm_PrivateNoPexLsd | U:218 | unit | PASS | private gets PEX/LSD |
| R-88-19 | Swarm_PrivateNoTrackerSubstitution | U:231 | unit | PASS | private gets tracker substitution |
| R-88-20 | Swarm_PrivateAskFirst | U:242 | unit | PASS | private auto-recovered instead of Ask-first |
| R-88-21 | Swarm_UnknownPrivacyFailsSafe | U:253 | unit | PASS | Unknown privacy auto-recovered |
| R-88-22 | Swarm_RecoveryActionsExact | U:269 | unit | PASS | action set ≠ {SubstituteTrackers, CircuitBreak} |
| R-88-23 | Swarm_AllRecoveryThroughGate | I:93 | wired-production | PASS | recovery bypasses Gate |
| R-88-24 | Swarm_GateCooldownRespected | I:109 | wired-production | PASS | cooldown ignored |
| R-88-25 | Swarm_GateDailyCapRespected | I:122 | wired-production | PASS | daily cap ignored |
| R-88-26 | Swarm_RecoveryEscalationOrder | U:278 | unit | PASS | escalation order wrong |
| R-88-27 | Swarm_CircuitBreakerEnforced | U:288 | unit | PASS | breaker not enforced |
| R-88-28 | Swarm_RestartPreservesPayload | I:134 | wired-production | PASS | restart deletes payload |
| R-88-29 | Swarm_RestartUsesShippedPath | I:143 | wired-production | PASS | custom restart path used |
| R-88-30 | Swarm_RecoveryJournaledWithReason | U:299 | unit | PASS | recovery not journaled with reason |
| R-88-31 | Swarm_PexLsdPerBinding | I:152 | wired-production | PASS | per-torrent PEX/LSD write attempted (advisory-only contract broken) |
| R-88-32 | Swarm_TrackerSubstitutionPerBinding | I:161 | wired-production | PASS | substitution not additive/public-only |
| R-88-33 | Swarm_SubstituteListValidated | U:311 | unit | PASS | invalid substitute list accepted |
| R-88-34 | Swarm_DhtCheckAndAdviseOnly | U:320 | unit | PASS | DHT rotation/inspection attempted |
| R-88-35 | Swarm_NoDhtRotationClaim | U:328 | unit | PASS | runtime DHT rotation claimed |
| R-88-36 | Swarm_ProductionCompositionRootWired | I:175 | wired-production | PASS | engine not wired in shipped root (G14) |
| R-88-37 | Swarm_RidesObserverCadenceNoNewLoop | I:186 | wired-production | PASS | new polling loop introduced |
| R-88-38 | Swarm_MasterOffInert | I:197 | wired-production | PASS | master off still detects/recovers |
| R-88-39 | Swarm_DisposeUnsubscribes | U:338 | unit | PASS | dispose leaves subscription |
| R-88-40 | Swarm_NoBypassGateWrites | U:351 | unit | PASS | direct engine write bypassing Gate |
| R-88-41 | SwarmPanel_StallIndicator | U:365 | view-model-only | PASS | stall indicator missing/wrong |
| R-88-42 | SwarmPanel_RecoveryStatusAffordance | U:372 | view-model-only | PASS | status/affordance missing |
| R-88-43 | SwarmPanel_PrivateRestrictionShown | U:380 | view-model-only | PASS | restriction text missing |
| R-88-44 | SwarmPanel_HonestLimits | U:388 | view-model-only | PASS | honest-limits text not verbatim |
| R-88-45 | SwarmPanel_RecoveryHistory | U:396 | view-model-only | PASS | history view missing |
| R-88-46 | SwarmPanel_At13NewIdsOnly | U:403 | view-model-only | PASS | existing automation id rebound |
| R-88-47 | Swarm_DoctorCasesHaveTestConfidenceAutonomy | U:414 | unit | PASS | doctor case missing test/confidence/autonomy |
| R-88-48 | Swarm_JournalEventsRequiredFields | U:426 | unit | PASS | journal event missing required field |
| R-88-49 | Swarm_JournalChangeOnlyNoFlood | U:440 | unit | PASS | per-eval journal flood |
| R-88-50 | Swarm_JournalRedactionZeroHits | U:453 | unit | PASS | secret hits in journal |
| R-88-51 | Swarm_Guards_At01GoldenMapsByteEqual | U:466 | unit | PASS | AT-01 map byte drift |
| R-88-52 | Swarm_Guards_FactoryMemAndExactHint | U:502 | unit | PASS | factory `follow-torrent=mem` or exact hint changed |
| R-88-53 | Swarm_NoHoldReasonsNoLaneMutation | U:511 | unit | PASS | new hold reason / lane mutation |
| R-88-54 | Swarm_NoPayloadDeletion | U:521 | unit | PASS | payload deletion path present |
| R-88-55 | Swarm_NoNewPollingBackgroundZeroRpc | I:208 | wired-production | PASS | background bitfield/getPeers or new RPC |
| R-88-56 | Swarm_NoFabricatedTrackerFailureSignal | U:529 | unit | PASS | fabricated tracker-failure signal |

GOV-85-03 self-audit: 56 rows recounted = 56 declared (42 unit + 14 integration); integration set enumerated above; retained-unmapped = none. Held by author and independently by implementer.

## §6 DP matrix

Full 20-row matrix with tier/reason/artifact/verdict in `build/dp-matrix.md`. Totals 6 UI / 6 REAL-ENGINE / 8 API = 20. **UI 6/6 PASS** (`deskpet/UI-DP-OBSERVATIONS.md`, DP-88-01..06); **API 8/8 PASS** (pins + stress + redaction + guards); **REAL-ENGINE 07..12 pending engine package** — DP-07 wired-production root + additive engine read-back is the G14 load-bearing verdict and is not claimed here. No 20/20 claim at filing. Test-mode `--smoke-swarm-*` trigger disclosure pending (exact name not supplied at filing).

## §7 exchanges

**PENDING (0/2 filed).** Required (spec §7): pre-run — stall heuristic from narrow keys only, private/Unknown never auto-recovered, Gate-budgeted (expected failure class `private_torrent_auto_recovered`, secondary `tracker_failure_signal_fabricated` / `recovery_bypasses_gate`); manual check R-88-16/17/20/21/56 plus two discriminating cases. Post-run — shipped composition root, recovery only through Gate via shipped restart path, cool-down bounds recovery, 0 background bitfield/getPeers (expected failure class `unwired_production_entry_point`, secondary `gate_bypass_recovery` / `background_bitfield_poll`); manual check DP-07, DP-11, DP-15. Oracle independence required. No exchange is claimed confirmed at filing.

## §9 bounded stress

- `integration/Q88-stress-S1.json`: **300** stall/recovery cycles, injected clock (Gate cooldown 300 s, cap 6) → **1** applied, **299** Gate-blocked, **1** circuit-break event, journal change-only, **0** background RPC — PASS.
- `integration/Q88-stress-S2.json`: **200** rapid config edits (50 ms apart, 250 ms debounce) → **1** settle event, **1** config-changed journal event, ≤1 publish per settled value, trailing settle once — PASS.

Soak: RES-88-01 DEFERRED-BY-OWNER per AD-82-02 (recorded, not waived); covers §9 soaks only.

## Guards / redaction / ledger

`build/guards.md` (AT-01 byte-equality, factory mem, exact hint, AT-13; F2 guards incl. advisory-only PEX/LSD, additive trackers, private/Unknown fail-safe, no fabricated signal, 0 background RPC, no new loop, no payload deletion, Gate budget, only `bt-tracker` via `AdditionalTrackers`), `build/redaction.md` + `build/redaction-scan.txt`, `build/ledger.md`, `build/g1-g15-attestation.md`.

Redaction: 6 explicit pattern families (P1 passkey, P2 rpc-secret/api-key/auth-key/password/secret, P3 magnet-with-hash, P4 token/passwd/pwd, P5 credential-in-URL, P6 Bearer). Final scan: **0 secret hits**. Final file/byte counts and the 2 benign raw P4 hits (the same pre-existing example.com fixture URL query parameter — an XML-escaped numeric token value — in `TASK-088-core.trx`) are recorded in `build/redaction.md` and `build/redaction-scan.txt`; no literal secret values reproduced.

## Counts arithmetic

- Core **2312 / 2312** = frozen baseline **2256** + **56** Task088; failed/error = 0 (`build/TASK-088-core.trx` Counters: total 2312, passed 2312, failed 0, error 0).
- Installer **4 / 4** (`build/TASK-088-installer.trx`). Release **0 / 0**.
- TRX name-set diff 0.87 → 0.88: **+56 names, 0 removed**, all added names are Task088. Zero baseline loss.

## Environment

Windows-only scope (upstream R5). UI observations: DeskPet foreground, disposable profile `%TEMP%\Gannet-TestRuns\327208dfd95c4f609b2b2c6de8a1cf14`, app launched from alternate build output to avoid file locks (disclosed; no different composition); a user-owned production Gannet process was present and NOT touched. Bundled aria2 1.37.0. Hashes of anchored files in `build/binding-hashes.txt`.

## G1–G15 attestation

See `build/g1-g15-attestation.md`. Gates passing on available evidence: G2, G3, G4, G6, G8, G9, G10, G11, G12, G13, G15. Pending real-engine witness: G1/G5/G7/G14 (pin-level/static evidence present; runtime read-back pending engine package). No gate is waived.

## Records

Carried: RES-86-01, RES-85-01, RES-84-01/05/06; R-83-01/02/03/04, R-82-01/02/04, R-81-02/03/04, R-77-03, R-73-01, R-76-04/05/06. 0.82–0.87 owner-acceptance-pending. RES-88-01 soak deferral, five CRs → AD-88-01..05, GOV-88-01/02 NOTE, GOV-83-03/85-03 held, B2 option (b) verdict, model-switch disclosure — all in `build/ledger.md`.

## Status / next

Report posted to reviewer. §0 accepted; pins/stress/guards/redaction/arithmetic complete. Outstanding before COMPLETE: §7 two exchanges, REAL-ENGINE DP-07..12 engine-package classification (incl. G14 runtime proof), exact test-mode trigger disclosure. Owner acceptance pending throughout; the agent does not self-accept.
