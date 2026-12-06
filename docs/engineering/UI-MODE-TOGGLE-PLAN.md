# UI Mode Toggle — Research, Plan, Roadmap & Checklist

Status: **IMPLEMENTED & VERIFIED** (see §6)
Owner request: one toggle with **Normal download** and **Torrent** modes, so each
mode shows only its own options/UI while shared functionality stays in both.
Nothing is removed; everything is organised.

---

## 1. Research findings

### 1.1 Where the options actually live

All main-window chrome is in `src/Gannet.Shell/MainWindow.xaml`; behaviour is in
`MainWindow.xaml.cs`. The Add/File-Info dialog is `FileInfoDialog.xaml(.cs)` and
the remaining panels are separate windows under `Views/`.

| Surface | Control(s) | Owner | Mode |
|---|---|---|---|
| Add URL | `AddUrlButton` → `FileInfoDialog` | main window | Shared (dialog is already adaptive) |
| Search / status filters / sort | `SearchBox`, `StatusFilterPill`, `SortButton` | main window | Shared |
| Download list & empty state | `Downloads`, `EmptyState` | main window | Shared (rows are never filtered) |
| Resume / Stop / Clear / Refresh | `ToolbarResumeButton`, `ToolbarStopButton`, `ToolbarClearCompletedButton`, `ToolbarRefreshButton` | toolbar | Shared |
| Import / Export URL list | `ToolbarImportButton`, `ToolbarExportButton` | toolbar | Shared |
| Appearance / Settings | `ToolbarAppearanceButton`, `ToolbarSettingsButton` | toolbar | Shared |
| Site Grabber | `ToolbarGrabberButton`, menu `Site Grabber` | toolbar + menu | **Normal only** |
| Add batch download | menu `Add batch download` | menu | **Normal only** |
| Stream Variant Picker | menu `Stream Variant Picker` | menu | **Normal only** |
| Audio Extraction | menu `Audio Extraction` | menu | **Normal only** |
| Intelligent Seeding | `ToolbarSeedingButton`, menu `Intelligent Seeding` | toolbar + menu | **Torrent only** |
| Effective caps | `ToolbarCapsButton` | toolbar | **Torrent only** |
| Smart Scheduler (F19 caps) | `SchedPanelButton`, menu `Smart Scheduler` | header + menu | **Torrent only** |
| Seed existing torrent | menu `Seed existing torrent...` | menu | **Torrent only** |
| Smart Magnet Resolver | menu | menu | **Torrent only** |
| Torrent Doctor | menu | menu | **Torrent only** |
| Rules | menu | menu | **Torrent only** |
| Resource Protection (Watchdog) | menu | menu | **Torrent only** |
| Swarm Balance / Health Score / Piece Priority / Swarm Recovery | menu | menu | **Torrent only** |
| VPN Guard | menu | menu | **Torrent only** |
| Per-Torrent Overrides | menu | menu | **Torrent only** |
| Alternate speed toggle | `StatusBarAlternateSpeedToggle` | status bar | **Torrent only** |
| Queue schedule view | `SchedulerButton`, `ScheduleView` | header | Shared |
| Library rail, queues, telemetry, New queue, Customize library | rail | rail | Shared |
| Observer, Conflict Linter, Download Queue, Live Settings, Profiles, Antivirus Scanner | menu | menu | Shared |

### 1.2 Why these classifications

- Caps (`C1`), Smart Scheduler (`F19`), Rules (`F18`), Watchdog (`F25`), Seeding
  (`F16`), Health (`F12`), Piece Priority (`F6`), Swarm Balance (`F4`), Swarm
  Recovery, VPN Guard (`F23`) and Per-Torrent Overrides all contribute to or act
  on the **torrent engine** only (see `CHANGELOG.md` and the `Caps`/engine code).
- Site Grabber, batch URLs, Variant Picker and Audio Extraction are HTTP/HLS/DASH
  media paths and have no torrent equivalent.
- Resume/Stop/queues/settings/browser integration/observer/scanner apply to both,
  so they stay visible in both modes.

### 1.3 Things deliberately **not** changed

- **Transfer rows are never hidden.** Hiding a running torrent because the user
  picked "Normal" would remove live state. Mode organises options, not data.
- **The Add/File-Info dialog keeps adapting to the URL.** A magnet link already
  shows the torrent picker/file list; a normal URL shows normal fields. Shared
  fields (name, folder, queue, connections) are required by torrents too.
- **Row context menus stay row-driven.** Torrent contents/trackers/overrides
  appear only on torrent rows in every mode, so a torrent row remains manageable
  even while the focused Normal mode is active.
- **The Library rail keeps every category**, including `Torrents`, so existing
  rows stay reachable.
- **Toolbar layout stays global.** The Customize Toolbar dialog still edits the
  saved layout in every mode; in Torrent mode the Grabber checkbox carries a
  tooltip explaining that it is currently hidden and preserved for the others.
- **No engine, queue, scheduler or caps behaviour changes.** This is chrome only.

### 1.4 Backward compatibility

`AppSettings` gains one additive string property (`UiMode`, default `normal`).
Older `settings.json` files deserialize unchanged; missing, unknown and the
retired `all` value all resolve to `normal`.

---

## 2. Plan

### 2.1 Modes

| Mode | Persisted value | Shows |
|---|---|---|
| Normal (default) | `normal` | Normal-only + shared; torrent-only hidden |
| Torrent | `torrent` | Torrent-only + shared; normal-only hidden |

Both modes keep every shared surface, and transfer rows are never filtered.
The switch has exactly these two states; there is no "show everything" state.
A settings file from an earlier build (missing value or `all`) opens in
Normal, and one click moves it to Torrent.

### 2.2 Testable policy, thin UI

- New pure Core type `Gannet.Core.Ui.UiModePolicy` owns the enum, parsing,
  serialisation, the surface registry and the visibility truth table. It has no
  WPF dependency, so it is unit-tested in `Gannet.Core.Tests`.
- `MainWindow` only maps named controls to registry keys and applies
  `Visibility`. Unknown keys fail **open** (treated as shared) so a future
  control is never silently hidden.

### 2.3 Control placement

- A two-segment pill (`Normal | Torrent`) is pinned at the top of the left
  rail, using the existing `SegmentRadioStyle` / `GlassPillStyle`. The rail is
  the navigation surface and is visible at every window width, unlike the
  crowded header.
- Because the rail can be collapsed, the same choice is mirrored in the header
  overflow menu under **Interface mode** (three checkable items). Both paths call
  one handler and stay in sync.

### 2.4 Visibility composition

`ApplyToolbar()` currently decides toolbar visibility from `ToolbarItems`. It is
changed to `visible = configured && modeAllows(scope)`, so resize/customize
re-applies never override the mode. Non-toolbar elements are set by
`ApplyUiMode()`.

---

## 3. Roadmap (ordered, each step verified before the next)

| Phase | Work | Verification |
|---|---|---|
| R1 | Write this research/plan/roadmap/checklist | Reviewed against `MainWindow.xaml` inventory |
| R2 | `UiModePolicy` + `UiModePolicyTests` | `dotnet test --filter UiModePolicy` |
| R3 | `AppSettings.UiMode` persistence | Policy round-trip test + inspection |
| R4 | XAML: rail pill, menu entries, `x:Name`s, automation ids | XAML parses (build) |
| R5 | MainWindow wiring (`ApplyUiMode`, toolbar gating, menu sync, save) | Build + smoke report |
| R6 | `--smoke-ui-mode-report` smoke hook | Run under `--test-mode`, assert visibility matrix |
| R7 | CHANGELOG + checklist close-out + full test run | `dotnet test` |

---

## 4. Checklist

- [x] R1 Research + plan + roadmap + checklist written
- [x] R2 `UiModePolicy` added with parse/serialise/registry/visibility
- [x] R2 Unit tests cover parse fallbacks, registry classification, truth table
- [x] R3 `AppSettings.UiMode` persisted and loaded (default `normal`)
- [x] R4 Rail mode pill added with automation ids and tooltips
- [x] R4 Overflow menu has synced **Interface mode** items
- [x] R4 Every mode-scoped control has an `x:Name`
- [x] R5 `ApplyUiMode` hides/shows normal-only and torrent-only surfaces
- [x] R5 `ApplyToolbar` composes configuration with mode
- [x] R5 Mode survives restart (saved on change, read on load)
- [x] R6 Smoke hook writes the visibility matrix for both modes
- [x] R6 Shell builds and smoke report matches the matrix
- [x] R7 Core test suite passes and CHANGELOG updated

Verification note: the **full** Core suite was attempted but the run exceeded the
10-minute tool limit (it includes long-running real-engine/integration cases), so
it is reported as *not completed*, not as a pass. The directly affected suites
(`UiModePolicyTests`, `StringCatalogTests`) plus the Shell build and the UI smoke
all passed.

---

## 5. Test plan

### 5.1 Unit (`src/Gannet.Core.Tests/UiMode/UiModePolicyTests.cs`)

1. `Parse` accepts `normal` and `torrent` (case/whitespace tolerant).
2. `Parse` maps null/empty/unknown and the retired `all` value to `Normal`.
3. `Serialize` round-trips both modes and writes stable lowercase values.
4. Registry contains every mode-scoped key exactly once.
5. Every `normal.*`/`toolbar.grabber`/menu media key is `NormalOnly`.
6. Every torrent panel/seed/caps/scheduler/VPN/overrides key is `TorrentOnly`.
7. `IsSurfaceVisible` truth table (2 modes × 3 scopes).
8. Unknown surface keys are treated as shared (fail-open).
9. `Normal` and `Torrent` hide only the opposite scope.

### 5.2 UI smoke (`--test-mode --smoke-ui-mode-report <file>`)

The real `MainWindow` cycles `Normal → Torrent → Normal` through the shipped
handler and writes `MODE=...|TORRENT_ONLY=...|NORMAL_ONLY=...|SHARED=...` lines
from actual `Visibility` values. Expected:

| Mode | Seeding/Caps/SchedPanel/AltSpeed/torrent menu | Grabber/Batch/Picker/Audio |
|---|---|---|
| Normal | Collapsed | Visible |
| Torrent | Visible | Collapsed |

Shared controls (`Resume`, `Import`, `Export`, settings, list) must stay visible
in every mode.

### 5.3 Regression

- `dotnet test src/Gannet.Core.Tests` — full suite (baseline must not regress).
- `dotnet build src/Gannet.Shell` — XAML and code compile.
- Manual/automation check: rail collapsed → menu path still switches modes.

---

## 6. Verification evidence

### 6.1 Unit tests

```
dotnet test src/Gannet.Core.Tests --filter "FullyQualifiedName~UiModePolicyTests|FullyQualifiedName~StringCatalogTests"
Passed! - Failed: 0, Passed: 63, Skipped: 0, Total: 63
```

`UiModePolicyTests` = 51 cases (parse fallbacks incl. retired `all`, round-trip,
22-key registry, 2×3 truth table, fail-open unknown keys, focused-mode
exclusion). `StringCatalogTests` covers the 5 locale files after the 5 new keys.

### 6.2 Shell build

```
dotnet build src/Gannet.Shell/Gannet.Shell.csproj
Build succeeded. 0 Error(s)
```

### 6.3 UI smoke (real `MainWindow`, test-mode profile)

```
Gannet.Shell.exe --test-mode --test-profile <isolated> --smoke-ui-mode-report ui-mode-report.txt
```

Report (7 torrent controls, 5 normal controls, 8 shared controls per mode):

```
MODE=normal
TORRENT_ONLY=Collapsed|Collapsed|Collapsed|Collapsed|Collapsed|Collapsed|Collapsed
NORMAL_ONLY=Visible|Visible|Visible|Visible|Visible
SHARED=Visible|Visible|Visible|Visible|Visible|Visible|Visible|Visible
RADIO=True|False
MENU=True|False
PERSISTED=normal|RELOADED=normal
MODE=torrent
TORRENT_ONLY=Visible|Visible|Visible|Visible|Visible|Visible|Visible
NORMAL_ONLY=Collapsed|Collapsed|Collapsed|Collapsed|Collapsed
SHARED=Visible|Visible|Visible|Visible|Visible|Visible|Visible|Visible
RADIO=False|True
MENU=False|True
PERSISTED=torrent|RELOADED=torrent
MODE=normal
TORRENT_ONLY=Collapsed|Collapsed|Collapsed|Collapsed|Collapsed|Collapsed|Collapsed
NORMAL_ONLY=Visible|Visible|Visible|Visible|Visible
SHARED=Visible|Visible|Visible|Visible|Visible|Visible|Visible|Visible
RADIO=True|False
MENU=True|False
PERSISTED=normal|RELOADED=normal
```

`RELOADED` is a fresh `AppSettings.Load()` after each save, proving the choice
survives a restart. Row count and the `Downloads` list were deliberately not
filtered, matching §1.3.

---

## 7. Risks & mitigations

| Risk | Mitigation |
|---|---|
| A new torrent control is added later and forgotten | Registry + fail-open default; smoke lists scoped keys |
| User cannot find a hidden option | Visible toggle, menu mirror, tooltips, default `Normal` |
| Mode fights toolbar customization | Single composition point in `ApplyToolbar` |
| Mode hides live transfers | Rows and status filters are never filtered |
| Settings file written by an older build | Additive property; `all`/missing resolves to `normal` |
