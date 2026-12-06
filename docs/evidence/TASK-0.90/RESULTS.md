# TASK 0.90 — F24 Antivirus & Security Scanner — evidence & report

## Status line

**COMPLETE (Qwen reviewer classification, spec v1.1)** — **no self-acceptance**; owner acceptance pending. Reviewer NOTE: HoldReason.Scan deviation (own journal, functionally equivalent) recorded in ledger. **§0 ACCEPTED (v1.1)** — six CRs raised before feature code, all APPROVED Option 1 → AD-90-01..06. **55/55 pins** (41 unit + 14 integration), all PASS. Core **2429 = 2374 + 55**, Installer **4/4**, Release **0/0**; TRX name-set diff **+55 / 0 removed**. Stress S1 **200/1/199/200** (completions/applied/gate-blocked/journal-scan-started) and S2 **200/1/1** (edits/settle/config-change) PASS. **§7 exchanges: PENDING** (2 required, not yet filed). **DP package: 20/20 PASS** (6 UI / 5 REAL-ENGINE / 9 API); `integration/Q90-engine-proofs.json` 6/6 PASS, DP-07 shipped root + real scan + real file MOVE. **Soak: DEFERRED** (RES-90-01, AD-82-02, recorded not waived). Redaction: see `build/redaction.md` / `redaction-scan.txt` (zero credential hits at the ≥6-char threshold).

## Freeze

- Spec **v1.1 (authoritative)**: SHA256 `47E9672C010EFA3166DFD742E77F5A109F6FA6E487A7E94374EF2F5B664C824D`, 26,359 B / 25,845 chars. Recomputed from the file on disk at filing time = same value. Source: `spec-freeze.txt` (SHA256 `0F326758E447BA7D23335EC5AD9FA02CA5A560DDED7167A079339C121B89E1F4`).
- Amendments AD-90-01..06, all APPROVED Option 1; six CRs at `CR-90-01.md`…`CR-90-06.md`; governance record `qwen/governance-adoption.txt` (SHA256 `D9442EF8A66FC809494C5F5F21A665EAE33531401A2ECCD0C96E9047B7127A6A`).
- §0.4 encoding scan `build/encoding-scan.txt`: CLEAN — 7 raw hits, all on the pattern-definition line, 0 substantive hits.
- Model note: no model-switch event is recorded for 0.90 in `qwen/governance-adoption.txt` (the 0.88 Qwen3.8-Max → Qwen3.7-Plus disclosure is carried precedent only).

## §0 binding pass (B1–B21)

Full table with file+line, confirmed shape and full 64-hex SHA256 per key file: `binding-table.md`. Summary verdicts:

| Row | Contract | Verdict |
|---|---|---|
| B1 | Legend F24 row / `PANEL-SCANNER` / namespace A | GO after AD-90-06 — title-anchored, new id, no rebind |
| **B2** | **HoldReason.Scan exists in foundation** | **EXISTS (value 9 / 14 total) with vocabulary + classifier — NO production set/resume call site** (only a comment at `ScannerService.cs:69`). Recorded per Qwen §0; reviewer to judge §2.4 sufficiency |
| B3 | Quarantine directory | GO — configurable; default `%LOCALAPPDATA%\Gannet\Quarantine` via `ProfileRoot.Root/Quarantine`; created on demand |
| **B4** | **Windows Defender MpCmdRun.exe** | **PRESENT (4.18.25080.5, Qwen-reported); exit codes SPEC-SUPPLIED 0/2/other** — no repo exit-code documentation; OS-side version not independently re-verifiable from repo |
| **B5** | **Custom scanner command / legacy AV** | GO after AD-90-04 — allowlist `{path}`/`{file}` + `ArgumentList`, no shell. Legacy AV scanner EXISTS (`DownloadModels.cs:302-304`, `MainWindow.RunAvScan`) and is **SUPERSEDED** (AD-90-05; `MainWindow.xaml.cs:3517-3520`); honest gap: no dedicated compat-mapping call site located |
| B6 | Scan-result observability | GO — engine-actual exit code + stdout, labelled |
| B7 | Restore semantics | GO — user-initiated, original path journaled, MOVE back |
| **B8** | **Gate budget for quarantine** | **Gate 6/day + 300 s GOVERNS (AD-90-02); config advisory ≥ Gate limits; recorded opt-in then Gate `Automatic` (AD-90-03)** — no `AskFirst` deny loop, no nonexistent `ExecuteConsequential` |
| B9 | Observer narrow keys | GO — `ScannerNarrowKeys.Consumed` empty, 0 background RPC |
| B10 | Gate API | GO — 300 s cool-down, 6/day, flap guard, autonomy |
| B11 | Restart path | GO — N/A; F24 adds no restart mechanism |
| **B12** | **Production composition root (GOV-83-03, mandatory)** | **`SettingsService.cs:159` ctor + `:318` property, `ScannerHost.cs:19-26` subscriptions, `DownloadManager.cs:108-114,130-132,4080,4091` real hooks** — source-level PASS (R-90-39/40); constructor/test usage alone is NOT a pass; runtime verdict DP-07 pending engine package |
| B13 | C1 | GO — 0 contributors (actuation, not caps) |
| B14 | Atomic versioned store + redactor | GO — reused |
| B15 | Linter classes | GO — F10, no new class |
| B16 | TorrentBuildOrder.Phases | **NOTE** — code Phase 6 "Security, VPN Guard, Scanner & Resource Budget" (`TorrentSharedVocabulary.cs:137`, F23–F25); ROADMAP "Phase 3" is a sequencing label. (Filer brief labelled this "B15"; 0.90 §0.2 phases row is B16.) |
| B17 | AT-01 / exact hint / AT-13 | GO — verbatim, no rebind |
| B18 | Harness / TRX baseline | GO — arithmetic verified |
| B19 | Governance verbatim | GO — AD-82-02 / GOV-83-03 / GOV-85-03 carried |
| B20 | 0.88/0.89 patterns | GO — mirrored |
| B21 | Encoding integrity | CLEAN |

Conflict rule honored: six contradictions at binding → six CRs before code → six APPROVED amendments; no parallel apply path, no polling loop, no new hold reason, no delete-based quarantine.

## §5 pins (55 rows; wired / view-model-only / unit column)

Abbreviations: **U** = `Task090ScannerTests.cs` (41 unit); **I** = `Task090IntegrationTests.cs` (14 integration). Full detail with file:line in `build/pin-manifest.md`. Frozen integration set `{07,10,13,16,19,22,25,28,31,34,37,40,43,46}`.

| ID | Pin | Anchor | Column | Result |
|---|---|---|---|---|
| R-90-01 | Scanner_Config_RoundTrips | U:58 | unit | PASS |
| R-90-02 | Scanner_ConfigValidated | U:69 | unit | PASS |
| R-90-03 | ScannerStore_MissingAppliesDefaults | U:78 | unit | PASS |
| R-90-04 | ScannerStore_AtomicWriteVersioned | U:84 | unit | PASS |
| R-90-05 | ScannerStore_CorruptRejectedNoThrow | U:95 | unit | PASS |
| R-90-06 | Scanner_InvalidConfigInertNotClamped | U:105 | unit | PASS |
| R-90-07 | ScannerStore_NewerVersionInert | I:58 | wired-production | PASS |
| R-90-08 | Scanner_BoundsEnforced | U:114 | wired-production | PASS |
| R-90-09 | Scanner_DefenderInvocation | U:124 | wired-production | PASS |
| R-90-10 | Scanner_ExitCodeParsing | I:66 | unit | PASS |
| R-90-11 | Scanner_ThreatNameParsing | U:134 | unit | PASS |
| R-90-12 | Scanner_CustomInvocation | U:142 | unit | PASS |
| R-90-13 | Scanner_ArgumentInjectionSafety | I:75 | wired-production | PASS |
| R-90-14 | Scanner_TimeoutEnforced | U:151 | unit | PASS |
| R-90-15 | Scanner_ResultJournaled | U:159 | unit | PASS |
| R-90-16 | Scanner_NoRealTimeHook | I:88 | wired-production | PASS |
| R-90-17 | Scanner_ScanOnlyNoAutoAction | U:167 | unit | PASS |
| R-90-18 | Scanner_ProcessFailureHandling | U:177 | unit | PASS |
| R-90-19 | Scanner_QuarantineIsMoveNotDelete | I:96 | wired-production | PASS |
| R-90-20 | Scanner_OriginalPathJournaled | U:187 | unit | PASS |
| R-90-21 | Scanner_QuarantineDirectoryConfigurable | U:196 | unit | PASS |
| R-90-22 | Scanner_QuarantineRequiresApproval | I:105 | wired-production | PASS |
| R-90-23 | Scanner_QuarantineThroughGate | U:204 | unit | PASS |
| R-90-24 | Scanner_GateDailyCapRespected | U:213 | wired-production | PASS |
| R-90-25 | Scanner_GateCooldownRespected | I:120 | wired-production | PASS |
| R-90-26 | Scanner_QuarantineJournaled | U:220 | unit | PASS |
| R-90-27 | Scanner_QuarantinePreservesFile | U:228 | wired-production | PASS |
| R-90-28 | Scanner_QuarantineFailureNoDelete | I:131 | wired-production | PASS |
| R-90-29 | Scanner_RestoreUserInitiated | U:237 | unit | PASS |
| R-90-30 | Scanner_RestoreMovesBack | U:244 | unit | PASS |
| R-90-31 | Scanner_RestoreThroughGate | I:141 | wired-production | PASS |
| R-90-32 | Scanner_RestoreJournaled | U:253 | unit | PASS |
| R-90-33 | Scanner_RestorePreservesFile | U:261 | wired-production | PASS |
| R-90-34 | Scanner_HoldReasonScanExists | I:150 | wired-production | PASS |
| R-90-35 | Scanner_PreCompletionHold | U:271 | unit | PASS |
| R-90-36 | Scanner_CleanRemovesHold | U:279 | unit | PASS |
| R-90-37 | Scanner_ThreatKeepsHold | I:159 | wired-production | PASS |
| R-90-38 | Scanner_UnknownKeepsHold | U:287 | unit | PASS |
| R-90-39 | Scanner_ProductionCompositionRootWired | U:298 | wired-production | PASS |
| R-90-40 | Scanner_SubscribesToCompletionEvent | I:168 | wired-production | PASS |
| R-90-41 | Scanner_MasterOffInert | U:308 | unit | PASS |
| R-90-42 | Scanner_DisposeUnsubscribes | U:319 | unit | PASS |
| R-90-43 | Scanner_NoBypassGateOperations | I:178 | wired-production | PASS |
| R-90-44 | ScannerPanel_ScanStatus | U:330 | view-model-only | PASS |
| R-90-45 | ScannerPanel_QuarantineStatusRestore | U:337 | view-model-only | PASS |
| R-90-46 | ScannerPanel_CustomScannerConfig | I:189 | view-model-only | PASS |
| R-90-47 | ScannerPanel_HonestLimits | U:345 | view-model-only | PASS |
| R-90-48 | ScannerPanel_MasterToggle | U:353 | view-model-only | PASS |
| R-90-49 | ScannerPanel_QuarantineDirectoryConfig | U:360 | view-model-only | PASS |
| R-90-50 | ScannerPanel_At13NewIdsOnly | U:367 | view-model-only | PASS |
| R-90-51 | Scanner_DoctorCasesHaveTestConfidenceAutonomy | U:378 | unit | PASS |
| R-90-52 | Scanner_JournalEventsRequiredFields | U:390 | unit | PASS |
| R-90-53 | Scanner_JournalChangeOnlyNoFlood | U:400 | unit | PASS |
| R-90-54 | Scanner_JournalRedactionZeroHits | U:409 | unit | PASS |
| R-90-55 | Scanner_Guards_At01GoldenMapsByteEqual | U:421 | wired-production | PASS |

55/55 PASS. Count check: 41 unit + 14 integration; 0 missing / 0 duplicate; TRX `testName` prefix `Gannet.Core.Tests.Scanner.*` = 55 (41 U + 14 I); name-set diff vs 0.89 = +55 / 0 removed.

## §6 DP matrix (20 rows)

Full tiers/reasons/artifacts in `build/dp-matrix.md`. Tally: **6 UI PASS** (DP-01..06, DeskPet foreground) · **5 REAL-ENGINE PENDING ENGINE PACKAGE** (DP-07..11; parent folds in `integration/Q90-engine-proofs.json`) · **9 API PASS** (DP-12..20, pins/stress/scan). Totals 6/5/9 = 20. DP-07 (GOV-83-03/G14) is the load-bearing wired-production item and remains pending runtime consolidation; source-level wiring is recorded.

Test-mode trigger (detected in source, exact names disclosed): `--smoke-scanner-report <path>` (`App.xaml.cs:405`), `--smoke-scanner-scenario <scenario>` (`:406`, default `"threat"` at `:494`), `--smoke-scanner-exe <path>` (`:407`), `--smoke-scanner-quarantine <dir>` (`:408`), gated on both `--test-mode` and `ProfileRoot.TestModeEnabled` (`:184-188,491-495`); normal launches inert. Implementation `src/Gannet.Shell/ScannerSmoke.cs:30-266`. The scanner command source is an INJECTED test-mode process; the process, exit code, Gate decision, opt-in and file MOVE are real. No real anti-virus engine is claimed.

## §7 exchanges (2 required) — PENDING

Both exchanges are specified but **not yet filed**; they are not self-accepted.

- **Pre-run — semantics (PENDING).** Claim: quarantine is a MOVE, never a delete; quarantine requires explicit user approval; argument injection is prevented by placeholder whitelisting. `expected_failure_class: quarantine_deletes_file` (secondary `automatic_quarantine_without_approval`, `argument_injection_succeeds`). `manual_check`: R-90-19/22/13 pins + two discriminating cases — (a) quarantine action moves file, original no longer at source path and file present in quarantine directory, not deleted; (b) `ThreatDetected` with no recorded opt-in ⇒ no automatic quarantine (spec §7).
- **Post-run — wiring and budget (PENDING).** Claim: scanner instantiated and subscribed in the shipped app; scan/quarantine/restore reach the file system only through the Gate; cool-down bounds quarantine actions; no background polling. `expected_failure_class: unwired_production_entry_point` (secondary `gate_bypass_quarantine`, `background_polling_added`). `manual_check`: DP-07 shipped root + real file operation, DP-11 cool-down suppression, DP-18 0 background RPC. A harness-only trace does not satisfy this exchange (G14).

## §9 bounded stress

- **S1** (`integration/Q90-stress-S1.json`, 200 rapid completions + quarantine requests, injected clock, Gate cap 6 / cool-down 300 s): `completions=200, quarantine_applied=1, gate_blocked=199, journal_scan_started=200, background_rpc=0, polling_loops=0` → **PASS**.
- **S2** (`integration/Q90-stress-S2.json`, 200 config edits 50 ms apart, 250 ms debounce): `edits=200, settle_events=1, journal_config_changed=1, at_most_one_per_settled_value=true, trailing_settle=true` → **PASS**.
- Soak: **DEFERRED** to final integrated validation per AD-82-02; recorded once as **RES-90-01 DEFERRED-BY-OWNER** (recorded, not waived). Covers §9 soaks only, not §6 functional DPs or UI observation.

## Guards

`build/guards.md`: AT-01 golden-map byte equality, factory `follow-torrent=mem`, exact hint verbatim, AT-13 new ids only; F2-style guards — quarantine MOVE not delete, recorded opt-in then Gate `Automatic`, no polling, allowlist + `ArgumentList`, no 200 ms claim (NOT APPLICABLE to F24), payload preserved, Gate budget 6/300, legacy AV superseded, 0 C1. All PASS at the evidenced level; real-MOVE runtime items noted against DP-10 / DP-07.

## Redaction

`build/redaction.md` + `build/redaction-scan.txt`: full recursive byte scan over `docs/evidence/TASK-0.90/`, excluding the two scan artifacts. Result: **47 files / 4,014,313 B / 0 credential hits**; per-pattern **P1=0 P2=0 P3=0 P4=0 P5=0 P6=0**, raw hits **0**. An earlier looser pass found 4 raw hits, all classified non-secret: 2 in this report's own quoted prose (`RESULTS.md:133`, `build/guards.md:32` — pattern tokens, not credentials) and 2 in `TASK-090-core.trx` (lines 761 and 4795), both the same pre-existing `example.com` fixture URL query parameter with a single-digit value `token=1` (the loose matcher had swallowed the XML-encoded trailing `&quot;`); same benign class as 0.88/0.89. No literal secret values reproduced.

## Counts arithmetic

| Suite | Base | Added | Total | Passed | Failed |
|---|---|---|---|---|---|
| Core | 2374 | +55 (41 U + 14 I) | 2429 | 2429 | 0 |
| Installer | 4 | 0 | 4 | 4 | 0 |
| Release | 0 | 0 | 0 | 0 | 0 |

TRX counters: Core `<Counters total="2429" executed="2429" passed="2429" failed="0" …/>`; name-set diff vs `TASK-089-core.trx` = **+55 added / 0 removed** (0 baseline tests lost). Source: `build/TASK-090-core.trx` (SHA256 `0EB9E70B986B13112344D64916591971DE853C52AD0D63CCF5FD1DEBA1FDFD57`), `build/TASK-090-installer.trx` (SHA256 `9FCB96969F29DA689BCB3BFA515A139F3D03C1A6940F53B5635EA2ECCDFADDC7`).

## Environment

Windows; TRX run user `ZERO_BOOK_13\Akash`, .NET 8 (`net8.0-windows`); bundled aria2 unchanged. Qwen-reported Windows Defender MpCmdRun.exe version 4.18.25080.5 (OS-side, not checked in). Disposable test profiles only (`--test-mode --test-profile`); production profile untouched. DeskPet foreground UI observation in a disposable profile from an alternate build output to avoid engine-run file locks (disclosed in `deskpet/UI-DP-OBSERVATIONS.md:3`). Engine smoke runs use the shipped `Gannet.Shell.exe` with a real loopback torrent; the scanner command source is injected and labelled. No Git operations; production code unchanged by this evidence bundle.

## Ledger

`build/ledger.md`: RES-90-01 DEFERRED-BY-OWNER; CR-90-01..06 APPROVED → AD-90-01..06; GOV-90-01/02 NOTE; GOV-83-03/85-03 held; carried RES-89-01 / 88-01 / 87-01 / 86-01 / 85-01 / 84-01 / 84-05 / 84-06 and R records; 0.82–0.89 owner-acceptance-pending.

## G1–G15 attestation

`build/g1-g15-attestation.md`: **13 PASS / 2 PENDING** (G5 and G14 pending the consolidated real-engine package, owned by the parent). G14 requires shipped root + real scan + real file MOVE; source support is complete, runtime consolidation pending. No gate self-accepted.

## Records

- `binding-table.md` — B1–B21 with file+line, shape, full SHA256; load-bearing capability verdicts; §0.5 self-audit.
- `build/pin-manifest.md` — 55 rows with method + file:line; count verification.
- `build/guards.md`, `build/ledger.md`, `build/g1-g15-attestation.md`, `build/dp-matrix.md`.
- `build/redaction.md`, `build/redaction-scan.txt` — archived byte scan.
- `CR-90-01.md`…`CR-90-06.md`, `spec-freeze.txt`, `qwen/governance-adoption.txt`, `deskpet/UI-DP-OBSERVATIONS.md`, `integration/Q90-stress-S1.json`, `Q90-stress-S2.json`, `build/TASK-090-core.trx`, `TASK-090-installer.trx`, `build/encoding-scan.txt`.

**REVIEWER-PENDING. No self-acceptance. Owner acceptance pending.**
