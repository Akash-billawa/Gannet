# IDM UI Reverse-Engineering Report

Status: main-window and settings verification complete; remaining items are listed under Known gaps.
Reference: IDM 6.43 screenshots in `re/idm-ui/` and the parity notes in `docs/01-idm-parity-spec.md`.
Method: black-box UI observation plus UIA/automation. No IDM code, assets, or icons were copied.

## 1. Reference geometry and theme

- Main window outer size: `1135x719` at `393,181`; 8 px DWM border; content width `1119`.
- Body margins: `6,0,7,0`.
- Category panel: border at x14, tree from x15 to x155, splitter x157-160, list border x161, list right edge x1119, right margin 7.
- Menu height: 20 px.
- Toolbar: 74 px high, 32x32 icons, 11 px labels with `Margin="0,4,0,0"`.
- Body top: 124 px; list header y125; tree top y141.
- Category header: `#393939`, `Padding="8,1"`, bold 11 px, 12x12 close glyph `✕` (U+2715).
- Colors: body/toolbar/list `#393939`; menu/tree `#202020`; list header `#191919`; grid `#555555`; text `#ffffff`.
- Title bar: gold `#CFAF6E` on active windows comes from the Windows accent. There is no custom DWM chrome, so the exact color depends on the OS accent setting.
- Toolbar labels intentionally truncate as in IDM: `Delete Co...`, `Start Qu...`, `Stop Qu...`. `DeleteCompletedButton` stays 74 px wide.

## 2. Main window

### 2.1 Menu bar

| Menu | Items |
|---|---|
| Tasks | Add batch download..., Import from clipboard, Import from text file..., Export URL list..., Exit |
| File | Add URL..., Stop All, Delete Completed, Appearance..., Settings..., Exit |
| Downloads | Pause, Resume, Stop, Cancel, Redownload, Remove, Delete File, Scheduler..., Start Queue, Stop Queue, Resume All |
| View | Categories, Arrange Columns..., Drop Basket, Refresh |
| Help | Tip of the Day..., About Gannet..., Tell a Friend... |
| Registration | Register browser integration..., Registration Info... |

Notes:

- The UIA top-level item named `System` is the Win32 system menu, not an application menu. Its empty submenu is not a defect.
- `View > Categories` is not a checkable item; it is an invoke-style toggle.
- `Downloads > Scheduler...` opens the Settings dialog (`Gannet Configuration`).

### 2.2 Toolbar

Visible order: Add URL, Resume, Stop, Stop All, Delete, Delete Co..., Options, Scheduler, Start Qu..., Stop Qu..., Tell a Friend, Drop.

- `Drop` is a toggle for the floating drop basket.
- `Options` opens Settings.
- `Scheduler` opens the same Settings dialog.
- `Tell a Friend` opens the Tell a Friend dialog.

### 2.3 Task table

Visible columns and widths:

| Logical column | Header display | Width |
|---|---|---:|
| File Name | File Name | 149 |
| Q | Q | 20 |
| Size | Size | 75 |
| Status | Status | 65 |
| Time left | Time left | 75 |
| Transfer rate | Transfer rate | 95 |
| Last Try Date | Last Try... | 65 |
| Description | Description | 200 |

Hidden by default: Progress (80), Category (80), Connections (100), Save path (220), Referrer (180), Parent page (180).

Column boundaries at y130 match the IDM reference: `312,332,407,472,547,642,707,907`.

Behavior verified:

- Clicking a header sorts by that column; the first click is ascending, the second is descending.
- The sort glyph is appended to the header text.
- Sort state persists in `settings.json` (`TableLayout.SortId` + `SortAsc`) and is restored across restarts (verified end-to-end: `size:desc` survived a relaunch; the operator's live `queue:asc` state also restored).
- Column order, visibility, and widths persist in `settings.json`.
- Width persistence was verified through the real width-change path (`file` 149 → 160 → 149).
- `AllowsColumnReorder` is false; ordering is changed through `Arrange Columns...`.
- The header display label for the last-attempt column is `Last Try...` to match IDM; the logical title remains `Last Try Date` for menus.
- Double-clicking a column header's resize grip auto-fits the column to its widest
  content (header text included; +20 px icon allowance on File Name), clamped to
  24..900. The fitted width persists like a manual resize. Verified by smoke
  (`--smoke-table-autofit size`: 30 → 67) and via the `SETW`/`AUTOFIT`/`W=` report lines.
- Drag-resize: the dark header template exposes a 7 px `PART_HeaderGrip` thumb
  (SizeWE cursor) at each header's right edge. Because the header instances are
  supplied in code via `GridViewColumn.Header`, WPF's stock grip hookup (which
  needs `Column` set at template-apply time) never engages, so the grip is wired
  directly to the column: drag deltas apply as `column.Width` (clamped 24..900)
  and persist. Verified deterministically by `--smoke-table-resize size:40`
  (report `RESIZE=size:85->125`, settings `size=124.73`) and the drag-event
  chain was instrumented live (`dragStarted` + `dragDelta 5..40` from a real
  synthetic drag).
- All cells trim long text with an ellipsis, and hovering any cell shows the full
  untruncated value as a tooltip (verified by shrinking File Name to 70 px and
  hovering row 1 — tooltip `Home _ X - 1080p HD.mp4`).
- Double-clicking a list row opens the row's `Download properties` dialog; Escape/Cancel
  closes it (verified with a real mouse double-click; no row was modified).
- The dark horizontal ScrollBar template was verified live: with all 14 columns
  visible in a 1622 px window the list overflows and the bottom bar renders dark
  with a gray thumb and correct left/right orientation (capture `hscroll-strip.png`).

### 2.4 Search and filtering

- Search box is named `Search downloads` for UIA.
- Filtering verified: `Kimi` → 1 row, `zzz` → 0 rows, clearing → 7 rows.
- `Esc` in the search box clears the text and restores all rows.
- Category filtering verified: `Music` → 0 rows, `All Downloads` → 7 rows.

### 2.5 Category tree

- UIA names are now populated for every tree item (previously they exposed default WPF class names).
- Structure:
  - All Downloads: Compressed, Documents, Music, Programs, Video
  - Unfinished: Compressed, Documents, Music, Programs, Video
  - Finished: Compressed, Documents, Music, Programs, Video
  - Grabber projects
  - Queues: Main download queue, Synchronization queue
- 22 named items were enumerated during verification.
- The panel can be hidden with the header `✕` or `View > Categories`; both paths were verified after fixing the column `MinWidth`.
- When visible, the tree is 141 px wide in the tested layout; when hidden its bounding rectangle is empty.
- The `Categories` UIA name is duplicated by the header TextBlock and the TreeView. Use `AutomationId=CategoryView` when targeting the tree.

### 2.6 Context menu and columns submenu

Row context menu verified: Pause, Resume, Cancel, Redownload, Properties..., Connections..., Refresh download address..., Queue, Columns, Remove, Delete File, Open containing folder.

Columns submenu verified:

- On by default: File Name, Q, Size, Status, Time left, Transfer rate, Last Try Date, Description.
- Off by default: Progress, Category, Connections, Save path, Referrer, Parent page.
- `Arrange columns...` opens the column-order dialog.
- `Remove` prompts Yes/No/Cancel; destructive paths were not exercised against the real download rows.

### 2.7 Drop basket

- `View > Drop Basket` creates a separate top-level window titled `Gannet drop target`.
- Toggling it off closes that window and leaves the main window open.

## 3. Dialogs

### 3.1 Download File Info (Add URL)

Title: `Download File Info`.

Controls and accessibility names:

- URL (ComboBox inner edit AutomationId `PART_EditableTextBox`)
- File name (`FileNameBox`)
- Description (`DescriptionBox`)
- Category
- Save to (`SaveDirBox`)
- Connections
- Queue
- Username (`AuthUserBox`)
- Password (`AuthPassBox`)
- Buttons: Browse..., Preview, Add Later, Start Download, Cancel

Dark theming (fixed 2026-10-24): all four ComboBoxes (URL, Category, Connections,
Queue) use dark restyled templates — editable URL combo (`DarkEditableComboBox`
with `PART_EditableTextBox` transparent over a dark toggle border, Consolas 12,
light caret) and non-editable combos (`DarkComboBox` with ContentPresenter over
dark toggle border). A dialog-wide `ComboBoxItem` style renders dropdown lists
dark (`#0d1117` items, `#1f6feb` hover/selection, `#161b22` popup background).
Queue defaults to `General` when no preset queue is given. Probe status colors:
gray `#8b949e` while probing, red `#f85149` on failure, green `#7ee787` on
success.

Functional regression after restyle: typing `https://example.com/video.mp4`,
moving focus derives `video.mp4`, probe failure shows in red, Cancel closes
without adding a row. Queue default `General` shows in the combo.

Cancel-only open/close was verified. No row was added.

### 3.2 Batch download

Title: `Batch download`.

Fields: URL template, From, To, Pad width, Extra URLs, Preview. Cancel-only open/close was verified.

### 3.3 Settings

Title: `Gannet Configuration`; size `600x660`; centered on owner; not resizable; not shown in taskbar; background `#0d1117`.

Tabs use a fixed two-row layout:

- Top row: General, File types, Save to, Downloads, Connection.
- Bottom row: Proxy / Socks, Site logins, Dial Up / VPN, Sounds.

Rows do not swap when selection changes.

Verified behavior:

- 18/18 functional checks passed twice.
- File-type and directory edits apply correctly.
- General shows `(all other file types)` and the root folder.
- Directory preview works.
- Category manager opens with General first.
- Proxy profile enable/disable and proxy manager work.
- Site logins manager works.
- Downloads page scrolls to 100%.
- Cancel closes the dialog and discards edits.
- OK closes, re-enables the main window, saves settings, and updates `settings.json`.
- Invalid daily time shows `Daily time must be HH:MM (00:00-23:59).` with title `Settings`.
- The Connection exceptions list uses a static dark placeholder because a disabled WPF ListView rendered a white body. The placeholder is named `Per-server connection exceptions`.
- Unsupported/IDM-only settings are intentional disabled placeholders: browser integration read-only checkboxes, installer-managed launch options, Dial Up/VPN, manual proxy fields, connection limits, duplicate handling, and sound events.
- `Register` is enabled but was not exercised because it writes browser/registry integration.

### 3.4 Categories manager

Title: `Categories`; 6 rows.

- Order: General, Documents, Music, Video, Programs, Compressed.
- General is selected first.
- Built-ins are read-only; custom categories are editable/deletable.
- `General` now renders as just `General` instead of `General -  -`; rows with extensions/folders still use the `Name - Extensions - Folder` format.
- Cancel closes without applying changes.

### 3.5 Other dialogs

Cancel/close-only verification passed for:

- `Appearance` (Cancel)
- `Arrange columns` (Cancel)
- `Export URL list` scope dialog (Cancel; the following SaveFileDialog defaults to `gannet-urls.txt`)
- `Import URL list` file picker (Cancel)
- `Tip of the Day` (Close)
- `About Gannet` (OK)
- `Tell a Friend` (Close)
- `Registration` (OK; title is `Registration`, not `Registration Info`)
- `Gannet Configuration` opened from Scheduler (Cancel)

About text includes the Gannet version, `Free download manager. No nag screens, no trials, no telemetry.`, and `Segmented multi-connection HTTP(S) downloads with crash-safe resume.`

## 4. Accessibility

Fixes applied and verified:

- Tree items now use their header text as the UIA name via `AutomationProperties.SetName`.
- `SearchBox` is named `Search downloads`.
- `CategoryView` is named `Categories`.
- The downloads ListView is named `Downloads`.
- `DownloadRow.ToString()` returns the file name, so UIA DataItem names are file names instead of `Gannet.Shell.DownloadRow`.
- Add URL fields have accessible names: URL, File name, Description, Category, Save to, Connections, Queue, Username, Password.
- Batch fields have accessible names: URL template, From, To, Pad width, Extra URLs, Preview.
- Category manager rows expose `ToString()` names (General, Documents, Music, Video, Programs, Compressed).

Known UIA quirks:

- Owned dialogs are not separate UIA root children; locate them by HWND via `EnumWindows`.
- MessageBox buttons are exposed as `ControlType.Pane` with class `Button` and no `InvokePattern`; use foreground + `Enter` or native window messages.
- UIA `TabItem` elements do not expose tab-content descendants; enumerate controls at dialog level.
- `$pid` is reserved in PowerShell; use `$procId` in Win32 callbacks.

## 5. Defects found and fixed during review

1. Category panel could not be hidden: `CategoryColumn` had `MinWidth="140"`, so setting width 0 was clamped to 140. Removed the minimum; both the header `✕` and `View > Categories` now collapse and restore the panel.
2. Tree items exposed default WPF class names to UIA. Added explicit automation names.
3. Download rows exposed `Gannet.Shell.DownloadRow` to UIA. Added `ToString()` returning the file name.
4. Search, category tree, and downloads list lacked stable accessible names. Added them.
5. Add URL and Batch fields lacked accessible names. Added them.
6. Category manager showed `General -  -` for a category with no extensions or folder. Replaced the fixed separators with a summary binding.
7. Main list header showed `Last Try D...` instead of IDM's `Last Try...`. Added a display-only header label while keeping the logical title.

## 6. Known gaps and remaining differences

- No custom DWM title-bar chrome; gold title bars depend on the Windows accent.
- Some IDM features are not implemented and remain disabled placeholders in Settings.
- `Register browser integration` has not been functionally exercised.
- The main list currently contains 7 real user download rows; destructive tests (download, delete, remove, register) were deliberately avoided.
- `Last Try...` is a display label; the logical column title is `Last Try Date`.
- General has no extensions or folder by design; its manager row is intentionally just `General`.
- The reference/Gannet captures use the current Windows accent, so title-bar gold may differ on another machine.

## 7. Build and verification notes

- There is no .NET SDK/network in this environment; builds use `re/xaml-compile/refresh-xaml.ps1` and `re/compile-manual.ps1`.
- `refresh-xaml.ps1` now also compiles `CategoryTreeDialog.xaml` and `FileInfoDialog.xaml` (via `FileInfoDialogStub.xaml.cs` in the compile project).
- New table smoke hooks: `--smoke-table-autofit <colid>` auto-fits one column through the real double-click code path and prints `AUTOFIT=<id>:<width>`; `--smoke-table-resize <colid>:<delta>` raises the grip drag events and prints `RESIZE=<id>:<before>-><after>`; the report also prints `SORTSTATE=<id>:<asc|desc>` for restart-persistence checks.
- Latest build is green with 4 pre-existing nullable warnings: CS8604 at `MainWindow.xaml.cs:1708` and `:1714`; CS8625 at `:2175` (two).
- The app must be stopped before rebuilding because the running process locks the output DLL.
- Real data lives in `C:\Users\Akash\AppData\Local\Gannet\downloads.json`; do not remove or rewrite those rows during UI tests.
- Settings test state: `ShowTipsOnStartup=false`, `NextTipIndex=3`, geometry `393,181,1135,719`, `WindowMaximized=false`, `ScheduleDailyEnabled=false`, `ScheduleDailyTime=""`.

## 8. Evidence

- `re/idm-ui/main.png`: IDM main-window reference.
- `re/idm-ui/main-v5.png`: latest Gannet main-window capture after all fixes.
- `re/idm-ui/settings-v5-*.png`, `settings-v6-*.png`: settings tab captures.
- `re/idm-ui/categories-v2.png`: category manager after the General-summary fix.
- `re/idm-ui/options-general.png`, `options-Proxy.png`, `options-Downloads.png`, `options-tabrects.json`: IDM settings references.
- `C:\Users\Akash\AppData\Local\Temp\opencode\test-gannet-settings-functional.ps1`: 18-check settings suite.
- `C:\Users\Akash\AppData\Local\Temp\opencode\test-gannet-categories.ps1`: category manager test.
- `C:\Users\Akash\AppData\Local\Temp\opencode\test-gannet-invalid-daily.ps1`: daily-time validation test.
- `C:\Users\Akash\AppData\Local\Temp\opencode\verify-gannet-settings-tabs-v6.ps1`: settings tab capture helper.
- `C:\Users\Akash\AppData\Local\Temp\opencode\capture-gannet-main-outer.ps1`: main-window outer capture helper.
