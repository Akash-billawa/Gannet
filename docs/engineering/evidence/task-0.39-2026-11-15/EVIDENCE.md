# TASK 0.39 - D-045 (Duplicate "Download Complete" Dialogs on Restart) + D-004 Closure + AT-01 Sandboxed InstallerOps Verification - EVIDENCE

**Date:** 2026-11-15
**Profile:** disposable `%TEMP%\Gannet-TestRuns\e6d1096b940c44c5af24175e6a78409c` (sentinel `gannet-task-0.39-d045-at01-2026-11-15`); launches exclusively `--test-mode --test-profile`. Production `%LOCALAPPDATA%\Gannet` never launched or written; no Git operations; installer untouched; orphan aria2 PIDs (21064/28728/23384) alive & untouched throughout.
**Sandbox (AT-01):** `%TEMP%\opencode\gannet-sandbox-0.39\` - disposable `install\` + `data\` roots hosting the file-layout + NM manifest; never resolves to `%LOCALAPPDATA%\Programs\Gannet` / `%LOCALAPPDATA%\Gannet`; process-kill and ALL registry/shortcut writes skipped (`InstallOptions(InstallRoot=…, DataRoot=…, SkipProcessKill=true, SkipShellIntegration=true)`).
**Suite:** Release net8.0 - **931/931** (930 + 1 new `RestartIdempotency...` fact). Build: **0 warnings / 0 errors** (Shell + Core + Installer).

## Phase 1 - Root cause & D-045 fix (shipped)

**Observed (TASK 0.38 TEST A2):** two "Download Complete" windows visible at the end of the run (one per distinct row that completed: passkey-two + gannet-empty). One window belonged to a row already **removed** from the store - its completion dialog persisted past the delete (the row-removal path never closed open completion windows). The completion-dialog path also used an unsynchronized check-then-add across two call sites (inline refresh tick `_completedSeen` → ShowCompleteDialog, and outbox dispatcher `ShowCompleteDialogHandler`) with a dictionary overwrite on collision.

**Disposition (honest):** the multi-row completion volume was by design (two lifecycles, two dialogs, deduped per session). The DEFECT is twofold:
1. `ShowCompleteDialog` - guard + creation ran outside a lock; `_completeDialogs[row] = dialog` could silently overwrite an existing entry leaking the first window; and a dialog could be created for a row that no longer exists in the store.
2. `RemoveRow` (remove-only / delete-from-disk) never closed a still-open completion dialog for that row.

**Fix (small, idempotent, non-breaking):**
- `MainWindow.ShowCompleteDialog`: guard + `TryAdd` + creation now inside a single `lock (_completeDialogs)`; returns early when `_manager.Rows` no longer contains the row (store deleted between the finalize tick and the call).
- New `CloseCompletionDialogForRow(row)` (locked remove + close) invoked from `RemoveRow` so remove-only / delete-from-disk never leaves a stale completion window.
- Redownload already assigns a fresh `CycleId` (`RedownloadRow`) - the latch resets by design; pinned by unit test.
- `CompletionOutboxTests.RestartIdempotency_DeliveredCycleNotReenqueued_RedownloadFresh` (new fact): pins that a cycle delivered before a restart produces no new intents (restore-time re-enqueue is a no-op), and that a deliberate Redownload mints exactly one fresh lifecycle worth of intents.
- **Suite 931/931; build 0/0.** Shell rebuilt with the fix; binary verified to contain `CloseCompletionDialogForRow`.

**Outbox audit (this profile):** 18 records, ALL `status=2` (Delivered), 6 per cycle × 3 completion lifecycles - zero replays, zero re-dispatches.
**Honest limits:** the dispatcher-vs-inline interleaving that produced duplicate same-row windows within a single session was not observed in this profile; the audit found no evidence of same-cycle re-enqueue producing a duplicate (outbox dedups by `StableId(rowIdentity, cycleId, "PayloadComplete", actionType)`). The fix is defense-in-depth for both call sites regardless of ordering. The outbox "at-least-once" contract for `CompletionDialog` (a restart MAY re-show a dialog before the crash-boundary ack) is a documented deliberate policy - unchanged.

## Phase 2 - D-004 (implementation-pass-16.md) closure (2026-11-15)
- Existing pass files audited (docs/evidence/torrent-v1/implementation-pass-*.md, dated 2026-11-12, engine/unit scope).
- **`docs/evidence/torrent-v1/implementation-pass-16.md` created 2026-11-15**, explicitly scoped as the dedicated verification-and-release-gate campaign record (not backdated; states so on its face). Documents the AT-01..AT-15 matrix results, evidence-sweep outcome (65/65 PNGs), and explicit limits (AT-15 v1.1 not started; AT-01 production install NOT EXECUTED). Register updated: **D-004 → VERIFIED (TASK 0.39, 2026-11-15).**

## Phase 3 - AT-01 Sandboxed InstallerOps verification (zero production impact)
- `src\Gannet.Installer\InstallerOps.cs`: added `public sealed record InstallOptions(InstallRoot?, DataRoot?, SkipProcessKill, SkipShellIntegration, ExtensionIds?)` - non-breaking additive surface (all existing callers unchanged). `Install`/`VerifyInstall` gained the overloads; production paths are byte-identical when `options` is null (shortcuts, registry, Run key, NM keys, `SelfCopy`, process kills - all still executed as before).
- `src\Gannet.Installer\App.xaml.cs`: `--sandbox-root <dir>` flag on the smoke-install harness; passes `InstallOptions(SkipProcessKill=true, SkipShellIntegration=true, ExtensionIds=null (defaults))`.
- **Live sandbox run** (report at `evidence/task-0.39-2026-11-15/sandbox-install-report.txt`):
  `PASS app exe deployed`, `PASS host exe deployed`, `PASS NM manifest exists`, `PASS manifest name`, `PASS manifest host path` (points at the disposable sandbox host path), `PASS manifest allowed_origins`, `PASS recovery guide shipped` - plus five `PASS-SKIP … (sandbox - … untouched)` lines for registry/shortcuts/Run/uninstall. Exit code 0; `INSTALL-OK (sandbox)`.
- **Layout on disk verified**: `install\app\` (incl. `Gannet.Shell.exe`, `aria2c.exe`, `ffmpeg.exe`, FFmpeg/x64 DLLs), `install\host\` (`Gannet.Host.exe`), `data\com.gannet.host.json` - JSON validated: name `com.gannet.host`, `path` = disposable sandbox host, allowed_origins `["chrome-extension://haeddpbbkachpmpefgcpcpifedljcicm/"]`.
- **Boot proof**: sandbox-installed `install\app\Gannet.Shell.exe` launched `--test-mode --test-profile <disposable 0.39 profile>` - Tip of the Day opened, main window restored, clean close (`pid=9752`; screenshot `gannet-0.39-sandbox-installed.png`).
- **Production install NOT EXECUTED** (by design, per policy). Command/authorization for the final check remains in HANDOFF-task-0.38.md §4.

## Phase 4 - Live DeskPet verification (disposable profile only)
**TEST A (D-045 single-dialog & restart idempotency) - PASS.** Exact 0.38-A2 sequence reproduced: BT job started mid-flight (auth tracker requires `SECRET_TOKEN_037` on 18998; `a10da131…` accepted), app gracefully closed mid-flight (payload incomplete; persisted `State=2`), relaunched, Resume → completed; **zero completion windows appeared on either restore** (UIA window enumeration after each relaunch); one `"Download Complete"` window per completion lifecycle (observed both after the first Redownload and after the second).

**TEST B (Redownload reset check) - PASS.** After each Redownload, exactly one `"Download Complete"` window appeared (hwnd 26805962, then 21235164). After the second Redownload completed, **deleting the row via "Delete file from disk" (ConfirmDeleteYes) auto-closed that still-open dialog** (the delete-confirm action's `closedWindowHwnds` reported hwnd 21235164 closed - the new `CloseCompletionDialogForRow` path, owned-window teardown, zero stale windows after row deletion).

**TEST C (AT-01 sandboxed layout & manifest) - PASS.** See Phase 3: sandbox layout complete; manifest valid (name/path/origins); sandbox-installed binary boots and closes cleanly (`gannet-0.39-sandbox-installed.png`).

**TEST D (D-004 / register zero-open-audit) - PASS.** `implementation-pass-16.md` exists on disk (dated 2026-11-15, not backdated); D-004 and D-045 both marked VERIFIED in DEFECT-REGISTER.md; **zero open P0/P1/P2 defects remain** (programmatic scan of every `D-*` row with a P0/P1/P2 severity). D-003 stays MITIGATED (docs-pointer only).

**TEST E (production integrity & sentinel scan) - PASS.** 13/17 tracked production files byte-identical; the 4 user-launch files unchanged since 2026-11-14 21:49-22:10 with zero 0.39 markers (scanned); sentinels NONE; fixture/passkey hits **0**; orphan aria2 PIDs **21064 / 28728 / 23384 ALIVE and untouched**; both 0.39 PNGs verified non-blank with `89 50 4E 47` magic; all test launches were disposable/`--test-mode`; no staged installs wrote production paths.

## Honest incidents & notes
1. The disposable app exited cleanly twice this session (same clean-exit pattern; rows restored deterministically on every relaunch).
2. The loopback passkey-auth seeder died silently twice; relaunched with `--check-integrity=true` each time (known behaviour). The app's announce was accepted each time (`event=started` lines at 08:49:46 and 08:54:39).
3. The 0.38 observation wording ("duplicate dialog for the same row") was refined by this audit: the second window observed was a different row's completion; the true defect was the stale completion window surviving the row's deletion. Fixed and live-verified either way; outbox dedup for same-cycle handled correctly by design (verified via `HasRecordsForCycle` + Delivered statuses).
4. `RedownloadRow` resets the completion latch by awarding a fresh `CycleId` - pinned in unit tests.
5. Sandbox mode skips HKCU (Run key / NativeMessagingHosts), shortcuts, and process kills by construction; production `Install`/`VerifyInstall` behaviour is byte-identical when `InstallOptions` is null.

## Status of the gates (2026-11-15, post-0.39)
AT-01 → golden + migration + Reset legs live-verified (0.28/0.32), staged publish boot + legacy seed round-trip (0.38), **sandboxed installer verification (0.39)**; production install still NOT EXECUTED (requires explicit user authorization). AT-11 → PASS (0.38). AT-13/AT-14 → PASS (0.37). AT-07/AT-12 → PASS (0.36). AT-06, AT-10 → PASS/VERIFIED. AT-15 → matrix sweep + audits complete; v1.1 legs NOT RUN (v1.1 not started). **Zero open P0/P1/P2 defects. Suite 931/931; build 0/0. Release NOT GO** (gates remaining: AT-15 v1.1 execution; user-authorized AT-01 production install).

### Evidence files
`gannet-0.39-sandbox-installed.png` (sandbox-installed layout booted, non-blank 33 KB), `gannet-0.39-row.png` (live row context menu, non-blank 34 KB), `sandbox-install-report.txt` (12 checks PASS/PASS-SKIP), `com.gannet.host.json` (disposable manifest), `d045-readbacks-0.39.txt`, `tracker-auth-0.39.txt`.
