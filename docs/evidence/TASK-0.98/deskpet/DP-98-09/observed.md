# DP-98-09 — Real workload completion enforcement

- Verdict: **PROVEN** · Tier: `REAL-ENGINE` · Composition qualifier: `shipped` · Measurement kind: `measured+readback`
- Captured UTC: `2026-11-22T23:56:31.5220220Z`
- Raw witnesses: `deskpet/raw/scenario-A-report.json`, `deskpet/raw/scenario-A-speedgraph-anchor.json`, `deskpet/raw/deskpet-uia-observations.json`

## Measured (verbatim from scenario-A report)

```json
"ARG_WORKLOAD": 200,
"BOUND_WORKLOAD": 200,
"RUN_A_DRIVER_CALLS": 1,
"RUN_A_DRIVEN_EVENTS": 200,
"RUN_A_WORKLOAD_TARGET": 200,
"RUN_A_EVENT_COUNT": 200,
"RUN_A_WORKLOAD_REACHED": true,
"RUN_A_STOP_REASON": "workload_completed",
"RUN_A_EVENTS_PROCESSED": 200,
"RUN_A_MATRIX_ROWS": 16,
"JOURNAL_KIND_COUNTS": {
  "soak_started": 2,
  "soak_completed": 0,
  "soak_duration_reached": 1,
  "soak_workload_completed": 1,
  "soak_matrix_generated": 2,
  "soak_config_changed": 2,
  "soak_flag_changed": 0,
  "soak_recovered": 0,
  "soak_invalid_store": 0
},
"JOURNAL_EMISSION_COUNT": 217,
"ANCHOR_HOOK_DONE": true,
"ANCHOR_SAMPLE_COUNT_DELTA": 1,
"BOUNDS_ENFORCED_WITH_READBACK": true
```

`INJECTED_SOURCE` (verbatim): "INJECTED_SOURCE (source label only, never a tier): (1) the smoke generates harness event ids 'soak-smoke:<run>:<n>' and rotates journal kinds from the frozen SoakFacts.JournalKinds; (2) the shipped SpeedGraphSmoke anchor formats an injected bytes-per-second VALUE into a shipped-style SpeedText string. No engine, stream or torrent state is fabricated — the SoakService records real events into the real TorrentJournal, and the anchor drives a real DownloadRow.PropertyChanged(\"SpeedText\") through the shipped parser/recorder."

## Readback

- `RUN_A_EVENT_COUNT = RUN_A_DRIVEN_EVENTS = RUN_A_EVENTS_PROCESSED = RUN_A_WORKLOAD_TARGET = 200` — four independent readbacks of the same real event total from the shipped `SoakService`.
- `JOURNAL_KIND_COUNTS.soak_workload_completed = 1` and `JOURNAL_EMISSION_COUNT = 217` are measured from the real `TorrentJournal` in the disposable profile (on-disk `journal\\observer-journal.db`, see `fs-confinement-readback.json`).
- DeskPet foreground UIA (`snap_375`, `snap_378`) observed the matrix list filled with the 16 RES rows after the run; the panel is a real UI consumer of the completion event.

## Reason

The 200-event workload completed through the shipped `SoakHost.ProcessEvent -> SoakService.ProcessEvent -> TorrentJournal` path: the Core `WorkloadReached()` predicate returned true at exactly 200/200 events, the completion reason was `workload_completed`, and the real journal recorded one `soak.workload_completed` emission. The injected values are only the harness event ids/kinds and the anchor bps sample; the counting, predicate, completion and journal emission are shipped code. No fabricated engine, stream or torrent state. Owner acceptance pending; no self-acceptance.
