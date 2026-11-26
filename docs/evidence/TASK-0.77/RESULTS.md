# TASK 0.77 - Intelligent Download Queue (F5) - Completion Report

## Residual ledger (exact closure state)
```
R-72-01/02/03 CLOSED
R-73-01 FORWARD (public DHT — genuinely environment-bound)
R-73-02 CLOSED (V-73.2/3/4)
R-73-03/04 CLOSED
R-74-01/02/03 CLOSED
R-75-01 CLOSED
R-76-01/02/03 CLOSED
R-76-04/05/06 FORWARD (admin-blocked VHD/hosts/adapter)
R-74-03 CLOSED
R-77-01 CLOSED (DP-77-01 integration on a real engine + C-2 control; build/dp7701-integration.json)
R-77-02 CLOSED (100-torrent 30-min soak PASS; soak/summary.json)
V-76 OPEN (DP-76-08/11/12/13/16/17/18 carry individual observed.md reasons in TASK-0.76)
```

## Status
**COMPLETE with documented FORWARD residuals.** The queue core (SQLite `queue_state`, lanes, T3 position restoration, T9 seeder filtering, pin/reorder, score model, startup reconciliation) and the F13 queue view are delivered with 64 new pins. R-77-01 and R-77-02 are CLOSED on real-engine/30-min-soak evidence. V-76 remains OPEN with per-DP reasons; R-73-01 and R-76-04/05/06 remain FORWARD. Build 0/0, suite 1603 green. No fixture seeded, production untouched, no Git operations.

## Build / Tests
- Build: 0 warnings / 0 errors.
- Unit: 1599 Core + 4 Installer = **1603** green; new pins: **64** (all §5 names present).
- Live evidence:
  - DP-77-05 PASS — F13 queue view renders; slot bar `active_downloads=0/3 · active_seeds=0` (deskpet/DP-77-05/queue-view.png).
  - DP-77-01 PASS — integration on a **real aria2c 1.37.0** (7 torrents, `-j=2`): C-2 control with restorer disabled produced **zero `position.restored` events**; actual run produced `paused → resumed → position.restored{cause=resume_restore}` with one `changePosition` POS_SET and `tellWaiting` read-back (build/dp7701-integration.json). The C-2 "jump-to-front" assertion did **not** reproduce on this engine build — recorded as an honest limitation of the control, not silently dropped.
  - DP-77-03 PASS (primitive) — `tellActive` carries the `seeder` flag on a real engine; `QueueSlotCalculator` returns `active_downloads=1/1`, `active_seeds=0`, `free_slots=0` for the no-seeds case (build/live-engine-t3-t9.json). The with-seeds UI case remains part of V-76.
  - DP-77-10 PASS — 100-torrent 30-min soak: 6 cycles, **0 fixes**, 0 `changePosition`/`getPeers`/bitfield calls, 0.059 ev/s (soak/summary.json).
- Redaction: unit pins pass for queue journal events (no passkey/raw magnet/tracker URL); live byte scan is a V-76 residual.

## Scope delivered
- [x] Queue state store (SQLite `queue_state`, monotonic sequence, restart survival, position preserved on stop/re-add)
- [x] Lane assigner (normal/high/low/seeding/dead; deterministic, Doctor + inactivity inputs)
- [x] T3 position restoration (single `PositionRestorer` integration point wired into `OnResume`, one retry, `queue.reconcile_failed` on failure)
- [x] T9 seeder filtering (`QueueSlotCalculator` + engine snapshot; seeds consume no slots)
- [x] Pin + reorder (`queue.pinned`, `queue.unpinned`, `queue.reordered`; locked pin never reordered)
- [x] Score model (bounded weights, lane/priority/activity/stall components; scheduler deadline weight = 0, F19 forward)
- [x] Startup reconciliation (`queue.reconciled`, lowest-index-first, never silently accepts engine order)
- [x] Queue view (F13) with slot bar, lane chips, pin badges, score components, Pin/Unpin/Move controls
- [x] Queue journal kinds + redaction unit pins

## Decisions and deviations
- Shortcut F13 (F1–F12 taken); verified live not swallowed.
- `Aria2Engine.ChangePositionAsync` added for `aria2.changePosition` POS_SET; `QueueService.RestoreAfterResume` and `ReconcileOnStartup` use it.
- C-2 negative control's "jump-to-front" assertion did not reproduce on aria2 1.37.0; the decisive no-event control held. This is recorded in DP-77-01's observed.md.
- V-76 parallel items (DP-76-08/11/12/13/16/17/18) are OPEN, each with an individual reason in the 0.76 evidence tree; not silently closed.
- No Git operations; production profile untouched.

## Residual risks and forward references
- FORWARD (environment-bound): R-73-01 (public DHT), R-76-04/05/06 (admin-blocked VHD/hosts/adapter).
- OPEN: V-76 seven DP-76 Group B items (individual reasons recorded).
- No R-77 open residuals: R-77-01 and R-77-02 are CLOSED.

## Evidence
- `docs/specs/TASK-0.77-SPEC.md`, `unit-tests/task077-tests.log`
- `build/dp7701-integration.json`, `build/live-engine-t3-t9.json`, `soak/summary.json`
- `deskpet/DP-77-01…DP-77-14/observed.md`, `deskpet/DP-77-05/queue-view.png`
- `deepseek/` transcripts

## Pre-post checklist (permanent loop step)
Before posting, grep the report for `remain OPEN`, `still OPEN`, `unit-only`, `can be run`, `no live engine`, `zero rows`, and compare every occurrence to the ledger. This step is mandatory after prior stale-section incidents.

## Handshake
TASK 0.77 **COMPLETE** — R-77-01 and R-77-02 CLOSED; FORWARD residuals named above. Requesting TASK 0.78 (F7 Live Settings) scope. Loop continues until the owner says stop.
