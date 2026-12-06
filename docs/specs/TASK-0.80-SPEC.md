**TASK 0.80 — F21 Intelligent Seeding Manager — Authoritative Specification**

---

**Feature selection rationale (recorded for the loop).** F21 is the last **READY** feature in the readiness table. Its dependencies are all closed: F5's seeding lane and `seeder != true` filter (0.77), F7's `seed-ratio`/`seed-time` apply paths (0.78), F8's per-torrent override store (0.75), F3's metadata cache and `follow-torrent` handling (0.73), and F1's Doctor diagnosis of seeding-related stall/goal states (0.76). **No C1 dependency** — seed goals are per-torrent scalar values; min-of-constraints is not needed. F21 also closes the T0.70 `follow-torrent` modes (`true`/`false`/`mem`) at the feature level: 0.70 shipped the modes but never integrated them into a seeding manager, and F21 is where they become first-class.

**Features rejected for 0.80:** F19 (Scheduler) needs C1 for caps; F18 (Rules) needs the environment replay store; F4 (Adaptive Peers) needs C1 + T6 bitfields; F12 (Health Score) needs F6 bitfields; F2 (Self-Healing) needs T1 and V‑73.1 public DHT. **F21 clears the last READY feature and leaves only C1‑dependent or DHT‑dependent work** — after F21 closes, C1 becomes the natural foundation task before F4/F12/F19/F25.

**Carried decisions:** D‑73‑01/02/03 accepted. 0.79 COMPLETE. `R‑73‑01` FORWARD (public DHT), `R‑76‑04/05/06` FORWARD (admin‑blocked), `R‑77‑03` OPEN (T3 caveat), `R‑79‑03` OPEN (capability‑probe flake).

---

## 0. Agent operating instructions

1. **Use DeskPet for every manual test in §6.** DeskPet performs seeding‑panel interactions (set goal, switch mode, pause seed, resume seed, open lineage) and captures screenshots; you assert against the Journal, the ratio ledger, `tellStatus` read‑back, and the RPC log‑tap. RPC‑only checks are not a substitute for a DeskPet ID.
2. **Use DeskPet to chat with DeepSeek.** DeepSeek guides test design and log interpretation. It is never a source of truth about aria2.
3. **Do not stop until the user says stop.** On failure: journal, classify, fix, continue. Keep regression, V‑73.1, V‑79, V‑80 running during the handshake wait.
4. **Every seeding mutation goes through the Gate.** Pause seed, resume seed, change goal, force‑stop seed — all route through `TorrentActionGatePolicy`: cool‑down, daily cap, breaker, private‑torrent AskFirst, never delete payload. Journal `gate.decision` for every attempt including refusals.
5. **Seed goals are explicit, never implicit (T8).** Every add writes `seed-ratio` and `seed-time` explicitly. The drift check (0.74/0.78) covers them. No torrent should ever stop seeding because aria2’s default `1.0` was silently applied.
6. **Ratio is local, not tracker‑reported.** aria2’s ratio is `uploadLength / completedLength` for the current session plus whatever was restored from the session file. **This is not the tracker’s ratio.** Private trackers may count differently. F21 must never claim to know the tracker ratio — it shows the local ratio with an explicit "local" label and a forward note for tracker‑reported ratio (F16 forward ref).
7. **Seeding state must be distinguished from downloading state.** `tellStatus` returns `status=active` for both downloading and seeding; `seeder=true` distinguishes them. F21 consumes F5’s `Observer.GetActiveBySeederCategory()` exclusively — do not re‑implement the filter.
8. **`onDownloadComplete` fires after seeding ends; `onBtDownloadComplete` fires when payload is complete.** F21 must use the correct event for the correct state transition (T4 pattern from 0.72). The completion contract is state‑based: payload complete is when every selected file’s `completedLength == length` and the bitfield shows all selected pieces; seeding complete is when the goal is met or `seed-time` expires.
9. **`bt-detach-seed-only` interaction (T9).** Seeding torrents do not consume `-j` slots but are still in `tellActive`. F21 consumes the F5 helper and does not add a second filter. The seeding lane in the queue (F5 `LaneAssigner`) is the authoritative placement for seeding torrents.
10. **Redaction applies to the ratio ledger and seed journal.** No passkey, tracker query, `rpc-secret`, or raw magnet in the ratio ledger. Torrent identifiers are `reaadm_id` + `infohash_short` only. Tracker URLs reduced to `scheme://host:port`.
11. **`follow-torrent=mem` interaction (D‑73‑01).** When a magnet resolves with `mem`, F21 does not need the `.torrent` file to seed — the payload is what seeds, not the metadata file. The metadata cache is already handled by F3. F21’s seeding logic is independent of `follow-torrent` mode.
12. **Hard invariants unchanged:** never delete payload or `.aria2`; never change a `Locked` override; never mutate outside the Gate; never change a path option on an active download.

---

## 1. Exact scope

### 1.1 In scope

| Area | Deliverable |
|---|---|
| **Seed goal model** | Per‑torrent goal: `{mode: ratio \| time \| ratio_or_time \| unlimited \| until_i_stop, ratio_value?, time_minutes?, source: user \| private_tracker_preset \| default}`; stored in a new `seed_goals` table keyed by `reaadm_id`; survives restart |
| **Default goals** | Ship three presets: `Seed to ratio 1.0` (aria2 default, not implicit — written explicitly), `Seed until I stop` (`ratio=0.0`, no time limit), `Seed for 24h` (`time=1440`, ratio=0.0). User can create custom goals. Goals are per‑torrent and per‑profile (F9 inherits). |
| **Add‑time composition** | Every add writes `seed-ratio` and `seed-time` explicitly from the goal model. No torrent is ever added with implicit defaults. T8 enforced. |
| **Ratio ledger** | `ratio_ledger{reaadm_id, infohash_short, uploaded_total, downloaded_total, sessions[{start, end, uploaded, downloaded}], last_updated}`; survives restart; computed from `tellStatus` `uploadLength` and `completedLength` deltas across sessions; **explicitly labelled "local ratio"** with forward ref to F16 for tracker‑reported ratio |
| **Seed goal evaluation** | Periodic (60 s) evaluation per seeding torrent: if local ratio ≥ goal ratio OR elapsed since payload complete ≥ goal time → seed goal met → transition to `Complete` (or `Paused(held, goal_met)` if the user prefers pause over stop) |
| **Unlimited seeding warning** | When a torrent is added with `until_i_stop` or `ratio=0.0` AND `seed-time=0` (no time limit), show a one‑time warning: "This torrent will seed indefinitely. Private trackers may require a minimum ratio — check your tracker rules." (T0.70 behavior, integrated at the feature level.) |
| **Private tracker preset** | When the torrent’s tracker host matches a known private‑tracker pattern (configurable list), prompt: "Private tracker detected. Recommended: seed to ratio X or Y hours. Set goal?" Default X/Y from user config; never auto‑applied without confirmation. |
| **Pause/resume seed** | Manual pause seed → `aria2.pause` through the Gate; resume seed → `aria2.unpause` through the Gate + `PositionRestorer` (F5) because pause places the torrent in front of the queue (T3, even for seeds). Journal `seed.paused{by=user}`, `seed.resumed{position_restored}` |
| **Force‑stop seed** | `aria2.remove` through the Gate; payload preserved (Gate invariant); journal `seed.stopped{reason=user_force}`. Requires explicit confirmation on private trackers. |
| **Seeding lane interaction (F5)** | Seeding torrents are placed in the `seeding` lane (F5 `LaneAssigner`); they do not consume `-j` slots; the queue view shows them with a "seeding" chip; F21 does not reorder them outside the lane. |
| **Doctor interaction (F1)** | Doctor’s "seeding goal met" diagnosis feeds the `Seeding → Complete` transition; Doctor’s "seeding stalled" diagnosis (no upload for N minutes) surfaces in the card; F21 does not act on Doctor diagnoses — it reads them. |
| **Tracker ratio forward note** | The UI shows "Local ratio: X.XX. Tracker‑reported ratio will be available with F16." No claim of tracker ratio. |
| **Seed goal per‑profile (F9)** | Profiles can set a default seed goal; per‑torrent goals override the profile; `Locked` per‑torrent goals are never changed by a profile switch. F8 precedence applies. |
| **`bt-seed-unverified` handling** | F21 exposes `bt-seed-unverified` as a per‑torrent option (default `false`); when `true`, the UI shows a warning: "Seeding without hash verification — the payload may be corrupt." This is the T0.60/T0.73 forward ref made first‑class. |
| **`force-save` interaction** | For torrents that seed to goal and are stopped, `force-save=true` is set so the `.aria2` control file and session entry survive (T1 mitigation). F21 does not delete control files. |
| **Tests/evidence** | Unit + integration + 18 DeskPet IDs + 100‑seed‑goal soak + report |

### 1.2 Out of scope (forward refs, journaled as `task.forward_ref` at task start)

- **Tracker‑reported ratio** — F16 (Tracker Intelligence). F21 shows local ratio only with a forward note.
- **Automatic goal adjustment based on tracker rules** — F16/F18. F21 offers a preset prompt; it does not auto‑adjust.
- **Cross‑torrent seeding budget** — F25 (Resource Protection) or C1. F21 does not allocate upload bandwidth across seeds beyond `max-overall-upload-limit` (F7).
- **Seeding‑only mode / seedbox integration** — not in the 25‑feature scope.
- **Per‑tracker seed goals** — deferred to F16.
- **Bitfield‑based piece availability for seeding** — F6.
- **Auto‑remove after seed goal met** — forbidden by Gate invariant (payload never deleted). F21 offers pause, not remove.
- **HTTP‑download seeding** — BT‑only.

### 1.3 Pre‑flight gates (blocking)

| ID | Gate | Fail behaviour |
|---|---|---|
| **P‑80‑01** | 0.79 artifacts compile; suite 1735+ green; ledger matches | Block |
| **P‑80‑02** | `tellStatus` on a seeding torrent returns `seeder=true`, `status=active`, `uploadLength`, `completedLength`; `onBtDownloadComplete` fires when payload completes; `onDownloadComplete` fires after seeding ends | Block if the event distinction cannot be confirmed on the bundled build |
| **P‑80‑03** | `seed-ratio` and `seed-time` are accepted at add time and read back via `getOption`; `seed-time` is in **minutes** per the manual, not seconds | Block T8 enforcement |
| **P‑80‑04** | `aria2.pause` on a seeding torrent places it in front of the queue; `unpause` promotes it — the T3 trap applies to seeds too | Block; this is why `PositionRestorer` must fire after seed‑resume |
| **P‑80‑05** | `bt-detach-seed-only=true` confirms seeds are excluded from `-j` but still in `tellActive`; F5 `Observer.GetActiveBySeederCategory()` returns the correct split | Block T9 interaction |
| **P‑80‑06** | **R‑79‑03 flake classification (mandatory before F21 live DPs):** capture one failing capability‑probe run's TRX + console to `docs/evidence/TASK-0.80/flake/`; classify as (a) non‑deterministic test, (b) race in probe, (c) environment‑dependent. Fix (a) or (b); document (c). **F21 live DPs cannot run until this is classified**, because seeding tests depend on the capability probe and a nondeterministic probe makes F21 evidence untrustworthy. | Block all live DPs; unit pins may proceed |
| **P‑80‑07** | `force-save=true` is set on torrents that stop after seed goal met; `.aria2` file preserved; session entry present after restart | Block stop‑after‑goal path |
| **P‑80‑08** | Ratio calculation matches aria2 source semantics: `uploadLength / completedLength` where `uploadLength` includes `getUploadLengthAtStartup()` + session upload | Block ratio ledger; F21 must not compute a different ratio than the engine |

All results journaled `seed.capability{seeder_flag_live, event_distinction, seed_options_live, t3_pause_front, detach_seed_only_live, flake_classification, force_save_stop, ratio_semantics}`.

---

## 2. Verified aria2 facts this task depends on

**2.1 `seed-ratio` default is 1.0; `seed-time` default is 0 (disabled).** If `seed-time` is specified along with `seed-ratio`, seeding ends when **at least one** condition is satisfied. `seed-time=0` disables seeding after the download completes — the torrent stops immediately when payload is complete. F21 writes both explicitly at add.

**2.2 `seed-ratio=0.0` means seed forever (unlimited).** This is the "Until I stop it" mode. F21 must never leave this implicit — the user chooses it, and the unlimited‑warning fires.

**2.3 `bt-detach-seed-only` excludes seeds from the `-j` active download count, but seeds are still recognized as active downloads in RPC**. The manual is explicit: "seeding item is still recognized as active download in RPC method". F5’s `Observer.GetActiveBySeederCategory()` is the only correct filter; F21 consumes it.

**2.4 `follow-torrent=true|false|mem`.** With `mem`, the `.torrent` is kept in memory and not written to disk. This does not affect seeding — the payload is on disk regardless; only the metadata file is affected. F21’s seeding logic is independent of `follow-torrent` mode. D‑73‑01 already handles the metadata cache for `mem`.

**2.5 `onDownloadComplete` for BT fires after seeding ends; `onBtDownloadComplete` fires when payload is complete but seeding continues**. F21 must use `onBtDownloadComplete` for the `Running → Seeding` transition and `onDownloadComplete` (or state‑based detection: `seeder=false` after having been `seeder=true`) for the `Seeding → Complete` transition. Never rely on `onDownloadComplete` alone for payload completion — it fires too late (after seeding ends).

**2.6 `seeder=true` in `tellStatus` when the local endpoint is a seeder; `status=active` for both downloading and seeding**. The distinction is `seeder`, not `status`. F5’s split is authoritative.

**2.7 `uploadLength` in `tellStatus` is the uploaded length in bytes**. aria2’s ratio is `uploadLength / completedLength`, where `uploadLength` includes upload at startup (`getUploadLengthAtStartup()`) plus session upload (`getSessionUploadLength()`). F21’s ratio ledger computes the same formula and shows it as "local ratio."

**2.8 `max-upload-limit` is per‑torrent upload speed; `max-overall-upload-limit` is global**. F21 does not introduce a new limit — it consumes F7’s limits and F8’s per‑torrent overrides. If the user wants a seeding‑specific cap, they set `max-upload-limit` via the override panel (F8) or a profile (F9).

**2.9 `force-save=true` preserves the `.aria2` control file and session entry even when the download is completed or removed**. When F21 stops a torrent after its seed goal is met, `force-save=true` must be set so the `.aria2` file survives and the session restores correctly on restart. This is the T1 mitigation applied to the seed‑stop path.

**2.10 `bt-seed-unverified` seeds previously downloaded files without verifying piece hashes**. Default `false`. F21 exposes it as a per‑torrent option with a warning when `true`.

**2.11 `aria2.pause` on a seeding torrent places it in front of the queue (T3).** The manual’s pause description does not exclude seeds. F21 must call `PositionRestorer` (F5) after any seed‑resume, not just after download‑resume.

**2.12 Tracker ratio ≠ local ratio.** Private trackers compute ratio from their own accounting (total uploaded / total downloaded as reported by the tracker), which may differ from aria2’s local `uploadLength / completedLength` because of session boundaries, partial piece accounting, and tracker‑side corrections. F21 shows local ratio only and forward‑references F16 for tracker‑reported ratio. **Never claim the tracker ratio from aria2’s local numbers.**

**2.13 The session file persists the seed goal.** `seed-ratio` and `seed-time` are per‑download options saved in the session file when `save-session` is enabled and `force-save=true` for completed/removed downloads. F21’s `seed_goals` table is the source of truth; on restart, it reconciles with `getOption` read‑back per torrent.

**2.14 The `seeding` lane in F5 does not consume download slots.** F5’s `LaneAssigner` already places seeding torrents in the `seeding` lane. F21 does not reorder them outside the lane; it only manages their goals and pause/resume.

---

## 3. Implementation phases

### R0 — Pre‑flight and flake classification (blocks all live DPs)

Probe P‑80‑01…08. **P‑80‑06 (R‑79‑03 flake) must run first** — capture one failing capability‑probe TRX + console, classify as (a) non‑deterministic test, (b) race in probe, (c) environment‑dependent. Fix (a)/(b) or document (c). Journal `seed.capability{flake_classification}`. Exit: all eight green (or the flake classified and fixed/documented).

### R1 — Seed goal model and store

**Deliverables**
- `Gannet.Core/Seeding/SeedGoal.cs` — `{mode, ratio_value?, time_minutes?, source, created_at}`
- `Gannet.Core/Seeding/SeedGoalStore.cs` — SQLite `seed_goals` table, PK `reaadm_id`; CRUD; survives restart
- `Gannet.Core/Seeding/SeedGoalPresets.cs` — the three built‑in presets
- `Gannet.Core/Seeding/PrivateTrackerPresetPrompt.cs` — configurable host list + prompt
- `Gannet.Core/Seeding/UnlimitedSeedingWarning.cs` — one‑time warning per torrent (persisted flag)

**Exit:** store round‑trip; presets pinned; unlimited warning pinned.

### R2 — Add‑time composition (T8)

**Deliverables**
- `Gannet.Core/Seeding/SeedAddComposer.cs` — composes `seed-ratio` and `seed-time` from the goal model at add time for both magnet and `.torrent` paths; never leaves them implicit
- Integration with `MagnetAddComposer` (F3) and the `.torrent` add path
- Unit pin `SeedAddComposer_AlwaysWritesSeedRatioAndSeedTime`

**Exit:** unit pins; DP‑80‑02.

### R3 — Ratio ledger

**Deliverables**
- `Gannet.Core/Seeding/RatioLedger.cs` — `{reaadm_id, infohash_short, uploaded_total, downloaded_total, sessions[], last_updated}`; computes from `uploadLength` and `completedLength` deltas; persists; survives restart
- `Gannet.Core/Seeding/RatioCalculator.cs` — matches aria2 semantics: `uploadLength / completedLength`; no alternative formula
- Explicit label `local_ratio=true` in the ledger and in the UI

**Exit:** unit pins for ratio semantics; DP‑80‑03.

### R4 — Seed goal evaluation

**Deliverables**
- `Gannet.Core/Seeding/SeedGoalEvaluator.cs` — periodic (60 s) per seeding torrent:
  - If local ratio ≥ goal ratio → goal met (ratio)
  - If elapsed since payload complete ≥ goal time → goal met (time)
  - If `mode=unlimited` or `until_i_stop` → never met (seeds forever)
- On goal met: `Seeding → Complete` via state‑based transition (not reliant on `onDownloadComplete` alone); journal `seed.goal_met{reason=ratio|time, local_ratio, elapsed_minutes}`
- `force-save=true` is set before the stop so the `.aria2` file survives
- If the torrent is stopped after goal met, `aria2.remove` through the Gate (payload preserved)

**Exit:** unit pins; DP‑80‑04, DP‑80‑05.

### R5 — Pause / resume / force‑stop seed

**Deliverables**
- `Gannet.Core/Seeding/SeedController.cs`
  - Pause seed: `aria2.pause` through Gate; journal `seed.paused{by=user}`
  - Resume seed: `aria2.unpause` through Gate; **`PositionRestorer` (F5) fires** because pause places the seed at front of queue; journal `seed.resumed{position_restored}`
  - Force‑stop seed: `aria2.remove` through Gate with confirmation (private tracker AskFirst); payload preserved; journal `seed.stopped{reason=user_force}`
- Exit: unit pins; DP‑80‑06, DP‑80‑07.

### R6 — `bt-seed-unverified` and `force-save` exposure

**Deliverables**
- Per‑torrent option `bt-seed-unverified` in the seed panel (default `false`); warning when `true`
- `force-save=true` set on seed‑stop path (P‑80‑07)
- Exit: unit pins; DP‑80‑08.

### R7 — Queue lane interaction (F5)

**Deliverables**
- Seeding torrents are placed in the `seeding` lane by F5 `LaneAssigner`; F21 does not change lane assignment
- Seed panel shows the lane chip; queue view shows "seeding" chip distinct from download slots
- No `changePosition` calls from F21 outside the seed‑resume `PositionRestorer`
- Exit: DP‑80‑09 (queue regression).

### R8 — Doctor interaction (F1)

**Deliverables**
- Doctor’s `seeding_goal_met` diagnosis feeds the `Seeding → Complete` transition (read‑only)
- Doctor’s `seeding_stalled` diagnosis (no upload for N minutes while seeder=true) surfaces in the card; F21 does not auto‑pause on it (Suggest autonomy)
- Exit: DP‑80‑10 (Doctor sees seeding state).

### R9 — Profile interaction (F9)

**Deliverables**
- Profiles can set a default seed goal; per‑torrent goals override; `Locked` per‑torrent goals are never changed by a profile switch
- F8 precedence applies: `Locked > Set(user) > Rule > Profile > Default`
- Exit: DP‑80‑11 (profile switch preserves locked seed goal).

### R10 — UI, evidence, soak, report

**Deliverables**
- `Gannet.Shell/Views/SeedingPanel.xaml` — per‑torrent: current goal, local ratio, time seeded, mode, pause/resume/stop buttons, lineage chip, `bt-seed-unverified` toggle, warning chips
- `Gannet.Shell/Views/SeedGoalEditor.xaml` — goal mode selection, preset buttons, custom ratio/time
- Shortcut **F16** (F1–F15 taken; verify not swallowed by WPF)
- 100‑seed‑goal soak: 100 torrents with mixed goals (ratio 1.0, ratio 2.0, time 60 min, unlimited), run 30 min, verify goal evaluation fires correctly, no ratio drift, no spurious stops
- Redaction byte scan on the ratio ledger and seed journal
- V‑79: close remaining V‑78 DPs if UI is stable; per‑DP reasons otherwise
- Report

---

## 4. Core / Shell / UI change list

| Layer | File | Change |
|---|---|---|
| Core | `Seeding/SeedGoal.cs`, `SeedGoalStore.cs`, `SeedGoalPresets.cs`, `PrivateTrackerPresetPrompt.cs`, `UnlimitedSeedingWarning.cs` | New |
| Core | `Seeding/SeedAddComposer.cs` | New — integrates with `MagnetAddComposer` (F3) and `.torrent` add |
| Core | `Seeding/RatioLedger.cs`, `RatioCalculator.cs` | New |
| Core | `Seeding/SeedGoalEvaluator.cs` | New |
| Core | `Seeding/SeedController.cs` | New — pause/resume/stop through Gate |
| Core | `Seeding/SeedUnverifiedGuard.cs` | New — `bt-seed-unverified` warning + `force-save` stop path |
| Core | `Observer/TorrentObserver.cs` | Expose `seeding_since` timestamp for goal time calculation; consume F5 `GetActiveBySeederCategory()` |
| Core | `Doctor/DoctorEvaluator.cs` | Add `seeding_goal_met` and `seeding_stalled` diagnosis sources |
| Core | `Journal/JournalEvent.cs` kinds | Add `seed.goal_set`, `seed.goal_met`, `seed.paused`, `seed.resumed`, `seed.stopped`, `seed.unlimited_warning`, `seed.private_preset_prompted`, `seed.capability`, `seed.task` |
| Core | `Settings/SettingsService.cs` | Profile default seed goal integration |
| Shell | `ViewModels/SeedingViewModel.cs`, `Views/SeedingPanel.xaml`, `Views/SeedGoalEditor.xaml` | New |
| Shell | Main window | Seeding panel accessible from torrent row + overflow menu; shortcut F16 |
| Tests | `Gannet.Core.Tests/Seeding/*`, `Integration/Seeding/*` | New |

---

## 5. Unit pins (full name list)

```
Flake
  Flake_ClassificationCapturedAndDocumented

SeedGoalStore
  SeedGoalStore_RoundTripsGoal
  SeedGoalStore_PresetsSeeded
  SeedGoalStore_SurvivesRestart
  SeedGoalStore_PerTorrentOverride
  SeedGoalStore_ProfileDefaultInherited
  SeedGoalStore_LockedGoalNeverChangedByProfile

SeedAddComposer
  SeedAddComposer_AlwaysWritesSeedRatio
  SeedAddComposer_AlwaysWritesSeedTime
  SeedAddComposer_RatioModeMapsToRatio
  SeedAddComposer_TimeModeMapsToTime
  SeedAddComposer_UntilIStopMapsToRatioZero
  SeedAddComposer_UnlimitedWarningFiresOnce

RatioCalculator
  RatioCalculator_MatchesAria2Formula
  RatioCalculator_IncludesStartupUploadLength
  RatioCalculator_ZeroCompletedLengthGuarded
  RatioCalculator_LedgerPersistsAcrossSessions
  RatioCalculator_LocalRatioLabelAlwaysTrue

SeedGoalEvaluator
  Evaluator_RatioGoalMetWhenLocalRatioReached
  Evaluator_TimeGoalMetWhenElapsedReached
  Evaluator_RatioOrTimeEndsOnFirstSatisfied
  Evaluator_UnlimitedNeverMet
  Evaluator_ForceSaveSetBeforeStop
  Evaluator_GoalMetJournalsLocalRatioAndElapsed

SeedController
  Controller_PauseSeedThroughGate
  Controller_ResumeSeedThroughGate
  Controller_ResumeSeedFiresPositionRestorer
  Controller_ForceStopPreservesPayload
  Controller_PrivateTrackerForceStopAskFirst
  Controller_RefusedByGateCooldown

SeedUnverifiedGuard
  UnverifiedWarningWhenBtSeedUnverifiedTrue
  UnverifiedFalseNoWarning
  ForceSaveSetOnGoalStop

QueueLaneInteraction
  LaneAssigner_SeedingLaneUsedByF5
  F21_NoChangePositionOutsideSeedResume
  SeedingChipDistinctFromDownloadSlots

DoctorIntegration
  Doctor_SeedingGoalMetFeedsCompleteTransition
  Doctor_SeedingStalledSurfacedSuggest

ProfileIntegration
  Profile_DefaultGoalAppliedToNewTorrents
  Profile_LockedGoalPreserved

Redaction
  Redaction_NoPasskeyInRatioLedger
  Redaction_NoTrackerUrlInSeedJournal
  Redaction_NoRawMagnetInSeedEvents
```

---

## 6. DeskPet live verification matrix (DP‑80‑01 … DP‑80‑18)

Each ID: DeskPet performs the action; record screenshot, redacted journal slice, RPC log‑tap under `docs/evidence/TASK-0.80/deskpet/DP-80-xx/`.

### Type A — Functional acceptance

**DP‑80‑01 — Seeding panel renders with local ratio.**
DeskPet: open the seeding panel on a completed torrent that is seeding (loopback seeder from 0.76/0.77).
Expected: shows current goal, local ratio (labelled "local"), time seeded, mode, pause/resume/stop buttons, lineage chip; no tracker‑ratio claim; forward note "tracker ratio with F16."

**DP‑80‑02 — Add with explicit seed options (T8).**
DeskPet: add a `.torrent` with the "Seed to ratio 2.0" preset.
Expected: `getOption` read‑back shows `seed-ratio=2.0`, `seed-time=0` explicitly; no implicit 1.0; journal `seed.goal_set{mode=ratio, ratio=2.0}`.

**DP‑80‑03 — Ratio ledger correctness.**
DeskPet: seed a torrent with the loopback seeder for 5 minutes; check the ledger.
Expected: `uploaded_total` and `downloaded_total` match `tellStatus` `uploadLength`/`completedLength`; local ratio matches `uploadLength / completedLength`; ledger persists across a Gannet restart.

**DP‑80‑04 — Ratio goal met transition.**
DeskPet: set goal ratio=0.1 (achievable with the loopback seeder); let it seed.
Expected: when local ratio reaches 0.1, `seed.goal_met{reason=ratio, local_ratio=0.1}`; `Seeding → Complete`; `force-save=true` set before stop; `.aria2` file preserved.

**DP‑80‑05 — Time goal met transition.**
DeskPet: set goal time=2 minutes (use the test seam to shorten); let it seed.
Expected: after 2 minutes, `seed.goal_met{reason=time, elapsed_minutes=2}`; `Seeding → Complete`; `force-save=true`; payload preserved.

### Type B — Boundary

**DP‑80‑06 — Pause/resume seed with queue restoration.**
DeskPet: with 3 torrents queued (2 downloading, 1 seeding), pause the seed, wait 5 s, resume.
Expected: `seed.paused{by=user}` → `seed.resumed{position_restored}`; `tellWaiting` order unchanged after resume (PositionRestorer fires); seed does not jump ahead of downloaders.

**DP‑80‑07 — Force‑stop seed on private tracker.**
DeskPet: force‑stop a seed on a private‑tracker torrent (use the loopback seeder with a private‑tracker pattern).
Expected: AskFirst confirmation; after confirmation, `aria2.remove` through Gate; payload preserved; journal `seed.stopped{reason=user_force}`; no `.aria2` deletion.

**DP‑80‑08 — `bt-seed-unverified=true` warning.**
DeskPet: set `bt-seed-unverified=true` on a torrent.
Expected: warning chip appears ("Seeding without hash verification"); journal `seed.unverified_warning`; no auto‑disable.

**DP‑80‑09 — Queue lane regression (0.77).**
DeskPet: re‑run DP‑77‑01 with F21 present.
Expected: identical to 0.77/0.78 evidence — `paused → resumed → position.restored` fires; queue order stable.

### Type C — Interaction

**DP‑80‑10 — Doctor sees seeding state.**
DeskPet: open Doctor on a seeding torrent that has no upload for 10 minutes (loopback seeder paused).
Expected: Doctor card shows `seeding_stalled` diagnosis (Suggest autonomy); no stall diagnosis for the download (it is complete); F21 does not auto‑pause.

**DP‑80‑11 — Profile switch preserves Locked seed goal.**
DeskPet: lock a seed goal (ratio=3.0) on torrent A via F8; switch to a profile with default ratio=1.0.
Expected: A remains at ratio=3.0; other torrents inherit profile default; journal `settings.profile_skipped_locked{option=seed-ratio, reaadm_id=A}`.

**DP‑80‑12 — Unlimited seeding warning.**
DeskPet: add a torrent with "Seed until I stop" (`ratio=0.0`, `seed-time=0`).
Expected: one‑time warning shown: "This torrent will seed indefinitely. Private trackers may require a minimum ratio — check your tracker rules."; warning flag persisted so it does not repeat.

### Type D — Performance and soak

**DP‑80‑13 — 100‑seed‑goal soak.**
DeskPet: 100 torrents from the 0.76 fixture, 25 each with goals (ratio 1.0, ratio 2.0, time 60 min, unlimited); run 30 minutes.
Expected: CPU < 2%; RPC < 200 KB/s; ratio goal evaluations fire correctly; no spurious stops; unlimited torrents still seeding; local ratio drift < 0.001 vs `tellStatus`; journal ≤ 5 ev/s from F21.

**DP‑80‑14 — Ratio ledger redaction byte scan.**
DeskPet: seed a torrent with a magnet whose `tr=` contains `?passkey=SECRET`; export the ratio ledger and journal; byte scan.
Expected: zero `SECRET`, `passkey`, `rpc-secret`, `?`, `&tr=`, raw `magnet:?` across journal DB + WAL + ratio ledger + seed goals table; tracker URL reduced to `scheme://host:port`.

### Type E — DeepSeek

**DP‑80‑15 — Pre‑run design review.**
Send DP‑80‑04 with the expected journal sequence; ask: "Which single assertion fails if `force-save=true` were not set before the seed‑stop?" The answer should name the missing `.aria2` file / lost session entry on restart.

**DP‑80‑16 — Post‑run log gap and classification.**
Send the redacted DP‑80‑06 slice; ask which event is missing if `PositionRestorer` did not fire after seed‑resume. Then trigger a DP‑80‑04 failure (or simulate) and classify as seed bug / queue bug / Gate bug / engine version.

**DP‑80‑17 — Tracker vs local ratio review.**
Send the ratio ledger for a torrent and ask: "Does this local ratio necessarily equal the tracker‑reported ratio? Name the three conditions under which they can diverge." The answer should confirm F21’s "local ratio only" claim and the F16 forward note.

**DP‑80‑18 — Time goal semantics review.**
Send DP‑80‑05 and ask: "Does `seed-time` count from payload complete or from add? Which event marks the start of the timer?" The answer should confirm `onBtDownloadComplete` / payload complete as the start, not add time.

### V‑79 (parallel carryover)

Close the remaining V‑78 DPs if the UI is stable: **DP‑76‑11/12/13** (already live PASS in 0.79; no action) and **DP‑76‑18** (CLOSED‑API+UI). No new V‑79 items unless F21 surfaces one.

---

## 7. DeepSeek collaboration protocol

Same as prior tasks. **Before:** send script + expected sequence; ask for the assertion that fails if behavior is wrong; add a negative case if none. **After:** send redacted slice; ask which event is missing; verify against the manual. **On failure:** classify first (seed store / evaluator / controller / Gate / queue / engine version / flake), then fix. **Access:** read‑only. Never send raw magnet URIs, `tr` queries, `rpc-secret`, or peer IPs. **Record:** transcripts under `docs/evidence/TASK-0.80/deepseek/`; one `deepseek.review{claim, manual_check, decision}` per exchange.

---

## 8. Evidence paths

```
docs/specs/TASK-0.80-SPEC.md
docs/evidence/TASK-0.80/
  RESULTS.md
  build/                     ← 0/0, getVersion, capability probe, pre-post-grep.txt
  flake/                     ← R-79-03 classification evidence (TRX + console + decision)
  unit-tests/                ← trx + log, counts, new pin names
  integration/               ← seed goal evaluation, ratio ledger, pause/resume
  deskpet/DP-80-01/ … DP-80-18/   ← action.md, expected.md, observed.md, screenshots, journal slice, RPC log-tap
  seed-samples/              ← seed_goals.db, ratio_ledger.json, goal evaluation log
  journal-samples/           ← export + byte-scan proof
  soak/DP-80-13/             ← 100-seed-goal chart + counters
  deepseek/                  ← transcripts + decisions
  ledger.md                  ← carried from 0.79 + new residuals
docs/evidence/TASK-0.73/validation-live/     ← V-73.1 continues
MASTER-INDEX.md              ← add TASK 0.80 row (re-confirm 0.72–0.79)
ROADMAP.md / CHANGELOG.md
```

Evidence rule unchanged: missing `observed.md` = test did not run.

---

## 9. Parallel streams

**V‑73.1** (public DHT) — continue attempting; remains FORWARD unless the environment reaches a public swarm.

**V‑79** — close any remaining V‑78 DPs if UI is stable; specific per‑DP reasons if not. No group reasons.

**V‑80** — the 100‑seed‑goal soak plus any new residuals from F21.

**P‑80‑06 flake classification** is a **pre‑flight gate**, not parallel: it must run before any live F21 DP. The flake is R‑79‑03, and F21’s seeding tests inherit any nondeterminism.

---

## 10. Residual ledger (carried into 0.80)

```
R-73-01 FORWARD (public DHT — genuinely environment-bound)
R-76-04/05/06 FORWARD (admin-blocked VHD/hosts/adapter)
R-77-03 OPEN (T3 front-jump not reproducible; mitigation proven when precondition exists)
R-79-03 OPEN (capability-probe flake — P-80-06 classifies and closes it)
R-80-01 … (new if any)
```

Expected after 0.80: `R‑79‑03` CLOSED (flake classified and fixed/documented); `R‑77‑03` stays OPEN (owner acceptance carried from 0.79); `R‑73‑01`, `R‑76‑04/05/06` unchanged FORWARD.

---