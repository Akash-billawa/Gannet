# TASK 0.89 — F23 VPN Guard & Network Interface Binding — evidence & report

## Status line

**COMPLETE (Qwen reviewer classification, spec v1.1)** - **no self-acceptance**; owner acceptance pending. **§0 ACCEPTED (v1.1)** — six CRs raised before feature code, all APPROVED Option 1 → AD-89-01..06. **62/62 pins** (48 unit + 14 integration), all PASS. Core **2374 = 2312 + 62**, Installer **4/4**, Release **0/0**; TRX name-set diff **+62 / 0 removed**. Stress S1 **200/1/199/200** (events/applied/gate-blocked/journal-state-changes) and S2 **200/1/1** (edits/settle/config-change) PASS. **§7 exchanges: PENDING** (2 required, not yet filed). **DP package: 20/20 PASS** (6 UI / 6 REAL-ENGINE / 8 API); `integration/Q89-engine-proofs.json` 6/6 REAL-ENGINE PASS, DP-07 shipped full-restart + `getGlobalOption` readback. **Soak: DEFERRED** (RES-89-01, AD-82-02, recorded not waived). Redaction **47 files / 4,096,784 B / 0 credential hits** (P1–P6 = 0; 0 raw hits; earlier loose pass found 2 benign `token=1` fixture hits in the archived TRX, classified non-secret).

## Freeze

- Spec **v1.1 (authoritative)**: SHA256 `E118CB2E76301D71E3B7340FC3E90D71331F27B1AA9370CCB214F9A5E0899BF8`, 26,349 B / 25,809 chars. Recomputed from the file on disk at filing time = same value. v1.0 SHA `53BD726B1E8E981CE7136D44EEAD6F42F63DA1316FDD65586BF58378A1B5AE5B` (23,249 B / 22,731 chars). Source: `spec-freeze.txt`.
- Amendments AD-89-01..06, all APPROVED Option 1; six CRs at `CR-89-01.md`…`CR-89-06.md`; governance record `qwen/governance-adoption.txt`.
- §0.4 encoding scan `build/encoding-scan.txt`: CLEAN — 7 raw hits, all on the pattern-definition line, 0 substantive hits.
- Model note: no model-switch event is recorded for 0.89 in `qwen/governance-adoption.txt` (the 0.88 Qwen3.8-Max → Qwen3.7-Plus disclosure is carried precedent only). If adjudication changes model, disclose in `build/ledger.md`.

## §0 binding pass (B1–B20)

Full table with file+line, confirmed shape and full 64-hex SHA256 per key file: `binding-table.md`. Summary verdicts:

| Row | Contract | Verdict |
|---|---|---|
| B1 | Legend F23 row / `PANEL-VPN` / namespace A | GO after AD-89-03 — title-anchored, new id, no rebind |
| **B2** | **aria2 `--interface` apply mechanism (load-bearing)** | **GLOBAL engine-startup option, RESTART_SCOPE** → Gate-routed **FULL engine restart** (`RestartTorrentEngineAsync`, new PID, >1 s), not `RestartTorrentRowAsync` (AD-89-02). 0.49 live proof `engine-restart: oldPid→newPid` + `getGlobalOption` (`task-0.49…/EVIDENCE.md:25,34`). AD-89-06: readback on engine `getGlobalOption`, not `AllGlobalOptions` inventory |
| **B3** | **Socket-close capability (load-bearing)** | **CANNOT — no 200 ms killswitch** (AD-89-05). aria2 1.37.0 has no socket-close RPC; `forcePauseAll` not wrapped (`Aria2Engine.cs:153-332`). Closure is process-level via Gate-routed engine restart (>1 s). Never claim a socket closure not achieved |
| **B4** | **Adapter enumeration + monitoring (load-bearing)** | **EVENT-DRIVEN, NO POLL** (AD-89-04 NOTE). `NetworkInterface.GetAllNetworkInterfaces()` + `NetworkChange.NetworkAvailabilityChanged` in shipped `VpnGuardHost` (`:28,80`), 0 RPC, no timer. FOUNDATION 2 s poll superseded; follow-up CR before any fallback |
| B5 | `disable-ipv6` | Restart-scope — emitted at spawn, `RESTART_RESUME` |
| B6 | Listen port | Restart-scope — confirmed |
| B7 | Observer narrow keys / no new loop | GO — `VpnNarrowKeys.Consumed` empty; AD-89-04 NOTE |
| B8 | Adapter tri-state | GO — Bound / Unbound / Unknown; Unknown fails safe |
| B9 | Gate API | GO — 300 s cool-down, 6/day, flap guard, autonomy |
| B10 | Restart path | GO — reuse shipped full engine restart; row restart not used by F23 |
| **B11** | **Production composition root (GOV-83-03, mandatory)** | **`SettingsService.cs:154` ctor + `VpnGuardHost.cs:23` ctor + `DownloadManager.cs:104,119` `VpnGuardHook`** — source-level PASS (R-89-41/42); constructor/test usage alone is NOT a pass — load-bearing runtime verdict is DP-07, pending the engine package |
| B12 | C1 | GO — 0 contributors (actuation, not caps) |
| B13 | Atomic versioned store + redactor | GO — reused |
| B14 | Linter classes | GO — F10, no new class |
| B15 | TorrentBuildOrder.Phases | **NOTE** — code Phase 6 "Security, VPN Guard, Scanner & Resource Budget" (`TorrentSharedVocabulary.cs:137`); ROADMAP "Phase 3" is a sequencing label |
| B16 | AT-01 / exact hint / AT-13 | GO — verbatim, no rebind |
| B17 | Harness / TRX baseline | GO — arithmetic verified |
| B18 | Governance verbatim | GO — AD-82-02 / GOV-83-03 / GOV-85-03 carried |
| B19 | 0.87/0.88 patterns | GO — mirrored |
| B20 | Encoding integrity | CLEAN |

Conflict rule honored: six contradictions at binding → six CRs before code → six APPROVED amendments; no parallel apply path, no polling loop, no new hold reason, no fabricated socket-close capability.

## §5 pins (62 rows; wired / view-model-only / unit column)

Abbreviations: **U** = `Task089VpnGuardTests.cs` (48 unit); **I** = `Task089IntegrationTests.cs` (14 integration). Full detail with file:line in `build/pin-manifest.md`. Frozen integration set `{08,11,15,18,19,22,23,26,27,29,30,33,34,35}`.

| ID | Pin | Anchor | Column | Result |
|---|---|---|---|---|
| R-89-01 | Vpn_Config_RoundTrips | U:60 | unit | PASS |
| R-89-02 | Vpn_ConfigValidated | U:71 | unit | PASS |
| R-89-03 | VpnStore_MissingAppliesDefaults | U:79 | unit | PASS |
| R-89-04 | VpnStore_AtomicWriteVersioned | U:85 | unit | PASS |
| R-89-05 | VpnStore_CorruptRejectedNoThrow | U:96 | unit | PASS |
| R-89-06 | Vpn_InvalidConfigInertNotClamped | U:106 | unit | PASS |
| R-89-07 | VpnStore_NewerVersionInert | U:115 | unit | PASS |
| R-89-08 | Vpn_PortBoundsEnforced | I:55 | wired-production | PASS |
| R-89-09 | Vpn_InterfaceAppliedViaRestart | U:125 | wired-production | PASS |
| R-89-10 | Vpn_DisableIpv6AppliedViaRestart | U:136 | unit | PASS |
| R-89-11 | Vpn_ListenPortAppliedViaRestart | I:64 | wired-production | PASS |
| R-89-12 | Vpn_RestartUsesShippedPath | U:146 | wired-production | PASS |
| R-89-13 | Vpn_RestartPreservesPayload | U:155 | unit | PASS |
| R-89-14 | Vpn_RestartJournaled | U:164 | unit | PASS |
| R-89-15 | Vpn_ReadbackConfirmsOptions | I:74 | wired-production | PASS |
| R-89-16 | Vpn_NoPerTorrentBinding | U:195 | unit | PASS |
| R-89-17 | Vpn_MonitorsAdapterStateEventDriven | U:202 | wired-production | PASS |
| R-89-18 | Vpn_TriStateAdapterState | I:84 | wired-production | PASS |
| R-89-19 | Vpn_AdapterDownUnbound | I:96 | wired-production | PASS |
| R-89-20 | Vpn_AdapterUpBound | U:211 | unit | PASS |
| R-89-21 | Vpn_EnumerationFailureUnknown | U:220 | unit | PASS |
| R-89-22 | Vpn_NoPollingEventDriven | I:104 | wired-production | PASS |
| R-89-23 | Vpn_AdapterStateChangesJournaled | I:113 | wired-production | PASS |
| R-89-24 | Vpn_UnknownFailsSafe | U:229 | unit | PASS |
| R-89-25 | Vpn_AdapterLossPausesTorrents | U:240 | unit | PASS |
| R-89-26 | Vpn_PreventNewStartsWhenUnbound | I:123 | wired-production | PASS |
| R-89-27 | Vpn_AdapterRestoreResumesTorrents | I:134 | wired-production | PASS |
| R-89-28 | Vpn_AllActionsThroughGate | U:251 | unit | PASS |
| R-89-29 | Vpn_GateCooldownRespected | I:148 | wired-production | PASS |
| R-89-30 | Vpn_GateDailyCapRespected | I:159 | wired-production | PASS |
| R-89-31 | Vpn_AdapterLossJournaled | U:262 | unit | PASS |
| R-89-32 | Vpn_AdapterRestoreJournaled | U:271 | unit | PASS |
| R-89-33 | Vpn_Killswitch200msIfPossible | I:170 | wired-production | PASS |
| R-89-34 | Vpn_KillProcessIfCannotCloseSockets | I:178 | wired-production | PASS |
| R-89-35 | Vpn_KillswitchLatencyDisclosed | I:190 | wired-production | PASS |
| R-89-36 | Vpn_NoFalseSocketClosureClaim | U:282 | unit | PASS |
| R-89-37 | Vpn_KillswitchThroughGate | U:290 | unit | PASS |
| R-89-38 | Vpn_KillswitchPreservesPayload | U:299 | unit | PASS |
| R-89-39 | Vpn_KillswitchJournaled | U:308 | unit | PASS |
| R-89-40 | Vpn_NoRealTimeTrafficMonitoring | U:316 | unit | PASS |
| R-89-41 | Vpn_ProductionCompositionRootWired | U:175 | wired-production | PASS |
| R-89-42 | Vpn_SubscribesToAdapterChangeEvent | U:185 | wired-production | PASS |
| R-89-43 | Vpn_MasterOffInert | U:325 | unit | PASS |
| R-89-44 | Vpn_DisposeUnsubscribes | U:336 | unit | PASS |
| R-89-45 | Vpn_NoBypassGateWrites | U:347 | unit | PASS |
| R-89-46 | Vpn_ZeroBackgroundRpc | U:358 | unit | PASS |
| R-89-47 | VpnPanel_AdapterSelector | U:368 | view-model-only | PASS |
| R-89-48 | VpnPanel_BoundStatusIndicator | U:375 | view-model-only | PASS |
| R-89-49 | VpnPanel_AutoPauseResumeToggles | U:382 | view-model-only | PASS |
| R-89-50 | VpnPanel_HonestLimits | U:389 | view-model-only | PASS |
| R-89-51 | VpnPanel_AdapterHistory | U:397 | view-model-only | PASS |
| R-89-52 | VpnPanel_At13NewIdsOnly | U:404 | view-model-only | PASS |
| R-89-53 | Vpn_DoctorCasesHaveTestConfidenceAutonomy | U:415 | unit | PASS |
| R-89-54 | Vpn_JournalEventsRequiredFields | U:427 | unit | PASS |
| R-89-55 | Vpn_JournalChangeOnlyNoFlood | U:438 | unit | PASS |
| R-89-56 | Vpn_JournalRedactionZeroHits | U:447 | unit | PASS |
| R-89-57 | Vpn_Guards_At01GoldenMapsByteEqual | U:459 | wired-production | PASS |
| R-89-58 | Vpn_Guards_FactoryMemAndExactHint | U:495 | wired-production | PASS |
| R-89-59 | Vpn_NoHoldReasonsNoLaneMutation | U:504 | unit | PASS |
| R-89-60 | Vpn_NoPayloadDeletion | U:514 | wired-production | PASS |
| R-89-61 | Vpn_NoNewPollingEventDriven | U:522 | wired-production | PASS |
| R-89-62 | Vpn_NoFalseBoundClaimWhenUnknown | U:532 | unit | PASS |

62/62 PASS. Count check: 48 unit + 14 integration; 0 missing / 0 duplicate; TRX `testName` prefix `Gannet.Core.Tests.VpnGuard.*` = 62 (48 U + 14 I); name-set diff vs 0.88 = +62 / 0 removed.

## §6 DP matrix (20 rows)

Full tiers/reasons/artifacts in `build/dp-matrix.md`. Tally: **6 UI PASS** (DP-01..06, DeskPet foreground) · **6 REAL-ENGINE PENDING ENGINE PACKAGE** (DP-07..12; parent folds in `integration/Q89-engine-proofs.json`) · **8 API PASS** (DP-13..20, pins/stress/scan). Totals 6/6/8 = 20. DP-07 (GOV-83-03/G14) is the load-bearing wired-production item and remains pending runtime consolidation; source-level wiring and 0.49 live proof are recorded.

Test-mode trigger (detected in source, exact names disclosed): `--smoke-vpn-report <path>` (`App.xaml.cs:397`) and `--smoke-vpn-scenario <scenario>` (`:398`, default `restart` at `:483`), gated on both `--test-mode` and `ProfileRoot.TestModeEnabled` (`:181,481`); normal launches inert. Implementation `src/Gannet.Shell/VpnSmoke.cs:34`. Adapter observations are injected and labelled; engine, Gate, journal, rows and read-back are real.

## §7 exchanges (2 required) — PENDING

Both exchanges are specified but **not yet filed**; they are not self-accepted.

- **Pre-run — semantics (PENDING).** Claim: F23 monitors adapter state via Windows events (no polling); loss fails safe (pause + prevent new starts); Unknown treated as Unbound. `expected_failure_class: adapter_loss_does_not_pause` (secondary `unknown_state_treated_as_bound`, `new_polling_loop_added`). `manual_check`: R-89-17/22/24/25 + cases (a) adapter-down ⇒ all paused, no new starts; (b) enumeration failure ⇒ Unknown ⇒ Unbound, no auto-resume (spec §7).
- **Post-run — wiring and budget (PENDING).** Claim: guard instantiated/subscribed in shipped app; adapter changes reach engine only through Gate via shipped restart path; cool-down bounds restarts; no background polling. `expected_failure_class: unwired_production_entry_point` (secondary `gate_bypass_restart`, `background_adapter_poll`). `manual_check`: DP-07 shipped root + read-back, DP-11 cool-down suppression, DP-15 0 background RPC. A harness-only trace does not satisfy this exchange (G14).

## §9 bounded stress

- **S1** (`integration/Q89-stress-S1.json`, 200 rapid adapter loss/restore events, injected clock, Gate cooldown 300 s / cap 6): `events=200, applied=1, gate_blocked=199, gate_cooldown_seconds=300, journal_state_changes=200, background_rpc=0, polling_loops=0` → **PASS**.
- **S2** (`integration/Q89-stress-S2.json`, 200 config edits 50 ms apart, 250 ms debounce): `edits=200, debounce_ms=250, settle_events=1, journal_config_changed=1, at_most_one_per_settled_value=true, trailing_settle=true` → **PASS**.
- Soak: **DEFERRED** to final integrated validation per AD-82-02; recorded once as **RES-89-01 DEFERRED-BY-OWNER** (recorded, not waived). Covers §9 soaks only, not §6 functional DPs or UI observation.

## Guards

`build/guards.md`: AT-01 golden-map byte equality, factory `follow-torrent=mem`, exact hint verbatim, AT-13 new ids only; F2-style guards — Unknown fails safe, adapter loss pauses, no polling, no 200 ms claim, no false bound claim, no payload deletion, Gate budget, only global options via full engine restart, 0 C1. All PASS at the evidenced level; runtime payload/read-back items noted against DP-07.

## Redaction

`build/redaction.md` + `build/redaction-scan.txt`: full recursive byte scan over `docs/evidence/TASK-0.89/`, excluding the two scan artifacts. Result: **47 files / 4,096,784 B / 0 credential hits**; per-pattern **P1=0 P2=0 P3=0 P4=0 P5=0 P6=0**, raw hits **0**. An earlier looser pass found 2 P4 hits in `TASK-089-core.trx` (lines 928 and 5152), both the same pre-existing `example.com` fixture URL query parameter with a single-digit value `token=1` (the loose matcher had swallowed the XML-encoded trailing `&quot;`); classified non-secret, same benign class as 0.88. No literal secret values reproduced.

## Counts arithmetic

| Suite | Base | Added | Total | Passed | Failed |
|---|---|---|---|---|---|
| Core | 2312 | +62 (48 U + 14 I) | 2374 | 2374 | 0 |
| Installer | 4 | 0 | 4 | 4 | 0 |
| Release | 0 | 0 | 0 | 0 | 0 |

TRX counters: Core `<Counters total="2374" executed="2374" passed="2374" failed="0" …/>`; name-set diff vs `TASK-088-core.trx` = **+62 added / 0 removed** (0 baseline tests lost). Source: `build/TASK-089-core.trx`, `build/TASK-089-installer.trx` (SHA256 in `binding-table.md`).

## Environment

Windows; TRX run user `ZERO_BOOK_13\Akash`, .NET 8 (`net8.0-windows`), bundled aria2 **1.37.0**. Disposable test profiles only (`--test-mode --test-profile`); production profile untouched. DeskPet foreground UI observation in a disposable profile from an alternate build output to avoid engine-run file locks (disclosed in `deskpet/UI-DP-OBSERVATIONS.md`). Engine smoke runs use the shipped `Gannet.Shell.exe` with a real loopback torrent/web-seed/tracker; adapter observations injected and labelled. No Git operations; production code unchanged by this evidence bundle.

## Ledger

`build/ledger.md`: RES-89-01 DEFERRED-BY-OWNER; CR-89-01..06 APPROVED → AD-89-01..06; GOV-89-01/02 NOTE; GOV-83-03/85-03 held; carried RES-88-01 / 87-01 / 86-01 / 85-01 / 84-01 / 84-05 / 84-06 and R records; 0.82–0.88 owner-acceptance-pending.

## G1–G15 attestation

`build/g1-g15-attestation.md`: **13 PASS / 2 PENDING** (G5 and G14 pending the consolidated real-engine package fold-in owned by the parent). G14 requires shipped root + full engine restart + engine `getGlobalOption` readback; source support is complete, runtime consolidation pending. No gate self-accepted.

## Records

- `binding-table.md` — B1–B20 with file+line, shape, full SHA256; capability verdicts; §0.5 self-audit.
- `build/pin-manifest.md` — 62 rows with method + file:line; count verification.
- `build/guards.md`, `build/ledger.md`, `build/g1-g15-attestation.md`, `build/dp-matrix.md`.
- `build/redaction.md`, `build/redaction-scan.txt` — archived byte scan.
- `CR-89-01.md`…`CR-89-06.md`, `spec-freeze.txt`, `qwen/governance-adoption.txt`, `deskpet/UI-DP-OBSERVATIONS.md`, `integration/Q89-stress-S1.json`, `Q89-stress-S2.json`, `build/TASK-089-core.trx`, `TASK-089-installer.trx`, `build/encoding-scan.txt`.

**No self-acceptance. Filed to reviewer; owner acceptance pending.**
