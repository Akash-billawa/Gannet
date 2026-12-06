**TASK 0.74 — PARTIAL‑ACCEPTED, with one correction and three conditions.**

The report is honest, the ledger is truthful, and the read‑back normalization finding (`50K → 51200`) is a **genuine engineering discovery** that improves the receipt design and becomes a required Linter rule in TASK 0.75. That discovery alone justifies the work.

**One correction to the report's framing.** R‑74‑01 is **not** correctly described as “deferred to F7.” F7 is Live Settings — **global** settings surface. F8 is **per‑torrent** overrides. The production per‑GID `changeOption` path is **F8's own apply path**, and the current state means F8's live tests exercise an in‑memory seam, not the engine. If F7 wires the real engine path for per‑torrent apply, that is F8 scope bleeding into F7. R‑74‑01 must close as part of F8's completion, not as part of F7's scope.

**Consequence:** 0.74 cannot move to COMPLETE without R‑74‑01 closure. That closure is bundled into TASK 0.75 as **Phase P0** (the required precondition before the Linter — which is the feature — can run, because the Linter's rules depend on real engine read‑back being verified end‑to‑end).

---

# TASK 0.75 — Phase P0: Complete F8 production wiring (R‑74‑01) + Feature: Conflict Detection Linter (F10)

**Feature selection rationale (recorded for the loop):** F10 Linter is **READY** per the readiness table with the smallest forward‑dependency footprint of any unblocked feature. Every other non‑blocked candidate (F1 Doctor, F4 Adaptive Peers, F9 Profiles, F14 Timeline) requires either C1 (caps resolver — not built), T6 bitfield tiers (not built), or the C3 environment replay store (partially built). F10 requires only what already exists (0.72 Journal, 0.72 classification‑table consumers, 0.73 resolver store, 0.74 override store). Critically, F10 is **non‑mutating**, which is the correct follow‑up after F8's mutating‑with‑seam discovery — the loop should not stack a second mutation surface on top of an un‑fully‑wired one.

**Dependency:** TASK 0.75 cannot start until **Phase P0** closes R‑74‑01. That is Phase P0's only job.

---

## 0. Agent operating instructions

1. **Use DeskPet for every manual test in §6.** RPC‑only checks are not a substitute for a DeskPet ID.
2. **Use DeskPet to chat with DeepSeek.** DeepSeek guides test design and log interpretation; it is never a source of truth about aria2.
3. **Do not stop until the user says stop.** On a failed test: journal, classify, open a fix sub‑task, move on. Keep regression, evidence polish, and V‑73 running during the handshake wait.
4. **The Linter is read‑only.** It does not change options, does not pause, does not heal. It produces **findings**. Any auto‑fix is out of scope and deferred to F7/F20. This is the correct posture after the F8 mutation‑with‑seam discovery.
5. **Phase P0 is the only mutating phase in this task.** P0 wires the F8 production path; everything after P0 is read‑only analysis.
6. **Hard invariants unchanged:** never delete payload or `.aria2`; never change a `Locked` override; never store a passkey, tracker query, or raw magnet; never mutate outside the Gate; never change a path option on an active download.

---

## 1. Exact scope

### 1.1 In scope

**Phase P0 — R‑74‑01 closure (production wiring for F8)**

| Deliverable | Details |
|---|---|
| Production `OverrideApplier` engine call | Replace the in‑memory seam in `OverrideService` with a real `Aria2Engine.ChangeOptionAsync` call followed by `Aria2Engine.GetOptionsAsync` read‑back. The seam becomes a test double only. |
| Read‑back normalization handling | Verify the discovery from 0.74: `bt-request-peer-speed-limit` `50K` normalizes to `51200` on read‑back. Classify normalization as `applied_normalized` in the receipt (not `drift_detected`). Add unit test `Applier_TreatsEngineNormalizationAsAppliedNormalized`. |
| Live DP‑74 re‑runs | DP‑74‑02 (RESTART‑RESUME refusal on active), DP‑74‑03 (RESTART‑FRESH refusal on active), DP‑74‑07 (drift live injection), DP‑74‑10 (read‑back mismatch surfaced). Each with `observed.md` re‑written to `PASS` only after production wiring is proven. |
| Ledger update | R‑74‑01 → CLOSED; DP‑74‑02/03/07/10 → PASS live. R‑74‑02 and R‑74‑03 remain OPEN until Phase R4's soak and injection complete. |

**Phase R1–R4 — F10 Linter (the feature)**

| Area | Deliverable |
|---|---|
| **Rule domain model** | `LinterRule` (id, severity, category, evidence‑fields, one‑test, autonomy suggestion); `LinterFinding` (rule_id, severity, evidence, suggested_action); `LinterRegistry` |
| **Required Linter rules** (7, from the readiness table) | (a) `bt-tracker-interval > 0` — Block; (b) implicit `seed-ratio` (engine effective ≠ store expected) — Warn; (c) `remove-control-file=true` — Block; (d) `rpc-listen-all=true` or missing `rpc-secret` — Block; (e) `falloc` on FAT32/ext3 (legacy FS) — Block; (f) `falloc` on NTFS without `SeManageVolumePrivilege` — Warn; (g) path‑option apply intent on active download (`dir`, `out`, `index-out`) — Block‑with‑route‑to‑Storage‑Manager |
| **Additional rules** (3, cheap and high‑value) | (h) value normalization warning (displays `applied_normalized` from P0, e.g., `50K → 51200` — Info, from the 0.74 finding); (i) `pause-metadata=false` on magnet adds that require scanner checkpoint — Warn; (j) `bt-stop-timeout=0` while magnets active — Warn (T6 mitigation reinforcement) |
| **Forward‑referenced rules** (declared, not implemented) | (k) `multiple-interface` + Guard → deferred to F23 (rule stub with `reason=forward_ref:F23`); (l) `bt-stop-timeout > 0` fighting healer → deferred to F2 (rule stub); (m) global caps conflict (C1) → deferred to F4/F9 |
| **Execution engine** | On‑demand run + periodic background run (default 5 min); each run produces `linter.run{started, finished, rule_count, finding_count}` journal event |
| **UI** | Linter panel (findings list with severity chips, evidence drawer, suggested action, one‑click "open the affected torrent" — **no auto‑fix**); status‑bar badge showing total finding count by severity; Settings row for periodic interval |
| **Classification table integration** | Linter consumes F8's `OptionClassification` for its severity defaults: any rule that targets a RESTART‑FRESH option is Block; RESTART‑RESUME is Warn; LIVE is Info; UNSUPPORTED is Block |
| **Tests/evidence** | Unit + integration + 12 DeskPet IDs + soak budget + report |

### 1.2 Out of scope (forward references)

- **Auto‑fix or auto‑apply** of any finding — deferred to F7 / F20. The Linter recommends, it does not change.
- **Global settings surface** — F7.
- **Caps resolver (C1)** — the rule stub (m) exists but the resolution logic is F4/F9.
- **Guard integration** — rule stub (k) waits for F23.
- **Healer integration** — rule stub (l) waits for F2.
- **Bitfield‑dependent rules** — F6.
- **Scanner rules** — F24; the Linter only checks the `pause-metadata` **precondition**, not the scanner outcome.
- **Value‑sanitization beyond warnings** — the Linter reports normalizations; it does not accept or reject values on the user's behalf.

### 1.3 Pre‑flight IDs (blocking)

| ID | Check | Fail behaviour |
|---|---|---|
| **P‑75‑01** | 0.74 artifacts compile; suite 1423 green; seam tests present | Block; journal `task.blocked{reason=foundation_missing}` |
| **P‑75‑02** | Production wiring path exists: `Aria2Engine.ChangeOptionAsync` + `GetOptionsAsync` are callable from `OverrideService`; no exceptions in a smoke round‑trip on one LIVE option | Block Phase P0; Linter cannot start |
| **P‑75‑03** | Windows privilege probe: process can query `SeManageVolumePrivilege` presence (required for rule f); if the probe itself fails, rule f is deferred with `reason=probe_unavailable` — the rule is still stubbed | Warn; proceed with rule f deferred |
| **P‑75‑04** | Filesystem probe: process can detect FAT32/ext3 on a given path (required for rule e) | Block rule e only; other rules proceed |
| **P‑75‑05** | Linter consumes F8's `OptionClassification` — a smoke test confirms any LIVE option is mapped to Info, RESTART‑FRESH to Block, RESTART‑RESUME to Warn | Block Linter; classification table is the source of truth for severities |

---

## 2. Verified aria2 facts this task depends on

**2.1 Engine read‑back normalization is not drift.** The 0.74 capability probe proved that `changeOption` accepts `50K` for `bt-request-peer-speed-limit` and `getOption` reports `51200`. That is a **deliberate normalization**, not drift. The production path must classify it as `applied_normalized{requested=50K, read_back=51200}`, not `drift_detected`. The Linter rule (h) surfaces normalizations to the user so they understand what the engine actually stored.

**2.2 `bt-tracker-interval` overrides the tracker‑returned interval and ignores min‑interval** (manual). A non‑zero value produces predictable tracker rate‑limiting. Rule (a) blocks it in Gannet configs; only an explicit profile‑level opt‑in (F10's config, not F8's store) can silence the block.

**2.3 `remove-control-file` destroys the progress‑resume mechanism** (T1). Rule (c) blocks it before it can appear in any add or `changeOption` payload. This is the second half of the T1 mitigation that F2 will build on.

**2.4 `rpc-listen-all=true` binds the RPC endpoint to all interfaces**; combined with a missing `rpc-secret`, it is a privilege exposure. Rule (d) blocks the combination and warns on `rpc-listen-all=true` alone.

**2.5 `falloc` on FAT32/ext3 blocks the engine until allocation completes** (manual, issues #657/#1708 for Windows). Rule (e) blocks `falloc` on legacy filesystems; the rule can suggest `prealloc` or `none`.

**2.6 `falloc` on NTFS requires `SeManageVolumePrivilege`** (manual, issue #1708). Without it, aria2 zero‑fills — the exact stall pattern that F1's Doctor will later diagnose. Rule (f) warns pre‑emptively.

**2.7 Path options (`dir`, `out`, `index‑out`) on an active download restart it from zero and orphan partials** (T2). Rule (g) blocks any intent to apply a path option while active and routes the user to (a) wait for the torrent to stop, or (b) use Storage Manager when F20 lands.

**2.8 The `pause-metadata` precondition matters** — the 0.73 resolver's scanner checkpoint depends on it (T4 pattern). Rule (i) warns when a magnet add is composed with `pause-metadata=false` while the scanner is enabled.

**2.9 The classification table is the source of severity truth.** Any rule whose target is `RESTART‑FRESH` is **Block** (must not be silently deferred), `RESTART‑RESUME` is **Warn** (visible, non‑destructive), `LIVE` is **Info** (allowed), `UNSUPPORTED` is **Block**. This prevents severity drift between F8 and F10.

**2.10 The Linter is not the Gate.** Refusing a finding does not fail an apply — the Gate already does. The Linter exists to make the Gate's future refusals **predictable** by surfacing them before they occur. Rule severities influence UI urgency only; the Gate enforces independently.

---

## 3. Implementation phases

### Phase P0 — R‑74‑01 closure (production wiring for F8)

**Exit gate:** DP‑74‑02, DP‑74‑03, DP‑74‑07, DP‑74‑10 re‑run live against real `changeOption` and reach PASS. The `OverrideService` seam is now a test double only; production calls the real engine. The 50K→51200 normalization is classified `applied_normalized`, not drift. Ledger updated: R‑74‑01 CLOSED.

**Failure mode:** if any of the four DP re‑runs fail on the real engine, Phase P0 does not exit — open a fix sub‑task and continue. The Linter cannot start until P0 exits because rule severities depend on the tested classification table.

### Phase R1 — Linter domain model and registry

**Deliverables**
- `Gannet.Core/Linter/LinterRule.cs` — interface: `{RuleId, Severity, Category, EvidenceFields[], OneTest, AutonomySuggestion, Evaluate(Context): LinterFinding?}`
- `Gannet.Core/Linter/LinterFinding.cs` — `{RuleId, Severity (Block|Warn|Info), Evidence{}, SuggestedAction, SampleAge}`
- `Gannet.Core/Linter/LinterContext.cs` — read‑only snapshot: engine options, global options, override store, torrent list, filesystem metadata, capability probe
- `Gannet.Core/Linter/LinterRegistry.cs` — rule registry with categories
- Journal kinds: `linter.run{started, finished, rule_count, finding_count}`, `linter.finding{rule_id, severity, evidence}`, `linter.dismissed{rule_id, reason}`

**Exit:** registry unit‑tested; a no‑rule run journals `linter.run{rule_count=0, finding_count=0}` cleanly.

### Phase R2 — Required Linter rules (7) + additional rules (3)

Each rule is a small class with:
- One unit test proving it fires on a fixture
- One unit test proving it does **not** fire on a valid fixture
- One unit test proving severity matches the classification table (via P‑75‑05)

**Rule implementation order (smallest‑risk first):**

1. **(c) `remove-control-file=true` → Block** — reads engine options; fires when true.
2. **(d) `rpc-listen-all=true` or `rpc-secret` missing → Block** — reads engine options.
3. **(a) `bt-tracker-interval > 0` → Block** — reads override store + engine options; fires when > 0 unless explicit config opt‑in.
4. **(j) `bt-stop-timeout=0` with magnets active → Warn** — reads engine options + torrent list.
5. **(e) `falloc` on FAT32/ext3 → Block** — reads engine options + filesystem type on the torrent's `dir`.
6. **(f) `falloc` on NTFS without `SeManageVolumePrivilege` → Warn** — reads engine options + Windows privilege probe (P‑75‑03).
7. **(b) implicit `seed-ratio` → Warn** — compares engine effective `seed-ratio` against the override store's expected value for each torrent.
8. **(g) path‑option apply intent on active download → Block** — triggered when the user (or a future automated caller) attempts a change to `dir`/`out`/`index‑out` on an active torrent; routes to “wait until stopped” or “Storage Manager (F20)”.
9. **(h) value normalization → Info** — displays `applied_normalized` receipts from P0; surfaces `50K → 51200` and similar.
10. **(i) `pause-metadata=false` on magnet add with scanner enabled → Warn** — reads add composer options + scanner feature flag.

**Forward‑referenced rule stubs (no logic, only stubs):**

- **(k) `multiple-interface` + Guard → Block** — stub with `reason=forward_ref:F23`.
- **(l) `bt-stop-timeout > 0` fighting healer → Warn** — stub with `reason=forward_ref:F2`.
- **(m) global caps conflict (C1) → Warn** — stub with `reason=forward_ref:F4/F9`.

Each stub has a unit test proving it produces a `LinterFinding{rule_id, severity=Info, evidence={reason=forward_ref:…}}` — so forward references are visible in the UI as “this check will arrive with F23” rather than silently absent.

**Exit:** all 10 live rules fire and don't‑fire tests green; three stubs produce visible forward‑reference findings.

### Phase R3 — Execution engine and UI

**Deliverables**
- `Gannet.Core/Linter/LinterExecutor.cs` — on‑demand + periodic (default 300 s, configurable); journal `linter.run{…}` at start and end
- `Gannet.Core/Linter/FindingAggregator.cs` — deduplicates identical findings across runs; retains “first seen”, “last seen”, “occurrence count”; dismissal TTL
- `Gannet.Shell/ViewModels/LinterPanelViewModel.cs`
- `Gannet.Shell/Views/LinterPanel.xaml` — findings list grouped by severity; evidence drawer; suggested action; “open affected torrent” button; **no auto‑fix button**
- `Gannet.Shell/Views/StatusBarLinterBadge.xaml` — total findings by severity on the main window status bar

**Behaviour**
- Dismissing a finding requires a reason (`linter.dismissed{rule_id, reason}`) and a TTL (default 24 h); re‑dismissal is permitted but journals again.
- Clicking “open affected torrent” navigates to the torrent row and highlights the relevant option row in the override panel (F8 UI).
- Badge click opens the Linter panel.

**Exit:** on‑demand and periodic execution journaled; panel renders; 12‑DP matrix (§6).

### Phase R4 — Evidence, soak closure, report

- DP‑75‑11 (100‑torrent soak with periodic linter) closes **R‑74‑03**.
- DP‑75‑10 (live drift injection) closes **R‑74‑02**.
- Assemble evidence tree (§8); post the report (§10); update MASTER‑INDEX / ROADMAP / CHANGELOG.
- **V‑73 stream** continues in parallel; 0.75's report **does not** close R‑73‑01/02 unless V‑73 has fully run.

---

## 4. Core / Shell / UI change list

| Layer | File | Change |
|---|---|---|
| Core | `Overrides/OverrideService.cs` | Replace in‑memory seam with real `Aria2Engine.ChangeOptionAsync` + `GetOptionsAsync`; classify normalization as `applied_normalized` |
| Core | `Linter/LinterRule.cs`, `LinterFinding.cs`, `LinterContext.cs`, `LinterRegistry.cs`, `LinterExecutor.cs`, `FindingAggregator.cs` | New |
| Core | `Linter/Rules/RemoveControlFileRule.cs`, `RpcExposureRule.cs`, `TrackerIntervalRule.cs`, `StopTimeoutWithMagnetsRule.cs`, `FallocOnLegacyFsRule.cs`, `FallocPrivilegeRule.cs`, `ImplicitSeedRatioRule.cs`, `PathApplyIntentRule.cs`, `ValueNormalizationRule.cs`, `PauseMetadataMagnetRule.cs` | New — 10 live rules |
| Core | `Linter/Rules/MultipleInterfaceGuardRule.cs`, `StopTimeoutHealerRule.cs`, `GlobalCapsConflictRule.cs` | New — 3 forward‑reference stubs |
| Core | `Journal/JournalEvent.cs` kinds | Add `linter.run`, `linter.finding`, `linter.dismissed` |
| Core | `Overrides/OverrideReceipt.cs` | Add `status=applied_normalized` variant |
| Shell | `ViewModels/LinterPanelViewModel.cs`, `Views/LinterPanel.xaml`, `Views/StatusBarLinterBadge.xaml` | New |
| Shell | Main window status bar | Linter badge |
| Shell | Override panel | Click‑through highlight from Linter panel |
| Tests | `Gannet.Core.Tests/Linter/*`, `Integration/Linter/*`, `Overrides/ProductionWiringTests.cs` | New |

---

## 5. Unit tests (full name list)

```
ProductionWiring (Phase P0)
  ProdWiring_ApplierCallsEngineChangeOption
  ProdWiring_ReadBackReturnedWithin2Seconds
  ProdWiring_SeamIsTestDoubleOnly
  ProdWiring_NormalizationClassifiedAsAppliedNormalized
  ProdWiring_50KNormalizedTo51200
  ProdWiring_RestartResumeRefusalReachesEngineZeroTimes
  ProdWiring_RestartFreshRefusalReachesEngineZeroTimes
  ProdWiring_DriftInjectionDetectedAgainstRealEngine
  ProdWiring_ReadBackMismatchRevertsStore
  ProdWiring_LockedStillBlocksRealEnginePath

LinterDomain
  Linter_RuleSeverityMatchesClassificationTable
  Linter_FindingHasEvidenceFields
  Linter_ContextIsReadOnly
  Linter_RegistryCoversAllRequiredRules
  Linter_RunJournalsStartAndFinish
  Linter_FindingDeduplicatedAcrossRuns
  Linter_DismissalRequiresReasonAndTtl
  Linter_ForwardStubProducesVisibleFinding

RuleRemoveControlFile
  Rule_RemoveControlFileTrue_Blocks
  Rule_RemoveControlFileFalse_NoFinding
  Rule_RemoveControlFileSeverityIsBlock

RuleRpcExposure
  Rule_RpcListenAllTrue_Blocks
  Rule_RpcSecretMissing_Blocks
  Rule_RpcListenAllFalseWithSecret_NoFinding

RuleTrackerInterval
  Rule_TrackerIntervalPositive_Blocks
  Rule_TrackerIntervalZero_NoFinding
  Rule_TrackerIntervalPositiveWithConfigOptIn_NoFinding

RuleStopTimeoutMagnets
  Rule_StopTimeoutZeroWithMagnetsActive_Warns
  Rule_StopTimeoutNonZeroWithMagnets_NoFinding
  Rule_StopTimeoutZeroNoMagnets_NoFinding

RuleFallocLegacyFs
  Rule_FallocOnFat32_Blocks
  Rule_FallocOnExt3_Blocks
  Rule_FallocOnNtfs_NoFinding

RuleFallocPrivilege
  Rule_FallocOnNtfsWithoutPrivilege_Warns
  Rule_FallocOnNtfsWithPrivilege_NoFinding
  Rule_ProbeUnavailableProducesStubFinding

RuleImplicitSeedRatio
  Rule_SeedRatioEngineDiffersFromStore_Warns
  Rule_SeedRatioMatchesStore_NoFinding
  Rule_SeedRatioAlwaysCheckedForGannetManagedTorrents

RulePathApplyIntent
  Rule_PathApplyIntentOnActive_Blocks
  Rule_PathApplyIntentOnStopped_NoFinding
  Rule_PathApplyIntentRoutesToStorageManager

RuleValueNormalization
  Rule_ValueNormalizationReceipt_Info
  Rule_NormalizationShowsRequestedAndReadBack
  Rule_NoNormalization_NoFinding

RulePauseMetadataMagnet
  Rule_PauseMetadataFalseWithScannerEnabled_Warns
  Rule_PauseMetadataTrue_NoFinding
  Rule_PauseMetadataFalseWithoutScanner_NoFinding

Stubs
  Stub_MultipleInterfaceGuard_ProducesForwardRefFinding
  Stub_StopTimeoutHealer_ProducesForwardRefFinding
  Stub_GlobalCapsConflict_ProducesForwardRefFinding

Executor
  Executor_OnDemandRunCompletesUnderBudget
  Executor_PeriodicRunRespectsConfiguredInterval
  Executor_NoEngineCallsFromLinter
  Executor_NoOverrideStoreWritesFromLinter
  Executor_NoTorrentPauseFromLinter

Redaction
  Redactor_NoPasskeyInLinterFindingEvidence
  Redactor_NoRawMagnetInLinterFindingEvidence
```

---

## 6. DeskPet live verification matrix (DP‑75‑01 … DP‑75‑12)

Each ID: DeskPet performs the action; you record screenshot, redacted journal slice, and one‑line pass/fail under `docs/evidence/TASK-0.75/deskpet/DP-75-xx/{action.md, expected.md, observed.md, screenshots/}`.

### Type A — Phase P0 (F8 production wiring)

**DP‑75‑01 — Restart‑Resume refusal on active via real engine (closes DP‑74‑02 → PASS)**
DeskPet: on a running torrent, attempt to set `bt-tracker` via the override panel.
Expected: panel shows “takes effect on next restart”; Journal `override.apply_deferred{reason=RESTART_RESUME_forward_to_F7}`; **RPC log shows zero `changeOption` calls** for that option; torrent is not interrupted (uptime counter continuous).
Why live now: proves production wiring is what refuses, not the seam.

**DP‑75‑02 — Restart‑Fresh refusal on active via real engine (closes DP‑74‑03 → PASS)**
DeskPet: on a running torrent, attempt to set `dir`.
Expected: panel shows “takes effect on next add”; Journal `override.apply_deferred{reason=RESTART_FRESH_forward_to_F20}`; zero `changeOption` for `dir`; payload file size unchanged; no orphan created.
Why live now: T2 safety must be proven on the real path, not the seam.

**DP‑75‑03 — Drift live injection (closes DP‑74‑07 → PASS, closes R‑74‑02)**
DeskPet: set `max-upload-limit` to `1M` via panel (real engine); then mutate the same option via raw RPC outside Gannet; wait for drift poll.
Expected: `settings.drift{expected=1M, actual=2M}`; auto re‑apply on public Set; override store value remains `1M`; UI drift badge appears; receipt drawer opens with the drift discrepancy.
Why live now: drift against the real engine, not the in‑memory mirror.

**DP‑75‑04 — Read‑back mismatch / normalization classification (closes DP‑74‑10 → PASS)**
DeskPet: set `bt-request-peer-speed-limit` to `50K` via panel (real engine).
Expected: receipt shows `applied_normalized{requested=50K, read_back=51200}` — not `drift_detected`; UI displays `50K → 51200 (engine normalized)` in the receipt drawer; store value is `51200` (the normalized form).

### Type B — Linter live behaviour

**DP‑75‑05 — `remove-control-file=true` produces a Block finding**
DeskPet: via config debug action, set `remove-control-file=true`; open the Linter panel.
Expected: Block finding with rule_id `remove-control-file`, severity Block, evidence `{current_value=true}`, suggested action “Turn off remove-control-file (destroys progress-resume)”; badge shows 1 Block.

**DP‑75‑06 — `rpc-listen-all=true` + missing `rpc-secret` → Block**
DeskPet: via config debug action, set `rpc-listen-all=true` and clear `rpc-secret`; open Linter.
Expected: Block finding for the combination; evidence includes `rpc_listen_all=true, rpc_secret=missing`; **the secret value is redacted** even when present (rule must not leak the value into evidence).

**DP‑75‑07 — `bt-tracker-interval > 0` → Block with profile opt‑in suppression**
DeskPet: set `bt-tracker-interval=1800` via override panel; then enable the config‑level opt‑in (debug); open Linter.
Expected: Block finding before opt‑in; **no finding** after opt‑in; Journal `linter.finding{rule_id=bt-tracker-interval}` fires on first run, not on second.

**DP‑75‑08 — `falloc` on a small FAT32 VHD → Block; on NTFS without privilege → Warn**
DeskPet: mount a FAT32 VHD; set `file-allocation=falloc` on a torrent downloading there; open Linter. Then on NTFS without the privilege, set `falloc` again.
Expected: Block on FAT32, Warn on NTFS‑without‑privilege; both findings route to “use prealloc instead”; the NTFS Warn evidence shows `privilege_present=false`.

**DP‑75‑09 — Path‑apply intent on active torrent → Block with route**
DeskPet: with a running torrent, attempt to change `dir` through the override panel.
Expected: Block finding with `suggested_action=wait_stopped_or_StorageManager_F20`; the override panel shows the same deferred message; the Linter panel and the override panel agree (no contradiction).

**DP‑75‑10 — Value normalization Info finding**
DeskPet: set `bt-request-peer-speed-limit=50K`; open Linter after drift poll.
Expected: Info finding `value_normalization` with evidence `requested=50K, stored=51200`; clicking “open affected torrent” highlights the row in the override panel.

### Type C — Performance / soak

**DP‑75‑11 — 100‑torrent / 30‑minute periodic‑linter soak (closes R‑74‑03)**
DeskPet: open 100 torrents; leave periodic Linter enabled at 5 min; close panels; run 30 minutes.
Expected: CPU < 2 %; Linter contributes **zero** `changeOption`, zero `getPeers`, zero `pause`/`unpause` calls; each periodic run's `linter.run{finding_count}` is stable (no finding storm); journal ≤ 5 ev/s from Linter.

### Type D — DeepSeek collaboration

**DP‑75‑12 — Pre‑run test design + failure classification**
DeskPet: open DeepSeek chat.
- Pre‑run: send DP‑75‑02 and the expected Journal sequence; ask “Which single assertion fails if the production path still used the seam?” If DeepSeek cannot name it, add a negative case before running.
- Post‑run: send the redacted DP‑75‑03 slice; ask which expected event is missing and what its absence implies. Then trigger DP‑75‑08 and ask DeepSeek to classify: production‑wiring bug, classification‑table bug, probe‑unavailable, or expected behaviour.
Expected: every answer cross‑checked against the manual before action; disagreements journaled `deepseek.review{claim, manual_check, decision}`.

---

## 7. DeepSeek collaboration protocol

Same as 0.74 §7:
- **Before a DeskPet run:** send script + expected journal sequence; ask for the one assertion that fails if behaviour is wrong; add a negative case if none.
- **After a run:** send a redacted slice; ask which expected event is missing; verify against the manual.
- **On failure:** classify first (production wiring / classification table / Linter rule / probe unavailable / engine version), then open a fix sub‑task.
- **Access:** read‑only. Never send raw magnet URIs, `tr` queries, `rpc-secret` values, or peer IPs. `rpc-secret` is redacted even in evidence.
- **Record:** transcripts under `docs/evidence/TASK-0.75/deepseek/`; one `deepseek.review` event per exchange.

---

## 8. Evidence paths

```
docs/specs/TASK-0.75-SPEC.md
docs/evidence/TASK-0.75/
  RESULTS.md
  build/                     ← 0/0 log, getVersion/getFeatures, capability probe, privilege probe
  unit-tests/                ← trx + console log, counts, new pin names
  integration/               ← production wiring live re-runs, drift live, read-back normalization
  deskpet/DP-75-01/ … DP-75-12/   ← action.md, expected.md, observed.md, screenshots, journal slice
  linter-findings/           ← sample finding JSON per rule, dismissal evidence
  journal-samples/           ← export + byte-scan proof (no passkey, no rpc-secret, no tracker query)
  soak/DP-75-11/             ← 100-torrent 30-min chart + counters
  deepseek/                  ← transcripts + decisions
  ledger.md                  ← carried from 0.74 + new residuals
docs/evidence/TASK-0.73/validation-live/    ← V-73 stream evidence continues here
MASTER-INDEX.md              ← add TASK 0.75 row (re-confirm 0.72/0.73/0.74)
ROADMAP.md / CHANGELOG.md
```

Evidence rule unchanged: missing `observed.md` means the test did not run.

---

## 9. Parallel Validation Stream V‑73 (unchanged, still running)

V‑73.1…V‑73.4 continue from TASK 0.74 §9. **TASK 0.75's report does not close R‑73‑01 / R‑73‑02** unless V‑73 has fully run. The ledger in the report must show their true state.

---

## 10. Completion‑report format and loop handshake

Post `docs/evidence/TASK-0.75/RESULTS.md`:

```markdown
# TASK 0.75 — F8 production wiring (R-74-01) + Conflict Detection Linter (F10) — Completion Report

## Residual ledger (exact closure state)
R-72-01 CLOSED (in-process + 30-min wall-clock, DP-73-13)
R-72-02 CLOSED (unit fault subset, DP-73-08/09/10)
R-72-03 CLOSED (code 2, DP-73-09)
R-73-01 FORWARD -> V-73 (state: in-progress | closed; evidence path if closed)
R-73-02 FORWARD -> V-73 (state: in-progress | closed; evidence path if closed)
R-73-03 CLOSED (30-min wall-clock, DP-73-13)
R-73-04 CLOSED (MASTER-INDEX/ROADMAP/CHANGELOG)
R-74-01 CLOSED (production wiring, DP-75-01/02/03/04 PASS)
R-74-02 CLOSED (live drift injection, DP-75-03 PASS)
R-74-03 CLOSED (100-torrent drift-poll soak, DP-75-11 PASS)
R-75-01 … (new)

## Status
COMPLETE | PARTIAL | BLOCKED

## Build
- warnings: N, errors: N
- aria2: getVersion=…, defaults snapshot, normalization receipt examples

## Tests
- Unit: passed/total (new pins: N, all §5 names present)
- Integration: passed/total
- DeskPet live: passed/total — IDs DP-75-01 … DP-75-12 (list PASS/PARTIAL/FAIL)
- Soak: 100 torrents / 30 min — CPU …%, RPC … KB/s, Linter calls to engine = 0
- Redaction byte scan: pass/fail (files scanned; rpc-secret explicitly checked)

## Scope delivered
- [ ] Phase P0: F8 production wiring (real changeOption, applied_normalized classification, DP-74-02/03/07/10 re-runs PASS)
- [ ] Linter domain model + registry + context
- [ ] 10 live Linter rules (a–j)
- [ ] 3 forward-reference rule stubs (k–m)
- [ ] Execution engine (on-demand + periodic) with journal
- [ ] UI panel + status-bar badge + click-through to override row
- [ ] Evidence + ledger + master index / ROADMAP / CHANGELOG

## Decisions and deviations
- (any; e.g., if rule f probe unavailable → stub finding)

## Residual risks and forward references
- R-75-01 … owner: F7 / F9 / F20 / F23 / F2
- V-73 status (state + evidence path)
- Closed in this task: R-74-01, R-74-02, R-74-03

## DeepSeek review log
- transcripts: docs/evidence/TASK-0.75/deepseek/
- disagreements journaled: N

## Evidence
- docs/evidence/TASK-0.75/RESULTS.md

## Handshake
TASK 0.75 <STATUS> — awaiting user acceptance.
Next requested task: none assigned; do not start a new task number until user confirms.
Loop continues: regression + soak + evidence polish + V-73 stream only.
```

Machine‑readable block:

```json
{
  "task": "0.75",
  "status": "complete|partial|blocked",
  "build": {"warnings": 0, "errors": 0},
  "tests": {"unit": {"passed": 0, "total": 0}, "integration": {"passed": 0, "total": 0}, "deskpet": {"passed": 0, "total": 12}},
  "soak": {"torrents": 100, "minutes": 30, "cpu_pct": 0, "rpc_kbps": 0, "linter_engine_calls": 0},
  "closed_risks": ["R-74-01", "R-74-02", "R-74-03"],
  "forward_refs": ["R-73-01", "R-73-02", "R-75-xx"],
  "v73_stream": {"status": "in_progress|complete", "evidence": "docs/evidence/TASK-0.73/validation-live/"},
  "evidence": "docs/evidence/TASK-0.75/RESULTS.md",
  "handshake": "awaiting_user_acceptance"
}
```

**Handshake rule:** after posting, keep running regressions, soak, evidence polish, and V‑73. Do **not** start a new task number until the user confirms. If the user says stop, stop.

---

## 11. Definition of done

- [ ] P‑75‑01…05 green; capability + defaults + privilege probe pinned
- [ ] **Phase P0 exit gate passed:** production wiring live, DP‑74‑02/03/07/10 PASS, `applied_normalized` classification proven, ledger updated (R‑74‑01 CLOSED)
- [ ] Unit suite green, 0 warnings / 0 errors, all §5 names present
- [ ] DP‑75‑01…12 green with `observed.md` + screenshots
- [ ] Linter rules: each of the 10 live rules fires and doesn't‑fire in unit tests; 3 stubs produce visible forward‑reference findings
- [ ] Linter **mutates nothing**: DP‑75‑11 asserts zero `changeOption` / `getPeers` / `pause` / `unpause` calls from Linter
- [ ] Severity matches classification table for every rule (P‑75‑05 + `Linter_RuleSeverityMatchesClassificationTable`)
- [ ] Redaction: no passkey, `rpc-secret`, or tracker query in findings or export (DP‑75‑06 + byte scan)
- [ ] Soak within budget (DP‑75‑11); closes R‑74‑03
- [ ] Drift live injection (DP‑75‑03); closes R‑74‑02
- [ ] Ledger truthfully reflects R‑73‑01/02 as FORWARD unless V‑73 has run
- [ ] MASTER‑INDEX has 0.72/0.73/0.74/0.75 rows; ROADMAP/CHANGELOG updated
- [ ] RESULTS.md + JSON handshake posted

---

**Execute end‑to‑end. The Phase P0 exit gate is non‑negotiable — the Linter cannot begin until R‑74‑01 is closed and DP‑74‑02/03/07/10 are re‑run live on the real engine path. Post the report with `observed.md` evidence for every DP‑75‑xx and the updated ledger at the top. Keep V‑73 running in the background. Do not start a new task number until the user confirms acceptance.**
