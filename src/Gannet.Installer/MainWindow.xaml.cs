#pragma warning disable CS8632
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Gannet.Core.Networking;
using Gannet.Core.Processes;
using Gannet.Core.Updates;

namespace Gannet.Installer
{
    public partial class MainWindow : Window
    {
        private enum WorkKind { None, Install, Uninstall }

        internal enum SetupPageKind { Ready, Working, Success, Error, Restart, Connector }
        internal enum RailStepState { Done, Current, Pending, Failed, Attention }
        internal enum SetupOutcome { Fresh, Update, Repair }
        internal enum BrowserRowAction { None, Connect, RestartBrowser, Retry }
        internal enum BrowserRowDisplayState { Connected, NotConnected, UpdateReady, Failed, Connecting }
        internal enum FooterKeyAction { None, Primary, Close, Back }

        internal sealed class DetailsExpansionState
        {
            public bool IsExpanded { get; private set; }
            public void SetExpanded(bool value) => IsExpanded = value;
        }

        private const uint SPI_GETCLIENTAREAANIMATION = 0x1042;

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SystemParametersInfo(
            uint uiAction,
            uint uiParam,
            [MarshalAs(UnmanagedType.Bool)] out bool pvParam,
            uint fWinIni);

        private static readonly Brush GreenBrush = CreateFrozenBrush(0x4A, 0xDE, 0x80);
        private static readonly Brush TealBrush = CreateFrozenBrush(0x2D, 0xD4, 0xBF);
        private static readonly Brush MutedBrush = CreateFrozenBrush(0x64, 0x74, 0x8B);
        private static readonly Brush RedBrush = CreateFrozenBrush(0xF8, 0x71, 0x71);
        private static readonly Brush AmberBrush = CreateFrozenBrush(0xF5, 0x9E, 0x0B);
        private static readonly Brush WhiteBrush = CreateFrozenBrush(0xFF, 0xFF, 0xFF);

        private readonly DispatcherTimer _timer;
        private readonly DispatcherTimer _autoCloseTimer;
        private readonly DispatcherTimer _connectorTimer;
        private readonly DispatcherTimer _connectorAutoBackTimer;
        private readonly DispatcherTimer _connectorToastTimer;
        private readonly List<string> _log = new();
        private readonly DetailsExpansionState _detailsState = new();
        private readonly Dictionary<string, InstallerOps.BrowserRowState> _diagBrowserStates = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _failedBrowserRegistrations = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _browserFailureRawErrors = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _browserFailureReasons = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _finishedRowOrder = new();
        private readonly List<string> _connectorRowOrder = new();
        private readonly List<BrowserRowEntry> _finishedRowEntries = new();
        private readonly List<BrowserRowEntry> _connectorRowEntries = new();
        private readonly Dictionary<string, BrowserRowDisplayState> _prevFinishedDisplayStates = new(StringComparer.OrdinalIgnoreCase);
        private sealed record BrowserRowEntry(
            Grid RowGrid,
            ConnectorSetup.ConnectorBrowser Browser,
            InstallerOps.BrowserRowState State,
            bool IsConnecting,
            Button? ActionButton,
            Button? OverflowButton,
            Button? RestartButton,
            Button? DetailsButton);

        private bool _busy;
        private WorkKind _work = WorkKind.None;
        private SetupPageKind _currentPage = SetupPageKind.Ready;
        private DateTime _workStartedAtUtc;
        private SemanticVersion? _preInstallVersion;
        private (string FromVersion, string ToVersion, bool Restart, string ReportPath)? _updateContext;
        private bool _syncingDetailsExpander;
        private bool _autoStartInitial;
        private bool _autoStartApplied;
        private bool _diagMode;
        private bool _diagBrowsersReal;
        private IReadOnlyList<ConnectorSetup.ConnectorBrowser>? _diagBrowsers;
        private ConnectorSetup.ConnectorBrowser? _connectorBrowser;
        private InstallerOps.ConnectorStrategy _connectorStrategy;
        private SetupPageKind _connectorReturnPage = SetupPageKind.Ready;
        private DateTime _connectorWaitStartedUtc;
        private bool _connectorTimedOut;
        private bool _connectorIsGuideMode;
        private string? _connectorClipboardPath;
        private const double BrowserRowHeight = 36d;
        private const double BrowserRowDividerHeight = 1d;
        private const int MaxVisibleBrowserRows = 5;

        private Storyboard? _connectorSpinnerStoryboard;
        private bool _connectorSpinnerRunning;
        private bool _restartingBrowser;
        private int _finishedFocusedRowIndex = -1;
        private int _connectorFocusedRowIndex = -1;
        private string? _connectingBrowserId;
        private string? _connectingBrowserName;
        private DateTime _connectingWaitStartedUtc;
        private int _finishedListTotalCount;
        private int _connectorListTotalCount;
        private ConnectorSetup.ConnectorBrowser? _pendingRestartBrowser;
        private Button? _browserFailureAnchor;
        private string _browserFailureClipboardText = string.Empty;
        private bool _browserPopupOffsetPending;

        public MainWindow()
        {
            InitializeComponent();
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _timer.Tick += (_, _) =>
            {
                var elapsed = DateTime.UtcNow - _workStartedAtUtc;
                ElapsedText.Text = FormatDuration(elapsed);
                if (_busy)
                {
                    try
                    {
                        var text = string.Join(Environment.NewLine, _log.ToArray());
                        if (!string.IsNullOrEmpty(text) && StatusBox.Text != text)
                        {
                            StatusBox.Text = text;
                        }
                    }
                    catch { }
                }
            };
            _autoCloseTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _autoCloseTimer.Tick += (_, _) =>
            {
                _autoCloseTimer.Stop();
                Close();
            };
            _connectorTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _connectorTimer.Tick += OnConnectorPollTick;
            _connectorAutoBackTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
            _connectorAutoBackTimer.Tick += (_, _) =>
            {
                _connectorAutoBackTimer.Stop();
                if (ConnectorPanel.Visibility == Visibility.Visible && _connectorIsGuideMode)
                {
                    NavigateBackFromConnector();
                    Activate();
                }
            };
            _connectorToastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _connectorToastTimer.Tick += (_, _) => HideConnectorToast();
            PreviewKeyDown += OnWindowPreviewKeyDown;
            SourceInitialized += (_, _) => ClampToWorkArea();
            Loaded += (_, _) => { if (!_busy && _work == WorkKind.None && !_diagMode) ShowReady(); };
            Activated += OnWindowActivated;
        }

        private void OnWindowActivated(object? sender, EventArgs e)
        {
            if (!Dispatcher.CheckAccess() || _busy)
            {
                return;
            }
            if (ConnectorPanel.Visibility == Visibility.Visible || ResultPanel.Visibility != Visibility.Visible)
            {
                return;
            }
            if (BrowserSection.Visibility == Visibility.Visible)
            {
                BuildBrowserRows();
            }
        }

        internal static (double Width, double Height) ClampWindowSizeToWorkArea(
            Rect workArea, double desiredWidth = 760d, double desiredHeight = 480d)
        {
            if (workArea.Width <= 0 || workArea.Height <= 0)
            {
                return (desiredWidth, desiredHeight);
            }

            var maxWidth = Math.Max(1d, workArea.Width - 16d);
            var maxHeight = Math.Max(1d, workArea.Height - 16d);
            return (Math.Min(desiredWidth, maxWidth), Math.Min(desiredHeight, maxHeight));
        }

        private void ClampToWorkArea()
        {
            var work = SystemParameters.WorkArea;
            var (targetWidth, targetHeight) = ClampWindowSizeToWorkArea(work);
            if (targetWidth < Width)
            {
                Width = targetWidth;
                Left = work.Left + Math.Max(0d, (work.Width - Width) / 2d);
            }
            if (targetHeight < Height)
            {
                Height = targetHeight;
                Top = work.Top + Math.Max(0d, (work.Height - Height) / 2d);
            }
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            _autoCloseTimer.Stop();
            StopConnectorTimers();
            CloseBrowserPopovers();
            if (_busy)
            {
                e.Cancel = true;
                return;
            }
            ApplyAutoStartIfChanged();
            base.OnClosing(e);
        }

        private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        private void ShowReady()
        {
            _autoCloseTimer.Stop();
            _currentPage = SetupPageKind.Ready;
            var hasVersion = InstallerOps.TryGetInstalledVersion(out var installed);
            var installPresent = Directory.Exists(InstallerOps.InstallRoot) || File.Exists(InstallerOps.ManifestPath);

            InstalledStateText.Text = hasVersion
                ? $"Gannet {installed} is already installed."
                : (installPresent ? "An existing Gannet installation was found." : "Not installed yet.");

            var isUpgradeNeeded = !SemanticVersion.TryParse(InstallerOps.VersionText, out var target)
                || target > installed;
            InstallButton.Content = !hasVersion
                ? (installPresent ? "Upgrade installation" : "Install Gannet")
                : (isUpgradeNeeded ? $"Upgrade to {InstallerOps.VersionText}" : "Repair installation");

            UninstallButton.IsEnabled = hasVersion || installPresent;
            ConnectorSetupButton.IsEnabled = Directory.Exists(ConnectorSetup.ConnectorRoot);
            SetupVersionText.Text = "Version " + InstallerOps.VersionText;

            StopConnectorTimers();
            CloseBrowserPopovers();
            ClearConnectingState();
            _finishedRowOrder.Clear();
            _connectorRowOrder.Clear();
            _prevFinishedDisplayStates.Clear();
            _finishedFocusedRowIndex = -1;
            _connectorFocusedRowIndex = -1;
            ConnectorPanel.Visibility = Visibility.Collapsed;
            MainScrollViewer.Visibility = Visibility.Visible;
            ReadyPanel.Visibility = Visibility.Visible;
            ProgressPanel.Visibility = Visibility.Collapsed;
            ResultPanel.Visibility = Visibility.Collapsed;
            MinimizeButton.Visibility = Visibility.Visible;
            CloseButton.IsEnabled = true;
            RefreshRailSteps(SetupPageKind.Ready);
            SetExpanderStateFromSession();
            if (_log.Count == 0)
            {
                StatusBox.Text = "No details yet. The installation log will appear here once an install or uninstall runs.";
            }

            if (IsLoaded)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
                {
                    if (IsLoaded && ReadyPanel.Visibility == Visibility.Visible)
                    {
                        InstallButton.Focus();
                    }
                });
            }
        }

        private void BeginWork(WorkKind kind)
        {
            _busy = true;
            _work = kind;
            _currentPage = SetupPageKind.Working;
            _log.Clear();
            _failedBrowserRegistrations.Clear();
            _browserFailureRawErrors.Clear();
            _browserFailureReasons.Clear();
            _finishedRowOrder.Clear();
            _connectorRowOrder.Clear();
            _prevFinishedDisplayStates.Clear();
            _finishedFocusedRowIndex = -1;
            _connectorFocusedRowIndex = -1;
            ClearConnectingState();
            CloseBrowserPopovers();
            _workStartedAtUtc = DateTime.UtcNow;
            _preInstallVersion = InstallerOps.TryGetInstalledVersion(out var installed) ? installed : null;
            _autoStartApplied = false;

            StopConnectorTimers();
            CloseBrowserPopovers();
            ClearConnectingState();
            _finishedRowOrder.Clear();
            _connectorRowOrder.Clear();
            _prevFinishedDisplayStates.Clear();
            _finishedFocusedRowIndex = -1;
            _connectorFocusedRowIndex = -1;
            ConnectorPanel.Visibility = Visibility.Collapsed;
            MainScrollViewer.Visibility = Visibility.Visible;
            ReadyPanel.Visibility = Visibility.Collapsed;
            ResultPanel.Visibility = Visibility.Collapsed;
            ProgressPanel.Visibility = Visibility.Visible;

            InstallProgressBar.Value = 0;
            PercentText.Text = "0%";
            ActivityText.Text = kind == WorkKind.Install ? "Starting installation…" : "Starting uninstall…";
            DetailText.Text = "";
            ElapsedText.Text = "0:00";
            StatusBox.Text = "Collecting details…";
            SetExpanderStateFromSession();
            MinimizeButton.Visibility = Visibility.Visible;
            CloseButton.IsEnabled = false;

            RefreshRailSteps(SetupPageKind.Working);
            _autoCloseTimer.Stop();
            _timer.Start();
        }

        internal static (RailStepState Install, RailStepState Browser, RailStepState Finished) RailStepsFor(
            SetupPageKind page, InstallerStage? stage = null, bool fromFinished = false)
        {
            return page switch
            {
                SetupPageKind.Ready => (RailStepState.Current, RailStepState.Pending, RailStepState.Pending),
                SetupPageKind.Success => (RailStepState.Done, RailStepState.Done, RailStepState.Done),
                SetupPageKind.Error => (RailStepState.Failed, RailStepState.Pending, RailStepState.Pending),
                SetupPageKind.Restart => (RailStepState.Done, RailStepState.Done, RailStepState.Current),
                SetupPageKind.Connector => fromFinished
                    ? (RailStepState.Done, RailStepState.Current, RailStepState.Pending)
                    : (RailStepState.Pending, RailStepState.Current, RailStepState.Pending),
                SetupPageKind.Working => stage switch
                {
                    null => (RailStepState.Current, RailStepState.Pending, RailStepState.Pending),
                    InstallerStage.Preparing
                        or InstallerStage.VerifyingPayload
                        or InstallerStage.StoppingApps
                        or InstallerStage.BackingUpState
                        or InstallerStage.CopyingFiles
                        or InstallerStage.FinalizingFiles
                        or InstallerStage.Uninstalling
                        or InstallerStage.RemovingFiles => (RailStepState.Current, RailStepState.Pending, RailStepState.Pending),
                    InstallerStage.RegisteringBrowsers
                        or InstallerStage.RemovingIntegration => (RailStepState.Done, RailStepState.Current, RailStepState.Pending),
                    InstallerStage.VerifyingInstall
                        or InstallerStage.Completed
                        or InstallerStage.Removed => (RailStepState.Done, RailStepState.Done, RailStepState.Current),
                    InstallerStage.RollingBack
                        or InstallerStage.Failed => (RailStepState.Failed, RailStepState.Pending, RailStepState.Pending),
                    _ => (RailStepState.Current, RailStepState.Pending, RailStepState.Pending)
                },
                _ => (RailStepState.Current, RailStepState.Pending, RailStepState.Pending)
            };
        }

        internal static (RailStepState Step, int AttentionCount) RailBrowserStepFor(
            IReadOnlyList<InstallerOps.BrowserRowState>? states)
        {
            if (states is null || states.Count == 0)
            {
                return (RailStepState.Done, 0);
            }

            var attentionCount = 0;
            for (var i = 0; i < states.Count; i++)
            {
                if (states[i] is InstallerOps.BrowserRowState.Failed or InstallerOps.BrowserRowState.UpdateReady)
                {
                    attentionCount++;
                }
            }

            return attentionCount > 0
                ? (RailStepState.Attention, attentionCount)
                : (RailStepState.Done, 0);
        }

        internal static string FormatRailAttentionSublabel(int attentionCount)
            => attentionCount == 1
                ? "1 needs attention"
                : $"{attentionCount} need attention";

        private void RefreshRailSteps(
            SetupPageKind page,
            InstallerStage? stage = null,
            bool fromFinished = false,
            IReadOnlyList<InstallerOps.BrowserRowState>? browserStates = null)
        {
            var (install, browser, finished) = RailStepsFor(page, stage, fromFinished);
            if (page == SetupPageKind.Success && browserStates is not null)
            {
                var (browserStep, attentionCount) = RailBrowserStepFor(browserStates);
                browser = browserStep;
                if (browserStep == RailStepState.Attention)
                {
                    RailBrowserSublabel.Text = FormatRailAttentionSublabel(attentionCount);
                    RailBrowserSublabel.Visibility = Visibility.Visible;
                }
                else
                {
                    RailBrowserSublabel.Text = string.Empty;
                    RailBrowserSublabel.Visibility = Visibility.Collapsed;
                }
            }
            else
            {
                RailBrowserSublabel.Text = string.Empty;
                RailBrowserSublabel.Visibility = Visibility.Collapsed;
            }

            ApplyRailStepState(RailInstallGlyph, RailInstallLabel, install);
            ApplyRailStepState(RailBrowserGlyph, RailBrowserLabel, browser);
            ApplyRailStepState(RailFinishedGlyph, RailFinishedLabel, finished);
        }

        private void ApplyRailStepState(TextBlock glyph, TextBlock label, RailStepState state)
        {
            switch (state)
            {
                case RailStepState.Done:
                    glyph.Text = "\u2713";
                    glyph.Foreground = ResolveBrush("SetupAccentTealBrush", TealBrush);
                    label.Foreground = ResolveBrush("SetupTextPrimaryBrush", WhiteBrush);
                    break;
                case RailStepState.Current:
                    glyph.Text = "\u25CF";
                    glyph.Foreground = ResolveBrush("SetupAccentTealBrush", TealBrush);
                    label.Foreground = ResolveBrush("SetupTextPrimaryBrush", WhiteBrush);
                    break;
                case RailStepState.Attention:
                    glyph.Text = "\u0021";
                    glyph.Foreground = ResolveBrush("SetupAmberBrush", AmberBrush);
                    label.Foreground = ResolveBrush("SetupTextPrimaryBrush", WhiteBrush);
                    break;
                case RailStepState.Failed:
                    glyph.Text = "\u2715";
                    glyph.Foreground = ResolveBrush("SetupErrorTextBrush", RedBrush);
                    label.Foreground = ResolveBrush("SetupErrorTextBrush", RedBrush);
                    break;
                default:
                    glyph.Text = "\u25CB";
                    glyph.Foreground = ResolveBrush("SetupTextMutedBrush", MutedBrush);
                    label.Foreground = ResolveBrush("SetupTextMutedBrush", MutedBrush);
                    break;
            }
        }

        private Brush ResolveBrush(string resourceKey, Brush fallback) =>
            TryFindResource(resourceKey) as Brush ?? fallback;

        private void OnProgress(InstallerProgress p)
        {
            if (!_busy || p is null)
            {
                return;
            }

            if (p.Stage == InstallerStage.RollingBack)
            {
                ActivityText.Text = "Rolling back changes…";
            }
            else if (p.Stage == InstallerStage.Failed)
            {
                if (!string.IsNullOrWhiteSpace(p.Message)) ActivityText.Text = p.Message;
            }
            else if (p.Stage != InstallerStage.Failed)
            {
                InstallProgressBar.Value = Math.Clamp(p.Percent, 0, 100);
                PercentText.Text = p.Percent + "%";
                ActivityText.Text = p.Message;
            }

            DetailText.Text = p.Detail ?? "";
            RefreshRailSteps(SetupPageKind.Working, p.Stage);
        }

        private void EndWork()
        {
            _busy = false;
            _timer.Stop();
            CloseButton.IsEnabled = true;
            StatusBox.Text = string.Join(Environment.NewLine, _log);
        }

        internal static SetupOutcome OutcomeFor(SemanticVersion? pre, SemanticVersion target)
        {
            if (pre is null)
            {
                return SetupOutcome.Fresh;
            }
            return pre < target ? SetupOutcome.Update : SetupOutcome.Repair;
        }

        internal static (string Title, string Subtitle) OutcomeTexts(
            SetupOutcome outcome,
            string versionText,
            string? fromVersionText)
        {
            return outcome switch
            {
                SetupOutcome.Fresh => ($"Gannet {versionText} is installed", string.Empty),
                SetupOutcome.Update => (
                    $"Gannet is updated to {versionText}",
                    $"Updated from {(!string.IsNullOrWhiteSpace(fromVersionText) ? fromVersionText.Trim() : DecrementVersionText(versionText))}. Your settings were kept."),
                SetupOutcome.Repair => ("Gannet is repaired", string.Empty),
                _ => ($"Gannet {versionText} is installed", string.Empty)
            };
        }

        internal static string DecrementVersionText(string versionText)
        {
            if (SemanticVersion.TryParse(versionText, out var v))
            {
                if (v.Patch > 0) return new SemanticVersion(v.Major, v.Minor, v.Patch - 1).ToString();
                if (v.Minor > 0) return new SemanticVersion(v.Major, v.Minor - 1, 0).ToString();
                if (v.Major > 0) return new SemanticVersion(v.Major - 1, 0, 0).ToString();
                return "0.0.0";
            }

            if (string.IsNullOrWhiteSpace(versionText))
            {
                return "0.0.0";
            }

            var parts = versionText.Trim().Split('.');
            if (parts.Length > 0 && int.TryParse(parts[^1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var last) && last > 0)
            {
                parts[^1] = (last - 1).ToString(CultureInfo.InvariantCulture);
                return string.Join('.', parts);
            }
            return versionText.Trim();
        }

        internal static BrowserRowAction RowActionFor(
            InstallerOps.BrowserRowState state,
            InstallerOps.ConnectorStrategy strategy)
        {
            _ = strategy;
            return state switch
            {
                InstallerOps.BrowserRowState.Connected => BrowserRowAction.None,
                InstallerOps.BrowserRowState.UpdateReady => BrowserRowAction.RestartBrowser,
                InstallerOps.BrowserRowState.Failed => BrowserRowAction.Retry,
                _ => BrowserRowAction.Connect
            };
        }

        internal static int DisplayPriority(InstallerOps.BrowserRowState state)
            => state switch
            {
                InstallerOps.BrowserRowState.Failed => 0,
                InstallerOps.BrowserRowState.UpdateReady => 1,
                InstallerOps.BrowserRowState.NotConnected => 2,
                InstallerOps.BrowserRowState.Connected => 3,
                _ => 2
            };

        internal static IReadOnlyList<ConnectorSetup.ConnectorBrowser> SortBrowsersForDisplay(
            IReadOnlyList<ConnectorSetup.ConnectorBrowser> browsers,
            Func<string, InstallerOps.BrowserRowState> stateOf,
            string? defaultBrowserId)
        {
            if (browsers is null || browsers.Count == 0)
            {
                return Array.Empty<ConnectorSetup.ConnectorBrowser>();
            }
            if (stateOf is null)
            {
                throw new ArgumentNullException(nameof(stateOf));
            }

            return browsers
                .Select((browser, index) => (
                    Browser: browser,
                    Priority: DisplayPriority(stateOf(browser.Id)),
                    IsDefaultRank: !string.IsNullOrWhiteSpace(defaultBrowserId)
                        && string.Equals(browser.Id, defaultBrowserId, StringComparison.OrdinalIgnoreCase)
                        ? 0
                        : 1,
                    Index: index))
                .OrderBy(entry => entry.Priority)
                .ThenBy(entry => entry.IsDefaultRank)
                .ThenBy(entry => entry.Browser.Name ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .ThenBy(entry => entry.Index)
                .Select(entry => entry.Browser)
                .ToArray();
        }

        internal static IReadOnlyList<string> OrderWithFreeze(
            IReadOnlyList<string>? prevOrderIds,
            IReadOnlyList<string> sortedIds)
        {
            if (sortedIds is null || sortedIds.Count == 0)
            {
                return Array.Empty<string>();
            }
            if (prevOrderIds is null || prevOrderIds.Count == 0)
            {
                return sortedIds.ToArray();
            }

            var available = new HashSet<string>(sortedIds, StringComparer.OrdinalIgnoreCase);
            var emitted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var result = new List<string>(sortedIds.Count);

            for (var i = 0; i < prevOrderIds.Count; i++)
            {
                var id = prevOrderIds[i];
                if (!string.IsNullOrWhiteSpace(id) && available.Contains(id) && emitted.Add(id))
                {
                    result.Add(id);
                }
            }

            for (var i = 0; i < sortedIds.Count; i++)
            {
                var id = sortedIds[i];
                if (!string.IsNullOrWhiteSpace(id) && emitted.Add(id))
                {
                    result.Add(id);
                }
            }

            return result;
        }

        internal static string FormatConnectedCount(int connected, int total)
            => $"{Math.Max(0, connected)} of {Math.Max(0, total)} connected";

        internal static int ComputeMoreBelowCount(
            int totalCount,
            double verticalOffset,
            double viewportHeight,
            double extentHeight)
        {
            if (totalCount <= MaxVisibleBrowserRows)
            {
                return 0;
            }

            if (viewportHeight <= 0 || extentHeight <= 0)
            {
                return totalCount - MaxVisibleBrowserRows;
            }

            var scrollable = extentHeight - viewportHeight;
            if (scrollable <= 0.5 || verticalOffset >= scrollable - 0.5)
            {
                return 0;
            }

            var rowStride = (extentHeight + BrowserRowDividerHeight) / totalCount;
            if (rowStride <= 0)
            {
                return 0;
            }

            var visibleEndCount = (int)Math.Floor((verticalOffset + viewportHeight + BrowserRowDividerHeight + 0.5) / rowStride);
            return Math.Max(1, totalCount - visibleEndCount);
        }

        internal static BrowserRowDisplayState DisplayRowState(
            InstallerOps.BrowserRowState underlying,
            bool isConnecting)
        {
            if (isConnecting)
            {
                return BrowserRowDisplayState.Connecting;
            }
            return underlying switch
            {
                InstallerOps.BrowserRowState.Connected => BrowserRowDisplayState.Connected,
                InstallerOps.BrowserRowState.UpdateReady => BrowserRowDisplayState.UpdateReady,
                InstallerOps.BrowserRowState.Failed => BrowserRowDisplayState.Failed,
                _ => BrowserRowDisplayState.NotConnected
            };
        }

        internal static (string Reason, string Fix) DescribeBrowserFailure(string? rawError, string browserId)
        {
            _ = browserId;
            var text = (rawError ?? string.Empty).Trim().ToLowerInvariant();
            if (text.Contains("xpi", StringComparison.Ordinal) || text.Contains("signed", StringComparison.Ordinal))
            {
                return (
                    "Signed Firefox add-on is missing.",
                    "Reconnect to use the temporary add-on instead.");
            }
            if (text.Contains("folder", StringComparison.Ordinal)
                || text.Contains("connector dir", StringComparison.Ordinal)
                || text.Contains("not found", StringComparison.Ordinal))
            {
                return (
                    "Connector folder is missing.",
                    "Reinstall Gannet to restore the connector files.");
            }
            if (text.Contains("access", StringComparison.Ordinal)
                || text.Contains("denied", StringComparison.Ordinal)
                || text.Contains("permission", StringComparison.Ordinal)
                || text.Contains("registry", StringComparison.Ordinal))
            {
                return (
                    "Windows denied the registration change.",
                    "Try again, or connect manually from browser settings.");
            }
            return (
                "Registration did not complete.",
                "Try again.");
        }

        internal static string FormatFailureClipboardText(string browserName, string reason, string fix)
            => $"{browserName} failed: {reason} Fix: {fix}";

        internal static string FormatBrowserRowAutomationName(
            string browserName,
            bool isDefault,
            string statusText,
            string? actionLabel)
        {
            var parts = new List<string>(4) { browserName };
            if (isDefault)
            {
                parts.Add("Default browser");
            }
            if (!string.IsNullOrWhiteSpace(statusText))
            {
                parts.Add(statusText);
            }
            if (!string.IsNullOrWhiteSpace(actionLabel))
            {
                parts.Add($"{actionLabel} button");
            }
            return string.Join(", ", parts);
        }

        /// <summary>
        /// Returns <paramref name="fullText"/> when its measured width fits within
        /// <paramref name="availWidth"/>, or <paramref name="fallbackText"/> otherwise.
        /// </summary>
        internal static string FitStatusText(
            string fullText,
            string fallbackText,
            double availWidth,
            Func<string, double> measure)
        {
            ArgumentNullException.ThrowIfNull(measure);
            return measure(fullText) <= availWidth ? fullText : fallbackText;
        }

        internal static int NextFocusedRowIndex(int currentIndex, Key key, int rowCount)
        {
            if (rowCount <= 0)
            {
                return -1;
            }
            return key switch
            {
                Key.Down => currentIndex < 0 ? 0 : Math.Min(rowCount - 1, currentIndex + 1),
                Key.Up => currentIndex < 0 ? 0 : Math.Max(0, currentIndex - 1),
                _ => currentIndex
            };
        }

        internal static FooterKeyAction KeyActionFor(
            SetupPageKind page,
            Key key,
            bool focusIsButtonOrToggle,
            bool focusIsEditableText,
            bool focusIsBrowserList = false)
        {
            if (page == SetupPageKind.Connector)
            {
                return key == Key.Escape ? FooterKeyAction.Back : FooterKeyAction.None;
            }
            if (page is not (SetupPageKind.Success or SetupPageKind.Error or SetupPageKind.Restart))
            {
                return FooterKeyAction.None;
            }
            if (key == Key.Escape)
            {
                return FooterKeyAction.Close;
            }
            if (key == Key.Enter && !focusIsButtonOrToggle && !focusIsEditableText && !focusIsBrowserList)
            {
                return FooterKeyAction.Primary;
            }
            return FooterKeyAction.None;
        }

        internal static bool IsReducedMotionEnabled()
        {
            try
            {
                if (SystemParametersInfo(SPI_GETCLIENTAREAANIMATION, 0, out var animationsEnabled, 0))
                {
                    return !animationsEnabled;
                }
            }
            catch
            {
            }
            return false;
        }

        internal static string FormatDuration(TimeSpan elapsed)
        {
            if (elapsed < TimeSpan.Zero)
            {
                elapsed = TimeSpan.Zero;
            }
            return $"{(int)elapsed.TotalMinutes}:{elapsed.Seconds:D2}";
        }

        internal static string FormatInstalledSize(long bytes)
        {
            if (bytes <= 0)
            {
                return "0 B";
            }
            if (bytes >= 1L << 30)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:0.00} GB", bytes / (double)(1L << 30));
            }
            if (bytes >= 1L << 20)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:0.0} MB", bytes / (double)(1L << 20));
            }
            if (bytes >= 1L << 10)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:0.0} KB", bytes / (double)(1L << 10));
            }
            return string.Format(CultureInfo.InvariantCulture, "{0} B", bytes);
        }

        private static long ComputeInstalledSizeBytes(string root)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
                {
                    return 0;
                }
                long total = 0;
                foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                {
                    try
                    {
                        total += new FileInfo(file).Length;
                    }
                    catch { }
                }
                return total;
            }
            catch
            {
                return 0;
            }
        }

        private void SetResultBadgeMode(SetupPageKind mode)
        {
            ResultBadgeCheck.BeginAnimation(System.Windows.Shapes.Shape.StrokeDashOffsetProperty, null);

            switch (mode)
            {
                case SetupPageKind.Success:
                    ResultBadgeCircle.Fill = ResolveBrush("SetupAccentTealBrush", TealBrush);
                    ResultBadgeCheck.Visibility = Visibility.Visible;
                    ResultBadgeCross.Visibility = Visibility.Collapsed;
                    ResultBadgeExclaim.Visibility = Visibility.Collapsed;
                    ResultBadgeDot.Visibility = Visibility.Collapsed;
                    ResultBadgeCheck.StrokeDashOffset = IsReducedMotionEnabled() ? 0d : 28d;
                    break;
                case SetupPageKind.Error:
                    ResultBadgeCircle.Fill = ResolveBrush("SetupErrorTextBrush", RedBrush);
                    ResultBadgeCheck.Visibility = Visibility.Collapsed;
                    ResultBadgeCross.Visibility = Visibility.Visible;
                    ResultBadgeExclaim.Visibility = Visibility.Collapsed;
                    ResultBadgeDot.Visibility = Visibility.Collapsed;
                    break;
                case SetupPageKind.Restart:
                    ResultBadgeCircle.Fill = ResolveBrush("SetupAmberBrush", AmberBrush);
                    ResultBadgeCheck.Visibility = Visibility.Collapsed;
                    ResultBadgeCross.Visibility = Visibility.Collapsed;
                    ResultBadgeExclaim.Visibility = Visibility.Visible;
                    ResultBadgeDot.Visibility = Visibility.Visible;
                    break;
            }
        }

        private void TriggerSuccessBadgeDrawIn()
        {
            if (IsReducedMotionEnabled())
            {
                ResultBadgeCheck.BeginAnimation(System.Windows.Shapes.Shape.StrokeDashOffsetProperty, null);
                ResultBadgeCheck.StrokeDashOffset = 0d;
                return;
            }

            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (ResultPanel.Visibility != Visibility.Visible || ResultBadgeCheck.Visibility != Visibility.Visible)
                {
                    return;
                }
                var animation = new DoubleAnimation(28d, 0d, TimeSpan.FromMilliseconds(300))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                ResultBadgeCheck.BeginAnimation(System.Windows.Shapes.Shape.StrokeDashOffsetProperty, animation);
            });
        }

        private void FocusPrimaryResultButton()
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (ResultPanel.Visibility == Visibility.Visible && PrimaryResultButton.Visibility == Visibility.Visible)
                {
                    PrimaryResultButton.Focus();
                }
            });
        }

        private void SetExpanderStateFromSession()
        {
            _syncingDetailsExpander = true;
            try
            {
                StatusExpander.IsExpanded = _detailsState.IsExpanded;
            }
            finally
            {
                _syncingDetailsExpander = false;
            }
        }

        private void OnStatusExpanderChanged(object sender, RoutedEventArgs e)
        {
            if (_syncingDetailsExpander)
            {
                return;
            }
            _detailsState.SetExpanded(StatusExpander.IsExpanded);
        }

        private void UpdateDetailsMetadata(bool isDiag)
        {
            DetailsInstallFolderText.Text = InstallerOps.InstallRoot;
            DetailsDurationText.Text = isDiag ? "0:03" : FormatDuration(DateTime.UtcNow - _workStartedAtUtc);
            var sizeBytes = ComputeInstalledSizeBytes(InstallerOps.InstallRoot);
            DetailsSizeText.Text = isDiag && sizeBytes == 0 ? "48.2 MB" : FormatInstalledSize(sizeBytes);
        }

        private void ShowSuccess(WorkKind kind)
        {
            StopConnectorTimers();
            CloseBrowserPopovers();
            _currentPage = SetupPageKind.Success;
            ConnectorPanel.Visibility = Visibility.Collapsed;
            MainScrollViewer.Visibility = Visibility.Visible;
            ReadyPanel.Visibility = Visibility.Collapsed;
            ProgressPanel.Visibility = Visibility.Collapsed;
            MinimizeButton.Visibility = Visibility.Collapsed;
            RefreshRailSteps(SetupPageKind.Success);
            SetResultBadgeMode(SetupPageKind.Success);

            if (kind == WorkKind.Install)
            {
                _finishedRowOrder.Clear();
                _prevFinishedDisplayStates.Clear();
                _finishedFocusedRowIndex = -1;
                BrowserStatusAnnouncer.Text = string.Empty;

                var target = SemanticVersion.TryParse(InstallerOps.VersionText, out var parsed)
                    ? parsed
                    : new SemanticVersion(1, 0, 6);
                var outcome = OutcomeFor(_preInstallVersion, target);
                var (title, subtitle) = OutcomeTexts(outcome, InstallerOps.VersionText, _preInstallVersion?.ToString());

                ResultTitle.Text = title;
                ResultMessage.Text = subtitle;
                ResultMessage.Visibility = string.IsNullOrEmpty(subtitle) ? Visibility.Collapsed : Visibility.Visible;

                BrowserSection.Visibility = Visibility.Visible;
                BuildBrowserRows();

                _autoStartInitial = _diagMode
                    ? true
                    : InstallerOps.ReadInitialAutoStart(InstallerOps.SettingsJsonPath, InstallerOps.RunValueExists);
                _autoStartApplied = false;
                AutoStartCheck.IsChecked = _autoStartInitial;
                AutoStartCheck.Visibility = Visibility.Visible;

                PrimaryResultButton.Content = "Open Gannet";
                CopyDetailsButton.Visibility = Visibility.Collapsed;
                CloseResultButton.Content = "Close";
                CloseResultButton.Visibility = Visibility.Visible;
                WhatsNewButton.Content = $"What's new in {InstallerOps.VersionText}";
                WhatsNewButton.Visibility = Visibility.Visible;
            }
            else
            {
                ResultTitle.Text = "Gannet was removed";
                ResultMessage.Text = "Your downloads and settings were kept.";
                ResultMessage.Visibility = Visibility.Visible;

                BrowserSection.Visibility = Visibility.Collapsed;
                AutoStartCheck.Visibility = Visibility.Collapsed;
                WhatsNewButton.Visibility = Visibility.Collapsed;

                PrimaryResultButton.Content = "Close";
                CopyDetailsButton.Visibility = Visibility.Collapsed;
                CloseResultButton.Visibility = Visibility.Collapsed;
            }

            if (string.IsNullOrWhiteSpace(StatusBox.Text))
            {
                StatusBox.Text = string.IsNullOrWhiteSpace(ResultMessage.Text) ? ResultTitle.Text : ResultMessage.Text;
            }

            UpdateDetailsMetadata(_diagMode);
            SetExpanderStateFromSession();
            ResultPanel.Visibility = Visibility.Visible;
            TriggerSuccessBadgeDrawIn();
            FocusPrimaryResultButton();
        }

        private void ShowError(string title, string message, WorkKind kind)
            => ShowError(title, message, kind, null);

        private void ShowError(string title, string message, WorkKind kind, string? code)
        {
            _ = title;
            StopConnectorTimers();
            CloseBrowserPopovers();
            _currentPage = SetupPageKind.Error;
            ConnectorPanel.Visibility = Visibility.Collapsed;
            MainScrollViewer.Visibility = Visibility.Visible;
            ReadyPanel.Visibility = Visibility.Collapsed;
            ProgressPanel.Visibility = Visibility.Collapsed;
            MinimizeButton.Visibility = Visibility.Collapsed;
            RefreshRailSteps(SetupPageKind.Error);
            SetResultBadgeMode(SetupPageKind.Error);

            var errorTitle = kind == WorkKind.Uninstall
                ? "Gannet couldn't be uninstalled"
                : "Gannet couldn't be installed";
            ResultTitle.Text = errorTitle;

            var clean = CleanFailureReason(message);
            if (string.IsNullOrEmpty(clean)) clean = "The operation did not complete.";
            ResultMessage.Text = clean;
            ResultMessage.Visibility = Visibility.Visible;

            BrowserSection.Visibility = Visibility.Collapsed;
            AutoStartCheck.Visibility = Visibility.Collapsed;
            WhatsNewButton.Visibility = Visibility.Collapsed;

            StatusBox.Text = BuildFailureDetails(errorTitle, clean, code, _log.ToArray());
            StatusBox.CaretIndex = 0;
            StatusBox.ScrollToHome();

            PrimaryResultButton.Content = "Retry";
            CopyDetailsButton.Visibility = Visibility.Visible;
            CloseResultButton.Visibility = Visibility.Collapsed;

            UpdateDetailsMetadata(_diagMode);
            SetExpanderStateFromSession();
            ResultPanel.Visibility = Visibility.Visible;
            FocusPrimaryResultButton();
        }

        private void ShowRestartNeeded(string? reason)
        {
            StopConnectorTimers();
            CloseBrowserPopovers();
            _currentPage = SetupPageKind.Restart;
            ConnectorPanel.Visibility = Visibility.Collapsed;
            MainScrollViewer.Visibility = Visibility.Visible;
            ReadyPanel.Visibility = Visibility.Collapsed;
            ProgressPanel.Visibility = Visibility.Collapsed;
            MinimizeButton.Visibility = Visibility.Collapsed;
            RefreshRailSteps(SetupPageKind.Restart);
            SetResultBadgeMode(SetupPageKind.Restart);

            ResultTitle.Text = "Restart Windows to finish installing Gannet";
            ResultMessage.Text = !string.IsNullOrWhiteSpace(reason)
                ? reason.Trim()
                : "Some files are in use and will finish updating after your computer restarts.";
            ResultMessage.Visibility = Visibility.Visible;

            BrowserSection.Visibility = Visibility.Collapsed;
            AutoStartCheck.Visibility = Visibility.Collapsed;
            WhatsNewButton.Visibility = Visibility.Collapsed;

            PrimaryResultButton.Content = "Restart Windows";
            CopyDetailsButton.Visibility = Visibility.Visible;
            CloseResultButton.Content = "Later";
            CloseResultButton.Visibility = Visibility.Visible;

            if (string.IsNullOrWhiteSpace(StatusBox.Text))
            {
                StatusBox.Text = ResultMessage.Text;
            }

            UpdateDetailsMetadata(_diagMode);
            SetExpanderStateFromSession();
            ResultPanel.Visibility = Visibility.Visible;
            FocusPrimaryResultButton();
        }

        internal void ShowDiagFinalPage(string outcome, string? browsers)
        {
            _diagMode = true;
            _busy = false;
            _timer.Stop();
            _autoCloseTimer.Stop();
            CloseButton.IsEnabled = true;
            SetupVersionText.Text = "Version " + InstallerOps.VersionText;

            var mode = (outcome ?? string.Empty).Trim().ToLowerInvariant();
            if (mode == "ready")
            {
                _work = WorkKind.None;
                ShowReady();
                return;
            }

            if (mode == "working")
            {
                StopConnectorTimers();
                _work = WorkKind.Install;
                _currentPage = SetupPageKind.Working;
                ConnectorPanel.Visibility = Visibility.Collapsed;
                MainScrollViewer.Visibility = Visibility.Visible;
                ReadyPanel.Visibility = Visibility.Collapsed;
                ResultPanel.Visibility = Visibility.Collapsed;
                ProgressPanel.Visibility = Visibility.Visible;
                MinimizeButton.Visibility = Visibility.Visible;
                ActivityText.Text = "Installing Gannet";
                DetailText.Text = "Copying application files (18/29)";
                InstallProgressBar.Value = 62;
                PercentText.Text = "62%";
                ElapsedText.Text = "0:03";
                RefreshRailSteps(SetupPageKind.Working, InstallerStage.CopyingFiles);
                StatusBox.Text = "[diag] Working page at 62% (CopyingFiles)";
                return;
            }

            if (mode == "error")
            {
                _work = WorkKind.Install;
                _log.Clear();
                _log.Add("Preparing installation files");
                _log.Add("INSTALL-FAIL: ERR_INSTALL_APP_RUNNING Please close Gannet before continuing.");
                ShowError("Installation failed", "ERR_INSTALL_APP_RUNNING Please close Gannet before continuing.", WorkKind.Install, "ERR_INSTALL_APP_RUNNING");
                return;
            }

            if (mode == "restart")
            {
                _work = WorkKind.Install;
                _log.Clear();
                _log.Add("Preparing installation files");
                _log.Add("Update staged; restart required to finish replacing files in use.");
                StatusBox.Text = string.Join(Environment.NewLine, _log);
                ShowRestartNeeded("Some files are in use and will finish updating after your computer restarts.");
                return;
            }

            // fresh | update | repair
            _work = WorkKind.Install;
            var target = SemanticVersion.TryParse(InstallerOps.VersionText, out var parsed)
                ? parsed
                : new SemanticVersion(1, 0, 6);
            if (mode == "update")
            {
                var prevText = DecrementVersionText(InstallerOps.VersionText);
                _preInstallVersion = SemanticVersion.TryParse(prevText, out var pv)
                    ? pv
                    : new SemanticVersion(0, 0, 0);
            }
            else if (mode == "repair")
            {
                _preInstallVersion = target;
            }
            else
            {
                _preInstallVersion = null;
            }

            SeedDiagBrowsers(browsers);
            _log.Clear();
            _log.Add("Preparing installation files");
            _log.Add("Installing Gannet " + InstallerOps.VersionText);
            _log.Add("Registering browser integration");
            _log.Add("INSTALL-OK");
            StatusBox.Text = string.Join(Environment.NewLine, _log);
            ShowSuccess(WorkKind.Install);
        }

        private void SeedDiagBrowsers(string? browsersArg)
        {
            _diagBrowserStates.Clear();
            _failedBrowserRegistrations.Clear();
            _browserFailureRawErrors.Clear();
            _browserFailureReasons.Clear();
            _finishedRowOrder.Clear();
            _connectorRowOrder.Clear();
            _prevFinishedDisplayStates.Clear();
            _finishedFocusedRowIndex = -1;
            _connectorFocusedRowIndex = -1;

            var mode = (browsersArg ?? "real").Trim().ToLowerInvariant();
            if (mode == "none")
            {
                _diagBrowsersReal = false;
                _diagBrowsers = Array.Empty<ConnectorSetup.ConnectorBrowser>();
                return;
            }

            IReadOnlyList<ConnectorSetup.ConnectorBrowser>? detected = null;
            string ResolveFakeExePath(string id) =>
                (detected ??= ConnectorSetup.DetectBrowsers())
                    .FirstOrDefault(b => string.Equals(b.Id, id, StringComparison.OrdinalIgnoreCase))
                    ?.ExePath
                ?? string.Empty;

            ConnectorSetup.ConnectorBrowser MakeDiagBrowser(string id)
            {
                var entry = ConnectorSetup.FindCatalogEntry(id);
                if (entry is not null)
                {
                    return ConnectorSetup.ToConnectorBrowser(entry, ResolveFakeExePath(id));
                }
                return new ConnectorSetup.ConnectorBrowser(
                    id, id, ResolveFakeExePath(id), "chrome://extensions/", true);
            }

            void SeedDiagFailure(string id, string rawError)
            {
                _failedBrowserRegistrations.Add(id);
                _browserFailureRawErrors[id] = rawError;
                _browserFailureReasons[id] = DescribeBrowserFailure(rawError, id).Reason;
            }

            switch (mode)
            {
                case "connected":
                    _diagBrowserStates["chrome"] = InstallerOps.BrowserRowState.Connected;
                    _diagBrowserStates["edge"] = InstallerOps.BrowserRowState.Connected;
                    _diagBrowserStates["firefox"] = InstallerOps.BrowserRowState.Connected;
                    break;
                case "update-ready":
                    _diagBrowserStates["chrome"] = InstallerOps.BrowserRowState.UpdateReady;
                    _diagBrowserStates["edge"] = InstallerOps.BrowserRowState.UpdateReady;
                    _diagBrowserStates["firefox"] = InstallerOps.BrowserRowState.UpdateReady;
                    break;
                case "not-connected":
                    _diagBrowserStates["chrome"] = InstallerOps.BrowserRowState.NotConnected;
                    _diagBrowserStates["edge"] = InstallerOps.BrowserRowState.NotConnected;
                    _diagBrowserStates["firefox"] = InstallerOps.BrowserRowState.NotConnected;
                    break;
                case "failed":
                    _diagBrowserStates["chrome"] = InstallerOps.BrowserRowState.Failed;
                    _diagBrowserStates["edge"] = InstallerOps.BrowserRowState.Failed;
                    _diagBrowserStates["firefox"] = InstallerOps.BrowserRowState.Failed;
                    SeedDiagFailure("chrome", "Windows denied registry access.");
                    SeedDiagFailure("edge", "Windows denied registry access.");
                    SeedDiagFailure("firefox", "Signed Firefox add-on not found.");
                    break;
                case "mixed":
                    _diagBrowserStates["chrome"] = InstallerOps.BrowserRowState.Connected;
                    _diagBrowserStates["edge"] = InstallerOps.BrowserRowState.UpdateReady;
                    _diagBrowserStates["firefox"] = InstallerOps.BrowserRowState.NotConnected;
                    break;
                case "three":
                    _diagBrowserStates["firefox"] = InstallerOps.BrowserRowState.Failed;
                    _diagBrowserStates["edge"] = InstallerOps.BrowserRowState.UpdateReady;
                    _diagBrowserStates["chrome"] = InstallerOps.BrowserRowState.Connected;
                    SeedDiagFailure("firefox", "Signed Firefox add-on not found.");
                    _diagBrowsersReal = false;
                    _diagBrowsers = new[]
                    {
                        MakeDiagBrowser("firefox"),
                        MakeDiagBrowser("edge"),
                        MakeDiagBrowser("chrome")
                    };
                    return;
                case "many":
                    _diagBrowserStates["chrome"] = InstallerOps.BrowserRowState.Connected;
                    _diagBrowserStates["edge"] = InstallerOps.BrowserRowState.UpdateReady;
                    _diagBrowserStates["brave"] = InstallerOps.BrowserRowState.NotConnected;
                    _diagBrowserStates["firefox"] = InstallerOps.BrowserRowState.Failed;
                    _diagBrowserStates["opera"] = InstallerOps.BrowserRowState.NotConnected;
                    _diagBrowserStates["vivaldi"] = InstallerOps.BrowserRowState.Connected;
                    SeedDiagFailure("firefox", "Signed Firefox add-on not found.");
                    _diagBrowsersReal = false;
                    _diagBrowsers = new[]
                    {
                        new ConnectorSetup.ConnectorBrowser(
                            "chrome", "Google Chrome", ResolveFakeExePath("chrome"), "chrome://extensions/", true,
                            InstallerOps.ChromeNmKey, @"Google\Chrome\User Data",
                            ConnectorSetup.BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),
                        new ConnectorSetup.ConnectorBrowser(
                            "edge", "Microsoft Edge", ResolveFakeExePath("edge"), "edge://extensions/", true,
                            InstallerOps.EdgeNmKey, @"Microsoft\Edge\User Data",
                            ConnectorSetup.BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.StoreInstall),
                        new ConnectorSetup.ConnectorBrowser(
                            "brave", "Brave", ResolveFakeExePath("brave"), "brave://extensions/", true,
                            ConnectorSetup.BuildNmKeyPath(@"BraveSoftware\Brave-Browser"), @"BraveSoftware\Brave-Browser\User Data",
                            ConnectorSetup.BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),
                        new ConnectorSetup.ConnectorBrowser(
                            "firefox", "Mozilla Firefox", ResolveFakeExePath("firefox"), "about:debugging#/runtime/this-firefox", false,
                            InstallerOps.FirefoxNmKey, null,
                            ConnectorSetup.BrowserFamily.Firefox, InstallerOps.ConnectorStrategy.TemporaryAddon, @"Mozilla\Firefox"),
                        new ConnectorSetup.ConnectorBrowser(
                            "opera", "Opera", ResolveFakeExePath("opera"), "opera://extensions/", true,
                            ConnectorSetup.BuildNmKeyPath("Opera Software"), "Opera Software",
                            ConnectorSetup.BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided, "Opera Software"),
                        new ConnectorSetup.ConnectorBrowser(
                            "vivaldi", "Vivaldi", ResolveFakeExePath("vivaldi"), "vivaldi://extensions/", true,
                            ConnectorSetup.BuildNmKeyPath("Vivaldi"), @"Vivaldi\User Data",
                            ConnectorSetup.BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided)
                    };
                    return;
                case "nine":
                    _diagBrowserStates["chrome"] = InstallerOps.BrowserRowState.Connected;
                    _diagBrowserStates["edge"] = InstallerOps.BrowserRowState.UpdateReady;
                    _diagBrowserStates["brave"] = InstallerOps.BrowserRowState.NotConnected;
                    _diagBrowserStates["firefox"] = InstallerOps.BrowserRowState.Failed;
                    _diagBrowserStates["opera"] = InstallerOps.BrowserRowState.NotConnected;
                    _diagBrowserStates["vivaldi"] = InstallerOps.BrowserRowState.Connected;
                    _diagBrowserStates["waterfox"] = InstallerOps.BrowserRowState.NotConnected;
                    _diagBrowserStates["zen"] = InstallerOps.BrowserRowState.Connected;
                    _diagBrowserStates["floorp"] = InstallerOps.BrowserRowState.NotConnected;
                    SeedDiagFailure("firefox", "Signed Firefox add-on not found.");
                    _diagBrowsersReal = false;
                    _diagBrowsers = new[]
                    {
                        MakeDiagBrowser("chrome"),
                        MakeDiagBrowser("edge"),
                        MakeDiagBrowser("brave"),
                        MakeDiagBrowser("firefox"),
                        MakeDiagBrowser("opera"),
                        MakeDiagBrowser("vivaldi"),
                        MakeDiagBrowser("waterfox"),
                        MakeDiagBrowser("zen"),
                        MakeDiagBrowser("floorp")
                    };
                    return;
                default:
                    // "real", absent arg, or unknown values use live browser detection and verification.
                    _diagBrowsersReal = true;
                    _diagBrowsers = null;
                    return;
            }

            _diagBrowsersReal = false;
            _diagBrowsers = new[]
            {
                new ConnectorSetup.ConnectorBrowser(
                    "chrome", "Google Chrome", ResolveFakeExePath("chrome"), "chrome://extensions/", true,
                    InstallerOps.ChromeNmKey, @"Google\Chrome\User Data",
                    ConnectorSetup.BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),
                new ConnectorSetup.ConnectorBrowser(
                    "edge", "Microsoft Edge", ResolveFakeExePath("edge"), "edge://extensions/", true,
                    InstallerOps.EdgeNmKey, @"Microsoft\Edge\User Data",
                    ConnectorSetup.BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.StoreInstall),
                new ConnectorSetup.ConnectorBrowser(
                    "firefox", "Mozilla Firefox", ResolveFakeExePath("firefox"), "about:debugging#/runtime/this-firefox", false,
                    InstallerOps.FirefoxNmKey, null,
                    ConnectorSetup.BrowserFamily.Firefox, InstallerOps.ConnectorStrategy.TemporaryAddon, @"Mozilla\Firefox")
            };
        }

        private void BuildConnectorListRows(bool fromFinished)
            => BuildBrowserRows(
                ConnectorListRows,
                ConnectorListNoneText,
                fromFinished: fromFinished,
                targetCard: ConnectorListCard,
                targetScroll: ConnectorListScroll,
                targetFade: ConnectorListFade,
                targetMoreBelowText: ConnectorListMoreBelowText);

        private void BuildCurrentBrowserList()
        {
            if (!_connectorIsGuideMode && ConnectorPanel.Visibility == Visibility.Visible)
            {
                BuildConnectorListRows(_connectorReturnPage == SetupPageKind.Success);
            }
            else
            {
                BuildBrowserRows();
            }
        }

        private void BuildBrowserRows(
            StackPanel? targetStack = null,
            TextBlock? emptyLabel = null,
            bool fromFinished = true,
            Border? targetCard = null,
            ScrollViewer? targetScroll = null,
            Border? targetFade = null,
            TextBlock? targetMoreBelowText = null,
            TextBlock? targetCountText = null)
        {
            var stack = targetStack ?? BrowserRowsStack;
            var empty = emptyLabel ?? BrowserNoneText;
            var isFinishedList = targetStack is null;
            var card = targetCard ?? (isFinishedList ? BrowserCard : null);
            var scroll = targetScroll ?? (isFinishedList ? BrowserListScroll : null);
            var fade = targetFade ?? (isFinishedList ? BrowserListFade : null);
            var moreBelowText = targetMoreBelowText ?? (isFinishedList ? BrowserMoreBelowText : null);
            var countText = targetCountText ?? (isFinishedList ? BrowserConnectedCountText : null);
            var rowOrder = isFinishedList ? _finishedRowOrder : _connectorRowOrder;
            var rowEntries = isFinishedList ? _finishedRowEntries : _connectorRowEntries;

            stack.Children.Clear();
            rowEntries.Clear();

            var useFake = _diagMode && !_diagBrowsersReal;
            var browsers = useFake
                ? (_diagBrowsers ?? Array.Empty<ConnectorSetup.ConnectorBrowser>())
                : ConnectorSetup.DetectBrowsers();

            if (browsers.Count == 0)
            {
                rowOrder.Clear();
                if (isFinishedList)
                {
                    _finishedListTotalCount = 0;
                    _finishedFocusedRowIndex = -1;
                    _prevFinishedDisplayStates.Clear();
                }
                else
                {
                    _connectorListTotalCount = 0;
                    _connectorFocusedRowIndex = -1;
                }

                stack.Visibility = Visibility.Collapsed;
                if (card is not null)
                {
                    card.Visibility = Visibility.Collapsed;
                }
                if (fade is not null)
                {
                    fade.Visibility = Visibility.Collapsed;
                }
                if (moreBelowText is not null)
                {
                    moreBelowText.Visibility = Visibility.Collapsed;
                }
                if (countText is not null)
                {
                    countText.Text = string.Empty;
                    countText.Visibility = Visibility.Collapsed;
                }
                empty.Visibility = Visibility.Visible;

                if (isFinishedList && _currentPage == SetupPageKind.Success)
                {
                    RefreshRailSteps(SetupPageKind.Success, browserStates: Array.Empty<InstallerOps.BrowserRowState>());
                }
                return;
            }

            if (card is not null)
            {
                card.Visibility = Visibility.Visible;
            }
            stack.Visibility = Visibility.Visible;
            empty.Visibility = Visibility.Collapsed;

            var defaultBrowserId = ConnectorSetup.GetDefaultBrowserId();
            var resolved = new List<(
                ConnectorSetup.ConnectorBrowser Browser,
                InstallerOps.BrowserRowState State,
                InstallerOps.ConnectorStrategy Strategy,
                IReadOnlyList<string> ProfileNames)>(browsers.Count);
            var resolvedById = new Dictionary<string, (
                ConnectorSetup.ConnectorBrowser Browser,
                InstallerOps.BrowserRowState State,
                InstallerOps.ConnectorStrategy Strategy,
                IReadOnlyList<string> ProfileNames)>(StringComparer.OrdinalIgnoreCase);

            var connectedCount = 0;
            for (var i = 0; i < browsers.Count; i++)
            {
                var browser = browsers[i];
                var strategy = InstallerOps.BrowserStrategyFor(browser.Id);
                InstallerOps.BrowserRowState state;
                IReadOnlyList<string> profileNames;
                if (useFake)
                {
                    state = _diagBrowserStates.TryGetValue(browser.Id, out var seeded)
                        ? seeded
                        : InstallerOps.BrowserRowState.NotConnected;
                    profileNames = Array.Empty<string>();
                }
                else
                {
                    var probe = ProbeBrowserState(browser);
                    var regFailed = _failedBrowserRegistrations.Contains(browser.Id);
                    // Store builds self-update via the browser store, so the bundled payload manifest version is incomparable.
                    string? payloadVersion = strategy == InstallerOps.ConnectorStrategy.StoreInstall
                        ? null
                        : probe.PayloadVersion;
                    state = InstallerOps.RowStateFor(
                        probe.NmVerified,
                        probe.ExtensionPresent,
                        probe.HandshakeRecent,
                        probe.LoadedVersion,
                        payloadVersion,
                        regFailed);
                    profileNames = probe.ProfileNames;
                }

                if (state == InstallerOps.BrowserRowState.Connected)
                {
                    connectedCount++;
                }

                var entry = (browser, state, strategy, profileNames);
                resolved.Add(entry);
                resolvedById[browser.Id] = entry;
            }

            if (countText is not null)
            {
                countText.Text = FormatConnectedCount(connectedCount, resolved.Count);
                countText.Visibility = Visibility.Visible;
            }

            var sorted = SortBrowsersForDisplay(
                browsers,
                id => resolvedById.TryGetValue(id, out var found) ? found.State : InstallerOps.BrowserRowState.NotConnected,
                defaultBrowserId);
            var frozenIds = OrderWithFreeze(rowOrder, sorted.Select(static b => b.Id).ToArray());
            rowOrder.Clear();
            rowOrder.AddRange(frozenIds);

            string? transitionAnnouncement = null;
            for (var i = 0; i < frozenIds.Count; i++)
            {
                if (!resolvedById.TryGetValue(frozenIds[i], out var item))
                {
                    continue;
                }

                var isConnecting = !string.IsNullOrWhiteSpace(_connectingBrowserId)
                    && string.Equals(item.Browser.Id, _connectingBrowserId, StringComparison.OrdinalIgnoreCase);
                var displayState = DisplayRowState(item.State, isConnecting);

                if (isFinishedList)
                {
                    if (_prevFinishedDisplayStates.TryGetValue(item.Browser.Id, out var prevState)
                        && prevState != displayState)
                    {
                        var candidate = displayState switch
                        {
                            BrowserRowDisplayState.Connected => $"{item.Browser.Name} connected",
                            BrowserRowDisplayState.NotConnected => $"{item.Browser.Name} not connected",
                            BrowserRowDisplayState.UpdateReady => $"{item.Browser.Name} update ready",
                            BrowserRowDisplayState.Failed => $"{item.Browser.Name} failed",
                            _ => null
                        };
                        if (!string.IsNullOrWhiteSpace(candidate))
                        {
                            transitionAnnouncement = candidate;
                        }
                    }
                    _prevFinishedDisplayStates[item.Browser.Id] = displayState;
                }

                var isDefault = !string.IsNullOrWhiteSpace(defaultBrowserId)
                    && string.Equals(item.Browser.Id, defaultBrowserId, StringComparison.OrdinalIgnoreCase);

                var rowEntry = CreateBrowserRow(
                    item.Browser,
                    item.State,
                    item.Strategy,
                    item.ProfileNames,
                    fromFinished,
                    isConnecting,
                    isDefault);
                rowEntries.Add(rowEntry);
                stack.Children.Add(rowEntry.RowGrid);

                if (i < frozenIds.Count - 1)
                {
                    stack.Children.Add(new Border
                    {
                        Height = BrowserRowDividerHeight,
                        Background = ResolveBrush("SetupRailBorderBrush", MutedBrush),
                        IsHitTestVisible = false
                    });
                }
            }

            if (isFinishedList)
            {
                _finishedListTotalCount = rowEntries.Count;
                if (_finishedFocusedRowIndex >= rowEntries.Count)
                {
                    _finishedFocusedRowIndex = rowEntries.Count - 1;
                }
                if (transitionAnnouncement is not null)
                {
                    SetBrowserAnnouncement(transitionAnnouncement);
                }
                if (_currentPage == SetupPageKind.Success)
                {
                    RefreshRailSteps(
                        SetupPageKind.Success,
                        browserStates: resolved.Select(static r => r.State).ToArray());
                }
            }
            else
            {
                _connectorListTotalCount = rowEntries.Count;
                if (_connectorFocusedRowIndex >= rowEntries.Count)
                {
                    _connectorFocusedRowIndex = rowEntries.Count - 1;
                }
            }

            if (scroll is not null)
            {
                UpdateBrowserListFocusVisual(scroll, rowEntries, isFinishedList ? _finishedFocusedRowIndex : _connectorFocusedRowIndex);
                UpdateListScrollHint(scroll, fade, moreBelowText, rowEntries.Count);
            }
        }

        private void SetBrowserAnnouncement(string message)
        {
            if (BrowserStatusAnnouncer is null || string.IsNullOrWhiteSpace(message))
            {
                return;
            }
            BrowserStatusAnnouncer.Text = message;
            if (UIElementAutomationPeer.FromElement(BrowserStatusAnnouncer) is AutomationPeer peer)
            {
                peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            }
        }

        private void OnBrowserListScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (ReferenceEquals(sender, BrowserListScroll))
            {
                UpdateListScrollHint(BrowserListScroll, BrowserListFade, BrowserMoreBelowText, _finishedListTotalCount);
            }
            else if (ReferenceEquals(sender, ConnectorListScroll))
            {
                UpdateListScrollHint(ConnectorListScroll, ConnectorListFade, ConnectorListMoreBelowText, _connectorListTotalCount);
            }
        }

        private static void UpdateListScrollHint(
            ScrollViewer scroll,
            Border? fade,
            TextBlock? moreBelowText,
            int totalCount)
        {
            var remaining = ComputeMoreBelowCount(
                totalCount,
                scroll.VerticalOffset,
                scroll.ViewportHeight,
                scroll.ExtentHeight);
            var show = remaining > 0;
            if (fade is not null)
            {
                fade.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            }
            if (moreBelowText is not null)
            {
                moreBelowText.Text = show ? $"{remaining} more below" : string.Empty;
                moreBelowText.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private void OnBrowserListGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            var isFinished = ReferenceEquals(sender, BrowserListScroll);
            var entries = isFinished ? _finishedRowEntries : _connectorRowEntries;
            ref var index = ref (isFinished ? ref _finishedFocusedRowIndex : ref _connectorFocusedRowIndex);
            if (entries.Count > 0 && index < 0)
            {
                index = 0;
            }
            if (sender is ScrollViewer scroll)
            {
                UpdateBrowserListFocusVisual(scroll, entries, index);
            }
        }

        private void OnBrowserListLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (sender is not ScrollViewer scroll)
            {
                return;
            }
            var entries = ReferenceEquals(scroll, BrowserListScroll) ? _finishedRowEntries : _connectorRowEntries;
            UpdateBrowserListFocusVisual(scroll, entries, -1);
        }

        private void OnBrowserListPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (sender is not ScrollViewer scroll)
            {
                return;
            }

            var isFinished = ReferenceEquals(scroll, BrowserListScroll);
            var entries = isFinished ? _finishedRowEntries : _connectorRowEntries;
            if (entries.Count == 0)
            {
                return;
            }

            ref var index = ref (isFinished ? ref _finishedFocusedRowIndex : ref _connectorFocusedRowIndex);
            if (e.Key is Key.Down or Key.Up)
            {
                index = NextFocusedRowIndex(index, e.Key, entries.Count);
                UpdateBrowserListFocusVisual(scroll, entries, index);
                ScrollFocusedRowIntoView(scroll, index);
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Enter && index >= 0 && index < entries.Count)
            {
                e.Handled = true;
                InvokeRowPrimaryAction(entries[index], isFinished);
            }
        }

        private void UpdateBrowserListFocusVisual(
            ScrollViewer scroll,
            IReadOnlyList<BrowserRowEntry> entries,
            int focusedIndex)
        {
            var showFocus = scroll.IsKeyboardFocusWithin && focusedIndex >= 0;
            var focusBrush = ResolveBrush("SetupSecondaryHoverBrush", MutedBrush);
            for (var i = 0; i < entries.Count; i++)
            {
                entries[i].RowGrid.Background = showFocus && i == focusedIndex
                    ? focusBrush
                    : Brushes.Transparent;
            }
        }

        private static void ScrollFocusedRowIntoView(ScrollViewer scroll, int index)
        {
            if (index < 0 || scroll.ViewportHeight <= 0 || scroll.ScrollableHeight <= 0)
            {
                return;
            }
            var step = BrowserRowHeight + BrowserRowDividerHeight;
            var rowTop = index * step;
            var rowBottom = rowTop + BrowserRowHeight;
            if (rowTop < scroll.VerticalOffset)
            {
                scroll.ScrollToVerticalOffset(rowTop);
            }
            else if (rowBottom > scroll.VerticalOffset + scroll.ViewportHeight)
            {
                scroll.ScrollToVerticalOffset(Math.Max(0d, rowBottom - scroll.ViewportHeight));
            }
        }

        private void InvokeRowPrimaryAction(BrowserRowEntry entry, bool fromFinished)
        {
            if (entry.IsConnecting)
            {
                CancelBrowserConnect();
                return;
            }

            switch (entry.State)
            {
                case InstallerOps.BrowserRowState.Connected:
                    if (entry.OverflowButton is not null)
                    {
                        OpenOverflowMenu(entry.OverflowButton);
                    }
                    break;
                case InstallerOps.BrowserRowState.UpdateReady:
                    if (entry.RestartButton is not null)
                    {
                        ShowRestartPopover(entry.Browser, entry.RestartButton);
                    }
                    break;
                default:
                    OnBrowserActionClick(entry.Browser, entry.State, fromFinished);
                    break;
            }
        }

        private static void OpenOverflowMenu(Button overflowButton)
        {
            if (overflowButton.ContextMenu is not { } menu)
            {
                return;
            }
            menu.PlacementTarget = overflowButton;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        private BrowserRowEntry CreateBrowserRow(
            ConnectorSetup.ConnectorBrowser browser,
            InstallerOps.BrowserRowState state,
            InstallerOps.ConnectorStrategy strategy,
            IReadOnlyList<string> profileNames,
            bool fromFinished,
            bool isConnecting,
            bool isDefault)
        {
            var displayState = DisplayRowState(state, isConnecting);

            var rowRoot = new Grid
            {
                MinHeight = BrowserRowHeight,
                Height = BrowserRowHeight,
                Background = Brushes.Transparent
            };

            var row = new Grid
            {
                Margin = new Thickness(12, 0, 12, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });

            var iconSource = ConnectorSetup.BrowserIcon(browser.ExePath);
            FrameworkElement iconElement;
            if (iconSource is not null)
            {
                var iconImage = new Image
                {
                    Width = 20,
                    Height = 20,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Source = iconSource
                };
                RenderOptions.SetBitmapScalingMode(iconImage, BitmapScalingMode.HighQuality);
                iconElement = iconImage;
            }
            else
            {
                var tileLetter = "?";
                if (!string.IsNullOrWhiteSpace(browser.Name))
                {
                    foreach (var ch in browser.Name)
                    {
                        if (char.IsLetterOrDigit(ch))
                        {
                            tileLetter = char.ToUpperInvariant(ch).ToString();
                            break;
                        }
                    }
                }

                iconElement = new Border
                {
                    Width = 20,
                    Height = 20,
                    CornerRadius = new CornerRadius(5),
                    Background = ResolveBrush("SetupCardBrush", MutedBrush),
                    BorderBrush = ResolveBrush("SetupSecondaryBorderBrush", MutedBrush),
                    BorderThickness = new Thickness(1),
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Child = new TextBlock
                    {
                        Text = tileLetter,
                        FontSize = 10,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = ResolveBrush("SetupTextSecondaryBrush", MutedBrush),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                };
            }
            AutomationProperties.SetName(iconElement, $"{browser.Name} icon");
            Grid.SetColumn(iconElement, 0);
            row.Children.Add(iconElement);

            var nameText = new TextBlock
            {
                Text = browser.Name,
                FontSize = 13,
                Foreground = ResolveBrush("SetupTextPrimaryBrush", WhiteBrush),
                TextTrimming = TextTrimming.CharacterEllipsis,
                ToolTip = browser.Name,
                VerticalAlignment = VerticalAlignment.Center
            };
            if (isDefault)
            {
                var nameHost = new DockPanel
                {
                    HorizontalAlignment = HorizontalAlignment.Left,
                    LastChildFill = true,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var defaultChip = new Border
                {
                    CornerRadius = new CornerRadius(9),
                    Padding = new Thickness(6, 0, 6, 0),
                    BorderBrush = ResolveBrush("SetupSecondaryBorderBrush", MutedBrush),
                    BorderThickness = new Thickness(1),
                    Margin = new Thickness(6, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = "Default",
                        FontSize = 10.5,
                        Foreground = ResolveBrush("SetupTextMutedBrush", MutedBrush),
                        VerticalAlignment = VerticalAlignment.Center
                    }
                };
                DockPanel.SetDock(defaultChip, Dock.Right);
                nameHost.Children.Add(defaultChip);
                nameHost.Children.Add(nameText);
                Grid.SetColumn(nameHost, 2);
                row.Children.Add(nameHost);
            }
            else
            {
                Grid.SetColumn(nameText, 2);
                row.Children.Add(nameText);
            }

            var statusPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                MaxWidth = 120
            };

            string srStatusText;
            if (displayState == BrowserRowDisplayState.Connecting)
            {
                var spinnerRotate = new RotateTransform(0);
                var spinner = new System.Windows.Shapes.Ellipse
                {
                    Width = 12,
                    Height = 12,
                    Stroke = ResolveBrush("SetupAccentTealBrush", TealBrush),
                    StrokeThickness = 2,
                    StrokeDashArray = new DoubleCollection { 4, 3 },
                    RenderTransformOrigin = new Point(0.5, 0.5),
                    RenderTransform = spinnerRotate,
                    Margin = new Thickness(0, 0, 5, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                if (!IsReducedMotionEnabled())
                {
                    var anim = new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(800))
                    {
                        RepeatBehavior = RepeatBehavior.Forever
                    };
                    spinnerRotate.BeginAnimation(RotateTransform.AngleProperty, anim);
                }
                statusPanel.Children.Add(spinner);

                var waitText = $"Waiting for {browser.Name}...";
                srStatusText = waitText;
                statusPanel.Children.Add(new TextBlock
                {
                    Text = "Waiting",
                    FontSize = 12,
                    Foreground = ResolveBrush("SetupTextPrimaryBrush", WhiteBrush),
                    ToolTip = waitText,
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            else if (displayState == BrowserRowDisplayState.Connected)
            {
                var successBrush = ResolveBrush("SetupSuccessTextBrush", GreenBrush);
                var secondaryBrush = ResolveBrush("SetupTextSecondaryBrush", MutedBrush);
                statusPanel.Children.Add(new TextBlock
                {
                    Text = "\u2713",
                    FontSize = 12,
                    Foreground = successBrush,
                    Margin = new Thickness(0, 0, 5, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });

                var labelBlock = new TextBlock
                {
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center
                };

                string? suffix = null;
                if (profileNames.Count == 1)
                {
                    suffix = " \u00B7 " + profileNames[0];
                }
                else if (profileNames.Count > 1)
                {
                    suffix = $" \u00B7 {profileNames.Count} profiles";
                }

                srStatusText = suffix is null ? "Connected" : "Connected" + suffix;

                var showSuffix = false;
                if (suffix is not null)
                {
                    try
                    {
                        var measure = CreateFormattedTextMeasurer(labelBlock, this);
                        // Reserve 120px status column minus check glyph width, 5px right margin, and 2px safety.
                        var glyphReserve = measure("\u2713") + 5.0;
                        var availWidth = 120.0 - glyphReserve - 2.0;
                        showSuffix = FitStatusText(srStatusText, "Connected", availWidth, measure).Length > "Connected".Length;
                    }
                    catch
                    {
                        showSuffix = false;
                    }
                }

                labelBlock.Inlines.Add(new System.Windows.Documents.Run("Connected")
                {
                    Foreground = successBrush
                });
                if (showSuffix && suffix is not null)
                {
                    labelBlock.Inlines.Add(new System.Windows.Documents.Run(suffix)
                    {
                        Foreground = secondaryBrush
                    });
                }
                labelBlock.ToolTip = srStatusText;
                statusPanel.Children.Add(labelBlock);
            }
            else
            {
                var (glyphBrush, stateLabel, labelBrush) = displayState switch
                {
                    BrowserRowDisplayState.UpdateReady => (
                        ResolveBrush("SetupAmberBrush", AmberBrush),
                        "Update ready",
                        ResolveBrush("SetupAmberBrush", AmberBrush)),
                    BrowserRowDisplayState.Failed => (
                        ResolveBrush("SetupErrorTextBrush", RedBrush),
                        "Failed",
                        ResolveBrush("SetupErrorTextBrush", RedBrush)),
                    _ => (
                        ResolveBrush("SetupTextSecondaryBrush", MutedBrush),
                        "Not connected",
                        ResolveBrush("SetupTextSecondaryBrush", MutedBrush))
                };
                srStatusText = stateLabel;
                statusPanel.Children.Add(new TextBlock
                {
                    Text = "\u25CF",
                    FontSize = 10,
                    Foreground = glyphBrush,
                    Margin = new Thickness(0, 0, 5, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
                statusPanel.Children.Add(new TextBlock
                {
                    Text = stateLabel,
                    FontSize = 12,
                    Foreground = labelBrush,
                    ToolTip = stateLabel,
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            Grid.SetColumn(statusPanel, 3);
            row.Children.Add(statusPanel);

            Button? actionButton = null;
            Button? overflowButton = null;
            Button? restartButton = null;
            Button? detailsButton = null;
            string? srActionLabel = null;

            var secondaryStyle = TryFindResource("SecondaryActionButtonStyle") as Style;
            var ghostStyle = TryFindResource("GhostActionButtonStyle") as Style;
            var iconBtnStyle = TryFindResource("ConnectorIconButtonStyle") as Style;
            var menuStyle = TryFindResource("SetupContextMenuStyle") as Style;
            var menuItemStyle = TryFindResource("SetupMenuItemStyle") as Style;

            if (displayState == BrowserRowDisplayState.Connecting)
            {
                srActionLabel = "Cancel";
                var cancelBtn = new Button
                {
                    Content = "Cancel",
                    Height = 28,
                    MinHeight = 28,
                    MinWidth = 0,
                    Padding = new Thickness(10, 0, 10, 0),
                    FontSize = 12,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center
                };
                if (secondaryStyle is not null)
                {
                    cancelBtn.Style = secondaryStyle;
                }
                AutomationProperties.SetAutomationId(cancelBtn, $"SetupBrowser-{browser.Id}-action");
                AutomationProperties.SetName(cancelBtn, $"Cancel {browser.Name}");
                cancelBtn.Click += (_, _) => CancelBrowserConnect();
                Grid.SetColumn(cancelBtn, 5);
                row.Children.Add(cancelBtn);
                actionButton = cancelBtn;
            }
            else if (displayState == BrowserRowDisplayState.Connected)
            {
                srActionLabel = "More options";
                var overflowBtn = new Button
                {
                    Content = "\u22EF",
                    Width = 28,
                    Height = 28,
                    MinHeight = 28,
                    MinWidth = 0,
                    Padding = new Thickness(0),
                    FontSize = 14,
                    ToolTip = "More options",
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center
                };
                if (iconBtnStyle is not null)
                {
                    overflowBtn.Style = iconBtnStyle;
                }
                else if (ghostStyle is not null)
                {
                    overflowBtn.Style = ghostStyle;
                }
                AutomationProperties.SetAutomationId(overflowBtn, $"SetupBrowserOverflow-{browser.Id}");
                AutomationProperties.SetName(overflowBtn, $"More options for {browser.Name}");

                var menu = new ContextMenu();
                if (menuStyle is not null)
                {
                    menu.Style = menuStyle;
                }

                MenuItem MakeMenuItem(string header, RoutedEventHandler handler)
                {
                    var mi = new MenuItem { Header = header };
                    if (menuItemStyle is not null)
                    {
                        mi.Style = menuItemStyle;
                    }
                    mi.Click += handler;
                    return mi;
                }

                menu.Items.Add(MakeMenuItem("Reconnect", (_, _) => ReconnectBrowser(browser, fromFinished)));
                menu.Items.Add(MakeMenuItem("Open extensions page", (_, _) => OpenBrowserExtensionsPage(browser)));
                menu.Items.Add(MakeMenuItem("Remove connector", (_, _) => RemoveBrowserConnector(browser)));
                overflowBtn.ContextMenu = menu;
                overflowBtn.Click += (_, _) => OpenOverflowMenu(overflowBtn);

                Grid.SetColumn(overflowBtn, 5);
                row.Children.Add(overflowBtn);
                overflowButton = overflowBtn;
            }
            else if (displayState == BrowserRowDisplayState.UpdateReady)
            {
                srActionLabel = "Restart";
                var btn = new Button
                {
                    Content = "Restart...",
                    Height = 28,
                    MinHeight = 28,
                    MinWidth = 0,
                    Padding = new Thickness(10, 0, 10, 0),
                    FontSize = 12,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center
                };
                if (secondaryStyle is not null)
                {
                    btn.Style = secondaryStyle;
                }
                AutomationProperties.SetAutomationId(btn, $"SetupBrowser-{browser.Id}-action");
                AutomationProperties.SetName(btn, $"Restart {browser.Name}");
                btn.Click += (_, _) => ShowRestartPopover(browser, btn);
                Grid.SetColumn(btn, 5);
                row.Children.Add(btn);
                restartButton = btn;
                actionButton = btn;
            }
            else if (displayState == BrowserRowDisplayState.Failed)
            {
                srActionLabel = "Retry";
                var failedActions = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center
                };

                var detailsBtn = new Button
                {
                    Content = "Details",
                    Height = 28,
                    MinHeight = 28,
                    MinWidth = 0,
                    Padding = new Thickness(4, 0, 4, 0),
                    Margin = new Thickness(0, 0, 2, 0),
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center
                };
                if (ghostStyle is not null)
                {
                    detailsBtn.Style = ghostStyle;
                }
                AutomationProperties.SetAutomationId(detailsBtn, $"SetupBrowserDetails-{browser.Id}");
                AutomationProperties.SetName(detailsBtn, $"Details for {browser.Name}");
                detailsBtn.Click += (_, _) => ShowFailurePopover(browser, detailsBtn);
                failedActions.Children.Add(detailsBtn);
                detailsButton = detailsBtn;

                var retryBtn = new Button
                {
                    Content = "Retry",
                    Height = 28,
                    MinHeight = 28,
                    MinWidth = 0,
                    Padding = new Thickness(8, 0, 8, 0),
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center
                };
                if (secondaryStyle is not null)
                {
                    retryBtn.Style = secondaryStyle;
                }
                AutomationProperties.SetAutomationId(retryBtn, $"SetupBrowser-{browser.Id}-action");
                AutomationProperties.SetName(retryBtn, $"Retry {browser.Name}");
                retryBtn.Click += (_, _) => OnBrowserActionClick(browser, state, fromFinished);
                failedActions.Children.Add(retryBtn);
                actionButton = retryBtn;

                Grid.SetColumn(failedActions, 5);
                row.Children.Add(failedActions);
            }
            else
            {
                var action = RowActionFor(state, strategy);
                if (action != BrowserRowAction.None)
                {
                    srActionLabel = "Connect";
                    var btn = new Button
                    {
                        Content = "Connect",
                        Height = 28,
                        MinHeight = 28,
                        MinWidth = 0,
                        Padding = new Thickness(10, 0, 10, 0),
                        FontSize = 12,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    if (secondaryStyle is not null)
                    {
                        btn.Style = secondaryStyle;
                    }
                    AutomationProperties.SetAutomationId(btn, $"SetupBrowser-{browser.Id}-action");
                    AutomationProperties.SetName(btn, $"Connect {browser.Name}");
                    btn.Click += (_, _) => OnBrowserActionClick(browser, state, fromFinished);
                    Grid.SetColumn(btn, 5);
                    row.Children.Add(btn);
                    actionButton = btn;
                }
            }

            rowRoot.Children.Add(row);
            AutomationProperties.SetName(
                rowRoot,
                FormatBrowserRowAutomationName(browser.Name, isDefault, srStatusText, srActionLabel));

            return new BrowserRowEntry(
                rowRoot,
                browser,
                state,
                isConnecting,
                actionButton,
                overflowButton,
                restartButton,
                detailsButton);
        }

        private void ShowFailurePopover(ConnectorSetup.ConnectorBrowser browser, Button anchor)
        {
            BrowserRestartPopup.IsOpen = false;
            _browserFailureAnchor = anchor;
            var raw = _browserFailureRawErrors.TryGetValue(browser.Id, out var rawErr)
                ? rawErr
                : (_browserFailureReasons.TryGetValue(browser.Id, out var reasonOnly) ? reasonOnly : null);
            var (reason, fix) = DescribeBrowserFailure(raw, browser.Id);
            _browserFailureClipboardText = FormatFailureClipboardText(browser.Name, reason, fix);

            BrowserFailurePopupTitle.Text = $"Failed to connect {browser.Name}";
            BrowserFailurePopupReason.Text = reason;
            BrowserFailurePopupFix.Text = $"Try: {fix}";
            BrowserFailureCopyButton.Content = "Copy details";
            BrowserFailurePopup.PlacementTarget = anchor;
            BrowserFailurePopup.HorizontalOffset = 0d;
            BrowserFailurePopup.IsOpen = true;
        }

        private async void OnBrowserFailureCopyClick(object sender, RoutedEventArgs e)
            => await CopyTextWithTransientFeedbackAsync(
                BrowserFailureCopyButton,
                _browserFailureClipboardText,
                "Copy details");

        private void ShowRestartPopover(ConnectorSetup.ConnectorBrowser browser, Button anchor)
        {
            BrowserFailurePopup.IsOpen = false;
            _pendingRestartBrowser = browser;
            BrowserRestartPopupText.Text =
                $"Restart {browser.Name} to apply the update? Close other work first. Open tabs reopen if the browser is set to restore them.";
            BrowserRestartPopup.PlacementTarget = anchor;
            BrowserRestartPopup.HorizontalOffset = 0d;
            BrowserRestartPopup.IsOpen = true;
        }

        private void OnBrowserPopupOpened(object? sender, EventArgs e)
        {
            if (sender is not Popup popup)
            {
                return;
            }
            ApplyBrowserPopupHorizontalOffset(popup, allowDefer: true);
        }

        private void ApplyBrowserPopupHorizontalOffset(Popup popup, bool allowDefer)
        {
            if (popup.PlacementTarget is not FrameworkElement anchor
                || !anchor.IsLoaded
                || popup.Child is not FrameworkElement child)
            {
                return;
            }

            if (child.ActualWidth <= 0d)
            {
                child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            }

            var popupWidth = child.ActualWidth;
            if (popupWidth <= 0d)
            {
                if (allowDefer && !_browserPopupOffsetPending)
                {
                    _browserPopupOffsetPending = true;
                    Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
                    {
                        _browserPopupOffsetPending = false;
                        if (popup.IsOpen)
                        {
                            ApplyBrowserPopupHorizontalOffset(popup, allowDefer: false);
                        }
                    });
                }
                return;
            }

            Point anchorTopLeftPx;
            try
            {
                anchorTopLeftPx = anchor.PointToScreen(new Point(0d, 0d));
            }
            catch (InvalidOperationException)
            {
                return;
            }

            var source = PresentationSource.FromVisual(anchor);
            var fromDevice = source?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
            var anchorLeftDip = fromDevice.Transform(anchorTopLeftPx).X;

            var workArea = SystemParameters.WorkArea;
            var adjusted = ComputePopupHorizontalOffset(
                anchorLeftDip,
                popupWidth,
                workArea.Right,
                popup.HorizontalOffset,
                workArea.Left);
            if (Math.Abs(adjusted - popup.HorizontalOffset) > 0.1d)
            {
                popup.HorizontalOffset = adjusted;
            }
        }

        internal static double ComputePopupHorizontalOffset(
            double anchorRightScreenX,
            double popupWidth,
            double screenRightX,
            double currentOffset,
            double screenLeftX = 0d)
        {
            const double edgeMargin = 8d;
            if (popupWidth <= 0d || double.IsNaN(popupWidth) || double.IsInfinity(popupWidth))
            {
                return currentOffset;
            }

            var minLeft = screenLeftX + edgeMargin;
            var maxRight = screenRightX - edgeMargin;
            var popupLeft = anchorRightScreenX + currentOffset;
            var popupRight = popupLeft + popupWidth;

            var adjustedOffset = currentOffset;
            if (popupRight > maxRight)
            {
                adjustedOffset -= popupRight - maxRight;
            }

            if (anchorRightScreenX + adjustedOffset < minLeft)
            {
                adjustedOffset = minLeft - anchorRightScreenX;
            }

            return adjustedOffset;
        }

        private void OnBrowserRestartCancelClick(object sender, RoutedEventArgs e)
        {
            BrowserRestartPopup.IsOpen = false;
            _pendingRestartBrowser = null;
        }

        private void OnBrowserRestartConfirmClick(object sender, RoutedEventArgs e)
        {
            var browser = _pendingRestartBrowser;
            BrowserRestartPopup.IsOpen = false;
            _pendingRestartBrowser = null;
            if (browser is null)
            {
                return;
            }

            var useFake = _diagMode && !_diagBrowsersReal;
            if (useFake)
            {
                AppendDiagLog($"[diag] restart confirmed {browser.Id} -> Connected");
                _diagBrowserStates[browser.Id] = InstallerOps.BrowserRowState.Connected;
                BuildCurrentBrowserList();
                return;
            }

            RestartBrowser(browser);
        }

        private void CloseBrowserPopovers()
        {
            if (BrowserFailurePopup is not null)
            {
                BrowserFailurePopup.IsOpen = false;
            }
            if (BrowserRestartPopup is not null)
            {
                BrowserRestartPopup.IsOpen = false;
            }
            _pendingRestartBrowser = null;
            _browserFailureAnchor = null;
        }

        private void ReconnectBrowser(ConnectorSetup.ConnectorBrowser browser, bool fromFinished)
        {
            var useFake = _diagMode && !_diagBrowsersReal;
            if (useFake)
            {
                AppendDiagLog($"[diag] reconnect {browser.Id}");
                return;
            }

            TryEnsureNativeMessagingRegistration(browser);
            ShowConnectorPage(browser, fromFinished);
        }

        private void OpenBrowserExtensionsPage(ConnectorSetup.ConnectorBrowser browser)
        {
            var useFake = _diagMode && !_diagBrowsersReal;
            if (useFake)
            {
                AppendDiagLog($"[diag] open extensions {browser.ExtensionsUrl}");
                return;
            }

            ConnectorSetup.LaunchBrowser(browser, browser.ExtensionsUrl);
        }

        private void RemoveBrowserConnector(ConnectorSetup.ConnectorBrowser browser)
        {
            var useFake = _diagMode && !_diagBrowsersReal;
            if (useFake)
            {
                AppendDiagLog($"[diag] remove connector {browser.Id} -> NotConnected");
                _diagBrowserStates[browser.Id] = InstallerOps.BrowserRowState.NotConnected;
                _failedBrowserRegistrations.Remove(browser.Id);
                _browserFailureRawErrors.Remove(browser.Id);
                _browserFailureReasons.Remove(browser.Id);
                BuildCurrentBrowserList();
                return;
            }

            try
            {
                var registry = new WindowsNativeMessagingRegistry();
                var targets = GetNmTargetsForRemoval(browser, InstallerOps.VerifyNativeMessagingKey);
                if (targets.Count > 0)
                {
                    NativeMessagingRegistration.RemoveOwned(targets, registry);
                }

                RemoveOriginIdsFromSignalFile(
                    InstallerOps.ExtensionConnectionsPath,
                    GetExpectedOriginIds(browser));

                _failedBrowserRegistrations.Remove(browser.Id);
                _browserFailureRawErrors.Remove(browser.Id);
                _browserFailureReasons.Remove(browser.Id);
                BuildCurrentBrowserList();
            }
            catch (Exception ex)
            {
                _log.Add($"WARN remove browser connector failed ({browser.Id}): {ex.Message}");
            }
        }

        internal static IReadOnlyList<NativeMessagingTarget> GetNmTargetsForRemoval(
            ConnectorSetup.ConnectorBrowser browser,
            Func<string, string, bool> verifyKey)
        {
            if (browser is null || verifyKey is null)
            {
                return Array.Empty<NativeMessagingTarget>();
            }

            if (browser.Family == ConnectorSetup.BrowserFamily.Firefox)
            {
                var firefoxKey = !string.IsNullOrWhiteSpace(browser.NmKeyPath)
                    ? browser.NmKeyPath
                    : InstallerOps.FirefoxNmKey;
                return new[]
                {
                    new NativeMessagingTarget(browser.Id, browser.Name, firefoxKey, InstallerOps.FirefoxManifestPath, Installed: true, Enabled: false)
                };
            }

            var vendorKey = browser.NmKeyPath;
            if (string.Equals(vendorKey, InstallerOps.EdgeNmKey, StringComparison.OrdinalIgnoreCase)
                || string.Equals(browser.Id, "edge", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(vendorKey))
                {
                    return Array.Empty<NativeMessagingTarget>();
                }
                return new[]
                {
                    new NativeMessagingTarget(browser.Id, browser.Name, vendorKey, InstallerOps.ManifestPath, Installed: true, Enabled: false)
                };
            }

            if (string.Equals(vendorKey, InstallerOps.ChromeNmKey, StringComparison.OrdinalIgnoreCase))
            {
                return new[]
                {
                    new NativeMessagingTarget(browser.Id, browser.Name, InstallerOps.ChromeNmKey, InstallerOps.ManifestPath, Installed: true, Enabled: false)
                };
            }

            var targets = new List<NativeMessagingTarget>(2);
            var vendorVerified = !string.IsNullOrWhiteSpace(vendorKey) && verifyKey(vendorKey, InstallerOps.ManifestPath);
            if (!string.IsNullOrWhiteSpace(vendorKey))
            {
                targets.Add(new NativeMessagingTarget(browser.Id, browser.Name, vendorKey, InstallerOps.ManifestPath, Installed: true, Enabled: false));
            }
            if (!vendorVerified && verifyKey(InstallerOps.ChromeNmKey, InstallerOps.ManifestPath))
            {
                targets.Add(new NativeMessagingTarget(browser.Id, browser.Name, InstallerOps.ChromeNmKey, InstallerOps.ManifestPath, Installed: true, Enabled: false));
            }
            return targets;
        }

        internal static void RemoveOriginIdsFromSignalFile(string signalPath, IEnumerable<string> originIds)
        {
            if (string.IsNullOrWhiteSpace(signalPath) || !File.Exists(signalPath))
            {
                return;
            }

            var toRemove = new HashSet<string>(
                originIds?.Where(static id => !string.IsNullOrWhiteSpace(id)).Select(static id => id.Trim()) ?? Array.Empty<string>(),
                StringComparer.OrdinalIgnoreCase);
            if (toRemove.Count == 0)
            {
                return;
            }

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(signalPath));
                if (doc.RootElement.ValueKind != JsonValueKind.Array)
                {
                    return;
                }

                var kept = new List<JsonElement>();
                foreach (var item in doc.RootElement.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Object
                        && item.TryGetProperty("originId", out var idProp)
                        && idProp.ValueKind == JsonValueKind.String
                        && toRemove.Contains(idProp.GetString()?.Trim() ?? string.Empty))
                    {
                        continue;
                    }
                    kept.Add(item.Clone());
                }

                if (kept.Count == 0)
                {
                    File.Delete(signalPath);
                }
                else
                {
                    var json = JsonSerializer.Serialize(kept);
                    NativeMessagingHost.TryWriteManifestAtomic(signalPath, json);
                }
            }
            catch
            {
            }
        }

        private void ClearConnectingState()
        {
            _connectingBrowserId = null;
            _connectingBrowserName = null;
        }

        private void CancelBrowserConnect()
        {
            _connectorTimer.Stop();
            _connectorAutoBackTimer.Stop();
            ClearConnectingState();
            if (ConnectorPanel.Visibility == Visibility.Visible && _connectorIsGuideMode)
            {
                NavigateBackFromConnector();
                return;
            }
            BuildCurrentBrowserList();
        }

        private void OnBrowserActionClick(
            ConnectorSetup.ConnectorBrowser browser,
            InstallerOps.BrowserRowState state,
            bool fromFinished = true)
        {
            var useFake = _diagMode && !_diagBrowsersReal;
            if (useFake)
            {
                AppendDiagLog($"[diag] browser action {browser.Id} ({state}) -> Connected");
                if (state != InstallerOps.BrowserRowState.Connected)
                {
                    _diagBrowserStates[browser.Id] = InstallerOps.BrowserRowState.Connected;
                    _failedBrowserRegistrations.Remove(browser.Id);
                    _browserFailureRawErrors.Remove(browser.Id);
                    _browserFailureReasons.Remove(browser.Id);
                    BuildCurrentBrowserList();
                }
                return;
            }

            var strategy = InstallerOps.BrowserStrategyFor(browser.Id);
            var action = RowActionFor(state, strategy);
            if (action == BrowserRowAction.RestartBrowser)
            {
                RestartBrowser(browser);
                return;
            }

            TryEnsureNativeMessagingRegistration(browser);
            ShowConnectorPage(browser, fromFinished);
        }

        private void TryEnsureNativeMessagingRegistration(ConnectorSetup.ConnectorBrowser browser)
        {
            var id = (browser.Id ?? string.Empty).Trim().ToLowerInvariant();
            void RecordFailure(string rawError)
            {
                _failedBrowserRegistrations.Add(id);
                _browserFailureRawErrors[id] = rawError;
                _browserFailureReasons[id] = DescribeBrowserFailure(rawError, id).Reason;
            }

            void ClearFailure()
            {
                _failedBrowserRegistrations.Remove(id);
                _browserFailureRawErrors.Remove(id);
                _browserFailureReasons.Remove(id);
            }

            try
            {
                if (id is "chrome" or "edge")
                {
                    if (ProbeNmVerified(browser) || !File.Exists(InstallerOps.ManifestPath))
                    {
                        ClearFailure();
                        return;
                    }
                    var result = InstallerOps.RegisterBrowserHosts(
                        InstallerOps.ManifestPath,
                        new[] { id },
                        new WindowsNativeMessagingRegistry());
                    var nmVerified = ProbeNmVerified(browser);
                    if (!result.Success || !nmVerified)
                    {
                        var detail = result.Failed is { Count: > 0 }
                            ? string.Join("; ", result.Failed)
                            : (!string.IsNullOrWhiteSpace(result.Diagnostic)
                                ? result.Diagnostic
                                : "Windows registry registration failed.");
                        RecordFailure(detail);
                    }
                    else
                    {
                        ClearFailure();
                    }
                }
                else if (browser.Family == ConnectorSetup.BrowserFamily.Firefox)
                {
                    if (ProbeNmVerified(browser) || !File.Exists(InstallerOps.HostExe))
                    {
                        ClearFailure();
                        return;
                    }
                    InstallerOps.EnsureFirefoxHostManifest();
                    var ok = InstallerOps.RegisterFirefoxHost(InstallerOps.FirefoxManifestPath);
                    var nmVerified = ProbeNmVerified(browser);
                    if (!ok || !nmVerified)
                    {
                        RecordFailure("Windows registry registration failed.");
                    }
                    else
                    {
                        ClearFailure();
                    }
                }
            }
            catch (Exception ex)
            {
                _log.Add($"WARN browser connect registration failed ({browser.Id}): {ex.Message}");
                RecordFailure(ex.Message);
            }
        }

        internal static bool VerifyBrowserNmKey(
            ConnectorSetup.ConnectorBrowser browser,
            Func<string, string, bool> verifyKey)
        {
            if (browser is null || verifyKey is null)
            {
                return false;
            }

            if (browser.Family == ConnectorSetup.BrowserFamily.Firefox)
            {
                var firefoxKey = !string.IsNullOrWhiteSpace(browser.NmKeyPath)
                    ? browser.NmKeyPath
                    : InstallerOps.FirefoxNmKey;
                return verifyKey(firefoxKey, InstallerOps.FirefoxManifestPath);
            }

            var vendorKey = browser.NmKeyPath;
            if (string.Equals(vendorKey, InstallerOps.EdgeNmKey, StringComparison.OrdinalIgnoreCase)
                || string.Equals(browser.Id, "edge", StringComparison.OrdinalIgnoreCase))
            {
                return !string.IsNullOrWhiteSpace(vendorKey)
                    && verifyKey(vendorKey, InstallerOps.ManifestPath);
            }

            if (string.Equals(vendorKey, InstallerOps.ChromeNmKey, StringComparison.OrdinalIgnoreCase))
            {
                return verifyKey(InstallerOps.ChromeNmKey, InstallerOps.ManifestPath);
            }

            // Chromium forks check their catalog vendor key first, with ChromeNmKey as Chromium-compat fallback.
            return (!string.IsNullOrWhiteSpace(vendorKey) && verifyKey(vendorKey, InstallerOps.ManifestPath))
                || verifyKey(InstallerOps.ChromeNmKey, InstallerOps.ManifestPath);
        }

        private static bool ProbeNmVerified(ConnectorSetup.ConnectorBrowser browser)
        {
            return VerifyBrowserNmKey(browser, InstallerOps.VerifyNativeMessagingKey);
        }

        private sealed record BrowserProbeResult(
            bool NmVerified,
            bool ExtensionPresent,
            bool HandshakeRecent,
            string? LoadedVersion,
            string? PayloadVersion,
            IReadOnlyList<string> ProfileNames);

        private static BrowserProbeResult ProbeBrowserState(ConnectorSetup.ConnectorBrowser browser)
        {
            var nmVerified = ProbeNmVerified(browser);
            var profileNames = ConnectorSetup.ConnectedProfileNames(browser);
            var extensionPresent = profileNames.Count > 0;
            var expectedIds = GetExpectedOriginIds(browser);
            var handshake = GetLatestHandshake(expectedIds);
            var handshakeRecent = InstallerOps.IsHandshakeRecent(handshake, DateTime.UtcNow);
            var loadedVersion = ReadLoadedExtensionVersion(browser, expectedIds, handshake?.Version);
            var payloadVersion = InstallerOps.ReadPayloadConnectorVersion(browser.Id)
                ?? InstallerOps.ReadPayloadConnectorVersion(
                    browser.Family == ConnectorSetup.BrowserFamily.Firefox ? "firefox" : "chrome");
            return new BrowserProbeResult(nmVerified, extensionPresent, handshakeRecent, loadedVersion, payloadVersion, profileNames);
        }

        private static IReadOnlyList<string> GetExpectedOriginIds(ConnectorSetup.ConnectorBrowser browser)
        {
            if (browser.Family == ConnectorSetup.BrowserFamily.Firefox)
            {
                return GetExpectedFirefoxOriginIds();
            }

            if (string.Equals(browser.Id, "edge", StringComparison.OrdinalIgnoreCase)
                || browser.DefaultStrategy == InstallerOps.ConnectorStrategy.StoreInstall)
            {
                return new[] { ParseExtensionIdFromOrigin(NativeMessagingHost.DefaultEdgeOrigin) };
            }

            return new[] { InstallerOps.DefaultExtensionId() };
        }

        private static IReadOnlyList<string> GetExpectedFirefoxOriginIds()
        {
            var geckoId = ReadFirefoxGeckoId();
            if (string.Equals(geckoId, NativeMessagingHost.DefaultFirefoxExtensionId, StringComparison.OrdinalIgnoreCase))
            {
                return new[] { geckoId };
            }
            return new[] { geckoId, NativeMessagingHost.DefaultFirefoxExtensionId };
        }

        private static InstallerOps.HandshakeInfo? GetLatestHandshake(IReadOnlyList<string> originIds, string? signalPath = null)
        {
            InstallerOps.HandshakeInfo? best = null;
            foreach (var originId in originIds)
            {
                var info = InstallerOps.GetLastHandshake(originId, signalPath);
                if (info is not null && (best is null || info.Utc > best.Utc))
                {
                    best = info;
                }
            }
            return best;
        }

        private static string ParseExtensionIdFromOrigin(string origin)
            => InstallerOps.ParseExtensionIdFromOrigin(origin);

        private static string? ReadLoadedExtensionVersion(
            ConnectorSetup.ConnectorBrowser browser,
            IReadOnlyList<string> expectedIds,
            string? handshakeVersion = null)
        {
            if (!string.IsNullOrWhiteSpace(handshakeVersion))
            {
                return handshakeVersion.Trim();
            }

            if (expectedIds.Count == 0)
            {
                return null;
            }

            if (browser.Family == ConnectorSetup.BrowserFamily.Firefox)
            {
                if (string.IsNullOrWhiteSpace(browser.RoamingProfileRelPath))
                {
                    return null;
                }
                return ReadFirefoxProfileExtensionVersion(expectedIds, browser.RoamingProfileRelPath);
            }

            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var roots = new List<string>(2);
            if (!string.IsNullOrWhiteSpace(browser.ProfileRelPath) && !string.IsNullOrWhiteSpace(localAppData))
            {
                roots.Add(Path.Combine(localAppData, browser.ProfileRelPath));
            }
            if (!string.IsNullOrWhiteSpace(browser.RoamingProfileRelPath) && !string.IsNullOrWhiteSpace(appData))
            {
                roots.Add(Path.Combine(appData, browser.RoamingProfileRelPath));
            }

            foreach (var root in roots)
            {
                if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
                {
                    continue;
                }
                try
                {
                    foreach (var profileDir in Directory.EnumerateDirectories(root))
                    {
                        foreach (var extId in expectedIds)
                        {
                            var extDir = Path.Combine(profileDir, "Extensions", extId);
                            if (!Directory.Exists(extDir))
                            {
                                continue;
                            }
                            foreach (var verDir in Directory.EnumerateDirectories(extDir))
                            {
                                var version = ReadManifestVersionFromFile(Path.Combine(verDir, "manifest.json"));
                                if (!string.IsNullOrWhiteSpace(version))
                                {
                                    return version;
                                }
                            }
                        }
                    }
                }
                catch
                {
                }
            }

            var chromeId = InstallerOps.DefaultExtensionId();
            var unpackedIds = string.Equals(browser.Id, "edge", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(chromeId)
                ? expectedIds.Concat(new[] { chromeId }).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
                : expectedIds;
            return InstallerOps.ReadUnpackedLoadedExtensionVersion(roots, unpackedIds);
        }

        private static string? ReadFirefoxProfileExtensionVersion(
            IReadOnlyList<string> expectedIds,
            string roamingProfileRelPath)
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrWhiteSpace(appData))
            {
                return null;
            }
            var firefoxRoot = Path.Combine(appData, roamingProfileRelPath);
            var profilesIni = Path.Combine(firefoxRoot, "profiles.ini");
            if (!File.Exists(profilesIni))
            {
                return null;
            }

            try
            {
                bool isRelative = true;
                string? currentPath = null;

                string? CheckProfile()
                {
                    if (string.IsNullOrWhiteSpace(currentPath))
                    {
                        return null;
                    }
                    var resolved = isRelative
                        ? Path.Combine(firefoxRoot, currentPath.Replace('/', Path.DirectorySeparatorChar))
                        : currentPath;
                    var extDir = Path.Combine(resolved, "extensions");
                    foreach (var geckoId in expectedIds)
                    {
                        var unpackedManifest = Path.Combine(extDir, geckoId, "manifest.json");
                        var ver = ReadManifestVersionFromFile(unpackedManifest);
                        if (!string.IsNullOrWhiteSpace(ver))
                        {
                            return ver;
                        }
                        var xpiPath = Path.Combine(extDir, geckoId + ".xpi");
                        if (File.Exists(xpiPath))
                        {
                            ver = ReadManifestVersionFromXpi(xpiPath);
                            if (!string.IsNullOrWhiteSpace(ver))
                            {
                                return ver;
                            }
                        }
                    }
                    return null;
                }

                foreach (var rawLine in File.ReadAllLines(profilesIni))
                {
                    var line = rawLine.Trim();
                    if (line.Length == 0 || line.StartsWith(';') || line.StartsWith('#'))
                    {
                        continue;
                    }
                    if (line.StartsWith('[') && line.EndsWith(']'))
                    {
                        var found = CheckProfile();
                        if (!string.IsNullOrWhiteSpace(found))
                        {
                            return found;
                        }
                        isRelative = true;
                        currentPath = null;
                        continue;
                    }
                    var eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    var key = line.Substring(0, eq).Trim();
                    var val = line.Substring(eq + 1).Trim();
                    if (string.Equals(key, "IsRelative", StringComparison.OrdinalIgnoreCase))
                    {
                        isRelative = val == "1";
                    }
                    else if (string.Equals(key, "Path", StringComparison.OrdinalIgnoreCase))
                    {
                        currentPath = val;
                    }
                }
                return CheckProfile();
            }
            catch
            {
                return null;
            }
        }

        private static string? ReadManifestVersionFromFile(string manifestPath)
        {
            try
            {
                if (!File.Exists(manifestPath))
                {
                    return null;
                }
                return ReadManifestVersionFromJson(File.ReadAllText(manifestPath));
            }
            catch
            {
                return null;
            }
        }

        private static string? ReadManifestVersionFromXpi(string xpiPath)
        {
            try
            {
                using var archive = ZipFile.OpenRead(xpiPath);
                var entry = archive.GetEntry("manifest.json");
                if (entry is null)
                {
                    return null;
                }
                using var reader = new StreamReader(entry.Open());
                return ReadManifestVersionFromJson(reader.ReadToEnd());
            }
            catch
            {
                return null;
            }
        }

        private static string? ReadManifestVersionFromJson(string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind == JsonValueKind.Object
                    && doc.RootElement.TryGetProperty("version", out var prop)
                    && prop.ValueKind == JsonValueKind.String)
                {
                    var val = prop.GetString()?.Trim();
                    return string.IsNullOrEmpty(val) ? null : val;
                }
            }
            catch
            {
            }
            return null;
        }

        private static string ReadFirefoxGeckoId()
        {
            try
            {
                var manifestPath = Path.Combine(ConnectorSetup.FirefoxFolder, "manifest.json");
                if (File.Exists(manifestPath))
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
                    if (doc.RootElement.TryGetProperty("browser_specific_settings", out var bss)
                        && bss.TryGetProperty("gecko", out var gecko)
                        && gecko.TryGetProperty("id", out var idProp)
                        && idProp.ValueKind == JsonValueKind.String)
                    {
                        var val = idProp.GetString();
                        if (!string.IsNullOrWhiteSpace(val))
                        {
                            return val.Trim();
                        }
                    }
                }
            }
            catch
            {
            }
            return NativeMessagingHost.DefaultFirefoxExtensionId;
        }

        private void ApplyAutoStartIfChanged()
        {
            if (_autoStartApplied)
            {
                return;
            }
            if (ResultPanel.Visibility != Visibility.Visible || AutoStartCheck.Visibility != Visibility.Visible)
            {
                return;
            }

            _autoStartApplied = true;
            var desired = AutoStartCheck.IsChecked == true;
            if (desired == _autoStartInitial)
            {
                return;
            }

            if (_diagMode)
            {
                AppendDiagLog($"[diag] autostart -> {desired}");
                return;
            }

            try
            {
                InstallerOps.SetAutoStartEnabled(desired, InstallerOps.ShellExe);
                InstallerOps.TryUpdateSettingsAutoStart(InstallerOps.SettingsJsonPath, desired);
            }
            catch (Exception ex)
            {
                _log.Add("WARN autostart update failed: " + ex.Message);
            }
        }

        private void AppendDiagLog(string line)
        {
            StatusBox.Text = string.IsNullOrWhiteSpace(StatusBox.Text)
                ? line
                : StatusBox.Text + Environment.NewLine + line;
        }

        private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (BrowserFailurePopup.IsOpen || BrowserRestartPopup.IsOpen)
            {
                if (e.Key == Key.Escape)
                {
                    CloseBrowserPopovers();
                    e.Handled = true;
                    return;
                }
            }

            var focused = Keyboard.FocusedElement as DependencyObject;
            var focusIsButtonOrToggle = focused is ButtonBase;
            var focusIsBrowserList = ReferenceEquals(focused, BrowserListScroll)
                || ReferenceEquals(focused, ConnectorListScroll);
            var focusIsEditableText = (focused is TextBox tb && !tb.IsReadOnly)
                                      || focused is PasswordBox
                                      || (focused is RichTextBox rtb && !rtb.IsReadOnly);

            var pageForKeys = ConnectorPanel.Visibility == Visibility.Visible
                ? SetupPageKind.Connector
                : _currentPage;
            var action = KeyActionFor(pageForKeys, e.Key, focusIsButtonOrToggle, focusIsEditableText, focusIsBrowserList);
            if (action == FooterKeyAction.Back)
            {
                e.Handled = true;
                NavigateBackFromConnector();
                return;
            }
            if (action == FooterKeyAction.Close)
            {
                e.Handled = true;
                ApplyAutoStartIfChanged();
                Close();
            }
            else if (action == FooterKeyAction.Primary)
            {
                e.Handled = true;
                OnPrimaryResultClick(PrimaryResultButton, new RoutedEventArgs());
            }
        }

        private string FirstFailure()
        {
            return _log.FirstOrDefault(l => l.Contains("FAIL", StringComparison.OrdinalIgnoreCase))?.Trim();
        }

        internal const string UpdateLockedAppsGuidance = "Close apps you opened from Gannet (PowerPoint, PDF or media viewers), then click Retry.";

        internal static bool IsLockRelatedUpdateFailure(string? failureCode, string? message)
        {
            if (string.Equals(failureCode, "ERR_INTERRUPTED_UPGRADE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(failureCode, "ERR_INSTALL_APP_RUNNING", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (string.IsNullOrEmpty(message))
            {
                return false;
            }

            return message.Contains("Access to the path", StringComparison.OrdinalIgnoreCase)
                || message.Contains("is denied", StringComparison.OrdinalIgnoreCase)
                || message.Contains("being used by another process", StringComparison.OrdinalIgnoreCase);
        }

        internal static string CleanFailureReason(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            var s = raw.Trim();
            foreach (var prefix in new[] { "INSTALL-FAIL:", "UNINSTALL-FAIL:", "UPDATE-FAIL:", "TRANSACTION-" })
            {
                if (s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) { s = s.Substring(prefix.Length).Trim(); break; }
            }
            if (s.StartsWith("FAIL ", StringComparison.OrdinalIgnoreCase)) s = s.Substring(5).Trim();
            var code = ExtractErrorCode(s);
            if (!string.IsNullOrEmpty(code) && s.StartsWith(code, StringComparison.Ordinal))
            {
                s = s.Substring(code.Length).Trim();
                if (s.StartsWith(":", StringComparison.Ordinal)) s = s.Substring(1).Trim();
            }
            return s;
        }

        internal static string ExtractErrorCode(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            var i = raw.IndexOf("ERR_", StringComparison.Ordinal);
            if (i < 0) return string.Empty;
            var end = i;
            while (end < raw.Length && (char.IsUpper(raw[end]) || char.IsDigit(raw[end]) || raw[end] == '_')) end++;
            return end > i ? raw.Substring(i, end - i) : string.Empty;
        }

        internal static string BuildFailureDetails(string title, string reason, string? code, IReadOnlyList<string> log)
        {
            var clean = string.IsNullOrWhiteSpace(reason) ? "The operation did not complete." : reason.Trim();
            var sb = new System.Text.StringBuilder();
            sb.AppendLine(title);
            sb.AppendLine("Reason: " + clean);
            if (!string.IsNullOrWhiteSpace(code)) sb.AppendLine("Error code: " + code.Trim());
            sb.AppendLine();
            sb.AppendLine("--- Details log ---");
            if (log is null || log.Count == 0) sb.AppendLine("(no log lines were recorded)");
            else foreach (var line in log) sb.AppendLine(line);
            return sb.ToString().TrimEnd();
        }

        private void OnMinimizeClick(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        private void OnCloseClick(object sender, RoutedEventArgs e)
        {
            ApplyAutoStartIfChanged();
            Close();
        }

        private void OnCloseResultClick(object sender, RoutedEventArgs e)
        {
            ApplyAutoStartIfChanged();
            Close();
        }

        private void OnConnectorSetupClick(object sender, RoutedEventArgs e) => OpenConnectorSetup();

        private async void OnCopyDetailsClick(object sender, RoutedEventArgs e)
            => await CopyTextWithTransientFeedbackAsync(CopyDetailsButton, StatusBox.Text, "Copy details");

        private async void OnCopyLogClick(object sender, RoutedEventArgs e)
            => await CopyTextWithTransientFeedbackAsync(CopyLogButton, StatusBox.Text, "Copy log");

        private async Task CopyTextWithTransientFeedbackAsync(Button button, string text, string originalLabel)
        {
            try
            {
                Clipboard.SetText(text ?? string.Empty);
                button.Content = "Copied";
                await Task.Delay(1200);
                if (Equals(button.Content, "Copied"))
                {
                    button.Content = originalLabel;
                }
            }
            catch
            {
            }
        }

        private void OnOpenInstallFolderClick(object sender, RoutedEventArgs e)
        {
            if (_diagMode)
            {
                AppendDiagLog("[diag] open install folder " + InstallerOps.InstallRoot);
                return;
            }
            if (!Directory.Exists(InstallerOps.InstallRoot))
            {
                return;
            }
            try
            {
                Process.Start(SafeChildWorkingDirectory.Apply(new ProcessStartInfo("explorer.exe")
                {
                    UseShellExecute = false,
                    ArgumentList = { InstallerOps.InstallRoot }
                }));
            }
            catch { }
        }

        private void OnWhatsNewClick(object sender, RoutedEventArgs e)
        {
            var url = "https://github.com/Akash-billawa/Gannet/releases/tag/v" + InstallerOps.VersionText;
            if (_diagMode)
            {
                AppendDiagLog("[diag] open " + url);
                return;
            }
            try
            {
                Process.Start(SafeChildWorkingDirectory.Apply(new ProcessStartInfo(url)
                {
                    UseShellExecute = true
                }));
            }
            catch { }
        }

        private void OpenConnectorSetup()
        {
            if (!Directory.Exists(ConnectorSetup.ConnectorRoot))
            {
                MessageBox.Show(this, "The connector files are not installed yet. Run Install first.",
                    "Gannet browser connector", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            ShowConnectorPage(browser: null, fromFinished: false);
        }

        private void ShowConnectorPage(ConnectorSetup.ConnectorBrowser? browser, bool fromFinished)
        {
            _autoCloseTimer.Stop();
            StopConnectorTimers();
            CloseBrowserPopovers();
            HideConnectorToast();
            HideClipboardFallback();

            _connectorReturnPage = fromFinished ? SetupPageKind.Success : SetupPageKind.Ready;
            _currentPage = SetupPageKind.Connector;

            MainScrollViewer.Visibility = Visibility.Collapsed;
            ReadyPanel.Visibility = Visibility.Collapsed;
            ProgressPanel.Visibility = Visibility.Collapsed;
            ResultPanel.Visibility = Visibility.Collapsed;
            ConnectorPanel.Visibility = Visibility.Visible;

            MinimizeButton.Visibility = Visibility.Visible;
            CloseButton.IsEnabled = true;
            RefreshRailSteps(SetupPageKind.Connector, fromFinished: fromFinished);
            RefreshAdvancedConnectorPaths();

            if (browser is null)
            {
                _connectorIsGuideMode = false;
                _connectorBrowser = null;
                _connectorRowOrder.Clear();
                _connectorFocusedRowIndex = -1;
                ConnectorTitle.Text = "Browser connector";
                ConnectorModeLabel.Visibility = Visibility.Collapsed;
                ConnectorBrowserIcon.Source = null;
                ConnectorBrowserIcon.Visibility = Visibility.Collapsed;
                ConnectorListPanel.Visibility = Visibility.Visible;
                ConnectorGuidePanel.Visibility = Visibility.Collapsed;
                ConnectorStatusBorder.Visibility = Visibility.Collapsed;
                BuildConnectorListRows(fromFinished);
            }
            else
            {
                EnterGuide(browser);
            }

            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (IsLoaded && ConnectorPanel.Visibility == Visibility.Visible)
                {
                    ConnectorBackButton.Focus();
                }
            });
        }

        private void EnterGuide(ConnectorSetup.ConnectorBrowser browser)
        {
            _connectorIsGuideMode = true;
            _connectorBrowser = browser;
            _connectorStrategy = InstallerOps.BrowserStrategyFor(browser.Id);

            var signedXpiPath = _connectorStrategy == InstallerOps.ConnectorStrategy.SignedXpi
                ? FindSignedFirefoxXpi()
                : null;
            if (_connectorStrategy == InstallerOps.ConnectorStrategy.SignedXpi && signedXpiPath is null)
            {
                _connectorStrategy = InstallerOps.ConnectorStrategy.TemporaryAddon;
            }

            ConnectorTitle.Text = $"Connect {browser.Name}";
            var iconSource = ConnectorSetup.BrowserIcon(browser.ExePath);
            ConnectorBrowserIcon.Source = iconSource;
            ConnectorBrowserIcon.Visibility = iconSource is null ? Visibility.Collapsed : Visibility.Visible;

            ConnectorListPanel.Visibility = Visibility.Collapsed;
            ConnectorGuidePanel.Visibility = Visibility.Visible;
            ConnectorStatusBorder.Visibility = Visibility.Visible;
            HideClipboardFallback();

            ConnectorStepsStack.Children.Clear();
            switch (_connectorStrategy)
            {
                case InstallerOps.ConnectorStrategy.StoreInstall:
                    ConnectorModeLabel.Visibility = Visibility.Collapsed;
                    BuildStoreInstallGuideSteps(browser);
                    OpenStoreListingOrExtensionsPage(browser);
                    break;

                case InstallerOps.ConnectorStrategy.SignedXpi:
                    ConnectorModeLabel.Visibility = Visibility.Collapsed;
                    BuildSignedXpiGuideSteps(browser, signedXpiPath!);
                    ConnectorSetup.LaunchBrowser(browser, signedXpiPath);
                    break;

                case InstallerOps.ConnectorStrategy.TemporaryAddon:
                    ConnectorModeLabel.Text = "Lasts until Firefox closes";
                    ConnectorModeLabel.Visibility = Visibility.Visible;
                    var ffManifest = Path.Combine(ConnectorSetup.FirefoxFolder, "manifest.json");
                    BuildTemporaryAddonGuideSteps(browser, ffManifest);
                    CopyConnectorPathWithFeedback(ffManifest);
                    ConnectorSetup.LaunchBrowser(browser, browser.ExtensionsUrl);
                    break;

                default:
                    ConnectorModeLabel.Visibility = Visibility.Collapsed;
                    var chromiumFolder = ConnectorSetup.ChromiumFolder;
                    BuildUnpackedGuideSteps(browser, chromiumFolder);
                    CopyConnectorPathWithFeedback(chromiumFolder);
                    ConnectorSetup.LaunchBrowser(browser, browser.ExtensionsUrl);
                    break;
            }

            StartConnectorWait();
        }

        private void BuildUnpackedGuideSteps(ConnectorSetup.ConnectorBrowser browser, string folder)
        {
            var openPageBtn = CreateStepSecondaryButton("Open page", (_, _) => ConnectorSetup.LaunchBrowser(browser, browser.ExtensionsUrl));
            ConnectorStepsStack.Children.Add(CreateGuideStepRow(1, "Open the extensions page", openPageBtn));

            var toggleIllustration = BuildDecorativeTogglePath();
            ConnectorStepsStack.Children.Add(CreateGuideStepRow(2, "Turn on Developer mode", toggleIllustration));

            var step3Content = new StackPanel();
            step3Content.Children.Add(CreateGuidePathRow(folder, ConnectorSetup.ChromiumFolder));
            step3Content.Children.Add(new TextBlock
            {
                Text = "Press Ctrl+V in the folder box to paste the path.",
                FontSize = 12,
                Foreground = ResolveBrush("SetupTextMutedBrush", MutedBrush),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 0)
            });
            ConnectorStepsStack.Children.Add(CreateGuideStepRow(3, "Click Load unpacked and choose:", belowContent: step3Content, isLast: true));
        }

        private void BuildStoreInstallGuideSteps(ConnectorSetup.ConnectorBrowser browser)
        {
            var openStoreBtn = CreateStepSecondaryButton("Open store page", (_, _) => OpenStoreListingOrExtensionsPage(browser));
            ConnectorStepsStack.Children.Add(CreateGuideStepRow(1, "Open the store page", openStoreBtn));
            ConnectorStepsStack.Children.Add(CreateGuideStepRow(2, "Install the Gannet Connector extension", isLast: true));
        }

        private void BuildSignedXpiGuideSteps(ConnectorSetup.ConnectorBrowser browser, string xpiPath)
        {
            var openFirefoxBtn = CreateStepSecondaryButton("Open Firefox", (_, _) => ConnectorSetup.LaunchBrowser(browser, xpiPath));
            ConnectorStepsStack.Children.Add(CreateGuideStepRow(1, "Click Add when Firefox asks", openFirefoxBtn, isLast: true));
        }

        private void BuildTemporaryAddonGuideSteps(ConnectorSetup.ConnectorBrowser browser, string manifestPath)
        {
            var openPageBtn = CreateStepSecondaryButton("Open page", (_, _) => ConnectorSetup.LaunchBrowser(browser, browser.ExtensionsUrl));
            ConnectorStepsStack.Children.Add(CreateGuideStepRow(1, "Open the debugging page", openPageBtn));
            ConnectorStepsStack.Children.Add(CreateGuideStepRow(2, "Click Load Temporary Add-on"));

            var step3Content = CreateGuidePathRow(manifestPath, ConnectorSetup.FirefoxFolder);
            ConnectorStepsStack.Children.Add(CreateGuideStepRow(3, "Choose:", belowContent: step3Content, isLast: true));
        }

        private static void OpenStoreListingOrExtensionsPage(ConnectorSetup.ConnectorBrowser browser)
        {
            var links = ConnectorSetup.ReadStoreLinks();
            if ((links.TryGetValue(browser.Id, out var url)
                 || (browser.Chromium && links.TryGetValue("chromium", out url)))
                && ConnectorSetup.OpenUrl(url))
            {
                return;
            }
            ConnectorSetup.LaunchBrowser(browser, browser.ExtensionsUrl);
        }

        private static string? FindSignedFirefoxXpi()
        {
            try
            {
                if (!Directory.Exists(ConnectorSetup.FirefoxFolder))
                {
                    return null;
                }
                return Directory.EnumerateFiles(ConnectorSetup.FirefoxFolder, "*.xpi", SearchOption.TopDirectoryOnly)
                    .FirstOrDefault();
            }
            catch
            {
                return null;
            }
        }

        private UIElement CreateGuideStepRow(
            int number,
            string title,
            UIElement? inlineAction = null,
            UIElement? belowContent = null,
            bool isLast = false)
        {
            var outer = new Grid
            {
                Margin = new Thickness(0, 0, 0, isLast ? 0 : 12)
            };
            outer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
            outer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var badge = new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(11),
                Background = ResolveBrush("SetupCardBrush", MutedBrush),
                BorderBrush = ResolveBrush("SetupSecondaryBorderBrush", MutedBrush),
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 2, 0, 0),
                Child = new TextBlock
                {
                    Text = number.ToString(CultureInfo.InvariantCulture),
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = ResolveBrush("SetupAccentTealBrush", TealBrush),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            Grid.SetColumn(badge, 0);
            outer.Children.Add(badge);

            var body = new StackPanel();
            var headerGrid = new Grid();
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titleBlock = new TextBlock
            {
                Text = title,
                FontSize = 13,
                FontWeight = FontWeights.Medium,
                Foreground = ResolveBrush("SetupTextPrimaryBrush", WhiteBrush),
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(titleBlock, 0);
            headerGrid.Children.Add(titleBlock);

            if (inlineAction is not null)
            {
                if (inlineAction is FrameworkElement fe)
                {
                    fe.Margin = new Thickness(10, 0, 0, 0);
                    fe.VerticalAlignment = VerticalAlignment.Center;
                }
                Grid.SetColumn(inlineAction, 1);
                headerGrid.Children.Add(inlineAction);
            }

            body.Children.Add(headerGrid);
            if (belowContent is not null)
            {
                if (belowContent is FrameworkElement fe)
                {
                    fe.Margin = new Thickness(0, 8, 0, 0);
                }
                body.Children.Add(belowContent);
            }

            Grid.SetColumn(body, 1);
            outer.Children.Add(body);
            return outer;
        }

        private UIElement CreateGuidePathRow(string copyAndDisplayPath, string folderToOpen)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var pathText = new TextBlock
            {
                FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                FontSize = 12,
                Foreground = CreateFrozenBrush(0xD5, 0xDE, 0xE9),
                TextWrapping = TextWrapping.NoWrap,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = copyAndDisplayPath
            };
            pathText.SizeChanged += (_, _) => ElidePathTextBlock(pathText, copyAndDisplayPath);
            ElidePathTextBlock(pathText, copyAndDisplayPath);

            var pathBox = new Border
            {
                Background = ResolveBrush("SetupCardBrush", MutedBrush),
                BorderBrush = ResolveBrush("SetupCardBorderBrush", MutedBrush),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 5, 8, 5),
                Child = pathText
            };
            Grid.SetColumn(pathBox, 0);
            grid.Children.Add(pathBox);

            var copyBtn = CreateCopyIconButton(
                "Copy path",
                (_, _) => CopyConnectorPathWithFeedback(copyAndDisplayPath));
            copyBtn.Margin = new Thickness(6, 0, 0, 0);
            copyBtn.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(copyBtn, 1);
            grid.Children.Add(copyBtn);

            var openBtn = CreateStepSecondaryButton(
                "Open folder",
                (_, _) => ConnectorSetup.OpenFolder(folderToOpen));
            openBtn.Margin = new Thickness(6, 0, 0, 0);
            openBtn.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(openBtn, 2);
            grid.Children.Add(openBtn);

            return grid;
        }

        private Button CreateStepSecondaryButton(string content, RoutedEventHandler onClick)
        {
            var btn = new Button
            {
                Content = content,
                MinHeight = 28,
                Height = 28,
                Padding = new Thickness(10, 0, 10, 0),
                FontSize = 12
            };
            if (TryFindResource("SecondaryActionButtonStyle") is Style secondaryStyle)
            {
                btn.Style = secondaryStyle;
            }
            btn.Click += onClick;
            return btn;
        }

        private Button CreateCopyIconButton(string toolTip, RoutedEventHandler onClick)
        {
            var btn = new Button
            {
                ToolTip = toolTip
            };
            if (TryFindResource("ConnectorIconButtonStyle") is Style iconStyle)
            {
                btn.Style = iconStyle;
            }
            AutomationProperties.SetName(btn, toolTip);

            var path = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 9,11 A 2,2 0 0 1 11,9 H 20 A 2,2 0 0 1 22,11 V 20 A 2,2 0 0 1 20,22 H 11 A 2,2 0 0 1 9,20 Z M 5,15 H 4 A 2,2 0 0 1 2,13 V 4 A 2,2 0 0 1 4,2 H 13 A 2,2 0 0 1 15,4 V 5"),
                StrokeThickness = 1.5,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Fill = Brushes.Transparent,
                Width = 13,
                Height = 13,
                Stretch = Stretch.Uniform
            };
            path.SetBinding(System.Windows.Shapes.Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground")
            {
                RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1)
            });
            btn.Content = path;
            btn.Click += onClick;
            return btn;
        }

        private UIElement BuildDecorativeTogglePath()
        {
            var pill = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 8,1 H 24 A 7,7 0 0 1 24,15 H 8 A 7,7 0 0 1 8,1 Z M 24,4 A 4,4 0 1 0 24,12 A 4,4 0 1 0 24,4 Z"),
                Stroke = ResolveBrush("SetupAccentTealBrush", TealBrush),
                StrokeThickness = 1.5,
                Fill = Brushes.Transparent,
                Width = 32,
                Height = 16,
                Stretch = Stretch.Uniform,
                IsHitTestVisible = false,
                Focusable = false
            };
            return pill;
        }

        private void StartConnectorWait()
        {
            if (_connectorBrowser is null)
            {
                return;
            }

            _connectorAutoBackTimer.Stop();
            _connectorWaitStartedUtc = DateTime.UtcNow;
            _connectingBrowserId = _connectorBrowser.Id;
            _connectingBrowserName = _connectorBrowser.Name;
            _connectingWaitStartedUtc = _connectorWaitStartedUtc;
            _connectorTimedOut = false;
            ConnectorRetryButton.Visibility = Visibility.Collapsed;
            ConnectorStatusText.Foreground = ResolveBrush("SetupTextPrimaryBrush", WhiteBrush);
            ConnectorStatusText.Text = $"Waiting for {_connectorBrowser.Name} to connect...";
            SetConnectorSpinnerVisible(true);
            _connectorTimer.Start();
        }

        private void OnConnectorPollTick(object? sender, EventArgs e)
        {
            if (_connectorBrowser is null)
            {
                _connectorTimer.Stop();
                ClearConnectingState();
                return;
            }

            var guideVisible = _connectorIsGuideMode && ConnectorPanel.Visibility == Visibility.Visible;
            if (!guideVisible && string.IsNullOrWhiteSpace(_connectingBrowserId))
            {
                _connectorTimer.Stop();
                return;
            }

            var waitStartUtc = guideVisible ? _connectorWaitStartedUtc : _connectingWaitStartedUtc;
            var expectedIds = GetExpectedOriginIds(_connectorBrowser);
            var signal = GetLatestHandshake(expectedIds);
            if (InstallerOps.IsHandshakeFresh(signal, waitStartUtc))
            {
                _connectorTimer.Stop();
                var connectedName = _connectingBrowserName ?? _connectorBrowser.Name;
                ClearConnectingState();
                if (guideVisible)
                {
                    SetConnectorSpinnerVisible(false);
                    ConnectorRetryButton.Visibility = Visibility.Collapsed;
                    ConnectorStatusText.Foreground = ResolveBrush("SetupAccentTealBrush", TealBrush);
                    ConnectorStatusText.Text = "\u2713 Connected";
                    _connectorAutoBackTimer.Stop();
                    _connectorAutoBackTimer.Start();
                }
                else
                {
                    _connectorBrowser = null;
                    BuildCurrentBrowserList();
                    SetBrowserAnnouncement($"{connectedName} connected");
                }
                return;
            }

            if (InstallerOps.IsHandshakeTimedOut(waitStartUtc, DateTime.UtcNow))
            {
                if (guideVisible)
                {
                    if (!_connectorTimedOut)
                    {
                        _connectorTimedOut = true;
                        ClearConnectingState();
                        SetConnectorSpinnerVisible(false);
                        ConnectorStatusText.Foreground = ResolveBrush("SetupAmberBrush", AmberBrush);
                        ConnectorStatusText.Text = _connectorStrategy switch
                        {
                            InstallerOps.ConnectorStrategy.SignedXpi => "Still waiting. Check that you clicked Add in Firefox.",
                            InstallerOps.ConnectorStrategy.TemporaryAddon => "Still waiting. Check that you loaded the add-on from the folder that contains manifest.json.",
                            InstallerOps.ConnectorStrategy.StoreInstall => "Still waiting. Check that you installed the Gannet Connector extension from the store page.",
                            _ => "Still waiting. Check that Developer mode is on and that you selected the folder that contains manifest.json."
                        };
                        ConnectorRetryButton.Visibility = Visibility.Visible;
                    }
                }
                else
                {
                    _connectorTimer.Stop();
                    var waitingName = _connectingBrowserName ?? _connectorBrowser.Name;
                    ClearConnectingState();
                    _connectorBrowser = null;
                    BuildCurrentBrowserList();
                    SetBrowserAnnouncement($"Still waiting for {waitingName}");
                }
            }
        }

        private void OnConnectorRetryClick(object sender, RoutedEventArgs e)
        {
            StartConnectorWait();
        }

        private void OnConnectorBackClick(object sender, RoutedEventArgs e)
        {
            NavigateBackFromConnector();
        }

        private void NavigateBackFromConnector()
        {
            var keepConnectingPoll = _connectorIsGuideMode
                && _connectorBrowser is not null
                && !string.IsNullOrWhiteSpace(_connectingBrowserId)
                && !_connectorTimedOut
                && ConnectorStatusText.Text != "\u2713 Connected";
            StopConnectorTimers(keepConnectingPoll);
            CloseBrowserPopovers();
            HideConnectorToast();
            HideClipboardFallback();
            _connectorIsGuideMode = false;
            ConnectorPanel.Visibility = Visibility.Collapsed;
            MainScrollViewer.Visibility = Visibility.Visible;

            if (_connectorReturnPage == SetupPageKind.Success)
            {
                _currentPage = SetupPageKind.Success;
                ReadyPanel.Visibility = Visibility.Collapsed;
                ProgressPanel.Visibility = Visibility.Collapsed;
                ResultPanel.Visibility = Visibility.Visible;
                MinimizeButton.Visibility = Visibility.Collapsed;
                RefreshRailSteps(SetupPageKind.Success);
                BuildBrowserRows();
                FocusPrimaryResultButton();
            }
            else
            {
                ClearConnectingState();
                ShowReady();
            }
        }

        private void StopConnectorTimers(bool keepConnectingPoll = false)
        {
            if (!keepConnectingPoll)
            {
                _connectorTimer.Stop();
            }
            _connectorAutoBackTimer.Stop();
            _connectorToastTimer.Stop();
            SetConnectorSpinnerVisible(false);
        }

        private void SetConnectorSpinnerVisible(bool visible)
        {
            if (ConnectorSpinner is null)
            {
                return;
            }
            ConnectorSpinner.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            if (!visible || IsReducedMotionEnabled())
            {
                if (_connectorSpinnerRunning && _connectorSpinnerStoryboard is not null)
                {
                    _connectorSpinnerStoryboard.Stop(ConnectorSpinner);
                    _connectorSpinnerRunning = false;
                }
                if (ConnectorSpinnerRotate is not null)
                {
                    ConnectorSpinnerRotate.Angle = 0;
                }
                return;
            }

            if (_connectorSpinnerRunning || ConnectorSpinnerRotate is null)
            {
                return;
            }
            if (_connectorSpinnerStoryboard is null)
            {
                var anim = new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(800))
                {
                    RepeatBehavior = RepeatBehavior.Forever
                };
                Storyboard.SetTarget(anim, ConnectorSpinner);
                Storyboard.SetTargetProperty(anim, new PropertyPath("(UIElement.RenderTransform).(RotateTransform.Angle)"));
                _connectorSpinnerStoryboard = new Storyboard();
                _connectorSpinnerStoryboard.Children.Add(anim);
            }
            _connectorSpinnerStoryboard.Begin(ConnectorSpinner, isControllable: true);
            _connectorSpinnerRunning = true;
        }

        private void CopyConnectorPathWithFeedback(string path)
        {
            var (copied, fallback) = InstallerOps.TryCopyPath(path, Clipboard.SetText);
            if (copied)
            {
                _connectorClipboardPath = null;
                HideClipboardFallback();
                ShowConnectorToast("Folder path copied");
            }
            else
            {
                _connectorClipboardPath = fallback ?? path;
                ConnectorClipboardFallbackText.Text = _connectorClipboardPath;
                ConnectorClipboardFallbackRow.Visibility = Visibility.Visible;
                ConnectorClipboardFallbackText.Visibility = Visibility.Visible;
                ConnectorCopyFallbackButton.Visibility = Visibility.Visible;
                HideConnectorToast();
            }
        }

        private void HideClipboardFallback()
        {
            ConnectorClipboardFallbackRow.Visibility = Visibility.Collapsed;
            ConnectorClipboardFallbackText.Visibility = Visibility.Collapsed;
            ConnectorCopyFallbackButton.Visibility = Visibility.Collapsed;
        }

        private void OnConnectorCopyFallbackClick(object sender, RoutedEventArgs e)
        {
            var target = !string.IsNullOrWhiteSpace(_connectorClipboardPath)
                ? _connectorClipboardPath
                : ConnectorClipboardFallbackText.Text;
            if (!string.IsNullOrWhiteSpace(target))
            {
                CopyConnectorPathWithFeedback(target);
            }
        }

        private void ShowConnectorToast(string message)
        {
            _connectorToastTimer.Stop();
            ConnectorToastText.BeginAnimation(OpacityProperty, null);
            ConnectorToastText.Text = message;

            if (IsReducedMotionEnabled())
            {
                ConnectorToastText.Opacity = 1d;
            }
            else
            {
                ConnectorToastText.Opacity = 0d;
                var fadeIn = new DoubleAnimation(0d, 1d, TimeSpan.FromMilliseconds(150));
                ConnectorToastText.BeginAnimation(OpacityProperty, fadeIn);
            }

            _connectorToastTimer.Start();
        }

        private void HideConnectorToast()
        {
            _connectorToastTimer.Stop();
            if (IsReducedMotionEnabled())
            {
                ConnectorToastText.BeginAnimation(OpacityProperty, null);
                ConnectorToastText.Opacity = 0d;
            }
            else if (ConnectorToastText.Opacity > 0d)
            {
                var fadeOut = new DoubleAnimation(ConnectorToastText.Opacity, 0d, TimeSpan.FromMilliseconds(200));
                ConnectorToastText.BeginAnimation(OpacityProperty, fadeOut);
            }
        }

        private void RefreshAdvancedConnectorPaths()
        {
            var chromiumDir = ConnectorSetup.ChromiumFolder;
            var firefoxDir = ConnectorSetup.FirefoxFolder;
            AdvancedChromiumPathText.ToolTip = chromiumDir;
            AdvancedFirefoxPathText.ToolTip = firefoxDir;
            ElidePathTextBlock(AdvancedChromiumPathText, chromiumDir);
            ElidePathTextBlock(AdvancedFirefoxPathText, firefoxDir);

            bool chromiumExists = Directory.Exists(chromiumDir);
            CopyAdvancedChromiumButton.IsEnabled = chromiumExists;
            OpenAdvancedChromiumButton.IsEnabled = chromiumExists;

            bool firefoxExists = Directory.Exists(firefoxDir);
            CopyAdvancedFirefoxButton.IsEnabled = firefoxExists;
            OpenAdvancedFirefoxButton.IsEnabled = firefoxExists;
        }

        private void OnAdvancedChromiumPathSizeChanged(object sender, SizeChangedEventArgs e)
            => ElidePathTextBlock(AdvancedChromiumPathText, ConnectorSetup.ChromiumFolder);

        private void OnAdvancedFirefoxPathSizeChanged(object sender, SizeChangedEventArgs e)
            => ElidePathTextBlock(AdvancedFirefoxPathText, ConnectorSetup.FirefoxFolder);

        private void OnCopyAdvancedChromiumClick(object sender, RoutedEventArgs e)
            => CopyConnectorPathWithFeedback(ConnectorSetup.ChromiumFolder);

        private void OnOpenAdvancedChromiumClick(object sender, RoutedEventArgs e)
            => ConnectorSetup.OpenFolder(ConnectorSetup.ChromiumFolder);

        private void OnCopyAdvancedFirefoxClick(object sender, RoutedEventArgs e)
            => CopyConnectorPathWithFeedback(ConnectorSetup.FirefoxFolder);

        private void OnOpenAdvancedFirefoxClick(object sender, RoutedEventArgs e)
            => ConnectorSetup.OpenFolder(ConnectorSetup.FirefoxFolder);

        private void OnRemoveConnectorClick(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show(
                    this,
                    "Remove browser connector registration?\n\nYou can reconnect anytime from Setup.",
                    "Remove browser connector",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                return;
            }

            try
            {
                var registry = new WindowsNativeMessagingRegistry();
                InstallerOps.RemoveBrowserHosts(InstallerOps.ManifestPath, registry);
                NativeMessagingRegistration.RemoveOwned(
                    new[]
                    {
                        new NativeMessagingTarget(
                            "firefox",
                            "Mozilla Firefox",
                            InstallerOps.FirefoxNmKey,
                            InstallerOps.FirefoxManifestPath,
                            Installed: true,
                            Enabled: false)
                    },
                    registry);

                if (File.Exists(InstallerOps.ExtensionConnectionsPath))
                {
                    File.Delete(InstallerOps.ExtensionConnectionsPath);
                }

                _failedBrowserRegistrations.Clear();
                _browserFailureRawErrors.Clear();
                _browserFailureReasons.Clear();
                BuildCurrentBrowserList();
            }
            catch (Exception ex)
            {
                _log.Add("WARN remove connector failed: " + ex.Message);
            }
        }

        private static Func<string, double> CreateFormattedTextMeasurer(TextBlock target, Visual? fallbackVisual = null)
        {
            var useTargetFont =
                target.ReadLocalValue(TextBlock.FontFamilyProperty) != DependencyProperty.UnsetValue ||
                PresentationSource.FromVisual(target) is not null;
            var fontFamily = useTargetFont
                ? target.FontFamily
                : (fallbackVisual is Control fallbackControl ? fallbackControl.FontFamily : target.FontFamily);
            var typeface = new Typeface(fontFamily, target.FontStyle, target.FontWeight, target.FontStretch);
            var fontSize = target.FontSize > 0 ? target.FontSize : 12.0;
            var dpiVisual = PresentationSource.FromVisual(target) is not null
                ? (Visual)target
                : (fallbackVisual ?? target);
            var pixelsPerDip = VisualTreeHelper.GetDpi(dpiVisual).PixelsPerDip;
            if (pixelsPerDip <= 0) pixelsPerDip = 1.0;
            var formattingMode = TextOptions.GetTextFormattingMode(target);

            return text =>
            {
                var ft = new FormattedText(
                    text,
                    CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight,
                    typeface,
                    fontSize,
                    Brushes.Black,
                    null,
                    formattingMode,
                    pixelsPerDip);
                return ft.WidthIncludingTrailingWhitespace;
            };
        }

        private static void ElidePathTextBlock(TextBlock? target, string? fullPath)
        {
            if (target is null)
            {
                return;
            }
            if (string.IsNullOrWhiteSpace(fullPath))
            {
                target.Text = string.Empty;
                return;
            }

            var availWidth = target.ActualWidth > 0 ? target.ActualWidth - 2.0 : 0;
            if (availWidth <= 0)
            {
                target.Text = InstallerOps.ElidePathSegments(fullPath, 42, static s => s.Length);
                return;
            }

            try
            {
                var measure = CreateFormattedTextMeasurer(target);
                target.Text = InstallerOps.ElidePathSegments(fullPath, availWidth, measure);
            }
            catch
            {
                target.Text = InstallerOps.ElidePathSegments(fullPath, 42, static s => s.Length);
            }
        }

        internal async void RestartBrowser(ConnectorSetup.ConnectorBrowser browser)
        {
            if (_restartingBrowser || browser is null || string.IsNullOrWhiteSpace(browser.ExePath))
            {
                return;
            }

            _restartingBrowser = true;
            try
            {
                var procName = Path.GetFileNameWithoutExtension(browser.ExePath);
                if (string.IsNullOrWhiteSpace(procName))
                {
                    return;
                }

                var targets = new List<Process>();
                try
                {
                    foreach (var p in Process.GetProcessesByName(procName))
                    {
                        try
                        {
                            if (p.MainWindowHandle != IntPtr.Zero)
                            {
                                targets.Add(p);
                                p.CloseMainWindow();
                            }
                            else
                            {
                                p.Dispose();
                            }
                        }
                        catch
                        {
                            p.Dispose();
                        }
                    }

                    if (targets.Count > 0)
                    {
                        var deadline = DateTime.UtcNow.AddSeconds(3);
                        while (DateTime.UtcNow < deadline)
                        {
                            var anyOpen = false;
                            foreach (var p in targets)
                            {
                                try
                                {
                                    if (!p.HasExited && p.MainWindowHandle != IntPtr.Zero)
                                    {
                                        anyOpen = true;
                                        break;
                                    }
                                }
                                catch
                                {
                                }
                            }
                            if (!anyOpen)
                            {
                                break;
                            }
                            await Task.Delay(150);
                        }

                        var stillOpen = false;
                        foreach (var p in targets)
                        {
                            try
                            {
                                if (!p.HasExited && p.MainWindowHandle != IntPtr.Zero)
                                {
                                    stillOpen = true;
                                    break;
                                }
                            }
                            catch
                            {
                            }
                        }

                        if (stillOpen)
                        {
                            AppendRestartBrowserLog($"WARN {browser.Name} did not close within 3s; leaving browser update ready.");
                            return;
                        }
                    }
                }
                finally
                {
                    foreach (var p in targets)
                    {
                        try { p.Dispose(); } catch { }
                    }
                }

                if (File.Exists(browser.ExePath))
                {
                    if (ConnectorSetup.LaunchBrowser(browser, browser.ExtensionsUrl))
                    {
                        AppendRestartBrowserLog($"Restarted {browser.Name}.");
                    }
                    else
                    {
                        AppendRestartBrowserLog($"WARN could not relaunch {browser.Name}.");
                    }
                }
            }
            catch (Exception ex)
            {
                AppendRestartBrowserLog($"WARN restart browser failed ({browser?.Id}): {ex.Message}");
            }
            finally
            {
                _restartingBrowser = false;
            }
        }

        private void AppendRestartBrowserLog(string line)
        {
            _log.Add(line);
            if (StatusExpander.IsExpanded)
            {
                StatusBox.Text = string.Join(Environment.NewLine, _log);
            }
        }

        private void OnPrimaryResultClick(object sender, RoutedEventArgs e)
        {
            if (_busy)
            {
                return;
            }

            var label = PrimaryResultButton.Content as string;
            if (label == "Open Gannet")
            {
                ApplyAutoStartIfChanged();
                if (_diagMode)
                {
                    AppendDiagLog("[diag] Open Gannet");
                    return;
                }
                try
                {
                    var appDir = Path.Combine(InstallerOps.InstallRoot, "app");
                    var exePath = Path.Combine(appDir, "Gannet.Shell.exe");
                    Process.Start(SafeChildWorkingDirectory.Apply(new ProcessStartInfo(exePath)
                    {
                        UseShellExecute = true
                    }));
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Could not open Gannet: " + ex.Message,
                        "Gannet Download Manager Setup", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            else if (label == "Close")
            {
                ApplyAutoStartIfChanged();
                Close();
            }
            else if (label == "Retry")
            {
                if (_updateContext is { } update)
                {
                    RunUpdateInstallAsync(update.FromVersion, update.ToVersion, update.Restart, update.ReportPath);
                }
                else
                {
                    ShowReady();
                }
            }
            else if (label == "Restart Windows")
            {
                if (_diagMode)
                {
                    AppendDiagLog("[diag] Restart Windows (shutdown /r /t 5)");
                    return;
                }
                try
                {
                    Process.Start(SafeChildWorkingDirectory.Apply(new ProcessStartInfo("shutdown", "/r /t 5")
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true
                    }));
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Could not restart Windows: " + ex.Message,
                        "Gannet Download Manager Setup", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                Close();
            }
        }

        internal async void RunUpdateInstallAsync(string fromVersion, string toVersion, bool restart, string reportPath)
        {
            if (_busy)
            {
                return;
            }

            _updateContext = (fromVersion, toVersion, restart, reportPath);
            BeginWork(WorkKind.Install);
            SemanticVersion installedOverride = InstallerOps.TryParseVersion(fromVersion, out var fv) ? fv : null;
            if (installedOverride is not null)
            {
                _preInstallVersion = installedOverride;
            }
            SemanticVersion targetOverride = InstallerOps.TryParseVersion(toVersion, out var tv) ? tv : null;
            var progress = new Progress<InstallerProgress>(OnProgress);
            bool ok;
            string finalReason = "";
            string? failureCode = null;
            try
            {
                ok = await Task.Run(() =>
                {
                    if (!App.EnsureLayout(_log))
                    {
                        _log.Add("UPDATE-FAIL: no usable layout");
                        failureCode = "ERR_NO_LAYOUT";
                        return false;
                    }

                    var tx = InstallerOps.InstallTransactional(
                        App.LayoutApp, App.LayoutHost, _log, progress, installedOverride, targetOverride);
                    if (!tx.Succeeded)
                    {
                        _log.Add("UPDATE-FAIL: " + tx.ErrorCode + " " + tx.Reason);
                        failureCode = tx.ErrorCode;
                        return false;
                    }

                    InstallerOps.VerifyInstall(_log);
                    var failed = _log.Any(l => l.Contains("FAIL", StringComparison.OrdinalIgnoreCase));
                    _log.Add(failed ? "UPDATE-FAIL: verification reported failures" : "UPDATE-OK");
                    if (failed) failureCode = "ERR_VERIFY_FAILED";
                    return !failed;
                });
            }
            catch (Exception ex)
            {
                ok = false;
                finalReason = ex.Message;
                failureCode = ex.GetType().Name;
                _log.Add("UPDATE-FAIL: " + ex.Message);
            }

            EndWork();
            if (!string.IsNullOrWhiteSpace(reportPath))
            {
                try { File.WriteAllLines(reportPath, _log); } catch { }
            }

            if (ok)
            {
                ShowSuccess(WorkKind.Install);
                if (restart)
                {
                    try
                    {
                        var appDir = Path.Combine(InstallerOps.InstallRoot, "app");
                        var exePath = Path.Combine(appDir, "Gannet.Shell.exe");
                        Process.Start(SafeChildWorkingDirectory.Apply(new ProcessStartInfo(exePath)
                        {
                            UseShellExecute = true
                        }));
                    }
                    catch (Exception ex)
                    {
                        _log.Add("WARN restart failed: " + ex.Message);
                    }
                }
                try { File.WriteAllLines(Path.Combine(Path.GetTempPath(), "gannet-update-log.txt"), _log); } catch { }
                Application.Current.Shutdown(0);
            }
            else
            {
                var failureDetail = FirstFailure() ?? finalReason;
                var displayMessage = IsLockRelatedUpdateFailure(failureCode, failureDetail)
                    ? UpdateLockedAppsGuidance
                    : failureDetail;
                ShowError("Update failed", displayMessage, WorkKind.Install, failureCode);
                try { File.WriteAllLines(Path.Combine(Path.GetTempPath(), "gannet-update-log.txt"), _log); } catch { }
            }
        }

        private async void OnInstallClick(object sender, RoutedEventArgs e)
        {
            if (_busy)
            {
                return;
            }

            _updateContext = null;
            BeginWork(WorkKind.Install);
            try
            {
                var progress = new Progress<InstallerProgress>(OnProgress);
                string? failureCode = null;
                var ok = await Task.Run(() =>
                {
                    if (!App.EnsureLayout(_log))
                    {
                        _log.Add("INSTALL-FAIL: no usable layout (see packaging\\build-installer.ps1)");
                        failureCode = "ERR_NO_LAYOUT";
                        return false;
                    }

                    var transaction = InstallerOps.InstallTransactional(App.LayoutApp, App.LayoutHost, _log, progress);
                    if (!transaction.Succeeded)
                    {
                        _log.Add("INSTALL-FAIL: " + transaction.Reason);
                        failureCode = transaction.ErrorCode;
                        return false;
                    }

                    InstallerOps.VerifyInstall(_log);
                    var failed = _log.Any(l => l.Contains("FAIL", StringComparison.OrdinalIgnoreCase));
                    _log.Add(failed ? "INSTALL-FAIL: verification reported failures" : "INSTALL-OK");
                    if (failed) failureCode = "ERR_VERIFY_FAILED";
                    return !failed;
                });

                EndWork();
                if (ok)
                {
                    ShowSuccess(WorkKind.Install);
                }
                else
                {
                    ShowError("Installation failed", FirstFailure() ?? "The installation did not complete.", WorkKind.Install, failureCode);
                }
            }
            catch (Exception ex)
            {
                _log.Add("INSTALL-FAIL: " + ex.Message);
                EndWork();
                ShowError("Installation failed", ex.Message, WorkKind.Install, ex.GetType().Name);
            }
        }

        private async void OnUninstallClick(object sender, RoutedEventArgs e)
        {
            if (_busy)
            {
                return;
            }

            if (MessageBox.Show(this, "Uninstall Gannet?\n\nYour downloads and settings will be kept.",
                    "Uninstall Gannet", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                return;
            }

            var selfRun = InstallerOps.RunningFromInstallRoot();
            _updateContext = null;
            BeginWork(WorkKind.Uninstall);
            try
            {
                var progress = new Progress<InstallerProgress>(OnProgress);
                string? failureCode = null;
                var ok = await Task.Run(() =>
                {
                    InstallerOps.Uninstall(true, _log, progress);
                    InstallerOps.VerifyUninstall(_log);
                    var failed = _log.Any(l => l.Contains("FAIL", StringComparison.OrdinalIgnoreCase));
                    _log.Add(failed ? "UNINSTALL-FAIL: verification reported failures" : "UNINSTALL-OK");
                    if (failed) failureCode = "ERR_VERIFY_FAILED";
                    return !failed;
                });

                EndWork();
                if (ok)
                {
                    ShowSuccess(WorkKind.Uninstall);
                    if (selfRun)
                    {
                        ResultMessage.Text = "Your downloads and settings were kept. Setup will close so the last files can be deleted.";
                        _autoCloseTimer.Start();
                    }
                }
                else
                {
                    ShowError("Uninstall failed", FirstFailure() ?? "The uninstall did not complete.", WorkKind.Uninstall, failureCode);
                }
            }
            catch (Exception ex)
            {
                _log.Add("UNINSTALL-FAIL: " + ex.Message);
                EndWork();
                ShowError("Uninstall failed", ex.Message, WorkKind.Uninstall, ex.GetType().Name);
            }
        }
    }
}
