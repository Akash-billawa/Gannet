# HANDOFF - TASK 0.39: D-045 Duplicate "Download Complete" Dialogs + D-004 Closure + AT-01 Sandboxed InstallerOps Verification

Date: 2026-11-15 - Executor: OpenCode - Status: implementation + live verification complete; **awaiting Gemini re-acceptance. Release NOT GO.**

Restrictions honored: disposable profiles only; all launches `--test-mode --test-profile`; no production-profile launch or write; no Git operations; no installer rebuild; orphan aria2 PIDs 21064/28728/23384 alive and untouched; installer untouched (`dist\SetupGannet.exe` STALE, never run; no sandbox wrote `%LOCALAPPDATA%` by construction). Production spot-check: **13/17 byte-identical** vs `task023-prod-baseline.json`; 4 user-launch files unchanged since 2026-11-14 21:49–22:10 with zero task-0.39 markers; sentinels NONE; fixture-infohash/passkey hits 0. Suite **931/931** (Release net8.0); build **0 warnings / 0 errors** (Shell + Core + Installer).

Requirement (Gemini Architectural Roadmap, TASK 0.39): (1) Diagnose & fix D-045 (duplicate "Download Complete" dialogs across restart). (2) Close D-004 honestly in `docs/evidence/torrent-v1/implementation-pass-16.md` (dated 2026-11-15, not backdated). (3) Verify AT-01 against a sandboxed installer surface via non-breaking `InstallOptions` overloads; no registry/shortcuts/process-kill; nothing written into production.

## 1. What was delivered, honestly

### Phase 1 - D-045 root cause & fix (shipped; suite 931/931; build 0/0)
**Root cause (precise).** The completion lifecycle fires `ShowCompleteDialog` from two independent paths for torrent rows: (a) the inline UI refresh tick on `row.State == Completed → _completedSeen.Add`, and (b) the durable outbox dispatcher on `TryClaim("PayloadComplete/…")` → `ShowCompleteDialogHandler`. Within a session `_completeDialogs.ContainsKey(row)` was supposed to de-duplicate, but the guard + creation were unsynchronized and `_completeDialogs[row] = dialog` could silently overwrite a prior registration (two windows, one leaked). In addition, **`RemoveRow` (remove-only / delete-from-disk) never closed a still-open completion dialog for the row** — an operator could delete a completed task and be left with a stale "Download Complete" window whose row no longer existed.

**Fix.** `MainWindow.ShowCompleteDialog`: guard + `TryAdd` + creation are now atomic inside one `lock (_completeDialogs)`; returns early when `_manager.Rows` no longer contains the row. New `CloseCompletionDialogForRow(row)` (locked remove + Close) called from `RemoveRow`. `RedownloadRow` already assigns a fresh `CycleId` — the completion latch resets by construction (unit-pinned).

**Unit pin (new).** `CompletionOutboxTests.RestartIdempotency_DeliveredCycleNotReenqueued_RedownloadFresh`: delivered cycle re-enqueued at "restore" produces no new intents and nothing due; a deliberate Redownload surfaces fresh intents per action (the legitimate second notification).

**Live verification (disposable profile `e6d1096b…`, `--test-mode`).** Full 0.38-A2 sequence reproduced: BT job mid-flight → graceful app close → relaunch → Resume → completed → **zero** completion windows appeared on restore; exactly **one** "Download Complete" window per completion lifecycle (observed after two separate Redownloads); exactly **zero** after a third relaunch; **deleting** the completed row auto-closed the still-open completion window (delete-confirm's `closedWindowHwnds=[21235164]`). Outbox persisted 18 records, **all Delivered**; no re-dispatch observed across restarts.

**Honest boundary (recorded in EVIDENCE.md):** the 0.38 observation conflated two windows belonging to two different completing rows; the genuine defect was the stale window surviving its row's deletion. Both windows are now impossible by construction.

### Phase 2 - D-004 closure (2026-11-15)
Existing pass files audited (`docs/evidence/torrent-v1/implementation-pass-*.md`, dated 2026-11-12). **`implementation-pass-16.md` authored 2026-11-15** — explicitly dated, explicitly scoped as the verification-and-release-gate campaign record; documents the AT-01..AT-15 matrix after 0.38/0.39, and — on its face — the residual gates (AT-15 v1.1 not started; AT-01 production install NOT EXECUTED). Not backdated; not a scope expansion. DEFECT-REGISTER: **D-004 → VERIFIED (TASK 0.39)**.

### Phase 3 - AT-01 sandboxed InstallerOps verification (zero production impact)
- `src\Gannet.Installer\InstallerOps.cs`: additive `InstallOptions(InstallRoot, DataRoot, SkipProcessKill, SkipShellIntegration, ExtensionIds)` — production paths unchanged when options is null; `Install()` / `VerifyInstall()` gained the overloads; shortcut/registry/Run key/uninstall writes are executed only when integration is not skipped (production unaffected).
- `src\Gannet.Installer\App.xaml.cs`: `--sandbox-root <dir>` couples the existing `--smoke-install` harness to a disposable root (`<sandbox>\install`, `<sandbox>\data`).
- **Sandbox run report** (`evidence/task-0.39-2026-11-15/sandbox-install-report.txt`): all 12 checks PASS/PASS-SKIP — app+host deployed, `com.gannet.host.json` valid (name `com.gannet.host`, `path` = disposable host, allowed_origins `[chrome-extension://haeddpbbkachpmpefgcpcpifedljcicm/]`), no registry/shortcut/process side effects (PASS-SKIP lines by construction). Exit code 0.
- **Boot proof**: sandbox-installed `install\app\Gannet.Shell.exe` launched with `--test-mode --test-profile <disposable 0.39 profile>` — clean boot, main window, clean close. Screenshot non-blank (`gannet-0.39-sandbox-installed.png`).
- **Production install NOT EXECUTED.** The exact authorization needed + steps are unchanged from HANDOFF-task-0.38.md §4.

### Phase 4 - Live DeskPet verification (fresh disposable profile `e6d1096b…`)
- **TEST A** PASS: A2-style restart/restore/resume cycle; zero replayed completion dialogs on either of two relaunches; one dialog per completion (UIA enumeration).
- **TEST B** PASS: Redownload resets the latch; new cycle surfaces exactly one completion dialog (verified twice).
- **TEST C** PASS: sandboxed installer layout + NM manifest + sandbox-installed boot (12/12 checks; non-blank screenshot; manifest validated on disk).
- **TEST D** PASS: `implementation-pass-16.md` on disk (dated 2026-11-15); D-004 & D-045 VERIFIED in register; **programmatic scan: zero open P0/P1/P2 defects** (D-003 MITIGATED; D-004 VERIFIED; D-045 VERIFIED).
- **TEST E** PASS: production 13/17 byte-identical; 4 user-launch files unchanged since 2026-11-14 21:49–22:10 (zero task-0.39 markers); sentinels NONE; fixture/passkey hits 0; orphans untouched; 0.39 PNGs non-blank (magic + size).

### Phase 5 - Documentation
RELEASE-CHECKLIST (AT-01 row + verdict header), TEST-RESULTS (0.39 block), DEFECT-REGISTER (D-045 added+VERIFIED; D-004 closed; zero open P0/P1/P2), REQUIREMENTS-TRACEABILITY (AT-01 row + 0.39 addendum), ROADMAP (0.39 line), this file, `evidence/task-0.39-2026-11-15/` (EVIDENCE.md; `gannet-0.39-sandbox-installed.png`, `gannet-0.39-row.png` non-blank; `sandbox-install-report.txt`; `com.gannet.host.json`; `d045-readbacks-0.39.txt`; `tracker-auth-0.39.txt`).

## 2. Complete release-readiness matrix (AT-01 through AT-15), as of 2026-11-15 + TASK 0.39

| ID | Title | Status | Verified how |
|---|---|---|---|
| AT-01 | Default profile backward-compat / golden baseline | **PARTIAL - staged + sandbox-verified 0.38/0.39** | Golden maps byte-identical (unit); migration leg (0.28); Reset (0.32); staged publish boot incl. legacy seed round-trip (0.38); sandboxed InstallerOps (12/12 checks; valid NM manifest; sandbox-installed boot) (0.39); **production install NOT EXECUTED (explicit user authorization required)** |
| AT-02 | Magnet metadata-only | PASS | Campaign live verifications + suite |
| AT-03 | Stale probe rows | PASS | Campaign |
| AT-04 | Probe watchdog 45/300 s | PARTIAL | Live legs OK; D-023 does not reproduce (0.27); unimplemented permissions legs documented |
| AT-05 | No payload before selection+Start | PASS | Campaign |
| AT-06 | Duplicate infohash all states | PASS/VERIFIED | 0.29–0.31 legs; D-010/D-011 closed (0.34) |
| AT-07 | Filesystem/free-space/FAT32/long-name preflight | PASS/VERIFIED (0.36) | Unit matrix + live WSL-probe + >259-char live |
| AT-08 | Private .torrent override lock | PASS | Campaign |
| AT-09 | Private magnet after metadata | PASS | Campaign |
| AT-10 | Tracker tiers deterministic | PASS/VERIFIED (0.34) | Live malformed-tracker rejection + tier preservation |
| AT-11 | Apply scopes behave as labelled | PASS/VERIFIED (0.38) | changeGlobalOption/changeOption on Save, live readback (4096/2, 102400) |
| AT-12 | Seeding modes + two completion events | PASS/VERIFIED (0.35/0.36) | All 5 modes live or wire-verified; D-031 closed |
| AT-13 | bt-remove-unselected guarded | PASS/VERIFIED (0.37) | Live byte-identity guard, collision auto-rename, arm-refusal, dialog matrix |
| AT-14 | Input/RPC/logs contained | PASS/VERIFIED (0.37) | Over-limit/traversal/reserved/zero-piece refusals; loopback RPC + secret; DPAPI across restart; 0 plaintext passkeys |
| AT-15 | v1.1 integrated power-feature verification | **NOT RUN (by policy)** - matrix sweep + audits complete (0.38/0.39: zero open cross-task P0/P1/P2) | All AT-01..AT-14 independently live-verified or golden/unit-verified; evidence sweeps (65/65 PNGs task-0.23..0.37 + 0.38/0.39); suite 931/931; build 0/0 |

**Release verdict: NOT GO** (gates remaining: AT-15 v1.1 execution + user-authorized AT-01 production install).

## 3. Honest incidents & boundaries (nothing hidden)
1. Clean-exit events ×2 this session (same pattern as 0.36–0.38); rows restored deterministically on every relaunch.
2. The loopback passkey-auth seeder died silently twice; relaunched with `--check-integrity=true`; the app's announce was accepted each time (`08:49:46` and `08:54:39 started` lines in `tracker-auth-0.39.txt`).
3. The 0.38 "duplicate dialog" framing was refined on audit: the second window on that run belonged to a different completing row (gannet-empty). The true defect was the stale window surviving row deletion - fixed in 0.39 and live-verified explicitly.
4. Sandbox self-copy intentionally skipped in sandbox mode (the verified layout is the app+host pair only); production paths byte-identical when options=null.
5. The outbox "at-least-once" delivery policy for `CompletionDialog` after a crash boundary is deliberate and unchanged; restart replay remains at-most-one per cycle across any number of relaunches.
6. AT-15 stays NOT RUN by policy; no v1.1 item was fabricated; the audits only assert what exists.

## 4. State of the repo after this task
- Suite **931/931** (Release net8.0); `dotnet build -c Release` Shell + Core + Installer: 0/0.
- Evidence: `docs/engineering/evidence/task-0.39-2026-11-15/` (EVIDENCE.md, 2 verified PNGs, `sandbox-install-report.txt`, `com.gannet.host.json`, `d045-readbacks-0.39.txt`, `tracker-auth-0.39.txt`).
- Docs updated: RELEASE-CHECKLIST, TEST-RESULTS, DEFECT-REGISTER, REQUIREMENTS-TRACEABILITY, ROADMAP, HANDOFF-task-0.39.md, implementation-pass-16.md.
- No installer rebuild; no production writes; no Git operations; all launches test-mode; disposable profiles only.

## 5. For the reviewer (Gemini)
Claims to re-accept: D-045 fixed deterministically (atomic guard + row-store-membership check; `RemoveRow` closes tracked completion windows; Redownload fresh CycleId resets the latch - unit-pinned); D-004 closed honestly (2026-11-15, not backdated); AT-01 sandboxed InstallerOps verified end-to-end (12/12 checks; valid NM manifest on disk; sandbox-installed binary boots cleanly) with **zero production impact**; register audit zero open P0/P1/P2; suite 931/931; build 0/0; production 13/17; sentinels NONE; orphans 21064/28728/23384 alive and untouched; installer untouched; all launches disposable/`--test-mode`; no Git operations.
