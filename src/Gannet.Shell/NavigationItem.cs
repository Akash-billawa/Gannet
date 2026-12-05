using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Gannet.Shell;

// One row in the flat left-rail navigation. Categories and queues share the
// model so both lists can use the same item template; queue entries carry the
// lane name for the inline start/stop micro-toggles and a live context menu.
public sealed class NavigationItem : INotifyPropertyChanged
{
    private int _count;
    private Brush? _iconBrush;
    private Brush? _tileBrush;

    public string Label { get; init; } = "";
    public string Tag { get; init; } = "";
    public string IconData { get; init; } = "";
    public string Accent { get; init; } = "#9CA3AF";
    public bool IsQueue { get; init; }
    public string QueueName { get; init; } = "";
    public bool IsSync { get; init; }
    // Saved Site Grabber projects render under their header; the id keeps the
    // rail tag ("G:<id>") separate from category and queue tags.
    public bool IsProject { get; init; }
    public string ProjectId { get; init; } = "";
    public Thickness ItemMargin { get; init; }
    public ContextMenu? ContextMenu { get; init; }
    public string AutomationName { get; init; } = "";

    public int Count
    {
        get => _count;
        set
        {
            if (_count == value) return;
            _count = value;
            OnPropertyChanged(nameof(Count));
            OnPropertyChanged(nameof(CountText));
            OnPropertyChanged(nameof(CountVisibility));
        }
    }

    public string CountText => _count > 999 ? "999+" : _count.ToString(CultureInfo.InvariantCulture);

    public Visibility CountVisibility =>
        _count > 0 || string.Equals(Tag, "All", StringComparison.Ordinal) ? Visibility.Visible : Visibility.Collapsed;

    public Brush IconBrush => _iconBrush ??= CreateBrush(Accent, 255);

    public Brush IconTileBrush => _tileBrush ??= CreateBrush(Accent, 26);

    private static Brush CreateBrush(string hex, byte alpha)
    {
        var color = (Color)ColorConverter.ConvertFromString(hex);
        var brush = new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));
        brush.Freeze();
        return brush;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
