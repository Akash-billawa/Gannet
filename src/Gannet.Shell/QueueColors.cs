using System.Windows;
using System.Windows.Media;

namespace Gannet.Shell;

internal static class QueueColors
{
    private static readonly (byte R, byte G, byte B)[] CustomPalette =
    {
        (0xF5, 0x9E, 0x0B), (0xF4, 0x72, 0xB6), (0x22, 0xD3, 0xEE),
        (0xF9, 0x73, 0x16), (0x84, 0xCC, 0x16)
    };

    public static (Brush Fill, Brush Stroke, Brush Text) ForQueue(string lane, int customIndex)
    {
        var text = ThemeManager.GetBrush("TextPrimaryBrush");
        if (QueueNames.IsMainQueue(lane))
        {
            var main = AccentFor(lane, customIndex);
            return (Brush(main, 0x2E), Brush(main, 0x80), text);
        }
        if (QueueNames.IsSyncQueue(lane))
        {
            var sync = AccentFor(lane, customIndex);
            return (Brush(sync, 0x2A), Brush(sync, 0x80), text);
        }

        var color = AccentFor(lane, customIndex);
        return (Brush(color, 0x24), Brush(color, 0x78), text);
    }

    public static Color AccentFor(string lane, int customIndex)
    {
        if (QueueNames.IsMainQueue(lane))
        {
            return LaneColor("ScheduleMainLaneBrush", 0x3B, 0x82, 0xF6);
        }
        if (QueueNames.IsSyncQueue(lane))
        {
            return LaneColor("ScheduleSyncLaneBrush", 0xA7, 0x8B, 0xFA);
        }

        var color = CustomPalette[Math.Abs(customIndex) % CustomPalette.Length];
        return Color.FromRgb(color.R, color.G, color.B);
    }

    internal static SolidColorBrush Brush(Color color, byte a)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, color.R, color.G, color.B));
        brush.Freeze();
        return brush;
    }

    internal static SolidColorBrush Brush(byte r, byte g, byte b, byte a = 0xFF)
        => Brush(Color.FromRgb(r, g, b), a);

    // Lane hues live in the theme so the schedule canvas and its header legend
    // cannot disagree about what Main and Sync look like.
    private static Color LaneColor(string resourceKey, byte r, byte g, byte b)
        => (Application.Current?.TryFindResource(resourceKey) as SolidColorBrush)?.Color
           ?? Color.FromRgb(r, g, b);
}
