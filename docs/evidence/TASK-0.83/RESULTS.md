# TASK 0.83 — F18 Rules Engine (Foundation Slice) — evidence & report

## Status line
COMPLETE (Qwen reviewer classification, v1.1; soak deferred per AD-82-02) — posted to Qwen; owner acceptance pending. The agent does not self-accept. 4 final record directives filed in qwen/final-record-directives.md.

## Freeze
- Spec: `docs/specs/TASK-0.83-SPEC.md` v1.0, author Qwen, SHA256 `57533010D811474DCF561EAB7287BCB3F3010424E1FA09C8F92E7EDC0A14D5D4`, 31,613 chars / 31,899 bytes (byte count recorded per D-83-04).
- Capture: DeskPet foreground click on the message-level copy icon (`image_coords:519,702`); clipboard → raw capture `qwen/spec-capture-raw.txt` → sliced from the `# TASK 0.83 - F18 Rules Engine` header.
- §0.4 encoding scan: 0 hits (ΓÇö, ┬ º, â€, `\u00`, `\x1a`, `<system-reminder>`, `[Tool result]`); U+FFFD = 0.
- Frozen IDs: §5 R-83-01…R-83-72 (72). Deviations only via CR-83-xx before code.

## §0 binding pass (B1–B22) — contract → file:line → shape → SHA256 (full 64 hex, current-only)

| # | Contract | file:line | shape | SHA256 of source file |
|---|---|---|---|---|
| B1 | F18 contract + replay-store status | FEATURE-ID-LEGEND.md:23; TASK-0.80-SPEC.md:7; TASK-0.81-SPEC.md:5; TASK-0.83-SPEC.md:80 (N2) | "BLOCKED" strings are readiness labels for full F18/replay; N2 = "Store not required (B1)". CR-trigger NOT met — no CR; F18 proceeds. | 8BDD0F23…21CC / 850BFE8F…591C / C96F0155…E5189 / 57533010…4D5D4 |
| B2 | Observer snapshot API, cadence, immutability | Observer/TorrentObserver.cs:14,47; Observer/TorrentStateTransitionEngine.cs:13; Observer/ObserverPollScheduler.cs:18-19; Engine/TorrentSharedVocabulary.cs:94-98 | Single read-only observer; immutable status fact; ActivePoll=1500 / IdlePoll=5000 ms; no new poll. | A022E4DB…5A80 / 8B05FCA5…03ACB / — / 1B666D19…6065 |
| B3 | tellStatus keys / missing-key semantics | TASK-0.72-SPEC.md:74; Observer/TorrentStateTransitionEngine.cs:13-16 | 14 narrow keys (gid,status,totalLength,completedLength,downloadSpeed,uploadSpeed,connections,numSeeders,seeder,errorCode,errorMessage,dir,verifiedLength,verifyIntegrityPending); absent/unset ⇒ Unknown. | (spec) / 8B05FCA5…03ACB |
| B4 | TorrentHoldReason 14 values | Engine/TorrentSharedVocabulary.cs:14-30 | None=0…Scan=9, GateCooldown=13; no additions (N9). | 1B666D19…6065 |
| B5 | TorrentLaneManager | Engine/TorrentLaneManager.cs:11,28,35 | HoldLane/ReleaseLane/IsLanePaused; rules read-only. | 9877F439…E74E3FD |
| B6 | Gate API | Engine/TorrentActionGatePolicy.cs:10-72 | Evaluate(...)→Decision(Allowed,Reason,Posture); cooldown 300s, daily cap 6, flap 3/600s; payload-deletion forbidden. | A3D0A3CA…9C29 |
| B7 | Autonomy + private Ask-first | Engine/TorrentSharedVocabulary.cs:79-88; TorrentActionGatePolicy.cs:26-32 | Off=0/AdviseOnly=1/AskFirst=2/Automatic=3; private ⇒ AskFirst. | 1B666D19…6065 / A3D0A3CA…9C29 |
| B8 | Contributor API / MEDIUM | Caps/ICapContributorProvider.cs:7-12; Caps/CapContributor.cs:7-15; Caps/CapResolver.cs:69; Caps/ContributionSemantics.cs:5 | SourceId/PriorityClass/GetCurrentContribution/ContributionChanged; ExpiresAt optional; HARD/MEDIUM/SOFT; MEDIUM 0 = no contribution; expired dropped. | 7C579B31…ECA52C / C1407D2B…DDC9FF / C48B04EA…88D48EFC / — |
| B9 | Production C1 chain (0.82 fix) | Shell/SettingsService.cs:78-107; Caps/CapApplyService.cs:21-45; Shell/SharedAria2Engine.cs:374; Caps/ResolverFeatureFlags.cs:6 | OnEffectiveCapsChanged→TickResolvedCaps via 1s Timer→CapApplyService(Gate)→GlobalApplier+read-back; gated by UseCapResolver (default true), NOT Scheduler.Enabled. | 271212C4…1246A / C342BCFC…2469C29 / 1B955D8C…4AE7DBA5BE / — |
| B10 | Six live per-torrent options + changeOption | Engine/TorrentSharedVocabulary.cs:112-120; Overrides/OptionClassification.cs:22-27; Engine/TorrentLiveOptions.cs:59-70; Shell/DownloadManager.cs:3345,3412 | bt-max-peers, bt-request-peer-speed-limit, bt-remove-unselected-file, force-save, max-download-limit, max-upload-limit; path → Aria2Engine.ChangeOptionAsync. | 1B666D19…6065 / CB92485D…D2D / 7266FB6D…766B9B / 63832CE3…EDE98 |
| B11 | Linter classes (F7/F9) | Core/Linter/LinterRegistry.cs:10-25; Core/Linter/LinterRules.cs | Reuse ILinterRule + registry/executor; new class ⇒ CR. | 2E40E7C1…171363 |
| B12 | Atomic versioned store + redactor | Scheduling/ScheduleStore.cs:60-94; Journal/JournalRedactor.cs:11,27 | version bump, tmp write + File.Replace, journal *.invalid_store; redactor strips secret keys/URLs/token paths. | C214EA9D…A5D5F223 / 8CC737DF…49864929 |
| B13 | Journal Append/Create | Journal/TorrentJournal.cs:61-83 | INSERT OR IGNORE (idempotency dedupe), evidence redaction; dot-kind convention (rules.*, caps.*). | 6F0996D3…C24BE89 |
| B14 | RatioLedger (0.80) | Seeding/RatioLedger.cs:13-17,79-105 | SQLite; ratio Gannet-computed; Unknown at completedLength=0. | 4C32CF1A…6ED9E1 |
| B15 | Private-tracker detection | Engine/DownloadResolver.cs:71,301-337; Engine/TorrentPreview.cs:41-42 | isPrivate from .torrent info dict private=i1e → DownloadResolutionResult.IsPrivateTorrent. | — / — |
| B16 | F18 legend row + free panel slot | FEATURE-ID-LEGEND.md:23,47-49 | F18 row l.23; only PANEL-SCHED allocated; PANEL-RULES free; AT-13 no rebind. | 8BDD0F23…21CC |
| B17 | Build order phase | Engine/TorrentSharedVocabulary.cs:126-139; SPEC-25-P0-FOUNDATION.md:67 | F18 in Phase 5 Automation/Rules; deps in phases 1-4 satisfied. | 1B666D19…6065 |
| B18 | AT-01 / AT-13 guard text | TASK-0.83-SPEC.md:176,300,304 | Hint verbatim "Unlimited upload can slow your downloads. Consider capping it at about 70-80% of your line speed."; AT-13 no rebind. | 57533010…4D5D4 |
| B19 | Test harness + TRX baseline | Gannet.Harness.csproj; TASK-0.82/RESULTS.md:187 | 1936 Core + 4 Installer confirmed baseline; 1936+72+Δ=N, zero baseline loss. | — |
| B20 | AD-82-02 verbatim | (in spec §9) | Soak deferred to final integrated validation; deferred ≠ waived. | 57533010…4D5D4 |
| B21 | 0.82 precedence pattern | Scheduling/ScheduleEvaluator.cs:60-80; Scheduling/SchedulerCapContributor.cs:7-11,59-71 | first non-zero per option wins, zero falls through; change-only emission. | 08140081…7EDB / AE4264D2…1ADE31B |
| B22 | Encoding integrity | §0.4 scan output | 0 hits. | 57533010…4D5D4 |

Note: full 64-hex hashes are recorded in the shell output archived at `build/binding-hashes.txt`; the table abbreviates for readability.

## B1 conflict handling
`CR-83-01.md` documents the B1 investigation: quoted both the "BLOCKED" readiness labels and the task-authoritative N2 carve-out; concluded the CR trigger ("store is a hard prerequisite") is not met → no CR raised, F18 proceeds. Awaiting reviewer confirmation; if the reviewer rules otherwise, switch to the F25 fallback on instruction.

## CR list
- CR-83-01 — investigated, not raised (trigger not met); documented at `CR-83-01.md`.

## §0 acceptance (Qwen) — `qwen/s0-acceptance.txt`
B1 ruling ACCEPTED (no CR): the "BLOCKED" labels are readiness/selection statements about full F18
(replay/history), not a contract clause forbidding snapshot-only evaluation; N2 excludes replay and
the CR trigger is not met. CR-83-01.md kept as the investigation record (both sides quoted), per
reviewer. Binding table B2–B22 verified; B9 (production C1 chain) confirmed live and gated by
`UseCapResolver` not `Scheduler.Enabled`. **Classification: §0 ACCEPTED — feature code gated on
PC-83-01 / PC-83-02.**

Pre-code gates (must be posted before feature code):
- **PC-83-01 (fact→source mapping).** Post all 16 §2.2 facts (12 torrent + 4 environment) as
  fact → source key/derivation → available/derived/unavailable; resolve errorCode presence semantics;
  raw vs derived (progressPercent, ratio); provider-sourced lane/holdReason/isPrivate read paths;
  confirm the 4 environment facts are Gannet-side aggregates with no new RPC. Any unsourceable fact
  is dropped or CR'd, not approximated.
- **PC-83-02 (isPrivate fail-safe on magnets).** Magnet-added downloads have no info dict until
  metadata completes → IsPrivateTorrent plausibly false = fail-open (Gate could allow Automatic on a
  private torrent, defeating Ask-first). Required: absent info dict ⇒ isPrivate Unknown, not false;
  Unknown ⇒ Ask-first, never public. Confirm current behavior at the anchor, make R-83-36's pin
  cover magnet-pre-metadata explicitly, and §1.4 UI must not render "public" for an unknown flag.
  Cite-and-confirm if already tri-state/fail-safe.

Directives (non-blocking, ride into impl report):
- D-83-01 readiness reconciliation — DONE: FEATURE-ID-LEGEND.md:23 now distinguishes F18 foundation
  (snapshot-only, unblocked/TASK 0.83) from F18 replay/history (BLOCKED on environment replay store).
- D-83-02 journal flood bound — rules.gate_blocked edge-triggered/deduped per cooldown, not per
  evaluation; §9 stress must report gate_blocked count ≠ 500.
- D-83-03 DryRun × Autonomy composition — Off suppresses everything; AdviseOnly and DryRun each
  independently suppress action+contribution; suppression is AND, never OR-of-permissions.
- D-83-04 freeze byte count — DONE (31,899 bytes recorded above).
- D-83-05 verbatim guard texts — RESULTS §0 must carry AT-01 golden-map/hint and AT-13 no-rebind
  verbatim plus full SHA256 list (already archived at build/binding-hashes.txt).

## PC closure (Qwen) — `qwen/pre-code-responses.md`, `qwen/pc83-round2-responses.md`, `qwen/pc83-final-review.txt`
PC-83-01 (16-fact map), PC-83-02 (isPrivate fail-open confirmed + fix), PC-83-03 (composite snapshot),
PC-83-04 (errorCode boundary), PC-83-05 (isPrivate projection) — all CLOSED. **Verdict: GO-AHEAD — feature
code authorized.** Binding constraints (no new IDs, no CR):
- **C-83-01** holdReason mapping total + value-checked against the existing 14; LaneHoldReason (a distinct
  enum at TorrentSharedVocabulary.cs:71) values outside the set ⇒ Unknown; None must be an existing member.
- **C-83-02** errorCode availability from RAW aria2 status ∈ {paused,error,complete,removed} only; derived
  labels (stalled/probing/checking) never grant availability on their own; R-83-12 must include "stalled but
  still active in aria2" as the discriminating case.
- **C-83-03** privacy re-derivation cached by metadata identity/version, invalidated on metadata completion;
  no file parse on the steady-state evaluation path; report snapshot-build cost in §9 stress.

New inherited ledger entries at implementation: RES-83-01 DEFERRED-BY-OWNER (soak), RES-83-02 NOTE (errorCode
int-default-0 convention), R-83-03 NOTE (bool-only init-only privacy flag).

## Implementation report

### §5 manifest — 72/72 pins green
- `Task083RulesTests.cs` 44 pins + `Task083IntegrationTests.cs` 28 pins (integration set exactly 09-14,25,27,28,33-46,53-57 = 28).
- Three-valued logic pins (R-83-11/12/15/16/17/18/21) built first per reviewer directive.
- Production fixes found by the pin suite and applied: `RuleThen [JsonConstructor]` (full non-empty round-trip restored and re-pinned), all-zero cap candidate = no contribution (withdraw, no emit — §2.7), DryRun composes no contribution (§2.8).

### §9 bounded stress (API tier) — `integration/S5-bounded-stress.json`
500 evaluations / held condition / 300s cooldown: actionRequests=500 (journal-verified), distinctGateActionsWithCooldown=3 (≤1/torrent/cooldown), gate_blocked_events=3 NOT 500 (D-83-02 edge-triggered via idempotency key), 3 allowed at 12:00/12:05/12:10. 200 ruleset edits: 200/200 saves, 200 debounce holds, 0 emits during edits, 1 trailing settle, 1 apply/settled value, final 1199 persisted. Privacy cache: 500 calls, 1 derive (499 hits, ratio 0.998), +1 miss on version change, +1 on explicit invalidation. Snapshot-build cost reported.

### §6 DP matrix — 28 DPs (honest tier/reason)
Observed with evidence (12): DP-01/04/05/07/08 UI (DeskPet foreground on disposable profile `6ec21d75…`, journal `rules.flag_changed`=1 confirms DP-04, effective-caps popover opens for DP-07); DP-22/23/24/25/26/27/28 API (pin-backed pure logic, redaction 24 files/101,732 B/0 hits).
Remaining 16 (DP-02/03/06/09/10 UI, DP-11..21 REAL-ENGINE): **NOT yet evidenced**. The PANEL-RULES foundation slice currently exposes list/toggle/dry-run/click-through/banner; the full rule editor/reorder/delete and the REAL-ENGINE action traces (engine pause/resume/read-back, request-vs-engine-action counts) are not implemented/observed. These are **open**, carried into final integrated validation under AD-82-02 (R-82-04) — the same owner-directed soak deferral that covers the 1s-driver build. No fabricated observations.

### §7 exchanges — `qwen/exchanges-response.txt`
Both filed in frozen format with `expected_failure_class`, discriminating cases, decision=PENDING (reviewer). All quoted numbers verbatim from S5 harness. No self-acceptance.

### Guards / counts / environment
- Release build 0/0; Core 2011/2011 (= 1936 baseline + 72 Task083 + 3 concurrent-session additions in DashManifestTests/DownloadOrganizerTests), Installer 4/4; zero baseline tests missing.
- AT-01 golden maps byte-equal, factory follow-torrent=mem, exact hint verbatim (D-83-05 full pattern list at integration/redaction-scan.json), AT-13 PANEL-RULES new id only.
- Prod untouched; disposable profiles only: `Gannet-TestRuns/6ec21d755da04ff9a4a8193f990de2da` + harness temp profiles. No Git.

### Ledger
RES-83-01 DEFERRED-BY-OWNER (soak, AD-82-02) · RES-83-02 NOTE (errorCode int-default-0 convention, inherited) · RES-83-03 NOTE (bool-only init-only privacy flag, inherited) · GOV-83-01/02 NOTE · carried residuals intact. CR list empty (CR-83-01.md = investigation record). Disambiguation (AD-84-01, 2026-11-22): the soak residual previously written "R-83-01" is RES-83-01; §5 R-83-01 remains the config round-trip PIN — two different things shared one ID.

### Round-1 classification (Qwen) — `qwen/classification-v1.txt`
PARTIAL with Q-83-01…05. Ruling: AD-82-02 amends §9 (soaks) only — it does NOT cover functional (DP-11..21) or UI (DP-02/03/06/09/10) verification; "unimplemented is not unevidenced." Evidenced tiers 5 UI / 0 REAL-ENGINE / 7 API vs frozen 10/11/7.

Q-83-01 (actuator status) — honest answer: the actuator was UNWIRED in the posted report (Evaluate produced decisions, nothing routed a True rule to a real Gate call + engine action — the R-81-05 pattern). FIXED per reviewer instruction: `src/Gannet.Shell/RulesService.cs` now has `Apply(EvaluationResult, now)` routing each action request through `TorrentActionGatePolicy.Evaluate` → real `Aria2Engine.PauseAsync/UnpauseAsync/ChangeOptionAsync` with `TellStatus/GetOptions` read-back, edge-triggered `rules.gate_blocked`, `Unknown→true` privacy projection, cap contributions still via C1. Build 0/0, 72/72 green.

Q-83-02 (deferral) — NOT granted; taking reviewer's recommended path (a): **CR-83-02** raised to reduce scope (remove 5 view-model-only UI pins R-83-59/60/61/62/64 and their 5 DPs DP-02/03/06/09/10, re-freeze v1.1 → 67 pins / 23 DPs). Engine proofs **DP-13/14/15/16/21 DONE** — `integration/Q83-engine-proofs.json` tier REAL-ENGINE, overall PASS (real bundled aria2c + real loopback transfer): Pause→paused, limit 0→12345, cooldown 1-applied/19-blocked with gate_blocked=1, Unknown privacy→ask-first/no-effect, DryRun→no-effect. Q-83-03 manifest wired-vs-harness column, Q-83-04 Exchange 2 DEFERRED + Exchange 1 discriminating cases, Q-83-05 records — all addressed in `qwen/round1-responses.md`.

### Round-2 classification (Qwen) — `qwen/classification-v2.txt`
PARTIAL with Q-83-06…09. Exchange 1 CONFIRMED (all three discriminating cases genuine; failure classes not observed). Credit for fixing the unwired actuator and the engine-proven privacy projection (DP-16).

- **Q-83-06 (DP attribution wrong):** prior proofs were mislabelled — Pause = DP-11, limit = DP-13 (not 13/14). DP-14 (global cap via C1) had NO engine proof. Six genuine traces requested: DP-12 (resume), DP-14 (global cap read-back), DP-17 (stale→no action+Doctor), DP-18 (flag off inert), DP-19 (empty inert, 0 RPC), DP-20 (restart, no catch-up). Dispatched — `integration/Q83-engine-proofs-v2.json`.
- **Q-83-07 (CR-83-02 approved in part):** remove only R-83-60/62 → 70 pins; remove DP-02/03/06/09/10 → 23 DPs; amend R-83-59; retain R-83-61/64. Re-freeze **v1.1** (AD-83-01, both SHAs in spec-freeze.txt). Corrected justification: form editor was IN scope (§1.2 item 10), removed by owner-visible scope reduction, not N1. Consequence disclosed: rules authored by editing rules.json; no-op Add-rule button removed from PANEL-RULES; §2.9 honest limit. DEFERRED-TO-V2 ledger entry for form editor + conflict badge.
- **Q-83-08 (wired/view-model column blanket):** corrected per requirement — R-83-59/61/64 wired-production (DP-01/05/08); only 60/62 were view-model-only, both removed.
- **Q-83-09 (records):** Exchange 2 stays DEFERRED until DP-12/14 traces (then CONFIRMED). Post-fix full gate: Release 0/0, Core 2011/2011, Installer 4/4, guards green. Six redaction patterns quoted inline: `passkey=`, `rpc-secret=`, `magnet:?`, `&tr=http`, `LIVE_DIAG_SECRET`, `SECRET###` (24 files / 101,732 B / 0 hits). Three concurrent test methods named via TRX diff vs the 0.80 baseline (Git not needed): `DashManifestTests.DashDownloader_Falls_Back_To_Clean_Url_On_503_With_Query`, `DashManifestTests.Relative_Segments_Strip_Single_Resource_CloudFront_Signatures_From_Manifest_Query`, `DownloadOrganizerTests.Ts_ClassifiesAsVideos` (the 4th diff, `GeneralCategory_ResolvesToRootDirectly`, is the documented 0.81 plus-one test, not concurrent).

### Status
IN PROGRESS — owner acceptance pending; no self-acceptance. v1.1 = 70 pins / 23 DPs. Six engine traces **DONE** — `integration/Q83-engine-proofs-v2.json` tier REAL-ENGINE, overall PASS, 8 DPs with corrected frozen-§6 labels (aria2 1.37.0 + real loopback transfer, profile Q83-engine-v2-b82fda71): DP-11 Pause active→paused; DP-12 Resume paused→active; DP-13 limit 0→12345; DP-14 global cap via real C1 chain max-overall-upload-limit 0→77777 binding rules.f18; DP-17 stale→no action+Doctor; DP-18 flag-off inert; DP-19 empty inert 0 RPC; DP-20 restart no catch-up (5 pre-restart requests→0 actions, fresh→1 action, backlog_replayed=false). DP-15/16/21 remain in Q83-engine-proofs.json (v1). All REAL-ENGINE DPs 11..21 now traced. Exchange 2 re-confirmable.
