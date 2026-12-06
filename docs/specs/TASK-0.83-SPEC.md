# TASK 0.83 — F18 Rules Engine (Foundation Slice)

**Spec ID:** TASK-0.83-SPEC · **Version:** 1.0 (freeze on capture) · **Author:** Qwen · **Date:** 2026-11-20
**Feature anchor:** F18 = Rules, **namespace A** per `docs/engineering/FEATURE-ID-LEGEND.md`. All F-references are namespace A unless marked B.
**Depends on:** 0.82 F19 Scheduler (C1 production wiring), 0.81 C1, 0.80 F21 RatioLedger, 0.79 F9 linter/store, 0.78 F7 apply scopes, 0.70–0.77 Observer/Journal/Gate/Doctor/queue/lane.
**Platform scope:** Windows only (upstream R5). No cross-platform abstraction.
**Soak posture:** per **AD-82-02** (owner process directive, 2026-11-20), soaks are **DEFERRED to final integrated validation**. See §9 — stated once.

---

## §0 — Freeze, binding, governance (MANDATORY FIRST STEP)

### §0.1 Freeze
Record in `docs/evidence/TASK-0.83/spec-freeze.txt`: full 64-hex SHA256 of the saved file, char count, byte count. §5 IDs are frozen. Deviations require **CR-83-xx raised before code**, adjudicated by the reviewer, appended as a dated amendment. Never a silent reinterpretation.

### §0.2 Binding pass (deliverable §0 of RESULTS.md)
Table: **contract → file + line → confirmed shape → SHA256 (full 64 hex) of that source file**. Hash every file you anchor. Current-only hashes are acceptable if labelled current-only; no baseline pair claim without a pair.

| # | Contract | Must confirm |
|---|---|---|
| B1 | On-disk F18 rules contract + **environment-replay-store status** | Whether the foundation slice may evaluate live/injected snapshots without the store. **If the store is a hard prerequisite → CR-83-01, STOP.** |
| B2 | Observer snapshot API, cadence (settled 1500/5000 ms), immutability | Single-snapshot source; no new polling |
| B3 | `tellStatus` keys available; **missing-key semantics** (`getOption` omits unset) | Which facts exist; how absence is surfaced |
| B4 | `TorrentHoldReason` 14 values incl. `Scan=9`, `GateCooldown=13` | No additions permitted (N9) |
| B5 | `TorrentLaneManager` | Read-only for rules; no lane mutation |
| B6 | Gate API: `Evaluate`, cool-down, daily caps, circuit breaker, flap guard | Exact verdict shape; no bypass path |
| B7 | Four-level autonomy scheme + private-tracker Ask-first default | Actual level names/semantics |
| B8 | `ICapContributorProvider`, `ContributionChanged`, `ExpiresAt`, MEDIUM semantics | Post-0.81 shape |
| B9 | **Production C1 chain as fixed in 0.82 Q-82-12**: `SettingsService.OnEffectiveCapsChanged`, 1s driver, `CapApplyService`, `SharedAria2Engine.TryGet()` default Torrent | Chain is live in production, gated by `UseCapResolver` not by any feature flag |
| B10 | Six live per-torrent options + `changeOption` path | Exactly which are live |
| B11 | Linter classes (F7/F9) | Reuse; new class ⇒ CR |
| B12 | Atomic versioned store pattern + `JournalRedactor` | Reuse mechanics |
| B13 | Journal `Append`/`Create`, event-kind convention, retention | Target journal for Gannet-wide rule events |
| B14 | `RatioLedger` (0.80) | Ratio fact source; Gannet-computed, not aria2 |
| B15 | Private-tracker detection source | Where the flag comes from |
| B16 | `FEATURE-ID-LEGEND.md` F18 row + free namespace-B panel slot | Allocate `PANEL-RULES` |
| B17 | `TorrentBuildOrder.Phases` — F18 phase + satisfied deps | Phase placement |
| B18 | AT-01 golden-map guard text; AT-13 automation-id guard text | Verbatim |
| B19 | Test harness; TRX baseline **1936 Core + 4 Installer** | Post-0.82 baseline |
| B20 | **AD-82-02** verbatim | Soak deferral authority |
| B21 | 0.82 scheduler precedence + contribution pattern | Mirror ordered fall-through |
| B22 | Encoding integrity of the saved spec | §0.4 |

**Conflict rule:** any contradiction ⇒ STOP, raise CR-83-xx with anchor, await adjudication. Do not invent a parallel apply path, a second polling loop, new hold reasons, or a rules→rules feedback path.

### §0.3 Governance — GOV-83-01
Author and classifier are the same agent. Controls: frozen IDs; binding pass before code; classification only against frozen IDs with per-DP tiers; public CRs; owner may commission independent cross-review. Additionally **GOV-83-02**: feature selection was made without repo access and is conditional on B1. Both logged as NOTE (process, pending owner).

### §0.4 Encoding integrity (pre-freeze)
Scan the saved spec for mojibake and tool artifacts: `ΓÇö`, `┬º`, `â€`, `\u00`, `\x1a`, `<system-reminder>`, `[Tool result]`. **Zero hits required before freezing.** Archive full output. If hits exist, re-capture as UTF-8 and re-hash.

---

## §1 — Scope

### §1.1 Ships-first-as slice
**Declarative condition→action rules over an immutable fact snapshot, with every effect routed through the Gate or C1.**

A rule is `when (predicates over facts) then (one action)`. Rules are an ordered list. On each evaluation the engine takes one Observer snapshot, evaluates rules in order per torrent, and produces **at most one action request per torrent**. Requests go to the **Gate**, which owns cool-down, daily caps, circuit breaker, flap guard and autonomy. Global-cap rules instead compose into a single **C1 MEDIUM contribution**.

The engine is a **pure function**: `(snapshot, rules, now) → decisions`. No I/O, no RPC, no clock reads except injected. All side effects live outside it.

### §1.2 In scope
1. Rule model, ordered list, validation, versioned atomic store.
2. Immutable single-snapshot evaluation; fact-age safety bound.
3. **Three-valued (Kleene) logic** with fail-safe on Unknown.
4. Fixed predicate vocabulary over facts already available; fixed action vocabulary.
5. First-match-wins precedence; conflict determinism; no chaining.
6. Gate-routed torrent actions; autonomy and private-tracker defaults honored.
7. C1 MEDIUM cap contribution with ordered fall-through (mirrors 0.82).
8. Dry-run mode and per-torrent "why" explainability.
9. Feature flag inertness; restart with no replay/catch-up.
10. `PANEL-RULES` UI; Doctor cases; journal; redaction.
11. Evidence: 72 pins, 28 DPs, 2 §7 exchanges, guards, TRX arithmetic.

### §1.3 Non-goals
| # | Non-goal | Reason |
|---|---|---|
| N1 | **Rules canvas / visual editor** | Explicitly deferred to v2 upstream. |
| N2 | **Environment-replay-store / history replay evaluation** | Foundation evaluates live or injected snapshots. Store not required (B1). |
| N3 | Rule chaining / actions feeding back as facts | Loop risk; single pass only. |
| N4 | Scripting, expressions, user code | Fixed vocabulary only; no eval surface. |
| N5 | Time-of-day / schedule conditions | F19 owns time. Compose by having both contribute. |
| N6 | Delete / remove / file mutation / `bt-remove-unselected-file` / `force-save` via rules | Payload-safety invariant; file-selection mutation out of scope. |
| N7 | Peer-tuning actions (`bt-max-peers`, `bt-request-peer-speed-limit`) | Defer; keeps action surface minimal. |
| N8 | `force*` action variants | Belongs to F23 Privacy Guard reasoning. |
| N9 | New `TorrentHoldReason` values, lane mutation, new polling loops | Gate/Observer own these. Need one ⇒ CR. |
| N10 | Changes to AT-01 maps, factory `follow-torrent=mem`, exact seeding hint | Standing invariants. |
| N11 | Fixing R-81-03 / R-82-01 clock-domain limits | Owner-accepted limitations. |

### §1.4 Measurement discipline
Never present a Gannet measurement as an aria2 fact. Specifically: `numSeeders`/`numConnections` are **among connected peers**, never swarm truth; ratio is **Gannet-computed** (RatioLedger, B14); progress is derived from `completedLength/totalLength`. UI labels each accordingly. Engine-actual values shown anywhere must be read-back and labelled.

---

## §2 — Model and semantics

### §2.1 Rule
```
Rule {
  Id       : stable unique string
  Name     : user text (redaction-scanned)
  Enabled  : bool
  Order    : list index (0 = highest precedence)
  Scope    : torrent filter (all | by lane | by private-flag | by status)
  When     : { Mode: All|Any, Predicates: [Predicate] }
  Then     : { Action: enum, Params }
  Autonomy : level (B7); default = Ask-first
}
Predicate { Fact: enum, Op: Eq|Ne|Lt|Le|Gt|Ge|In|NotIn, Value }
Ruleset { Version:int, MasterEnabled:bool, DryRun:bool, Rules: ordered list }
```
Bounds: max **64** rules; max **12** predicates per rule; Name ≤ 120 chars.

### §2.2 Facts
**Torrent facts:** `status`, `isSeeder`, `downloadSpeed`, `uploadSpeed`, `progressPercent`, `ratio`, `numSeeders`, `numConnections`, `errorCode`, `isPrivate`, `lane`, `holdReason`.
**Environment facts:** `activeCount`, `totalDownloadSpeed`, `totalUploadSpeed`, `engineRunning`.
Only facts confirmed available at B2/B3 may be used. Adding a fact requires the provider to already exist — no new polling.

### §2.3 Three-valued logic (fail-safe)
Every predicate yields `True | False | Unknown`. A fact that is absent, unset, or not applicable yields **Unknown — never False, never zero**.

Platform-grounded cases (verified upstream):
- **`errorCode` exists only for stopped/completed downloads.** For a running torrent it is **Unknown**, not 0. A rule `errorCode == 9` must not fire on a running torrent, and must not be treated as "no error".
- `getOption` omits unset values ⇒ absent option ⇒ Unknown.
- Ratio when `completedLength == 0` ⇒ Unknown (not 0, not ∞).

Combination is **Kleene**: `All` is False if any False, else Unknown if any Unknown, else True. `Any` is True if any True, else Unknown if any Unknown, else False. `Not(Unknown) = Unknown`.

**A rule fires only when its `When` evaluates to `True`.** `Unknown` ⇒ no fire, journal reason `unknown_fact`. This is the fail-safe: incomplete data never causes an action.

### §2.4 Snapshot and freshness
One **immutable** snapshot per evaluation, single timestamp, no torn reads across polls. If snapshot age exceeds **max fact age (default 10 s** — two idle polls at the settled 5000 ms cadence**)**, the engine emits **no actions and no contribution change**, journals `rules.stale_facts`, and raises a Doctor case. Stale data must never drive an automatic action.

### §2.5 Evaluation
- Pure, single pass, deterministic: same `(snapshot, rules, now)` ⇒ identical decisions.
- Per torrent, walk rules in order; **first matching rule wins**; at most **one** action request per torrent per evaluation.
- No match ⇒ no action. Disabled rules and master-disabled ruleset excluded.
- **Level-triggered:** while a condition holds the request is re-issued each evaluation; the **Gate** de-duplicates and enforces cool-down. Rules never bypass it.
- **No chaining:** action effects are not fed back as facts within the same evaluation.
- Conflicts (opposite actions from different rules) resolve by order deterministically and are journaled with both rule ids.

### §2.6 Actions
Exactly: `Pause`, `Resume`, `SetTorrentDownloadLimit`, `SetTorrentUploadLimit`, `ContributeGlobalCap`.

- Torrent actions ⇒ **Gate** ⇒ existing per-torrent apply path. Only the six live per-torrent options are settable; restart-scope options are rejected by the linter.
- `ContributeGlobalCap` ⇒ C1 MEDIUM contribution, never a direct engine call.
- **No delete, no remove, no file mutation, no payload deletion — the vocabulary does not contain them.**

### §2.7 Cap contribution
Contributor id `rules.f18`, class **MEDIUM**, raw bytes / integer, `0 = no contribution`, options with no contribution omitted. Across global-cap rules: **ordered first-non-zero fall-through**, mirroring 0.82 §2.3. `ExpiresAt = null` (rules are condition-scoped, not window-scoped); withdrawal happens by re-evaluation when the condition clears, emitting `ContributionChanged`. Value-change-only emission.

### §2.8 Dry-run and explainability
`DryRun` evaluates fully, journals every decision with `would_do`, and takes **no action and makes no contribution**. New rules default to **Ask-first** autonomy. Every decision — including no-action — carries a reason: `matched`, `no_match`, `unknown_fact`, `stale_facts`, `gate_blocked`, `autonomy_ask`, `dry_run`. Per-torrent "why" exposes the last decision.

### §2.9 Honest limits
1. Rules see only **connected** peers; availability is not swarm truth.
2. `errorCode` is unavailable for running torrents; error-driven rules cannot fire until a download stops.
3. Rules run only while Gannet runs (settled OQ7: Gannet stops its managed `aria2c.exe` on exit).
4. No replay of missed evaluations; no catch-up after downtime.
5. Level-triggered requests plus Gate cool-down means an action may lag the condition by up to the cool-down; rules cannot shorten it.
6. No chaining — multi-step behavior must be expressed as separate rules or a later feature.
7. Rule caps apply to the **torrent engine slot only**, at full value (inherited from 0.82 PC-82-01); the HTTP slot is unaffected.

---

## §3 — Gates and invariants

| ID | Invariant |
|---|---|
| G1 | **Payload files never deleted.** No file mutation of any kind by rules. |
| G2 | Torrent actions ⇒ **Gate**; cap effects ⇒ **C1 → debounce → Gate → GlobalApplier + read-back**. Rules issue **0 RPC** and **0** direct engine calls. |
| G3 | **No Git operations.** |
| G4 | **Production profile untouched**; disposable `--test-mode --test-profile` only; list every path used. |
| G5 | **No fixture seeding, no fake torrent state.** Injected snapshots are legitimate for pure-evaluator tests; real-engine DPs use real transfers. |
| G6 | AT-01 golden maps byte-identical; factory `follow-torrent=mem`; exact hint verbatim: `Unlimited upload can slow your downloads. Consider capping it at about 70-80% of your line speed.` |
| G7 | **DeskPet for every manual/UI test**; per-DP tier + reason. |
| G8 | Redaction: no passkeys, RPC secrets, magnet URIs, tracker tokens in any artifact, journal line, export or UI string. |
| G9 | **No self-acceptance language.** |
| G10 | Release **0 warnings / 0 errors**; full suite green; **zero baseline tests missing** (TRX diff). |
| G11 | No second debounce, no new polling loop, no new hold reasons, no lane mutation, no parallel apply path, no rules→rules feedback. |
| G12 | Frozen §5 IDs; deviations only via CR adjudicated before code. |
| G13 | Gate cool-down, daily caps, circuit breaker, flap guard and autonomy are **never bypassed or overridden** by a rule. |

---

## §4 — Contract with C1 (post-0.82 wiring)

Register one MEDIUM contributor `rules.f18` via the existing provider (B8). The production chain fixed in 0.82 Q-82-12 (B9) carries the effect; rules add **no** new apply path. `UseCapResolver=false` ⇒ cap contribution inert with no fallback direct write. `Rules.Enabled=false` ⇒ unregister, contribution removed, no actions. Apply cause remains `resolver`; rule attribution travels in the journal and the "why" surface, not in a new cause value.

---

## §5 — Requirement list (FROZEN IDs, one pin each, 72 new pins)

Files: `Task083RulesTests.cs` (**44**) and `Task083IntegrationTests.cs` (**28**).
Integration set = **09–14, 25, 27, 28, 33–46, 53–57** (6+3+6+8+5 = 28). Every pin states in the manifest what break makes it fail.

### 5.1 Model & store
| ID | SHALL | Pin |
|---|---|---|
| R-83-01 | Round-trip all rule fields incl. order, scope, predicates, action, autonomy | `Rules_Model_RoundTripsAllFields` |
| R-83-02 | Persist via versioned atomic write | `RulesStore_AtomicWriteVersioned` |
| R-83-03 | Reject corrupt store without throwing; journal + Doctor | `RulesStore_CorruptJsonRejectedNoThrow` |
| R-83-04 | Missing store ⇒ empty ruleset, inert | `RulesStore_MissingFileEmptyInert` |
| R-83-05 | Reject duplicate rule ids | `RulesStore_DuplicateIdsRejected` |
| R-83-06 | Enforce max 64 rules / 12 predicates | `RulesStore_BoundsEnforced` |
| R-83-07 | Keep order total and stable across edits | `Rules_OrderTotalAndStable` |
| R-83-08 | Reject unknown fact/op/action via existing linter classes | `Rules_Validation_UnknownSymbolsRejected` |

### 5.2 Facts & three-valued logic
| ID | SHALL | Pin |
|---|---|---|
| R-83-09 | Evaluate against one immutable snapshot with a single timestamp | `Rules_SingleImmutableSnapshotPerEvaluation` |
| R-83-10 | Emit nothing when snapshot age exceeds max fact age; journal + Doctor | `Rules_StaleFactsNoActionNoContribution` |
| R-83-11 | Yield Unknown for absent/unset facts, never False or zero | `Rules_MissingFactIsUnknown` |
| R-83-12 | Yield Unknown for `errorCode` on non-stopped downloads | `Rules_ErrorCodeUnknownWhileRunning` |
| R-83-13 | Label peer counts as connected-only | `Rules_PeerCountsLabelledConnectedOnly` |
| R-83-14 | Source ratio from RatioLedger and label it Gannet-computed; Unknown when completedLength=0 | `Rules_RatioIsGannetMeasurementAndUnknownAtZero` |
| R-83-15 | Implement Kleene `All` truth table | `Rules_KleeneAllTruthTable` |
| R-83-16 | Implement Kleene `Any` truth table | `Rules_KleeneAnyTruthTable` |
| R-83-17 | Implement `Not(Unknown) = Unknown` | `Rules_KleeneNotTruthTable` |
| R-83-18 | Fire only on True; Unknown ⇒ no fire with reason `unknown_fact` | `Rules_UnknownNeverFires` |

### 5.3 Evaluation semantics
| ID | SHALL | Pin |
|---|---|---|
| R-83-19 | Be deterministic for identical inputs | `Rules_EvaluationIsDeterministic` |
| R-83-20 | Perform no I/O and no uninjected clock reads; single pass, no per-rule RPC | `Rules_EvaluatorIsPureSinglePass` |
| R-83-21 | Apply first-match-wins per torrent by order | `Rules_FirstMatchWinsPerTorrent` |
| R-83-22 | Take no action when nothing matches | `Rules_NoMatchNoAction` |
| R-83-23 | Exclude disabled rules and master-disabled ruleset | `Rules_DisabledExcluded` |
| R-83-24 | Respect scope filter | `Rules_ScopeFilterRespected` |
| R-83-25 | Re-issue level-triggered requests while condition holds; Gate de-duplicates | `Rules_LevelTriggeredGateDedups` |
| R-83-26 | Never feed action effects back as facts within an evaluation | `Rules_NoChainingWithinEvaluation` |
| R-83-27 | Resolve conflicting actions by order and journal both ids | `Rules_ConflictResolvedByOrderAndJournaled` |
| R-83-28 | Emit at most one action request per torrent per evaluation | `Rules_AtMostOneRequestPerTorrent` |

### 5.4 Actions & safety
| ID | SHALL | Pin |
|---|---|---|
| R-83-29 | Expose exactly the five-action vocabulary | `Rules_ActionVocabularyExact` |
| R-83-30 | Contain no delete/remove/file-mutation action | `Rules_NoDestructiveActionExists` |
| R-83-31 | Reject `bt-remove-unselected-file`, `force-save`, peer options, `force*` variants | `Rules_ForbiddenActionsRejected` |
| R-83-32 | Permit only live per-torrent options; reject restart-scope via linter | `Rules_OnlyLivePerTorrentOptions` |
| R-83-33 | Route every torrent action through the Gate | `Rules_AllActionsThroughGate` |
| R-83-34 | Respect Gate cool-down: ≤1 automatic action per torrent per cool-down | `Rules_GateCooldownRespected` |
| R-83-35 | Respect daily caps, circuit breaker, flap guard | `Rules_GateLimitsRespected` |
| R-83-36 | Default private-tracker rules to Ask-first; take no automatic action | `Rules_PrivateTrackerAskFirst` |
| R-83-37 | Honor the four-level autonomy scheme | `Rules_AutonomyLevelsHonored` |
| R-83-38 | Delete no payload files under any rule path | `Rules_NoPayloadDeletion` |

### 5.5 Cap contribution
| ID | SHALL | Pin |
|---|---|---|
| R-83-39 | Register once as MEDIUM `rules.f18` | `Rules_RegistersAsMediumContributor` |
| R-83-40 | Treat 0 as no contribution and omit unset options | `Rules_ZeroMeansNoContribution` |
| R-83-41 | Emit raw bytes / integer, no suffix strings | `Rules_EmitsRawBytesNoSuffix` |
| R-83-42 | Resolve global-cap rules by ordered first-non-zero fall-through | `Rules_CapPrecedenceOrderedFallThrough` |
| R-83-43 | Raise `ContributionChanged` only on value change | `Rules_EmitsChangeOnlyOnValueChange` |
| R-83-44 | Use `ExpiresAt = null` and withdraw by re-evaluation when condition clears | `Rules_WithdrawsOnConditionClear` |
| R-83-45 | Remove contribution on unregister/disable | `Rules_UnregisterRemovesContribution` |
| R-83-46 | Make zero direct engine/Gate/RPC calls from the contribution path | `Rules_NoDirectEngineCallsFromContributor` |

### 5.6 Dry-run & explainability
| ID | SHALL | Pin |
|---|---|---|
| R-83-47 | In dry-run, evaluate and journal with no action and no contribution | `Rules_DryRunNoEffects` |
| R-83-48 | Default new rules to Ask-first autonomy | `Rules_NewRuleDefaultsAskFirst` |
| R-83-49 | Journal rule id, matched predicates, fact values, action, Gate verdict, reason | `Rules_DecisionJournalHasRequiredFields` |
| R-83-50 | Expose the last decision per torrent for the "why" surface | `Rules_WhyExposesLastDecision` |
| R-83-51 | Journal no-action reasons from the §2.8 set | `Rules_NoActionReasonsJournaled` |
| R-83-52 | Redact secrets in explanations and journal | `Rules_ExplanationsRedacted` |

### 5.7 Flags, persistence, recovery
| ID | SHALL | Pin |
|---|---|---|
| R-83-53 | Flag off ⇒ inert, unregistered, no actions, engine unchanged | `Rules_FlagOffInertEngineUnchanged` |
| R-83-54 | `UseCapResolver=false` ⇒ contribution inert, no direct path | `Rules_InertWhenResolverFlagOff` |
| R-83-55 | Empty ruleset ⇒ inert, 0 RPC | `Rules_EmptyRulesetInertZeroRpc` |
| R-83-56 | On restart evaluate current snapshot only; no replay or catch-up | `Rules_RestartNoReplayNoCatchUp` |
| R-83-57 | Invalid store on start ⇒ inert + Doctor + journal | `Rules_InvalidStoreOnStartInertAndDoctor` |
| R-83-58 | Persist last decision per torrent, bounded | `Rules_LastDecisionPersistedBounded` |

### 5.8 UI (view-model pins; affordances observed via DeskPet)
| ID | SHALL | Pin |
|---|---|---|
| R-83-59 | Render ordered list with enabled and conflict badges | `RulesPanel_ListOrderedAndBadges` |
| R-83-60 | Editor pickers surface validation with linter classes | `RulesPanel_EditorValidationLinterClasses` |
| R-83-61 | Dry-run toggle and "would do" preview | `RulesPanel_DryRunToggleAndPreview` |
| R-83-62 | Per-torrent "why" panel shows last decision and reason | `RulesPanel_WhyPanelShowsDecision` |
| R-83-63 | Click through to C1 popover showing `rules.f18`; labels per §1.4 | `RulesPanel_EffectiveClickThroughToC1` |
| R-83-64 | Show safety banner: payload never deleted, private Ask-first | `RulesPanel_SafetyBanner` |

### 5.9 Doctor / journal / guards
| ID | SHALL | Pin |
|---|---|---|
| R-83-65 | Doctor cases each name test, confidence basis, autonomy default | `Rules_DoctorCasesHaveTestConfidenceAutonomy` |
| R-83-66 | Emit journal events with §8 fields | `Rules_JournalEventsRequiredFields` |
| R-83-67 | Produce zero secret hits in journal/export byte scan | `Rules_JournalRedactionZeroHits` |
| R-83-68 | Leave AT-01 golden maps byte-equal | `Rules_Guards_At01GoldenMapsByteEqual` |
| R-83-69 | Preserve factory `follow-torrent=mem` and the exact hint | `Rules_Guards_FactoryMemAndExactHint` |
| R-83-70 | Add no polling loop; evaluator issues 0 RPC | `Rules_NoNewPollingZeroRpc` |
| R-83-71 | Add no hold reasons and mutate no lane | `Rules_NoNewHoldReasonsNoLaneMutation` |
| R-83-72 | Rebind no existing automation id; add new ids only (AT-13) | `Rules_Guards_At13NoAutomationIdRebound` |

---

## §6 — DeskPet DP matrix (28 DPs, per-DP tier + reason)

**UI** where an affordance exists (DeskPet, fg/bg per owner; screenshot + verbatim + verdict in `deskpet/DP-83-xx/observed.md`). **API** or **REAL-ENGINE** otherwise with a specific reason. "INJECTED" is a fact source, never a tier.

| DP | Subject | Tier | Reason |
|---|---|---|---|
| 01 | Panel opens; ordered list + badges | UI | Affordance exists |
| 02 | Create rule; pickers; validation messages | UI | Affordance exists |
| 03 | Edit/reorder rule; precedence change | UI | Affordance exists |
| 04 | Enable/disable rule + master toggle | UI | Affordance exists |
| 05 | Dry-run toggle + "would do" preview | UI | Affordance exists |
| 06 | Per-torrent "why" panel | UI | Affordance exists |
| 07 | Effective click-through showing `rules.f18` | UI | Affordance exists |
| 08 | Safety banner text | UI | Affordance exists |
| 09 | Conflict badge on opposing rules | UI | Affordance exists |
| 10 | Delete rule; confirm; no payload touched | UI | Affordance exists |
| 11 | Pause rule fires → Gate → engine paused | REAL-ENGINE | Only engine state proves the action landed |
| 12 | Resume rule fires → Gate → engine resumed | REAL-ENGINE | Same |
| 13 | Per-torrent limit rule → `changeOption` → read-back | REAL-ENGINE | Read-back proves value |
| 14 | Global-cap rule → C1 → read-back | REAL-ENGINE | Composition must be observed |
| 15 | Cool-down suppression: condition holds, ≤1 action | REAL-ENGINE | Suppression proven by absence of engine traffic |
| 16 | Private tracker ⇒ Ask-first, no automatic action | REAL-ENGINE | Safety default needs engine proof |
| 17 | Stale facts ⇒ no action, Doctor case | REAL-ENGINE | Requires real snapshot aging |
| 18 | Flag off ⇒ inert, engine unchanged | REAL-ENGINE | Inertness proven by unchanged options |
| 19 | Empty ruleset ⇒ inert, 0 RPC | REAL-ENGINE | Default-install behaviour |
| 20 | Restart ⇒ no replay/catch-up | REAL-ENGINE | Requires real restart |
| 21 | Dry-run ⇒ no engine effect | REAL-ENGINE | Must prove absence of writes |
| 22 | Kleene truth tables + Unknown never fires | API | Pure logic; no affordance |
| 23 | `errorCode` Unknown while running | API | Requires controlled fact absence; injectable snapshot is the honest tier |
| 24 | Determinism / purity / single pass | API | Property of the evaluator |
| 25 | No chaining within an evaluation | API | Internal semantics |
| 26 | Snapshot immutability / single timestamp | API | Internal contract |
| 27 | Redaction byte scan | API | Byte-level, no affordance |
| 28 | Guards: AT-01 / factory mem / hint / AT-13 | API | Byte- and string-equality assertions |

Totals: **10 UI, 11 REAL-ENGINE, 7 API = 28.** Every note carries tier, reason, timestamp, DeskPet mode (UI only), artifacts, verdict.

---

## §7 — Exchanges (2 required)

Format: claim / `manual_check` / decision / `expected_failure_class` / transcript / journal. Reviewer records decisions; implementer files them.

1. **Pre-run — semantics.** Claim: *absent facts yield Unknown and never fire; `errorCode` is Unknown on running downloads; precedence is first-match-wins, not most-restrictive or last-match.* `expected_failure_class`: `unknown_fact_treated_as_false` (secondary `errorcode_read_on_running`, `precedence_last_match_wins`). `manual_check`: R-83-11/12/15/16/17/18/21 pins **plus a discriminating case** where an early rule's action differs from a later matching rule's, and a case where a missing fact would flip the outcome if treated as false.
2. **Post-run — safety.** Claim: *every torrent action traverses the Gate; cool-down bounds automatic actions to ≤1 per torrent per cool-down; dry-run produces no engine effect.* `expected_failure_class`: `gate_bypass_or_action_storm` (secondary `dryrun_side_effect`). `manual_check`: R-83-33/34/35/47 pins + DP-15/21 traces showing request count vs engine-action count.

**Oracle independence:** any count asserted as "expected" must come from an independent derivation, not from the code under test.

---

## §8 — Journal, Doctor, linter

**Events** (fields: `ts`, `event`, `rule_id`, `torrent_id`, `matched_predicates`, `fact_values`, `action`, `gate_verdict`, `reason`, `dry_run`, `snapshot_age_ms`):
`rules.evaluated` (change-only), `rules.decision`, `rules.action_requested`, `rules.gate_blocked`, `rules.unknown_fact`, `rules.stale_facts`, `rules.contribution_changed`, `rules.conflict`, `rules.recovered`, `rules.invalid_store`, `rules.flag_changed`, `rules.dryrun_decision`.

No-change evaluations are **not** journaled at info level.

**Doctor cases** (each: test, confidence basis, autonomy default; never auto-fix payload): invalid/corrupt store; stale facts; persistent unknown facts for an enabled rule; gate-blocked request storm; ruleset disabled while user expects automation; `UseCapResolver=false` inertness; store version newer than supported.

**Linter:** reuse F7/F9 classes (B11). New class ⇒ CR.

---

## §9 — Soaks

**DEFERRED to final integrated validation per AD-82-02 (owner directive, 2026-11-20).** No per-task soak gate applies to 0.83. The obligation is recorded once as **R-83-01 (DEFERRED-BY-OWNER)** and rolls into the final system soak; it is not waived.

Bounded stress that **is** required now, as ordinary pins/integration (not soaks): 500 consecutive evaluations with a held condition ⇒ ≤1 Gate action per cool-down and no request storm; 200 rapid rule edits ⇒ C1 debounce holds reported, ≤1 apply per settled value, trailing settle exactly once. Report raw counts.

---

## §10 — Evidence and report format

`docs/evidence/TASK-0.83/RESULTS.md`, in order:

1. **Status line:** `IN PROGRESS — posted to Qwen; owner acceptance pending. The agent does not self-accept.`
2. **§0 binding table** B1–B22 with file+line and full 64-hex SHA256 per source file; freeze hash; §0.4 encoding scan; CR list.
3. **§5 manifest** — 72 rows: ID → pin → file → what break makes it fail → result. Totals 44 + 28; integration set exactly as frozen.
4. **§6 DP matrix** — 28 rows, tiers 10/11/7, reasons, artifacts, timestamps, DeskPet mode.
5. **§7 exchanges** — both, with `expected_failure_class`, discriminating cases, decision.
6. **§9 bounded stress** — raw counts; deferral note.
7. **Guards** — AT-01 byte-equality, factory mem, exact hint, AT-13; full 64-hex hashes if quoted.
8. **Redaction** — scope, **explicit pattern list**, file count, byte count, archived full zero-hit output.
9. **Counts arithmetic** — fresh TRX vs **1936 Core + 4 Installer**: `1936 + 72 + Δ = N`; name every non-`Task083` addition; assert **zero baseline tests missing**.
10. **Environment** — Release 0/0; every disposable profile path; production-untouched attestation.
11. **Ledger** — new `R-83-xx`; GOV-83-01/02; carried R-82-01/02/04, R-81-02/03/04, R-77-03, R-73-01, R-76-04/05/06.
12. **G1–G13 attestation**, each explicitly confirmed.
13. **Records** — CHANGELOG, MASTER-INDEX row 0.83, ROADMAP, `FEATURE-ID-LEGEND.md` `PANEL-RULES` allocation.

Layout mirrors 0.82: `deskpet/DP-83-xx/`, `integration/`, `build/`, `qwen/`.

---

## §11 — Definition of done

72/72 pins · 28/28 DPs with tiers and reasons · 2/2 exchanges with discriminating cases · §9 bounded stress with raw counts · guards green · redaction zero hits with explicit pattern list · Release 0/0 · TRX arithmetic reconciled, zero baseline loss · §0 binding complete with anchors and hashes · §0.4 encoding scan clean · CRs resolved or logged · ledger updated · no self-acceptance language. Soak deferred per AD-82-02, recorded not waived. Then: **posted to reviewer; owner acceptance pending.**

---

**End of TASK-0.83-SPEC v1.0.**

Implementer notes: (1) run §0 **before** feature code — B1 decides whether F18 proceeds at all; if the replay store is a hard prerequisite, raise CR-83-01 and I will author the F25 fallback rather than have you force a blocked feature. (2) B9 must confirm the 0.82 production chain is live, since rules depend on it; if that wiring regressed, stop and report. (3) The three-valued logic in §2.3 is the safety core of this feature — a missing fact treated as false is the defect most likely to cause a wrong automatic action, so build those pins first.

Polling for the §0 binding pass.


---

## AD-83-01 — dated amendment (2026-11-22): spec v1.1 scope reduction (CR-83-02 approved in part)

**Origin.** Reviewer Qwen, round-1 closure review (Q-83-07): CR-83-02 approved IN PART. CR-83-01.md
(investigation record, no CR) stands. This amendment re-freezes the spec as v1.1.

**Adjudicated scope reduction:**
- Remove pins **R-83-60** (editor validation linter classes) and **R-83-62** (why panel) — both were
  view-model-only; their affordances do not ship. Frozen pins **72 → 70** (R-83-59 retained, amended).
- Amend **R-83-59** to "ordered list with enabled badges" (conflict badge moves to v2 with DP-09).
- Retain **R-83-61** (dry-run toggle) and **R-83-64** (safety banner) unchanged — both are
  wired-production and DeskPet-observed (DP-05, DP-08).
- Remove DPs **DP-02/03/06/09/10** (rule create/edit/reorder/why/conflict/removal UI). Frozen DPs
  **28 → 23**: tiers 5 UI / 11 REAL-ENGINE / 7 API; all 5 UI already observed.
- DoD: 70/70 pins, 23/23 DPs, 2/2 exchanges (Exchange 1 CONFIRMED; Exchange 2 re-evaluated after the
  DP-12/14 engine traces).

**Corrected justification (Q-83-07).** N1 is "Rules canvas / visual editor" — upstream defers the
**canvas**, not the picker-based form editor. R-83-60 was a picker-based form editor, which §1.2 item
10 and DP-02 put **in scope**. These requirements are removed by **owner-visible scope reduction**,
NOT because they were already v2 non-goals. The form editor and conflict badge are recorded as
**DEFERRED-TO-V2** in the ledger. N1 wording stands as written (canvas only); do not retroactively
widen it.

**Honest-limit consequence (§2.9).** With no in-app editor, rules are authored by editing the ruleset
store file (`rules.json`). The PANEL-RULES UI no longer shows a no-op "Add rule" button; it displays
the authoring note. A user must not discover this by clicking.

**Wired/view-model manifest column (Q-83-08).** Applied per requirement, not per range:
R-83-59/61/64 = wired-production (DP-01/05/08); R-83-60/62 were view-model-only and are now removed.

**Frozen IDs.** The 70 retained pins keep their original IDs. SHAs: v1.0 = recorded in spec-freeze.txt;
v1.1 = SHA256 of this amended file. Soak deferral (AD-82-02 / R-83-01) unchanged. CR list: CR-83-02
(scope reduction, approved in part). Owner may overrule; no self-acceptance.
