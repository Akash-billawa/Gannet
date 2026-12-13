using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Gannet.Core.Engine;
using Gannet.Core.Models;

namespace Gannet.Shell;

// Live per-task progress window: overall bar, per-segment chart, connection
// states and transfer statistics. It reads the row/engine through delegates so
// the manager remains the only owner of transfer state.
public partial class DownloadProgressDialog : Window
{
    internal sealed record StateChip(string Text, Brush Background, Brush Foreground);

    private static readonly Brush RemainingBrush = Frozen(32, 255, 255, 255);
    private static readonly Brush RunningGradient = CreateFluentGradient(Color.FromRgb(56, 189, 248), Color.FromRgb(37, 99, 235));
    private static readonly Brush PausedGradient = CreateFluentGradient(Color.FromRgb(251, 191, 36), Color.FromRgb(217, 119, 6));
    private static readonly Brush ErrorGradient = CreateFluentGradient(Color.FromRgb(248, 113, 113), Color.FromRgb(220, 38, 38));
    private static readonly Brush CompleteGradient = CreateFluentGradient(Color.FromRgb(52, 211, 153), Color.FromRgb(16, 185, 129));

    private static LinearGradientBrush CreateFluentGradient(Color start, Color end)
    {
        var brush = new LinearGradientBrush(start, end, new Point(0, 0), new Point(1, 0));
        brush.Freeze();
        return brush;
    }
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
    private readonly Action<DownloadRow> _cancelWithUndo;
    private readonly Action<DownloadRow> _cancelDeletePartial;
    private readonly Action<DownloadRow> _torrentRemoveKeep;
    private readonly Action<DownloadRow> _torrentRemoveDelete;
    private readonly Gannet.Shell.AppSettings? _settings;
    private readonly Action? _persist;
    private readonly DispatcherTimer _timer;
    private bool _terminal;
    private bool _collapsed;
    private string _activeTab = "info";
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
        Action<DownloadRow> cancelWithUndo, Action<DownloadRow> cancelDeletePartial,
        Action<DownloadRow> torrentRemoveKeep, Action<DownloadRow> torrentRemoveDelete,
        Gannet.Shell.AppSettings? settings = null, Action? persist = null)
    {
        InitializeComponent();
        _row = row;
        _snapshots = snapshots;
        _pause = pause;
        _resume = resume;
        _cancelWithUndo = cancelWithUndo;
        _cancelDeletePartial = cancelDeletePartial;
        _torrentRemoveKeep = torrentRemoveKeep;
        _torrentRemoveDelete = torrentRemoveDelete;
        _settings = settings;
        _persist = persist;
        ThreadCountBox.ItemsSource = new[] { 1, 2, 4, 8, 16, 24, 32 };
        ThreadCountBox.SelectedItem = row.Connections;
        ThreadUseGlobalSwitch.IsChecked = row.ConnectionsUseGlobal;
        SpeedLimitUnlimitedSwitch.IsChecked = row.SpeedLimitKbPerSec is null;
        SpeedLimitBox.Text = (row.SpeedLimitKbPerSec ?? 512).ToString();
        SyncSpeedLimitPanel();
        ShutdownOnCompleteSwitch.IsChecked = row.ShutdownOnComplete;
        ShutdownAllSwitch.IsChecked = settings?.ShutdownWhenAllComplete ?? false;
        ShutdownOnCompleteHint.Text = row.ShutdownOnComplete ? "Enabled" : "Disabled";
        ShutdownAllHint.Text = (settings?.ShutdownWhenAllComplete ?? false) ? "Enabled" : "Disabled";
        var effectiveCompletion = row.ShowCompletionDialog ?? _settings?.ShowDownloadCompleteDialog ?? true;
        CompletionDialogSwitch.IsChecked = effectiveCompletion;
        CompletionDialogHint.Text = effectiveCompletion ? "Enabled" : "Disabled";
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
            Title = string.IsNullOrEmpty(_row.PercentText) || _row.PercentText == "--"
                ? $"Download Progress - {_row.FileNameText}"
                : $"{_row.PercentText} {_row.FileNameText}";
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

            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(_row.SpeedText) && _row.SpeedText != "--") parts.Add(_row.SpeedText);
            if (!string.IsNullOrWhiteSpace(_row.SizeText) && _row.SizeText != "--")
            {
                var transferred = Human(_row.Downloaded);
                parts.Add($"{transferred} / {_row.SizeText}");
            }
            else if (_row.Downloaded > 0)
            {
                parts.Add(Human(_row.Downloaded));
            }
            if (!string.IsNullOrWhiteSpace(_row.TimeLeftText) && _row.TimeLeftText != "--") parts.Add($"{_row.TimeLeftText} left");
            CompactTelemetryText.Text = string.Join("  •  ", parts);
            CompactTelemetryText.Visibility = parts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

            var running = _row.State == DownloadState.Running;
            var paused = _row.State == DownloadState.Paused;
            var queued = _row.State == DownloadState.Queued;
            var seeding = _row.State == DownloadState.Seeding;
            var stalled = _row.State == DownloadState.Stalled;
            PauseButton.Content = paused ? "Resume" : "Pause";
            PauseButton.IsEnabled = running || paused;
            CancelDownloadButton.IsEnabled = running || paused || queued || seeding || stalled;

            if (CancelConfirmPanel.Visibility == Visibility.Visible
                && _row.State is DownloadState.Completed or DownloadState.Cancelled or DownloadState.Error or DownloadState.Seeding)
            {
                HideCancelConfirm();
            }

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

    private Brush ResolveProgressBrush() => _row.State switch
    {
        DownloadState.Paused => PausedGradient,
        DownloadState.Error => ErrorGradient,
        DownloadState.Completed or DownloadState.Seeding => CompleteGradient,
        _ => RunningGradient
    };

    private void DrawSegments(IReadOnlyList<ConnectionSnapshot> snapshots)
    {
        var width = SegmentCanvas.ActualWidth;
        if (double.IsNaN(width) || width < 2) width = 560;
        const double top = 0;
        var height = SegmentCanvas.ActualHeight;
        if (double.IsNaN(height) || height < 2) height = 8;
        var radius = height / 2d;
        var total = Math.Max(_row.TotalSize, _row.Downloaded);
        if (total <= 0) total = 1;

        var barBrush = ResolveProgressBrush();

        if (snapshots.Count == 0)
        {
            // Stream rows (HLS/DASH/yt-dlp) have no per-segment snapshots, so
            // the chart used to mirror the old thin bar exactly. It is now the
            // single unified bar: one background, one animated aggregate fill.
            if (_aggregateFill is null || Math.Abs(_aggregateCanvasWidth - width) > 0.5)
            {
                SegmentCanvas.Children.Clear();
                AddBar(0, top, width, height, RemainingBrush, radius);
                _aggregateFill = new Rectangle
                {
                    Height = height,
                    Fill = barBrush,
                    Width = 0,
                    RadiusX = radius,
                    RadiusY = radius
                };
                Canvas.SetLeft(_aggregateFill, 0);
                Canvas.SetTop(_aggregateFill, top);
                SegmentCanvas.Children.Add(_aggregateFill);
                _aggregateCanvasWidth = width;
                _aggregateFillWidth = 0;
            }
            else
            {
                _aggregateFill.Fill = barBrush;
            }
            AnimateAggregateFill(Math.Clamp(width * _row.Percent / 100d, 0, width));
            return;
        }

        _aggregateFill = null;
        SegmentCanvas.Children.Clear();

        AddBar(0, top, width, height, RemainingBrush, radius);
        const double gap = 2.0;
        foreach (var segment in snapshots)
        {
            var length = Math.Max(segment.End - segment.Start + 1, 1);
            var x = width * segment.Start / total;
            var w = Math.Max(1, width * length / total);
            var segW = Math.Max(1, w - gap);
            var chunkRadius = Math.Min(radius, segW / 2d);
            AddBar(x + gap / 2d, top, segW, height, RemainingBrush, chunkRadius);
            var ratio = Math.Clamp(segment.Downloaded / (double)length, 0, 1);
            if (ratio > 0)
            {
                var filledW = Math.Max(1, segW * ratio);
                var fillRadius = Math.Min(radius, filledW / 2d);
                AddBar(x + gap / 2d, top, filledW, height, barBrush, fillRadius);
            }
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

    internal static string SegmentChipLabel(ConnectionSnapshot s) => s.Status switch
    {
        SegmentStatus.Running => s.Downloaded == 0 ? "connecting" : "downloading",
        SegmentStatus.Pending => "pending",
        _ => "done"
    };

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
            var (bg, fg) = s.Status switch
            {
                SegmentStatus.Running => (RunningBg, RunningFg),
                SegmentStatus.Pending => (PendingBg, PendingFg),
                _ => (DoneBg, DoneFg)
            };
            var label = SegmentChipLabel(s);
            return new StateChip($"C{s.Connection} seg{s.Segment} {label}", bg, fg);
        }).ToList();
    }

    private void AddBar(double x, double y, double width, double height, Brush brush, double radius = 0)
    {
        if (width <= 0) return;
        var rect = new Rectangle
        {
            Width = width,
            Height = height,
            Fill = brush,
            RadiusX = radius,
            RadiusY = radius
        };
        Canvas.SetLeft(rect, x);
        Canvas.SetTop(rect, y);
        SegmentCanvas.Children.Add(rect);
    }

    private void OnSelectTab(object sender, RoutedEventArgs e)
    {
        var tab = sender == SpeedTabButton ? "speed" : sender == OnCompletionTabButton ? "oncompletion" : "info";
        _activeTab = tab;
        InfoTabButton.Tag = tab == "info" ? "active" : "";
        SpeedTabButton.Tag = tab == "speed" ? "active" : "";
        OnCompletionTabButton.Tag = tab == "oncompletion" ? "active" : "";
        InfoPanel.Visibility = tab == "info" ? Visibility.Visible : Visibility.Collapsed;
        SpeedPanel.Visibility = tab == "speed" ? Visibility.Visible : Visibility.Collapsed;
        OnCompletionPanel.Visibility = tab == "oncompletion" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnCollapse(object sender, RoutedEventArgs e)
    {
        _collapsed = !_collapsed;
        DetailsDrawer.Visibility = _collapsed ? Visibility.Collapsed : Visibility.Visible;
        TabStrip.Visibility = _collapsed ? Visibility.Collapsed : Visibility.Visible;
        TabPages.Visibility = _collapsed ? Visibility.Collapsed : Visibility.Visible;
        CollapseChevron.Data = Geometry.Parse(_collapsed ? "M 2 1 L 10 8.5 L 18 1" : "M 2 8 L 10 1.5 L 18 8");
        CollapseButton.ToolTip = _collapsed ? "Expand details (show statistics & settings)" : "Collapse details (compact view)";
        CollapseButton.Tag = _collapsed ? "Up" : "Down";
    }

    private void SyncSpeedLimitPanel()
    {
        var unlimited = SpeedLimitUnlimitedSwitch.IsChecked == true;
        SpeedLimitValuePanel.Visibility = unlimited ? Visibility.Collapsed : Visibility.Visible;
        SpeedLimitHintText.Text = unlimited ? "Unlimited" : "Limited";
        // Thread count: effective value follows global settings when the
        // switch is on; the combo is then decorative only.
        var useGlobal = ThreadUseGlobalSwitch.IsChecked == true;
        ThreadCountBox.IsEnabled = !useGlobal;
        ThreadCountBox.Opacity = useGlobal ? 0.55 : 1;
    }

    private void OnThreadUseGlobalChanged(object sender, RoutedEventArgs e)
    {
        _row.ConnectionsUseGlobal = ThreadUseGlobalSwitch.IsChecked == true;
        SyncSpeedLimitPanel();
        _persist?.Invoke();
    }

    private void OnThreadCountChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ThreadCountBox.SelectedItem is not int value) return;
        if (_row.Connections != value) _row.Connections = value;
        _persist?.Invoke();
    }

    private void OnSpeedLimitChanged(object sender, RoutedEventArgs e)
    {
        var unlimited = SpeedLimitUnlimitedSwitch.IsChecked == true;
        _row.SpeedLimitKbPerSec = unlimited
            ? null
            : Math.Max(1, int.TryParse(SpeedLimitBox.Text, out var value) && value > 0 ? value : 512);
        if (!unlimited) SpeedLimitBox.Text = (_row.SpeedLimitKbPerSec ?? 1).ToString();
        SyncSpeedLimitPanel();
        _persist?.Invoke();
    }

    private void OnSpeedLimitBoxLostFocus(object sender, RoutedEventArgs e)
    {
        if (SpeedLimitUnlimitedSwitch.IsChecked == true) return;
        if (!int.TryParse(SpeedLimitBox.Text, out var value) || value <= 0)
        {
            SpeedLimitBox.Text = (_row.SpeedLimitKbPerSec ?? 1).ToString();
            return;
        }
        _row.SpeedLimitKbPerSec = value;
        _persist?.Invoke();
    }

    private void OnShutdownOnCompleteChanged(object sender, RoutedEventArgs e)
    {
        _row.ShutdownOnComplete = ShutdownOnCompleteSwitch.IsChecked == true;
        ShutdownOnCompleteHint.Text = _row.ShutdownOnComplete ? "Enabled" : "Disabled";
        _persist?.Invoke();
    }

    private void OnShutdownAllChanged(object sender, RoutedEventArgs e)
    {
        if (_settings is not null)
        {
            _settings.ShutdownWhenAllComplete = ShutdownAllSwitch.IsChecked == true;
            ShutdownAllHint.Text = _settings.ShutdownWhenAllComplete ? "Enabled" : "Disabled";
            _persist?.Invoke();
        }
    }

    private void OnCompletionDialogChanged(object sender, RoutedEventArgs e)
    {
        var effective = CompletionDialogSwitch.IsChecked == true;
        _row.ShowCompletionDialog = effective;
        CompletionDialogHint.Text = effective ? "Enabled" : "Disabled";
        _persist?.Invoke();
    }

    private void OnPauseResume(object sender, RoutedEventArgs e)
    {
        if (_row.State == DownloadState.Running) _pause(_row);
        else if (_row.State == DownloadState.Paused) _resume(_row);
        Refresh();
    }

    private void OnHide(object sender, RoutedEventArgs e) => Hide();

    private void OnCancelDownload(object sender, RoutedEventArgs e)
    {
        if (_terminal) return;
        if (_row.State is DownloadState.Completed or DownloadState.Cancelled or DownloadState.Error or DownloadState.Seeding) return;

        if (!CancelConfirmationPolicy.RequiresInlineConfirmation(_settings, _row))
        {
            _cancelWithUndo(_row);
            Refresh();
            return;
        }

        ShowCancelConfirm(CancelConfirmationPolicy.IsTorrent(_row));
    }

    private void ShowCancelConfirm(bool torrent)
    {
        CancelConfirmPanel.Visibility = Visibility.Visible;
        if (torrent)
        {
            CancelConfirmMessage.Text = Strings.GetOr("cancel-torrent-question",
                "Remove this torrent? Files you already downloaded can be kept.");
            KeepDownloadingButton.Visibility = Visibility.Visible;
            KeepDownloadingButton.IsDefault = false;
            KeepDownloadingButton.IsCancel = true;
            PauseFromConfirmButton.Visibility = Visibility.Visible;
            ConfirmCancelButton.Visibility = Visibility.Collapsed;
            ConfirmDeletePartialCheck.Visibility = Visibility.Collapsed;
            TorrentRemoveKeepButton.Visibility = Visibility.Visible;
            TorrentRemoveKeepButton.IsDefault = true;
            TorrentRemoveDeleteButton.Visibility = Visibility.Visible;
        }
        else
        {
            CancelConfirmMessage.Text = Strings.GetOr("cancel-download-question",
                "Cancel this download? Downloaded data is kept so the download can be resumed.");
            KeepDownloadingButton.Visibility = Visibility.Visible;
            KeepDownloadingButton.IsDefault = true;
            KeepDownloadingButton.IsCancel = true;
            PauseFromConfirmButton.Visibility = Visibility.Visible;
            ConfirmCancelButton.Visibility = Visibility.Visible;
            ConfirmDeletePartialCheck.Visibility = Visibility.Visible;
            ConfirmDeletePartialCheck.IsChecked = false;
            TorrentRemoveKeepButton.Visibility = Visibility.Collapsed;
            TorrentRemoveDeleteButton.Visibility = Visibility.Collapsed;
        }
        KeepDownloadingButton.Focus();
    }

    private void HideCancelConfirm()
    {
        CancelConfirmPanel.Visibility = Visibility.Collapsed;
        KeepDownloadingButton.IsDefault = false;
        TorrentRemoveKeepButton.IsDefault = false;
    }

    private void OnKeepDownloading(object sender, RoutedEventArgs e)
    {
        HideCancelConfirm();
    }

    private void OnPauseFromConfirm(object sender, RoutedEventArgs e)
    {
        if (_row.State is DownloadState.Running or DownloadState.Seeding or DownloadState.Queued)
        {
            _pause(_row);
        }
        HideCancelConfirm();
        Refresh();
    }

    private bool IsRowActiveForConfirmCancel() => _row.State is DownloadState.Probing
        or DownloadState.Running or DownloadState.Paused or DownloadState.Queued
        or DownloadState.Seeding or DownloadState.Stalled;

    private void OnConfirmCancel(object sender, RoutedEventArgs e)
    {
        if (!IsRowActiveForConfirmCancel())
        {
            HideCancelConfirm();
            Refresh();
            return;
        }
        if (ConfirmDeletePartialCheck.IsChecked == true) _cancelDeletePartial(_row);
        else _cancelWithUndo(_row);
        HideCancelConfirm();
        Refresh();
    }

    private void OnTorrentRemoveKeep(object sender, RoutedEventArgs e)
    {
        if (!IsRowActiveForConfirmCancel())
        {
            HideCancelConfirm();
            Refresh();
            return;
        }
        _torrentRemoveKeep(_row);
        HideCancelConfirm();
        Refresh();
    }

    private void OnTorrentRemoveDelete(object sender, RoutedEventArgs e)
    {
        if (!IsRowActiveForConfirmCancel())
        {
            HideCancelConfirm();
            Refresh();
            return;
        }
        _torrentRemoveDelete(_row);
        HideCancelConfirm();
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
