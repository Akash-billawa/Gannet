# TASK 0.75 - F8 production wiring (R-74-01) + Conflict Detection Linter (F10) - Completion Report

## Residual ledger (exact closure state)

```
R-72-01 CLOSED (in-process + 30-min wall-clock, DP-73-13)
R-72-02 CLOSED (unit fault subset, DP-73-08/09/10)
R-72-03 CLOSED (code 2, DP-73-09)
R-73-01 FORWARD (V-73 live-swarm stream in progress; NOT closed)
R-73-02 FORWARD (V-73 live-swarm stream in progress; NOT closed)
R-73-03 CLOSED (30-min wall-clock soak, DP-73-13)
R-73-04 CLOSED (MASTER-INDEX/ROADMAP/CHANGELOG)
R-74-01 OPEN (production wiring code in place; live P0 exit gate not yet proven)
R-74-02 OPEN (drift live injection pending)
R-74-03 OPEN (100-torrent periodic-linter soak pending)
R-75-01 OPEN -> live active-torrent GID needed for applied_normalized receipt
```

## Status
**PARTIAL** — Phase P0 production wiring is implemented (real `ChangeOptionAsync`/`GetOptionsAsync` behind `OverrideService.UseRealEngine`), normalization classified as `applied_normalized`, and the complete F10 Linter (10 live rules + 3 stubs, registry/executor/dedupe/UI/badge) is delivered with 58 new pins. Live P0 exit gate is **not** yet closed: the disposable torrent's GID was paused/inactive when applied, so the live receipt came back `engine_error`. Honest record, not inflated.

## Build
- warnings: **0**, errors: **0**
- aria2: 1.37.0; capability probe confirms `50K -> 51200` normalization (real `changeOption`/`getOption`)

## Tests
- Unit: **1477 Core + 4 Installer = 1481** green. New pins: **58**; all §5 names present.
- DeskPet live: Linter panel rendered 5 findings with severity badge (0 Block / 2 Warn / 3 Info); production override panel opened; all remaining DP-75 IDs unit-only/PARTIAL (see `deskpet/DP-75-xx/observed.md`).

## Scope delivered
- [x] Production `OverrideApplier` wiring via real engine (`OverrideService.UseRealEngine`, test double retained)
- [x] `applied_normalized` classification for engine unit normalization (`50K -> 51200`) + store adopts canonical
- [x] Linter domain: rule/finding/context/registry with read-only snapshot
- [x] 10 live rules (remove-control-file, rpc-exposure, tracker-interval, stop-timeout-magnets, falloc-legacy-fs, falloc-privilege, implicit-seed-ratio, path-apply-intent, value-normalization, pause-metadata-magnet)
- [x] 3 forward-reference stubs (F23 / F2 / F4-F9) visible as Info findings
- [x] Linter executor (on-demand + 300 s periodic) + dedupe + dismissal TTL + journal kinds
- [x] Linter panel (F8) with severity chips, evidence, suggested action, badge; no auto-fix
- [x] Evidence tree + 12 `observed.md`

## Decisions and deviations
- Shortcut is **F8** (F4/F5 swallowed/bound; F6/F7/F9 assigned). Recorded.
- Production engine call is real; the live apply used a paused/inactive torrent GID in this disposable run, yielding `engine_error`. No production behavior was faked. R-74-01 remains OPEN until an active-GID re-run passes.
- Linter context in the Shell uses a conservative capability snapshot; full live config/filesystem probes are unit-tested with injected values.
- V-73 remains FORWARD; R-73-01/02 not closed here.
- No Git operations; production `%LOCALAPPDATA%\Gannet` untouched; only disposable profiles.

## Residual risks and forward references
- R-75-01: active-torrent live GID for normalization receipt.
- R-74-01/02/03 OPEN (P0 exit gate, live drift injection, 30-min linter soak).
- R-73-01/02 FORWARD to V-73.

## Evidence
- `docs/specs/TASK-0.75-SPEC.md`, `build/`, `unit-tests/task075-tests.log`
- `deskpet/DP-75-01…DP-75-12/{action,expected,observed}.md` + screenshots
- `journal-samples/observer-journal.db`

## Handshake
TASK 0.75 **PARTIAL** — posted to DeepSeek; P0 exit gate conditions remain open. Loop continues; no new task number until confirmed.
