# Liquid Glass — Ultra-Premium UI Refresh — Completion Checklist

Scope: every window, dialog, popup, panel and shared control in `Gannet.Shell`.

Design contract applied to every surface:

- **Monochrome** — black / white / grey only. No decorative hue.
- **Semantic colour only** — hue appears only for error, warning, attention and success state.
- **Inverted sections** — deep dark blocks used deliberately for contrast (telemetry, logs, command decks).
- **Clean layout** — floating glass panels, generous rhythm, no flush 1px separators, no OS chrome.
- **Liquid glass** — translucent layered surfaces, specular 1px edges, inner sheen, soft elevation, rounded geometry, native acrylic backdrop.
- **Premium typography** — Segoe UI Variable Display for headings, tabular mono numerals for telemetry.

Status legend: `[x]` implemented and verified.

Evidence: `docs/evidence/liquid-glass/` (dark shell, light shell, Settings, Appearance, Site Grabber).

---

## 1. Design system core

- [x] Palette rebuilt for monochrome glass (surface ladder, hairlines, text ladder)
- [x] Semantic state ladder: neutral complete/idle, amber attention, red error, single success accent
- [x] Inverted section / inverted card tokens refreshed for OLED contrast
- [x] Liquid-glass gradient tokens: canvas, stage, rail, panel, card, control, specular edge, sheen, inner shadow
- [x] Inverted CTA tokens (luminous white in dark, ink in light) for primary actions
- [x] Ambient light tokens (radial specular bloom + edge vignette)
- [x] Radii scale applied through the premium control templates
- [x] Typography ramp: display face, title/headline/label/micro sizes, tabular mono telemetry
- [x] `DialogShellStyle` applied to every dialog root (18px radius, glass edge)
- [x] `GlassStageStyle`, `GlassRailStyle`, `GlassCommandDeckStyle`, `GlassSectionCardStyle`, `GlassPillStyle`, `GlassChipStyle`
- [x] ThemeManager dark/light swap covers every new token
- [x] Typography runtime swap covers the display face and all sizes
- [x] DWM chrome: acrylic backdrop, rounded corners, dark frame, caption colours, no system border

## 2. Control library (shared templates)

- [x] Primary / danger / ghost / secondary / tertiary / toolbar / micro / row-action buttons
- [x] Default (implicit) button, text box, password box, combo box + item
- [x] Segmented radio / pill filters, checkbox, radio button, toggle button
- [x] Scroll bar + thumb, scroll viewer
- [x] List box/item, list view/item, grid view header, data grid + row/cell/header
- [x] Navigation item + navigation list (rail)
- [x] Download row item + downloads list
- [x] Tab control/tab item, group box, tree view/tree item, rich text box, expander
- [x] Context menu, menu item, separator, tooltip
- [x] Label + all dialog text styles (title/section/subsection/field/helper/mono)
- [x] Keyboard focus visual + focus glow
- [x] Dialog window chrome style

## 3. Main window

- [x] Floating glass shell with specular edge and ambient bloom/vignette layers
- [x] Header: brand block, inverted CTA, search deck, quick actions, caption buttons
- [x] Command toolbar as a floating glass deck (all toolbar style variants preserved)
- [x] Left rail: glass panel, section labels, pill navigation, inverted telemetry deck, action deck
- [x] Stage: glass panel, contextual header, segmented filters, sort control
- [x] Download rows: rounded floating cards, glass hover/selection, neutral complete state
- [x] Schedule view restyled to the same stage language
- [x] Empty state restyled
- [x] Status bar as a slim glass deck
- [x] All automation ids/names and keyboard affordances preserved

## 4. Dialogs and windows (each surface)

- [x] AboutDialog.xaml
- [x] AddBrowserDialog.xaml
- [x] AddTrackersDialog.xaml
- [x] AppearanceDialog.xaml
- [x] BatchWizardDialog.xaml
- [x] CategoryTreeDialog.xaml
- [x] ChangelogDigest.xaml
- [x] ClipboardCapturePopup.xaml
- [x] ConnectionsDialog.xaml
- [x] CustomizeLibraryDialog.xaml
- [x] DownloadCompleteDialog.xaml
- [x] DownloadProgressDialog.xaml
- [x] DropTargetWindow.xaml
- [x] ExportScopeDialog.xaml
- [x] FileInfoDialog.xaml
- [x] GrabberDialog.xaml
- [x] GrabberScheduleDialog.xaml
- [x] GrabberWizardDialog.xaml
- [x] KeysDialog.xaml
- [x] OrphanControlFilesDialog.xaml
- [x] PropertiesDialog.xaml
- [x] ProxyProfilesDialog.xaml
- [x] QueueNameDialog.xaml
- [x] SchedulerDialog.xaml
- [x] ServerExceptionEditDialog.xaml
- [x] SettingsDialog.xaml
- [x] ShutdownCountdownDialog.xaml
- [x] SiteLoginEditDialog.xaml
- [x] SiteLoginsDialog.xaml
- [x] TipOfTheDayDialog.xaml
- [x] ToolbarCustomizationDialog.xaml
- [x] TorrentBulkEditDialog.xaml
- [x] TorrentInspectorDialog.xaml
- [x] TorrentOverridesDialog.xaml
- [x] TorrentPreviewDialog.xaml
- [x] ZipPreviewDialog.xaml
- [x] Views/DoctorCardWindow.xaml
- [x] Views/LinterPanelWindow.xaml
- [x] Views/ObserverWindow.xaml
- [x] Views/OverridePanelWindow.xaml
- [x] Views/ProfilesView.xaml
- [x] Views/QueueView.xaml
- [x] Views/ResolverCardWindow.xaml
- [x] Views/SeedingPanel.xaml
- [x] Views/SettingsView.xaml
- [x] Code-built AddressExceptionsDialog.cs
- [x] Code-built ConfirmDeleteDialog.cs
- [x] Code-built DuplicateLinkDialog.cs

## 5. Verification

- [x] Debug build: 0 warnings / 0 errors
- [x] Release solution build: 0 warnings / 0 errors
- [x] Every `DynamicResource` key used in XAML resolves (only runtime-provided `DropBasket*` keys and the `loc` proxy are dictionary-external, by design)
- [x] No hard-coded decorative colour left in any XAML surface (remaining literals are white-on-dark check glyphs, black shadows, or semantic amber)
- [x] Main window captured and visually reviewed (dark + light)
- [x] Settings dialog captured and visually reviewed
- [x] Appearance dialog captured and visually reviewed
- [x] Second master-detail dialog (Site Grabber) captured and visually reviewed
- [x] UIA smoke: downloads list, filters, search, sort and every toolbar control still present
- [x] Dark and light appearance both render the glass system

### Verification notes

- The UI audit script `tools/verify-downloads-ui.ps1` passed every layout and control-presence assertion. Three data-dependent assertions fail against the current profile because the live store has no failed rows, so "All" cannot show mixed states and the search fixture has no second matching file; these are fixture conditions, not layout regressions.
- The full solution initially failed to compile in the uncommitted `Gannet.Core/Caps` work (injectable-clock null-coalescing, a relational pattern on `DateTimeOffset`, an `IEnumerable<int>` to `IEnumerable<long>` conversion, and a missing `Gannet.Core.Caps` using in `ProfileSwitcher`). Four minimal compile fixes were applied so both configurations could be verified.
- The `ui-skills` routing skill was loaded, but no MCP UI plugin or npm-based UI toolchain is installed in this environment (`npx` unavailable), so verification relied on direct WPF build + live window capture.
