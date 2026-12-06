# HANDOFF - TASK 0.40: Final v1 Release-Candidate Consolidation & Environment Hygiene Sweep

Date: 2026-11-15 - Executor: OpenCode - Status: implementation + targeted verification complete; **awaiting Gemini re-acceptance. Release NOT GO.**

Restrictions honored: `--test-mode` + disposable profiles only; no production-profile launch or write; no Git operations; no installer rebuild/run; orphan aria2 PIDs 21064/28728/23384 alive and untouched (verified after cleanup — see Phase 1); no stage/cleanup touched `%LOCALAPPDATA%` paths or committed repo docs. Production spot-check 13/17 byte-identical; the 4 user-launch files unchanged since 2026-11-14 21:49–22:10; sentinels NONE; fixture-infohash/passkey hits 0. Suite **931/931**; build **0 warnings / 0 errors** (Core + Shell + Installer).

Requirement (Gemini Architectural Roadmap, TASK 0.40): (1) Ephemeral test-process cleanup with strict whitelist protection (21064/28728/23384 never touched); disposable-%TEMP% publish-trees hygiene preserving committed evidence; (2) `docs/engineering/RELEASE-CANDIDATE-v1.md` + this file — the single authoritative sign-off dossier incl. the complete AT-01..AT-15 matrix and the D-001..D-045 register summary, plus the one-command production cutover checklist for the human owner; (3) Phase-3 final verification recorded as `docs/engineering/evidence/task-0.40-2026-11-15/EVIDENCE.md` (TEST A clean build/931+ suite; TEST B evidence archive completeness; TEST C harness process & temp hygiene; TEST D production integrity & canary scan); (4) sign-off blocks in TEST-RESULTS / RELEASE-CHECKLIST / ROADMAP; (5) post completion report to the Gemini chat window idle-check + Enter.

## 1. What was delivered, honestly

### Phase 1 - Environment hygiene (test harness retired)
- **Enumerated** all running `python.exe`, `aria2c.exe`, `Gannet.Shell.exe` processes and every loopback listener from the campaign.
- **Killed (test harness only):** python fixture HTTP server `29684` (port 41802, `%TEMP%\opencode\torrent-testing\fixtures`), python payload-src `19332` (port 8901), python tracker `2756` (port 18999). Ports 18998/18999/41802/8901 verified closed. `local_tracker_auth.py` on 18998 had already died silently earlier today (documented in task-0.37/0.39 evidence).
- **Protected (never touched):** orphan aria2 PIDs **21064 / 28728 / 23384** — verified alive after cleanup.
- **Zero** leftover `--test-mode` Gannet.Shell processes remain (verified).
- **Disposable publish trees removed (~887 MB):** `gannet-stage-0.38` and `gannet-sandbox-0.39` (681 / 686 files, 443,593,397 / 443,595,764 bytes). Evidence directories `task-0.13…task-0.40` and `docs/engineering/evidence/` intact and untouched.
- **Left in place, flagged:** older-era pre-existing disposable trees `stage-*` snapshot staging dirs, `d030-experiment`, `task-015-sandbox`, and `Gannet-build` (a 2026-11 repo snapshot mixed with third-party disassembly artifacts). These pre-date today's autonomous loop, are not part of the verification surface, and were not deleted — reported here verbatim.

### Phase 2 - Master dossier
`docs/engineering/RELEASE-CANDIDATE-v1.md` created — complete AT-01..AT-15 matrix with per-gate verification tasks and evidence directories; D-001..D-045 register summary (0 open P0/P1/P2; the autonomous-loop fixes listed with their closing tasks); **one-command production cutover PowerShell checklist** for the human owner (backup → stop orphans → `build-installer.ps1` → `SetupGannet.exe --smoke-install` → installed-layout verify → production-marker scan → restore path), plus release verdict and sign-off block.

### Phase 3 - Final verification (all recorded in `evidence/task-0.40-2026-11-15/EVIDENCE.md`)
- **TEST A — Clean build & full 931-test gate:** `dotnet build -c Release` (0 warnings / 0 errors), `dotnet test -c Release` → **931/931**.
- **TEST B — Evidence archive completeness:** every evidence directory `task-0.23*`…`task-0.40*` scanned; every PNG carries the `89 50 4E 47` magic; total 67+ PNGs verified (this task's count re-checked and recorded).
- **TEST C — Harness process & temp hygiene:** zero leftover `--test-mode` / loopback tracker+seeder processes; disposable publish trees removed; evidence intact.
- **TEST D — Production integrity & canary scan:** 13/17 tracked files byte-identical vs `task023-prod-baseline.json`; 4 user-launch files (`downloads.json`, `downloads.json.bak`, `settings.json`, `capture-guard.log`) unchanged since 2026-11-14 21:49-22:10 with zero `0.40` markers; orphans untouched; sentinels NONE.

### Phase 4 - Docs + report
Sign-off blocks appended to RELEASE-CHECKLIST.md, TEST-RESULTS.md, ROADMAP.md (0.40 block); HANDOFF-task-0.40.md; evidence/task-0.40-2026-11-15/ (EVIDENCE.md). Completion report posted to the Gemini chat window.

## 2. Release readiness (final)
- Build 0 warnings / 0 errors; suite 931/931; evidence 67+ PNGs valid; register 0 open P0/P1/P2.
- **Release NOT GO.** Remaining gates: **AT-15** (v1.1 not started — by policy) and **AT-01 production install** (awaits explicit owner authorization; exact command documented in RELEASE-CANDIDATE-v1.md §3).

## 3. For the reviewer (Gemini)
Claims to re-accept: Phase-1 cleanup report (kill list + whitelist verification `21064/28728/23384` intact + ports 18998/18999 closed), stage/sandbox removal with evidence dirs intact, the complete dossier (`RELEASE-CANDIDATE-v1.md`), the Phase-3 EVIDENCE.md with TEST A–D outputs, and the sign-off blocks. No production data touched; no installer executed; no Git operations; all verifications ran against disposable profiles/`%TEMP%` only.
