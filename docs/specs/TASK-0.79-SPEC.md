# TASK 0.79 — F9 Configuration Profiles — Authoritative Specification

> Source: owner message 2026-11-19 (full chat transcript at `docs/evidence/TASK-0.79/deepseek/full-chat-transcript.txt`,
> captured via the bottom-of-chat "copy entire chat" icon). Owner accepted 0.78 as PARTIAL-ACCEPTED
> and supplied this spec. P-79-06 (R-77-03 re-verification) is pre-flight and complete: X=Y,
> R-77-03 stays OPEN (`docs/evidence/TASK-0.79/build/P-79-06.md`).

## Feature selection rationale (recorded)
F9 is the last of the three SPEC-tier features and the natural successor to F7. Dependencies now closed:
- **F7 (Live Settings)** closed 0.78 — `GlobalApplier`, `RestartResumeApplier`, `RestartFreshRouter`, `SnapshotService`, `ApplyMarkerService` are the apply layer a profile switch rides on.
- **F8 (Overrides)** closed 0.75 — per-torrent `Set`/`Locked`/`Inherit` precedence `Locked > Set(user) > Rule > Profile > Global > Default`.
- **F10 (Linter)** closed 0.75 — "import runs Linter" directly implementable.
- **F5 (Queue)** closed 0.77 — `PositionRestorer` fires after RESTART-RESUME.

F2 blocked on T1/V-73.1; F12 waits on F6 bitfields. C1 caps resolver gap real but not blocking — F9 stores profile caps as values and forward-references min-of-constraints to C1.

Carried decisions: D-73-01/02/03 accepted. 0.78 PARTIAL-ACCEPTED. R-77-03 subject to P-79-06 (X=Y → stays OPEN). R-78-01 carried to V-78. R-73-01, R-76-04/05/06 FORWARD.

## 0. Agent operating instructions
1. Use DeskPet for every manual test in §6. Assert against Journal, profile store, `getGlobalOption` read-back, RPC log-tap.
2. Use DeskPet to chat with DeepSeek for design review; never a source of truth about aria2.
3. Do not stop until the user says stop. On failure: journal, classify, fix, continue. Keep regression, V-73.1, V-78, V-79 running during handshake wait.
4. Profile switching is a large mutating action through `TorrentActionGatePolicy` as one Gate transaction. Journal `gate.decision{action=profile_switch, allowed, reason, contributors}`. Cool-down, daily cap, breaker, private-torrent AskFirst, never delete payload all apply.
5. Profile switch reuses F7's apply paths, not a new one: LIVE → `GlobalApplier`; RESTART-RESUME → `RestartResumeApplier` (with post-restart `PositionRestorer`); RESTART-FRESH → `RestartFreshRouter` (stored next-add); ADD-ONLY → `AddOptionsBuilder`.
6. Per-torrent Set/Locked always wins over profile. Switch journals `settings.profile_skipped_locked{option, reaadm_id}` and UI shows affected count.
7. Switching hysteresis: min dwell 5 min (configurable), min delta 2 min (configurable); refusals journal `settings.profile_switch_refused{reason=cooldown, dwell_remaining_s}`.
8. Every switch snapshots before applying (F7 `SnapshotService`), 15 s keep/revert, crash-safe marker first (F7 `ApplyMarkerService`).
9. Active profile persisted, survives restart; interrupted switch recovers via marker; no silent fallback to default.
10. Import runs Linter before accepting: Block finding rejects; Warn prompts. Concrete: `bt-tracker-interval>0` (T11), `remove-control-file=true` (T1), `rpc-listen-all=true` (security).
11. Redaction on profile payloads: no passkey/tracker query/rpc-secret/proxy credential/raw magnet; tracker URLs `scheme://host:port`.
12. Hard invariants unchanged: never delete payload/.aria2; never change Locked; never mutate outside Gate; never path-option on active.

## 1. Exact scope

### 1.1 In scope
- **Profile model**: `Profile { id, name, description, values{option→value}, created_at, updated_at, source(user/import/default), forward_ref_notes }`, schema_version=1, canonical string values.
- **Default profiles**: three built-ins (read-only, "duplicate to edit"): `Full Speed` (limits 0), `Metered / Low Bandwidth` (caps, seeding paused), `Night / Silent` (upload capped, notifications off).
- **Profile store**: SQLite `profiles` table PK id; `active_profile` singleton in settings.db; monotonic updated_at.
- **Manual switch**: UI "Switch to profile X" / status bar; internal API `POST /profiles/{id}/switch`; journals `settings.profile_switched{from,to,touched,skipped}`.
- **Cascade composer**: reads F7 classification + F8 precedence + F3 in-flight + F8 Locked → `{live[], resume[], fresh[], add_only[], skipped_locked[], skipped_inflight[], skipped_askfirst[]}`; counts shown before switch.
- **LIVE cascade**: `GlobalApplier` batched one Gate transaction, per-option receipt.
- **RESTART-RESUME cascade**: `RestartResumeApplier` per-torrent, position restore, Locked/in-flight/paused exclusions from 0.78.
- **RESTART-FRESH cascade**: `RestartFreshRouter`, stored next-add, refused on active.
- **ADD-ONLY cascade**: stored via F8 `AddOptionsBuilder`.
- **Per-torrent override interaction**: precedence Locked>Set>Rule>Profile>Global>Default; journal `settings.profile_skipped_override{option,reaadm_id,override_source}`.
- **Switching hysteresis**: min dwell 300 s, min delta 120 s, persisted, UI countdown.
- **Active profile persistence** + crash recovery via marker before any other action.
- **Import**: JSON → validate schema → Linter → Block rejects/Warn prompts → store source=import → journal `settings.profile_imported{profile_id,linter_findings,warnings_accepted}`.
- **Export**: JSON redacted → journal `settings.profile_exported{profile_id,redacted=true,byte_count}`.
- **Built-in updates**: stable IDs; new version preserves old value in user_modified; journal `settings.profile_builtin_updated{profile_id,diff}`.
- **Snapshot + rollback** (F7), 15 s; **crash recovery** (F7 marker).
- **Lineage chip**: `Inherit(profile X)` state, hover shows profile name/value.
- **C1 forward note**: for the three caps options show "profile sets X; effective cap = min of contributors when C1 lands".
- **UI**: Profiles panel (list, active indicator, edit, import/export, delete, duplicate-to-edit, switch confirmation with count, cool-down countdown, per-option preview); F15 shortcut; status bar chip.
- **Interactions**: Doctor restart flag (F7 seam), Queue position stable, Resolver in-flight skipped, Linter at import only.
- **Tests/evidence**: unit + integration + 16 DeskPet IDs + 100-profile soak + report.

### 1.2 Out of scope (forward refs, journaled at task start)
C1 caps resolver; schedule-triggered switch (F19); rule-triggered (F18); network-triggered switch; profile inheritance chains (F9 v2); per-torrent profile selectors (F9 v2); auto-tune profiles; HTTP-specific values; RESTART-FRESH path moves (F20).

### 1.3 Pre-flight IDs (blocking)
| ID | Check | Fail |
|---|---|---|
| P-79-01 | 0.78 artifacts compile; suite 1669+ green; ledger matches | Block |
| P-79-02 | GlobalApplier/RestartResumeApplier/RestartFreshRouter/AddOptionsBuilder callable from ProfileService | Block |
| P-79-03 | `OverrideStore` precedence Locked>Set>Profile>Global>Default correct source | Block per-torrent |
| P-79-04 | `LinterExecutor` callable on profile-as-context, returns Block for bad profile | Block import gate |
| P-79-05 | SnapshotService/ApplyMarkerService accept `profile_switch` kind, round-trip | Block cascade |
| P-79-06 | R-77-03 re-verification (DONE: X=Y, stays OPEN) | ledger check |
| P-79-07 | Profile JSON schema versioned; import validates before Linter; malformed → specific error | Block import |

Journal `settings.profile_capability{appliers_reachable,override_precedence_ok,linter_callable,snapshot_roundtrip,reverify_outcome}`.

## 2. Verified facts / dependencies
2.1 F7 classification is source of truth — do not re-implement routing. 2.2 F8 precedence Locked>Set>Rule>Profile>Global>Default; F9 adds Profile layer. 2.3 F7 Snapshot+Marker handle crash safety. 2.4 F10 Linter callable on arbitrary option sets. 2.5 F5 PositionRestorer fires after RESTART-RESUME. 2.6 F3 in-flight magnets excluded. 2.7 changeGlobalOption batched not atomic — rollback per-key. 2.8 active profile is one and only one (no stacking in 0.79). 2.9 built-ins read-only. 2.10 imported values validated; unknown options Warn+ignored at apply. 2.11 restart-warning shows real count (F7 enumeration). 2.12 hysteresis protects future trigger sources.

## 3. Implementation phases
- **R0** Pre-flight P-79-01…07 (P-79-06 first; already done).
- **R1** Profile model/store: `Settings/Profile.cs`, `ProfileStore.cs`, `ProfileRepository.cs` (built-in seed), `ProfileValidator.cs`.
- **R2** Cascade: `Settings/ProfileCascade.cs`, `ProfileSwitchPreview.cs`.
- **R3** Switch orchestrator: `Settings/ProfileSwitcher.cs` (hysteresis → snapshot → marker → LIVE/RESUME/FRESH/ADD-ONLY → active_profile → marker completed → journal).
- **R4** Hysteresis: `Settings/SwitchHysteresis.cs` (dwell 300 s, delta 120 s, persisted).
- **R5** Active profile persistence + crash recovery (write active before engine call; recover on start).
- **R6** Per-torrent override interaction.
- **R7** Import/export: `ProfileImporter.cs`, `ProfileExporter.cs`.
- **R8** UI: `ProfilesViewModel.cs`, `ProfilesView.xaml`, `ProfileSwitchDialog.xaml`, `ProfileEditorView.xaml`, `StatusBarProfileChip.xaml`, F15.
- **R9** Interactions (Doctor/Queue/Resolver/Overrides/Linter).
- **R10** Evidence, 100-profile soak, V-78 closure, report.

## 4. Change list
Core: Settings/Profile*, ProfileStore/Repository/Validator/Cascade/SwitchPreview/Switcher/SwitchHysteresis/Importer/Exporter; SettingsService consumes active_profile_id; LineageResolver `Inherit(profile X)`; JournalEvent kinds: settings.profile_switched, profile_switch_refused, profile_imported, profile_exported, profile_skipped_locked, profile_skipped_override, profile_skipped_inflight, profile_recovered, profile_builtin_updated, profile_capability, profile_task. Shell: ProfilesViewModel, ProfilesView, ProfileSwitchDialog, ProfileEditorView, StatusBarProfileChip, LineageChip profile state, main window F15 + chip. Tests: Settings/Profiles/*, Integration/Profiles/*.

## 5. Unit tests (full names)
ProfileStore (8): RoundTripsProfile, BuiltinSeedPresent, BuiltinReadOnly, DuplicateToEditCreatesUserCopy, ActiveProfilePersisted, SurvivesRestart, SchemaVersionEnforced, OptimisticConcurrencyOnUpdatedAt.
ProfileValidator (4): RejectsMissingSchemaVersion, RejectsUnknownOptionWithWarn, RejectsMalformedJson, AcceptsKnownOptions.
ProfileCascade (9): ClassifiesEveryOptionViaF7Table, ComposesLiveGlobalBatch, ComposesRestartResumePerTorrent, RoutesPathOptionsToFresh, StoresAddOnly, ExcludesLockedOverrides, ExcludesInflightMagnets, CountsPausedAsApplyOnResume, DeterministicFromFixedInputSet.
ProfileSwitcher (11): SwitchLiveOnlyAppliesViaGlobalApplier, SwitchWithResumeUsesPositionRestorer, SwitchWithFreshRefusesOnActive, SwitchWritesActiveProfileBeforeEngineCall, SwitchSnapshotsBeforeEngineCall, SwitchApplyMarkerWrittenBeforeEngineCall, SwitchPartialFailureRollsBackFailedKeysOnly, SwitchJournalsFullSummary, SwitchRefusedByGateCooldown, SwitchRefusedByLockedOverrideOnTarget, PrivateTorrentsAskFirstForResume.
Hysteresis (5): MinDwellEnforced, MinDeltaBetweenSwitchesEnforced, PersistsAcrossRestart, RefusalJournalsRemainingTime, CoolDownClearsAfterWindow.
ActiveProfilePersistence (4): WrittenBeforeEngineCall, RecoveredOnCrashMidSwitch, RecoveryCompletesOrRollsBack, NoSilentFallbackOnCorruption.
PerTorrentInteraction (4): SetOverridesProfileValue, LockedNeverChangedBySwitch, SwitchJournalsSkippedList, LineageChipShowsProfileSource.
Import (6): ValidProfileAccepted, BlockFindingRejects, WarnFindingPromptsUser, RunsLinterBeforeStore, MalformedJsonFails, RedactionAppliedToStoredProfile.
Export (4): RedactedByDefault, SchemaVersioned, RoundTripsViaImport, NeverContainsPasskey.
BuiltinUpdate (3): UpdatePreservesUserModified, UpdateJournalsDiff, RevertToNewDefaultAvailable.
CrashRecovery (4): MidSwitchKill9RecoveredOnStart, PhaseCompletedMarksRecovered, PhaseStartedRollsBack, PhaseAppliedButNotSnapshottedRollsBack.
Interactions (4): Doctor_NoFalseStallDuringSwitch, Queue_OrderUnchangedAfterSwitch, Resolver_InflightMagnetsSkipped, Linter_ImportScopeIsolated.
Redaction (4): NoPasskeyInProfileStore, NoTrackerUrlQueryInExport, NoRpcSecretInJournal, NoRawMagnetInProfile.

## 6. DeskPet live matrix (DP-79-01…16)
A: DP-79-01 Profiles panel/editor; DP-79-02 LIVE-only switch; DP-79-03 RESTART-RESUME switch + queue order (from_pos≠to_pos fixed journal); DP-79-04 FRESH refused on active.
B: DP-79-05 import Linter pass; DP-79-06 import Linter Block rejected; DP-79-07 export redaction; DP-79-08 hysteresis.
C: DP-79-09 active profile survives restart; DP-79-10 per-torrent Locked survives switch; DP-79-11 snapshot rollback; DP-79-12 crash mid-switch recovers.
D: DP-79-13 queue regression (0.77); DP-79-14 resolver regression (0.73).
E: DP-79-15 redaction byte scan incl imported profile.
DeepSeek: DP-79-16 pre-run design review + post-run classification.
Each: screenshot + redacted journal slice + RPC log-tap under deskpet/DP-79-xx/.

## 7. DeepSeek collaboration protocol
Before: send script + expected sequence; ask assertion that fails if behavior wrong; add negative case. After: send redacted slice; ask which event missing; verify against manual. On failure: classify (profile/cascade/applier/hysteresis/recovery/Linter/engine version) then fix. Read-only access. Record transcripts under deepseek/, one deepseek.review per exchange.

## 8. Evidence paths
`docs/specs/TASK-0.79-SPEC.md`, `docs/evidence/TASK-0.79/` RESULTS.md, build/ (0/0, getVersion, capability, pre-post-grep, dp7701-reverify.json), unit-tests/, integration/, deskpet/DP-79-01…16/, profiles-samples/, journal-samples/, soak/DP-79-SOAK/, deepseek/, ledger.md, v78/, v79/; docs/evidence/TASK-0.73/validation-live/ (V-73.1); MASTER-INDEX.md (add 0.79 row); ROADMAP.md/CHANGELOG.md. Missing observed.md = test did not run.

## 9. Parallel streams
V-73.1 (public DHT, FORWARD unless public swarm). V-78 (remaining 4 Doctor DPs; close live if MCP stable else specific reasons). V-79 (100-profile soak). P-79-06 pre-flight done (X=Y, R-77-03 stays OPEN).

## 10. Completion report + handshake
Post RESULTS.md with ledger (R-77-03 OPEN, R-78-01 OPEN/CLOSED-API+UI, R-79-xx), Status, Build, Tests, Scope, Decisions, Residuals, DeepSeek review log, Pre-post checklist, Evidence, Handshake ("posted to DeepSeek; owner acceptance pending" — no self-acceptance). JSON block: task/status/build/tests/soak/v78/r77_03/forward_refs/evidence/handshake. Do not start 0.80 until owner confirms. If user says stop, stop.

## 11. Definition of done
P-79-01…07 green (P-79-06 re-verify done); suite green 0/0 all §5 names; DP-79-01…16 with observed.md; switch uses F7 paths (DP-79-02/03/04/10); queue invariant with from_pos≠to_pos (DP-79-03); per-torrent precedence (DP-79-10); hysteresis (DP-79-08); crash recovery (DP-79-12); import Linter gate (DP-79-06); export redaction (DP-79-07); 0.73/0.77 regressions; redaction byte scan (DP-79-15); 100-profile soak; V-78 status no group reason; ledger correct; MASTER-INDEX 0.72–0.79; report clean no self-acceptance.

Execute end-to-end. Two things are the whole reason: (1) profile switching uses F7's apply paths and F8's precedence, not a new code path — DP-79-02/03/04/10; (2) hysteresis + crash recovery persisted and survive restart — DP-79-08/09/12. C1 caps forward-referenced honestly. Do not claim min-of-constraints. Use DeskPet for every manual test. Do not stop until user says stop. Do not start TASK 0.80 until user confirms acceptance of 0.79.
