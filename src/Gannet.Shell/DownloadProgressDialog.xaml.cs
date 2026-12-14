using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Gannet.Core.Engine;
using Gannet.Core.Models;
using Gannet.Shell.Services;

namespace Gannet.Shell;

// Live per-task progress window: compact status card, expandable details/speed/after
// drawer, inline cancel confirmation, and same-window terminal state morphing.
public partial class DownloadProgressDialog : Window
{
    private static readonly Brush RunningGradient = CreateFluentGradient(Color.FromRgb(56, 189, 248), Color.FromRgb(37, 99, 235));
    private static readonly Brush PausedGradient = CreateFluentGradient(Color.FromRgb(251, 191, 36), Color.FromRgb(217, 119, 6));
    private static readonly Brush ErrorGradient = CreateFluentGradient(Color.FromRgb(248, 113, 113), Color.FromRgb(220, 38, 38));
    private static readonly Brush CompleteGradient = CreateFluentGradient(Color.FromRgb(52, 211, 153), Color.FromRgb(16, 185, 129));
    private static readonly Brush FallbackMutedBrush = FrozenBrush(Color.FromRgb(138, 147, 160));
    private static readonly Brush FallbackAccentBrush = FrozenBrush(Color.FromRgb(242, 244, 247));
    private static readonly Brush FallbackHairlineBrush = FrozenBrush(Color.FromArgb(46, 255, 255, 255));

    private static LinearGradientBrush CreateFluentGradient(Color start, Color end)
    {
        var brush = new LinearGradientBrush(start, end, new Point(0, 0), new Point(1, 0));
        brush.Freeze();
        return brush;
    }

    private static SolidColorBrush FrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private readonly DownloadRow _row;
    private readonly Func<IReadOnlyList<ConnectionSnapshot>> _snapshots;
    private readonly Action<DownloadRow> _pause;
    private readonly Action<DownloadRow> _resume;
    private readonly Action<DownloadRow> _cancelWithUndo;
    private readonly Action<DownloadRow> _cancelDeletePartial;
    private readonly Action<DownloadRow> _torrentRemoveKeep;
    private readonly Action<DownloadRow> _torrentRemoveDelete;
    private readonly AppSettings? _settings;
    private readonly Action? _persist;
    private readonly Action<DownloadRow, int?>? _setSpeedLimit;
    private readonly Action<DownloadRow, int?>? _setUploadLimit;
    private readonly Func<DownloadRow, bool>? _supportsLiveSpeedLimit;
    private readonly Action<DownloadRow>? _retry;
    private readonly Action<DownloadRow>? _refreshLink;
    private readonly Action<DownloadRow>? _openFile;
    private readonly Action<DownloadRow>? _openFolder;
    private readonly int _cascadeIndex;
    private readonly Func<DownloadRow, int>? _queuePosition;
    private readonly Func<DownloadRow, string?>? _queuedStartText;
    private readonly DispatcherTimer _timer;
    private readonly List<double> _speedSamples = new();
    private readonly List<double> _graphSamples = new();
    private readonly List<double> _uploadSamples = new();

    private bool _terminal;
    private bool _keepForTerminal;
    private bool _terminalShown;
    private bool _detailsExpanded;
    private bool _detailsAnimating;
    private DoubleAnimation? _detailsHeightAnimation;
    private Storyboard? _reconnectPulse;
    private bool _reconnectPulseRunning;
    private bool _loadingControls;
    private bool _applyingSpeedLimit;
    private bool _applyingUploadLimit;
    private bool _hasSavedPlacement;
    private DateTime _lastSampleAtUtc;
    private long _lastSampleDownloaded;
    private double _smoothedSpeed;
    private int _sampleCount;
    private string _lastProgressAutomationName = string.Empty;
    private string _smokeSpeedText = string.Empty;
    private string _smokeAverageSpeedText = string.Empty;
    private string _smokeTimeLeftText = string.Empty;
    private string? _reconnectFrozenElapsedText;
    private ProgressDisplayState _lastDisplayState;
    private bool _cancelConfirmSeedMode;
    private string _magnetTrackerCopyValue = string.Empty;

    public DownloadProgressDialog(
        DownloadRow row,
        Func<IReadOnlyList<ConnectionSnapshot>> snapshots,
        Action<DownloadRow> pause,
        Action<DownloadRow> resume,
        Action<DownloadRow> cancelWithUndo,
        Action<DownloadRow> cancelDeletePartial,
        Action<DownloadRow> torrentRemoveKeep,
        Action<DownloadRow> torrentRemoveDelete,
        AppSettings? settings = null,
        Action? persist = null,
        Action<DownloadRow, int?>? setSpeedLimit = null,
        Func<DownloadRow, bool>? supportsLiveSpeedLimit = null,
        Action<DownloadRow>? retry = null,
        Action<DownloadRow>? refreshLink = null,
        Action<DownloadRow>? openFile = null,
        Action<DownloadRow>? openFolder = null,
        int cascadeIndex = 0,
        Func<DownloadRow, int>? queuePosition = null,
        Func<DownloadRow, string?>? queuedStartText = null,
        Action<DownloadRow, int?>? setUploadLimit = null)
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
        _setSpeedLimit = setSpeedLimit;
        _setUploadLimit = setUploadLimit;
        _supportsLiveSpeedLimit = supportsLiveSpeedLimit;
        _retry = retry;
        _refreshLink = refreshLink;
        _openFile = openFile;
        _openFolder = openFolder;
        _cascadeIndex = Math.Max(0, cascadeIndex);
        _queuePosition = queuePosition;
        _queuedStartText = queuedStartText;

        InitializeHeader();
        InitializeDrawerControls();
        ApplyInitialPlacement(onLoaded: false);

        var initialState = ProgressDisplayStateMapper.Map(row);
        _lastDisplayState = initialState;
        Title = $"{StateTitleText(initialState)} · {row.FileNameText}";
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += (_, _) => Refresh();
        Loaded += (_, _) =>
        {
            ApplyInitialPlacement(onLoaded: true);
            Refresh();
            _timer.Start();
        };
        DpiChanged += (_, _) =>
        {
            try
            {
                if (!IsLoaded) return;
                if (new WindowInteropHelper(this).Handle == IntPtr.Zero) return;
                ClampToVisibleWorkArea(this);
            }
            catch { }
        };
        Closed += (_, _) =>
        {
            _timer.Stop();
            StopReconnectPulse();
            SavePlacement();
        };
    }

    internal string ShownPercent => PercentText.Text;
    internal string SmokeSpeedText => _smokeSpeedText;
    internal string SmokeAverageSpeedText => _smokeAverageSpeedText;
    internal string SmokeTimeLeftText => _smokeTimeLeftText;

    internal static string SegmentChipLabel(ConnectionSnapshot s) => s.Status switch
    {
        SegmentStatus.Running => s.Downloaded == 0 ? "connecting" : "downloading",
        SegmentStatus.Pending => "pending",
        _ => "done"
    };

    internal static bool IsExpiredLink(DownloadRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var msg = row.ErrorMessage;
        if (string.IsNullOrWhiteSpace(msg)) return false;
        return msg.Contains("expired", StringComparison.OrdinalIgnoreCase)
            || msg.Contains("403", StringComparison.OrdinalIgnoreCase)
            || msg.Contains("410", StringComparison.OrdinalIgnoreCase)
            || msg.Contains("link", StringComparison.OrdinalIgnoreCase);
    }

    internal static string MiddleEllipsis(string? text, int maxChars)
    {
        if (string.IsNullOrEmpty(text) || maxChars <= 0) return string.Empty;
        if (text.Length <= maxChars) return text;
        if (maxChars < 4) return text[..maxChars];
        var available = maxChars - 1;
        var headLen = (available + 1) / 2;
        var tailLen = available - headLen;
        return string.Concat(text.AsSpan(0, headLen), "\u2026", text.AsSpan(text.Length - tailLen));
    }

    internal static string FormatDuration(TimeSpan span) => ProgressFormat.FormatDurationShort(span);

    internal static string FormatStartedLabel(
        DateTime? startedUtc,
        DateTime nowLocal,
        CultureInfo culture,
        string todayLabel,
        string yesterdayLabel)
    {
        if (startedUtc is null) return string.Empty;
        var local = startedUtc.Value.ToLocalTime();
        var time = local.ToString("t", culture);
        var date = local.Date;
        var today = nowLocal.Date;
        if (date == today) return $"{todayLabel}, {time}";
        if (date == today.AddDays(-1)) return $"{yesterdayLabel}, {time}";
        return $"{local.ToString("d", culture)}, {time}";
    }

    internal static (double Left, double Top) ClampPositionToArea(
        double left, double top, double width, double height, Rect area)
    {
        if (double.IsNaN(left) || double.IsNaN(top)) return (area.Left, area.Top);
        var clampedLeft = width > area.Width
            ? area.Left + (area.Width - width) / 2.0
            : Math.Clamp(left, area.Left, area.Left + area.Width - width);
        var clampedTop = height > area.Height
            ? area.Top + (area.Height - height) / 2.0
            : Math.Clamp(top, area.Top, area.Top + area.Height - height);
        return (clampedLeft, clampedTop);
    }

    internal void KeepForTerminal()
    {
        if (_terminal) return;
        _keepForTerminal = true;
        Refresh();
    }

    internal void CloseForTerminal()
    {
        if (_terminal) return;
        _terminal = true;
        _timer.Stop();
        Close();
    }

    private const string GenericFileGeometry =
        "M5,4 A2,2 0 0 1 7,2 H14 L19,7 V20 A2,2 0 0 1 17,22 H7 A2,2 0 0 1 5,20 Z M14,2 V7 H19 M8.5,12.5 H15.5 M8.5,16.5 H13.5";

    internal static string FileTypeIconGeometry(string? kind)
    {
        var k = kind?.Trim();
        if (string.IsNullOrEmpty(k))
        {
            return GenericFileGeometry;
        }

        if (k.StartsWith("installer-", StringComparison.OrdinalIgnoreCase))
        {
            return "M12,3.5 V15 M7.5,10.5 L12,15 L16.5,10.5 M4,15 V19.5 H20 V15";
        }

        return k switch
        {
            _ when string.Equals(k, "document", StringComparison.OrdinalIgnoreCase)
                || string.Equals(k, "pdf", StringComparison.OrdinalIgnoreCase)
                || string.Equals(k, "text", StringComparison.OrdinalIgnoreCase)
                => "M5,2 H14 L19,7 V22 H5 Z M14,2 V7 H19 M8,11 H16 M8,14.5 H16 M8,18 H13",
            _ when string.Equals(k, "image", StringComparison.OrdinalIgnoreCase)
                => "M3,4 H21 V20 H3 Z M3,17 L8.5,11.5 L13,16 L16,13 L21,18 M15,7.5 A1.5,1.5 0 1 1 15,10.5 A1.5,1.5 0 1 1 15,7.5",
            _ when string.Equals(k, "video", StringComparison.OrdinalIgnoreCase)
                => "M3,5 H21 V19 H3 Z M10,8.5 L16,12 L10,15.5 Z",
            _ when string.Equals(k, "audio", StringComparison.OrdinalIgnoreCase)
                => "M8,17.5 V5 L18,3.5 V15.5 M8,17.5 A2.5,2 0 1 1 3,17.5 A2.5,2 0 1 1 8,17.5 M18,15.5 A2.5,2 0 1 1 13,15.5 A2.5,2 0 1 1 18,15.5",
            _ when string.Equals(k, "archive", StringComparison.OrdinalIgnoreCase)
                => "M4,4 H20 V20 H4 Z M12,4 V20 M9.5,7 H12 M12,9.5 H14.5 M9.5,12 H12 M12,14.5 H14.5 M9.5,17 H12",
            _ when string.Equals(k, "spreadsheet", StringComparison.OrdinalIgnoreCase)
                => "M3,4 H21 V20 H3 Z M3,9 H21 M3,14.5 H21 M9,4 V20 M15,4 V20",
            _ when string.Equals(k, "presentation", StringComparison.OrdinalIgnoreCase)
                => "M2.5,4 H21.5 M4,4 H20 V15 H4 Z M12,15 V19 M8,20.5 L12,18.5 L16,20.5",
            _ when string.Equals(k, "disc", StringComparison.OrdinalIgnoreCase)
                => "M12,3 A9,9 0 1 1 12,21 A9,9 0 1 1 12,3 M12,9.5 A2.5,2.5 0 1 1 12,14.5 A2.5,2.5 0 1 1 12,9.5",
            _ when string.Equals(k, "torrent", StringComparison.OrdinalIgnoreCase)
                => "M6,4 H10 V12 A2,2 0 0 0 14,12 V4 H18 V12 A6,6 0 0 1 6,12 Z M6,8 H10 M14,8 H18",
            _ when string.Equals(k, "sticker", StringComparison.OrdinalIgnoreCase)
                => "M12,3 A9,9 0 1 1 12,21 A9,9 0 1 1 12,3 M9,9.5 V10.5 M15,9.5 V10.5 M8.5,14 A4.5,4.5 0 0 0 15.5,14",
            _ => GenericFileGeometry
        };
    }

    private void InitializeHeader()
    {
        var badge = FileTypeBadge.For(_row.FileNameText);
        try
        {
            HeaderIcon.Data = Geometry.Parse(FileTypeIconGeometry(badge.Kind));
        }
        catch
        {
            HeaderIcon.Data = Geometry.Parse(FileTypeIconGeometry("other"));
        }
        AutomationProperties.SetName(HeaderIcon, badge.Tooltip);

        Brush? iconBrush = null;
        if (!string.IsNullOrWhiteSpace(_row.CategoryColorBrush))
        {
            iconBrush = TryFindResource(_row.CategoryColorBrush) as Brush;
            if (iconBrush is null)
            {
                try
                {
                    var color = (Color)ColorConverter.ConvertFromString(_row.CategoryColorBrush);
                    iconBrush = FrozenBrush(color);
                }
                catch { }
            }
        }
        HeaderIcon.Stroke = iconBrush ?? (TryFindResource("TextSecondaryBrush") as Brush) ?? FallbackMutedBrush;

        HeaderFileText.Text = _row.FileNameText;
        HeaderFileText.ToolTip = _row.FileNameText;

        var host = string.Empty;
        if (Uri.TryCreate(_row.Url, UriKind.Absolute, out var uri))
        {
            host = uri.Host;
        }
        HeaderDomainText.Text = host;
        HeaderDomainText.Visibility = string.IsNullOrEmpty(host) ? Visibility.Collapsed : Visibility.Visible;
        ResumableBadge.Visibility = ShowResumableBadge(ProgressDisplayStateMapper.Map(_row)) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void InitializeDrawerControls()
    {
        _loadingControls = true;
        try
        {
            _detailsExpanded = _settings?.ProgressDetailsExpanded ?? false;
            ApplyDetailsExpandedState(animate: false);
            TorrentRows.Visibility = _row.IsTorrentRow ? Visibility.Visible : Visibility.Collapsed;

            PathValueText.Text = MiddleEllipsis(_row.TargetPath, 44);
            PathValueText.ToolTip = _row.TargetPath;
            SourceLinkText.Text = MiddleEllipsis(_row.Url, 44);
            SourceLinkText.ToolTip = _row.Url;

            var supportsLive = _supportsLiveSpeedLimit?.Invoke(_row) ?? false;
            SpeedLimitRow.IsEnabled = supportsLive;
            SpeedLimitRow.ToolTip = supportsLive
                ? null
                : Strings.GetOr("speed-limit-live-only",
                    "The speed limit can only be changed during the download for direct downloads. For streams and torrents it applies on the next run.");
            SpeedLimitHintText.Text = supportsLive
                ? Strings.GetOr("speed-limit-hint-live", "Applies immediately")
                : Strings.GetOr("speed-limit-hint-next-run", "Applies on the next run");

            var limitOn = _row.SpeedLimitKbPerSec is > 0;
            SpeedLimitSwitch.IsChecked = limitOn;
            SpeedLimitBox.Text = (_row.SpeedLimitKbPerSec is > 0 ? _row.SpeedLimitKbPerSec.Value : 512)
                .ToString(CultureInfo.InvariantCulture);
            SpeedLimitBox.IsEnabled = supportsLive && limitOn;

            UploadLimitRow.Visibility = _row.IsTorrentRow ? Visibility.Visible : Visibility.Collapsed;
            var uploadBytes = _row.TorrentOverrides?.UploadLimitBytes ?? 0;
            var uploadOn = uploadBytes > 0;
            UploadLimitSwitch.IsChecked = uploadOn;
            UploadLimitBox.Text = (uploadOn ? Math.Max(1L, uploadBytes / 1024L) : 512L)
                .ToString(CultureInfo.InvariantCulture);
            UploadLimitBox.IsEnabled = uploadOn;
            UploadLimitHintText.Text = Strings.GetOr("upload-limit-hint-live", "Applies immediately");

            AfterDownloadLabel.Text = _row.IsTorrentRow
                ? Strings.GetOr("progress-when-download-finishes-before-seeding", "When the download finishes (before seeding)")
                : Strings.GetOr("progress-when-this-download-finishes", "When this download finishes");
            var seedGoal = _row.TorrentSeedGoalText;
            SeedGoalReadOnlyRow.Visibility = _row.IsTorrentRow && !string.IsNullOrWhiteSpace(seedGoal) ? Visibility.Visible : Visibility.Collapsed;
            SeedGoalReadOnlyValue.Text = seedGoal;

            var afterTag = _row.CloseProgressOnComplete
                ? "close-window"
                : (!string.IsNullOrWhiteSpace(_row.CompletionActionOverride)
                    ? _row.CompletionActionOverride
                    : (_settings?.CompletedFileAction ?? "none"));
            SelectComboByTag(AfterDownloadBox, afterTag, "none");

            var whenAllTag = AppSettings.EffectiveWhenAllFinish(_settings);
            SelectComboByTag(WhenAllFinishBox, whenAllTag, "none");
            UpdatePowerWarning(whenAllTag);
        }
        finally
        {
            _loadingControls = false;
        }
    }

    private void ApplyInitialPlacement(bool onLoaded)
    {
        if (!onLoaded)
        {
            if (_settings?.ProgressWindowPlacements is { } placements
                && placements.TryGetValue("progress", out var saved)
                && !double.IsNaN(saved.Left) && !double.IsNaN(saved.Top))
            {
                _hasSavedPlacement = true;
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = saved.Left + _cascadeIndex * 24;
                Top = saved.Top + _cascadeIndex * 24;
                ClampToVisibleWorkArea(this);
            }
            return;
        }

        if (_hasSavedPlacement)
        {
            ClampToVisibleWorkArea(this);
            return;
        }

        if (_cascadeIndex > 0)
        {
            Left += _cascadeIndex * 16;
            Top += _cascadeIndex * 16;
        }
        ClampToVisibleWorkArea(this);
    }

    private static void ClampToVisibleWorkArea(Window window)
    {
        Rect area = Rect.Empty;
        try
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (handle != IntPtr.Zero)
            {
                area = WindowWorkArea.WorkAreaDips(handle);
            }
        }
        catch { }

        if (area.IsEmpty || area.Width <= 0 || area.Height <= 0)
        {
            var virtualArea = new Rect(
                SystemParameters.VirtualScreenLeft,
                SystemParameters.VirtualScreenTop,
                SystemParameters.VirtualScreenWidth,
                SystemParameters.VirtualScreenHeight);
            area = virtualArea.Width > 0 && virtualArea.Height > 0
                ? virtualArea
                : SystemParameters.WorkArea;
        }

        var w = double.IsNaN(window.Width) || window.Width <= 0 ? window.ActualWidth : window.Width;
        var h = double.IsNaN(window.Height) || window.Height <= 0 ? window.ActualHeight : window.Height;
        if (w <= 0) w = 460;
        if (h <= 0) h = 220;
        var (left, top) = ClampPositionToArea(window.Left, window.Top, w, h, area);
        window.Left = left;
        window.Top = top;
    }

    private void SavePlacement()
    {
        if (_settings is null || WindowState == WindowState.Minimized) return;
        if (double.IsNaN(Left) || double.IsNaN(Top)) return;
        try
        {
            _settings.ProgressWindowPlacements ??= new Dictionary<string, ProgressWindowPlacement>(StringComparer.Ordinal);
            var w = double.IsNaN(ActualWidth) || ActualWidth <= 0 ? Width : ActualWidth;
            var h = double.IsNaN(ActualHeight) || ActualHeight <= 0 ? Height : ActualHeight;
            _settings.ProgressWindowPlacements["progress"] = new ProgressWindowPlacement(Left, Top, w, h);
            _settings.Save();
        }
        catch { }
    }

    internal void Refresh()
    {
        if (!IsVisible || WindowState == WindowState.Minimized) return;

        try
        {
            var state = ProgressDisplayStateMapper.Map(_row);
            if (state == ProgressDisplayState.Completed && _row.CloseProgressOnComplete)
            {
                CloseForTerminal();
                return;
            }

            if (state is ProgressDisplayState.Completed or ProgressDisplayState.Failed or ProgressDisplayState.Cancelled)
            {
                if (_keepForTerminal && !_terminalShown)
                {
                    ShowTerminal(state);
                }
                return;
            }

            if (_terminalShown)
            {
                _terminalShown = false;
                _keepForTerminal = false;
                TerminalPanel.Visibility = Visibility.Collapsed;
                LivePanel.Visibility = Visibility.Visible;
                ApplyDetailsExpandedState(animate: false);
            }

            if (state == ProgressDisplayState.Reconnecting)
            {
                if (_lastDisplayState != ProgressDisplayState.Reconnecting || _reconnectFrozenElapsedText is null)
                {
                    _reconnectFrozenElapsedText = _row.ElapsedText;
                }
            }
            else
            {
                _reconnectFrozenElapsedText = null;
            }
            _lastDisplayState = state;

            UpdateSpeedSample(state);
            var recentAverage = ProgressFormat.RecentAverageSpeed(_graphSamples);

            HeaderFileText.Text = _row.FileNameText;
            HeaderFileText.ToolTip = _row.FileNameText;
            var percentText = ProgressFormat.PercentText(_row);
            PercentText.Text = percentText;
            PercentText.Visibility = state == ProgressDisplayState.Finalizing || string.IsNullOrEmpty(percentText)
                ? Visibility.Collapsed
                : Visibility.Visible;

            var unknown = ProgressFormat.IsUnknownSize(_row);
            ProgressBarControl.IsIndeterminate = state is ProgressDisplayState.Connecting or ProgressDisplayState.Finalizing || unknown;
            ProgressBarControl.Value = ProgressFormat.BarPercent(_row);
            ProgressBarControl.Foreground = BrushForState(state);
            UpdateReconnectPulse(state);

            var remainingBytes = unknown ? 0L : Math.Max(0L, _row.TotalSize - _row.Downloaded);
            var (showCalculating, etaSeconds) = ProgressFormat.EtaDecision(
                _sampleCount, _smoothedSpeed, recentAverage, remainingBytes);
            // Never emit FormatSpeed(0) paired with Calculating: when showCalculating is true,
            // speedPart is Calculating… and etaPart is empty.
            var stableSpeed = !showCalculating;
            var sizePart = unknown
                ? FormatLoc("progress-downloaded-format", "{0} downloaded", ProgressFormat.FormatBytes(_row.Downloaded))
                : (ProgressFormat.SizePairText(_row) ?? string.Empty);
            var speedPart = showCalculating
                ? Strings.GetOr("progress-calculating", "Calculating…")
                : ProgressFormat.FormatSpeed((long)Math.Round(recentAverage));
            var etaPart = GetEtaPart(state, unknown, showCalculating, etaSeconds);

            string? queuedStatus = state == ProgressDisplayState.Queued ? BuildQueuedStatus() : null;
            TelemetryText.Text = queuedStatus is not null
                ? ComposeTelemetry(state, sizePart, speedPart, etaPart, stableSpeed, queuedStatus)
                : ComposeTelemetry(state, sizePart, speedPart, etaPart, stableSpeed);

            PauseButton.Content = state switch
            {
                ProgressDisplayState.Seeding => Strings.GetOr("stop-seeding", "Stop seeding"),
                ProgressDisplayState.Paused when _row.IsTorrentRow && _row.TotalSize > 0 && _row.Downloaded >= _row.TotalSize
                    => Strings.GetOr("resume-seeding", "Resume seeding"),
                ProgressDisplayState.Paused => Strings.GetOr("resume-download", "Resume download"),
                ProgressDisplayState.Queued => Strings.GetOr("start-now", "Start now"),
                _ => Strings.GetOr("pause-download", "Pause download")
            };
            PauseButton.IsEnabled = state is ProgressDisplayState.Downloading
                or ProgressDisplayState.Paused
                or ProgressDisplayState.Queued
                or ProgressDisplayState.Reconnecting
                or ProgressDisplayState.Seeding;
            if (state == ProgressDisplayState.Finalizing)
            {
                var pauseBlockedTip = Strings.GetOr(
                    "pause-unavailable-verifying",
                    "Pausing is not available while files are being verified.");
                PauseButton.ToolTip = pauseBlockedTip;
                AutomationProperties.SetHelpText(PauseButton, pauseBlockedTip);
            }
            else
            {
                PauseButton.ToolTip = null;
                AutomationProperties.SetHelpText(PauseButton, string.Empty);
            }
            if (state == ProgressDisplayState.Seeding)
            {
                CancelDownloadButton.Content = Strings.GetOr("remove-ellipsis", "Remove…");
            }
            else
            {
                CancelDownloadButton.SetResourceReference(ContentProperty, "loc.cancel-download");
            }
            CancelDownloadButton.IsEnabled = state is ProgressDisplayState.Connecting
                or ProgressDisplayState.Downloading
                or ProgressDisplayState.Paused
                or ProgressDisplayState.Reconnecting
                or ProgressDisplayState.Finalizing
                or ProgressDisplayState.Queued
                or ProgressDisplayState.Seeding
                or ProgressDisplayState.Stalled;

            if (CancelConfirmPanel.Visibility == Visibility.Visible
                && (_row.State is DownloadState.Completed or DownloadState.Cancelled or DownloadState.Error
                    || (_row.State == DownloadState.Seeding && !_cancelConfirmSeedMode)))
            {
                HideCancelConfirm();
            }

            Title = $"{StateTitleText(state)} · {_row.FileNameText}";

            UpdateProgressAutomationName(unknown, percentText, etaPart);

            _smokeSpeedText = speedPart;
            _smokeAverageSpeedText = _graphSamples.Count == 0
                ? Strings.GetOr("progress-calculating", "Calculating…")
                : ProgressFormat.FormatSpeed((long)Math.Round(ProgressFormat.MeanSpeed(_graphSamples)));
            _smokeTimeLeftText = state == ProgressDisplayState.Paused
                ? Strings.GetOr("state-paused", "Paused")
                : string.IsNullOrEmpty(etaPart)
                    ? Strings.GetOr("progress-unknown-size", "Unknown")
                    : etaPart;
            ResumableBadge.Visibility = ShowResumableBadge(state) ? Visibility.Visible : Visibility.Collapsed;

            if (DetailsDrawer.Visibility == Visibility.Visible)
            {
                RefreshDetailsDrawer(state, unknown, speedPart);
            }
        }
        catch
        {
            // Row state can transition while closing; a single missed tick is benign.
        }
    }

    private void UpdateSpeedSample(ProgressDisplayState state)
    {
#if DEBUG
        if (_previewGraphFrozen) return;
#endif
        var nowUtc = DateTime.UtcNow;
        if (_lastSampleAtUtc == default)
        {
            _lastSampleAtUtc = nowUtc;
            _lastSampleDownloaded = _row.Downloaded;
            return;
        }

        var dt = (nowUtc - _lastSampleAtUtc).TotalSeconds;
        if (dt < 1.0) return;

        var currentDownloaded = _row.Downloaded;
        var delta = Math.Max(0L, currentDownloaded - _lastSampleDownloaded);
        var instSpeed = state == ProgressDisplayState.Paused ? 0.0 : delta / dt;

        _lastSampleAtUtc = nowUtc;
        _lastSampleDownloaded = currentDownloaded;

        if (_sampleCount == 0)
        {
            _smoothedSpeed = instSpeed;
        }
        else
        {
            const double alpha = 0.35;
            _smoothedSpeed = alpha * instSpeed + (1.0 - alpha) * _smoothedSpeed;
        }

        _sampleCount++;
        _speedSamples.Add(_smoothedSpeed);
        if (_speedSamples.Count > 60) _speedSamples.RemoveAt(0);
        _graphSamples.Add(instSpeed);
        if (_graphSamples.Count > 60) _graphSamples.RemoveAt(0);
        if (_row.IsTorrentRow)
        {
            _uploadSamples.Add(_row.TorrentUploadSpeedBytes);
            if (_uploadSamples.Count > 60) _uploadSamples.RemoveAt(0);
        }
        else
        {
            _uploadSamples.Clear();
        }
    }

    private bool ShowResumableBadge(ProgressDisplayState state)
        => _row.CanResume && state is not (ProgressDisplayState.Completed or ProgressDisplayState.Cancelled or ProgressDisplayState.Seeding);

    private static string StateTitleText(ProgressDisplayState state)
    {
        var raw = state switch
        {
            ProgressDisplayState.Downloading => Strings.GetOr("state-downloading", "Downloading"),
            ProgressDisplayState.Paused => Strings.GetOr("state-paused", "Paused"),
            ProgressDisplayState.Completed => Strings.GetOr("progress-completed-title", "Download complete"),
            ProgressDisplayState.Failed => Strings.GetOr("progress-failed-title", "Download failed"),
            ProgressDisplayState.Cancelled => Strings.GetOr("state-cancelled", "Cancelled"),
            ProgressDisplayState.Queued => Strings.GetOr("state-queued", "Queued"),
            ProgressDisplayState.Stalled => Strings.GetOr("state-stalled", "Stalled"),
            ProgressDisplayState.Seeding => Strings.GetOr("state-seeding", "Seeding"),
            ProgressDisplayState.Connecting => Strings.GetOr("progress-connecting", "Connecting…"),
            ProgressDisplayState.Reconnecting => Strings.GetOr("state-retrying", "Reconnecting…"),
            ProgressDisplayState.Finalizing => Strings.GetOr("progress-verifying", "Verifying…"),
            _ => Strings.GetOr("state-downloading", "Downloading")
        };
        return raw.TrimEnd('…');
    }

    private string GetEtaPart(ProgressDisplayState state, bool unknown, bool showCalculating, double etaSeconds)
    {
        if (unknown || showCalculating || state != ProgressDisplayState.Downloading || etaSeconds <= 0)
        {
            return string.Empty;
        }
        var duration = FormatDuration(TimeSpan.FromSeconds(etaSeconds));
        return $"{duration} {Strings.GetOr("progress-time-left-suffix", "left")}";
    }

    private string BuildQueuedStatus()
    {
        var pos = _queuePosition?.Invoke(_row) ?? -1;
        var startText = _queuedStartText?.Invoke(_row);
        if (pos > 0 && !string.IsNullOrWhiteSpace(startText))
        {
            return FormatLoc("progress-queued-scheduled-format", "Queued · position {0} · starts {1}", pos, startText);
        }
        if (pos > 0)
        {
            return FormatLoc("progress-queued-position-format", "Queued · position {0} · starts when a slot is free", pos);
        }
        return $"{Strings.GetOr("state-queued", "Queued")} · {Strings.GetOr("progress-queued-starts-free", "starts when a slot is free")}";
    }

    private string ComposeTelemetry(
        ProgressDisplayState state,
        string sizePart,
        string speedPart,
        string etaPart,
        bool stableSpeed,
        string? queuedStatus = null)
    {
        static string JoinNonEmpty(params string[] parts)
            => string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));

        return state switch
        {
            ProgressDisplayState.Downloading => stableSpeed
                ? JoinNonEmpty(sizePart, speedPart, etaPart)
                : JoinNonEmpty(sizePart, speedPart),
            ProgressDisplayState.Connecting => JoinNonEmpty(Strings.GetOr("progress-connecting", "Connecting…"), sizePart),
            ProgressDisplayState.Reconnecting => JoinNonEmpty(
                _row.ReconnectAttempt > 0
                    ? FormatLoc(
                        "progress-reconnecting-status-format",
                        "Reconnecting… attempt {0} of {1} · next try in {2} s",
                        _row.ReconnectAttempt,
                        _row.ReconnectMaxAttempts,
                        ProgressFormat.ReconnectSecondsLeft(_row.ReconnectNextRetryUtc, DateTime.UtcNow))
                    : (string.IsNullOrWhiteSpace(_row.PhaseText) ? Strings.GetOr("state-retrying", "Reconnecting…") : _row.PhaseText)),
            ProgressDisplayState.Finalizing => Strings.GetOr("progress-verifying", "Verifying…"),
            ProgressDisplayState.Paused => JoinNonEmpty(Strings.GetOr("state-paused", "Paused"), sizePart),
            ProgressDisplayState.Queued => JoinNonEmpty(
                string.IsNullOrWhiteSpace(queuedStatus) ? Strings.GetOr("state-queued", "Queued") : queuedStatus),
            ProgressDisplayState.Stalled => JoinNonEmpty(Strings.GetOr("state-stalled", "Stalled"), sizePart),
            ProgressDisplayState.Seeding => FormatLoc(
                "progress-seeding-status-format",
                "Seeding · uploaded {0} · {1} ratio",
                ProgressFormat.FormatBytes(Math.Max(0, _row.PriorSessionUploadedBytes) + Math.Max(0, _row.TorrentUploadedBytes)),
                _row.TorrentRatioText == "--" ? "0.00" : _row.TorrentRatioText),
            _ => sizePart
        };
    }

    private Brush BrushForState(ProgressDisplayState state) => state switch
    {
        ProgressDisplayState.Connecting or ProgressDisplayState.Downloading => RunningGradient,
        ProgressDisplayState.Paused => ResolveStateBrush("ProgressPausedBrush", PausedGradient),
        ProgressDisplayState.Reconnecting => ResolveStateBrush("ProgressReconnectingBrush", PausedGradient),
        ProgressDisplayState.Finalizing => ResolveStateBrush("ProgressVerifyingBrush", ResolveStateBrush("GraphLineBrush", FallbackAccentBrush)),
        ProgressDisplayState.Stalled => ResolveStateBrush("ProgressStalledBrush", PausedGradient),
        ProgressDisplayState.Completed or ProgressDisplayState.Seeding => ResolveStateBrush("ProgressCompleteBrush", CompleteGradient),
        ProgressDisplayState.Failed => ResolveStateBrush("ProgressFailedBrush", ErrorGradient),
        _ => ResolveMutedBrush()
    };

    private Brush ResolveMutedBrush() => ResolveStateBrush("MutedStateBrush", FallbackMutedBrush);

    private Brush ResolveStateBrush(string key, Brush fallback)
    {
        if (TryFindResource(key) is SolidColorBrush b)
        {
            return b.IsFrozen ? b : FrozenBrush(b.Color);
        }
        return fallback;
    }

    private void UpdateReconnectPulse(ProgressDisplayState state)
    {
        if (state == ProgressDisplayState.Reconnecting && SystemParameters.ClientAreaAnimation)
        {
            if (_reconnectPulse is null)
            {
                var animation = new DoubleAnimation(1.0, 0.55, new Duration(TimeSpan.FromSeconds(1.8)))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                };
                Storyboard.SetTarget(animation, ProgressBarControl);
                Storyboard.SetTargetProperty(animation, new PropertyPath(UIElement.OpacityProperty));
                var storyboard = new Storyboard();
                storyboard.Children.Add(animation);
                _reconnectPulse = storyboard;
            }

            if (!_reconnectPulseRunning)
            {
                _reconnectPulse.Begin(this, true);
                _reconnectPulseRunning = true;
            }
            return;
        }

        StopReconnectPulse();
    }

    private void StopReconnectPulse()
    {
        if (_reconnectPulse is not null && _reconnectPulseRunning)
        {
            _reconnectPulse.Stop(this);
        }
        _reconnectPulseRunning = false;
        ProgressBarControl.BeginAnimation(UIElement.OpacityProperty, null);
        ProgressBarControl.Opacity = 1.0;
    }

    private void UpdateProgressAutomationName(bool unknown, string percentText, string etaPart)
    {
        var name = unknown
            ? FormatLoc("progress-automation-unknown-format", "{0}, downloading, {1}",
                _row.FileNameText, ProgressFormat.FormatBytes(_row.Downloaded))
            : FormatLoc("progress-automation-format", "{0}, {1} percent, {2}",
                _row.FileNameText, percentText.TrimEnd('%'), etaPart);

        if (!string.Equals(_lastProgressAutomationName, name, StringComparison.Ordinal))
        {
            _lastProgressAutomationName = name;
            AutomationProperties.SetName(ProgressBarControl, name);
        }
    }

    private void RefreshDetailsDrawer(ProgressDisplayState state, bool unknown, string speedPart)
    {
        if (DetailsPane.Visibility == Visibility.Visible)
        {
            PathValueText.Text = MiddleEllipsis(_row.TargetPath, 44);
            PathValueText.ToolTip = _row.TargetPath;
            SourceLinkText.Text = MiddleEllipsis(_row.Url, 44);
            SourceLinkText.ToolTip = _row.Url;

            SizeValueText.Text = unknown
                ? Strings.GetOr("progress-unknown-size", "Unknown")
                : ProgressFormat.FormatBytes(_row.TotalSize);
            DownloadedValueText.Text = ProgressFormat.FormatBytes(_row.Downloaded);
            ActiveTimeLabel.Text = state == ProgressDisplayState.Seeding
                ? Strings.GetOr("seeding-time", "Seeding time")
                : Strings.GetOr("active-time", "Active time");
            ElapsedValueText.Text = state switch
            {
                ProgressDisplayState.Queued => "—",
                ProgressDisplayState.Reconnecting => _reconnectFrozenElapsedText ?? _row.ElapsedText,
                _ => _row.ElapsedText
            };

            var snapshots = _snapshots();
            var connCount = _row.IsTorrentRow
                ? _row.TorrentConnections
                : (snapshots.Count > 0 ? snapshots.Count : _row.Connections);
            ConnectionsValueText.Text = state switch
            {
                ProgressDisplayState.Queued => "—",
                ProgressDisplayState.Reconnecting => $"0 of {connCount}",
                _ => connCount.ToString(CultureInfo.CurrentCulture)
            };
            StartedValueText.Text = FormatStartedLabel(
                _row.StartedUtc,
                DateTime.Now,
                CultureInfo.CurrentCulture,
                Strings.GetOr("today", "Today"),
                Strings.GetOr("yesterday", "Yesterday"));

            if (_row.IsTorrentRow)
            {
                SourceLinkLabel.Visibility = Visibility.Collapsed;
                SourceLinkRow.Visibility = Visibility.Collapsed;
                ConnectionsLabel.Visibility = Visibility.Collapsed;
                ConnectionsValueText.Visibility = Visibility.Collapsed;

                TorrentRows.Visibility = Visibility.Visible;
                TorrentPeersText.Text = _row.TorrentConnections.ToString(CultureInfo.CurrentCulture);
                TorrentSeedsText.Text = _row.TorrentSeeders.ToString(CultureInfo.CurrentCulture);
                TorrentUploadText.Text = ProgressFormat.FormatSpeed(_row.TorrentUploadSpeedBytes);
                TorrentUploadedValueText.Text = ProgressFormat.FormatBytes(Math.Max(0, _row.PriorSessionUploadedBytes) + Math.Max(0, _row.TorrentUploadedBytes));
                TorrentRatioValueText.Text = _row.TorrentRatioText == "--" ? "0.00" : _row.TorrentRatioText;

                RefreshTorrentMagnetOrTrackerRow();
            }
            else
            {
                SourceLinkLabel.Visibility = Visibility.Visible;
                SourceLinkRow.Visibility = Visibility.Visible;
                ConnectionsLabel.Visibility = Visibility.Visible;
                ConnectionsValueText.Visibility = Visibility.Visible;

                MagnetTrackerRow.Visibility = Visibility.Collapsed;
                _magnetTrackerCopyValue = string.Empty;

                TorrentRows.Visibility = Visibility.Collapsed;
            }
        }

        if (SpeedPane.Visibility == Visibility.Visible)
        {
            RefreshSpeedGraph(speedPart);
        }
    }

    private void RefreshTorrentMagnetOrTrackerRow()
    {
        if (MagnetLink.IsMagnet(_row.Url))
        {
            MagnetTrackerLabelText.Text = Strings.GetOr("progress-magnet-label", "Magnet");
            MagnetTrackerValueText.Text = MiddleEllipsis(_row.Url, 44);
            MagnetTrackerValueText.ToolTip = _row.Url;
            _magnetTrackerCopyValue = _row.Url;
            var copyText = Strings.GetOr("progress-copy-magnet", "Copy magnet link");
            CopyMagnetTrackerButton.ToolTip = copyText;
            AutomationProperties.SetName(CopyMagnetTrackerButton, copyText);
            MagnetTrackerRow.Visibility = Visibility.Visible;
            return;
        }

        var tracker = _row.TorrentTrackers?
            .FirstOrDefault(t => !string.IsNullOrWhiteSpace(t))?.Trim();
        if (string.IsNullOrEmpty(tracker))
        {
            tracker = TryExtractFirstTrackerFromUrl(_row.Url);
        }

        if (!string.IsNullOrEmpty(tracker))
        {
            var redacted = TorrentPeerInspector.RedactUrlForDisplay(tracker);
            MagnetTrackerLabelText.Text = Strings.GetOr("progress-tracker-label", "Tracker");
            MagnetTrackerValueText.Text = MiddleEllipsis(redacted, 44);
            MagnetTrackerValueText.ToolTip = redacted;
            _magnetTrackerCopyValue = tracker;
            var copyText = Strings.GetOr("progress-copy-tracker", "Copy tracker link");
            CopyMagnetTrackerButton.ToolTip = copyText;
            AutomationProperties.SetName(CopyMagnetTrackerButton, copyText);
            MagnetTrackerRow.Visibility = Visibility.Visible;
            return;
        }

        MagnetTrackerRow.Visibility = Visibility.Collapsed;
        _magnetTrackerCopyValue = string.Empty;
    }

    private static string? TryExtractFirstTrackerFromUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var qIdx = url.IndexOf('?');
        if (qIdx < 0 || qIdx + 1 >= url.Length) return null;
        var query = url[(qIdx + 1)..];
        foreach (var part in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!part.StartsWith("tr=", StringComparison.OrdinalIgnoreCase)) continue;
            var raw = part[3..];
            if (raw.Length == 0) continue;
            try
            {
                var unescaped = Uri.UnescapeDataString(raw).Trim();
                if (!string.IsNullOrEmpty(unescaped)) return unescaped;
            }
            catch { }
        }
        return null;
    }

#if DEBUG
    private bool _previewGraphFrozen;

    internal void SeedPreviewGraphSamples(IReadOnlyList<double> downloadSamples, IReadOnlyList<double> uploadSamples)
    {
        _previewGraphFrozen = true;
        _graphSamples.Clear();
        _graphSamples.AddRange(downloadSamples);
        _uploadSamples.Clear();
        _uploadSamples.AddRange(uploadSamples);
        _lastSampleAtUtc = DateTime.UtcNow;
        _lastSampleDownloaded = _row.Downloaded;
        RefreshSpeedGraph(ProgressFormat.FormatSpeed((long)Math.Round(ProgressFormat.RecentAverageSpeed(_graphSamples))));
    }
#endif

    private void RefreshSpeedGraph(string currentSpeedText)
    {
        var calculatingText = Strings.GetOr("progress-calculating", "Calculating…");
        var meanSpeed = ProgressFormat.MeanSpeed(_graphSamples);
        var avgSpeedText = _graphSamples.Count == 0
            ? calculatingText
            : ProgressFormat.FormatSpeed((long)Math.Round(meanSpeed));
        SpeedStatsText.Text = string.Equals(currentSpeedText, calculatingText, StringComparison.Ordinal)
            && string.Equals(avgSpeedText, calculatingText, StringComparison.Ordinal)
            ? calculatingText
            : FormatLoc("progress-speed-stats-format",
                "Current {0} · Average {1} · Peak {2}",
                currentSpeedText,
                avgSpeedText,
                ProgressFormat.FormatSpeed((long)Math.Round(ProgressFormat.PeakSpeed(_graphSamples))));

        var hasUpload = _row.IsTorrentRow && _uploadSamples.Count >= 2;
        var graphLine = (TryFindResource("GraphLineBrush") as Brush)
            ?? (TryFindResource("AccentBrush") as Brush)
            ?? FallbackAccentBrush;
        var uploadBrush = ResolveStateBrush("ProgressUploadBrush", graphLine);
        SpeedGraphLegend.Visibility = hasUpload ? Visibility.Visible : Visibility.Collapsed;
        UploadLegendSwatch.Fill = uploadBrush;

        var w = SpeedGraphCanvas.ActualWidth;
        var h = SpeedGraphCanvas.ActualHeight;
        if (double.IsNaN(w) || double.IsNaN(h) || w <= 2 || h <= 2) return;

        SpeedGraphCanvas.Children.Clear();
        var hairline = (TryFindResource("HairlineBrush") as Brush) ?? FallbackHairlineBrush;
        SpeedGraphCanvas.Children.Add(new Line
        {
            X1 = 0,
            X2 = w,
            Y1 = h - 1,
            Y2 = h - 1,
            Stroke = hairline,
            StrokeThickness = 1
        });

        if (_graphSamples.Count < 2)
        {
            SpeedGraphMaxText.Text = string.Empty;
            return;
        }

        IReadOnlyList<double> scaleInput;
        if (hasUpload)
        {
            var combined = new List<double>(_graphSamples.Count + _uploadSamples.Count);
            combined.AddRange(_graphSamples);
            combined.AddRange(_uploadSamples);
            scaleInput = combined;
        }
        else
        {
            scaleInput = _graphSamples;
        }

        var (scaleBytes, spikeClipped, spikeValue) = ProgressFormat.GraphScaleDecision(scaleInput);
        var scale = (double)scaleBytes;
        SpeedGraphMaxText.Text = spikeClipped
            ? FormatLoc("progress-speed-scale-format", "Scale {0}", ProgressFormat.FormatSpeed(scaleBytes))
            : FormatLoc("progress-speed-max-format", "Max {0}", ProgressFormat.FormatSpeed(scaleBytes));

        var usableHeight = Math.Max(2.0, h - 4.0);
        foreach (var frac in new[] { 0.25, 0.50, 0.75 })
        {
            var gy = usableHeight * (1.0 - frac) + 1.0;
            SpeedGraphCanvas.Children.Add(new Line
            {
                X1 = 0,
                X2 = w,
                Y1 = gy,
                Y2 = gy,
                Stroke = hairline,
                StrokeThickness = 1,
                Opacity = 0.45
            });
        }

        var count = _graphSamples.Count;
        var spacing = w / 59.0;
        var graphPoints = new PointCollection(count);
        var firstX = w;
        for (var i = 0; i < count; i++)
        {
            var x = w - (count - 1 - i) * spacing;
            var ratio = Math.Clamp(_graphSamples[i] / scale, 0.0, 1.0);
            var y = usableHeight * (1.0 - ratio) + 1.0;
            if (i == 0)
            {
                firstX = x;
            }
            graphPoints.Add(new Point(x, y));
        }

        Brush areaFill;
        if (graphLine is SolidColorBrush solidLine)
        {
            var c = solidLine.Color;
            areaFill = FrozenBrush(Color.FromArgb(38, c.R, c.G, c.B));
        }
        else
        {
            var fallbackArea = new SolidColorBrush(Colors.Gray) { Opacity = 0.15 };
            fallbackArea.Freeze();
            areaFill = fallbackArea;
        }

        var areaPoints = new PointCollection(graphPoints.Count + 2);
        foreach (var pt in graphPoints)
        {
            areaPoints.Add(pt);
        }
        areaPoints.Add(new Point(w, h - 1));
        areaPoints.Add(new Point(firstX, h - 1));
        SpeedGraphCanvas.Children.Add(new Polygon
        {
            Points = areaPoints,
            Fill = areaFill
        });

        var meanRatio = Math.Clamp(meanSpeed / scale, 0.0, 1.0);
        var meanY = usableHeight * (1.0 - meanRatio) + 1.0;
        var averageBrush = (TryFindResource("HairlineStrongBrush") as Brush) ?? FallbackHairlineBrush;
        SpeedGraphCanvas.Children.Add(new Line
        {
            X1 = 0,
            X2 = w,
            Y1 = meanY,
            Y2 = meanY,
            Stroke = averageBrush,
            StrokeThickness = 1,
            Opacity = 0.7,
            StrokeDashArray = new DoubleCollection { 2, 3 }
        });

        SpeedGraphCanvas.Children.Add(new Polyline
        {
            Points = graphPoints,
            Stroke = graphLine,
            StrokeThickness = 1.5,
            StrokeLineJoin = PenLineJoin.Round
        });

        if (hasUpload)
        {
            var uploadCount = _uploadSamples.Count;
            var uploadPoints = new PointCollection(uploadCount);
            for (var i = 0; i < uploadCount; i++)
            {
                var x = w - (uploadCount - 1 - i) * spacing;
                var ratio = Math.Clamp(_uploadSamples[i] / scale, 0.0, 1.0);
                var y = usableHeight * (1.0 - ratio) + 1.0;
                uploadPoints.Add(new Point(x, y));
            }
            SpeedGraphCanvas.Children.Add(new Polyline
            {
                Points = uploadPoints,
                Stroke = uploadBrush,
                StrokeThickness = 1.5,
                StrokeLineJoin = PenLineJoin.Round
            });
        }

        if (spikeClipped)
        {
            double? spikeX = null;
            var spikeBrush = graphLine;
            var idx = _graphSamples.IndexOf(spikeValue);
            if (idx >= 0)
            {
                spikeX = w - (count - 1 - idx) * spacing;
            }
            else if (hasUpload)
            {
                var upIdx = _uploadSamples.IndexOf(spikeValue);
                if (upIdx >= 0)
                {
                    spikeX = w - (_uploadSamples.Count - 1 - upIdx) * spacing;
                    spikeBrush = uploadBrush;
                }
            }

            if (spikeX is { } sx)
            {
                var surface2 = TryFindResource("Surface2Brush") is SolidColorBrush s2
                    ? FrozenBrush(Color.FromRgb(s2.Color.R, s2.Color.G, s2.Color.B))
                    : (TryFindResource("Surface2Brush") as Brush) ?? FrozenBrush(Colors.Black);
                var spikeBorder = new Border
                {
                    Background = surface2,
                    BorderBrush = hairline,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(3),
                    Padding = new Thickness(3, 1, 3, 1),
                    Child = new TextBlock
                    {
                        Text = ProgressFormat.FormatSpeed((long)Math.Round(spikeValue)),
                        FontSize = 10,
                        Foreground = spikeBrush
                    }
                };
                spikeBorder.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                var labelWidth = spikeBorder.DesiredSize.Width;
                var labelHeight = spikeBorder.DesiredSize.Height;
                var maxLeft = Math.Max(2.0, w - labelWidth - 2.0);
                var left = sx + 6.0;
                if (left + labelWidth > w - 2.0)
                {
                    left = sx - labelWidth - 6.0;
                }
                left = Math.Clamp(left, 2.0, maxLeft);
                var top = Math.Clamp(3.0, 0.0, Math.Max(0.0, h - labelHeight));
                Canvas.SetLeft(spikeBorder, left);
                Canvas.SetTop(spikeBorder, top);
                SpeedGraphCanvas.Children.Add(spikeBorder);
            }
        }
    }

    private void ShowTerminal(ProgressDisplayState state)
    {
        _terminalShown = true;
        StopReconnectPulse();
        LivePanel.Visibility = Visibility.Collapsed;
        CancelDetailsHeightAnimation();
        DetailsDrawer.Visibility = Visibility.Collapsed;
        TerminalPanel.Visibility = Visibility.Visible;

        PercentText.Text = state == ProgressDisplayState.Completed ? "100%" : string.Empty;
        PercentText.Visibility = state == ProgressDisplayState.Completed ? Visibility.Visible : Visibility.Collapsed;

        CompleteOpenButton.Visibility = state == ProgressDisplayState.Completed ? Visibility.Visible : Visibility.Collapsed;
        CompleteOpenFolderButton.Visibility = state == ProgressDisplayState.Completed ? Visibility.Visible : Visibility.Collapsed;
        RetryButton.Visibility = state == ProgressDisplayState.Failed ? Visibility.Visible : Visibility.Collapsed;
        CopyErrorButton.Visibility = state == ProgressDisplayState.Failed ? Visibility.Visible : Visibility.Collapsed;
        RefreshLinkButton.Visibility = state == ProgressDisplayState.Failed && IsExpiredLink(_row) ? Visibility.Visible : Visibility.Collapsed;
        RestartButton.Visibility = state == ProgressDisplayState.Cancelled ? Visibility.Visible : Visibility.Collapsed;
        CloseButton.Visibility = Visibility.Visible;
        ResumableBadge.Visibility = state == ProgressDisplayState.Failed && _row.CanResume ? Visibility.Visible : Visibility.Collapsed;

        if (state == ProgressDisplayState.Completed)
        {
            TerminalTitleText.Text = Strings.GetOr("progress-completed-title", "Download complete");
            var totalBytes = Math.Max(_row.TotalSize, _row.Downloaded);
            var facts = new List<string>();
            if (totalBytes > 0) facts.Add(ProgressFormat.FormatBytes(totalBytes));
            var avg = _row.AverageSpeedText;
            if (!string.IsNullOrWhiteSpace(avg) && avg != "--") facts.Add(avg);
            if (!string.IsNullOrWhiteSpace(_row.ElapsedText)) facts.Add(_row.ElapsedText);
            var pathLine = MiddleEllipsis(_row.TargetPath, 54);
            TerminalMessageText.Text = facts.Count > 0 && !string.IsNullOrEmpty(pathLine)
                ? $"{string.Join(" · ", facts)}\n{pathLine}"
                : (facts.Count > 0 ? string.Join(" · ", facts) : pathLine);
            TerminalMessageText.ToolTip = _row.TargetPath;
            TerminalMessageText.Visibility = Visibility.Visible;
            Title = $"{StateTitleText(state)} · {_row.FileNameText}";
            CompleteOpenButton.Focus();
        }
        else if (state == ProgressDisplayState.Failed)
        {
            TerminalTitleText.Text = Strings.GetOr("progress-failed-title", "Download failed");
            var reason = _row.ErrorMessage?.Trim();
            var message = string.IsNullOrEmpty(reason)
                ? Strings.GetOr("download-failed", "Download failed")
                : reason;
            if (_row.Downloaded > 0)
            {
                var keptLine = _row.CanResume
                    ? FormatLoc("progress-failed-kept-resume-format", "{0} kept. Retry will resume.", ProgressFormat.FormatBytes(_row.Downloaded))
                    : FormatLoc("progress-failed-kept-restart-format", "{0} kept. Retry will restart.", ProgressFormat.FormatBytes(_row.Downloaded));
                message = $"{message}\n{keptLine}";
            }
            TerminalMessageText.Text = message;
            TerminalMessageText.Visibility = Visibility.Visible;
            Title = $"{StateTitleText(state)} · {_row.FileNameText}";
            RetryButton.Focus();
        }
        else
        {
            TerminalTitleText.Text = Strings.GetOr("state-cancelled", "Cancelled");
            TerminalMessageText.Text = _row.Downloaded > 0
                ? ProgressFormat.FormatBytes(_row.Downloaded)
                : string.Empty;
            TerminalMessageText.Visibility = string.IsNullOrEmpty(TerminalMessageText.Text)
                ? Visibility.Collapsed
                : Visibility.Visible;
            Title = $"{StateTitleText(state)} · {_row.FileNameText}";
            RestartButton.Focus();
        }

        try
        {
            if (IsLoaded)
            {
                UpdateLayout();
                ClampToVisibleWorkArea(this);
            }
        }
        catch { }
    }

    private void CancelDetailsHeightAnimation()
    {
        _detailsHeightAnimation = null;
        DetailsDrawer.BeginAnimation(HeightProperty, null);
        DetailsDrawer.ClearValue(HeightProperty);
        _detailsAnimating = false;
    }

    private void ApplyDetailsExpandedState(bool animate = true)
    {
        if (_detailsAnimating)
        {
            CancelDetailsHeightAnimation();
            animate = false;
        }

        DetailsChevronRotate.Angle = _detailsExpanded ? 180 : 0;

        var quick = ThemeManager.QuickMotionDuration;
        var cap = TimeSpan.FromMilliseconds(140);
        var duration = quick.HasTimeSpan
            ? (quick.TimeSpan > cap ? cap : quick.TimeSpan)
            : TimeSpan.Zero;
        var instant = !animate
            || AccessibilityThemeCoordinator.IsReducedMotion
            || !SystemParameters.ClientAreaAnimation
            || duration <= TimeSpan.Zero;

        if (_detailsExpanded)
        {
            if (instant)
            {
                CancelDetailsHeightAnimation();
                DetailsDrawer.Visibility = Visibility.Visible;
                if (IsLoaded)
                {
                    UpdateLayout();
                    ClampToVisibleWorkArea(this);
                }
                return;
            }

            DetailsDrawer.Visibility = Visibility.Visible;
            DetailsDrawer.ClearValue(HeightProperty);
            DetailsDrawer.UpdateLayout();
            var targetHeight = DetailsDrawer.ActualHeight;
            if (targetHeight <= 0) return;

            if (IsLoaded)
            {
                ClampToVisibleWorkArea(this);
            }

            DetailsDrawer.Height = 0;
            var anim = new DoubleAnimation(0, targetHeight, new Duration(duration))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            _detailsAnimating = true;
            _detailsHeightAnimation = anim;
            anim.Completed += (_, _) =>
            {
                if (!ReferenceEquals(_detailsHeightAnimation, anim)) return;
                CancelDetailsHeightAnimation();
            };
            DetailsDrawer.BeginAnimation(HeightProperty, anim);
            return;
        }

        if (instant || DetailsDrawer.Visibility != Visibility.Visible || DetailsDrawer.ActualHeight <= 0)
        {
            CancelDetailsHeightAnimation();
            DetailsDrawer.Visibility = Visibility.Collapsed;
            if (IsLoaded)
            {
                UpdateLayout();
                ClampToVisibleWorkArea(this);
            }
            return;
        }

        var startHeight = DetailsDrawer.ActualHeight;
        DetailsDrawer.Height = startHeight;
        var collapseAnim = new DoubleAnimation(startHeight, 0, new Duration(duration))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
        };
        _detailsAnimating = true;
        _detailsHeightAnimation = collapseAnim;
        collapseAnim.Completed += (_, _) =>
        {
            if (!ReferenceEquals(_detailsHeightAnimation, collapseAnim)) return;
            DetailsDrawer.Visibility = Visibility.Collapsed;
            CancelDetailsHeightAnimation();
            if (IsLoaded)
            {
                UpdateLayout();
                ClampToVisibleWorkArea(this);
            }
        };
        DetailsDrawer.BeginAnimation(HeightProperty, collapseAnim);
    }

    private void OnToggleDetails(object sender, RoutedEventArgs e)
    {
        _detailsExpanded = !_detailsExpanded;
        ApplyDetailsExpandedState();
        if (_settings is not null)
        {
            _settings.ProgressDetailsExpanded = _detailsExpanded;
            _persist?.Invoke();
        }
        if (_detailsExpanded) Refresh();
    }

    private void OnDetailsTabChecked(object sender, RoutedEventArgs e)
    {
        if (DetailsPane is null || SpeedPane is null || AfterPane is null) return;
        DetailsPane.Visibility = DetailsTabRadio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SpeedPane.Visibility = SpeedTabRadio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        AfterPane.Visibility = AfterTabRadio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (IsLoaded)
        {
            Refresh();
            UpdateLayout();
            ClampToVisibleWorkArea(this);
        }
    }

    private void OnOpenFolderDetail(object sender, RoutedEventArgs e) => _openFolder?.Invoke(_row);

    private void OnCopyPath(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!string.IsNullOrEmpty(_row.TargetPath)) Clipboard.SetText(_row.TargetPath);
        }
        catch { }
    }

    private void OnCopyLink(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!string.IsNullOrEmpty(_row.Url)) Clipboard.SetText(_row.Url);
        }
        catch { }
    }

    private void OnCopyMagnetTracker(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!string.IsNullOrEmpty(_magnetTrackerCopyValue)) Clipboard.SetText(_magnetTrackerCopyValue);
        }
        catch { }
    }

    private void OnCopyError(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(TerminalMessageText.Text)) Clipboard.SetText(TerminalMessageText.Text);
        }
        catch { }
    }

    internal static bool TryParseSpeedLimit(string? text, out int? limitKb)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            limitKb = null;
            return true;
        }

        var s = text.Trim();
        var mult = 1.0;
        if (s.EndsWith("kb/s", StringComparison.OrdinalIgnoreCase))
        {
            s = s[..^4].Trim();
        }
        else if (s.EndsWith("mb/s", StringComparison.OrdinalIgnoreCase))
        {
            s = s[..^4].Trim();
            mult = 1024.0;
        }
        else if (s.EndsWith("kb", StringComparison.OrdinalIgnoreCase))
        {
            s = s[..^2].Trim();
        }
        else if (s.EndsWith("mb", StringComparison.OrdinalIgnoreCase))
        {
            s = s[..^2].Trim();
            mult = 1024.0;
        }

        if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            && !double.TryParse(s, NumberStyles.Float, CultureInfo.CurrentCulture, out value))
        {
            limitKb = null;
            return false;
        }

        if (double.IsNaN(value) || double.IsInfinity(value) || value < 0)
        {
            limitKb = null;
            return false;
        }

        if (value == 0)
        {
            limitKb = null;
            return true;
        }

        var scaled = value * mult;
        if (scaled > int.MaxValue)
        {
            limitKb = null;
            return false;
        }

        var kb = (int)Math.Round(scaled, MidpointRounding.AwayFromZero);
        if (kb < 1)
        {
            limitKb = null;
            return true;
        }

        limitKb = kb;
        return true;
    }

    private void ApplySpeedLimitValue(int? limitKb)
    {
        _row.SpeedLimitKbPerSec = limitKb;
        _setSpeedLimit?.Invoke(_row, limitKb);
        _persist?.Invoke();
    }

    private void OnSpeedLimitChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingControls || _applyingSpeedLimit) return;
        _applyingSpeedLimit = true;
        try
        {
            var limitOn = SpeedLimitSwitch.IsChecked == true;
            var supportsLive = _supportsLiveSpeedLimit?.Invoke(_row) ?? false;
            SpeedLimitBox.IsEnabled = supportsLive && limitOn;

            if (!limitOn)
            {
                ApplySpeedLimitValue(null);
                return;
            }

            if (!TryParseSpeedLimit(SpeedLimitBox.Text, out var parsedKb))
            {
                var fallbackKb = _row.SpeedLimitKbPerSec is > 0 ? _row.SpeedLimitKbPerSec.Value : 512;
                SpeedLimitBox.Text = fallbackKb.ToString(CultureInfo.InvariantCulture);
                ApplySpeedLimitValue(fallbackKb);
                return;
            }

            if (parsedKb is null)
            {
                SpeedLimitSwitch.IsChecked = false;
                SpeedLimitBox.IsEnabled = false;
                ApplySpeedLimitValue(null);
                return;
            }

            SpeedLimitBox.Text = parsedKb.Value.ToString(CultureInfo.InvariantCulture);
            ApplySpeedLimitValue(parsedKb.Value);
        }
        finally
        {
            _applyingSpeedLimit = false;
        }
    }

    private void OnSpeedLimitBoxLostFocus(object sender, RoutedEventArgs e) => ApplySpeedLimitFromBox();

    private void OnSpeedLimitBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ApplySpeedLimitFromBox();
            e.Handled = true;
        }
    }

    private void ApplySpeedLimitFromBox()
    {
        if (_loadingControls || _applyingSpeedLimit || SpeedLimitSwitch.IsChecked != true) return;
        if (!TryParseSpeedLimit(SpeedLimitBox.Text, out var parsedKb))
        {
            SpeedLimitBox.Text = (_row.SpeedLimitKbPerSec is > 0 ? _row.SpeedLimitKbPerSec.Value : 512)
                .ToString(CultureInfo.InvariantCulture);
            return;
        }

        if (parsedKb is null)
        {
            _applyingSpeedLimit = true;
            try
            {
                SpeedLimitSwitch.IsChecked = false;
                SpeedLimitBox.IsEnabled = false;
            }
            finally
            {
                _applyingSpeedLimit = false;
            }
            ApplySpeedLimitValue(null);
            return;
        }

        SpeedLimitBox.Text = parsedKb.Value.ToString(CultureInfo.InvariantCulture);
        ApplySpeedLimitValue(parsedKb.Value);
    }

    private int CurrentUploadLimitFallbackKb()
    {
        var bytes = _row.TorrentOverrides?.UploadLimitBytes ?? 0;
        return bytes > 0 ? (int)Math.Max(1L, bytes / 1024L) : 512;
    }

    private void OnUploadLimitChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingControls || _applyingUploadLimit) return;
        _applyingUploadLimit = true;
        try
        {
            var limitOn = UploadLimitSwitch.IsChecked == true;
            UploadLimitBox.IsEnabled = limitOn;

            if (!limitOn)
            {
                _setUploadLimit?.Invoke(_row, null);
                return;
            }

            if (!TryParseSpeedLimit(UploadLimitBox.Text, out var parsedKb))
            {
                var fallbackKb = CurrentUploadLimitFallbackKb();
                UploadLimitBox.Text = fallbackKb.ToString(CultureInfo.InvariantCulture);
                _setUploadLimit?.Invoke(_row, fallbackKb);
                return;
            }

            if (parsedKb is null)
            {
                UploadLimitSwitch.IsChecked = false;
                UploadLimitBox.IsEnabled = false;
                _setUploadLimit?.Invoke(_row, null);
                return;
            }

            UploadLimitBox.Text = parsedKb.Value.ToString(CultureInfo.InvariantCulture);
            _setUploadLimit?.Invoke(_row, parsedKb.Value);
        }
        finally
        {
            _applyingUploadLimit = false;
        }
    }

    private void OnUploadLimitBoxLostFocus(object sender, RoutedEventArgs e) => ApplyUploadLimitFromBox();

    private void OnUploadLimitBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ApplyUploadLimitFromBox();
            e.Handled = true;
        }
    }

    private void ApplyUploadLimitFromBox()
    {
        if (_loadingControls || _applyingUploadLimit || UploadLimitSwitch.IsChecked != true) return;
        if (!TryParseSpeedLimit(UploadLimitBox.Text, out var parsedKb))
        {
            UploadLimitBox.Text = CurrentUploadLimitFallbackKb().ToString(CultureInfo.InvariantCulture);
            return;
        }

        if (parsedKb is null)
        {
            _applyingUploadLimit = true;
            try
            {
                UploadLimitSwitch.IsChecked = false;
                UploadLimitBox.IsEnabled = false;
            }
            finally
            {
                _applyingUploadLimit = false;
            }
            _setUploadLimit?.Invoke(_row, null);
            return;
        }

        UploadLimitBox.Text = parsedKb.Value.ToString(CultureInfo.InvariantCulture);
        _setUploadLimit?.Invoke(_row, parsedKb.Value);
    }

    private void OnAfterDownloadChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingControls) return;
        if (AfterDownloadBox.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        if (tag == "close-window")
        {
            _row.CloseProgressOnComplete = true;
            _row.CompletionActionOverride = "none";
        }
        else
        {
            _row.CloseProgressOnComplete = false;
            _row.CompletionActionOverride = tag;
        }
        _persist?.Invoke();
    }

    private void UpdatePowerWarning(string? tag)
    {
        var showWarning = AppSettings.IsPowerActionTag(tag);
        PowerWarningText.Visibility = showWarning ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void RefreshWhenAllFinishCombo()
    {
        _loadingControls = true;
        try
        {
            var effective = AppSettings.EffectiveWhenAllFinish(_settings);
            SelectComboByTag(WhenAllFinishBox, effective, "none");
            UpdatePowerWarning(effective);
        }
        finally
        {
            _loadingControls = false;
        }
    }

    private void OnWhenAllFinishChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingControls || _settings is null) return;
        if (WhenAllFinishBox.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        if (AppSettings.IsPowerActionTag(tag))
        {
            _settings.WhenAllFinishOneShot = tag;
            _settings.WhenAllDownloadsFinish = "none";
            _settings.ShutdownWhenAllComplete = false;
        }
        else
        {
            _settings.WhenAllFinishOneShot = null;
            _settings.WhenAllDownloadsFinish = tag;
            _settings.ShutdownWhenAllComplete = false;
        }
        UpdatePowerWarning(tag);
        _persist?.Invoke();
    }

    private void OnPauseResume(object sender, RoutedEventArgs e)
    {
        if (_row.State is DownloadState.Running or DownloadState.Seeding) _pause(_row);
        else if (_row.State is DownloadState.Paused or DownloadState.Queued) _resume(_row);
        Refresh();
    }

    private void OnHide(object sender, RoutedEventArgs e)
    {
        if (_terminalShown) Close();
        else Hide();
    }

    private void OnTerminalOpenFile(object sender, RoutedEventArgs e)
    {
        _openFile?.Invoke(_row);
        Close();
    }

    private void OnTerminalOpenFolder(object sender, RoutedEventArgs e) => _openFolder?.Invoke(_row);

    private void OnTerminalRetry(object sender, RoutedEventArgs e)
    {
        if (_retry is not null) _retry(_row);
        else _resume(_row);
        Refresh();
    }

    private void OnTerminalRefreshLink(object sender, RoutedEventArgs e) => _refreshLink?.Invoke(_row);

    private void OnTerminalRestart(object sender, RoutedEventArgs e)
    {
        _resume(_row);
        Refresh();
    }

    private void OnTerminalClose(object sender, RoutedEventArgs e) => Close();

    private void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (CancelConfirmPanel.Visibility == Visibility.Visible)
            {
                HideCancelConfirm();
                e.Handled = true;
                return;
            }
            e.Handled = true;
            Hide();
            return;
        }

        if (e.Key == Key.Space)
        {
            if (Keyboard.FocusedElement is TextBoxBase or ComboBox) return;
            if (PauseButton.IsVisible && PauseButton.IsEnabled)
            {
                e.Handled = true;
                OnPauseResume(this, new RoutedEventArgs());
            }
        }
    }

    private void OnCancelDownload(object sender, RoutedEventArgs e)
    {
        if (_terminal || _terminalShown) return;
        if (_row.State is DownloadState.Completed or DownloadState.Cancelled or DownloadState.Error) return;

        if (_row.State == DownloadState.Seeding)
        {
            ShowCancelConfirm(torrent: true, seedMode: true);
            return;
        }

        if (!CancelConfirmationPolicy.RequiresInlineConfirmation(_settings, _row))
        {
            _cancelWithUndo(_row);
            Refresh();
            return;
        }

        ShowCancelConfirm(CancelConfirmationPolicy.IsTorrent(_row));
    }

    private void ShowCancelConfirm(bool torrent, bool seedMode = false)
    {
        _cancelConfirmSeedMode = seedMode;
        CancelConfirmPanel.Visibility = Visibility.Visible;
        if (seedMode)
        {
            CancelConfirmMessage.Text = Strings.GetOr("cancel-torrent-question",
                "Remove this torrent? Files you already downloaded can be kept.");
            KeepDownloadingButton.Visibility = Visibility.Visible;
            KeepDownloadingButton.Content = Strings.GetOr("keep-seeding", "Keep seeding");
            KeepDownloadingButton.IsDefault = false;
            KeepDownloadingButton.IsCancel = true;
            PauseFromConfirmButton.Visibility = Visibility.Collapsed;
            ConfirmCancelButton.Visibility = Visibility.Collapsed;
            ConfirmDeletePartialCheck.Visibility = Visibility.Collapsed;
            TorrentRemoveKeepButton.Visibility = Visibility.Visible;
            TorrentRemoveKeepButton.IsDefault = true;
            TorrentRemoveDeleteButton.Visibility = Visibility.Visible;
        }
        else if (torrent)
        {
            CancelConfirmMessage.Text = Strings.GetOr("cancel-torrent-question",
                "Remove this torrent? Files you already downloaded can be kept.");
            KeepDownloadingButton.Visibility = Visibility.Visible;
            KeepDownloadingButton.Content = Strings.GetOr("keep-downloading", "Keep downloading");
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
            KeepDownloadingButton.Content = Strings.GetOr("keep-downloading", "Keep downloading");
            KeepDownloadingButton.IsDefault = true;
            KeepDownloadingButton.IsCancel = true;
            PauseFromConfirmButton.Visibility = Visibility.Visible;
            ConfirmCancelButton.Visibility = Visibility.Visible;
            ConfirmDeletePartialCheck.Visibility = Visibility.Visible;
            ConfirmDeletePartialCheck.IsChecked = false;
            TorrentRemoveKeepButton.Visibility = Visibility.Collapsed;
            TorrentRemoveDeleteButton.Visibility = Visibility.Collapsed;
            TorrentRemoveKeepButton.IsDefault = false;
        }
        KeepDownloadingButton.Focus();
    }

    private void HideCancelConfirm()
    {
        _cancelConfirmSeedMode = false;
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

    private static void SelectComboByTag(ComboBox box, string? tag, string fallbackTag)
    {
        foreach (var item in box.Items)
        {
            if (item is ComboBoxItem cbi && cbi.Tag is string s
                && string.Equals(s, tag, StringComparison.OrdinalIgnoreCase))
            {
                box.SelectedItem = cbi;
                return;
            }
        }
        foreach (var item in box.Items)
        {
            if (item is ComboBoxItem cbi && cbi.Tag is string s
                && string.Equals(s, fallbackTag, StringComparison.OrdinalIgnoreCase))
            {
                box.SelectedItem = cbi;
                return;
            }
        }
    }

    private static string FormatLoc(string key, string fallbackFormat, params object?[] args)
        => Strings.IsReady
            ? Strings.Format(key, args)
            : string.Format(CultureInfo.InvariantCulture, fallbackFormat, args);
}
