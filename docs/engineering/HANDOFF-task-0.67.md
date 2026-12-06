# HANDOFF - TASK 0.67: Deep Spec Fidelity (Seeder Companion Prompt + Fractional seed-time)

Date: 2026-11-17 - Executor: OpenCode - Status: COMPLETE. Build 0/0, suite 1191/1191, live TEST A/B/C PASS, release remains GO. Orphans 21064/23384/28728 untouched; no Git operations; no production writes.

## Audited clauses
- **Clause A (Presets bullet 6):** "a switch never restarts the engine"; if Seeder works better with an Engine-restart setting, ask about it separately.
- **Clause B (Seeding bullet 1):** `seed-time` accepts fractional minutes (0.5 = 30 s); whole numbers keep legacy spelling so AT-01 golden maps stay byte-identical.

## Implemented / aligned
- `TorrentSettings.SeedingDoesNotUseQueueSlot`: `[JsonIgnore]` alias of `SeedDetachFromQueue` (spec name, zero JSON-shape change).
- `TorrentPresetService.PresetCompanionRecommendation` + `GetCompanionRecommendation(preset, settings)`: pure, exact spec strings, never mutates.
- `SettingsDialog.xaml`: spec AutomationIds and exact text/buttons (`TorrentPresetCompanionPromptBar`, `...PromptText`, `...EnableButton`="Turn on", `...DismissButton`="Keep off"); visibility driven by the pure helper. Existing accept/dismiss behavior preserved (Turn on checks the box and lights F1; Keep off only hides).
- `TorrentOptionBuilder.FormatSeedTimeMinutes(double)`: whole -> legacy invariant integer, fractional -> "0.###", NaN/Infinity/negative -> 0; all four seed-time assignments routed through it. Clause B's underlying double parsing was already present in all three dialogs and was verified, not rewritten.
- 14 new unit pins in `TorrentPresetCompanionAndFractionalSeedTimeTests.cs` (companion logic, no silent mutation, ApplyPreset cleanliness, JSON alias ignore, fractional / whole / clamped seed-time, override round-trip).

## Live evidence (disposable --test-mode)
- TEST A: prompt visible + F1 hidden on Seeder; Keep off hides prompt with F1 hidden; Turn on checks the queue-slot switch and immediately lights F1 (with a running engine baseline). 3 screenshots.
- TEST B: UI saved 0.5 minutes; new loopback job reported live `seed-time=0.5`, `seed-ratio=0.0`; pre-existing job unchanged (0 / 1.0). RPC transcript + JSON + settings capture.
- TEST C: app + fixtures stopped, manual disposable profile and staging dir removed, production 13 rows intact, orphans ALIVE. 48 suite-generated profiles under `%TEMP%\Gannet-TestRuns\` left untouched (not the manual profile).

## Notes
- aria2 JSON-RPC with --rpc-secret needs `params:["token:<secret>", ...]`; bare secret is 400 Unauthorized by design.
- First TEST A attempt lacked a running engine (null ActiveEngineSettingsSnapshot => F1 cannot light by design) - a loopback torrent job was added first to establish the baseline, then the test passed. Documented honestly in EVIDENCE.md.
- Evidence: `docs/engineering/evidence/task-0.67-2026-11-16/`.
- Docs updated: TEST-RESULTS.md, RELEASE-CHECKLIST.md, REQUIREMENTS-TRACEABILITY.md, HANDOFF-task-0.67.md.
