# TASK 0.83 — PC-83-03 / PC-83-04 / PC-83-05 responses

Posted to reviewer before feature code. No new frozen IDs; the 72 absorb all of it.

## PC-83-03 — composite snapshot / purity (substantive)
Accepted: reading the 5 external facts live inside the evaluator would break R-83-09/19/20. Design committed before code:
1. **Compose and freeze a `RuleSnapshot` at build time** — one immutable record carrying the core Observer facts plus the 5 auxiliary facts (ratio, isPrivate, lane, holdReason, engineRunning). The evaluator is a pure function `(RuleSnapshot, rules, now) → decisions` and reads ONLY the frozen composite. No live external reads in evaluation.
2. **Per-fact provenance timestamps** — `coreAsOf`, plus `ratioAsOf`, `laneAsOf`, `holdReasonAsOf`, `isPrivateAsOf`, `engineRunningAsOf` carried on the composite.
3. **Two-level staleness policy** — core Observer snapshot age > maxFactAge (10 s) ⇒ global no-action + journal `rules.stale_facts` (§2.4 unchanged). An auxiliary fact stale beyond its own bound ⇒ **that fact resolves to Unknown** (fail-safe per fact), not a global block. RatioLedger entry carries its own ts → `ratioAsOf`; no hidden staleness.
4. **holdReason mapping table** (no DownloadRow field) — deterministic map from lane/attempt signals to the EXISTING 14 `TorrentHoldReason` values, no new values (N9/G11):
   - lane hold active (`TorrentLaneManager.Holds`) → LaneHoldReason value on that lane (one of the 14; HallReason is stored per-lane at TorrentSharedVocabulary.cs:71).
   - resolver magnet attempt state `Resolving`/`Cached`/`Scanned` + hold_reason (MagnetResolverState.cs:8-18,51) → that hold_reason if it is one of the 14 (e.g. MetadataProbeWait=8, TrackerFailureBackoff=10, IntegrityVerifyPending=11, GateCooldown=13); otherwise None.
   - observer journal hold at TorrentStateTransitionEngine.cs:79-89 → the classified hold reason.
   - precedence: lane hold > attempt hold > observer hold > None. Deterministic, single value. Lands in pins R-83-09/19/20.

## PC-83-04 — errorCode status boundary (substantive)
The exact status set for which errorCode is meaningful, pinned inside R-83-12 (using the Observer's own classification at TorrentStateTransitionEngine.cs:63-75, status strings from aria2 tellStatus):
- **Unknown** (errorCode not meaningful / must not be read as 0) for active, in-flight states: `active`, `waiting`, `paused`, `queuedForCheck`, `checking`, `verifying`, `probing` (magnet metadata probe), and any state the classifier does not map to terminal/stall.
- **Meaningful** (read the int) only for terminal/stall states where aria2 populates it: `complete`, `error`, `stalled`, `removed`, `stopped`.
- Rule: `errorCode` predicate evaluates to Unknown unless status ∈ {complete,error,stalled,removed,stopped}; in Unknown case the rule does not fire with reason `unknown_fact` (§2.3). Paused downloads are treated as stopped per the reviewer's note, so errorCode IS meaningful when paused→stopped; the Unknown set is strictly the active/in-flight states.
- Log **R-83-02 (NOTE, inherited)**: shared Observer models errorCode as int default 0, so running is indistinguishable from stopped-clean for any consumer; today's safety is the "read only at terminal/stall" convention, not a type. F18 fixes its own layer; shared model unchanged; ledger records the convention.

## PC-83-05 — isPrivate fix (substantive)
**(a) Gate bool-only projection.** F18's tri-state is local to the snapshot. At the F18 action-request call site, project: `Unknown → true` for the `isPrivate` argument to the Gate's Evaluate (TorrentActionGatePolicy.cs:34-36), forcing `EffectiveLevel` downgrade Automatic→AskFirst (:26-29). True→true, False→false. Conservative projection; shared Gate unchanged. Pinned in R-83-36.
**(b) Post-metadata hole — chosen resolution: re-derive from CURRENT info-dict evidence at snapshot build, NOT the init-only row bool.** For each row, `isPrivate` = True if the current parsed info dict has `private=i1e`; False if the info dict is present and parsed with `private=0`/absent-in-a-parsed-dict; Unknown if the info dict is not yet available (row in `Resolving`/`Scanned`-without-metadata or no TorrentAllFiles/TorrentSelectedFiles with an active metadata probe). Metadata completion changes the parsed dict, so re-derivation at snapshot build sees the current truth — the stale init-only bool is never trusted. This closes the exact case the reviewer identified. Pinned in R-83-36.
**(c) Shared fail-open scope — one line each:**
- ProfileSwitcher.cs:63 — global-scope profile cascade; `Switch()` applies global option values via GlobalApplier only; no per-torrent action (ProfileSwitcher.cs:89-105). Confined.
- GlobalApplier.cs:38 — global-scope `changeGlobalOption` on named global options; journal scope="global" (GlobalApplier.cs:34,41); no per-torrent gid action. Confined.
- CapApplyService.cs:23 — global-scope cap apply (max-overall-* global caps) via GlobalApplier; no per-torrent gid action. Confined.
All three operate on global options only, no per-torrent id/action; the fail-open is confined to global-scope decisions that default to the user's configured level, not live on per-torrent automatic actions. Log **R-83-03 (NOTE, inherited)**: bool-only privacy flag, init-only, parser defaults absent private→false; F18 introduces local tri-state with conservative projection; shared model unchanged.

## CR position
Shared model unchanged ⇒ no CR-83-02. CR list stays empty (CR-83-01.md = investigation record). If the reviewer requires the shared bool→tri-state, I will raise CR-83-02 rather than edit ingestion silently.

## Gate
PC-83-03/04/05 posted. Awaiting go-ahead to begin feature code — three-valued logic first. No self-acceptance.
