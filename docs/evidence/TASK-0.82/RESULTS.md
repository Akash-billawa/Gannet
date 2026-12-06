# TASK 0.82 — F19 Smart Scheduler (Foundation Slice) — Completion Report

## 1. Status line
COMPLETE (Qwen reviewer classification, `qwen/final-classification.txt`; Q-82-11 soak deferred by owner directive AD-82-02) - posted to Qwen; owner acceptance pending. The agent does not self-accept.

## 2. §0 binding table (B1–B18)
Spec frozen: `docs/specs/TASK-0.82-SPEC.md` v1.0. Freeze: SHA256 `529B125D06203920CB4CA96150D114AC8B8904938794CE9D5D8E5F8ED7306A0F`, char count 34628 (`spec-freeze.txt`). All 18 anchors confirmed on disk with file+line (full table in the §0 block that was posted and accepted — `qwen/pc82-goahead.txt`: "§0 ACCEPTED"). CR list: none. Governance GOV-82-01 NOTE (author=classifier; owner may cross-review) logged.

Addendum (posted/accepted): PC-82-01 (torrent-slot-only targeting, download→slot routing anchor `SharedAria2Engine.cs:12-23`, D-82-01 slot-scoped disclosure), PC-82-02 (OQ7 stops-on-exit branch, D-82-02 apply-delay honest limit), D-82-03 (0-RPC pin attribution R-82-46+S2), D-82-04 (R-82-02 scope NOTE).

**Production composition root (Q-82-03, honest one-line):** `CapApplyService` is **not** instantiated in Shell/DI — verified by grep: only its constructor definition (`Core/Caps/CapApplyService.cs:18`) and test usage (`Task081IntegrationTests.cs:31`) exist. The C1 apply chain is a 0.81 seam; production global-cap effects flow through F7 `SettingsService._global = new GlobalApplier(_store, _journal)` (`Shell/SettingsService.cs:39`), whose `change`/`get` delegates bind to `SharedAria2Engine.TryGet()` (default role Torrent) at `SettingsService.cs:97-98, 212-213`. The scheduler contributor is registered into `CapsResolver` at `SettingsService.cs` (F19 wiring); its composed value reaches the engine via that same F7 path. This was true at 0.81 acceptance and is unchanged by 0.82; the scheduler introduces no parallel apply path (G11). The S2 harness constructs `CapApplyService` with explicit Change/Get delegates solely to prove the real-engine read-back; that is harness composition, not production — production uses the F7 `GlobalApplier` path anchored above. No fabrication.

## 3. §5 pin manifest (64 rows: ID → pin → file → failure break → result)
Both files in Core assembly: `Task082SchedulerTests.cs` (40), `Task082IntegrationTests.cs` (24). Result: 64/64 PASS. Failure-breaks are the discriminating assertions; each fails if its contract regresses.

| ID | Pin | File | Break that fails it | Result |
|---|---|---|---|---|
| R-82-01 | Schedule_Model_RoundTripsAllFields | Scheduler | field/order/days not persisted OR string-enum days go inert | PASS |
| R-82-02 | ScheduleStore_AtomicWriteVersioned | Scheduler | version not bumped / partial file on failure | PASS |
| R-82-03 | ScheduleStore_CorruptJsonRejectedNoThrow | Scheduler | throws on corrupt JSON | PASS |
| R-82-04 | ScheduleStore_MissingFileEmptyInert | Scheduler | missing file not inert | PASS |
| R-82-05 | ScheduleStore_DuplicateWindowIdsRejected | Scheduler | duplicate ids accepted | PASS |
| R-82-06 | ScheduleStore_MaxWindowCountEnforced | Scheduler | >64 windows accepted | PASS |
| R-82-07 | Schedule_Validation_DaysMaskAndAllDay | Scheduler | empty days / inferred all-day | PASS |
| R-82-08 | Schedule_Validation_EqualTimesRejectedUnlessAllDay | Scheduler | equal times accepted | PASS |
| R-82-09 | Scheduler_ZeroMeansNoContribution | Integration | 0 treated as unlimited | PASS |
| R-82-10 | Scheduler_UnsetOptionOmitted | Integration | unset option contributed | PASS |
| R-82-11 | Scheduler_EmitsRawBytesNoSuffix | Integration | suffix/string emitted | PASS |
| R-82-12 | Scheduler_MaxConcurrentZeroNoContribution | Integration | j=0 contributed | PASS |
| R-82-13 | Scheduler_Membership_StartInclusiveEndExclusive | Scheduler | end inclusive | PASS |
| R-82-14 | Scheduler_MidnightCrossingWindowActive | Scheduler | start-day mask wrong | PASS |
| R-82-15 | Scheduler_DaysOfWeekRespected | Scheduler | day mask ignored | PASS |
| R-82-16 | Scheduler_AllDayWindowActive | Scheduler | all-day not always active | PASS |
| R-82-17 | Scheduler_Precedence_HighestOrderWinsPerOption | Integration | lower order wins | PASS |
| R-82-18 | Scheduler_Precedence_FallsThroughOnZero | Integration | no fall-through | PASS |
| R-82-19 | Scheduler_NoActiveWindowNoContribution | Integration | inactive contributes | PASS |
| R-82-20 | Scheduler_DisabledWindowExcluded | Scheduler | disabled/master-off contributes | PASS |
| R-82-21 | Scheduler_BindingWindowReportedPerOption | Integration | binding id missing | PASS |
| R-82-22 | Scheduler_OverlapConflictFlagged | Scheduler | overlap not flagged | PASS |
| R-82-23 | Scheduler_Dst_SpringForwardGapSkipped | Scheduler | gap window activates | PASS |
| R-82-24 | Scheduler_Dst_SpringForwardSpanningStaysActive | Scheduler | spanning deactivates | PASS |
| R-82-25 | Scheduler_Dst_FallBackIdempotentSingleEmit | Scheduler | >1 emission in repeated hour | PASS |
| R-82-26 | Scheduler_Dst_InvalidTimeEvaluationTotal | Scheduler | throws on invalid time | PASS |
| R-82-27 | Scheduler_Dst_AmbiguousTimeEvaluationTotal | Scheduler | throws on ambiguous time | PASS |
| R-82-28 | Scheduler_TimeZoneChangeReEvaluates | Scheduler | no re-eval on TZ change | PASS |
| R-82-29 | Scheduler_ClockJumpForwardNoCatchUp | Scheduler | catch-up storm | PASS |
| R-82-30 | Scheduler_ClockJumpBackwardNoDoubleEmit | Scheduler | double emit | PASS |
| R-82-31 | Scheduler_MonotonicTimingUnaffectedByWallJump | Scheduler | wall jump stalls liveness | PASS |
| R-82-32 | Scheduler_PowerResumeReEvaluates | Scheduler | no re-eval on resume | PASS |
| R-82-33 | Scheduler_BoundaryLatencyWithinTickBound | Scheduler | boundary beyond horizon | PASS |
| R-82-34 | Scheduler_TimerAndTickDedupSingleEmit | Scheduler | two emissions on coincidence | PASS |
| R-82-35 | Scheduler_StartMidWindowContributesImmediately | Scheduler | no immediate contribution | PASS |
| R-82-36 | Scheduler_StartAfterWindowNoRetroactiveApply | Scheduler | retroactive apply | PASS |
| R-82-37 | Scheduler_MissedBoundariesNoCatchUpStorm | Scheduler | catch-up storm | PASS |
| R-82-38 | Scheduler_NextBoundaryRecomputedOnInvalidation | Scheduler | stale boundary | PASS |
| R-82-39 | Scheduler_RegistersAsMediumContributor | Integration | not MEDIUM / wrong id | PASS |
| R-82-40 | Scheduler_EmitsChangeOnValueChange | Integration | no emit on change | PASS |
| R-82-41 | Scheduler_NoChangeNoEmit | Integration | emit without change | PASS |
| R-82-42 | Scheduler_ContributionExpiresAtWindowEnd | Integration | expiry missing/wrong | PASS |
| R-82-43 | Scheduler_UnregisterRemovesContribution | Integration | stale residue | PASS |
| R-82-44 | Scheduler_HardUserCeilingStillBinds | Integration | scheduler above HARD | PASS |
| R-82-45 | Scheduler_SoftStillLowersBelowScheduler | Integration | SOFT not lowering | PASS |
| R-82-46 | Scheduler_NoDirectEngineOrGateCalls | Integration | engine/Gate surface exists | PASS |
| R-82-47 | Scheduler_PersistsLastContributionAndBinding | Integration | binding attribution lost | PASS |
| R-82-48 | Scheduler_RestartMatchedNoOp | Integration | re-emit on matched | PASS |
| R-82-49 | Scheduler_RestartMismatchReEmits | Integration | no re-emit on mismatch | PASS |
| R-82-50 | Scheduler_InvalidStoreOnStartInertAndDoctorCase | Integration | throws / no doctor case | PASS |
| R-82-51 | Scheduler_FlagOffInertEngineUnchanged | Integration | not inert when off | PASS |
| R-82-52 | Scheduler_InertWhenResolverFlagOff | Integration | direct path when resolver off | PASS |
| R-82-53 | Scheduler_EmptyStoreInertZeroRpc | Integration | empty store emits | PASS |
| R-82-54 | SchedPanel_ListOrderedAndActiveBadge | Scheduler | order/badges wrong | PASS |
| R-82-55 | SchedPanel_EditorValidationLinterClasses | Scheduler | linter class missing | PASS |
| R-82-56 | SchedPanel_EffectiveClickThroughToC1Popover | Scheduler | slot-scoped help text wrong | PASS |
| R-82-57 | SchedPanel_NextBoundaryAndWhyLine | Scheduler | countdown/why-line missing | PASS |
| R-82-58 | SchedPanel_DstWarningBadge | Scheduler | DST badge missing | PASS |
| R-82-59 | Scheduler_DoctorCasesHaveTestConfidenceAutonomy | Scheduler | case missing fields | PASS |
| R-82-60 | Scheduler_JournalEventsRequiredFields | Scheduler | required field missing | PASS |
| R-82-61 | Scheduler_JournalRedactionZeroHits | Scheduler | secret in journal | PASS |
| R-82-62 | Scheduler_Guards_At01GoldenMapsByteEqual | Scheduler | option-map surface added | PASS |
| R-82-63 | Scheduler_Guards_FactoryMemAndExactHint | Scheduler | hint/mem changed | PASS |
| R-82-64 | Scheduler_NoPayloadDeletionNoTorrentActions | Integration | action verb present | PASS |

Integration set = exactly {09,10,11,12,17,18,19,21,39,40,41,42,43,44,45,46,47,48,49,50,51,52,53,64} (24, frozen).

## 4. §6 DP matrix (26 rows: DP → subject → tier → reason → artifact → timestamp → mode)
Tier totals: 9 UI / 10 REAL-ENGINE / 7 API. Every note in `deskpet/DP-82-xx/observed.md` (tier, reason, timestamp, verdict; DeskPet mode for UI only).

| DP | Subject | Tier | Reason | Artifact |
|---|---|---|---|---|
| 01 | Panel opens; ordered list + badges | UI | affordance exists | deskpet/DP-82-01/panel.png |
| 02 | Create/edit window; validation | UI | affordance exists | DP-82-02/observed.md |
| 03 | Window/master toggle | UI | affordance exists | DP-82-03/observed.md |
| 04 | Active now + why-line | UI | affordance exists | DP-82-01/panel.png |
| 05 | Effective click-through | UI | affordance exists | DP-82-05/effective-caps.png |
| 06 | Next-boundary countdown | UI | affordance exists | DP-82-01/panel.png |
| 07 | DST/invalid badge | UI | badge renderable from crafted window | DP-82-07/observed.md |
| 08 | Overlap conflict badge | UI | affordance exists | DP-82-08/observed.md |
| 09 | Delete window; no payload touched | UI | affordance exists | DP-82-09/observed.md |
| 10 | Window enter → apply → read-back | REAL-ENGINE | aria2 read-back proves cap landed | integration/S2-real-engine.json |
| 11 | Window exit → withdraw → read-back | REAL-ENGINE | withdrawal needs engine | S2 + R-82-43 |
| 12 | Overlap precedence on engine | REAL-ENGINE | composition observed | DP-82-05 + R-82-17/18 |
| 13 | HARD ceiling above scheduler | REAL-ENGINE | cross-class needs engine | R-82-44 |
| 14 | SOFT below scheduler | REAL-ENGINE | cross-class needs engine | R-82-45 |
| 15 | DST spring gap + spanning | API | host clock change invasive | S1-DST-oracle-traces.json + R-82-23/24 |
| 16 | DST fall-back idempotence | API | same as 15 | R-82-25 + S1 |
| 17 | Clock jump + monotonic | API | same as 15 | R-82-29/30/31 + F7 trace |
| 18 | Sleep/resume | API | host cannot suspend | R-82-32 |
| 19 | Restart matched no-op | REAL-ENGINE | no-op by absence of traffic | R-82-48 + S2 |
| 20 | Restart mismatch re-emit | REAL-ENGINE | reconcile needs engine | R-82-49 |
| 21 | Flag off inert | REAL-ENGINE | inertness by unchanged engine | R-82-51 |
| 22 | Empty store inert | REAL-ENGINE | default-install engine-verified | R-82-52/53 |
| 23 | Missed boundaries no catch-up | API | simulated app-closed on injected clock | R-82-36/37 + F7 trace |
| 24 | Soak S2 (real transfers, boundaries) | REAL-ENGINE | CPU/RPC/apply budgets need engine | integration/S2-real-engine.json |
| 25 | Redaction byte scan | API | byte-level, no affordance | integration/redaction-scan.json |
| 26 | Guards AT-01/mem/hint | API | equality assertions | R-82-62/63 + build |

## 5. §7 exchanges (2, with expected_failure_class + decision)
Records: `qwen/schedule.review-01.md`, `-02.md`; transcript `qwen/exchanges-response.txt`. First posting: DEFERRED×2 with F1–F7 (no failure class asserted). Resolution below (§9) addresses all seven; re-posted for CONFIRMED.

## 6. Soaks S1/S2/S3 (raw numbers)
- S1 (35 simulated days, 20 windows, injected clock, real Eastern TZ at two ranges): spring 30d 168 obs == 168 oracle distinct changes; fall 5d 28 == 28; 0 spurious; 0 double emits; 0 RPC. File `integration/S1-S3-soaks.json` + DST/oracle traces `integration/S1-DST-oracle-traces.json`.
- S2 functional — **NOT a soak** (real bundled aria2c, ~0.13 s compressed clock): 14 boundary crossings → 14 applies → read-back matched at every boundary, 0 idle RPC. File `integration/S2-real-engine.json`. Relabelled as a functional real-engine boundary test per Q-82-01 and Q-82-08; it must never be cited as §9 S2 conformance. The conforming ≥6 h soak is `integration/S2-conforming.json` + `S2-conforming-journal-audit.md`.
- S2 conforming (real bundled aria2c + real loopback transfer, ≥6h wall clock, 60s tick, 14 short test windows): **completed 6.019971h**. All budgets pass except an ambiguous journal reading — see `integration/S2-conforming-journal-audit.md`. Measured: 361 ticks; 14 windows / 14 expected boundaries / 14 applies; readback 2,000,000 matched; 0 idle RPC on all 361 ticks; CPU 0.0216% (≤0.10%); WS 13,836,288 → 13,262,848 B (decreased); real transfer + real engine; 0 engine deaths/restarts. Journal: 126 events, 25,529 payload chars, checkpointed `journal.db` 81,920 B → **318.9 KiB/day on the physical-DB basis (over 256 KiB/day)** vs **99.4 KiB/day on the event-payload basis (under)**; the harness's own `journal_bytes = 4096` / 16,329.6 B/day was an uncheckpointed read and is **not** authoritative. Raw harness output `integration/S2-conforming.json` (verdict PASS, computed from the wrong journal number) retained as-is; the honest correction is in the audit note. Three attempts, all harness-side; no scheduler defect asserted:
  - **Attempt 1** (`s2conform-1fccacdf`, 6.02h): REVIEW on journal bytes/day only (604 KB/day vs 256 KiB/day). Root cause: harness called `sched.Publish` on all ticks with a fresh `ExpiresAt=now+30min`, forcing 286 `caps.computed` of 357 journal events. Production `ScheduleEngine.Evaluate()` publishes only on real value change (`if (changed)`). Wall clock, 14/14 applies, CPU 0.0105%, working-set stability, real transfer, 0 idle RPC all PASSed.
  - **Attempt 2** (`s2conform-abb99426`): harness corrected to drive `ScheduleEngine.Evaluate()`; true journal row counts (SQLite) = **122 events** (28 gate.decision, 27 caps.computed, 27 contribution_changed, 14 debounce_hold, 14 settings.global_applied, 11 caps.applied) — the per-tick storm is gone. The apparent 3.1 MB "journal" was SQLite WAL page churn, not event volume (raw WAL string counting overcounts because pages are rewritten across frames). Run crashed at the final `WorkingSet64` read because the engine process had exited; no result JSON was written. Journal measurement was also corrected: measure the checkpointed logical DB size, not an uncheckpointed 4 KiB main file.
  - **Attempt 3 — PRE-FIX 60s-tick profile** (`s2conform-fe79adc5`, 6.019971h): harness hardened — per-tick metric sampling with last-good fallback, restart-safe CPU accumulation, engine auto-restart with `engine_restarts`/`engine_ever_died` recorded, unconditional result write, engine readback captured before disposal. Completed cleanly, 0 engine deaths. All budgets pass except the journal-budget reading, which is ambiguous (physical DB-file 318.9 KiB/day over budget vs event-payload 99.4 KiB/day under) and is referred to the reviewer under GOV-82-01; no silent reinterpretation, no CR raised. See `integration/S2-conforming-journal-audit.md`. **LABEL: PRE-FIX — valid only for the pre-fix 60s-tick profile; its CPU/journal/WS/idle-RPC numbers must not be read as covering the shipped 1s-driver build (R-82-04).**
- S3 (200 store edits/toggles, 1 s spacing inside 5 s window, real C1 debouncer in path): 200 debounce_holds, 1 apply, trailing settle emits the final value exactly once, 0 RPC. Scope: unit-with-C1-debouncer (injectable clock, no engine); real-engine mutation proof is S2. File `integration/S3-debounce-and-offset-trace.json` (Q-82-02; supersedes the earlier debounce-free S3 row).
- Offset boundary trace (Q-82-05): detector samples on a 5 s grid offset 1 s from the 13:00 boundary; worst-case observed detection latency 1 s ≤ 60 s bound (converts "0s ≤ 60s" into a real bound demonstration). File `integration/S3-debounce-and-offset-trace.json`.

## 7. Guards
AT-01 option maps byte-equal (existing TorrentGoldenOptionMapTests, unchanged); factory `follow-torrent=mem` present (BitTorrentDownloader.cs:250, MagnetAddComposer default); exact one-time hint byte-for-byte in TorrentWarningCopyHelper.UnlimitedUploadWhileSeedingWarning. Full 64-hex spec freeze hash quoted in §2 (no baseline pair claimed).

## 8. Redaction
Scope: all 33 .json/.md/.txt/.cs under TASK-0.82 except scan self; patterns cover credential-token-value, magnet infohash links, credentialed tracker announce, live-diagnostic secret markers and numbered-secret markers (see `integration/redaction-scan.json` for the exact pattern list); 0 hits. Archived full output `integration/redaction-scan.json`.

## 9. Exchange findings F1–F7 resolution
- F1 DST both directions: two date ranges (Mar 8 spring, Nov 1 fall) in real Eastern TZ; transition instants + emission counts in S1-DST-oracle-traces.json.
- F2 oracle independence: brute-force wall-clock predicate in the harness, NOT ScheduleEvaluator; spring 168==168, fall 28==28.
- F3 discriminating precedence: p0=5M, p1=1M both active → 5M binding p0 (not min 1M). S1-DST-oracle-traces.json.
- F4 fine trace: 5s steps around 13:00 boundary, first detection latency 0s ≤ 60s bound. S1-DST-oracle-traces.json.
- F5 S3 scope: pure emit-decision harness (no engine), 0 RPC, debounce_holds=0 (window dedup, C1 debounce inherited/pinned 0.81 R-82-04), trailing final value proven.
- F6 S2 real-engine: 14 crossings, 14 applies, 0 quiet RPC, read-backs — S2-real-engine.json.
- F7 no-catch-up: 5 skipped boundaries → 0 emissions after forward jump. S1-DST-oracle-traces.json.

## 10. Counts arithmetic / environment
TRX: Core 1906 = 1842 (0.81 baseline) + 64 (Task082) + 0; Installer 4/4; zero baseline tests missing (fresh TRX diff). Build Release 0 warnings / 0 errors. Disposable profiles: all `Gannet-TestRuns/sched082-*`, `s2real082-*`, plus DP profiles; production untouched; no Git; no fabricated torrent state.

## 11. Residual ledger
RES-82-01 NOTE (inherited C1 backward-clock apply delay; pending owner), RES-82-02 NOTE (torrent-slot-only scope; pending owner), RES-82-03 RECONCILED (conforming 6h run + journal audit filed), RES-82-04 DEFERRED-BY-OWNER (per-task soak deferred to final integrated validation, AD-82-02), GOV-82-01 NOTE (author=classifier; pending owner). Carried: R-81-02/03/04 NOTE, R-81-05 CLOSED, R-77-03 OPEN, R-73-01 / R-76-04/05/06 FORWARD.

## 12. Standing-rules attestation (G1–G12)
G1 no payload deletion (scheduler has no action verbs, R-82-64) ✓; G2 all effects via C1→Gate→F7 (zero direct calls, R-82-46) ✓; G3 no Git ✓; G4 disposable profiles only ✓; G5 no fabricated torrent state (injectable clock + synthetic cap contributors only) ✓; G6 AT-01/mem/hint preserved ✓; G7 DeskPet for UI DPs ✓; G8 redaction zero hits ✓; G9 no self-acceptance ✓; G10 build 0/0, suite green ✓; G11 no second debounce/poll/hold reason/path ✓; G12 frozen IDs, no CR ✓.

## 13. Records
CHANGELOG C1→F19 entry, MASTER-INDEX row 0.82, ROADMAP 0.82, FEATURE-ID-LEGEND PANEL-SCHED allocation — to be updated on classification.

## Handshake
COMPLETE (Qwen reviewer classification; Q-82-11 soak deferred by owner directive AD-82-02) — posted to Qwen; owner acceptance pending. The agent does not self-accept.


## 14. Round-2 closure (Qwen classification-v2, Q-82-06 … Q-82-10)

Qwen closed Q-82-02 and Q-82-04 and all S2 non-journal budgets; the record correction they raised is
accepted: their round-1 Q-82-01 rejected S2 on **duration/non-derivability**, not on any
physical-vs-payload journal figure, and my earlier attribution of "604 KB/day rejection basis" was
wrong. It is struck from this report.

- **Q-82-06 (journal measurement, AD-82-01).** Reviewer adjudicated CR-82-02 APPROVED WITH
  CONDITIONS (threshold unchanged, owner may overrule); filed as dated amendment AD-82-01 appended
  to `docs/specs/TASK-0.82-SPEC.md` (`spec-freeze.txt` records frozen v1 SHA and post-amendment SHA).
  Measured: page_size 4096, freelist_count 0, 20 pages; checkpointed DB start (fresh empty schema)
  28,672 B -> end 81,920 B, delta 53,248 B; 126 events (caps.computed 28, gate.decision 28,
  schedule.contribution_changed 27, caps.applied 14, caps.debounce_hold 14,
  settings.global_applied 14, contributor_registered 1); physical 422.6 B/event, payload 202.6 B/event.
  Raw accelerated physical delta rate **207.3 KiB/day** (does NOT exceed 256); normalized 20-window
  projection (~180 events/day) **74.3 KiB/day**. Full detail in
  `integration/S2-conforming-journal-audit.md`.
- **Q-82-07 (production chain — fixed, not merely logged).** Investigation confirmed the gap was
  real: `EffectiveCapsChanged` had no production subscriber (only `Task081IntegrationTests.cs:127`),
  `CapApplyService` was ctor+test only, and no tick driver existed — an inherited C1 gap (R-81-05),
  not a scheduler defect. Closed properly in `src/Gannet.Shell/SettingsService.cs`: subscription
  `CapsResolver.EffectiveCapsChanged += OnEffectiveCapsChanged`; 1 s driver `TickResolvedCaps`;
  C1 `Debouncer.ShouldEmitAfterStability`; `CapApplyService.Apply` (shared Gate via
  `TorrentActionGatePolicy` + `GlobalApplier`) with change/get delegates bound to
  `SharedAria2Engine.TryGet()` for engine write and read-back. Inert unless `Scheduler.Enabled`,
  so default production behaviour is unchanged; disposal unsubscribes and stops the timer.
  Build 0/0; Core tests 1936/1936 green. R-81-05 logged as the inherited pre-0.82 state; the
  F19-enabled path now satisfies G2.
- **Q-82-08 (DP-24).** `deskpet/DP-82-24/observed.md` re-observed against `s2conform-fe79adc5`
  with tier/reason/artifacts/timestamp; compressed ~0.13 s run explicitly relabelled as a
  functional real-engine boundary test, not a soak (also corrected in the S2 row above).
- **Q-82-09 (redaction rescan).** Re-scanned 45 files / 81,646 bytes under TASK-0.82 after all new
  artifacts; same six patterns; **0 hits**. Updated `integration/redaction-scan.json`.
- **Q-82-10 (offset trace precision).** The 1 s offset case is reworded as "observed at 1 s offset"
  (exact-timer fast path, not a worst-case claim). Added
  `integration/Q82-10-safety-tick-offset-trace.json`: exact timer invalidated, off-grid boundary
  13:01:00, last observation 13:00:47, 60 s safety tick fires at 13:01:47 → detection latency
  **47 s ≤ 60 s**, PASS.

Status: posted to reviewer; owner acceptance pending. No self-acceptance.


## 15. Round-3 closure (Qwen classification-v3, Q-82-11 … Q-82-15)

Qwen closed Q-82-06, Q-82-08, Q-82-09, Q-82-10 and accepted the AD-82-01 arithmetic. They also
recorded their own 0.81 review miss (it never asked for the production composition root and treated
harness-composed read-back as production evidence); TASK-0.81/RESULTS.md is annotated accordingly
and 0.81's owner acceptance stands.

- **Q-82-11 (re-soak on the fixed build) — IN PROGRESS.** The previous conforming run
  `s2conform-fe79adc5` predates the SettingsService resolver driver and cannot be carried forward.
  Harness updated to model the fixed path: 1 s C1 resolver driver (`driver_period_seconds=1`,
  `driver_ticks` counted) plus the 60 s scheduler safety tick (`ticks` counted as actual tick fires,
  not change flags); journal budget measured on the AD-82-01 delta basis (start 28,672 B). Smoke
  verified ticks/driver_ticks accounting. Conforming ≥6 h re-run launched; numbers to be filed on
  completion. §8 no-change rule is confirmed by the harness: a bare `GetEffectiveCaps` on an idle
  driver tick issues 0 change calls and journals nothing. End-to-end bound restated with driver
  granularity: detection ≤ 60 s (safety tick) + debounce 5 s + driver ≤ 1 s + apply.
- **Q-82-12 (gating — fixed).** The earlier gate (`Scheduler.Enabled`) was the wrong invariant.
  Corrected in `src/Gannet.Shell/SettingsService.cs`: `TickResolvedCaps()` and
  `OnEffectiveCapsChanged` are gated by `ResolverFeatureFlags.UseCapResolver` (default true),
  independent of `Scheduler.Enabled`. Scheduler.Enabled gates only the scheduler's contribution;
  UseCapResolver gates the resolver's apply path. Four-cell real-engine matrix in
  `integration/Q82-12-gating-matrix.json` — (S=true,R=true)→1M, (S=false,R=true)→2M [critical cell],
  (S=true,R=false)→3M F9 direct, (S=false,R=false)→3.5M F9 direct — **4/4 PASS** with engine read-back.
  R-81-05 updated CLOSED in the 0.81 record.
- **Q-82-13 (journal breakdown).** The earlier bundle omitted the `schedule.` prefix when listing
  the event kinds; the audit itself was correct. Unfiltered breakdown for `s2conform-fe79adc5`:
  caps.computed 28, gate.decision 28, **schedule.contribution_changed 27**,
  caps.applied 14, caps.debounce_hold 14, settings.global_applied 14,
  caps.contributor_registered 1 = 126. Scheduler journaling IS wired — 27 `schedule.*` events from
  14 crossings. §8's wider list (window_entered/exited, evaluated, recovered) is a vocabulary/schema
  list; only change-bearing events are emitted at info level, consistent with the §9 budget rule
  ("emission on evaluation with no change is not journaled at info level"). The frozen R-82-60 pin
  verifies required fields on `schedule.contribution_changed`; no defect asserted.
- **Q-82-14 (test arithmetic / post-fix gates).** 1936 = 1842 (0.81 baseline) + 64 (frozen Task082
  pins) + 30 (concurrent sessions' Dash/FTP/HLS work: DashManifestTests, GrabberFtpListingTests,
  FtpProxyTests, HlsPlaylistTests, StreamingUrlHelperTests). No 0.82 test was added after the fix;
  zero baseline tests missing. Post-Shell-edit gates re-run: frozen **64/64** pins,
  **73/73** guard-class tests (superset of the 49 AT-01/follow-torrent/hint guards),
  Installer **4/4**, Release build **0 warnings / 0 errors**, full Core **1936/1936**.
- **Q-82-15 (records).** The six redaction patterns are listed explicitly in
  `integration/redaction-scan.json` (which is excluded from its own scan scope, so the documented
  pattern strings are not double-counted as hits): 45 files / 81,646 bytes / **0 hits** on the
  previous artifact set. 0.81 evidence annotated as harness-composed; AD-82-01 dual-SHA entry
  confirmed in `spec-freeze.txt`; R-81-05 status CLOSED consistent with Q-82-12's resolution.

Status: posted to reviewer; owner acceptance pending. No self-acceptance. Q-82-11 re-soak result to be filed on completion.


## 16. Final classification — record directives (Qwen, non-blocking)

Authoritative classification filed at `qwen/final-classification.txt`: **COMPLETE (reviewer
classification) — owner acceptance pending**, with Q-82-11 deferred by owner directive AD-82-02.
The seven record directives are discharged here:

1. **R-82-04 (DEFERRED-BY-OWNER, production-readiness gate).** Exact ledger text: *"Post-fix
   conforming system soak on the 1s-driver build not yet run. CPU, journal delta, working-set and
   idle-RPC budgets unverified on shipped code. Deferred by owner directive 2026-11-20 (AD-82-02)
   to the final integrated validation after feature completion. Not waived."* When eventually run,
   it must cover: ≥6h wall clock on shipped build; real engine + real transfer; 1s driver active;
   ≥12 boundaries → applies == expected with read-back; 0 idle RPC across driver ticks; CPU ≤0.10%;
   journal delta on AD-82-01 physical basis with the §8 no-change-no-journal rule confirmed **per
   driver tick** (21,600 ticks/6h); WS stability; end-to-end bound detection ≤60s + debounce 5s +
   driver ≤1s + apply; DP-24 re-observed against that run.
2. **Pre-fix label.** `s2conform-fe79adc5` is labelled PRE-FIX in RESULTS (S2 row and §15),
   `deskpet/DP-82-24/observed.md`, and `integration/S2-conforming.json` (via the audit note). Its
   numbers are valid only for the pre-fix 60s-tick profile and must never be read as covering the
   1s driver.
3. **+30 attribution.** Verified by filtered runs after the Shell edit: frozen **64/64** pins
   (integration set exactly the frozen 24) and **73/73** guard-class tests, zero baseline loss;
   1936 = 1842 + 64 + 30; Installer 4/4; Release 0/0. The +30 originates entirely from concurrent
   sessions' test additions (DashManifestTests, GrabberFtpListingTests, FtpProxyTests,
   HlsPlaylistTests, StreamingUrlHelperTests and guard-class additions); **no 0.82 test was added
   or removed after the freeze**. An exact 24-guard / 6-other split cannot be reconstructed from
   this session without a baseline TRX/test list (Git operations are prohibited by standing rule),
   so it is recorded as an unverifiable split rather than fabricated. NOTE, non-blocking.
4. **Six redaction patterns (§10.8), explicit:** `passkey=[A-Za-z0-9]{8,}`,
   `rpc-secret=[A-Za-z0-9]{8,}`, `btih:[A-Za-z0-9]{16,}`, `&tr=http`, `LIVE_DIAG_SECRET`,
   `SECRET###`. The byte scan (48 files / 104,043 bytes) reports 3 literal matches, all from this
   documented pattern-list line itself (declared as `declared_self_references` in
   `integration/redaction-scan.json`); **0 real secret hits**.
5. **4-cell matrix + wiring anchors.** Artifact: `integration/Q82-12-gating-matrix.json` — read-backs
   (S=true,R=true)→1,000,000; (S=false,R=true)→2,000,000 [critical]; (S=true,R=false)→3,000,000;
   (S=false,R=false)→3,500,000; 4/4 PASS with real engine. Production anchors as shipped in
   `src/Gannet.Shell/SettingsService.cs`: `CapsResolver.EffectiveCapsChanged += OnEffectiveCapsChanged`;
   1s `System.Threading.Timer` → `TickResolvedCaps`; `Debouncer.ShouldEmitAfterStability` (C1 5s);
   `CapApplyService.Apply` (shared Gate → `GlobalApplier`) with `ChangeResolvedGlobal` /
   `GetResolvedGlobal` bound to `SharedAria2Engine.TryGet()`; gate = `ResolverFeatureFlags.UseCapResolver`,
   independent of `Scheduler.Enabled`; `Dispose` unsubscribes and stops the timer.
6. **R-82-03 reconciled.** The original duration deviation was cured by the 6.019971h conforming
   run and the journal measurement by AD-82-01; the residual obligation now lives solely in
   R-82-04. Not both open.
7. **Event-kind inventory vs §8.** Emitted: `schedule.contribution_changed` (27 in pre-fix run),
   `schedule.dst_skipped`, `schedule.clock_jump`, `schedule.tz_changed`, `schedule.power_resume`,
   `schedule.flag_changed`, `schedule.invalid_store`. §8's full vocabulary also lists
   `schedule.evaluated`, `schedule.window_entered`, `schedule.window_exited`, `schedule.recovered`;
   these are not emitted at info level. Mapping: window_entered/exited are folded into the single
   change-bearing `schedule.contribution_changed` event (which carries `window_id`, `binding_window`,
   reason, tz, clock_source), and no-change evaluations are deliberately not journaled at info
   level per §8/§9's explicit rule. R-82-60 green; journaling proven wired. Observation only.

Note: the premature post-fix re-soak that had been launched before the owner directive was stopped
(process exited, no result written); S2-conforming.json is left at its last smoke-state content and
must not be treated as the deferred final soak. The final soak is scheduled at final integrated
validation per AD-82-02.

Status: COMPLETE (Qwen reviewer classification) — posted to owner; acceptance pending. The agent does not self-accept.
