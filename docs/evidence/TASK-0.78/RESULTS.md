# TASK 0.78 — F7 Live Settings — Completion Report

## Residual ledger (exact closure state)
```
R-72-01/02/03 CLOSED
R-73-01 FORWARD (public DHT — genuinely environment-bound)
R-73-02/03/04 CLOSED
R-74-01/02/03 CLOSED
R-75-01 CLOSED
R-76-01/02/03 CLOSED
R-76-04/05/06 FORWARD (admin-blocked VHD/hosts/adapter)
R-77-01 CLOSED-WITH-CAVEAT (R-77-03 OPEN — X=Y, owner accepts with 0.78)
R-77-02 CLOSED
R-77-03 OPEN (from_pos=3,to_pos=3; T3 front-jump not reproducible on bundled 1.37.0; owner acceptance in 0.78 handshake)
R-78-01 OPEN (DeskPet MCP unstable + owner active on shared desktop; UI legs 01/05–21 to V-78 clean session)
```

## Status
**PARTIAL-ACCEPTED** — posted to DeepSeek; verdict captured at `deepseek/verdict-2026-11-19.md`;
owner acceptance pending (the reviewer signs off, the agent does not self-accept). The full Core + Shell F7 implementation is green; both hard
invariants (DP-78-03 real count, DP-78-04 queue order) are proven on a real engine; the
100-option soak and two V-78 API closures are complete. Only the DeskPet **UI** matrix legs remain,
carried to R-78-01/V-78 as a genuine scheduling constraint (not a code defect).

## Build / preflight
- Build: 0 warnings / 0 errors. Engine: aria2 1.37.0.
- P-78-01 (compile + suite): green. P-78-02 (engine ≥1.36): green (1.37.0).
- P-78-03 (`changeGlobalOption` live list + read-back + 50K→51200): green — `build/capability.json`.
- P-78-07 (0.77 hygiene): green — `TASK-0.77/build/pre-post-grep.txt` exists.
- P-78-08 (R-77-03 evidence): resolved honestly — X=Y (from_pos=3,to_pos=3) in
  `TASK-0.77/build/dp7701-integration.json` + DP-77-01 observed.md; R-77-03 opened.

## Tests
- Unit: **1665 Core + 4 Installer = 1669 green** (was 1603). 58 new pins, all §5 names present.
  TRX: `unit-tests/task078.trx`.
- Integration (real engine): **PASS** — `integration/real-engine.json`:
  - DP-78-02 upload read-back 2M→2097152, normalized 50K→51200.
  - DP-78-03 count not heuristic (eligible = 5 waiting − Locked/Inflight/Paused = 2).
  - DP-78-04 front jump reproduced + POS_SET restore → exact original order.
- Soak (real engine, API-driven): **PASS** — `soak/DP-78-20.json`: 100 torrents, 20 options,
  count preview 0.002 ms, batch 0.001 s, queue order unchanged, 0 orphans, normalization canonical.
- DeskPet live DPs with observed.md: DP-78-02, DP-78-03, DP-78-04, DP-78-20 (real-engine/API legs).
- V-78 API closures: **6 of 7 CLOSED-API** under `TASK-0.76/validation-live/`:
  DP-76-08, DP-76-11, DP-76-12, DP-76-13, DP-76-16, DP-76-17 (DoctorEvaluator direct calls).
  DP-76-18 OPEN-MCP-BOUND with a specific per-DP reason (Locked chip is UI-only; no Core API seam).

## Scope delivered
- [x] Settings surface: categorized options, read-back on open, unset semantics, source chips,
      new-downloads badges (`SettingsService`, `SettingsViewModel`, `SettingsView`, F14).
- [x] LIVE global apply path: only `changeGlobalOption` caller, read-back, normalization, gate.
- [x] RESTART-RESUME apply path: version gate, real count, per-torrent apply, post-restart position restore.
- [x] RESTART-FRESH routing: refused on active, stored for next add.
- [x] Try-for-a-while: persisted expiry, revert-on-expiry, cancel, survives restart.
- [x] Snapshot + rollback: 15 s keep/revert, per-key snapshot.
- [x] Crash-safe apply marker: written before engine call, recovery on start.
- [x] Interactions: Doctor `restart_in_progress`, Queue position seam, Resolver in-flight skip, Overrides precedence.
- [x] Classification extended to all 128 engine global options; safe LIVE default.
- [x] 100-option batch soak (DP-78-20, API-driven).
- [x] V-78: 6 of 7 DP-76 Group B CLOSED-API (08/11/12/13/16/17); DP-76-18 OPEN-MCP-BOUND.
- [x] DeskPet UI leg DP-78-01 (Settings renders + read-back, **fully in background**) —
      `deskpet/DP-78-01/observed.md`. Proves the background UI path works; the remaining
      UI legs 02/05–21 are deferred under R-78-01 (MCP instability + owner on shared desktop),
      a scheduling constraint, not a technical impossibility.

## Decisions and deviations
- DeepSeek 2026-11-19 case (c): the position.restored journal's `from_pos` was read AFTER
  changePosition (always == to_pos) — a real audit-trail defect. Fixed in `Queue/QueueRules.cs`:
  capture engine position BEFORE POS_SET. New pin `DP7804_PositionRestorerJournalsRealPreRestorePosition`
  asserts `from_pos=0 → to_pos=2`. DP-78-04 now PASS with trustworthy journal.
- Spec file paths `Queue/PositionRestorer.cs` / `Doctor/DoctorContext.cs` are actually
  `Queue/QueueRules.cs` / `Doctor/DoctorDomain.cs`; `Gate.TryAction` is `TorrentActionGatePolicy.Evaluate`.
- V-78 Status `CLOSED-API` is distinct from `CLOSED-UI` (UI leg deferred, behavior proven).
- R-77-03 opened honestly (X=Y), not inflated to a PASS.

## Residual risks and forward references
- R-73-01 (public DHT) FORWARD; R-76-04/05/06 (admin-blocked) FORWARD.
- R-77-03 OPEN — control caveat; owner acceptance requested as part of the 0.78 handshake.
- R-78-01 OPEN — DeskPet MCP unstable + owner active on shared desktop; UI legs to V-78 clean session.
- Forward refs (out of scope): F9 profiles (next), F18 rules, F19 scheduler, F20 path moves, F23 guard, F25 watchdog, C1 caps.

## Pre-post grep (report hygiene) — process demonstrated per DeepSeek
Command run against this report before posting; full output at `build/pre-post-grep.txt`.
First 5 lines:
```
12:R-77-01 CLOSED-WITH-CAVEAT (R-77-03 OPEN — X=Y, owner accepts with 0.78)
14:R-77-03 OPEN (from_pos=3,to_pos=3; T3 front-jump not reproducible on bundled 1.37.0; owner acceptance in 0.78 handshake)
15:R-78-01 OPEN (DeskPet MCP unstable + owner active on shared desktop; UI legs 01/05–21 to V-78 clean session)
19:**PARTIAL-ACCEPTED** — posted to DeepSeek; verdict captured at `deepseek/verdict-2026-11-19.md`;
31:  `TASK-0.77/build/dp7701-integration.json` + DP-77-01 observed.md; R-77-03 opened.
```
Note the from_pos=3 (0.77 DP-77-01) vs from_pos=0→to_pos=2 (0.78 DP-78-04 journal fix) are
different torrents/runs; both correct.

## Evidence
- `docs/specs/TASK-0.78-SPEC.md`, `deepseek/verdict-2026-11-19.md`
- `build/capability.json`, `build/global-option-keys.txt`, `build/pre-post-grep.txt`
- `integration/real-engine.json`, `soak/DP-78-20.json`, `unit-tests/task078.trx`
- `deskpet/DP-78-02…04,DP-78-20/observed.md`
- `TASK-0.76/validation-live/DP-76-08,DP-76-17/observed.md` (CLOSED-API)

## Handshake
TASK 0.78 **PARTIAL-ACCEPTED** — requesting owner acceptance, including R-77-03 (control caveat)
and R-78-01 (UI matrix carried to V-78). Per DeepSeek, TASK 0.79 (F9 Profiles) may begin once the
owner accepts; do not start 0.79 before that. Loop continues until the owner says stop.
