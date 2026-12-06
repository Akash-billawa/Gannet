# TASK 0.84 — §0 binding table (B1–B25)

Hash manifest: `build/binding-hashes.txt` (37 files, full 64-hex SHA256, current-only). Table below
uses full hashes from that file.

| # | Anchor | Confirmed shape | SHA256 (from binding-hashes.txt) |
|---|---|---|---|
| B1 | FEATURE-ID-LEGEND.md:28,44,47-50 | F25 namespace A (Watchdog, C1-spec 0.81 naming); 3-way collision recorded; PANEL-WATCHDOG free | (see manifest) |
| B2 | TorrentSettings.cs:178; TorrentLiveOptions.cs:70; OptionClassification.cs:23-27,118; TorrentSharedVocabulary.cs:112-120; golden :36 | bt-max-peers default **55**, live via changeOption; bundled 1.37.0 readback bt-max-peers=55 | (manifest) |
| B3 | TorrentSettings.cs:179; golden :38 | bt-request-peer-speed-limit default 50K→51200 on bundled 1.37.0. Honesty: causal wording only in spec, not independently re-proven | (manifest) |
| B4 | No .cc/.cpp in repo; aria2c.exe binaries only; R-77-03 DP-77-01:7 | **UNVERIFIABLE from repo** — no bundled C++ source; R-77-03 precedent of bundle divergence; honest residual R-84-05 | n/a |
| B5 | OptionClassification.cs:61-89 | AllGlobalOptions has NO global connection option; budget is Gannet policy | (manifest) |
| B6 | ObserverPollScheduler.cs:10-19; TorrentSharedVocabulary.cs:94-98,145-150 | connections key present, per-torrent read, cadence 1500/5000 ms, no new polling | (manifest) |
| B7 | repo-wide grep WorkingSet64/PrivateMemorySize → zero matches | **GO/NO-GO: NO provider** → memory ladder ships DISABLED-AND-DISCLOSED (§2.4); workingSetBytes=Unknown (never zero/healthy); pins R-84-12/17; DP-13 Unknown-path | n/a |
| B8 | Aria2Engine.cs:289-291; spec 0.78:27/0.83:125 | getOption omits unset; unset→55 default-derived vs read-failure→Unknown distinction is F25's job | (manifest) |
| B9 | ICapContributorProvider.cs:7-12; CapContributor.cs:7-15; ContributionSemantics.cs:5-17; ContributorPriorityClass.cs:3 | SOFT=2; 0=no contribution; contributor API | (manifest) |
| B10 | CapResolver.cs:88-143 | min-of-constraints, HARD ceiling, SOFT only lowers, priority tie-break | (manifest) |
| B11 | SettingsService.cs:32-37,61-95,101-125,329-333; CapApplyService.cs:21-46; ResolverFeatureFlags.cs:6; SharedAria2Engine.cs:374-377 | C1 chain LIVE (Q-82-12 holds): OnEffectiveCapsChanged + 1s tick gated by UseCapResolver(default true) → CapApplyService → Gate → GlobalApplier + readback; TryGet default Torrent | (manifest) |
| B12 | CapResolver.cs:118-143 (exact code quoted in subagent report) | **GO — no CR-84-01**: -j ignore is SourceId.Contains("latency")-specific; watchdog.f25 not excluded, can lower -j | (manifest) |
| B13 | SettingsService.cs ctor :39-95 (wiring point); ObserverPollScheduler.cs:17-19 / TorrentObserver.OnPoll :47-55 (cadence); publish :86,101-125 | **Production root identified**: instantiate + CapsResolver.Register in SettingsService ctor; driven by Observer cadence (no new timer); publish via ContributionChanged→OnEffectiveCapsChanged→1s tick→CapApplyService. No watchdog exists yet → DP-09 must prove in shipped app (GOV-83-03/G14) | (manifest) |
| B14 | TorrentActionGatePolicy.cs:10-72 | Gate surface; watchdog makes zero direct calls (R-84-48) | (manifest) |
| B15 | TorrentSharedVocabulary.cs:14-30; TorrentLaneManager.cs | 14 hold reasons (ResourceBudgetHold=7 exists); no additions, no lane mutation | (manifest) |
| B16 | TorrentSharedVocabulary.cs:109-120; OptionClassification.cs:23-36; TorrentLiveOptions.cs:38-73 | 6 live per-torrent options; watchdog writes none (N4) | (manifest) |
| B17 | ScheduleStore.cs:26-112; JournalRedactor.cs:11-71 | versioned atomic write + redaction pattern reusable | (manifest) |
| B18 | TorrentJournal.cs:38-83; JournalEvent.cs:134-153; JournalRetention.cs:9-40 | WAL append, idempotency-key dedupe (edge-triggered pattern), retention | (manifest) |
| B19 | LinterRegistry.cs, LinterRules.cs, LinterDomain.cs:63 | F7/F9 classes reuse; new class ⇒ CR | (manifest) |
| B20 | TorrentSharedVocabulary.cs:126-140 (line 137) | F25 in Phase 6 "Security/VPN/Scanner/Resource Budget"; deps satisfied | (manifest) |
| B21 | TorrentGoldenOptionMapTests.cs:25-58; TorrentWarningCopyHelper.cs:19; SettingsDialog.xaml:1433,1437; ConfirmDeleteDialog.cs:55,202,298 | AT-01 golden verbatim; exact hint verbatim; AT-13 ids (add new only) | (manifest) |
| B22 | TASK-0.83/RESULTS.md:112,132; MASTER-INDEX.md:20 | Baseline 2011 Core + 4 Installer, zero baseline loss; target 2011+64+Δ=N | (manifest) |
| B23 | TASK-0.82/qwen/final-classification.txt:5,30; TASK-0.83/qwen/final-classification.txt:34-42 | AD-82-02 + GOV-83-03 verbatim | (manifest) |
| B24 | SchedulerCapContributor.cs:7-11,59-71; RulesContributor.cs | contributor patterns: ordered fall-through, withdrawal by re-evaluation, ExpiresAt belt-and-braces | (manifest) |
| B25 | TASK-0.84-SPEC.md §0.4 | encoding scan 0 hits, U+FFFD=0 | (manifest) |

## Go/no-go verdicts
- **B7 NO-GO for memory ladder enabled** → ships disabled-and-disclosed (§2.4). Honest, no CR.
- **B12 GO, no CR-84-01.** Latency-ignore is contributor-id-specific.
- **B4 UNVERIFIABLE from repo** → honest residual R-84-05, behaviour-only check (R-77-03 precedent). Do not inherit master's finding as source-confirmed.
- **B13 concrete wiring point** in SettingsService ctor; DP-09 must prove in shipped app (GOV-83-03/G14).

## Spec inconsistency to raise at §0 acceptance (not self-adjudicated)
§9 names the soak deferral "R-84-01 DEFERRED-BY-OWNER", but §5 R-84-01 is the config round-trip pin
(Watchdog_Config_RoundTripsAllFields) — a residual/requirement ID collision. Recommend the reviewer
rename the soak residual (e.g. R-84-SOAK or R-84-R1) at v1.1. Not blocking; flagged for adjudication.

## CR list
None raised. CR-84-01 not needed (B12 GO). B4 residual R-84-05 to be recorded (not a CR).
