# Gannet UI style guide

Reference surface: the Gannet main window. Tokens are recorded from the current implementation, not redesigned.

## 1. Source map

| Concern | Source of truth |
|---|---|
| Brushes, type sizes, control styles | `src/Gannet.Shell/Themes/Obsidian.xaml` |
| Dark/light palettes, glass gradients, fixed accents | `src/Gannet.Shell/ThemeManager.cs` |
| Custom window frame (40 px caption) | `DialogWindowStyle` in `Obsidian.xaml:2442` |
| App-level merge | `src/Gannet.Shell/App.xaml` merges `Themes/Obsidian.xaml` |
| Icons / logo / voice | `docs/BRAND.md` (complements, does not replace, this guide) |
| DPI declaration | `src/Gannet.Shell/app.manifest` (`PerMonitorV2`) |

## 2. Theme architecture

- `ThemeManager.Apply(theme)` swaps two dictionaries at runtime:
  - `Palette` — solid brushes (surfaces, text, semantic states, modal, menu).
  - `GlassPalette` — linear/radial gradients (canvas, panels, buttons, CTA, bloom, vignette).
  - `FixedPalette` — accent brushes identical in both appearances.
- XAML consumes brushes with `{DynamicResource ...}` so an open window updates live.
- `ThemeManager.ApplyWindowChrome` applies DWM immersive dark mode, Mica/Acrylic backdrop (Windows 11), caption colors, rounded corners, and suppresses the native border.
- `SetTypography(family, size)` rewrites `UiFontFamily`, `UiDisplayFontFamily`, and the derived `Ui*Size` tokens at runtime.
- `DialogWindowStyle` is the shared frame for XAML dialogs: `WindowStyle=None`, `ResizeMode=NoResize`, `ShowInTaskbar=False`, 40 px `WindowChrome.CaptionHeight`, `UseAeroCaptionButtons=False`, glass canvas, UI font, layout rounding, pixel snapping, `TextFormattingMode=Display`.

## 3. Color tokens

### Core surfaces, hairline, and text

| Token | Dark | Light |
|---|---|---|
| `Surface0Brush` | `#FF000000` | `#F4F6F7F9` |
| `FrameSurfaceBrush` | `#FF000000` | `#F2F4F5F7` |
| `WorkspaceCanvasBrush` | `#FF000000` | `#F2F3F5F6` |
| `ElevatedSurfaceBrush` | `#FF000000` | `#FFFFFFFF` |
| `Surface1Brush` | `#FF000000` | `#FAFFFFFF` |
| `Surface2Brush` | `#FF000000` | `#F2EFF1F3` |
| `Surface3Brush` | `#FF000000` | `#F7FFFFFF` |
| `HeaderSurfaceBrush` | `#FF000000` | `#FAFFFFFF` |
| `HairlineBrush` | `#2EFFFFFF` | `#14000000` |
| `HairlineStrongBrush` | `#44FFFFFF` | `#1F000000` |
| `TextPrimaryBrush` | `#FFFFFFFF` | `#FF0D0F13` |
| `TextSecondaryBrush` | `#FFA9B1BD` | `#FF525B67` |
| `TextMutedBrush` | `#FF77808D` | `#FF6B7480` |
| `MetaDomainBrush` | `#FF828B98` | `#FF5F6874` |
| `MetaCategoryBrush` | `#FFA9B1BD` | `#FF414A56` |
| `InputBrush` | `#FF000000` | `#EAF1F3F6` |
| `HoverBrush` | `#14FFFFFF` | `#08000000` |
| `PressedBrush` | `#24FFFFFF` | `#14000000` |
| `RowActionMutedBrush` | `#FF828B98` | `#FF5F6874` |

### Semantic states (color is reserved for attention)

| Token | Dark | Light |
|---|---|---|
| `RunningStateBrush` | `#FFFFFFFF` | `#FF0E1014` |
| `RunningTintBrush` | `#1FFFFFFF` | `#14000000` |
| `ProbingStateBrush` | `#FF9FA8B5` | `#FF5B6472` |
| `ProbingTintBrush` | `#1A9FA8B5` | `#145B6472` |
| `PausedStateBrush` | `#FFE7B45C` | `#FF8A5A00` |
| `PausedTintBrush` | `#1FE7B45C` | `#188A5A00` |
| `CompleteStateBrush` | `#FFC9CFD8` | `#FF424A55` |
| `CompleteTintBrush` | `#14C9CFD8` | `#12424A55` |
| `ErrorStateBrush` | `#FFF17A82` | `#FFC42131` |
| `ErrorTintBrush` | `#22F17A82` | `#18C42131` |
| `StalledStateBrush` | `#FFF2A93A` | `#FF8F5400` |
| `StalledTintBrush` | `#22F2A93A` | `#188F5400` |
| `MutedStateBrush` | `#FF8A93A0` | `#FF5E6774` |
| `MutedTintBrush` | `#188A93A0` | `#145E6774` |

### Child-window / modal surfaces

| Token | Dark | Light |
|---|---|---|
| `ModalRailBrush` | `#FF000000` | `#EBEEF0F3` |
| `ModalHeaderBrush` | `#FF000000` | `#F8FFFFFF` |
| `ModalFooterBrush` | `#FF000000` | `#F8FFFFFF` |
| `ModalSurface1Brush` | `#FF000000` | `#FAFFFFFF` |
| `ModalCanvasBrush` | `#FF000000` | `#EAF2F3F5` |
| `ModalCardBrush` | `#FF000000` | `#F4FFFFFF` |
| `ModalCardBorderBrush` | `#3DFFFFFF` | `#1A000000` |
| `ModalInputBorderBrush` | `#33FFFFFF` | `#1F000000` |
| `ModalInputHoverBorderBrush` | `#55FFFFFF` | `#33000000` |
| `ModalSecondaryBorderBrush` | `#3AFFFFFF` | `#1A000000` |
| `ModalSecondaryHoverBrush` | `#22FFFFFF` | `#ECE7E9EC` |
| `ModalDisabledFillBrush` | `#FF000000` | `#F2F1F3F8` |
| `ModalDisabledBorderBrush` | `#1AFFFFFF` | `#0D000000` |
| `ModalDisabledTextBrush` | `#FF6B7482` | `#FF94A3B8` |
| `ModalDimTextBrush` | `#4DFFFFFF` | `#4D000000` |
| `ModalDividerBrush` | `#24FFFFFF` | `#12000000` |
| `ModalHelperTextBrush` | `#FF828B98` | `#FF64748B` |

### Liquid-glass structure

| Token | Dark | Light |
|---|---|---|
| `GlassRailSurfaceBrush` | `#FF000000` | `#EFF4F5F7` |
| `GlassStageSurfaceBrush` | `#FF000000` | `#F0F6F7F9` |
| `GlassCommandDeckBrush` | `#FF000000` | `#F2FFFFFF` |
| `GlassRowHoverBrush` | `#10FFFFFF` | `#08000000` |
| `GlassRowSelectedBrush` | `#22FFFFFF` | `#0E000000` |
| `GlassNavSelectedBrush` | `#22FFFFFF` | `#10000000` |
| `GlassDividerBrush` | `#24FFFFFF` | `#0F000000` |
| `GlassSpecularBrush` | `#4AFFFFFF` | `#CCFFFFFF` |
| `GlassSubtleBorderBrush` | `#2EFFFFFF` | `#1FFFFFFF` |

### Menus, tooltips, destructive actions

| Token | Dark | Light |
|---|---|---|
| `MenuSurfaceBrush` | `#FA000000` | `#FCFFFFFF` |
| `MenuBorderBrush` | `#3DFFFFFF` | `#26000000` |
| `MenuHoverBrush` | `#24FFFFFF` | `#F1ECEDEF` |
| `MenuSeparatorBrush` | `#24FFFFFF` | `#12000000` |
| `MenuShortcutBrush` | `#FF7C8798` | `#FF64748B` |
| `DestructiveTextBrush` | `#FFF07178` | `#FFDC2626` |
| `DestructiveHoverBrush` | `#1FF07178` | `#1FF07178` |
| `DestructiveHoverTextBrush` | `#FFF7A8AC` | `#FFB91C1C` |
| `ToolTipBackgroundBrush` | `#FA000000` | `#FCFFFFFF` |
| `ToolTipBorderBrush` | `#3DFFFFFF` | `#26000000` |
| `ScrollThumbBrush` | `#5C6E7480` | `#7A8A9098` |

### CTA, mark, and drop basket

| Token | Dark | Light |
|---|---|---|
| `PrimaryCtaTextBrush` | `#FF0A0B0D` | `#FFFFFFFF` |
| `PrimaryCtaBorderBrush` | `#4DFFFFFF` | `#1A000000` |
| `PrimaryCtaPressedBrush` | `#FFD6DAE0` | `#FF34393F` |
| `AccentMarkBrush` | `#FFF4F6F8` | `#FF0E1014` |
| `DropBasketSurfaceBrush` | `#FA000000` | `#F0FFFFFF` |
| `DropBasketBorderBrush` | `#44FFFFFF` | `#26000000` |
| `DropBasketTextBrush` | `#FFF2F4F7` | `#FF0F172A` |
| `DropBasketRejectBrush` | `#FFF07178` | `#FFDC2626` |

### Schedule lanes

| Token | Dark | Light |
|---|---|---|
| `ScheduleMainLaneBrush` | `#FF3B82F6` | `#FF3B82F6` |
| `ScheduleSyncLaneBrush` | `#FFA78BFA` | `#FFA78BFA` |

### Fixed accents (both themes)

| Token | Value |
|---|---|
| `AccentBrush` | `#FFF2F4F7` |
| `AccentHoverBrush` | `#FFFFFFFF` |
| `AccentPressedBrush` | `#FFB9BFC8` |
| `AccentButtonBrush` | `#FF5A6068` |
| `AccentButtonHoverBrush` | `#FF71777F` |

### Brand / CTA gradients (GlassPalette)

| Token | Dark | Light |
|---|---|---|
| `GlassCanvasGradient` | black → black | `#FBFBFC` → `#F0E7E9EC` |
| `BrandWordmarkBrush` | `#FFFFFFFF` → `#FFD3D8DF` | `#FF0D0F13` → `#FF4A515B` |
| `PrimaryCtaBrush` | `#FFFFFFFF` → `#FFE4E7EB` | `#FF1C1F25` → `#FF0C0E12` |
| `PrimaryCtaHoverBrush` | `#FFFFFFFF` → `#FFF2F4F6` | `#FF2A2E35` → `#FF191C21` |
| `GlassButtonBrush` | black → black | `#F7FFFFFF` → `#DFFFFFFF` |
| `GlassBorderBrush` | `#66FFFFFF` → `#1CFFFFFF` | `#FFFFFFFF` → `#66858B93` |

> Full palette (100+ keys) is in `ThemeManager.cs`. Do not copy these hex values into windows; consume the resource key.

## 4. Typography

| Token | Default | Role |
|---|---:|---|
| `UiFontSize` | 13 | standard UI text |
| `UiMetaSize` | 11 | metadata / row secondary text |
| `UiTelemetrySize` | 12 | telemetry |
| `UiLabelSize` | 12 | labels |
| `UiMicroSize` | 10 | micro badges |
| `UiHeadlineSize` | 18 | headline |
| `UiTitleSize` | 21 | title |
| `UiDisplaySize` | 27 | display |

Families:

- `UiFontFamily`: `Segoe UI Variable Text, Segoe UI`
- `UiDisplayFontFamily`: `Segoe UI Variable Display, Segoe UI`
- `MonoFontFamily`: `Cascadia Mono, JetBrains Mono, Consolas`

Observed weights: Regular, Medium, SemiBold, Light (chevrons only). Primary dialog buttons are 12 px SemiBold; section titles 17 px SemiBold (display face); dialog title 13 px SemiBold; field labels 12.5 px.

**Token adoption is low.** Static scan of 76 Shell XAML files: 171 literal `FontSize` values across 20 distinct sizes; only `UiFontSize` (3 XAML uses), `UiMetaSize` (1), and `UiTitleSize` (1) are referenced. Five derived tokens (`UiTelemetrySize`, `UiLabelSize`, `UiMicroSize`, `UiHeadlineSize`, `UiDisplaySize`) have no XAML usage. Because `SetTypography` only updates resources, literal sizes do not follow the user's font-size setting.

## 5. Shape, spacing, and sizing

Observed canonical values (not a new scale; just the dominant values):

| Element | Value |
|---|---|
| Dialog caption height | 40 px (`DialogWindowStyle`); many tool-window content headers are 46 px |
| Download row token | `DownloadRowHeight` = 76 (runtime-adjustable); item style declares 86 and is overridden by the row grid |
| Dialog buttons | 34 px high; primary 16 px padding, secondary/tertiary 12 px, ghost 24 px |
| Toolbar buttons | 32 px; icon/caption buttons 28–30 px |
| Inputs | standard 28 px min / 34 px dialog; 10 px horizontal padding |
| Outer dialog radius | 18 px (shared window/canvas), 20 px for glass stage/rail |
| Card radius | 12 px; row radius 12 px; rail item 10 px |
| Button radius | 6 px (dialog), 7 px (icon), 9 px (toolbar/segment) |
| Pill / chip radius | 4 px |
| Dialog content padding | 22,20,22,18 (code dialogs); 18 px cards; 16 px glass cards |
| Common icon sizes | 14–18 px inline, 20 px dialog badges, 36–44 px feature badges |

Static scan found 17 distinct `CornerRadius` declarations in Shell XAML (including composite corner sets); the dominant are 18 (37), 8 (19), 4 (15), 10 (8), 12 (8), 6 (6), 9 (6). Use the theme style keys rather than re-typing a radius where one exists.

## 6. Control-style catalog

All keys live in `Obsidian.xaml`.

| Group | Style keys | Notes |
|---|---|---|
| Focus | `KeyboardFocusVisual` | 1.5 px `AccentHoverBrush` ring, 9 px radius, −2 px margin, 9 px glow at 42% |
| Caption | `CaptionButtonStyle`, `CloseCaptionButtonStyle` | 32×28, radius 7; close has danger hover |
| Shell buttons | `PrimaryButtonStyle`, `DangerButtonStyle`, `GhostButtonStyle`, `TopIconButtonStyle`, `ToolbarButtonStyle`, `ToolbarMutedButtonStyle`, `MicroButtonStyle` | heights 34 / 30 / 26 / 28 / 32 / 32 / 28 |
| Row actions | `RowActionButtonStyle`, `DangerRowActionButtonStyle`, `MutedRowActionButtonStyle`, `DiagnosticPillButtonStyle` | 32 px icon buttons, radius 5; subtle danger variant |
| Segments | `SegmentRadioStyle`, `ModeSwitchSegmentStyle` | 28 px / 26 px; mode switch is the top-bar Normal/Torrent control |
| Navigation | `NavItemStyle`, `NavListBoxStyle` | 40 px item, radius 10 |
| Downloads | `DownloadRowItemStyle`, `DownloadsListStyle`, `ScrollThumbStyle` | row 86 in style, 76 token; 12 px card; 8 px scrollbar |
| Dialog text | `DialogTitleTextStyle`, `DialogSectionTitleStyle`, `DialogSubsectionTitleStyle`, `DialogFieldLabelStyle`, `DialogHelperTextStyle`, `DialogMonoTextStyle` | 13 / 17 / 13.5 / 12.5 / 11.5 / 12 |
| Dialog buttons | `DialogPrimaryButtonStyle`, `DialogSecondaryButtonStyle`, `DialogTertiaryButtonStyle`, `DialogGhostButtonStyle`, `ModalCloseButtonStyle` | 34 / 34 / 34 / 24 / 32; primary rightmost |
| Dialog inputs | `DialogTextBoxStyle`, `DialogMonoInputStyle`, `DialogPasswordBoxStyle`, `DialogComboBoxStyle`, `DialogGridViewItemStyle` | 34 px, 12.5 px text; mono variant |
| Dialog containers | `DialogCardStyle`, `InvertedCardStyle`, `InvertedSectionStyle`, `DialogDividerStyle`, `DialogRailItemStyle`, `DialogRailListStyle` | 18 / 18 / 14 px padding; 36 px rail item |
| Window frame | `DialogWindowStyle` | 40 px caption, no resize, glass canvas |
| Glass structure | `GlassStageStyle`, `GlassRailStyle`, `GlassCommandDeckStyle`, `GlassSectionCardStyle`, `GlassPillStyle`, `GlassChipStyle` | 20 / 20 / 14 px radii; 5 / 16 px padding |
| Glass type | `GlassDisplayTitleStyle`, `GlassStageTitleStyle`, `GlassMetricValueStyle`, `GlassOverlineStyle` | display 21, stage 20, metric 12.5, overline 9.5 |

## 7. States

- Hover: surface/foreground shifts to `GlassButtonHoverBrush`, `GlassRowHoverBrush`, `MenuHoverBrush`, or a dedicated `*HoverBrush`.
- Pressed: `PressedBrush` / `PrimaryCtaPressedBrush` / `AccentPressedBrush`.
- Selected: `GlassRowSelectedBrush`, `GlassNavSelectedBrush`, `AccentSelectionBrush`, plus a 3×40 selection bar in rows.
- Focus: `KeyboardFocusVisual` on every interactive style; text inputs switch their border to `AccentBrush` at 1.5 px and add a 12 px glow.
- Disabled: `Opacity=0.45` on buttons; `ModalDisabled*` tokens on fields.
- Destructive: `DangerButtonStyle` for filled destructive actions; `DangerRowActionButtonStyle` for row trash; `DestructiveTextBrush` for menu items.

### Progress window states

| State | Token | Dark | Light | Presentation |
|---|---|---|---|---|
| Downloading / Connecting | `RunningGradient` | `#FF38BDF8` → `#FF2563EB` | `#FF38BDF8` → `#FF2563EB` | Determinate (`Connecting` indeterminate) |
| Paused | `ProgressPausedBrush` | `#FFE7B45C` | `#FF8A5A00` | Solid amber |
| Reconnecting | `ProgressReconnectingBrush` | `#FFE7B45C` | `#FF8A5A00` | Solid amber with 1.8 s opacity pulse (`1.0` → `0.55`) |
| Verifying | `ProgressVerifyingBrush` | `#FFF2F4F7` | `#FF1D4ED8` | Indeterminate accent |
| Failed | `ProgressFailedBrush` | `#FFF17A82` | `#FFC42131` | Solid red |
| Completed / Seeding | `ProgressCompleteBrush` | `#FF34D399` | `#FF047857` | Solid green |
| Queued | `MutedStateBrush` | `#FF8A93A0` | `#FF5E6774` | Solid muted neutral |
| Stalled | `ProgressStalledBrush` | `#FFF2A93A` | `#FF8F5400` | Solid amber |

- Verifying uses the graph/accent line color (19.06:1 dark, 5.87:1 light against `Surface2Brush`).
- Pause is disabled during Verifying with an explanatory tooltip while Cancel stays available.

## 8. Motion

- Quick: 90 ms; Fast: 120 ms; Menu: 180 ms.
- All resolve to `Duration.Zero` when `SystemParameters.ClientAreaAnimation` is false (honors the OS animation setting).
- Used by hover/press transitions and the mode-switch thumb.

## 9. DPI and rendering

- Manifest: `PerMonitorV2` plus legacy `true/pm` fallback.
- Shared frame sets `UseLayoutRounding=True`, `SnapsToDevicePixels=True`, `TextOptions.TextFormattingMode=Display`.
- Popups/overlays set the same flags individually where they do not use `DialogWindowStyle`.
- Fixed pixel dimensions are common (dialog widths 380–1260; heights 150–800); no wrapper-level scaling logic was found. 150%/200% behavior must be checked at runtime.

## 10. Rules for `docs/ui-style-guide.md`

1. Use `DynamicResource` for every color, font family, and font size; never paste hex or raw pixel font sizes into a window.
2. Use an existing style key before defining a local `Style`; put genuinely new shared controls in `Obsidian.xaml`.
3. A normal dialog uses `DialogWindowStyle`; only chrome-less overlays may use `WindowStyle=None` without it.
4. Dialog footer order: cancel/tertiary left, primary rightmost; primary is `IsDefault`, cancel is `IsCancel`.
5. Every interactive control keeps a visible `KeyboardFocusVisual` (or the input focus border).
6. Localize user-visible text and `AutomationProperties.Name` with `loc.*`; technical values and product names may stay literal.
7. Prefer the semantic state tokens over ad-hoc red/amber/green; color is for attention, not decoration.
8. Keep the 90/120/180 ms motion tokens; do not add per-window durations.
9. Brand exceptions: the yellow Support CTA (black text on `#FFDD00`) and the logo assets follow `docs/BRAND.md`.
10. Verify every change in dark and light at 100/150/200% before claiming completion.
