# TASK 0.84 — API DP evidence mapping (DP-19..DP-26)

All pins below are `[Fact]` methods in `src/Gannet.Core.Tests/Watchdog/Task084WatchdogTests.cs` (40 Core)
and `Task084IntegrationTests.cs` (24 Integration). Full run: **64/64 pass**, Core 2075/2075, Installer 4/4,
Release 0/0 (see `RESULTS.md`). Raw counts for DP-24 are in `integration/Q84-stress-S{1,2,3}.json`.

| DP | Claim (spec §6) | Covering pin(s) | Tier | Verdict |
|----|-----------------|-----------------|------|---------|
| 19 | Ladder/hysteresis/dwell determinism | `Watchdog_EvaluatorIsPureDeterministic`, `Watchdog_StaleHoldThenRelease` | API (injected clock/state) | PASS |
| 20 | Unknown ⇒ never Healthy; Degraded/NotProtecting | `Watchdog_UnknownNeverHealthy` (R-84-11), `Watchdog_WorkingSetUnknownDegrades` (R-84-12), `Watchdog_PerSignalHealthReported` (R-84-16), `Watchdog_NoHealthyWithMissingCoverage` (R-84-17) | API (controlled provider absence) | PASS |
| 21 | Stale hold-then-release | `Watchdog_StaleHoldThenRelease` | API (injected snapshot aging) | PASS |
| 22 | Unset peer default 55 vs read-failure Unknown | `Watchdog_UnsetPeerDefaultVsReadFailureUnknown` | API (controlled read failure) | PASS |
| 23 | Over-subscription advisory without brake | `Watchdog_OverSubscriptionAdvisoryOnly`, `Watchdog_PressureUsesObservedNotNominal` | API (static config analysis) | PASS |
| 24 | Bounded stress: jitter, transitions, journal counts | `Watchdog_JitterTransitionsBounded`, `Watchdog_JournalChangeOnlyNoFlood` + `integration/Q84-stress-S1.json`, `Q84-stress-S2.json`, `Q84-stress-S3.json` | API (injected clock over many evaluations) | PASS |
| 25 | Redaction byte scan | `Watchdog_JournalRedactionZeroHits` | API (byte-level, no affordance) | PASS (0 hits, explicit pattern list in pin) |
| 26 | Guards: AT-01 / factory mem / hint / AT-13 | `Watchdog_Guards_At01GoldenMapsByteEqual`, `Watchdog_Guards_FactoryMemAndExactHint`, `Watchdog_Guards_At13NoAutomationIdRebound` | API (byte- and string-equality assertions) | PASS |

DP-24 raw counts (independent expected bounds where stated):
- S1: 500 evals, 420/360 oscillation, level transitions **0** (independent bound 2), journal events **0**, RPC **0** (structural).
- S2: 200 rapid config edits, rapid-phase emits **0**, debounce-hold events **200**, trailing-settle emits **1**, applies per settled value **1**, final value persisted + read back.**PASS**
- S3: 200 evals Available→Unknown→Available, status transitions **134**, journal events **67**, Healthy-while-Unknown **0**. **PASS**
