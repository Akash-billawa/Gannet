**TASK 0.81 — C1 Effective Caps Resolver (foundation) — Authoritative Specification**

---

**Rationale (recorded).** C1 is the review's "Drafted Rule" from §4 of the readiness review and the single largest unblocker left. F21 (0.80) completed the last READY feature. What remains is gated on C1: **F4** (Adaptive Peers, latency controller contributes caps), **F12** (Health Score, reads effective caps), **F19** (Scheduler, window contributes caps), **F25** (Watchdog, emergency brake lowers caps). F2 remains blocked on T1 and V‑73.1 public DHT; F18 remains blocked on the environment replay store; F6 remains bitfield‑dependent. **C1 unblocks four of the six remaining features in one task**, and it closes the forward reference that F9, F10, F19, F21, F25 all name.

**Scope discipline.** This task delivers the **resolver**, the **contributor API**, the **effective‑cap popover**, and the **F5/F9 integration seams** that already exist. It does **not** build F4, F12, F19, or F25 — those are the four consumers and remain their own tasks. The resolver must be testable with synthetic contributors, so the tests can exercise composition, precedence, debouncing, and floor semantics without any consumer built. F9 (Profiles) is already built and provides one real MEDIUM contributor, which makes one integration live rather than synthetic.

**Carried decisions:** D‑73‑01/02/03 accepted. 0.80 COMPLETE. `R‑73‑01` FORWARD (public DHT), `R‑76‑04/05/06` FORWARD (admin‑blocked), `R‑77‑03` OPEN (T3 caveat), `R‑80‑01` CLOSED‑ENVIRONMENTAL.

---

## 0. Agent operating instructions

1. **Use DeskPet for every manual test in §6.** DeskPet performs popover interactions (open effective‑cap popover, hover contributors, view per‑torrent section) and captures screenshots; you assert against the Journal, the resolver store, `getGlobalOption` read‑back, and the RPC log‑tap. RPC‑only checks are not a substitute for a DeskPet ID **except** where the DP explicitly tests a synthetic contributor with no UI affordance — those are marked `SYNTHETIC` in §6 and use the test harness.
2. **Use DeskPet to chat with DeepSeek.** DeepSeek guides test design and log interpretation. It is never a source of truth about aria2.
3. **Do not stop until the user says stop.** On failure: journal, classify, fix, continue. Keep regression, V‑73.1 attempts, soak reruns during the handshake wait.
4. **Every resolver‑produced cap change goes through the Gate.** `Gate.TryAction(apply_resolved_cap)` → `changeGlobalOption` → read‑back → journal. HARD (user explicit) applies immediately; MEDIUM/SOFT applies after 5 s of stability unless the change comes from HARD. Journal `gate.decision` for every attempt including refusals.
5. **Per‑torrent Set/Locked is never touched by the resolver.** Per‑torrent `max-upload-limit`, `max-download-limit`, and any other F8 override is independent of the global cap. The resolver composes global caps; aria2's own arithmetic handles aggregate vs per‑torrent. The popover shows per‑torrent context (Set/Locked) as informational, never modifies it.
6. **`0` in a contributor means "no contribution"; `0` in user explicit means "no ceiling."** The algorithm distinguishes contributor value 0 (does not constrain) from user explicit 0 (unrestricted). This is the single most common source of semantic bugs in a min‑of‑constraints resolver; the pins in §5 enforce it.
7. **Debouncing applies to MEDIUM and SOFT only.** A latency controller oscillating between 1M and 2M must not thrash `changeGlobalOption`. The resolver's output must be stable for 5 s before applying **unless** the change is HARD (user explicit) which applies immediately. Journal `caps.debounce_hold` when a candidate is held, and `caps.applied` on emission.
8. **Every contributor change is journaled.** `caps.contributor_registered`, `caps.contributor_updated{source_id, value, priority_class}`, `caps.contributor_unregistered`, `caps.computed{effective, binding, contributors[]}`, `caps.applied{previous, new, cause, debounce_s}`.
9. **Redaction applies to the resolver.** No passkey, tracker query, `rpc-secret`, or raw magnet in the resolver journal or the popover. Contributor `reason_string` fields are sanitized: URLs must be `scheme://host:port` only; a synthetic contributor attempting to inject `?passkey=SECRET` is rejected at registration with `caps.contributor_rejected{reason=unsafe_reason_string}`.
10. **The resolver does not build the four consumers.** F4/F12/F19/F25 do not exist; the tests use `SyntheticContributorProvider`. When F4/F12/F19/F25 ship, they implement `ICapContributorProvider` and register — the resolver API does not change.
11. **Feature flag for F9 coexistence.** F9 currently applies its own caps via `GlobalApplier` on profile switch. When the resolver is active, F9 must **skip its direct application** and let the resolver apply. This is a small F9 change gated by `FeatureFlags.UseCapResolver` (default `true` after this task; `false` for backwards compat only). F9 registers as MEDIUM contributor. Journal shows `caps.applied{cause=profile_switch}` from the resolver, not a direct `settings.global_applied` from F9.
12. **Hard invariants unchanged:** never delete payload or `.aria2`; never change a `Locked` override; never mutate outside the Gate; never change a path option on an active download.

---

## 1. Exact scope

### 1.1 In scope

| Area | Deliverable |
|---|---|
| **Contributor API** | `ICapContributorProvider` interface with `{SourceId, PriorityClass, GetCurrentContribution(), ContributionChanged}`; `PriorityClass ∈ {HARD, MEDIUM, SOFT}`; `CapContributor { SourceId, PriorityClass, MaxOverallDownloadLimit, MaxOverallUploadLimit, MaxConcurrentDownloads, Timestamp, ExpiresAt?, ReasonString }`; provider registration lifecycle |
| **Resolver** | `ICapResolver` with `GetEffectiveCaps()` and `EffectiveCapsChanged` event; composition algorithm for `max-overall-upload-limit`, `max-overall-download-limit`, `max-concurrent-downloads`; debouncing (5 s MEDIUM/SOFT, immediate HARD); persistence of last applied value for crash recovery |
| **HARD contributor** | `UserExplicitCapProvider` reading the user's explicit global values (stored in `settings.db` from F7); 0 = no ceiling |
| **MEDIUM contributors** | F9 `ProfileCapContributorProvider` reading the active profile's caps; `SyntheticContributorProvider` for tests; forward‑ready registration API for F19/F18 to plug in |
| **SOFT contributors** | `SyntheticContributorProvider` for tests; forward‑ready API for F4/F25 |
| **Per‑option algorithm** | As specified in §2.4 with the distinctions between `max-overall-*` (0 = no ceiling from HARD, 0 = no contribution from MEDIUM/SOFT) and `max-concurrent-downloads` (floor 1, default from aria2 current when all 0) |
| **Debouncing** | HARD immediate; MEDIUM/SOFT 5 s stable; no emission if effective == last‑applied; journal `caps.debounce_hold` and `caps.applied` |
| **Apply via F7** | `GlobalApplier` fires for resolver‑produced values; read‑back receipt; journal `settings.global_applied{cause=resolver, contributors[]}` |
| **Crash recovery** | `last_applied_effective` persisted in `settings.db`; on start, if `getGlobalOption` differs from persisted, resolver reconciles with journal `caps.reconciled{on_start}` |
| **Effective‑cap popover** | UI component showing current effective value, HARD/MEDIUM/SOFT contributors ranked, binding contributor highlighted, forward notes for unbuilt consumers ("scheduler, rules, latency, watchdog will appear when their features ship"), per‑torrent section when viewing a specific torrent (Set/Locked context, never modified) |
| **F5 queue integration** | Queue slot math reads `effective_caps.max_concurrent_downloads` when available; falls back to raw `max-concurrent-downloads` otherwise; slot bar shows the effective value and (if different) the contributor |
| **F9 coexistence** | `FeatureFlags.UseCapResolver` (default `true`); F9 registers as MEDIUM contributor and skips direct `GlobalApplier` apply when flag is on |
| **F8 interaction** | Resolver never touches per‑torrent overrides; popover shows per‑torrent context; `Locked` per‑torrent values displayed as "Locked — independent of global cap" |
| **Tests/evidence** | Unit + integration + 15 DeskPet DPs (mix of UI and SYNTHETIC) + 30‑min soak with oscillating contributors + report |

### 1.2 Out of scope (forward refs, journaled as `task.forward_ref` at task start)

- **F4 (Adaptive Peers)** — the latency controller will register as SOFT; C1 does not build it.
- **F12 (Health Score)** — will consume `effective_caps`; C1 does not build it.
- **F18 (Rules)** — will register as MEDIUM; C1 does not build it.
- **F19 (Scheduler)** — will register as MEDIUM; C1 does not build it. Deadline mode also deferred.
- **F25 (Watchdog)** — will register as SOFT; C1 does not build it.
- **Per‑torrent cap resolution** — F8's domain; C1 composes global caps only.
- **`max-download-limit` / `max-upload-limit`** (per‑torrent, non‑global) — F8's domain.
- **Auto‑tune / heuristics** — no.
- **Profile inheritance chains** — F9 v2.
- **The contributor's UI** — F4/F19/F25 supply their own UIs; C1's popover is a read‑only display.

### 1.3 Pre‑flight gates (blocking)

| ID | Gate | Fail behaviour |
|---|---|---|
| **P‑81‑01** | 0.80 artifacts compile; suite 1781+ green; ledger matches | Block |
| **P‑81‑02** | `changeGlobalOption` accepts `max-overall-upload-limit`, `max-overall-download-limit`, `max-concurrent-downloads` with read‑back (already proven in 0.78, confirm) | Block |
| **P‑81‑03** | F7's `GlobalApplier` accepts a resolver‑produced apply with `cause=resolver` — new seam; small patch to `GlobalApplier` (no behavior change for user‑initiated applies) | Block |
| **P‑81‑04** | F9's active profile can expose its caps via a new `ProfileService.GetActiveCaps()` method (no change to F9's apply path); F9's `FeatureFlags.UseCapResolver` flag exists and defaults `true` | Block F9 coexistence |
| **P‑81‑05** | F5's queue slot math can read `effective_caps.max_concurrent_downloads` — small patch to `QueueSlotCalculator`, no behavior change | Block F5 integration |
| **P‑81‑06** | **R‑80‑01 environmental condition named in `TASK-0.80/flake/R-80-01/observed.md`; confirm the condition does not affect C1's test suite** (cap‑resolver tests are deterministic unit tests + the loopback seeder fixture) | If R‑80‑01 is a nondeterminism that could affect C1's suite, re‑open and fix; if it is probe‑specific, proceed |
| **P‑81‑07** | `SyntheticContributorProvider` test API exists and unit pin proves a test can register, emit, and observe composition | Block synthetic DPs |
| **P‑81‑08** | The `0 = no contribution vs 0 = no ceiling` distinction is captured in `ContributionSemantics.cs` with one unit pin per case | Block; this is the semantic correctness core |
| **P‑81‑09** | Debouncing is testable with a fake clock (I/O‑free) — 5 s stable → emit; oscillating → no emit | Block debouncing pins |

All results journaled `caps.capability{change_global_live, global_applier_seam, f9_flag, f5_reader, synthetic_api, semantics, debounce_clock}`.

---

## 2. Verified facts, prior‑task dependencies, and the resolution algorithm

### 2.1 `changeGlobalOption` and read‑back (0.78)

F7's `GlobalApplier` already handles this: batching, read‑back, normalization (`50K → 51200`), drift_detected, revert. The resolver reuses this; no new applier.

### 2.2 `max-overall-upload-limit=0` means unrestricted in aria2

The manual: `0` disables the limit. The resolver's **final** applied value is either `0` (unrestricted) or a positive number. The resolver never applies `0` as a "no‑op" — it applies `0` when the effective is genuinely unrestricted.

### 2.3 `max-concurrent-downloads` requires ≥ 1

aria2 requires `max-concurrent-downloads ≥ 1`. The resolver floors at 1. When no contributor constrains and user explicit is 0, the resolver returns the aria2 default (5 on the bundled build). Journal `caps.floor_applied{reason=min_1}` when floor fires.

### 2.4 The min‑of‑constraints algorithm (per option)

For `max-overall-upload-limit` and `max-overall-download-limit`:

```
Inputs:
  U = HARD contributor value  (0 = no ceiling)
  P = profile MEDIUM value    (0 = no contribution)
  S = scheduler MEDIUM value  (0 = no contribution)
  R = rules MEDIUM value      (0 = no contribution)
  D = deadline MEDIUM value   (0 = no contribution; only when F19 deadline is active)
  L = latency SOFT value      (0 = no contribution; can only lower)
  W = watchdog SOFT value     (0 = no contribution; can only lower)

1. medium_candidates = [v | v in (P, S, R, D) if v > 0]
   medium_min = min(medium_candidates) if medium_candidates else 0

2. soft_candidates = [v | v in (L, W) if v > 0]
   soft_min = min(soft_candidates) if soft_candidates else 0

3. combined =
     if medium_min == 0 and soft_min == 0  → 0
     elif medium_min == 0                   → soft_min
     elif soft_min == 0                     → medium_min
     else                                   → min(medium_min, soft_min)

4. final =
     if U > 0:
       if combined == 0  → U
       else              → min(combined, U)
     else                → combined

5. final == 0 → unrestricted (apply max-overall-*=0)
   final > 0  → apply max-overall-*=final
```

**Binding contributor** = the one whose value equals the final (ties broken by priority class: HARD > MEDIUM > SOFT; ties within class broken by earliest timestamp). The popover highlights all contributors whose value equals the binding value — ties are shown, not hidden.

For `max-concurrent-downloads`:

```
Inputs:
  U = HARD user explicit  (0 = no ceiling)
  P = profile MEDIUM      (0 = no contribution)
  S = scheduler MEDIUM    (0 = no contribution)
  W = watchdog SOFT       (0 = no contribution; watchdog can lower -j)

1. candidates = [v | v in (P, S, W) if v > 0]
   combined_min = min(candidates) if candidates else 0

2. if U > 0:
     if combined_min == 0  → final = U
     else                  → final = min(combined_min, U)
   else:
     final = combined_min

3. if final == 0:
     final = getGlobalOption(max-concurrent-downloads)   // aria2 current/default, typically 5
     journal caps.default_applied{reason=no_contributor}

4. if final < 1:
     final = 1
     journal caps.floor_applied{reason=min_1}
```

**Latency (L) does not contribute to `-j`** — it is a bandwidth controller; its lever is `max-overall-*`, not `-j`. The resolver ignores any L contribution for `-j` and journals `caps.ignored_contributor{source_id=latency, option=max-concurrent-downloads}` if a latency provider tries to contribute to `-j`.

### 2.5 Semantics — the `0` distinction (§0 instruction 6)

| Source | Value 0 means |
|---|---|
| HARD (user explicit) | no ceiling (unrestricted) |
| MEDIUM (profile/scheduler/rules/deadline) | does not contribute |
| SOFT (latency/watchdog) | does not contribute |
| `max-concurrent-downloads` from any source | does not contribute (0 is not a valid `-j`) |

`ContributionSemantics.cs` centralizes this and is the single source of truth for the algorithm. Unit pin `Semantics_ZeroDistinction` proves each row.

### 2.6 Debouncing

- **HARD change:** emit immediately if `new_effective != last_applied`. No stability window. Rationale: user explicit actions are intentional; latency from a click to apply must be minimal.
- **MEDIUM/SOFT change:** compute `new_effective`. If `new_effective == last_applied`, no‑op. If different, hold. If the value remains stable for 5 s (checked on a 500 ms tick), emit. If a new value arrives within the 5 s window, reset the timer (debounce, not throttle). Journal `caps.debounce_hold{candidate_value, elapsed_ms}` on each new candidate that starts or resets a timer, and `caps.applied{previous, new, cause, debounce_s}` on emission.
- **Timer is per‑option.** `max-overall-upload-limit` and `max-overall-download-limit` can have independent debounce states.
- **Stability after crash.** The 5 s window is not persisted; on restart, if a MEDIUM contributor is currently in a stable state, it re‑emits after 5 s and applies if different. This is safe because the last‑applied value is persisted; if `getGlobalOption` matches the persisted value, no emission.

### 2.7 Applying via F7's `GlobalApplier`

```
resolver_effective_changed(new_effective, cause):
    Gate.TryAction(apply_resolved_cap)
      → on allow: GlobalApplier.Apply(option, new_effective, cause=resolver)
        → changeGlobalOption
        → getGlobalOption read-back
        → if read-back matches: journal settings.global_applied{option, intended, read_back, cause=resolver, contributors[]}
                                persist last_applied_effective
        → if read-back mismatches: journal settings.global_applied{status=drift_detected}
                                  resolver does not revert (F7 handles drift)
      → on deny: journal gate.decision{allowed=false, reason, action=apply_resolved_cap}
                 do not update last_applied
```

### 2.8 Crash recovery

`last_applied_effective{option}` persisted in `settings.db`. On resolver start:
1. Read `getGlobalOption` for each option
2. Compare to `last_applied_effective`
3. If matches → no‑op
4. If differs → journal `caps.reconciled{option, last_applied, actual_on_engine, resolution=reapplied|accepted}`; apply `last_applied_effective` if the resolver is the source of truth, or accept the engine value if a user action outside Gannet changed it (detected via `settings.drift` from F7)

### 2.9 F9 coexistence

When `FeatureFlags.UseCapResolver=true` (default):
- F9 `ProfileSwitcher` **skips** its own `GlobalApplier` call for the three global cap options
- F9 still snapshots and rolls back for other options
- F9 registers as MEDIUM contributor via `ProfileCapContributorProvider`
- Journal: `settings.profile_switched{...}` without `settings.global_applied` for caps; resolver emits `caps.applied{cause=profile_switch}`

When `FeatureFlags.UseCapResolver=false` (backwards compat only):
- F9 behaves as it did in 0.79
- Resolver does not register F9 as a contributor for caps
- Reserved for regression testing only; default is `true`

### 2.10 F5 integration

`QueueSlotCalculator.FreeSlots(engineSnapshot, maxConcurrent)` currently takes `maxConcurrent` from `getGlobalOption`. Change to read `CapResolver.GetEffectiveCaps().MaxConcurrentDownloads.Value` first, fall back to `getGlobalOption` if resolver is disabled. The slot bar in the queue view shows the effective `-j` value and, when the effective differs from the user explicit, a small `(adaptive)` chip. The chip hover opens the effective‑cap popover.

### 2.11 Per‑torrent interaction

The resolver composes **global** caps only. Per‑torrent `max-upload-limit`, `max-download-limit`, and any other F8 override is not touched and not read by the resolver's algorithm. The popover shows per‑torrent context as informational:
- If torrent has `max-upload-limit` Set by user → "This torrent: 1M (Set, user) — independent of global cap"
- If Locked → "This torrent: 1M (Locked, user) — independent of global cap"
- If Inherit → "This torrent: inherits global (no override)"

The resolver never modifies per‑torrent values. The F8 Locked invariant is preserved by construction.

### 2.12 R‑80‑01 environmental condition

Per the 0.80 closure, `R‑80‑01` is CLOSED‑ENVIRONMENTAL with the specific condition named in `TASK-0.80/flake/R-80-01/observed.md`. P‑81‑06 requires confirming that condition does not affect C1's test suite. C1's tests are deterministic units + the loopback seeder fixture from 0.76/0.77, so the flake condition should not surface here. If it does, re‑open and fix.

---

## 3. Implementation phases

**R0 — Pre‑flight.** Probe P‑81‑01…09; persist `caps.capability{...}`. Exit: all green.

**R1 — Contributor API and resolver core.**
- `Gannet.Core/Caps/CapContributor.cs` — data model
- `Gannet.Core/Caps/ContributorPriorityClass.cs` — enum
- `Gannet.Core/Caps/ICapContributorProvider.cs` — interface
- `Gannet.Core/Caps/EffectiveCaps.cs` — resolution result
- `Gannet.Core/Caps/ContributionSemantics.cs` — the `0` distinction, per §2.5
- `Gannet.Core/Caps/CapResolver.cs` — the algorithm, per §2.4; provider registry; event emission
- `Gannet.Core/Caps/CapResolverStore.cs` — `last_applied_effective` persistence (SQLite, `settings.db`)
- `Gannet.Core/Caps/Debouncer.cs` — per‑option 5 s stability, injectable clock
- `Gannet.Core/Caps/UserExplicitCapProvider.cs` — HARD from settings store
- `Gannet.Core/Caps/SyntheticContributorProvider.cs` — test API
- Exit: unit pins for algorithm + semantics + debounce.

**R2 — F7 seam.**
- `GlobalApplier.Apply` accepts `cause` parameter; new `ResolverCapApplied` path; no behavior change for user‑initiated applies
- Exit: unit pin `GlobalApplier_AcceptsResolverCause`; integration pin `ResolverApply_ReadBackMatches`.

**R3 — F9 coexistence.**
- `ProfileService.GetActiveCaps()` exposes the active profile's caps
- `ProfileCapContributorProvider` reads via `ProfileService`; registered at resolver start
- F9 `ProfileSwitcher` checks `FeatureFlags.UseCapResolver` and skips its own `GlobalApplier` for the three cap options when true
- Exit: unit pins for F9 skip; integration pin `ProfileSwitch_ResolverAppliesCap`; DP‑81‑04.

**R4 — Crash recovery and reconciliation.**
- On resolver start: read `getGlobalOption`; compare to `last_applied_effective`; reconcile per §2.8
- Journal `caps.reconciled{...}` when a mismatch is found and resolved
- Exit: unit pin for recovery; DP‑81‑12.

**R5 — F5 integration.**
- `QueueSlotCalculator` reads `CapResolver.GetEffectiveCaps().MaxConcurrentDownloads` when available
- Slot bar shows effective `-j` value + `(adaptive)` chip when resolver‑driven
- Exit: unit pin for slot math; DP‑81‑10.

**R6 — Popover UI.**
- `Gannet.Shell/ViewModels/EffectiveCapsPopoverViewModel.cs`
- `Gannet.Shell/Views/EffectiveCapsPopover.xaml` — per‑option section (upload, download, `-j`), each with HARD/MEDIUM/SOFT contributors listed, binding highlighted, ties shown, forward notes for unbuilt consumers
- Per‑torrent section (when opened from a torrent row) shows Set/Locked/Inherit context, never editable from the popover
- Entry points: settings tab (global view), queue slot bar chip, torrent row overflow menu
- Exit: DP‑81‑01, DP‑81‑02, DP‑81‑03.

**R7 — Redaction.**
- `reason_string` sanitizer at registration; URLs reduced to scheme+host+port; query rejected
- Journal never contains a full tracker URL or passkey from a contributor
- Exit: DP‑81‑13.

**R8 — Evidence, soak, report.**
- 30‑min soak with oscillating synthetic contributors (1M ↔ 2M every 500 ms) → verify no `changeGlobalOption` storms (≤ 2 applies per 10 s due to debounce), CPU < 1 %, RPC < 50 KB/s
- Redaction byte scan
- V‑80 closure carryover (none expected, but check)
- Report

---

## 4. Core / Shell / UI change list

| Layer | File | Change |
|---|---|---|
| Core | `Caps/CapContributor.cs`, `ContributorPriorityClass.cs`, `ICapContributorProvider.cs`, `EffectiveCaps.cs`, `ContributionSemantics.cs`, `CapResolver.cs`, `CapResolverStore.cs`, `Debouncer.cs`, `UserExplicitCapProvider.cs`, `SyntheticContributorProvider.cs` | New |
| Core | `Caps/ResolverFeatureFlags.cs` | New — `UseCapResolver=true` |
| Core | `Settings/GlobalApplier.cs` | Accept `cause=resolver`; no behavior change for user applies |
| Core | `Settings/ProfileService.cs` | Add `GetActiveCaps()` |
| Core | `Settings/ProfileSwitcher.cs` | Skip direct `GlobalApplier` for caps when `UseCapResolver=true`; register via provider |
| Core | `Queue/QueueSlotCalculator.cs` | Read effective `-j` from resolver when available |
| Core | `Journal/JournalEvent.cs` kinds | Add `caps.contributor_registered/updated/unregistered`, `caps.computed`, `caps.debounce_hold`, `caps.applied`, `caps.floor_applied`, `caps.default_applied`, `caps.reconciled`, `caps.contributor_rejected`, `caps.capability`, `caps.task` |
| Shell | `ViewModels/EffectiveCapsPopoverViewModel.cs`, `Views/EffectiveCapsPopover.xaml` | New |
| Shell | Settings tab | "Effective" column on cap rows; click opens popover |
| Shell | Queue slot bar | `(adaptive)` chip when resolver‑driven |
| Shell | Torrent row overflow menu | "Show effective caps" item |
| Tests | `Gannet.Core.Tests/Caps/*`, `Integration/Caps/*` | New |

---

## 5. Unit pins (full name list)

```
Semantics
  Semantics_ZeroDistinction_HardIsNoCeiling
  Semantics_ZeroDistinction_MediumIsNoContribution
  Semantics_ZeroDistinction_SoftIsNoContribution
  Semantics_ZeroDistinction_MaxConcurrentIsNoContribution
  Semantics_NegativeValueRejected

ResolverAlgorithmUploadDownload
  Resolver_NoContributorsEffectiveUnrestricted
  Resolver_OnlyMediumMin
  Resolver_OnlySoftMin
  Resolver_BothMediumAndSoftMin
  Resolver_HardCeilingAppliesBelowCombined
  Resolver_HardCeilingDoesNotRaiseAboveCombined
  Resolver_SoftCannotRaiseAboveMedium
  Resolver_SoftLowerThanMediumBinds
  Resolver_BindingContributorSelectedHighestPriorityOnTie
  Resolver_TieShowsAllContributorsAtBindingValue
  Resolver_ExpiredContributorExcluded
  Resolver_UnregisteredContributorExcluded

ResolverAlgorithmMaxConcurrent
  ResolverMaxConcurrent_NoContributorsReturnsDefault
  ResolverMaxConcurrent_HardCeiling
  ResolverMaxConcurrent_LatencyIgnoredJournalsSkipped
  ResolverMaxConcurrent_WatchdogLowers
  ResolverMaxConcurrent_FloorAtOne
  ResolverMaxConcurrent_WatchdogAndSchedulerCompose

Debounce
  Debounce_HardImmediateNoStabilityWindow
  Debounce_MediumHeldFiveSeconds
  Debounce_SoftHeldFiveSeconds
  Debounce_ResetOnNewCandidateWithinWindow
  Debounce_NoEmitWhenEffectiveUnchanged
  Debounce_PerOptionIndependentTimers
  Debounce_ClockInjectable

ApplyPath
  Apply_GoesThroughGate
  Apply_RefusedByCooldownNoEngineCall
  Apply_ReadBackMatchJournalsApplied
  Apply_ReadBackMismatchJournalsDriftDetectedNotReverted
  Apply_PersistsLastAppliedEffective
  Apply_UnrestrictedAppliesZero

CrashRecovery
  Recovery_OnStartMatchedNoOp
  Recovery_OnStartMismatchReapplies
  Recovery_OnStartMismatchAcceptedIfUserChangedOutside
  Recovery_JournaledReconciled

ContributorLifecycle
  Lifecycle_RegisterUnregisterEmitsEvents
  Lifecycle_UpdateEmitsChange
  Lifecycle_ExpiredAutoUnregistered
  Lifecycle_ReasonStringSanitizedAtRegistration
  Lifecycle_QueryStringInReasonRejected
  Lifecycle_TrackerUrlReducedToSchemeHostPort

F9Integration
  F9_SkipsDirectApplyWhenUseCapResolverTrue
  F9_DirectApplyWhenUseCapResolverFalse
  F9_RegistersAsMediumContributor
  F9_ProfileSwitchEmitsResolverApplied

F5Integration
  F5_SlotCalculatorReadsEffectiveMaxConcurrent
  F5_SlotCalculatorFallsBackToRawWhenResolverDisabled
  F5_AdaptiveChipShownWhenEffectiveDiffersFromUser

PerTorrentInteraction
  PerTorrent_NeverReadByResolver
  PerTorrent_NeverModifiedByResolver
  PerTorrent_LockedPreservedAcrossCapChange
  PerTorrent_PopoverShowsContext

Redaction
  Redaction_NoPasskeyInResolverJournal
  Redaction_NoTrackerQueryInContributorReason
  Redaction_NoRpcSecretInCapEvents
```

---

## 6. DeskPet DP matrix (DP‑81‑01 … DP‑81‑15)

Each ID: DeskPet performs the action; record screenshot, redacted journal slice, RPC log‑tap under `docs/evidence/TASK-0.81/deskpet/DP-81-xx/`. **DPs marked SYNTHETIC use the test harness** (registering `SyntheticContributorProvider`) because the underlying consumer (F4/F18/F19/F25) is not built; the popover reading is still captured by DeskPet.

**DP‑81‑01 (UI) — Popover shows HARD/MEDIUM/SOFT contributors with binding highlighted.**
DeskPet: set user explicit `max-overall-upload-limit=2M` via Settings; enable `Metered` profile (MEDIUM=1M); register a synthetic SOFT contributor at 500K via test seam; open the effective‑cap popover on upload.
Expected: contributors listed HARD=2M (no ceiling binding — waiting), MEDIUM=1M, SOFT=500K; binding highlighted = SOFT=500K; effective shown = 500K; forward note "scheduler, rules, latency, watchdog will appear when their features ship." Journal: `caps.computed{effective=524288, binding=SOFT=500K, contributors[]}`.

**DP‑81‑02 (SYNTHETIC) — User explicit is a ceiling, not a value.**
Synthetic MEDIUM=3M, user explicit=2M, no SOFT. Effective = 2M. Popover: HARD=2M binding; MEDIUM=3M not binding (reason "above ceiling"). Journal `caps.computed{effective=2097152, binding=HARD}`.

**DP‑81‑03 (SYNTHETIC) — SOFT cannot raise above MEDIUM.**
Synthetic MEDIUM=2M, synthetic SOFT=4M. Effective = 2M. Popover: MEDIUM=2M binding; SOFT=4M shown with "not binding (higher than min)". Journal confirms.

**DP‑81‑04 (UI) — F9 profile switch flows through resolver.**
DeskPet: switch profile from `Full Speed` to `Metered / Low Bandwidth` (which sets upload=1M). Assert with `UseCapResolver=true`.
Expected: F9 does **not** emit its own `settings.global_applied` for caps; resolver emits `caps.applied{cause=profile_switch, previous=0, new=1048576}`. `getGlobalOption` read‑back confirms 1M. `settings.profile_switched` present. Popover on upload shows MEDIUM=1M as binding.

**DP‑81‑05 (SYNTHETIC) — `max-concurrent-downloads` floor at 1.**
Synthetic MEDIUM=0, user explicit=0 (unrestricted). Effective = aria2 current/default (5). Register synthetic MEDIUM=0 → still 5. Register synthetic MEDIUM=1 → effective = 1. Journal `caps.floor_applied` if a contributor attempted 0 that would have floored.

**DP‑81‑06 (SYNTHETIC) — Latency ignored for `-j`.**
Register synthetic latency provider (PriorityClass=SOFT, source_id="latency") that contributes `MaxConcurrentDownloads=2`. Effective `-j` = 5 (default). Journal `caps.ignored_contributor{source_id=latency, option=max-concurrent-downloads}`. Popover on `-j` shows "latency does not constrain this option."

**DP‑81‑07 (SYNTHETIC) — Debounce on MEDIUM oscillation.**
Synthetic MEDIUM oscillates 1M ↔ 2M every 500 ms for 20 s. Assert: ≤ 2 `changeGlobalOption` calls over the 20 s (settles after 5 s stability); `caps.debounce_hold` journaled on each reset; no `caps.applied` until stable.

**DP‑81‑08 (SYNTHETIC) — HARD immediate apply.**
Synthetic MEDIUM stable at 2M; user explicit changes from 3M to 1M via Settings. Assert: effective changes immediately (no 5 s hold); `caps.applied{cause=HARD, debounce_s=0}`.

**DP‑81‑09 (SYNTHETIC) — `0 = unrestricted` for HARD.**
Synthetic MEDIUM=1M; user explicit=0. Effective = 1M (MEDIUM binds). Remove synthetic → effective = 0. Change user explicit to 2M with no other contributors → effective = 2M. Change user explicit back to 0 → effective = 0. Journal tracks each transition.

**DP‑81‑10 (UI) — F5 queue slot bar shows effective `-j`.**
DeskPet: with `-j=5` default, register synthetic MEDIUM `-j=2` via test seam. Open queue view.
Expected: slot bar shows `active_downloads=0/2`; `(adaptive)` chip present with hover → popover showing MEDIUM=2 binding; unregister synthetic → slot bar back to `0/5`, chip disappears. Journal `caps.applied` fires when the resolver emits.

**DP‑81‑11 (UI) — Per‑torrent Locked preserved across cap change.**
DeskPet: set per‑torrent `max-upload-limit=500K` Locked on torrent A; change user explicit global to 2M, then to 1M via Settings.
Expected: A remains 500K throughout; popover on the torrent shows "This torrent: 500K (Locked, user) — independent of global cap"; no apply touches A; Journal has no F8 mutation events for A.

**DP‑81‑12 (SYNTHETIC) — Crash recovery reconciliation.**
Start with effective upload=1M applied; kill Gannet; manually change engine upload to 2M via raw RPC; restart Gannet.
Expected: resolver start reads `getGlobalOption=2M`, compares to persisted `last_applied=1M`, detects mismatch. If F7 drift detector already flagged it, resolver journals `caps.reconciled{resolution=accepted}` (user changed outside). If not, resolver reapplies 1M and journals `caps.reconciled{resolution=reapplied}`. Both paths tested.

**DP‑81‑13 (SYNTHETIC) — Reason string sanitization.**
Register synthetic contributor with `reason_string="test ?passkey=SECRET"`. Assert: registration rejected with `caps.contributor_rejected{reason=unsafe_reason_string}`; nothing applied. Register with `reason_string="http://tracker.example.com/announce?key=SECRET"` → sanitized to `http://tracker.example.com:80` before storage; popover shows sanitized. Byte scan of journal DB confirms zero `SECRET`, `passkey`, `rpc-secret`, `?`, `&tr=`.

**DP‑81‑14 (UI) — Forward notes for unbuilt consumers.**
DeskPet: open popover with only HARD+MEDIUM+SOFT synthetic present (no real F4/F19/F25 contributors).
Expected: popover lists current contributors + "scheduler, rules, latency, watchdog will appear when their features ship" (or per‑consumer forward notes as applicable). Clear affordance that these are expected future contributors, not silent absence.

**DP‑81‑15 (UI) — Settings "Effective" column click‑through.**
DeskPet: open Settings tab; click the "Effective" value of `max-overall-upload-limit`.
Expected: popover opens with contributor list; binding highlighted; HARD shown; per‑torrent section if opened from a torrent row; no auto‑fix, no editable controls in the popover.

### V‑80 carryover

Confirm V‑80 items remain closed (DP‑80‑13 resource budget, 7 DPs' `observed.md`). No new V‑81 work expected unless a DP surfaces one.

---

## 7. DeepSeek collaboration protocol

Same as prior tasks. **Before:** send script + expected sequence; ask for the assertion that fails if behavior is wrong; add a negative case if none. **After:** send redacted slice; ask which event is missing; verify against the manual. **On failure:** classify first (resolver algorithm / semantics / debounce / Gate / F7 applier / F9 coexistence / F5 integration / engine version), then fix. **Access:** read‑only. Never send raw magnet URIs, `tr` queries, `rpc-secret`, or peer IPs. **Record:** transcripts under `docs/evidence/TASK-0.81/deepseek/`; one `deepseek.review{claim, manual_check, decision}` per exchange.

**Two DeepSeek exchanges anticipated:**
- Pre‑run: send DP‑81‑02 (HARD ceiling) and the expected sequence; ask "which single assertion fails if the algorithm used `combined` directly without the HARD ceiling step?" The answer should name the case where `combined=3M` and `U=2M` produce 3M instead of 2M.
- Post‑run: send the redacted DP‑81‑07 (debounce) slice; ask which event is missing if the debouncer throttled instead of debounced. The answer should distinguish "one apply after 5 s" from "applies every 5 s while oscillating."

---

## 8. Evidence paths

```
docs/specs/TASK-0.81-SPEC.md
docs/evidence/TASK-0.81/
  RESULTS.md
  build/                     ← 0/0, getVersion, capability probe, pre-post-grep.txt
  unit-tests/                ← trx + log, counts, new pin names
  integration/               ← resolver composition, F9 skip, F5 slot math, crash recovery
  deskpet/DP-81-01/ … DP-81-15/   ← action.md, expected.md, observed.md, screenshots, journal slice, RPC log-tap (SYNTHETIC DPs: harness command + journal + popover screenshot)
  caps-samples/              ← resolution logs, contributor registry state, last_applied_effective
  journal-samples/           ← export + byte-scan proof
  soak/DP-81-SOAK/           ← oscillating contributor chart + apply count + CPU/RPC
  deepseek/                  ← transcripts + decisions
  ledger.md                  ← carried from 0.80 + new residuals
docs/evidence/TASK-0.73/validation-live/     ← V-73.1 continues
MASTER-INDEX.md              ← add TASK 0.81 row (re-confirm 0.72–0.80)
ROADMAP.md / CHANGELOG.md
```

Evidence rule unchanged: missing `observed.md` = test did not run. For SYNTHETIC DPs, the `observed.md` must include the harness command and the resulting journal slice, not just the popover screenshot.

---

## 9. Parallel streams

**V‑73.1** (public DHT) — continue; remains FORWARD unless the environment reaches a public swarm.

**V‑80** — confirm closure carryover; no new items expected.

**V‑81** — the oscillating soak plus any residuals that surface from C1.

**P‑81‑06 flake check** is pre‑flight, not parallel.

---

## 10. Residual ledger (carried into 0.81)

```
R-73-01 FORWARD (public DHT — genuinely environment-bound)
R-76-04/05/06 FORWARD (admin-blocked VHD/hosts/adapter)
R-77-03 OPEN (T3 caveat — owner acceptance carried from 0.79)
R-80-01 CLOSED-ENVIRONMENTAL (condition named in TASK-0.80 flake evidence)
R-81-01 … (new if any)
```

Expected after 0.81: `R‑73‑01`, `R‑76‑04/05/06`, `R‑77‑03` unchanged; `R‑80‑01` re‑verified unaffected by C1's suite; new residuals only if the resolver's behavior produces them.

---
