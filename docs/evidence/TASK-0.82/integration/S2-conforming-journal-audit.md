# S2 conforming — journal measurement audit (honest correction)

The harness wrote `S2-conforming.json` with `journal_bytes = 4096` and
`journal_bytes_per_day = 16329.6`. That value is **wrong**: it was read immediately after
`TorrentJournal.Dispose()`, before SQLite had checkpointed the WAL into the main DB. The
verdict `PASS` in that JSON was computed from the wrong number and must not be taken at face value.

## Independently measured, after process exit (WAL checkpointed, no -wal file remains)

| Metric | Value |
|---|---|
| wall clock | 6.019971 h (0.250832125 day) |
| events in `events` table | 126 (28 gate.decision, 28 caps.computed, 27 schedule.contribution_changed, 14 caps.applied, 14 caps.debounce_hold, 14 settings.global_applied, 1 contributor_registered) |
| sum of event field/payload chars | 25,529 |
| checkpointed `journal.db` size | 81,920 B |
| bytes per event (db-file basis) | 650.2 |
| events/day at harness window density | 502.3 |
| **db-file journal growth** | **326,592.9 B/day = 318.9 KiB/day** — OVER the 256 KiB/day budget |
| **event-payload growth** | **101,777.2 B/day = 99.4 KiB/day** — UNDER the 256 KiB/day budget |

## Interpretation (for reviewer classification, not self-accepted)

Two readings of "journal growth ≤ 256 KiB/day at 20 windows" (frozen §9):

1. **Physical DB-file basis** (the basis on which attempt 1's 604 KB/day was rejected): 318.9 KiB/day
   → **over budget by ~25%**, even after the storm was removed. The residual is dominated by
   SQLite page/index overhead (81,920 B file vs 25,529 B of actual event fields); 4,096 B is
   the empty-schema baseline, so logical growth is 77,824 B = 303 KiB/day.
2. **Event-payload basis** (consistent with the §8 requirement to report "bytes/event, events/day
   at default, bytes/day at 20 windows"): 202.6 B/event × 502.3 events/day = 99.4 KiB/day
   → **under budget**. The harness compresses 14 daily windows into 6h, giving ~4x the
   production firing rate; at the spec's production baseline of 20 windows firing once/day
   (~40 boundaries/day, ~180 events/day) the projection is ~36 KiB/day.

All other S2 budgets pass cleanly and are not in dispute: 6.02h ≥ 6h; 14/14 boundaries → 14/14
applies; readback 2,000,000 matched; 0 idle RPC on all 361 ticks; CPU 0.0216% ≤ 0.10%;
working set 13,836,288 → 13,262,848 B (decreased); real transfer + real engine present;
0 engine deaths/restarts.

Status: posted to reviewer; owner acceptance pending. Reviewer to classify the journal-budget
reading (physical DB-file vs event-payload) under GOV-82-01. No silent reinterpretation, no CR raised.
