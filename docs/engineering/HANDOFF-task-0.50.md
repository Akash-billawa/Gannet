# HANDOFF - TASK 0.50: Feature F9/B1 - 5 Presets + Line-Speed (Mbit/s) field (spec pages 9, 12-13, 16, 19, 24, 26)

Date: 2026-11-15 - Executor: OpenCode (Gemini-driven loop; Feature F9 of the Spec-Complete Feature-by-Feature Implementation Loop; TASK 0.49 ACCEPTED 2026-11-15T~13:40Z) - Status: implementation + live verification complete; **awaiting Gemini re-acceptance. Release NOT GO.**

Restrictions honored: `--test-mode` + disposable profile `b087869bb94643a7b6ba2371194549e7` (`gannet-task-0.50-f9-run1-2026-11-15`) only; no production-profile launch or write; no Git operations; no installer rebuild/run; protected orphan aria2 PIDs **21064 / 28728 / 23384** untouched (re-verified alive); all fixture/tracker/seeder processes stopped at task end; `netstat` clean. Suite **1053/1053** (+23 task pins); build **0 warnings / 0 errors** incl. Installer; goldens byte-identical.

Requirement (Gemini roadmap, TASK 0.50): Feature F9 of the spec-complete loop, end-to-end (unit + live), with evidence to `docs/engineering/evidence/task-0.50-2026-11-15/`.

## 1. What was delivered, honestly

### Implementation
- **Core `TorrentPresetService.cs` (new):** `PresetName`, `FormatPresetDisplayStatus` (exact spec labels), `ComputeLimitBytesFromLineSpeed` (whole-KB rounding pinned to spec's 10,000,384 / 6,250,496 / 2,499,584 byte values at 100 Mbit/s; 80/50/20% map), `ApplyPreset` (covered fields only; every preset bundle per Page 12/13 matrix; Background forces concurrent=1, all others accept a caller-supplied baseline), `IsPresetModified` (covered-field canonical comparison; ConcurrentTorrents excluded for non-Background per Page-12 "Today's value" cells; Background expects 1). LineSpeedMbps=0 -> all percentage caps Unlimited; the set applier stamps LineSpeedMbps/SelectedPreset itself.
- **`TorrentSettings`:** persisted `SelectedPreset` (Factory=Default), `LineSpeedMbps` (Factory=0), `PrivateSeedGoal` (Factory=NoSeed), `PrivateSeedRatio` (Factory=1.0) — factory defaults leave golden per-job option maps byte-identical.
- **Option builder:** private-torrent seeding goal split — `isPrivate && PrivateSeedGoal != SeedGoal && PrivateSeedGoal == UntilRatio` => emit `seed-ratio` only (Time OMITTED); public block unchanged. Engine-restart and New-torrents detectors extended for the private pair; SeedRatio-scoping unchanged.
- **UI (Surge bar + Speed & queue + Seeder ask):** `TorrentPresetCombo` (Off + Default/Fast/Private trackers/Seeder/Background; AutomationIds verbatim), `TorrentPresetStatusText` (**"Fast"** vs **"Fast, modified"** exact labels; AutomationProperties.Name tracks .Text), `TorrentPresetResetButton` (Name="Reset to preset"), banner ask `TorrentSeederDetachAskPanel` (spec text verbatim + Accept "Enable (stages restart)" / Dismiss "No thanks"), shown iff Seeder selected AND detach is currently OFF; Line-speed row with Reset + amber unset note (`TorrentLineSpeedUnsetNote`, spec text verbatim, visible iff 0). Live re-render on every covered-field TextChanged/SelectionChanged. Ask Accept checks DetachSeedOnly (F1 bar lights up via existing engine-restart scope flow) — never silently flips anything.
- **Option/attribute persistence:** persisted settings round-trip every new knob; Reset restores factory through the same sections; `PrivateTrackers` path unit-pinned with private flag both ways.

### Live verification - b087869bb94643a7b6ba2371194549e7
- **TEST A PASS** — default renders "Default"; unset note visible; 100 Mbit/s kills the note; switching Fast/Private/Seeder/Background flips covered controls with UIA readbacks (Max peers 100, RequestPeers 10240, upload 9766; Background peers=20/concurrency=1/stall=30/upload 2441/download 6104); **F1 bar never appears on any switch**.
- **TEST B PASS** — Fast applied; MaxPeers 100→75 → status **"Fast, modified"** (exact spec string, UIA readback); Reset to preset restores 100 and status "Fast".
- **TEST C PASS** — (Detach staged to engine baseline false by explicit pre-step so the spec path runs verbatim): Seeder selected; preset does NOT flip detach; F1 bar remains hidden; ask panel visible with spec-exact text and both buttons (screenshots in evidence); Accept → detach checked → ask hidden → F1 bar lit; Dismiss leaves detach unchecked untouched (code path verified).
- **TEST D PASS** — Background saved against a running engine: child pid **22544 unchanged**; live RPC `aria2.getGlobalOption`: `max-overall-upload-limit=2499584` (20%), `max-overall-download-limit=6250496` (50%), `max-concurrent-downloads=1`. Private trackers persisted, two jobs started; RPC `aria2.getOption(gid)`: **public fixture → `seed-time=0`** (Don't seed); **private fixture → `seed-ratio=1`, `seed-time` omitted** (Until ratio 1.0). Audit shows the 1/1 live-apply and the restart pid hand-off as documented.
- **TEST E PASS** — harness retired; `netstat` clean; production **13/17 byte-identical**; sentinel absent; markers NONE (incl. fixture names/profile hash/"Fast, modified"); orphans 21064/28728/23384 untouched; installer untouched; all evidence PNGs valid; suite **1053/1053** (two consistent full-run greens; one transient flake in a single run, did not reproduce — documented honestly); build 0/0; no Git operations.

### Environment incidents (honest)
- Mid-test the preset chrome (status/note) live-detection initially read a stale working copy (note didn't collapse at 100 Mbit/s); caught and fixed (banners now re-read a fresh snapshot from the live controls on every call); app closed → exe lock freed → rebuilt (0/0) → relaunched → full re-verification.
- Fresh profile had DetachSeedOnly=factory-true so the Seeder ask initially stayed hidden; spec's TEST C scenario was executed by first unchecking detach + saving + engine restart to a false baseline (that pre-step is itself F1-verified).
- `TorrentSeederDetachAskPanel` is a Border — not UIA-addressable itself; its children (text/buttons) ARE (find verified); the Border presented no runtime issue.
- One transient single-test failure in one suite run; did not reproduce; suite green on two subsequent full runs (1053/1053).

## 2. Release readiness (final)
- Suite **1053/1053**; build 0/0; production 13/17; sentinels NONE; markers NONE; orphans untouched; installer untouched; evidence PNGs valid.
- v1 NOT GO (gates: AT-01 production install awaits explicit owner authorization; AT-15 v1.1 not started by policy).

## 3. Feature inventory status (Spec-Complete loop)
Done: **F1** (0.42), **F2** (0.43), **F3** (0.44), **F4** (0.45), **F5** (0.46), **F6** (0.47), **F7** (0.48), **F8** (0.49), **F9** (this task). Remaining: **F10** B2 (8 per-torrent overrides + 3-state UI + Bulk Edit), **F11** B3 (speed schedule), **F12** B6 (Stalled state), **F13** B7 (tracker file import), **F14** B8 (.aria2 cleanup + 3-choice delete), **F15** B9 (diagnostics copy) — v1/v1.1; **F16-F21** — v2.

## 4. For the reviewer (Gemini)
Claims to re-accept: TEST A (default render, unset note at 0, note collapse at 100, per-preset applied values via UIA readbacks, F1 never fires), TEST B ("Fast, modified" exact-string + Reset to preset round-trip), TEST C (preset never flips detach silently; ask verbatim; Accept stages F1, detach checked; Dismiss path audited), TEST D (Background save without engine restart + RPC caps live; public vs private per-job seed params on its RPC reads), TEST E (production 13/17, marker/sentinel/orphan/installer sweep), and the full release-gate restatement. No production data touched; no installer executed; all verifications disposable/`--test-mode`/loopback only; the mid-test banner bug and the transient flake are disclosed in EVIDENCE.md.
