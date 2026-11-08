using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace ReaDM.Shell;

// Runtime theme swap for the DynamicResource palette plus the DWM bits that
// make a custom-chrome window feel native (dark frame + rounded corners).
internal static class ThemeManager
{
    private static readonly Dictionary<string, (string Dark, string Light)> Palette = new(StringComparer.Ordinal)
    {
        ["Surface0Brush"] = ("#FF0F1115", "#FFF6F7F9"),
        ["FrameSurfaceBrush"] = ("#FF0D0F14", "#FFF1F3F7"),
        ["WorkspaceCanvasBrush"] = ("#FF11131A", "#FFF6F7F9"),
        ["ElevatedSurfaceBrush"] = ("#FF181B24", "#FFFFFFFF"),
        ["Surface1Brush"] = ("#FF161920", "#FFFFFFFF"),
        ["Surface2Brush"] = ("#FF1E222B", "#FFEFF2F6"),
        ["Surface3Brush"] = ("#FF252A34", "#FFE3E8EF"),
        ["HeaderSurfaceBrush"] = ("#FF111318", "#FFFFFFFF"),
        ["HeaderRailDividerBrush"] = ("#12FFFFFF", "#12000000"),
        ["HairlineBrush"] = ("#14FFFFFF", "#14000000"),
        ["HairlineStrongBrush"] = ("#24FFFFFF", "#24000000"),
        ["TextPrimaryBrush"] = ("#FFF3F4F6", "#FF0F172A"),
        ["TextSecondaryBrush"] = ("#FF9CA3AF", "#FF5B6675"),
        ["TextMutedBrush"] = ("#FF4B5563", "#FF64748B"),
        ["MetaDomainBrush"] = ("#FF64748B", "#FF64748B"),
        ["MetaCategoryBrush"] = ("#FF94A3B8", "#FF475569"),
        ["InputBrush"] = ("#FF090A0F", "#FFF1F3F7"),
        ["HoverBrush"] = ("#0DFFFFFF", "#0A000000"),
        ["PressedBrush"] = ("#1AFFFFFF", "#14000000"),
        ["RowActionMutedBrush"] = ("#FF6B7280", "#FF64748B"),
        ["AccentSelectionBrush"] = ("#FF141D2B", "#FFE9EEF7"),
        ["AccentSelectionStrongBrush"] = ("#FF19243A", "#FFDDE7F4"),
        ["ScrollThumbBrush"] = ("#FF4B5563", "#FFB0BAC7"),
        ["ToolTipBackgroundBrush"] = ("#FF1E222B", "#FFFFFFFF"),
        ["ToolTipBorderBrush"] = ("#24FFFFFF", "#24000000"),
        // Floating drop basket: a translucent elevation surface keeps the
        // 120px overlay reading as a layer above the desktop in both schemes.
        ["DropBasketSurfaceBrush"] = ("#F2181B24", "#F2FFFFFF"),
        ["DropBasketBorderBrush"] = ("#33FFFFFF", "#26000000"),
        ["DropBasketAccentBrush"] = ("#FF60A5FA", "#FF2563EB"),
        ["DropBasketTextBrush"] = ("#FFF3F4F6", "#FF0F172A"),
        // Drop-over rejection: solid error red while dragging something the
        // basket will not take. Distinct from the muted blocked tint so the
        // user can tell "wrong payload" from "dialog pending".
        ["DropBasketRejectBrush"] = ("#FFF87171", "#FFDC2626"),
        ["DropBasketBlockedBrush"] = ("#22EF4444", "#1FEF4444"),
        // Menus float above the canvas and header, so they get their own
        // elevation surface rather than reusing the row/card Surface2 pair.
        ["MenuSurfaceBrush"] = ("#FF181C24", "#FFFFFFFF"),
        ["MenuBorderBrush"] = ("#1FFFFFFF", "#1F000000"),
        ["MenuHoverBrush"] = ("#FF232936", "#FFEDF1F6"),
        ["MenuSeparatorBrush"] = ("#12FFFFFF", "#12000000"),
        ["MenuShortcutBrush"] = ("#FF6B7280", "#FF64748B"),
        ["DestructiveTextBrush"] = ("#FFF87171", "#FFDC2626"),
        ["DestructiveHoverBrush"] = ("#1FEF4444", "#1FEF4444"),
        ["DestructiveHoverTextBrush"] = ("#FFFCA5A5", "#FFB91C1C"),
        // Child-window / modal surfaces. The rail/header pair doubles as the
        // custom 40pt dialog chrome; error tints stay constant in both themes.
        ["ModalRailBrush"] = ("#FF14171F", "#FFF1F3F7"),
        ["ModalHeaderBrush"] = ("#FF14171F", "#FFFFFFFF"),
        ["ModalFooterBrush"] = ("#FF14171F", "#FFFFFFFF"),
        ["ModalSurface1Brush"] = ("#FF111317", "#FFFFFFFF"),
        ["ModalCanvasBrush"] = ("#FF0F1115", "#FFF6F7F9"),
        ["ModalCardBrush"] = ("#FF161920", "#FFFFFFFF"),
        ["ModalCardBorderBrush"] = ("#14FFFFFF", "#14000000"),
        ["ModalInputBorderBrush"] = ("#1FFFFFFF", "#1F000000"),
        ["ModalInputHoverBorderBrush"] = ("#33FFFFFF", "#33000000"),
        ["ModalSecondaryBorderBrush"] = ("#1AFFFFFF", "#1A000000"),
        ["ModalSecondaryHoverBrush"] = ("#FF262B36", "#FFE6EBF2"),
        ["ModalDisabledFillBrush"] = ("#FF14171F", "#FFF1F3F7"),
        ["ModalDisabledBorderBrush"] = ("#0DFFFFFF", "#0D000000"),
        ["ModalDisabledTextBrush"] = ("#FF4B5563", "#FF94A3B8"),
        ["ModalDimTextBrush"] = ("#4DFFFFFF", "#4D000000"),
        ["ModalDividerBrush"] = ("#12FFFFFF", "#12000000"),
        ["ModalHelperTextBrush"] = ("#FF6B7280", "#FF64748B"),
        ["ModalErrorSurfaceBrush"] = ("#14EF4444", "#14EF4444"),
        ["ModalErrorBorderBrush"] = ("#33EF4444", "#33EF4444")
    };

    private static ResourceDictionary? _theme;

    // Shared accent palette: identical in both schemes.
    private static readonly Dictionary<string, string> FixedPalette = new(StringComparer.Ordinal)
    {
        ["AccentBrush"] = "#FF3B82F6",
        ["AccentHoverBrush"] = "#FF60A5FA",
        ["AccentPressedBrush"] = "#FF2563EB",
        ["AccentButtonBrush"] = "#FF2563EB",
        ["AccentButtonHoverBrush"] = "#FF1D4ED8",
        ["AccentMutedBrush"] = "#263B82F6",
        ["CyanBrush"] = "#FF06B6D4",
        ["EmeraldBrush"] = "#FF10B981",
        ["EmeraldMutedBrush"] = "#1410B981",
        ["AmberBrush"] = "#FFF59E0B",
        ["AmberMutedBrush"] = "#1AF59E0B",
        ["CrimsonBrush"] = "#FFEF4444",
        ["CrimsonMutedBrush"] = "#22EF4444",
        ["ErrorTextBrush"] = "#FFF87171",
        ["ErrorHoverBrush"] = "#14EF4444",
        ["ErrorTrackBrush"] = "#29EF4444"
    };

    public static bool IsDark(string? theme)
        => !string.Equals(theme, "light", StringComparison.OrdinalIgnoreCase);

    // Last theme handed to Apply, so windows opened later (child dialogs) can
    // request the same DWM frame treatment without re-reading settings.json.
    public static string CurrentTheme { get; private set; } = "dark";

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
        foreach (var pair in FixedPalette)
        {
            _theme[pair.Key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(pair.Value));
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
        _theme["UiFontFamily"] = new FontFamily(name);
        _theme["UiFontSize"] = size > 0 ? size : 13d;
        _theme["UiMetaSize"] = Math.Max(9.5, (size > 0 ? size : 13d) - 2d);
        _theme["UiTelemetrySize"] = Math.Max(10.5, (size > 0 ? size : 13d) - 1d);
    }

    public static void ApplyWindowChrome(Window window, string? theme)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;

        var dark = IsDark(theme);
        var useDark = dark ? 1 : 0;
        // DWMWA_USE_IMMERSIVE_DARK_MODE (20 on current Windows; 19 on early Win10).
        if (DwmSetWindowAttribute(handle, 20, ref useDark, sizeof(int)) != 0)
        {
            DwmSetWindowAttribute(handle, 19, ref useDark, sizeof(int));
        }
        // Windows 11 22H2+ honors an explicit caption color even when the user
        // has "accent color on title bars" turned on. Immersive dark mode alone
        // is a no-op on 26H2, which otherwise leaves a mustard native caption
        // on every dialog that keeps the system frame.
        var caption = dark ? 0x00171311 : 0x00FFFFFF;   // ModalHeaderBrush
        var captionText = dark ? 0x00F6F4F3 : 0x002A170F; // TextPrimaryBrush
        DwmSetWindowAttribute(handle, 35, ref caption, sizeof(int));     // DWMWA_CAPTION_COLOR
        DwmSetWindowAttribute(handle, 36, ref captionText, sizeof(int)); // DWMWA_TEXT_COLOR
        // DWMWA_WINDOW_CORNER_PREFERENCE: 2 = round (Windows 11 only).
        var corner = 2;
        DwmSetWindowAttribute(handle, 33, ref corner, sizeof(int));
        // DWMWA_BORDER_COLOR: DWMWA_COLOR_NONE suppresses the system's 1px
        // frame; the app's own hairline border provides the edge instead.
        var noBorder = unchecked((int)0xFFFFFFFE);
        DwmSetWindowAttribute(handle, 34, ref noBorder, sizeof(int));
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

    [DllImport("dwmapi.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
