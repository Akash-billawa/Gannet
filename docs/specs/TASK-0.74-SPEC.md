**TASK 0.74 — Per‑Torrent Overrides (F8) — Authoritative Specification**

**Feature choice and rationale (recorded for the loop):** F8 is chosen over F1, F2, F5, F7 because it is the only remaining **READY** feature (no trap must be fixed first), and it is the natural successor to the resolver: the resolver already pins `dir` at add time and composes the option set; F8 turns that into a proper override store with lineage, receipts, and drift. It also lays the store that **F7 (Live Settings)**, **F9 (Profiles)**, and **F11 (Rollback)** will consume, so building it now avoids three rework rounds later. F2 remains blocked on T1/T3 and is deferred. F5 (Queue) is deferred because it re‑opens T3, which needs the F2 Gate path to prove first. F7 is deferred because it depends on F8's store being correct.

**Carried decisions:**
- **D‑73‑01, D‑73‑02, D‑73‑03** accepted.
- **Owner accepted TASK 0.73 (updated)** per standing instruction; **R‑73‑03** soak is closing in the background; **R‑73‑01 / R‑73‑02** are declared FORWARD and close via **Parallel Validation Stream V‑73** (§9) which runs alongside this task — not after it.

---

## 0. Agent operating instructions

1. **Use the DeskPet tool for every manual test in §6.** DeskPet performs the UI actions (open override panel, switch Inherit/Set/Locked, edit value, open receipt, open drift popover) and captures screenshots; you assert against the Journal, the `overrides` store, the engine read‑back, and the timeline. RPC‑only checks are not a substitute for a DeskPet ID.
2. **Use DeskPet to chat with DeepSeek.** DeepSeek is your guide for test design and log interpretation, never a source of truth about aria2. Follow §7.
3. **Do not stop until the user says stop.** On a failed test: journal `override.task{test_id, outcome=fail}`, classify (§7), open a fix sub‑task, continue to the next test. Keep regression and evidence polish running during the handshake wait.
4. **This is the second mutating feature.** Every override change, drift re‑apply, and Locked change goes through the T0.71 `TorrentActionGatePolicy`: cool‑down, daily cap, circuit breaker, private‑torrent AskFirst, never delete payload. Journal `gate.decision{action, allowed, reason, contributors}` for every attempt including refusals.
5. **Hard invariants unchanged:** never delete payload or `.aria2`; **a `Locked` override is never changed by any automatic system** — including the healer, scheduler, rules, controller, or watchdog; never store a passkey, tracker query, or raw magnet URI; never mutate outside the Gate; **never change a path option (`dir`, `out`, `index-out`) on an active download** — the store may hold the value, but the apply is refused and routed to next‑add or to Storage Manager (F20).

---

## 1. Exact scope

### 1.1 In scope

| Area | Deliverable |
|---|---|
| **Override store** | `overrides` table keyed by `(identity_key, option_name)` with `mode ∈ {Inherit, Set, Locked}`, `value`, `source`, `set_at`, `expires_at`, `reaadm_id` FK, `identity_kind ∈ {bt_infohash, http_uri_dir_hash}` |
| **Identity key** | BT: `bt:<infohash_hex>`; HTTP: `http:<sha256(scheme://host:port/path + dir)>` — established now so HTTP overrides land in F7 without schema migration |
| **Option classification table** | Every option used by the 25 features classified into **LIVE** (six live per‑torrent + live global list, safe on active), **RESTART‑RESUME** (non‑path; requires restart that resumes from control file), **RESTART‑FRESH** (path options: `dir`, `out`, `index‑out` — never applied to active; routed to next‑add or F20), **ADD‑ONLY** (options that only take effect at add time), **UNSUPPORTED** |
| **Add‑time composition** | Resolver's `MagnetAddComposer` and the plain `.torrent` add path both read the override store: `Set`/`Locked` options override defaults; `Inherit` means use effective global |
| **Apply semantics** | `Set`/`Locked` on a **running** torrent: LIVE → apply via `changeOption`; RESTART‑RESUME → **refused in 0.74** with journal `override.apply_deferred{reason=RESTART_RESUME_forward_to_F7}` and surfaced in the UI as “takes effect on next restart”; RESTART‑FRESH → **refused** with `override.apply_deferred{reason=RESTART_FRESH_forward_to_F20}` and “takes effect on next add”; ADD‑ONLY → “takes effect on next add”. |
| **Read‑back receipts** | Every successful apply does a `getOption` read‑back and journals `settings.applied{option, intended, read_back, status}`; the UI shows the receipt (option, intended, read‑back, status, message); “active” is never shown before read‑back |
| **Lineage** | Every effective value shown with its source: `Inherit(profile)` / `Inherit(global)` / `Set(user)` / `Locked(user)` / `Rule(name)` / `ResolverAtAdd(dir)`; popover lists contributing constraints (C1 forward hook, no resolver yet) |
| **Drift detection** | Periodic `getOption` for every `Set`/`Locked` key **and** the seed options `seed-ratio`, `seed-time` (T8) compared to the store; drift → journal `settings.drift{option, expected, actual}`; auto re‑apply **only** for LIVE `Set` on public torrents; `Locked` and private torrents → Suggest |
| **Seed options explicit** | T8 enforced: `seed-ratio` and `seed-time` are always written explicitly at add; drift check covers them; the store never leaves `seed-ratio` implicit for Gannet‑managed torrents |
| **Locked semantics** | Locked value never changes without an explicit user unlock action (a Gate‑journaled `override.unlocked` event); healer, scheduler, rules, watchdog, controller all read `Locked` and skip; UI shows a lock badge and refuses bulk changes that would touch it |
| **HTTP identity key** | Established (schema + one unit test proving an HTTP override survives a GID change); HTTP override **UI** deferred to F7 |
| **UI** | Per‑torrent override panel: per‑option row with mode selector (Inherit / Set / Locked), value editor, lineage chip, receipt drawer, drift badge; “apply on restart” / “apply on next add” badges where deferred; no bulk apply in 0.74 |
| **Tests/evidence** | Unit + integration + 16 DeskPet IDs + completion report |

### 1.2 Out of scope (forward references, each journaled once at task start as a `task.forward_ref`)

- **Live Settings (F7)**: global live settings surface, RESTART‑RESUME and RESTART‑FRESH *apply paths*, “apply to running torrents” with the count. F8 refuses those applies on active downloads.
- **Profiles (F9)**, **Rollback (F11)** — separate tasks. F8 stores enough snapshot data (the override row) to support them later.
- **Effective Caps Resolver (C1)** — F8 lineage shows `contributors=[]` with a forward note; the actual min‑of‑constraints resolver lands with F4/F9.
- **Storage Manager (F20)** — path‑moving for RESTART‑FRESH overrides lives there; F8 marks the option as “takes effect on next add”.
- **Rules engine (F18)**, **Scheduler (F19)**, **Watchdog (F25)** — F8's drift is read‑only against them; their influence on effective values lands with C1.
- **HTTP override UI** — schema and one survival test only.
- **Global overrides** — F8 is per‑torrent only.
- **Bulk apply** — F7.

### 1.3 Pre‑flight IDs (blocking)

| ID | Check | Fail behaviour |
|---|---|---|
| **P‑74‑01** | 0.73 artifacts compile; resolver and Observer/Journal runtime green; DP‑73‑01/07/09/14/15/16 PASS | Block; journal `task.blocked{reason=foundation_missing}` |
| **P‑74‑02** | Bundled `aria2c.exe` 1.37.0; `changeOption` accepts the six live per‑torrent options; `getOption` read‑back returns the exact value written for those six | Block; journal capability probe |
| **P‑74‑03** | `getGlobalOption` read‑back captures the effective **defaults** for every option the 25 features will touch: `seed-ratio` (default 1.0 per manual, confirmed on build), `seed-time` (default 0 = disabled), `max-overall-upload-limit`, `max-overall-download-limit`, `max-concurrent-downloads`, `bt-stop-timeout` (0 = disabled), plus `follow-torrent` (default true on build per 0.73) | Block; store the snapshot as `settings.applied` baseline in evidence |
| **P‑74‑04** | The `identity_key` hash function is unit‑tested for both BT (`bt:<infohash_hex>`) and HTTP (`http:<sha256(scheme://host:port/path \| dir)>`) with a fixed vector | Block; schema cannot be locked until the key function is stable |
| **P‑74‑05** | DPAPI round‑trip for the overrides store *value* field (values may include paths, ratios — some may be considered sensitive by users) | Block; if DPAPI is not applied to values, note it as a forward risk but do not block |

All results journaled as `override.capability{engine_version, defaults_snapshot, identity_key_vector}`.

---

## 2. Verified aria2 facts this task depends on

**2.1 The six live per‑torrent `changeOption` options** are the ones the manual specifies as valid while a download is active: `bt-max-peers`, `bt-request-peer-speed-limit`, `bt-remove-unselected-file`, `force-save`, `max-download-limit`, `max-upload-limit`. Any **other** option on an active download is accepted only since **1.36.0** and triggers a restart‑to‑apply. F8 does **not** exploit restart‑to‑apply for RESTART‑RESUME (that is F7); F8 refuses on active.

**2.2 Path options (`dir`, `out`, `index‑out`) on an active download restart it from zero and orphan partial files** (T2 class field report). F8 **never** calls `changeOption` on these while active. The store holds the intended value; the apply is deferred to next add or to F20.

**2.3 `changeGlobalOption` live list** includes the six per‑torrent live options plus their global counterparts, but **excludes** `checksum`, `index-out`, `out`, `pause`, `select-file` — those non‑live globals apply to **new** downloads only. F8 does not implement `changeGlobalOption` at all (that is F7); the classification table records the fact so F7 inherits it.

**2.4 `seed-ratio` default is 1.0, `seed-time` default 0 (disabled)** (manual, and confirmed on the bundled build in P‑74‑03). A torrent added or re‑added without explicit seed options will stop at ratio 1.0 on its own. **T8 mitigation:** the add composer always writes `seed-ratio` and `seed-time` explicitly; the drift check covers them; the store never leaves `seed-ratio` implicit for Gannet‑managed torrents.

**2.5 `Locked` is a Gannet semantic, not an aria2 one.** aria2 has no concept of a protected option. F8 enforces Locked **in the Gate**: any automatic action that would change a Locked key is refused before reaching the engine. Journal the refusal with the contributor.

**2.6 Read‑back is not the same as applied.** `changeOption` returns success even when the engine silently clamps or rejects a value for the running state (e.g., `max-download-limit` on an active download that has already picked up a different accounting path). F8's receipt is: `getOption` returns the exact string written within 2 s of the `changeOption`; if the read‑back differs, the receipt is `status=drift_detected` and the store is reverted to the previous value pending user action.

**2.7 The resolver's `dir` at add time is the first `ADD‑ONLY` override.** F8 formalizes it: the `dir` row exists in the store with `mode=Set` (or `Locked` if the user pinned it) and `source=resolver_at_add`; the resolver's composer reads it; future re‑adds of the same infohash use the stored value without user input. This is what makes “Change directory” safe on a stopped torrent and truthful on an active one.

**2.8 `bt-tracker-interval` must stay 0** (T11); F8 enforces this via a store‑level validation: any attempt to set it to > 0 is rejected with `override.value_rejected{option=bt-tracker-interval, reason=tracker_rate_limit}` unless the user changes the config profile to explicitly opt in (which is a F7/F10 decision, not F8's).

**2.9 `bt-stop-timeout` must be non‑zero for any magnet add** (T6 mitigation, delivered in 0.73). F8's override panel warns when the user sets `bt-stop-timeout=0` on a torrent that has magnets: `override.warning{option=bt-stop-timeout, reason=metadata_can_hang}`.

---

## 3. Implementation phases

### R0 — Pre‑flight and option classification table

Probe P‑74‑01…05. Persist `capability-probe.{md,json}`. Publish the classification table (`Gannet.Core/Overrides/OptionClassification.cs`) covering every option the 25 features touch, with the class value and a doc URL or manual section reference. The classification table is the single source of truth that F7, F9, F11, and F20 will read.

Exit: all P‑74‑* green; classification table covers every option named in the 25‑feature spec, with unit test `Classification_CoversAllFeatureOptions`.

### R1 — Override store and identity key

Deliverables:
- `Gannet.Core/Overrides/OverrideRow.cs` — `{identity_key, option_name, mode, value, source, set_at, expires_at?, reaadm_id, identity_kind}`
- `Gannet.Core/Overrides/OverrideStore.cs` — CRUD + mode transitions + `expires_at` semantics (`try-for-a-while` inherited from F8)
- `Gannet.Core/Overrides/IdentityKeyBuilder.cs` — `BuildBt(infohash)`, `BuildHttp(scheme, host, port, path, dir)`
- `Gannet.Core/Overrides/OverrideRepository.cs` — SQLite table `overrides`, `PRIMARY KEY (identity_key, option_name)`, index on `reaadm_id`, foreign key to `identity_map`
- Migration to the existing journal DB is additive: create table, no data migration on first run.

Exit: store round‑trip tests green; identity key vector test green (P‑74‑04); schema does not conflict with any 0.72/0.73 table.

### R2 — Read‑back receipts and Gate‑routed apply

Deliverables:
- `Gannet.Core/Overrides/OverrideApplier.cs` — the only path that calls `changeOption`
  - Refuses if option is RESTART‑RESUME / RESTART‑FRESH / ADD‑ONLY on an **active** download → journal `override.apply_deferred{reason, next_effect}`
  - Otherwise: `Gate.TryAction(apply)`, then `changeOption`, then `getOption` read‑back within 2 s
  - On read‑back match: `settings.applied{option, intended, read_back, status=applied}`
  - On read‑back mismatch: `settings.applied{status=drift_detected, intended, read_back}`, revert store value, journal `override.reverted{reason=read_back_mismatch}`
- `Gannet.Core/Overrides/OverrideReceipt.cs` — typed record consumed by UI

Exit: apply‑and‑read‑back tests green for each LIVE option; refusal tests green for each class; DP‑74‑02.

### R3 — Add‑time composition

Deliverables:
- `Gannet.Core/Overrides/AddOptionsBuilder.cs` — merges store `Set`/`Locked` over defaults for both the magnet path (integrates with `MagnetAddComposer`) and the `.torrent` path
  - Always writes `seed-ratio` and `seed-time` explicitly (T8)
  - Always writes `bt-stop-timeout` non‑zero for magnet adds (already enforced in 0.73)
  - Refuses to write `bt-tracker-interval > 0` (T11)
  - Refuses to write any `RESTART‑FRESH` option via `changeOption` — those are only composed at add time and only ever via this builder (never via `OverrideApplier`)

Exit: add composition tests green for both paths; DP‑74‑03, DP‑74‑05.

### R4 — Locked enforcement in the Gate

Deliverables:
- `Gannet.Core/Overrides/LockedOptionGuard.cs` — called by `Gate.TryAction` before allowing any automatic action (healer, scheduler, rules, controller, watchdog)
  - If the action would change a Locked key: `gate.decision{allowed=false, reason=locked, option, contributor=…}` and the action is refused
  - Only an explicit `override.unlock` user action (journaled) can make the key mutable again
- Read‑only API: `IOverrideStore.IsLocked(identity_key, option)` for the healer / scheduler / rules / controller / watchdog to consult before composing their own actions

Exit: locked‑enforcement tests green for every caller; DP‑74‑04, DP‑74‑08.

### R5 — Lineage and drift

Deliverables:
- `Gannet.Core/Overrides/LineageResolver.cs` — computes the effective value + `contributors[]` for a given `(identity_key, option_name)`
  - Precedence: `Locked(user) > Set(user) > Rule > Profile > Global > Default`
  - `contributors[]` currently is at most one entry per layer with a forward note `C1_forward` when more than one global constraint would compose
- `Gannet.Core/Overrides/DriftDetector.cs` — periodic (default 60 s, configurable) `getOption` for every `Set`/`Locked` key and for `seed-ratio`, `seed-time`
  - On drift: `settings.drift{option, expected, actual, source}`
  - Auto re‑apply **only** for LIVE `Set` on **public** torrents; `Locked` or private → `override.drift_suggested` (Suggest autonomy)
  - Drift on `seed-ratio` or `seed-time` is always journaled even if the store value already matches the engine — it indicates something outside Gannet changed the engine, which the user needs to know

Exit: drift detection with injected engine mutation green; DP‑74‑07, DP‑74‑10.

### R6 — UI (per‑torrent override panel)

Deliverables:
- `Gannet.Shell/ViewModels/OverridePanelViewModel.cs`
- `Gannet.Shell/Views/OverridePanel.xaml` — per‑torrent
- `Gannet.Shell/Views/OverrideReceiptDrawer.xaml` — receipt display
- `Gannet.Shell/Views/LineageChip.xaml` — `Inherit(profile)` etc.

Behaviour:
- Mode selector per row (Inherit / Set / Locked)
- Value editor with per‑option validation (e.g., `seed-ratio` ∈ [0, ∞) with the 0.0 = unlimited convention; `bt-tracker-interval` rejected when > 0 unless config profile opt‑in; `bt-stop-timeout` warning for magnets)
- Lineage chip next to each effective value
- Receipt drawer showing last `settings.applied` for the row
- Drift badge with “Re‑apply” (only when allowed by Gate) or “Accept actual” (writes a new `Set` value)
- Lock badge; unlock button is a Gate‑journaled `override.unlock`
- No bulk apply

Exit: DP‑74‑01, DP‑74‑02, DP‑74‑06, DP‑74‑08, DP‑74‑09, DP‑74‑11 visual checks.

### R7 — HTTP identity key (minimal)

Deliverables:
- `IdentityKeyBuilder.BuildHttp(...)` unit‑tested against a fixed vector
- One integration test proving an HTTP override row survives a simulated GID change (`http:<hash>` key is stable across re‑add)
- No HTTP UI in this task; the panel renders for BT only; HTTP rows are `visible=false` in the UI and forward‑referenced to F7

Exit: two tests green.

### R8 — Evidence, receipts, and report

Assemble the evidence tree (§8), run the DeskPet matrix (§6), post the report (§10), update MASTER‑INDEX / ROADMAP / CHANGELOG, close R‑73‑03 in the ledger (it should already be closed by soak completion), and declare R‑73‑01 / R‑73‑02 still FORWARD (closed via §9 Parallel Validation Stream V‑73 in a follow‑up task; **do not mark them closed in this report unless V‑73 has already run**).

---

## 4. Core / Shell / UI change list

| Layer | File | Change |
|---|---|---|
| Core | `Overrides/OptionClassification.cs` | New — classification table |
| Core | `Overrides/OverrideRow.cs`, `OverrideStore.cs`, `OverrideRepository.cs`, `IdentityKeyBuilder.cs` | New |
| Core | `Overrides/OverrideApplier.cs`, `OverrideReceipt.cs` | New |
| Core | `Overrides/AddOptionsBuilder.cs` | New — integrates with `MagnetAddComposer` |
| Core | `Overrides/LockedOptionGuard.cs` | New — consulted by `TorrentActionGatePolicy` |
| Core | `Overrides/LineageResolver.cs`, `DriftDetector.cs` | New |
| Core | `Resolver/MagnetAddComposer.cs` | Read `AddOptionsBuilder`; no behavioral change to existing D‑73‑01 path |
| Core | `Journal/JournalEvent.cs` kinds | Add `override.set`, `override.unset`, `override.locked`, `override.unlocked`, `override.apply_deferred`, `override.reverted`, `override.value_rejected`, `override.warning`, `override.drift_suggested`, `settings.applied`, `settings.drift`, `override.capability`, `override.task` |
| Core | `Casebook/Aria2ErrorCodeCasebook.cs` | Add `NeedsAttention{option_rejected}` evidence that includes `option` + `value` (already present in 0.72 — verify wiring) |
| Shell | `ViewModels/OverridePanelViewModel.cs`, `Views/OverridePanel.xaml`, `Views/OverrideReceiptDrawer.xaml`, `Views/LineageChip.xaml` | New |
| Shell | Main window navigation | Override panel accessible via right‑click torrent → “Overrides” and via overflow menu; **no** global override surface |
| Tests | `Gannet.Core.Tests/Overrides/*`, `Integration/Overrides/*` | New |

---

## 5. Unit tests (full name list)

```
Classification
  Classification_CoversAllFeatureOptions
  Classification_MarksSixLivePerTorrentOptions
  Classification_MarksDirOutIndexOutAsRestartFresh
  Classification_MarksNonPathChangeableSince136AsRestartResume
  Classification_MarksUnknownOptionAsUnsupported

IdentityKey
  IdentityKey_BtUsesInfohashHex
  IdentityKey_HttpUsesSha256OfSchemeHostPortPathDir
  IdentityKey_IsStableAcrossGidChange
  IdentityKey_VectorMatchesFixedExpected

Store
  Store_RoundTripsRow
  Store_RejectsDuplicateIdentityKeyAndOption
  Store_PrimaryKeyPreventsDoubleSet
  Store_ModeTransitionInheritToSet
  Store_ModeTransitionSetToLocked
  Store_ModeTransitionLockedToUnlock
  Store_UnsetRemovesRow_ButPreservesLockedHistoryInJournal
  Store_ExpiresAtRowIsIgnoredAfterExpiry
  Store_SurvivesConcurrentWriters

Applier
  Applier_RefusesRestartResumeOnActive_AndJournals
  Applier_RefusesRestartFreshOnActive_AndJournals
  Applier_RefusesAddOnlyOnActive_AndJournals
  Applier_AppliesLiveOptionViaGate
  Applier_ReadsBackWithinTwoSeconds
  Applier_ReadBackMismatchRevertsStore
  Applier_ReceiptHasIntendedAndReadBack
  Applier_RefusedByCooldown_NoEngineCall
  Applier_RefusedByDailyCap_NoEngineCall
  Applier_RefusedByLocked_NoEngineCall
  Applier_PrivateTorrentRequiresAskFirst

AddComposition
  AddComposer_MergesSetAndLockedOverDefaults
  AddComposer_InheritUsesGlobalEffective
  AddComposer_AlwaysWritesSeedRatioExplicitly
  AddComposer_AlwaysWritesSeedTimeExplicitly
  AddComposer_RejectsTrackerIntervalPositive
  AddComposer_WarnsBtStopTimeoutZeroForMagnet
  AddComposer_ComposesDirFromStore_ForResolverAndTorrentPaths
  AddComposer_AddComposerNeverCallsChangeOption

Locked
  Locked_RefusesHealerChange
  Locked_RefusesSchedulerChange
  Locked_RefusesRulesChange
  Locked_RefusesControllerChange
  Locked_RefusesWatchdogChange
  Locked_OnlyUnlockViaGateAndJournaled
  Locked_IsLockedReadOnlyApi

Lineage
  Lineage_LockedBeatsSetBeatsRuleBeatsProfileBeatsGlobalBeatsDefault
  Lineage_ContributorsArrayFilled
  Lineage_ForwardNoteWhenC1ComposesMultipleGlobal

Drift
  Drift_DetectsEngineMutationOutsideGannet
  Drift_AutoReapplyOnlyForLiveSetOnPublic
  Drift_LockedProducesSuggestion_NotAutoReapply
  Drift_PrivateTorrentProducesSuggestion_NotAutoReapply
  Drift_CoversSeedRatioAndSeedTime
  Drift_JournaledEvenWhenStoreAlreadyMatches

HttpIdentity
  HttpIdentity_SurvivesSimulatedGidChange
  HttpIdentity_RowInvisibleInUiThisTask

Journal
  Journal_AllOverrideKindsAppendOnly
  Journal_NoRawMagnetOrPasskeyInAnyOverrideEvent
```

---

## 6. DeskPet live verification matrix (DP‑74‑01 … DP‑74‑16)

Each ID: DeskPet performs the action; you record screenshot, redacted journal slice, and one‑line pass/fail under `docs/evidence/TASK-0.74/deskpet/DP-74-xx/{action.md, expected.md, observed.md, screenshots/}`.

### Type A — Functional acceptance

**DP‑74‑01 — Inherit → Set → Locked mode transitions on a Live option**
DeskPet: open a torrent’s override panel; set `max-upload-limit` to `Set 1M`; then change mode to `Locked`.
Expected: `override.set{option=max-upload-limit, value=1M, mode=Set}` then `override.locked{option=max-upload-limit}`; lineage chip changes `Inherit(profile) → Set(user) → Locked(user)`; receipt drawer shows `settings.applied{intended=1M, read_back=1M, status=applied}`.

**DP‑74‑02 — Restart‑Resume apply refused on active download**
DeskPet: on a running torrent, set `bt-tracker` (a RESTART‑RESUME option) to a new value.
Expected: panel shows “takes effect on next restart”; Journal `override.apply_deferred{option=bt-tracker, reason=RESTART_RESUME_forward_to_F7}`; **no** `changeOption` reached the engine (verify in RPC log‑tap); torrent keeps running without interruption.

**DP‑74‑03 — Restart‑Fresh apply refused on active download, composed at add**
DeskPet: on a running torrent, set `dir` to a new path; then pause, remove, and re‑add the same torrent.
Expected: first apply refused (`apply_deferred{reason=RESTART_FRESH_forward_to_F20}`); after re‑add the composer uses the stored `dir` value; Journal shows `override.apply_deferred` on active **and** the new path applied at add. **No partial file orphaned** at the old path (T2 safe).

**DP‑74‑04 — Locked value blocks a heuristic change**
DeskPet: lock `max-upload-limit` on a torrent; then trigger the (existing 0.72 or later) healer/rules path that would attempt to raise it (or simulate via a debug action in this session, since healer lands later).
Expected: `gate.decision{allowed=false, reason=locked, option=max-upload-limit, contributor=<caller>}`; the engine value is unchanged (verified by `getOption`); the lock badge remains.

### Type B — Boundary conditions

**DP‑74‑05 — Seed options written explicitly at add (T8)**
DeskPet: add a `.torrent` with no user seed options; inspect the override panel and `getOption` on the running torrent.
Expected: `seed-ratio` and `seed-time` rows exist with `mode=Set, source=add_default`; `getOption` read‑back matches; no `seed-ratio=1.0` implicit (i.e., the row was written explicitly even if the value equals the default). Drift check covers them.

**DP‑74‑06 — `bt-tracker-interval > 0` rejected at store level**
DeskPet: attempt to set `bt-tracker-interval=1800` in the override panel.
Expected: `override.value_rejected{option=bt-tracker-interval, reason=tracker_rate_limit}`; row is not written; the previous value (or absence) is preserved; UI shows the reason.

**DP‑74‑07 — Drift detection on engine mutation outside Gannet**
DeskPet: set `max-upload-limit` via the panel; then mutate the same option via a raw RPC call outside Gannet (DeskPet can trigger this through a debug window); wait for the drift poll.
Expected: `settings.drift{option=max-upload-limit, expected=1M, actual=2M}`; if the torrent is public and the mode is `Set`, auto re‑apply; if `Locked` or private, `override.drift_suggested` (Suggest). Drift badge appears on the row; receipt drawer shows the drifted read‑back.

### Type C — Fault and recovery

**DP‑74‑08 — Locked survives re‑add and GID remap**
DeskPet: lock an option; pause; remove; re‑add the same infohash (via magnet and via `.torrent`).
Expected: override row is unchanged (identity key is infohash); the new GID is linked to the same `reaadm_id`; the lock badge persists; Journal shows no `override.unlocked` event.

**DP‑74‑09 — Cooldown refusal visible in the UI**
DeskPet: on the same torrent, change the same LIVE option twice in 30 s (cooldown 300 s per T0.71).
Expected: first apply allowed and journaled; second shows `Retry refused: cooldown-active` in the drawer; Journal `gate.decision{allowed=false, reason=cooldown-active}`; no engine call for the second attempt.

**DP‑74‑10 — Read‑back mismatch is surfaced, not swallowed**
DeskPet: use a debug action that injects a `changeOption` that the engine will clamp (e.g., set a value that aria2 normalizes); then apply.
Expected: `settings.applied{status=drift_detected, intended=…, read_back=…}`; store reverts; UI shows “The engine reported back X, expected Y — not applied”; receipt drawer open with the discrepancy.

### Type D — Performance / budget

**DP‑74‑11 — 100‑torrent / 30‑minute drift poll budget** (also closes the F8 share of the R‑72‑01 pattern for overrides)
DeskPet: open 100 torrents each with at least one `Set` override; close the override panel; run 30 minutes.
Expected: drift poll CPU < 2 %; `getOption` calls batched via multicall (≤ 2 calls/s at 100 torrents); no `getPeers` or bitfield calls attributable to F8; journal ≤ 5 ev/s from drift.

### Type E — Security and regression guards

**DP‑74‑12 — Lineage chip shows the effective source and contributors**
DeskPet: on a torrent with a `Set` override, open the panel; hover the lineage chip.
Expected: chip reads `Set(user)`; popover lists `contributors=[Set(user)=1M, Inherit(global)=0, C1_forward]`; no passkey/tracker URLs shown; the value in the popover matches the row and the read‑back.

**DP‑74‑13 — Redaction byte scan on the override store and receipts**
DeskPet: create overrides on 10 torrents including one with a tracker URL set via `bt-tracker`; export redacted journal; hex/plain scan.
Expected: zero occurrences of `passkey`, `?`, `&tr=`, raw magnet `magnet:?`, or full tracker query strings across the journal DB, WAL, overrides store, receipts JSON; tracker URL reduced to `scheme://host:port`.

### Type F — Regression (must never break)

**DP‑74‑14 — Non‑magnet add path unchanged**
DeskPet: add a local `.torrent` with no overrides.
Expected: composer writes the explicit seed options and `bt-stop-timeout` if applicable; no other behavior change; the resolver card shows only resolver‑relevant fields; the override panel opens with all rows `Inherit`.

**DP‑74‑15 — Resolver D‑73‑01 mem path unchanged**
DeskPet: repeat DP‑73‑15 (`follow-torrent=mem` + no cache) after 0.74 builds.
Expected: identical behavior to 0.73 — `metadata.file_cleaned{reason=user_mode_mem}`, cache row verified, no `.torrent` left in `dir`. If F8 changed the composer's ordering, this test catches it.

### Type G — DeepSeek collaboration

**DP‑74‑16 — Pre‑run test‑design review + failure classification**
DeskPet: open DeepSeek chat.
- Pre‑run: send DP‑74‑02 and the expected Journal sequence; ask “Which single assertion fails if `changeOption` were called despite the classification?” Capture the reply; if it cannot name one, add a negative case before running.
- Post‑run: send the redacted DP‑74‑07 journal slice; ask which expected event is missing and what its absence implies. Then trigger DP‑74‑09 and ask DeepSeek to classify the cooldown refusal as override bug, Gate bug, or expected behavior.
Expected: every answer cross‑checked against the manual before action; disagreements journaled `deepseek.review{claim, manual_check, decision}`.

---

## 7. DeepSeek collaboration protocol

- **Before a DeskPet run:** send the test script + expected journal sequence; ask for the one assertion that fails if behavior is wrong; if none, add a negative case.
- **After a run:** send a redacted slice (infohash short form, no `tr`, no passkey); ask which expected event is missing and what its absence implies; verify against the manual.
- **On failure:** classify first (override‑store / Gate / classification table / engine read‑back / drift‑poll), then open a fix sub‑task.
- **Access:** read‑only. No writes to journal, override store, or engine. Never send raw magnet URIs, `tr` queries, or peer IPs.
- **Record:** transcript path under `docs/evidence/TASK-0.74/deepseek/` and a `deepseek.review` journal event per exchange.

---

## 8. Evidence paths

```
docs/specs/TASK-0.74-SPEC.md
docs/evidence/TASK-0.74/
  RESULTS.md
  build/                     ← 0/0 log, getVersion/getFeatures, defaults snapshot, identity-key vector
  unit-tests/                ← trx + console log, counts, new pin names
  integration/               ← add composition on both paths, HTTP identity survive, drift injection
  deskpet/DP-74-01/ … DP-74-16/   ← action.md, expected.md, observed.md, screenshots, journal slice
  journal-samples/           ← export + byte-scan proof (no passkey/query/raw magnet)
  overrides-samples/         ← overrides.db, receipts.json, drift log
  soak/DP-74-11/             ← 100-torrent drift poll chart + counters
  deepseek/                  ← transcripts + decisions
  ledger.md                  ← the residual ledger carried from 0.73 + new residuals
MASTER-INDEX.md              ← add TASK 0.74 row (and re-confirm 0.72, 0.73 rows)
ROADMAP.md / CHANGELOG.md
```

Evidence rule unchanged: missing `observed.md` means the test did not run.

---

## 9. Parallel Validation Stream V‑73 (closes R‑73‑01 / R‑73‑02 alongside this task)

This stream runs **concurrently** with TASK 0.74, does **not** start a new task number, and produces its own evidence folder `docs/evidence/TASK-0.73/validation-live/`. It does **not** block 0.74's completion but must be fully run before **TASK 0.75 or F2 (Self‑Healing)** can claim live acceptance.

**V‑73.1 — Live public‑swarm resolution** (closes **R‑73‑01**, DP‑73‑03)
- Environment: machine with DHT reachable.
- DeskPet: add 5 public magnets from three trackers; resolve to payload; verify single Timeline stream, `gid_history{role=metadata}` then `{role=payload}`.
- Evidence: `docs/evidence/TASK-0.73/validation-live/DP-73-03/observed.md` + screenshots + journal slice.

**V‑73.2 — Live cache‑failure fault injection** (closes **R‑73‑02** part 1, DP‑73‑10)
- DeskPet: make cache store read‑only; add a resolvable magnet; observe Parked; press “Continue without cache”; confirm override path.
- Evidence: `validation-live/DP-73-10/`.

**V‑73.3 — Live engine‑restart** (closes **R‑73‑02** part 2, DP‑73‑11)
- DeskPet: resolve; kill engine; restart; restore session; confirm `source=reaadm_cache`; no DHT fetch in log‑tap window.
- Evidence: `validation-live/DP-73-11/`.

**V‑73.4 — Live engine‑fallback repair** (closes **R‑73‑02** part 3, DP‑73‑12)
- DeskPet: delete `metadata_cache` row via debug; restart engine with `bt-load-saved-metadata=true`; confirm `source=engine_saved_fallback` and `metadata.cache_repaired`.
- Evidence: `validation-live/DP-73-12/`.

**Stream verdict rule:** R‑73‑01 and R‑73‑02 are declared CLOSED in the ledger **only** when V‑73.1…V‑73.4 all PASS with `observed.md`. If V‑73 has not finished by the time 0.74's report is posted, the ledger records `R‑73‑01 FORWARD (V-73 in progress)` and 0.74's completion report does **not** close them. TASK 0.75 (F7) will not start until V‑73.1 and V‑73.4 are green.

---

## 10. Completion‑report format and loop handshake

Post `docs/evidence/TASK-0.74/RESULTS.md`:

```markdown
# TASK 0.74 — Per-Torrent Overrides (F8) — Completion Report

## Residual ledger (exact closure state)
R-72-01 CLOSED (in-process, DP-73-13)
R-72-02 CLOSED (unit fault subset, DP-73-08/09/10)
R-72-03 CLOSED (code 2, DP-73-09)
R-73-01 FORWARD -> V-73 live validation (state: in-progress | closed, evidence: docs/evidence/TASK-0.73/validation-live/DP-73-03/)
R-73-02 FORWARD -> V-73 live validation (state: in-progress | closed, evidence: …/DP-73-10/11/12/)
R-73-03 CLOSED (30-min wall-clock, DP-73-13)
R-73-04 CLOSED (MASTER-INDEX/ROADMAP/CHANGELOG)
R-74-01 … (new residuals)

## Status
COMPLETE | PARTIAL | BLOCKED

## Build
- warnings: N, errors: N
- aria2: getVersion=…, defaults snapshot committed, identity-key vector hash

## Tests
- Unit: passed/total (new pins: N, all §5 names present)
- Integration: passed/total
- DeskPet live: passed/total — IDs DP-74-01 … DP-74-16 (list PASS/PARTIAL/FAIL)
- Drift poll budget: 100 torrents / 30 min — CPU …%, RPC … KB/s
- Redaction byte scan: pass/fail (files scanned)

## Scope delivered
- [ ] Override store + identity key (BT + HTTP)
- [ ] Option classification table (LIVE / RESTART-RESUME / RESTART-FRESH / ADD-ONLY / UNSUPPORTED)
- [ ] Add-time composition (both paths, explicit seed options, dir from store)
- [ ] Gate-routed apply + read-back receipts
- [ ] Locked enforcement across all callers
- [ ] Lineage + drift (with T8 seed options in the check)
- [ ] UI panel + receipt drawer + lineage chip + drift badge
- [ ] HTTP identity key minimal (schema + survival test)
- [ ] Evidence + ledger + master index / ROADMAP / CHANGELOG

## Decisions and deviations
- (any)

## Residual risks and forward references
- R-74-01 … owner: F7 (Live Settings), F9 (Profiles), F11 (Rollback), F20 (Storage Manager) …
- V-73 status (as above)
- Closed in this task: (list)

## DeepSeek review log
- transcripts: docs/evidence/TASK-0.74/deepseek/
- disagreements journaled: N

## Evidence
- docs/evidence/TASK-0.74/RESULTS.md

## Handshake
TASK 0.74 <STATUS> — awaiting user acceptance.
Next requested task: none assigned; do not start a new task number until user confirms.
Loop continues: regression + soak + evidence polish + V-73 stream only.
```

Machine‑readable block:

```json
{
  "task": "0.74",
  "status": "complete|partial|blocked",
  "build": {"warnings": 0, "errors": 0},
  "tests": {"unit": {"passed": 0, "total": 0}, "integration": {"passed": 0, "total": 0}, "deskpet": {"passed": 0, "total": 16}},
  "drift_poll": {"torrents": 100, "minutes": 30, "cpu_pct": 0, "rpc_kbps": 0},
  "closed_risks": [],
  "forward_refs": ["R-73-01", "R-73-02", "R-74-xx"],
  "v73_stream": {"status": "in_progress|complete", "evidence": "docs/evidence/TASK-0.73/validation-live/"},
  "decisions": [],
  "evidence": "docs/evidence/TASK-0.74/RESULTS.md",
  "handshake": "awaiting_user_acceptance"
}
```

**Handshake rule:** after posting, keep running regressions, the soak, evidence polish, and the V‑73 stream. Do **not** start a new task number until the user confirms. If the user says stop, stop.

---

## 11. Definition of done

- [ ] P‑74‑01…05 green, capability + defaults snapshot + identity‑key vector pinned in evidence
- [ ] Unit suite green, 0 warnings / 0 errors, all §5 names present
- [ ] DP‑74‑01…16 green with `observed.md` + screenshots
- [ ] `Locked` blocks every caller in a unit test; live DP‑74‑04 confirms one caller
- [ ] T2 traps: RESTART‑FRESH and RESTART‑RESUME apply on active **refused**, journalled, verified no engine call in DP‑74‑02 / DP‑74‑03
- [ ] T8: `seed-ratio` / `seed-time` explicit at add, part of drift, confirmed in DP‑74‑05
- [ ] T11: `bt-tracker-interval > 0` rejected, DP‑74‑06
- [ ] Read‑back receipts, not “applied before read‑back”, confirmed in DP‑74‑10
- [ ] Redaction byte scan: no passkey / query / raw magnet in journal, override store, receipts (DP‑74‑13)
- [ ] Drift poll budget within 100‑torrent soak (DP‑74‑11)
- [ ] HTTP identity key schema + survival test green (R7)
- [ ] `ledger.md` carries the residual state forward truthfully; R‑73‑01 / R‑73‑02 not falsely closed
- [ ] MASTER‑INDEX has 0.72, 0.73, 0.74 rows; ROADMAP/CHANGELOG updated
- [ ] RESULTS.md + JSON handshake posted

---

**Execute end‑to‑end. Post the report back with `observed.md` evidence for every DP‑74‑xx and the updated ledger at the top. Keep the V‑73 stream running in the background. Do not start a new task number until the user confirms acceptance.**
