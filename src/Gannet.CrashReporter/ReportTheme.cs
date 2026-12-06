using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Gannet.CrashReporter;

/// <summary>
/// Resolves dark, light, or system appearance and updates application brush
/// resources and window assets before XAML windows parse.
/// </summary>
public static class ReportTheme
{
    private static readonly Dictionary<string, (string Dark, string Light)> Palette = new(StringComparer.Ordinal)
    {
        ["BgBrush"] = ("#0B1220", "#F4F6F9"),
        ["CardBrush"] = ("#111B2E", "#FFFFFF"),
        ["CardAltBrush"] = ("#0E1727", "#F8FAFC"),
        ["ReportSurfaceBrush"] = ("#070D17", "#FFFFFF"),
        ["BorderBrush"] = ("#24334C", "#CBD5E1"),
        ["TextBrush"] = ("#E8EFF9", "#0F172A"),
        ["MutedBrush"] = ("#96A7BF", "#475569"),
        ["AccentBrush"] = ("#49D3B4", "#0F766E"),
        ["AccentHoverBrush"] = ("#67E2C6", "#115E59"),
        ["PrimaryForegroundBrush"] = ("#062018", "#FFFFFF"),
        ["AmberBrush"] = ("#E7B45C", "#9A5B00"),
        ["DangerBrush"] = ("#F07A7A", "#B91C1C"),
        ["DangerBorderBrush"] = ("#5C3038", "#E5A5AB"),
        ["ButtonBrush"] = ("#1A2940", "#FFFFFF"),
        ["ButtonHoverBrush"] = ("#253957", "#E2E8F0"),
        ["ButtonPressedBrush"] = ("#31496833", "#CBD5E1"),
        ["SelectionBrush"] = ("#6657C7B0", "#4D0F766E")
    };

    public static bool IsDark { get; private set; } = true;

    public static void Apply(string? theme)
    {
        var dark = ResolveIsDark(theme);
        IsDark = dark;

        var resources = Application.Current?.Resources;
        if (resources is null) return;

        foreach (var pair in Palette)
        {
            var hex = dark ? pair.Value.Dark : pair.Value.Light;
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            resources[pair.Key] = brush;
        }
    }

    public static void ApplyToWindow(Window window, Image logo)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(logo);

        var iconUri = IsDark
            ? "pack://application:,,,/app.ico"
            : "pack://application:,,,/app-light.ico";
        var logoUri = IsDark
            ? "pack://application:,,,/gannet-logo.png"
            : "pack://application:,,,/gannet-logo-light.png";

        if (TryLoadBitmap(iconUri) is { } icon)
            window.Icon = icon;

        if (TryLoadBitmap(logoUri) is { } logoBitmap)
            logo.Source = logoBitmap;

        if (new WindowInteropHelper(window).Handle != IntPtr.Zero)
            ApplyTitleBarTheme(window, IsDark);
        else
            window.SourceInitialized += (_, _) => ApplyTitleBarTheme(window, IsDark);
    }

    private static bool ResolveIsDark(string? theme)
    {
        var normalized = theme?.Trim();
        if (string.Equals(normalized, "light", StringComparison.OrdinalIgnoreCase))
            return false;

        if (string.Equals(normalized, "system", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                if (key?.GetValue("AppsUseLightTheme") is { } rawValue)
                {
                    return Convert.ToInt32(rawValue) == 0;
                }
            }
            catch
            {
                return true;
            }
        }

        return true;
    }

    private static ImageSource? TryLoadBitmap(string packUri)
    {
        try
        {
            var frame = BitmapFrame.Create(new Uri(packUri, UriKind.Absolute));
            frame.Freeze();
            return frame;
        }
        catch
        {
            return null;
        }
    }

    private static void ApplyTitleBarTheme(Window window, bool dark)
    {
        try
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero) return;

            var useDark = dark ? 1 : 0;
            // DWMWA_USE_IMMERSIVE_DARK_MODE (20 on current Windows; 19 on early Win10).
            if (DwmSetWindowAttribute(handle, 20, ref useDark, sizeof(int)) != 0)
            {
                DwmSetWindowAttribute(handle, 19, ref useDark, sizeof(int));
            }
        }
        catch
        {
        }
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
