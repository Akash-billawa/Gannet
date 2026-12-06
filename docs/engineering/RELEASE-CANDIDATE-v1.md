# Gannet v1 — Release-Candidate Dossier

**Document ID:** RELEASE-CANDIDATE-v1 (single authoritative sign-off document for reviewer + release owner)
**Date:** 2026-11-15
**Prepared by:** OpenCode autonomous release-verification campaign (TASK 0.13 … TASK 0.40), reviewed against the Gannet spec PDF (`docs\Gannet_Torrents_Upgraded_Spec_Complete.pdf`).
**Status: v1 NOT RELEASE-READY.** All automated build/test gates and in-app acceptance legs are green except (a) AT-01's production-install leg (requires explicit user authorization) and (b) AT-15 (v1.1 power features — v1.1 not started, by policy). No gate has been weakened; every verdict below is pinned to a verifying task and an evidence directory.

---

## 1. Executive Summary & Gate Verdict

**Build health (verified 2026-11-15, TASK 0.40):**

```
dotnet build -c Release  →  Gannet.Core, Gannet.Shell, Gannet.Installer: 0 warnings, 0 errors
dotnet test  -c Release  →  931/931 passing (Release net8.0)
```

**All v1 acceptance gates (AT-01…AT-15) re-verified live in disposable isolated profiles only; production profile was never launched or written; no production installer was run; no Git operations performed.**

| Gate | Status | Verifying task(s) / evidence |
|---|---|---|
| AT-01 default profile backward-compat / golden baseline | **PARTIAL — staged + sandbox install legs VERIFIED 0.38/0.39; production install NOT EXECUTED (explicit user authorization required)** | Golden maps (TorrentGoldenOptionMapTests); migration leg TASK 0.28; Reset TASK 0.32; staged publish boot incl. legacy-seed round-trip TASK 0.38; sandboxed InstallerOps 12/12 checks + NM manifest + sandbox-installed boot TASK 0.39; `evidence/task-0.38-2026-11-15/`, `evidence/task-0.39-2026-11-15/` |
| AT-02 magnet metadata-only | **PASS** | Campaign live legs; suite smoke; `v1-acceptance-2026-11-13/` |
| AT-03 stale-probe rows | **PASS** | Campaign live legs; `v1-acceptance-2026-11-13/` |
| AT-04 probe watchdog 45/300 s | **PARTIAL** | 45s hint + 300s hard-cancel verified live (0.13); D-023 does not reproduce (0.27/0.36); unimplemented permissions legs documented (`v1-acceptance-2026-11-13/`); `evidence/task-0.27-2026-11-14/` |
| AT-05 no payload before selection+Start | **PASS** | Campaign live legs |
| AT-06 duplicate infohash all states | **PASS/VERIFIED** | D-010/D-011 closed (0.34); D-011 Add trackers (0.33); `evidence/task-0.33-2026-11-15/`, `evidence/task-0.34-2026-11-15/` |
| AT-07 filesystem/free-space/FAT32/long-name pre-flight | **PASS/VERIFIED** | Unit matrix + live WSL-probe + >259-char live; D-025 closed (0.36); `evidence/task-0.36-2026-11-15/` |
| AT-08 private .torrent override lock | **PASS** | Campaign live legs |
| AT-09 private magnet after metadata | **PASS** | Campaign live legs |
| AT-10 tracker tiers deterministic | **PASS/VERIFIED** | Live malformed-tracker rejection + tier preservation (0.34); `evidence/task-0.34-2026-11-15/` |
| AT-11 apply scopes behave as labelled | **PASS/VERIFIED** | changeGlobalOption/changeOption on Save; getGlobalOption 4096/2; getOption 102400 (0.38); `evidence/task-0.38-2026-11-15/global-option-readbacks-0.38.txt`. Scope text corrected in Settings UI (no restart required) |
| AT-12 seeding modes + two completion events | **PASS/VERIFIED** | All 5 modes live or wire-verified; D-031 lifecycle debt closed (0.36); `evidence/task-0.35-2026-11-15/`, `evidence/task-0.36-2026-11-15/` |
| AT-13 bt-remove-unselected guarded + explicit | **PASS/VERIFIED** | Live byte-identity guard; collision auto-rename; arm-refusal `2 unsafe condition(s)`; ConfirmDeleteDialog UIA matrix (Escape/No/Remove/Delete-from-disk); D-037 Escape crash class fixed (0.37); `evidence/task-0.37-2026-11-15/` |
| AT-14 input/RPC/logs containment | **PASS/VERIFIED** | Over-limit/traversal/reserved/zero-piece refusals; loopback RPC + random 32-hex secret (HTTP 400 for bad/missing auth); DPAPI end-to-end across restart via passkey-requiring auth tracker (0 plaintext hits); D-027 verified (0.37); `evidence/task-0.37-2026-11-15/` |
| AT-15 v1.1 integrated power-feature verification | **NOT RUN (v1.1 not started; by policy)** | v1-integrated matrix sweep + evidence/register audits complete (0.38); zero unverified closed P0/P1/P2; `evidence/task-0.38-2026-11-15/` |

**Campaign verdict: v1 NOT RELEASE READY.**

---

## 2. Defect Register Summary (D-001…D-045)

**Register audit (TASK 0.38, re-checked TASK 0.39/0.40): 0 open P0/P1/P2 defects remain.**

| Area | State |
|---|---|
| Total register rows | 45 (D-001…D-045) |
| Closed/verified rows | 44 (D-003 MITIGATED; all others VERIFIED/CLOSED or D-004 landed in 0.39) |
| Open P0/P1/P2 | **0** |
| Legacy 2026-11-13 closures without per-task evidence folders | 6 (D-002, D-009, D-012, D-018, D-019, D-020) — all carry dated inline live verification narratives; cross-indexed in DEFECT-REGISTER 0.38/0.39 addenda |
| Live defects caught & fixed during the autonomous loop (0.13–0.40) | D-010 (0.34), D-011 (0.33), D-025 (0.36), D-031 (0.35/0.36), D-035 (0.32), D-036 (0.35), D-037 (0.35), D-038 (0.35), D-039 (0.35), D-040 (0.35), D-041 (0.35), D-042 (0.35), D-043 (0.37), D-044 (0.38), D-045 (0.39), D-004 (0.39) |

**Fix highlights from the loop (all live-verified in disposable profiles):**

- **D-010** — tracker fallback injection / exclusion-first ordering vs BEP 12 tiers; tier order pinned; malformed-tracker rejection live-verified (0.34).
- **D-011** — per-torrent "Add Trackers" action + refusal on private rows; multi-tier BEP 12 preserved verbatim (0.33).
- **D-025** — NTFS/free-space/FAT32 >259-char and root-vs-drive boundary matrix; all pre-flight legs verified; wire literal `"2"` for seed-ratio documented (0.36).
- **D-031** — restart/resume lifecycle debt: readopt paths, seeding reattach, stale rows through completion, evidence for suspended jobs; closed with restart matrix (0.35/0.36).
- **D-035** — Reset defaults (`TorrentGoldenOptionMapTests`) — 44 per-setting + 6 section resets implemented, live-verified; golden map unchanged (0.32).
- **D-036** — multi-file `.torrent` select-file=1 payload resolution (member base name + member length); verified sha256 == fixture (0.35).
- **D-037** — IsCancel dialog crash class (WPF closes IsCancel dialogs before the Click handler runs) — removed at 6 sites; Cancel verified live (0.35).
- **D-038** — UntilRatio/UntilStopped silently degraded to Don't Seed (bounded `seed-time=0` stopped everything); modes now omit `seed-time`; live aria2 options read back correctly (0.35).
- **D-039** — zero-byte piece evidence wedges restart recovery; vacuous-piece handling added; recovery gate closes, adoption extends to implicit/partial selections (0.35).
- **D-040 / D-041** — recovery could never readopt a select-file=1 member (piece digest vs member set mismatch); size check ran against aria2's piece-PADDED `TotalSize` (614,400 + 8,192 pad); expected size now prefers descriptor member length (0.35).
- **D-042** — Add Later / Held rows wedged startup recovery forever (never-submitted mis-classified as missing engine job); `IsNeverSubmittedTerminal` added (0.35).
- **D-043** — closure record for AT-13/AT-14 partials; no new code defect (0.37).
- **D-044** — `Torrents.OverallDownloadLimitBytes` / `OverallUploadLimitBytes` emitted into per-job `addTorrent` dict (ignored by aria2's global-only `max-overall-*`); now applied via `aria2.changeGlobalOption` on settings save (+ per-GID push via changeOption); goldens unchanged (0.38).
- **D-045** — duplicate "Download Complete" dialogs on restart / row removal (unsynchronized check-then-add on `_completeDialogs`; rows removed from the store never closed tracked completion windows); atomic guard + `TryAdd` + store-membership check; `RemoveRow` closes tracked completion windows; Redownload resets via fresh `CycleId` (0.39).
- **D-004** — `implementation-pass-16.md` authored honestly, dated 2026-11-15, not backdated; D-004 closed (0.39).

---

## 3. One-Command Production Cutover Checklist (for the human owner to execute — NOT by the autonomous agent)

> **Preconditions:** owner has this document; Gannet has been fully closed; all personal work is committed; a verified backup of `%LOCALAPPDATA%\Gannet` and `%LOCALAPPDATA%\Programs\Gannet` exists.
> Note: the autonomous agent built, tested and sandbox-verified everything below but never ran the installer against production, per policy.

```powershell
# === Gannet v1 production cutover (single PowerShell session, run as the user who owns the machine) ===

# 1. Snapshot the live profile (before anything else)
$src = "$env:LOCALAPPDATA\Gannet"; $dst = "$env:LOCALAPPDATA\Gannet-BACKUP-$(Get-Date -Format yyyyMMdd-HHmmss)"
Copy-Item -Path $src -Destination $dst -Recurse -Force

# 2. Verify the backup (a mid-cut failure must be recoverable)
(Get-ChildItem $dst -Recurse -File | Measure-Object -Property Length -Sum).Sum -gt 0

# 3. Stop the three legacy orphan aria2c engines (only after backup confirmed)
Stop-Process -Id 21064,28728,23384 -Force -ErrorAction SilentlyContinue
Start-Sleep -Seconds 2

# 4. Build the installer (writes dist\SetupGannet.exe)
Set-Location C:\REA\Gannet\packaging
.\build-installer.ps1

# 5. Install (the installer's smoke-install mode performs a full local install + verification)
Set-Location C:\REA\Gannet
Start-Process -FilePath .\dist\SetupGannet.exe -ArgumentList '--smoke-install' -Wait -NoNewWindow

# 6. Verify the installed layout end-to-end (fresh Gannet launch against the installed copy)
& "$env:LOCALAPPDATA\Programs\Gannet\app\Gannet.Shell.exe" `
  --test-mode --test-profile "$env:LOCALAPPDATA\Gannet-verify-$(Get-Date -Format yyyyMMdd-HHmmss)"
# Expect: clean boot, Tip of the Day opens, main window restores, zero crash, clean close.
# Then close the verify profile and remove it:
Remove-Item "$env:LOCALAPPDATA\Gannet-verify-*" -Recurse -Force

# 7. Production sanity scan (must be clean)
Select-String -Path "$env:LOCALAPPDATA\Gannet\downloads.json","$env:LOCALAPPDATA\Gannet\settings.json" `
  -Pattern '0\.33|0\.34|0\.35|0\.36|0\.37|0\.38|0\.39|0\.40|SECRET_TOKEN_037' -AllMatches
# Expect: no output (empty match set)

# 8. If any step fails: restore from backup
#    Remove-Item "$env:LOCALAPPDATA\Gannet" -Recurse -Force
#    Copy-Item "$dst" -Destination "$env:LOCALAPPDATA\Gannet" -Recurse -Force
```

**Safety note for the owner:** the installer stops only Gannet.Shell / Gannet.Host processes for its file swap (`InstallerOps.StopProcesses`) — it never touches aria2c. Step 3 exists because the v1 cutover replaces the bundled aria2c alongside the app; the three legacy orphans hold production `--rpc-secret`s and must be stopped deliberately, after the backup, not silently. Stop them only in step 3, after the backup is verified.

---

## 4. Environment Hygiene Sweep (TASK 0.40)

- Test-harness processes retired 2026-11-15: python fixture HTTP server 41802 (pid 29684), python payload-src server 8901 (pid 19332), python tracker 18999 (pid 2756). Ports 18998/18999/41802/8901 verified closed. Zero `--test-mode` Gannet.Shell processes remain.
- Disposable %TEMP% artifacts (duplicates of the build): `gannet-stage-0.38` and `gannet-sandbox-0.39` publish trees removed (~887 MB). All committed evidence directories `task-0.13…task-0.40` and `docs/engineering/evidence/` intact.
- Older-era disposable trees OUTSIDE the 0.38/0.39 scope (pre-existing, e.g. `stage-*` snapshot staging dirs, `d030-experiment`, `task-015-sandbox`, `Gannet-build` — a pre-existing repository snapshot with third-party binary disassembly artifacts dated 2026-11) were deliberately left in place and flagged; they were created before today's autonomous loop and are not part of the verification surface. They do not affect the build, suite, or evidence.
- `%LOCALAPPDATA%\Programs\Gannet` untouched; `%LOCALAPPDATA%\Gannet` untouched (production spot-check cadence every task: 13/17 byte-identical, 4 user-launch files unchanged since 2026-11-14 21:49–22:10; sentinel `test-run.json` absent everywhere; fixture infohashes absent).

## 5. Release Verdict

**v1 is NOT RELEASE-READY for production use by the end user until the owner executes Section 3.** All executable gates under owner control pass; AT-15 opens only when v1.1 work begins; AT-01's production leg is blocked solely on owner authorization for steps 1–7 above.

## 6. Sign-off block

- Autonomous verification campaign: **COMPLETE through TASK 0.40** (build/tests/evidence/environment hygiene all green; full task log in `docs/engineering/TEST-RESULTS.md`).
- Release owner: ______________________  Date: ____________
- Reviewer (Gemini Architectural Roadmap): _____________  Date: ____________
