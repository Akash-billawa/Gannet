# DP-98-12 — No new polling in production code

- Verdict: **PROVEN** · Tier: `REAL-ENGINE` · Composition qualifier: `shipped` · Measurement kind: `measured+readback`
- Captured UTC: `2026-11-22T23:56:31.5220220Z` (A) / `2026-11-23T00:02:00Z` (static checks)
- Raw witnesses: `deskpet/raw/static-source-checks.json`, `deskpet/raw/scenario-A-report.json`, `deskpet/raw/scenario-B-report.json`, `deskpet/raw/fs-confinement-readback.json`

## Measured (verbatim from reports)

```json
"NEW_TIMER_FIELD_COUNT": 0,
"SOAK_DELEGATE_SUBSCRIBER_COUNT": 1,
"NO_TIMER": true,
"NO_NEW_POLLING_LOOP": true,
"NO_UNBOUNDED_24H_RUN": true
```

## Readback (static source + process trace)

- `src/Gannet.Core/SoakHarness` — zero hits for `Timer|DispatcherTimer|PeriodicTimer|Task.Delay`.
- `src/Gannet.Shell/SoakHost.cs` and `src/Gannet.Shell/Views/SoakPanel.xaml.cs` — zero hits for the same pattern.
- `src/Gannet.Shell/SoakSmoke.cs` — zero timer constructs; only `Stopwatch.StartNew()` (lines 155, 290) for elapsed-time bound measurement and a reflection name scan (line 389) implementing `NEW_TIMER_FIELD_COUNT`.
- Runtime reflection readback inside the shipped app: `NEW_TIMER_FIELD_COUNT = 0` in both scenarios (types inspected: `SoakHost`, `SoakService`, `Gannet.Shell.Views.SoakPanel`).
- `SOAK_DELEGATE_SUBSCRIBER_COUNT = 1` — the shipped static invocation edge has exactly one consumer (`MainWindow.OnSoakInvocationRequested`).
- Process trace: both agent-started processes (PIDs 47488, 41568) exited gracefully; `remaining_agent_q98_processes = 0`. The journal counts in each report equal exactly the measured run totals, with no post-run growth attributable to a new polling loop.

## Pre-existing timers disclosed (not added by 0.98)

`DispatcherTimer` usage already exists across the Shell and is unchanged by this task, e.g. `MainWindow.xaml.cs:210` `_refreshTimer` (250 ms), `:212` `_offlineRewriteTimer`, `:214` `_scheduleClockTimer`, `:223` `_speedScheduleTimer`, `CompletionActionDispatcher.cs:99` guarded 500 ms claim/deliver loop, `GrabberScheduler.cs:48`, `QueueScheduler.cs:47`, plus dialog/toast/clipboard timers. None is in a soak type; none was created or modified by 0.98. Verbatim excerpts are in `deskpet/raw/static-source-checks.json`.

## Reason

No `Timer`, `DispatcherTimer`, `PeriodicTimer` or `Task.Delay` exists on any soak type, in source or in the runtime reflection readback. The soak is harness-controlled and event-driven; its only timing primitive is a `Stopwatch` used to cap a bounded `for` loop that also breaks on workload completion. The single static-edge subscriber is the shipped `MainWindow` handler. Pre-existing Shell timers are disclosed and unchanged. No background polling process from this evidence run remains. Owner acceptance pending; no self-acceptance.
