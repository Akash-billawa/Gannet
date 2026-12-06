# TASK 0.24 — D-024 / D-025 End-to-End Verification and Closure (2026-11-14)

Executor: OpenCode — Scope: D-024 and D-025 only — Restrictions honored (no installer rebuild, no Git operations, no production-profile modifications, no unrelated defects). All live runs happened in disposable sentinel profiles under `%LOCALAPPDATA%\Temp\Gannet-TestRuns\<run-id>` with synthetic loopback fixtures.

## 1. D-024 — Blocked Magnet UI (VERIFIED, live UI captured)

### 1.1 Deterministic fixture

Synthetic single-file private fixture `gannet-d024-contxt.torrent` (infohash `e5e8402e541383c74dfcc7400e571b4538311e9b`, info name `CON.txt`, announce `http://127.0.0.1:18904/announce?passkey=SYNTHETIC-PASSKEY-D030-query-test`, piece length 65536), seeded via `publish_out\aria2c.exe` from `seeder-data\d024-contxt\CON.txt` (64 KiB zeros).

### 1.2 Live reproduction in a fresh disposable profile (`a4b62df2ab99b284a975807c917cdf52`)

Add URL → magnet `magnet:?xt=urn:btih:e5e8402e541383c74dfcc7400e571b4538311e9b&dn=CON.txt&tr=...18904...`. The metadata probe resolved (`magnet · 64.0 KB · aria2c`), the file list rendered `CON.txt`, and:

- Start Download = **disabled**, Add Later = **disabled**, Preview = disabled;
- MagnetSelectionSummary (red) = `The selected path component 'CON.txt' uses a reserved Windows name.`; tooltip = same string;
- Inline Hint = `Cannot start yet` + `The selected path component 'CON.txt' uses a reserved Windows name.` (ResolutionStateText/DetailText, ErrorTextBrush/Amber);
- Screenshot: `d024-blocked-magnet-reserved-name.png`.

The File name box showed `_CON.txt` (the derived/sanitized name), so the block engine is the **member-path** rule, not the filename rule — exactly the intended behavior (preflight evaluates selected torrent member paths).

### 1.3 Direct .torrent path remains correct (live)

Fresh profile `e3f2c2e39ecd2d57b2ca97645efbef17`; URL `http://127.0.0.1:18908/gannet-d024-contxt.torrent`. Row submitted → refused at preflight with state **Error** (5), diagnostic `The selected path component 'CON.txt' uses a reserved Windows name.` (persisted `downloads.json`), no `aria2` job, nothing created on disk (`downloads\Torrents` never created). Unchanged from the accepted AT-06/AT-07 behavior.

### 1.4 Selection-state caveat — investigated and corrected

The TASK 0.23 caveat ("inline explanation is not visible until the magnet probe resolves and selection is enabled") was reproduced and adjudicated: a diagnostic cannot exist before resolution, so not showing it pre-resolution is correct by definition. The real defect found during TASK 0.24 verification was different: once a preflight block was shown, it was **never cleared** when the block cleared — the dialog kept `Cannot start yet: <reason>` visible while Start was enabled. That violated the "Diagnostic remains visible while the user cannot proceed" requirement in reverse (a blocking-looking message while it can). Corrected within D-024 scope: `UpdateResolutionButtons()` now tracks `_magnetPreflightBlockShown`, and when the preflight clears it restores the truthful success surface (`Magnet link` / `1 file · … · largest selected`, the `Selected: …` summary, `TextSecondaryBrush` foreground, null tooltip). The clear path was verified live (see §1.5).

### 1.5 Clear-cycle verification (live, same build)

Same midname dialog, Save switched from the 97-char default (`downloads\Other` under the test profile) to `C:\Users\Akash\AppData\Local\Temp\d025-short` (44 chars) via clipboard paste: the block cleared, Start/Add Later re-enabled, inline panel restored to `Magnet link` / `1 file · 64.0 KB · largest selected`, summary restored to `Selected: mmm…bin`. Screenshot: `d025-cleared-success-surface.png`.

## 2. D-025 — Actual Long-Path Verification (VERIFIED, unit + live UI)

### 2.1 Runtime investigation (Phase 2.1)

- **Gannet.Shell.exe** (Release net8.0-windows): application manifest embedded (`asInvoker`, uiAccess=false); **no `longPathAware`** element. The app is NOT long-path aware.
- **aria2c.exe** (`publish_out` and the installed `%LOCALAPPDATA%\Programs\Gannet\app\aria2c.exe`): PE has **no resource directory** (`rsrc` rva/size = 0) → no manifest → NOT long-path aware.
- **Windows**: `HKLM\SYSTEM\CurrentControlSet\Control\FileSystem LongPathsEnabled = 0x1` — OS opt-in available but unused by both processes.
- Conclusion: the application (deliberately or by default) enforces the legacy 259-character boundary regardless of the OS setting; aria2 (also unaware) would fail on long paths anyway. **The original product requirement stands unchanged** — no manifest or OS change was made.
- Save-folder normalization: `Path.Combine(SaveDirBox, name)` (`\` separator). Torrent member paths use `/` in metadata, normalized to `\` in the estimate; single separator throughout, `TrimEnd` applied at the save-dir boundary.
- UTF-16 counting: `string.Length` (UTF-16 code units) — matches the Windows non-`\\?\` ceiling.

### 2.2 Exact path calculation (Phase 2.2) — validated and corrected

The existing expression `rootPath.Length + 1 + fileName` only considered `<save dir>\<payload root>`:

- single-file payload: final destination **is** exactly `<dir>\<root name>` — correct;
- direct `.torrent` single-file: also correct;
- **multi-file torrent**: the real deepest destination is `<dir>\<root folder>\<member path>` — the old expression **omitted `<root folder>` and the member path** → under-counted (would miss warnings for nested member paths).

Corrected in `src/Gannet.Core/Engine/TorrentPreflight.cs`: the estimate now takes the max of the root-level `<dir>\<root>` and each selected member `<dir>\<root folder>\<member>` (single-file member == root name is counted once; no double separator; `TrimEnd` on the save dir; `/` → `\` normalization). No arbitrary offsets. The boundary semantics (258/259 accepted, 260/261 rejected) are unchanged — same threshold, correct arithmetic.

Drive-root save folders (`C:\<name>`) verified via unit test (258 accepted, 260 rejected; `CreateDirectory` is a no-op on `C:\` so nothing is written).

### 2.3 Boundary tests (Phase 2.3) — VERIFIED with actual path strings

New tests in `src/Gannet.Core.Tests/TorrentPreflightTests.cs` (UTF-16 code units, `TempFolder` chains):

| Path length | Expected | Result |
|---|---|---|
| 258 | Accepted | **PASS** (`Null`) |
| 259 | Accepted | **PASS** (`Null`) |
| 260 | Rejected | **PASS** ("too long", count 260) |
| 261 | Rejected | **PASS** ("too long", count 261) |
| 258 (drive-root `C:\`) | Accepted | **PASS** |
| 260 (drive-root `C:\`) | Rejected | **PASS** |

Plus `RejectsTargetPathExceedingMaxPathViaTorrentMemberPath` (deepest member >259 while root-level is short; returns "too long") and the rewritten `RejectsTargetPathExceedingMaxPath` (save dir deep enough that `<dir>\<file>` exceeds 259).

### 2.4 Live preflight test (Phase 2.4) — VERIFIED with a controlled fixture

Synthetic single-file private fixture `gannet-d025-midname.torrent` (infohash `07caf88ab3ef9b67ea92d17845c603600a027a26`, info name = 196 `m` + `.bin` (200 chars), announce `http://127.0.0.1:18904/announce?passkey=SYNTHETIC-PASSKEY-D030-query-test`), seeded in `…\sd\mn\<200-char .bin>`.

Fresh disposable profile `a4b62df2ab99b284a975807c917cdf52`:

1. Magnet probe resolved (`magnet · 64.0 KB · aria2c`). Default save dir (`downloads\Other` under the profile, **97 chars**) → estimate `97 + 1 + 200 = 298` → dialog blocked: `Cannot start yet` + red `The target path is too long (298 characters). Use a shorter save folder or file name.`; Start/Add Later disabled. **The displayed count (298) is arithmetically exact** (verified by computing the probe of the same dir: 97+1+200). Screenshot: `d025-blocked-too-long-298.png`. File name box derived `mmmm…bin` (200 chars) — actual intended destination untracked by the block, so nothing was submitted; `downloads.json` unchanged (no row added; the blocked attempt in the previous typed-keystroke pass is also absent because preflight blocks submission).
2. Save switched to `C:\Users\Akash\AppData\Local\Temp\d025-short` (44 chars → 44+1+200 = 245) → block cleared; success surface restored; Start/Add Later enabled. Screenshot: `d025-cleared-success-surface.png`.

The selected file entry evaluated in `TorrentPreflight` is the payload root (single-file case); the deepest-path member arithmetic is additionally covered by the new unit test. A nested-member >259-char fixture whose parent folders are themselves creatable under 259 was not used live (the live member-branch is unit-tested; live UI evidence covers the single-file branch through the real dialog and real preflight call path).

### 2.5 Live blocked item cannot proceed

In the blocked state, Start and Add Later are disabled, so no row is created and no engine submission can happen from this dialog. (Verified: `downloads.json` of the disposable profile holds no rows after the blocked attempt.)

## 3. Regression (Phase 3)

- Full suite: **857/857** (850 previous + 7 new: 1 member-path fact, 4 boundary facts, 2 drive-root facts). Release build: **0/0**.
- D-024 direct `.torrent` regression: **PASS** (Error row + exact diagnostic, nothing created).
- D-024 magnet blocked-state regression (blocked + clear cycle): **PASS** (§1.2, §1.5).
- D-025 boundary tests: **PASS** (§2.3).
- D-025 live preflight regression: **PASS** (§2.4).
- D-026 recovery gate / D-031 piece-verification: no source changes; suite coverage intact (all 857 pass).
- D-001/D-029/D-030 canaries in `%LOCALAPPDATA%\Gannet` (recursive): **NONE**.

## 4. Production integrity (Phase 4)

- Executable/binary identity: **14/17 byte-identical** to both the task018 and task023 pinned baselines (native-messaging manifests, Firefox host JSON, `capture-guard.log`, `cli-errors.log`, `grabber\smoke-ftp-…json`, `journal\*.state.json` ×4, `sessions\aria2-session.txt`, `sessions\engine-639301879433826134-19296.pid`, `sessions\engine-orphan-log.txt`, `store-audit.log`, `extension-ids.json`).
- Runtime-data identity: the remaining **3/17** (`downloads.json`, `downloads.json.bak`, `settings.json`) are user/app-generated runtime state, byte-identical to the task023 pinning (mtimes 11:00/11:01 today by the actual app/user launch). They differ from the older task018 baseline **only** by those runtime writes; no test-fixture infohashes present; canaries NONE. **This engineering work never wrote the production profile.** The task023 pinned baseline is preserved (scope: whole 17-file tree as of 2026-11-14 ~11:30; integrity established: it matches the live tree today for all 17 files).

## 5. Newly discovered defect (evidence, not fixed — out of D-024/D-025 scope)

**Magnet probe is single-shot per infohash per profile when any protected descriptor exists for that infohash (cache-shadowing).** Gannet's aria2 probe writes `<infohash>.torrent` into `cache\metadata\`, but Gannet D-029 re-protects that file in place as an encrypted `gannet-descriptor-v1` blob immediately; aria2 never overwrites an existing metadata file, so on any later magnet resolve of the same infohash (or any direct-`.torrent` add earlier re-protecting the artifact) the probe reaches `status=complete` yet produces **no identifiable artifact**, and the dialog shows `Magnet metadata probe completed but produced no identifiable .torrent artifact (refusing to guess between cached torrents).` — "magnet · metadata unavailable · retry", permanently. Reproduced live: one probe succeeded (file list rendered); the same magnet in the same profile later (or a previously-imported `.torrent`'s infohash) always fails artifact selection. Not opened or fixed (not D-024/D-025; needs its own reproduction + fix task).

## 6. Files changed in TASK 0.24

- `src/Gannet.Core/Engine/TorrentPreflight.cs` — member-path-aware 259 estimate (not a new rule; no threshold change; no weakening).
- `src/Gannet.Shell/FileInfoDialog.xaml.cs` — `_magnetPreflightBlockShown` state; clear path restores success surface (D-024 state-transition correction).
- `src/Gannet.Core.Tests/TorrentPreflightTests.cs` — boundary + member-path + drive-root tests.
- Docs: this evidence, `HANDOFF-task-0.24.md`, `DEFECT-REGISTER.md`, `TEST-RESULTS.md`.
