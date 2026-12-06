# HANDOFF — TASK 0.24: D-024 / D-025 End-to-End Verification and Closure

Date: 2026-11-14 — Executor: OpenCode — Status: complete; control returned to ChatGPT. All claims below are evidence-backed or explicitly flagged.

Scope honored: D-024 / D-025 only. No installer rebuilt. No Git operations. No production-profile modifications. No unrelated defect fixes (the cache-shadowing defect is reported, not fixed). Disposable sentinel profiles only; production `%LOCALAPPDATA%\Gannet` untouched.

## 1. D-024 — disposition: **VERIFIED**

- Blocked magnet reproduced live in a fresh test profile with synthetic private fixture `gannet-d024-contxt.torrent` (`CON.txt`, infohash e5e8402e…): file list resolves; Start/Add Later disabled; MagnetSelectionSummary red text + tooltip = exact preflight diagnostic; inline Hint shows the same diagnostic (`Cannot start yet`); diagnostic persists while Start is disabled; screenshot `evidence/task-0.24-2026-11-14/d024-blocked-magnet-reserved-name.png`.
- Direct `.torrent` path regression: row refused with `The selected path component 'CON.txt' uses a reserved Windows name.`, state Error, no job, nothing created on disk — unchanged behavior, verified live.
- Selection-state caveat: the "inline explanation is not visible until probe resolves" caveat was adjudicated — pre-resolution there is no preflight to explain; the actual defect (blocked diagnostic never clears after the block clears) was found and corrected within D-024 scope (`_magnetPreflightBlockShown`; restore success surface when the preflight clears). Verified live (§1.5 of the evidence file).
- Magnet preflight/resolution state transitions reviewed: block/clear cycle coherent with fix.

## 2. D-025 — disposition: **VERIFIED**

- Runtime investigation documented: Windows LongPathsEnabled=1; Gannet.Shell.exe has an `asInvoker` manifest without `longPathAware`; aria2c.exe has no PE resource directory (no manifest) → the legacy 259-char boundary applies to both; product requirement unchanged.
- Exact calculation validated and corrected: `<dir>\<root>` (single-file/.root-level) and deepest member `<dir>\<root folder>\<member>` (multi-file), UTF-16 code units, no double separators; previously under-counted multi-file members.
- Boundary results: 258 accepted, 259 accepted, 260 rejected, 261 rejected — unit tests with actual Windows path strings, plus drive-root legs; diagnostics carry the exact character count.
- Live preflight: `gannet-d025-midname.torrent` (200-char name) — blocked at `298 characters` with the 97-char default dir (exact arithmetic confirmed), cleared and Start enabled with a 44-char save dir; screenshots `d025-blocked-too-long-298.png`, `d025-cleared-success-surface.png`.

## 3. Regression

- Suite **857/857** (850 + 7 new tests); Release build **0/0**.
- D-024 magnet blocked + clear cycle: PASS. D-024 direct `.torrent` regression: PASS. D-025 boundary/member/drive-root legs: PASS. D-025 live preflight: PASS.
- D-026 recovery gate / D-031 piece-verification: untouched by this task; suite green.
- D-001/D-029/D-030 canaries: **NONE** in `%LOCALAPPDATA%\Gannet` (recursive).

## 4. Production integrity

- Executable/binary identity: **14/17 byte-identical** vs both pinned baselines (task018/task023).
- Runtime-data: **3/17** (`downloads.json`, `downloads.json.bak`, `settings.json`) are user/app-generated state, mtimes 11:00/11:01 today by the app/user launch; **byte-identical to the task023 pinning**; differ from task018 only by those runtime writes. No test-fixture infohashes; canaries NONE; this work never wrote the production profile. The task023 baseline is preserved (scope = full 17-file tree; integrity established: matches live tree for all 17 files).

## 5. Files changed

- `src/Gannet.Core/Engine/TorrentPreflight.cs` — deepest-member 259 estimate (multi-file gap fix).
- `src/Gannet.Shell/FileInfoDialog.xaml.cs` — D-024 clear-cycle restoration.
- `src/Gannet.Core.Tests/TorrentPreflightTests.cs` — boundary/member/drive-root tests.
- Docs: `TEST-RESULTS.md`, `DEFECT-REGISTER.md`, this file, `evidence/task-0.24-2026-11-14/EVIDENCE.md`.

## 6. Remaining limitations / newly discovered

- **Newly discovered (report-only, not fixed):** magnet probe is single-shot per infohash per profile when a protected descriptor for the same infohash already exists in `cache\metadata\` (aria2 won't overwrite; Gannet re-protects in place; artifact selection then always fails with "no identifiable .torrent artifact"). Needs its own reproduction/fix task.
- Live D-025 nested-member gap: fixed in code + unit-tested; live nested-member UI not driven (no seedable >259-member fixture under the 259-char seedability limit was built).
- Magnet probe reliability is timing/network dependent in this environment (first probe often needs one Refresh); it is not a defect introduced here — behavior observed across sessions.
- D-031 verification debt unchanged (AT campaign carries it; no reopening without a newly reproduced defect).

## 7. Dispositions

D-024: **VERIFIED** (live UI evidence captured).
D-025: **VERIFIED** (unit boundary + live preflight evidence captured).

Control returned to ChatGPT.
