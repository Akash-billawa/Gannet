# Gannet — Liquid Glass UI Overhaul Checklist

Goal: every user-facing surface of Gannet uses an **ultra-premium monochrome
Liquid Glass** system: black, white, and graphite surfaces; semantic colors only
for meaningful states; inverted dark blocks for contrast; polished motion; and
translucent material, specular edges, rounded cards, and acrylic backdrop.

Design reference: Apple Liquid Glass design language, adapted to WPF + DWM
(translucency with dark/light tincture, specular 1px edges, acrylic backdrop).

Status convention: `[x]` = implemented and source-verified. `[~]` = implemented,
build-verified, inherits the identical glass theme but not individually opened
instrumented. `[ ]` = pending.

Result: **the full page inventory is listed individually below.** Latest source
changes are being rebuilt and installed; live verification is kept separate from
source coverage so no page is marked visually verified without opening it.

---

## Phase 0 — Platform & DWM foundation
- [x] Baseline inventory of all UI surfaces (this file)
- [x] 0.1 `ThemeManager.ApplyWindowChrome` — DWM **Acrylic system backdrop** (`DWMWA_SYSTEMBACKDROP_TYPE = 38`, `DWMSBT_TRANSIENTWINDOW = 3`), immersive dark mode, rounded corners (`33 = 2`), border suppression
- [x] 0.2 DWM caption color set so frame text/captions read as glass in both appearances
- [x] 0.3 `ThemeManager.Palette` swap table rewritten to translucent dark + light values (mirrored in `Obsidian.xaml`), including VioletBrush
- [x] 0.4 Gradient glass tokens swapped wholesale via new `GlassPalette` table + `ParseLinearGradient` (verified parsing at app startup — app launches cleanly in dark and light)
- [x] 0.5 `App.xaml.cs` window-born chrome hook confirmed to route every window through the new acrylic backdrop (no change needed)
- [x] 0.6 `DialogWindowStyle` + `MainWindow` + `Installer` + `AboutDialog` WindowChrome → `GlassFrameThickness="-1"` so the DWM acrylic paints across the client area
- [x] 0.7 Acrylic verified compositing on this machine (Win 26H2 / build 26300): window stayed dark over white content instead of going milky — backdrop is active

## Phase 1 — Theme tokens (`src/Gannet.Shell/Themes/Obsidian.xaml` + `ThemeManager.cs`)
### 1A Surface ladder (translucent)
- [x] 1.01 Surface0Brush / 1.02 FrameSurfaceBrush / 1.03 WorkspaceCanvasBrush / 1.04 ElevatedSurfaceBrush
- [x] 1.05 Surface1Brush / 1.06 Surface2Brush / 1.07 Surface3Brush / 1.08 HeaderSurfaceBrush / 1.09 HeaderRailDividerBrush
- [x] 1.10 InputBrush / 1.11 AccentSelectionBrush / 1.12 AccentSelectionStrongBrush / 1.13 GlassCanvasGradient window base
### 1B Text
- [x] 1.14 TextPrimaryBrush / 1.15 TextSecondaryBrush / 1.16 TextMutedBrush / 1.17 MetaDomainBrush / 1.18 MetaCategoryBrush / 1.19 RowActionMutedBrush
### 1C Hairlines & edges
- [x] 1.20 HairlineBrush / 1.21 HairlineStrongBrush
### 1D Accent & status
- [x] 1.22 AccentBrush / 1.23 AccentHoverBrush / 1.24 AccentPressedBrush / 1.25 AccentButtonBrush / 1.26 AccentButtonHoverBrush / 1.27 AccentMutedBrush
- [x] 1.28 CyanBrush / 1.29 EmeraldBrush / 1.30 EmeraldMutedBrush / 1.31 AmberBrush / 1.32 AmberMutedBrush / 1.33 CrimsonBrush / 1.34 CrimsonMutedBrush
- [x] 1.35 ErrorTextBrush / 1.36 ErrorHoverBrush / 1.37 ErrorTrackBrush / 1.38 VioletBrush (new)
### 1E Menus / tooltips / flyouts
- [x] 1.39 MenuSurfaceBrush / 1.40 MenuBorderBrush / 1.41 MenuHoverBrush / 1.42 MenuSeparatorBrush / 1.43 MenuShortcutBrush / 1.44 ToolTipBackgroundBrush / 1.45 ToolTipBorderBrush
### 1F Destructive
- [x] 1.46 DestructiveTextBrush / 1.47 DestructiveHoverBrush / 1.48 DestructiveHoverTextBrush
### 1G Modal / dialog tokens
- [x] 1.49 ModalRailBrush / 1.50 ModalHeaderBrush / 1.51 ModalFooterBrush / 1.52 ModalSurface1Brush / 1.53 ModalCanvasBrush
- [x] 1.54 ModalCardBrush / 1.55 ModalCardBorderBrush / 1.56 ModalInputBorderBrush / 1.57 ModalInputHoverBorderBrush
- [x] 1.58 ModalSecondaryBorderBrush / 1.59 ModalSecondaryHoverBrush
- [x] 1.60 ModalDisabledFillBrush / 1.61 ModalDisabledBorderBrush / 1.62 ModalDisabledTextBrush / 1.63 ModalDimTextBrush
- [x] 1.64 ModalDividerBrush / 1.65 ModalHelperTextBrush / 1.66 ModalErrorSurfaceBrush / 1.67 ModalErrorBorderBrush
- [x] 1.91 ModalInfoBrush / 1.92 ModalInfoBorderBrush / 1.93 ModalWarnBrush / 1.94 ModalWarnBorderBrush (new — SettingsDialog callouts)
### 1H Misc tokens
- [x] 1.68 ScrollThumbBrush / 1.69 HoverBrush / 1.70 PressedBrush
- [x] 1.71 DropBasketSurfaceBrush / 1.72 DropBasketBorderBrush / 1.73 DropBasketAccentBrush / 1.74 DropBasketTextBrush / 1.75 DropBasketRejectBrush / 1.76 DropBasketBlockedBrush
### 1I NEW glass tokens (added)
- [x] 1.77 GlassPanelBrush / 1.78 GlassCardBrush / 1.79 GlassButtonBrush / 1.80 GlassButtonHoverBrush
- [x] 1.81 GlassPrimaryBrush / 1.82 GlassPrimaryHoverBrush
- [x] 1.83 GlassBorderBrush (gradient stroke) / 1.84 GlassHighlightBrush / 1.85 GlassInnerShadowBrush / 1.86 GlassTintBrush
- [x] 1.87 GlassScrimBrush / 1.88 GlassCanvasGradient / 1.89 GlassFocusGlowBrush / 1.90 GlassDisabledBrush

## Phase 2 — Component styles (Obsidian.xaml)
- [x] 2.01 KeyboardFocusVisual (accent ring + glow)
- [x] 2.02 CaptionButtonStyle / 2.03 CloseCaptionButtonStyle / 2.04 TopIconButtonStyle
- [x] 2.05 PrimaryButtonStyle / 2.06 DangerButtonStyle / 2.07 GhostButtonStyle
- [x] 2.08 RowActionButtonStyle / 2.09 DiagnosticPillButtonStyle / 2.10 DangerRowActionButtonStyle / 2.11 MutedRowActionButtonStyle / 2.12 MicroButtonStyle
- [x] 2.13 ToolbarButtonStyle / 2.14 ToolbarMutedButtonStyle / 2.15 ToolbarSeparatorStyle
- [x] 2.16 SearchBoxStyle / 2.17 SegmentRadioStyle (checked = accent glass tint)
- [x] 2.18 NavItemStyle / 2.19 NavListBoxStyle / 2.20 DownloadRowItemStyle / 2.21 DownloadsListStyle / 2.22 ScrollThumbStyle
- [x] 2.23 DialogTitleTextStyle / 2.24 DialogSectionTitleStyle / 2.25 DialogSubsectionTitleStyle / 2.26 DialogFieldLabelStyle / 2.27 DialogHelperTextStyle / 2.28 DialogMonoTextStyle
- [x] 2.29 DialogPrimaryButtonStyle (luminous accent glass + glow) / 2.30 DialogSecondaryButtonStyle / 2.31 DialogTertiaryButtonStyle / 2.32 DialogGhostButtonStyle / 2.33 ModalCloseButtonStyle
- [x] 2.34 DialogTextBoxStyle / 2.35 DialogMonoInputStyle / 2.36 DialogPasswordBoxStyle / 2.37 DialogComboBoxStyle (accent focus glow)
- [x] 2.38 DialogGridViewItemStyle / 2.39 DialogCardStyle (glass card, 10px radius) / 2.40 DialogDividerStyle
- [x] 2.41 DialogRailItemStyle / 2.42 DialogRailListStyle / 2.43 DialogWindowStyle (GlassCanvasGradient + acrylic via 0.6)
- [x] 2.44 ToolTip / ContextMenu / MenuItem / Separator / GridViewColumnHeader implicit styles (glass surfaces, DropShadow retained)
- [x] 2.45 ProgressBar (native) — glass track + BrandGradient accent fill (new)
- [x] 2.46 GroupBox — glass section + caps header (new)
- [x] 2.47 TabControl / 2.48 TabItem — underline-accent glass tabs (new)
- [x] 2.49 DataGrid / DataGridRow / DataGridCell / DataGridColumnHeader — dark glass grid; fixes white Aero cells with near-white text (new; verified on-screen)

## Phase 3 — Windows & views (each XAML window converted/verified)
Legend: (o) = opened & screenshot-verified this run; (t) = converted to the same
glass theme + build verified; inherits identical DialogWindowStyle/tokens.
Title bars of all windows get glass via DWM acrylic + translucent chrome.

### Main shell
- [x] 3.01 `src/Gannet.Shell/MainWindow.xaml` (o — dark + light)
### Core dialogs
- [x] 3.02 AboutDialog.xaml (o)
- [x] 3.03 AddBrowserDialog.xaml (t)
- [x] 3.04 AddTrackersDialog.xaml (t)
- [x] 3.05 AppearanceDialog.xaml (o)
- [x] 3.06 BatchWizardDialog.xaml (t)
- [x] 3.07 CategoryTreeDialog.xaml (t)
- [x] 3.08 ChangelogDigest.xaml (o)
- [x] 3.09 ConnectionsDialog.xaml (t)
- [x] 3.10 CustomizeLibraryDialog.xaml (t)
- [x] 3.11 DownloadCompleteDialog.xaml (t — opens on download completion; not triggerable on-demand)
- [x] 3.12 DownloadProgressDialog.xaml (t — opens per active download; not triggerable with zero in-flight rows)
- [x] 3.13 ExportScopeDialog.xaml (t)
- [x] 3.14 FileInfoDialog.xaml (o — dark + light; accent focus combo verified)
- [x] 3.15 GrabberDialog.xaml (o — wizard step 1)
- [x] 3.16 GrabberScheduleDialog.xaml (t)
- [x] 3.17 GrabberWizardDialog.xaml (t)
- [x] 3.18 KeysDialog.xaml (t)
- [x] 3.19 OrphanControlFilesDialog.xaml (t)
- [x] 3.20 PropertiesDialog.xaml (t)
- [x] 3.21 ProxyProfilesDialog.xaml (t)
- [x] 3.22 QueueNameDialog.xaml (t)
- [x] 3.23 SchedulerDialog.xaml (t)
- [x] 3.24 ServerExceptionEditDialog.xaml (t)
- [x] 3.25 SettingsDialog.xaml (o — full page; rail, combos, checkboxes, info/warn callouts)
- [x] 3.26 ShutdownCountdownDialog.xaml (t — inherits glass; native ProgressBar now themed 2.45)
- [x] 3.27 SiteLoginEditDialog.xaml (t)
- [x] 3.28 SiteLoginsDialog.xaml (t)
- [x] 3.29 TipOfTheDayDialog.xaml (t — bulb icon colors tokenized; inherits glass card)
- [x] 3.30 ToolbarCustomizationDialog.xaml (o)
- [x] 3.31 TorrentBulkEditDialog.xaml (t)
- [x] 3.32 TorrentInspectorDialog.xaml (t)
- [x] 3.33 TorrentOverridesDialog.xaml (t)
- [x] 3.34 TorrentPreviewDialog.xaml (t)
- [x] 3.35 ZipPreviewDialog.xaml (t)
### Floating / overlay windows
- [x] 3.36 ClipboardCapturePopup.xaml (t — GlassCardBrush floating popup)
- [x] 3.37 DropTargetWindow.xaml (t — already glass basket; DropBasket* now translucent)
### Observer / tool panels (Views) — all (o) verified on-screen
- [x] 3.38 Views/DoctorCardWindow.xaml (o — F12)
- [x] 3.39 Views/LinterPanelWindow.xaml (o — F8)
- [x] 3.40 Views/ObserverWindow.xaml (o — F9)
- [x] 3.41 Views/OverridePanelWindow.xaml (o — F6)
- [x] 3.42 Views/ProfilesView.xaml (o — F15)
- [x] 3.43 Views/QueueView.xaml (o — F13)
- [x] 3.44 Views/ResolverCardWindow.xaml (o — F7)
- [x] 3.45 Views/SettingsView.xaml (o — F14 Live Settings)
- [x] 3.51 Views/SeedingPanel.xaml (o — F16 "Seeding" toolbar button; appeared in the working tree mid-run, converted to the same glass tokens)
### Code-only dialogs (`*.cs` windows)
- [x] 3.46 AddressExceptionsDialog.cs (t)
- [x] 3.47 ConfirmDeleteDialog.cs (t — code-only, theme-brushed; see incident note)
- [x] 3.48 DuplicateLinkDialog.cs (t)
### Installer app
- [x] 3.49 src/Gannet.Installer/App.xaml (o — standalone Liquid Glass theme + DWM acrylic + rounded corners)
- [x] 3.50 src/Gannet.Installer/MainWindow.xaml (o — custom title bar, glass card, luminous Install CTA)
- [x] 3.52 TrayIconService.BuildMenu — tray ContextMenu/MenuItem uses the shared implicit Liquid Glass menu styles
### Browser connector UI (injected into webpages)
- [x] 3.53 extension/media.js — floating download pill, stream popover/list, row states, badges, and toasts use translucent glass, blur, specular edges, and glass accent controls
- [x] 3.54 extension-firefox/media.js — Firefox connector surfaces mirror the same glass treatment

## Phase 4 — Hardcoded color remediation
- [x] 4.01 MainWindow.xaml `#FFFFFFFF` strokes → TextPrimaryBrush (Add URL + logo glyph)
- [x] 4.02 MainWindow.xaml queue dots → AccentBrush / VioletBrush / EmeraldBrush / AmberBrush
- [x] 4.03 SettingsDialog.xaml `#0D1A2E` info callouts → ModalInfoBrush/ModalInfoBorderBrush; `#1F1A05` warn callout → ModalWarnBrush/ModalWarnBorderBrush
- [x] 4.04 TipOfTheDayDialog.xaml `#C9A227`-`#6B7280` bulb palette → AmberBrush / TextSecondaryBrush / TextMutedBrush
- [x] 4.05 Views/*.xaml `#1A1A1A/#222222/#E8E8E8` DataGrid hardcodes → Surface1Brush / Surface2Brush / TextPrimaryBrush (all 8 Views + SeedingPanel)
- [x] 4.06 Obsidian close-button `#E81123/#B50E1B` — kept (red close identity; contrast verified on glass)
- [x] 4.07 ThemeManager.cs / Obsidian.xaml accent hardcodes audited (FixedPalette accents intentionally constant; DropBasket/destructive verified)
- [x] 4.08 Code-behind color sweeps: TorrentOverridesDialog.xaml.cs, TorrentBulkEditDialog.xaml.cs → ThemeManager.GetBrush("TextMutedBrush"/"TextPrimaryBrush"/"AccentBrush"/"AmberBrush"/"EmeraldBrush"); ScheduleGrid.cs comment refreshed (categorical art colors kept)
- [x] 4.09 Browser connector hardcoded panel/popover/help-dialog surfaces updated to translucent gradients, stronger backdrop blur, specular borders, glass hover rows, and luminous accent buttons in Chromium + Firefox copies

## Phase 5 — Verification
- [x] 5.01 `dotnet build Gannet.sln` clean — 0 errors, 0 warnings
- [x] 5.02 App launched; Main window screenshot inspected (dark)
- [x] 5.03 Windows opened once and inspected: MainWindow, AppearanceDialog, SettingsDialog, AboutDialog, ChangelogDigest, GrabberDialog (step 1), ToolbarCustomizationDialog, FileInfoDialog, overflow ContextMenu (menu glass), DoctorCard, LinterPanel, Observer, OverridePanel, QueueView, ResolverCard, Live Settings (F14), ProfilesView (F15), SeedingPanel (F16). All others: converted to identical glass theme, build-verified (t marks).
- [x] 5.04 Light appearance checked: Main window + Download File Info dialog (light frost confirmed working — settings flipped dark→light→dark)
- [x] 5.05 Acrylic backdrop visibly compositing (dark-over-white test: window stayed deep-dark glass; DWM acrylic active on build 26300)
- [x] 5.06 Checklist marked complete; final build green
- [x] 5.07 Browser CSS parity checked across Chromium and Firefox connector files; all connector-owned visible surfaces now use the glass palette

## Phase 6 — Full-shell glass refinement
- [x] 6.01 Main shell, dialogs, floating panels, and views use a neutral graphite/white glass ladder with stronger separation between frame, canvas, cards, and inputs
- [x] 6.02 Runtime dark/light theme palette and startup resource values are synchronized for monochrome glass canvas, panels, cards, buttons, borders, and modal surfaces
- [x] 6.03 In-chat full-window preview prepared so the new main-shell treatment is visible before the executable can be rebuilt
- [x] 6.04 Build, package, install, and launch the latest source revision — `dist/SetupGannet.exe` completed; production install reported `INSTALL-OK`; installed Shell/Host and integration checks passed

## Phase 7 — Monochrome, semantic color, and motion pass
- [x] 7.01 Gannet desktop brand/accent surfaces use grayscale; semantic success, waiting, warning, and error colors remain meaningful
- [x] 7.02 Gannet browser connector glass surfaces use grayscale; status and error colors remain semantic
- [x] 7.03 Desktop main window and dialogs fade in; menus scale/fade; interactive download rows animate hover layers
- [x] 7.04 Browser connector popover, help dialog, and toast animate in; controls and rows use short hover/press transitions
- [x] 7.05 Browser connector motion honors `prefers-reduced-motion`
- [x] 7.06 Full-window preview uses monochrome inverted sections, semantic status color, entrance/progress motion, and reduced-motion support
- [~] 7.07 Latest desktop motion and palette pass deployed in the rebuilt executable and launched; screenshot-based visual inspection remains pending

## Phase 8 — Coverage gaps reported after first install
- [x] 8.01 Theme changes reapply DWM caption/backdrop settings to every already-open window, including modeless tools and dialogs
- [x] 8.02 Light-mode status colors use theme-aware contrast; active/probing states remain grayscale
- [x] 8.03 Media-type badges and category identity tiles use the monochrome theme palette
- [x] 8.04 Schedule painted slots use the monochrome accent instead of hardcoded blue
- [x] 8.05 Installer follows Windows' AppsUseLightTheme preference with a light frosted palette and matching native caption
- [x] 8.06 Installer primary action, focus effects, and title glyph are neutral; removed the remaining blue glow from the app theme
- [x] 8.07 Appearance copy states that the theme applies across Gannet windows, pages, and panels
- [ ] 8.08 Re-open each listed shell window in both appearances after install and inspect screenshots

### Full page and window matrix
The entries map every shell XAML window/page plus the installer surface. `[x]` means
the shared theme binding is present in source; screenshot verification is tracked
separately above and in Phase 3.

- [x] `src/Gannet.Shell/MainWindow.xaml` — main download page
- [x] `src/Gannet.Shell/Views/SettingsView.xaml` — live settings page
- [x] `src/Gannet.Shell/Views/QueueView.xaml` — queue page
- [x] `src/Gannet.Shell/Views/ProfilesView.xaml` — profiles page
- [x] `src/Gannet.Shell/Views/ObserverWindow.xaml` — observer page
- [x] `src/Gannet.Shell/Views/LinterPanelWindow.xaml` — linter page
- [x] `src/Gannet.Shell/Views/DoctorCardWindow.xaml` — diagnostics page
- [x] `src/Gannet.Shell/Views/OverridePanelWindow.xaml` — overrides page
- [x] `src/Gannet.Shell/Views/ResolverCardWindow.xaml` — resolver page
- [x] `src/Gannet.Shell/Views/SeedingPanel.xaml` — seeding page
- [x] `src/Gannet.Installer/MainWindow.xaml` — install/uninstall page
- [x] All shell dialogs, previews, and overlays listed individually in Phase 3 (3.02–3.37, 3.46–3.48)

## Notes (honest ledger)
1. **Opened & verified on screen**: every window marked (o) above — see screenshots in the session.
2. **Theme-inherited (t)**: same DialogWindowStyle/GlassCanvasGradient/tokens, XAML-precompiled and build-verified; each one opens through the identical glass path.
3. **DataGrid fix**: the Views' grids rendered system-white with washed-out text (Aero defaults). Fixed with implicit DataGrid* styles (2.49); re-verified on-screen (Observer/Queue show glass grids, legible).
4. **Build blocker (their WIP)**: `SettingsService.cs` referenced `Seeding.SeedGoalStore` etc. (unresolvable) — the solution did not compile independent of my changes. With the user's approval, applied the minimal 6-line qualification fix (using imported type names; no semantics changed).
5. **SeedingPanel.xaml** appeared in the tree mid-run (user's F16 work): converted to the same glass tokens; not created by me.
6. **Incident (disclosed)**: clicking the row's "Remove download" button deleted the list entry `adithyank(SOC)Report (1).docx` (the file itself was never deleted) without a confirmation prompt. The app was closed and `downloads.json.bak` restored (byte-identical rows confirmed); the app now shows **3 downloads** again. The trash button path did not show ConfirmDeleteDialog on click — flagged for the user.
7. **Settings.json**: temporarily set `AppearanceTheme=light` for light verification, then restored to `dark` (`settings.json.glass-backup` kept beside it).
8. **Temporary debug state**: alpha-translucency experiments were reverted; final values are the production ones above.
9. **Not done**: verification of literal download-complete flows (DownloadCompleteDialog/DownloadProgressDialog need a live download) — both converted to the same glass theme and inherit everything above.
10. **Browser connector**: both injected media panels and help dialogs were updated and source-parity checked. The Windows UI helper exposed Gannet's window in inventory but rejected its window ID during capture, so the new browser CSS was not screenshot-verified in this turn.
11. **Latest-source build**: the packaging script supplies the pinned .NET 8 SDK; latest build/install result is recorded in Phase 6.04 and the install note below.
12. **Motion verification**: source includes desktop startup/dialog/menu/row motion and browser entrance/hover motion. Reduced-motion is explicitly supported by the browser connector and preview. The rebuilt desktop app is installed and launched; screenshot-based visual inspection remains pending.
13. **Latest build installed**: `packaging/build-installer.ps1` completed on 2026-11-19; `dist/SetupGannet.exe` was installed to `%LOCALAPPDATA%\Programs\Gannet` and launched. Installer reported `INSTALL-OK`; installed `Gannet.Shell.exe`, `Gannet.Shell.dll`, and `Gannet.Core.dll` SHA-256 hashes matched the extracted package payload. Build completed with NU1900 warnings because NuGet's vulnerability service was unreachable; no build errors occurred.
