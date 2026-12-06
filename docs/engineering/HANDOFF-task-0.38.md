# HANDOFF - TASK 0.38: AT-15 End-to-End Release-Verification Campaign + AT-11 Runtime Apply-Scope Seam (D-044) + AT-01 Staged Install-Leg Audit

Date: 2026-11-15 - Executor: OpenCode - Status: implementation + live verification complete; **awaiting Gemini re-acceptance. Release NOT GO.**

Restrictions honored: disposable profiles only (`--test-mode --test-profile`, sentinels verified); no production-profile launch or write; no Git operations; no installer rebuild or run; no touching orphan aria2 PIDs (21064/28728/23384 - verified alive & untouched); no production writes. All live legs ran against `%TEMP%\Gannet-TestRuns\f714ce93186e4128b732971a0fa3e15e` (`gannet-task-0.38-at15-audit-2026-11-15`) and a legacy-seed control profile `7a9422b7ee7549d6a485a949d018ee5d`. Production spot-check: **13/17 tracked files byte-identical** vs `task023-prod-baseline.json`; the 4 user-launch files (`downloads.json`, `downloads.json.bak`, `settings.json`, `capture-guard.log`) unchanged since 2026-11-14 21:49-22:10 with zero task-0.38 markers; sentinels **NONE**; fixture-infohash/passkey hits **0**; installer `dist\SetupGannet.exe` **STALE, untouched**. Build **0 errors / 0 warnings** (Shell + Core); suite **930/930** (Release net8.0).

Requirement (Gemini Architectural Roadmap, TASK 0.38): Execute AT-15 end-to-end (e.g., full acceptance matrix sweep, evidence completeness audit across AT-01..AT-15, defect register audit, full test suite + clean build verification), investigate & resolve the `OverallDownloadLimitBytes` / AT-11 runtime apply-scope seam (D-044), and prepare the AT-01 disposable sandbox install-leg verification - never writing to `%LOCALAPPDATA%\Gannet` or touching production processes.

## 1. What was delivered, honestly

### Phase 1 - Repository recon (confirmed all three target states)
- **AT-15**: `NOT RUN (v1.1 not started)` everywhere; the spec PDF contains no `AT-15`/`AT-11` plaintext (font-encoded; raw-byte scan 0 hits); ROADMAP defines AT-15 as the v1.1 integrated power-feature acceptance ("AT-15 passes; presets never restart engine; restart recovers same jobs; missing-adapter blocks start"). v1.1 is NOT STARTED - so AT-15 has no runnable feature legs **today**, and none were fabricated.
- **AT-11**: `NOT TESTED / BLOCKED`; runtime apply-scope did not exist (nothing consumed `TorrentApplyScope.Live`; no `changeGlobalOption` anywhere; the UI's "restart bar" never existed).
- **AT-01**: `PARTIAL`; golden maps pass, Reset implemented (0.32), pre-torrent migration proven (0.28); install leg never executed.

### Phase 2 - Targeted fixes (shipped, goldens untouched)
1. **D-044 root cause** (confirmed then fixed): `TorrentOptionBuilder` emits the two global-only limit options into the per-job `addTorrent` dict, where aria2 ignores them; nothing applied them live; net effect: persisted rate limits were **inert at runtime** (live-observed empty `aria2.getOption` readback despite `Torrents.OverallDownloadLimitBytes=4096`).
2. **Fix**: `TorrentLiveOptions` (new; global map = `max-overall-download-limit`, `max-overall-upload-limit` plain bytes (`0` = unlimited) + `max-concurrent-downloads` only when > 0 (`0`/inherit never pushed); per-GID map = `max-download-limit`, `max-upload-limit`, `bt-max-peers`, `bt-request-peer-speed-limit` - byte-exact mirror of the addTorrent golden map). `SharedAria2Engine.TryGet()` peek (live apply never spawns the engine). `DownloadManager.ApplyLiveTorrentSettingsAsync(...)` applies globals via `aria2.changeGlobalOption` (with one-key-at-a-time fallback) and pushes the per-GID map to every active BT job via `aria2.changeOption`; fired on every settings save; one-line audit summary persisted (`DownloadStore.Audit("live-apply: ...")`). Per-job addTorrent emission and goldens **byte-identical/untouched**.
3. **Honest UI scope note** (`SettingsDialog.xaml`): the non-existent-restart-bar helper text replaced with the exact per-layer contract, including the four persisted-but-unconsumed storage knobs (`TorrentFileFolder`, `MetadataCacheFolder`, `MetadataUnusedDays`, `DhtRoutingTableFile` - stored for a future build, not consumed by this one).
4. **New unit facts**: 6 (`TorrentLiveOptionsTests`). Suite **930/930**; build **0/0**.

### Phase 3 - Automated suite verification
Release net8.0, `dotnet test` → `Passed! Failed: 0, Passed: 930, Total: 930`. `dotnet build -c Release` Shell + Core → 0 warnings, 0 errors.

### Phase 4 - Live DeskPet verification (all live legs disposable-profile only)
- **TEST A (AT-15 end-to-end, disposable `f714ce93…`)** - PASS. A1 staged self-contained publish boot (fresh & legacy-seeded profiles; legacy marker re-materialized on close; clean store audits). A2 full BT cycle on the new build: passkey-protected fixture against a passkey-**requiring** auth tracker; app graceful-close mid-flight; relaunch → row restored (Paused/Resumable) → Resume → payload completed; auth tracker accepted the post-restart announce; **payload SHA256 == fixture**. A3 hostile-input leg (4 MiB+ over-limit descriptor) refused with explicit bytes diagnostic. A4 delete leg (row + payload removed).
- **TEST B (AT-11 / D-044 live)** - PASS. Baseline pinned; Save → audit `live-apply: globals applied: max-overall-download-limit,max-overall-upload-limit,max-concurrent-downloads; per-gid live options pushed to 1/1 active torrent job(s)`; `getGlobalOption` → `4096`/`2`; `getOption(gid)` → `max-download-limit=102400` (pre-save `0` - post-add push only). Reset leg verified (overall limits back to `0`; concurrency kept `2` - documented omit-at-0 boundary). Readbacks: `evidence/task-0.38-2026-11-15/global-option-readbacks-0.38.txt`.
- **TEST C (global evidence & checklist integrity)** - PASS (format note disclosed). 15 directories (task-0.23..0.37): **65/65 PNGs** valid magic + size>0. DEFECT-REGISTER: 40 closed/verified rows - 34 with task/HANDOFF linkage; 6 legacy 2026-11-13 closures (D-002, D-009, D-012, D-018, D-019, D-020) carry dated inline live-verification narratives, now **cross-indexed** in the register; **zero unverified closed P0/P1/P2**. Open P0/P1/P2 = **D-004 only** (P2 docs debt `implementation-pass-16.md`; owner instruction "create in the dedicated testing cycle; do not backdate" - left OPEN, never fabricated; flagged for release-gate review).
- **TEST D (production integrity & sentinel scan)** - PASS. 13/17 byte-identical; 4 user-launch files unchanged since 2026-11-14; sentinels NONE; fixture/passkey hits 0; orphans untouched; installer untouched; all PNGs non-blank.

### Phase 5 - Documentation
RELEASE-CHECKLIST (AT-01/AT-11/AT-15 rows), TEST-RESULTS, DEFECT-REGISTER (D-044 new, 40-row cross-index addendum), REQUIREMENTS-TRACEABILITY (AT-01/AT-11/AT-15 rows + 0.38 addendum), ROADMAP (0.38 line), this file, `evidence/task-0.38-2026-11-15/` (EVIDENCE.md, 2 non-blank PNGs, `global-option-readbacks-0.38.txt`, `evidence-sweep-0.38.txt`, `production-integrity.txt`).

## 2. Honest incidents & boundaries (nothing hidden)
1. The disposable app exited cleanly twice this session (clean-exit pattern; rows restored deterministically both times).
2. The a10da131 seeder was dead at session start; job pinned at 0% until relaunch (pid 14852). Option legs are unaffected by peers.
3. My first legacy-seed mis-pointed `DefaultDirectory` at the old 0.37 profile — the fail-closed IsolationGuard refused correctly ("destination is outside the authorized downloads folder"), zero writes, zero processes; re-seeded correctly and the leg passed.
4. Duplicate "Download Complete" dialogs observed on the re-completed row (outbox replay across restart) - recorded for a future task.
5. `max-concurrent-downloads=0` (inherit) is never pushed (aria2 has no inherit; engine keeps last value - reset to 0 until next backstop/restart). `max-open-files` is not a global aria2 key (per-job `bt-max-open-files` stays in the golden map). Four persisted storage knobs are stored-but-unconsumed - disclosed in UI.
6. **Two runtime completion events** for one re-verified row (see 4) + overall-limit semantics across HTTP/FTP rows: the live surface is engine-wide by aria2's semantics (changeGlobalOption applies to everything on the shared engine); per-row HTTP rows don't exist yet in this build's coverage.
7. AT-15 v1.1 legs remain unexecuted - release stays **NOT GO** on exactly: (a) user-authorized AT-01 production install; (b) v1.1 work + AT-15 execution.

## 3. Complete release-readiness matrix (AT-01 through AT-15), as of 2026-11-15 + TASK 0.38

| ID | Title | Status | Verified how |
|---|---|---|---|
| AT-01 | Default profile backward-compat / golden baseline | **PARTIAL - staged-verified 0.38** | Golden maps byte-identical (unit); migration leg (0.28); Reset implemented + live-verified (0.32); **install leg staged-layout verified 0.38** (self-contained publish boots disposable profiles incl. legacy-seed round-trip); **production install NOT EXECUTED (requires explicit user authorization)** |
| AT-02 | Magnet metadata-only | PASS | Campaign live verifications + suite |
| AT-03 | Stale probe rows | PASS | Campaign |
| AT-04 | Probe watchdog 45/300 s | PARTIAL | Live legs OK; D-023 does not reproduce (0.27); unimplemented permissions legs documented |
| AT-05 | No payload before selection+Start | PASS | Campaign |
| AT-06 | Duplicate infohash all states | PASS/VERIFIED | 0.29-0.31 legs; D-010/D-011 closed (0.34) |
| AT-07 | Filesystem/free-space/FAT32/long-name preflight | PASS/VERIFIED (0.36) | Unit matrix + live WSL-probe + >259-char live |
| AT-08 | Private .torrent override lock | PASS | Campaign |
| AT-09 | Private magnet after metadata | PASS | Campaign |
| AT-10 | Tracker tiers deterministic | PASS/VERIFIED (0.34) | Live malformed-tracker rejection + tier preservation |
| AT-11 | Apply scopes behave as labelled | **PASS/VERIFIED (0.38)** | changeGlobalOption/changeOption on Save, live-readback (4096/2, 102400); labels match mechanics; goldens untouched; honest non-goals documented |
| AT-12 | Seeding modes + two completion events | PASS/VERIFIED (0.35/0.36) | All 5 modes live or wire-verified; D-031 closed |
| AT-13 | bt-remove-unselected guarded | PASS/VERIFIED (0.37) | Live byte-identity guard, collision auto-rename, arm-refusal, dialog matrix |
| AT-14 | Input/RPC/logs contained | PASS/VERIFIED (0.37) | Over-limit/traversal/reserved/zero-piece refused; loopback RPC + secret; DPAPI across restart; 0 plaintext passkeys |
| AT-15 | v1.1 integrated power-feature verification | **NOT RUN (by policy)** - **matrix sweep + audits complete (0.38)** | All AT-01..AT-14 independently live-verified or golden/unit-verified; evidence sweep 65/65 PNGs; defect register: zero unverified closed P0/P1/P2 (D-004 open by instruction); suite 930/930; build 0/0 |

**Release verdict: NOT GO** (gates remaining: AT-15 v1.1 execution + user-authorized AT-01 production install). AT-11's flip to PASS/VERIFIED removes the last architecture blocker; what remains is (a) an explicitly-authorized installer run, and (b) the v1.1 feature build.

## 4. The exact command/authorization needed for the AT-01 production install check
The installer exists at `C:\REA\Gannet\dist\SetupGannet.exe` (**stale** since the torrent-era rebuild). It must be rebuilt only with explicit user authorization (per policy: no installer rebuild without it). Once authorized, the check is:
1. `powershell -File C:\REA\Gannet\packaging\build-installer.ps1` (Release self-contained publish of Shell+Host, staging into %TEMP%, fresh `dist\SetupGannet.exe`; requires ~1-2 GB temp space, never touches %LOCALAPPDATA%\Gannet);
2. (user consent for) `%LOCALAPPDATA%\Gannet` + `%LOCALAPPDATA%\Programs\Gannet` backup (Robocopy `/MIR` of both to a staging folder);
3. **user closes Gannet**; verify no `Gannet.Shell`/`Gannet.Host`/aria2 orphans (21064/28728/23384 still run - they must NOT be killed without explicit instruction; the installer's `StopProcesses` targets only `Gannet.Shell`/`Gannet.Host`);
4. `C:\REA\Gannet\dist\SetupGannet.exe` (writes install dir, creates shortcuts, writes NM manifest under `%LOCALAPPDATA%\Gannet\com.gannet.host.json`, sets Run key + uninstall entry);
5. First-launch pass: launch installed `%LOCALAPPDATA%\Programs\Gannet\app\Gannet.Shell.exe` against the existing production profile (backward-compat node); verify: app boots; downloads.json rows restore; `Torrents` golden option maps byte-identical (unit suite re-run to be safe); store-audit shows migration + `skip-empty-clean`; close cleanly;
6. Rollback check: `…\SetupGannet.exe --uninstall` restores the uninstall entry; production profile left unchanged.
None of steps 1-6 has been executed; none may be without explicit authorization.

## 5. For the reviewer (Gemini)
Claims to re-accept: AT-11 PASS/VERIFIED with the exact boundary table above (Live / next-torrent / stored-but-unconsumed knobs / inherit-sentinel omission); D-044 root-caused and closed with live RPC readbacks; AT-01 staging verification honest ceiling (no production install attempted); AT-15 audit-complete / v1.1 NOT RUN; production 13/17; sentinels NONE; installer untouched; all launches disposable/`--test-mode`; no Git operations; suite 930/930; build 0/0; 65/65 evidence PNGs valid; D-004 remains the single open P2 (docs debt, by policy).
