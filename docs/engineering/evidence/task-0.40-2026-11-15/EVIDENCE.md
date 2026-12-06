# TASK 0.40 — Final v1 Release-Candidate Consolidation & Environment Hygiene Sweep — EVIDENCE

**Date:** 2026-11-15
**Constraints honored:** `--test-mode` + disposable profiles only; no production launch/write; no Git operations; no installer rebuild/run; orphan aria2 PIDs 21064/28728/23384 alive & untouched throughout.

---

## TEST A — Clean Build & Full 931-Test Gate — PASS (with one flake honestly recorded)

```
Build  (dotnet build -c Release, whole solution incl. Shell + Installer):
  0 Warning(s) / 0 Error(s)  (Time Elapsed 00:00:17.73)

Test   (dotnet test -c Release, net8.0):
  Attempt 1:  Failed!  - Failed: 1, Passed: 930, Total: 931
  Attempt 2:  Passed!  - Failed: 0, Passed: 931, Total: 931

The single failure in attempt 1:
  Gannet.Core.Tests.SegmentSizeProbeTests.Dash_Probe_Explicit_Budget_Bounds_The_Wait_And_Estimates_From_The_Sample
  A timing-sensitive budget probe measuring a capped wait (~2s wall-budget) under a fully parallel harness.
  Honest handling: reran the probe suite in isolation → 5/5 passed; reran the full suite → 931/931 green.
  Classification: test-harness timing flake, NOT a product defect. No code was changed to accommodate it.
```

## TEST B — Evidence Archive Completeness Audit — PASS

```
Evidence directories scanned (task-0.23* .. task-0.40*): 17/17
PNG files scanned: 69 / 69
PNGs failing magic 89 50 4E 47 or with size 0: 0
Non-PNG evidence files (EVIDENCE.md, readbacks, JSON, txt): 41 — all readable, all task-scoped.
```

## TEST C — Test Harness Process & Temp Hygiene — PASS

**Processes remaining (only the three whitelisted production orphans):**
```
21064 : aria2c.exe : "…\Programs\Gannet\app\aria2c.exe" --rpc-listen-port=5415   --rpc-secret=c43d… pause=true
28728 : aria2c.exe : "…\Programs\Gannet\app\aria2c.exe" --rpc-listen-port=36993  --rpc-secret=eb81… pause=true
23384 : aria2c.exe : "…\Programs\Gannet\app\aria2c.exe" --rpc-listen-port=60336  --rpc-secret=ec79… pause=true
```
Zero `Gannet.Shell.exe` processes; zero `python.exe` test-harness processes; zero test-harness aria2c seeders/trackers.

**Ports after cleanup (all closed):** 18998, 18999, 41802, 8901, 6971–6976 — no listeners (verified via `netstat -ano`).

**Deleted (disposable %TEMP% publish trees, ~887 MB total):**
```
C:\Users\Akash\AppData\Local\Temp\opencode\gannet-stage-0.38   (681 files, 443,593,397 B)
C:\Users\Akash\AppData\Local\Temp\opencode\gannet-sandbox-0.39 (686 files, 443,595,764 B)
```
`docs\engineering\evidence\` — ALL 24 task directories (task-0.13 … task-0.39 + v1-acceptance) intact; this task adds task-0.40-2026-11-15.

**Older-era pre-existing disposable trees NOT in scope, deliberately left untouched and flagged (created before today's autonomous loop, not part of the verification surface):** `stage-*` snapshot staging dirs, `d030-experiment`, `task-015-sandbox`, `Gannet-build` (a 2026-11 repo snapshot mixed with third-party disassembly artifacts).

## TEST D — Final Production Integrity & Canary Scan — PASS

```
Baseline:  C:\Users\Akash\AppData\Local\Temp\opencode\task023-prod-baseline.json  (13/17 tracked)
Result:    13 / 17 files byte-identical
Changed:   downloads.json, downloads.json.bak, settings.json, capture-guard.log
           (the 4 files last written by the user's own Gannet launch, 2026-11-14 21:49-22:10)

Sentinels (test-run.json) anywhere under %LOCALAPPDATA%\Gannet:       NONE
Fixture infohashes / SECRET_TOKEN_037 / "0.40" task markers:          NONE (0 hits)
Orphan aria2 PIDs 21064/28728/23384:                                 ALIVE and untouched
dist\SetupGannet.exe:                                                   STALE, untouched (by policy)
```

## Phase-1 cleanup record (detailed)

```
Killed (test harness only):
  29684 : python.exe  -m http.server 41802 --bind 127.0.0.1 --directory …\torrent-testing\fixtures
  19332 : python.exe  -m http.server 8901 --directory …\torrent-testing\payload-src
  2756  : python.exe  …\torrent-testing\local_tracker.py 18999 …\logs\tracker.log

Already dead before this task (documented in 0.37/0.39 evidence):
  local_tracker_auth.py on 18998 (auth tracker for the passkey fixture) — silent exit, documented.
  Fixture seeders 35944 / 39176 (gannet-at14-passkey-two, 4 KB/s-throttled) — silent exit, documented.

Never touched: 21064 / 28728 / 23384; %LOCALAPPDATA%\Programs\Gannet; production %LOCALAPPDATA%\Gannet; dist\SetupGannet.exe; Git.
```

## Release-readiness verdict after TASK 0.40

```
Suite 931/931; build 0 warnings / 0 errors; evidence 69/69 PNGs magic-valid; register 0 open P0/P1/P2;
production 13/17 byte-identical; sentinels NONE; orphans untouched; environment hygiene completed.
Release verdict: NOT GO — remaining gates: AT-15 (v1.1 not started) and AT-01 production install
(awaits explicit owner authorization; exact sequence in RELEASE-CANDIDATE-v1.md §3).
```

### Evidence files
EVIDENCE.md (this file), `production-integrity.txt` (this scan, raw), build/test outputs captured inline above.
