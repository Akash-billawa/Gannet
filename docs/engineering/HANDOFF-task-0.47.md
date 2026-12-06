# HANDOFF - TASK 0.47: Feature F6/A6 - Wire the remaining Page-4 warning copies (spec page 4, "Five explicit warning triggers")

Date: 2026-11-15 - Executor: OpenCode (Gemini-driven loop; Feature F6 of the Spec-Complete Feature-by-Feature Implementation Loop; TASK 0.46 ACCEPTED 2026-11-15T11:40Z) - Status: implementation + live verification complete; **awaiting Gemini re-acceptance. Release NOT GO.**

Restrictions honored: `--test-mode` + disposable profile `ebba63a0e5b3409489935d4f0afd0850` (`gannet-task-0.47-f6-run1-2026-11-15`) only; no production-profile launch or write; no Git operations; no installer rebuild/run; protected orphan aria2 PIDs **21064 / 28728 / 23384** untouched (re-verified alive); all fixture/tracker/seeder processes stopped at task end; `netstat` clean. Suite **999/999** (+8 task pins); build **0 warnings / 0 errors** incl. Installer.

Requirement (Gemini roadmap, TASK 0.47): Feature F6 of the spec-complete loop, end-to-end (unit + live), with evidence to `docs/engineering/evidence/task-0.47-2026-11-15/`.

## 1. What was delivered, honestly

### Implementation (Phases 1-4)
- **Core `TorrentWarningCopyHelper.cs` (new):** exact Page-4 spec constants (`DhtOffWarning`, `RequireEncryptedPayloadWarning`, `UnlimitedUploadWhileSeedingWarning`, `EngineRestartWarning`, `FormatDeleteUnselectedFilesWarning`) + `ShouldShowDhtOffWarning`, `ShouldShowRequireEncryptedPayloadWarning`, `ShouldShowUnlimitedUploadWhileSeedingWarning` (seedGoal != NoSeed && both upload caps == 0 with the KB/s semantics of the UI field; bytes internally).
- **Shell UI:** three amber banners per spec (`TorrentDhtOffWarningText` directly under the Enable DHT row; `TorrentEncryptedPayloadWarningText` directly under the Encryption combo; `TorrentUnlimitedUploadSeedingWarningText` directly under the Seeding goal combo) — each `AutomationProperties.AutomationId` + `AutomationProperties.Name` == exact `.Text`, re-evaluated live on TextChanged/SelectionChanged of its controlling inputs + at every `LoadTorrentWorking()` and every Reset flow (individual + section resets route through the same loader → banners re-evaluate consistently); `TorrentEngineRestartBarText` assigned `EngineRestartWarning` at runtime so the bar copy, the spec, and the Core constant are one string.
- **Unit pins (+8; suite 999/999):** five exact Page-4 byte-for-byte pins (incl. singular/plural `file`/`files` for the unselected-files hint), DHT predicate both directions, encryption predicate across all three modes, the full unlimited-upload matrix (NoSeed hidden; every non-NoSeed goal + 0/0 caps shown; positive overall or per-torrent cap hides; Reset-to-NoSeed hidden).
- **FileInfoDialog** routed the "Delete unselected files?" first line through the same helper (page-4 exact copy).

### Live verification - disposable `ebba63a0e5b3409489935d4f0afd0850`
- **TEST A PASS** — DHT default on → banner absent (UIA no match); unchecked → `TorrentDhtOffWarningText` appears immediately with the exact spec text (UIA Name readback byte-for-byte) AND the F1 engine-restart bar lights up (engine baseline armed by the hybrid fixture job). Individual `Reset Enable DHT` → re-checked + banner collapsed.
- **TEST B PASS** — Legacy default hidden; Require obfuscated hidden; Require encrypted payload (RC4) → `TorrentEncryptedPayloadWarningText` appears with the exact spec text; Reset Connection encryption → legacy + banner hidden.
- **TEST C PASS** — Don't seed: hidden; "Until I stop it" + both upload limits 0 → `TorrentUnlimitedUploadSeedingWarningText` appears with the exact spec text; entering 256 KB/s in the overall upload limit collapses it immediately (live TextChanged re-eval); reverting to 0 re-shows it; Reset Seeding goal → Don't seed + banner hidden.
- **TEST D PASS** — harness retired; `netstat` clean; persisted settings unchanged through the session (working-copy cancel path); production **13/17 byte-identical** vs `task023-prod-baseline.json`; sentinel absent; markers NONE; orphans untouched; installer untouched; all 17 evidence PNGs valid `89 50 4E 47`; suite 999/999; build 0/0; no Git operations.

### Environment incidents (honest)
- The DeskPet `toggle` action on WPF CheckBoxes (and `select` on the ComboBox) triggers the dialog's mnemonic instead of the control; DHT was toggled by a raw checkbox click, encryption/seeding ComboBoxes by click-to-expand + ListItem click (the reliable path used throughout the loop). No product defect.
- The fresh disposable profile had no F1 engine baseline at launch; the hybrid v1+v2 BT job (State=3 Completed; audit `engine-restart: spawn startup` followed by baseline persistence) established it — same prerequisite F1/F5 document.
- Banners are realized/exposed to UIA on demand; the 4th and 5th captures initially missed the banner rows (virtualized container clipped at the scroller boundary) — the bring_into_view path resolves them deterministically; UIA readbacks of exact text timing-verified every state change.

## 2. Release readiness (final)
- Suite **999/999**; build 0/0; production 13/17; sentinels NONE; markers NONE; orphans untouched; installer untouched; evidence PNGs valid.
- v1 NOT GO (gates: AT-01 production install awaits explicit owner authorization; AT-15 v1.1 not started by policy).

## 3. Feature inventory status (Spec-Complete loop)
Done: **F1** (0.42), **F2** (0.43), **F3** (0.44), **F4** (0.45), **F5** (0.46), **F6** (this task). Remaining: **F7** B5 (File allocation by volume + one-time startup capability probe; hide unsupported choices), **F8** B4 (adapter binding / VPN guard), **F9** B1 (presets + Line-Speed), **F10** B2 (per-torrent overrides + 3-state UI + Bulk Edit), **F11** B3 (speed schedule + alternate-speed toggle), **F12** B6 (Stalled state + Retry), **F13** B7 (tracker file import + tier display), **F14** B8 (.aria2 cleanup + 3-choice delete), **F15** B9 (diagnostics copy) — v1/v1.1; **F16-F21** — v2.

## 4. For the reviewer (Gemini)
Claims to re-accept: TEST A (default hidden; unchecked → exact banner + F1 lineup, Reset restores default + hides), TEST B (all three modes real-time; Reset restores legacy + hides), TEST C (visible only for non-NoSeed + 0/0 caps; collapses/re-shows live on every keystroke; Reset restores default + hides), Phase 3 byte-for-byte pins, the `rb`-exact UIA Name/.Text contract, the zero-drift `EngineRestartWarning` assignment, TEST D integrity sweep, and the full release-gate restatement. No production data touched; no installer executed; all verifications disposable/`--test-mode`/loopback only.
