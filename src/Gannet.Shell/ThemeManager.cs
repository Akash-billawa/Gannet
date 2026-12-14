using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Gannet.Shell;

// Runtime theme swap for the DynamicResource palette plus the DWM bits that
// make a custom-chrome window feel native (dark frame + rounded corners).
internal static class ThemeManager
{
    private static readonly Dictionary<string, (string Dark, string Light)> Palette = new(StringComparer.Ordinal)
    {
        // Pure black glass ladder. Every surface is pitch black, with gray
        // reserved exclusively for specular glass edges and borders.
        ["Surface0Brush"] = ("#FF000000", "#F4F6F7F9"),
        ["FrameSurfaceBrush"] = ("#FF000000", "#F2F4F5F7"),
        ["WorkspaceCanvasBrush"] = ("#FF000000", "#F2F3F5F6"),
        ["ElevatedSurfaceBrush"] = ("#FF000000", "#FFFFFFFF"),
        ["Surface1Brush"] = ("#FF000000", "#FAFFFFFF"),
        ["Surface2Brush"] = ("#FF000000", "#F2EFF1F3"),
        ["Surface3Brush"] = ("#FF000000", "#F7FFFFFF"),
        ["HeaderSurfaceBrush"] = ("#FF000000", "#FAFFFFFF"),
        ["HeaderRailDividerBrush"] = ("#2EFFFFFF", "#10000000"),
        ["HairlineBrush"] = ("#2EFFFFFF", "#14000000"),
        ["HairlineStrongBrush"] = ("#44FFFFFF", "#1F000000"),
        ["TextPrimaryBrush"] = ("#FFFFFFFF", "#FF0D0F13"),
        ["TextSecondaryBrush"] = ("#FFA9B1BD", "#FF525B67"),
        ["TextMutedBrush"] = ("#FF77808D", "#FF6B7480"),
        // Semantic ladder: colour is reserved for states that need attention.
        // Complete/idle rows are deliberately neutral so the surface stays
        // monochrome; amber marks paused/stalled, red marks failure.
        ["RunningStateBrush"] = ("#FFFFFFFF", "#FF0E1014"),
        ["RunningTintBrush"] = ("#1FFFFFFF", "#14000000"),
        ["ProbingStateBrush"] = ("#FF9FA8B5", "#FF5B6472"),
        ["ProbingTintBrush"] = ("#1A9FA8B5", "#145B6472"),
        ["PausedStateBrush"] = ("#FFE7B45C", "#FF8A5A00"),
        ["PausedTintBrush"] = ("#1FE7B45C", "#188A5A00"),
        ["CompleteStateBrush"] = ("#FFC9CFD8", "#FF424A55"),
        ["CompleteTintBrush"] = ("#14C9CFD8", "#12424A55"),
        ["ErrorStateBrush"] = ("#FFF17A82", "#FFC42131"),
        ["ErrorTintBrush"] = ("#22F17A82", "#18C42131"),
        ["StalledStateBrush"] = ("#FFF2A93A", "#FF8F5400"),
        ["StalledTintBrush"] = ("#22F2A93A", "#188F5400"),
        ["ProgressPausedBrush"] = ("#FFE7B45C", "#FF8A5A00"),
        ["ProgressReconnectingBrush"] = ("#FFE7B45C", "#FF8A5A00"),
        ["ProgressVerifyingBrush"] = ("#FFF2F4F7", "#FF1D4ED8"),
        ["ProgressFailedBrush"] = ("#FFF17A82", "#FFC42131"),
        ["ProgressCompleteBrush"] = ("#FF34D399", "#FF047857"),
        ["ProgressStalledBrush"] = ("#FFF2A93A", "#FF8F5400"),
        ["ProgressUploadBrush"] = ("#FF6FD9B4", "#FF047857"),
        ["MutedStateBrush"] = ("#FF8A93A0", "#FF5E6774"),
        ["MutedTintBrush"] = ("#188A93A0", "#145E6774"),
        ["MetaDomainBrush"] = ("#FF828B98", "#FF5F6874"),
        ["MetaCategoryBrush"] = ("#FFA9B1BD", "#FF414A56"),
        ["InputBrush"] = ("#FF000000", "#EAF1F3F6"),
        ["HoverBrush"] = ("#14FFFFFF", "#08000000"),
        ["PressedBrush"] = ("#24FFFFFF", "#14000000"),
        ["RowActionMutedBrush"] = ("#FF828B98", "#FF5F6874"),
        ["AccentSelectionBrush"] = ("#1EFFFFFF", "#0D000000"),
        ["AccentSelectionStrongBrush"] = ("#2EFFFFFF", "#16000000"),
        ["GraphLineBrush"] = ("#FFF2F4F7", "#FF1D4ED8"),
        ["VioletBrush"] = ("#FFB9C0CA", "#FF59616B"),
        // Schedule lane hues: the canvas blocks and the header legend read the
        // same tokens, so the two cannot drift apart.
        ["ScheduleMainLaneBrush"] = ("#FF3B82F6", "#FF3B82F6"),
        ["ScheduleSyncLaneBrush"] = ("#FFA78BFA", "#FFA78BFA"),
        ["ScrollThumbBrush"] = ("#5C6E7480", "#7A8A9098"),
        ["ToolTipBackgroundBrush"] = ("#FA000000", "#FCFFFFFF"),
        ["ToolTipBorderBrush"] = ("#3DFFFFFF", "#26000000"),
        // Liquid-glass structural surfaces.
        ["GlassRailSurfaceBrush"] = ("#FF000000", "#EFF4F5F7"),
        ["GlassStageSurfaceBrush"] = ("#FF000000", "#F0F6F7F9"),
        ["GlassCommandDeckBrush"] = ("#FF000000", "#F2FFFFFF"),
        ["GlassRowHoverBrush"] = ("#10FFFFFF", "#08000000"),
        ["GlassRowSelectedBrush"] = ("#22FFFFFF", "#0E000000"),
        ["GlassNavSelectedBrush"] = ("#22FFFFFF", "#10000000"),
        ["GlassDividerBrush"] = ("#24FFFFFF", "#0F000000"),
        ["GlassSpecularBrush"] = ("#4AFFFFFF", "#CCFFFFFF"),
        ["GlassSubtleBorderBrush"] = ("#2EFFFFFF", "#1FFFFFFF"),
        // Inverted CTA: a luminous white pill in the dark scheme, an ink pill
        // in the light scheme. Both are deliberately high-contrast focal points.
        ["PrimaryCtaTextBrush"] = ("#FF0A0B0D", "#FFFFFFFF"),
        ["PrimaryCtaBorderBrush"] = ("#4DFFFFFF", "#1A000000"),
        ["PrimaryCtaPressedBrush"] = ("#FFD6DAE0", "#FF34393F"),
        // Theme-aware mark for checkbox/radio glyphs: the inverse of the field
        // it sits on, so the control is legible in both appearances.
        ["AccentMarkBrush"] = ("#FFF4F6F8", "#FF0E1014"),
        // Floating drop basket: a translucent elevation surface keeps the
        // 120px overlay reading as a layer above the desktop in both schemes.
        ["DropBasketSurfaceBrush"] = ("#FA000000", "#F0FFFFFF"),
        ["DropBasketBorderBrush"] = ("#44FFFFFF", "#26000000"),
        ["DropBasketAccentBrush"] = ("#FFF2F4F7", "#FF2B3037"),
        ["DropBasketTextBrush"] = ("#FFF2F4F7", "#FF0F172A"),
        // Drop-over rejection: solid error red while dragging something the
        // basket will not take. Distinct from the muted blocked tint so the
        // user can tell "wrong payload" from "dialog pending".
        ["DropBasketRejectBrush"] = ("#FFF07178", "#FFDC2626"),
        ["DropBasketBlockedBrush"] = ("#22F07178", "#1FF07178"),
        // Menus float above the canvas and header, so they get their own
        // elevation surface rather than reusing the row/card Surface2 pair.
        ["MenuSurfaceBrush"] = ("#FA000000", "#FCFFFFFF"),
        ["MenuBorderBrush"] = ("#3DFFFFFF", "#26000000"),
        ["MenuHoverBrush"] = ("#24FFFFFF", "#F1ECEDEF"),
        ["MenuSeparatorBrush"] = ("#24FFFFFF", "#12000000"),
        ["MenuShortcutBrush"] = ("#FF7C8798", "#FF64748B"),
        ["DestructiveTextBrush"] = ("#FFF07178", "#FFDC2626"),
        ["DestructiveHoverBrush"] = ("#1FF07178", "#1FF07178"),
        ["DestructiveHoverTextBrush"] = ("#FFF7A8AC", "#FFB91C1C"),
        // Child-window / modal surfaces. The rail/header pair doubles as the
        // custom dialog chrome; error tints stay constant in both themes.
        ["ModalRailBrush"] = ("#FF000000", "#EBEEF0F3"),
        ["ModalHeaderBrush"] = ("#FF000000", "#F8FFFFFF"),
        ["ModalFooterBrush"] = ("#FF000000", "#F8FFFFFF"),
        ["ModalSurface1Brush"] = ("#FF000000", "#FAFFFFFF"),
        ["ModalCanvasBrush"] = ("#FF000000", "#EAF2F3F5"),
        ["ModalCardBrush"] = ("#FF000000", "#F4FFFFFF"),
        ["ModalCardBorderBrush"] = ("#3DFFFFFF", "#1A000000"),
        ["ModalInputBorderBrush"] = ("#33FFFFFF", "#1F000000"),
        ["ModalInputHoverBorderBrush"] = ("#55FFFFFF", "#33000000"),
        ["ModalSecondaryBorderBrush"] = ("#3AFFFFFF", "#1A000000"),
        ["ModalSecondaryHoverBrush"] = ("#22FFFFFF", "#ECE7E9EC"),
        ["ModalDisabledFillBrush"] = ("#FF000000", "#F2F1F3F8"),
        ["ModalDisabledBorderBrush"] = ("#1AFFFFFF", "#0D000000"),
        ["ModalDisabledTextBrush"] = ("#FF6B7482", "#FF94A3B8"),
        ["ModalDimTextBrush"] = ("#4DFFFFFF", "#4D000000"),
        ["ModalDividerBrush"] = ("#24FFFFFF", "#12000000"),
        ["ModalHelperTextBrush"] = ("#FF828B98", "#FF64748B"),
        ["ModalInfoBrush"] = ("#1CFFFFFF", "#0F334B1F"),
        ["ModalInfoBorderBrush"] = ("#3DFFFFFF", "#402A5A9E"),
        ["ModalWarnBrush"] = ("#2BE7B45C", "#1AF59E0B"),
        ["ModalWarnBorderBrush"] = ("#3DE7B45C", "#4DD69A10"),
        ["ModalErrorSurfaceBrush"] = ("#1AF17A82", "#1AF17A82"),
        ["ModalErrorBorderBrush"] = ("#33F17A82", "#33F17A82"),
        // Inverted sections: Full black blocks with glass edges.
        ["InvertedSectionBrush"] = ("#FF000000", "#FFF3F5F7"),
        ["InvertedSectionBorderBrush"] = ("#30FFFFFF", "#1F000000"),
        ["InvertedCardBrush"] = ("#FF000000", "#FFFFFFFF"),
        ["InvertedCardBorderBrush"] = ("#3AFFFFFF", "#26000000"),
        ["InvertedTextPrimaryBrush"] = ("#FFF8FAFC", "#FF0D0F13"),
        ["InvertedTextSecondaryBrush"] = ("#FFA0AAB8", "#FF525B67"),
        ["InvertedTextMutedBrush"] = ("#FF64748B", "#FF6B7480"),
        ["WarningTextBrush"] = ("#FFE7B45C", "#FF8A5A00"),
        ["ErrorTextBrush"] = ("#FFF17A82", "#FFC42131")
    };

    private static ResourceDictionary? _theme;

    // Shared accent palette: identical in both schemes.
    private static readonly Dictionary<string, string> FixedPalette = new(StringComparer.Ordinal)
    {
        ["AccentBrush"] = "#FFF2F4F7",
        ["AccentHoverBrush"] = "#FFFFFFFF",
        ["AccentPressedBrush"] = "#FFB9BFC8",
        ["AccentButtonBrush"] = "#FF5A6068",
        ["AccentButtonHoverBrush"] = "#FF71777F",
        ["AccentMutedBrush"] = "#26F2F4F7",
        ["CyanBrush"] = "#FFBFC4CC",
        ["EmeraldBrush"] = "#FF6FD9B4",
        ["EmeraldMutedBrush"] = "#1F6FD9B4",
        ["AmberBrush"] = "#FFE7B45C",
        ["AmberMutedBrush"] = "#1FE7B45C",
        ["CrimsonBrush"] = "#FFF17A82",
        ["CrimsonMutedBrush"] = "#22F17A82",
        ["ErrorHoverBrush"] = "#1AF17A82",
        ["ErrorTrackBrush"] = "#29F17A82",
        ["ModeSwitchSurfaceBrush"] = "#FF12151A",
        ["ModeSwitchBorderBrush"] = "#FF272C34",
        ["ModeSwitchTextBrush"] = "#FFD3D8DF",
        ["ModeSwitchTextHoverBrush"] = "#FFFFFFFF",
        ["ModeSwitchCheckedTextBrush"] = "#FF12151A"
    };

    public static bool IsDark(string? theme)
        => !string.Equals(theme, "light", StringComparison.OrdinalIgnoreCase);

    // Last theme handed to Apply, so windows opened later (child dialogs) can
    // request the same DWM frame treatment without re-reading settings.json.
    public static string CurrentTheme { get; private set; } = "dark";

    public static Duration QuickMotionDuration => SystemParameters.ClientAreaAnimation
        ? new Duration(TimeSpan.FromMilliseconds(90)) : new Duration(TimeSpan.Zero);
    public static Duration FastMotionDuration => SystemParameters.ClientAreaAnimation
        ? new Duration(TimeSpan.FromMilliseconds(120)) : new Duration(TimeSpan.Zero);
    public static Duration MenuMotionDuration => SystemParameters.ClientAreaAnimation
        ? new Duration(TimeSpan.FromMilliseconds(180)) : new Duration(TimeSpan.Zero);

    // Liquid Glass gradients: swapped wholesale on theme change (a gradient
    // cannot be expressed as a single color, so it rides its own table).
    // Format: linear:x1,y1:x2,y2;offset,color;offset,color;...
    private static readonly Dictionary<string, (string Dark, string Light)> GlassPalette = new(StringComparer.Ordinal)
    {
        ["BrandWordmarkBrush"] = (
            "linear:0,0:0,1;0,#FFFFFFFF;1,#FFD3D8DF",
            "linear:0,0:0,1;0,#FF0D0F13;1,#FF4A515B"),
        ["GlassCanvasGradient"] = (
            "linear:0,0:0,1;0,#FF000000;1,#FF000000",
            "linear:0.06,0:0.94,1;0,#FBFBFC;0.4,#F7F4F5F6;1,#F0E7E9EC"),
        ["GlassPanelBrush"] = (
            "linear:0,0:0,1;0,#FF000000;1,#FF000000",
            "linear:0,0:0,1;0,#F4FFFFFF;0.5,#E7FFFFFF;1,#D6FFFFFF"),
        ["GlassCardBrush"] = (
            "linear:0,0:0,1;0,#FF000000;1,#FF000000",
            "linear:0,0:0,1;0,#FBFFFFFF;0.55,#F0FFFFFF;1,#E2FFFFFF"),
        ["GlassButtonBrush"] = (
            "linear:0,0:0,1;0,#FF000000;1,#FF000000",
            "linear:0,0:0,1;0,#F7FFFFFF;1,#DFFFFFFF"),
        ["GlassButtonHoverBrush"] = (
            "linear:0,0:0,1;0,#1EFFFFFF;1,#0FFFFFFF",
            "linear:0,0:0,1;0,#FFFFFFFF;1,#ECFFFFFF"),
        ["GlassBorderBrush"] = (
            "linear:0,0:0,1;0,#66FFFFFF;0.35,#36FFFFFF;1,#1CFFFFFF",
            "linear:0,0:0,1;0,#FFFFFFFF;0.35,#BFD5D8DD;1,#66858B93"),
        ["GlassInnerShadowBrush"] = (
            "linear:0,0:0,1;0,#00000000;0.7,#00000000;1,#00000000",
            "linear:0,0:0,1;0,#00000000;0.7,#00000000;1,#14000000"),
        // Structural liquid-glass sheets: rail, stage, command deck, header.
        ["GlassRailGradient"] = (
            "linear:0,0:0,1;0,#FF000000;1,#FF000000",
            "linear:0,0:1,1;0,#FBFFFFFF;0.45,#F5F2F4F6;1,#F0ECEEF1"),
        ["GlassStageGradient"] = (
            "linear:0,0:0,1;0,#FF000000;1,#FF000000",
            "linear:0.05,0:0.95,1;0,#FDFEFEFF;0.45,#F8F6F7F9;1,#F2EDEFF2"),
        ["GlassHeaderGradient"] = (
            "linear:0,0:0,1;0,#FF000000;1,#FF000000",
            "linear:0,0:1,0;0,#FCFFFFFF;0.6,#F9FAFBFC;1,#F6F4F6F8"),
        ["PrimaryCtaBrush"] = (
            "linear:0,0:0,1;0,#FFFFFFFF;0.55,#F5F6F8;1,#E4E7EB",
            "linear:0,0:0,1;0,#1C1F25;0.55,#15181D;1,#0C0E12"),
        ["PrimaryCtaHoverBrush"] = (
            "linear:0,0:0,1;0,#FFFFFFFF;1,#F2F4F6",
            "linear:0,0:0,1;0,#2A2E35;1,#191C21"),
        // Ambient light: speculative bloom and vignette disabled for full pure black.
        ["AmbientBloomBrush"] = (
            "radial:0.16,0.02,0.82;0,#00000000;0.4,#00000000;1,#00000000",
            "radial:0.16,0.02,0.82;0,#8CFFFFFF;0.4,#26FFFFFF;1,#00FFFFFF"),
        ["GlassVignetteBrush"] = (
            "radial:0.5,0.44,0.78;0,#00000000;0.62,#00000000;1,#00000000",
            "radial:0.5,0.44,0.78;0,#00000000;0.62,#00000000;1,#12000000")
    };

    private static LinearGradientBrush ParseLinearGradient(string spec)
    {
        var parts = spec.Split(';');
        var geometry = parts[0].Substring("linear:".Length).Split(':');
        var start = geometry[0].Split(',');
        var end = geometry[1].Split(',');
        var brush = new LinearGradientBrush
        {
            StartPoint = new System.Windows.Point(double.Parse(start[0], System.Globalization.CultureInfo.InvariantCulture),
                                                  double.Parse(start[1], System.Globalization.CultureInfo.InvariantCulture)),
            EndPoint = new System.Windows.Point(double.Parse(end[0], System.Globalization.CultureInfo.InvariantCulture),
                                                double.Parse(end[1], System.Globalization.CultureInfo.InvariantCulture))
        };
        AddStops(brush, parts);
        return brush;
    }

    // Radial form: radial:cx,cy,radius;offset,color;... Used for the ambient
    // bloom and the edge vignette, which have no linear equivalent.
    private static RadialGradientBrush ParseRadialGradient(string spec)
    {
        var parts = spec.Split(';');
        var geometry = parts[0].Substring("radial:".Length).Split(',');
        var center = new System.Windows.Point(double.Parse(geometry[0], System.Globalization.CultureInfo.InvariantCulture),
                                              double.Parse(geometry[1], System.Globalization.CultureInfo.InvariantCulture));
        var radius = double.Parse(geometry[2], System.Globalization.CultureInfo.InvariantCulture);
        var brush = new RadialGradientBrush
        {
            GradientOrigin = center,
            Center = center,
            RadiusX = radius,
            RadiusY = radius,
            MappingMode = BrushMappingMode.RelativeToBoundingBox
        };
        AddStops(brush, parts);
        return brush;
    }

    private static void AddStops(GradientBrush brush, string[] parts)
    {
        foreach (var stop in parts.Skip(1))
        {
            var seg = stop.Split(',', 2);
            brush.GradientStops.Add(new GradientStop(
                (Color)ColorConverter.ConvertFromString(seg[1]),
                double.Parse(seg[0], System.Globalization.CultureInfo.InvariantCulture)));
        }
    }

    private static GradientBrush ParseGradient(string spec)
        => spec.StartsWith("radial:", StringComparison.Ordinal)
            ? ParseRadialGradient(spec)
            : ParseLinearGradient(spec);

    public static void Apply(string? theme)
    {
        EnsureLoaded();
        if (_theme is null) return;

        CurrentTheme = IsDark(theme) ? "dark" : "light";
        var dark = IsDark(theme);
        foreach (var pair in Palette)
        {
            var hex = dark ? pair.Value.Dark : pair.Value.Light;
            _theme[pair.Key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        }
        foreach (var pair in GlassPalette)
        {
            var spec = dark ? pair.Value.Dark : pair.Value.Light;
            _theme[pair.Key] = ParseGradient(spec);
        }
        foreach (var pair in FixedPalette)
        {
            _theme[pair.Key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(pair.Value));
        }

        if (Application.Current?.TryFindResource(dark ? "GannetDarkLogoImage" : "GannetLightLogoImage") is DrawingImage logo)
        {
            _theme["GannetLogoImage"] = logo;
        }

        // A theme can change while modeless dialogs and tool panels are open.
        // Refresh their native frame along with the shared DynamicResource palette.
        if (Application.Current is { } app)
        {
            foreach (Window window in app.Windows)
                ApplyWindowChrome(window, CurrentTheme);
        }
    }

    public static Brush GetBrush(string key)
        => Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;

    // Typography is part of the same dynamic theme dictionary, so XAML that
    // uses DynamicResource UiFontFamily/UiFontSize updates everywhere,
    // including popups that do not inherit from the main window.
    public static void SetTypography(string? family, double size)
    {
        EnsureLoaded();
        if (_theme is null) return;
        var name = string.IsNullOrWhiteSpace(family) ? "Segoe UI" : family;
        var baseSize = size > 0 ? size : 13d;
        _theme["UiFontFamily"] = new FontFamily(name);
        // Display face: wider apertures and tighter spacing keep the premium
        // headings crisp without shipping a custom font file.
        _theme["UiDisplayFontFamily"] = new FontFamily($"Segoe UI Variable Display, {name}");
        _theme["UiFontSize"] = baseSize;
        _theme["UiMetaSize"] = Math.Max(9.5, baseSize - 2d);
        _theme["UiTelemetrySize"] = Math.Max(10.5, baseSize - 1d);
        _theme["UiLabelSize"] = Math.Max(11, baseSize - 1d);
        _theme["UiMicroSize"] = Math.Max(9, baseSize - 3d);
        _theme["UiHeadlineSize"] = baseSize + 5d;
        _theme["UiTitleSize"] = baseSize + 8d;
        _theme["UiDisplaySize"] = baseSize + 14d;
    }

    private static ImageSource? _darkWindowIcon;
    private static ImageSource? _lightWindowIcon;

    private static ImageSource? GetWindowIcon(bool dark)
    {
        var cached = dark ? _darkWindowIcon : _lightWindowIcon;
        if (cached is not null) return cached;
        try
        {
            var path = dark ? "pack://application:,,,/gannet-logo.png" : "pack://application:,,,/gannet-logo-light.png";
            var frame = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri(path));
            frame.Freeze();
            if (dark) _darkWindowIcon = frame;
            else _lightWindowIcon = frame;
            return frame;
        }
        catch
        {
            return null;
        }
    }

    public static void ApplyWindowChrome(Window window, string? theme)
    {
        var dark = IsDark(theme);
        if (GetWindowIcon(dark) is { } icon)
        {
            window.Icon = icon;
        }

        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;

        var useDark = dark ? 1 : 0;
        // DWMWA_USE_IMMERSIVE_DARK_MODE (20 on current Windows; 19 on early Win10).
        if (DwmSetWindowAttribute(handle, 20, ref useDark, sizeof(int)) != 0)
        {
            DwmSetWindowAttribute(handle, 19, ref useDark, sizeof(int));
        }
        // Liquid Glass: Windows 11 22H2+ acrylic system backdrop
        // (DWMWA_SYSTEMBACKDROP_TYPE = 38, DWMSBT_TRANSIENTWINDOW = 3). The
        // window background is translucent, so the blurred desktop shows
        // through every chrome-free surface. On older builds the call simply
        // fails and the translucent brushes still read as deep glass over the
        // wallpaper-colored frame.
        var acrylic = 3;
        DwmSetWindowAttribute(handle, 38, ref acrylic, sizeof(int));
        // Windows 11 22H2+ honors an explicit caption color even when the user
        // has "accent color on title bars" turned on. Immersive dark mode alone
        // is a no-op on 26H2, which otherwise leaves a mustard native caption
        // on every dialog that keeps the system frame.
        var caption = dark ? 0x00000000 : 0x00F0F1F3;   // pure black / frosted silver
        var captionText = dark ? 0x00FFFFFF : 0x00171A1F; // crisp primary text
        DwmSetWindowAttribute(handle, 35, ref caption, sizeof(int));     // DWMWA_CAPTION_COLOR
        DwmSetWindowAttribute(handle, 36, ref captionText, sizeof(int)); // DWMWA_TEXT_COLOR
        // DWMWA_WINDOW_CORNER_PREFERENCE: 2 = round (Windows 11 only).
        var corner = 2;
        DwmSetWindowAttribute(handle, 33, ref corner, sizeof(int));
        // DWMWA_BORDER_COLOR: DWMWA_COLOR_NONE suppresses the system's 1px
        // frame; the app's own hairline border provides the edge instead.
        var noBorder = unchecked((int)0xFFFFFFFE);
        DwmSetWindowAttribute(handle, 34, ref noBorder, sizeof(int));

        if (window is MainWindow) ApplyWindowCornerRegion(window);
    }

    public static void ApplyWindowCornerRegion(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;

        try
        {
            if (!GetWindowRect(handle, out var windowRect)) return;

            int x;
            int y;
            int w;
            int h;
            if (DwmGetWindowAttribute(handle, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, out var frame, Marshal.SizeOf<RECT>()) == 0)
            {
                x = frame.Left - windowRect.Left;
                y = frame.Top - windowRect.Top;
                w = frame.Right - frame.Left;
                h = frame.Bottom - frame.Top;
            }
            else
            {
                x = 0;
                y = 0;
                w = windowRect.Right - windowRect.Left;
                h = windowRect.Bottom - windowRect.Top;
            }

            if (w <= 2 || h <= 2) return;

            var scale = 1.0;
            try
            {
                scale = VisualTreeHelper.GetDpi(window).PixelsPerDip;
            }
            catch
            {
                scale = 1.0;
            }

            var radius = Math.Max(4, (int)Math.Round(16 * scale));
            var region = CreateRoundRectRgn(x, y, x + w + 1, y + h + 1, radius, radius);
            if (region == IntPtr.Zero) return;

            if (SetWindowRgn(handle, region, true) == 0)
            {
                DeleteObject(region);
            }
        }
        catch
        {
        }
    }

    private static void EnsureLoaded()
    {
        if (_theme is not null) return;
        var app = Application.Current;
        if (app is null) return;

        foreach (var dictionary in app.Resources.MergedDictionaries)
        {
            var source = dictionary.Source?.OriginalString;
            if (source is not null && source.EndsWith("Obsidian.xaml", StringComparison.OrdinalIgnoreCase))
            {
                _theme = dictionary;
                return;
            }
        }

        var loaded = new ResourceDictionary
        {
            Source = new Uri("Themes/Obsidian.xaml", UriKind.Relative)
        };
        app.Resources.MergedDictionaries.Insert(0, loaded);
        _theme = loaded;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("dwmapi.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out RECT rect, int size);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRoundRectRgn(int x1, int y1, int x2, int y2, int w, int h);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool bRedraw);
}
