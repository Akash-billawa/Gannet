# Torrent Tools Page — Research, Plan, Roadmap & Checklist

Status: **IMPLEMENTED** (see §5)
Owner request: inside the Torrent side of the app, organise the many panels into
pages; instead of digging through **Advanced Panels**, make the UI open a
specific page on a left click (and offer the same list on right click).

---

## 1. Research findings

### 1.1 How the torrent panels are reached today

All of them hang off one overflow-menu submenu in `src/Gannet.Shell/MainWindow.xaml`
(`<MenuItem Header="Advanced Panels">`). Every panel is a separate window under
`src/Gannet.Shell/Views/`, opened by a parameterless `OnOpen*` handler in
`MainWindow.xaml.cs`.

| Entry | Shortcut | Handler | Scope |
|---|---|---|---|
| Smart Magnet Resolver | F7 | `OnOpenResolver` | Torrent |
| Conflict Linter | F8 | `OnOpenLinter` | Shared |
| Live & Timeline Observer | F9 | `OnOpenObserver` | Shared |
| Torrent Doctor | F12 | `OnOpenDoctor` | Torrent |
| Download Queue | F13 | `OnOpenQueue` | Shared |
| Live Settings Surface | F14 | `OnOpenSettings` | Shared |
| Configuration Profiles | F15 | `OnOpenProfiles` | Shared |
| Intelligent Seeding | F16 | `OnOpenSeeding` | Torrent |
| Smart Scheduler | — | `OnOpenScheduler` | Torrent |
| Rules | — | `OnOpenRules` | Torrent |
| Resource Protection | — | `OnOpenWatchdog` | Torrent |
| Swarm Balance | — | `OnOpenBalance` | Torrent |
| Health Score | — | `OnOpenHealth` | Torrent |
| Piece Priority | — | `OnOpenPiece` | Torrent |
| Swarm Recovery | — | `OnOpenSwarm` | Torrent |
| VPN Guard | — | `OnOpenVpn` | Torrent |
| Per-Torrent Overrides | F6 | `OnOpenOverrides` | Torrent |
| Antivirus Scanner | — | `OnOpenScanner` | Shared |

The same submenu also carries normal-side and diagnostic extras (Variant Picker,
Audio Extraction, DVR, Site Grabber, Responsive Toolbar, Speed Graph, Toast
Preferences, Final Soak). These are now the page's *Utilities* group, which is
what lets the submenu be retired in Torrent mode.

F13–F16 are still handled by `OnWindowKeyDown`, but they are no longer advertised
in labels: most keyboards cannot send those keys, so a gesture chip was telling
the user to press something they do not have.

### 1.2 Problems with the current access path

1. One flat 18-item submenu, no grouping, no explanation of what a panel is for.
2. Two levels of hover/click before anything opens; a submenu is also awkward
   for touch and for users who right-click.
3. Most panels are torrent-only but the menu does not say so, so in Normal mode
   the list is full of things that do nothing for the current workflow.
4. There is no single place that answers "what torrent tool do I need?".

### 1.3 Constraints carried over from the UI-mode work

- **Nothing is removed.** The existing menu stays as a fallback; the new page is
  an organised front door.
- The page follows the current Normal/Torrent mode: torrent-only cards are
  hidden in Normal mode exactly like their menu counterparts.
- Transfer rows, queues and engines are untouched; this is navigation only.

---

## 2. Design

- **A third main content view**, `ToolsView`, sits beside `DownloadView` and
  `ScheduleView` (the Schedule view already uses this pattern: hide the download
  matrix, show the alternate canvas, keep the rail and top bar).
- **Entry points**
  - A `ToolsButton` in the top bar (grid icon) toggles the page.
  - A **Torrent tools…** item at the top of the overflow menu opens it.
  - The legacy **Advanced Panels** submenu is the Normal-mode fallback: it is
    collapsed in Torrent mode, where every one of its entries is on the page.
- **Page contents**: cards grouped into *Diagnose*, *Seeding & peers*,
  *Automation*, *Find & fix*, *Configuration*, *Utilities*. Each card shows the
  panel name, one-line description and its shortcut chip. The *Utilities* group
  holds the shared tools the old submenu also carried (variant picker, audio
  extraction, DVR, Site Grabber, responsive toolbar, speed graph, toast
  preferences, soak), so retiring the submenu in Torrent strands nothing.
- **Left click** on a card opens that panel.
- **Right click** on a card opens a context menu with **Open <name>** and the
  shortcut (so the same action is reachable from either button).
- **Right click on the page background** opens the full grouped tool list.
- **Back** button (and the existing rail/queue selection) returns to the
  download list.
- Mode-aware: each card maps to an existing `UiModePolicy` surface key; cards
  for the opposite scope are collapsed and re-evaluated when the mode changes.

### 2.1 Testable catalog

Panel metadata (id, group, title, description, shortcut, mode key) is pure data
in `Gannet.Core.Ui.TorrentToolCatalog`, so grouping/ordering/ids are unit-tested
without WPF. The shell maps `id` → existing `OnOpen*` handler.

---

## 3. Roadmap

| Phase | Work | Verification |
|---|---|---|
| T1 | This research/plan/checklist | Reviewed against the menu inventory |
| T2 | `TorrentToolCatalog` + tests | `dotnet test --filter TorrentToolCatalogTests` |
| T3 | `ToolsView` XAML + top-bar button + menu entry | Shell builds |
| T4 | Card generation, click/right-click, back, mode sync | Build + UI smoke |
| T5 | CHANGELOG + checklist close-out | Focused test run |
| T6 | Tool search, empty state, mode exit, shortcut integrity | Build + UI smoke |
| T7 | Flow guards: view-scoped shortcuts, overlay drops, schedule Esc, mode-aware F-keys, minimum width, search placeholder | Build + UI smoke + width measurement |
| T8 | Decisions + second batch: mode eject feedback, footer mode chip, single-instance panels, filter-mirrored menu, result count, error toasts, naming, rail alignment | Build + UI smoke |
| T9 | Complete catalog (26 tools) and retire Advanced Panels in Torrent mode | `dotnet test` + UI smoke |

---

## 4. Checklist

- [x] T1 Research, plan, roadmap and checklist written
- [x] T2 Catalog data added with a stable group order
- [x] T2 Tests cover unique ids, non-empty text, valid mode keys
- [x] T3 Tools page view added to the main window
- [x] T3 Top-bar button and overflow-menu entry open the page
- [x] T4 Left click opens the specific panel
- [x] T4 Right click on a card shows an Open menu; page background shows the list
- [x] T4 Cards follow the Normal/Torrent mode
- [x] T4 Back returns to the download list
- [x] T5 Build passes, focused tests pass, CHANGELOG updated
- [x] T6 Search box filters cards on name, description, section, id and shortcut
- [x] T6 Empty result shows a message instead of a blank page; Esc clears then exits
- [x] T6 Leaving Torrent mode closes the page and hides its button/menu entry
- [x] T6 Shortcut chips only show keys the window actually handles
- [x] T7 List shortcuts (Delete/Space/Enter/Ctrl+A) are inert while the tools page or week view covers the list
- [x] T7 Ctrl+F focuses the search box the user can see
- [x] T7 Empty state, tools page and week view accept drag-and-drop
- [x] T7 Esc leaves the week view
- [x] T7 Torrent-only F-keys explain the mode instead of opening hidden panels
- [x] T7 Minimum window width fits the header; caption buttons stay inside the window
- [x] T7 Download search box has a localized placeholder
- [x] T7 Tools search no longer launches a panel on Enter
- [x] T8 Switching mode while the page is open closes it *and* says so (toast)
- [x] T8 With the rail hidden the footer shows a mode chip that switches modes
- [x] T8 Opening the same panel twice focuses the existing window instead of stacking a copy
- [x] T8 The page's right-click list and count badge follow the active search
- [x] T8 Panel failures raise a toast, not just a status-line change
- [x] T8 One name for the week view ("Queue schedule"); fake F13–F16/F22 labels removed
- [x] T8 Rail column and header share one 248px edge
- [x] T9 Every Advanced Panels entry exists as a card (26 tools, 6 groups)
- [x] T9 Advanced Panels is visible in Normal and collapsed in Torrent
- [x] T9 Catalog shortcut chips stop advertising F13–F16

---

## 5. Verification evidence

### 5.1 Unit tests

```
dotnet test src/Gannet.Core.Tests --filter "UiModePolicyTests|TorrentToolCatalogTests|StringCatalogTests"
Passed! - Failed: 0, Passed: 74, Skipped: 0, Total: 74
```

`TorrentToolCatalogTests` (9) covers unique ids, non-empty text, group order and
card order, torrent keys registered as `TorrentOnly`, shared keys failing open,
`Find`, and that shortcut chips only use wired keys with no duplicates.

### 5.2 Shell build

```
dotnet build src/Gannet.Shell/Gannet.Shell.csproj
Build succeeded. 0 Error(s)
```

### 5.3 UI smoke (real `MainWindow`, test-mode profile)

```
MODE=normal   TOOLS=6/18
MODE=torrent  TOOLS=18/18
MODE=normal   TOOLS=6/18
TOOLS_VIEW=Visible|BUTTON=Visible|MENU=Visible|TAG=active
TOOLS_ALL=18/18|HEADINGS=5/5
SEARCH_VPN=1/18|HEADINGS=1|EMPTY=Collapsed
SEARCH_NONE=0/18|HEADINGS=0|EMPTY=Visible
SEARCH_TITLE_CASE=1/18
SEARCH_CLEARED=18/18|EMPTY=Collapsed
REOPEN_FILTER=0|VIEW=Visible
MODE_EXIT=VIEW:Collapsed|BUTTON:Collapsed|MENU:Collapsed|TAG:null
```

The page is opened through the shipped `ShowTools` path and every count comes
from real `Visibility` values. The last line proves the hole is closed: switching
to Normal while the page is open closes it and hides both entry points.

### 5.4 Flow guards (T7)

```
GUARD_F12=True
GUARD_LISTVIEW_PAGE=False
GUARD_ESC_PAGE=Collapsed
SCHEDULE_OPEN=Visible|LISTVIEW=False
GUARD_ESC_SCHEDULE=Collapsed
GUARD_LISTVIEW_LIST=True
```

These come from `SmokeKey`, which feeds `KeyEventArgs` into the shipped
`OnWindowKeyDown`: F12 in Normal reports the mode hint; Escape closes the tools
page and the week view; the list-shortcut guard is false while either view is up
and true on the download list.

Minimum width: requesting 900×620 clamps the window to 1060×620, and at that
size Close (right 1119) sits inside the window (right 1120) while the fixed
header content needs ≈1015px, leaving ≈45px of slack.

### 5.5 Second batch (T8)

```
MENU_FILTER=2|VPN=True|DOCTOR=False|BADGE=Visible|COUNT=1 / 18
MENU_ALL=28|BADGE_CLEARED=Collapsed
PANEL_SINGLE=1
PANEL_CLOSED=0
MODE_CHIP=Visible|TEXT=Mode: Torrent
MODE_CHIP_RAIL=Collapsed
```

- `MENU_FILTER` proves the right-click list only offers what the filter shows
  (heading + VPN Guard; Torrent Doctor is gone) and the badge reads `1 / 18`.
- `PANEL_SINGLE` opens VPN Guard twice and counts one window; closing it leaves
  zero, so the registry releases the key. Panels that act on a selected torrent
  (overrides, scanner, piece, swarm, variant picker) include the torrent id in
  the key, so they still open per torrent.
- `MODE_CHIP` collapses the rail and finds the footer switch visible with the
  current mode; restoring the rail hides the chip again.

### 5.6 Complete catalog (T9)

```
MODE=normal   ADVANCED_MENU=Visible  TOOLS=14/26
MODE=torrent  ADVANCED_MENU=Collapsed TOOLS=26/26
TOOLS_ALL=26/26|HEADINGS=6/6
SEARCH_VPN=1/26
MENU_ALL=38
```

`TOOLS_ALL` equals the full catalog, so every card renders. `ADVANCED_MENU`
flips with the mode. The 38-item unfiltered page menu is 6 group headings +
26 tools + 6 separators. The 14 visible in Normal are the shared tools (the
page itself is not reachable there).

### 5.7 Decisions

| Question | Decision | Why |
|---|---|---|
| Shared panels with no grouped front door in Normal | Keep the page Torrent-only; Normal keeps the existing menu entries | The owner asked for Torrent mode to show only Torrent UI. A Normal-mode copy of the page would re-introduce exactly the mixed list the toggle removes. |
| Mode switch while the page is open | Close the page, keep it closed, show a toast | The page is Torrent chrome, but a silent close looks like a crash; the toast explains it. |
| Mode switch with the rail hidden | Footer chip, shown only while the rail is hidden | No second permanent control in the common case, and the mode is never unreachable. |
| Advanced Panels vs the page | Complete the catalog, then hide the submenu in Torrent; it stays as the Normal fallback | Two parallel front doors in one mode was the confusion. With all 26 entries on the page nothing is stranded, and Normal keeps the menu it always had. |

### 5.8 Known limitation

The smoke cycles modes, opens the page and drives the keyboard guards, but does
not click a card (the panel windows are separate top-level windows). Card
opening is wired to the same `OnOpen*` handlers the existing menu uses. Drag and
drop on the three overlays is verified by construction (AllowDrop + shared
handlers), not by a scripted drag. The tools page's own chrome (title,
subtitle, search placeholder, empty text, back button) is still English; tool
titles/descriptions are English in all locales. Localizing the page is the next
localization pass.
