# HANDOFF - TASK 0.48: Feature F7/B5 - File allocation by volume + ONE-TIME bundled aria2c.exe startup capability probe

Date: 2026-11-15 - Executor: OpenCode (Gemini-driven loop; Feature F7 of the Spec-Complete Feature-by-Feature Implementation Loop; TASK 0.47 ACCEPTED 2026-11-15T12:09Z) - Status: implementation + live verification complete; **awaiting Gemini re-acceptance. Release NOT GO.**

Restrictions honored: `--test-mode` + disposable profile `aa11bf6838c24dc2ad29b11fec7d278d` (`gannet-task-0.48-f7-run1-2026-11-15`) only; no production-profile launch or write (the live app used the same binary family the app itself resolves for BT jobs — read/execute only); no Git operations; no installer rebuild/run; protected orphan aria2 PIDs **21064 / 28728 / 23384** untouched (re-verified alive); all fixture/tracker/seeder processes stopped at task end; `netstat` clean. Suite **1021/1021** (+22 task pins); build **0 warnings / 0 errors** incl. Installer.

Requirement (Gemini roadmap, TASK 0.48): Feature F7 of the spec-complete loop, end-to-end (unit + live), with evidence to `docs/engineering/evidence/task-0.48-2026-11-15/`.

## 1. What was delivered, honestly

### Implementation (Phases 1-4)
- **Core `Aria2CapabilityProbe.cs` (new):** `Aria2EngineCapabilities` record + DTO; `ProbeOrLoadCached(path, profileRoot)` — quarter-time cached one-time probe of the bundled aria2c.exe:
  - sha256(file bytes)+length identity (parent directory is profile-scoped);
  - `--help=file-allocation` → token extractor (word-boundary, case-insensitive; parenthetical annotations and the blank-line boundary excluded);
  - `--version` → `aria2 version X.Y.Z` + `Enabled Features:` CSV parser;
  - cache persists as `<profileRoot>\engine-capabilities.json`; mismatches re-probe; **any failure degrades to `["none","prealloc"]`, version "unknown", zero features — never throws; aria2 never gets an unsupported option.**
- **Core enum:** `TorrentFileAllocationMode.AutoByVolume = 3` (appended; None=0/Prealloc=1/Falloc=2 untouched; golden maps byte-identical).
- **Option builder:** `Build(settings, isPrivate, inspector = null, targetDirectory = null, capabilities = null)` — `AutoByVolume`/`AutoFileAllocationByVolume` ⇒ `"falloc"` **iff** the target directory volume is NTFS (IFilesystemInspector seam, case-insensitive) **and** the probe reported `falloc` support; otherwise `"none"`. Explicit falloc/trunc degrade to `"none"` when the probe reports them unsupported (safe-degradeclamp; aria2 never rejects the job).
- **Shell wiring:** `MainWindow.OnLoaded` runs the probe BEFORE any engine can spawn (audit line `engine-capabilities: version=... accepted=... source=probed|cached|fallback`); `Aria2EngineCapabilityCache` static slot hands the record to `DownloadManager` (target path via `Path.GetDirectoryName(row.TargetPath)`) and to `SettingsDialog` — choices the probe cannot confirm are hidden (auto/none remain).
- **Unit pins (+22; suite 1021/1021; goldens byte-identical).**

### Live verification - disposable `aa11bf6838c24dc2ad29b11fec7d278d`
- **TEST A PASS** — fresh profile launch: audit `engine-capabilities: version=1.37.0 enabledFeatures=Async DNS/BitTorrent/.../SFTP accepted=none,prealloc,trunc,falloc source=probed`; `engine-capabilities.json` written (608 B, sha256 `be2099c2...`, version 1.37.0, accepted `none,prealloc,trunc,falloc`).
- **TEST B PASS** — app closed + relaunched: **`source=cached`**; `engine-capabilities.json` mtime **unchanged**; no re-probe spawned.
- **TEST C PASS** — factory defaults + NTFS C:: one hybrid v1+v2 BT payload job submitted; RPC `aria2.getOption(<gid>)` returns **`file-allocation = falloc`** (the exact live NTFS/gate test); the settings UI shows `Auto by volume` selected by default; the popup lists all four choices with none hidden (bundled binary confirms all four); accidental working-copy "Preallocate" selection discarded with Cancel; persisted defaults intact (`FileAllocation=0`, `AutoByVolume=True`).
- **TEST D PASS** — harness retired; `netstat` clean; protected orphans at task end; production **13/17 byte-identical**; sentinel absent; markers NONE; installer untouched; all evidence PNGs carry valid `89 50 4E 47`; suite 1021/1021; build 0/0; no Git operations.

### Environment incidents (honest)
- The app resolves its bundled binary as `%LOCALAPPDATA%\Programs\Gannet\app\aria2c.exe` when the Shell bin has none (the common case) — read/execute only; never wrote to any production path; no production profile touched.
- One accidental File-allocation popup click ("Preallocate") during inspection was discarded with Cancel (persisted defaults documented pre/post in EVIDENCE.md).
- Accidentally deleted the first capture PNG of the File-allocation region; re-captured (`gannet-0.48-testC-settings.png`, `gannet-0.48-testC-filealloc2.png`); both are valid evidence files and all PNGs carry the magic header.
- The live profile's single FAT32-free host cannot exercise the FAT32/exFAT legs of the volume matrix; the file-allocation matrix is unit-pinned (fake inspector) on every row. The explicit-falloc-versus-probe degrade is unit-pinned only — live-forcing it requires a synthetic binary and was not done (documented boundary).

## 2. Release readiness (final)
- Suite **1021/1021**; build 0/0; production 13/17; sentinels NONE; markers NONE; orphans untouched; installer untouched; evidence PNGs valid.
- v1 NOT GO (gates: AT-01 production install awaits explicit owner authorization; AT-15 v1.1 not started by policy).

## 3. Feature inventory status (Spec-Complete loop)
Done: **F1** (0.42), **F2** (0.43), **F3** (0.44), **F4** (0.45), **F5** (0.46), **F6** (0.47), **F7** (this task). Remaining: **F8** B4 (adapter VPN guard), **F9** B1 (presets + Line-Speed), **F10** B2 (per-torrent overrides), **F11** B3 (speed schedule), **F12** B6 (Stalled state), **F13** B7 (tracker file import), **F14** B8 (.aria2 cleanup + 3-choice delete), **F15** B9 (diagnostics copy) — v1/v1.1; **F16-F21** — v2.

## 4. For the reviewer (Gemini)
Claims to re-accept: TEST A (source=probed + the recorded file), TEST B (source=cached + mtime unchanged), TEST C (RPC `file-allocation=falloc` on the BT job + UI default Auto by volume + untouched persisted defaults + full visible four-item popup), TEST D (production 13/17 + sentinel/markers/orphans/installer/PNGs + the accidental selection documented + cancel-preserved defaults), the unit-pinned matrix covering every non-NTFS path (fake inspector) and the honest boundary that the explicit-falloc-degrade is unit-pinned rather than live-forced, and the full release-gate restatement. No production data touched; no installer executed; all verifications disposable/`--test-mode`/loopback only.
