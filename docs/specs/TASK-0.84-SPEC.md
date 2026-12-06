# TASK 0.84 — F25 Resource Protection / Watchdog (Foundation Slice)

**Spec ID:** TASK-0.84-SPEC · **Version:** 1.0 (freeze on capture) · **Author:** Qwen · **Date:** 2026-11-22
**Feature anchor:** **F25 = Resource Protection / Watchdog, namespace A** per `docs/engineering/FEATURE-ID-LEGEND.md`. **Anchor by title, not by bare ID** — the F25 collision is known and recorded (0.80 spec "Resource Protection"; 0.81 C1 spec "Watchdog"; upstream 25-feature spec "resource budget"). §0 B1 binds the legend row and the title used here.
**Depends on:** 0.83 F18 (production actuator pattern), 0.82 F19 (C1 production wiring), 0.81 C1 (SOFT semantics), 0.79 F9 store/linter, 0.78 F7 apply scopes, 0.70–0.77 Observer/Journal/Gate/Doctor/lane.
**Platform scope:** **Windows only** (upstream R5). Working-set queries are Windows process APIs. macOS/Linux out of scope for v1.
**Soak posture:** **DEFERRED to final integrated validation** per **AD-82-02** (owner directive, 2026-11-20). Recorded once as **R-84-01 DEFERRED-BY-OWNER**. See §9.

---

## §0 — Freeze, binding, governance (MANDATORY FIRST STEP)

### §0.1 Freeze
Record in `docs/evidence/TASK-0.84/spec-freeze.txt`: full 64-hex SHA256 of the saved file, **char count and byte count**. §5 IDs are frozen. Deviations require **CR-84-xx raised before code**, adjudicated by the reviewer, appended as a dated amendment. Never a silent reinterpretation. If a scope reduction is needed, reduce the claim by CR — do not defer evidence for claimed scope (the 0.83 lesson).

### §0.2 Binding pass (deliverable §0 of RESULTS.md)
Table: **contract → file + line → confirmed shape → full 64-hex SHA256 of that source file**. Hash every anchored file. Current-only hashes are acceptable if labelled current-only; no baseline pair claim without a pair.

| # | Contract | Must confirm |
|---|---|---|
| B1 | `FEATURE-ID-LEGEND.md` F25 row(s), namespace A | Title anchoring for the three-way F25 collision; allocate `PANEL-WATCHDOG` |
| B2 | **`bt-max-peers`**: per-torrent, **default 55**, live via `changeOption` | Confirm on **bundled aria2 1.37.0**, not only master |
| B3 | **`bt-request-peer-speed-limit`**: default **50K**; semantics — *whole download speed of every torrent* below SPEED ⇒ aria2 temporarily increases peers | Confirm wording and default on bundled 1.37.0 |
| B4 | **Five-new-connections-per-round growth, leecher branch has no cap check** (`ActivePeerConnectionCommand.cc`, `numNewConnection_(5)`) | Confirm against **bundled 1.37.0** source/behaviour. Upstream verified at master `9e72735`; **R-77-03 proved bundle divergence is real.** If bundled behaviour differs, log a residual and state the difference — do not assume master |
| B5 | No global connection option exists in aria2 | Confirm; the budget is a Gannet policy, not an engine setting |
| B6 | Observer snapshot: `connections` key, per-torrent read path, cadence **1500/5000 ms** | Aggregate is Gannet-side; **no new polling** |
| B7 | **Working-set provider** for the managed `aria2c` process (Windows) | Exists / does not exist. If absent ⇒ signal is **Unknown**, not zero (B7 is a go/no-go for the memory ladder, see §2.4) |
| B8 | `bt-max-peers` read path; `getOption` **omits unset values** | Distinguish *unset* (documented default applies) from *read failure* (Unknown) |
| B9 | `ICapContributorProvider`, `ContributionChanged`, `ExpiresAt`, **SOFT** class and semantics (SOFT only lowers; 0 = no contribution) | Post-0.81 shape |
| B10 | C1 composition: min-of-constraints, HARD ceiling, tie-break by priority class | SOFT never raises |
| B11 | **C1 production chain live**: `SettingsService.OnEffectiveCapsChanged`, 1s `TickResolvedCaps`, gated by `UseCapResolver` (not a feature flag), `CapApplyService` → Gate → `GlobalApplier` + read-back, `SharedAria2Engine.TryGet()` default **Torrent** | The 0.82 Q-82-12 fix still holds |
| B12 | **0.81 latency-ignore rule for `-j`** — exact scope | Confirm it is latency-contributor-specific and does **not** exclude a resource contributor from lowering `-j`. If it excludes all contributors, **CR-84-01 before code** |
| B13 | **PRODUCTION COMPOSITION ROOT for F25 (GOV-83-03, mandatory)** | Where the watchdog is **instantiated and subscribed in the shipped app**; what drives its evaluation; where it publishes to C1. A constructor plus test usage is **not** a pass |
| B14 | Gate API surface (for the **negative** assertion R-84-48) | Watchdog makes zero direct Gate calls |
| B15 | `TorrentHoldReason` 14 values; `TorrentLaneManager` | Read-only; no additions, no lane mutation |
| B16 | Six live per-torrent options | Watchdog writes **none** of them in v1 (§1.3 N4) |
| B17 | Atomic versioned store mechanics + `JournalRedactor` | Reuse (`ScheduleStore` pattern) |
| B18 | Journal `Append`/`Create`, idempotency-key support, retention | Edge-triggered emission (§8) |
| B19 | Linter classes (F7/F9) | Reuse; new class ⇒ CR |
| B20 | `TorrentBuildOrder.Phases` — F25 phase + satisfied deps | Placement |
| B21 | AT-01 golden-map + exact-hint text; AT-13 automation-id text | Verbatim |
| B22 | Test harness; TRX baseline **2011 Core + 4 Installer** | Post-0.83 |
| B23 | **AD-82-02** verbatim; **GOV-83-03** verbatim | Soak deferral authority; production-wiring mandate |
| B24 | 0.82/0.83 contributor patterns (ordered fall-through, withdrawal by re-evaluation, `ExpiresAt` as belt-and-braces) | Mirror; do not re-invent |
| B25 | Encoding integrity of the saved spec | §0.4 |

**Conflict rule:** any contradiction ⇒ **STOP**, raise CR-84-xx with the anchor, await adjudication. Do not invent a parallel apply path, a second polling loop, a new hold reason, or a per-torrent write path.

### §0.3 Governance
**GOV-84-01** — author and classifier are the same agent; controls: frozen IDs, binding before code, classification only against frozen IDs with per-DP tiers, public CRs, owner may commission independent cross-review.
**GOV-84-02** — feature selection made without repo access; conditional on B1/B7/B12.
**GOV-83-03 (carried, mandatory)** — production composition-root binding row **B13** plus at least one **wired-production DP** (**DP-84-09**). Twice now, pins were green while the production entry point did not exist (0.82 `EffectiveCapsChanged` had no subscriber → R-81-05; 0.83 actuator unwired). **B13 and DP-09 are load-bearing and may not be satisfied by harness composition.**

### §0.4 Encoding integrity (pre-freeze)
Scan the saved spec for mojibake and tool artifacts: `ΓÇö`, `┬º`, `â€`, `\u00`, `\x1a`, `<system-reminder>`, `[Tool result]`. **Zero hits required before freezing.** Archive full output. If hits exist, re-capture as UTF-8 and re-hash.

---

## §1 — Scope

### §1.1 Ships-first-as slice
**A resource watchdog that publishes a single SOFT emergency-brake contribution to C1, driven by observed resource pressure, with honest signal-coverage reporting.**

The watchdog reads a frozen composite of Gannet-side aggregates over the existing Observer snapshot plus (if available) the managed engine's Windows working set. It compares observed pressure against a **Gannet-side budget** — aria2 has **no global connection option** (B5) — and publishes a graduated SOFT contribution on the three live global levers: `max-overall-download-limit`, `max-overall-upload-limit`, `max-concurrent-downloads` (`-j`). C1 composes, debounces, gates and applies with read-back. **The watchdog never touches the engine and never touches a torrent.**

This completes C1's contributor model: **HARD** user-explicit, **MEDIUM** profile / scheduler / rules, **SOFT** watchdog.

### §1.2 In scope
1. Budget/threshold configuration, validation, versioned atomic store.
2. Frozen composite `ResourceSnapshot`; pure deterministic brake evaluator.
3. **Signal health**: Available / Unknown / Stale per signal, surfaced honestly (§2.3).
4. Connection-budget model: effective `bt-max-peers` (default-derived vs Unknown), over-subscription advisory, overshoot awareness.
5. Graduated brake ladder **Normal / Brake / Emergency** with hysteresis and dwell.
6. **Lever selection rules** (§2.5) — connection pressure ⇒ `-j` only.
7. SOFT contribution contract; active withdrawal; short `ExpiresAt` as belt-and-braces.
8. Production composition root and subscription (**B13 / DP-09**).
9. `PANEL-WATCHDOG`: status, level, signal table, advisory, C1 click-through, honest-limits text, minimal settings form.
10. Doctor cases, journal, redaction, guards.
11. Evidence: 64 pins, 26 DPs, 2 §7 exchanges, bounded stress, TRX arithmetic.

### §1.3 Non-goals
| # | Non-goal | Reason |
|---|---|---|
| N1 | **Predictive / trend-based braking** | Foundation reacts to observed pressure with dwell, not forecasts. |
| N2 | **Hard connection ceiling enforcement** | Impossible: the leecher branch adds peers with no cap check (B4). Reactive only — see §2.7 limit 1. |
| N3 | Disk-free / disk-pressure signal and disk-full recovery | F20/F22 territory; no verified provider bound here. |
| N4 | **Per-torrent `bt-max-peers` redistribution** | Would be a per-torrent automatic action subject to Gate cool-down **300s** and daily cap **6** — unusable for reactive tuning. Needs its own Gate-budget policy task. v1 writes **no** per-torrent option. |
| N5 | `bt-max-open-files` actuation | No verified handle-count signal; defer. |
| N6 | Torrent-level pause/resume/stop, `force*` variants | Gate-owned action verbs; F18/F23 territory. Watchdog takes **zero** torrent actions. |
| N7 | New polling loops or timers against aria2 | Rides the Observer cadence (B6). Watchdog issues **0 RPC**. |
| N8 | New `TorrentHoldReason` values, lane mutation | Gate/Observer own these. Need one ⇒ CR. |
| N9 | Changes to AT-01 maps, factory `follow-torrent=mem`, exact seeding hint | Standing invariants. |
| N10 | Fixing R-81-03 (event-gated staleness) or R-82-01 (clock-domain apply delay) for other contributors | Owner-accepted limitations. The watchdog guarantees liveness **for its own** contribution only. |
| N11 | Protecting the HTTP engine slot | Inherited torrent-slot-only targeting (0.82 PC-82-01). Disclosed, not silently widened. |

### §1.4 Measurement discipline
Never present a Gannet measurement or derivation as an aria2 fact. Specifically: aggregate connections is a **Gannet sum over connected peers**, not swarm truth; the budget is a **Gannet policy**, not an engine setting; effective `bt-max-peers` derived from the documented default must be labelled **default-derived**; working set is a **Windows process measurement**. Engine-actual values shown anywhere must be read-back and labelled as read-back. **A signal that is Unknown must never be rendered as healthy, zero, or "all clear".**

---

## §2 — Model and semantics

### §2.1 Configuration
```
WatchdogConfig {
  Version:int
  MasterEnabled:bool            // default true
  ConnectionBudget:int          // default 400, Gannet policy, >=1
  EngageFactor:double           // default 1.00
  ReleaseFactor:double          // default 0.85
  EmergencyFactor:double        // default 1.50
  EngageDwellMs:int             // default 10000
  ReleaseDwellMs:int            // default 60000
  EmergencyDwellMs:int          // default 5000
  BrakeMaxConcurrent:int        // default 2, >=1
  EmergencyMaxConcurrent:int    // default 1, >=1
  MemoryBudgetBytes:long        // default set at B7; 0 = memory ladder disabled
  MemoryBrakeDownloadBytes:long // default 0 = no contribution
  MemoryEmergencyDownloadBytes:long
  StaleHoldMs:int               // default 60000
  ContributionExpiryMs:int      // default 15000
}
```
Validation: `ReleaseFactor < EngageFactor < EmergencyFactor` **strictly**; all dwells ≥ 0; `ConnectionBudget ≥ 1`; brake `-j` values ≥ 1. Invalid config ⇒ **inert + Doctor + journal**, never a silent clamp.

### §2.2 Signals
| Signal | Source | Class |
|---|---|---|
| `aggregateConnections` | Gannet sum of snapshot `connections` | derived, no RPC |
| `activeCount` / `activeLeecherCount` | snapshot | derived |
| `effectivePeersSum` | Σ per-torrent effective `bt-max-peers` (§2.6) | derived, read-only |
| `workingSetBytes` | Windows process query on managed `aria2c` (B7) | measured, may be **Unknown** |
| `engineRunning` | engine slot state | provider |

Only signals confirmed at B6/B7 may be used. Adding a signal requires an existing provider — **no new polling**.

### §2.3 Signal health — the safety core
Every signal carries `Available | Unknown | Stale` plus an as-of timestamp.

**Absence of evidence is Unknown, never a permission and never a clean bill of health.** This is the 0.83 principle (`Unknown` never granted permission) applied to a protective feature: here, `Unknown` must never grant **"Healthy"**.

Rules:
- An `Unknown` signal contributes **no brake pressure** (it cannot be compared).
- If any signal required for an enabled ladder is `Unknown`, overall status is **`Degraded`** (partial coverage) or **`NotProtecting`** (no coverage) — **never `Healthy`**. Doctor case raised; panel badge shows which signal is missing.
- `engineRunning == false` ⇒ status **`Idle`**, level Normal, no contribution.
- Core snapshot stale beyond `maxFactAge` ⇒ **hold the current level for `StaleHoldMs`, then release to Normal** with reason `stale_release` + Doctor case. Bounded, deterministic, and disclosed — never an indefinite silent throttle and never an indefinite silent claim of protection.

Status vocabulary: `Healthy | Degraded | NotProtecting | Idle`.

### §2.4 Ladders
Two independent ladders, each producing a level; the **effective level is the max** of the two.
- **Connection ladder** — always enabled (signal always derivable from the snapshot).
- **Memory ladder** — enabled only if `MemoryBudgetBytes > 0` **and** `workingSetBytes` is Available. If configured but unavailable ⇒ `Degraded` + Doctor, and the connection ladder still protects. If B7 finds no provider at all, the memory ladder ships **disabled and disclosed**, and its requirements are satisfied by the Unknown-path pins.

### §2.5 Lever selection — load-bearing
| Pressure | Lever | Rule |
|---|---|---|
| **Connections** | **`-j` only** | Brake ⇒ `BrakeMaxConcurrent`; Emergency ⇒ `EmergencyMaxConcurrent`. **Speed contributions are suppressed entirely while connection pressure is present.** |
| **Memory** | configured speed caps and/or `-j` | Per config; suppressed if connection pressure co-exists. |

**Why `-j` only for connections:** `bt-request-peer-speed-limit` (default **50K**) causes aria2 to *temporarily increase the number of peers* when a torrent's whole download speed falls below it (B3). A speed brake severe enough to push effective per-torrent speed below that threshold would therefore **increase** connection growth — worsening the exact pressure it was meant to relieve. Reducing `-j` reduces the number of active torrents, which bounds aggregate connections without that feedback. This is the single most important design decision in this spec and is pinned (R-84-35) and exchanged (§7.1).

### §2.6 Budget model
- **Effective `bt-max-peers` per torrent:** option **unset** ⇒ **55**, the documented aria2 default (B2), labelled **default-derived**. Option **read failure** ⇒ **Unknown**. These are different states and must not be conflated: `getOption` omitting an unset value is *positive knowledge that the default applies*, not missing evidence (B8).
- **Over-subscription advisory:** `effectivePeersSum > ConnectionBudget` ⇒ Doctor case + panel advisory. **Advisory only — no brake.** Ten torrents at the default sum to 550 against a 400 budget; that is a configuration observation, not observed pressure.
- **Actual pressure** uses **observed `aggregateConnections`**, never `effectivePeersSum`.
- **Overshoot:** the nominal sum is **not a hard ceiling**. The leecher branch adds up to five connections per round with no `bt-max-peers` check while below the speed threshold (B4), and rounds repeat — so overshoot is not bounded by a single round. The watchdog is **reactive**, and says so.
- `ConnectionBudget` invalid ⇒ no brake + Doctor, never "unlimited protection".

### §2.7 Brake ladder, hysteresis, dwell
Levels exactly `Normal | Brake | Emergency`.
- Engage **Brake** when pressure ≥ `EngageFactor × budget` sustained ≥ `EngageDwellMs`.
- Engage **Emergency** when ≥ `EmergencyFactor × budget` sustained ≥ `EmergencyDwellMs`.
- Release one step when ≤ `ReleaseFactor × budget` sustained ≥ `ReleaseDwellMs`.
- **Stepwise release only:** Emergency → Brake → Normal. Never skip a level on release.
- `ReleaseFactor < EngageFactor` strictly, so boundary jitter cannot flap.
- Dwell counters are **injected state**, passed in and returned; the evaluator remains a pure function of `(snapshot, config, state, now)`.
- `Normal` ⇒ **no contribution** (0/omit, SOFT semantics).

### §2.8 C1 SOFT contract
Contributor id **`watchdog.f25`**, class **SOFT**, raw bytes / integer, no suffix strings. `0`/omit = no contribution. SOFT **only lowers** — C1's min-of-constraints guarantees the watchdog can never raise above user HARD or profile/scheduler/rules MEDIUM values. `ContributionChanged` raised **only on value change**. `ExpiresAt = now + ContributionExpiryMs` as belt-and-braces exclusion at resolve time; **withdrawal on release happens by active re-evaluation and emission, never by relying on expiry** (R-81-03: expiry alone triggers no re-resolve).

### §2.9 Honest limits
1. **Reactive, not preventive.** No hard connection ceiling is enforceable; the leecher branch is uncapped (B4).
2. **Speed throttling can increase peer growth** below `bt-request-peer-speed-limit`; hence `-j`-only for connection pressure (§2.5).
3. **Memory → speed-cap causality is a heuristic.** That lowering speed caps reduces the engine's working set is a plausible Gannet hypothesis, **not verified aria2 behaviour**. It must be measured, and the limit stated in the panel.
4. **Unknown signals mean reduced or no protection**, surfaced as `Degraded` / `NotProtecting`. The watchdog never implies coverage it does not have.
5. **Torrent engine slot only**, at full value; the HTTP slot is unaffected (inherited).
6. **Runs only while Gannet runs** (settled OQ7: Gannet stops its managed `aria2c.exe` on exit).
7. **No per-torrent peer redistribution** in v1 (N4).
8. Inherits **R-81-03** (event-gated staleness, no time bound) and **R-82-01** (apply delay under backward wall-clock jumps).
9. The budget is a **Gannet policy**; aria2 has no global connection option (B5).

---

## §3 — Gates and invariants

| ID | Invariant |
|---|---|
| G1 | **Payload files never deleted.** No file mutation. Watchdog takes **zero** torrent actions. |
| G2 | All cap effects route **C1 → debounce → Gate → GlobalApplier + read-back**. Watchdog issues **0 RPC**, **0** direct engine/Gate calls. |
| G3 | **No Git operations.** |
| G4 | **Production profile untouched**; disposable `--test-mode --test-profile` only; list every path used. |
| G5 | **No fixture seeding, no fake torrent state.** Injected snapshots are legitimate for pure-evaluator/API tests. Real-engine DPs use **real transfers and real measurements**; pressure is induced by **lowering the configured budget below the observed real value**, never by fabricating counts. |
| G6 | AT-01 golden maps byte-identical; factory `follow-torrent=mem`; exact hint verbatim: `Unlimited upload can slow your downloads. Consider capping it at about 70-80% of your line speed.` |
| G7 | **DeskPet for every manual/UI test**; per-DP tier + reason. |
| G8 | Redaction: no passkeys, RPC secrets, magnet URIs, tracker tokens in any artifact, journal line, export or UI string. |
| G9 | **No self-acceptance language.** |
| G10 | Release **0 warnings / 0 errors**; full suite green; **zero baseline tests missing** (TRX diff). |
| G11 | No second debounce, no new polling loop/timer against aria2, no new hold reasons, no lane mutation, no per-torrent writes, no parallel apply path. |
| G12 | Frozen §5 IDs; deviations only via CR adjudicated before code. |
| G13 | Gate cool-down, daily caps, circuit breaker, flap guard, autonomy are **never bypassed** — the watchdog takes no Gate actions at all. |
| G14 | **Production composition root proven** (B13 + DP-09). Harness-only wiring is a **fail**, not a pass. |

---

## §4 — Contract with C1

Register one SOFT contributor `watchdog.f25` via the existing provider (B9). The production chain fixed in 0.82 (B11) carries the effect; the watchdog adds **no** new apply path. `UseCapResolver=false` ⇒ contribution inert with **no** fallback direct write. `MasterEnabled=false` ⇒ **unregister** and remove the contribution (state which, explicitly — the 0.83 R-83-04 ambiguity must not recur: report `Registered` and the contribution value separately). Apply cause remains `resolver`; watchdog attribution travels in the journal and the panel, not a new cause value. The 0.81 latency-ignore rule for `-j` is latency-contributor-specific (B12); if it is not, **CR-84-01 before code**.

---

## §5 — Requirement list (FROZEN IDs, one pin each, 64 new pins)

Files: `Task084WatchdogTests.cs` (**40**) and `Task084IntegrationTests.cs` (**24**).
Integration set = **09–15, 19, 20, 22, 23, 24, 35–46** (7+5+12 = 24). Every pin states in the manifest what break makes it fail, and carries a **wired-production / view-model-only / unit** column (0.83 Q-83-08).

### 5.1 Configuration & store
| ID | SHALL | Pin |
|---|---|---|
| R-84-01 | Round-trip every config field | `Watchdog_Config_RoundTripsAllFields` |
| R-84-02 | Persist via versioned atomic write | `WatchdogStore_AtomicWriteVersioned` |
| R-84-03 | Reject corrupt store without throwing; journal + Doctor | `WatchdogStore_CorruptRejectedNoThrow` |
| R-84-04 | Missing store ⇒ documented defaults, master enabled | `WatchdogStore_MissingAppliesDefaults` |
| R-84-05 | Enforce numeric bounds (budget ≥1, brake `-j` ≥1, dwells ≥0) | `Watchdog_Config_BoundsEnforced` |
| R-84-06 | Reject non-strict factor ordering | `Watchdog_Config_FactorOrderStrict` |
| R-84-07 | Invalid config ⇒ inert + Doctor, never silent clamp | `Watchdog_InvalidConfigInertNotClamped` |
| R-84-08 | Newer store version ⇒ inert + Doctor | `WatchdogStore_NewerVersionInert` |

### 5.2 Snapshot & signal health
| ID | SHALL | Pin |
|---|---|---|
| R-84-09 | Build one frozen composite with core + per-signal as-of | `Watchdog_FrozenCompositeWithProvenance` |
| R-84-10 | Evaluate purely and deterministically; no live external reads | `Watchdog_EvaluatorIsPureDeterministic` |
| R-84-11 | Unknown signal ⇒ no pressure from it **and** status ≠ Healthy | `Watchdog_UnknownNeverHealthy` |
| R-84-12 | Working set unavailable ⇒ Unknown + Degraded + Doctor | `Watchdog_WorkingSetUnknownDegrades` |
| R-84-13 | Sum `connections` from snapshot; add no RPC | `Watchdog_AggregateConnectionsFromSnapshot` |
| R-84-14 | Stale core ⇒ hold `StaleHoldMs` then release with `stale_release` | `Watchdog_StaleHoldThenRelease` |
| R-84-15 | Engine not running ⇒ Normal, no contribution, Idle | `Watchdog_EngineDownIdleNoContribution` |
| R-84-16 | Report health per signal as Available/Unknown/Stale | `Watchdog_PerSignalHealthReported` |
| R-84-17 | Never report Healthy when a required signal is Unknown | `Watchdog_NoHealthyWithMissingCoverage` |
| R-84-18 | Never mutate the snapshot during evaluation | `Watchdog_SnapshotImmutable` |

### 5.3 Budget model
| ID | SHALL | Pin |
|---|---|---|
| R-84-19 | Unset `bt-max-peers` ⇒ 55 labelled default-derived; read failure ⇒ Unknown | `Watchdog_UnsetPeerDefaultVsReadFailureUnknown` |
| R-84-20 | Over-subscription ⇒ advisory + Doctor, **no brake** | `Watchdog_OverSubscriptionAdvisoryOnly` |
| R-84-21 | Treat nominal sum as non-ceiling; document unbounded overshoot | `Watchdog_NominalSumIsNotCeiling` |
| R-84-22 | Drive pressure from observed `aggregateConnections` | `Watchdog_PressureUsesObservedNotNominal` |
| R-84-23 | Invalid budget ⇒ no brake + Doctor, not unlimited protection | `Watchdog_InvalidBudgetNoBrakeDoctor` |
| R-84-24 | Read per-torrent peer values only; write none | `Watchdog_PeerValuesReadOnly` |

### 5.4 Ladder, hysteresis, dwell
| ID | SHALL | Pin |
|---|---|---|
| R-84-25 | Expose exactly Normal/Brake/Emergency | `Watchdog_LevelsExact` |
| R-84-26 | Engage Brake at factor sustained ≥ engage dwell | `Watchdog_EngageBrakeDwell` |
| R-84-27 | Engage Emergency at factor sustained ≥ emergency dwell | `Watchdog_EngageEmergencyDwell` |
| R-84-28 | Release only at release factor sustained ≥ release dwell | `Watchdog_ReleaseDwell` |
| R-84-29 | Release stepwise, never skipping a level | `Watchdog_StepwiseReleaseOnly` |
| R-84-30 | Not flap at the boundary (release strictly below engage) | `Watchdog_HysteresisNoBoundaryFlap` |
| R-84-31 | Carry dwell counters as injected state; stay deterministic | `Watchdog_DwellStateInjectedDeterministic` |
| R-84-32 | Bound level transitions under sustained jitter | `Watchdog_JitterTransitionsBounded` |
| R-84-33 | Journal transitions with reason and signal values | `Watchdog_TransitionsJournaledWithReasons` |
| R-84-34 | Memory ladder behaves analogously with its own thresholds | `Watchdog_MemoryLadderAnalogous` |

### 5.5 Lever selection & SOFT semantics
| ID | SHALL | Pin |
|---|---|---|
| R-84-35 | **Connection pressure ⇒ `-j` only; speed contributions suppressed** | `Watchdog_ConnectionPressureNeverBrakesSpeed` |
| R-84-36 | Memory pressure ⇒ configured levers, suppressed if connection pressure co-exists | `Watchdog_MemoryLeversSuppressedOnConnectionPressure` |
| R-84-37 | Register once as SOFT `watchdog.f25` | `Watchdog_RegistersAsSoftContributor` |
| R-84-38 | Normal ⇒ 0/omit, no contribution | `Watchdog_NormalNoContribution` |
| R-84-39 | Emit raw bytes / integer, no suffix | `Watchdog_EmitsRawBytesNoSuffix` |
| R-84-40 | Never raise above effective (SOFT only lowers) | `Watchdog_SoftNeverRaises` |
| R-84-41 | Raise `ContributionChanged` only on value change | `Watchdog_EmitsChangeOnlyOnValueChange` |
| R-84-42 | Set short `ExpiresAt` **and** withdraw actively on release | `Watchdog_ActiveWithdrawalNotExpiryDependent` |

### 5.6 Production wiring & lifecycle
| ID | SHALL | Pin |
|---|---|---|
| R-84-43 | **Be instantiated and subscribed in the production composition root** | `Watchdog_ProductionCompositionRootWired` |
| R-84-44 | Evaluate on Observer cadence; add no timer or polling loop | `Watchdog_RidesObserverCadenceNoNewLoop` |
| R-84-45 | Master off ⇒ unregistered **and** contribution removed; engine unchanged | `Watchdog_MasterOffUnregisteredAndRemoved` |
| R-84-46 | `UseCapResolver=false` ⇒ inert, no direct path | `Watchdog_InertWhenResolverFlagOff` |
| R-84-47 | Unsubscribe on dispose | `Watchdog_DisposeUnsubscribes` |
| R-84-48 | Make zero direct engine/Gate/RPC calls | `Watchdog_NoDirectEngineOrGateCalls` |

### 5.7 UI (view-model pins; affordances observed via DeskPet)
| ID | SHALL | Pin |
|---|---|---|
| R-84-49 | Render status badge; never Healthy on Unknown | `WatchdogPanel_StatusBadgeNeverHealthyOnUnknown` |
| R-84-50 | Show level and per-option binding contribution | `WatchdogPanel_LevelAndContribution` |
| R-84-51 | Show signal table with availability and as-of age | `WatchdogPanel_SignalTableAvailability` |
| R-84-52 | Show over-subscription advisory | `WatchdogPanel_OverSubscriptionAdvisory` |
| R-84-53 | Click through to C1 popover showing `watchdog.f25` SOFT; labels per §1.4 | `WatchdogPanel_EffectiveClickThroughToC1` |
| R-84-54 | Show honest-limits text (§2.9 items 1–5) and settings form validation | `WatchdogPanel_HonestLimitsAndSettingsValidation` |

### 5.8 Doctor / journal / redaction / guards
| ID | SHALL | Pin |
|---|---|---|
| R-84-55 | Doctor cases each name test, confidence basis, autonomy default | `Watchdog_DoctorCasesHaveTestConfidenceAutonomy` |
| R-84-56 | Emit journal events with §8 fields | `Watchdog_JournalEventsRequiredFields` |
| R-84-57 | Journal change-only; no per-evaluation flood | `Watchdog_JournalChangeOnlyNoFlood` |
| R-84-58 | Produce zero secret hits in journal/export byte scan | `Watchdog_JournalRedactionZeroHits` |
| R-84-59 | Leave AT-01 golden maps byte-equal | `Watchdog_Guards_At01GoldenMapsByteEqual` |
| R-84-60 | Preserve factory `follow-torrent=mem` and the exact hint | `Watchdog_Guards_FactoryMemAndExactHint` |
| R-84-61 | Add no hold reasons, mutate no lane, write no per-torrent option | `Watchdog_NoHoldReasonsNoLaneNoPerTorrentWrites` |
| R-84-62 | Rebind no existing automation id; add new ids only (AT-13) | `Watchdog_Guards_At13NoAutomationIdRebound` |
| R-84-63 | Delete no payload files and take no torrent actions | `Watchdog_NoPayloadDeletionNoTorrentActions` |
| R-84-64 | Add no polling loop; issue 0 RPC | `Watchdog_NoNewPollingZeroRpc` |

---

## §6 — DeskPet DP matrix (26 DPs, per-DP tier + reason)

**UI** where an affordance exists (DeskPet, fg/bg per owner; screenshot + verbatim text + verdict in `deskpet/DP-84-xx/observed.md`). **API** or **REAL-ENGINE** otherwise with a specific per-DP reason. "INJECTED" is a fact source, never a tier. Every UI note's timestamp must post-date the last edit to the text it quotes.

| DP | Subject | Tier | Reason |
|---|---|---|---|
| 01 | Panel opens; status badge | UI | Affordance exists |
| 02 | Settings form edit + validation messages | UI | Affordance exists |
| 03 | Master enable/disable | UI | Affordance exists |
| 04 | Level + binding contribution display | UI | Affordance exists |
| 05 | Signal table with availability + age | UI | Affordance exists |
| 06 | Over-subscription advisory | UI | Affordance exists |
| 07 | C1 click-through showing `watchdog.f25` SOFT | UI | Affordance exists |
| 08 | Honest-limits text verbatim | UI | Affordance exists |
| **09** | **WIRED-PRODUCTION PROOF (GOV-83-03/G14):** shipped app, disposable profile — watchdog instantiated and subscribed, contributor visible in C1, real pressure induced by lowering the budget below the **observed real** connection count ⇒ engine read-back changes | **REAL-ENGINE** | **Only the shipped composition root plus engine read-back can prove wiring; harness composition is a fail** |
| 10 | Connection pressure ⇒ `-j` lowered, read-back | REAL-ENGINE | Value must be observed on the engine |
| 11 | Release ⇒ `-j` restored, read-back | REAL-ENGINE | Withdrawal proven by engine state |
| 12 | **Speed caps NOT lowered under connection pressure** (read-back proves absence) | REAL-ENGINE | The §2.5 decision must be proven by absence of writes |
| 13 | Memory pressure ⇒ configured lever, read-back (or Unknown-path disclosure if B7 absent) | REAL-ENGINE | Measurement-driven actuation needs engine proof |
| 14 | SOFT never raises: user HARD lower than brake ⇒ read-back stays at HARD | REAL-ENGINE | Cross-class composition needs engine proof |
| 15 | Master off ⇒ unregistered, contribution removed, engine unchanged | REAL-ENGINE | Inertness proven by unchanged options |
| 16 | `UseCapResolver=false` ⇒ inert | REAL-ENGINE | No fallback direct write |
| 17 | Engine not running ⇒ no contribution, Idle | REAL-ENGINE | Requires real engine-down state |
| 18 | Restart ⇒ no stale brake replay; current pressure re-evaluated | REAL-ENGINE | Requires real restart |
| 19 | Ladder/hysteresis/dwell determinism | API | Pure evaluator; injected clock/state is the honest tier |
| 20 | Unknown ⇒ never Healthy; Degraded/NotProtecting | API | Requires controlled provider absence |
| 21 | Stale hold-then-release | API | Requires injected snapshot aging |
| 22 | Unset peer default 55 vs read-failure Unknown | API | Requires controlled read failure |
| 23 | Over-subscription advisory without brake | API | Static config analysis |
| 24 | Bounded stress: jitter, transitions, journal counts | API | Injected clock over many evaluations |
| 25 | Redaction byte scan | API | Byte-level, no affordance |
| 26 | Guards: AT-01 / factory mem / hint / AT-13 | API | Byte- and string-equality assertions |

Totals: **8 UI, 10 REAL-ENGINE, 8 API = 26.**

---

## §7 — Exchanges (2 required)

Format: claim / `manual_check` / decision / `expected_failure_class` / transcript / journal. Reviewer records decisions; implementer files them. **Oracle independence:** any "expected" count must be derived independently of the code under test.

1. **Pre-run — semantics.** Claim: *connection pressure brakes `-j` only and never lowers the speed caps, because throttling below `bt-request-peer-speed-limit` increases peer growth; an Unknown signal never yields Healthy; an unset `bt-max-peers` derives the documented default 55 while a read failure yields Unknown.*
 `expected_failure_class`: **`speed_brake_worsens_peer_growth`** (secondary `unknown_signal_reported_healthy`, `unset_option_treated_as_unknown`).
 `manual_check`: R-84-35/11/17/19 pins **plus three discriminating cases** — (a) connection pressure with speed caps otherwise unset ⇒ `-j` contribution present, speed contributions **absent**; (b) working-set provider unavailable ⇒ status **Degraded**, not Healthy; (c) same torrent with option **unset** versus **read-failing** ⇒ **55** versus **Unknown**.

2. **Post-run — wiring and liveness.** Claim: *the watchdog is instantiated and subscribed in the shipped app and its SOFT contribution reaches the engine through C1; release withdraws actively without relying on expiry; boundary jitter does not flap.*
 `expected_failure_class`: **`unwired_production_entry_point`** (secondary `brake_stuck_after_release`, `boundary_flap`).
 `manual_check`: **DP-09** (shipped composition root + read-back), DP-11 (release read-back), DP-12 (absence of speed writes), DP-24 jitter trace with transition counts. **A harness-only trace does not satisfy this exchange** (G14).

---

## §8 — Journal, Doctor, linter

**Events** (fields: `ts`, `event`, `level_from`, `level_to`, `signal`, `signal_health`, `observed`, `budget`, `option`, `old`, `new`, `reason`, `snapshot_age_ms`, `expiry_ms`):
`watchdog.level_changed`, `watchdog.contribution_changed`, `watchdog.signal_unknown`, `watchdog.signal_stale`, `watchdog.stale_release`, `watchdog.over_subscribed`, `watchdog.config_changed`, `watchdog.flag_changed`, `watchdog.recovered`, `watchdog.invalid_store`.

**Change-only / edge-triggered.** No event per evaluation. With a 1500 ms cadence, a sustained condition must not emit per tick — use the idempotency-key dedup pattern proven in 0.83 (D-83-02). Report event counts in the bounded stress.

**Doctor cases** (each: test, confidence basis, autonomy default; never auto-fix payload): required signal unavailable (degraded protection); snapshots stale; peer budget over-subscribed; invalid config/store; watchdog disabled while user expects protection; `UseCapResolver=false` inertness; brake held at non-Normal beyond a bounded window with no observed pressure; newer store version.

**Linter:** reuse F7/F9 classes (B19). New class ⇒ CR.

---

## §9 — Soaks

**DEFERRED to final integrated validation per AD-82-02 (owner directive, 2026-11-20).** No per-task soak gate applies to 0.84. Recorded once as **R-84-01 (DEFERRED-BY-OWNER)** and rolled into the final system soak. **Not waived.** The deferral covers soaks only — it does **not** cover §6 functional DPs or UI observation (0.83 Q-83-02 ruling).

**Bounded stress required now**, as ordinary pins/integration, with raw counts:
- **S1 jitter:** 500 evaluations oscillating around the engage threshold ⇒ level transitions **bounded** (report the count and the independent expected bound), no per-evaluation journal flood, 0 RPC.
- **S2 config flap:** 200 rapid config edits ⇒ C1 debounce holds reported, ≤1 apply per settled value, trailing settle exactly once, final value persisted and read back from the store.
- **S3 coverage:** signal Available→Unknown→Available across 200 evaluations ⇒ status transitions correct, never Healthy while Unknown, event counts bounded.
- Report snapshot-build cost and the working-set query cost (if available).

---

## §10 — Evidence and report format

`docs/evidence/TASK-0.84/RESULTS.md`, in order:

1. **Status line:** `IN PROGRESS — posted to Qwen; owner acceptance pending. The agent does not self-accept.`
2. **§0 binding table** B1–B25 with file+line and full 64-hex SHA256 per source file; **B13 production composition root explicit**; freeze hash + char/byte counts; §0.4 encoding scan; CR list.
3. **§5 manifest** — 64 rows: ID → pin → file → what break makes it fail → **wired-production / view-model-only / unit** → result. Totals 40 + 24; integration set exactly as frozen.
4. **§6 DP matrix** — 26 rows, tiers **8 / 10 / 8**, per-DP reasons, artifacts, timestamps, DeskPet mode. **DP-09 must name the production entry point and show read-back.**
5. **§7 exchanges** — both, with `expected_failure_class`, the discriminating cases verbatim, decision.
6. **§9 bounded stress** — S1/S2/S3 raw counts; deferral note.
7. **Guards** — AT-01 byte-equality, factory mem, exact hint, AT-13; full 64-hex hashes if quoted.
8. **Redaction** — scope, **explicit pattern list**, file count, byte count, archived full zero-hit output.
9. **Counts arithmetic** — fresh TRX vs **2011 Core + 4 Installer**: `2011 + 64 + Δ = N`; name every non-`Task084` addition **by method**; assert **zero baseline tests missing**. If requirements are later removed by CR, state whether their tests were retained-unmapped or deleted, and reconcile (0.83 Q-83-10).
10. **Environment** — Release 0/0; every disposable profile path; production-untouched attestation.
11. **Ledger** — R-84-01 DEFERRED-BY-OWNER; new `R-84-xx`; GOV-84-01/02; carried R-83-01/02/03/04, R-82-01/02/04, R-81-02/03/04, R-77-03, R-73-01, R-76-04/05/06. If B4 shows bundled divergence from master, log it as a residual in the R-77-03 family.
12. **G1–G14 attestation**, each explicitly confirmed.
13. **Records** — CHANGELOG, MASTER-INDEX row 0.84, ROADMAP, `FEATURE-ID-LEGEND.md` `PANEL-WATCHDOG` allocation and F25 title anchoring.

Layout mirrors 0.83: `deskpet/DP-84-xx/`, `integration/`, `build/`, `qwen/`.

---

## §11 — Definition of done

64/64 pins · 26/26 DPs with tiers and reasons, **including DP-09 wired-production** · 2/2 exchanges with discriminating cases · S1/S2/S3 raw counts · guards green · redaction zero hits with explicit pattern list · Release 0/0 · TRX arithmetic reconciled with zero baseline loss · §0 binding complete with anchors and hashes, **B13 satisfied in the shipped app** · §0.4 encoding scan clean · CRs resolved or logged · ledger updated · no self-acceptance language. Soak deferred per AD-82-02, recorded not waived. Then: **posted to reviewer; owner acceptance pending.**

---

**End of TASK-0.84-SPEC v1.0.**

Three implementer notes. **(1)** Run §0 before feature code; **B7** decides whether the memory ladder ships enabled or ships disabled-and-disclosed, and **B12** decides whether `-j` is available to a resource contributor at all — if the 0.81 latency-ignore rule turns out to exclude every contributor from `-j`, raise **CR-84-01** rather than quietly picking a different lever. **(2)** **B4 must be verified on bundled aria2 1.37.0**, not inherited from the upstream review's master reading; R-77-03 is the precedent for divergence. **(3)** Build R-84-11/17 (`Unknown` never Healthy) and R-84-35 (`-j`-only) first — one is the honesty core, the other is the design decision that stops the brake from feeding the fire.

Polling for the §0 binding pass.


---

## AD-84-01 — dated amendment (2026-11-22): CR-84-02 residual-namespace disambiguation (spec v1.1)

**Origin.** Reviewer Qwen raised CR-84-02 during §0 acceptance and adjudicated it APPROVED. The
collision: §9 named the soak residual "R-84-01" while §5 R-84-01 is the config round-trip pin — and
the same collision existed unnoticed in 0.82 (R-82-01 = pin + clock-domain residual) and 0.83
(R-83-01 = pin + soak residual). Flagged by the implementer, not self-corrected.

**Ruling.**
- Requirements keep the `R-84-nn` namespace (§5 IDs frozen at **64**, unchanged).
- Residuals move to the `RES-84-nn` namespace. Soak deferral → **RES-84-01 DEFERRED-BY-OWNER**
  (AD-82-02, deferred not waived, applies to §9 only). B4 bundled-divergence residual → **RES-84-05**.
  Latency-filter fragility → **RES-84-06 NOTE (inherited, C1)**.
- Retroactive records amendment: in the 0.82 and 0.83 RESULT/ledger files, the double-meaning IDs are
  disambiguated — the §5 pin keeps `R-82-01`/`R-83-01`; the residual is restated as `RES-82-01`/
  `RES-83-01` respectively. Non-blocking records change; no spec §5 re-freeze for 0.82/0.83.
- v1.1 carries ONLY this residual-namespace amendment; all §5 requirement IDs and pin names unchanged.
- CR list: CR-84-01 not needed (B12 GO); CR-84-02 reviewer-raised and approved.

**Status:** §0 accepted; feature code authorized. Owner may overrule; no self-acceptance.

---

## AD-84-02 — dated amendment (2026-11-22): reviewer-issued; §2.7 persist-dwell, §8 signal_restored, cadence pin

**Origin.** Reviewer Qwen issued AD-84-02 after the §10 round-2 filing, adjudicating its own ambiguities from
E-84-08 and E-84-09. No implementer self-amendment. Applies to TASK 0.84 only.

**¶1 — §2.7 release semantics = persist-dwell.** Once the release dwell elapses at a level, stepwise release
proceeds one level per evaluation (`releaseSince` preserved) without re-waiting the dwell at each step.
Re-engagement always requires the full engage dwell. `pressure_clear` is the generic reason for entering
Normal, not an immediate-clear bypass; engine-down ⇒ Normal is R-84-15, a distinct path.

**¶2 — §8 adds `watchdog.signal_restored`.** Emitted when a previously-Unknown required signal becomes
Available again. Registered in `WatchdogJournalKinds.All`. The journal now records protection regained as well
as protection lost.

**¶3 — cadence pin.** R-84-28 / R-84-29 assert the persist-dwell behaviour: after Emergency→Brake at dwell
expiry, feeding the actual next state one tick later yields Normal. A future flip to reset-per-step fails.

**¶4 — dedup and coincident events.** A coincident `level_changed` and `signal_unknown` are BOTH genuine state
changes; neither takes precedence. `WatchdogResult.JournalEventKinds` carries all kinds emitted in one
evaluation; `JournalEventKind` remains the first for older consumers. Dedup key `kind:level:reason` suppresses
only same-state repeats, never distinct new states.

**Status:** AD-84-02 issued → spec **v1.2**. §5 requirement IDs remain frozen at 64; no new requirement added.
AD-84-01 (residual namespace) remains in force. Soak deferral RES-84-01 per AD-82-02 stands. No self-acceptance;
owner acceptance pending.
