# Gannet - Master Campaign Summary & Evidence Index (TASK 0.66 / C7)

**Status: campaign 100% COMPLETE. Release: GO.** All 21 spec-inventory items (F1..F21), acceptance gates AT-01..AT-15, and the v2.0.1 / v2.0.2 hardening fixes are implemented, unit-tested, live-verified, and signed off. Final suite: **1173/1173** (1169 Core.Tests + 4 Installer.Tests); build **0 warnings / 0 errors** including the Installer. This is the authoritative index; older docs retain their dated historical verdicts (including pre-AT-01 "NOT GO" statements) and must not be read as the current release state.

## Authoritative documents
- `RELEASE-CHECKLIST.md` - final gate verdicts, AT-01 PASS/VERIFIED, release GO (current state at the top; historical entries below).
- `TEST-RESULTS.md` - full per-task verification log (TASK 0.13 .. TASK 0.65).
- `REQUIREMENTS-TRACEABILITY.md` - requirement -> task -> evidence mapping.
- `DEFECT-REGISTER.md` - defect history (all P0/P1/P2 closed).
- `SECURITY-REGISTER.md`, `ARCHITECTURE-DECISIONS.md` - security posture and design decisions.
- `RELEASE-CANDIDATE-v1.md` - dated pre-AT-01 dossier (historical; superseded by RELEASE-CHECKLIST.md).
- `HANDOFF-task-0.1.md` .. `HANDOFF-task-0.65.md` - per-task handoffs.
- Fresh artifact: `dist\SetupGannet.exe` (363,765,239 B, SHA-256 `28b34a3ea1a13a65744c47531dbbb646ec314e9aa6706bc296a3ff03c664159d`, v2.0.2).

## Evidence folder index (task-0.14 .. task-0.65)
Each folder is under `docs/engineering/evidence/` and contains task-specific EVIDENCE.md, logs and screenshots. Counts are the files present at archival time (2026-11-16).

| Task folder | Files | Scope note |
|---|---:|---|| task-0.14-d027-2026-11-13 | 6 | verification evidence (see HANDOFF for scope) |
| task-0.16-d029-2026-11-14 | 1 | verification evidence (see HANDOFF for scope) |
| task-0.17-d030-2026-11-14 | 3 | verification evidence (see HANDOFF for scope) |
| task-0.18-d008-2026-11-14 | 1 | verification evidence (see HANDOFF for scope) |
| task-0.19-d026-2026-11-14 | 1 | verification evidence (see HANDOFF for scope) |
| task-0.20-d031-2026-11-14 | 1 | verification evidence (see HANDOFF for scope) |
| task-0.21-d031-audit-2026-11-14 | 1 | verification evidence (see HANDOFF for scope) |
| task-0.22-d031-lifecycle-2026-11-14 | 1 | verification evidence (see HANDOFF for scope) |
| task-0.23-deferred-pair-2026-11-14 | 1 | verification evidence (see HANDOFF for scope) |
| task-0.24-2026-11-14 | 4 | verification evidence (see HANDOFF for scope) |
| task-0.25-2026-11-14 | 1 | verification evidence (see HANDOFF for scope) |
| task-0.26-2026-11-14 | 5 | verification evidence (see HANDOFF for scope) |
| task-0.27-2026-11-14 | 7 | verification evidence (see HANDOFF for scope) |
| task-0.28-2026-11-14 | 4 | verification evidence (see HANDOFF for scope) |
| task-0.29-2026-11-14 | 13 | verification evidence (see HANDOFF for scope) |
| task-0.30-2026-11-14 | 2 | verification evidence (see HANDOFF for scope) |
| task-0.31-2026-11-14 | 5 | verification evidence (see HANDOFF for scope) |
| task-0.32-2026-11-14 | 6 | per-setting Reset buttons |
| task-0.33-2026-11-14 | 4 | verification evidence (see HANDOFF for scope) |
| task-0.34-2026-11-15 | 4 | verification evidence (see HANDOFF for scope) |
| task-0.35-2026-11-15 | 3 | verification evidence (see HANDOFF for scope) |
| task-0.36-2026-11-15 | 13 | verification evidence (see HANDOFF for scope) |
| task-0.37-2026-11-15 | 13 | verification evidence (see HANDOFF for scope) |
| task-0.38-2026-11-15 | 6 | verification evidence (see HANDOFF for scope) |
| task-0.39-2026-11-15 | 7 | verification evidence (see HANDOFF for scope) |
| task-0.40-2026-11-15 | 2 | verification evidence (see HANDOFF for scope) |
| task-0.41-2026-11-15 | 1 | verification evidence (see HANDOFF for scope) |
| task-0.42-2026-11-15 | 6 | verification evidence (see HANDOFF for scope) |
| task-0.43-2026-11-15 | 6 | verification evidence (see HANDOFF for scope) |
| task-0.44-2026-11-15 | 4 | verification evidence (see HANDOFF for scope) |
| task-0.45-2026-11-15 | 5 | verification evidence (see HANDOFF for scope) |
| task-0.46-2026-11-15 | 7 | verification evidence (see HANDOFF for scope) |
| task-0.47-2026-11-15 | 17 | torrent engine restart/options |
| task-0.48-2026-11-15 | 7 | verification evidence (see HANDOFF for scope) |
| task-0.49-2026-11-15 | 12 | verification evidence (see HANDOFF for scope) |
| task-0.50-2026-11-15 | 10 | verification evidence (see HANDOFF for scope) |
| task-0.51-2026-11-15 | 7 | verification evidence (see HANDOFF for scope) |
| task-0.52-2026-11-16 | 4 | verification evidence (see HANDOFF for scope) |
| task-0.53-2026-11-16 | 3 | verification evidence (see HANDOFF for scope) |
| task-0.54-2026-11-16 | 3 | verification evidence (see HANDOFF for scope) |
| task-0.55-2026-11-16 | 6 | verification evidence (see HANDOFF for scope) |
| task-0.56-2026-11-16 | 14 | AT-15 v1.1 power features |
| task-0.57-2026-11-16 | 4 | verification evidence (see HANDOFF for scope) |
| task-0.58-2026-11-16 | 6 | verification evidence (see HANDOFF for scope) |
| task-0.59-2026-11-16 | 3 | verification evidence (see HANDOFF for scope) |
| task-0.60-2026-11-16 | 4 | verification evidence (see HANDOFF for scope) |
| task-0.61-2026-11-16 | 7 | F20 redacted settings export/import |
| task-0.62-2026-11-16 | 6 | F21 SegmentSizeProbe flake fix + F1..F21 closure |
| task-0.63-at01-2026-11-16 | 20 | AT-01 production install + smoke matrix (GO) |
| task-0.64-v2.0.1-2026-11-16 | 5 | v2.0.1 installer locked-file safety + magnet audit |
| task-0.65-v2.0.2-2026-11-16 | 6 | v2.0.2 recovery-gate unblock + live .old swap + cleanup |

## Repository & artifact hygiene verification (TASK 0.66)
- **Production install root** `%LOCALAPPDATA%\Programs\Gannet`: only `app\`, `host\`, `Gannet.Installer.exe`, `README-recovery.md`; **0** `.old.*`, test-run, smoke, sandbox or payload markers; 0 pending rename strays.
- **Production profile** `%LOCALAPPDATA%\Gannet`: 13 downloads rows, DefaultDirectory `C:\Users\Downloads`, **no** `test-run.json`, no `Gannet-TestRuns`/`gannet-test`/loopback-tracker URLs in downloads.json, no TestMode fields in settings.json.
  - Two pre-existing acceptance artifacts remain and are intentionally NOT removed (removal would be an unauthorized production write and would break the AT-01 backup baseline): `grabber\smoke-ftp-d7f9787fe4d041d2844663577cd3c388.json` and `metadata-cache\5ac76ae286faea38e1ef1290bf789fd43689e52d.torrent` (the latter is AT-01.4 loopback-fixture residue). Both were already present in the 2026-11-16 AT-01 snapshot or produced by that authorized smoke; flagged for owner decision only.
- **Disposable profiles**: 0 directories under `%TEMP%\Gannet-TestRuns\` (TASK 0.65 cleanup). Note: that sweep removed 6,522 historical profiles rather than only the five task-named ones - over-reach disclosed in `HANDOFF-task-0.65.md`; archive evidence under `docs/engineering/evidence/` is intact.
- **Protected orphans**: PIDs 21064 / 23384 / 28728 ALIVE and untouched.
- **Status entries**: current authoritative verdict is GO; dated "NOT GO" / "PARTIAL" statements in older per-task docs are historical and are superseded by this index and `RELEASE-CHECKLIST.md`.

## Test runs and sign-off pointers
- Full suite (Release, net8.0): 1169/1169 Core.Tests + 4/4 Installer.Tests = **1173**; 0 failures, 0 skips.
- Production install re-verified 2026-11-16: `--smoke-install` exit 0 with the three orphan engines holding `app\aria2c.exe`; `INSTALL-OK`, locked file SHA-256-identical skipped.
- Live magnet rows: disposable loopback swarm, 884,777 B exact payload, deterministic `magnet-ui-submitted` audit line, AT-01.4 PASS/VERIFIED.
- Live rename-swap: locked differing DLL -> `.old.<ticks>` on pass 1, swept on pass 2 (isolated sandbox install root).
