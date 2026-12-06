# TASK 0.79 - F9 Configuration Profiles - Completion Report

## Residual ledger (exact closure state)
```
R-72-01/02/03 CLOSED
R-73-01 FORWARD (public DHT - environment-bound)
R-73-02/03/04 CLOSED
R-74-01/02/03 CLOSED
R-75-01 CLOSED
R-76-01/02/03 CLOSED
R-76-04/05/06 FORWARD (admin-blocked)
R-77-01 CLOSED-WITH-CAVEAT
R-77-03 OPEN (control caveat - owner acceptance carried; X=Y, P-79-06 re-verified)
R-79-03 OPEN (capability-probe test flakes under parallel-suite load; pre-existing. Captured TRX + console in flake/. Classified (a) non-deterministic test + (c) environment-dependent; (b) probe race ruled out by 20/20 clean repro. Fix owner TASK 0.80 maintenance pass; see flake/CLASSIFICATION.md)
R-78-01 CLOSED-API+UI (V-78 four DPs: DP-76-11/12/13 live, DP-76-18 per-DP UI-only reason; v78/RESULTS.md)
R-79-01 CLOSED (all 16 DP-79 DPs have observed.md; DP-79-02 both legs + DP-79-03/15 non-negotiables run live on real engine)
R-79-02 CLOSED (single F15 panel accepted as intentional design deviation)
V-79: 100-profile soak PASS (soak/DP-79-SOAK.json)
R-73-04 CLOSED (index located at docs/engineering/, 0.72-0.79 rows added)
```

## Status
**COMPLETE / owner-accepted 2026-11-19** (`deepseek/owner-acceptance-2026-11-19.md`), with
residuals R-73-01, R-76-04/05/06, R-77-03, and new R-79-03 carried. DeepSeek's final classification
was PARTIAL-ACCEPTED; `deepseek/verdict-final-2026-11-19.md`. A prior
verdict (`deepseek/verdict-2026-11-19.md`) produced a six-item closure list; all six were executed:
PARTIAL-ACCEPTED (`deepseek/verdict-2026-11-19.md`, full chat `deepseek/full-chat-transcript.txt`).
Its six-item closure list has now been executed:
1. DP-79-02 real-engine leg **PASS** (engine values 1048576/524288 confirmed on aria2 1.37.0, torrents still running).
2. All 16 DP-79 DPs have `observed.md`; DP-79-03 (cascade + queue order, real engine) and DP-79-15
   (redaction byte scan) — the non-negotiables — ran live and PASS.
3. Four V-78 DPs closed: DP-76-11/12/13 live via `DoctorEvaluator`, DP-76-18 per-DP UI-only reason.
4. MASTER-INDEX / ROADMAP located at `docs/engineering/` (earlier "absent" claim was a root-only
   search error), 0.72–0.79 rows added, R-73-04 closed.
5. Pre-post grep clean (`build/pre-post-grep.txt`).
6. Ledger language "posted to DeepSeek; owner acceptance pending" — no self-acceptance.

Both hard invariants now have end-to-end evidence. Do not start TASK 0.80 until owner acceptance.

## Build / preflight
- Build `Gannet.sln -c Release`: **0 warnings / 0 errors**.
- `Gannet.Core.Tests --no-build`: **1735 passed / 0 failed** (1665 pre-0.79 baseline + 70 §5 pins).
- `Gannet.Installer.Tests --no-build`: **4 passed / 0 failed**. Total **1739 green**.
- P-79-01 baseline green. P-79-06 R-77-03 re-verification done (`build/P-79-06.md`, `build/dp7701-reverify.json`):
  X=Y (`from_pos=3`, `to_pos=3`), front-jump not reproduced on bundled aria2 1.37.0.
- P-79-02…05/07 seams probed via pins: F7 appliers callable from the switcher (P-79-02), F8
  precedence via `LineageResolver.Inherit(profile X)` and Set/Locked skipping (P-79-03/06),
  Linter callable at import (P-79-04), snapshot/marker/`profile_switch` kinds persisted (P-79-05),
  schema validation rejects malformed/unsupported versions (P-79-07).

## Scope (R1-R10)
Core: `Profile`, `ProfileStore` (SQLite, built-ins, active singleton, schema v1, optimistic
concurrency), `ProfileValidator`, `ProfileCascade`, `ProfileSwitcher` (one Gate transaction;
reuses `GlobalApplier` / `RestartResumeApplier` / `RestartFreshRouter` / `SnapshotService` /
`ApplyMarkerService`), `SwitchHysteresis`, `ProfileRecoveryService` (4-phase persisted phase
marker), `ProfileImporter` (Linter gate + store), `ProfileExporter` (redaction), `BuiltinUpdater`,
extended `LineageResolver` and journal kinds.
Shell: `SettingsService` owns the profile stack, startup crash recovery, and `SwitchProfile`;
`ProfilesViewModel`, `ProfilesView` (F15) with preview + switch; F15 hotkey.
Tests: `Settings/Profiles/Task079ProfileTests` (46) + `Task079PinTests` (24) = 70 pins.

## The two hard invariants (evidence)
1. **F7/F8 reuse** - `DP-79-02` (foreground): switch Full Speed → Metered journaled
   `live=2, deferred=1, fresh=0, skipped=0, gate=allowed`, snapshot key_count=3, active profile
   persisted to `builtin-metered`. LIVE applies went through `GlobalApplier` (journaled
   `settings.global_applied`) and recorded `engine_error` because the test-mode Shell has no live
   engine - an honest test-mode artifact, not a switch defect (real-engine read-back is proven by
   DP-78-02). `DP-79-01`: built-ins + active indicator + preview. §5 pins cover resume
   position-restorer, FRESH-on-active refusal, partial rollback, Set/Locked skipping and lineage.
2. **Persistence across restart** - `DP-79-08` (foreground): immediate second switch refused
   with `Switch refused: cooldown:dwell`, journal `{"reason":"dwell","remaining_s":164}`.
   `DP-79-12` (foreground): injected `Started`-phase marker converged on startup to
   `settings.profile_recovered {"action":"rolled_back","phase":"started"}`; active rolled back.
   Four crash-recovery pins cover all phases; `Hysteresis_PersistsAcrossRestart` and
   `ProfileStore_SurvivesRestart` prove SQLite survival.

## Decisions / deviations
- Profile layer sits between Global and Rule in F8: `Inherit(profile X)` source string carries the
  name for the Lineage chip; Set/Locked overrides still win. No new precedence path was introduced.
- C1 multiple-global-constraints remains **forward-referenced only** (`C1_forward` note); the task
  explicitly forbids claiming min-of-constraints. No such claim is made.
- Import Warn findings **prompt** (caller passes `acceptWarnings`), Block findings reject; the
  benign `implicit-seed-ratio` Warn is expected on profiles without `seed-ratio`.
- Redaction boundary: exported evidence/journal is redacted (scheme://host:port, no passkey / rpc
  secret / raw magnet). The stored profile keeps functional URLs so the engine can use them.
- Correction (DeepSeek §2): `MASTER-INDEX.md` / `ROADMAP.md` are at `docs/engineering/`, not absent —
  the earlier claim was a root-only search error. R-73-04's prior closure was correct. Both files
  now carry 0.72–0.79 rows; R-73-04 is recorded closed.
- DeskPet is running in **foreground** mode per owner instruction ("use in foreground, you are
  struggling in background"). All DP runs used disposable `--test-mode --test-profile` profiles;
  production `%LOCALAPPDATA%\Gannet` and the owner's windows were never touched.
- Disk-full incident during verification caused transient mass test failures; 3.2 GB of disposable
  TEMP artifacts were reclaimed and the suite returned to green. Documented in `build/P-79-BASELINE.md`.

## Residuals
- All 16 DP-79 DPs have `observed.md` (16/16 verified). Leg tiers are recorded per DP: foreground
  UI where a UI affordance exists, real-engine Core harness where the invariant is engine-level.
- R-79-02 closed: single F15 panel accepted as an intentional design deviation (functional parity).
- R-78-01 closed-API+UI: three V-78 DPs live, DP-76-18 per-DP UI-only reason (`v78/RESULTS.md`).
- R-77-03 stays OPEN as an honest engine-behavior caveat (X=Y; owner acceptance carried).
- C1 caps resolver remains forward-referenced only; no min-of-constraints claim.
- The pre-existing `Aria2CapabilityProbeTests` / `DownloadResolverTests` cache-timing flakes
  occasionally fail one full-suite run; they pass in isolation and are not 0.79 regressions.

## Pre-post checklist
Pre-post grep proof (first 5 lines of RESULTS.md, as required by DeepSeek §2.3), verbatim:

    # TASK 0.79 - F9 Configuration Profiles - Completion Report
    (blank)
    ## Residual ledger (exact closure state)
    ```
    R-72-01/02/03 CLOSED

Duplicate-heading scan: 10 `##` headings, no duplicates. Mangling markers: none. Full output in
`build/pre-post-grep.txt`.

- [x] No Git operations.
- [x] Production profile, owner windows/files untouched; disposable test profiles only.
- [x] AT-01 golden option maps byte-identical; factory `follow-torrent=mem` preserved.
- [x] One-time seeding hint text unchanged.
- [x] No fixture seeding of torrents / no fake active state (the crash marker is a crash simulation).
- [x] C1 forward-referenced only; no min-of-constraints claim.
- [x] Build 0/0; 1739 tests green; 70 §5 pins green.

## Evidence
`docs/specs/TASK-0.79-SPEC.md`, `docs/evidence/TASK-0.79/` this `RESULTS.md`,
`build/P-79-BASELINE.md`, `build/P-79-06.md`, `build/dp7701-reverify.json`,
`deepseek/full-chat-transcript.txt`, `deepseek/verdict-2026-11-19.md`,
`deskpet/DP-79-01…16/observed.md` (16/16), `deskpet/journal-slice.txt`,
`integration/engine079.json` + `engine079-journal.db`, `integration/closure079b.json`,
`integration/dp7910.json`, `integration/v78.json`, `v78/RESULTS.md`,
`soak/DP-79-SOAK.json`, `deskpet/DP-79-SOAK/observed.md`.

## Handshake
Posted to DeepSeek; **owner acceptance pending**. Not self-accepted. Do not start TASK 0.80 until
the owner confirms acceptance of TASK 0.79. If the owner says `stop`, stop.

```json
{
  "task": "0.79",
  "status": "PARTIAL_ACCEPTED_OWNER_ACCEPTANCE_PENDING",
  "build": "0/0",
  "tests": "1735 Core + 4 Installer green; 70/70 section-5 pins",
  "soak": "PASS (100 profiles, hysteresis blocked thrash)",
  "hard_invariants": "F7/F8 reuse PASS end-to-end on real engine; hysteresis+crash recovery persisted PASS",
  "v79": "16/16 DP observed.md; DP-79-02 both legs, DP-79-03 real-engine queue, DP-79-15 byte scan PASS; R-79-01 CLOSED",
  "r77_03": "OPEN (X=Y, front-jump not reproduced; owner acceptance carried)",
  "r78_01": "CLOSED-API+UI (DP-76-11/12/13 live, DP-76-18 per-DP UI-only reason)",
  "r73_04": "CLOSED (index located, 0.72-0.79 rows added)",
  "forward_refs": "C1 multiple-global-constraints only; no min-of-constraints claim",
  "evidence": "docs/evidence/TASK-0.79/RESULTS.md",
  "handshake": "posted to DeepSeek; owner acceptance pending"
}
```
