# TASK 0.82 — F19 Smart Scheduler (Foundation Slice)

**Spec ID:** TASK-0.82-SPEC · **Version:** 1.0 (freeze on capture) · **Author:** Qwen · **Date:** 2026-11-20
**Feature anchor:** F19 = Smart Scheduler, **namespace A** (readiness/reviewer) per `docs/engineering/FEATURE-ID-LEGEND.md`. All F-references in this document are namespace A unless explicitly marked B.
**Depends on:** 0.81 C1 Effective Caps Resolver (OWNER-ACCEPTED), 0.78 F7 Live Settings, 0.79 F9 Configuration Profiles, 0.70–0.77 runtime/queue/linter/doctor/Observer.
**Platform scope (upstream R5):** Gannet targets **Windows**. macOS/Linux out of scope for v1. This task uses Windows local time-zone semantics (`TimeZoneInfo`), Windows power/session notifications, and Windows path rules. No cross-platform abstraction is introduced.

---

## §0 — Freeze, binding, governance (MANDATORY FIRST STEP)

### §0.1 Freeze
On capture, record the SHA256 (full 64 hex) of this file in `docs/evidence/TASK-0.82/spec-freeze.txt` together with char count. The §5 requirement IDs are **frozen**. Implementation and classification are against these IDs only. Any needed deviation is a **CR-82-xx change request raised before code**, adjudicated by the reviewer, and appended to the spec as a dated amendment — never a silent reinterpretation.

### §0.2 Contract binding pass (deliverable `§0` of RESULTS.md)
Before writing feature code, produce a binding table: **contract → on-disk anchor (file + line/section) → confirmed shape**. Required rows:

| # | Contract to bind | Anchor required |
|---|---|---|
| B1 | `ICapContributorProvider`, `ContributionChanged`, contributor registration/unregistration, `ExpiresAt` | 0.81 `Core/Caps/*` |
| B2 | `ContributorPriorityClass.MEDIUM` and `ContributionSemantics` (MEDIUM 0 = no contribution) | 0.81 |
| B3 | `CapResolver.GetEffectiveCaps(now)` signature + expiry filter | 0.81 |
| B4 | `Debouncer` (per-option 5s trailing, reset-on-change, injectable clock) — **reuse, do not duplicate** | 0.81 §2.6 |
| B5 | `CapApplyService.Apply(option, value)` → Gate → `GlobalApplier` + read-back; `cause=resolver` taxonomy | 0.81 / F7 |
| B6 | `CapReconciler` restart policy (R-81-02) and `CapResolverStore.last_applied` | 0.81 §2.8 |
| B7 | `ResolverFeatureFlags.UseCapResolver` (runtime-switchable, default true) | 0.81 |
| B8 | `TorrentObserverContract` — **settled transport and polling cadence (OQ3)** and **engine lifecycle (OQ7)** | R3 evidence |
| B9 | `TorrentHoldReason` 14 values (incl. `Scan=9`, `GateCooldown=13`, `Parked`, `NeedsAttention`) | R1 evidence |
| B10 | `TorrentLaneManager` semantics | R1 evidence |
| B11 | `TorrentBuildOrder.Phases` — which phase F19 occupies and its satisfied dependencies | R2, `SPEC-25-P0-FOUNDATION.md` Part 4 |
| B12 | OQ 1/2/4 answers as they bound engine process count / HTTP sharing | R3, Part 5/6 |
| B13 | Atomic versioned store helper + redaction patterns reused from F7/F9 | 0.78 / 0.79 |
| B14 | Journal emit API, event naming convention, retention | runtime |
| B15 | Gate API surface (for the **negative** assertion in R-82-46) | 0.7x |
| B16 | Free namespace-B panel slot → allocate `PANEL-SCHED` ID | `FEATURE-ID-LEGEND.md` |
| B17 | 0.81 deadline-mode deferral clause (verbatim quote) | 0.81 spec |
| B18 | Test harness: Core assembly, pin conventions, TRX baseline **1842 Core + 4 Installer** | 0.81 |

**Conflict rule:** if any on-disk shape contradicts this spec, **STOP**, raise CR-82-xx with the anchor and the contradiction, and await adjudication. Do not invent a parallel registration path, a second debounce, a second polling loop, or new hold reasons.

### §0.3 Governance (GOV-82-01)
Author and classifier are the same agent for this task. Controls: frozen IDs (§0.1); binding pass before code (§0.2); classification only against frozen requirements with per-DP evidence tiers; all CRs public in the evidence dir; owner may commission an independent cross-review (Z.ai or DeepSeek) of this spec or of the implementation. GOV-82-01 is recorded in the residual ledger as **NOTE (process, pending owner)**, not as a defect.

---

## §1 — Scope

### §1.1 Ships-first-as slice
**Time-window global caps, delivered exclusively as a C1 MEDIUM contribution.**

The Smart Scheduler lets the user define ordered schedule windows in local wall-clock time. Each window carries optional values for the three live global levers aria2 actually exposes:

- `max-overall-download-limit` (bytes/s)
- `max-overall-upload-limit` (bytes/s)
- `max-concurrent-downloads` (`-j`, integer)

At any instant the scheduler computes its **window contribution** from the active windows and publishes it to C1 as a single MEDIUM contributor. C1 composes it with user HARD ceilings, profile MEDIUM values and SOFT lowerings, debounces, routes through the Gate, and applies via F7 `GlobalApplier` with read-back. **The scheduler never touches the engine.**

"Smart" in this slice means precisely: deterministic precedence across overlapping windows, midnight-crossing and all-day windows, DST-correct and clock-jump-correct evaluation, exact-boundary timer plus a bounded safety tick, idempotent re-evaluation on resume/time-zone/clock change, and no catch-up storms. It does **not** mean predictive, activity-aware, or deadline-driven behaviour.

### §1.2 In scope
1. Schedule model, ordered windows, validation, versioned atomic store.
2. Membership evaluation (local wall clock, days-of-week, midnight crossing, all-day).
3. Per-option precedence resolution with fall-through and binding-window attribution.
4. DST spring-forward/fall-back correctness; invalid/ambiguous local times handled totally.
5. Clock jump, time-zone change, sleep/resume re-evaluation; monotonic interval timing.
6. Exact-boundary timer + 60s safety tick, deduplicated through one idempotent path.
7. No catch-up / no retroactive applies for windows missed while Gannet was closed.
8. C1 MEDIUM contributor registration, change-only emission, `ExpiresAt` alignment, clean unregistration.
9. Persistence of last contribution + binding attribution; restart reconcile via C1 (no scheduler-owned engine writes).
10. Feature flag with true inertness, including inertness when `UseCapResolver=false`.
11. `PANEL-SCHED` UI: ordered list, editor, active/binding/why line, next-boundary countdown, conflict and DST badges, click-through to the C1 Effective Caps popover.
12. Doctor cases, linter classes, journal events, redaction.
13. Full evidence: 64 pins, 26 DPs, 2 §7 exchanges, 3 soaks, guards, TRX arithmetic.

### §1.3 Non-goals (explicit, with reasons)
| # | Non-goal | Reason |
|---|---|---|
| N1 | **ETA / deadline mode** ("finish by 07:00") | Deferred to v2 upstream and by the 0.81 spec (quote required at B17). Needs rate prediction and swarm variance handling. |
| N2 | Rules-engine (F18) integration / rules canvas | Canvas deferred v2; F18 unbuilt. |
| N3 | **Scheduled profile switching** | F9 hysteresis (300s dwell / 120s delta) composes badly with window boundaries; needs its own task and its own flap analysis. Windows carry cap values only. |
| N4 | Torrent-level pause/resume/start/stop by schedule | Those are Gate-owned action verbs (F18/F21 territory). Scheduler takes **zero** torrent actions in v1. |
| N5 | Per-lane or per-torrent scheduled limits | aria2 exposes no per-lane global lever; would require Gannet-side enforcement. Lane-agnostic in v1 (B10). |
| N6 | Activity/idle-aware or bandwidth-probing adaptation | Requires Observer contract work beyond this slice. |
| N7 | Per-window time zones, calendar/holiday/solar schedules | Local wall clock only. |
| N8 | Fixing **R-81-03** for other contributors | Owner-accepted limitation. The scheduler guarantees liveness **for its own** contribution only. |
| N9 | New aria2 polling loops | Must reuse the settled Observer (B8). Scheduler issues **zero** RPC. |
| N10 | Changes to AT-01 golden maps, factory `follow-torrent=mem`, the one-time seeding hint | Standing invariants. |
| N11 | New `TorrentHoldReason` values | Scheduler holds nothing (B9). Need one → CR. |

### §1.4 Measurement discipline (upstream strength, preserved)
UI must never present a Gannet-computed value as an aria2 fact. `PANEL-SCHED` shows **resolver-composed** values labelled as such (via the C1 popover click-through); any **engine-actual** value shown anywhere must come from `getGlobalOption` read-back and be labelled as read-back. Schedule state ("Active now", "next boundary") is Gannet state and labelled as schedule state.

---

## §2 — Model and semantics

### §2.1 Window
```
ScheduleWindow {
  Id            : stable string (unique, immutable)
  Name          : user text (redaction-scanned)
  Enabled       : bool
  StartLocal    : HH:mm (local wall clock)
  EndLocal      : HH:mm (local wall clock)
  AllDay        : bool  // explicit; not inferred from equal times
  Days          : non-empty subset of Mon..Sun
  DownloadLimit : long bytes/s   // 0 = no contribution
  UploadLimit   : long bytes/s   // 0 = no contribution
  MaxConcurrent : int            // 0 = no contribution
}
Schedule { Version:int, MasterEnabled:bool, Windows: ordered list (index 0 = highest precedence) }
```
Bounds: max **64** windows. Name ≤ 120 chars. Limits within existing linter bounds (B13). `MaxConcurrent` ≥ 0.

### §2.2 Membership
A window is **active** at local time `t` iff `Enabled` ∧ `MasterEnabled` ∧ `t.DayOfWeek ∈ Days` ∧ time-membership, where time-membership is:
- `AllDay` → true;
- `StartLocal < EndLocal` → `Start ≤ t.time < End`;
- `StartLocal > EndLocal` (midnight crossing) → `t.time ≥ Start ∨ t.time < End`, with the **day mask applied to the window's start day** (a Mon 23:00–07:00 window is active Mon 23:00–24:00 and Tue 00:00–07:00);
- `Start == End` ∧ ¬`AllDay` → invalid (rejected at validation).

Membership is evaluated as a **predicate over instants**, never as accumulated elapsed duration. This is what makes DST fall-back safe by construction (§2.4).

### §2.3 Precedence and contribution
Per option, walk active windows in list order (index 0 first):
1. First window whose value for that option is **non-zero** wins → that value is the scheduler's contribution for that option, and that window is the **binding window** for that option.
2. Zero/unset → **fall through** to the next active window.
3. No active window supplies a non-zero value → **no contribution** for that option (MEDIUM 0 semantics, B2).

This is **ordered precedence with fall-through**, explicitly **not** most-restrictive-wins. Rationale: predictability and explainability; C1 already performs min-of-constraints across contributors, so a most-restrictive rule inside the scheduler would double-apply that philosophy and hide user intent.

`>1` active window → **conflict badge** (informational, not an error). Binding window id is reported per option for the why-line and journal.

### §2.4 Time correctness rules
- **Spring forward:** a window entirely inside the skipped gap is never active that day → journal `schedule.dst_skipped` + UI warning badge. A window spanning the gap remains continuously active (predicate membership).
- **Fall back:** the repeated hour yields the same predicate result and therefore the same contribution → value-equality dedup produces **exactly one** emission, no re-fire, no double apply.
- **Invalid / ambiguous local times:** evaluation must be **total** (never throw). Use `TimeZoneInfo.IsInvalidTime` / `IsAmbiguousTime` for detection and journaling; membership remains the wall-clock predicate. No special-case shifting of window times.
- **Time-zone change:** re-evaluate immediately; emit iff contribution changed.
- **Clock jump (NTP/manual):** re-evaluate immediately. Forward jump → **no catch-up** of skipped boundaries. Backward jump → no double emission (dedup).
- **Monotonic vs wall clock:** wall clock (injected) for membership; **monotonic** for tick/timer interval accounting, so a backward wall-clock jump cannot stall liveness for hours.
- **Sleep/resume:** subscribe to Windows power/session events; force re-evaluation on resume.
- **Missed windows:** no retroactive applies. Starting mid-window contributes immediately (correct current state, not catch-up). Starting after a window contributes nothing.

### §2.5 Liveness
- **Primary:** exact next-boundary timer, computed from the next instant at which the contribution *could* change (window start/end across all enabled windows, day rollover, DST transition). Recomputed on store edit, master/window toggle, TZ change, clock jump, resume.
- **Safety net:** periodic tick, default **60s**.
- Both funnel into **one idempotent `Evaluate(now)`**. Emission only on value change. Timer-and-tick coincidence must produce **one** emission, not two.
- **Bound:** boundary detection latency ≤ tick period (60s) worst case; end-to-end apply latency ≤ tick + C1 debounce (5s) + apply time. The exact timer normally makes this ≈ debounce + apply.
- The scheduler's own contribution carries `ExpiresAt = active window end` (belt-and-braces exclusion at resolve time), **and** the tick guarantees emission at boundaries (liveness). Both are required; neither alone is sufficient given R-81-03.

### §2.6 Honest limits (upstream "Limit:" discipline)
1. Boundary precision is bounded by the tick when the exact timer is invalidated by a clock event; it is not guaranteed to the second.
2. Windows in a DST gap silently do not fire on that date (journal + badge, never a silent shift).
3. No per-lane/per-torrent scheduled limits — aria2 has no lever (N5).
4. No deadline/ETA guarantee (N1).
5. Schedules run only while Gannet runs, per the settled OQ7 answer (B8). If the settlement keeps aria2 alive after Gannet closes, **the last applied caps persist** and no schedule transitions occur until Gannet restarts; this must be stated in the UI help text.
6. No catch-up: a window missed while closed has no effect.
7. The scheduler does not repair R-81-03 for other contributors.

---

## §3 — C1 MEDIUM contributor registration contract

1. Register **one** contributor via the existing `ICapContributorProvider` (B1), priority class **MEDIUM** (B2), stable contributor id `scheduler.f19`.
2. Contribute **raw bytes** and integer `-j`; **no unit strings**, no normalization path (0.81 Q-81-01 three-path separation is preserved: the scheduler is a raw-byte contributor).
3. `0` means **no contribution** for MEDIUM — never "unlimited". Omit options with no contribution.
4. Raise `ContributionChanged` **only** when the computed contribution (value set or binding attribution affecting values) changes. No change → no emission.
5. Set `ExpiresAt` to the active window's end for each contributed option; clear/extend on re-evaluation.
6. Unregister cleanly on master-disable, flag-off, and disposal; unregistration must remove the contribution (no stale residue).
7. **Zero** direct calls to `GlobalApplier`, `CapApplyService`, Gate, or any RPC from scheduler code. All engine effect is C1's. Apply cause remains **`resolver`**; scheduler attribution is carried by journal + binding display, **not** by a new cause value.
8. Latency-style rules are untouched: the scheduler contributes `-j` like any MEDIUM contributor; the 0.81 latency-ignore rule for `-j` is unchanged.
9. When `UseCapResolver=false`, the scheduler is **inert** — it must not discover a direct path to the engine.
10. Deadline mode is **not** registered, not stubbed with a live path, and not exposed in UI beyond a disabled "deferred" note if shown at all (B17).

---

## §4 — Gates and invariants (hard, non-negotiable)

| ID | Invariant |
|---|---|
| G1 | **No payload files are ever deleted** by any scheduler path. Scheduler takes no torrent actions at all. |
| G2 | All cap effects route C1 → debounce → **Gate** → F7 `GlobalApplier` + read-back. Scheduler issues **0 RPC**, **0** direct Gate/GlobalApplier calls. |
| G3 | **No Git operations.** |
| G4 | **Production profile untouched.** All manual/UI/engine tests use disposable `--test-mode --test-profile` profiles only; list every profile path used. |
| G5 | **No fixture seeding, no fake torrent state.** Injectable clock and synthetic *cap contributors* are legitimate; fabricated torrent/swarm state is not. Real-engine DPs use real transfers. |
| G6 | **AT-01 golden option maps byte-identical**; factory `follow-torrent=mem`; exact one-time hint preserved verbatim: `Unlimited upload can slow your downloads. Consider capping it at about 70-80% of your line speed.` |
| G7 | **DeskPet for every manual/UI test**, foreground or background per owner; per-DP tier + reason recorded. |
| G8 | Redaction: no passkeys, RPC secrets, magnet URIs or tracker tokens in any evidence artifact, journal line, export or UI string. |
| G9 | **No self-acceptance language.** Status is reviewer-pending until classified; the agent never writes "accepted" on its own authority. |
| G10 | Build `-c Release`: **0 warnings / 0 errors**. Full suite green. No baseline test may disappear (TRX diff required). |
| G11 | No second debounce, no second polling loop, no new hold reasons, no parallel contributor registration path. |
| G12 | Frozen §5 IDs; deviations only via CR-82-xx adjudicated before code. |

---

## §5 — Requirement list (FROZEN IDs, one pin each, 64 new pins)

Files: `Task082SchedulerTests.cs` (**40** pins) and `Task082IntegrationTests.cs` (**24** pins), both inside the Core assembly. Integration set = R-09,10,11,12,17,18,19,21,39,40,41,42,43,44,45,46,47,48,49,50,51,52,53,64. Every pin must be **failing-capable**: state in the manifest what break makes it fail.

### 5.1 Model & store
| ID | SHALL | Pin |
|---|---|---|
| R-82-01 | Round-trip all window fields incl. order, days, all-day, three caps | `Schedule_Model_RoundTripsAllFields` |
| R-82-02 | Persist via versioned atomic write (no partial file on failure) | `ScheduleStore_AtomicWriteVersioned` |
| R-82-03 | Reject corrupt store without throwing; journal + Doctor case | `ScheduleStore_CorruptJsonRejectedNoThrow` |
| R-82-04 | Missing store → empty schedule, fully inert | `ScheduleStore_MissingFileEmptyInert` |
| R-82-05 | Reject duplicate window ids | `ScheduleStore_DuplicateWindowIdsRejected` |
| R-82-06 | Enforce max 64 windows | `ScheduleStore_MaxWindowCountEnforced` |
| R-82-07 | Days mask non-empty; all-day only via explicit flag | `Schedule_Validation_DaysMaskAndAllDay` |
| R-82-08 | Reject `Start==End` unless `AllDay` | `Schedule_Validation_EqualTimesRejectedUnlessAllDay` |

### 5.2 Value semantics
| ID | SHALL | Pin |
|---|---|---|
| R-82-09 | Treat 0 as no contribution (MEDIUM), never unlimited | `Scheduler_ZeroMeansNoContribution` |
| R-82-10 | Omit options with no contribution from the contribution set | `Scheduler_UnsetOptionOmitted` |
| R-82-11 | Emit raw bytes / integer only, no suffix strings | `Scheduler_EmitsRawBytesNoSuffix` |
| R-82-12 | Treat `-j` 0 as no contribution; ≥1 otherwise | `Scheduler_MaxConcurrentZeroNoContribution` |

### 5.3 Membership & precedence
| ID | SHALL | Pin |
|---|---|---|
| R-82-13 | Use start-inclusive / end-exclusive membership | `Scheduler_Membership_StartInclusiveEndExclusive` |
| R-82-14 | Handle midnight crossing with start-day mask | `Scheduler_MidnightCrossingWindowActive` |
| R-82-15 | Respect days-of-week mask | `Scheduler_DaysOfWeekRespected` |
| R-82-16 | Treat all-day windows as always active on masked days | `Scheduler_AllDayWindowActive` |
| R-82-17 | Resolve per option by highest-precedence active window | `Scheduler_Precedence_HighestOrderWinsPerOption` |
| R-82-18 | Fall through to next active window on zero/unset | `Scheduler_Precedence_FallsThroughOnZero` |
| R-82-19 | Contribute nothing when no window is active | `Scheduler_NoActiveWindowNoContribution` |
| R-82-20 | Exclude disabled windows and master-disabled schedule | `Scheduler_DisabledWindowExcluded` |
| R-82-21 | Report binding window id per option | `Scheduler_BindingWindowReportedPerOption` |
| R-82-22 | Surface overlap conflict when >1 window active | `Scheduler_OverlapConflictFlagged` |

### 5.4 Time correctness
| ID | SHALL | Pin |
|---|---|---|
| R-82-23 | Never activate a window wholly inside a spring-forward gap; journal skip | `Scheduler_Dst_SpringForwardGapSkipped` |
| R-82-24 | Keep a gap-spanning window continuously active | `Scheduler_Dst_SpringForwardSpanningStaysActive` |
| R-82-25 | Produce exactly one emission across a fall-back repeated hour | `Scheduler_Dst_FallBackIdempotentSingleEmit` |
| R-82-26 | Evaluate invalid local times totally (no throw) | `Scheduler_Dst_InvalidTimeEvaluationTotal` |
| R-82-27 | Evaluate ambiguous local times totally (no throw) | `Scheduler_Dst_AmbiguousTimeEvaluationTotal` |
| R-82-28 | Re-evaluate and emit-on-change on time-zone change | `Scheduler_TimeZoneChangeReEvaluates` |
| R-82-29 | Re-evaluate on forward clock jump with no catch-up | `Scheduler_ClockJumpForwardNoCatchUp` |
| R-82-30 | Re-evaluate on backward clock jump with no double emission | `Scheduler_ClockJumpBackwardNoDoubleEmit` |
| R-82-31 | Keep interval timing monotonic across wall-clock jumps | `Scheduler_MonotonicTimingUnaffectedByWallJump` |
| R-82-32 | Re-evaluate on power/session resume | `Scheduler_PowerResumeReEvaluates` |
| R-82-33 | Detect boundaries within the tick bound | `Scheduler_BoundaryLatencyWithinTickBound` |
| R-82-34 | Deduplicate coincident timer+tick into one emission | `Scheduler_TimerAndTickDedupSingleEmit` |

### 5.5 Liveness / no catch-up
| ID | SHALL | Pin |
|---|---|---|
| R-82-35 | Contribute immediately when starting mid-window | `Scheduler_StartMidWindowContributesImmediately` |
| R-82-36 | Never apply retroactively when starting after a window | `Scheduler_StartAfterWindowNoRetroactiveApply` |
| R-82-37 | Produce no catch-up storm for boundaries missed while closed | `Scheduler_MissedBoundariesNoCatchUpStorm` |
| R-82-38 | Recompute next boundary on store/toggle/TZ/clock/resume invalidation | `Scheduler_NextBoundaryRecomputedOnInvalidation` |

### 5.6 C1 contributor contract
| ID | SHALL | Pin |
|---|---|---|
| R-82-39 | Register once as MEDIUM via the existing provider interface | `Scheduler_RegistersAsMediumContributor` |
| R-82-40 | Raise `ContributionChanged` on value change | `Scheduler_EmitsChangeOnValueChange` |
| R-82-41 | Raise nothing when the computed contribution is unchanged | `Scheduler_NoChangeNoEmit` |
| R-82-42 | Set `ExpiresAt` to the active window end per option | `Scheduler_ContributionExpiresAtWindowEnd` |
| R-82-43 | Remove contribution on unregister/disable | `Scheduler_UnregisterRemovesContribution` |
| R-82-44 | Remain bound below a user HARD ceiling (real composition) | `Scheduler_HardUserCeilingStillBinds` |
| R-82-45 | Remain lowerable by SOFT contributors (real composition) | `Scheduler_SoftStillLowersBelowScheduler` |
| R-82-46 | Make zero direct Gate / GlobalApplier / RPC calls | `Scheduler_NoDirectEngineOrGateCalls` |

### 5.7 Persistence & recovery
| ID | SHALL | Pin |
|---|---|---|
| R-82-47 | Persist last contribution + binding attribution | `Scheduler_PersistsLastContributionAndBinding` |
| R-82-48 | Restart mid-window with matched state → no-op, 0 RPC | `Scheduler_RestartMatchedNoOp` |
| R-82-49 | Restart mid-window with mismatch → re-emit, C1 applies | `Scheduler_RestartMismatchReEmits` |
| R-82-50 | Invalid store on start → inert + Doctor case + journal | `Scheduler_InvalidStoreOnStartInertAndDoctorCase` |

### 5.8 Flags & inertness
| ID | SHALL | Pin |
|---|---|---|
| R-82-51 | Flag off → unregistered, engine unchanged | `Scheduler_FlagOffInertEngineUnchanged` |
| R-82-52 | `UseCapResolver=false` → scheduler inert, no direct path | `Scheduler_InertWhenResolverFlagOff` |
| R-82-53 | Empty store → inert, 0 RPC | `Scheduler_EmptyStoreInertZeroRpc` |

### 5.9 UI (view-model pins; affordances observed via DeskPet)
| ID | SHALL | Pin |
|---|---|---|
| R-82-54 | Render ordered list with active/binding badges | `SchedPanel_ListOrderedAndActiveBadge` |
| R-82-55 | Surface editor validation with linter classes | `SchedPanel_EditorValidationLinterClasses` |
| R-82-56 | Click through to the C1 popover; no duplicate resolver, labels per §1.4 | `SchedPanel_EffectiveClickThroughToC1Popover` |
| R-82-57 | Show next-boundary countdown and per-option why-line | `SchedPanel_NextBoundaryAndWhyLine` |
| R-82-58 | Show DST/invalid-time warning badge | `SchedPanel_DstWarningBadge` |

### 5.10 Doctor / journal / redaction / guards
| ID | SHALL | Pin |
|---|---|---|
| R-82-59 | Doctor cases each name test, confidence basis, autonomy default | `Scheduler_DoctorCasesHaveTestConfidenceAutonomy` |
| R-82-60 | Emit journal events with required fields (§8) | `Scheduler_JournalEventsRequiredFields` |
| R-82-61 | Redact names/paths; zero secret hits in journal | `Scheduler_JournalRedactionZeroHits` |
| R-82-62 | Leave AT-01 golden maps byte-equal | `Scheduler_Guards_At01GoldenMapsByteEqual` |
| R-82-63 | Preserve factory `follow-torrent=mem` and the exact hint | `Scheduler_Guards_FactoryMemAndExactHint` |
| R-82-64 | Take no torrent actions and delete no payload files | `Scheduler_NoPayloadDeletionNoTorrentActions` |

---

## §6 — DeskPet DP matrix (26 DPs, per-DP tier + reason)

Tier rule: **UI** where an affordance exists (DeskPet, foreground or background per owner, screenshot + verbatim text + verdict in `deskpet/DP-82-xx/observed.md`). **API** or **REAL-ENGINE** otherwise, **with a specific per-DP reason**. No blanket "all UI" claims. "SYNTHETIC" is a contributor source, never a tier.

| DP | Subject | Tier | Reason |
|---|---|---|---|
| 01 | Panel opens; ordered list + badges | UI | Affordance exists |
| 02 | Create/edit window; validation messages | UI | Affordance exists |
| 03 | Window enable/disable + master toggle | UI | Affordance exists |
| 04 | "Active now" + per-option why-line | UI | Affordance exists |
| 05 | Effective click-through to C1 popover; labels | UI | Affordance exists |
| 06 | Next-boundary countdown | UI | Affordance exists |
| 07 | DST/invalid-time warning badge | UI | Badge renderable from a crafted window in a disposable profile; no host clock change needed |
| 08 | Overlap conflict badge | UI | Affordance exists |
| 09 | Delete window; confirm dialog; no payload touched | UI | Affordance exists |
| 10 | Window enter → C1 apply → engine read-back | REAL-ENGINE | Only aria2 read-back proves the cap landed |
| 11 | Window exit → contribution withdrawn → effective reverts → read-back | REAL-ENGINE | Withdrawal semantics provable only against engine |
| 12 | Overlap precedence on engine | REAL-ENGINE | Composition result must be observed, not computed |
| 13 | User HARD ceiling above scheduler window | REAL-ENGINE | Cross-class composition needs engine proof |
| 14 | SOFT below scheduler window | REAL-ENGINE | Cross-class composition needs engine proof |
| 15 | DST spring-forward gap + spanning window | API | Changing host clock/TZ is invasive and would breach production/host discipline; injected clock + `TimeZoneInfo` is the honest tier |
| 16 | DST fall-back idempotence (single emission) | API | Same reason as DP-15 |
| 17 | Clock jump forward/back + monotonic timing | API | Same reason as DP-15 |
| 18 | Sleep/resume re-evaluation | API | Host cannot be suspended for a test; power event is injected |
| 19 | Restart mid-window, matched → no-op, 0 RPC | REAL-ENGINE | No-op must be proven by absence of engine traffic |
| 20 | Restart mid-window, mismatch → re-emit + read-back | REAL-ENGINE | Reconcile path needs engine proof |
| 21 | Flag off → inert, engine unchanged | REAL-ENGINE | Inertness proven by unchanged engine options |
| 22 | Empty store → inert, 0 RPC | REAL-ENGINE | Default-install behaviour must be engine-verified |
| 23 | Missed boundaries → no catch-up storm | API | Requires simulating app-closed intervals on injected clock |
| 24 | Soak S2 (real transfers, real boundaries) | REAL-ENGINE | CPU/RPC/apply budgets require a live engine |
| 25 | Journal/export redaction byte scan | API | Byte-level scan, no affordance |
| 26 | Guards: AT-01 / factory mem / exact hint rerun | API | Byte-equality and string-equality assertions |

Counts: **9 UI, 10 REAL-ENGINE, 7 API = 26.** Every DP note carries: tier, reason, timestamp, DeskPet mode (UI only), artifact paths, verdict. DP notes for corrected text must post-date the edit.

---

## §7 — Exchanges (2 required, pre-run and post-run)

Format per 0.81: claim, `manual_check`, decision, `expected_failure_class`, transcript, journal.

1. **Pre-run — semantics.** Claim: *DST fall-back produces exactly one emission because membership is an instant predicate and emission is value-deduplicated; and precedence is ordered fall-through, not most-restrictive.* `expected_failure_class`: `dst_fallback_double_emit` (secondary: `precedence_fallthrough_vs_min`). `manual_check`: R-82-25/17/18 pins + injected-clock trace.
2. **Post-run — liveness.** Claim: *coincident exact-timer and safety-tick yield one emission, and boundary detection stays within the 60s bound; no catch-up on forward jump.* `expected_failure_class`: `timer_tick_double_emit` (secondary: `catchup_storm`). `manual_check`: soak S1/S3 traces + DP-24.

---

## §8 — Journal, Doctor, linter

**Journal events** (fields: `ts`, `event`, `window_id`, `option`, `old`, `new`, `binding_window`, `reason`, `tz`, `clock_source`):
`schedule.evaluated`, `schedule.window_entered`, `schedule.window_exited`, `schedule.contribution_changed`, `schedule.dst_skipped`, `schedule.clock_jump`, `schedule.tz_changed`, `schedule.power_resume`, `schedule.recovered`, `schedule.invalid_store`, `schedule.flag_changed`.
Emission on evaluation with no change is **not** journaled at info level (budget, §9).

**Doctor cases** (each: test, confidence basis, autonomy default — never auto-fix payload):
invalid/corrupt store; window that can never fire (DST gap every occurrence); master disabled while user expects caps; scheduler inert because `UseCapResolver=false`; clock/TZ changed since last evaluation; store version newer than supported.

**Linter classes:** reuse F9/F7 classes (B13). New validation messages map to existing classes; a new class requires CR.

---

## §9 — Soak, budgets, tuning

**S1 — accelerated time soak (API).** ≥30 simulated days, 20 windows, ≥2 DST transitions (both directions), injected clock. Assert: emissions == distinct contribution changes exactly; 0 spurious emissions; 0 RPC (no engine); 0 double emits at timer/tick coincidence; measure CPU and journal bytes.

**S2 — real-engine soak.** ≥6h wall clock, disposable profile, real transfers, ≥12 real boundary crossings (short windows permitted in test profiles). Assert: applies == expected boundary changes; **0 RPC while no boundary crossed**; CPU ≤ **0.10%** at 60s tick; working set stable; journal growth ≤ **256 KiB/day** at 20 windows. Report measured numbers, not adjectives.

**S3 — flap soak.** 200 rapid store edits/toggles. Assert: C1 debounce holds (report `debounce_holds`), ≤1 apply per settled value, no RPC storm, no lost final value (trailing settle proven).

**Tuning table (feeds upstream R7):**

| Parameter | Default | Feature | Tune on what |
|---|---|---|---|
| Safety tick period | 60 s | F19 | boundary latency vs CPU |
| Exact-boundary timer | enabled | F19 | precision needs |
| C1 debounce | 5 s (inherited, **not duplicated**) | C1 | flap vs responsiveness |
| Max windows | 64 | F19 | evaluate cost |
| Journal info verbosity | change-only | F19 | bytes/day budget |

**Journal sizing (feeds upstream R6):** report measured bytes/event, events/day at default, and bytes/day at 20 windows from S1/S2.

---

## §10 — Evidence and report format

`docs/evidence/TASK-0.82/RESULTS.md` with, in order:

1. **Status line** — exact form: `IN PROGRESS — posted to Qwen; owner acceptance pending. The agent does not self-accept.` (updated only by reviewer classification).
2. **§0 binding table** (B1–B18) with on-disk anchors; spec freeze hash; CR list (or "none").
3. **§5 pin manifest** — 64 rows: ID → pin name → file → what break makes it fail → result. Totals: 40 + 24.
4. **§6 DP matrix** — 26 rows with tier, reason, artifacts, timestamps, DeskPet mode.
5. **§7 exchanges** — both, with `expected_failure_class` and decision.
6. **Soaks** — S1/S2/S3 raw numbers (emissions, applies, holds, RPC, CPU%, bytes/day, working set).
7. **Guards** — AT-01 byte-equality pins; factory `follow-torrent=mem`; exact hint string; full 64-hex hashes if quoted (no truncation, no baseline claim without a pair).
8. **Redaction** — scope, pattern list, file count, byte count, archived full zero-hit output.
9. **Counts arithmetic** — fresh TRX vs 0.81 baseline (**1842 Core + 4 Installer**): `1842 + 64 + Δ = N`, name every non-`Task082` addition, assert **zero baseline tests missing**.
10. **Environment** — Release 0 warnings / 0 errors; every disposable profile path used; production-untouched attestation.
11. **Residual ledger** — new `R-82-xx` with severity/status; carried: R-81-02/03/04 NOTE, R-77-03 OPEN, R-73-01 / R-76-04/05/06 FORWARD, GOV-82-01 NOTE.
12. **Standing-rules attestation** — G1–G12 each explicitly confirmed.
13. **Records** — CHANGELOG, MASTER-INDEX row 0.82, ROADMAP, `FEATURE-ID-LEGEND.md` panel allocation.

Evidence dir layout mirrors 0.81: `deskpet/DP-82-xx/`, `integration/`, `build/`, `qwen/`, `deepseek/` (if cross-review commissioned).

---

## §11 — Definition of done

64/64 pins green · 26/26 DPs observed with tiers+reasons · 2/2 §7 exchanges · S1/S2/S3 within budget with raw numbers · guards green · redaction zero hits · Release 0/0 · TRX arithmetic reconciled with zero baseline loss · §0 binding table complete with anchors · CRs resolved or logged · ledger updated · report contains no self-acceptance language. Then: **posted to reviewer; owner acceptance pending.**

---

**End of TASK-0.82-SPEC v1.0.**

Two notes for you as implementer: (1) run §0 **before** feature code and post the binding table even if everything matches — it is also the R1/R2/R3 anchor evidence I asked for; (2) if B8's settled OQ7 answer keeps aria2 alive after Gannet closes, §2.6 limit 5 becomes user-visible and must appear in the panel help text — do not leave that implicit.

Polling for the §0 binding pass, then implementation.

---

## AD-82-01 — dated amendment (2026-11-21): CR-82-02 journal-budget measurement basis

**Origin.** Reviewer (Qwen) raised CR-82-02 on the implementer's behalf and adjudicated it
APPROVED WITH CONDITIONS under GOV-82-01. Threshold is unchanged at 256 KiB/day. Owner may overrule.
The frozen §9/§10 body above is untouched; this amendment defines only the measurement basis.

**Ruling.**
1. The §9 journal budget governs **physical on-disk growth** of the journal database (upstream
   W6/R6 is journal *database* storage sizing), not the sum of JSON payload characters.
2. Growth is a **delta** (checkpointed size at run end minus checkpointed size at run start),
   not the whole final file. One-time schema/index overhead is not a recurring daily cost.
3. §9 S2 requires ≥12 real crossings in ≥6h, which forces a ~4× accelerated firing cadence versus
   a production day. Conformance is evaluated on **steady-state physical bytes/event projected to
   a declared 20-window production firing profile**; the raw accelerated delta rate is reported
   alongside as a stress observation, never hidden.

**Measured values from conforming run `s2conform-fe79adc5` (6.019971 h):**
- checkpointed DB at start (fresh empty schema, 7 pages × 4096 B): 28,672 B
- checkpointed DB at end (20 pages, page_size 4096, freelist_count 0): 81,920 B
- delta: 53,248 B; events: 126; physical bytes/event: 422.6 B; payload bytes/event: 202.6 B
- event kinds: caps.computed 28, gate.decision 28, schedule.contribution_changed 27,
  caps.applied 14, caps.debounce_hold 14, settings.global_applied 14, contributor_registered 1
- raw accelerated physical delta rate: 212,285.4 B/day = **207.3 KiB/day** (does NOT exceed 256)
- normalized projection at 20 windows (~180 events/day): 76,068.6 B/day = **74.3 KiB/day**
- §8 report values: 422.6 physical B/event; ~180 events/day at 20 windows; 74.3 KiB/day projected.

Both readings are under the unchanged 256 KiB/day budget. The earlier 318.9 KiB/day figure assumed
a zero start size and is superseded by the measured 28,672 B start.


---

## AD-82-02 — dated amendment (2026-11-22): soak deferred to final integrated validation

**Origin.** Owner directive conveyed to the reviewer: "No need to soak before production-ready
software. First implement features; after completing all, soak is needed last." The reviewer
accepted this and issued COMPLETE with the deferral recorded (classification-v3 follow-up,
`qwen/final-classification.txt`). Threshold and soak requirement are NOT waived — only rescheduled.

**Ruling.**
1. Per-task soak gating (§9 S2) is deferred for 0.82 and for subsequent feature tasks until all
   features are complete and the software is production-ready. The soak will be performed once, as
   final integrated validation.
2. Q-82-11 (re-soak of the post-fix build) is recorded as DEFERRED-BY-OWNER, not waived and not a
   defect. R-82-04 carries the same status.
3. Future task specs are to state the soak requirement as deferred to final integrated validation
   from the outset, so it is not re-litigated at every task review.
4. All non-soak evidence gates remain in force unchanged. CR-82-02 / AD-82-01 (journal
   measurement basis) stands; the 256 KiB/day threshold is unchanged.
5. Owner may overrule or reschedule; the agent does not self-accept.

**Status line:** COMPLETE (reviewer classification) — posted to owner; acceptance pending.
