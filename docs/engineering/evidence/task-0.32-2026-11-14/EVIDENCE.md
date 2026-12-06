# TASK 0.32 — AT-01 Individual and Section Reset (2026-11-14)

Date: 2026-11-14 - Executor: OpenCode - Status: complete; control returned to ChatGPT.

Restrictions honored: no unrelated source changes (only in-scope `TorrentSettingsResets.cs`, `SettingsDialog.xaml[.cs]`, `TorrentSettingsResetsTests.cs`, docs), no changes to completed defect fixes, no production-profile modifications, no installer rebuild, no Git operations, production untouched (**17/17 byte-identical**; canaries **NONE**; fixture infohashes **NONE**; orphan aria2 pids 21064/28728/23384 untouched). All audit instances launched with `--test-mode --test-profile`; argument vector verified at every launch. Working tree preserved except the in-scope edits above.

Disposable profile: `ce5fe9921fff21a2bb5af6c6bfede90c` (harness `gannet-task-0.32-at01-reset`, Gannet.Shell pids 9080 -> 31788 -> 35620 across rebuild-open cycles). Loopback fixtures only (tracker 127.0.0.1:18999; no fixtures added or needed for this task). Production canaries scanned = NONE.

Requirement: spec (Gannet Torrents Upgraded Spec Complete), page 4, rule 10 - "Reversible. Every setting and every section has a reset, and 'Restore defaults' reproduces today's aria2 arguments byte for byte (golden test)."

## Implemented

- **Core** `src/Gannet.Core/Engine/TorrentSettingsResets.cs`: `FactoryDefaults` (singleton off the `TorrentSettings` property initializers - never invented), `SectionKeys` for the six sections (`payload` 8 keys, `network` 17, `encryption` 1, `speed` 6, `seeding` 5, `advanced` 12 incl. engine-internal hidden keys `MetadataHintTimeoutSeconds` 45, `MetadataCancelTimeoutSeconds` 300, `TorrentFileFolder`, `MetadataCacheFolder`), `TryResetSetting`/`TryResetSection`/`ResetAll`, `Sections` display list, `SectionKeys` view. Every catalog key is section-mapped (asserted).
- **Shell** `SettingsDialog.xaml`/`.cs`: 44 individual Reset buttons (one per visible torrent setting control, compact `DialogGhostButtonStyle`, ToolTip "Reset this setting", accessible names `Reset <Setting>`) and 6 section Reset header buttons (ToolTip "Reset every setting in this section", names `Reset <Section> section`), all invokable via UIA/keyboard. Handlers reset only the in-memory working copy; Save persists, Cancel discards; "Restore torrent defaults" semantics preserved.
- **UI layout fixes**: 13 paired rows given `*|Auto` column definitions and 22 inner pairs the same treatment (Reset buttons now render adjacent to their controls - TCP/UDP pairs confirmed by UIA bounds after rebuild).

**D-035 (found live, fixed pre-report):** the first implementation reset the stale `_torrentsWorking` copy and `LoadTorrentWorking()` pushed factory values back into EVERY control - any unsaved edit on the page was destroyed by one Reset click (observed: Seed ratio 2.5 -> 1 on "Reset Seeding goal"). Fix: handlers now `ReadTorrentWorking()` FIRST (safe parsing), apply only the targeted property/section, push back to controls. Compliant with the spec rule (reset only the selected setting) and with Cancel-discard/Save-persist semantics.

## Verification results (live, disposable profile above)

| # | Requirement | Result | Evidence |
|---|---|---|---|
| A | Individual Reset | **PASS** | Seeding goal (UntilRatio) -> "Don't seed"; Seed ratio 2.5 / Seed time 15 / Concurrent torrents 7 / Tracker connect timeout 12 **all preserved** (UIA readback; `task032-testA-evidence.png` shows Don't seed + 2.5/15 + adjacent Reset buttons). |
| B | Section Reset | **PASS** | "Reset Seeding section" -> Seed ratio 2.5 -> 1, Seed time 15 -> 0; Speed section (7) and Network section (12) preserved (UIA readback). |
| C | Multiple sections | **PASS** | Speed section: Concurrent torrents 9 -> 0 via "Reset Speed and queue section"; Network (12) and Seeding sections preserved. (Isolation also covered for all six sections by unit theory `SectionReset_RevertsOnlyThatSection_AcrossAllSections`.) |
| D | Cancel | **PASS** | Dialog Cancel: settings.json MD5 byte-identical to baseline (`DD741A19A6BAC6E35036E6AF3F9CEF49`). (An accidental Escape also closed it with zero persistence.) |
| E | Save | **PASS** | Concurrent=7 + SeedGoal=UntilRatio + Tracker=12 typed (keyboard); selected Tracker individual-reset applied at the same sitting (60 persisted); Save; relaunched; JSON persisted (ConcurrentTorrents=7, SeedGoal=1, TrackerConnectTimeoutSeconds=60); reopened dialog shows 7. |
| E-2 | Reopen/roundtrip | **PASS** | Relaunched instance read persisted values in UI and JSON (idempotent rewrite). |
| F | Whole-page Restore | **PASS** | "Restore torrent defaults" -> Save; settings.json factory (SeedGoal=0, SeedRatio=1, ConcurrentTorrents=0, tracker timeouts 60/60); UI shows Don't seed / 1 / 0 (`task032-seeding-restored.png`). Note: settings.json MD5 differs from baseline (file rewritten); Torrents object is factory. |
| G | Golden option map | **PASS** | New unit test `WholePageRestore_ProducesGoldenOptionMap` byte-compares restored option output vs today's captured baseline (`auto-save-interval=60 ... seed-time=0`); green. Existing `TorrentGoldenOptionMapTests` also pass. |
| H | UI accessibility | **PASS** | All 50 Reset controls discovered via UIA (`Invoke`; names `Reset <Setting>` / `Reset <Section> section`); keyboard driving used throughout (Tier-3 UIA Value set on these text boxes silently no-ops in this environment - used keystrokes instead, verified by UIA readback); no TabIndex overrides. |

Unit tests: 17/17 `TorrentSettingsResetsTests` (individual/section/isolation/unknown-key/cancel-semantics/hidden-internals/whole-page/golden-map). Full suite: **880/880** (863 prior + 17). Release build: **0 errors / 0 warnings**.

## Incidents

1. **D-035** (see above) - fixed pre-report; suite green.
2. Settings dialog accidentally closed via my Escape keystroke mid-audit (lost no state; persisted file unchanged - Cancel semantics re-confirmed involuntarily).
3. Ephemeral empty-titled WPF Popup windows appear on combo interactions (tooltip/focus artifacts); no state impact; noted only.
4. Elements arranged above the Torrents pane clip (or above the window) are UIA-enumerable but not clickable (clicks hit window chrome). All keyboard/typing evidence was captured at an in-viewport scroll offset ("Reset Tracker connect timeout" at 46% scroll as an example).
5. Two rebuilds failed copying the exe (pid-locked by the test instance); app closed first, rebuilt fine.
6. Whole-file `settings.json` after restore+save differs in MD5 from baseline only because the serializer rewrote it; semantic content is factory (verified). No unsupported byte-identity claim made anywhere.

## Release impact

- **AT-01**: install leg still NOT TESTED - remains **PARTIAL** (individual + section Reset parity with approved spec is met and live-verified; install leg open).
- **AT-06**: unchanged - FAIL/candidate pending ChatGPT re-accept after TASK 0.31.
- **D-011** (Add trackers): **still open** - missing capability, unrelated to this task.
- **D-031**: lifecycle debt open. **AT-07/AT-10/AT-12/AT-13/AT-14**: unverified. **AT-11**: BLOCKED.
- **Release stays NOT GO.**

Evidence PNGs: `task032-torrents-top.png`, `task032-testA-evidence.png` (TEST A PASS state), `task032-seeding-restored.png` (post-Restore PASS state), `task032-tcpudp.png` (TCP/UDP Reset in-place after the layout fix), `task032-tracker-box.png` (clip-above-viewport case), `task032-seeding.png` (Restore-defaults area).
