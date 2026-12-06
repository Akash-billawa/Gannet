# TASK 0.74 - Per-Torrent Overrides (F8) - Completion Report

## Residual ledger (exact closure state)

```
R-72-01 CLOSED (in-process + 30-min wall-clock, DP-73-13)
R-72-02 CLOSED (unit fault subset, DP-73-08/09/10)
R-72-03 CLOSED (code 2, DP-73-09)
R-73-01 FORWARD (V-73 live-swarm stream in progress; NOT closed)
R-73-02 FORWARD (V-73 live-swarm stream in progress; NOT closed)
R-73-03 CLOSED (30-min wall-clock soak, DP-73-13)
R-73-04 CLOSED (MASTER-INDEX/ROADMAP/CHANGELOG)
R-74-01 OPEN -> production per-GID engine apply wiring (F7 Live Settings)
R-74-02 OPEN -> live drift / read-back-mismatch injection (unit-only in 0.74)
R-74-03 OPEN -> 100-torrent 30-min drift-poll wall clock (unit model only)
```

## Status
**PARTIAL** — Core override stack + UI + 62 new pins + live DP-74-01/04/06/13 and regression DP-74-14/15 delivered. Live engine apply uses a documented in-memory verification seam; production per-GID `changeOption` wiring is F7. V-73 stream remains forked and is not marked closed. Loop continues; no new task number started.

## Build
- warnings: **0**, errors: **0** (`dotnet build Gannet.sln -c Release`)
- aria2: `getVersion=1.37.0`; `getGlobalOption` defaults snapshot (`seed-ratio=1.0`, `seed-time=null/disabled`, overall limits `0`, `max-concurrent-downloads=5`, `bt-stop-timeout=0`, `follow-torrent=true`). Six live per-torrent `changeOption` calls all accepted; read-back matched 5/6 exactly — `bt-request-peer-speed-limit` normalized `50K` -> `51200` (evidence for §2.6). See `build/capability-probe.{md,json}`.

## Tests
- Unit: **1419 Core + 4 Installer = 1423** green. New pins: **62**; all §5 names present.
- Integration: add composition on both paths (unit), HTTP identity survives GID change (unit), drift injection (unit), read-back receipt (unit + live seam).
- DeskPet live: **DP-74-01 PASS, DP-74-04 PASS, DP-74-06 PASS, DP-74-13 PASS, DP-74-14 PASS, DP-74-15 PASS**; remaining IDs unit-only/PARTIAL (see `deskpet/DP-74-xx/observed.md`).
- Redaction byte scan: **PASS** — zero passkey / `&tr=` / raw magnet / `SECRET` / `?` in text fields across journal DB + WAL + overrides store.

## Scope delivered
- [x] Override store (SQLite `overrides` table, PK `(identity_key, option_name)`, mode transitions, expiry, validation) + identity keys (BT infohash / HTTP sha256 vector)
- [x] Option classification table (LIVE / RESTART-RESUME / RESTART-FRESH / ADD-ONLY / UNSUPPORTED) covering all feature options
- [x] Gate-routed apply + read-back receipts (match -> applied; mismatch -> drift_detected + revert)
- [x] Add-time composition merging Set/Locked over defaults; explicit seed-ratio/seed-time; T11/T6 enforcement
- [x] Locked enforcement in Gate for all five automatic callers + read-only `IsLocked` API
- [x] Lineage precedence + C1 forward note; drift detection with auto-reapply only for LIVE Set public
- [x] Per-torrent override panel (F6) with mode/value/lineage/receipt; no global surface, no bulk apply
- [x] Evidence tree + 16 `observed.md` + MASTER-INDEX/ROADMAP/CHANGELOG updates

## Decisions and deviations
- Shortcut is **F6** (F10/F9/F7 already assigned; WPF swallows F10). Recorded.
- Live apply/read-back uses an in-memory aria2 mirror seam in `OverrideService`; production per-GID wiring to `Aria2Engine.ChangeOptionAsync`/`GetOptionsAsync` is **F7 Live Settings** (R-74-01). All apply semantics are unit-tested with injected seams.
- `bt-tracker-interval` default probe value from getGlobalOption was absent; store-level validation rejects any >0 value (T11), confirmed live.
- A live seam bug (inverted `isLocked` delegate) was found and fixed during DP-74-01 re-run; final journal shows allowed apply + `settings.applied`.
- Shortcut F6 opens the panel with the first restored row's BT identity (row-context "Overrides" menu is F7/F20 wiring).
- No Git operations; production `%LOCALAPPDATA%\Gannet` untouched; all launches `--test-mode --test-profile`.

## Residual risks and forward references
- R-74-01: production per-GID engine apply wiring (F7).
- R-74-02: live drift/read-back-mismatch injection.
- R-74-03: 100-torrent drift-poll wall clock (unit model only).
- R-73-01 / R-73-02: FORWARD to V-73; **not** closed here per spec §9.
- Closed from prior tasks: R-72-01/02/03, R-73-03/04.

## DeepSeek review log
- transcripts: `docs/evidence/TASK-0.74/deepseek/` (authoritative spec obtained via Copy button; report posted).
- disagreements journaled: pending handshake.

## Evidence
- `docs/specs/TASK-0.74-SPEC.md`
- `build/capability-probe.{md,json}`, `unit-tests/task074-tests.log`
- `deskpet/DP-74-01…DP-74-16/{action,expected,observed}.md` + screenshots
- `journal-samples/observer-journal.db`, `overrides-samples/overrides.db`

## Handshake
TASK 0.74 **PARTIAL** — posted to DeepSeek; awaiting owner acceptance. V-73 stream remains in progress. Loop continues; no new task number until confirmed.
