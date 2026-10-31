using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using ReaDM.Core.Engine;
using ReaDM.Core.Models;

namespace ReaDM.Shell;

// Live per-task progress window: overall bar, per-segment chart, connection
// states and transfer statistics. It reads the row/engine through delegates so
// the manager remains the only owner of transfer state.
public partial class DownloadProgressDialog : Window
{
    internal sealed record StateChip(string Text, Brush Background, Brush Foreground);

    private static readonly Brush RemainingBrush = Frozen(40, 230, 237, 243);
    private static readonly Brush DownloadedBrush = Frozen(255, 31, 111, 235);
    private static readonly Brush StartBrush = Frozen(255, 247, 120, 186);
    private static readonly Brush RunningBg = Frozen(70, 31, 111, 235);
    private static readonly Brush RunningFg = Frozen(255, 88, 166, 255);
    private static readonly Brush PendingBg = Frozen(60, 110, 118, 129);
    private static readonly Brush PendingFg = Frozen(255, 139, 148, 158);
    private static readonly Brush DoneBg = Frozen(80, 35, 134, 54);
    private static readonly Brush DoneFg = Frozen(255, 63, 185, 80);

    private readonly DownloadRow _row;
    private readonly Func<IReadOnlyList<ConnectionSnapshot>> _snapshots;
    private readonly Action<DownloadRow> _pause;
    private readonly Action<DownloadRow> _resume;
    private readonly Action<DownloadRow> _cancel;
    private readonly Action<DownloadRow> _cancelDelete;
    private readonly DispatcherTimer _timer;
    private bool _terminal;
    // Aggregate fill for stream rows (no per-segment snapshots); animated so
    // the unified bar glides between ticks instead of snapping. The commanded
    // width is tracked separately because the local Width property does not
    // reflect a held animation's current value.
    private Rectangle? _aggregateFill;
    private double _aggregateCanvasWidth;
    private double _aggregateFillWidth;

    public DownloadProgressDialog(DownloadRow row,
        Func<IReadOnlyList<ConnectionSnapshot>> snapshots,
        Action<DownloadRow> pause, Action<DownloadRow> resume,
        Action<DownloadRow> cancel, Action<DownloadRow> cancelDelete)
    {
        InitializeComponent();
        _row = row;
        _snapshots = snapshots;
        _pause = pause;
        _resume = resume;
        _cancel = cancel;
        _cancelDelete = cancelDelete;
        Title = $"Download Progress - {row.FileNameText}";
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += (_, _) => Refresh();
        Loaded += (_, _) => { Refresh(); _timer.Start(); };
        Closed += (_, _) => _timer.Stop();
    }

    internal int SegmentBarCount => SegmentCanvas.Children.Count;
    internal int ConnectionChipCount => ConnectionStates.Items.Count;
    internal string ShownPercent => PercentText.Text;

    internal void CloseForTerminal()
    {
        if (_terminal) return;
        _terminal = true;
        _timer.Stop();
        Close();
    }

    internal void Refresh()
    {
        try
        {
            FileText.Text = _row.FileNameText;
            StatusText.Text = _row.StatusText;
            var phase = _row.PhaseText;
            PhaseValue.Text = phase;
            PhaseValue.Visibility = string.IsNullOrEmpty(phase) ? Visibility.Collapsed : Visibility.Visible;
            PercentText.Text = _row.PercentText;
            PathValue.Text = _row.TargetPath;
            SizeValue.Text = _row.SizeText;
            SpeedValue.Text = _row.SpeedText;
            AverageValue.Text = _row.AverageSpeedText;
            TimeLeftValue.Text = _row.TimeLeftText;
            TransferredValue.Text = Human(_row.Downloaded);
            ElapsedValue.Text = _row.ElapsedText;
            ResumeValue.Text = _row.ResumeText;

            var running = _row.State == DownloadState.Running;
            var paused = _row.State == DownloadState.Paused;
            var queued = _row.State == DownloadState.Queued;
            PauseButton.Content = paused ? "Resume" : "Pause";
            PauseButton.IsEnabled = running || paused;
            StopButton.IsEnabled = running || queued;
            CancelButton.IsEnabled = running || paused || queued;

            var snapshots = _snapshots();
            DrawSegments(snapshots);
            UpdateChips(snapshots);
        }
        catch
        {
            // The owning row can disappear while the window is closing; the
            // timer stops on terminal close, so a single failed tick is benign.
        }
    }

    private void DrawSegments(IReadOnlyList<ConnectionSnapshot> snapshots)
    {
        var width = SegmentCanvas.ActualWidth;
        if (double.IsNaN(width) || width < 2) width = 560;
        const double top = 4;
        const double height = 44;
        var total = Math.Max(_row.TotalSize, _row.Downloaded);
        if (total <= 0) total = 1;

        if (snapshots.Count == 0)
        {
            // Stream rows (HLS/DASH/yt-dlp) have no per-segment snapshots, so
            // the chart used to mirror the old thin bar exactly. It is now the
            // single unified bar: one background, one animated aggregate fill.
            if (_aggregateFill is null || Math.Abs(_aggregateCanvasWidth - width) > 0.5)
            {
                SegmentCanvas.Children.Clear();
                AddBar(0, top, width, height, RemainingBrush);
                _aggregateFill = new Rectangle { Height = height, Fill = DownloadedBrush, Width = 0 };
                Canvas.SetLeft(_aggregateFill, 0);
                Canvas.SetTop(_aggregateFill, top);
                SegmentCanvas.Children.Add(_aggregateFill);
                _aggregateCanvasWidth = width;
                _aggregateFillWidth = 0;
            }
            AnimateAggregateFill(Math.Clamp(width * _row.Percent / 100d, 0, width));
            return;
        }

        _aggregateFill = null;
        SegmentCanvas.Children.Clear();

        AddBar(0, top, width, height, RemainingBrush);
        foreach (var segment in snapshots)
        {
            var length = Math.Max(segment.End - segment.Start + 1, 1);
            var x = width * segment.Start / total;
            var w = Math.Max(1, width * length / total);
            AddBar(x, top, w, height, RemainingBrush);
            var ratio = Math.Clamp(segment.Downloaded / (double)length, 0, 1);
            AddBar(x, top, w * ratio, height, DownloadedBrush);
            AddBar(x, top, Math.Min(2.5, w), height, StartBrush);
        }
    }

    private void AnimateAggregateFill(double target)
    {
        if (_aggregateFill is null) return;
        if (Math.Abs(_aggregateFillWidth - target) < 0.5)
        {
            _aggregateFill.BeginAnimation(WidthProperty, null);
            _aggregateFill.Width = target;
            _aggregateFillWidth = target;
            return;
        }
        var animation = new DoubleAnimation
        {
            From = _aggregateFillWidth,
            To = target,
            Duration = TimeSpan.FromMilliseconds(220),
            FillBehavior = FillBehavior.HoldEnd
        };
        animation.EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut };
        _aggregateFill.BeginAnimation(WidthProperty, animation);
        _aggregateFillWidth = target;
    }

    private void UpdateChips(IReadOnlyList<ConnectionSnapshot> snapshots)
    {
        if (snapshots.Count == 0)
        {
            ConnectionStates.ItemsSource = new[]
            {
                new StateChip("single stream", PendingBg, PendingFg)
            };
            return;
        }

        ConnectionStates.ItemsSource = snapshots.Select(s =>
        {
            var (bg, fg, label) = s.Status switch
            {
                SegmentStatus.Running => (RunningBg, RunningFg, "downloading"),
                SegmentStatus.Pending => (PendingBg, PendingFg, "pending"),
                _ => (DoneBg, DoneFg, "done")
            };
            return new StateChip($"C{s.Connection} seg{s.Segment} {label}", bg, fg);
        }).ToList();
    }

    private void AddBar(double x, double y, double width, double height, Brush brush)
    {
        if (width <= 0) return;
        var rect = new Rectangle
        {
            Width = width,
            Height = height,
            Fill = brush
        };
        Canvas.SetLeft(rect, x);
        Canvas.SetTop(rect, y);
        SegmentCanvas.Children.Add(rect);
    }

    private void OnPauseResume(object sender, RoutedEventArgs e)
    {
        if (_row.State == DownloadState.Running) _pause(_row);
        else if (_row.State == DownloadState.Paused) _resume(_row);
        Refresh();
    }

    private void OnStop(object sender, RoutedEventArgs e)
    {
        _cancel(_row);
        Refresh();
    }

    private void OnHide(object sender, RoutedEventArgs e) => Hide();

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        if (DeletePartialCheck.IsChecked == true) _cancelDelete(_row);
        else _cancel(_row);
        Refresh();
    }

    private static Brush Frozen(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private static string Human(long bytes) => bytes switch
    {
        >= 1024L * 1024 * 1024 => $"{bytes / (1024d * 1024 * 1024):F2} GB",
        >= 1024L * 1024 => $"{bytes / (1024d * 1024):F1} MB",
        >= 1024 => $"{bytes / 1024d:F1} KB",
        _ => $"{bytes} B"
    };
}
