# DP-98-08 — Real bounded duration enforcement

- Verdict: **PROVEN** · Tier: `REAL-ENGINE` · Composition qualifier: `shipped` · Measurement kind: `measured+readback`
- Captured UTC: `2026-11-22T23:56:31.5220220Z` (A) / `2026-11-22T23:59:18.7530373Z` (B)
- Raw witnesses: `deskpet/raw/scenario-A-report.json`, `deskpet/raw/scenario-B-report.json`

## Measured (verbatim from reports)

Scenario A — forced Core duration predicate, workload NOT reached:

```json
"ARG_DURATION_MIN": 0.05,
"BOUND_DURATION_MIN": 0.05,
"RUN_B_DRIVEN_EVENTS": 10,
"RUN_B_WORKLOAD_TARGET": 200,
"RUN_B_WORKLOAD_REACHED": false,
"RUN_B_DURATION_REACHED_NOW": false,
"RUN_B_DURATION_REACHED_FORCED": true,
"RUN_B_STOP_REASON": "duration_reached",
"RUN_B_EVENTS_PROCESSED": 10,
"RUN_B_MATRIX_ROWS": 16,
"BOUNDS_ENFORCED_WITH_READBACK": true
```

Scenario B — real elapsed-time bound fires first against a 5000-event workload:

```json
"ARG_WORKLOAD": 5000,
"ARG_DURATION_MIN": 0.01,
"BOUND_WORKLOAD": 5000,
"BOUND_DURATION_MIN": 0.01,
"RUN_A_DRIVEN_EVENTS": 4285,
"RUN_A_ELAPSED_MIN": 0.010161646666666666,
"RUN_A_DURATION_BOUND_MIN": 0.01,
"RUN_A_WORKLOAD_TARGET": 5000,
"RUN_A_EVENT_COUNT": 4285,
"RUN_A_WORKLOAD_REACHED": false,
"RUN_A_DURATION_REACHED_NOW": false,
"RUN_A_DURATION_REACHED_FORCED": true,
"RUN_A_STOP_REASON": "duration_reached",
"RUN_A_EVENTS_PROCESSED": 4285,
"BOUNDS_ENFORCED_WITH_READBACK": true
```

`BOUND_CLAMP_DISCLOSURE` (verbatim): "Workload bounded to [1,5000] and wall-clock duration bounded to [0.01,5] minutes. The loop breaks on EITHER workload completion OR elapsed duration; no sleep, no timer, no unbounded run."

## Readback

- Scenario B `RUN_A_ELAPSED_MIN = 0.010161646666666666` is a `Stopwatch` measurement taken inside the shipped app; it is strictly greater than the 0.01-minute bound and the loop stopped at 4285 of 5000 events. This is a real time-progression readback, not a fabricated predicate.
- Both reports carry `JOURNAL_KIND_COUNTS.soak_duration_reached = 1` and stop reason `duration_reached` from the completed Core run (on-disk journal under each disposable profile).
- `RUN_A_DURATION_REACHED_FORCED` is measured by calling the shipped Core predicate with `startedAt.AddMinutes(MaxDurationMinutes + 1)` — a forced predicate, labelled as such.

## Reason

Two independent duration proofs were captured. (1) The shipped Core `DurationReached` predicate returns true under a forced future timestamp while the workload is NOT reached, and the run completes with `duration_reached` (both scenarios). (2) Scenario B exercised a genuine elapsed-time break: the harness bound of 0.01 min was exceeded (0.01016 min measured) before the 5000-event workload could complete, so 4285 events were processed and the stop reason was `duration_reached`.

**Honest limit:** the shipped config's `MaxDurationMinutes` is 30 and was NOT reached in real time (`RUN_A_DURATION_REACHED_NOW = false`). The real elapsed-time bound that fired in scenario B is the harness smoke duration switch (0.01 min), not the 30-minute shipped config value. Both are bounded; neither is an unbounded 24h run. `INJECTED_SOURCE` covers only the injected workload/duration values; the elapsed time, event count, predicate result and stop reason are measured. Owner acceptance pending; no self-acceptance.
