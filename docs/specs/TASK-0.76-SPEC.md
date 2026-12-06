**TASK 0.76 — P0 Exit Gate Closure + R‑74‑02 + R‑74‑03 + F1 Torrent Doctor**

**Why this task exists, and why it starts with closures, not with a feature.** The 0.75 report is honest: production wiring is in place, `applied_normalized` is unit‑proven, the Linter is delivered (10 rules + 3 stubs + panel + badge), and the live panel rendered 5 findings. But the **P0 exit gate did not close** because the disposable torrent's GID was paused when the apply was attempted, so the live receipt came back `engine_error`. That is the correct place to stop a task — and the correct place for the next task to **begin**. F1 Doctor cannot be built on a production wiring path that has never successfully applied a live option to an active torrent, because Doctor's "is it me or the swarm" logic and the Linter‑as‑evidence seam both assume the apply‑and‑read‑back path is real. **The closures come first, then F1.** If the closures do not close, the task is PARTIAL and does not proceed to Doctor.

**Feature selection rationale (recorded for the loop):** F1 Doctor is **SPEC** in the readiness table, not BLOCKED, because its residual dependencies have been delivered:
- The 0.72 casebook supplies all 15 error‑code mappings plus the code‑2 placeholder (now owned by 0.73).
- The 0.72 Observer supplies the `Allocating` and `Verifying` states (T5 mitigation) that Doctor must exclude from stall/health judgement.
- The 0.75 Linter supplies structured findings that Doctor consumes as additional evidence.
- The only real F1 gaps are: (i) two new casebook rows (rate‑limited T11, hash‑fail), (ii) a minimal per‑network baseline, (iii) an explicit forward‑ref to F6 for bitfield‑dependent diagnoses. All three are scoped inside this task. No C1, no T3, no T6 bitfields are required.

**Carried decisions:** D‑73‑01, D‑73‑02, D‑73‑03 accepted. R‑73‑01 / R‑73‑02 still FORWARD via V‑73. R‑74‑01 / R‑74‑02 / R‑74‑03 OPEN and will close here. R‑75‑01 OPEN and will close here.

---

## 0. Agent operating instructions

1. **Use DeskPet for every manual test in §6.** DeskPet performs the UI actions (open Doctor card, open Linter panel, apply an option, inject drift, run soak) and captures screenshots; you assert against the Journal, the receipts, the override store, and the engine read‑back. RPC‑only checks are not a substitute for a DeskPet ID.
2. **Use DeskPet to chat with DeepSeek.** DeepSeek guides test design and log interpretation. It is never a source of truth about aria2.
3. **Do not stop until the user says stop.** On a failed test: journal, classify, open a fix sub‑task, move on. Keep regression, evidence polish, and V‑73 running during the handshake wait.
4. **Phase A is the P0 exit gate and is non‑negotiable.** F1 Doctor cannot begin until DP‑76‑01 through DP‑76‑04 all PASS live against a **genuinely active** torrent. If any of the four fails, the task is PARTIAL and stays in Phase A. Do not "proceed and revisit" — the whole point of the closure is that the last task already tried that.
5. **Doctor is read‑only in this task.** It produces diagnoses, cards, and suggested actions. It does not heal, does not pause, does not apply options. Self‑healing (F2) is out of scope, and the Linter‑as‑evidence seam is read‑only by design.
6. **Hard invariants unchanged:** never delete payload or `.aria2`; never change a `Locked` override; never store a passkey, tracker query, `rpc-secret`, or raw magnet; never mutate outside the Gate; never change a path option on an active download.

---

## 1. Exact scope

### 1.1 In scope

**Phase A — P0 exit gate closure (blocks Phases B, C, D)** — closes **R‑74‑01** and **R‑75‑01**

| Deliverable | Details |
|---|---|
| Active torrent for live apply | Obtain a genuinely active GID using the loopback `.torrent` fixture already used in 0.73 (or a small public torrent if reachable). Do **not** use a paused/downloading‑not‑yet‑active GID. Confirm via `tellActive` that `status=active`, `seeder=false` (or `true` if seeding for the seed‑option test), and `downloadSpeed>0` or `uploadSpeed>0`. |
| Re‑run DP‑75‑01 (RESTART‑RESUME refusal on active) | Live `bt-tracker` apply on the active torrent must refuse with `override.apply_deferred`; RPC log‑tap must show **zero** `changeOption` calls for that option; uptime counter must be continuous. |
| Re‑run DP‑75‑02 (RESTART‑FRESH refusal on active) | Live `dir` apply on the active torrent must refuse with `override.apply_deferred`; zero `changeOption` calls; **payload size unchanged**; **no orphan file** created (T2 safety proof). |
| Re‑run DP‑75‑03 (live drift injection) | Apply `max-upload-limit=1M` on the active torrent (real engine); mutate the option outside Gannet via raw RPC; wait for drift poll; assert `settings.drift`, auto re‑apply (public Set), override store retains `1M`. |
| Re‑run DP‑75‑04 (read‑back normalization, active) | Apply `bt-request-peer-speed-limit=50K` on the active torrent; assert receipt is `applied_normalized{requested=50K, read_back=51200}`; store adopts the canonical `51200`; UI shows `50K → 51200 (engine normalized)`. |
| Ledger update | `R‑74‑01 CLOSED`, `R‑75‑01 CLOSED`, `R‑74‑02 CLOSED`, `R‑74‑03 CLOSED` (once Phase C completes). |

**Phase B — R‑74‑02 closure**

Fold into Phase A DP‑76‑04: the live drift injection test with an active torrent closes R‑74‑02. No separate phase is needed; the phase marker exists only in the ledger.

**Phase C — R‑74‑03 closure**

| Deliverable | Details |
|---|---|
| 100‑torrent 30‑min periodic‑Linter wall‑clock soak | Open 100 torrents (mix of `.torrent` fixtures and magnets); Linter periodic enabled at 300 s; close panels; run 30 min; record CPU, RPC KB/s, journal events/s, `linter.run` finding counts per cycle, and **zero** engine mutations from Linter. Closes R‑74‑03. |

**Phase D — F1 Torrent Doctor (the feature)**

| Area | Deliverable |
|---|---|
| **Diagnosis model** | `Diagnosis { cause, evidence{}, confidence, one_test, suggested_action, autonomy_suggestion, sample_age_s, forward_ref? }`; `DoctorCard { torrent_id, diagnoses[≤3], verdict_summary }` |
| **Diagnosis sources** (aggregated, ranked, capped at 3) | (1) Error‑code casebook (0.72 + new rows); (2) Observer state (`Allocating`/`Verifying`/`Paused(held)`/`Running`); (3) Linter findings (0.75); (4) "is it me or the swarm" aggregator; (5) per‑network baseline; (6) hash‑fail row; (7) rate‑limited row (T11) |
| **"Is it me or the swarm" first diagnostic** | Aggregate across all torrents: if ≥ N torrents stalling simultaneously AND network adapter state is down/changed → "local (network)"; if only this torrent stalling → "torrent‑specific (swarm/tracker)"; if disk full → "local (disk)" before "swarm"; if engine unresponsive → "local (engine)". Required: **the local‑cause diagnosis must precede any swarm‑cause diagnosis when both apply**, because the Doctor's honesty principle is "rule out your own side first". |
| **Per‑network baseline (minimal)** | Classify active adapter: `lan | wan | metered | unmetered`; compute rolling median down/up over the last 30 min on this adapter class; Doctor compares current torrent speed to the class median to phrase "stalled for this network" vs "stalled". No per‑SSID, no per‑hotspot (forward ref to a later task). Baseline stored in a new `network_baseline` store. |
| **New casebook rows** | (a) **Tracker rate‑limited** (T11): evidence `{min_interval_s, retry_after_s, tracker_host}`, confidence High; one test: retry within min‑interval is refused; autonomy Suggest. (b) **Hash‑fail** (piece corrupt): evidence `{piece_index?, retry_count, verify_pending}`, confidence Medium; one test: re‑check integrity confirms. |
| **Exclusion rules** | `Allocating`, `Verifying`, `Paused(held)`, `Seeding` (unless goal‑related), and `Complete` are **not** "stuck". A Doctor card for a paused torrent shows the hold reason, not a stall diagnosis. This is the C6 fix applied to F1. |
| **Doctor card UI** | Per‑torrent card accessible from the row’s overflow menu (shortcut **F11** — F1–F10 are taken; verify not swallowed); diagnoses ranked by confidence (highest first); evidence drawer; confidence label (High/Medium/Low); sample age label ("as of N s ago"); forward‑ref badges for F6/F2/F23 dependent checks; **no auto‑fix button** |
| **"One test" executability** | Every diagnosis’s `one_test` must be a callable function from a `DoctorOneTestRegistry`. The card shows a "Run the test" button when the test is safe (read‑only checks are safe; the button is hidden for tests that would require mutation). This is what makes the Doctor's "one test per diagnosis" claim real rather than decorative. |
| **Evidence source priority** | Doctor consumes: Journal (primary), Linter findings (secondary), Observer state (secondary), engine read‑back (tertiary). If sources disagree, Doctor shows the disagreement rather than picking one. |
| **Performance** | Doctor card for 100 torrents refreshes within 5 s; a single card opens within 500 ms; no `getPeers`; no bitfield calls (forward ref to F6). |
| **Tests/evidence** | Unit + integration + Doctor DP‑76‑07 through DP‑76‑20 + DeepSeek DP‑76‑21 + report |

### 1.2 Out of scope (forward references, each journaled once at task start as `task.forward_ref`)

- **Bitfield‑dependent diagnoses** ("last pieces missing", per‑peer availability) — F6. Doctor shows a forward‑ref badge ("will be added with F6").
- **Self‑healing rungs (F2)** — Doctor suggests but never acts. Rung 4 (force‑save) remains blocked.
- **Privacy Guard diagnoses** — F23.
- **Scanner diagnoses beyond Linter** — F24.
- **Extended per‑network baseline** (per‑SSID, per‑hotspot, roaming history) — later task.
- **Live Settings UI (F7)** — Doctor’s suggested actions point to the override panel row but do not apply.
- **Automatic remediation** — none.
- **Doctor for HTTP downloads** — forward ref; F1 is BT‑only in this task.

### 1.3 Pre‑flight IDs (blocking)

| ID | Check | Fail behaviour |
|---|---|---|
| **P‑76‑01** | 0.75 artifacts compile; suite 1481 green | Block; journal `task.blocked{reason=foundation_missing}` |
| **P‑76‑02** | An **active** torrent can be produced in the test environment using the loopback `.torrent` fixture (or a small public torrent); `tellActive` confirms `status=active` and non‑zero up/down speed | Block Phase A; the whole task waits until an active torrent is reachable |
| **P‑76‑03** | Network adapter state is queryable from the process (`NetworkInterface.GetIsNetworkAvailable`, adapter class, meter rate if Windows 10+); per‑network baseline store writable | Block per‑network baseline only; Doctor proceeds without baseline with forward note |
| **P‑76‑04** | Windows disk free/volume type query works for the torrent’s `dir` (needed for "local (disk)" precedence) | Block that precedence rule only; Doctor still functions |
| **P‑76‑05** | Linter findings are consumable as a read‑only stream (delivered 0.75; unit‑verified that a Linter finding flows into Doctor evidence) | Block Linter‑as‑evidence; Doctor falls back to errorCode + Observer only |

All results journaled as `doctor.capability{active_torrent_reachable, adapter_query, disk_query, linter_seam}`.

---

## 2. Verified aria2 facts and prior‑task dependencies this task uses

**2.1 The production `changeOption` path is now real (0.75).** `OverrideService.UseRealEngine` invokes `Aria2Engine.ChangeOptionAsync` and reads back via `GetOptionsAsync`. Phase A exercises this path on an **active** torrent for the first time. The seam is now a test double only.

**2.2 Engine normalization is not drift.** `bt-request-peer-speed-limit=50K` reads back as `51200` on the bundled 1.37.0. `applied_normalized{requested, read_back}` is the receipt status; store adopts the read‑back canonical value. Proven unit‑level in 0.75; Phase A proves it live against an active torrent.

**2.3 `Allocating` and `Verifying` are Observer states (0.72).** Doctor excludes them from stall/health judgement (T5 mitigation). A torrent that is `Allocating` with `downloadSpeed=0` is not "stuck" — the Doctor card shows the allocation state and the on‑disk growth trend.

**2.4 The 0.72 casebook covers codes 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 25, 26, 27, 28.** Code 2 (timeout) is owned by the resolver (0.73) and mapped to `Parked{no_metadata_source}` — Doctor inherits this and does not re‑diagnose. All 15 entries have evidence fields, confidence, one test, autonomy suggestion. Doctor consumes them; Doctor does not re‑implement them.

**2.5 `bt-tracker-interval` overrides the tracker‑returned interval and ignores min‑interval (T11).** Doctor uses this for the "Tracker rate‑limited" diagnosis. Linter blocks the config; Doctor diagnoses the symptom when a non‑Gannet‑controlled tracker rate‑limits regardless.

**2.6 `exit status` is the session’s last error, not a crash flag** (0.72 fact). Doctor distinguishes "engine exited with code X" from "engine still running, torrent errored with code X". Evidence fields differ; the two diagnoses are separate rows.

**2.7 The "is it me or the swarm" principle is behavioral, not just semantic.** The review said Doctor must answer "is it me or the swarm" first. Concretely: if the local side is provably at fault (network down, disk full, engine hung), that diagnosis ranks above any swarm‑side diagnosis. If the local side is provably fine (network up, disk free, engine responsive) and only this torrent is stalling, the swarm‑side diagnosis ranks first. Doctor must produce a verdict summary line that states the ranking.

**2.8 `Locked` overrides are never changed by Doctor.** Doctor may suggest changing an option, but if the option is `Locked`, the suggestion chip shows "Locked — unlock first" and clicking it routes to the F8 unlock Gate action, not to the apply path.

**2.9 The Linter is not the Gate.** Doctor consumes Linter findings as evidence but does not enforce them. If the Gate later refuses an apply, that is a Gate event, not a Doctor event. Doctor explains why.

**2.10 Per‑network baseline is a rolling median, not a hard threshold.** A torrent is "stalled for this network" if its speed is < 25 % of the class median sustained for ≥ 60 s and the class median itself is > 100 KB/s (i.e., the network is genuinely fast right now). If the network is itself slow, the Doctor says "network is slow right now" rather than "this torrent is stalled". This is what makes the Doctor useful for the "is it me or the swarm" question.

---

## 3. Implementation phases

### Phase A — P0 exit gate (blocks B, C, D)

**A.1** Acquire an active torrent (fixture). Verify state in Journal (`observer.state.changed → Running`).
**A.2** Run DP‑76‑01 (RESTART‑RESUME refusal), DP‑76‑02 (RESTART‑FRESH refusal), DP‑76‑03 (live drift injection), DP‑76‑04 (read‑back normalization) via DeskPet.
**A.3** All four must reach PASS in `observed.md` with screenshots, journal slices, and RPC log‑tap evidence showing zero unauthorized `changeOption` calls.
**A.4** Update ledger: R‑74‑01, R‑75‑01, R‑74‑02 CLOSED. DP‑75‑01/02/03/04 in 0.75’s evidence tree are annotated `superseded_by=DP-76-01/02/03/04`.

**Exit gate:** all four DPs PASS live. If any fails, task is PARTIAL and stops here. Do not proceed to B, C, or D.

### Phase B — R‑74‑02 closure
Folded into A.3 (DP‑76‑03). Ledger updated in A.4.

### Phase C — R‑74‑03 closure

**C.1** 100‑torrent soak, periodic Linter at 300 s, 30 min wall clock. **C.2** Evidence: CPU chart, RPC KB/s, journal ev/s, per‑cycle `linter.run{finding_count}`, zero engine mutations from Linter. **C.3** Ledger update: R‑74‑03 CLOSED.

**Exit gate:** soak within budget; zero Linter→engine calls. If exceeded, PARTIAL and record the overage as R‑76‑xx.

### Phase D — F1 Torrent Doctor

**D.1 — Domain model and stores**
- `Gannet.Core/Doctor/Diagnosis.cs`, `DoctorCard.cs`
- `Gannet.Core/Doctor/DoctorEvaluator.cs` — pure function: `(Context) → DoctorCard`
- `Gannet.Core/Doctor/DoctorContext.cs` — read‑only: engine options, `tellActive`/`tellWaiting`/`tellStopped` snapshot, Journal slice, Linter findings, adapter state, disk state, per‑network baseline
- `Gannet.Core/Doctor/DiagnosisRanker.cs` — ranking + cap at 3 + "is it me or the swarm" precedence
- `Gannet.Core/Doctor/DoctorOneTestRegistry.cs` — one executable test per diagnosis
- `Gannet.Core/Doctor/NetworkBaselineStore.cs` — SQLite table `network_baseline{class, ts, median_down, median_up, sample_count}`
- Journal kinds: `doctor.evaluated{torrent_id, diagnosis_count, verdict_summary}`, `doctor.one_test_run{test_id, result}`

**D.2 — Diagnosis sources**
- Consume 0.72 casebook entries (all 15) via existing `Aria2ErrorCodeCasebook`
- Add 2 new entries: `TrackerRateLimited`, `HashFail` — follow the same `ErrorCodeEntry` shape (evidence, confidence, one test, autonomy)
- Consume Observer states via `DoctorContext.torrents`
- Consume Linter findings via `LinterExecutor.GetFindings(identity_key)` (read‑only API added here)
- "Is it me or the swarm" aggregator over `DoctorContext.torrents`
- Per‑network baseline over `DoctorContext.adapter_state` + `NetworkBaselineStore`
- Exclusion rules: `Allocating`, `Verifying`, `Paused(held)`, `Complete` — not stuck

**D.3 — Ranking and cap**
- Rank: local‑cause diagnoses (network down, disk full, engine hung) above torrent‑cause (tracker dead, few peers) above forward‑ref stubs
- Cap at 3 highest‑confidence diagnoses; the rest stay in a "more" drawer
- Verdict summary line: one sentence, phrased in Doctor’s voice

**D.4 — One‑test execution**
- `DoctorOneTestRegistry.Run(test_id, context) → OneTestResult{passed, elapsed_ms, evidence}` — only read‑only tests are wired; tests that would mutate are stubbed as `requires_autonomy=AskFirst` and the card hides the "Run" button
- Journal `doctor.one_test_run`

**D.5 — UI (Doctor card)**
- `Gannet.Shell/ViewModels/DoctorCardViewModel.cs`
- `Gannet.Shell/Views/DoctorCard.xaml` — diagnoses list with severity chips, evidence drawer, confidence label, sample age label, forward‑ref badges, "Run the test" button where safe, "More (N)" drawer for overflow diagnoses
- Shortcut **F11** (F1–F10 taken; verify not swallowed by WPF)
- Card entry points: torrent row overflow menu; double‑click torrent name; main window Doctor panel (list of torrents with at least one High‑confidence diagnosis)

**D.6 — Linter‑as‑evidence wiring**
- Linter panel "Show in Doctor" click‑through; Doctor card shows the corresponding diagnosis and highlights the evidence

**D.7 — Performance and evidence**
- Doctor for 100 torrents within 5 s; single card within 500 ms; zero `getPeers`; zero bitfield calls (proven in DP‑76‑18)

**Exit gate:** all DPs DP‑76‑07 through DP‑76‑20 PASS live.

### Phase E — Evidence, report, ledger

Assemble §8 tree, post §10 report, update MASTER‑INDEX / ROADMAP / CHANGELOG. **V‑73 status honestly reflected** — do not close R‑73‑01/02 unless V‑73 has run.

---

## 4. Core / Shell / UI change list

| Layer | File | Change |
|---|---|---|
| Core | `Doctor/Diagnosis.cs`, `DoctorCard.cs`, `DoctorContext.cs`, `DoctorEvaluator.cs`, `DiagnosisRanker.cs`, `DoctorOneTestRegistry.cs`, `NetworkBaselineStore.cs` | New |
| Core | `Casebook/Aria2ErrorCodeCasebook.cs` | Add `TrackerRateLimited` and `HashFail` entries |
| Core | `Linter/LinterExecutor.cs` | Add read‑only `GetFindings(identity_key)` API |
| Core | `Observer/TorrentObserver.cs` | Expose a snapshot method for DoctorContext (no new polling loop) |
| Core | `Journal/JournalEvent.cs` kinds | Add `doctor.evaluated`, `doctor.one_test_run`, `doctor.network_baseline.updated` |
| Shell | `ViewModels/DoctorCardViewModel.cs`, `Views/DoctorCard.xaml`, `Views/DoctorPanel.xaml` | New |
| Shell | Torrent row overflow menu | Add "Doctor…" item |
| Shell | Linter panel | Add "Show in Doctor" click‑through |
| Shell | Main window | Doctor panel accessible from overflow menu (no new primary tab) |
| Tests | `Gannet.Core.Tests/Doctor/*`, `Integration/Doctor/*`, `Overrides/ProdWiringActiveTorrentTests.cs` | New |

---

## 5. Unit tests (full name list)

```
ProdWiringActive (Phase A)
  ProdWiringActive_RestartResumeRefusedOnActiveTorrent
  ProdWiringActive_RestartFreshRefusedOnActiveTorrent
  ProdWiringActive_ZeroChangeOptionCallsForRefused
  ProdWiringActive_DriftInjectionDetectedLive
  ProdWiringActive_AppliedNormalizedFor50KTo51200
  ProdWiringActive_StoreAdoptsCanonicalNormalizedValue
  ProdWiringActive_ActiveGidRequiredPrecondition

Soak (Phase C)
  Soak_LinterContributesZeroEngineMutations
  Soak_LinterRunFindingCountStableAcrossCycles
  Soak_PeriodicIntervalHonored

DoctorDomain
  Doctor_EvaluatorIsPureFunction
  Doctor_ContextIsReadOnly
  Doctor_CardCapsAtThreeDiagnoses
  Doctor_OverflowDiagnosesInMoreDrawer
  Doctor_EveryDiagnosisHasOneTest
  Doctor_EveryDiagnosisHasConfidenceAndSampleAge

DoctorCasebookIntegration
  Doctor_ConsumesAllCasebookCodes
  Doctor_Code9_NotEnoughSpaceTopDiagnosis
  Doctor_Code13_FileExists
  Doctor_Code19_DnsFailure
  Doctor_Code2_InheritsResolverParkedNotReDiagnosed
  Doctor_RateLimitedEntryNew
  Doctor_HashFailEntryNew

DoctorObserverIntegration
  Doctor_ExcludesAllocatingFromStuck
  Doctor_ExcludesVerifyingFromStuck
  Doctor_ExcludesPausedHeldFromStuck
  Doctor_PausedShowsHoldReasonNotStall

DoctorLinterIntegration
  Doctor_ConsumesLinterBlockFindingAsEvidence
  Doctor_LinterWarnAppearsLowerRankedThanErrorCode
  Doctor_ShowInDoctorClickThroughJournaled

IsItMeOrSwarm
  Doctor_LocalNetworkDownPrecedesSwarmDiagnosis
  Doctor_DiskFullPrecedesSwarmDiagnosis
  Doctor_EngineHungPrecedesSwarmDiagnosis
  Doctor_SingleTorrentStallProducesSwarmFirstDiagnosis
  Doctor_MultipleTorrentStallWithNetworkUpProducesLocalFirst
  Doctor_VerdictSummaryReflectsRanking

NetworkBaseline
  Baseline_ClassifiesLanWanMeteredUnmetered
  Baseline_RollingMedianOverThirtyMinutes
  Baseline_ComparesCurrentToMedian
  Baseline_SlowNetworkDoesNotProducePerTorrentStall
  Baseline_ForwardNoteWhenProbeUnavailable

OneTestRegistry
  OneTest_ReadOnlyTestRunsFromCard
  OneTest_MutatingTestHidesRunButton
  OneTest_ResultJournaled
  OneTest_EveryRegisteredDiagnosisHasTest

Performance
  Doctor_HundredTorrentsWithin5Seconds
  Doctor_SingleCardWithin500Milliseconds
  Doctor_NeverCallsGetPeers
  Doctor_NeverCallsBitfield

Locked
  Doctor_SuggestionRespectsLocked
  Doctor_LockedShowsUnlockFirstChip

Redaction
  Doctor_NoPasskeyInEvidence
  Doctor_NoRawMagnetInEvidence
  Doctor_NoRpcSecretInEvidence
```

---

## 6. DeskPet live verification matrix (DP‑76‑01 … DP‑76‑21)

Each ID: DeskPet performs the action; record screenshot, redacted journal slice, one‑line pass/fail under `docs/evidence/TASK-0.76/deskpet/DP-76-xx/{action.md, expected.md, observed.md, screenshots/}`.

### Type A — P0 exit gate re‑runs on active torrent (blocks everything)

**DP‑76‑01 — RESTART‑RESUME refusal live, active torrent**
DeskPet: open override panel on the active torrent; set `bt-tracker` to a new value.
Expected: panel shows "takes effect on next restart"; Journal `override.apply_deferred{reason=RESTART_RESUME_forward_to_F7}`; **RPC log‑tap shows zero `changeOption` calls for `bt-tracker`**; engine uptime counter (down/up speed) continuous; torrent not interrupted.

**DP‑76‑02 — RESTART‑FRESH refusal live, active torrent**
DeskPet: attempt to set `dir` on the active torrent.
Expected: panel shows "takes effect on next add"; Journal `override.apply_deferred{reason=RESTART_FRESH_forward_to_F20}`; zero `changeOption` calls; payload file size unchanged; no orphan file in the old or new directory.

**DP‑76‑03 — Live drift injection on active torrent (closes R‑74‑02)**
DeskPet: apply `max-upload-limit=1M` on the active torrent via panel; use the debug window to mutate `max-upload-limit=2M` on the engine outside Gannet; wait one drift poll (≤ 60 s).
Expected: `settings.drift{expected=1M, actual=2M}` in Journal; auto re‑apply fires for public Set; engine read‑back returns to `1M`; store value `1M` unchanged; UI drift badge appears then clears; screenshot of the drift badge.

**DP‑76‑04 — Read‑back normalization live, active torrent (closes R‑75‑01)**
DeskPet: apply `bt-request-peer-speed-limit=50K` on the active torrent.
Expected: receipt shows `applied_normalized{requested=50K, read_back=51200}`; store value becomes `51200` (canonical); UI receipt drawer displays `50K → 51200 (engine normalized)`; `getOption` read‑back confirms `51200`; Journal `settings.applied{status=applied_normalized}`.

### Type B — R‑74‑03 soak (closes R‑74‑03)

**DP‑76‑05 — 100‑torrent 30‑minute periodic‑Linter soak**
DeskPet: open 100 torrents; Linter periodic enabled at 300 s; close all panels; run 30 min.
Expected: CPU < 2 % sustained; RPC < 200 KB/s; Linter contributes **zero** `changeOption` / `getPeers` / `pause` / `unpause` calls (proven via RPC log‑tap count); `linter.run{finding_count}` per cycle is stable (no finding storm); Journal ≤ 5 ev/s from Linter. Evidence: 30‑min chart + counters.

### Type C — Doctor functional

**DP‑76‑06 — Doctor on stopped‑with‑error torrent**
DeskPet: pick a torrent with `errorCode=9` (disk full) on the small VHD; open Doctor card (F11 from the row overflow menu).
Expected: top diagnosis "Not enough disk space" with evidence `{dir, free_bytes, total_length}`, confidence High, sample age shown; verdict summary states local‑disk cause; "Run the test" button visible (read‑only test); running the test shows `passed=true` when free space < total.

**DP‑76‑07 — Doctor excludes allocating from stuck**
DeskPet: preallocate a 20 GB torrent on HDD; open Doctor while `Allocating`.
Expected: Doctor card shows "Allocating — no stall diagnosis available"; no "stuck" diagnosis; sample age ticks; verdict summary states "allocating, not stuck".

**DP‑76‑08 — Doctor on paused torrent shows hold reason, not stall**
DeskPet: pause a torrent (VPN hold via test seam or user hold); open Doctor.
Expected: card shows `Paused(held)` and the hold reason as the primary line; no stall diagnosis; forward‑ref badge if the hold reason belongs to an unbuilt feature.

**DP‑76‑09 — Doctor "is it me or the swarm" — network down precedes swarm**
DeskPet: disable the network adapter for 15 s while a torrent is running; open Doctor.
Expected: top diagnosis "Local (network) — adapter down/changed" precedes any swarm diagnosis; verdict summary states local cause; evidence shows adapter state + timestamp; after re‑enable, Doctor refreshes and the diagnosis clears.

**DP‑76‑10 — Doctor "is it me or the swarm" — single torrent swarm‑specific**
DeskPet: while 5 torrents run normally, pause one torrent's tracker host via hosts file; wait 60 s; open Doctor on that one torrent.
Expected: top diagnosis "torrent‑specific (tracker/DHT)" with evidence `{connections=0, num_seeders=0, other_torrents_healthy=true}`; verdict summary states "this torrent, not your network"; confidence Medium.

**DP‑76‑11 — Doctor consumes Linter Block finding as evidence**
DeskPet: set `remove-control-file=true` via config debug; open Doctor on any torrent; click "Show in Doctor" from the Linter panel.
Expected: Doctor card shows a diagnosis derived from the Linter finding, evidence includes `rule_id=remove-control-file`, confidence High; the Linter panel click‑through highlights the same row.

**DP‑76‑12 — Doctor rate‑limited diagnosis (new casebook row)**
DeskPet: point a torrent at a local tracker that returns `min interval 1800`; trigger re‑announce within min interval via test seam; open Doctor.
Expected: diagnosis "Tracker rate‑limited (min‑interval)" with evidence `{min_interval_s=1800, retry_after_s, tracker_host}`; confidence High; suggested action "wait, then re‑announce" (Suggest autonomy); **no auto‑re‑announce**.

**DP‑76‑13 — Doctor hash‑fail diagnosis (new casebook row)**
DeskPet: corrupt a piece in a partial download (test seam); trigger `check-integrity`; open Doctor.
Expected: diagnosis "Hash‑fail — piece corrupt" with evidence `{retry_count, verify_pending}`; confidence Medium; suggested action "re‑check integrity"; forward‑ref badge for F2 (auto‑re‑download deferred).

### Type D — Doctor performance and budget

**DP‑76‑14 — Doctor for 100 torrents within 5 s**
DeskPet: open Doctor panel with 100 torrents; time the initial render.
Expected: list renders in ≤ 5 s; a single card opens in ≤ 500 ms; CPU spike < 5 % for ≤ 2 s.

**DP‑76‑15 — Doctor makes no `getPeers` or bitfield calls**
DeskPet: open Doctor on a stalled torrent; monitor RPC calls.
Expected: zero `getPeers` and zero bitfield calls attributable to Doctor; forward‑ref badge on the "last pieces missing" diagnosis explicitly says "will be added with F6".

### Type E — Doctor one‑test execution

**DP‑76‑16 — "Run the test" for a read‑only diagnosis**
DeskPet: open a code‑9 Doctor card; click "Run the test".
Expected: Journal `doctor.one_test_run{test_id, result=passed}`; result shown in the card ("Disk full — confirmed"); read‑only, no mutation.

**DP‑76‑17 — "Run the test" hidden for mutating diagnosis**
DeskPet: open a Doctor card whose diagnosis would require a mutation (e.g., "restart‑fresh apply on active"); verify the button state.
Expected: no "Run the test" button; a chip reads "requires user autonomy (AskFirst)"; suggested action links to the override panel row.

### Type F — Locked and redaction

**DP‑76‑18 — Doctor respects Locked**
DeskPet: lock `max-upload-limit` on a torrent; open a Doctor card with a diagnosis that would suggest changing it.
Expected: chip reads "Locked — unlock first"; clicking routes to F8 unlock; Journal shows no attempt to apply; Doctor suggestion remains visible.

**DP‑76‑19 — Redaction byte scan including Doctor evidence**
DeskPet: trigger Doctor on a torrent with a private tracker URL and a magnet whose `tr=` includes `?passkey=SECRET`; export redacted journal; hex/plain scan.
Expected: zero occurrences of `SECRET`, `passkey`, `rpc-secret`, `?`, `&tr=`, raw `magnet:?` across Journal DB, WAL, Doctor evidence JSON, network baseline store. Tracker URLs reduced to `scheme://host:port`.

### Type G — Regression

**DP‑76‑20 — Doctor is read‑only: no engine mutations from a full Doctor session**
DeskPet: open Doctor on all 100 torrents, run every safe "one test", let it refresh three times.
Expected: zero `changeOption`, zero `pause`/`unpause`, zero `addUri`, zero `remove` calls attributable to Doctor; only read operations (`tellStatus`, `getOption`, `getFiles` on paused, `getPeers` explicitly forbidden); Journal `doctor.evaluated` count matches card refresh count.

### Type H — DeepSeek collaboration

**DP‑76‑21 — Pre‑run test design review + failure classification**
DeskPet: open DeepSeek chat.
- Pre‑run: send DP‑76‑03 (drift live injection) and the expected Journal sequence; ask "Which single assertion fails if the drift detector read the store instead of the engine?" Capture reply.
- Post‑run: send DP‑76‑09 slice (network down precedes swarm); ask which diagnosis source is missing if only the swarm diagnosis appeared. Then trigger DP‑76‑12 (rate‑limited) and ask DeepSeek to classify any failure as casebook bug, Observer bug, network‑baseline bug, or expected behavior.
Expected: every answer cross‑checked against the manual; disagreements journaled `deepseek.review{claim, manual_check, decision}`; no fix applied for a symptom that is actually a version gate or a T2 restart.

---

## 7. DeepSeek collaboration protocol

Same as prior tasks (§7 of 0.73/0.74/0.75):
- **Before a DeskPet run:** send script + expected journal sequence; ask for the one assertion that fails if behavior is wrong; add a negative case if none.
- **After a run:** send a redacted slice; ask which expected event is missing and what its absence implies; verify against the manual.
- **On failure:** classify first (production wiring / Doctor ranking / casebook / network baseline / Linter seam / engine version), then open a fix sub‑task.
- **Access:** read‑only. Never send raw magnet URIs, `tr` queries, `rpc-secret`, or peer IPs. `rpc-secret` redacted even in evidence.
- **Record:** transcripts under `docs/evidence/TASK-0.76/deepseek/`; one `deepseek.review` event per exchange.

---

## 8. Evidence paths

```
docs/specs/TASK-0.76-SPEC.md
docs/evidence/TASK-0.76/
  RESULTS.md
  build/                     ← 0/0, capability probe (active torrent reachable, adapter query, disk query, Linter seam)
  unit-tests/                ← trx + console log, counts, new pin names
  integration/               ← prod wiring active re-runs, drift live, read-back normalization, soak
  deskpet/DP-76-01/ … DP-76-21/   ← action.md, expected.md, observed.md, screenshots, journal slice, RPC log-tap
  doctor-findings/           ← sample DoctorCard JSON per diagnosis source (casebook, Linter, observer, swarm)
  journal-samples/           ← export + byte-scan proof
  network-baseline/          ← sample baseline rows + class transition log
  soak/DP-76-05/             ← 100-torrent 30-min chart + counters
  deepseek/                  ← transcripts + decisions
  ledger.md                  ← carried from 0.75 + new residuals
docs/evidence/TASK-0.73/validation-live/    ← V-73 continues
MASTER-INDEX.md              ← add TASK 0.76 row (re-confirm 0.72–0.75)
ROADMAP.md / CHANGELOG.md
```

Evidence rule unchanged: missing `observed.md` means the test did not run.

---

## 9. Parallel Validation Stream V‑73 (unchanged, still running)

V‑73.1…V‑73.4 continue. **TASK 0.76's report does not close R‑73‑01 / R‑73‑02** unless V‑73 has fully run. The ledger must show their true state.

---

## 10. Completion‑report format and loop handshake

Post `docs/evidence/TASK-0.76/RESULTS.md`:

```markdown
# TASK 0.76 — P0 Exit Gate + R-74-02 + R-74-03 + F1 Doctor — Completion Report

## Residual ledger (exact closure state)
R-72-01 CLOSED (in-process + 30-min wall-clock, DP-73-13)
R-72-02 CLOSED (unit fault subset, DP-73-08/09/10)
R-72-03 CLOSED (code 2, DP-73-09)
R-73-01 FORWARD -> V-73 (state: in-progress | closed; evidence path if closed)
R-73-02 FORWARD -> V-73 (state: in-progress | closed; evidence path if closed)
R-73-03 CLOSED (30-min wall-clock, DP-73-13)
R-73-04 CLOSED (MASTER-INDEX/ROADMAP/CHANGELOG)
R-74-01 CLOSED (active-torrent live apply, DP-76-01/02/03/04 PASS)
R-74-02 CLOSED (live drift injection, DP-76-03 PASS)
R-74-03 CLOSED (100-torrent periodic-linter soak, DP-76-05 PASS)
R-75-01 CLOSED (active-torrent normalization receipt, DP-76-04 PASS)
R-76-01 … (new)

## Status
COMPLETE | PARTIAL | BLOCKED

## Build
- warnings: N, errors: N
- aria2: getVersion=…, active-torrent precondition confirmed

## Tests
- Unit: passed/total (new pins: N, all §5 names present)
- Integration: passed/total
- DeskPet live: passed/total — DP-76-01 … DP-76-21 (list PASS/PARTIAL/FAIL)
- Soak: 100 torrents / 30 min — CPU …%, RPC … KB/s, Linter engine calls = 0
- Doctor perf: 100-torrent card render … ms; single card … ms; getPeers = 0
- Redaction byte scan: pass/fail (files scanned; rpc-secret explicitly checked)

## Scope delivered
- [ ] Phase A: P0 exit gate (DP-76-01/02/03/04 PASS live, active GID proven)
- [ ] Phase B: R-74-02 CLOSED
- [ ] Phase C: R-74-03 CLOSED
- [ ] Phase D: F1 Doctor (evaluator, casebook integration, observer exclusion, Linter seam, is-it-me-or-swarm, network baseline, one-test registry, UI card, F11 shortcut)
- [ ] Phase E: evidence + master index / ROADMAP / CHANGELOG

## Decisions and deviations
- (any; e.g., shortcut key, baseline class threshold, casebook confidence changes)

## Residual risks and forward references
- R-76-xx … owner: F2 (healer), F6 (bitfields), F7 (Live Settings), F23 (Guard), F24 (Scanner)
- V-73 status (state + evidence path)
- Closed in this task: R-74-01, R-74-02, R-74-03, R-75-01

## DeepSeek review log
- transcripts: docs/evidence/TASK-0.76/deepseek/
- disagreements journaled: N

## Evidence
- docs/evidence/TASK-0.76/RESULTS.md

## Handshake
TASK 0.76 <STATUS> — awaiting user acceptance.
Next requested task: none assigned; do not start a new task number until user confirms.
Loop continues: regression + soak + evidence polish + V-73 stream only.
```

Machine‑readable block:

```json
{
  "task": "0.76",
  "status": "complete|partial|blocked",
  "build": {"warnings": 0, "errors": 0},
  "tests": {"unit": {"passed": 0, "total": 0}, "integration": {"passed": 0, "total": 0}, "deskpet": {"passed": 0, "total": 21}},
  "soak": {"torrents": 100, "minutes": 30, "cpu_pct": 0, "rpc_kbps": 0, "linter_engine_calls": 0},
  "doctor_perf": {"hundred_torrents_ms": 0, "single_card_ms": 0, "getpeers_calls": 0},
  "closed_risks": ["R-74-01", "R-74-02", "R-74-03", "R-75-01"],
  "forward_refs": ["R-73-01", "R-73-02", "R-76-xx"],
  "v73_stream": {"status": "in_progress|complete", "evidence": "docs/evidence/TASK-0.73/validation-live/"},
  "evidence": "docs/evidence/TASK-0.76/RESULTS.md",
  "handshake": "awaiting_user_acceptance"
}
```

**Handshake rule:** after posting, keep running regressions, soak, evidence polish, and V‑73. Do **not** start a new task number until the user confirms. If the user says stop, stop.

---

## 11. Definition of done

- [ ] P‑76‑01…05 green; active torrent reachable; capability probe pinned
- [ ] **Phase A exit gate passed live:** DP‑76‑01/02/03/04 PASS against a genuinely active GID; ledger shows R‑74‑01, R‑74‑02, R‑75‑01 CLOSED
- [ ] Phase C soak within budget; **R‑74‑03 CLOSED**; zero Linter→engine calls
- [ ] Unit suite green, 0 warnings / 0 errors, all §5 names present
- [ ] DP‑76‑06…21 green with `observed.md` + screenshots + RPC log‑tap evidence
- [ ] Doctor is read‑only: DP‑76‑20 confirms zero mutations across a full session
- [ ] Doctor excludes allocating/verifying/paused from stuck (DP‑76‑07/08)
- [ ] "Is it me or the swarm" precedence proven in DP‑76‑09/10
- [ ] Linter‑as‑evidence seam proven in DP‑76‑11; rate‑limited and hash‑fail rows live in DP‑76‑12/13
- [ ] Doctor perf within budget (DP‑76‑14); zero `getPeers`/bitfield (DP‑76‑15)
- [ ] Locked respected (DP‑76‑18); redaction byte scan clean including `rpc-secret` (DP‑76‑19)
- [ ] Ledger truthfully reflects R‑73‑01/02 as FORWARD unless V‑73 has run
- [ ] MASTER‑INDEX has 0.72–0.76 rows; ROADMAP/CHANGELOG updated
- [ ] RESULTS.md + JSON handshake posted

---

**Execute end‑to‑end. Phase A is the gate: no Doctor work until DP‑76‑01…04 pass against a real active GID. Post the report with `observed.md` for every DP‑76‑xx and the updated ledger at the top. Keep V‑73 running. Do not start a new task number until the user confirms acceptance.**
