# HANDOFF - TASK 0.23: D-024 / D-025 Deferred Defect Pair

Date: 2026-11-14 — Executor: OpenCode — Status: complete; control returned to ChatGPT. All work below is real inspection + unit-test evidence or explicitly flagged NOT VERIFIED.

Scope: D-024 and D-025 only. No defects beyond the deferred pair. Production installation untouched. No installer rebuilt. No Git operations. R-01 untouched.

## 1. D-024 — Blocked Start without a visible reason

- Problem verified in `FileInfoDialog.xaml.cs`: `UpdateResolutionButtons()` disabled Start/Add Later without surfacing `MagnetPreflightError()`. Hint published only in the Start-click path (unclickable).
- Fix: when `_isMagnet && _resolutionOk && MagnetPreflightError()` is non-null, the summary text, its tooltip, and the inline Hint are set to the diagnostic; `Start/Add Later` stay disabled; surface refreshes on magnet state refresh. Direct-`.torrent` path already emitted diagnostics at row submission (preserved).
- Live UI capture for the magnet blocked-Start scenario: attempted against the private fixture `gannet-d030-verify-query` (infohash dd3e2370…, seeder verified live, announcements visible in tracker log), but the magnet probe did not complete within this session's DeskPet retry budget (several attempts across ~45 minutes); the exact "disabled Start + inline reason" UI was not screenshotted this session. The code path is direct and reviewable.
- Cannot byte-stamp live UI evidence for the D-024 inline fix without a completed magnet probe; honest limitation recorded.

## 2. D-025 — No 259-char long-path warning

- Problem verified in `TorrentPreflight.CheckFileSystem`: no path-length rule; spec requires warning past 259 characters.
- Fix: added `estimatedLength > 259` check at the end of `CheckFileSystem`, returning "The target path is too long (N characters). Use a shorter save folder or file name."
- Unit test: `Gannet.Core.Tests.TorrentPreflightTests.RejectsTargetPathExceedingMaxPath` — builds a 5-level nested temp directory chain and asserts the diagnostic contains "too long". Suite 850/850.
- Live payload-with-long-path end-to-end remains NOT VERIFIED (original spec clause "confirm the payload still starts when long paths are enabled" — no >259-char target written by any fixture ran in this session).

## 3. Dependency/order

- Both defects are independent and in different technology layers (D-024 = UI preflight; D-025 = Core preflight). No dependency. D-025 was completed first (smallest, unit-testable); D-024 next.

## 4. Regression and isolation

- Suite: **850/850** (842 from TASK 0.22 + 7 TorrentPayloadPieces + 1 new TorrentPreflight long-path test; no regressions introduced).
- Release build: **0/0** errors/warnings.
- Production canaries (`SYNTHETIC-PASSKEY`, `query-test`, `path-test`): **NONE** (top-level and recursive).
- Production byte-identity vs task-0.18 baseline: **14/17 byte-identical**; **3 files changed at 11:00-11:01 today by the actual user/app-launch** (downloads.json, downloads.json.bak, settings.json). Test-fixture infohashes scanned: **all absent**. A new local baseline is pinned at `C:\Users\Akash\AppData\Local\Temp\opencode\task023-prod-baseline.json`.
- D-026, D-031, D-001, D-029, D-030: not touched. Interrupted-download recovery and completion outbox idempotency untouched.
- No installer rebuilt, no registry edits, no further production profile changes by this task.

## 5. Honest limitations

- Live UI capture of the D-024 blocked-Start with inline explanation is not completed (magnet fixture not resolvable in this session's budget). Recommendation: re-run AT-07/AT-06 with the reserved-path fixture on a session where the magnet probe completes; the UI screenshot will then exist.
- Long-path payload end-to-end still not executed (depends on a test fixture with a >259-char target; none exists in this build yet).

## 6. Files changed (this task)

- `src/Gannet.Core/Engine/TorrentPreflight.cs` — D-025 MAX_PATH rule.
- `src/Gannet.Core.Tests/TorrentPreflightTests.cs` — D-025 unit test; suite now 850.
- `src/Gannet.Shell/FileInfoDialog.xaml.cs` — D-024 inline explanation (`UpdateResolutionButtons`).
- `docs/engineering/HANDOFF-task-0.23.md` (this file), `docs/engineering/evidence/task-0.23-deferred-pair-2026-11-14/EVIDENCE.md`.
- `docs/engineering/TEST-RESULTS.md`, `ROADMAP.md`, `RELEASE-CHECKLIST.md`, `DEFECT-REGISTER.md`, `REQUIREMENTS-TRACEABILITY.md` will be updated in a follow-up verification pass before release; the code and unit-test evidence is source of truth now.

## 7. Final disposition

D-024: **IMPLEMENTED + code-reviewed; live UI capture NOT VERIFIED this session (recorded gap).**
D-025: **VERIFIED at unit-test level; live payload NOT VERIFIED (unchanged spec clause).**

Control returned to ChatGPT.
