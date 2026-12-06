TASK 0.94 — Site Grabber Recursive Crawler (Foundation Slice)
Spec ID: TASK-0.94-SPEC · Version: 1.1 (re-frozen after AD-94-01 F22 allocation) · Author: Qwen · Date: 2026-11-23
Feature ID: F22 (Site Grabber Recursive Crawler), namespace A — allocated per AD-94-01; TASK 0.94. F16 was rejected: it is already occupied in namespace A (seeding panel / log-tap, 0.80-era) and namespace B (separate torrent engine process, 0.57), with a documented §C collision; F22 is free in both namespaces. Feature anchor: title + task, never a bare F-number.
Amendment AD-94-01 (APPROVED by Qwen, 2026-11-23, CR-94-01): F16 → F22 in header + B1; legend namespace-A F22 row + PANEL-GRABBER allocation added on disk. Governance record: docs/evidence/TASK-0.94/qwen/governance-adoption.txt.
Feature anchor: F22 = Site Grabber Recursive Crawler, namespace A per docs/engineering/FEATURE-ID-LEGEND.md. Anchor by title. Allocate PANEL-GRABBER.
Depends on: 0.91 F13 (variant picker), 0.92 F14 (audio extraction), 0.93 F15 (DVR snapshot), existing site-grabber infrastructure (GrabberProjectStore, crawler/parse paths, URL extraction, download-all flow).
Platform scope: Windows only (upstream R5).
Soak posture: DEFERRED to final integrated validation per AD-82-02. Recorded once as RES-94-01 DEFERRED-BY-OWNER. See §9.
§0 — Freeze, binding, governance (MANDATORY FIRST STEP)
§0.1 Freeze
Record in docs/evidence/TASK-0.94/spec-freeze.txt: full 64-hex SHA256, char count, byte count. §5 IDs frozen. Deviations require CR-94-xx raised before code, adjudicated, appended as a dated amendment. Reduce scope by CR, never defer evidence for claimed scope.
§0.2 Binding pass (deliverable §0 of RESULTS.md)
Table: contract → file + line → confirmed shape → full 64-hex SHA256 of that source file.
B1 FEATURE-ID-LEGEND.md F22 row, namespace A — CONFIRMED after AD-94-01: F22 allocated (F16 occupied in both namespaces — §C collision); legend namespace-A F22 row + PANEL-GRABBER added on disk; title-anchored.
B2 Existing site-grabber infrastructure — GrabberProjectStore, crawler/parse paths, URL extraction, download-all flow — Determines what is reused
B3 Recursive depth/breadth limits — what the existing crawler supports; if absent or unbounded, scope must be bounded — Determines scope limitation
B4 robots.txt / scope rules — existing respect mechanism — Determines safety semantics
B5 No new polling loop — confirm 0.94 adds no background crawl loop — 0.85-0.93 discipline
B6 No new muxer/probe — output uses existing download pipeline — Reuse AD-91-01/AD-92-02/AD-93-02 precedent
B7 No mid-crawl mutation — running downloads cannot be mutated mid-crawl — Determines safety semantics
B8 Per-crawl state persistence — reuse existing fields (e.g., GrabberProjectStore), no new schema — Determines storage mechanism
B9 Observer narrow keys — confirm 0.94 adds no new polling loop, no background bitfield/getPeers — 0.85-0.93 discipline
B10 No automatic crawling — user-initiated only — Determines safety semantics
B11 PRODUCTION COMPOSITION ROOT for 0.94 (GOV-83-03, mandatory) — Where the crawler affordance is wired in the shipped app; what drives the crawl state. Constructor + test usage is not a pass
B12 C1 — confirm 0.94 registers no contributor (UI integration, not caps) — 0.94 drives existing path, does not set global caps
B13 Atomic versioned store + JournalRedactor — Reuse for config
B14 Linter classes — F10 (LinterDomain/LinterRegistry/LinterRules), not F7/F9 — Reuse; new class ⇒ CR
B15 TorrentBuildOrder.Phases — 0.94 placement + deps — NOTE if absent
B16 AT-01 golden-map + exact-hint; AT-13 automation-id — Verbatim
B17 Test harness; TRX baseline 2717 Core + 4 Installer — Post-0.93 (2717 = 2609 + 49 Task093 methods + 59 pre-existing owner tests)
B18 AD-82-02, GOV-83-03, GOV-85-03 verbatim — Soak deferral; wiring mandate; self-audit
B19 0.91/0.92/0.93 patterns (read-only helper outside pipeline, reuse existing path, user-initiated semantics) — Mirror; do not re-invent
B20 Encoding integrity of the saved spec — §0.4
Conflict rule: any contradiction ⇒ STOP, raise CR-94-xx, await adjudication. Do not invent a new crawler engine, a new muxer, or a new polling loop.
§0.3 Governance
GOV-94-01 author = classifier. GOV-94-02 selection without repo access; conditional on B2/B3/B11. GOV-83-03 (carried, mandatory) — B11 + wired-production DP DP-07. GOV-85-03 (carried, standing) — pre-post self-audit, §0.5.
§0.4 Encoding integrity (pre-freeze)
Scan for mojibake/tool artifacts (ΓÇö, ┬º, â€, \u00, \x1a, <system-reminder>, [Tool result]). Zero hits outside the fenced pattern definition. Archive output.
§0.5 Self-audit (GOV-85-03, standing)
§5: rows recounted = 50; declared = 50 (36 unit + 14 integration). Integration set enumerated in §5 header. Reconciled ✓.
§6: rows recounted = 20; declared = 20 (6 UI + 6 REAL-ENGINE + 8 API). Reconciled ✓. (CR-93-04 lesson applied: footer matches enumerated rows exactly.)
Retained-unmapped: none anticipated; any at classification must be listed and reconciled.
§1 — Scope
§1.1 Ships-first-as slice
A UI affordance to initiate a recursive crawl of a website starting from a seed URL, extracting links and offering to download discovered media/files via the existing download path. Reuses the shipped GrabberProjectStore, crawler/parse paths, and URL extraction.
0.94 is UI integration, not actuation. It registers no C1 contributor, takes no Gate actions, and does not reimplement the crawler engine. It drives the existing pipeline with a "crawl" state.
§1.2 In scope
GrabberCrawlerConfig: master enable, default depth/breadth limits, robots.txt respect.
Quick-action UI affordance: Crawl button for a seed URL.
Pre-crawl scope selection: depth/breadth limits before crawl starts.
State persistence: reuse existing GrabberProjectStore (no new schema).
Bounded crawl: depth/breadth limits enforced; crawl ends when user stops it or scope is exhausted.
Production composition root (B11 / DP-07).
UI: Crawl button, scope selector, progress display, results list, honest-limits text.
Doctor cases, journal, redaction, guards.
Evidence: 50 pins, 20 DPs, 2 §7 exchanges, bounded stress, TRX arithmetic.
§1.3 Non-goals
N1 Unbounded recursive crawl — Depth/breadth bounded (B3).
N2 Mid-crawl mutation — Pre-crawl scope only (B7).
N3 New crawler engine — Reuse existing GrabberProjectStore/crawler paths (B2).
N4 New muxer/probe — Reuse existing download pipeline (B6).
N5 Automatic crawling — User-initiated only (B10).
N6 Background polling loop — No new polling (B5/B9).
N7 C1 cap contribution — 0.94 is UI integration, not caps (B12).
N8 Changes to AT-01 maps, factory follow-torrent=mem, exact hint — Standing invariants.
§1.4 Measurement discipline
Crawl state is user state, labelled as such. URL extraction is engine-actual, labelled. A site that is not crawlable (robots.txt disallow, scope exhausted) is never rendered as in-progress. 0.94 never claims to crawl what the existing pipeline cannot handle.
§2 — Model and semantics
§2.1 Configuration
GrabberCrawlerConfig {
  Version:int
  MasterEnabled:bool              // default true
  DefaultMaxDepth:int             // default 3
  DefaultMaxBreadth:int           // default 100
  RespectRobotsTxt:bool           // default true
}
Validation: depth/breadth > 0. Invalid config ⇒ inert + Doctor + journal, never a silent clamp.
§2.2 Crawler semantics (load-bearing)
User-initiated only: Crawl button invokes the crawl state.
Pre-crawl: scope (depth/breadth) must be set before crawl starts.
No mid-crawl mutation: once crawl starts, scope cannot be changed for that crawl.
Bounded crawl: crawl stops when the user clicks Stop, or when the scope is exhausted (no more URLs within depth/breadth).
§2.3 Integration with existing path
Reuse: drives the existing GrabberProjectStore, crawler/parse paths, URL extraction.
Output: downloads discovered media via the existing download pipeline. No new muxer/probe.
State: sets a "crawling" flag that keeps the crawl loop active until explicitly stopped or scope exhausted.
§2.4 State persistence
Reuse existing GrabberProjectStore to persist the crawl state and discovered URLs across restarts. No new schema fields.
§2.5 Honest limits
No new crawler engine — reuses existing GrabberProjectStore/crawler paths.
Bounded by Gannet run — if Gannet closes, crawl stops (settled OQ7).
Bounded by scope — depth/breadth limits enforced; if scope exhausted, crawl stops.
No mid-crawl mutation — pre-crawl scope only.
No automatic crawling — user must explicitly invoke.
robots.txt respected — if RespectRobotsTxt=true, disallowed paths are not crawled.
Runs only while Gannet runs (settled OQ7); torrent-slot-only (inherited).
§3 — Gates and invariants
G1 No new crawler engine. Reuse existing GrabberProjectStore/crawler paths.
G2 No mid-crawl mutation. Pre-crawl scope only.
G3 No Git operations.
G4 Production profile untouched; disposable --test-mode --test-profile only.
G5 No fixture seeding, no fake site state. Real-engine DPs use real sites.
G6 AT-01 golden maps byte-identical; factory follow-torrent=mem; exact hint verbatim.
G7 DeskPet for every manual/UI test; per-DP tier + reason.
G8 Redaction: no passkeys, RPC secrets, magnet URIs, tracker tokens.
G9 No self-acceptance language.
G10 Release 0/0; full suite green; zero baseline tests missing (TRX diff).
G11 No new polling loop; crawler is event-driven (user invocation).
G12 Frozen §5 IDs; deviations only via CR.
G13 Production composition root proven (B11 + DP-07). Harness-only wiring is a fail.
G14 Reuse existing crawler/download path; no new download path.
G15 Default behavior unchanged when crawler is not invoked.
§4 — Contract (UI integration, no C1)
0.94 registers no C1 contributor and calls no GlobalApplier. It is UI integration: on user invocation, it sets the crawl state and drives the existing crawler/download pipeline. MasterEnabled=false ⇒ crawler is inert, existing behavior applies. Dispose unsubscribes. State attribution travels in the journal and the UI, not a new cause value.
§5 — Requirement list (FROZEN IDs, one pin each, 50 new pins)
Files: Task094SiteGrabberTests.cs (36 unit) and Task094IntegrationTests.cs (14 integration).
Integration set = {06, 09, 12, 15, 18, 21, 24, 27, 30, 33, 36, 39, 42, 45} (14). Every pin states what break makes it fail and carries a wired-production / view-model-only / unit column.
5.1 Config & store
R-94-01 Round-trip GrabberCrawlerConfig — Grabber_Config_RoundTrips
R-94-02 Validate depth/breadth — Grabber_ConfigValidated
R-94-03 Missing store ⇒ documented defaults — GrabberStore_MissingAppliesDefaults
R-94-04 Persist via versioned atomic write — GrabberStore_AtomicWriteVersioned
R-94-05 Reject corrupt store without throwing — GrabberStore_CorruptRejectedNoThrow
R-94-06 Invalid config ⇒ inert + Doctor, never silent clamp — Grabber_InvalidConfigInertNotClamped
R-94-07 Newer store version ⇒ inert + Doctor — GrabberStore_NewerVersionInert
5.2 Crawler semantics
R-94-08 Crawl button exists — Grabber_CrawlButtonExists
R-94-09 Crawl is user-initiated only — Grabber_UserInitiatedOnly
R-94-10 No automatic crawl — Grabber_NoAutomaticCrawl
R-94-11 Pre-crawl scope selection required — Grabber_PreCrawlScopeRequired
R-94-12 No mid-crawl mutation — Grabber_NoMidCrawlMutation
R-94-13 Crawl stops when user stops it — Grabber_StopsOnUserStop
R-94-14 Crawl stops when scope exhausted — Grabber_StopsOnScopeExhausted
5.3 Integration with existing path
R-94-15 Reuse GrabberProjectStore — Grabber_ReusesProjectStore
R-94-16 Reuse existing crawler/parse paths — Grabber_ReusesCrawlerPaths
R-94-17 Reuse existing URL extraction — Grabber_ReusesUrlExtraction
R-94-18 Output via existing download pipeline — Grabber_OutputViaExistingPipeline
R-94-19 No new crawler engine — Grabber_NoNewCrawlerEngine
R-94-20 No new download path — Grabber_NoNewDownloadPath
R-94-21 State persisted via existing fields — Grabber_StatePersistedExistingFields
5.4 Scope and safety
R-94-22 Depth limit enforced — Grabber_DepthLimitEnforced
R-94-23 Breadth limit enforced — Grabber_BreadthLimitEnforced
R-94-24 robots.txt respected (if configured) — Grabber_RobotsTxtRespected
R-94-25 Same-domain scope enforced — Grabber_SameDomainScopeEnforced
5.5 Production wiring & lifecycle
R-94-26 Be instantiated and subscribed in the production composition root — Grabber_ProductionCompositionRootWired
R-94-27 Subscribe to user invocation event — Grabber_SubscribesToUserInvocation
R-94-28 Master off ⇒ crawler inert, existing behavior — Grabber_MasterOffInert
R-94-29 Unsubscribe on dispose — Grabber_DisposeUnsubscribes
R-94-30 Drive existing pipeline with crawl state — Grabber_DrivesExistingPipeline
5.6 UI
R-94-31 Crawl button displayed — GrabberPanel_CrawlButton
R-94-32 Scope selector (depth/breadth) displayed — GrabberPanel_ScopeSelector
R-94-33 Progress display — GrabberPanel_ProgressDisplay
R-94-34 Results list display — GrabberPanel_ResultsList
R-94-35 Honest-limits text (§2.5) — GrabberPanel_HonestLimits
R-94-36 Master enable/disable toggle — GrabberPanel_MasterToggle
R-94-37 New automation ids only; no rebind (AT-13) — GrabberPanel_At13NewIdsOnly
5.7 Doctor / journal / redaction / guards
R-94-38 Doctor cases name test/confidence/autonomy — Grabber_DoctorCasesHaveTestConfidenceAutonomy
R-94-39 Journal events with required fields — Grabber_JournalEventsRequiredFields
R-94-40 Journal change-only, no per-event flood — Grabber_JournalChangeOnlyNoFlood
R-94-41 Redaction zero secret hits — Grabber_JournalRedactionZeroHits
R-94-42 AT-01 golden maps byte-equal — Grabber_Guards_At01GoldenMapsByteEqual
R-94-43 Preserve factory mem + exact hint — Grabber_Guards_FactoryMemAndExactHint
R-94-44 No new hold reasons, no lane mutation — Grabber_NoHoldReasonsNoLaneMutation
R-94-45 No new crawler engine — Grabber_NoNewCrawlerEngine
R-94-46 No new polling loop — Grabber_NoNewPollingLoop
R-94-47 Default behavior unchanged — Grabber_DefaultBehaviorUnchanged
R-94-48 Never claim unbounded crawl — Grabber_NoUnboundedCrawlClaim
R-94-49 Never claim mid-crawl mutation — Grabber_NoMidCrawlMutationClaim
R-94-50 Never claim automatic crawl — Grabber_NoAutomaticCrawlClaim
§6 — DeskPet DP matrix (20 DPs, per-DP tier + reason)
UI where an affordance exists; API or REAL-ENGINE otherwise with a specific reason. "INJECTED" is a source, never a tier.
DP 01 Crawl button displayed — UI — Affordance exists
DP 02 Scope selector displayed — UI — Affordance exists
DP 03 Progress display — UI — Affordance exists
DP 04 Results list display — UI — Affordance exists
DP 05 Honest-limits text verbatim — UI — Affordance exists
DP 06 Master enable/disable toggle — UI — Affordance exists
DP 07 WIRED-PRODUCTION PROOF (GOV-83-03/G14): shipped app, real site, crawler invoked, real URL extraction via existing path, real download via existing pipeline — REAL-ENGINE — Only shipped composition root + real pipeline integration proves wiring; harness is a fail
DP 08 Real recursive crawl (depth > 1) — REAL-ENGINE — Requires real site
DP 09 Real download of discovered media — REAL-ENGINE — Requires real download
DP 10 Real scope enforcement (depth/breadth) — REAL-ENGINE — Requires real crawl
DP 11 Real stop on user action — REAL-ENGINE — Requires real user action
DP 12 Real robots.txt respect — REAL-ENGINE — Requires real site with robots.txt
DP 13 State persists across restart — API — Controlled restart sequence
DP 14 Default behavior when crawler not invoked — API — Controlled config
DP 15 Master disabled = inert — API — Controlled config
DP 16 No automatic crawl — API — Controlled user-action simulation
DP 17 No mid-crawl mutation — API — Controlled crawl sequence
DP 18 Bounded stress: crawl invocations — API — Injected clock over many events
DP 19 Guards: AT-01 / factory mem / hint / AT-13 — API — Byte/string equality
DP 20 Default behavior unchanged — API — Controlled config comparison
Totals: 6 UI / 6 REAL-ENGINE / 8 API = 20.
§7 — Exchanges (2 required)
Format: claim / manual_check / decision / expected_failure_class / transcript / journal. Oracle independence required.
Pre-run — semantics. Claim: crawl is user-initiated only; no automatic crawl; no mid-crawl mutation; no new crawler engine; depth/breadth bounded.
expected_failure_class: automatic_crawl (secondary mid_crawl_mutation, new_crawler_engine).
manual_check: R-94-09/10/12/19/48 pins + two discriminating cases — (a) site available but no user invocation ⇒ existing behavior applies, no automatic crawl; (b) output downloaded via existing pipeline, no new crawler engine.
Post-run — wiring and integration. Claim: the crawler is instantiated and subscribed in the shipped app; crawling drives the existing URL extraction/download path; no new polling loop occurs.
expected_failure_class: unwired_production_entry_point (secondary new_polling_loop, pipeline_not_driven).
manual_check: DP-07 (shipped composition root + real pipeline integration), DP-18 (0 background polling). A harness-only trace does not satisfy this exchange (G13).
§8 — Journal, Doctor, linter
Events (fields: ts, event, project_id, seed_url, action, reason): grabber.crawl_started, grabber.crawl_stopped, grabber.scope_exhausted, grabber.url_discovered, grabber.download_initiated, grabber.config_changed, grabber.flag_changed, grabber.recovered, grabber.invalid_store. Change-only; no per-event flood.
Doctor cases (test, confidence basis, autonomy default; never auto-fix payload): crawl scope exhausted unexpectedly; download failed; crawler disabled while user expects it; newer store version.
Linter: reuse F10 classes (B14). New class ⇒ CR.
§9 — Soaks
DEFERRED to final integrated validation per AD-82-02 (owner directive, 2026-11-20). No per-task soak gate applies to 0.94. Recorded once as RES-94-01 (DEFERRED-BY-OWNER), rolled into the final system soak. Not waived. The deferral covers soaks only — not §6 functional DPs or UI observation.
Bounded stress required now (ordinary pins/integration, raw counts): 200 invocations ⇒ crawler shown counts, crawls stored, 0 background polling; 200 config edits ⇒ debounce holds, ≤1 publish per settled value, trailing settle once.
§10 — Evidence and report format
docs/evidence/TASK-0.94/RESULTS.md, in order: status line; §0 binding table B1–B20 with anchors + hashes, B11 production composition root explicit; §5 manifest (50 rows, wired/view-model/unit column); §6 DP matrix (20 rows, 6/6/8); §7 exchanges; §9 bounded stress; guards; redaction (explicit pattern list, counts, archived output); counts arithmetic vs 2717 Core + 4 Installer; environment; ledger; G1–G15 attestation; records. Layout mirrors 0.93.
§11 — Definition of done
50/50 pins · 20/20 DPs with tiers/reasons, including DP-07 wired-production · 2/2 exchanges · bounded stress raw counts · guards green · redaction zero hits · Release 0/0 · TRX reconciled, zero baseline loss · §0 binding complete with B11 satisfied in the shipped app · §0.4 encoding clean · CRs resolved or logged · ledger updated · no self-acceptance. Soak deferred per AD-82-02, recorded not waived. Then: posted to reviewer; owner acceptance pending.
End of TASK-0.94-SPEC v1.1.
Implementer notes: (1) Run §0 before feature code; B2/B3 confirm what the existing site-grabber exposes — if it lacks recursive depth/breadth limits, raise CR-94-01. (2) 0.94 is UI integration, not actuation: the moment any path reimplements the crawler engine or adds a new download path, it violates G1/G14 — raise a CR. (3) Build R-94-09/10 (user-initiated only, no auto-crawl) and R-94-19/45 (reuse existing path, no new crawler engine) first — they are the honesty cores.
