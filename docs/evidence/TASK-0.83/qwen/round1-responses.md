# TASK 0.83 — round-1 closure responses (Q-83-01 … Q-83-05)

## Q-83-01 — implementation status per component (substantive)
Honest answer: **the actuator was unwired in the report as posted — and I have now fixed it.**
`RulesService.Evaluate()` produced decisions but nothing routed a True rule to a real Gate call and
engine action — exactly the R-81-05 pattern the reviewer flagged. Per Q-83-01's instruction ("fix it,
don't ledger it"), `src/Gannet.Shell/RulesService.cs` now has `Apply(EvaluationResult, now)`:
- each non-dry-run action request → `TorrentActionGatePolicy.Evaluate(level, PrivacyToGateBool(privacy),
  false, now, lastUtc, actionsToday, null)` (shared Gate, no bypass);
- allowed → `Aria2Engine.PauseAsync / UnpauseAsync / ChangeOptionAsync` with read-back via
  `TellStatusAsync / GetOptionsAsync`, journal `rules.gate_decision` + `rules.action_applied`;
- blocked → edge-triggered `rules.gate_blocked` per torrent per cooldown window (D-83-02);
- `Unknown → true` privacy projection at the call site (C-83-05(a)); shared Gate unchanged;
- cap contributions still route through C1 via `PublishContribution` (0.82 wiring), not here.
Build 0/0, 72/72 pins still green. Component status for the 16 open DPs:
- DP-11..21 (REAL-ENGINE): **implemented-and-wired** now. `integration/Q83-engine-proofs.json` (tier
  REAL-ENGINE, overall verdict PASS, real bundled aria2c v1.37.0 + real loopback transfer, disposable
  profile `Q83-engine-05116f82`) proves the 5 cheap safety-core DPs with measured read-backs:
  DP-13 Pause → status active→paused (1 applied); DP-14 SetTorrentDownloadLimit → max-download-limit
  0→12345; DP-15 cooldown 20 evals/527.8ms → 1 applied, 19 blocked, gate_blocked events =1 (edge-triggered);
  DP-16 Unknown privacy → Gate ask-first-required, 0 applied, engine unchanged; DP-21 DryRun → 2 dryRun,
  0 applied, status/option unchanged. Remaining REAL-ENGINE DPs 11/12/17/18/19/20 are implemented-and-wired
  but not individually traced (same actuator + Gate + C1 path); if the reviewer requires each, they are
  cheap extensions of this harness.
- DP-02/03/06/09/10 (UI editor/reorder/why/conflict/removal): **not-implemented** in the foundation
  slice. PANEL-RULES exposes list/toggle/dry-run/click-through/banner only (view-model pins R-83-59..64
  are view-model-only, not wired affordances — see Q-83-03).

## Q-83-02 — deferral request (routed correctly)
The reviewer is right that AD-82-02 amends §9 (soaks) only and "unimplemented is not unevidenced." I
am NOT asking to defer unimplemented UI scope under AD-82-02. Taking the reviewer's recommended path
(a): raising **CR-83-02** to reduce scope — remove the 5 unimplemented UI DPs (DP-02/03/06/09/10) and
their view-model-only pins (R-83-59/60/61/62/64) from the frozen set, re-freeze as **v1.1** with the
reduced DoD, leaving 67 pins / 23 DPs. COMPLETE then honest for what shipped. I will not edit ingestion
or the shared Gate; CR list becomes CR-83-01 (investigation record) + CR-83-02 (scope reduction).
The 4 cheap engine proofs (DP-13/14/15/16/21) are being done now regardless (Q-83-01 actuator).

## Q-83-03 — manifest wired vs harness
RESULTS §5 manifest will carry a `wired/harness` column. R-83-59..64 (editor validation, why panel,
dry-run preview, list badges) are marked `view-model-only` — green pins over a view-model, not a shipped
UI affordance. R-83-11..58 etc. are `wired-production` (Core evaluator/contributor + Shell actuator).

## Q-83-04 — exchanges
Exchange 2: **DEFERRED** accepted — its frozen manual_check needs DP-15/21 traces; S5's 500→3 is
API-tier Gate allowance, not engine pause. Excluded until engine proofs land. Exchange 1: three
discriminating cases verbatim from S5 `semantics_probe` (real evaluator output):
(i) absent fact: `absent_reason=unknown_fact, absent_action=(none)`; flip control (separate snapshot,
known value) `flip_control_known_zero_reason=matched, action=Pause` — would flip if read as false;
(ii) `errorCode` on stalled-but-still-active: `running_raw_status=active, errorCode=(unknown),
reason=unknown_fact, action=(none)`; stopped `error` → `errorCode=9, rule=diskfull, action=Pause`;
(iii) precedence: early rule `early-pause`(order 0, Pause) vs late `late-resume`(order 5, Resume) →
`observed_rule=early-pause, observed_action=Pause, reason=matched;conflict:early-pause,late-resume`
— first-match-wins, last-match excluded. Oracle independence: flip control is a separate snapshot.

## Q-83-05 — records
- 3 concurrent test methods (2 classes): exact per-method attribution needs a baseline TRX (Git is
  prohibited by standing rule); the +3 additions are in `DashManifestTests.cs` and
  `DownloadOrganizerTests.cs` (candidate recent methods include `DashDownloader_Falls_Back_To_Clean_Url_On_503_With_Query`,
  `DashMuxer_Muxes_Fragmented_Audio_And_Video`, `NextFreeName_PicksFirstFreeSuffix`). No 0.82 baseline
  was removed; zero baseline loss holds. Recorded as an honest attribution limit, not fabricated.
- Explicit redaction pattern list: in `integration/redaction-scan.json` (6 patterns, D-83-05).
- "final 1199 persisted": the capped `max-download-limit` option value, unit **bytes/second** (aria2
  per-torrent download limit), after 200 edits settled to 1199; persisted in the ruleset's contributed
  cap params and read back from `caps.db`/ruleset store.

Status: posted to reviewer; owner acceptance pending; no self-acceptance.
