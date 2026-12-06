TASK 0.90 — F24 Antivirus & Security Scanner (Foundation Slice)
Spec ID: TASK-0.90-SPEC · Version: 1.1 (re-frozen after §0 CR adjudication) · Author: Qwen · Date: 2026-11-22
Amendments AD-90-01..06 (all APPROVED by Qwen, 2026-11-22): §6 split 6 UI / 5 REAL-ENGINE / 9 API; Gate governs quarantine budget (config advisory ≥ Gate limits); recorded opt-in then Gate Automatic; allowlist tokens + ArgumentList no shell; legacy AV scanner superseded with compat mapping; legend F24 + PANEL-SCANNER. Governance record: docs/evidence/TASK-0.90/qwen/governance-adoption.txt.
Feature anchor: F24 = Antivirus & Security Scanner, namespace A per docs/engineering/FEATURE-ID-LEGEND.md. Anchor by title. Allocate PANEL-SCANNER.
Depends on: 0.89 F23 (Gate-routed restart path), 0.88 F2 (restart path), 0.70–0.77 Observer/Journal/Gate/Doctor, HoldReason.Scan from foundation.
Platform scope: Windows only (upstream R5). macOS/Linux out of scope for v1.
Soak posture: DEFERRED to final integrated validation per AD-82-02. Recorded once as RES-90-01 DEFERRED-BY-OWNER. See §9.
§0 — Freeze, binding, governance (MANDATORY FIRST STEP)
§0.1 Freeze
Record in docs/evidence/TASK-0.90/spec-freeze.txt: full 64-hex SHA256, char count, byte count. §5 IDs frozen. Deviations require CR-90-xx raised before code, adjudicated, appended as a dated amendment. Reduce scope by CR, never defer evidence for claimed scope.
§0.2 Binding pass (deliverable §0 of RESULTS.md)
B1 FEATURE-ID-LEGEND.md F24 row, namespace A — Title anchoring; allocate PANEL-SCANNER
B2 HoldReason.Scan — exists in foundation (0.70-0.77), covers pre-completion file holding — If absent or insufficient, raise CR-90-01
B3 Quarantine directory — configurable path, default %LOCALAPPDATA%\Gannet\Quarantine, must exist or be created — Determines quarantine mechanism
B4 Windows Defender MpCmdRun.exe — availability, path, exit code semantics (0 = clean, 2 = threats found, other = error) — Verify on target Windows version
B5 Custom scanner command — user-configurable, placeholders {path}, {file}, validation against shell metacharacters — Argument injection safety
B6 Scan result observability — exit code + stdout/stderr parsing for threat names — Determines what is actionable
B7 Restore semantics — user-initiated only, original path journaled, restore moves file back — Determines restore mechanism
B8 Gate budget for quarantine — step-up action requiring explicit approval, daily cap, cool-down — Determines Gate routing
B9 Observer narrow keys — confirm F24 adds no new polling loop, no background bitfield/getPeers — 0.85-0.89 discipline
B10 Gate API: Evaluate, cool-down 300 s, daily cap 6, flap guard, autonomy — Applies to quarantine actions
B11 Restart path — reuse 0.87/0.88/0.89's RestartTorrentRowAsync or RestartTorrentEngineAsync — No new restart mechanism
B12 PRODUCTION COMPOSITION ROOT for F24 (GOV-83-03, mandatory) — Where the scanner is instantiated and subscribed in the shipped app; what triggers scans; where quarantine requests go. Constructor + test usage is not a pass
B13 C1 — confirm F24 registers no contributor (actuation, not caps) — F24 scans/quarantines, does not set global caps
B14 Atomic versioned store + JournalRedactor — Reuse
B15 Linter classes — F10 (LinterDomain/LinterRegistry/LinterRules), not F7/F9 — Reuse; new class ⇒ CR
B16 TorrentBuildOrder.Phases — F24 placement + deps — NOTE if absent
B17 AT-01 golden-map + exact-hint; AT-13 automation-id — Verbatim
B18 Test harness; TRX baseline 2374 Core + 4 Installer — Post-0.89
B19 AD-82-02, GOV-83-03, GOV-85-03 verbatim — Soak deferral; wiring mandate; self-audit
B20 0.88/0.89 patterns (restart path, actuation-not-caps, narrow-key discipline, step-up approval) — Mirror; do not re-invent
B21 Encoding integrity of the saved spec — §0.4
Conflict rule: any contradiction ⇒ STOP, raise CR-90-xx, await adjudication. Do not invent a parallel apply path, a new polling loop, a new hold reason, or a delete-based quarantine.
§0.3 Governance
GOV-90-01 author = classifier. GOV-90-02 selection without repo access; conditional on B2/B4/B5/B12. GOV-83-03 (carried, mandatory) — B12 + wired-production DP DP-07. GOV-85-03 (carried, standing) — pre-post self-audit, §0.5.
§0.4 Encoding integrity (pre-freeze)
Scan for mojibake/tool artifacts (ΓÇö, ┬º, â€, \u00, \x1a, <system-reminder>, [Tool result]). Zero hits outside the fenced pattern definition. Archive output.
§0.5 Self-audit (GOV-85-03, standing)
§5: rows recounted = 55; declared = 55 (41 unit + 14 integration). Integration set enumerated in §5 header. Reconciled ✓.
§6: rows recounted = 20; declared = **20 (6 UI + 5 REAL-ENGINE + 9 API)** per AD-90-01. Enumerated DP01–06 UI (6), DP07–11 REAL-ENGINE (5), DP12–20 API (9). Reconciled ✓.
Retained-unmapped: none anticipated; any at classification must be listed and reconciled.
§1 — Scope
§1.1 Ships-first-as slice
An on-demand antivirus scanner that holds completed downloads, scans them with Windows Defender or a user-configured third-party AV, and quarantines (moves) detected threats to a configurable directory with restore-on-request semantics. Quarantine is a step-up action requiring explicit user approval.
F24 registers no C1 contributor. It is actuation: scan + quarantine (move, not delete) + restore, all Gate-routed. It takes no payload-deleting action.
§1.2 In scope
ScannerConfig: scan-on-completion toggle, Defender/custom scanner selection, custom command template, quarantine directory, auto-quarantine policy.
Scan execution: MpCmdRun.exe -Scan -ScanType 3 -File "<path>" or custom command; exit code + output parsing; timeout handling.
Quarantine: move detected-threat files to quarantine directory, original path journaled, restore user-initiated only.
HoldReason.Scan integration: pre-completion hold, post-scan resume or quarantine.
Argument injection safety: whitelist placeholders, reject shell metacharacters.
Production composition root (B12 / DP-07). Legacy AV scanner supersession with compat field mapping (AD-90-05, §2.9).
UI: scan status, quarantine status, restore affordance, custom scanner config, honest-limits text.
Doctor cases, journal, redaction, guards.
Evidence: 55 pins, 20 DPs, 2 §7 exchanges, bounded stress, TRX arithmetic.
§1.3 Non-goals
N1 Real-time engine hook / on-access scanning — Out of scope; F24 is post-completion on-demand.
N2 Automatic quarantine without user approval — Quarantine is a step-up action; requires explicit opt-in.
N3 File deletion — Quarantine is MOVE, never delete. G1 invariant.
N4 Background bitfield/getPeers polling — Narrow-key discipline (0.85 B6).
N5 C1 cap contribution — F24 is scan/quarantine actuation, not caps (B13).
N6 New TorrentHoldReason beyond Scan — Foundation provides Scan; need another ⇒ CR.
N7 Changes to AT-01 maps, factory follow-torrent=mem, exact hint — Standing invariants.
§1.4 Measurement discipline
Scan results are engine-actual (exit code + output), labelled as such. Quarantine status is Gannet state, labelled. A scan result that is Unknown (timeout, error) is never rendered as clean or infected. File paths in journal are redacted for privacy.
§2 — Model and semantics
§2.1 Configuration
ScannerConfig {
  Version:int
  MasterEnabled:bool              // default true
  ScanOnCompletion:bool           // default true
  ScannerType:enum                // default Defender (Defender | Custom)
  CustomCommandTemplate:string    // e.g. "C:\AV\scan.exe {path}"
  QuarantineDirectory:string      // default %LOCALAPPDATA%\Gannet\Quarantine
  AutoQuarantine:bool             // default false (step-up: user must approve)
  ScanTimeoutMs:int               // default 300000 (5 min)
  MaxQuarantinePerDay:int         // default 10 — ADVISORY only, must be >= Gate cap (6)
  QuarantineCooldownMs:int        // default 60000 — ADVISORY only, must be >= Gate cooldown (300000)
}
Validation (AD-90-02): paths well-formed; timeout > 0; MaxQuarantinePerDay ≥ 1 AND ≥ Gate daily cap (6); QuarantineCooldownMs ≥ Gate cooldown (300 s). The Gate governs; config values are advisory hints that can only be ≥ the Gate limits (min-of-constraints). Values below the Gate limits are REJECTED (inert + Doctor), never silently clamped. Invalid config ⇒ inert + Doctor + journal.
§2.2 Scan execution
Windows Defender: MpCmdRun.exe -Scan -ScanType 3 -File "<path>" (B4). Exit codes: 0 = clean, 2 = threats found, other = error. Parse stdout for threat names.
Custom scanner: user-provided command template with placeholders {path} (full path) and {file} (filename only). Validate against shell metacharacters (B5).
Timeout: if scan exceeds ScanTimeoutMs, kill process, journal scan.timeout, treat as Unknown (not clean, not infected).
Result: Clean | ThreatDetected | Unknown | Error.
§2.3 Quarantine (MOVE, not delete — load-bearing)
Trigger: scan result = ThreatDetected AND AutoQuarantine = true OR user explicitly requests quarantine via UI.
Action: move file from original path to {QuarantineDirectory}\{timestamp}_{filename}.
Journal: record original path, quarantine path, timestamp, threat name (redacted in UI).
Restore: user-initiated only. Move file back to original path. Journal restore action.
Safety: quarantine directory must exist or be created; if move fails, journal error, do not delete.
§2.4 HoldReason.Scan integration
Pre-completion: when download completes, set HoldReason.Scan to prevent immediate use.
Post-scan: if Clean ⇒ remove hold, resume. If ThreatDetected ⇒ keep hold, offer quarantine. If Unknown/Error ⇒ keep hold, surface Doctor case.
§2.5 Argument injection safety (AD-90-04, load-bearing)
Allowlist tokens: `{path}` (full path) and `{file}` (filename) only. Backslash (`\`) is permitted as a Windows path separator and braces are permitted as the two named placeholders — the v1.0 reject list invalidated its own `C:\AV\scan.exe {path}` example.
Reject only command-chaining / redirection metacharacters: `& | ; < >`.
Build the process with `UseShellExecute = false` and `ProcessStartInfo.ArgumentList` (one argument per token, reuse `DashMuxer.cs:83-95` pattern). No `cmd.exe`, no shell string, no quote-escaping gymnastics.
Validate before execution: if the template fails validation, journal error and never execute (R-90-13).
§2.6 Gate budget for quarantine (AD-90-02/03)
Step-up action: quarantine requires a RECORDED user opt-in — a per-torrent `QuarantineApproved` flag set by an explicit UI gesture (actor + timestamp + source journaled). With no recorded opt-in, no quarantine is requested (N2/G15). The recorded opt-in means the Gate is invoked with `TorrentAutonomyLevel.Automatic` (the user has already approved) — it is NOT an `AskFirst` request, which would be denied. No auto-approval, no `ExecuteConsequential` API (nonexistent).
Binding limits: the shared Gate's daily cap **6** and cool-down **300 s** govern. `MaxQuarantinePerDay` / `QuarantineCooldownMs` are advisory hints that must be ≥ those limits (AD-90-02). All quarantine/restore actions are Gate-routed.
§2.7 Narrow-key compatibility
F24 is event-driven (download completion), not cadence-driven. It issues zero background bitfield/getPeers RPC (G-narrow). If F24 is found to need background scanning, raise CR-90-01 before code.
§2.8 Honest limits
No real-time engine hook — F24 scans post-completion, not on-access.
MpCmdRun.exe may not be installed — if Windows Defender is disabled, scan fails with error.
Custom scanner must be user-configured — no default third-party AV.
Quarantine is a MOVE — file is no longer in original location, but recoverable via restore.
Restore is user-initiated — not automatic.
Scan latency is bounded by ScanTimeoutMs (default 5 min); large files may timeout.
Unknown scan result (timeout, error) is not clean; file remains held.
Runs only while Gannet runs (settled OQ7); torrent-slot-only (inherited).
§2.9 Legacy AV scanner migration (AD-90-05)
A partial AV scanner already ships (`DownloadModels.cs` AvEnabled/AvCommand/AvParameters, `MainWindow.RunAvScan` with raw `Arguments` + `{file}`, `cmd.exe` smoke hook). When `ScannerConfig.MasterEnabled = true`, F24 **supersedes** the legacy path: it is the only scanner run per completion (hold → scan → Gate-routed quarantine/restore). The legacy fields are mapped into `ScannerConfig` on load for compatibility (no data loss): `AvEnabled → MasterEnabled`, `AvCommand → CustomCommandTemplate`, `AvParameters` `{file} → {path}` placeholder. Duplicate scans are prevented by checking whether the legacy scan is already running before starting an F24 scan. The legacy `cmd.exe` smoke hook remains test-mode-only and is disclosed in evidence. When `MasterEnabled = false`, the legacy path is unchanged.

§3 — Gates and invariants
G1 Payload files never deleted. Quarantine is MOVE, never delete. Restore moves back.
G2 Every quarantine/restore routes through the Gate. Zero direct file operations bypassing it.
G3 No Git operations.
G4 Production profile untouched; disposable --test-mode --test-profile only.
G5 No fixture seeding, no fake torrent state. Real-engine DPs use real torrents.
G6 AT-01 golden maps byte-identical; factory follow-torrent=mem; exact hint verbatim.
G7 DeskPet for every manual/UI test; per-DP tier + reason.
G8 Redaction: no passkeys, RPC secrets, magnet URIs, tracker tokens, file paths in journal/UI.
G9 No self-acceptance language.
G10 Release 0/0; full suite green; zero baseline tests missing (TRX diff).
G11 No new polling loop; no background bitfield/getPeers; scan is event-driven.
G12 Frozen §5 IDs; deviations only via CR.
G13 Gate cool-down, daily cap, circuit breaker, flap guard, autonomy never bypassed.
G14 Production composition root proven (B12 + DP-07). Harness-only wiring is a fail.
G15 Quarantine requires explicit user approval (step-up action).
§4 — Contract (actuation, no C1)
F24 registers no C1 contributor and calls no GlobalApplier. It is a Gate-routed actuator: on download completion, it holds the file (HoldReason.Scan), scans it, and on threat detection offers quarantine (move). MasterEnabled=false ⇒ no scanning, no quarantine. Dispose unsubscribes. Action attribution travels in the journal and the UI, not a new cause value.
§5 — Requirement list (FROZEN IDs, one pin each, 55 new pins)
Files: Task090ScannerTests.cs (41 unit) and Task090IntegrationTests.cs (14 integration).
Integration set = {07, 10, 13, 16, 19, 22, 25, 28, 31, 34, 37, 40, 43, 46} (14). Every pin states what break makes it fail and carries a wired-production / view-model-only / unit column.
5.1 Config & store
R-90-01 Round-trip ScannerConfig — Scanner_Config_RoundTrips
R-90-02 Validate paths and timeouts — Scanner_ConfigValidated
R-90-03 Missing store ⇒ documented defaults — ScannerStore_MissingAppliesDefaults
R-90-04 Persist via versioned atomic write — ScannerStore_AtomicWriteVersioned
R-90-05 Reject corrupt store without throwing — ScannerStore_CorruptRejectedNoThrow
R-90-06 Invalid config ⇒ inert + Doctor, never silent clamp — Scanner_InvalidConfigInertNotClamped
R-90-07 Newer store version ⇒ inert + Doctor — ScannerStore_NewerVersionInert
R-90-08 Enforce timeout bounds and reject config below Gate limits (daily cap ≥6, cooldown ≥300 s); Gate governs — Scanner_BoundsEnforced
5.2 Scan execution
R-90-09 Invoke MpCmdRun.exe with correct arguments — Scanner_DefenderInvocation
R-90-10 Parse exit code (0/2/other) — Scanner_ExitCodeParsing
R-90-11 Parse stdout for threat names — Scanner_ThreatNameParsing
R-90-12 Invoke custom scanner with validated command — Scanner_CustomInvocation
R-90-13 Allowlist tokens {path}/{file} + ArgumentList with UseShellExecute=false; reject only & | ; < >; no shell, no backslash/brace rejection (AD-90-04) — Scanner_ArgumentInjectionSafety
R-90-14 Enforce scan timeout — Scanner_TimeoutEnforced
R-90-15 Journal scan result (Clean/ThreatDetected/Unknown/Error) — Scanner_ResultJournaled
R-90-16 No real-time engine hook — Scanner_NoRealTimeHook
R-90-17 Scan-only, no automatic action — Scanner_ScanOnlyNoAutoAction
R-90-18 Handle scan process failure — Scanner_ProcessFailureHandling
5.3 Quarantine (MOVE, not delete)
R-90-19 Quarantine is MOVE, never delete — Scanner_QuarantineIsMoveNotDelete
R-90-20 Original path journaled for restore — Scanner_OriginalPathJournaled
R-90-21 Quarantine directory configurable — Scanner_QuarantineDirectoryConfigurable
R-90-22 Quarantine requires recorded per-torrent QuarantineApproved opt-in, then Gate with Automatic autonomy (AD-90-03; no AskFirst loop, no auto-approval) — Scanner_QuarantineRequiresApproval
R-90-23 Quarantine routed through Gate — Scanner_QuarantineThroughGate
R-90-24 Respect Gate daily cap — Scanner_GateDailyCapRespected
R-90-25 Respect Gate cool-down — Scanner_GateCooldownRespected
R-90-26 Journal quarantine action — Scanner_QuarantineJournaled
R-90-27 Quarantine preserves file (move, not delete) — Scanner_QuarantinePreservesFile
R-90-28 Quarantine failure does not delete — Scanner_QuarantineFailureNoDelete
5.4 Restore
R-90-29 Restore is user-initiated only — Scanner_RestoreUserInitiated
R-90-30 Restore moves file back to original path — Scanner_RestoreMovesBack
R-90-31 Restore routed through Gate — Scanner_RestoreThroughGate
R-90-32 Journal restore action — Scanner_RestoreJournaled
R-90-33 Restore preserves file — Scanner_RestorePreservesFile
5.5 HoldReason.Scan integration
R-90-34 HoldReason.Scan exists and is used — Scanner_HoldReasonScanExists
R-90-35 Pre-completion hold prevents immediate use — Scanner_PreCompletionHold
R-90-36 Post-scan clean removes hold — Scanner_CleanRemovesHold
R-90-37 Post-scan threat keeps hold — Scanner_ThreatKeepsHold
R-90-38 Post-scan Unknown/Error keeps hold — Scanner_UnknownKeepsHold
5.6 Production wiring & lifecycle
R-90-39 Be instantiated and subscribed in the production composition root — Scanner_ProductionCompositionRootWired
R-90-40 Subscribe to download completion event — Scanner_SubscribesToCompletionEvent
R-90-41 Master off ⇒ no scanning, no quarantine, engine unchanged — Scanner_MasterOffInert
R-90-42 Unsubscribe on dispose — Scanner_DisposeUnsubscribes
R-90-43 Zero file operations bypassing the Gate — Scanner_NoBypassGateOperations
5.7 UI
R-90-44 Scan status indicator — ScannerPanel_ScanStatus
R-90-45 Quarantine status + restore affordance — ScannerPanel_QuarantineStatusRestore
R-90-46 Custom scanner config — ScannerPanel_CustomScannerConfig
R-90-47 Honest-limits text (§2.8) — ScannerPanel_HonestLimits
R-90-48 Master enable/disable toggle — ScannerPanel_MasterToggle
R-90-49 Quarantine directory config — ScannerPanel_QuarantineDirectoryConfig
R-90-50 New automation ids only; no rebind (AT-13) — ScannerPanel_At13NewIdsOnly
5.8 Doctor / journal / redaction / guards
R-90-51 Doctor cases name test/confidence/autonomy — Scanner_DoctorCasesHaveTestConfidenceAutonomy
R-90-52 Journal events with required fields — Scanner_JournalEventsRequiredFields
R-90-53 Journal change-only, no per-event flood — Scanner_JournalChangeOnlyNoFlood
R-90-54 Redaction zero secret hits, file paths redacted — Scanner_JournalRedactionZeroHits
R-90-55 AT-01 golden maps byte-equal — Scanner_Guards_At01GoldenMapsByteEqual
§6 — DeskPet DP matrix (20 DPs, per-DP tier + reason)
DP01 Scan status indicator — UI — Affordance exists
DP02 Quarantine status + restore affordance — UI — Affordance exists
DP03 Custom scanner config — UI — Affordance exists
DP04 Honest-limits text verbatim — UI — Affordance exists
DP05 Master enable/disable toggle — UI — Affordance exists
DP06 Quarantine directory config — UI — Affordance exists
DP07 WIRED-PRODUCTION PROOF (GOV-83-03/G14): shipped app, real download completion, real scan, real quarantine move (or clean resume), Gate-routed, file preserved — REAL-ENGINE — Only shipped composition root + real file operation proves wiring; harness is a fail
DP08 Real scan clean ⇒ resume — REAL-ENGINE — Requires real scan execution
DP09 Real scan threat detected ⇒ quarantine offer — REAL-ENGINE — Requires real threat detection
DP10 Quarantine move + restore — REAL-ENGINE — Requires real file move
DP11 Gate cool-down suppression (rapid completions ⇒ ≤1 quarantine) — REAL-ENGINE — Suppression proven by absence of operations
DP12 Argument injection safety (real malicious command rejected) — API — Controlled injection test
DP13 Exit code parsing (0/2/other) — API — Controlled exit codes
DP14 Timeout handling — API — Controlled timeout
DP15 Custom scanner validation — API — Controlled invalid commands
DP16 Restore semantics — API — Controlled restore sequence
DP17 Bounded stress: completions, scan counts — API — Injected clock over many events
DP18 Redaction byte scan — API — Byte-level
DP19 Guards: AT-01 / factory mem / hint / AT-13 — API — Byte/string equality
DP20 Quarantine preserves file (move, not delete) — API — File-presence assertion
Totals: **6 UI / 5 REAL-ENGINE / 9 API = 20** (AD-90-01; v1.0 declared 7/5/8 in error).
§7 — Exchanges (2 required)
Pre-run — semantics. Claim: quarantine is a MOVE, never a delete; quarantine requires explicit user approval; argument injection is prevented by placeholder whitelisting.
expected_failure_class: quarantine_deletes_file (secondary automatic_quarantine_without_approval, argument_injection_succeeds).
manual_check: R-90-19/22/13 pins + two discriminating cases — (a) quarantine action moves file, original still exists in quarantine directory, not deleted; (b) scan result = ThreatDetected with AutoQuarantine=false ⇒ no automatic quarantine, user must approve.
Post-run — wiring and budget. Claim: the scanner is instantiated and subscribed in the shipped app; scan/quarantine/restore reach the file system only through the Gate; cool-down bounds quarantine actions; no background polling occurs.
expected_failure_class: unwired_production_entry_point (secondary gate_bypass_quarantine, background_polling_added).
manual_check: DP-07 (shipped composition root + real file operation), DP-11 (cool-down suppression), DP-18 (0 background RPC). A harness-only trace does not satisfy this exchange (G14).
§8 — Journal, Doctor, linter
Events (fields: ts, event, torrent_id, file_path_redacted, scan_result, threat_name_redacted, quarantine_path_redacted, gate_verdict, reason): scanner.scan_started, scanner.scan_completed, scanner.quarantine_requested, scanner.quarantine_completed, scanner.restore_requested, scanner.restore_completed, scanner.config_changed, scanner.flag_changed, scanner.recovered, scanner.invalid_store. Change-only; no per-event flood.
Doctor cases (test, confidence basis, autonomy default; never auto-fix payload): scan timeout; scan process failure; quarantine directory inaccessible; restore failed; scanner disabled while user expects protection; newer store version.
Linter: reuse F10 classes (B15). New class ⇒ CR.
§9 — Soaks
DEFERRED to final integrated validation per AD-82-02 (owner directive, 2026-11-20). No per-task soak gate applies to 0.90. Recorded once as RES-90-01 (DEFERRED-BY-OWNER), rolled into the final system soak. Not waived. The deferral covers soaks only — not §6 functional DPs or UI observation.
Bounded stress required now (ordinary pins/integration, raw counts): 200 rapid completions ⇒ Gate holds reported, quarantines ≤ budget, journal counts bounded, 0 background RPC; 200 config edits ⇒ debounce holds, ≤1 publish per settled value, trailing settle once.
§10 — Evidence and report format
docs/evidence/TASK-0.90/RESULTS.md, in order: status line; §0 binding table B1–B21 with anchors + hashes, B12 production composition root explicit; §5 manifest (55 rows, wired/view-model/unit column); §6 DP matrix (20 rows, **6/5/9**); §7 exchanges; §9 bounded stress; guards; redaction (explicit pattern list, counts, archived output); counts arithmetic vs 2374 Core + 4 Installer; environment; ledger; G1–G15 attestation; records. Layout mirrors 0.89.
§11 — Definition of done
55/55 pins · 20/20 DPs with tiers/reasons, including DP-07 wired-production · 2/2 exchanges · bounded stress raw counts · guards green · redaction zero hits · Release 0/0 · TRX reconciled, zero baseline loss · §0 binding complete with B12 satisfied in the shipped app · §0.4 encoding clean · CRs resolved or logged · ledger updated · no self-acceptance. Soak deferred per AD-82-02, recorded not waived. Then: posted to reviewer; owner acceptance pending.
End of TASK-0.90-SPEC v1.1.

## Amendment log (v1.0 → v1.1)
- **AD-90-01** (CR-90-01 APPROVED): §6 declared split corrected to 6 UI / 5 REAL-ENGINE / 9 API = 20; no DP rows changed. Applied to §0.5, §6, §10.
- **AD-90-02** (CR-90-02 APPROVED): shared Gate (6/day, 300 s) governs; config budget values are advisory hints ≥ Gate limits; below-limit config rejected. Applied to §2.1, R-90-08, §2.6.
- **AD-90-03** (CR-90-03 APPROVED): recorded per-torrent `QuarantineApproved` opt-in, then Gate with Automatic autonomy; no auto-approval, no nonexistent `ExecuteConsequential`. Applied to §2.6, R-90-22.
- **AD-90-04** (CR-90-04 APPROVED): allowlist tokens `{path}`/`{file}` + `ArgumentList` with `UseShellExecute=false`; reject only `& | ; < >`; backslash/braces allowed. Applied to §2.5, R-90-13.
- **AD-90-05** (CR-90-05 APPROVED): F24 supersedes the legacy AV scanner when MasterEnabled; compat field mapping; no duplicate scans. Applied to §1.2 and new §2.9.
- **AD-90-06** (CR-90-06 APPROVED): legend F24 row re-scoped, PANEL-SCANNER allocated — applied to FEATURE-ID-LEGEND.md.
- Frozen §5 unchanged (55 pins; 41 unit + 14 integration, integration set {07,10,13,16,19,22,25,28,31,34,37,40,43,46}). No DP row changes.

Implementer notes: (1) §0 complete — six CRs adjudicated before code; B2/B4/B5/B12 capability verdicts recorded. (2) F24 is actuation: quarantine is a MOVE, never a delete; every action Gate-routed. (3) Build R-90-19/22 (MOVE + recorded opt-in) and R-90-13 (allowlist + ArgumentList) first — safety cores.

Feature code authorized after v1.1 SHA and GOV-85-03 self-audit posted. Owner acceptance pending; no self-acceptance.
