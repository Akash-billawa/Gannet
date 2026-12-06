# HANDOFF — TASK 0.7: D-017 Destination Containment + DeskPet Verification + Forensic Audit

Date: 2026-11-13 · Executor: OpenCode (Fresh session) · Status: **COMPLETE — control returned to ChatGPT**

Objective reviewers:
- Objective 1: Strict containment of every test download destination — **DONE**.
- Objective 2: Actual DeskPet verification of the isolated application — **DONE**.
- Objective 3: Forensic verification of the previously restored user profile — **DONE (with an open finding)**.

Nothing in the AT-01..AT-14 campaign was started. No installer rebuilt. **No git commits made.**

---

## 1. Destination containment (implementation)

One centralized validator, `DestinationGuard` (`src/Gannet.Core/Engine/DestinationGuard.cs`), is invoked for every effective download destination. In **test mode** (`ProfileRoot.TestModeEnabled`) every destination must be a canonical descendant of the sentinel-authorized Downloads root (`TestContext.DownloadsRoot`). In **production mode** the validator is a pass-through and behavior is unchanged.

Enforcement points (all non-bypassable in test mode, fail-closed before any engine/job/row mutation):

1. `DownloadManager.RunRowAsync` (HTTP/FTP/HLS/DASH streams) — before uniquification/probe.
2. `DownloadManager.RunTorrentRowAsync` — before re-attach or reset.
3. `DownloadManager.RunMagnetRowAsync` — before magnet probe creation.
4. `DownloadManager.RunSharedTorrentJobAsync` — before shared engine start, re-used restored job match, preflight, payload-job creation.
5. `TorrentRecoveryService.ReconcileAsync` — restored rows with an unauthorized `TargetPath` are flagged `DownloadState.Error` (never re-attached, never silently rewritten).
6. `MainWindow.ApplySettings` — the user's Settings → Default download folder save is refused if the value escapes the authorized root; the refusal is shown via message box (skipped only in smoke mode).
7. `App.xaml.cs` test-mode startup — seeded `DefaultDirectory` check now routes through `DestinationGuard`; refusal → exit code 2 + stderr diagnostic + `cli-errors.log`.

### Windows path-safety decisions (be specific)

- Canonicalization strips extended-length prefixes (`\\?\`, `\\?\UNC\`), expands environment variables, resolves relative paths against the harness CWD, **preserves** `.`/`..` segments until `Path.GetFullPath` resolves them, and normalizes trailing dots/spaces **per segment** (Win32 quirk) — required so a sibling like `downloads-other` or a `..` traversal cannot evade the prefix check.
- Containment comparison is ordinal-case-insensitive with a **separator boundary** (`root + '\'`), eliminating sibling-prefix confusion.
- Drive/UNC equality contract: mixed local vs UNC never equal; UNC requires identical server+share; mixed drive letters refused.
- Alternate data streams rejected outright (any `:` at/after position 2) — deliberately conservative.
- Reparse-point inspection walks **every existing ancestor** of both the candidate and the authorized root and refuses on any junction/symlink/reparse (fail-closed on inspection error). Non-existent leaves are allowed (ancestors must be clean).
- Fail-closed on ANY doubt (unreadable ancestor, UNC mismatch, ADS, malformed prefix, whitespace-empty). Production path unchanged.

## 2. Files modified

- `src/Gannet.Core/Engine/DestinationGuard.cs` (NEW)
- `src/Gannet.Core/Engine/ProfileRoot.cs` (internal test seam `EnableTestModeForTests(ctx, downloadsRootOverride)` + internal refactor)
- `src/Gannet.Shell/DownloadManager.cs` (4 gate points)
- `src/Gannet.Shell/TorrentRecoveryService.cs` (restored-row gate)
- `src/Gannet.Shell/MainWindow.xaml.cs` (ApplySettings refusal; MessageBox, suppressed in smoke mode)
- `src/Gannet.Shell/App.xaml.cs` (seeded DefaultDirectory check via guard)
- `src/Gannet.Core.Tests/DestinationGuardTests.cs` (NEW, 17 tests)
- `src/Gannet.Core.Tests/TestIsolationTests.cs` (pinned to `CompletionOutbox` collection; null-tolerance fix)
- Docs: TEST-ISOLATION.md, README.md, DEFECT-REGISTER.md, SECURITY-REGISTER.md, TEST-RESULTS.md, ROADMAP.md, REQUIREMENTS-TRACEABILITY.md, RELEASE-CHECKLIST.md

## 3. Negative-path test results

`DestinationGuardTests` **17/17 PASS** (all on isolated synthetic roots; never against the real profile/Downloads):
within authorized root; inside profile but outside Downloads (rejected); outside profile; user's Downloads; junction escape (mklink /J, real); symlink escape (privilege-skipped if not permitted); sibling-prefix; relative + `..` traversal; UNC; engine unauthorized default (seeded); restored row with unauthorized dir; TOCTOU (validate-then-retarget); root-relative (`\payload.bin`, `C:payload.bin`); trailing dots/spaces on both base and filename; ADS (`file:stream`); production mode pass-through. Both HTTP and torrent engine paths are gated (§1) and the suite stays green.

## 4. HTTP and torrent validation results

- **HTTP (UI, DeskPet, 2026-11-13):** test-mode instance run `eba194705676e138a5c0dd151c0d68da`; Tip of the Day dismissed; Add URL → Download File Info → Start; `gannet-task07-fixture.txt` (484 B) completed; SHA-256 `D5E3D9F1…CE309E` byte-identical; file at `downloads\Documents\` inside the isolated profile; **zero writes to the user's real Downloads**; `downloads.json` row points inside the isolated root.
- **Rejected destination (UI, DeskPet):** Settings → Downloads and paths → Default download folder = `C:\Users\Akash\Downloads` → Save → visible **MessageBox "destination is outside the authorized downloads folder"**; isolated `settings.json` unchanged; real Downloads untouched. A second, process-level check with a seeded unauthorized `DefaultDirectory`: **exit code 2**, stderr `Gannet refused to start the test run: destination is outside the authorized downloads folder`, diagnostic in isolated `cli-errors.log`, no window/process leak.
- **Torrent paths:** UI-level regression not re-run this task (the TASK 0.2–0.6 swarm evidence stands; suite green includes torrent lifecycle tests + `TorrentRecoveryService` gates). **Honest gap: no new swarm run in TASK 0.7; AT-01..AT-14 remain NOT RUN.**
- App closed cleanly via UI Close; isolated profile retained as evidence (`…\Temp\Gannet-TestRuns\eba194…`, `…\9e933dd…`).

## 5. DeskPet UI verification

DeskPet 1.2.0 available and used (bridge connected, uiCompanionConnected true). Verified: window topology, Tip of the Day dismissal, Add URL / Download File Info / Start Download / Download Complete dialogs (all UIA-driven), Settings navigation (Downloads and paths), warning MessageBox capture (`#32770`, snapshot `snap_130`, full-capture PNG at `…\Temp\deskpet\shot-2294860-1794553658318.png`), clean shutdown. Isolated screenshot of the completed row verified visually. DeskPet verification is **NOT** NOT-RUN this time.

## 6. User-profile forensic comparison (do not restore)

Baseline: `gannet-live-backup-20261112-235451` (13 files, SHA-256 manifest). Preserved incident evidence: `task-05-evidence` (polluted pre-restore downloads.json/settings.json moved there) and `task-06-evidence` (pre-restore `live-settings-before-restore.json`, `live-store-audit-before-restore.log`, `live-cli-errors.log`). Current production profile compared now (TASK 0.7 audit):

| File | Verdict |
|---|---|
| capture-guard.log | IDENTICAL to backup (norm, mtime 2026-11-11) |
| com.gannet.host.json | **DIFFERS** — `path` rewritten to `C:\REA\Gannet\src\Gannet.Host\bin\Debug\net8.0\Gannet.Host.exe`; mtime 2026-11-13T12:35:27 (isolated-launch window) |
| com.gannet.host.firefox.json | **DIFFERS** — same field, same mtime |
| downloads.json / downloads.json.bak | IDENTICAL (E29EA328…) |
| extension-ids.json | IDENTICAL |
| settings.json | IDENTICAL (D65BB316…) |
| store-audit.log | IDENTICAL |
| grabber\smoke-ftp-d7f…json | IDENTICAL |
| journal\326d0b9f… | IDENTICAL |
| journal\88bb0df1… | IDENTICAL |
| journal\e2f73d19… | IDENTICAL |
| journal\e577699e… | IDENTICAL |

- Content-level (safe keys): only `path` differs in the two host JSONs; `allowed_origins` (`chrome-extension://haeddpbbkachpmpefgcpcpifedljcicm/`) and `allowed_extensions` (`gannet-connector@example.com`) unchanged. **No user settings lost; no download records lost.** DPAPI integrity of settings.json unchanged (hash identical to pristine).
- Attribution: strong-but-not-proven — the unconditional startup **browser-registration repair** is not `ProfileRoot`-aware and rewrites the live host JSONs at launch (isolated launches at 12:30 and 12:34:51 are the only app launches today; 12:35:27 write matches). Not a malicious action; a silent side effect of the dev build running from the repo.
- Forensic copies preserved at `…\Temp\opencode\task-07-evidence\live-com.gannet.host{,.firefox}.json` (and companion files). **Production profile NOT modified (no restore, no overwrite).** Any remediation needs user/ChatGPT authorization (S-016/D-021).
- Installed production host EXISTS at `C:\Users\Akash\AppData\Local\Programs\Gannet\host\Gannet.Host.exe` (so a byte-safe restore of the two JSONs is possible upon approval).

## 7. Build and test totals

- `dotnet build -c Release`: **0 errors, 0 warnings** (2026-11-13, incl. TASK 0.7 changes).
- `dotnet test … Release`: **726/726, 0 skipped** (2026-11-13).

## 8. Security findings

- **S-016 / D-021 (OPEN, Medium):** isolated (`--test-mode`) app launches rewrite the user's `%LOCALAPPDATA%\Gannet\com.gannet.host*.json` at startup (browser-registration repair, `ProfileRoot`-unaware). Tracked; NOT fixed under TASK 0.7 scope (production store untouchable unilaterally). **No user data lost** (settings/downloads byte-identical); only browser-native-messaging `path`.
- **D-017 disposition:** VERIFIED (containment + app end-to-end; see §4). S-015 updated accordingly. D-012 (isolation) unchanged.
- Existing open release blockers unchanged: D-001 (`rpc-save-upload-metadata=false`), S-005 (private-torrent end-to-end, AT-08/09), D-006 (`bt-remove-unselected-file` app guard), AT-01..AT-14 NOT RUN.

## 9. Remaining limitations / honest gaps

1. **Host-registration repair (S-016/D-021) not fixed** — root defect is in the unconditional startup repair path; out of TASK 0.7 scope (would touch user production). Needs authorization → TASK 0.8 or a dedicated fix task.
2. AT-01..AT-14 campaign untouched (by policy).
3. No new swarm run this task; torrent engine paths verified at unit + prior app level only.
4. Reparse-point detection is file-system based for EXISTING ancestors; a race where a clean directory is replaced by a junction between validation and submission is closed by the fact the engine only writes through the validated path, but no TOCTOU-free guarantee beyond existing ancestors is claimed.
5. Symlink test depends on privileges (skips cleanly if creation is refused); junction test ran against a real mklink.
6. `settings.json` rewrite at 12:35:27 produced byte-identical content; unexplained beyond "same-bytes rewrite" — noted for completeness.
7. Two pre-existing isolated run dirs retained (`eba194…` incl. downloaded fixture; `9e933dd…` seeded refusal) as evidence — safe to delete by the user anytime (they live under `%TEMP%`).
8. The HTTP fixture server (python, port 18231) has been stopped; no stray listeners remain (the loopback torrent tracker/seeders from earlier tasks are untouched).

## 10. Git and data-safety status

- All work **uncommitted** (~78 git status entries vs `HEAD b1aa8f5`, branch `master`). Nothing committed, nothing reset, no stash operations.
- Installer untouched (`dist\SetupGannet.exe` still stale by policy).
- `%LOCALAPPDATA%\Gannet` NOT modified by this task (no restore of the two host JSONs; only read + forensic copies into task-07-evidence).
- `C:\Users\Akash\AppData\Local\Temp\opencode\gannet-live-backup-20261112-235451` untouched.
- User's real `Downloads` untouched (fixture download verified there: none; `Downloads/Other` untouched).
- New evidence dir: `…\Temp\opencode\task-07-evidence\`.

## 11. What ChatGPT is asked to do

1. Review TASK 0.7 and its evidence (this file + TEST-ISOLATION.md / TEST-RESULTS.md / DEFECT-REGISTER.md / SECURITY-REGISTER.md / RELEASE-CHECKLIST.md / REQUIREMENTS-TRACEABILITY.md).
2. Decide on S-016/D-021 remediation: (a) restore the two host JSONs from the pristine backup; (b) authorize a code change making browser-registration repair test-mode aware (and disable it under `--test-mode`); (c) accept dev-path registration knowingly.
3. Authorize the next task (TASK 0.8). Do NOT authorize AT-01..AT-14 until the isolation-coverage gap for non-download writes (host registration) is closed or explicitly risk-accepted.
4. Do NOT claim the production store is 13/13 in any public document until D-021 is resolved.

**Recommendation:** option (b) (code fix) AND (a) (restore) — the restore is byte-safe and immediately returns the user's browser integration to the installed production host; the code fix prevents re-occurrence on the next isolated launch.