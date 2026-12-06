# TASK 0.78 — F7 Live Settings — Authoritative Specification

> Source: DeepSeek chat `e9dcf850-6ece-4164-ba17-bfb0d9fd0b05`, message beginning
> "TASK 0.77 accepted as COMPLETE with a documented control caveat (R‑77‑03)".
> Extracted verbatim from the rendered assistant message (`.ds-assistant-message-main-content`)
> via browser DOM read on 2026-11-18. The three 0.77 closure flags that preceded the spec
> became P‑78‑07 through P‑78‑09 below.

Feature selection (recorded): F7 is the last of the three READY features. Its three named dependencies are all now closed: F8's production wiring (0.74 → 0.76), the queue position restorer (0.77) which RESTART‑RESUME must use to preserve order across the restart, and the Resolver (0.73) which keeps in‑flight magnets sane across the restart. F7 unlocks F9 (Profiles), F18 (Rules), F19 (Scheduler), F25 (Watchdog) because all four consume the settings surface. F2 remains blocked on T1 and V‑73.1 public DHT. F12 waits on F6 bitfields. F7 is the correct next feature and it is the largest remaining mutating surface; the wiring proven in 0.76 is what makes it safe to build now.

Carried decisions: D‑73‑01, D‑73‑02, D‑73‑03 accepted. 0.77 COMPLETE with R‑77‑03 (control caveat, pending evidence). R‑73‑01, R‑76‑04/05/06 FORWARD. V‑76 → V‑78, partially deferred to this task.

## 0. Agent operating instructions

Use DeskPet for every manual test in §6. DeskPet performs Settings‑tab interactions (toggle, edit, apply‑to‑running, try‑for‑a‑while timer, rollback button), captures screenshots, and inspects the exported journal. RPC‑only checks are not a substitute.

Use DeskPet to chat with DeepSeek. DeepSeek is the guide for test design and log interpretation, never a source of truth about aria2.

Do not stop until the user says stop. On failure: journal, classify, fix, continue. Keep regression, V‑73.1, V‑78 running during the handshake wait.

This is the largest mutating surface in the project. Every apply — per‑torrent, global, batch, try‑for‑a‑while, rollback — goes through TorrentActionGatePolicy: cool‑down, daily cap, breaker, private‑torrent AskFirst, never delete payload. Journal gate.decision for every attempt including refusals.

RESTART‑RESUME must restore queue position. After every RESTART‑RESUME restart, PositionRestorer (0.77) fires in the same transaction. If it does not, the queue invariant Gannet order == engine tellWaiting order is violated and this task fails the live DP that catches it.

RESTART‑FRESH never applies to an active torrent. Path options (dir, out, index‑out) are stored and routed to next‑add or F20. This is the T2 trap.

Read‑back is required for every applied option. "Active" is never shown before read‑back. Missing key = unset. applied_normalized is a valid success (0.74 discovery: 50K → 51200).

Hard invariants unchanged: never delete payload or .aria2; never change a Locked override; never store passkey, tracker query, rpc‑secret, or raw magnet; never mutate outside the Gate; never change a path option on an active download.

## 1. Exact scope

### 1.1 In scope

| Area | Deliverable |
|---|---|
| Global settings surface | Settings tab with categorized options (network, bandwidth, seeding, connection, filesystem, notifications); per‑option row shows current value, source (default / profile / user / Locked), and last read‑back status; read‑back every value on open |
| Per‑option editor | Value editor with per‑option validation (numeric ranges, units, enums, 0 = unlimited semantics); inline lineage chip ("Inherit (profile) / Set (user) / Locked") |
| LIVE apply path | Extend F8's per‑torrent OverrideApplier to global scope via changeGlobalOption for the live global list; read‑back within 2 s; applied / applied_normalized / drift_detected / reverted receipts |
| RESTART‑RESUME apply path | Non‑path options (e.g., bt-tracker, bt-max-peers, seed-ratio) applied to running torrents; requires engine ≥ 1.36 (version gate); shows count preview; post‑restart position restore via 0.77 PositionRestorer in the same Gate transaction; journal settings.restart_resume{cause, torrent_count, position_restored_count} |
| RESTART‑FRESH routing | Path options (dir, out, index-out) on active downloads: refused with override.apply_deferred{reason=RESTART_FRESH_forward_to_F20}; stored; applied on next add. Batch apply that includes a path option routes it to next‑add while applying the non‑path parts |
| Apply‑to‑running torrents | A dialog showing real count (enumerated from tellActive filtered by seeder != true plus tellActive seeder = true for seed‑option changes; Locked skipped; paused not restarted); user confirms; batch apply through Gate; per‑torrent receipt |
| Try‑for‑a‑while | Apply an option with a temporary expiry (5 m / 15 m / 1 h / 4 h / 24 h); persisted to the store; reverted at expiry with journal settings.try_reverted; survives Gannet restart (0.77 handshake noted this must be persisted) |
| Snapshot + rollback | Before any multi‑option apply or batch apply: snapshot current option values for all touched keys; on completion, user has 15 s to "keep" or "revert"; after 15 s the snapshot is discarded; settings.rollback_requested reverts before 15 s |
| Last‑known‑good engine args | Before a batch restart, snapshot the full engine option set; if the batch fails midway, restore options to last‑known‑good and re‑add the affected torrents (RESTART‑RESUME uses control files, so .aria2 bytes are intact — no force‑save needed) |
| Crash‑safe apply marker | Persist the apply operation, intended changes, snapshot ID, and per‑torrent restart state to disk; on Gannet start, if the marker is present: complete the in‑progress apply, or roll back if apply_failed was already marked. Journal settings.apply_resumed or settings.apply_rolled_back |
| changeGlobalOption live list + exceptions | The classification table (F8) extended to cover every global option; non‑live global options (checksum, index-out, out, pause, select-file) apply to new downloads only — UI shows "applies to new downloads" badge |
| Effective caps resolver forward note | For max-overall-download-limit / max-overall-upload-limit / max-concurrent-downloads, show current contributors (profile, user, Locked) with a forward note "resolved with F4/F9". F7 does not implement C1's min‑of‑constraints logic; it stores and applies what is set |
| Interaction with F8 overrides | Per‑torrent Set/Locked/Inherit continues to take precedence over global; a global change does not silently override a per‑torrent Set; the UI shows the override count and offers "review per‑torrent overrides" |
| Interaction with F1 Doctor | Doctor should not report "stalled" during the brief restart window; add a DoctorContext.restart_in_progress flag consulted by stall detection |
| Interaction with F5 Queue | RESTART‑RESUME restart triggers 0.77 PositionRestorer; the queue view shows "restarting" chip on affected torrents during the apply; the queue order is unchanged before and after |
| Interaction with F3 Resolver | In‑flight magnets (0.73 Accepted / Resolving) are excluded from batch restart — they cannot be restarted until resolved; the batch preview shows "N magnets skipped — waiting for metadata" |
| Redaction | No passkey, tracker query, rpc-secret, raw magnet, or peer IP in any settings event; option values that could contain URLs (e.g., bt-tracker, http-proxy) are redacted to scheme+host+port |
| Tests/evidence | Unit + integration + 20 DeskPet IDs + 100‑option batch soak + completion report |

### 1.2 Out of scope (forward references, journaled as task.forward_ref at task start)

- C1 Effective Caps Resolver — F4/F9. F7 stores and applies; F7 does not resolve min‑of‑constraints.
- Scheduler deadline‑mode global lift (F19) — F7 doesn't invoke the scheduler.
- Watchdog emergency‑brake (F25) — F7 doesn't invoke the watchdog.
- Rules actions (F18) — F7 doesn't invoke the rules engine.
- Profile inheritance chains (F9) — F7 applies only what is Set at user or Locked; profile‑level settings inherit from the current profile's static values.
- Privacy Guard interference (F23) — F7 doesn't check Guard state; if a user applies a Guard‑blocked option, the apply is refused by the Gate, not by F7.
- Storage Manager path moves (F20) — RESTART‑FRESH is refused on active and routed to next‑add or F20; F7 does not implement the move.
- HTTP‑download global settings — HTTP downloads share the engine; global options apply to both BT and HTTP. No separate HTTP surface.
- Auto‑tune / auto‑apply from Doctor — Doctor may suggest a global change; clicking the suggestion opens the Settings tab with the value pre‑filled but does not apply.

### 1.3 Pre‑flight IDs (blocking)

| ID | Check | Fail behaviour |
|---|---|---|
| P‑78‑01 | 0.77 artifacts compile; queue and position restorer pass; suite 1603+ green | Block; journal task.blocked{reason=foundation_missing} |
| P‑78‑02 | Bundled engine ≥ 1.36.0 (needed for RESTART‑RESUME) | If 1.36 is not available, the RESTART‑RESUME path is gated OFF at runtime and the feature ships with a version‑gate message; only if the bundled version is <1.36 do we block |
| P‑78‑03 | changeGlobalOption accepts every live global option on 1.37.0 and getGlobalOption read‑back matches (with normalization handling for units like 50K → 51200) | Block LIVE global path; if partial, split the classification table into "live confirmed" and "live unconfirmed" |
| P‑78‑04 | Snapshot / rollback mechanism preserves values across a crash (kill process mid‑apply, reopen, state is consistent) | Block snapshot + rollback |
| P‑78‑05 | Apply marker survives crash with per‑torrent state intact | Block crash‑safe apply |
| P‑78‑06 | Classification table (F8) covers every global option; forward‑referenced options (e.g., select-file, checksum) marked non‑live‑global correctly | Block UI; the classification table is the source of truth for "applies to new downloads" |
| P‑78‑07 | 0.77 hygiene: build/pre-post-grep.txt exists for the 0.77 closure report and any stale section is fixed | Block; the 5th‑report process gap must not propagate |
| P‑78‑08 | DP‑77‑01 from_pos / to_pos added to build/dp7701-integration.json; observed.md states them; if X=Y, R‑77‑03 is opened | Block; DP‑77‑01 PASS is conditional until clarified |
| P‑78‑09 | V‑78: at least 3 of the 7 V‑76 DPs closed with observed.md; remaining 4 have specific per‑DP reasons (not group reasons) | Block V‑78 portion of the completion report; if 3+ DPs cannot close, the report must state which specific DPs and why |

All results journaled settings.capability{engine_version, live_global_confirmed, snapshot_roundtrip, apply_marker_crashsafe, classification_complete}.

## 2. Verified aria2 facts this task depends on

2.1 changeGlobalOption live list. The manual specifies which global options can be changed without restart. Live global options apply to running downloads. The exception list (checksum, index‑out, out, pause, select‑file) applies to new downloads only; F7 must show these with a "new downloads only" badge and not claim they affect running torrents.

2.2 changeOption on active downloads. The six live per‑torrent options (bt‑max‑peers, bt‑request‑peer‑speed‑limit, bt‑remove‑unselected‑file, force‑save, max‑download‑limit, max‑upload‑limit) are safe to apply while running. Anything else goes through RESTART‑RESUME (≥ 1.36) or RESTART‑FRESH. F7 does not re‑implement this; it consumes F8's classification table.

2.3 RESTART‑RESUME semantics. Non‑path options applied to a running torrent trigger an internal restart‑to‑apply since 1.36.0. The restart resumes from the control file (.aria2) and does not lose progress. Path options (dir, out, index‑out) are RESTART‑FRESH — restart from zero into a new file, leaving the old partial behind. F7 must never let RESTART‑FRESH reach changeOption on an active download.

2.4 aria2.pause places the download at the front of the queue. This is the T3 trap. RESTART‑RESUME's internal restart does an effective pause/unpause. Therefore every RESTART‑RESUME must restore queue position via PositionRestorer (0.77) after the restart completes, in the same Gate transaction. Missing this call is a spec violation. F7 fails DP‑78‑04 if the queue order changes after a RESTART‑RESUME batch.

2.5 getGlobalOption read‑back normalizes units. 0.74 proved 50K → 51200 for bt‑request‑peer‑speed‑limit. F7 must classify normalization as applied_normalized, not drift_detected. Store adopts canonical value.

2.6 seed-ratio default 1.0. A global apply of seed-ratio=0.0 should not be silently dropped for torrents that were added with explicit 1.0. F7 respects per‑torrent Set/Locked; a global seed-ratio=0.0 applies only to torrents with Inherit for that option. This is F8's existing precedence and F7 must not violate it.

2.7 multicall is not atomic. A batch apply of N options has N independent results. Partial failure must roll back only the failed keys, not the whole batch. Snapshot/rollback is per‑key.

2.8 Global options apply to both BT and HTTP downloads. A global max-overall-download-limit change affects both. F7 must reflect this in the UI (no "BT only" badge) and in the batch preview count (include HTTP active rows).

2.9 bt-stop-timeout is per‑torrent live? No — it's global. The classification table has it as a global non‑live option (applies to new adds or restart). F7 shows it with the correct badge.

2.10 Apply marker atomicity. The apply marker must be written to disk before any engine call. If Gannet crashes mid‑apply, on next start the marker tells the app which torrents were mid‑restart. RESTART‑RESUME is safe to complete (control files intact); RESTART‑FRESH is impossible on active, so it cannot be a mid‑apply state.

2.11 Try‑for‑a‑while expiry. The expiry must be persisted (0.77 handshake flagged this for F8's store but did not close it). On Gannet start, expired try‑for‑a‑while entries revert before any other action, and the revert is journaled.

2.12 "Missing key = unset" semantics. When getGlobalOption does not return a key for an option, the value is unset, not the manual's default. F7 shows unset explicitly and treats it as default for the read‑back assertion, but does not store default as a Set value.

## 3. Implementation phases

**R0 — Pre‑flight and classification extension**

Probe P‑78‑01…09; extend the classification table to cover every global option (F8 already covers feature‑level options; F7 must enumerate all global options in the engine's getGlobalOption output); split live‑global vs non‑live‑global vs forward‑referenced. Exit: all P‑78‑* green; classification table unit pin.

**R1 — Settings surface UI**

Deliverables:
- `Gannet.Shell/ViewModels/SettingsViewModel.cs`
- `Gannet.Shell/Views/SettingsView.xaml` — categorized list, per‑option row with current value, source chip, read‑back status, "applies to new downloads" badge where applicable
- `Gannet.Shell/Views/LineageChip.xaml` — extended from F8
- `Gannet.Shell/Views/ReadBackReceiptDrawer.xaml` — extended from F8
- On open: getGlobalOption for every option; read‑back committed to evidence; store updated to match (drift detected here is a Doctor finding)

Exit: DP‑78‑01 visual check; unit pins for "open reads back all values" and "missing key = unset."

**R2 — LIVE global apply path**

Deliverables:
- Extend OverrideApplier to GlobalApplier — the only path that calls changeGlobalOption
- Classification table consulted; non‑live globals routed to R4 (new downloads only)
- Read‑back within 2 s; applied / applied_normalized / drift_detected / reverted receipts
- Journal settings.global_applied{option, intended, read_back, status, source}

Exit: unit pins for each status; DP‑78‑02.

**R3 — RESTART‑RESUME apply path (the critical phase)**

Deliverables:
- `Gannet.Core/Settings/RestartResumeApplier.cs`
- Version gate: getVersion ≥ 1.36.0 (P‑78‑02); else refuse with settings.apply_refused{reason=version_gate}
- Count preview: enumerate tellActive filtered by classification; exclude Locked overrides, exclude in‑flight magnets (0.73 Accepted/Resolving); count returned to UI before apply
- Apply flow: for each eligible torrent, Gate.TryAction(restart_apply) → changeOption → read‑back → on success mark restart_applied; on failure mark restart_failed, roll back that torrent's option only
- After each successful changeOption, the engine internally restarts the download. F7 waits for observer.state.changed → Running with new GID (or status=active on the same GID after restart), then calls PositionRestorer (0.77) with the stored position; verifies tellWaiting order
- Journal settings.restart_resume{tornado_count, position_restored_count, failed_count} per batch
- Batch preview UI: count + list of torrents + skipped reasons (Locked/magnet/version)

Exit: unit pins for version gate, count correctness, per‑torrent apply/rollback, position restore after restart. DP‑78‑03 and DP‑78‑04 are the two live DPs that must PASS — DP‑78‑04 is the queue invariant.

**R4 — RESTART‑FRESH routing**

Deliverables:
- The applier refuses path options on active: override.apply_deferred{reason=RESTART_FRESH_forward_to_F20}; the value is stored
- A separate "next‑add options" list in the store — applied by the composer at add time (already exists from F8 AddOptionsBuilder)
- Batch apply that includes a path option: apply non‑path parts, defer path parts, journal settings.batch_partial{applied, deferred_path}

Exit: unit pins; DP‑78‑05 (refused on active), DP‑78‑06 (applied on next add).

**R5 — Apply‑to‑running torrents (batch)**

Deliverables:
- `Gannet.Core/Settings/BatchApplyService.cs`
- Composes per‑option batches: LIVE options applied globally first; RESTART‑RESUME applied per‑torrent; RESTART‑FRESH deferred; ADD‑ONLY marked "new downloads"
- Count preview uses the same enumeration as R3 (single source of truth)
- Snapshot before batch (R7)
- Apply marker written before any engine call (R8)
- Journal settings.batch_started{option_count, torrent_count, snapshot_id} and settings.batch_completed{applied, deferred, failed}

Exit: unit pins; DP‑78‑07 (real count), DP‑78‑08 (version gate).

**R6 — Try‑for‑a‑while**

Deliverables:
- `Gannet.Core/Settings/TryForAWhile.cs`
- Store: try_state{key, scope, original_value, temp_value, expires_at} — persisted
- On expiry: revert to original value via the appropriate applier (LIVE or RESTART‑RESUME path); journal settings.try_reverted{key, elapsed_s, cause=expiry}
- UI: timer chip with countdown; cancel restores original value immediately

Exit: unit pins for persistence, expiry revert, cancel; DP‑78‑09, DP‑78‑10.

**R7 — Snapshot + rollback**

Deliverables:
- `Gannet.Core/Settings/SnapshotService.cs`
- Snapshot before any apply touching ≥ 1 key (single‑key LIVE apply does not snapshot; multi‑key does)
- Rollback window: 15 s. User clicks "Keep" or "Revert"; after 15 s the snapshot is discarded (unless the user has not interacted — then auto‑keep and journal settings.snapshot_discarded{reason=timeout})
- settings.rollback_requested reverts every touched key via the appropriate applier
- Journal settings.snapshot_created{snapshot_id, key_count}, settings.snapshot_discarded, settings.rollback_completed{key_count}

Exit: unit pins for snapshot, rollback, timeout; DP‑78‑11.

**R8 — Crash‑safe apply marker**

Deliverables:
- apply_marker{operation_id, snapshot_id, options_touched[], per_torrent_state{reaadm_id → pending|restarting|restored|failed}, started_at, phase} persisted
- On Gannet start, if marker present:
  - phase=completed → discard marker, journal settings.apply_recovered
  - phase=interrupted → for each restarting torrent, query state; if resumed, complete position restore; if paused, restart or roll back per user prompt; journal settings.apply_resumed or settings.apply_rolled_back
- Marker write is fsync'd before any engine call

Exit: unit pin ApplyMarker_SurvivesKill9; DP‑78‑12.

**R9 — Interaction seams (Queue, Doctor, Resolver, Overrides)**

Deliverables:
- DoctorContext.restart_in_progress flag — Doctor does not emit stall diagnoses during a restart window (≤ 5 s after restart begins)
- Queue view shows "restarting" chip on affected torrents; queue order unchanged before/after
- Resolver excludes in‑flight magnets from RESTART‑RESUME batch; UI shows "N magnets skipped"
- Overrides interaction: global change does not silently override a per‑torrent Set; UI shows count with "review" link

Exit: DP‑78‑13 (Doctor no stall during restart), DP‑78‑17 (queue regression), DP‑78‑18 (resolver regression), DP‑78‑19 (overrides precedence).

**R10 — Evidence, soak, report**

- Batch apply soak: 100 options applied at once; measure time, journal events, CPU; verify no orphaned torrents, no queue order change
- Redaction byte scan on settings journal
- V‑78: close at least 3 V‑76 DPs; write specific per‑DP reasons for remaining 4
- Report with corrected ledger

## 4. Core / Shell / UI change list

| Layer | File | Change |
|---|---|---|
| Core | Settings/GlobalApplier.cs | New — the only changeGlobalOption caller |
| Core | Settings/RestartResumeApplier.cs | New — RESTART‑RESUME with post‑restart position restore |
| Core | Settings/BatchApplyService.cs | New — batch orchestration |
| Core | Settings/TryForAWhile.cs | New — persisted temp changes |
| Core | Settings/SnapshotService.cs | New — snapshot + rollback |
| Core | Settings/ApplyMarker.cs | New — crash‑safe marker |
| Core | Settings/OptionClassification.cs | Extend F8 table to cover every global option |
| Core | Overrides/AddOptionsBuilder.cs | Consume "next‑add" list from settings store |
| Core | Observer/TorrentObserver.cs | Expose restart‑window state to Doctor and Queue |
| Core | Queue/PositionRestorer.cs | Exposed as the post‑RESTART‑RESUME follow‑up |
| Core | Doctor/DoctorContext.cs | Add restart_in_progress flag |
| Core | Resolver/MagnetResolver.cs | Expose in‑flight list to BatchApplyService |
| Core | Journal/JournalEvent.cs kinds | Add settings.global_applied, settings.restart_resume, settings.batch_started/completed/partial, settings.try_reverted, settings.snapshot_created/discarded, settings.rollback_requested/completed, settings.apply_refused, settings.apply_resumed/rolled_back, settings.apply_recovered, settings.capability, settings.task |
| Shell | ViewModels/SettingsViewModel.cs, Views/SettingsView.xaml | New — categorized list, editors, badges |
| Shell | Views/ApplyToRunningDialog.xaml | New — count preview, skip reasons, confirm |
| Shell | Views/TryForAWhileChip.xaml | New — countdown chip |
| Shell | Views/RollbackPrompt.xaml | New — 15 s keep/revert |
| Shell | Views/ReadBackReceiptDrawer.xaml | Extended from F8 |
| Shell | Main window | Settings tab; shortcut F14 (F1–F13 taken; verify not swallowed by WPF before committing) |
| Tests | Gannet.Core.Tests/Settings/*, Integration/Settings/* | New |

## 5. Unit tests (full name list)

**Classification**
```
Settings_ClassificationCoversEveryGlobalOption
Settings_ClassificationMarksLiveGlobalCorrectly
Settings_ClassificationMarksNonLiveGlobalAsNewDownloadsOnly
Settings_ClassificationMarksPathOptionsAsRestartFresh
Settings_ClassificationMarksSeedRatioAsRestartResume
Settings_ClassificationMatchesF8ForPerTorrent
```
**SettingsSurface**
```
Settings_OpenReadsBackAllValues
Settings_MissingKeyShowsUnset
Settings_SourceChipReflectsPrecedence
Settings_EditorValidatesRangeUnitsEnums
Settings_NewDownloadsOnlyBadgeOnNonLiveGlobals
```
**GlobalApplier**
```
GlobalApplier_AppliesLiveOptionAndReadsBack
GlobalApplier_NormalizationClassifiedAsAppliedNormalized
GlobalApplier_ReadBackMismatchReverts
GlobalApplier_NonLiveRefusedWithNewDownloadsBadge
GlobalApplier_RefusedByGateCooldown
GlobalApplier_RefusedByLockedOverride
GlobalApplier_PrivateTorrentAskFirst
```
**RestartResumeApplier**
```
RestartResume_VersionGateRefusesOnEngineBelow136
RestartResume_CountExcludesLockedOverrides
RestartResume_CountExcludesInflightMagnets
RestartResume_CountsSeedingForSeedOptions
RestartResume_AppliesNonPathOptionWithReadBack
RestartResume_PositionRestoredAfterEngineRestart
RestartResume_QueueOrderUnchangedAfterBatch
RestartResume_PerTorrentFailureRollsBackOnlyThatTorrent
RestartResume_BatchJournalCountsRestored
RestartResume_PathOptionRoutedToNextAddNotRestarted
RestartResume_GateRefusalDoesNotInterruptOtherTorrents
```
**RestartFreshRouter**
```
RestartFresh_RefusedOnActiveWithForwardF20
RestartFresh_StoredForNextAdd
RestartFresh_AppliedAtAddTime
RestartFresh_BatchSplitsPathFromNonPath
```
**BatchApply**
```
BatchApply_ComposesPerClassification
BatchApply_CountPreviewMatchesActual
BatchApply_SnapshotCreatedBeforeEngineCall
BatchApply_ApplyMarkerWrittenBeforeEngineCall
BatchApply_PartialFailureRollsBackFailedKeysOnly
BatchApply_JournalsAppliedDeferredFailed
```
**TryForAWhile**
```
TryForAWhile_PersistsExpiry
TryForAWhile_RevertsAtExpiry
TryForAWhile_CancelRestoresImmediately
TryForAWhile_SurvivesRestartAndRevertsOnStart
TryForAWhile_ExpiryRevertUsesCorrectApplier
```
**Snapshot**
```
Snapshot_CapturesAllTouchedKeys
Snapshot_RollbackRevertsAll
Snapshot_TimeoutAutoKeepJournals
Snapshot_UserKeepDiscards
Snapshot_UserRevertBeforeTimeout
Snapshot_PersistsAcrossRestart
```
**ApplyMarker**
```
ApplyMarker_WrittenBeforeEngineCall
ApplyMarker_SurvivesKill9
ApplyMarker_RecoveredOnStartCompletesInProgress
ApplyMarker_RecoveredOnStartRollsBackOnFailure
ApplyMarker_PhaseTrackingCorrect
```
**Interactions**
```
Doctor_NoStallDuringRestartWindow
Queue_OrderUnchangedAfterRestartResume
Resolver_InflightMagnetsSkippedFromBatch
Overrides_GlobalDoesNotSilentlyOverrideSet
Overrides_LockedNeverOverwrittenByGlobal
```
**Redaction**
```
Settings_NoPasskeyInJournal
Settings_NoRpcSecretInJournal
Settings_TrackerUrlReducedToSchemeHostPort
Settings_NoRawMagnetInJournal
```

## 6. DeskPet live verification matrix (DP‑78‑01 … DP‑78‑20)

Each ID: DeskPet performs the action; record screenshot, redacted journal slice, RPC log‑tap under `docs/evidence/TASK-0.78/deskpet/DP-78-xx/{action.md, expected.md, observed.md, screenshots/}`.

**Type A — Settings surface and LIVE apply**

- **DP‑78‑01 — Settings tab renders and reads back.** DeskPet: open Settings (F14). Expected: every option shows current value with source chip; read‑back committed to evidence; unset shown explicitly for absent keys; "applies to new downloads" badge on checksum, out, pause, select-file, index-out; categorization is clean.
- **DP‑78‑02 — LIVE global apply with read‑back.** DeskPet: change max-overall-upload-limit to 2M. Expected: receipt applied{intended=2M, read_back=2097152, status=applied}; journal settings.global_applied; getGlobalOption confirms. Change bt-request-peer-speed-limit to 50K → applied_normalized{requested=50K, read_back=51200} — proves normalization handled.

**Type B — RESTART‑RESUME (the critical path)**

- **DP‑78‑03 — RESTART‑RESUME apply on active torrents.** DeskPet: 5 torrents queued, 2 running, -j=2. Change bt-max-peers=60 at global scope; dialog shows "2 running torrents will restart". Expected: count = 2 (seeder=false, Locked=none, in‑flight=0); user confirms; per‑torrent changeOption + read‑back; engine restarts each; torrents resume; journal settings.restart_resume{count=2, position_restored=2}.
- **DP‑78‑04 — Queue order unchanged after RESTART‑RESUME (the queue invariant).** DeskPet: same setup; capture tellWaiting order before and after DP‑78‑03. Expected: order identical before and after; one changePosition call per restarted torrent in the RPC log‑tap (from PositionRestorer); no torrent jumps ahead. If any torrent changes position, TASK FAILS.
- **DP‑78‑05 — RESTART‑FRESH refused on active.** DeskPet: attempt to change dir globally with 2 torrents running. Expected: override.apply_deferred{reason=RESTART_FRESH_forward_to_F20}; the option is stored for next‑add; zero changeOption for dir; active torrents untouched.
- **DP‑78‑06 — RESTART‑FRESH applies on next add.** DeskPet: after DP‑78‑05, pause and re‑add one torrent. Expected: composer applies the stored dir at add; journal settings.next_add_applied{option=dir}; no orphan file at the old path.
- **DP‑78‑07 — Apply‑to‑running count is real.** DeskPet: with 3 active (2 downloading, 1 seeding), 2 paused, 1 Locked, 1 in‑flight magnet: apply bt-max-peers globally. Dialog reads. Expected: count = 2 downloading + 1 seeding (if seed‑applicable) + not the Locked or in‑flight; skipped list shows Locked (1), in‑flight magnet (1), paused (2 — will apply on resume); total preview matches the enumeration, not a heuristic.
- **DP‑78‑08 — Version gate.** DeskPet: point the app at an engine version < 1.36 (test seam or a real older binary). Expected: RESTART‑RESUME dialog shows "engine version < 1.36 — cannot apply to running torrents"; button disabled; journal settings.apply_refused{reason=version_gate}; the LIVE portion still applies (live options unaffected by the version gate).

**Type C — Try‑for‑a‑while**

- **DP‑78‑09 — Try‑for‑a‑while set and revert.** DeskPet: set max-overall-download-limit=500K with try‑for‑15‑min. Expected: value applied; timer chip counts down; after expiry revert journal settings.try_reverted{cause=expiry}; previous value restored via LIVE applier; read‑back confirms.
- **DP‑78‑10 — Try‑for‑a‑while survives restart.** DeskPet: set max-overall-upload-limit=200K try‑for‑5‑min; kill Gannet; wait 6 min; restart Gannet. Expected: on start, the expiry is detected; reverted before any other action; journal settings.try_reverted{cause=expiry, recovered=true}; the original value is applied.

**Type D — Snapshot and rollback**

- **DP‑78‑11 — Snapshot prompt and rollback.** DeskPet: apply a batch of 3 options. Expected: 15 s prompt appears with "Keep / Revert"; clicking Revert restores all 3 to previous values via correct appliers; journal settings.rollback_completed{key_count=3}; no option left changed.
- **DP‑78‑12 — Crash mid‑apply recovers.** DeskPet: start a batch RESTART‑RESUME apply on 3 torrents; kill Gannet mid‑batch (after 1 torrent has restarted, before the 3rd). Expected: on restart, apply marker recovered; restarting torrents queried; positions restored if they resumed; journal settings.apply_resumed{tornado_count=2, position_restored=2} OR settings.apply_rolled_back if a failure is detected; no orphaned torrent, no duplicate download row.

**Type E — Interactions**

- **DP‑78‑13 — Doctor no stall during restart.** DeskPet: during a RESTART‑RESUME apply, open Doctor on one restarting torrent. Expected: Doctor shows "restart in progress" or suppresses stall diagnosis; no false "Stalled" finding; after restart completes, Doctor reflects Running.
- **DP‑78‑14 — Non‑live global applies to new downloads only.** DeskPet: set out (path option) globally; assert "applies to new downloads" badge; check running torrents' output paths. Expected: running torrent output paths unchanged; new add uses the new out; journal settings.global_applied{status=deferred_to_new}.
- **DP‑78‑15 — Missing key = unset.** DeskPet: with an option absent from getGlobalOption (test seam or an option that returns no value), open Settings. Expected: shows unset explicitly; applying "unset" reverts to engine default; receipt shows intended=unset, read_back=…; journal records the unset transition correctly.
- **DP‑78‑16 — Redaction byte scan.** DeskPet: set bt-tracker with a tracker URL containing ?passkey=SECRET; set http-proxy with auth credentials; export the journal; byte scan. Expected: zero SECRET, passkey, rpc-secret, ?, &tr=, raw magnet:? in journal DB + WAL + settings store; tracker URL reduced to scheme://host:port; proxy reduced to scheme://host:port (auth stripped).
- **DP‑78‑17 — Queue regression.** DeskPet: re‑run DP‑77‑01 with F7 present. Expected: identical to 0.77 evidence — pause #4, unpause #4, position.restored fires; queue order stable.
- **DP‑78‑18 — Resolver regression.** DeskPet: add a magnet; while resolving, apply a LIVE global option; let the resolver release. Expected: LIVE option applied to the resolving magnet's payload GID when it releases; no metadata loss; cache‑before‑release invariant preserved (0.73 regression).
- **DP‑78‑19 — Overrides precedence.** DeskPet: set per‑torrent max-upload-limit=500K Set on torrent A; set global max-upload-limit=2M. Expected: torrent A remains at 500K (per‑torrent Set wins); other torrents at 2M; UI shows override count with review link.

**Type F — Performance and batch soak**

- **DP‑78‑20 — 100‑option batch apply soak.** DeskPet: set 20 global options at once with 100 torrents open (50 downloading, 50 seeding) and -j=20. Expected: count preview computed in ≤ 500 ms; batch completes in ≤ 30 s; CPU < 5 %; RPC < 300 KB/s during batch; queue order unchanged after batch; all 100 torrents' states return to Running/Seeding; zero orphaned torrents; journal settings.batch_completed{applied=20, deferred=…, failed=0}.

**Parallel V‑78 (V‑76 carryover + R‑77‑03 evidence)**

During this task, close at least 3 of the seven V‑76 DPs, live:
- DP‑76‑08 — pause, open Doctor, Paused(held) primary (2 min)
- DP‑76‑16 — read‑only one‑test card, "Run the test", doctor.one_test_run (2 min)
- DP‑76‑17 — mutating diagnosis, "Run the test" hidden, AskFirst chip (2 min)

If those three close, V‑78 records them CLOSED. The remaining four (DP‑76‑11/12/13/18) get specific per‑DP observed.md reasons and carry into V‑79.

R‑77‑03 evidence (from Flag 2): build/dp7701-integration.json includes from_pos and to_pos; observed.md states them. If X = Y, R‑77‑03 opens as "T3 front‑of‑queue not reproducible on bundled build with 7 torrents/−j=2; mitigation proven by primitive + OnResume wiring + event; control does not reproduce." Either resolved by evidence (X≠Y) or recorded as an explicit residual. Owner confirms acceptance of whichever outcome.

**DeepSeek exchange — DP‑78‑21 — Pre‑run test design + failure classification**

Two exchanges:
- Pre‑run: send DP‑78‑04 with the expected journal sequence; ask "Which single assertion fails if PositionRestorer were not called after the RESTART‑RESUME restart?" If DeepSeek cannot name it, add the assertion before running.
- Post‑run: send the redacted DP‑78‑12 recovery slice; ask which event would be missing if the apply marker had not been written before the engine call. Then classify any DP‑78 failure as settings bug / queue bug / Doctor bug / Gate bug / engine version.

## 7. DeepSeek collaboration protocol

Same as prior tasks:
- Before: send script + expected sequence; get the assertion that would fail if wrong; add a negative case if none.
- After: send redacted slice; ask which event is missing; verify against the manual.
- On failure: classify (settings surface / applier / batch / snapshot / marker / queue restorer / version gate), then fix.
- Access: read‑only. Never send raw magnet URIs, tracker URLs with query, rpc‑secret, proxy credentials, or peer IPs.
- Record: transcripts under `docs/evidence/TASK-0.78/deepseek/`; `deepseek.review{claim, manual_check, decision}` per exchange.

## 8. Evidence paths

```
docs/specs/TASK-0.78-SPEC.md
docs/evidence/TASK-0.78/
  RESULTS.md
  build/                     ← 0/0, getVersion, capability probe, pre-post-grep.txt (from P-78-07)
  unit-tests/                ← trx + log, counts, new pin names
  integration/               ← crash mid-apply, snapshot, marker, RESTART-RESUME batch
  deskpet/DP-78-01/ … DP-78-21/   ← action.md, expected.md, observed.md, screenshots, journal slice, RPC log-tap
  settings-samples/          ← settings.db, try_state.db, apply_marker.json, snapshot samples
  journal-samples/           ← export + byte-scan proof
  soak/DP-78-20/             ← 100-option batch chart + counters
  deepseek/                  ← transcripts + decisions
  ledger.md                  ← carried from 0.77 + new residuals
  v78/                       ← V-76 closure DPs and R-77-03 evidence
docs/evidence/TASK-0.73/validation-live/     ← V-73.1 continues
MASTER-INDEX.md              ← add TASK 0.78 row (re-confirm 0.72–0.77)
ROADMAP.md / CHANGELOG.md
```
Evidence rule unchanged: missing observed.md = test did not run.

## 9. Parallel streams

- V‑73.1 (public DHT) — continue attempting; remains FORWARD unless the environment reaches a public swarm.
- V‑76 → V‑78 — close at least 3 of the 7 Group B DPs live; specific per‑DP reason for the rest.
- V‑77‑03 (new) — evidence for the R‑77‑03 control caveat: from_pos/to_pos in build/dp7701-integration.json; if X = Y, R‑77‑03 opens as a documented residual. Owner confirms.
- V‑78 — the 100‑option batch soak plus any new residuals from 0.78.

## 10. Completion‑report format and loop handshake

Post `docs/evidence/TASK-0.78/RESULTS.md`:

```markdown
# TASK 0.78 — F7 Live Settings — Completion Report

## Residual ledger (exact closure state)
R-72-01/02/03 CLOSED
R-73-01 FORWARD (public DHT)
R-73-02/03/04 CLOSED
R-74-01/02/03 CLOSED
R-75-01 CLOSED
R-76-01/02/03 CLOSED
R-76-04/05/06 FORWARD (admin-blocked)
R-77-01 CLOSED | CLOSED-WITH-CAVEAT (R-77-03)
R-77-02 CLOSED
R-77-03 (OPEN | CLOSED — with evidence)
R-78-01 … (new)

## Status
COMPLETE | PARTIAL | BLOCKED

## Build
- warnings: N, errors: N
- aria2: getVersion=…, capability probe (live_global_confirmed, snapshot_roundtrip, apply_marker_crashsafe)

## Tests
- Unit: passed/total (new pins: N, all §5 names present)
- Integration: passed/total
- DeskPet live: passed/total — DP-78-01 … DP-78-21 (list PASS/PARTIAL/FAIL)
- V-78 closures: N/3 (list)
- Soak: 100-option / 100-torrent — CPU …%, RPC … KB/s, journal events, queue invariant PASS/FAIL
- Redaction byte scan: pass/fail

## Scope delivered
- [ ] Settings surface (categorized, read-back on open, unset semantics, source chips, new-downloads badges)
- [ ] LIVE global apply path (read-back, normalization)
- [ ] RESTART-RESUME apply path (version gate, count, per-torrent apply, position restore after restart)
- [ ] RESTART-FRESH routing (refused on active, next-add)
- [ ] Apply-to-running dialog (real count, skipped reasons)
- [ ] Try-for-a-while (persisted, expires, reverts)
- [ ] Snapshot + rollback (15 s keep/revert)
- [ ] Last-known-good engine args
- [ ] Crash-safe apply marker (recovery on start)
- [ ] Interactions: Queue, Doctor, Resolver, Overrides
- [ ] Evidence + ledger + master index / ROADMAP / CHANGELOG

## Decisions and deviations
- (any)

## Residual risks and forward references
- R-78-xx … owner: F9, F18, F19, F20, F23, F25
- V-73.1 status
- V-78 status
- R-77-03 status
- Closed in this task: (list)

## DeepSeek review log
- transcripts: docs/evidence/TASK-0.78/deepseek/
- disagreements journaled: N

## Pre-post checklist
- grep output stored at build/pre-post-grep.txt; every occurrence of OPEN/unit-only/empty/remain OPEN matches the ledger.

## Evidence
- docs/evidence/TASK-0.78/RESULTS.md

## Handshake
TASK 0.78 <STATUS> — awaiting user acceptance.
Next requested task: none assigned; do not start a new task number until user confirms.
Loop continues: regression + soak + evidence polish + V-73.1 + V-78 only.

Machine-readable block:

{
  "task": "0.78",
  "status": "complete|partial|blocked",
  "build": {"warnings": 0, "errors": 0},
  "tests": {"unit": {"passed": 0, "total": 0}, "integration": {"passed": 0, "total": 0}, "deskpet": {"passed": 0, "total": 21}},
  "soak": {"options": 20, "torrents": 100, "cpu_pct": 0, "rpc_kbps": 0, "queue_invariant": "pass|fail"},
  "v78": {"closed": [], "remaining": []},
  "r77_03": "open|closed",
  "closed_risks": ["R-78-xx"],
  "forward_refs": ["R-73-01", "R-76-04/05/06", "R-77-03?", "R-78-xx"],
  "evidence": "docs/evidence/TASK-0.78/RESULTS.md",
  "handshake": "awaiting_user_acceptance"
}

Handshake rule: after posting, keep running regressions, soak, evidence polish, V‑73.1, V‑78. Do not start a new task number until user confirms. If user says stop, stop.
```

## 11. Definition of done

- [ ] P‑78‑01…09 green; capability probe pinned; pre‑post grep evidence stored; DP‑77‑01 from_pos/to_pos recorded
- [ ] Unit suite green, 0 warnings / 0 errors, all §5 names present
- [ ] DP‑78‑01…21 green with observed.md + screenshots + RPC log‑tap
- [ ] DP‑78‑04 the queue invariant PASSES: RESTART‑RESUME preserves queue order; one changePosition per restarted torrent in RPC log‑tap
- [ ] DP‑78‑03 count is real, not estimated: Locked, in‑flight magnets, and paused torrents excluded or shown as skipped
- [ ] RESTART‑FRESH never reaches changeOption on active (DP‑78‑05)
- [ ] Try‑for‑a‑while persists across restart (DP‑78‑10)
- [ ] Crash mid‑apply recovers (DP‑78‑12); apply marker fsync'd before engine call
- [ ] Snapshot rollback restores all touched keys (DP‑78‑11)
- [ ] Doctor does not false‑stall during restart (DP‑78‑13)
- [ ] Redaction byte scan clean including tracker URL and proxy auth (DP‑78‑16)
- [ ] 0.77 queue regression (DP‑78‑17); 0.73 resolver regression (DP‑78‑18); overrides precedence (DP‑78‑19)
- [ ] 100‑option batch soak within budget (DP‑78‑20); queue order unchanged after batch
- [ ] V‑78: at least 3 V‑76 DPs closed live; remaining 4 have specific per‑DP reasons
- [ ] R‑77‑03 evidence: from_pos/to_pos in build/dp7701-integration.json; if X=Y, R‑77‑03 opens
- [ ] Ledger truthfully reflects R‑73‑01, R‑76‑04/05/06, R‑77‑03 (if open) as FORWARD/OPEN
- [ ] MASTER‑INDEX has 0.72–0.78 rows; ROADMAP/CHANGELOG updated
- [ ] RESULTS.md + JSON handshake posted; pre‑post grep output stored

Execute end‑to‑end. Two invariants are the whole reason this task exists: DP‑78‑04 (RESTART‑RESUME preserves queue order via 0.77 PositionRestorer) and DP‑78‑03 (apply‑to‑running count is real, not a heuristic). If either fails, the task is PARTIAL regardless of everything else. Use DeskPet for every manual test. Do not stop until the user says stop. Do not start TASK 0.79 until the user confirms acceptance of 0.78.
