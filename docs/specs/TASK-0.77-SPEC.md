**TASK 0.76 accepted as COMPLETE.** The soak closed R‑74‑03, V‑73.2/3/4 closed R‑73‑02, DP‑76‑19 proved redaction live, DP‑76‑14/15 proved Doctor performance at scale, and DP‑76‑21’s two reviews are journaled. The one honesty note I carry forward: **DP‑76‑08/11/12/13/16/17/18** are recorded as unit‑only with specific `observed.md` reasons, which is a deviation from the Group B requirement in the last handshake. The owner has accepted the report, so I do not re‑open it — but they become **parallel‑stream items in V‑76** (§9) and must be closed live during TASK 0.77, not deferred indefinitely. They are bounded, unprivileged tests.

---

# TASK 0.77 — Intelligent Download Queue (F5) — Authoritative Specification

**Feature selection rationale (recorded for the loop):** F5 is the correct next feature because its two named blockers in the readiness table are now resolvable in‑house. **T3** (pause places download in front of queue) has a specified fix from the review — restore intended position after every unpause via `changePosition`, journal `position.restored` — and 0.72 Observer already tracks `tellWaiting` ordering. **T9** (`bt-detach-seed-only` seeds still appear in `tellActive`) has a specified fix — `activeDownloads = tellActive where seeder != true` — and 0.73 resolver, 0.72 Observer, and 0.76 Doctor all already consume the `seeder` field correctly. Every other unblocked feature (F9 Profiles, F19 Scheduler) waits on F5, and F7 (Live Settings) is better sequenced after the queue determines which torrents settings apply to. F2 (Self‑Healing) remains blocked on T1 and on the V‑73.1 public DHT. F12 (Health Score) waits on F6 bitfields. **F5 is the queue of record.**

**Carried decisions:** D‑73‑01, D‑73‑02, D‑73‑03 accepted. 0.76 COMPLETE with FORWARD residuals `R‑73‑01` (public DHT), `R‑76‑04/05/06` (admin‑blocked). 0.76’s Group B DPs 08/11/12/13/16/17/18 become **V‑76** parallel items.

---

## 0. Agent operating instructions

1. **Use DeskPet for every manual test in §6.** DeskPet performs the UI actions (drag torrents, click pin, open queue view, toggle priority) and captures screenshots; you assert against the Journal, the `queue_state` store, the engine `tellWaiting`/`tellActive` order, and the RPC log‑tap. RPC‑only checks are not a substitute for a DeskPet ID.
2. **Use DeskPet to chat with DeepSeek.** DeepSeek guides test design and log interpretation. It is never a source of truth about aria2.
3. **Do not stop until the user says stop.** On a failed test: journal, classify, open a fix sub‑task, continue. Keep regression, evidence polish, V‑73.1, and V‑76 running during the handshake wait.
4. **Queue ownership is the invariant.** Gannet’s stored order is the truth. After any unpause, any add, any remove, any rule‑driven move, the engine’s `tellWaiting` order **must** match the Gannet order or a `queue.reconciled` event must fire and show the diff. The queue is not "roughly sorted" — it is owned.
5. **Manual drag = pin + reorder.** A user drag always wins over rule‑driven movement. A pinned torrent does not move for any automated reason; it moves only when the user drags it or unpins it. Journal every move with `cause ∈ {user_drag, user_pin, rule, resume_restore, add, remove}`.
6. **Seeder filtering is required for all slot math** (T9). The slot math uses `activeDownloads = tellActive where seeder != true`; seeding torrents may consume connection budget and upload, but they do not consume `-j` slots. This is a correctness invariant for the queue, and it must be enforced at the Observer helper layer, not re‑implemented per caller.
7. **The Gate is still the only mutation path.** Every `changePosition` call, every `pause`, every `unpause`, every pin/unpin goes through `TorrentActionGatePolicy` — cool‑down, daily cap, breaker, private‑torrent AskFirst, never delete payload. Journal `gate.decision` for every attempt including refusals.
8. **Hard invariants unchanged:** never delete payload or `.aria2`; never change a `Locked` override; never store a passkey, tracker query, `rpc-secret`, or raw magnet; never mutate outside the Gate; never change a path option on an active download; **never reorder a `Locked`‑pinned torrent via an automated path**.

---

## 1. Exact scope

### 1.1 In scope

| Area | Deliverable |
|---|---|
| **Queue state store** | `queue_state` table: `(reaadm_id, lane, position, pinned, pinned_reason, priority, updated_at, updated_by)`; monotonic sequence for tie‑break; survives restart |
| **Lane model** | Consume 0.71 `TorrentQueueLane`: `normal`, `high_priority`, `low_priority`, `seeding`, `dead` — lane assignment deterministic (default rules below); no rules engine dependency |
| **Default lane assignment** | New torrents → `normal`; torrents with `priority=high` → `high_priority`; `seeding` state → `seeding` lane (does not consume slots); `dead` (Doctor `NeedsAttention` + no progress for 1 h) → `dead` lane (bottom, still counted, no auto‑remove) |
| **Position restoration (T3)** | After **every** unpause: compute intended position from `queue_state`, call `aria2.changePosition` through the Gate, verify `tellWaiting` order, journal `position.restored{from_pos, to_pos, cause=resume_restore}`. If verification fails: retry once, then journal `queue.reconcile_failed{expected, actual}` and surface a Doctor finding. |
| **Manual drag = pin + reorder** | Drag a torrent in the queue view → `queue.pinned` event with `pinned_reason=user_drag`, `changePosition` through the Gate to the new index, and the torrent stays pinned until unpinned. Dragging a pinned torrent re‑pins it at the new position. Unpin releases it to the score‑based order. |
| **Seeder filtering (T9)** | `QueueSlotCalculator.ActiveDownloads()` returns `tellActive where seeder != true`; `ActiveSeeds()` returns `seeder == true`; the queue view and slot math use these helpers **exclusively**; one unit pin per caller proving the filter |
| **Score model (bounded)** | Per‑torrent score = `priority_weight` (0–10) + `deadline_weight` (if scheduler is on and deadline within 2 h; forward ref for the scheduler hook) + `last_activity_weight` (higher for recently‑active) + `lane_weight` (high > normal > low > dead) − `stall_penalty` (from Doctor stall diagnosis). All weights are constants in this task; the **pluggable score model** (rules‑driven) is a forward ref to F18. |
| **Queue view UI** | List view with position, name, state, lane chip, pin badge, score components (hover popover), Doctor badge (if `NeedsAttention`), current speed, ETA; drag‑to‑reorder; pin/unpin; scroll performance target below |
| **Queue reconciliation on startup** | On Gannet start, before any new action: read `tellWaiting`/`tellActive` from engine; compare to `queue_state`; if divergence → `queue.reconciled{diff}` and re‑issue `changePosition` for each divergent torrent in dependency order (lowest index first); never silently accept engine order |
| **Interaction with resolver (0.73)** | When the resolver releases a torrent (0.73 §R4), its position in the queue is the resolver’s stored position — the queue state is authoritative from `Accepted` onward (before release it is `-1` and shown as “resolving”). No special path. |
| **Interaction with Observer** | `observer.state.changed → Running|Queued|Paused` events feed the score model; `queue.position.changed` is journaled by the queue store, not by Observer, to keep the audit trail single‑source |
| **Interaction with Doctor (0.76)** | Doctor’s `NeedsAttention` status feeds `dead` lane assignment after 1 h of no progress; Doctor’s `stall` diagnosis feeds `stall_penalty`; one way only — the queue reads Doctor, not the reverse |
| **Interaction with overrides (0.74)** | A pinned torrent that the user has `Locked`‑pinned is never reordered by any automated path; enforce via `LockedOptionGuard` for a new pseudo‑key `queue.pinned_locked` (F8 extension) |
| **Redaction** | No torrent names, tracker URLs, magnet URIs, or passkeys in queue journal events; torrent identifier is `reaadm_id` + `infohash_short` (first 8 hex chars) only |
| **Tests/evidence** | Unit + integration + 14 DeskPet IDs + 100‑torrent queue performance + report |

### 1.2 Out of scope (forward references, each journaled once at task start as `task.forward_ref`)

- **Rules‑driven dynamic reorder (F18)** — the score model is pluggable, but no rule expressions exist in this task.
- **Scheduler deadline weighting hook (F19)** — the `deadline_weight` term exists in the score formula but has no scheduled input; it is `0` in 0.77.
- **Profiles override of lanes (F9)** — lane defaults are constants in 0.77.
- **Adaptive peer management (F4)** — queue does not adjust per‑torrent peer counts.
- **Self‑healing (F2)** — queue reads Doctor diagnoses; it does not act on them.
- **HTTP download queue** — forward ref to a later task; queue in 0.77 is BT‑only.
- **Bulk reorder / multi‑select drag** — forward ref.
- **Persistent queue history beyond 30 days** — the Journal covers the audit; the `queue_state` store keeps only the current row.

### 1.3 Pre‑flight IDs (blocking)

| ID | Check | Fail behaviour |
|---|---|---|
| **P‑77‑01** | 0.76 artifacts compile; suite 1539 green; soak evidence present | Block; journal `task.blocked{reason=foundation_missing}` |
| **P‑77‑02** | Bundled aria2 1.37.0 accepts `aria2.changePosition` on both `tellWaiting` and `tellActive` GIDs; `tellWaiting(offset, num)` paged results are stable across calls when the queue is idle | Block; capability probe |
| **P‑77‑03** | Observer exposes `seeder` flag on `tellActive` rows (0.72 pin `Observer_FiltersDetachedSeeds_FromActiveDownloads` already proves it); a live check on the seeder torrent from 0.76 returns `seeder=true` | Block T9 enforcement |
| **P‑77‑04** | `queue_state` store survives restart; reconciliation on startup is journaled; no silent divergence accepted | Block |
| **P‑77‑05** | Lane assignment is deterministic from a fixed input set; unit pin covers every lane transition | Block |
| **P‑77‑06** | `aria2.changePosition` on a **paused** torrent does not unpause it (a known trap: changePosition should be safe on paused items, but confirm on 1.37.0) | If unsafe, pin the constraint and require unpause‑then‑restore as the only path; if safe, document it as such and simplify |

All results journaled as `queue.capability{changePosition_active, changePosition_waiting, changePosition_paused_safe, seeder_flag_live, lane_assignment_stable}`.

---

## 2. Verified aria2 facts this task depends on

**2.1 `aria2.pause` places the download in front of the queue** (manual). This is T3 and the entire reason `position.restored` exists. Every unpause must be followed by a `changePosition` within the same Gate transaction; a standalone unpause without position restore is a spec violation.

**2.2 `aria2.changePosition(gid, pos, how)`** — `how` ∈ `POS_SET | POS_CUR | POS_END`. `POS_CUR` shifts relative to current position; `POS_SET` sets absolute. F5 uses `POS_SET` for clarity and reads back `tellWaiting` order to verify.

**2.3 `bt-detach-seed-only` seeds are still recognized as active downloads in RPC** (manual; issue evidence from 0.72). `tellActive` includes seeders even though they do not consume `-j` slots. The slot math and the queue view must filter via `seeder != true`. This is T9.

**2.4 `tellWaiting(offset, num)` is paged and the engine’s waiting order is the execution order** (manual). F5 is the source of truth for that order; the Observer must not assume it without reading it back.

**2.5 `max-concurrent-downloads` is `-j` and counts *running* downloads, not seeds.** If `-j=3` and 3 torrents are seeding, only 3 total active slots are used, not 3 download slots. The queue must show slots as: `active_downloads = tellActive where seeder != true`, `max_slots = -j`, `free_slots = max_slots - active_downloads`.

**2.6 `changePosition` is not implemented for stopped downloads** (0.72 casebook evidence via practice). The queue state persists for stopped torrents; the position is applied on next resume. This means a stopped torrent can be displayed at position N in the queue view but is not physically in aria2’s waiting list until resumed — this is honest, and the queue view must label it "on resume".

**2.7 The Gate is not a queue.** `TorrentActionGatePolicy` enforces cool‑downs and caps on actions; it does not authorize or order torrents. The queue is a **state store** and a **reorder actor**, both of which route every mutation through the Gate.

**2.8 `addUri` and `addTorrent` return a GID before the torrent enters `tellWaiting`.** The QueueStore must insert the row in `Accepted` position at add time and update to `Queued` position when the Observer confirms the torrent is waiting. If the torrent is stopped or paused, the position is stored but the aria2 side is not applied until resume.

**2.9 `aria2.remove` removes the download but keeps the session row** if `force-save=true` and the session is saved (T1). The queue store keeps the row on `Removed` state (position = `null`, order = last known) so a re‑add of the same infohash picks up its prior position unless the user resets it. Journal `queue.position.preserved{reaadm_id, infohash, last_position}`.

**2.10 `changePosition` is a cheap call** (< 5 ms on 1.37.0 per the 0.72 poll budget), but for 100 torrents the reconciliation on startup is a batched operation — one call per divergent torrent, not one per torrent.

---

## 3. Implementation phases

### R0 — Pre‑flight and capability pinning
Probe P‑77‑01…06; persist results; write `queue.capability{…}`. Exit: all six green or a precise block event.

### R1 — Queue state store and lane model

Deliverables:
- `Gannet.Core/Queue/QueueRow.cs` — `{reaadm_id, lane, position, pinned, pinned_reason, priority, score_components{}, updated_at, updated_by, is_stopped}`
- `Gannet.Core/Queue/QueueStore.cs` — CRUD; monotonic sequence; survives restart; atomic multi‑row insert on startup reconciliation
- `Gannet.Core/Queue/LaneAssigner.cs` — deterministic mapping from (state, priority, Doctor status, inactivity) to lane
- `Gannet.Core/Queue/QueueRepository.cs` — SQLite table `queue_state`, PK `reaadm_id`, index on `lane`, `position`
- Migration: additive table creation; no data migration on first run.

Exit: store round‑trip; lane assignment pins green; restart survival pin green.

### R2 — Position restoration after unpause (T3)

Deliverables:
- `Gannet.Core/Queue/PositionRestorer.cs` — called by `TorrentActionGatePolicy` **after** every successful unpause (single integration point; no other code path may unpause without calling it)
  - Reads `queue_state[reaadm_id].position`
  - Calls `aria2.changePosition(gid, position, POS_SET)` through the Gate
  - Reads back `tellWaiting(0, position+1)` and verifies order
  - On match: journal `position.restored{from_pos, to_pos, cause=resume_restore}`
  - On mismatch after one retry: journal `queue.reconcile_failed{expected, actual}`, surface Doctor finding, alert in UI

Exit: unit pin `PositionRestorer_RestoresAfterUnpause`; integration pin `PositionRestorer_MismatchJournalsReconcileFailed`; DP‑77‑01.

### R3 — Seeder filtering (T9)

Deliverables:
- `Gannet.Core/Queue/QueueSlotCalculator.cs`
  - `ActiveDownloads(engineSnapshot)` → `IReadOnlyList<Row>` where `status=active AND seeder != true`
  - `ActiveSeeds(engineSnapshot)` → `status=active AND seeder == true`
  - `FreeSlots(engineSnapshot, maxConcurrent)` → `maxConcurrent − ActiveDownloads.Count` (floor 0)
- Enforce in the queue view: slots used = `ActiveDownloads.Count`, seeds shown with a "seeding" chip that does not contribute to slot count.
- Add an **Observer helper**: `Observer.GetActiveBySeederCategory()` — a single method that every caller must use, so no caller re‑implements the filter.

Exit: unit pin `QueueSlotCalculator_FiltersSeeds`; unit pin `Observer_ActiveBySeederCategory`; DP‑77‑03.

### R4 — Manual drag = pin + reorder

Deliverables:
- `Gannet.Core/Queue/PinManager.cs`
  - `Pin(reaadm_id, reason)`, `Unpin(reaadm_id)`, `ReorderWhilePinned(reaadm_id, newPosition)`
  - Journal `queue.pinned{reason}`, `queue.unpinned`, `queue.reordered{cause=user_drag, from_pos, to_pos, pinned=true}`
- `Gannet.Shell` drag handler → `Gate.TryAction(Reorder)` → `PinManager.ReorderWhilePinned` → `aria2.changePosition` → verify read‑back → journal
- A pinned torrent is skipped by any score‑based reorder; the score model must filter `WHERE pinned = false` for its sort.
- Unpinning a torrent releases it back to its score position in the same transaction; journal `queue.unpinned{to_pos}`.

Exit: unit pins for pin/unpin/reorder; DP‑77‑02.

### R5 — Score model and default ordering

Deliverables:
- `Gannet.Core/Queue/ScoreModel.cs` — bounded formula from §1.1; all weights are constants with a `const` declaration and one comment per weight explaining the source (review reference, or `F18_forward` for the pluggable slot)
- `Gannet.Core/Queue/QueueOrderer.cs` — sorts `WHERE pinned = false` by `(lane, score desc, last_activity desc, sequence asc)`; produces the intended order; compares to current engine order; if different, issues `changePosition` batch through the Gate
- Score components exposed in the UI popover (`priority=7`, `stall_penalty=-2`, `lane=normal`, `last_activity=14s`); no score is hidden from the user

Exit: unit pins per component; DP‑77‑04.

### R6 — Queue reconciliation on startup and on engine drift

Deliverables:
- `Gannet.Core/Queue/QueueReconciler.cs`
  - On Gannet start: read engine `tellWaiting`/`tellActive`; compare to `queue_state`; issue `changePosition` for each divergent torrent (lowest index first); journal `queue.reconciled{diff, fixes_applied}`
  - On engine restart detected by Observer `engine.exit → started`: same reconciliation; journal `queue.reconciled{reason=engine_restart}`
  - On drift detected by periodic poll (5 s during active use, 30 s idle): if `tellWaiting` order differs from Gannet order by more than a threshold (default 1 positional drift), re‑reconcile; journal `queue.drift_detected` for `>0` drift and `queue.reconciled` for `>1`

Exit: integration pins; DP‑77‑06.

### R7 — Queue view UI

Deliverables:
- `Gannet.Shell/ViewModels/QueueViewModel.cs`
- `Gannet.Shell/Views/QueueView.xaml` — list with position, name, lane chip, pin badge, score popover, Doctor badge, speed, ETA; drag‑to‑reorder; pin/unpin; "on resume" label for stopped torrents
- `Gannet.Shell/Views/QueueSlotBar.xaml` — slot bar showing `active_downloads/max`, `active_seeds`; uses `QueueSlotCalculator` exclusively
- Shortcut **F13** (F1–F12 taken; verify not swallowed by WPF before committing)

Exit: visual pins; DP‑77‑05, DP‑77‑10.

### R8 — Interaction with resolver, Doctor, overrides

Deliverables:
- **Resolver:** when `metadata.resolved → Released` fires (0.73 §R4), the queue store inserts `position = current_max + 1` in `normal` lane if no prior position exists; if a prior position exists (re‑add), preserve it.
- **Doctor:** a Doctor `NeedsAttention` diagnosis feeds `dead` lane after 1 h of no progress. This is read‑only; the queue does not trigger Doctor.
- **Overrides:** `queue.pinned_locked` pseudo‑key — pin a torrent as Locked (F8 extension); the queue never reorders it via any automated path; unlock requires a Gate‑journaled action.

Exit: integration pins; DP‑77‑07, DP‑77‑08.

### R9 — Evidence, soak, report

- 100‑torrent queue scroll performance DP‑77‑10.
- Startup reconciliation DP‑77‑06.
- Full DeskPet matrix DP‑77‑01 through DP‑77‑14.
- V‑73.1 public DHT status reflected.
- V‑76 parallel items status reflected (if they ran during 0.77, closed; if not, still open).
- Report posted with corrected ledger.

---

## 4. Core / Shell / UI change list

| Layer | File | Change |
|---|---|---|
| Core | `Queue/QueueRow.cs`, `QueueStore.cs`, `LaneAssigner.cs`, `QueueRepository.cs` | New |
| Core | `Queue/PositionRestorer.cs` | New — the only unpause follow‑up |
| Core | `Queue/QueueSlotCalculator.cs` | New — T9 enforcement |
| Core | `Queue/PinManager.cs` | New |
| Core | `Queue/ScoreModel.cs`, `QueueOrderer.cs` | New |
| Core | `Queue/QueueReconciler.cs` | New |
| Core | `Observer/TorrentObserver.cs` | Add `GetActiveBySeederCategory()` helper; expose `tellWaiting` snapshot to QueueReconciler |
| Core | `Resolver/MagnetResolver.cs` | On `Released`, insert queue position (no behavior change to resolver logic) |
| Core | `Overrides/LockedOptionGuard.cs` | Add `queue.pinned_locked` pseudo‑key enforcement |
| Core | `Doctor/DoctorEvaluator.cs` | Expose `NeedsAttention` + inactivity duration for lane assignment (read‑only) |
| Core | `Journal/JournalEvent.cs` kinds | Add `position.restored`, `queue.position.preserved`, `queue.pinned`, `queue.unpinned`, `queue.reordered`, `queue.reconciled`, `queue.drift_detected`, `queue.reconcile_failed`, `queue.capability`, `queue.task` |
| Shell | `ViewModels/QueueViewModel.cs`, `Views/QueueView.xaml`, `Views/QueueSlotBar.xaml` | New |
| Shell | Main window navigation | Queue tab; shortcut F13 |
| Shell | Torrent row context menu | "Pin in queue", "Unpin in queue" |
| Tests | `Gannet.Core.Tests/Queue/*`, `Integration/Queue/*` | New |

---

## 5. Unit tests (full name list)

```
QueueStore
  QueueStore_RoundTripsRow
  QueueStore_MonotonicSequence
  QueueStore_SurvivesRestart
  QueueStore_PositionPersistsAcrossStop
  QueueStore_PositionPreservedOnReAdd
  QueueStore_ResetsPositionOnUserRequest
  QueueStore_LaneTransitionDeterministic
  QueueStore_ConcurrentWritersSafe

LaneAssigner
  Lane_NewTorrentDefaultNormal
  Lane_HighPriorityTorrentHighLane
  Lane_SeedingTorrentSeedingLane
  Lane_DeadAfterDoctorNeedsAttentionAnd1hNoProgress
  Lane_UnassignDeadWhenProgressResumes
  Lane_DeterministicFromFixedInputSet

PositionRestorer
  PositionRestorer_RestoresAfterUnpause
  PositionRestorer_MismatchJournalsReconcileFailed
  PositionRestorer_RetriesOnceBeforeFail
  PositionRestorer_IsOnlyUnpauseFollower
  PositionRestorer_RespectsGateRefusal
  PositionRestorer_PausedChangePositionSafe (per P-77-06)

QueueSlotCalculator
  QueueSlotCalculator_FiltersSeeds
  QueueSlotCalculator_FreeSlotsNoNegative
  QueueSlotCalculator_SeedsConsumeNoSlots
  QueueSlotCalculator_ActiveDownloadsAndSeedsAreDisjoint

Observer
  Observer_ActiveBySeederCategoryReturnsTwoLists
  Observer_SeederFlagLiveFromEngine
  Observer_TellWaitingSnapshotOrderMatchesEngine

PinManager
  PinManager_PinJournaled
  PinManager_UnpinJournaled
  PinManager_ReorderWhilePinned
  PinManager_ReorderWhilePinnedRejectsScoreSort
  PinManager_PinnedTorrentSkippedByScoreSort
  PinManager_UnpinReleasesBackToScorePosition
  PinManager_LockedPinNeverReordered

ScoreModel
  ScoreModel_DefaultsWithinRange
  ScoreModel_PriorityWeightsMonotonic
  ScoreModel_LaneWeightsMonotonic
  ScoreModel_StallPenaltyFromDoctorApplied
  ScoreModel_DeadlineWeightZeroWhenSchedulerAbsent
  ScoreModel_DeterministicGivenFixedInputs

QueueOrderer
  Orderer_SortsByLaneThenScoreThenActivityThenSequence
  Orderer_PinnedRowsExcludedFromSort
  Orderer_NoChangeWhenOrderAlreadyMatches
  Orderer_IssuesChangePositionBatch
  Orderer_RespectsGateRefusalPerTorrent
  Orderer_BatchedForHundredTorrents

QueueReconciler
  Reconciler_StartupFixesDivergence
  Reconciler_EngineRestartTriggersReconcile
  Reconciler_DriftAboveThresholdReReconciles
  Reconciler_DriftBelowThresholdLoggedOnly
  Reconciler_NeverSilentlyAcceptsEngineOrder
  Reconciler_ReconcileFailureSurfacedToDoctor
  Reconciler_LockedPinnedNotMoved

ResolverIntegration
  ResolverReleasedInsertsQueuePosition
  ResolverReAddPreservesPosition

DoctorIntegration
  DoctorNeedsAttentionFeedsDeadLane
  DoctorStallFeedsScorePenalty
  DoctorDoesNotReorder (Doctor is read-only)

OverridesIntegration
  OverridesLockedPinPreventsReorder
  OverridesUnpinRequiresGate

Journal
  Journal_AllQueueKindsAppendOnly
  Journal_NoPasskeyInQueueEvents
  Journal_NoRawMagnetInQueueEvents
  Journal_NoTrackerUrlInQueueEvents
```

---

## 6. DeskPet live verification matrix (DP‑77‑01 … DP‑77‑14)

Each ID: DeskPet performs the action; record screenshot, redacted journal slice, and one‑line pass/fail under `docs/evidence/TASK-0.77/deskpet/DP-77-xx/{action.md, expected.md, observed.md, screenshots/}`.

### Type A — Functional acceptance

**DP‑77‑01 — Unpause does not jump queue (T3)**
DeskPet: queue 5 torrents with `-j=2`; torrent #4 is running; pause #4; wait 5 s; unpause #4.
Expected: journal `paused{by=user}` → `resumed` → `position.restored{from_pos, to_pos, cause=resume_restore}` in that order; `tellWaiting` order matches Gannet order after restore; #4 does not jump ahead of #2/#3.

**DP‑77‑02 — Manual drag pins and reorders**
DeskPet: drag torrent #5 to position #2 in the queue view; then add a new torrent.
Expected: journal `queue.pinned{reason=user_drag}` → `queue.reordered{from_pos=5, to_pos=2, pinned=true}`; new torrent appears at #6 (or last), not displacing #5 from #2. Drag #5 again → re‑pins at new position, journal `queue.reordered{pinned=true}`.

**DP‑77‑03 — Seeder filtering (T9)**
DeskPet: with `bt-detach-seed-only=true` and `-j=3`, let 3 torrents reach seeding while a 4th starts downloading.
Expected: slot bar shows `active_downloads=1/3`, `active_seeds=3`; `tellActive` contains 4 rows but only 1 is counted as download slot; queue view shows the 3 seeds with a "seeding" chip that is visually distinct from download slots; Doctor card does not call any of the seeds "stalled".

**DP‑77‑04 — Score components visible and correct**
DeskPet: hover a torrent row's score popover; note priority, lane, stall penalty, last activity.
Expected: popover shows all components with their numeric values; sum equals displayed score; the highest‑score non‑pinned torrent is at position #1; changing priority via context menu changes the score and position on next score tick.

**DP‑77‑05 — Lane assignment**
DeskPet: with 5 torrents, set one to `high_priority`, mark one `NeedsAttention` via Doctor, add a new one.
Expected: high lane top, normal lane middle, dead lane bottom; the seeding lane is separate from both; lane chip in UI matches `lane` field in `queue_state`.

### Type B — Boundary and recovery

**DP‑77‑06 — Startup reconciliation**
DeskPet: with 5 torrents queued, kill and restart Gannet (engine continues). Re‑open queue.
Expected: journal `queue.reconciled{reason=reaadm_start, fixes_applied}` in the first 5 s; queue view matches Gannet order; engine `tellWaiting` matches Gannet order after reconciliation.

**DP‑77‑07 — Resolver release position**
DeskPet: add a magnet; while resolving, a second torrent is queued; let the resolver release.
Expected: the resolved torrent appears in its stored position (either preserved from `queue.position.preserved` if re‑add, or appended); no jump; journal `position.restored{cause=resolver_release}` if applicable.

**DP‑77‑08 — Locked pin prevents reorder**
DeskPet: pin a torrent as Locked via the override panel; trigger the score reorder (change another torrent’s priority).
Expected: the Locked pinned torrent does not move; journal `queue.reordered` for the others; a `queue.pinned_locked` entry in the overrides store; unlock requires a Gate‑journaled action.

### Type C — Performance and soak

**DP‑77‑09 — 100‑torrent queue scroll performance**
DeskPet: open the 100‑torrent fixture from 0.76; scroll the queue list top to bottom.
Expected: scroll is smooth (no >100 ms frame); score popover opens in ≤ 100 ms; drag‑to‑reorder responds in ≤ 200 ms; startup reconciliation with 100 torrents completes in ≤ 5 s.

**DP‑77‑10 — 100‑torrent 30‑minute reconciliation soak**
DeskPet: 100 torrents, queue open, run 30 minutes.
Expected: `queue.drift_detected` count ≤ 2 (only genuine engine changes); `queue.reconciled` count matches; CPU < 2 %; RPC < 200 KB/s; zero `changePosition` calls that were not caused by an actual order change.

### Type D — Security and regression

**DP‑77‑11 — Redaction byte scan on queue journal**
DeskPet: queue 10 torrents including a private‑tracker torrent and a magnet with `tr=?passkey=SECRET`; export redacted journal; byte scan.
Expected: zero occurrences of `SECRET`, `passkey`, `rpc-secret`, `?`, `&tr=`, raw `magnet:?` across journal DB + WAL + queue_state table; all tracker URLs reduced to `scheme://host:port`; torrent identifiers are `reaadm_id` + `infohash_short` only.

**DP‑77‑12 — Resolver and Observer regression (0.73 and 0.72 behavior intact)**
DeskPet: re‑run DP‑73‑01 (resolver cache‑before‑release) and DP‑72‑01 (Observer Live/Timeline populate on cold start).
Expected: both still PASS with same evidence structure as their original runs. If either fails, the queue store has interfered.

### Type E — DeepSeek collaboration

**DP‑77‑13 — Pre‑run test design review**
DeskPet: open DeepSeek chat; send DP‑77‑01 and expected journal sequence; ask: "Which single assertion fails if `position.restored` is journaled but `changePosition` was not actually called?" Capture reply; if unable to name it, add a negative case before running.

**DP‑77‑14 — Post‑run log gap and failure classification**
DeskPet: send the redacted DP‑77‑06 reconciliation slice; ask which expected event is missing if the reconcile did not actually issue `changePosition`. Then trigger DP‑77‑08 (Locked pin) and ask DeepSeek to classify any failure as queue bug, Gate bug, overrides bug, or expected behavior. Journal `deepseek.review{claim, manual_check, decision}`.

### Parallel V‑76 items — must run during this task

These are the Group B DPs from 0.76 that were left as unit‑only with specific `observed.md` reasons. They are bounded and unprivileged and must be closed here in `docs/evidence/TASK-0.76/validation-live/`:

- **DP‑76‑08** — Paused shows hold reason (2 min)
- **DP‑76‑11** — Linter Block consumed as Doctor evidence (5 min)
- **DP‑76‑12** — Rate‑limited diagnosis (10 min; loopback tracker)
- **DP‑76‑13** — Hash‑fail diagnosis (10 min; corrupt a piece)
- **DP‑76‑16** — "Run the test" for a read‑only diagnosis (2 min)
- **DP‑77‑17** — "Run the test" hidden for mutating diagnosis (2 min)
- **DP‑76‑18** — Doctor respects Locked (5 min)

If any of these cannot be run in the queue‑feature environment, the specific reason must be written in `observed.md` before the closure report; otherwise the ledger stays `V‑76 OPEN` and 0.77’s completion report says so.

---

## 7. DeepSeek collaboration protocol

Same as prior tasks (§7 of 0.73/0.74/0.75/0.76):
- **Before a DeskPet run:** send script + expected journal sequence; ask for the one assertion that fails if behavior is wrong; add a negative case if none.
- **After a run:** send a redacted slice; ask which expected event is missing and what its absence implies; verify against the manual.
- **On failure:** classify first (queue store / Gate / position restore / Observer helper / score model / reconciler), then open a fix sub‑task.
- **Access:** read‑only. Never send raw magnet URIs, `tr` queries, `rpc-secret`, tracker URLs with query strings, or peer IPs.
- **Record:** transcripts under `docs/evidence/TASK-0.77/deepseek/`; one `deepseek.review` event per exchange.

---

## 8. Evidence paths

```
docs/specs/TASK-0.77-SPEC.md
docs/evidence/TASK-0.77/
  RESULTS.md
  build/                     ← 0/0 log, getVersion, changePosition capability probe
  unit-tests/                ← trx + console log, counts, new pin names
  integration/               ← startup reconcile, engine-restart reconcile, 100-torrent reconcile
  deskpet/DP-77-01/ … DP-77-14/   ← action.md, expected.md, observed.md, screenshots, journal slice, RPC log-tap
  queue-samples/             ← queue_state.db, sample score popover data
  journal-samples/           ← export + byte-scan proof
  soak/DP-77-10/             ← 100-torrent 30-min chart + counters
  deepseek/                  ← transcripts + decisions
  ledger.md                  ← carried from 0.76 + new residuals
docs/evidence/TASK-0.73/validation-live/    ← V-73.1 continues (if reachable)
docs/evidence/TASK-0.76/validation-live/    ← V-76 closes the Group B DPs
MASTER-INDEX.md              ← add TASK 0.77 row (re-confirm 0.72–0.76)
ROADMAP.md / CHANGELOG.md
```

Evidence rule unchanged: missing `observed.md` means the test did not run.

---

## 9. Parallel streams

**V‑73.1** (public DHT) — continue attempting; if the environment still cannot reach a public swarm, remains FORWARD at `R‑73‑01`, unchanged.

**V‑76** (Group B closure) — run the seven DPs listed above; close them live during 0.77; if any fail, the specific reason goes in `observed.md` and the ledger records `V‑76 PARTIAL` rather than silently deferring.

**V‑77** (new) — the 100‑torrent queue reconciliation soak (DP‑77‑10) plus any closure items the loop creates during 0.77. Runs in parallel; closes with 0.77.

---

## 10. Completion‑report format and loop handshake

Post `docs/evidence/TASK-0.77/RESULTS.md`:

```markdown
# TASK 0.77 — Intelligent Download Queue (F5) — Completion Report

## Residual ledger (exact closure state)
R-73-01 FORWARD (public DHT, V-73.1)
R-76-04/05/06 FORWARD (admin-blocked VHD/hosts/adapter — per 0.76 acceptance)
V-76 (Group B: DP-76-08/11/12/13/16/17/18) STATUS: CLOSED | PARTIAL | OPEN (with per-DP state)
R-77-01 … (new)

## Status
COMPLETE | PARTIAL | BLOCKED

## Build
- warnings: N, errors: N
- aria2: getVersion=…, changePosition capability probe result

## Tests
- Unit: passed/total (new pins: N, all §5 names present)
- Integration: passed/total
- DeskPet live: passed/total — DP-77-01 … DP-77-14 (list PASS/PARTIAL/FAIL)
- V-76 live: closed list of the seven Group B DPs, each with observed.md
- Soak: 100 torrents / 30 min — CPU …%, RPC … KB/s, queue.drift_detected count, reconcile count
- Redaction byte scan: pass/fail

## Scope delivered
- [ ] Queue state store + lane model + deterministic lane assignment
- [ ] Position restoration after unpause (T3)
- [ ] Seeder filtering (T9) via Observer helper
- [ ] Manual drag = pin + reorder; Locked pin via overrides
- [ ] Bounded score model (all weights documented)
- [ ] Queue reconciler (startup, engine restart, drift)
- [ ] Queue view + slot bar + score popover + Doctor badge
- [ ] Interaction with resolver, Doctor, overrides
- [ ] Evidence + ledger + master index / ROADMAP / CHANGELOG

## Decisions and deviations
- (any)

## Residual risks and forward references
- R-77-xx … owner: F18 (rules-driven reorder), F19 (scheduler deadline weight), F9 (profile lanes), F6 (bitfield-dependent queue info)
- V-73.1 status
- V-76 status
- Closed in this task: (list)

## DeepSeek review log
- transcripts: docs/evidence/TASK-0.77/deepseek/
- disagreements journaled: N

## Evidence
- docs/evidence/TASK-0.77/RESULTS.md

## Handshake
TASK 0.77 <STATUS> — awaiting user acceptance.
Next requested task: none assigned; do not start a new task number until user confirms.
Loop continues: regression + soak + evidence polish + V-73.1 + V-76 only.
```

Machine‑readable block:

```json
{
  "task": "0.77",
  "status": "complete|partial|blocked",
  "build": {"warnings": 0, "errors": 0},
  "tests": {"unit": {"passed": 0, "total": 0}, "integration": {"passed": 0, "total": 0}, "deskpet": {"passed": 0, "total": 14}},
  "soak": {"torrents": 100, "minutes": 30, "cpu_pct": 0, "rpc_kbps": 0, "drift_detected_count": 0, "reconciled_count": 0},
  "v76": {"status": "closed|partial|open", "closed_dps": []},
  "v73_1": {"status": "forward"},
  "closed_risks": ["R-77-xx"],
  "forward_refs": ["R-73-01", "R-76-04/05/06", "R-77-xx"],
  "evidence": "docs/evidence/TASK-0.77/RESULTS.md",
  "handshake": "awaiting_user_acceptance"
}
```

**Handshake rule:** after posting, keep running regressions, soak, evidence polish, V‑73.1, V‑76. Do **not** start a new task number until the user confirms. If the user says stop, stop.

---

## 11. Definition of done

- [ ] P‑77‑01…06 green; capability probe pinned
- [ ] Unit suite green, 0 warnings / 0 errors, all §5 names present
- [ ] DP‑77‑01…14 green with `observed.md` + screenshots + RPC log‑tap
- [ ] T3 proven live: DP‑77‑01 shows `position.restored` with actual `changePosition` call in RPC log‑tap
- [ ] T9 proven live: DP‑77‑03 shows `active_downloads` and `active_seeds` disjoint and slot bar correct
- [ ] Manual drag pins and survives score reorder (DP‑77‑02); Locked pin survives (DP‑77‑08)
- [ ] Startup reconciliation live (DP‑77‑06); drift detection bounded (DP‑77‑10)
- [ ] Redaction byte scan clean, including queue journal (DP‑77‑11)
- [ ] 0.72 Observer and 0.73 Resolver regressions still PASS (DP‑77‑12)
- [ ] V‑76: the seven Group B DPs closed live or have per‑DP `observed.md` reasons
- [ ] Ledger truthfully reflects R‑73‑01 and R‑76‑04/05/06 as FORWARD, and V‑76 status
- [ ] MASTER‑INDEX has 0.72–0.77 rows; ROADMAP/CHANGELOG updated
- [ ] RESULTS.md + JSON handshake posted

---

**Execute end‑to‑end. The T3 position‑restore and T9 seeder‑filter invariants are the two things this task exists to prove — every other part of F5 is in service of them. Keep V‑76 running so the seven Group B DPs from 0.76 close live during this task, not in a future one. Use DeskPet for every manual test. Do not stop until the user says stop. Do not start TASK 0.78 until the user confirms acceptance of 0.77.**
