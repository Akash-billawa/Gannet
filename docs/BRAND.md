# Gannet brand guide

Brand reference for Gannet Download Manager, derived strictly from theme resources and assets in this repository.

## Logo

Gannet uses a diving gannet silhouette inside a rounded square. Two 256x256 PNG variants live in `src/Gannet.Shell/`:

| Asset | Appearance | Design | Where selected |
| --- | --- | --- | --- |
| `src/Gannet.Shell/gannet-logo.png` | Dark (default) | White bird on dark `#FF2A2A2A` to `#FF050505` tile, `#FF454545` border | `ThemeManager.GetWindowIcon` (`ThemeManager.cs:353`), `MainWindow.xaml` |
| `src/Gannet.Shell/gannet-logo-light.png` | Light | Dark `#FF050505` bird on `#FFFFFFFF` to `#FFE9E9E9` tile, `#FFD0D0D0` border | `ThemeManager.GetWindowIcon` (`ThemeManager.cs:353`) when `theme` is `"light"` |

Application and tray `.ico` icons live beside the PNGs:

- `src/Gannet.Shell/app.ico`: default `ApplicationIcon` for `Gannet.Shell`, `Gannet.Installer`, and `Gannet.CrashReporter`, and the dark-theme tray icon (`TrayIconService.cs:425`).
- `src/Gannet.Shell/app-light.ico`: light-theme tray icon (`TrayIconService.cs:424`).

Logo placement rules:

- Keep clear space on all sides at least equal to the height of the bird's body.
- Use `gannet-logo-light.png` (and `app-light.ico`) on light backgrounds, and `gannet-logo.png` (and `app.ico`) on dark backgrounds.
- Minimum size: 16x16 px for `.ico` shell/tray contexts; 32x32 px for PNG UI marks (`TrayIconService.cs` renders at 32 px).
- Do not stretch, recolor, add extra outlines, or place the mark on busy or photographic backgrounds.

Web and README usage (`README.md:3`), matching `ThemeManager.IsDark` mapping:

```html
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="src/Gannet.Shell/gannet-logo.png">
  <img alt="Gannet logo" src="src/Gannet.Shell/gannet-logo-light.png" width="140">
</picture>
```

## Colors

The dark theme (`src/Gannet.Shell/Themes/Obsidian.xaml`) is monochrome glass over a pure black base with DWM acrylic blur.

| Token | Hex | Used for |
| --- | --- | --- |
| `GlassCanvasGradient` (stop 0) | `#FF000000` | Full-window frosted canvas background top stop |
| `GlassCanvasGradient` (stop 1) | `#FF000000` | Full-window frosted canvas background bottom stop |
| `Surface0Brush` | `#FF000000` | Base shell surface |
| `WorkspaceCanvasBrush` | `#FF000000` | Download list workspace canvas |
| `ElevatedSurfaceBrush` | `#FF000000` | Elevated cards and overlays |
| `HeaderSurfaceBrush` | `#FF000000` | Window and view header bar |
| `TextPrimaryBrush` | `#FFFFFFFF` | Primary UI text |
| `TextSecondaryBrush` | `#FFA9B1BD` | Secondary labels and metadata |
| `AccentBrush` | `#FFF2F4F7` | Primary monochrome accent |
| `AccentHoverBrush` | `#FFFFFFFF` | Accent hover state and keyboard focus ring |
| `AccentPressedBrush` | `#FFB9BFC8` | Accent pressed state |
| `AccentButtonBrush` | `#FF5A6068` | Accent button fill |
| `AccentButtonHoverBrush` | `#FF71777F` | Accent button hover fill |
| `BrandGradientBrush` (stop 0) | `#FFFFFFFF` | Brand diagonal gradient start (`0,0` to `1,1`) |
| `BrandGradientBrush` (stop 1) | `#FF7C838D` | Brand diagonal gradient end (`0,0` to `1,1`) |
| `BrandWordmarkBrush` (stop 0) | `#FFFFFFFF` | Brand wordmark vertical gradient top (`0,0` to `0,1`) |
| `BrandWordmarkBrush` (stop 1) | `#FFD3D8DF` | Brand wordmark vertical gradient bottom (`0,0` to `0,1`) |

Light appearance palette (`src/Gannet.Shell/ThemeManager.cs`): `ThemeManager.Apply` swaps `Palette` and `GlassPalette` at runtime while keeping `FixedPalette` (`AccentBrush` through `AccentButtonHoverBrush`) constant. In light appearance, `Surface0Brush` lifts to `#F4F6F7F9`, `WorkspaceCanvasBrush` to `#F2F3F5F6`, `ElevatedSurfaceBrush` to `#FFFFFFFF`, `HeaderSurfaceBrush` to `#FAFFFFFF`, `TextPrimaryBrush` to `#FF0D0F13`, and `BrandWordmarkBrush` to `#FF0D0F13` (stop 0) and `#FF4A515B` (stop 1).

## Typography

Font families are defined in `src/Gannet.Shell/Themes/Obsidian.xaml` (lines 284-286):

```xml
<FontFamily x:Key="UiFontFamily">Segoe UI Variable Text, Segoe UI</FontFamily>
<FontFamily x:Key="UiDisplayFontFamily">Segoe UI Variable Display, Segoe UI</FontFamily>
<FontFamily x:Key="MonoFontFamily">Cascadia Mono, JetBrains Mono, Consolas</FontFamily>
```

`ThemeManager.SetTypography` (`src/Gannet.Shell/ThemeManager.cs:324-342`) allows runtime font scaling and family overrides (defaulting to `"Segoe UI"` if unset and prepending `"Segoe UI Variable Display"` for `UiDisplayFontFamily`).

Usage rules:

- Use `UiFontFamily` for standard interface controls, labels, and body copy.
- Use `UiDisplayFontFamily` for headings, titles, and the Gannet wordmark.
- Use `MonoFontFamily` for file paths, URLs, logs, counts, and tabular metrics.

## Social preview

Specification for the repository social card (the canonical asset is `docs/assets/social-preview.png` in this repository):

- Dimensions: `1280x640` px.
- Background: dark Obsidian gradient (`#FF000000` canvas base with dark `#FF2A2A2A` to `#FF050505` surface depth).
- Left region: `gannet-logo.png` mark with clear space at least the height of the bird's body on all sides.
- Headline: `"Dives fast. Brings it back."` set in `UiDisplayFontFamily` (`Segoe UI Variable Display, Segoe UI`) using `#FFFFFFFF` (`TextPrimaryBrush`).
- Accent divider: horizontal rule using `BrandGradientBrush` stops (`#FFFFFFFF` to `#FF7C838D`).
- Subtitle: `"Windows download manager · GPL-3.0 · No telemetry"` in `UiFontFamily` using `#FFD3D8DF` (BrandWordmarkBrush stop 1).
- Footer: repository path `github.com/Akash-billawa/Gannet` in `MonoFontFamily`.

## Voice

- **Product name**: write `Gannet Download Manager` on first reference, then `Gannet`.
- **Tagline**: always use the exact wording `"Dives fast. Brings it back."` without punctuation or phrasing edits.
- **Accuracy rule**: never invent statistics, user counts, testimonials, awards, benchmarks, or unverified security claims.
