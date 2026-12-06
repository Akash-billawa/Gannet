# TASK 0.95 — REAL-ENGINE trigger / harness disclosure (F17 Adaptive Responsive Toolbar)

No self-acceptance. These are measured evidence artifacts only; owner/reviewer acceptance is pending.

## Outcome

| DP | Verdict | Source scenario(s) |
|---|---|---|
| DP-07 (load-bearing, GOV-83-03/G14) | **PASS** | `scenario-full-width` + `scenario-icon-only` + `scenario-mid-tier` + `scenario-ui-observation` |
| DP-08 | **PASS** | `scenario-icon-only` + `scenario-full-width` + `scenario-mid-tier` |
| DP-09 | **PASS** | `scenario-ui-observation` (DeskPet foreground UIA) |
| DP-10 | **PASS** | `scenario-full-width` + `scenario-icon-only` + `scenario-mid-tier` |
| DP-11 | **PASS** | `scenario-full-width` + `scenario-mid-tier` + `scenario-icon-only` + `scenario-ui-observation` (real DeskPet resize) |
| DP-12 | **PASS** | all three engine scenarios + source timer scan + existing S1 artifact |
| **Overall** | **PASS** | 6 PASS / 0 NOT PROVEN / 0 QUALIFIED; 6 REAL-ENGINE rows, all composition `shipped` |

Machine-readable package: `docs/evidence/TASK-0.95/integration/Q95-engine-proofs.json` (schema
`TASK-0.95/REAL-ENGINE/v1`). Per-DP notes: `docs/evidence/TASK-0.95/deskpet/DP-95-07/observed.md`
… `DP-95-12/observed.md`, generated verbatim from the measured JSON. Raw witnesses:
`docs/evidence/TASK-0.95/deskpet/raw/scenario-*.json` (4 files).

## Production files touched by this evidence package

The **shipped test-mode hook was genuinely insufficient** for two load-bearing facts:

1. `RaiseRealSizeChanged()` constructed `SizeChangedEventArgs` through the internal ctor without
   assigning `RoutedEvent`; `RaiseEvent` therefore threw
   `InvalidOperationException: Every RoutedEventArgs must have a non-null RoutedEvent associated with it.`
   The first dry run recorded `SIZE_EVENT_FIRED=false`, `SIZE_COUNT_DELTA_FROM_EVENT=0`. No real
   WPF SizeChanged could be dispatched at all — DP-07/DP-11 were unprovable.
2. The shipped report exposed no runtime readback of the density tier or the shipped status
   controls, so DP-11's "tier change via the existing path" was only a source-level claim, and
   DP-07's "no automatic density mutation" lacked an at-entry density observation.

A **TEST-MODE-ONLY** extension was therefore added. Exactly **one production file** was touched by
this package:

1. **`src/Gannet.Shell/ToolbarResponsiveSmoke.cs`** — SHA-256 before
   `5DE34785DE60F181C01760B1D8F0024B31526B25542CCF8408858597F4B502C1`, after
   `4F52BD1E5CCE2EBF245065A217961C289A51BA4122C8C4E63CE6D03FAA613BFC`. Four minimal additions,
   all inside the already-gated test-mode smoke class:
   - `COMPACT_DENSITY_AT_ENTRY = _settings.CompactRowDensity` — read at hook entry, **before**
     any layout event is raised (DP-07 no-automatic-mutation readback).
   - `LAYOUT_TIER_AT_INJECTED_WIDTH`, `STATUS_FILTER_PILL_VISIBILITY`,
     `STATUS_COMPACT_BUTTON_VISIBILITY` — readbacks taken **after** the shipped
     `UpdateHeaderResponsiveLayout(injectedWidth)` ran. `ReadToolbarDensityTier()` reads (does not
     set) the EXISTING private `_toolbarDensity` field with reflection (DP-11).
   - `SetRoutedEvent(args, Window.SizeChangedEvent)` inside `RaiseRealSizeChanged()` — binds the
     **SHIPPED** routed event identity to the reflection-constructed args so `RaiseEvent` actually
     dispatches the real `OnWindowSizeChanged` subscription. No new event, handler or layout code.
   - the `SetRoutedEvent` / `ReadToolbarDensityTier` helper methods themselves.

**`src/Gannet.Shell/App.xaml.cs` was NOT modified by this package** (SHA-256 unchanged at
`7F82B75FB324CEC2770E534CA0EA5A64F0568824D720E688242F042474723FA6`). Its existing TEST-MODE-ONLY
dispatch (declarations at `:217-218`, parser arms at `:479-483`, gated call at `:559-572`) was
used unchanged. No other production file was edited, added or deleted by this package. All other
`src/` changes visible in `git status` were already present before this session (owner's
uncommitted work); Git was used **read-only** (`status`) — no commit, stage, checkout or revert. The
frozen spec and existing stress artifacts were not edited.

**Inertness in normal runs:** every added member lives in a method called exclusively from
`App.OnStartup`'s branch requiring `--smoke-toolbar-report` **AND** `--test-mode` **AND**
`ProfileRoot.TestModeEnabled`. Normal launches never execute any of it. No C1 registration, no Gate
call, no flag, no new layout engine, no polling loop, no AT-13 rebind.

## Exact CLI switches (verbatim from the raw witnesses)

```
Gannet.Shell.exe --test-mode --test-profile <disposable-root> \
  --smoke-toolbar-report <disposable-root>\<scenario>-report.json \
  --smoke-toolbar-width 1400 --smoke-toolbar-density normal

Gannet.Shell.exe --test-mode --test-profile <disposable-root> \
  --smoke-toolbar-report <disposable-root>\<scenario>-report.json \
  --smoke-toolbar-width 900 --smoke-toolbar-density compact

Gannet.Shell.exe --test-mode --test-profile <disposable-root> \
  --smoke-toolbar-report <disposable-root>\<scenario>-report.json \
  --smoke-toolbar-width 1100 --smoke-toolbar-density normal

Gannet.Shell.exe --test-mode --test-profile <disposable-root>     [UI-only; no smoke switch]
```

`--smoke-toolbar-report` is the report sink; `--smoke-toolbar-width` is parsed with
`double.TryParse(..., NumberStyles.Float, CultureInfo.InvariantCulture)` and is an
**INJECTED_SOURCE** label only; `--smoke-toolbar-density` selects the user-initiated intent driven
through the shipped static edge. All three are TEST-MODE-ONLY and were already present in the
shipped hook. The UI-only scenario passed no smoke switch.

## Fresh Release build

`C:\Users\Akash\.dotnet\dotnet.exe build C:\REA\Gannet\Gannet.sln -c Release -o
C:\Users\Akash\AppData\Local\Temp\opencode\q95-engine-shipped` — **0 errors** (only pre-existing
nullable/test warnings and the expected solution-level `-o` notice). Two builds were made: the
first exposed the missing-`RoutedEvent` defect; the second (after the fix) is the binary used for
every artifact in this package. The new UTF-16 report/field strings are present in the built DLL.
No process not started by the harness was stopped. A pre-existing Gannet instance from
`r95ui-build` (hwnd `16911802`, pid `13580`) was observed but never touched.

| Artifact | SHA-256 |
|---|---|
| `Gannet.Shell.exe` | `8068ae074984a202a88673c22bc1d6c480ec921761031845da120487f62fa606` |
| `Gannet.Shell.dll` | `06ab3698cc318ca1ff80e5e4d9c702c5dc2172a98fc660b55fc9b9abfa06e536` |
| `Gannet.Core.dll` | `fd7462d06175a68ecd86e0f75104414c1b0e898a04a9ecdbdbd87997e4adf50` |

## Harness and profiles

- Disposable harness: `C:\Users\Akash\AppData\Local\Temp\opencode\q95-engine-harness\`
  (`harness.py`, `generate_evidence.py`, `probe_*.py`, `raw/`). Readback is exclusively of the
  shipped app's own artifacts (smoke report, `<profile>\journal\observer-journal.db`,
  `<profile>\settings.json`, `<profile>\toolbar-responsive.json`) plus DeskPet foreground UIA
  inspection. Journal counts were snapshotted at report time and again after a 3 s idle window
  following process stop; a polling loop would have appended rows, but none did.
- Profiles created with `dotnet run --project ...\mkprofile\mkprofile.csproj -c Release -- <name>`.
  `%LOCALAPPDATA%\Gannet` (production) was never opened.

| Scenario | mkprofile name | Disposable profile root |
|---|---|---|
| scenario-full-width | `q95e2-full` | `C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\09d66a2c89da448b940e76b9c4b5505b` |
| scenario-icon-only | `q95e2-icon` | `C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\d70067f0baea4706b509c878de7afa31` |
| scenario-mid-tier | `q95e2-mid` | `C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\f2e6d1d07f1d48eeaeb59114a7cf4938` |
| scenario-ui-observation | `q95e-ui` | `C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\2a15205ebdb446ceb321cc6fe07c4f18` |

- All `captured_utc` / journal timestamps are the harness host clock observed at run time
  (2026-11-22 UTC). The workspace "today" is 2026-11-23; recorded as observed, not reconciled.

## Event / width injection disclosure (INJECTED_SOURCE — a source, never a tier)

- **INJECTED_EVENT**: `SizeChangedEventArgs` (internal ctor + `SetRoutedEvent(Window.SizeChangedEvent)`)
  and `DpiChangedEventArgs` (internal ctor already passing `Window.DpiChangedEvent`) are
  reflection-constructed and dispatched with `RaiseEvent`, so the **real shipped**
  `OnWindowSizeChanged` / `OnWindowDpiChanged` handlers and the existing
  `UpdateHeaderResponsiveLayout → ToolbarDensityTier → ApplyToolbar` path run. Runtime subscriber
  counts are 1 and 1; event deltas are 1 and 1.
- **INJECTED_SOURCE**: `--smoke-toolbar-width` supplies only the width argument to that existing
  path (1400 → `Full`, 1100 → `Compact`, 900 → `IconOnly`, with matching shipped control
  Visibility). `--smoke-toolbar-density` supplies only the user intent through the shipped static
  edge. Nothing about injection changes the tier: all six DPs are tier `REAL-ENGINE` with
  composition qualifier `shipped`.
- The **independent UI-only scenario injected nothing**: a physical DeskPet foreground window
  resize (1280 → 900 px, WPF min-width clamp) produced exactly one real
  `toolbar.size_adapted` journal row with `width=900`, and UIA showed toolbar buttons collapse
  from labelled widths (87/74/93 px) to 28 px icons with every AutomationId unchanged.

## Spec / arithmetic context (recorded, not re-measured)

- Task context: spec **v1.1**, SHA
  `CC3205DDC167FC6E9FE11E505B3939E8086676DFE1BCD270545D48B28938F355` (§0 ACCEPTED, AD-95-01).
  `docs/evidence/TASK-0.95/spec-freeze.txt` records the re-scope to additive UI integration and
  §6 = **6 UI / 6 REAL-ENGINE / 8 API = 20**. The spec was not edited or re-measured by this package.
- Arithmetic context (not re-measured): Core **2815** = 2766 + 49 Task095 methods, diff **+49/0**,
  zero new owner tests. §6 split 6/6/8.

## Measured headline values (verbatim in the JSON / raw witnesses)

| Fact | 1400 / normal | 1100 / normal | 900 / compact | UI-only real resize |
|---|---|---|---|---|
| `DONE` / `ERR` | 1 / — | 1 / — | 1 / — | n/a (no smoke switch) |
| `SIZE_EVENT_FIRED` / delta | true / 1 | true / 1 | true / 1 | real resize: 1 journal row |
| `SIZE_SUBSCRIBER_COUNT` | 1 | 1 | 1 | — |
| `DPI_EVENT_FIRED` / delta | true / 1 | true / 1 | true / 1 | 0 (no injection) |
| `DPI_SUBSCRIBER_COUNT` | 1 | 1 | 1 | — |
| `LAYOUT_TIER_AT_INJECTED_WIDTH` | `Full` | `Compact` | `IconOnly` | icon-only UIA (28 px buttons) |
| Pill / compact-button Visibility | Visible / Collapsed | Collapsed / Visible | Collapsed / Visible | UIA width change observed |
| `COMPACT_DENSITY_AT_ENTRY` → `BEFORE` → `READBACK` | false → false → false | false → false → false | false → false → **true** | no density change |
| `COMPACT_MENU_ITEM_CHECKED` / persisted `CompactRowDensity` | false / false | false / false | **true / true** | unchanged |
| `DENSITY_EDGE_SUBSCRIBER_COUNT` | 1 | 1 | 1 | — |
| Journal size / dpi / density | 2 / 1 / 1 | 2 / 1 / 1 | 2 / 1 / 1 | 1 / 0 / 0 |
| `journal_unchanged_across_idle` | true | true | true | — |

The two `toolbar.size_adapted` rows per engine scenario are **1 real WPF SizeChanged event +
1 disclosed injected-width `RecordSizeChanged` call**, not two spontaneous events. The density
state changes only after the explicit user-initiated request, never from size/DPI adaptation.

## Honest limitations

- Reflection-constructed event args are EVENT INJECTION (a source label, never a tier). All six
  DPs are tier `REAL-ENGINE`, composition qualifier `shipped`; the shipped handlers and layout
  path are real and the independent UI-only scenario used zero injected events.
- The TEST-MODE-ONLY additions are confined to `ToolbarResponsiveSmoke.cs` and are inert in normal
  runs; `App.xaml.cs` was not modified by this package. The shipped `--smoke-toolbar-*` switches
  were used unchanged.
- The `HONEST_LIMITS_VERBATIM` / `INJECTED_SOURCE` strings emitted by the app contain a
  pre-existing UTF-8 → cp1252 mojibake of arrow/em-dash characters (source files have no BOM);
  they are preserved verbatim as emitted, not corrected. No counter or verdict depends on them.
- The existing stress S1/S2 artifacts were cited as context, not re-measured; the runtime evidence
  for "no polling" here is the exact journal/event match and the unchanged counts across the idle
  window, reinforced by a source scan with zero Timer/DispatcherTimer matches.
- DP-09 was observed with DeskPet foreground UIA; `PANEL-TOOLBAR-MENU` was invoked via UIA
  `InvokePattern` because the submenu laid the item below the physical screen. No UI state was
  fabricated; the existing Customize Toolbar dialog was dismissed with Cancel, committing no
  settings.
- NO self-acceptance; owner/reviewer acceptance pending.
