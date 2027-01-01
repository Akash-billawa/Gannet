using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Gannet.Core.Drop;
using Gannet.Core.Engine;
using Gannet.Core.Health;
using Gannet.Core.Grabber;
using Gannet.Core.Models;
using Gannet.Core.Networking;
using Gannet.Core.Schedules;
using Gannet.Core.Security;
using Gannet.Core.SoakHarness;
using Gannet.Core.SpeedGraph;
using Gannet.Core.ToastPreferences;
using Gannet.Core.ToolbarResponsive;
using Gannet.Core.Ui;
using Gannet.Shell.Controls;

namespace Gannet.Shell;

public partial class MainWindow : Window
{
    private static readonly IntegrityVerifier StagedFileFinalizer = new(new SafeFileGuard(), new MotwWriter());
    internal readonly AppSettings _settings;
    private readonly DownloadManager _manager;
    // TASK 0.72: read-only Observer/Journal bridge (records lifecycle events).
    private ObserverService? _observer;
    // TASK 0.73: Smart Magnet Resolver stack (Gate-routed, disposable-profile scoped).
    private ResolverService? _resolver;
    // TASK 0.74: per-torrent override stack (F8).
    private OverrideService? _overrides;
    // TASK 0.75: conflict detection linter (F10).
    private LinterService? _linter;
    // TASK 0.76: torrent doctor (F1).
    private DoctorService? _doctor;
    // TASK 0.77: intelligent download queue (F5).
    private QueueService? _queue;
    // TASK 0.78: live engine settings (F14).
    private SettingsService? _liveSettings;
    // TASK 0.96 (F26): per-row PropertyChanged("SpeedText") subscriptions, kept
    // so they can be detached when a row is removed. Event-driven only — no
    // DispatcherTimer and no periodic read of SpeedText anywhere.
    private readonly Dictionary<DownloadRow, PropertyChangedEventHandler> _speedGraphRowHandlers = new();
    private Gannet.Shell.Views.SpeedGraphPanel? _speedGraphPanel;
    // TASK 0.97 (F27 / PANEL-TOAST): the NEW toast preference panel. No existing
    // UI state or AutomationId is rebound (AT-13).
    private Gannet.Shell.Views.ToastPreferencesPanel? _toastPreferencesPanel;
    // TASK 0.98 (F28 / PANEL-SOAK): the NEW bounded final-soak panel. No existing
    // UI state or AutomationId is rebound (AT-13).
    private Gannet.Shell.Views.SoakPanel? _soakPanel;
    private readonly Gannet.Shell.WatchFolderController _watchFolderController;
    private volatile bool _torrentsReady = true;
    // TASK 0.65: "the startup pass is finished" is a separate fact from
    // "every legacy row reconciled". A finished pass that quarantined old rows
    // must never block a new user-submitted magnet/.torrent.
    private volatile bool _torrentRecoveryPassFinished;
    private volatile bool _torrentRecoveryEngineAvailable = true;
    private System.Threading.Tasks.Task<EngineRecoveryReport>? _torrentRecovery;
    private readonly DispatcherTimer _refreshTimer;
    private readonly System.ComponentModel.ICollectionView _view;
    // One flat navigation tag drives the list: "All", a category name, or
    // "Q:<lane>" for a queue. Status is an independent segment filter.
    private string _categoryFilter = "All";
    private string _statusFilter = "All";
    private bool _suppressNavSelection;
    private List<NavigationItem> _categoryNav = new();
    private List<NavigationItem> _queueNav = new();
    private TrayIconService? _tray;
    private DropTargetWindow? _dropTarget;
    private TipOfTheDayDialog? _tipDialog;
    internal bool _bypassCloseToTray;
    private bool _closeFromMainCaption;
    internal bool _bypassExitPrompt;
    private bool _windowHiddenToTray;
    private bool _backgroundStartupHidden;
    private bool _deferredWelcomeSheet;
    private bool _deferredDropTarget;
    private bool _startupDownloadIntake;
    private readonly WindowCoordinator _windows = new();
    private readonly Dictionary<DownloadRow, PropertiesDialog> _propertiesDialogs = new();
    // Rows whose cancel was requested with file disposal attached: remember
    // the requested mode until the row reaches a terminal state, then delete
    // per the 3-choice mode (TASK 0.55 / Feature F14).
    private readonly Dictionary<DownloadRow, Gannet.Core.Engine.RowDeleteCleanupMode> _cancelDispose = new();
    private readonly Dictionary<DownloadRow, DateTime> _pendingCancelCleanup = new();
    private readonly HashSet<DownloadRow> _pendingDeletePartial = new();
    // The row whose ⋯ button (or right-click) opened the menu. Kept apart from
    // SelectedItem so a multi-selection survives a right-click on a member.
    private DownloadRow? _rowMenuRow;
    // The ⋯ button that should anchor the next row popover. A right-click
    // anywhere on the row still opens the menu under the row's own trigger.
    private FrameworkElement? _rowMenuAnchor;
    private DateTime _runStartedUtc = DateTime.UtcNow;
    // Grabber projects waiting for the debounced offline-link pass after a
    // completed page download. A batch completion restarts the timer so the
    // pages are rewritten once, after the last row settles.
    private readonly HashSet<string> _pendingOfflineProjects = new(StringComparer.OrdinalIgnoreCase);
    private readonly DispatcherTimer _offlineRewriteTimer;
    // In-canvas temporal matrix state. The week always starts on Monday.
    private readonly DispatcherTimer _scheduleClockTimer;
    // TASK 0.52 (Feature F11 / B3): Speed schedule (one-minute evaluation) timer.
    private readonly DispatcherTimer _speedScheduleTimer = null!;
    private readonly Gannet.Core.Engine.TorrentSpeedScheduleController _speedSchedule = new();
    private bool _speedScheduleStartupEvalDone;
    private bool _speedScheduleTickRunning;
    private DateTime _scheduleWeekStart = WeekStartFor(DateTime.Today);
    private bool _scheduleViewActive;
    private readonly HashSet<string> _scheduleHiddenLanes = new(StringComparer.Ordinal);
    private string? _scheduleHighlightKey;
    private bool _suppressScheduleQueueNavSelection;
    private Visibility _categoryViewWasVisible = Visibility.Visible;
    private Visibility _queueViewWasVisible = Visibility.Visible;
    private DateTime _dragCreateStart;
    private DateTime _dragCreateEnd;
    private DateTime _paintedSlotStart;
    private DateTime _paintedSlotEnd;
    private bool _suppressSpeedEvent;
    // One modeless Grabber window per project, keyed by project id.
    private readonly Dictionary<string, GrabberDialog> _grabberWindows = new(StringComparer.OrdinalIgnoreCase);
    // WP-M3b: live Core power/scheduler wiring — WM_POWERBROADCAST wake hook,
    // 60 s cancellable countdown overlay and calm startup/missed-run banners.
    private HwndSource? _powerHwndSource;
    private Views.PowerActionCountdownWindow? _powerCountdownWindow;
    private bool _powerCountdownAlertShown;
    private QrFileShareServer? _qrFileShareServer;
    private bool DialogUiEnabled => !_backgroundStartupHidden && (!App.SmokeMode || App.DialogSmoke);

    public MainWindow()
    {
        InitializeComponent();
        _settings = AppSettings.Load();
        // Placeholder text and every runtime-built string follow the active
        // locale; the language picker raises LanguageChanged so an open window
        // re-renders without a restart.
        SearchBox.Tag = Strings.Get("search-placeholder");
        Strings.LanguageChanged += OnUiLanguageChanged;
        RestoreWindowPlacement();
        CategoryTaxonomy.SetUserCategories(_settings.CategoryTree);
        _manager = new DownloadManager(() => _settings, Persist, s => s.Save(), allowEmpty => Persist(allowEmpty));
        _manager.TorrentSwarmTelemetryChanged += OnTorrentSwarmTelemetryChanged;
        // TASK 0.59 (Feature F18 / C3): watch folder for .torrent files.
        // Reads saved settings live; Reconfigured at the end of OnLoaded
        // (after store restore) and on every SettingsDialog save.
        _watchFolderController = new Gannet.Shell.WatchFolderController(_manager, () => _settings, Dispatcher);
        // TASK 0.42 (Feature F1 / A1): the engine spawns lazily with the current
        // profile's startup settings; register them before the first spawn so
        // the running engine is byte-identical to the snapshot the settings
        // surface diffs against.
        SharedAria2Engine.RecordStartupSettings(_settings.Torrents);
        // TASK 0.57 (Feature F16 / C1, spec - "Separate Torrent Engine Process"):
        // TEST-MODE-ONLY hook for live verification: with
        // Gannet_TEST_HTTP_ENGINE_ON_START=1 the HTTP engine spawns eagerly
        // right after the torrent engine's startup settings register, so a
        // disposable test run can exercise both engine slots side by side.
        // Inert in production (never a spawn path there) and inert in test
        // mode without the env var.
        if (Gannet.Core.Engine.ProfileRoot.TestModeEnabled
            && string.Equals(Environment.GetEnvironmentVariable("Gannet_TEST_HTTP_ENGINE_ON_START"), "1", StringComparison.Ordinal))
        {
            try
            {
                _ = SharedAria2Engine.EnsureHttpEngineStartedAsync();
                try { DownloadStore.Audit("engine-test-hook: role=http on-start hook fired env-var=Gannet_TEST_HTTP_ENGINE_ON_START"); } catch { }
            }
            catch { }
        }

        // TASK 0.57 (Feature F16 / C1): second, independent TEST-MODE-ONLY
        // restart hook. Gannet_TEST_ENGINE_RESTART_ON_START=torrent|http
        // makes BOTH engines spawn eagerly at startup (so the independence
        // proof has both lanes alive), then restarts exactly that slot. The
        // spec's v2 gate: pid_before/pid_after differ for the restarted role
        // only. Inert in production; inert without the env var.
        var restartLane = Environment.GetEnvironmentVariable("Gannet_TEST_ENGINE_RESTART_ON_START");
        if (Gannet.Core.Engine.ProfileRoot.TestModeEnabled
            && (restartLane == "torrent" || restartLane == "http"))
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    // Spawn both slots deterministically so independence can be proven.
                    try
                    {
                        await Task.WhenAll(
                            SharedAria2Engine.EnsureHttpEngineStartedAsync(),
                            SharedAria2Engine.GetAsync(Gannet.Core.Engine.Aria2EngineRole.Torrent))
                            .ConfigureAwait(false);
                    }
                    catch { }
                    await Task.Delay(1500).ConfigureAwait(false); // let the engines warm up
                    if (restartLane == "torrent")
                    {
                        await SharedAria2Engine.RestartTorrentEngineAsync("test-hook").ConfigureAwait(false);
                    }
                    else
                    {
                        await SharedAria2Engine.RestartHttpEngineAsync("test-hook").ConfigureAwait(false);
                    }
                    try { DownloadStore.Audit($"engine-test-hook: role={restartLane} restart-on-start hook fired"); } catch { }
                }
                catch (Exception ex) { try { DownloadStore.Audit($"engine-test-hook: role={restartLane} error={ex.Message}"); } catch { } }
            });
        }
        _view = System.Windows.Data.CollectionViewSource.GetDefaultView(_manager.Rows);
        _view.Filter = FilterRows;
        Downloads.ItemsSource = _view;
        var savedSort = _settings.TableLayout.SortId;
        if (TableColumns.Any(c => string.Equals(c.Id, savedSort, StringComparison.OrdinalIgnoreCase)))
        {
            _tableSort = (savedSort!, _settings.TableLayout.SortAsc);
        }
        ApplyTableLayout();
        ApplyTableSort();
        InitializeQueueScheduler();
        InitializeGrabberScheduler();
        _completionActions = new CompletionActionDispatcher(
            Dispatcher,
            _manager,
            ShowCompleteDialogHandler,
            CheckShutdownOnCompletionHandler,
            QueueGrabberOfflineRewriteHandler,
            RegisterQuotaBytesHandler,
            InvokeCompletionExtrasHandler,
            InvokeAfterDownloadOpenHandler);
        _completionActions.Start();
        RebuildTree();
        _refreshTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
        _refreshTimer.Tick += OnRefreshTick;
        _offlineRewriteTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1.5) };
        _offlineRewriteTimer.Tick += OnOfflineRewriteTick;
        _scheduleClockTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(30) };
        _scheduleClockTimer.Tick += (_, _) =>
        {
            if (_scheduleViewActive) ScheduleGrid.Now = DateTime.Now;
        };
        _scheduleClockTimer.Start();
        // TASK 0.52 (Feature F11 / B3): one-minute Speed schedule evaluation
        // timer (Page 16). Evaluates the local-time window, flips the status
        // chip and pushes the overall pair only when it changed.
        _speedScheduleTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(1) };
        _speedScheduleTimer.Tick += (_, _) => _ = OnSpeedScheduleTickAsync("timer-tick");
        _speedScheduleTimer.Start();
        ScheduleGrid.BlockClicked += OnScheduleBlockClicked;
        ScheduleGrid.CreateRequested += OnScheduleCreateRequested;
        ScheduleGrid.BlockMoved += OnScheduleBlockMoved;
        ScheduleGrid.BlockMenuAction += OnScheduleBlockMenuAction;
        ScheduleGrid.BlockDeleteRequested += OnScheduleBlockDeleteRequested;
        ScheduleGrid.PaintedSlotsChanged += OnSchedulePaintedSlotsChanged;
        ScheduleGrid.PaintedSlotClicked += OnPaintedSlotClicked;
        PreviewKeyDown += OnWindowKeyDown;
        SizeChanged += OnWindowSizeChanged;
        // TASK 0.95 (F17 / AD-95-01): the ONLY new adaptation trigger. The handler
        // calls the EXISTING UpdateHeaderResponsiveLayout/ApplyToolbar path — no
        // new layout engine, no theme engine, no polling loop (G1/G2/G11).
        DpiChanged += OnWindowDpiChanged;
        ClipboardCapturePopup.SiteExcludedHook = host =>
        {
            if (!_settings.CaptureRules.ExcludedSites.Contains(host, StringComparer.OrdinalIgnoreCase))
            {
                _settings.CaptureRules.ExcludedSites.Add(host);
                _settings.Save();
            }
            ShowToast($"Excluded {host} from clipboard capture", "🚫");
        };
        InitTray();
        if (App.BackgroundLaunch)
        {
            _backgroundStartupHidden = true;
            _windowHiddenToTray = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            WindowState = System.Windows.WindowState.Minimized;
        }
        if (_settings.DropTargetVisible)
        {
            if (_backgroundStartupHidden) _deferredDropTarget = true;
            else Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, ShowDropTarget);
        }
    }

    // Durable completion outbox + dispatcher for torrent completion actions.
    // Started during window construction; rows enqueue intents at payload
    // completion and the dispatcher executes them on the UI thread.
    private CompletionActionDispatcher? _completionActions;

    private static bool IsTorrentLifecycleRow(DownloadRow row) => CancelConfirmationPolicy.IsTorrent(row);

    private void OnUiLanguageChanged()
    {
        SearchBox.Tag = Strings.Get("search-placeholder");
        // Tool cards are built in code, so they need an explicit rebuild when
        // the locale changes; XAML surfaces update through DynamicResource.
        BuildToolsPage();
        foreach (var row in _manager.Rows) row.RefreshUi();
        RebuildTree();
        UpdateSortLabel();
        UpdateViewState();
        UpdateStatusSummary();
        // The browser-integration summary is also set imperatively (XAML uses a
        // placeholder), so without this the footer kept the previous language
        // until the next integration event.
        UpdateIntegrationStatus();
        if (_scheduleViewActive) RefreshScheduleView();
    }

    // --- Tray (M13) ---------------------------------------------------------
    // Shell notification-area icon with a context menu; the "close to tray"
    // setting keeps Gannet running when the main window closes. The icon is
    // drawn at runtime (dark disc + green arrow) so no asset is shipped.
    private void InitTray()
    {
        _tray = new TrayIconService(_settings.DropTargetVisible, _settings.CloseToTray, !ThemeManager.IsDark(_settings.AppearanceTheme));
        _tray.ShowRequested += ShowFromTray;
        _tray.QuitRequested += () => QuitApp(force: false);
        _tray.DropTargetToggled += ToggleDropTarget;
        _tray.CloseToTrayToggled += value =>
        {
            _settings.CloseToTray = value;
            _settings.Save();
        };
    }

    internal void ShowFromTray()
    {
        _backgroundStartupHidden = false;
        _windowHiddenToTray = false;
        if (!ShowInTaskbar) ShowInTaskbar = true;
        Show();
        if (WindowState == System.Windows.WindowState.Minimized) WindowState = System.Windows.WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
        if (_deferredWelcomeSheet)
        {
            _deferredWelcomeSheet = false;
            ShowWelcomeSheet();
        }
        if (_deferredDropTarget)
        {
            _deferredDropTarget = false;
            ShowDropTarget();
        }
        (System.Windows.Application.Current as App)?.PresentPendingCrashReport();
    }

    internal void QuitApp(bool force)
    {
        _bypassCloseToTray = true;
        if (force) _bypassExitPrompt = true;
        Close();
    }

    // --- Floating drop basket (M13) ----------------------------------------
    // Always-on-top mini window; drags fall through to the SAME offer path as
    // main-list drops (OfferDroppedData), so it adds no second intake logic.
    internal void ToggleDropTarget(bool show)
    {
        _settings.DropTargetVisible = show;
        _settings.Save();
        if (show) ShowDropTarget(); else HideDropTarget();
    }

    private void ShowDropTarget()
    {
        if (_dropTarget is null) _dropTarget = new DropTargetWindow(this) { WindowStartupLocation = System.Windows.WindowStartupLocation.CenterScreen };
        _dropTarget.Show();
        _tray?.SetDropTargetChecked(true);
    }

    private void HideDropTarget()
    {
        _dropTarget?.Hide();
        _tray?.SetDropTargetChecked(false);
    }

    // Task table (independent design of the orderable/idle main list):
    // every column has an id; order, visibility and widths persist in
    // settings.json; header clicks sort by that column's model value.
    private static readonly (string Id, string Header, double Width, string Binding)[] TableColumns =
    {
        ("file", "File Name", 149, nameof(DownloadRow.FileNameText)),
        ("queue", "Q", 20, nameof(DownloadRow.QueueText)),
        ("size", "Size", 75, nameof(DownloadRow.SizeText)),
        ("status", "Status", 65, nameof(DownloadRow.StatusText)),
        ("left", "Time left", 75, nameof(DownloadRow.TimeLeftText)),
        ("speed", "Transfer rate", 95, nameof(DownloadRow.SpeedText)),
        ("lastatt", "Last Try Date", 65, nameof(DownloadRow.LastAttemptText)),
        ("desc", "Description", 200, nameof(DownloadRow.DescriptionText)),
        ("progress", "Progress", 80, nameof(DownloadRow.PercentText)),
        ("cat", "Category", 80, nameof(DownloadRow.CategoryText)),
        ("conns", "Connections", 100, nameof(DownloadRow.ConnectionsText)),
        ("savepath", "Save path", 220, nameof(DownloadRow.SavePathText)),
        ("referrer", "Referrer", 180, nameof(DownloadRow.ReferrerText)),
        ("parent", "Parent page", 180, nameof(DownloadRow.ParentText))
    };

    private (string Id, bool Asc)? _tableSort;
    internal static readonly string[] TableColumnIds = TableColumns.Select(c => c.Id).ToArray();
    internal static readonly Dictionary<string, string> TableColumnTitles =
        TableColumns.ToDictionary(c => c.Id, c => c.Header);

    // Composite rows own the visual layout; the old column order/hidden/width
    // model remains persisted so imports and the table smoke harness keep
    // working, but it no longer builds a GridView.
    private void ApplyTableLayout()
    {
        Downloads.View = null;
        UpdateSortLabel();
    }

    private bool IsColumnVisible(string id)
        => !_settings.TableLayout.Hidden.Contains(id, StringComparer.OrdinalIgnoreCase);

    private void AutoFitColumn(string id)
    {
        var spec = TableColumns.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));
        if (string.IsNullOrEmpty(spec.Binding)) return;
        var widest = 0.0;
        foreach (var row in _manager.Rows)
        {
            var text = typeof(DownloadRow).GetProperty(spec.Binding)?.GetValue(row)?.ToString();
            widest = Math.Max(widest, MeasureTextWidth(text));
        }
        if (string.Equals(spec.Id, "file", StringComparison.OrdinalIgnoreCase)) widest += 20;
        var headerWidth = MeasureTextWidth(spec.Header);
        var width = Math.Clamp(Math.Max(widest, headerWidth) + 28, 24, 900);
        _settings.TableLayout.Widths[spec.Id] = width;
        _settings.Save();
    }

    private double MeasureTextWidth(string? text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        var typeface = new System.Windows.Media.Typeface(
            Downloads.FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        var formatted = new System.Windows.Media.FormattedText(
            text,
            System.Globalization.CultureInfo.CurrentCulture,
            System.Windows.FlowDirection.LeftToRight,
            typeface,
            Math.Max(Downloads.FontSize, 10),
            System.Windows.Media.Brushes.Black,
            System.Windows.Media.VisualTreeHelper.GetDpi(Downloads).PixelsPerDip);
        return formatted.WidthIncludingTrailingWhitespace;
    }

    private static string SortLabel(string? id) => id switch
    {
        "file" => Strings.Get("file-name"),
        "size" => Strings.Get("size"),
        "speed" => Strings.Get("transfer-rate"),
        "progress" => Strings.Get("progress"),
        "status" => Strings.Get("status"),
        "lastatt" => Strings.Get("last-try"),
        _ => Strings.Get("default")
    };

    private readonly Dictionary<string, (string Id, bool Asc)> _sortPerCategory = new(StringComparer.OrdinalIgnoreCase);

    private void UpdateSortLabel()
    {
        if (SortButtonLabel is null) return;
        var id = _tableSort?.Id;
        SortButtonLabel.Text = _tableSort is { } sort
            ? $"{SortLabel(id)} {(sort.Asc ? "\u2191" : "\u2193")}"
            : Strings.Get("default");

        if (SortButton is not null)
        {
            SortButton.ToolTip = _tableSort is { } s
                ? $"Sorted by {SortLabel(s.Id)} ({(s.Asc ? "ascending" : "descending")})"
                : Strings.Get("sort-downloads");
        }

        // Update table column header sort indicators
        UpdateSortIndicator(SortIndicator_file, "file", id, _tableSort?.Asc);
        UpdateSortIndicator(SortIndicator_status, "status", id, _tableSort?.Asc);
        UpdateSortIndicator(SortIndicator_size, "size", id, _tableSort?.Asc);
        UpdateSortIndicator(SortIndicator_speed, "speed", id, _tableSort?.Asc);
        UpdateSortIndicator(SortIndicator_lastatt, "lastatt", id, _tableSort?.Asc);

        if (SortButton?.ContextMenu is not { } menu) return;
        foreach (var item in menu.Items.OfType<MenuItem>())
        {
            if (item.Tag is not string tag) continue;
            item.IsChecked = tag == "none" ? _tableSort is null
                : string.Equals(tag, id, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static void UpdateSortIndicator(TextBlock? indicator, string colId, string? activeId, bool? asc)
    {
        if (indicator is null) return;
        if (string.Equals(colId, activeId, StringComparison.OrdinalIgnoreCase) && asc.HasValue)
        {
            indicator.Text = asc.Value ? "▲" : "▼";
            indicator.Visibility = Visibility.Visible;
        }
        else
        {
            indicator.Visibility = Visibility.Collapsed;
        }
    }

    private void OnColumnHeaderClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string colId) return;
        var asc = true;
        if (_tableSort is { } current && string.Equals(current.Id, colId, StringComparison.OrdinalIgnoreCase))
        {
            asc = !current.Asc;
        }
        _tableSort = (colId, asc);
        if (!string.IsNullOrEmpty(_categoryFilter))
        {
            _sortPerCategory[_categoryFilter] = _tableSort.Value;
        }
        ApplyTableSort();
    }

    internal void ApplyTableSort()
    {
        if (_view is not System.Windows.Data.ListCollectionView lcv) return;
        if (_tableSort is not { } sort)
        {
            lcv.CustomSort = null;
        }
        else
        {
            lcv.CustomSort = new TableSortComparer(sort.Id, sort.Asc);
        }
        _settings.TableLayout.SortId = _tableSort?.Id;
        _settings.TableLayout.SortAsc = _tableSort?.Asc ?? true;
        _settings.Save();
        UpdateSortLabel();
    }

    private sealed class TableSortComparer : System.Collections.IComparer
    {
        private readonly string _id;
        private readonly bool _asc;
        public TableSortComparer(string id, bool asc) { _id = id; _asc = asc; }
        public int Compare(object? x, object? y)
        {
            if (x is not DownloadRow a || y is not DownloadRow b) return 0;
            var result = _id switch
            {
                "file" => string.Compare(a.FileNameText, b.FileNameText, StringComparison.OrdinalIgnoreCase),
                "cat" => string.Compare(a.Category, b.Category, StringComparison.OrdinalIgnoreCase),
                "desc" => string.Compare(a.DescriptionText, b.DescriptionText, StringComparison.OrdinalIgnoreCase),
                "status" => ((int)a.State).CompareTo((int)b.State),
                "queue" => string.Compare(a.QueueText, b.QueueText, StringComparison.Ordinal),
                "size" => a.TotalSize.CompareTo(b.TotalSize),
                "progress" => a.Percent.CompareTo(b.Percent),
                "left" => a.Remaining.CompareTo(b.Remaining),
                "speed" => string.Compare(a.SpeedText, b.SpeedText, StringComparison.OrdinalIgnoreCase),
                "conns" => a.Connections.CompareTo(b.Connections),
                "lastatt" => (a.LastAttemptUtc ?? DateTime.MinValue).CompareTo(b.LastAttemptUtc ?? DateTime.MinValue),
                "savepath" => string.Compare(a.TargetPath, b.TargetPath, StringComparison.OrdinalIgnoreCase),
                "referrer" => string.Compare(a.Referrer, b.Referrer, StringComparison.OrdinalIgnoreCase),
                "parent" => string.Compare(a.ParentUrl, b.ParentUrl, StringComparison.OrdinalIgnoreCase),
                _ => 0
            };
            return _asc ? result : -result;
        }
    }

    private static readonly HashSet<string> ReservedCategoryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Grabber",
        "All Categories",
        "Grabber Projects"
    };

    private bool _rebuildingTree;

    internal static List<NavigationItem> BuildCategoryNavItems(AppSettings settings, IEnumerable<string?> rowCategories)
    {
        var categories = new List<NavigationItem>
        {
            CreateNavItem(Strings.Get("all-categories"), "All", CategoryGlyphs.All, CategoryGlyphs.AccentFor("All")),
            CreateNavItem("General", "General", CategoryGlyphs.Custom, "#9CA3AF"),
            CreateNavItem(Strings.Get("nav-compressed"), "Compressed", CategoryGlyphs.Compressed, CategoryGlyphs.AccentFor("Compressed")),
            CreateNavItem(Strings.Get("nav-documents"), "Documents", CategoryGlyphs.Documents, CategoryGlyphs.AccentFor("Documents")),
            CreateNavItem(Strings.Get("nav-music"), "Music", CategoryGlyphs.Audio, CategoryGlyphs.AccentFor("Music")),
            CreateNavItem(Strings.Get("nav-video"), "Video", CategoryGlyphs.Videos, CategoryGlyphs.AccentFor("Video")),
            CreateNavItem(Strings.Get("nav-programs"), "Programs", CategoryGlyphs.Installers, CategoryGlyphs.AccentFor("Programs"))
        };

        var extraCategories = new HashSet<string>(
            settings.LibraryAdditionalCategories ?? [], StringComparer.OrdinalIgnoreCase);

        var usedCategoryNames = new HashSet<string>(
            categories.Select(c => c.Tag), StringComparer.OrdinalIgnoreCase);
        usedCategoryNames.UnionWith(ReservedCategoryNames);

        foreach (var category in settings.CategoryTree)
        {
            var name = category.Name?.Trim();
            if (string.IsNullOrEmpty(name) || name.StartsWith("Q:", StringComparison.OrdinalIgnoreCase)) continue;
            if (!extraCategories.Contains(name)) continue;
            if (!usedCategoryNames.Add(name)) continue;
            categories.Add(CreateNavItem(name, name, CategoryGlyphs.Custom, "#9CA3AF"));
        }

        // Include any category actively present in existing rows so they remain reachable in rail
        foreach (var rowCategory in rowCategories)
        {
            var cat = rowCategory?.Trim();
            if (string.IsNullOrEmpty(cat)) continue;
            if (usedCategoryNames.Add(cat))
            {
                var glyph = CategoryGlyphs.For(cat);
                var accent = CategoryGlyphs.AccentFor(cat);
                categories.Add(CreateNavItem(cat, cat, glyph, accent));
            }
        }

        return categories;
    }

    // The left rail is two flat lists backed by one model: library categories
    // above the divider and queue lanes below it. RebuildTree refreshes the
    // counts/context menus while preserving whichever lane was selected.
    private void RebuildTree()
    {
        _rebuildingTree = true;
        try
        {
        var previousTag = _categoryFilter;

        var categories = BuildCategoryNavItems(_settings, _manager.Rows.Select(r => r.Category));

        var extraCategories = new HashSet<string>(
            _settings.LibraryAdditionalCategories ?? [], StringComparer.OrdinalIgnoreCase);

        if (extraCategories.Contains("Grabber Projects"))
        {
            categories.Add(CreateGrabberHeaderItem());
            foreach (var project in _settings.GrabberProjects
                         .Where(project => !string.IsNullOrWhiteSpace(project.Id))
                         .OrderBy(project => project.Name, StringComparer.OrdinalIgnoreCase))
            {
                categories.Add(CreateGrabberProjectItem(project));
            }
        }

        var queues = BuildQueueNavItems(_settings, BuildQueueContextMenu);

        _categoryNav = categories;
        _queueNav = queues;

        _suppressNavSelection = true;
        try
        {
            CategoryView.ItemsSource = categories;
            QueueView.ItemsSource = queues;

            var queueItem = queues.FirstOrDefault(i =>
                string.Equals(i.Tag, previousTag, StringComparison.OrdinalIgnoreCase));
            if (queueItem is { })
            {
                QueueView.SelectedItem = queueItem;
                CategoryView.SelectedIndex = -1;
                _categoryFilter = queueItem.Tag;
            }
            else
            {
                var categoryItem = categories.FirstOrDefault(i =>
                    string.Equals(i.Tag, previousTag, StringComparison.OrdinalIgnoreCase)) ?? categories[0];
                CategoryView.SelectedItem = categoryItem;
                QueueView.SelectedIndex = -1;
                _categoryFilter = categoryItem.Tag;
            }
        }
        finally
        {
            _suppressNavSelection = false;
        }

        UpdateNavigationCounts();
        if (IsLoaded) UpdateViewState();
        }
        finally
        {
            _rebuildingTree = false;
        }
    }

    private static NavigationItem CreateNavItem(string label, string tag, string iconData, string accent)
        => new()
        {
            Label = label,
            Tag = tag,
            IconData = iconData,
            Accent = accent,
            AutomationName = label
        };

    private NavigationItem CreateGrabberHeaderItem()
    {
        var menu = new ContextMenu();
        var create = new MenuItem { Header = Strings.Get("new-grabber-project") };
        create.Click += (_, _) => NewGrabberProjectInteractive();
        menu.Items.Add(create);

        return new NavigationItem
        {
            Label = Strings.Get("grabber-projects"),
            Tag = "Grabber",
            IconData = CategoryGlyphs.Grabber,
            Accent = CategoryGlyphs.AccentFor("Grabber"),
            ContextMenu = menu,
            AutomationName = "Grabber projects"
        };
    }

    private NavigationItem CreateGrabberProjectItem(GrabberProject project) => new()
    {
        Label = string.IsNullOrWhiteSpace(project.Name) ? "Grabber project" : project.Name,
        Tag = "G:" + project.Id,
        IconData = CategoryGlyphs.Grabber,
        Accent = "#0891B2",
        IsProject = true,
        ProjectId = project.Id,
        ItemMargin = new Thickness(18, 0, 0, 0),
        ContextMenu = BuildGrabberProjectContextMenu(project),
        AutomationName = $"Grabber project {project.Name}"
    };

    private ContextMenu BuildGrabberProjectContextMenu(GrabberProject project)
    {
        var menu = new ContextMenu();
        var open = new MenuItem { Header = "Open" };
        open.Click += (_, _) => OpenGrabberProject(project, startNow: false);
        var explore = new MenuItem { Header = "Explore now" };
        explore.Click += (_, _) => OpenGrabberProject(project, startNow: true);
        var schedule = new MenuItem { Header = "Schedule…" };
        schedule.Click += (_, _) => ScheduleGrabberProject(project);
        var stopSchedule = new MenuItem { Header = "Stop scheduled run" };
        stopSchedule.Click += (_, _) => StopGrabberSchedule(project);
        var delete = new MenuItem { Header = "Delete project" };
        delete.Click += (_, _) => DeleteGrabberProject(project);
        var create = new MenuItem { Header = "New Grabber project…" };
        create.Click += (_, _) => NewGrabberProjectInteractive();
        menu.Items.Add(open);
        menu.Items.Add(explore);
        menu.Items.Add(schedule);
        menu.Items.Add(stopSchedule);
        menu.Items.Add(new Separator());
        menu.Items.Add(create);
        menu.Items.Add(delete);
        return menu;
    }

    internal static List<NavigationItem> BuildQueueNavItems(
        AppSettings settings, Func<string, ContextMenu?>? contextMenuFactory = null)
    {
        var queues = new List<NavigationItem>
        {
            CreateQueueNavItem(QueueNames.MainQueueName, QueueNames.MainQueueKey, sync: false, contextMenuFactory),
            CreateQueueNavItem(QueueNames.SyncQueueName, QueueNames.SyncQueueKey, sync: true, contextMenuFactory)
        };
        var seenCustom = new HashSet<string>(StringComparer.Ordinal);
        foreach (var def in settings.Queues)
        {
            if (string.IsNullOrWhiteSpace(def.Name)) continue;
            var key = QueueNames.NormalizeKey(def.Name);
            if (QueueNames.IsMainQueue(key) || QueueNames.IsSyncQueue(key)) continue;
            if (!seenCustom.Add(key)) continue;
            queues.Add(CreateQueueNavItem(QueueDisplayName(key), key, def.IsPeriodic, contextMenuFactory));
        }
        return queues;
    }

    internal static NavigationItem CreateQueueNavItem(
        string label, string lane, bool sync, Func<string, ContextMenu?>? contextMenuFactory = null)
        => new()
        {
            Label = label,
            Tag = "Q:" + lane,
            IconData = sync ? CategoryGlyphs.Sync : CategoryGlyphs.Queue,
            Accent = sync ? "#06B6D4" : "#F59E0B",
            IsQueue = true,
            QueueName = lane,
            IsSync = sync,
            ContextMenu = contextMenuFactory?.Invoke(lane),
            AutomationName = label
        };

    private ContextMenu BuildQueueContextMenu(string queueName)
    {
        var menu = new ContextMenu();
        var start = new MenuItem { Header = "Start queue" };
        start.Click += (_, _) => StartQueueNow(queueName);
        var stop = new MenuItem { Header = "Stop queue" };
        stop.Click += (_, _) => StopQueueNow(queueName, manual: true);
        var edit = new MenuItem { Header = "Scheduler..." };
        edit.Click += (_, _) => OpenQueueScheduler(queueName);
        var duplicate = new MenuItem { Header = "Duplicate queue" };
        duplicate.Click += (_, _) => DuplicateQueue(queueName);
        // Built-in lanes are not deletable: Main is the fallback lane, and the
        // Synchronization queue is re-seeded on startup, so a delete action
        // here would either strand rows or look like a no-op.
        var delete = new MenuItem
        {
            Header = "Delete queue",
            IsEnabled = !QueueNames.IsMainQueue(queueName) && !QueueNames.IsSyncQueue(queueName)
        };
        delete.Click += (_, _) => DeleteQueue(queueName);
        var neu = new MenuItem { Header = "New queue..." };
        neu.Click += (_, _) => NewQueueInteractive();
        menu.Items.Add(start);
        menu.Items.Add(stop);
        menu.Items.Add(new Separator());
        menu.Items.Add(edit);
        menu.Items.Add(duplicate);
        menu.Items.Add(delete);
        menu.Items.Add(new Separator());
        menu.Items.Add(neu);
        return menu;
    }

    private void NewQueueInteractive()
    {
        var dialog = new QueueNameDialog { Owner = this };
        if (dialog.ShowDialog() != true) return;
        if (!EnsureQueue(dialog.QueueName)) return;
        RebuildTree();
    }

    private void DuplicateQueue(string queueName)
    {
        var source = FindQueueDefinition(queueName);
        if (source is null) return;
        var copy = source.Clone();
        copy.Name = UniqueQueueName(QueueNames.IsMainQueue(queueName)
            ? $"{QueueNames.MainQueueName} copy"
            : $"{QueueDisplayName(queueName)} copy");
        copy.LastStartDay = "";
        _settings.Queues.Add(copy);
        _settings.NamedQueues.Add(copy.Name);
        _settings.Save();
        RebuildTree();
    }

    private string UniqueQueueName(string baseName)
    {
        var name = baseName.Trim();
        if (name.Length == 0) name = "New queue";
        var candidate = name;
        var n = 2;
        while (_settings.Queues.Any(q => string.Equals(q.Name, candidate, StringComparison.Ordinal)))
        {
            candidate = $"{name} ({n++})";
        }
        return candidate;
    }

    private void DeleteQueue(string queueName)
    {
        if (QueueNames.IsMainQueue(queueName) || QueueNames.IsSyncQueue(queueName)) return;
        var rows = _manager.Rows.Where(r => string.Equals(QueueNames.NormalizeKey(r.Queue), QueueNames.NormalizeKey(queueName), StringComparison.Ordinal)).ToList();
        var displayName = QueueDisplayName(queueName);

        if (!App.SmokeMode)
        {
            var prompt = new ConfirmPromptDialog(
                "Delete Queue",
                $"Are you sure you want to delete queue '{displayName}'?",
                $"Downloads in this queue ({rows.Count}) will be moved to the '{QueueNames.MainQueueName}' queue.",
                confirmText: "Delete Queue",
                cancelText: "Cancel",
                isDestructive: true
            ) { Owner = this };

            if (prompt.ShowDialog() != true) return;
        }

        StopQueueNow(queueName, manual: true);
        if (rows.Count > 0) _manager.SetQueue(rows, QueueNames.MainQueueKey);
        _settings.Queues.RemoveAll(q => string.Equals(q.Name, queueName, StringComparison.Ordinal));
        _settings.NamedQueues.RemoveAll(n => string.Equals(n, queueName, StringComparison.Ordinal));
        _queueRuntime.Remove(queueName);
        _settings.Save();
        RebuildTree();
        StatusLine.Text = $"Deleted queue '{displayName}'. Rows moved to {QueueNames.MainQueueName}.";

        var oldRows = rows.ToList();
        ShowUndoToast($"Deleted queue '{displayName}'", "📁", () =>
        {
            if (!_settings.Queues.Any(q => string.Equals(q.Name, queueName, StringComparison.OrdinalIgnoreCase)))
            {
                _settings.Queues.Add(new QueueDefinition { Name = queueName });
                _settings.NamedQueues.Add(queueName);
                _settings.Save();
            }
            if (oldRows.Count > 0) _manager.SetQueue(oldRows, queueName);
            RebuildTree();
            StatusLine.Text = $"Restored queue '{displayName}'.";
        });
    }

    internal static string CategoryCountKey(string? rowCategory)
        => string.IsNullOrWhiteSpace(rowCategory) ? "General" : rowCategory.Trim();

    internal static bool CategoryFilterMatches(string? filter, string? rowCategory)
        => !string.IsNullOrWhiteSpace(filter)
           && string.Equals(CategoryCountKey(rowCategory), filter.Trim(), StringComparison.OrdinalIgnoreCase);

    internal static void AccumulateCategoryCount(Dictionary<string, int> byCategory, string? rowCategory)
    {
        var key = CategoryCountKey(rowCategory);
        byCategory[key] = byCategory.GetValueOrDefault(key) + 1;
    }

    internal static Dictionary<string, int> CountCategories(IEnumerable<string?> rowCategories)
    {
        var byCategory = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var rowCategory in rowCategories)
        {
            AccumulateCategoryCount(byCategory, rowCategory);
        }
        return byCategory;
    }

    internal static void ApplyCategoryCounts(
        IEnumerable<NavigationItem> categoryNav,
        IReadOnlyDictionary<string, int> byCategory,
        int total,
        int grabberTotal,
        IReadOnlyDictionary<string, int>? byProject = null)
    {
        foreach (var item in categoryNav)
        {
            if (item.IsProject)
            {
                item.Count = byProject?.GetValueOrDefault(item.ProjectId) ?? 0;
                continue;
            }
            item.Count = string.Equals(item.Tag, "All", StringComparison.Ordinal)
                ? total
                : string.Equals(item.Tag, "Grabber", StringComparison.Ordinal)
                    ? grabberTotal
                    : byCategory.GetValueOrDefault(item.Tag);
        }
    }

    private bool FilterRows(object item)
    {
        if (item is not DownloadRow row) return false;
        if (!MatchesSearch(row) || !MatchesStatus(row)) return false;

        if (string.IsNullOrEmpty(_categoryFilter) || _categoryFilter == "All") return true;
        if (_categoryFilter.StartsWith("Q:", StringComparison.Ordinal))
        {
            return string.Equals(QueueNames.NormalizeKey(row.Queue), QueueNames.NormalizeKey(_categoryFilter[2..]), StringComparison.Ordinal);
        }
        if (_categoryFilter.StartsWith("G:", StringComparison.Ordinal))
        {
            return string.Equals(row.SourceProject, _categoryFilter[2..],
                StringComparison.OrdinalIgnoreCase);
        }
        if (string.Equals(_categoryFilter, "Grabber", StringComparison.Ordinal))
        {
            return row.SourceProject.Length > 0;
        }
        return CategoryFilterMatches(_categoryFilter, row.Category);
    }

    private bool MatchesStatus(DownloadRow row)
        => DownloadStatusFilter.Matches(_statusFilter, row.State);

    // Toolbar search: matches file name, URL, target path, status, description, category, and queue
    private string _searchText = "";

    private bool MatchesSearch(DownloadRow row)
    {
        if (_searchText.Length == 0) return true;
        var haystack = string.Concat(
            row.FileNameText, "\n",
            row.Url, "\n",
            row.TargetPath, "\n",
            row.State.ToString(), "\n",
            row.StateLabel, "\n",
            row.TimelineText, "\n",
            row.Description ?? "", "\n",
            row.Category, "\n",
            row.Queue, "\n",
            row.QueueDisplayShort);
        return haystack.Contains(_searchText, StringComparison.OrdinalIgnoreCase);
    }

    private void OnSearchChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        _searchText = SearchBox.Text.Trim();
        if (SearchClearButton is { })
        {
            SearchClearButton.Visibility = _searchText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        if (!IsInitialized) return;
        RefreshFilteredView();
    }

    private void OnSearchKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape)
        {
            SearchBox.Text = "";
            e.Handled = true;
        }
    }

    private void OnClearSearch(object sender, RoutedEventArgs e)
    {
        SearchBox.Text = "";
        SearchBox.Focus();
    }

    private void RefreshFilteredView()
    {
        _view.Refresh();
        UpdateNavigationCounts();
        UpdateViewState();
    }

    // Counts reflect the full dataset, independent of transient search query/status filter.
    private void UpdateNavigationCounts()
    {
        if (_categoryNav.Count == 0 && _queueNav.Count == 0) return;
        var byCategory = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var byQueue = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var byProject = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var total = 0;
        var grabberTotal = 0;
        foreach (var row in _manager.Rows)
        {
            total++;
            AccumulateCategoryCount(byCategory, row.Category);

            var q = QueueNames.NormalizeKey(row.Queue);
            byQueue[q] = byQueue.GetValueOrDefault(q) + 1;
            if (row.SourceProject.Length > 0)
            {
                byProject[row.SourceProject] = byProject.GetValueOrDefault(row.SourceProject) + 1;
                grabberTotal++;
            }
        }

        if (!_rebuildingTree && CategoryView is not null && QueueView is not null)
        {
            var knownTags = new HashSet<string>(_categoryNav.Select(i => i.Tag), StringComparer.OrdinalIgnoreCase);
            if (byCategory.Keys.Any(k => !ReservedCategoryNames.Contains(k) && !knownTags.Contains(k)))
            {
                RebuildTree();
                return;
            }
        }

        ApplyCategoryCounts(_categoryNav, byCategory, total, grabberTotal, byProject);
        foreach (var item in _queueNav)
        {
            item.Count = byQueue.GetValueOrDefault(item.QueueName ?? item.Tag);
        }
    }

    private string CurrentNavLabel()
    {
        // "All" is mode-specific, not the rail's generic "All Categories".
        if (string.Equals(_categoryFilter, "All", StringComparison.Ordinal))
        {
            return _uiMode == DownloadUiMode.Torrent
                ? Strings.Get("all-torrents")
                : Strings.Get("all-downloads");
        }
        var item = _categoryNav.Concat(_queueNav)
            .FirstOrDefault(i => string.Equals(i.Tag, _categoryFilter, StringComparison.Ordinal));
        return item?.Label ?? _categoryFilter;
    }

    // Segment filters are model values ("All", "Unfinished", "Finished"); the
    // header shows their translated labels.
    private static string StatusFilterLabel(string filter) => filter switch
    {
        "All" => Strings.Get("all"),
        "Unfinished" => Strings.Get("unfinished"),
        "Finished" => Strings.Get("finished"),
        "Seeding" => Strings.Get("seeding"),
        _ => filter
    };

    private void UpdateViewState()
    {
        if (Downloads is null || ViewTitle is null || ViewCount is null || ViewCountBadge is null || HeaderCount is null) return;

        var total = _manager.Rows.Count;
        var visible = _view is System.Collections.ICollection viewCollection
            ? viewCollection.Count
            : _view.Cast<DownloadRow>().Count();
        _cachedVisibleCount = visible;
        var label = CurrentNavLabel();
        ViewTitle.Text = string.Equals(_statusFilter, "All", StringComparison.Ordinal)
            ? label
            : string.Equals(_categoryFilter, "All", StringComparison.Ordinal)
                ? StatusFilterLabel(_statusFilter)
                : $"{label} · {StatusFilterLabel(_statusFilter)}";
        // The unfiltered header states the real total; a filtered slice swaps
        // that count for the existing visible-of-total badge.
        HeaderCount.Visibility = visible == total ? Visibility.Visible : Visibility.Collapsed;
        HeaderCount.Text = total == 1
            ? Strings.Get(_uiMode == DownloadUiMode.Torrent ? "torrent-count-one" : "download-count-one")
            : Strings.Format(_uiMode == DownloadUiMode.Torrent ? "torrent-count-many" : "download-count-many", total);
        ViewCountBadge.Visibility = visible == total ? Visibility.Collapsed : Visibility.Visible;
        ViewCount.Text = Strings.Format("x-of-y", visible, total);

        if (EmptyState is null || EmptyStateTitle is null || EmptyStateBody is null) return;
        if (visible > 0)
        {
            EmptyState.Visibility = Visibility.Collapsed;
            return;
        }

        EmptyState.Visibility = Visibility.Visible;
        if (total == 0)
        {
            if (_uiMode == DownloadUiMode.Torrent)
            {
                EmptyStateTitle.Text = Strings.Get("nothing-here-yet-torrents");
                EmptyStateBody.Text = Strings.Get("empty-no-torrents");
            }
            else
            {
                EmptyStateTitle.Text = Strings.Get("nothing-here-yet");
                EmptyStateBody.Text = Strings.Get("empty-no-downloads");
            }
            if (EmptyStateActionButton is not null) EmptyStateActionButton.Content = Strings.Get("add-url");
        }
        else if (_searchText.Length > 0)
        {
            EmptyStateTitle.Text = Strings.Get("empty-no-matches");
            EmptyStateBody.Text = Strings.Format("empty-nothing-matches-query", _searchText);
            if (EmptyStateActionButton is not null) EmptyStateActionButton.Content = "Clear Search";
        }
        else if (_statusFilter != "All")
        {
            var friendly = StatusFilterLabel(_statusFilter);
            EmptyStateTitle.Text = Strings.Format("empty-nothing-status", friendly);
            EmptyStateBody.Text = Strings.Format("empty-nothing-status-body", friendly);
            if (EmptyStateActionButton is not null) EmptyStateActionButton.Content = Strings.Get("show-all-downloads");
        }
        else if (string.Equals(_statusFilter, "Finished", StringComparison.Ordinal))
        {
            EmptyStateTitle.Text = Strings.Get("empty-nothing-finished");
            EmptyStateBody.Text = Strings.Get("empty-completed-here");
            if (EmptyStateActionButton is not null) EmptyStateActionButton.Content = Strings.Get("add-url");
        }
        else if (string.Equals(_statusFilter, "Unfinished", StringComparison.Ordinal))
        {
            EmptyStateTitle.Text = Strings.Get("empty-all-caught-up");
            EmptyStateBody.Text = Strings.Get("empty-nothing-queued");
            if (EmptyStateActionButton is not null) EmptyStateActionButton.Content = Strings.Get("add-url");
        }
        else if (!_categoryFilter.StartsWith("Q:", StringComparison.Ordinal)
                 && !_categoryFilter.StartsWith("G:", StringComparison.Ordinal)
                 && !string.Equals(_categoryFilter, "Grabber", StringComparison.Ordinal)
                 && !string.Equals(_categoryFilter, "All", StringComparison.Ordinal))
        {
            EmptyStateTitle.Text = Strings.Format("empty-category-title", CurrentNavLabel());
            EmptyStateBody.Text = Strings.Get("empty-category-body");
            if (EmptyStateActionButton is not null) EmptyStateActionButton.Content = Strings.Get("add-url");
        }
        else
        {
            EmptyStateTitle.Text = Strings.Get("empty-nothing-view");
            EmptyStateBody.Text = Strings.Get("empty-try-another");
            if (EmptyStateActionButton is not null) EmptyStateActionButton.Content = Strings.Get("add-url");
        }
    }

    private void OnEmptyStateAction(object sender, RoutedEventArgs e)
    {
        if (_searchText.Length > 0)
        {
            SearchBox.Text = "";
            SearchBox.Focus();
        }
        else if (_statusFilter != "All")
        {
            AllStatusFilter.IsChecked = true;
        }
        else
        {
            OnAddUrl(sender, e);
        }
    }

    // Row context menu: rebuilt against the row under the cursor every time
    // the menu opens, so impossible transitions (Pause on a finished row,
    // Cancel on a completed file) never appear at all.
    private void OnRowMenuOpening(object? sender, RoutedEventArgs e)
    {
        var row = _rowMenuRow is { } context && Downloads.SelectedItems.Contains(context)
            ? context
            : Downloads.SelectedItem as DownloadRow;
        BuildRowMenu(row);
        if (row is null) return;
        var anchor = _rowMenuRow == row ? _rowMenuAnchor : null;
        anchor ??= Downloads.ItemContainerGenerator.ContainerFromItem(row) as FrameworkElement;
        if (anchor is null) return;
        // Replace the ContextMenuService's mouse-point popup with the same
        // clamped, right-aligned popover the ⋯ button uses.
        e.Handled = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (!RowMenu.IsOpen) OpenPopover(RowMenu, anchor, alignRight: true);
        }));
    }

    private void OnRowMenuClosed(object? sender, RoutedEventArgs e)
    {
        _rowMenuRow = null;
        _rowMenuAnchor = null;
    }

    private void BuildRowMenu(DownloadRow? row)
    {
        RowMenu.Items.Clear();
        if (row is null) return;

        if (row.IsCompleted)
        {
            // Template A - re-execution, forensics, then destructive actions.
            RowMenu.Items.Add(RowMenuItem(Strings.Get("redownload"), OnRedownload));
            RowMenu.Items.Add(BuildMoveToQueueMenu(row));
            if (row.IsTorrentRow)
            {
                // A torrent's "URL" is a magnet or a local .torrent path;
                // "Copy download URL" would copy neither a download address
                // nor anything the user expects. Offer the real torrent facts.
                AddTorrentCopyMenu(RowMenu, row);
            }
            else
            {
                RowMenu.Items.Add(RowMenuItem(Strings.Get("copy-download-url"), OnCopyDownloadUrl));
                RowMenu.Items.Add(RowMenuItem(Strings.Get("copy-referrer-url"), OnCopyReferrerMenu,
                    enabled: row.HasReferrer));
            }
            if (OffersTorrentContents(row.TargetPath))
            {
                RowMenu.Items.Add(RowMenuItem(Strings.Get("view-torrent-contents"), OnViewTorrentContents));
            }
            if (IsExtractableMedia(row.TargetPath, row.FileNameText))
            {
                // Extract Audio to MP3… is localized through extract-audio-to-mp3.
                RowMenu.Items.Add(RowMenuItem(Strings.Get("extract-audio-to-mp3"), OnExtractAudioFromRow));
            }
            RowMenu.Items.Add(RowMenuItem(Strings.Get("properties") + "…", OnProperties));
            AddTrackersMenuItemIfApplicable(RowMenu, row);
            AddTorrentOverridesMenuItemIfApplicable(RowMenu, row);
            AddInspectorMenuItemIfApplicable(RowMenu, row);
            RowMenu.Items.Add(new Separator());
            RowMenu.Items.Add(RowMenuItem(Strings.Get("remove-from-list"), OnRemove, "Del"));
            return;
        }

        // Template B - live, paused, queued, probing and error rows. Pause,
        // Resume and Retry already live beside the trigger on the row itself.
        // TASK 0.53 (Feature F12 / B6): a Stalled or Error row gets its explicit Retry
        // entry first (spec: RowMenu_RetryStalled, enabled when the row is Stalled/Error).
        // FF-0026: a row scheduled with "Start at" gets its scheduling actions first.
        if (row.ScheduledStartUtc is not null && row.State == DownloadState.Queued)
        {
            var startNowItem = RowMenuItem(Strings.Get("start-now"), (_, _) => StartScheduledRowNow(row));
            startNowItem.SetValue(System.Windows.Automation.AutomationProperties.AutomationIdProperty, "RowMenu_StartNow");
            RowMenu.Items.Add(startNowItem);
            var changeScheduleItem = RowMenuItem(Strings.Get("schedule-change"), (_, _) => ChangeRowSchedule(row));
            changeScheduleItem.SetValue(System.Windows.Automation.AutomationProperties.AutomationIdProperty, "RowMenu_ChangeSchedule");
            RowMenu.Items.Add(changeScheduleItem);
            var removeScheduleItem = RowMenuItem(Strings.Get("schedule-remove"), (_, _) => RemoveRowSchedule(row));
            removeScheduleItem.SetValue(System.Windows.Automation.AutomationProperties.AutomationIdProperty, "RowMenu_RemoveSchedule");
            RowMenu.Items.Add(removeScheduleItem);
            RowMenu.Items.Add(new Separator());
        }
        if (row.State is DownloadState.Stalled or DownloadState.Error)
        {
            var retryItem = RowMenuItem(Strings.Get("retry"), OnRowRetryMenuClick);
            retryItem.SetValue(System.Windows.Automation.AutomationProperties.AutomationIdProperty, "RowMenu_RetryStalled");
            System.Windows.Automation.AutomationProperties.SetName(retryItem, "Retry");
            RowMenu.Items.Add(retryItem);
        }
        if (!row.IsTorrentRow)
        {
            // Both actions are backed by the segmented-HTTP downloader. A
            // torrent row has no per-connection table and no address to
            // refresh, so they are omitted rather than opening an empty sheet.
            RowMenu.Items.Add(RowMenuItem(Strings.Get("refresh-download-address"), OnRefreshAddress));
            RowMenu.Items.Add(RowMenuItem(Strings.Get("connections") + "…", OnShowConnections));
        }
        RowMenu.Items.Add(BuildMoveToQueueMenu(row));
        if (!row.IsTorrentRow)
        {
            RowMenu.Items.Add(RowMenuItem(Strings.Get("copy-referrer-url"), OnCopyReferrerMenu,
                enabled: row.HasReferrer));
        }
        else
        {
            AddTorrentCopyMenu(RowMenu, row);
        }
        RowMenu.Items.Add(RowMenuItem(Strings.Get("properties") + "…", OnProperties));
        AddTrackersMenuItemIfApplicable(RowMenu, row);
        AddTorrentOverridesMenuItemIfApplicable(RowMenu, row);
        AddInspectorMenuItemIfApplicable(RowMenu, row);
        RowMenu.Items.Add(RowMenuItem(Strings.Get("select-all-in-view"), (_, _) => Downloads.SelectAll(), "Ctrl+A"));
        RowMenu.Items.Add(new Separator());
        RowMenu.Items.Add(RowMenuItem(Strings.Get("cancel-remove"), OnRemove, "Del"));
        RowMenu.Items.Add(RowMenuItem(Strings.Get("delete-partial-file"), OnDeleteFileFromDisk,
            "Shift+Del", destructive: true));
    }

    private void StartScheduledRowNow(DownloadRow row)
    {
        if (!_manager.Rows.Contains(row)) return;
        _manager.Resume(row);
    }

    private void RemoveRowSchedule(DownloadRow row)
    {
        if (!_manager.Rows.Contains(row) || row.ScheduledStartUtc is null) return;
        _manager.RemoveSchedule(row);
    }

    private void ChangeRowSchedule(DownloadRow row)
    {
        if (!_manager.Rows.Contains(row) || row.ScheduledStartUtc is not { } current) return;
        var dialog = new RescheduleDialog(row, current) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.ScheduledStartUtc is not { } next) return;
        _manager.ChangeSchedule(row, next);
        StatusLine.Text = Strings.Format("toast-scheduled-format", ScheduleTimeFormat.DayTime(next));
    }

    // Torrent-specific clipboard facts. Only rows that actually carry a fact
    // get an enabled entry; unavailable facts stay visible but disabled with
    // the reason, so the menu never implies data it does not have.
    private void AddTorrentCopyMenu(ContextMenu menu, DownloadRow row)
    {
        var submenu = new MenuItem { Header = Strings.Get("copy-torrent-info") };
        submenu.SetValue(System.Windows.Automation.AutomationProperties.AutomationIdProperty, "RowMenu_CopyTorrentInfo");

        var magnet = Gannet.Core.Engine.MagnetLink.IsMagnet(row.Url);
        submenu.Items.Add(RowMenuItem(Strings.Get("copy-magnet-link"), OnCopyMagnetLink,
            enabled: magnet,
            tooltip: magnet ? null : "This is a .torrent job; no magnet link is stored for it."));

        var hash = (row.TorrentInfoHash ?? "").Trim();
        submenu.Items.Add(RowMenuItem(Strings.Get("copy-info-hash"), OnCopyInfoHash,
            enabled: hash.Length > 0,
            tooltip: hash.Length > 0 ? null : "The info hash has not been resolved for this row yet."));

        var trackers = TorrentTrackersForCopy(row);
        submenu.Items.Add(RowMenuItem(Strings.Get("copy-trackers"), OnCopyTrackers,
            enabled: trackers.Count > 0,
            tooltip: trackers.Count > 0
                ? $"Copy the {trackers.Count} tracker URLs known for this row"
                : "No tracker URLs are recorded for this row."));

        menu.Items.Add(submenu);
    }

    // Magnet tr= values plus operator-added announce URLs, de-duplicated. The
    // .torrent descriptor's own announce list is not persisted on the row, so
    // it is deliberately not guessed here.
    private static List<string> TorrentTrackersForCopy(DownloadRow row)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var url = row.Url ?? "";
        var index = url.IndexOf("tr=", StringComparison.OrdinalIgnoreCase);
        while (index >= 0)
        {
            var start = index + 3;
            var end = url.IndexOf('&', start);
            var raw = end < 0 ? url[start..] : url[start..end];
            if (raw.Length > 0)
            {
                try
                {
                    var decoded = Uri.UnescapeDataString(raw);
                    if (seen.Add(decoded)) result.Add(decoded);
                }
                catch { }
            }
            if (end < 0) break;
            index = url.IndexOf("tr=", end + 1, StringComparison.OrdinalIgnoreCase);
        }
        if (row.TorrentTrackers is { Count: > 0 } extra)
        {
            foreach (var tracker in extra)
            {
                var trimmed = tracker?.Trim();
                if (!string.IsNullOrEmpty(trimmed) && seen.Add(trimmed)) result.Add(trimmed);
            }
        }
        return result;
    }

    private void OnCopyMagnetLink(object sender, RoutedEventArgs e)
    {
        if (MenuTargetRow() is not { } row || !Gannet.Core.Engine.MagnetLink.IsMagnet(row.Url)) return;
        CopyText(row.Url, "Magnet link copied to the clipboard.");
    }

    private void OnCopyInfoHash(object sender, RoutedEventArgs e)
    {
        if (MenuTargetRow() is not { } row) return;
        var hash = (row.TorrentInfoHash ?? "").Trim();
        if (hash.Length == 0) return;
        CopyText(hash, "Info hash copied to the clipboard.");
    }

    private void OnCopyTrackers(object sender, RoutedEventArgs e)
    {
        if (MenuTargetRow() is not { } row) return;
        var trackers = TorrentTrackersForCopy(row);
        if (trackers.Count == 0) return;
        CopyText(string.Join(Environment.NewLine, trackers), $"Copied {trackers.Count} tracker URLs.");
    }

    private void CopyText(string text, string status)
    {
        try
        {
            Clipboard.SetText(text);
            StatusLine.Text = status;
        }
        catch (Exception ex)
        {
            StatusLine.Text = "Copy failed: " + ex.Message;
        }
    }

    private static MenuItem RowMenuItem(string header, RoutedEventHandler click,
        string? gesture = null, bool destructive = false, bool enabled = true, string? tooltip = null)
    {
        var item = new MenuItem
        {
            Header = header,
            InputGestureText = gesture ?? string.Empty,
            IsEnabled = enabled
        };
        if (tooltip is not null) item.ToolTip = tooltip;
        if (destructive) item.Tag = "destructive";
        item.Click += click;
        return item;
    }

    // D-011 (AT-06 "Add trackers where permitted"): show the per-torrent
    // "Add trackers" action only for torrent rows. Private torrents never
    // receive tracker overrides - the action renders disabled with the
    // refusal reason as a tooltip, so no trackers are ever merged for
    // private rows even if the menu is rebuilt or focused programmatically.
    private void AddTrackersMenuItemIfApplicable(ContextMenu menu, DownloadRow row)
    {
        if (!IsTorrentRowForTrackerMerge(row)) return;
        MenuItem item;
        if (row.TorrentIsPrivate)
        {
            item = RowMenuItem(Strings.Get("add-trackers-2"), OnAddTrackersMenu, enabled: false,
                tooltip: Strings.Get("inspector-private-no-tracker-overrides"));
        }
        else
        {
            item = RowMenuItem(Strings.Get("add-trackers-2"), OnAddTrackersMenu);
        }
        item.SetValue(System.Windows.Automation.AutomationProperties.NameProperty, "Add Trackers");
        menu.Items.Add(item);
    }

    // TASK 0.51 (Feature F10 / B2): per-torrent override editor + bulk edit.
    // Shown only for torrent rows. The bulk-edit action enables whenever
    // two or more TORRENT rows are currently selected (AT-15).
    private void AddTorrentOverridesMenuItemIfApplicable(ContextMenu menu, DownloadRow row)
    {
        if (!IsTorrentRowForTrackerMerge(row)) return;
        var overridesItem = RowMenuItem(Strings.Get("torrent-overrides") + "…", OnTorrentOverridesMenu);
        overridesItem.SetValue(System.Windows.Automation.AutomationProperties.AutomationIdProperty, "TorrentRowOverridesMenuItem");
        System.Windows.Automation.AutomationProperties.SetName(overridesItem, "Torrent overrides");
        menu.Items.Add(overridesItem);

        var selectedTorrents = SelectedRows().Count(r => IsTorrentRowForTrackerMerge(r));
        var bulkItem = RowMenuItem(Strings.Get("bulk-edit-torrents") + "…", OnTorrentBulkEditMenu,
            enabled: selectedTorrents >= 2,
            tooltip: selectedTorrents >= 2
                ? $"Apply the same overrides to the {selectedTorrents} selected torrents"
                : "Select at least two torrents to bulk edit");
        bulkItem.SetValue(System.Windows.Automation.AutomationProperties.AutomationIdProperty, "TorrentBulkEditMenuItem");
        System.Windows.Automation.AutomationProperties.SetName(bulkItem, "Bulk edit torrents");
        menu.Items.Add(bulkItem);
    }

    // Row entry into the modeless torrent details drawer. Replaces the old
    // modal peers-only inspector; the drawer keeps the same live data and adds
    // Overview and Files. One window per row; opening it again focuses it.
    private void AddInspectorMenuItemIfApplicable(ContextMenu menu, DownloadRow row)
    {
        if (!IsTorrentRowForTrackerMerge(row)) return;
        var item = RowMenuItem(Strings.Get("torrent-details") + "…", OnTorrentDetailsMenu);
        item.SetValue(System.Windows.Automation.AutomationProperties.AutomationIdProperty, "RowMenu_TorrentDetails");
        System.Windows.Automation.AutomationProperties.SetName(item, "Torrent details");
        menu.Items.Add(item);
    }

    private void OnTorrentDetailsMenu(object sender, RoutedEventArgs e)
    {
        if (MenuTargetRow() is not { } row) return;
        if (!IsTorrentRowForTrackerMerge(row)) return;
        var settings = _settings?.Torrents ?? new Gannet.Core.Engine.TorrentSettings();
        var target = row;
        var key = "torrent-details:" + (string.IsNullOrWhiteSpace(row.Aria2Gid)
            ? (string.IsNullOrWhiteSpace(row.TorrentInfoHash) ? row.Url : row.TorrentInfoHash)
            : row.Aria2Gid);
        ShowPanelOnce(key, () => new TorrentDetailsWindow(
            row, settings, () => AddTrackersForRowAsync(target)));
    }

    private static bool IsTorrentRowForTrackerMerge(DownloadRow row)
        => row.StreamType == "torrent" || Gannet.Core.Engine.MagnetLink.IsMagnet(row.Url);

    // Working-copy safety (D-035 lesson): mutate ONLY the targeted row's
    // TorrentTrackers collection. Never reads or writes the global settings
    // working copy; never touches other rows or unrelated row state.
    private async void OnAddTrackersMenu(object sender, RoutedEventArgs e)
    {
        if (MenuTargetRow() is not { } row) return;
        if (!IsTorrentRowForTrackerMerge(row)) return;
        await AddTrackersForRowAsync(row).ConfigureAwait(true);
    }

    // TASK 0.54 / 0.58: row-scoped add-trackers flow (menu + inspector dialog
    // button). Private torrents never receive tracker overrides - the status
    // line shows the refusal reason; AddTrackersDialog is only opened for
    // public/unflagged rows.
    private async Task AddTrackersForRowAsync(DownloadRow row)
    {
        if (row.TorrentIsPrivate)
        {
            StatusLine.Text = "Private torrents do not receive tracker overrides.";
            return;
        }

        var dialog = new AddTrackersDialog { Owner = this };
        // TASK 0.54 (Feature F13 / B7): the effective announce tiers, live
        // from tellStatus when the row is attached, else computed from the
        // cached descriptor + current settings. Shown before the operator
        // edits anything; aria2 never reports per-tracker health.
        var tiersText = await ComputeEffectiveTiersSummaryAsync(row).ConfigureAwait(true);
        dialog.SetEffectiveTiers(tiersText);
        if (dialog.ShowDialog() != true || dialog.Trackers is not { Count: > 0 } added) return;

        // Merge with what the row already carries (magnet tr= list is
        // engine-side; the row collection is the persisted operator copy).
        // Case-insensitive dedup, existing first, invalid lines skipped.
        row.TorrentTrackers = Gannet.Core.Engine.TorrentTrackers.Merge(row.TorrentTrackers, added);
        Persist();

        // Live engine propagation is best-effort; the persisted row state
        // carries the trackers into the next engine job submission either
        // way. Never block the UI thread on the engine round-trip.
        _ = PropagateTrackersToEngineAsync(row);

        StatusLine.Text = $"Trackers saved for this torrent ({row.TorrentTrackers.Count} listed).";
    }

    // TASK 0.54 (Feature F13 / B7): the effective announce tier structure,
    // parsed from the live engine when the row has an attached GID
    // (bittorrent.announceList), else computed from the cached descriptor
    // (TASK 0.34) + current exclusion/fallback settings exactly as aria2
    // composes them. Header line never claims a tracker is healthy or broken.
    private async Task<string> ComputeEffectiveTiersSummaryAsync(DownloadRow row)
    {
        var caption = Gannet.Core.Engine.TorrentEffectiveTiers.EffectiveTiersCaption;
        try
        {
            var engine = SharedAria2Engine.TryGet();
            if (engine is not null && !string.IsNullOrWhiteSpace(row.Aria2Gid))
            {
                var status = await engine.TellStatusAsync(row.Aria2Gid).ConfigureAwait(true);
                var live = Gannet.Core.Engine.TorrentEffectiveTiers.ParseFromTellStatusNode(status);
                if (live.Count > 0)
                {
                    return caption + "\n" + Gannet.Core.Engine.TorrentEffectiveTiers.FormatTiersForDisplay(live);
                }
            }
        }
        catch { /* fall through to the descriptor computation */ }

        IReadOnlyList<IReadOnlyList<string>> native = Array.Empty<IReadOnlyList<string>>();
        try
        {
            var bytes = Gannet.Core.Engine.TorrentDescriptorStore.TryRead(row.JournalPath, row.TorrentInfoHash);
            if (bytes is not null)
            {
                var preview = Gannet.Core.Engine.TorrentPreview.Parse(bytes);
                if (preview.Available)
                {
                    native = preview.AnnounceList.Count > 0
                        ? preview.AnnounceList
                        : preview.Announce is { Length: > 0 } single
                            ? new[] { new[] { single } }
                            : Array.Empty<IReadOnlyList<string>>();
                }
            }
        }
        catch { native = Array.Empty<IReadOnlyList<string>>(); }

        var eff = Gannet.Core.Engine.TorrentEffectiveTiers.ComputeEffectiveTiers(
            native,
            _settings?.Torrents?.ExcludedTrackers,
            _settings?.Torrents?.FallbackTrackers,
            row.TorrentIsPrivate);
        return caption + "\n"
            + (eff.Count == 0 ? "(no tiers)" : Gannet.Core.Engine.TorrentEffectiveTiers.FormatTiersForDisplay(eff));
    }

    // TASK 0.51 (Feature F10 / B2): opens the per-torrent overrides editor
    // for the menu's torrent row. Live-scope overrides push immediately;
    // restart-scope overrides reconnect only this row (AT-11) on save.
    private void OnTorrentOverridesMenu(object sender, RoutedEventArgs e)
    {
        if (MenuTargetRow() is not { } row) return;
        if (!IsTorrentRowForTrackerMerge(row)) return;

        var dialog = new TorrentOverridesDialog(row, _manager, _settings, () => Persist()) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        if (!string.IsNullOrWhiteSpace(dialog.ApplySummary)) StatusLine.Text = dialog.ApplySummary;
    }

    // TASK 0.51 (Feature F10 / B2): bulk-edit the selected torrents. Enabled
    // only when at least two torrent rows are selected; affects only those.
    private async void OnTorrentBulkEditMenu(object sender, RoutedEventArgs e)
    {
        var selected = SelectedRows().Where(IsTorrentRowForTrackerMerge).ToList();
        if (selected.Count < 2) return;

        var dialog = new TorrentBulkEditDialog(selected, _manager, () => Persist()) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        if (!string.IsNullOrWhiteSpace(dialog.ApplySummary)) StatusLine.Text = dialog.ApplySummary;
        await Task.CompletedTask.ConfigureAwait(true);
    }

    private async Task PropagateTrackersToEngineAsync(DownloadRow row)
    {
        try
        {
            if (row.TorrentIsPrivate) return;
            var gid = row.Aria2Gid;
            if (string.IsNullOrEmpty(gid)) return; // not attached in this process; next job merges instead

            var engine = await SharedAria2Engine.GetAsync().ConfigureAwait(false);
            var optionsNode = await engine.GetOptionsAsync(gid).ConfigureAwait(false);
            var existing = optionsNode?["bt-tracker"]?.ToString();
            var merged = Gannet.Core.Engine.TorrentTrackers.Merge(
                Gannet.Core.Engine.TorrentOptionBuilder.ParseTrackers(existing ?? ""),
                row.TorrentTrackers);
            if (merged.Count == 0) return;

            await engine.ChangeOptionAsync(gid,
                new Dictionary<string, string> { ["bt-tracker"] = string.Join(",", merged) })
                .ConfigureAwait(false);
        }
        catch
        {
            // Best-effort only. The persisted row TorrentTrackers list is
            // authoritative for future engine jobs; a transient engine
            // failure here must not fail the operator action.
        }
    }

    private MenuItem BuildMoveToQueueMenu(DownloadRow row)
    {
        var move = new MenuItem { Header = Strings.Get("move-to-queue") };
        foreach (var name in KnownQueues())
        {
            var item = new MenuItem
            {
                Header = QueueDisplayName(name),
                IsCheckable = true,
                Tag = name,
                IsChecked = string.Equals(QueueNames.NormalizeKey(row.Queue), QueueNames.NormalizeKey(name), StringComparison.OrdinalIgnoreCase)
            };
            item.Click += OnQueueMove;
            move.Items.Add(item);
        }
        move.Items.Add(new Separator());
        var neu = new MenuItem { Header = Strings.Get("new-queue") + "…" };
        neu.Click += OnQueueNew;
        move.Items.Add(neu);
        return move;
    }

    private List<string> KnownQueues()
    {
        var names = new List<string> { QueueNames.MainQueueKey };
        void AddLane(string? raw)
        {
            var key = QueueNames.NormalizeKey(raw);
            if (!names.Contains(key, StringComparer.Ordinal)) names.Add(key);
        }
        foreach (var def in _settings.Queues)
        {
            if (!string.IsNullOrWhiteSpace(def.Name)) AddLane(def.Name);
        }
        foreach (var name in _settings.NamedQueues)
        {
            if (!string.IsNullOrWhiteSpace(name)) AddLane(name);
        }
        foreach (var row in _manager.Rows) AddLane(row.Queue);
        return names;
    }

    private bool EnsureQueue(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        name = QueueNames.NormalizeKey(name);
        if (QueueNames.IsMainQueue(name)) return true;
        if (_settings.NamedQueues.Contains(name, StringComparer.Ordinal))
        {
            EnsureQueueDefinition(name, custom: true);
            return true;
        }
        _settings.NamedQueues.Add(name);
        EnsureQueueDefinition(name, custom: true);
        _settings.Save();
        RebuildTree();
        return true;
    }

    private void OnQueueMove(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem item || item.Tag is not string name) return;
        var rows = SelectedRows();
        if (rows.Count == 0 && MenuTargetRow() is { } single) rows = new List<DownloadRow> { single };
        if (rows.Count == 0) return;
        var key = QueueNames.NormalizeKey(name);
        EnsureQueue(key);
        _manager.SetQueue(rows, key);
        ShowToast($"Moved {rows.Count} download(s) to '{QueueDisplayName(key)}' queue", "📦");
    }

    private void OnQueueNew(object sender, RoutedEventArgs e)
    {
        var dialog = new QueueNameDialog { Owner = this };
        if (dialog.ShowDialog() != true) return;
        if (!EnsureQueue(dialog.QueueName)) return;
        var rows = SelectedRows();
        if (rows.Count > 0) _manager.SetQueue(rows, QueueNames.NormalizeKey(dialog.QueueName));
    }

    private void OnQueuePause(object sender, RoutedEventArgs e)
    {
        var lanes = SelectedRows().Select(r => r.Queue).Distinct(StringComparer.Ordinal).ToList();
        if (lanes.Count != 1) return;
        _manager.PauseQueue(lanes[0]);
    }

    private void OnQueueResume(object sender, RoutedEventArgs e)
    {
        var lanes = SelectedRows().Select(r => r.Queue).Distinct(StringComparer.Ordinal).ToList();
        if (lanes.Count != 1) return;
        _manager.ResumeQueue(lanes[0]);
    }

    private void OnCategorySelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressNavSelection || CategoryView.SelectedItem is not NavigationItem item) return;
        _suppressNavSelection = true;
        try
        {
            QueueView.SelectedIndex = -1;
        }
        finally
        {
            _suppressNavSelection = false;
        }
        if (_toolsViewActive) ShowTools(false);
        _categoryFilter = item.Tag;
        if (_sortPerCategory.TryGetValue(_categoryFilter, out var rememberedSort))
        {
            _tableSort = rememberedSort;
            ApplyTableSort();
        }
        RefreshFilteredView();
    }

    private void OnQueueSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressNavSelection || QueueView.SelectedItem is not NavigationItem item) return;
        _suppressNavSelection = true;
        try
        {
            CategoryView.SelectedIndex = -1;
        }
        finally
        {
            _suppressNavSelection = false;
        }
        if (_toolsViewActive) ShowTools(false);
        _categoryFilter = item.Tag;
        if (_sortPerCategory.TryGetValue(_categoryFilter, out var rememberedSort))
        {
            _tableSort = rememberedSort;
            ApplyTableSort();
        }
        RefreshFilteredView();
    }

    private bool _updatingStatusFilter;

    private void OnStatusFilterChanged(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized || _updatingStatusFilter) return;
        if (sender is not RadioButton { IsChecked: true, Tag: string tag }) return;
        ApplyStatusFilter(tag);
    }

    private void OnStatusMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string tag }) ApplyStatusFilter(tag);
    }

    private void OnStatusCompactButtonClick(object sender, RoutedEventArgs e)
    {
        if (StatusCompactButton?.ContextMenu is not { } menu) return;
        menu.PlacementTarget = StatusCompactButton;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    // One path for both the wide segmented strip and the narrow status menu so
    // the two controls can never disagree about the active slice.
    private void ApplyStatusFilter(string tag)
    {
        _statusFilter = tag;
        _updatingStatusFilter = true;
        try
        {
            AllStatusFilter.IsChecked = tag == "All";
            DownloadingStatusFilter.IsChecked = tag == "Downloading";
            SeedingStatusFilter.IsChecked = tag == "Seeding";
            PausedStatusFilter.IsChecked = tag == "Paused";
            QueuedStatusFilter.IsChecked = tag == "Queued";
            FinishedStatusFilter.IsChecked = tag == "Finished";
            FailedStatusFilter.IsChecked = tag == "Failed";
        }
        finally
        {
            _updatingStatusFilter = false;
        }
        UpdateStatusCompactState();
        if (IsInitialized) RefreshFilteredView();
    }

    private void UpdateStatusCompactState()
    {
        if (StatusCompactLabel is null || StatusCompactMenu is null) return;
        StatusCompactLabel.Text = StatusFilterLabel(_statusFilter);
        foreach (var item in StatusCompactMenu.Items.OfType<MenuItem>())
        {
            item.IsChecked = string.Equals(item.Tag as string, _statusFilter,
                StringComparison.Ordinal);
        }
    }

    // The header is two rigid groups: title/count on the left and the status
    // strip plus sort on the right. Below ~1040 px the six-chip strip leaves no
    // room for the title, so it collapses to the status menu.
    private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e)
    {
        // TASK 0.95 (F17): observability only — the shipped path below still
        // drives the real layout. Null-safe before OnLoaded wires _liveSettings.
        _liveSettings?.ToolbarResponsive?.RecordSizeChanged(e.NewSize.Width);
        UpdateHeaderResponsiveLayout(e.NewSize.Width);
    }

    // TASK 0.95 (F17 / AD-95-01): additive DpiChanged subscription. This is the
    // entire DPI adaptation — the existing width-based path is reused verbatim.
    private void OnWindowDpiChanged(object sender, DpiChangedEventArgs e)
    {
        if (e is null || DesignerProperties.GetIsInDesignMode(this)) return;
        var width = ActualWidth > 0 ? ActualWidth : Width;
        _liveSettings?.ToolbarResponsive?.RecordDpiChanged(width);
        UpdateHeaderResponsiveLayout(width);
    }

    private void UpdateHeaderResponsiveLayout(double width)
    {
        if (StatusFilterPill is null || StatusCompactButton is null) return;
        var compact = width > 0 && width < 1220;
        StatusFilterPill.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        StatusCompactButton.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        UpdateStatusCompactState();

        // Responsive toolbar density adaptation:
        // 'Large buttons and text' (style 2) takes significantly more horizontal width,
        // so its thresholds trigger earlier. On medium and small screens, progressively
        // collapse secondary labels (Grabber, Import, Export, Appearance, Settings, Seeding, Caps)
        // to icons, and then all labels, preventing any clipping or overlap.
        var style = Math.Clamp(_settings?.ToolbarStyle ?? 1, 0, 3);
        var tier = ToolbarDensityTier.Full;
        if (style == 2) // Large buttons and text
        {
            if (width > 0 && width < 1080) tier = ToolbarDensityTier.IconOnly;
            else if (width > 0 && width < 1340) tier = ToolbarDensityTier.Compact;
        }
        else if (style == 1) // Small buttons and text
        {
            if (width > 0 && width < 940) tier = ToolbarDensityTier.IconOnly;
            else if (width > 0 && width < 1140) tier = ToolbarDensityTier.Compact;
        }
        else
        {
            tier = ToolbarDensityTier.IconOnly;
        }

        if (tier != _toolbarDensity)
        {
            _toolbarDensity = tier;
            ApplyToolbar();
        }
    }

    private void OnNewQueue(object sender, RoutedEventArgs e) => NewQueueInteractive();

    // The rail's ListBoxes have their own scroll viewers disabled so the outer
    // viewer can size to content. WPF still consumes Wheel events inside a
    // ListBox, so forward them to the rail viewer explicitly; otherwise a long
    // user-category list would hide the queue section from the wheel.
    private void OnRailPreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        if (sender is not ScrollViewer viewer) return;
        var step = DownloadsWheelPixels(e.Delta);
        viewer.ScrollToVerticalOffset(Math.Clamp(viewer.VerticalOffset + step, 0, viewer.ScrollableHeight));
        e.Handled = true;
    }

    internal static double DownloadsWheelPixels(int delta) => ScrollWheelBehavior.WheelPixels(delta);

    private void OnQueuePlayClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string lane } || string.IsNullOrWhiteSpace(lane)) return;
        StartQueueNow(lane);
        StatusLine.Text = $"Started {QueueDisplayName(lane)}.";
        UpdateNavigationCounts();
        e.Handled = true;
    }

    private void OnQueueStopClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string lane } || string.IsNullOrWhiteSpace(lane)) return;
        StopQueueNow(lane, manual: true);
        StatusLine.Text = $"Stopped {QueueDisplayName(lane)}.";
        UpdateNavigationCounts();
        e.Handled = true;
    }

    private void OnOverflowMenuOpening(object? sender, RoutedEventArgs e)
    {
        RefreshOverflowMenuState();
        if (OverflowButton.ContextMenu is not { } menu) return;
        e.Handled = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (!menu.IsOpen) OpenPopover(menu, OverflowButton, alignRight: false);
        }));
    }

    private void RefreshOverflowMenuState()
    {
        if (OverflowButton.ContextMenu is not { } menu) return;
        foreach (var item in menu.Items.OfType<MenuItem>())
        {
            switch (item.Tag as string)
            {
                case "categories":
                    item.IsChecked = CategoryColumn.Width.Value > 0;
                    break;
                case "drop-basket":
                    item.IsChecked = _settings.DropTargetVisible;
                    break;
                case "resume-all":
                    item.IsEnabled = _manager.Rows.Any(r =>
                        r.State is DownloadState.Paused or DownloadState.Cancelled or DownloadState.Error);
                    break;
                case "stop-all":
                    item.IsEnabled = _manager.Rows.Any(r => r.State == DownloadState.Running);
                    break;
                case "clear-completed":
                    item.IsEnabled = _manager.Rows.Any(r => r.State == DownloadState.Completed);
                    break;
                case "export-urls":
                    item.IsEnabled = _manager.Rows.Count > 0;
                    break;
            }
        }
    }

    private void OnOverflowMenu(object sender, RoutedEventArgs e)
    {
        if (OverflowButton.ContextMenu is not { } menu) return;
        RefreshOverflowMenuState();
        OpenPopover(menu, OverflowButton, alignRight: false);
    }

    private void OpenPopover(ContextMenu menu, FrameworkElement trigger, bool alignRight)
    {
        ConfigurePopover(menu, trigger, alignRight);
        menu.IsOpen = true;
    }

    // Popover placement: a row trigger right-aligns its menu to the trigger
    // and both axes are clamped to the app frame. Custom placement gets the
    // measured popup size up front, so there is no left-aligned first frame.
    // The same configuration serves a ContextMenuService open (right-click or
    // Shift+F10), which would otherwise fall back to mouse-point placement.
    private void ConfigurePopover(ContextMenu menu, FrameworkElement trigger, bool alignRight)
    {
        menu.PlacementTarget = trigger;
        menu.Placement = PlacementMode.Custom;
        menu.RenderTransformOrigin = alignRight ? new Point(1, 0) : new Point(0, 0);
        menu.CustomPopupPlacementCallback = (popupSize, targetSize, _) =>
        {
            var origin = trigger.TranslatePoint(new Point(0, 0), this);
            var x = alignRight ? targetSize.Width - popupSize.Width : 0;
            var y = targetSize.Height + 4;
            if (origin.X + x < 8)
            {
                x = 8 - origin.X;
            }
            if (origin.X + x + popupSize.Width > ActualWidth - 8)
            {
                x = ActualWidth - 8 - origin.X - popupSize.Width;
            }
            if (origin.Y + y + popupSize.Height > ActualHeight - 8)
            {
                y = Math.Max(8 - origin.Y, -popupSize.Height - 4);
            }
            return new[] { new CustomPopupPlacement(new Point(x, y), PopupPrimaryAxis.Vertical) };
        };
    }

    private void OnSortButtonClick(object sender, RoutedEventArgs e)
    {
        if (SortButton.ContextMenu is not { } menu) return;
        menu.PlacementTarget = SortButton;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.HorizontalOffset = 0;
        menu.IsOpen = true;
        // Keep the menu inside the window: align its right edge with the
        // trigger once the popup has measured itself.
        SortButton.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!menu.IsOpen) return;
            menu.HorizontalOffset = SortButton.ActualWidth - menu.ActualWidth;
        }), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void OnSortPresetClick(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag }) return;
        if (string.Equals(tag, "none", StringComparison.OrdinalIgnoreCase))
        {
            _tableSort = null;
        }
        else
        {
            var asc = _tableSort is { } current &&
                      string.Equals(current.Id, tag, StringComparison.OrdinalIgnoreCase)
                ? !current.Asc
                : true;
            _tableSort = (tag, asc);
        }
        ApplyTableSort();
    }

    private void CloseTrackedTipDialog()
    {
        if (_tipDialog is { IsLoaded: true } tip) tip.Close();
        _tipDialog = null;
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e)
    {
        if (_settings.MinimizeToTray && _settings.CloseToTray && _tray is { IsAdded: true })
        {
            _windowHiddenToTray = true;
            CloseTrackedTipDialog();
            Hide();
            if (!_settings.HasSeenCloseToTrayNotification)
            {
                _tray.ShowBalloon("Gannet is still running", "Gannet has minimized to the system tray. Click the tray icon to restore.");
                _settings.HasSeenCloseToTrayNotification = true;
                _settings.Save();
            }
        }
        else
        {
            WindowState = WindowState.Minimized;
        }
    }

    private void OnMaximizeClick(object sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;

    private void OnCloseCaptionClick(object sender, RoutedEventArgs e)
    {
        _closeFromMainCaption = true;
        Close();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        ThemeManager.ApplyWindowChrome(this, _settings.AppearanceTheme);
        if (Application.Current is { } app && !ReferenceEquals(app.MainWindow, this))
            app.MainWindow = this;
        SizeChanged += OnWindowCornerSizeChanged;
        UpdateWindowStateGlyphs();

        // WP-M3b: attach the sleep/wake hook and live Core power/scheduler events.
        _powerHwndSource = PresentationSource.FromVisual(this) as HwndSource;
        _powerHwndSource?.AddHook(PowerBroadcastWndProc);
        WireCorePowerEvents();
    }

    /// <summary>WP-M3b: WM_POWERBROADCAST sleep/wake hook — surface missed runs, never fire stale shutdowns.</summary>
    private IntPtr PowerBroadcastWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_POWERBROADCAST = 0x0218;
        const int PBT_APMRESUMESUSPEND = 0x0007;
        const int PBT_APMRESUMEAUTOMATIC = 0x0012;
        if (msg == WM_POWERBROADCAST)
        {
            var code = wParam.ToInt32();
            if (code == PBT_APMRESUMESUSPEND || code == PBT_APMRESUMEAUTOMATIC)
            {
                _ = Dispatcher.BeginInvoke(new Action(async () =>
                {
                    try
                    {
                        if (App.Core?.Schedules is not null) await App.Core.Schedules.NotifySystemResumedAsync();
                    }
                    catch { /* resume notice must never disrupt the UI */ }
                    try
                    {
                        _liveSettings?.Scheduler.OnPowerResume();
                    }
                    catch { /* resume notice must never disrupt the UI */ }
                }));
            }
        }
        return IntPtr.Zero;
    }

    private void WireCorePowerEvents()
    {
        var core = App.Core;
        if (core is null) return;
        if (core.PowerGuard is not null)
        {
            core.PowerGuard.PreExecuteCheck = () =>
            {
                if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return false;
                return Dispatcher.CheckAccess()
                    ? !AppSettings.HasLiveDownloads(_manager.Rows)
                    : Dispatcher.Invoke(() => !AppSettings.HasLiveDownloads(_manager.Rows));
            };
            core.PowerGuard.CountdownTick += OnCorePowerCountdownTick;
            core.PowerGuard.ActionCompleted += OnCorePowerActionCompleted;
        }
        if (core.Schedules is not null) core.Schedules.MissedRunDetected += OnCoreMissedRunDetected;
        if (!string.IsNullOrWhiteSpace(App.StartupRecoveryNotice))
            ShowNotice(App.StartupRecoveryNotice!, "✓");
    }

    private void OnCorePowerCountdownTick(object? sender, Gannet.Core.Schedules.PowerCountdownTickEventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => OnCorePowerCountdownTick(sender, e)));
            return;
        }
        var core = App.Core;
        if (core is null) return;
        if (e.State == Gannet.Core.Schedules.PowerCountdownState.CountingDown)
        {
            if (AppSettings.HasLiveDownloads(_manager.Rows))
            {
                core.PowerGuard.CancelCountdown("DownloadsActive");
                ResetWhenAllOneShot();
                return;
            }

            var isNewWindow = _powerCountdownWindow is null;
            _powerCountdownWindow ??= new Views.PowerActionCountdownWindow(core.PowerGuard, core.Localization);
            _powerCountdownWindow.Begin(core.PowerGuard.PendingAction, e.RemainingSeconds);
            if (!_powerCountdownWindow.IsVisible) _powerCountdownWindow.Show();

            if (isNewWindow && !_powerCountdownAlertShown)
            {
                _powerCountdownAlertShown = true;
                var alert = WindowState == WindowState.Minimized || !IsVisible || IsWorkstationLocked();
                if (alert)
                {
                    try { System.Media.SystemSounds.Exclamation.Play(); } catch { }
                    ShowToast(Strings.GetOr("power-countdown-alert",
                        "A power action is scheduled and will run when the countdown ends."), "!");
                }
            }
        }
        else
        {
            if (_powerCountdownWindow is not null)
            {
                _powerCountdownWindow.Close();
                _powerCountdownWindow = null;
            }
            _powerCountdownAlertShown = false;
            ResetWhenAllOneShot();
        }
    }

    private void OnCorePowerActionCompleted(object? sender, Gannet.Core.Schedules.PowerActionResult e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => OnCorePowerActionCompleted(sender, e)));
            return;
        }
        if (_powerCountdownWindow is not null)
        {
            _powerCountdownWindow.Close();
            _powerCountdownWindow = null;
        }
        _powerCountdownAlertShown = false;
        ResetWhenAllOneShot();
    }

    private void ResetWhenAllOneShot()
    {
        var hadPowerStored = AppSettings.IsPowerActionTag(_settings.WhenAllDownloadsFinish);
        if (_settings.WhenAllFinishOneShot is null && !_shutdownArmed && !hadPowerStored)
            return;

        _settings.WhenAllFinishOneShot = null;
        if (hadPowerStored)
        {
            _settings.WhenAllDownloadsFinish = "none";
        }
        _shutdownArmed = false;
        try
        {
            _settings.Save();
            Persist();
        }
        catch { }

        foreach (var dialog in _windows.ProgressDialogs.Values)
        {
            dialog.RefreshWhenAllFinishCombo();
        }
    }

    private static bool IsWorkstationLocked()
    {
        try
        {
            var desktop = OpenInputDesktop(0, false, 0x0100);
            if (desktop == IntPtr.Zero) return true;
            CloseDesktop(desktop);
            return false;
        }
        catch
        {
            return false;
        }
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr OpenInputDesktop(uint dwFlags, [MarshalAs(UnmanagedType.Bool)] bool fInherit, uint dwDesiredAccess);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseDesktop(IntPtr hDesktop);

    private void OnCoreMissedRunDetected(object? sender, Gannet.Core.Schedules.MissedRunNotice notice)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => OnCoreMissedRunDetected(sender, notice)));
            return;
        }
        ShowNotice(notice.Message, "⏰", "Run Now", () =>
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    if (App.Core is not null) await App.Core.Schedules.AcknowledgeMissedRunAsync(notice.Id, true);
                }
                catch { }
            });
        });
    }

    private void ShowNotice(string message, string icon, string? actionText = null, Action? action = null)
    {
        if (StatusLine is not null) StatusLine.Text = message;
        ShowToast(message, icon, actionText, action, 12);
    }

    protected override void OnClosed(EventArgs e)
    {
        _qrFileShareServer?.Dispose();
        _qrFileShareServer = null;
        _powerHwndSource?.RemoveHook(PowerBroadcastWndProc);
        _powerHwndSource = null;
        if (_powerCountdownWindow is not null)
        {
            _powerCountdownWindow.Close();
            _powerCountdownWindow = null;
        }
        var core = App.Core;
        if (core?.PowerGuard is not null)
        {
            core.PowerGuard.CountdownTick -= OnCorePowerCountdownTick;
            core.PowerGuard.ActionCompleted -= OnCorePowerActionCompleted;
            core.PowerGuard.PreExecuteCheck = null;
        }
        if (core?.Schedules is not null) core.Schedules.MissedRunDetected -= OnCoreMissedRunDetected;
        base.OnClosed(e);
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        UpdateWindowStateGlyphs();
        ThemeManager.ApplyWindowCornerRegion(this);
    }

    private void OnWindowCornerSizeChanged(object? sender, SizeChangedEventArgs e) => ThemeManager.ApplyWindowCornerRegion(this);

    private void UpdateWindowStateGlyphs()
    {
        if (MaximizeGlyph is null || RestoreGlyph is null || MaximizeButton is null) return;
        var maximized = WindowState == WindowState.Maximized;
        MaximizeGlyph.Visibility = maximized ? Visibility.Collapsed : Visibility.Visible;
        RestoreGlyph.Visibility = maximized ? Visibility.Visible : Visibility.Collapsed;
        MaximizeButton.ToolTip = maximized ? "Restore" : "Maximize";
        System.Windows.Automation.AutomationProperties.SetName(MaximizeButton, maximized ? "Restore" : "Maximize");
    }

    // TASK 0.53 (Feature F12 / B6): context-menu Retry for a Stalled row
    // (RowMenu_RetryStalled). Distinct from toolbar/inline Resume, same pipeline.
    private void OnRowRetryMenuClick(object sender, RoutedEventArgs e)
    {
        if (MenuTargetRow() is not { } row) return;
        if (row.State == DownloadState.Stalled
            ? _manager.RetryStalledRow(row)
            : _manager.RetryRow(row))
        {
            StatusLine.Text = $"Retrying {row.FileNameText}.";
            ShowToast($"Retrying {row.FileNameText}", "🔄");
        }
        e.Handled = true;
    }

    private static DownloadRow? RowFrom(object sender)
        => (sender as FrameworkElement)?.DataContext as DownloadRow;

    private void OnRowPauseClick(object sender, RoutedEventArgs e)
    {
        if (RowFrom(sender) is not { } row) return;
        _manager.Pause(row);
        Services.CrashReportingHost.LogBreadcrumb("download", "paused");
        StatusLine.Text = $"Pausing {row.FileNameText}.";
        e.Handled = true;
    }

    private void OnRowResumeClick(object sender, RoutedEventArgs e)
    {
        if (RowFrom(sender) is not { } row) return;
        _manager.Resume(row);
        Services.CrashReportingHost.LogBreadcrumb("download", "resumed");
        StatusLine.Text = $"Resuming {row.FileNameText}.";
        e.Handled = true;
    }

    private void OnRowRetryClick(object sender, RoutedEventArgs e)
    {
        if (RowFrom(sender) is not { } row) return;
        // TASK 0.53 (Feature F12 / B6): a Stalled row retries through the
        // audited RetryStalledRow path (stall-retry audit line).
        if (row.State == DownloadState.Stalled
            ? _manager.RetryStalledRow(row)
            : _manager.RetryRow(row))
        {
            Services.CrashReportingHost.LogBreadcrumb("download", "retry requested");
            StatusLine.Text = $"Retrying {row.FileNameText}.";
        }
        e.Handled = true;
    }

    private void OnRowCopyErrorClick(object sender, RoutedEventArgs e)
    {
        if (RowFrom(sender) is not { } row) return;
        try
        {
            Clipboard.SetText(row.ErrorLogText);
            StatusLine.Text = "Copied error log to clipboard";
            PulseStatusLine();
        }
        catch (Exception ex)
        {
            StatusLine.Text = "Copy failed: " + ex.Message;
        }
        e.Handled = true;
    }

    // Clipboard confirmation without a modal: a short scale/opacity pulse on
    // the footer status line. RenderTransform keeps the footer layout fixed.
    private void PulseStatusLine()
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        var flash = new DoubleAnimationUsingKeyFrames
        {
            Duration = TimeSpan.FromMilliseconds(220),
            FillBehavior = FillBehavior.Stop
        };
        flash.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromPercent(0)));
        flash.KeyFrames.Add(new EasingDoubleKeyFrame(0.45, KeyTime.FromPercent(0.32),
            new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        flash.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromPercent(1),
            new QuadraticEase { EasingMode = EasingMode.EaseInOut }));
        StatusLine.BeginAnimation(OpacityProperty, flash);

        if (StatusLine.RenderTransform is not ScaleTransform scale)
        {
            scale = new ScaleTransform(1, 1);
            StatusLine.RenderTransformOrigin = new Point(0, 0.5);
            StatusLine.RenderTransform = scale;
        }

        var bump = new DoubleAnimationUsingKeyFrames
        {
            Duration = TimeSpan.FromMilliseconds(220),
            FillBehavior = FillBehavior.Stop
        };
        bump.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromPercent(0)));
        bump.KeyFrames.Add(new EasingDoubleKeyFrame(1.035, KeyTime.FromPercent(0.32),
            new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        bump.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromPercent(1),
            new QuadraticEase { EasingMode = EasingMode.EaseInOut }));
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, bump);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, bump);
    }

    private void OnRowOpenFolderClick(object sender, RoutedEventArgs e)
    {
        if (RowFrom(sender) is not { } row) return;
        OpenContainingFolder(row);
        e.Handled = true;
    }

    private void OnRowCopyReferrerClick(object sender, RoutedEventArgs e)
    {
        if (RowFrom(sender) is not { } row) return;
        CopyReferrer(row);
        e.Handled = true;
    }

    private void OnRowDeleteClick(object sender, RoutedEventArgs e)
    {
        if (RowFrom(sender) is not { } row) return;
        var ask = new RemoveDownloadDialog(row.FileNameText, 1) { Owner = this };
        if (ask.ShowDialog() != true) { e.Handled = true; return; }
        Services.CrashReportingHost.LogBreadcrumb("download", "removed from list");
        if (ask.DeleteFromDisk)
        {
            RemoveRow(row, Gannet.Core.Engine.RowDeleteCleanupMode.PayloadAndControlFile);
            StatusLine.Text = $"Deleted {row.FileNameText} from disk and removed from list.";
        }
        else
        {
            RemoveRow(row, Gannet.Core.Engine.RowDeleteCleanupMode.NeitherKeepAllFiles);
            StatusLine.Text = $"Removed {row.FileNameText} from the list. The file was kept.";
            ShowUndoToast($"Removed {row.FileNameText}", "🗑️", () => RestoreRows(new[] { row }));
        }
        e.Handled = true;
    }

    private void OnRowMoreClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement source || RowFrom(sender) is not { } row) return;
        _rowMenuRow = row;
        _rowMenuAnchor = source;
        Downloads.SelectedItem = row;
        BuildRowMenu(row);
        OpenPopover(RowMenu, source, alignRight: true);
        e.Handled = true;
    }

    private void OnToggleDropTargetMenu(object sender, RoutedEventArgs e)
    {
        var show = sender is MenuItem item ? item.IsChecked : !_settings.DropTargetVisible;
        ToggleDropTarget(show);
    }

    private void OnCopyReferrerMenu(object sender, RoutedEventArgs e)
    {
        var row = MenuTargetRow();
        if (row is null || !row.HasReferrer)
        {
            StatusLine.Text = "No referrer was captured for the selected download.";
            return;
        }
        CopyReferrer(row);
    }

    private void OnCopyDownloadUrl(object sender, RoutedEventArgs e)
    {
        if (MenuTargetRow() is not { } row) return;
        try
        {
            Clipboard.SetText(row.Url);
            StatusLine.Text = "Download URL copied to the clipboard.";
        }
        catch (Exception ex)
        {
            StatusLine.Text = "Copy failed: " + ex.Message;
        }
    }

    // Menu commands that act on one task use the row that opened the menu, not
    // whichever row happens to be SelectedItem in a multi-selection. The
    // tracked row is cleared when the menu closes, so click ordering and the
    // non-menu callers fall back to the selection.
    private DownloadRow? MenuTargetRow()
        => _rowMenuRow ?? Downloads.SelectedItem as DownloadRow;

    private void OnBrowserIntegration(object sender, RoutedEventArgs e) => OnSettings(sender, e);

    private void CopyReferrer(DownloadRow row)
    {
        if (!row.HasReferrer) return;
        try
        {
            Clipboard.SetText(row.Referrer);
            StatusLine.Text = "Referrer URL copied to the clipboard.";
        }
        catch (Exception ex)
        {
            StatusLine.Text = "Copy failed: " + ex.Message;
        }
    }

    private void OpenContainingFolder(DownloadRow row)
    {
        try
        {
            if (File.Exists(row.TargetPath))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{row.TargetPath}\"")
                {
                    UseShellExecute = true
                });
                return;
            }
            var dir = Path.GetDirectoryName(row.TargetPath) ?? "";
            if (Directory.Exists(dir))
            {
                Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
                return;
            }
            StatusLine.Text = "The download folder no longer exists.";
        }
        catch (Exception ex)
        {
            StatusLine.Text = "Open folder failed: " + ex.Message;
        }
    }

    private void OpenFileOrFolder(DownloadRow row)
    {
        try
        {
            if (File.Exists(row.TargetPath))
            {
                Process.Start(new ProcessStartInfo(row.TargetPath) { UseShellExecute = true });
                return;
            }
        }
        catch { }
        OpenContainingFolder(row);
    }

    // Appearance has two layers: ThemeManager swaps the DynamicResource palette
    // (and the DWM frame) while typography updates the same theme dictionary so
    // popups and the main surface stay in sync.
    internal void ApplyAppearance()
    {
        var familyName = string.IsNullOrWhiteSpace(_settings.AppearanceFontFamily)
            ? "Segoe UI"
            : _settings.AppearanceFontFamily;
        var family = new FontFamily(familyName);
        var size = _settings.AppearanceFontSize > 0 ? _settings.AppearanceFontSize : 13;

        ThemeManager.Apply(_settings.AppearanceTheme);
        ThemeManager.SetTypography(familyName, size);
        _tray?.UpdateTheme(!ThemeManager.IsDark(_settings.AppearanceTheme));
        foreach (var row in _manager.Rows)
            row.RefreshAppearance();
        Downloads.FontFamily = family;
        Downloads.FontSize = size;
        ThemeManager.ApplyWindowChrome(this, _settings.AppearanceTheme);
        UpdateViewState();
    }

    private void OnAppearance(object sender, RoutedEventArgs e)
    {
        var dialog = new AppearanceDialog(_settings) { Owner = this };
        if (dialog.ShowDialog() != true || !dialog.Commit(_settings)) return;
        _settings.Save();
        ApplyAppearance();
    }

    private void OnToggleCompactDensity(object sender, RoutedEventArgs e)
    {
        _settings.CompactRowDensity = !_settings.CompactRowDensity;
        if (CompactDensityMenuItem is not null) CompactDensityMenuItem.IsChecked = _settings.CompactRowDensity;
        _settings.Save();
        ApplyRowDensity();
        ShowToast(_settings.CompactRowDensity ? "Compact row density enabled" : "Standard row density enabled", "📐");
    }

    private void ApplyRowDensity()
    {
        var compact = _settings.CompactRowDensity;
        var height = compact ? 54.0 : 76.0;
        var badgeVisibility = compact ? Visibility.Collapsed : Visibility.Visible;
        var progressMargin = compact ? new Thickness(0, 5, 0, 0) : new Thickness(0, 9, 0, 0);
        if (Application.Current is not null)
        {
            Application.Current.Resources["DownloadRowHeight"] = height;
            Application.Current.Resources["OptionalRowBadgeVisibility"] = badgeVisibility;
            Application.Current.Resources["RowProgressMargin"] = progressMargin;
        }
        Resources["DownloadRowHeight"] = height;
        Resources["OptionalRowBadgeVisibility"] = badgeVisibility;
        Resources["RowProgressMargin"] = progressMargin;
    }

    // --- View mode (Normal / Torrent) ----------------------------------------
    // Chrome organisation only. Rows, status filters and both engines are
    // untouched: the mode decides which option surfaces are shown, never which
    // transfers exist. Each mode keeps every shared surface.
    internal DownloadUiMode _uiMode = DownloadUiMode.Normal;
    private bool _applyingUiMode;

    private IEnumerable<(string Key, FrameworkElement Element)> UiModeSurfaces()
    {
        yield return ("toolbar.grabber", ToolbarGrabberButton);
        yield return ("toolbar.seeding", ToolbarSeedingButton);
        yield return ("toolbar.caps", ToolbarCapsButton);
        yield return ("header.smart-scheduler-panel", SchedPanelButton);
        yield return ("status.alternate-speed", StatusBarAlternateSpeedToggle);
        yield return ("menu.site-grabber", MenuSiteGrabber);
        yield return ("menu.add-batch-download", MenuAddBatch);
        yield return ("menu.stream-variant-picker", MenuVariantPicker);
        yield return ("menu.audio-extraction", MenuAudioExtract);
        yield return ("menu.seed-existing-torrent", MenuSeedExistingTorrent);
        yield return ("menu.smart-magnet-resolver", MenuSmartMagnet);
        yield return ("menu.torrent-doctor", MenuTorrentDoctor);
        yield return ("menu.intelligent-seeding", MenuIntelligentSeeding);
        yield return ("menu.smart-scheduler", MenuSmartScheduler);
        yield return ("menu.rules", MenuRules);
        yield return ("menu.resource-protection", MenuWatchdog);
        yield return ("menu.swarm-balance", MenuSwarmBalance);
        yield return ("menu.health-score", MenuHealth);
        yield return ("menu.piece-priority", MenuPiece);
        yield return ("menu.swarm-recovery", MenuSwarm);
        yield return ("menu.vpn-guard", MenuVpn);
        yield return ("menu.per-torrent-overrides", MenuPerTorrentOverrides);
        yield return ("toolbar.torrent-tools", ToolsButton);
        yield return ("menu.torrent-tools", MenuTorrentTools);
        // The divider after the entry has nothing to divide when the entry is
        // hidden, so it follows the same key.
        yield return ("menu.torrent-tools", MenuTorrentToolsSeparator);
        // In Torrent mode the tools page is the single front door; the classic
        // submenu stays available in Normal mode as the fallback.
        yield return ("menu.advanced-panels", MenuAdvancedPanels);
    }

    private void InitializeUiMode()
    {
        _uiMode = UiModePolicy.Parse(_settings.UiMode);
        ApplyUiMode();
    }

    private void ApplyUiMode()
    {
        _applyingUiMode = true;
        try
        {
            // Setting IsChecked raises Checked on the rail pills, so
            // _applyingUiMode prevents programmatic mirroring from re-entering
            // SetUiMode.
            UiModeNormalRadio.IsChecked = _uiMode == DownloadUiMode.Normal;
            UiModeTorrentRadio.IsChecked = _uiMode == DownloadUiMode.Torrent;
            UiModeMenuNormal.IsChecked = _uiMode == DownloadUiMode.Normal;
            UiModeMenuTorrent.IsChecked = _uiMode == DownloadUiMode.Torrent;

            foreach (var (key, element) in UiModeSurfaces())
            {
                element.Visibility = UiModePolicy.IsSurfaceVisible(_uiMode, key)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            }

            // Tool cards follow the same registry as their menu counterparts and
            // the current search; headings with nothing to show disappear.
            SyncToolVisibility();
            SyncStatusModeChip();
            UpdateSwarmCard();
            LayoutModeThumb(animate: _modeSwitchLaidOut);
        }
        finally
        {
            _applyingUiMode = false;
        }
    }

    // The workspace switch is one physical control: a light thumb that slides,
    // stretches slightly and glows when the mode changes. Reduced-motion users
    // get the same end state without the travel, and a resize re-lays it out
    // silently so the switch never animates because of a window drag.
    private bool _modeSwitchLaidOut;

    private void OnModeTrackSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var firstLayout = !_modeSwitchLaidOut;
        _modeSwitchLaidOut = true;
        LayoutModeThumb(animate: firstLayout && _uiMode == DownloadUiMode.Torrent);
    }

    private void LayoutModeThumb(bool animate)
    {
        if (ModeTrack is null || ModeThumbLayer is null || ModeThumbShift is null) return;
        var width = ModeTrack.ActualWidth;
        if (width <= 0) return;
        var half = width / 2;
        ModeThumbLayer.Width = half;

        var target = (_uiMode == DownloadUiMode.Torrent ? 1 : 0) * half;
        var travel = Math.Abs(ModeThumbShift.X - target);
        if (!animate || !SystemParameters.ClientAreaAnimation || travel < 0.5)
        {
            ModeThumbShift.BeginAnimation(TranslateTransform.XProperty, null);
            ModeThumbShift.X = target;
            return;
        }

        var slide = new DoubleAnimation(ModeThumbShift.X, target, TimeSpan.FromMilliseconds(240))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        ModeThumbShift.BeginAnimation(TranslateTransform.XProperty, slide);

        if (ModeThumbScale is not null)
        {
            ModeThumbScale.CenterX = half / 2;
            ModeThumbScale.CenterY = ModeThumbLayer.ActualHeight / 2;
            var stretch = new DoubleAnimationUsingKeyFrames
            {
                Duration = TimeSpan.FromMilliseconds(340),
                FillBehavior = FillBehavior.Stop
            };
            stretch.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromPercent(0)));
            stretch.KeyFrames.Add(new EasingDoubleKeyFrame(1.045, KeyTime.FromPercent(0.28),
                new QuadraticEase { EasingMode = EasingMode.EaseOut }));
            stretch.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromPercent(1),
                new QuadraticEase { EasingMode = EasingMode.EaseInOut }));
            ModeThumbScale.BeginAnimation(ScaleTransform.ScaleXProperty, stretch);
        }

        var halo = new DoubleAnimationUsingKeyFrames
        {
            Duration = TimeSpan.FromMilliseconds(460),
            FillBehavior = FillBehavior.Stop
        };
        halo.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromPercent(0)));
        halo.KeyFrames.Add(new EasingDoubleKeyFrame(0.5, KeyTime.FromPercent(0.16),
            new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        halo.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromPercent(1),
            new QuadraticEase { EasingMode = EasingMode.EaseIn }));
        ModeThumbHalo.BeginAnimation(OpacityProperty, halo);
    }

    // The rail pill vanishes with the rail, so the footer keeps a compact mode
    // switch for that state - the mode is never invisible or unreachable.
    private void SyncStatusModeChip()
    {
        if (StatusModeButton is null) return;
        var railHidden = CategoryColumn is null || CategoryColumn.Width.Value <= 0;
        StatusModeButton.Visibility = railHidden ? Visibility.Visible : Visibility.Collapsed;
        if (railHidden)
        {
            StatusModeButton.Content = string.Format(
                Strings.Get("mode-switch-label"),
                Strings.Get(_uiMode == DownloadUiMode.Torrent ? "mode-torrent" : "mode-normal"));
        }
    }

    private void OnStatusModeToggle(object sender, RoutedEventArgs e)
        => SetUiMode(_uiMode == DownloadUiMode.Torrent
            ? DownloadUiMode.Normal
            : DownloadUiMode.Torrent);

    private readonly ModeSwitchCoordinator _modeSwitchCoordinator = new();

    internal void SetUiMode(DownloadUiMode mode)
    {
        _modeSwitchCoordinator.RequestSwitch(mode, ApplyRequestedUiMode);
    }

    private void ApplyRequestedUiMode(DownloadUiMode mode)
    {
        if (mode != _uiMode)
        {
            var closedToolsPage = mode != DownloadUiMode.Torrent && _toolsViewActive;
            _uiMode = mode;
            // The Torrent tools page is torrent chrome: leaving Torrent mode
            // returns to the list instead of stranding a torrent page on screen.
            if (closedToolsPage) ShowTools(false);
            _settings.UiMode = UiModePolicy.Serialize(mode);
            try { _settings.Save(); }
            catch (Exception ex) { try { DownloadStore.Audit($"ui-mode: save failed ({ex.Message})"); } catch { } }
            StatusLine.Text = mode == DownloadUiMode.Torrent
                ? "Interface mode: Torrents - normal download options are hidden."
                : "Interface mode: Normal downloads - torrent options are hidden.";
            if (closedToolsPage)
            {
                ShowToast(Strings.Get("tools-closed"), "🧰");
            }
        }
        ApplyUiMode();
        // Toolbar visibility is composed from user configuration AND the mode,
        // so it must be recomputed here as well as on resize/customize.
        ApplyToolbar();
    }

    private void OnUiModeChecked(object sender, RoutedEventArgs e)
    {
        if (_applyingUiMode) return;
        if (sender is not FrameworkElement { Tag: string tag }) return;
        SetUiMode(UiModePolicy.Parse(tag));
    }

    private void OnUiModeMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string tag }) return;
        SetUiMode(UiModePolicy.Parse(tag.StartsWith("mode:", StringComparison.OrdinalIgnoreCase)
            ? tag["mode:".Length..]
            : tag));
    }

    // --- Torrent tools page ----------------------------------------------------
    // One organised page for every torrent panel: grouped cards, left click opens
    // that specific panel, right click offers the same list. The shell supplies
    // the openers; grouping and order come from the pure Core catalog.
    private bool _toolsViewActive;
    private bool _toolsClosing;
    private int _toolsCloseToken;
    private string _toolFilter = string.Empty;
    private readonly List<(TorrentTool Tool, Button Card)> _toolCards = new();
    private readonly List<(TextBlock Heading, Panel Wrap)> _toolGroups = new();

    // Tool copy lives in the Core catalog as English source text; the shipped
    // locales override it by stable id, with the catalog text as the fallback
    // for any key a locale does not define yet.
    private static string ToolTitle(TorrentTool tool)
        => Strings.GetOr("tool." + tool.Id + ".title", tool.Title);

    private static string ToolDescription(TorrentTool tool)
        => Strings.GetOr("tool." + tool.Id + ".desc", tool.Description);

    private static string GroupTitle(string group) => group switch
    {
        TorrentToolCatalog.Diagnose => Strings.GetOr("tool.group.diagnose", group),
        TorrentToolCatalog.SeedingAndPeers => Strings.GetOr("tool.group.seeding", group),
        TorrentToolCatalog.Automation => Strings.GetOr("tool.group.automation", group),
        TorrentToolCatalog.FindAndFix => Strings.GetOr("tool.group.findfix", group),
        TorrentToolCatalog.Configuration => Strings.GetOr("tool.group.config", group),
        TorrentToolCatalog.Utilities => Strings.GetOr("tool.group.utilities", group),
        TorrentToolCatalog.Diagnostics => Strings.GetOr("tool.group.diagnostics", group),
        _ => group
    };

    private void BuildToolsPage()
    {
        if (ToolsGroups is null) return;
        ToolsGroups.Children.Clear();
        _toolCards.Clear();

        _toolGroups.Clear();
        var sectionStyle = (Style)FindResource("DialogSectionTitleStyle");
        foreach (var group in TorrentToolCatalog.GroupOrder)
        {
            var heading = new TextBlock
            {
                Text = GroupTitle(group),
                Style = sectionStyle,
                Margin = new Thickness(2, 10, 0, 10)
            };
            ToolsGroups.Children.Add(heading);

            // Two fluid columns fill the stage at every window width: fixed
            // 320px cards left a dead lane on wide monitors.
            var wrap = new UniformGrid { Columns = 2 };
            foreach (var tool in TorrentToolCatalog.InGroup(group))
            {
                var card = BuildToolCard(tool);
                _toolCards.Add((tool, card));
                wrap.Children.Add(card);
            }
            ToolsGroups.Children.Add(wrap);
            _toolGroups.Add((heading, wrap));
        }

        ApplyUiMode();
        RebuildToolsContextMenu();
    }

    // The right-click list mirrors what is on screen: the active filter and the
    // mode decide which groups and entries appear, so it never offers a tool the
    // page is currently hiding.
    private void RebuildToolsContextMenu()
    {
        if (ToolsScroll is null) return;
        var menu = new ContextMenu();
        foreach (var group in TorrentToolCatalog.GroupOrder)
        {
            var tools = TorrentToolCatalog.InGroup(group)
                .Where(t => UiModePolicy.IsSurfaceVisible(_uiMode, t.SurfaceKey)
                    && ToolMatchesSearch(t, _toolFilter))
                .ToList();
            if (tools.Count == 0) continue;
            menu.Items.Add(new MenuItem { Header = GroupTitle(group), IsEnabled = false });
            foreach (var tool in tools)
            {
                var title = ToolTitle(tool);
                var item = new MenuItem
                {
                    Header = tool.Shortcut is null ? title : $"{title}  ({tool.Shortcut})"
                };
                var id = tool.Id;
                item.Click += (_, _) => OpenTool(id);
                menu.Items.Add(item);
            }
            menu.Items.Add(new Separator());
        }
        if (menu.Items.Count == 0)
        {
            menu.Items.Add(new MenuItem { Header = "No tools match that search.", IsEnabled = false });
        }
        ToolsScroll.ContextMenu = menu;
    }

    private Button BuildToolCard(TorrentTool tool)
    {
        var titleText = ToolTitle(tool);
        var descriptionText = ToolDescription(tool);
        var title = new TextBlock
        {
            Text = titleText,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        title.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(title);
        if (tool.Shortcut is not null)
        {
            var shortcut = new TextBlock
            {
                Text = tool.Shortcut,
                FontSize = 10.5
            };
            shortcut.SetResourceReference(TextBlock.FontFamilyProperty, "MonoFontFamily");
            shortcut.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            var chip = new Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(5, 1, 5, 1),
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = shortcut
            };
            chip.SetResourceReference(Border.BackgroundProperty, "GlassButtonHoverBrush");
            Grid.SetColumn(chip, 1);
            head.Children.Add(chip);
        }

        var content = new StackPanel();
        content.Children.Add(head);
        var description = new TextBlock
        {
            Text = descriptionText,
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 5, 0, 0),
            MaxHeight = 32
        };
        description.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        content.Children.Add(description);

        var card = new Button
        {
            Style = (Style)FindResource("ToolCardStyle"),
            MinHeight = 84,
            Margin = new Thickness(0, 0, 12, 12),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(14, 10, 14, 10),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Top,
            Content = content,
            Tag = tool.Id,
            ToolTip = tool.Shortcut is null ? titleText : $"{titleText}  ({tool.Shortcut})"
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(card, "ToolCard-" + tool.Id);
        System.Windows.Automation.AutomationProperties.SetName(card, titleText);
        card.Click += OnToolCardClick;

        var menu = new ContextMenu();
        var open = new MenuItem { Header = Strings.Format("tools-open", titleText) };
        var id = tool.Id;
        open.Click += (_, _) => OpenTool(id);
        menu.Items.Add(open);
        if (tool.Shortcut is not null)
            menu.Items.Add(new MenuItem
            {
                Header = Strings.Format("tools-shortcut", tool.Shortcut),
                IsEnabled = false
            });
        card.ContextMenu = menu;
        return card;
    }

    private void OnToolCardClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id }) OpenTool(id);
    }

    private void OnToolsSearchChanged(object sender, TextChangedEventArgs e)
    {
        _toolFilter = ToolsSearchBox?.Text?.Trim() ?? string.Empty;
        if (ToolsSearchClear is not null)
        {
            ToolsSearchClear.Visibility = _toolFilter.Length > 0
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
        SyncToolVisibility();
        RebuildToolsContextMenu();
        ToolsScroll?.ScrollToTop();
    }

    private void OnClearToolsSearch(object sender, RoutedEventArgs e)
    {
        if (ToolsSearchBox is null) return;
        ToolsSearchBox.Text = string.Empty;
        ToolsSearchBox.Focus();
    }

    private void OnToolsSearchKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        var key = e.Key == System.Windows.Input.Key.System && e.SystemKey == System.Windows.Input.Key.Enter
            ? System.Windows.Input.Key.Enter
            : e.Key;
        switch (key)
        {
            case System.Windows.Input.Key.Escape:
                // First Esc clears the filter, a second one leaves the page.
                if (ToolsSearchBox is not null && ToolsSearchBox.Text.Length > 0)
                    ToolsSearchBox.Text = string.Empty;
                else
                    ShowTools(false);
                e.Handled = true;
                break;
        }
    }

    private static bool ToolMatchesSearch(TorrentTool tool, string filter)
    {
        if (filter.Length == 0) return true;
        static bool Hit(string? text, string needle)
            => text is not null && text.Contains(needle, StringComparison.OrdinalIgnoreCase);
        // Localized copy first, then the English source: a user typing the
        // product name still finds the card in a translated locale.
        return Hit(ToolTitle(tool), filter)
            || Hit(ToolDescription(tool), filter)
            || Hit(tool.Title, filter)
            || Hit(tool.Description, filter)
            || Hit(tool.Id, filter)
            || Hit(GroupTitle(tool.Group), filter)
            || Hit(tool.Group, filter)
            || Hit(tool.Shortcut, filter);
    }

    // One place decides which cards are on the page: mode scope from the Core
    // policy AND the current search. Headings with no visible card disappear,
    // and an empty result says so instead of leaving a blank canvas.
    private void SyncToolVisibility()
    {
        if (ToolsView is null) return;
        foreach (var (tool, card) in _toolCards)
        {
            card.Visibility = UiModePolicy.IsSurfaceVisible(_uiMode, tool.SurfaceKey)
                && ToolMatchesSearch(tool, _toolFilter)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
        foreach (var (heading, wrap) in _toolGroups)
        {
            heading.Visibility = wrap.Children.OfType<Button>()
                .Any(card => card.Visibility == Visibility.Visible)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
        var visible = _toolCards.Count(p => p.Card.Visibility == Visibility.Visible);
        if (ToolsEmptyText is not null)
        {
            ToolsEmptyText.Visibility = visible > 0
                ? Visibility.Collapsed
                : Visibility.Visible;
        }
        // A count next to the title answers "did my search find anything?"
        // without making the user scan the cards.
        if (ToolsResultBadge is not null)
        {
            ToolsResultBadge.Visibility = _toolFilter.Length > 0
                ? Visibility.Visible
                : Visibility.Collapsed;
            if (ToolsResultCount is not null)
                ToolsResultCount.Text = $"{visible} / {_toolCards.Count}";
        }
    }

    internal void OpenTool(string id)
    {
        var args = new RoutedEventArgs();
        switch (id)
        {
            case "doctor": OnOpenDoctor(this, args); break;
            case "health": OnOpenHealth(this, args); break;
            case "linter": OnOpenLinter(this, args); break;
            case "swarm-recovery": OnOpenSwarm(this, args); break;
            case "observer": OnOpenObserver(this, args); break;
            case "seeding": OnOpenSeeding(this, args); break;
            case "piece-priority": OnOpenPiece(this, args); break;
            case "swarm-balance": OnOpenBalance(this, args); break;
            case "vpn-guard": OnOpenVpn(this, args); break;
            case "scheduler": OnOpenScheduler(this, args); break;
            case "rules": OnOpenRules(this, args); break;
            case "watchdog": OnOpenWatchdog(this, args); break;
            case "resolver": OnOpenResolver(this, args); break;
            case "overrides": OnOpenOverrides(this, args); break;
            case "settings-surface": OnOpenSettings(this, args); break;
            case "profiles": OnOpenProfiles(this, args); break;
            case "queue": OnOpenQueue(this, args); break;
            case "scanner": OnOpenScanner(this, args); break;
            case "variant-picker": OnOpenPicker(this, args); break;
            case "audio-extraction": OnOpenAudioExtract(this, args); break;
            case "dvr": OnOpenDvr(this, args); break;
            case "site-grabber": OnOpenGrabberUi(this, args); break;
            case "toolbar-responsive": OnOpenToolbarResponsive(this, args); break;
            case "speed-graph": OnOpenSpeedGraph(this, args); break;
            case "toast-preferences": OnOpenToastPreferences(this, args); break;
            case "soak": OnOpenSoak(this, args); break;
            default:
                StatusLine.Text = Strings.Format("tools-unknown", id);
                break;
        }
    }

    private void OnToggleTools(object sender, RoutedEventArgs e) => ShowTools(!_toolsViewActive);
    private void OnOpenToolsMenu(object sender, RoutedEventArgs e) => ShowTools(true);
    private void OnCloseTools(object sender, RoutedEventArgs e) => ShowTools(false);

    internal void ShowTools(bool show)
    {
        if (ToolsView is null || DownloadView is null) return;

        if (show)
        {
            // A reopen during the exit fade takes the page back immediately.
            _toolsClosing = false;
            _toolsCloseToken++;
            ToolsView.BeginAnimation(OpacityProperty, null);
            ToolsView.Opacity = 1;
            ToolsView.IsHitTestVisible = true;
            _toolsViewActive = true;
            if (_scheduleViewActive)
            {
                _scheduleViewActive = false;
                ScheduleView.Visibility = Visibility.Collapsed;
                SchedulerButton.Tag = null;
                RestoreNormalSidebarFromSchedule();
            }
            ToolsView.Visibility = Visibility.Visible;
            DownloadView.Visibility = Visibility.Collapsed;
            if (ToolsButton is not null) ToolsButton.Tag = "active";

            // Every visit starts from the full list; a leftover filter would
            // hide cards the user did not mean to hide.
            if (ToolsSearchBox is not null) ToolsSearchBox.Text = string.Empty;
            ToolsScroll?.ScrollToTop();
            ToolsSearchBox?.Focus();
            StatusLine.Text = Strings.Get("tools-status-hint");
            AnimateToolCardsEntrance();
            return;
        }

        _toolsViewActive = false;
        if (ToolsButton is not null) ToolsButton.Tag = null;
        if (ToolsView.Visibility != Visibility.Visible)
        {
            ToolsView.Visibility = Visibility.Collapsed;
            DownloadView.Visibility = Visibility.Visible;
            return;
        }

        // The harness and reduced-motion sessions collapse synchronously; the
        // smoke asserts visibility right after leaving the page.
        if (App.SmokeMode || !SystemParameters.ClientAreaAnimation)
        {
            ToolsView.BeginAnimation(OpacityProperty, null);
            ToolsView.Opacity = 1;
            ToolsView.Visibility = Visibility.Collapsed;
            DownloadView.Visibility = Visibility.Visible;
            return;
        }

        // Mirror of the entrance: a short fade over the list, then collapse once
        // the last frame is gone. A reopen bumps the token and cancels it.
        _toolsClosing = true;
        ToolsView.IsHitTestVisible = false;
        var token = ++_toolsCloseToken;
        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(160))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn }
        };
        fade.Completed += (_, _) =>
        {
            if (!_toolsClosing || token != _toolsCloseToken) return;
            _toolsClosing = false;
            ToolsView.BeginAnimation(OpacityProperty, null);
            ToolsView.Opacity = 1;
            ToolsView.Visibility = Visibility.Collapsed;
            ToolsView.IsHitTestVisible = true;
            // The list is transparent over the same canvas, so revealing it
            // before the page has dissolved would bleed the two together.
            DownloadView.Visibility = Visibility.Visible;
        };
        ToolsView.BeginAnimation(OpacityProperty, fade);
    }

    // A page-opening transition only: each card fades and rises 10px, staggered
    // through the groups so the list assembles in reading order. Delays cap out
    // so the last row never waits on the first. Reduced-motion users, and the
    // smoke harness (which reads Visibility, never opacity), skip it entirely.
    private void AnimateToolCardsEntrance()
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        const int staggerMs = 16;
        const int maxSteps = 10;
        var order = 0;
        var delayFor = new Func<int, TimeSpan>(i =>
            TimeSpan.FromMilliseconds(Math.Min(i, maxSteps) * staggerMs));

        void Rise(FrameworkElement element)
        {
            var delay = delayFor(order);
            if (element.RenderTransform is not TranslateTransform shift)
            {
                shift = new TranslateTransform();
                element.RenderTransform = shift;
            }
            element.Opacity = 0;
            shift.Y = 10;
            element.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1,
                TimeSpan.FromMilliseconds(260))
            {
                BeginTime = delay,
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            });
            shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, 0,
                TimeSpan.FromMilliseconds(320))
            {
                BeginTime = delay,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
            order++;
        }

        // Headings lead the row of cards they title, so the page assembles in
        // reading order instead of cards appearing under static labels.
        foreach (var (heading, wrap) in _toolGroups)
        {
            if (heading.Visibility == Visibility.Visible) Rise(heading);
            foreach (var card in wrap.Children.OfType<Button>())
            {
                if (card.Visibility == Visibility.Visible) Rise(card);
            }
        }
    }

    // --- Toolbar (IDM 4 styles + Customize dialog) -----------------------------
    // Each command button carries x:Name'd icon Path and label TextBlock so the
    // style can rescale them; visibility is driven by _settings.ToolbarItems.
    private static readonly string[] ToolbarItemIds =
    {
        "resume",
        "stop",
        "clear-completed",
        "grabber",
        "import",
        "export",
        "appearance",
        "settings"
    };

    private enum ToolbarDensityTier
    {
        Full,
        Compact,
        IconOnly
    }

    private ToolbarDensityTier _toolbarDensity = ToolbarDensityTier.Full;

    private void OnToolbarPreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        if (sender is ScrollViewer sv && sv.ScrollableWidth > 0)
        {
            var target = Math.Clamp(sv.HorizontalOffset + DownloadsWheelPixels(e.Delta), 0, sv.ScrollableWidth);
            sv.ScrollToHorizontalOffset(target);
            e.Handled = true;
        }
    }

    private void ApplyToolbar()
    {
        var style = Math.Clamp(_settings.ToolbarStyle, 0, 3);
        var styleShowsLabels = style is not 0 and not 3;
        var isIconOnly = _toolbarDensity == ToolbarDensityTier.IconOnly;
        var isCompact = _toolbarDensity == ToolbarDensityTier.Compact;

        var items = new HashSet<string>(_settings.ToolbarItems ?? (IEnumerable<string>)ToolbarItemIds,
            StringComparer.OrdinalIgnoreCase);

        var commandButtons = new[]
        {
            ToolbarResumeButton, ToolbarStopButton, ToolbarClearCompletedButton,
            ToolbarGrabberButton, ToolbarImportButton, ToolbarExportButton,
            ToolbarAppearanceButton, ToolbarSettingsButton
        };
        var commandIds = new[]
        {
            "resume", "stop", "clear-completed", "grabber",
            "import", "export", "appearance", "settings"
        };
        var commandScopes = new[]
        {
            UiSurfaceScope.Shared, UiSurfaceScope.Shared, UiSurfaceScope.Shared,
            UiSurfaceScope.NormalOnly,
            UiSurfaceScope.Shared, UiSurfaceScope.Shared, UiSurfaceScope.Shared,
            UiSurfaceScope.Shared
        };
        var labels = new[]
        {
            ToolbarResumeLabel, ToolbarStopLabel, ToolbarClearCompletedLabel,
            ToolbarGrabberLabel, ToolbarImportLabel, ToolbarExportLabel,
            ToolbarAppearanceLabel, ToolbarSettingsLabel
        };
        var icons = new[]
        {
            ToolbarResumeIcon, ToolbarStopIcon, ToolbarClearCompletedIcon,
            ToolbarGrabberIcon, ToolbarImportIcon, ToolbarExportIcon,
            ToolbarAppearanceIcon, ToolbarSettingsIcon
        };

        for (var i = 0; i < commandButtons.Length; i++)
        {
            // User toolbar configuration AND the view mode both decide, so a
            // resize or Customize pass can never re-show a hidden mode surface.
            var show = items.Contains(commandIds[i])
                && UiModePolicy.IsSurfaceVisible(_uiMode, commandScopes[i]);
            commandButtons[i].Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            // Primary transport commands (i < 3) stay labeled in Compact tier; collapse in IconOnly.
            // Secondary commands (i >= 3) collapse to icons in both Compact and IconOnly tiers.
            var labelVisible = show && styleShowsLabels && (!isIconOnly && (!isCompact || i < 3));
            labels[i].Visibility = labelVisible ? Visibility.Visible : Visibility.Collapsed;
            labels[i].FontSize = style == 2 ? 12.5 : 11;
            labels[i].Margin = new Thickness(labelVisible ? (style == 2 ? 7 : 5) : 0, 0, 0, 0);
            icons[i].Width = icons[i].Height = style switch
            {
                0 => 15,
                1 => 13,
                2 => 16,
                3 => 20,
                _ => 13
            };
            commandButtons[i].Height = style switch
            {
                0 => 28,
                1 => 32,
                2 => 34,
                3 => 36,
                _ => 32
            };
            commandButtons[i].MinWidth = style == 0 ? 28 : (labelVisible ? 30 : 28);
            commandButtons[i].Padding = labelVisible
                ? new Thickness(style == 2 ? 9 : 7, 0, style == 2 ? 9 : 7, 0)
                : new Thickness(6, 0, 6, 0);
        }

        // Primary action: Refresh (matches Resume / Stop / Clear Completed)
        var refreshLabelVisible = styleShowsLabels && !isIconOnly;
        ToolbarRefreshButton.Height = style switch
        {
            0 => 28,
            1 => 32,
            2 => 34,
            3 => 36,
            _ => 32
        };
        ToolbarRefreshButton.MinWidth = style == 0 ? 28 : (refreshLabelVisible ? 30 : 28);
        ToolbarRefreshButton.Padding = refreshLabelVisible
            ? new Thickness(style == 2 ? 9 : 7, 0, style == 2 ? 9 : 7, 0)
            : new Thickness(6, 0, 6, 0);
        ToolbarRefreshLabel.Visibility = refreshLabelVisible ? Visibility.Visible : Visibility.Collapsed;
        ToolbarRefreshLabel.FontSize = style == 2 ? 12.5 : 11;
        ToolbarRefreshLabel.Margin = new Thickness(refreshLabelVisible ? (style == 2 ? 7 : 5) : 0, 0, 0, 0);
        ToolbarRefreshIcon.Width = ToolbarRefreshIcon.Height = style switch
        {
            0 => 15,
            1 => 13,
            2 => 16,
            3 => 20,
            _ => 13
        };

        // Secondary panels: Seeding & Caps (torrent-engine surfaces; collapse
        // in Compact and IconOnly tiers, and hide outside Torrent/All modes).
        var seedingVisible = UiModePolicy.IsSurfaceVisible(_uiMode, "toolbar.seeding");
        ToolbarSeedingButton.Visibility = seedingVisible ? Visibility.Visible : Visibility.Collapsed;
        var capsVisible = UiModePolicy.IsSurfaceVisible(_uiMode, "toolbar.caps");
        ToolbarCapsButton.Visibility = capsVisible ? Visibility.Visible : Visibility.Collapsed;
        var seedingLabelVisible = seedingVisible && styleShowsLabels && !isIconOnly && !isCompact;
        ToolbarSeedingButton.Height = style switch
        {
            0 => 28,
            1 => 32,
            2 => 34,
            3 => 36,
            _ => 32
        };
        ToolbarSeedingButton.MinWidth = style == 0 ? 28 : (seedingLabelVisible ? 30 : 28);
        ToolbarSeedingButton.Padding = seedingLabelVisible
            ? new Thickness(style == 2 ? 9 : 7, 0, style == 2 ? 9 : 7, 0)
            : new Thickness(6, 0, 6, 0);
        ToolbarSeedingLabel.Visibility = seedingLabelVisible ? Visibility.Visible : Visibility.Collapsed;
        ToolbarSeedingLabel.FontSize = style == 2 ? 12.5 : 11;
        ToolbarSeedingLabel.Margin = new Thickness(seedingLabelVisible ? (style == 2 ? 7 : 5) : 0, 0, 0, 0);
        ToolbarSeedingIcon.Width = ToolbarSeedingIcon.Height = style switch
        {
            0 => 15,
            1 => 13,
            2 => 16,
            3 => 20,
            _ => 13
        };

        var capsLabelVisible = capsVisible && styleShowsLabels && !isIconOnly && !isCompact;
        ToolbarCapsButton.Height = style switch
        {
            0 => 28,
            1 => 32,
            2 => 34,
            3 => 36,
            _ => 32
        };
        ToolbarCapsButton.MinWidth = style == 0 ? 28 : (capsLabelVisible ? 30 : 28);
        ToolbarCapsButton.Padding = capsLabelVisible
            ? new Thickness(style == 2 ? 9 : 7, 0, style == 2 ? 9 : 7, 0)
            : new Thickness(6, 0, 6, 0);
        ToolbarCapsLabel.Visibility = capsLabelVisible ? Visibility.Visible : Visibility.Collapsed;
        ToolbarCapsLabel.FontSize = style == 2 ? 12.5 : 11;
        ToolbarCapsLabel.Margin = new Thickness(capsLabelVisible ? (style == 2 ? 7 : 5) : 0, 0, 0, 0);
        ToolbarCapsIcon.Width = ToolbarCapsIcon.Height = style switch
        {
            0 => 15,
            1 => 13,
            2 => 16,
            3 => 20,
            _ => 13
        };

        var anyLeft = items.Contains("resume") || items.Contains("stop") || items.Contains("clear-completed");
        var anyMiddle = (items.Contains("grabber")
                && UiModePolicy.IsSurfaceVisible(_uiMode, "toolbar.grabber"))
            || items.Contains("import") || items.Contains("export");
        var anyRight = items.Contains("appearance") || items.Contains("settings");
        ToolbarSeparator1.Visibility = anyLeft && anyMiddle ? Visibility.Visible : Visibility.Collapsed;
        ToolbarSeparator2.Visibility = anyMiddle && anyRight ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnCustomizeToolbar(object sender, RoutedEventArgs e)
    {
        var dialog = new ToolbarCustomizationDialog(_settings, _uiMode) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        if (!dialog.Commit(_settings)) return;
        _settings.Save();
        UpdateHeaderResponsiveLayout(ActualWidth > 0 ? ActualWidth : Width);
        ApplyToolbar();
    }

    // TASK 0.95 (F17 / PANEL-TOOLBAR): opens the NEW panel. No action on load
    // beyond display state; the panel's "Customize toolbar" entry re-invokes the
    // EXISTING OnCustomizeToolbar flow above (read-only, no AutomationId rebind).
    // Panels are modeless and independent, so nothing stopped the same card or
    // menu entry from stacking identical windows. One window per tool: the
    // second open focuses the existing one and says so.
    private readonly ToolWindowRegistry _toolWindowRegistry = new();

    internal void ShowPanelOnce(string key, Func<Window> create)
    {
        var result = _toolWindowRegistry.OpenOrActivate(key, () =>
        {
            var w = create();
            w.Owner = this;
            var handle = new WpfToolWindowHandle(w);
            w.Show();
            return handle;
        });

        if (result.ActivatedExisting)
        {
            StatusLine.Text = Strings.Format("panel-already-open", result.Handle.Title);
        }
    }

    private void OnOpenToolbarResponsive(object sender, RoutedEventArgs e)
    {
        var panel = new Gannet.Shell.Views.ToolbarResponsivePanel(
            _liveSettings?.ToolbarResponsive, _settings.CompactRowDensity,
            () => OnCustomizeToolbar(this, new RoutedEventArgs())) { Owner = this };
        panel.ShowDialog();
    }

    // TASK 0.95 (F17): consumes a user-initiated density request published by the
    // panel and drives the EXISTING CompactDensityMenuItem / CompactRowDensity
    // state path — the same statements as OnToggleCompactDensity, with an explicit
    // target value. No second toggle implementation and no new state field.
    private void OnToolbarDensityChangeRequested(ToolbarDensityRequest request)
    {
        if (request is null) return;
        try
        {
            var compact = request.RequestedDensity == ToolbarDensityPreference.Compact;
            _settings.CompactRowDensity = compact;
            if (CompactDensityMenuItem is not null) CompactDensityMenuItem.IsChecked = compact;
            _settings.Save();
            ApplyRowDensity();
            ShowToast(compact ? "Compact row density enabled" : "Standard row density enabled", "📐");
        }
        catch { /* the density affordance must never fault the app */ }
    }

    // TASK 0.96 (F26 / PANEL-SPEED-GRAPH): opens the NEW additive panel. No action
    // on load beyond display state; no timer, no periodic SpeedText read, no
    // change to any existing UI state or AutomationId (AT-13).
    private void OnOpenSpeedGraph(object sender, RoutedEventArgs e)
    {
        try
        {
            _speedGraphPanel?.Close();
            var panel = new Gannet.Shell.Views.SpeedGraphPanel(_liveSettings?.SpeedGraph) { Owner = this };
            _speedGraphPanel = panel;
            panel.Closed += (_, _) =>
            {
                if (ReferenceEquals(_speedGraphPanel, panel)) _speedGraphPanel = null;
            };
            panel.Show();
        }
        catch { /* the affordance must never fault the shell */ }
    }

    // TASK 0.96 (F26): consumes a user-initiated display request published by
    // the panel and drives the panel's OWN graph visibility method. This is the
    // single consumer of the static edge — no second toggle implementation and
    // no existing UI state is changed by this handler.
    private void OnSpeedGraphDisplayToggleRequested(SpeedDisplayRequest request)
    {
        if (request is null) return;
        try { _speedGraphPanel?.SetGraphVisible(request.Visible); }
        catch { /* the display affordance must never fault the app */ }
    }

    // TASK 0.97 (F27 / PANEL-TOAST): opens the NEW additive panel. No action on
    // load beyond displaying persisted state; no native OS toast, no new
    // rendering path, no change to any existing UI state or AutomationId (AT-13).
    private void OnOpenToastPreferences(object sender, RoutedEventArgs e)
    {
        try
        {
            _toastPreferencesPanel?.Close();
            var panel = new Gannet.Shell.Views.ToastPreferencesPanel(_liveSettings?.ToastPreferences) { Owner = this };
            _toastPreferencesPanel = panel;
            panel.Closed += (_, _) =>
            {
                if (ReferenceEquals(_toastPreferencesPanel, panel)) _toastPreferencesPanel = null;
            };
            panel.Show();
        }
        catch { /* the affordance must never fault the shell */ }
    }

    // TASK 0.97: consumes a REAL delivered action observed on the PRE-EXISTING
    // CompletionActionDispatcher's guarded timer (no second loop). The service
    // records delivered/suppressed counts + journal evidence; it never fabricates
    // a toast and never queues anything for after Gannet closes (OQ7).
    private void OnToastDispatcherEvent(string eventId, ToastEventType type)
    {
        if (string.IsNullOrEmpty(eventId)) return;
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => OnToastDispatcherEvent(eventId, type)));
            return;
        }
        try { _liveSettings?.ToastPreferences?.ProcessEvent(eventId, type); }
        catch { /* toast evidence must never fault the completion dispatcher */ }
    }

    // TASK 0.97: consumes a user-initiated per-event toggle published through
    // the shipped host static edge. Only updates the new panel's own status text;
    // no second toggle implementation, no automatic display mutation.
    private void OnToastToggleRequested(ToastPreferenceRequest request)
    {
        if (request is null) return;
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => OnToastToggleRequested(request)));
            return;
        }
        try { _toastPreferencesPanel?.OnTogglePublished(request); }
        catch { /* the affordance must never fault the shell */ }
    }

    // TASK 0.98 (F28 / PANEL-SOAK): opens the NEW additive final-soak panel. No
    // action on load beyond display state; no timer, no polling, no change to any
    // existing UI state or AutomationId (AT-13).
    private void OnOpenSoak(object sender, RoutedEventArgs e)
    {
        try
        {
            _soakPanel?.Close();
            var panel = new Gannet.Shell.Views.SoakPanel(_liveSettings?.Soak) { Owner = this };
            _soakPanel = panel;
            panel.Closed += (_, _) =>
            {
                if (ReferenceEquals(_soakPanel, panel)) _soakPanel = null;
            };
            panel.Show();
        }
        catch { /* the affordance must never fault the shell */ }
    }

    // TASK 0.99 (F29): opt-in native toast settings panel. No existing id rebind.
    private Gannet.Shell.Views.NativeToastPanel? _nativeToastPanel;

    private void OnOpenNativeToast(object sender, RoutedEventArgs e)
    {
        try
        {
            _nativeToastPanel?.Close();
            if (_liveSettings?.NativeToast is not { } host) return;
            var panel = new Gannet.Shell.Views.NativeToastPanel(host) { Owner = this };
            _nativeToastPanel = panel;
            panel.Closed += (_, _) =>
            {
                if (ReferenceEquals(_nativeToastPanel, panel)) _nativeToastPanel = null;
            };
            panel.Show();
        }
        catch { /* the affordance must never fault the shell */ }
    }

    // TASK 0.98: single consumer of the shipped SoakHost static edge. The Core
    // service is the only producer (it fires inside a user-initiated StartSoak).
    // The handler drives the shipped validation path: it reflects the invocation
    // on the panel and invokes the TEST-MODE-ONLY bounded-workload driver exposed
    // by the shipped SoakSmoke hook. No new engine, loop or polling is created.
    private void OnNativeToastActivation(object? sender, Gannet.Core.NativeToast.NativeToastActivation a)
    {
        if (!a.Valid) return;
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(() => OnNativeToastActivation(sender, a))); return; }
        try
        {
            Activate();
            // Select the target download row by its stable CycleId.
            var row = _manager.Rows.FirstOrDefault(r => string.Equals(r.CycleId, a.DownloadId, StringComparison.Ordinal));
            if (row is null) return;
            Downloads.SelectedItem = row;
            // TASK 0.99 (F29): the toast action vocabulary. Paths never come from
            // the activation string — only the stable CycleId, resolved to the
            // row's own TargetPath here.
            if (string.Equals(a.Action, Gannet.Core.NativeToast.NativeToastFacts.ActionOpenFile, StringComparison.OrdinalIgnoreCase))
            {
                OpenCompletedFile(row);
            }
            else if (string.Equals(a.Action, Gannet.Core.NativeToast.NativeToastFacts.ActionOpenFolder, StringComparison.OrdinalIgnoreCase))
            {
                OpenContainingFolder(row);
            }
            else if (string.Equals(a.Action, Gannet.Core.NativeToast.NativeToastFacts.ActionDelete, StringComparison.OrdinalIgnoreCase))
            {
                RemoveRow(row, Gannet.Core.Engine.RowDeleteCleanupMode.PayloadAndControlFile);
                StatusLine.Text = $"Deleted from toast: {row.FileNameText}";
            }
        }
        catch { /* activation must never fault the shell */ }
    }

    // Toast "Open File": the payload only, never a directory or an unresolved
    // path. A missing file reports honestly instead of launching anything.
    private void OpenCompletedFile(DownloadRow row)
    {
        try
        {
            if (!File.Exists(row.TargetPath))
            {
                StatusLine.Text = $"File no longer exists: {row.FileNameText}";
                return;
            }
            Process.Start(new ProcessStartInfo(row.TargetPath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusLine.Text = $"Could not open {row.FileNameText}: {ex.Message}";
        }
    }

    private void OnSoakInvocationRequested(string runId)
    {
        if (string.IsNullOrEmpty(runId)) return;
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => OnSoakInvocationRequested(runId)));
            return;
        }
        try { _soakPanel?.OnInvocationObserved(runId); }
        catch { /* the affordance must never fault the shell */ }
        try { BoundedWorkloadDriver?.Invoke(runId); }
        catch { /* validation evidence must never fault the shell */ }
    }

    // Single gate helper used by the three shipped ShowToast call sites. When
    // the host is unavailable (should not happen in the shipped app), the
    // existing behavior is preserved rather than suppressing a toast.
    private bool ToastShouldDeliver(ToastEventType type)
        => _liveSettings?.ToastPreferences?.ShouldDeliver(type) ?? true;

    // TASK 0.99 (F29 / AD-F29-02): emit a NATIVE OS toast ALONGSIDE the existing
    // in-app toast when the opt-in is on. No-op by default; all OS/HKCU writes
    // are confined to the adapter, and only after the Core service says register.
    private void MaybeEmitNativeToast(string message, string icon, DownloadRow? row = null)
    {
        try
        {
            var host = _liveSettings?.NativeToast;
            if (host is null || !host.Config.EnableNativeWindowsToasts) return;
            var req = new Gannet.Core.NativeToast.NativeToastRequest(
                "native-toast-" + Guid.NewGuid().ToString("N"),
                icon == "✓" ? "Download complete" : "Download failed",
                message, row?.CycleId ?? "", DateTimeOffset.UtcNow);
            host.EmitForCompletion(req);
        }
        catch { /* additive feature must never fault the shell */ }
    }

    private bool IsUserBusyNow()
    {
        if (!_settings.SilencePopupsWhenBusy) return false;
        try { return _interruptionProvider.GetState() != UserInterruptionKind.None; } catch { return false; }
    }

    private void PollInterruptionState()
    {
        UserInterruptionKind now;
        try { now = _interruptionProvider.GetState(); } catch { return; }
        var wasBusy = _interruptionPolled && _lastInterruptionKind != UserInterruptionKind.None;
        _lastInterruptionKind = now;
        _interruptionPolled = true;
        if (wasBusy && now == UserInterruptionKind.None) FlushPendingNotificationSummary();
    }

    private void SyncNotificationBadge()
    {
        try { _tray?.SetPendingNotifications(_pendingNotifications.PendingCount); } catch { }
    }

    private bool ProgressMorphVisible(DownloadRow row) =>
        _windows.ProgressDialogs.TryGetValue(row, out var dialog)
        && dialog.IsVisible
        && dialog.WindowState != WindowState.Minimized
        && !(row.State == DownloadState.Completed && row.CloseProgressOnComplete);

    internal void NotifyDownloadFinished(DownloadRow row)
    {
        if (row is null) return;
        if (ProgressMorphVisible(row)) return;
        if (!string.IsNullOrEmpty(row.CycleId) && !_payloadNotifiedCycles.Add(row.CycleId)) return;
        if (IsUserBusyNow()) { _pendingNotifications.EnqueueCompletion(row); SyncNotificationBadge(); return; }
        _groupedNotices.AddCompletion(row);
    }

    internal void NotifyDownloadFailed(DownloadRow row, string reason)
    {
        if (row is null) return;
        if (ProgressMorphVisible(row)) return;
        if (IsUserBusyNow()) { _pendingNotifications.EnqueueError(row, reason ?? string.Empty); SyncNotificationBadge(); return; }
        _groupedNotices.AddError(row, reason ?? string.Empty);
    }

    private void FlushGroupedNotices()
    {
        _groupedNotices.FlushDue(OnGroupedCompletions, OnGroupedErrors);
    }

    private void OnGroupedCompletions(IReadOnlyList<DownloadRow> rows)
    {
        if (IsUserBusyNow())
        {
            foreach (var row in rows) _pendingNotifications.EnqueueCompletion(row);
            SyncNotificationBadge();
            return;
        }
        var valid = rows.Where(r => _manager.Rows.Contains(r) && !_windows.HasComplete(r)).ToList();
        if (valid.Count == 0) return;
        var hidden = _windowHiddenToTray || WindowState == WindowState.Minimized || !IsVisible;
        if (valid.Count == 1)
        {
            var row = valid[0];
            if (hidden) { _tray?.ShowBalloon("Download Complete", $"{row.FileNameText} has finished downloading."); return; }
            if (ToastShouldDeliver(ToastEventType.Completion))
            {
                ShowToast($"Finished: {row.FileNameText}", "✓");
                MaybeEmitNativeToast($"Finished: {row.FileNameText}", "✓", row);
            }
            return;
        }
        var message = GroupedNoticeBuffer.FormatCompletionNotice(valid);
        if (hidden) { _tray?.ShowBalloon("Download Complete", message); return; }
        if (ToastShouldDeliver(ToastEventType.Completion))
        {
            var first = valid[0];
            ShowToast(message, "✓", Strings.Get("open-folder"), () => OpenContainingFolder(first), 10,
                Strings.GetOr("show-in-gannet", "Show in Gannet"), () => ShowRowInMainWindow(first));
            MaybeEmitNativeToast(message, "✓", first);
        }
    }

    private void OnGroupedErrors(IReadOnlyList<DownloadRow> rows, IReadOnlyList<string> reasons)
    {
        if (IsUserBusyNow())
        {
            for (var i = 0; i < rows.Count; i++) _pendingNotifications.EnqueueError(rows[i], i < reasons.Count ? reasons[i] : string.Empty);
            SyncNotificationBadge();
            return;
        }
        var valid = new List<(DownloadRow Row, string Reason)>();
        for (var i = 0; i < rows.Count; i++)
            if (_manager.Rows.Contains(rows[i])) valid.Add((rows[i], i < reasons.Count ? reasons[i] : string.Empty));
        if (valid.Count == 0) return;
        var hidden = _windowHiddenToTray || WindowState == WindowState.Minimized || !IsVisible;
        if (valid.Count == 1)
        {
            var (row, reason) = valid[0];
            if (hidden) { _tray?.ShowBalloon("Download Failed", $"{row.FileNameText}: {(string.IsNullOrWhiteSpace(reason) ? "Download failed." : reason)}"); return; }
            if (ToastShouldDeliver(ToastEventType.Error))
            {
                // FF-0026 (A4): an expired link offers Refresh link in the one failure toast.
                var expiredLink = DownloadProgressDialog.IsExpiredLink(row);
                ShowToast(
                    $"Failed: {row.FileNameText}",
                    "❌",
                    expiredLink ? Strings.Get("progress-refresh-link") : null,
                    expiredLink ? () => RefreshAddressForRow(row) : null,
                    10);
                MaybeEmitNativeToast($"Failed: {row.FileNameText}", "❌", row);
            }
            return;
        }
        var message = GroupedNoticeBuffer.FormatErrorNotice(valid.Select(v => v.Row).ToList(), valid.Select(v => v.Reason).ToList());
        if (hidden) { _tray?.ShowBalloon("Download Failed", message); return; }
        if (ToastShouldDeliver(ToastEventType.Error))
        {
            var first = valid[0].Row;
            ShowToast(message, "❌", Strings.GetOr("show-in-gannet", "Show in Gannet"), () => ShowRowInMainWindow(first), 10);
            MaybeEmitNativeToast(message, "❌", first);
        }
    }

    private void ShowRowInMainWindow(DownloadRow row)
    {
        try { if (_windowHiddenToTray) ShowFromTray(); else if (!IsVisible || WindowState == WindowState.Minimized) { Show(); WindowState = WindowState.Normal; } } catch { }
        if (_manager.Rows.Contains(row)) { Downloads.SelectedItem = row; Downloads.ScrollIntoView(row); }
        try { Activate(); } catch { }
    }

    private bool IsQueuedEntryStillValid(QueuedNotification entry)
    {
        switch (entry.Kind)
        {
            case QueuedNotificationKind.Completion:
                return entry.Row is not null && _manager.Rows.Contains(entry.Row) && !_windows.HasComplete(entry.Row)
                    && entry.Row.State is DownloadState.Completed or DownloadState.Seeding;
            case QueuedNotificationKind.Error:
                return entry.Row is not null && _manager.Rows.Contains(entry.Row) && entry.Row.State == DownloadState.Error;
            case QueuedNotificationKind.ClipboardOffer:
                return !string.IsNullOrWhiteSpace(entry.ClipboardUrl);
            default:
                return true;
        }
    }

    private void FlushPendingNotificationSummary()
    {
        if (_pendingNotifications.IsEmpty) { SyncNotificationBadge(); return; }
        var entries = _pendingNotifications.Drain(IsQueuedEntryStillValid);
        SyncNotificationBadge();
        if (entries.Count == 0) return;
        var message = BackgroundNotificationQueue.FormatSummary(entries);
        if (string.IsNullOrWhiteSpace(message)) return;
        var updateLine = entries.LastOrDefault(e => e.Kind == QueuedNotificationKind.UpdateAvailable)?.Message;
        if (!string.IsNullOrWhiteSpace(updateLine)) StatusLine.Text = updateLine;
        var hidden = _windowHiddenToTray || WindowState == WindowState.Minimized || !IsVisible;
        if (hidden) { _tray?.ShowBalloon("Gannet", message); return; }
        if (!ToastShouldDeliver(ToastEventType.Completion) && !ToastShouldDeliver(ToastEventType.Error)) { /* summary still shows via ShowToast below */ }
        var clipboardUrl = entries.FirstOrDefault(e => e.Kind == QueuedNotificationKind.ClipboardOffer)?.ClipboardUrl;
        var firstCompletion = entries.FirstOrDefault(e => e.Kind == QueuedNotificationKind.Completion)?.Row;
        string? primaryText = null; Action? primaryAction = null; string? secondaryText = null; Action? secondaryAction = null;
        if (!string.IsNullOrWhiteSpace(clipboardUrl))
        {
            primaryText = Strings.GetOr("review-clipboard-link", "Review");
            primaryAction = () => { _ = OfferQueuedClipboardAsync(clipboardUrl); };
        }
        else if (firstCompletion is not null)
        {
            primaryText = Strings.Get("open-folder");
            primaryAction = () => OpenContainingFolder(firstCompletion);
            secondaryText = Strings.GetOr("show-in-gannet", "Show in Gannet");
            secondaryAction = () => ShowRowInMainWindow(firstCompletion);
        }
        var icon = entries.Any(e => e.Kind == QueuedNotificationKind.Error) ? "❌" : "ℹ";
        ShowToast(message, icon, primaryText, primaryAction, 12, secondaryText, secondaryAction);
    }

    private async System.Threading.Tasks.Task OfferQueuedClipboardAsync(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        bool accepted;
        try { accepted = await ClipboardCapturePopup.OfferAsync(url); } catch { return; }
        if (accepted) CaptureUrl(url);
    }

    private void OnSpeedGraphRowsCollectionChanged(object? sender,
        System.Collections.Specialized.NotifyCollectionChangedEventArgs args)
    {
        if (args.NewItems is not null)
            foreach (DownloadRow added in args.NewItems) SubscribeSpeedGraphRow(added);
        if (args.OldItems is not null)
            foreach (DownloadRow removed in args.OldItems) UnsubscribeSpeedGraphRow(removed);
    }

    private void SubscribeSpeedGraphRow(DownloadRow row)
    {
        if (_speedGraphRowHandlers.ContainsKey(row)) return;
        PropertyChangedEventHandler handler = (_, e) =>
        {
            if (!string.Equals(e.PropertyName, nameof(DownloadRow.SpeedText), StringComparison.Ordinal)) return;
            try { _liveSettings?.SpeedGraph?.OnSpeedTextChanged(row.FileNameText, row.SpeedText); }
            catch { /* the additive sampler must never fault the shell */ }
        };
        _speedGraphRowHandlers[row] = handler;
        row.PropertyChanged += handler;
    }

    private void UnsubscribeSpeedGraphRow(DownloadRow row)
    {
        if (!_speedGraphRowHandlers.TryGetValue(row, out var handler)) return;
        row.PropertyChanged -= handler;
        _speedGraphRowHandlers.Remove(row);
    }

    private void OnCustomizeLibrary(object sender, RoutedEventArgs e)
    {
        var dialog = new CustomizeLibraryDialog(_settings) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        if (!dialog.Commit(_settings)) return;
        CategoryTaxonomy.SetUserCategories(_settings.CategoryTree);
        _settings.Save();
        RebuildTree();
    }


    // The download-list shortcuts below act on Downloads.SelectedItem, and the
    // selection survives when another view covers the list. Without this guard
    // Delete/Space/Enter/Ctrl+A would silently hit a row the user cannot see.
    private bool IsDownloadListView => !_toolsViewActive && !_scheduleViewActive;

    // Torrent-only panels are hidden in Normal mode; their F-keys must not open
    // a window the UI says is not there.
    private static string? TorrentOnlyPanelName(System.Windows.Input.Key key) => key switch
    {
        System.Windows.Input.Key.F6 => "Per-Torrent Overrides",
        System.Windows.Input.Key.F7 => "Smart Magnet Resolver",
        System.Windows.Input.Key.F12 => "Torrent Doctor",
        System.Windows.Input.Key.F16 => "Intelligent Seeding",
        _ => null
    };

    private void OnWindowKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        // Text-entry controls keep their editing keys; otherwise Backspace in
        // the search box would remove the selected download.
        var editing = System.Windows.Input.Keyboard.FocusedElement
            is System.Windows.Controls.Primitives.TextBoxBase
            or PasswordBox;

        if (_uiMode != DownloadUiMode.Torrent
            && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.None
            && TorrentOnlyPanelName(e.Key) is { } panelName)
        {
            StatusLine.Text = $"{panelName} is a Torrent-mode tool. Switch the mode toggle to Torrent to open it.";
            e.Handled = true;
            return;
        }

        var key = e.Key == System.Windows.Input.Key.System && e.SystemKey == System.Windows.Input.Key.Enter
            ? System.Windows.Input.Key.Enter
            : e.Key;
        switch (key)
        {
            case System.Windows.Input.Key.Escape when _marqueeActive:
                CancelMarqueeSelection();
                e.Handled = true;
                break;
            case System.Windows.Input.Key.F1:
                OpenKeyboardShortcuts();
                e.Handled = true;
                break;
            case System.Windows.Input.Key.F9:
                // TASK 0.72: open the read-only Live + Timeline observer view.
                OnOpenObserver(this, new RoutedEventArgs());
                e.Handled = true;
                break;
            case System.Windows.Input.Key.F13:
                // TASK 0.77: open the intelligent download queue.
                OnOpenQueue(this, new RoutedEventArgs());
                e.Handled = true;
                break;
            case System.Windows.Input.Key.F14:
                // TASK 0.78: open the live settings surface (F14; F1-F13 taken).
                OnOpenSettings(this, new RoutedEventArgs());
                e.Handled = true;
                break;
            case System.Windows.Input.Key.F15:
                // TASK 0.79: open the configuration profiles panel (F15).
                OnOpenProfiles(this, new RoutedEventArgs());
                e.Handled = true;
                break;
            case System.Windows.Input.Key.F16:
                // TASK 0.80: open the intelligent seeding panel (F16).
                OnOpenSeeding(this, new RoutedEventArgs());
                e.Handled = true;
                break;
            case System.Windows.Input.Key.F12:
                // TASK 0.76: open the torrent doctor card (F11 swallowed by WPF).
                OnOpenDoctor(this, new RoutedEventArgs());
                e.Handled = true;
                break;
            case System.Windows.Input.Key.F8:
                // TASK 0.75: open the conflict detection linter panel (F4/F5 swallowed/bound).
                OnOpenLinter(this, new RoutedEventArgs());
                e.Handled = true;
                break;
            case System.Windows.Input.Key.F6:
                // TASK 0.74: open the per-torrent override panel.
                OnOpenOverrides(this, new RoutedEventArgs());
                e.Handled = true;
                break;
            case System.Windows.Input.Key.F7:
                // TASK 0.73: open the Smart Magnet Resolver card (F10 is swallowed by WPF's system-menu key handling).
                OnOpenResolver(this, new RoutedEventArgs());
                e.Handled = true;
                break;
            case System.Windows.Input.Key.N when System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control:
            case System.Windows.Input.Key.U when System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control:
                OpenFileInfoDialog(null, null, null);
                e.Handled = true;
                break;
            case System.Windows.Input.Key.V when !editing && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control:
                {
                    var text = "";
                    try { if (Clipboard.ContainsText()) text = Clipboard.GetText()?.Trim(); } catch { }
                    OpenFileInfoDialog(!string.IsNullOrWhiteSpace(text) ? text : null, null, null);
                    e.Handled = true;
                    break;
                }
            case System.Windows.Input.Key.F when System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control:
                // Ctrl+F must focus the search box the user can actually see.
                if (_toolsViewActive && ToolsSearchBox is not null)
                {
                    ToolsSearchBox.Focus();
                    ToolsSearchBox.SelectAll();
                }
                else
                {
                    SearchBox.Focus();
                    SearchBox.SelectAll();
                }
                e.Handled = true;
                break;
            case System.Windows.Input.Key.OemComma when System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control:
                OnOpenSettings(this, new RoutedEventArgs());
                e.Handled = true;
                break;
            case System.Windows.Input.Key.Space when !editing && IsDownloadListView && Downloads.SelectedItem is DownloadRow selRow:
                if (selRow.State == DownloadState.Running)
                    _manager.Pause(selRow);
                else if (selRow.State is DownloadState.Paused or DownloadState.Error or DownloadState.Stalled)
                    _manager.Resume(selRow);
                e.Handled = true;
                break;
            case System.Windows.Input.Key.Enter when !editing && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Alt && IsDownloadListView && Downloads.SelectedItem is DownloadRow selRowAlt:
                OpenRowProperties(focusUrl: false);
                e.Handled = true;
                break;
            case System.Windows.Input.Key.Enter when !editing && IsDownloadListView && Downloads.SelectedItem is DownloadRow selRow2:
                OpenFileOrFolder(selRow2);
                e.Handled = true;
                break;
            case System.Windows.Input.Key.Escape when System.Windows.Input.Keyboard.FocusedElement == SearchBox:
                SearchBox.Text = "";
                Downloads.Focus();
                e.Handled = true;
                break;
            case System.Windows.Input.Key.Escape when _toolsViewActive && !editing:
                // The tools search box handles its own Esc, so this only fires
                // when focus is elsewhere on the page: one key exits the page.
                ShowTools(false);
                e.Handled = true;
                break;
            case System.Windows.Input.Key.Escape when _scheduleViewActive && !editing:
                // The week view has no Back button; Esc is the way out.
                ToggleScheduleView();
                e.Handled = true;
                break;
            case System.Windows.Input.Key.B when System.Windows.Input.Keyboard.Modifiers == (System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift):
                OpenBatchWizard();
                e.Handled = true;
                break;
            case System.Windows.Input.Key.A when !editing && IsDownloadListView
                && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control:
                Downloads.SelectAll();
                e.Handled = true;
                break;
            case System.Windows.Input.Key.F5:
                RefreshFilteredView();
                e.Handled = true;
                break;
            case System.Windows.Input.Key.Delete or System.Windows.Input.Key.Back
                when !editing && IsDownloadListView
                && System.Windows.Input.Keyboard.Modifiers == (System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift):
                OnDeleteCompleted(this, new RoutedEventArgs());
                e.Handled = true;
                break;
            case System.Windows.Input.Key.Delete or System.Windows.Input.Key.Back
                when !editing && IsDownloadListView && Downloads.SelectedItem is DownloadRow:
                if ((System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Shift) != 0)
                {
                    OnDeleteFileFromDisk(this, new RoutedEventArgs());
                }
                else
                {
                    DoRemoveSelected();
                }
                e.Handled = true;
                break;
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        UpdateHeaderResponsiveLayout(ActualWidth);
        if (CompactDensityMenuItem is not null) CompactDensityMenuItem.IsChecked = _settings.CompactRowDensity;
        ApplyRowDensity();
        // TASK 0.72: initialise the read-only observer journal bridge.
        try
        {
            _observer = new ObserverService();
            _manager.Rows.CollectionChanged += (_, args) =>
            {
                if (args.NewItems is null) return;
                foreach (DownloadRow added in args.NewItems)
                {
                    try { _observer?.RecordAdded(added.CycleId, added.TargetPath ?? added.Url,
                        gid: string.IsNullOrEmpty(added.Aria2Gid) ? null : added.Aria2Gid,
                        infohash: added.TorrentInfoHash); } catch { }
                }
            };
        }
        catch (Exception ex) { try { DownloadStore.Audit($"observer: init failed ({ex.Message})"); } catch { } }
        // TASK 0.96 (F26): ADDITIVE event-driven sampler wiring. Subscribe to
        // each row's PropertyChanged and forward ONLY SpeedText to the shipped
        // host. No DispatcherTimer, no polling, no new engine, no XAML rewrite,
        // no rebind of existing AutomationIds (AT-13). Registered here so rows
        // already loaded at startup are covered as well as future additions.
        try
        {
            _manager.Rows.CollectionChanged += OnSpeedGraphRowsCollectionChanged;
            foreach (var existingRow in _manager.Rows) SubscribeSpeedGraphRow(existingRow);
        }
        catch { /* the additive sampler must never fault the shell */ }
        // TASK 0.73: initialise the Smart Magnet Resolver stack.
        try { _resolver = new ResolverService(); }
        catch (Exception ex) { try { DownloadStore.Audit($"resolver: init failed ({ex.Message})"); } catch { } }
        // TASK 0.74: initialise the per-torrent override stack.
        try { _overrides = new OverrideService(); }
        catch (Exception ex) { try { DownloadStore.Audit($"overrides: init failed ({ex.Message})"); } catch { } }
        // TASK 0.75: initialise the conflict detection linter.
        try { _linter = new LinterService(); }
        catch (Exception ex) { try { DownloadStore.Audit($"linter: init failed ({ex.Message})"); } catch { } }
        // TASK 0.76: initialise the torrent doctor.
        try { _doctor = new DoctorService(); }
        catch (Exception ex) { try { DownloadStore.Audit($"doctor: init failed ({ex.Message})"); } catch { } }
        // TASK 0.77: initialise the intelligent download queue.
        try { _queue = new QueueService(); }
        catch (Exception ex) { try { DownloadStore.Audit($"queue: init failed ({ex.Message})"); } catch { } }
        // TASK 0.78: initialise the live settings host; revert any expired
        // try-for-a-while entries before any other action (2.11).
        try
        {
            _liveSettings = new SettingsService();
            // TASK 0.92 (F14): the quick-action publishes a USER-INITIATED
            // request on this static edge; only this handler drives the shipped
            // AddDownloadAsync audio-only path (never a download on load).
            AudioExtractHost.AudioExtractRequested += OnAudioExtractRequested;
            // TASK 0.93 (F15): the one-shot DVR snapshot panel publishes a
            // USER-INITIATED request on this static edge; only this handler
            // drives the shipped AddDownloadAsync HLS path (never on load).
            DvrHost.DvrCaptureRequested += OnDvrCaptureRequested;
            // TASK 0.91 (F13): an HLS subtitle picked in the variant picker is
            // an on-demand playlist; this handler adds it through the EXISTING
            // text-track row path. DASH text ids never reach this edge.
            VariantPickerHost.SubtitleSidecarRequested += OnPickerSubtitleSidecar;
            // TASK 0.94 (F22): the bounded Site Grabber panel publishes a
            // USER-INITIATED crawl request on this static edge; only this
            // handler drives the shipped CrawlAsync/Store/AddDownloadAsync path.
            GrabberUiHost.GrabberCrawlRequested += OnGrabberCrawlRequested;
            // TASK 0.95 (F17): the responsive-toolbar panel publishes a
            // USER-INITIATED density request on this static edge; only this
            // handler drives the EXISTING OnToggleCompactDensity state path.
            ToolbarResponsiveHost.DensityChangeRequested += OnToolbarDensityChangeRequested;
            // TASK 0.96 (F26): the speed-graph panel publishes a USER-INITIATED
            // display request on this static edge; only this handler drives the
            // panel's own graph visibility — no second toggle state.
            SpeedGraphHost.DisplayToggleRequested += OnSpeedGraphDisplayToggleRequested;
            // TASK 0.97 (F27): observe REAL delivered actions on the PRE-EXISTING
            // completion dispatcher (no new timer/loop) and consume user-initiated
            // per-event toggle requests published by the new panel. No existing
            // AutomationId is rebound (AT-13).
            CompletionActionDispatcher.ToastEventHook += OnToastDispatcherEvent;
            ToastPreferencesHost.ToggleRequested += OnToastToggleRequested;
            // TASK 0.98 (F28): observe the shipped host's invocation edge. The panel
            // publishes user intent through SoakHost; this is the single consumer
            // that drives the bounded validation path. No existing id is rebound.
            SoakHost.SoakInvocationRequested += OnSoakInvocationRequested;
            // TASK 0.99 (F29): native toast activation (focus + select download).
            // Marshalled to the WPF UI thread; args are validated in the Core service.
            _liveSettings.NativeToast.ActivationRequested += OnNativeToastActivation;
            // TASK 0.86 (F12): bind read-only health results to the download-list
            // badge. Results arrive from the background poll; marshal to UI thread.
            _liveSettings.Health.ResultPublished += (_, result) =>
            {
                try
                {
                    Dispatcher.Invoke(() =>
                    {
                        var view = HealthBadgeView.From(result);
                        var text = view.ScoreText ?? "—";
                        foreach (var row in _manager.Rows)
                            if (string.Equals(row.Aria2Gid, result.TorrentId, StringComparison.Ordinal))
                                row.HealthBadgeText = $"{text} {view.BandState}";
                    });
                }
                catch { /* health badge must never fault the app */ }
            };
            _liveSettings.RevertExpiredTryOnStartup();
            // TASK 0.79 (R5 / DP-79-12): converge any profile switch interrupted
            // by a crash, before any other settings action.
            var recovered = _liveSettings.RecoverProfilesAtStartup();
            if (recovered != "no_marker:none")
                try { DownloadStore.Audit($"profiles: startup recovery {recovered}"); } catch { }
        }
        catch (Exception ex) { try { DownloadStore.Audit($"settings: init failed ({ex.Message})"); } catch { } }

        // TASK 0.48 (Feature F7 / B5, spec page 6): ONE-TIME bundled aria2c.exe
        // startup capability probe. Records version + enabled features + which
        // file-allocation values the bundled binary accepts; cached by
        // sha256(file bytes)+length so a replaced/upgraded binary re-probes
        // automatically. A failure degrades to the safe set (falloc/trunc
        // clamped to none) instead of blocking startup.
        try
        {
            var aria2c = DownloadManager.ResolveAria2cPath();
            var (capabilities, source) = Gannet.Core.Engine.Aria2CapabilityProbe.ProbeOrLoadCached(
                aria2c, Gannet.Core.Engine.ProfileRoot.Root);
            Aria2EngineCapabilityCache.Current = capabilities;
            DownloadStore.Audit(
                $"engine-capabilities: version={capabilities.Version} enabledFeatures={string.Join("/", capabilities.EnabledFeatures)} accepted={string.Join(",", capabilities.SupportedFileAllocationValues)} source={source}");
        }
        catch (Exception ex)
        {
            try { DownloadStore.Audit($"engine-capabilities: unavailable ({ex.Message})"); } catch { }
        }

        var restoredCount = 0;
        foreach (var saved in DownloadStore.Load())
        {
            var row = new DownloadRow
            {
                Url = saved.Url,
                TargetPath = saved.TargetPath,
                JournalPath = saved.JournalPath,
                CycleId = string.IsNullOrWhiteSpace(saved.CycleId) ? Guid.NewGuid().ToString("N") : saved.CycleId,
                Connections = saved.Connections,
                StreamType = saved.StreamType ?? "",
                TorrentPayloadIndex = saved.TorrentPayloadIndex,
                TorrentFileSelection = saved.TorrentFileSelection,
                TorrentInfoHash = saved.TorrentInfoHash,
                TorrentTrackers = saved.TorrentTrackers?.ToList(),
                Aria2Gid = saved.Aria2Gid ?? "",
                TorrentIsPrivate = saved.IsPrivateTorrent,
                TorrentJobOptionsSnapshotJson = saved.TorrentJobOptionsSnapshot,
                TorrentOverrides = saved.TorrentOverrides,
                TorrentRootFolder = saved.TorrentRootFolder ?? "",
                SeedExistingFiles = saved.SeedExistingFiles,
                TorrentRemoveUnselectedFiles = saved.TorrentRemoveUnselectedFiles,
                TorrentAllFiles = saved.TorrentAllFiles?.Select(f => new PersistedTorrentFile
                {
                    Index = f.Index,
                    Path = f.Path,
                    Length = f.Length
                }).ToList(),
                RecoveryIntent = ParseRecoveryIntent(saved.TorrentRecoveryIntent),
                PayloadCompleteAtUtc = saved.PayloadCompleteAtUtc,
                SeedingActive = saved.SeedingActive,
                SeedingStopped = saved.SeedingStopped,
                PriorSessionUploadedBytes = saved.PriorSessionUploadedBytes,
                PayloadCompletionNotifiedAtUtc = saved.PayloadCompletionNotifiedAtUtc,
                TorrentSelectedFiles = saved.TorrentSelectedFiles?.Select(f => new PersistedTorrentFile
                {
                    Index = f.Index,
                    Path = f.Path,
                    Length = f.Length
                }).ToList(),
                DashVideoId = saved.DashVideoId ?? "",
                DashAudioId = saved.DashAudioId ?? "",
                DashTextId = saved.DashTextId ?? "",
                Category = string.IsNullOrEmpty(saved.Category) ? "General" : saved.Category,
                Queue = QueueNames.NormalizeKey(saved.Queue),
                SourceProject = saved.SourceProject ?? "",
                AllowOverwrite = saved.AllowOverwrite,
                Description = saved.Description,
                ProxyProfileName = saved.ProxyProfile ?? "",
                AuthUser = saved.AuthUser ?? "",
                AuthPass = saved.AuthPass ?? "",
                Referrer = saved.Referrer ?? "",
                ParentUrl = saved.ParentUrl ?? "",
                SourceUrl = saved.SourceUrl ?? "",
                BrowserCookies = saved.BrowserCookies ?? new(),
                UserAgent = saved.UserAgent ?? "",
                State = saved.State switch
                {
                    DownloadState.Completed => DownloadState.Completed,
                    DownloadState.Cancelled => DownloadState.Cancelled,
                    // D-007: a row persisted mid-Seeding must come back as Seeding,
                    // not be flattened into Paused - the seed goal may not have run.
                    DownloadState.Seeding => DownloadState.Seeding,
                    // D-031 (TASK 0.36): a row persisted as Queued ("Add Later" /
                    // deferred, or an explicit lane FIFO wait) must come back as
                    // Queued, not be flattened into Paused. It stays out of
                    // auto-start until the user explicitly resumes the row or its
                    // lane's queue is started.
                    DownloadState.Queued => DownloadState.Queued,
                    // TASK 0.53 (Feature F12 / B6): a Stalled row persisted in
                    // downloads.json restores as Stalled, not flattened to
                    // Paused/Error, and never auto-starts.
                    DownloadState.Stalled => DownloadState.Stalled,
                    _ => DownloadState.Paused
                },
                IsHeld = saved.Held && saved.State != DownloadState.Completed
            };
            row.ManualPause = saved.ManualPause && saved.State == DownloadState.Paused;
            row.IsDeferred = saved.IsDeferred && saved.State == DownloadState.Queued;
            row.ScheduledStartUtc = saved.ScheduledStartUtc is { } restoredSchedule && saved.State == DownloadState.Queued
                ? (restoredSchedule.Kind == DateTimeKind.Local ? restoredSchedule.ToUniversalTime() : DateTime.SpecifyKind(restoredSchedule, DateTimeKind.Utc))
                : null;
            row.ConnectionsUseGlobal = saved.ConnectionsUseGlobal;
            row.SpeedLimitKbPerSec = saved.SpeedLimitKbPerSec;
            row.ShutdownOnComplete = saved.ShutdownOnComplete;
            row.ShowCompletionDialog = saved.ShowCompletionDialog;
            row.CompletionActionOverride = saved.CompletionActionOverride;
            row.CloseProgressOnComplete = saved.CloseProgressOnComplete;
            if (saved.LastAttemptUtc is { } la) row.StampLastAttempt(la);
            row.RestoreTiming(saved.StartedUtc, saved.CompletedUtc, saved.ActiveMilliseconds);
            if (saved.State is DownloadState.Error or DownloadState.Stalled)
            {
                // Failed/Stalled rows keep their status and message across a
                // restart (the store already persists both); they must not
                // replay the failure sound on the first refresh tick.
                row.SetTerminated(saved.State, saved.Error);
                _failedSeen.Add(row);
            }
            // TASK 0.51 (Feature F10 / B2): infohash-keyed fallback restore —
            // if the persisted row lost its overrides (fresh download re-added
            // after removal), revive them from the profile infohash store.
            if (row.TorrentOverrides is null || !row.TorrentOverrides.HasAnySetSlot())
            {
                try
                {
                    var key = Gannet.Core.Engine.TorrentInfoHash.Normalize(row.TorrentInfoHash);
                    var map = Gannet.Core.Engine.TorrentOverridesStore.Load();
                    if (key is not null && map.TryGetValue(key, out var savedOverrides) && savedOverrides.HasAnySetSlot())
                    {
                        row.TorrentOverrides = savedOverrides;
                    }
                }
                catch { /* best-effort */ }
            }
            // Historical payload completions must not replay the completed-file
            // actions (sound, dialog, after-download action) on the first tick.
            if (saved.PayloadCompleteAtUtc is not null) _payloadCompletionSeen.Add(row);
            if (TryReadRowSize(saved, out var total, out var done)) row.NoteProgress(done, total);
            // TASK 0.72: backfill the read-only journal on cold start.
            try
            {
                _observer?.RecordAdded(row.CycleId, row.TargetPath ?? row.Url,
                    gid: string.IsNullOrEmpty(row.Aria2Gid) ? null : row.Aria2Gid,
                    infohash: row.TorrentInfoHash);
            }
            catch { /* journal is best-effort, never blocks startup */ }
            _manager.Rows.Add(row);
            // D-031 (TASK 0.36): a row persisted as Queued must come back into the
            // limiter's FIFO so an explicit Resume / lane start has something to
            // pump. Restored rows are never auto-started by this registration;
            // deferred rows stay immune to Pump either way.
            if (row.State == DownloadState.Queued) _manager.RestoreQueuedRow(row);
            restoredCount++;
        }
        EnsureQueueDefinitions();
        // TASK 0.44 (Feature F3 / A3): prune stale magnet-metadata cache
        // entries at startup (QQ-13; see MetadataCacheCleanup). Runs after
        // rows are restored so known infohashes are protected.
        MetadataCacheCleanup.Run(_settings.Torrents, _manager.Rows);
        _torrentsReady = false;
        _torrentRecovery = RunTorrentRecoveryAsync();
        RebuildTree();
        if (restoredCount > 0) Persist();
        _refreshTimer.Start();
        UpdateButtons();
        ApplyAppearance();
        BuildToolsPage();
        InitializeUiMode();
        ApplyToolbar();
        var wasFirstRun = !_settings.FirstRunDone;
        FirstRunSetup();
        if (!wasFirstRun
            && _settings.ShowTipsOnStartup
            && !App.StartupHasDownloadRequest
            && !_startupDownloadIntake
            && !_backgroundStartupHidden
            && _smokeUrl is null
            && _smokeQueueUrls is null
            && _smokeScheduleReport is null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (!App.StartupHasDownloadRequest
                    && !_startupDownloadIntake
                    && !_backgroundStartupHidden
                    && _smokeUrl is null
                    && _smokeQueueUrls is null
                    && _smokeScheduleReport is null
                    && Application.Current is not null
                    && !IsFileInfoOpen())
                {
                    if (IsUserBusyNow()) { _pendingNotifications.EnqueueTip(); SyncNotificationBadge(); }
                    else ShowTipOfDay(modal: false);
                }
            }));
        }
        UpdateIntegrationStatus();
        if (_smokeScheduleReport is { } schedRep)
        {
            _smokeScheduleReport = null;
            _smokeScheduleActiveReport = schedRep;
            _scheduleStartedAt = DateTime.UtcNow;
            try { File.AppendAllText(schedRep, $"sampler=1s idleSec={_scheduleIdleOverrideSec} daily={_scheduleDailyOverride ?? "-"} restore={restoredCount}\n"); } catch { }
        }
        StartScheduleMonitor();
        if (_smokeQueueUrls is { } queueUrls)
        {
            var rep = _smokeQueueReport ?? Path.Combine(Path.GetTempPath(), "gannet-queue-report.txt");
            _smokeQueueUrls = null;
            _smokeQueueReport = null;
            RunSmokeQueue(queueUrls, _smokeDir, rep, _smokeQueueMax);
            _smokeDir = null;
        }
        if (_smokeUrl is { } url)
        {
            _smokeUrl = null;
            RunSmoke(url, _smokeDir, _smokeConns, _smokeSeq, _smokeRemoveMode);
            _smokeDir = null;
            _smokeConns = null;
            _smokeSeq = null;
            _smokeRemoveMode = null;
        }

        // TASK 0.59 (Feature F18 / C3): arm the watch folder (or the poll
        // timer) now that the store has been restored into live rows -
        // duplicate-infohash protection needs the full row set.
        _watchFolderController.Reconfigure();
        _manager.ReleaseDueScheduledRows(DateTime.UtcNow);
        if (_backgroundStartupHidden)
        {
            _windowHiddenToTray = true;
            Hide();
        }
    }

    private static TorrentRecoveryIntent ParseRecoveryIntent(string? value) =>
        Enum.TryParse<TorrentRecoveryIntent>(value, ignoreCase: true, out var parsed)
            ? parsed
            : TorrentRecoveryIntent.RecoveryRequired;

    private static bool TryReadRowSize(PersistedDownload saved, out long total, out long done)
    {
        total = done = 0;
        var data = DownloadManager.TryReadJournal(saved.JournalPath);
        if (data is not null && data.TotalSize > 0)
        {
            total = data.TotalSize;
            done = data.Segments.Sum(s => s.Downloaded);
            return true;
        }

        if (saved.TotalSize > 0)
        {
            total = done = saved.TotalSize;
            return true;
        }

        if (File.Exists(saved.TargetPath))
        {
            try
            {
                var len = new FileInfo(saved.TargetPath).Length;
                if (len > 0)
                {
                    total = done = len;
                    return true;
                }
            }
            catch { }
        }

        return false;
    }

    private void FirstRunSetup()
    {
        if (_settings.FirstRunDone) return;
        try
        {
            Directory.CreateDirectory(_settings.DefaultDirectory);
        }
        catch
        {
        }
        _settings.FirstRunDone = true;
        _settings.Save();

        if (_smokeUrl is null && _smokeQueueUrls is null && _smokeScheduleReport is null && !Gannet.Core.Engine.ProfileRoot.TestModeEnabled)
        {
            if (_backgroundStartupHidden) _deferredWelcomeSheet = true;
            else ShowWelcomeSheet();
        }
    }

    private void ShowWelcomeSheet()
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            try
            {
                var sheet = new WelcomeSheetDialog(_settings) { Owner = this };
                sheet.ShowDialog();
            }
            catch { }
        }), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private async Task<EngineRecoveryReport> RunTorrentRecoveryAsync()
    {
        _torrentRecoveryPassFinished = false;
        _torrentRecoveryEngineAvailable = true;
        var candidates = _manager.Rows
            .Where(r => r.StreamType == "torrent" || Gannet.Core.Engine.MagnetLink.IsMagnet(r.Url))
            .ToList();
        if (!candidates.Any())
        {
            _torrentRecoveryPassFinished = true;
            _torrentsReady = true;
            return new EngineRecoveryReport(true, "No torrent rows to recover.",
                Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), 0);
        }
        try
        {
            var report = await TorrentRecoveryService.ReconcileAsync(candidates, torrents: _settings.Torrents);
            // D-007: a row that came back as Seeding with its payload verified
            // complete must resume as a SEED job (not be flattened into
            // Completed). Re-drive exactly like a resume; the run path reuses
            // a surviving engine job when present and re-attaches a seed-add
            // otherwise (the payload is never re-downloaded - the resumed job
            // verifies with check-integrity and seeds).
            foreach (var row in candidates
                .Where(r => r.State == DownloadState.Seeding && r.PayloadCompleteAtUtc is not null))
            {
                row.RecoveryIntent = TorrentRecoveryIntent.Active;
                _manager.Enqueue(row, jumpFront: false);
            }
            foreach (var row in candidates) row.RefreshUi();
            _torrentRecoveryPassFinished = true;
            _torrentRecoveryEngineAvailable = report.EngineAvailable;
            _torrentsReady = report.Completed;
            if (!_torrentsReady)
            {
                // Legacy rows were quarantined per row. Truthful status, but
                // explicitly NOT a block: new adds are allowed by the gate.
                StatusLine.Text = "Torrent startup: " + report.Summary
                    + " Unverified legacy rows are quarantined; new downloads are allowed.";
            }
            else if (report.Matched > 0) StatusLine.Text = $"Torrent recovery completed ({report.Matched}).";
            return report;
        }
        catch (Exception ex)
        {
            _torrentRecoveryPassFinished = true;
            _torrentRecoveryEngineAvailable = false;
            _torrentsReady = false;
            StatusLine.Text = "Torrent recovery failed: " + ex.Message;
            return new EngineRecoveryReport(false, "Torrent recovery failed: " + ex.Message,
                Array.Empty<string>(), candidates.Select(r => r.FileNameText).ToArray(),
                new[] { ex.Message }, 0, EngineAvailable: false);
        }
    }

    private async System.Threading.Tasks.Task<bool> WaitForTorrentRecoveryAsync(TimeSpan timeout)
    {
        // TASK 0.65: the gate is about engine availability and pass completion,
        // NOT about whether unrelated legacy rows reconciled. A finished pass
        // with quarantined rows must allow a new add.
        if (TorrentAddRecoveryGate.AllowsNewAdd(
                _torrentRecoveryPassFinished, _torrentRecoveryEngineAvailable))
            return true;
        if (_torrentRecovery is null) _torrentRecovery = RunTorrentRecoveryAsync();
        try
        {
            await _torrentRecovery.WaitAsync(timeout);
            return TorrentAddRecoveryGate.AllowsNewAdd(
                _torrentRecoveryPassFinished, _torrentRecoveryEngineAvailable);
        }
        catch
        {
            return false;
        }
    }

    private void UpdateIntegrationStatus()
    {
        var detail = BrowserIntegration.StatusText(_settings);
        ExtensionText.Text = BrowserIntegration.StatusSummary(_settings);
        ExtensionText.ToolTip = detail;
        IntegrationButton.Visibility = BrowserIntegration.HostRegistered()
            ? Visibility.Collapsed : Visibility.Visible;
        CopyRegButton.Visibility = Visibility.Visible;
    }

    private void OnRegisterIntegration(object sender, RoutedEventArgs e)
    {
        try
        {
            StatusLine.Text = BrowserIntegration.RegisterAll() + " - " + BrowserIntegration.StatusText();
        }
        catch (Exception ex)
        {
            StatusLine.Text = "register failed: " + ex.Message;
        }
        UpdateIntegrationStatus();
    }

    private void OnCopyRegisterScript(object sender, RoutedEventArgs e)
    {
        var script = BrowserIntegration.ResolveRegisterScript();
        if (script.Length == 0)
        {
            StatusLine.Text = "register script not found beside the app; use Register extension instead";
            return;
        }
        try
        {
            Clipboard.SetText($"powershell -ExecutionPolicy Bypass -File \"{script}\"");
            StatusLine.Text = "register script command copied to clipboard";
        }
        catch (Exception ex)
        {
            StatusLine.Text = "copy failed: " + ex.Message;
        }
    }

    internal void PersistForShutdown()
    {
        _settings.Save();
        Persist(allowEmpty: true);
    }

    private void Persist() => Persist(allowEmpty: false);

    private void Persist(bool allowEmpty)
    {
        DownloadStore.Save(_manager.Rows, allowEmpty);
        // Storage is synchronous; the status line is a WPF control and must
        // only be touched on the UI thread. Without this, every persist from
        // a background download worker raised InvalidOperationException on
        // this call (visible to the torrent path as a spurious row error).
        if (Dispatcher.CheckAccess())
        {
            UpdateStatusSummary();
        }
        else
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(UpdateStatusSummary));
        }
    }

    // TASK 0.52 (Feature F11 / B3): one Speed-schedule evaluation, guarded
    // against overlap (a slow engine must not stack ticks). Audit and the
    // change-only gate live in the controller; the status chip is refreshed
    // here so it flips even when no RPC was needed.
    private async Task OnSpeedScheduleTickAsync(string reason)
    {
        if (_speedScheduleTickRunning) return;
        _speedScheduleTickRunning = true;
        try
        {
            var globals = _settings?.Torrents;
            if (globals is null) return;
            await _speedSchedule.EvaluateAsync(globals, DateTime.Now,
                (dl, ul, mode) => _manager.PushGlobalOverallLimitsAsync(dl, ul, mode),
                DownloadStore.Audit,
                reason,
                force: reason == "settings-saved").ConfigureAwait(true);
        }
        catch { /* next tick retries */ }
        finally
        {
            _speedScheduleTickRunning = false;
        }
        RefreshAlternateSpeedChip();
    }

    private void RefreshAlternateSpeedChip()
    {
        var text = _speedSchedule.IsAlternateActive ? "Speed: Alternate" : "Speed: Normal";
        if (StatusBarAlternateSpeedToggle is null) return;
        StatusBarAlternateSpeedToggle.Content = text;
        System.Windows.Automation.AutomationProperties.SetName(StatusBarAlternateSpeedToggle, text);
    }

    // Status-bar Alternate/Normal toggle (spec Page 9). Manual override is a
    // one-window override: it is cleared at the next scheduled boundary.
    private async void OnStatusBarAlternateSpeedToggle(object sender, RoutedEventArgs e)
    {
        var globals = _settings?.Torrents;
        if (globals is null) return;
        var next = !_speedSchedule.IsAlternateActive;
        _speedSchedule.SetManualAlternateOverride(next);
        await _speedSchedule.EvaluateAsync(globals, DateTime.Now,
            (dl, ul, mode) => _manager.PushGlobalOverallLimitsAsync(dl, ul, mode),
            DownloadStore.Audit,
            "status-bar-toggle").ConfigureAwait(true);
        RefreshAlternateSpeedChip();
        StatusLine.Text = next ? "Alternate speed limits (manual)" : "Normal speed limits (manual)";
    }

    // The status bar's idle line is built at runtime, so it is refreshed both
    // after each save and on a language switch.
    private void UpdateStatusSummary()
    {
        var running = _manager.ActiveRuns;
        var queued = _manager.QueuedCount;
        StatusLine.Text = running == 0 && queued == 0
            ? Strings.Get("ready")
            : Strings.Format("status-running-queued", running, queued);

        // The rail telemetry card must describe the current process, not a
        // decorative constant: engine presence and transfer activity are real.
        if (EngineStatusText is not null)
        {
            var engineUp = SharedAria2Engine.TryGet(Aria2EngineRole.Torrent) is not null
                || SharedAria2Engine.TryGet(Aria2EngineRole.Http) is not null;
            var stateBrush = (Brush)FindResource(engineUp ? "EmeraldBrush" : "AmberBrush");
            EngineStatusText.Text = engineUp ? "ONLINE" : (running > 0 ? "STARTING" : "STANDBY");
            EngineStatusText.Foreground = stateBrush;
            if (EngineStatusDotOuter is not null) EngineStatusDotOuter.Fill = stateBrush;
            if (EngineStatusDotInner is not null) EngineStatusDotInner.Fill = stateBrush;
        }
        if (BandwidthStateText is not null)
        {
            BandwidthStateText.Text = running > 0 ? "ACTIVE" : "IDLE";
        }
        UpdateSwarmCard();
    }

    private void OnTorrentSwarmTelemetryChanged(DownloadRow _)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(UpdateSwarmCard));
            return;
        }
        UpdateSwarmCard();
    }

    // Torrent-only glance card. Aggregates the rows that are currently on
    // screen; the values were already fetched by each row's tellStatus poll.
    private void UpdateSwarmCard()
    {
        if (SwarmCardRows is null) return;
        if (_uiMode != DownloadUiMode.Torrent)
        {
            SwarmCardRows.Visibility = Visibility.Collapsed;
            return;
        }
        SwarmCardRows.Visibility = Visibility.Visible;
        var torrents = Downloads.Items.OfType<DownloadRow>()
            .Where(r => r.IsTorrentRow && r.State is DownloadState.Running or DownloadState.Seeding)
            .ToList();
        var download = torrents.Sum(r => r.TorrentDownloadSpeedBytes);
        var upload = torrents.Sum(r => r.TorrentUploadSpeedBytes);
        var seeders = torrents.Sum(r => r.TorrentSeeders);
        SwarmSpeedText.Text = $"{FormatRate(download)} ↓ · {FormatRate(upload)} ↑ · {seeders} seeds";
        SwarmPortText.Text = _settings.Torrents.ListenPortSummary();
    }

    private static string FormatRate(long bytesPerSecond)
    {
        if (bytesPerSecond <= 0) return "0 B/s";
        string[] units = { "B/s", "KB/s", "MB/s", "GB/s" };
        double value = bytesPerSecond;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }
        return unit == 0 ? $"{value:0} B/s" : $"{value:0.0} {units[unit]}";
    }

    private void OnRefreshTick(object? sender, EventArgs e)
    {
        PollInterruptionState();
        // TASK 0.52 (Feature F11 / B3): one-shot startup evaluation as soon as
        // the engine exists (the engine spawns JIT after the first pump).
        if (!_speedScheduleStartupEvalDone && SharedAria2Engine.TryGet() is not null)
        {
            _speedScheduleStartupEvalDone = true;
            _ = OnSpeedScheduleTickAsync("startup");
        }
        var running = new List<DownloadRow>();
        var completionShift = false;
        var safetyRepaint = ++_refreshUiTickCounter >= 8;
        if (safetyRepaint) _refreshUiTickCounter = 0;
        // TASK 0.84 / E-84-07: the watchdog is deliberately NOT driven here.
        // It is driven from DownloadManager.EnginePollHook (the real background
        // TellStatus poll loop, off the UI thread) so protection cannot lapse when
        // this UI DispatcherTimer throttles/stops (minimised/hidden/UI thread stall).
        foreach (var row in _manager.Rows)
        {
            if (row.State is DownloadState.Running or DownloadState.Seeding || safetyRepaint)
            {
                row.RefreshUi();
            }
            // Torrent payload completion is the completed-file action edge
            // (sound, dialog, after-download action). Execution is durable via
            // the completion outbox: HTTP rows keep synchronous behavior here,
            // torrent rows are enqueued once per cycle and handled by the
            // dispatcher.
            if (row.PayloadCompleteAtUtc is not null)
            {
                if (_payloadCompletionSeen.Add(row))
                {
                    completionShift = true;
                    if (IsTorrentLifecycleRow(row))
                    {
                        DownloadManager.EnqueuePayloadCompleteIntentsForRow(row);
                        NotifyDownloadFinished(row);
                        Services.CrashReportingHost.LogBreadcrumb("download", "completed");
                    }
                    else
                    {
                        InvokeCompletedAction(row);
                        if (!ProgressMorphVisible(row)) ShowCompleteDialog(row);
                        CheckShutdownOnCompletion(row);
                        if ((row.CompletedUtc ?? row.PayloadCompleteAtUtc) is { } payloadDoneAt
                            && payloadDoneAt >= _runStartedUtc.AddSeconds(-1))
                        {
                            QueueGrabberOfflineRewrite(row);
                        }
                    }
                }
            }
            else if (row.State == DownloadState.Completed)
            {
                if (_completedSeen.Add(row))
                {
                    completionShift = true;
                    InvokeCompletedAction(row);
                    if (!ProgressMorphVisible(row) && !IsUserBusyNow()) ShowCompleteDialog(row);
                    CheckShutdownOnCompletion(row);
                    NotifyDownloadFinished(row);
                    // Only completions observed in this session trigger the
                    // offline pass; restored history is already rewritten.
                    if (row.CompletedUtc is { } completedAt
                        && completedAt >= _runStartedUtc.AddSeconds(-1))
                    {
                        QueueGrabberOfflineRewrite(row);
                    }
                }
            }
            else
            {
                if (_completedSeen.Remove(row)) completionShift = true;
                _payloadCompletionSeen.Remove(row);
            }
            if (row.State == DownloadState.Error)
            {
                if (_failedSeen.Add(row))
                {
                    Services.CrashReportingHost.LogBreadcrumb("download", "failed");
                    SoundService.Play(_settings.Sounds.DownloadFailed, System.Media.SystemSounds.Hand, "DownloadFailed");
                    if (!ProgressMorphVisible(row)) NotifyDownloadFailed(row, row.ErrorMessage ?? string.Empty);
                }
            }
            else
            {
                _failedSeen.Remove(row);
            }
            if (row.State == DownloadState.Running)
            {
                running.Add(row);
                // Isolated telemetry repaint: only the running row's segment
                // snapshot changes; the list itself is not rebuilt.
                row.UpdateConnectionSegments(_manager.SnapshotConnections(row));
            }
            else
            {
                row.ClearConnectionSegments();
            }
        }
        ObserveRunSoundTransitions();
        // The status segment is a view filter; a completion edge has to
        // re-evaluate membership or the row would linger in "Unfinished".
        if (completionShift && !string.Equals(_statusFilter, "All", StringComparison.Ordinal))
        {
            _view.Refresh();
        }
        SyncProgressDialogs(running);
        ProcessCancelDelete();
        ProcessPendingCancelCleanup();
        FlushGroupedNotices();
        _payloadNotifiedCycles.IntersectWith(_manager.Rows.Select(r => r.CycleId));
        var rowCount = _manager.Rows.Count;
        var filterOrNavChanged = !string.Equals(_lastRefreshSearchText, _searchText, StringComparison.Ordinal)
            || !string.Equals(_lastRefreshStatusFilter, _statusFilter, StringComparison.Ordinal)
            || !string.Equals(_lastRefreshCategoryFilter, _categoryFilter, StringComparison.Ordinal)
            || _lastRefreshUiMode != _uiMode;
        if (rowCount != _lastRefreshRowCount || completionShift || filterOrNavChanged || safetyRepaint)
        {
            _lastRefreshRowCount = rowCount;
            _lastRefreshSearchText = _searchText;
            _lastRefreshStatusFilter = _statusFilter;
            _lastRefreshCategoryFilter = _categoryFilter;
            _lastRefreshUiMode = _uiMode;
            UpdateButtons();
            UpdateViewState();
        }
        UpdateTaskbarProgress();
    }

    // Emits at most one sound per event type per refresh tick. That keeps a
    // multi-row queue start or pause from stacking the same cue several times,
    // while still letting a start and a resume in the same tick both report.
    private void ObserveRunSoundTransitions()
    {
        var started = false;
        var paused = false;
        var resumed = false;
        var live = _soundLiveScratch;
        live.Clear();

        foreach (var row in _manager.Rows)
        {
            live.Add(row);
            var state = row.State;
            if (state == DownloadState.Running)
            {
                if (_soundRunEdgeSeen.Add(row))
                {
                    if (_soundLastState.TryGetValue(row, out var prior)
                        && prior is DownloadState.Paused or DownloadState.Cancelled or DownloadState.Error)
                    {
                        resumed = true;
                    }
                    else
                    {
                        started = true;
                    }
                }
                _soundLastState[row] = state;
            }
            else if (state is DownloadState.Paused or DownloadState.Cancelled
                     or DownloadState.Error or DownloadState.Completed)
            {
                _soundRunEdgeSeen.Remove(row);
                if (state == DownloadState.Paused
                    && row.IsPauseRequested
                    && !_shuttingDown
                    && !row.SuppressPauseSound
                    && _soundLastState.TryGetValue(row, out var prior)
                    && prior == DownloadState.Running)
                {
                    paused = true;
                }
                _soundLastState[row] = state;
            }
        }

        // Rows are removed by delete, overwrite and duplicate replacement;
        // do not retain their identities for the rest of the session.
        _soundStaleScratch.Clear();
        foreach (var key in _soundLastState.Keys)
        {
            if (!live.Contains(key)) _soundStaleScratch.Add(key);
        }
        for (var i = 0; i < _soundStaleScratch.Count; i++)
        {
            _soundLastState.Remove(_soundStaleScratch[i]);
        }
        _soundStaleScratch.Clear();
        _soundRunEdgeSeen.RemoveWhere(key => !live.Contains(key));
        live.Clear();

        if (started)
        {
            Services.CrashReportingHost.LogBreadcrumb("download", "started");
            SoundService.Play(_settings.Sounds.DownloadStarted,
                System.Media.SystemSounds.Question, "DownloadStarted");
        }
        if (paused)
        {
            SoundService.Play(_settings.Sounds.DownloadPaused,
                System.Media.SystemSounds.Beep, "DownloadPaused");
        }
        if (resumed)
        {
            SoundService.Play(_settings.Sounds.DownloadResumed,
                System.Media.SystemSounds.Asterisk, "DownloadResumed");
        }
    }

    private void OnOfflineRewriteTick(object? sender, EventArgs e)
    {
        _offlineRewriteTimer.Stop();
        if (_pendingOfflineProjects.Count == 0) return;

        var pending = _pendingOfflineProjects.ToList();
        _pendingOfflineProjects.Clear();
        foreach (var id in pending)
        {
            var project = _settings.GrabberProjects.FirstOrDefault(candidate =>
                string.Equals(candidate.Id, id, StringComparison.OrdinalIgnoreCase));
            if (project is null || !project.ConvertLinksForOffline) continue;
            try
            {
                GrabberOfflineService.RewriteProject(project, _settings, _manager.Rows);
            }
            catch
            {
                // Offline conversion is best-effort; the downloaded pages stay
                // usable even if one file is locked or malformed.
            }
        }
    }

    private void QueueGrabberOfflineRewrite(DownloadRow row)
    {
        if (string.IsNullOrWhiteSpace(row.SourceProject)) return;
        var project = _settings.GrabberProjects.FirstOrDefault(candidate =>
            string.Equals(candidate.Id, row.SourceProject, StringComparison.OrdinalIgnoreCase));
        if (project is null || !project.ConvertLinksForOffline) return;

        _pendingOfflineProjects.Add(project.Id);
        // Debounce: each completion restarts the settlement window so a batch
        // rewrites its pages once instead of after every file.
        _offlineRewriteTimer.Stop();
        _offlineRewriteTimer.Start();
    }

    private void SyncProgressDialogs(IReadOnlyList<DownloadRow> running)
    {
        _windows.SyncProgress(
            running,
            _settings.ProgressStartView,
            DialogUiEnabled,
            row => new DownloadProgressDialog(row,
                () => _manager.SnapshotConnections(row),
                _manager.Pause, _manager.Resume,
                CancelRowWithUndo,        // immediate / confirmed keep-partial
                CancelRowDeletePartial,   // confirmed delete-partial
                CancelAndRemoveRow,       // torrent remove and keep files
                CancelAndDeleteRow,       // torrent remove and delete files
                _settings, () => { _settings.Save(); Persist(); },
                setSpeedLimit: (r, kb) => _manager.SetRowSpeedLimit(r, kb),
                setUploadLimit: (r, kb) => _manager.SetRowUploadLimit(r, kb),
                supportsLiveSpeedLimit: r => _manager.SupportsLiveSpeedLimit(r),
                retry: r => _manager.RetryRow(r),
                refreshLink: RefreshAddressForRow,
                openFile: OpenFileOrFolder,
                openFolder: OpenContainingFolder,
                cascadeIndex: _windows.ProgressDialogs.Count,
                queuePosition: r => _manager.QueuePositionOf(r),
                queuedStartText: QueuedStartTextFor)
            {
                Owner = this
            },
            _manager.Rows.ToList());
    }

    private string? QueuedStartTextFor(DownloadRow row)
    {
        var key = QueueNames.NormalizeKey(row.Queue);
        if (_queueRuntime.TryGetValue(key, out var rt) && rt.Active) return null;
        var def = FindQueueDefinition(key);
        if (def is null || NextStart(def, DateTime.Now) is not { } nextStart) return null;
        return nextStart.ToString("ddd HH:mm", CultureInfo.CurrentCulture);
    }

    private string _lastTaskbarStateKey = string.Empty;

    private void UpdateTaskbarProgress()
    {
        var active = _manager.Rows
            .Where(r => r.State is DownloadState.Running or DownloadState.Probing)
            .ToList();

        System.Windows.Shell.TaskbarItemProgressState state;
        double progressValue = 0.0;

        if (active.Count > 0)
        {
            long knownTotal = 0;
            long knownDownloaded = 0;
            foreach (var r in active)
            {
                if (r.TotalSize > 0)
                {
                    knownTotal += r.TotalSize;
                    knownDownloaded += Math.Clamp(r.Downloaded, 0, r.TotalSize);
                }
            }
            if (knownTotal > 0)
            {
                state = System.Windows.Shell.TaskbarItemProgressState.Normal;
                progressValue = Math.Clamp((double)knownDownloaded / knownTotal, 0.0, 1.0);
            }
            else
            {
                state = System.Windows.Shell.TaskbarItemProgressState.Indeterminate;
                progressValue = 0.0;
            }
        }
        else
        {
            var paused = _manager.Rows
                .Where(r => (r.State == DownloadState.Paused || (r.State == DownloadState.Queued && !r.IsDeferred)) && !r.IsHeld)
                .ToList();
            if (paused.Count > 0)
            {
                long knownTotal = 0;
                long knownDownloaded = 0;
                foreach (var r in paused)
                {
                    if (r.TotalSize > 0)
                    {
                        knownTotal += r.TotalSize;
                        knownDownloaded += Math.Clamp(r.Downloaded, 0, r.TotalSize);
                    }
                }
                state = System.Windows.Shell.TaskbarItemProgressState.Paused;
                progressValue = knownTotal > 0
                    ? Math.Clamp((double)knownDownloaded / knownTotal, 0.0, 1.0)
                    : 0.0;
            }
            else if (_failedSeen.Any(r => r.State == DownloadState.Error
                && (r.CompletedUtc ?? r.LastAttemptUtc) is { } at
                && at >= _runStartedUtc.AddSeconds(-1)))
            {
                state = System.Windows.Shell.TaskbarItemProgressState.Error;
                progressValue = 1.0;
            }
            else
            {
                state = System.Windows.Shell.TaskbarItemProgressState.None;
                progressValue = 0.0;
            }
        }

        var percentInt = (int)Math.Round(progressValue * 100.0, MidpointRounding.AwayFromZero);
        var key = $"{state}|{percentInt}";
        if (string.Equals(_lastTaskbarStateKey, key, StringComparison.Ordinal)) return;
        _lastTaskbarStateKey = key;

        TaskbarItemInfo ??= new System.Windows.Shell.TaskbarItemInfo();
        TaskbarItemInfo.ProgressState = state;
        TaskbarItemInfo.ProgressValue = progressValue;
    }

    // Shutdown evaluation at a genuine in-session completion edge. Per-row arm
    // fires as soon as this row completes (regardless of what else is running);
    // the queue arm waits until no row is left non-terminal.
    private void CheckShutdownOnCompletion(DownloadRow completedRow)
    {
        try
        {
            if (_shutdownArmed) return; // one countdown at a time
            var rowArmed = completedRow.ShutdownOnComplete;
            var eff = AppSettings.EffectiveWhenAllFinish(_settings);
            var queueArmed = !string.Equals(eff, "none", StringComparison.OrdinalIgnoreCase);
            if (!rowArmed && !queueArmed) return;
            // Only completions observed in this session arm the countdown.
            if ((completedRow.CompletedUtc ?? completedRow.PayloadCompleteAtUtc) is not { } completedAt
                || completedAt < _runStartedUtc.AddSeconds(-1)) return;

            if (!rowArmed && queueArmed)
            {
                var remaining = _manager.Rows.Any(r => r.State is DownloadState.Probing
                    or DownloadState.Running
                    or DownloadState.Seeding
                    or DownloadState.Queued
                    or DownloadState.Paused);
                if (remaining) return;
            }
            _shutdownArmed = true;
            if (rowArmed)
            {
                ShutdownCountdownDialog.ShowShutdownCountdown(this, ShutdownArmScope.PerDownload);
                return;
            }

            if (string.Equals(eff, "shutdown", StringComparison.OrdinalIgnoreCase)
                && _settings.ShutdownWhenAllComplete
                && string.Equals(_settings.WhenAllDownloadsFinish, "none", StringComparison.OrdinalIgnoreCase))
            {
                ShutdownCountdownDialog.ShowShutdownCountdown(this, ShutdownArmScope.AllDownloads);
                return;
            }

            if (string.Equals(eff, "exit", StringComparison.OrdinalIgnoreCase))
            {
                _bypassCloseToTray = true;
                Close();
                return;
            }

            var kind = eff.ToLowerInvariant() switch
            {
                "sleep" => Gannet.Core.Queues.PostQueueActionKind.SleepSystem,
                "hibernate" => Gannet.Core.Queues.PostQueueActionKind.HibernateSystem,
                "shutdown" => Gannet.Core.Queues.PostQueueActionKind.ShutdownSystem,
                _ => Gannet.Core.Queues.PostQueueActionKind.None
            };
            if (kind != Gannet.Core.Queues.PostQueueActionKind.None)
            {
                var guard = App.Core?.PowerGuard;
                if (guard is not null)
                {
                    _ = guard.RequestPowerActionAsync(kind, "All downloads finished.", null, CancellationToken.None);
                }
                else if (kind == Gannet.Core.Queues.PostQueueActionKind.ShutdownSystem)
                {
                    ShutdownCountdownDialog.ShowShutdownCountdown(this, ShutdownArmScope.AllDownloads);
                }
            }
        }
        catch (Exception ex)
        {
            StatusLine.Text = "Shutdown scheduling failed: " + ex.Message;
        }
    }

    private bool _shutdownArmed;

    private void ShowCompleteDialog(DownloadRow row)
    {
        if (IsUserBusyNow()) return;
        var wantsDialog = row.ShowCompletionDialog ?? _settings.ShowDownloadCompleteDialog;
        // Restored completed tasks are historical: only a completion observed
        // in this session gets a fresh complete window.
        var sessionFresh = (row.CompletedUtc ?? row.PayloadCompleteAtUtc) is { } completed
            && completed >= _runStartedUtc.AddSeconds(-1);
        _windows.ShowComplete(
            row,
            wantsDialog,
            DialogUiEnabled,
            sessionFresh,
            _manager.Rows.Contains(row),
            r => new DownloadCompleteDialog(r, _settings) { Owner = this });
    }

    // TASK 0.39 (D-045): rows leaving the store (remove-only or
    // delete-from-disk) must not leave a stale completion window behind.
    private void CloseCompletionDialogForRow(DownloadRow row)
        => _windows.CloseCompleteForRow(row);

    internal void CancelAndDeleteRow(DownloadRow row) => CancelAndDisposeRow(row, Gannet.Core.Engine.RowDeleteCleanupMode.PayloadAndControlFile);

    internal void CancelAndRemoveRow(DownloadRow row) => CancelAndDisposeRow(row, Gannet.Core.Engine.RowDeleteCleanupMode.NeitherKeepAllFiles);

    // Immediate cancel (small download, or the confirm setting is off): the
    // partial is kept for the Undo window; Undo resumes. Small partials are
    // discarded once the Undo window expires (see ProcessPendingCancelCleanup).
    internal void CancelRowWithUndo(DownloadRow row)
    {
        if (row.State is DownloadState.Completed or DownloadState.Cancelled or DownloadState.Error) return;
        CancelRowWithUndoSingle(row);
        ShowUndoToast(Strings.GetOr("upd-status-download-cancelled", "Download cancelled."), "↩",
            () => CancelRowsWithUndoUndo(new[] { row }));
    }

    private void CancelRowWithUndoSingle(DownloadRow row)
    {
        if (row.State is DownloadState.Completed or DownloadState.Cancelled or DownloadState.Error) return;
        var small = row.Downloaded < CancelConfirmationPolicy.ThresholdBytes;
        _manager.Cancel(row);
        if (small && _manager.Rows.Contains(row))
            _pendingCancelCleanup[row] = DateTime.UtcNow.AddSeconds(UndoToastTimeoutSeconds);
    }

    private void CancelRowsWithUndoUndo(IReadOnlyList<DownloadRow> rows)
    {
        foreach (var row in rows)
        {
            _pendingCancelCleanup.Remove(row);
            _pendingDeletePartial.Remove(row);
            if (!_manager.Rows.Contains(row)) continue;
            if (row.State is DownloadState.Cancelled or DownloadState.Paused)
            {
                try { _manager.Resume(row); } catch { }
            }
        }
    }

    // Batch form: cancel each row immediately, ONE Undo toast resumes them all.
    internal void CancelRowsWithUndo(IReadOnlyList<DownloadRow> rows)
    {
        var list = rows.ToList();
        foreach (var row in list) CancelRowWithUndoSingle(row);
        ShowUndoToast(Strings.GetOr("upd-status-download-cancelled", "Download cancelled."), "↩",
            () => CancelRowsWithUndoUndo(list));
    }

    // Confirmed cancel WITH "Delete partial file": cancel now; once the row is
    // terminally Cancelled the partial artifacts are deleted and the journal
    // dropped, but the row stays so Restart starts a fresh download. A row
    // that completed meanwhile keeps its file (race guard in the drain).
    internal void CancelRowDeletePartial(DownloadRow row)
    {
        if (row.State is DownloadState.Completed or DownloadState.Cancelled or DownloadState.Error) return;
        _manager.Cancel(row);
        _pendingDeletePartial.Add(row);
    }

    // Drain: expiry cleanup for immediate cancels + confirmed-delete partials.
    private void ProcessPendingCancelCleanup()
    {
        var now = DateTime.UtcNow;
        foreach (var (row, deadline) in _pendingCancelCleanup.ToList())
        {
            if (!_manager.Rows.Contains(row)) { _pendingCancelCleanup.Remove(row); continue; }
            if (row.State == DownloadState.Completed) { _pendingCancelCleanup.Remove(row); continue; }
            if (row.State != DownloadState.Cancelled)
            {
                if (now >= deadline) _pendingCancelCleanup.Remove(row);
                continue;
            }
            if (now < deadline) continue;
            _pendingCancelCleanup.Remove(row);
            DiscardCancelledPartial(row);
        }
        foreach (var row in _pendingDeletePartial.ToList())
        {
            if (!_manager.Rows.Contains(row)) { _pendingDeletePartial.Remove(row); continue; }
            if (row.State == DownloadState.Completed) { _pendingDeletePartial.Remove(row); continue; }
            if (row.State != DownloadState.Cancelled) continue;
            _pendingDeletePartial.Remove(row);
            DiscardCancelledPartial(row);
        }
    }

    // Deletes ONLY the cancelled partial's artifacts. Never the final file of
    // a completed row: callers guarantee State == Cancelled.
    private void DiscardCancelledPartial(DownloadRow row)
    {
        try { Gannet.Core.Engine.Aria2RowCleanup.PayloadAndControl(row.TargetPath, row.TorrentRootFolder); } catch { }
        try { if (File.Exists(row.JournalPath)) File.Delete(row.JournalPath); } catch { }
        try { if (File.Exists(row.JournalPath + ".tmp")) File.Delete(row.JournalPath + ".tmp"); } catch { }
        row.NeedsFreshProbe = true;
        try { Persist(); } catch { }
    }

    // A live writer owns the target file, so destructive actions
    // are deferred until the run reaches a terminal state. Queued rows cancel
    // synchronously and are disposed immediately. TASK 0.55 (Feature F14): the
    // mode picks exactly what is deleted at removal time; Cancel = zero action.
    private void CancelAndDisposeRow(DownloadRow row, Gannet.Core.Engine.RowDeleteCleanupMode mode)
    {
        if (mode == Gannet.Core.Engine.RowDeleteCleanupMode.Cancel) return;
        if (row.State is DownloadState.Running or DownloadState.Probing or DownloadState.Queued)
        {
            _cancelDispose[row] = mode;
            _manager.Cancel(row);
            if (row.State is DownloadState.Cancelled or DownloadState.Paused or DownloadState.Error)
            {
                _cancelDispose.Remove(row);
                RemoveRow(row, mode);
            }
            return;
        }
        RemoveRow(row, mode);
    }

    private void ProcessCancelDelete()
    {
        // TASK 0.55 (Feature F14 / B8): the deferred-disposal drain. A row whose
        // cancel was requested with a destructive mode reaches terminal state and
        // is disposed per the requested mode; a cancellation that lost the race
        // against success keeps its file and stays in the list (destructive modes only).
        if (_cancelDispose.Count == 0) return;
        foreach (var (row, mode) in _cancelDispose.ToList())
        {
            if (!_manager.Rows.Contains(row))
            {
                _cancelDispose.Remove(row);
                continue;
            }
            if (row.State is DownloadState.Running or DownloadState.Probing or DownloadState.Queued) continue;
            _cancelDispose.Remove(row);
            if (mode != Gannet.Core.Engine.RowDeleteCleanupMode.NeitherKeepAllFiles && row.State == DownloadState.Completed) continue;
            RemoveRow(row, mode);
        }
    }

    private readonly HashSet<DownloadRow> _completedSeen = new();
    private readonly HashSet<DownloadRow> _failedSeen = new();
    private readonly HashSet<DownloadRow> _payloadCompletionSeen = new();
    // Start/pause/resume sounds are driven by observed state transitions, not
    // by call sites: the manager can settle a row asynchronously after a pause
    // or a cancelled probe. _soundLastState keeps the last observed stable
    // state (Queued/Probing are skipped), so a run that re-enters Running after
    // Paused/Cancelled/Error is a resume while a fresh row or a redownload is a
    // start.
    private readonly Dictionary<DownloadRow, DownloadState> _soundLastState = new();
    private readonly HashSet<DownloadRow> _soundRunEdgeSeen = new();
    private readonly HashSet<DownloadRow> _soundLiveScratch = new();
    private readonly List<DownloadRow> _soundStaleScratch = new();
    private int _refreshUiTickCounter;
    private int _lastRefreshRowCount = -1;
    private string _lastRefreshSearchText = "";
    private string _lastRefreshStatusFilter = "";
    private string _lastRefreshCategoryFilter = "";
    private DownloadUiMode _lastRefreshUiMode = (DownloadUiMode)(-1);
    private int _cachedVisibleCount = -1;
    private bool _shuttingDown;

    // Smoke seams for the completion-edge extras: the opener and the sound
    // are suppressible; the stamp and AV record their outcomes in fields.
    internal Action<string>? OpenCompletedHook { get; set; }
    internal Action? PlaySoundHook { get; set; }
    private string? _smokeOpenedPath;
    private DateTime? _smokeStampedUtc;
    private bool _smokeSoundFired;
    private bool _smokeAvRan;

    // M19/M18: split into extras (idempotent-ish: stamp, AV, sound) and the
    // after-download open action, which is at-most-once via the outbox.
    private void InvokeCompletedAction(DownloadRow row)
    {
        InvokeCompletionExtras(row);
        InvokeAfterDownloadOpen(row);
    }

    private void InvokeCompletionExtras(DownloadRow row)
    {
        // Restored rows are historical: only a completion observed in this session
        // runs the extras (mirrors ShowCompleteDialog's session-time guard).
        if ((row.CompletedUtc ?? row.PayloadCompleteAtUtc) is not { } completedAt || completedAt < _runStartedUtc.AddSeconds(-1)) return;
        Services.CrashReportingHost.LogBreadcrumb("download", "completed");
        // M19 extras, all on the once-per-row completion edge: stamp the file
        // with the server's Last-Modified, run the configured AV command, play
        // the completion sound.
        if (_settings.ApplyServerTimestamp) _ = StampServerTimestampAsync(row);
        if (_settings.AvEnabled && !string.IsNullOrWhiteSpace(_settings.AvCommand)) RunAvScan(row);
        if (_settings.Sounds.DownloadComplete.Enabled)
        {
            if (PlaySoundHook is { } play)
            {
                _smokeSoundFired = true;
                play();
            }
            else
            {
                SoundService.Play(_settings.Sounds.DownloadComplete, System.Media.SystemSounds.Asterisk, "DownloadComplete");
            }
        }
    }

    private void InvokeAfterDownloadOpen(DownloadRow row)
    {
        if ((row.CompletedUtc ?? row.PayloadCompleteAtUtc) is not { } completedAt || completedAt < _runStartedUtc.AddSeconds(-1)) return;
        // M18 after-download open action: at-most-once per cycle. External
        // commands (open file/open folder) must not re-run when a crash makes
        // their previous outcome uncertain.
        var effectiveAction = !string.IsNullOrWhiteSpace(row.CompletionActionOverride)
            ? row.CompletionActionOverride
            : _settings.CompletedFileAction;
        switch (effectiveAction)
        {
            case "open-file":
                if (OpenCompletedHook is { } recordFile)
                {
                    _smokeOpenedPath = row.TargetPath;
                    recordFile(row.TargetPath);
                    return;
                }
                try
                {
                    Process.Start(new ProcessStartInfo(row.TargetPath) { UseShellExecute = true });
                }
                catch { }
                break;
            case "open-folder":
                var dir = Path.GetDirectoryName(row.TargetPath) ?? "";
                if (OpenCompletedHook is { } recordDir)
                {
                    _smokeOpenedPath = dir;
                    recordDir(dir);
                    return;
                }
                try
                {
                    Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
                }
                catch { }
                break;
        }
    }

    // Outbox dispatcher adapters: wrap existing helpers with the delivery-record
    // parameter required by the dispatcher's at-most-once policy.
    private void InvokeCompletionExtrasHandler(PersistedCompletionAction action, DownloadRow row)
        => InvokeCompletionExtras(row);

    private void InvokeAfterDownloadOpenHandler(PersistedCompletionAction action, DownloadRow row)
        => InvokeAfterDownloadOpen(row);

    private void ShowCompleteDialogHandler(PersistedCompletionAction action, DownloadRow row)
        => ShowCompleteDialog(row);

    private void CheckShutdownOnCompletionHandler(PersistedCompletionAction action, DownloadRow row)
        => CheckShutdownOnCompletion(row);

    private void QueueGrabberOfflineRewriteHandler(PersistedCompletionAction action, DownloadRow row)
        => QueueGrabberOfflineRewrite(row);

    private void RegisterQuotaBytesHandler(PersistedCompletionAction action, DownloadRow row)
        => _manager.RegisterQuotaBytesForRow(row);

    // Server timestamp: a completion-edge HEAD picks up Last-Modified and
    // stamps the finished target. Failures are silent (offline servers,
    // auth-gated hosts) — the file simply keeps its download time.
    private async System.Threading.Tasks.Task StampServerTimestampAsync(DownloadRow row)
    {
        try
        {
            if (!Uri.TryCreate(row.Url, UriKind.Absolute, out var uri)) return;
            using var request = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Head, uri);
            using var response = await _manager.Http.SendAsync(request,
                System.Net.Http.HttpCompletionOption.ResponseHeadersRead);
            if (response.Content.Headers.LastModified is { } stamp)
            {
                File.SetLastWriteTimeUtc(row.TargetPath, stamp.UtcDateTime);
                _smokeStampedUtc = stamp.UtcDateTime;
            }
        }
        catch { }
    }

    // External scanner hook: {file} expands to the quoted target path; the
    // scan runs hidden and detached from the UI.
    private void RunAvScan(DownloadRow row)
    {
        // TASK 0.90 (F24 / AD-90-05): when F24 is enabled it SUPERSEDES this
        // legacy raw-Arguments scanner — exactly one scan per completion.
        if (_liveSettings?.Scanner is not null && _liveSettings.Scanner.Config.MasterEnabled)
            return;
        try
        {
            var args = _settings.AvParameters.Trim().Replace("{file}", $"\"{row.TargetPath}\"");
            Process.Start(new ProcessStartInfo
            {
                FileName = _settings.AvCommand.Trim(),
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            _smokeAvRan = true;
        }
        catch
        {
            StatusLine.Text = "Antivirus command failed to start.";
        }
    }

    // Explicit destructive action behind Shift+Del and the coral menu items.
    // Completed rows lose their file; live/error rows lose their partial data.
    // Del and Shift+Del both ask via the simple RemoveDownloadDialog; torrent rows
    // additionally get a .torrent/resume-state checkbox. With confirmation bypassed
    // in smoke mode, payload + control file are deleted (historical behavior).
    private void OnDeleteFileFromDisk(object sender, RoutedEventArgs e)
    {
        var rows = SelectedRows();
        if (rows.Count == 0) return;
        var mode = Gannet.Core.Engine.RowDeleteCleanupMode.PayloadAndControlFile;
        if (_settings.ConfirmDeleteFiles || !App.SmokeMode)
        {
            var ask = new RemoveDownloadDialog(
                rows[0].FileNameText,
                rows.Count,
                includeTorrentOptions: rows.Any(IsTorrentLifecycleRow)) { Owner = this };
            if (ask.ShowDialog() != true) return;
            mode = ask.CleanupMode;
            if (mode == Gannet.Core.Engine.RowDeleteCleanupMode.Cancel) return;
        }
        foreach (var row in rows) CancelAndDisposeRow(row, mode);
        StatusLine.Text = mode switch
        {
            Gannet.Core.Engine.RowDeleteCleanupMode.PayloadAndControlFile => rows.All(IsTorrentLifecycleRow)
                ? (rows.Count == 1 ? "Deleted torrent and all downloaded files from disk." : $"Deleted {rows.Count} torrents and all files from disk.")
                : (rows.Count == 1 ? "Deleted file from disk and removed from list." : $"Deleted {rows.Count} files from disk and removed from list."),
            Gannet.Core.Engine.RowDeleteCleanupMode.ControlFileOnly => $"Deleted .torrent and resume control file for {rows.Count} task(s). Downloaded files kept on disk.",
            Gannet.Core.Engine.RowDeleteCleanupMode.NeitherKeepAllFiles => rows.All(IsTorrentLifecycleRow)
                ? (rows.Count == 1 ? "Removed torrent from the list. Files on disk were kept." : $"Removed {rows.Count} torrents from the list. Files on disk were kept.")
                : (rows.Count == 1 ? "Removed download from the list. File on disk was kept." : $"Removed {rows.Count} downloads from the list. Files on disk were kept."),
            _ => $"Removing {rows.Count} task(s) from the list."
        };
    }

    private void UpdateButtons()
    {
        if (SortButton is { }) SortButton.IsEnabled = _manager.Rows.Count > 0;
        UpdateNavigationCounts();
    }

    private System.Collections.Generic.List<DownloadRow> SelectedRows()
        => Downloads.SelectedItems.OfType<DownloadRow>().ToList();

    private void OnAddUrl(object sender, RoutedEventArgs e)
    {
        OpenFileInfoDialog(null, null, null);
    }

    private FileInfoDialog? OpenFileInfoDialog(string? url, string? primeDir, int? conns, bool smokeAutoStart = false,
        string? smokeAuthUser = null, string? smokeAuthPass = null, bool? smokeSaveLogin = null,
        string? smokeMode = null, string? presetQueue = null, int smokeEagerHoldMs = 0,
        bool smokeCancelEager = false, string? smokeEagerMoveDir = null, bool smokePreview = false,
        CaptureItem? capture = null, string? primeFileName = null, Window? ownerOverride = null,
        bool standalone = false)
    {
        var dialog = new FileInfoDialog(_settings, _manager.Http, url, smokeAutoStart: smokeAutoStart,
            smokeAuthUser: smokeAuthUser, smokeAuthPass: smokeAuthPass, smokeSaveLogin: smokeSaveLogin,
            smokeLater: string.Equals(smokeMode, "later", StringComparison.OrdinalIgnoreCase),
            presetQueue: presetQueue,
            eagerStart: _settings.StartImmediatelyWhileInfo,
            smokeEagerHoldMs: smokeEagerHoldMs, smokeCancelEager: smokeCancelEager,
            smokeEagerMoveDir: smokeEagerMoveDir, smokePreview: smokePreview,
            browserCookies: capture?.BrowserCookies, browserUserAgent: capture?.UserAgent,
            browserReferrer: capture?.Referrer, capture: capture)
        {
            // Standalone captures (browser link, main window hidden) must not
            // drag the full Gannet window to the foreground.
            Owner = standalone ? null : ownerOverride ?? this
        };
        dialog.IsStandaloneModeless = standalone;
        if (standalone)
        {
            dialog.WindowStartupLocation = System.Windows.WindowStartupLocation.CenterScreen;
            // Standalone capture prompts must be created topmost (WS_EX_TOPMOST at
            // HWND creation) because post-Show topmost transitions can be dropped,
            // so the browser capture prompt stays visible from the moment it appears.
            dialog.Topmost = true;
        }
        // Eager pre-transfer: the dialog asks the shell to start a real row as
        // soon as the probe lands, so data accumulates while it is still open.
        dialog.EagerStartHook = provisional =>
        {
            // TASK 0.91 (AD-91-05): when the variant picker is enabled for a
            // DASH/HLS stream, suppress the eager row until the user selects a
            // variant or chooses the default — otherwise the picker is bypassed.
            var picker = _liveSettings?.Picker;
            if (picker is not null && picker.Config.MasterEnabled && picker.Config.ShowPickerOnDownload
                && (provisional.Url.Contains(".mpd", StringComparison.OrdinalIgnoreCase)
                    || provisional.Url.Contains(".m3u8", StringComparison.OrdinalIgnoreCase)))
                return null;
            if (_manager.FindDuplicateLinks(provisional.Url).Count > 0) return null;
            return _manager
                .AddFromUrlAsync(provisional.Url, provisional.SaveDir, provisional.Connections,
                    provisional.Description, provisional.Category, provisional.FileName,
                    authUser: provisional.AuthUser, authPass: provisional.AuthPass, queue: "General",
                    referrer: provisional.Referrer, browserCookies: provisional.BrowserCookies,
                    userAgent: provisional.UserAgent, streamType: provisional.StreamType)
                .GetAwaiter().GetResult();
        };
        dialog.EagerDiscardHook = DiscardEagerRow;
        dialog.FtpDirectoryRequested = (directory, user, pass) =>
            OpenFtpDirectoryBrowser(directory, user, pass);
        dialog.DuplicateHook = u => _manager.FindDuplicateLinks(u).FirstOrDefault();
        dialog.DuplicateResumeHook = r => _manager.Resume(r);
        dialog.DuplicateOpenHook = r => { Downloads.SelectedItem = r; Downloads.ScrollIntoView(r); Activate(); };
        dialog.DuplicateOpenFileHook = OpenContainingFolder;
        if (!standalone && capture is null)
        {
            dialog.EditQueuesRequested = key => OpenQueueScheduler(key, dialog);
        }
        if (primeDir is { Length: > 0 })
        {
            dialog.PrimeSaveDir(primeDir);
        }
        if (primeFileName is { Length: > 0 })
        {
            dialog.PrimeFileName(primeFileName);
        }
        if (conns is { } c)
        {
            dialog.ConnectionsBox.SelectedItem = c;
        }
        SetBasketIntakeBlocked(true);
        if (standalone)
        {
            dialog.Closed += (_, _) =>
            {
                SetBasketIntakeBlocked(false);
                if (dialog.TryGetResult(out var result))
                {
                    RunFileInfoResult(result, dialog.StartNow, dialog);
                }
                else
                {
                    // Cancel: the eager transfer and any partial file go with it.
                    // If it already reached a terminal state the row is dropped from
                    // Downloads but the bytes and journal are left untouched.
                    dialog.DiscardEager(EagerDiscardReason.Cancel);
                }
            };
            try
            {
                dialog.Show();
                dialog.ForceForeground();
                return dialog;
            }
            catch
            {
                SetBasketIntakeBlocked(false);
                throw;
            }
        }
        try
        {
            var dlgRes = dialog.ShowDialog();
            if (dlgRes != true)
            {
                // Cancel: the eager transfer and any partial file go with it.
                // If it already reached a terminal state the row is dropped from
                // Downloads but the bytes and journal are left untouched.
                dialog.DiscardEager(EagerDiscardReason.Cancel);
                return dialog;
            }
            if (dialog.TryGetResult(out var result))
            {
                RunFileInfoResult(result, dialog.StartNow, dialog);
            }
            return dialog;
        }
        finally
        {
            SetBasketIntakeBlocked(false);
        }
    }

    private sealed record AddDownloadRequest(
        string Url,
        string? Directory = null,
        int? Connections = null,
        string? Description = null,
        string? CategoryOverride = null,
        string? FileNameOverride = null,
        string? AuthUser = null,
        string? AuthPass = null,
        string? Queue = null,
        string? Referrer = null,
        string? StreamType = null,
        string? DashVideoId = null,
        string? DashAudioId = null,
        string? DashTextId = null,
        IReadOnlyList<BrowserCookie>? BrowserCookies = null,
        string? UserAgent = null,
        bool Deferred = false,
        bool Held = false,
        bool Silent = false,
        DownloadRow? Except = null,
        DuplicateLinkAction? ForcedAction = null,
        int? PayloadIndex = null,
        string? ContentType = null,
        string? SourceUrl = null,
        int[]? TorrentFileSelection = null,
        long TorrentExpectedBytes = -1,
        IReadOnlyList<TorrentFileInfo>? TorrentSelectedFiles = null,
        bool IsPrivateTorrent = false,
        bool TorrentRemoveUnselectedFiles = false,
        IReadOnlyList<TorrentFileInfo>? TorrentAllFiles = null,
        string? TorrentRootFolder = null,
        bool SeedExistingFiles = false,
        string? SeedExistingTargetPath = null,
        IReadOnlyList<string>? MetalinkMirrors = null,
        string? ExpectedSha256 = null,
        bool AllowOverwrite = false);

    private static DuplicateLinkAction ParseDuplicatePolicy(string? policy) =>
        (policy ?? "").Trim().ToLowerInvariant() switch
        {
            "overwrite" => DuplicateLinkAction.Overwrite,
            "rename" => DuplicateLinkAction.Rename,
            "skip" => DuplicateLinkAction.Skip,
            _ => DuplicateLinkAction.Ask
        };

    private async Task<DownloadRow?> AddDownloadAsync(AddDownloadRequest request)
    {
        // TASK 0.64 (v2.0.1): magnet/torrent submissions are never silent.
        // One audit line per submission attempt, including the blocked case.
        if (Gannet.Core.Engine.MagnetLink.IsMagnet(request.Url)
            || string.Equals(request.StreamType, "torrent", StringComparison.OrdinalIgnoreCase))
        {
            if (MagnetSubmissionAudit.Describe(request.Url, MagnetSubmissionAudit.AddUrlMode) is { } submitted)
            {
                try { DownloadStore.Audit(submitted); } catch { }
            }
            if (!await WaitForTorrentRecoveryAsync(TimeSpan.FromSeconds(15)))
            {
                // One fresh reconciliation pass per user-initiated add: a row
                // that has since become verifiable (or whose engine job
                // reappeared) opens the gate; otherwise it stays honestly
                // blocked and the status line keeps the truth visible.
                _torrentRecovery = null;
                if (!await WaitForTorrentRecoveryAsync(TimeSpan.FromSeconds(15)))
                {
                    StatusLine.Text = "Torrent recovery is incomplete; Gannet will not start a new torrent job until recovery succeeds.";
                    if (MagnetSubmissionAudit.Describe(request.Url, MagnetSubmissionAudit.AddUrlBlockedTorrentRecoveryMode) is { } blocked)
                    {
                        try { DownloadStore.Audit(blocked); } catch { }
                    }
                    return null;
                }
            }
        }
        // Quality and subtitle rows share one manifest URL; the representation
        // ids are what makes them distinct downloads.
        var duplicates = _manager.FindDuplicateLinks(request.Url, request.DashVideoId, request.DashAudioId,
                request.DashTextId)
            .Where(r => !ReferenceEquals(r, request.Except))
            .ToList();
        var action = request.ForcedAction ?? ParseDuplicatePolicy(_settings.DuplicateLinkPolicy);
        if (duplicates.Count > 0)
        {
            if (action == DuplicateLinkAction.Ask)
            {
                if (request.Silent || App.SmokeMode)
                {
                    action = DuplicateLinkAction.Skip;
                }
                else
                {
                    var dialog = new DuplicateLinkDialog(duplicates[0]) { Owner = this };
                    action = dialog.ShowDialog() == true ? dialog.Action : DuplicateLinkAction.Skip;
                }
            }

            switch (action)
            {
                case DuplicateLinkAction.Skip:
                    var dup = duplicates[0];
                    StatusLine.Text = $"Duplicate link skipped: {dup.FileNameText}";
                    // TASK 0.97: gate the EXISTING in-app toast — no new rendering.
                    if (ToastShouldDeliver(ToastEventType.Warning))
                    {
                        ShowToast($"Duplicate skipped: {dup.FileNameText}", "🔗", "Show", () =>
                        {
                            Downloads.SelectedItem = dup;
                            Downloads.ScrollIntoView(dup);
                        });
                    }
                    return null;
                case DuplicateLinkAction.Overwrite:
                    foreach (var duplicate in duplicates)
                    {
                        if (!await _manager.RemoveDuplicateForOverwriteAsync(duplicate))
                        {
                            StatusLine.Text = $"Could not overwrite {duplicate.FileNameText}; it is still in use.";
                            return null;
                        }
                    }
                    break;
            }
        }

        var forceUnique = duplicates.Count > 0 && action == DuplicateLinkAction.Rename;
        if (request.Held)
        {
            return await _manager.AddFromUrlHeldAsync(request.Url, request.Directory, request.Connections,
                request.Description, request.CategoryOverride, request.FileNameOverride,
                request.AuthUser, request.AuthPass, request.Queue, request.Referrer,
                request.StreamType, request.DashVideoId, request.DashAudioId, request.DashTextId,
                request.BrowserCookies, request.UserAgent, forceUnique,
                allowExistingTarget: request.AllowOverwrite,
                payloadIndex: request.PayloadIndex,
                contentType: request.ContentType, sourceUrl: request.SourceUrl,
                fileSelection: request.TorrentFileSelection, expectedFileSize: request.TorrentExpectedBytes, selectedFiles: request.TorrentSelectedFiles, privateTorrent: request.IsPrivateTorrent,
            removeUnselectedFiles: request.TorrentRemoveUnselectedFiles, allFiles: request.TorrentAllFiles, torrentRootFolder: request.TorrentRootFolder, seedExistingFiles: request.SeedExistingFiles, seedExistingTargetPath: request.SeedExistingTargetPath,
            metalinkMirrors: request.MetalinkMirrors, expectedSha256: request.ExpectedSha256);
        }
        if (request.Deferred)
        {
            return await _manager.AddFromUrlDeferredAsync(request.Url, request.Directory, request.Connections,
                request.Description, request.CategoryOverride, request.FileNameOverride,
                request.AuthUser, request.AuthPass, request.Queue, request.Referrer,
                request.BrowserCookies, request.UserAgent,
                request.StreamType, request.DashVideoId, request.DashAudioId, request.DashTextId, forceUnique,
                allowExistingTarget: request.AllowOverwrite,
                payloadIndex: request.PayloadIndex,
                contentType: request.ContentType, sourceUrl: request.SourceUrl,
                fileSelection: request.TorrentFileSelection, expectedFileSize: request.TorrentExpectedBytes, selectedFiles: request.TorrentSelectedFiles, privateTorrent: request.IsPrivateTorrent,
            removeUnselectedFiles: request.TorrentRemoveUnselectedFiles, allFiles: request.TorrentAllFiles, torrentRootFolder: request.TorrentRootFolder, seedExistingFiles: request.SeedExistingFiles, seedExistingTargetPath: request.SeedExistingTargetPath,
            metalinkMirrors: request.MetalinkMirrors, expectedSha256: request.ExpectedSha256);
        }
        return await _manager.AddFromUrlAsync(request.Url, request.Directory, request.Connections,
            request.Description, request.CategoryOverride, request.FileNameOverride,
            request.AuthUser, request.AuthPass, request.Queue, request.Referrer,
            request.StreamType, request.DashVideoId, request.DashAudioId, request.DashTextId,
            request.BrowserCookies, request.UserAgent, forceUnique,
            allowExistingTarget: request.AllowOverwrite,
            payloadIndex: request.PayloadIndex,
            contentType: request.ContentType, sourceUrl: request.SourceUrl,
            fileSelection: request.TorrentFileSelection, expectedFileSize: request.TorrentExpectedBytes, selectedFiles: request.TorrentSelectedFiles, privateTorrent: request.IsPrivateTorrent,
            removeUnselectedFiles: request.TorrentRemoveUnselectedFiles, allFiles: request.TorrentAllFiles, torrentRootFolder: request.TorrentRootFolder, seedExistingFiles: request.SeedExistingFiles, seedExistingTargetPath: request.SeedExistingTargetPath,
            metalinkMirrors: request.MetalinkMirrors, expectedSha256: request.ExpectedSha256);
    }

    // Applies the composed File Info result: optional saved-login persistence,
    internal static DuplicateLinkAction? DuplicateActionForResult(FileInfoDialog.Result result)
    {
        if (!result.DuplicateAcknowledged) return null;
        return result.DestinationAction switch
        {
            "skip" => DuplicateLinkAction.Skip,
            "replace" => DuplicateLinkAction.Overwrite,
            _ => DuplicateLinkAction.Rename
        };
    }

    // URL-history commit, lane persistence, then the queued add — started
    // immediately (Start) or deferred without a pump call (Add Later).
    private async void RunFileInfoResult(FileInfoDialog.Result result, bool startNow = true, FileInfoDialog? dialog = null)
    {
        var scheduleUtc = result.Schedule == FileInfoDialog.ScheduleSelection.StartAt && result.ScheduledStartUtc is { } scheduled
            ? scheduled
            : (DateTime?)null;
        var deferredByResult = !startNow || scheduleUtc.HasValue;

        if (result.StreamType == "mega-folder" && result.MegaBatchFiles is { Count: > 0 } megaFiles)
        {
            var megaQueue = ApplyResultMeta(result);
            var folderRootName = CleanMediaName(Path.GetFileName(result.FileName)) ?? "MEGA";
            var baseDir = string.IsNullOrWhiteSpace(result.SaveDir)
                ? _settings.DefaultDirectory
                : result.SaveDir;
            var added = 0;
            DownloadRow? firstScheduled = null;
            foreach (var mf in megaFiles)
            {
                var relParts = mf.RelativePath.Replace('\\', '/')
                    .Split('/', StringSplitOptions.RemoveEmptyEntries)
                    .Where(seg => seg is not ("." or ".."))
                    .Select(seg => CleanMediaName(seg) ?? "_")
                    .ToArray();
                var fileName = relParts.Length > 0 ? relParts[^1] : (CleanMediaName(mf.RelativePath) ?? "download.bin");
                var subSegments = relParts.Length > 1 ? relParts[..^1] : Array.Empty<string>();
                var targetDir = subSegments.Length > 0
                    ? Path.Combine(new[] { baseDir, folderRootName }.Concat(subSegments).ToArray())
                    : Path.Combine(baseDir, folderRootName);
                var row = await AddDownloadAsync(new AddDownloadRequest(
                    mf.Url, targetDir, result.Connections, result.Description,
                    FileNameOverride: fileName,
                    CategoryOverride: result.Category,
                    Queue: megaQueue,
                    Referrer: result.Referrer,
                    StreamType: "mega",
                    ContentType: mf.ContentType,
                    SourceUrl: result.Url,
                    TorrentExpectedBytes: mf.Size,
                    Deferred: deferredByResult));
                if (row is not null)
                {
                    added++;
                    if (scheduleUtc is { } megaSchedule)
                    {
                        _manager.ScheduleRow(row, megaSchedule);
                        firstScheduled ??= row;
                    }
                }
            }
            if (added > 0)
            {
                if (scheduleUtc is { } mS)
                {
                    ShowScheduleToast(firstScheduled ?? _manager.Rows.LastOrDefault(), mS);
                }
                else
                {
                    StatusLine.Text = startNow
                        ? $"Started {added} MEGA folder download{(added == 1 ? "" : "s")}."
                        : $"Added {added} MEGA folder download{(added == 1 ? "" : "s")} to queue.";
                }
            }
            return;
        }

        if (dialog?.StagedPath is { Length: > 0 } staged && File.Exists(staged))
        {
            var targetDir = string.IsNullOrWhiteSpace(result.SaveDir)
                ? _settings.DefaultDirectory
                : result.SaveDir;
            var targetName = string.IsNullOrWhiteSpace(result.FileName)
                ? Path.GetFileName(staged)
                : result.FileName;
            var targetPath = DownloadManager.MakeTargetPathNamed(targetName, targetDir);
            try
            {
                targetPath = await PublishStagedFileAsync(staged, targetPath, result.Url);
            }
            catch (Exception ex)
            {
                StatusLine.Text = $"Failed to save staged file: {ex.Message}";
                return;
            }

            var stagedQueue = ApplyResultMeta(result);
            var completedRow = _manager.AddCompletedLocalFile(targetPath, result.Url, result.Category, stagedQueue, result.Description);
            StatusLine.Text = $"Download complete: {completedRow.FileNameText}";
            NotifyDownloadFinished(completedRow);
            return;
        }

        if (result.DestinationAction == "skip")
        {
            dialog?.DiscardEager(EagerDiscardReason.Cancel);
            StatusLine.Text = "Skipped: a file with this name already exists.";
            return;
        }

        DownloadRow? discardedEager = null;
        if (dialog?.EagerRow is { } deferredEager && deferredByResult)
        {
            // Add Later reuses the provisional row instead of discarding it and
            // re-adding a second row. The download can pause at its current
            // byte count and resume later through the normal queue path. A
            // row that happened to complete while the dialog sat open remains
            // that one completed entry; it is never torn down just because
            // the user chose Add Later.
            var deferredQueue = ApplyResultMeta(result);
            _manager.AdoptEagerRow(deferredEager, result.Description ?? "", result.Category, deferredQueue);
            if (deferredEager.State != DownloadState.Completed)
                _manager.EnqueueDeferred(deferredEager);
            if (scheduleUtc is { } eagerSchedule && deferredEager.State != DownloadState.Completed)
            {
                _manager.ScheduleRow(deferredEager, eagerSchedule);
                ShowScheduleToast(deferredEager, eagerSchedule);
                return;
            }
            StatusLine.Text = deferredEager.State == DownloadState.Completed
                ? $"Download completed while File Info was open ({deferredEager.Downloaded:N0} bytes)."
                : $"Download queued for {deferredQueue}.";
            return;
        }
        if (dialog?.EagerRow is { } eager)
        {
            // Adoption when the operator confirmed the download the dialog had
            // already started (same URL, destination, name and credentials).
            // Any edit restarts from scratch: the running row cannot be
            // re-pointed mid-flight, so the provisional transfer is discarded.
            var same = startNow
                && string.Equals(eager.Url, result.Url, StringComparison.OrdinalIgnoreCase)
                && string.Equals(dialog.EagerDir, result.SaveDir, StringComparison.OrdinalIgnoreCase)
                && string.Equals(dialog.EagerName, result.FileName, StringComparison.OrdinalIgnoreCase)
                && string.Equals(dialog.EagerUser, result.AuthUser, StringComparison.Ordinal)
                && string.Equals(dialog.EagerPass, result.AuthPass, StringComparison.Ordinal);
            if (same)
            {
                var adoptedQueue = ApplyResultMeta(result);
                _manager.AdoptEagerRow(eager, result.Description ?? "", result.Category, adoptedQueue);
                StatusLine.Text = $"Download started while the File Info dialog was open ({eager.Downloaded:N0} bytes in).";
                return;
            }
            dialog.DiscardEager();
            discardedEager = eager;
        }
        var queue = ApplyResultMeta(result);
        // TASK 0.91 (AD-91-05): the File Info flow is the pre-download trigger.
        // Publish the picker request before AddDownloadAsync; the shipped host
        // consumes it and applies the user's selection to Dash*Id fields.
        var picker = _liveSettings?.Picker;
        var pickerPending = picker is not null && picker.Config.MasterEnabled && picker.Config.ShowPickerOnDownload
            && scheduleUtc is null
            && (result.Url.Contains(".mpd", StringComparison.OrdinalIgnoreCase)
                || result.Url.Contains(".m3u8", StringComparison.OrdinalIgnoreCase));
        Gannet.Core.VariantPicker.VariantEnumeration? pickerEnumeration = null;
        if (pickerPending)
        {
            // ONE bounded, read-only manifest fetch through the shipped
            // DASH/HLS parsers — the picker shows the tracks this stream
            // actually declares instead of an empty placeholder.
            pickerEnumeration = await picker!.EnumerateAsync(result.Url);
            var request = new Gannet.Core.VariantPicker.PickerRequest(
                result.Url, pickerEnumeration, AutoEagerStartBlocked: true, DateTime.Now);
            Gannet.Shell.VariantPickerHost.VariantSelectionRequested?.Invoke(result.Url, request);
        }
        var addedRow = await AddDownloadAsync(new AddDownloadRequest(
            result.Url, result.SaveDir, result.Connections, result.Description, result.Category, result.FileName,
            result.AuthUser, result.AuthPass, queue, result.Referrer,
            BrowserCookies: result.BrowserCookies, UserAgent: result.UserAgent,
            StreamType: result.AudioOnly && (result.StreamType is null || result.StreamType.Length == 0)
                ? "music"
                : (result.StreamType is { Length: > 0 } st ? st : null),
            DashVideoId: result.AudioOnly ? "audio" : null,
            // AD-91-05: a picker-pending row is HELD (Paused/IsHeld) until the
            // user selects a variant or chooses the default — it must not be
            // Running or Queued before selection.
            Deferred: deferredByResult && !pickerPending, Held: pickerPending, Except: discardedEager,
            PayloadIndex: result.PayloadIndex,
            ContentType: result.ContentType, SourceUrl: result.SourceUrl,
            TorrentFileSelection: result.TorrentFileSelection,
            TorrentExpectedBytes: result.TorrentExpectedBytes,
            TorrentSelectedFiles: result.TorrentSelectedFiles,
            IsPrivateTorrent: result.IsPrivateTorrent,
            TorrentRemoveUnselectedFiles: result.TorrentRemoveUnselectedFiles,
            TorrentAllFiles: result.TorrentAllFiles,
            TorrentRootFolder: result.TorrentRootFolder,
            SeedExistingFiles: result.SeedExistingFiles,
            SeedExistingTargetPath: result.SeedExistingTargetPath,
            MetalinkMirrors: result.MetalinkMirrors,
            ExpectedSha256: result.ExpectedSha256,
            AllowOverwrite: result.DestinationAction == "replace",
            ForcedAction: DuplicateActionForResult(result)));
        if (addedRow is not null && scheduleUtc is { } rowSchedule)
        {
            _manager.ScheduleRow(addedRow, rowSchedule);
            ShowScheduleToast(addedRow, rowSchedule);
        }

        // Interactive picker: shown only AFTER the held row exists, so the
        // choice (or a dismissal) is applied to a real row and releases the
        // hold. Test-mode runs drive the panel through their own smoke hook.
        if (pickerPending && pickerEnumeration is not null
            && !Gannet.Core.Engine.ProfileRoot.TestModeEnabled)
        {
            ShowVariantPicker(result.Url, pickerEnumeration);
        }
    }

    private void ShowScheduleToast(DownloadRow? row, DateTime scheduledUtc)
    {
        var text = Strings.Format("toast-scheduled-format", ScheduleTimeFormat.DayTime(scheduledUtc));
        StatusLine.Text = text;
        if (!ToastShouldDeliver(ToastEventType.Completion)) return;
        ShowToast(text, "\u23F0", Strings.Get("view"), () =>
        {
            if (row is not null && _manager.Rows.Contains(row)) ShowRowInMainWindow(row);
        });
    }

    private void ShowVariantPicker(string downloadId, Gannet.Core.VariantPicker.VariantEnumeration enumeration)
    {
        try
        {
            var panel = new Gannet.Shell.Views.VariantPickerPanel(
                downloadId, enumeration, _liveSettings?.Picker) { Owner = this };
            panel.ShowDialog();
        }
        catch (Exception ex)
        {
            ReportPanelError("Variant Picker unavailable: " + ex.Message);
            _liveSettings?.Picker?.RecordNoInteraction(downloadId);
        }
    }

    // Saved-login persistence, URL-history commit and lane registration — the
    // shared metadata side of both the normal add and the eager adoption.
    private string ApplyResultMeta(FileInfoDialog.Result result)
    {
        if (result.SaveLogin
            && result.AuthUser.Length > 0
            && Uri.TryCreate(result.Url, UriKind.Absolute, out var uri))
        {
            var host = uri.Host;
            var existing = _settings.SavedLogins.FirstOrDefault(l => l.Matches(result.Url));
            if (existing is { })
            {
                existing.Username = result.AuthUser;
                existing.Password = result.AuthPass;
            }
            else
            {
                _settings.SavedLogins.Add(new SavedLogin
                {
                    HostPattern = host,
                    Username = result.AuthUser,
                    Password = result.AuthPass
                });
            }
            _settings.Save();
        }
        // History holds what the user typed — the original landing/input URL,
        // not the resolved destination — so re-pasting the same input works.
        CommitUrlHistory(string.IsNullOrWhiteSpace(result.SourceUrl) ? result.Url : result.SourceUrl);
        var queue = QueueNames.NormalizeKey(result.Queue);
        EnsureQueue(queue);
        return queue;
    }

    // Discards a provisional eager row: pause a live run, wait for the writer
    // to release the file, then remove the row, its journal and its partial
    // file. Retargeting the probe keeps finished rows intact (a finished file
    // is never destroyed here); cancelling the hosting dialog additionally
    // drops a terminal row from the library - bytes and journal are still
    // preserved, nothing is deleted off disk. Fire-and-forget; failures are
    // swallowed (nothing to clean).
    private void DiscardEagerRow(DownloadRow row, EagerDiscardReason reason) =>
        _ = DiscardEagerRowAsync(row, reason);

    private async System.Threading.Tasks.Task DiscardEagerRowAsync(DownloadRow row, EagerDiscardReason reason)
    {
        try
        {
            for (var i = 0; i < 100 && row.State == DownloadState.Probing; i++)
                await System.Threading.Tasks.Task.Delay(50);
            if (row.State == DownloadState.Running) _manager.Pause(row);
            for (var i = 0; i < 100 && row.State is DownloadState.Running or DownloadState.Probing; i++)
                await System.Threading.Tasks.Task.Delay(50);
            // A row that reached a terminal state owns its files: retargeting
            // the hosting dialog must never destroy them. When the user
            // actively cancels the dialog they never confirmed the download, so
            // the provisional row is removed from Downloads - but the bytes and
            // the journal are left untouched, so nothing is deleted off disk.
            if (row.State is DownloadState.Completed or DownloadState.Cancelled or DownloadState.Error)
            {
                if (reason == EagerDiscardReason.Cancel)
                {
                    var target = row.TargetPath;
                    _manager.RemoveAt(row, allowEmptyStore: true);
                    SetStatusNote($"Download had already finished when you cancelled; removed the provisional entry from Downloads. The finished file remains at '{target}'.");
                }
                return;
            }
            var targetPath = row.TargetPath;
            var journal = row.JournalPath;
            _manager.RemoveAt(row, allowEmptyStore: true);
            try { if (File.Exists(targetPath)) File.Delete(targetPath); } catch { }
            try { if (File.Exists(journal)) File.Delete(journal); } catch { }
            SetStatusNote("Discarded the provisional download that started while the File Info dialog was open.");
        }
        catch { }
    }

    private void SetStatusNote(string message) =>
        Dispatcher.BeginInvoke(new Action(() => StatusLine.Text = message));

    // URL history commit: most-recent-first, case-insensitive dedupe, hard cap.
    private void CommitUrlHistory(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        var clean = url.Trim();
        var hist = _settings.UrlHistory;
        var match = hist.FirstOrDefault(h => string.Equals(h, clean, StringComparison.OrdinalIgnoreCase));
        if (match is not null) hist.Remove(match);
        hist.Insert(0, clean);
        while (hist.Count > 20) hist.RemoveAt(hist.Count - 1);
        _settings.Save();
    }

    // Browser-capture entry point (native host -> pipe -> here): by default the
    // URL opens in the File Info dialog exactly like a manual add, carrying the
    // browser's cookies/User-Agent/Referer so authenticated downloads survive
    // the handoff. With "Show start download dialog" off the capture is added
    // directly with its detected category and default folder instead.
    internal void CaptureUrl(string url) => CaptureUrl(new CaptureItem(url, "", "", ""));

    // Clipboard monitoring is an automatic intake: apply the Options -> File
    // types policy before anything is shown, then ask through the lightweight
    // popup. Only OK/Enter reach the unchanged capture path, so Cancel/Esc can
    // never leave a File Info dialog or a download row behind. Explicit drop,
    // context-menu, media-panel, and manual adds intentionally bypass this gate.
    internal async System.Threading.Tasks.Task<bool> OfferClipboardAsync(string url)
    {
        if (!_settings.CaptureRules.IsAutomaticCaptureAllowed(url))
        {
            StatusLine.Text = "Clipboard URL skipped by the automatic capture rules (Options > File types).";
            return false;
        }

        if (IsUserBusyNow())
        {
            _pendingNotifications.EnqueueClipboard(url);
            SyncNotificationBadge();
            StatusLine.Text = Strings.GetOr("clipboard-link-waiting", "A clipboard link is waiting for review.");
            return false;
        }

        var accepted = await ClipboardCapturePopup.OfferAsync(url);
        if (accepted)
        {
            StatusLine.Text = "Clipboard link accepted.";
            CaptureUrl(url);
        }
        else
        {
            StatusLine.Text = "Clipboard link ignored.";
        }
        return accepted;
    }

    // A legacy connector replays the browser's whole download history when the
    // browser starts. CaptureService recognises that burst and drops it before
    // any dialog or row exists; this is the only user-visible signal.
    internal void ShowCaptureReplayNotice(int dropped)
    {
        StatusLine.Text = dropped == 1
            ? "Ignored an old browser download replay. Restart the browser fully to load connector 0.5.4."
            : $"Ignored a replay of {dropped} old browser downloads. Restart the browser fully to load connector 0.5.4.";
    }

    internal CaptureStatusSnapshot? GetCaptureStatusSnapshot()
    {
        if (!Dispatcher.CheckAccess()) return null;
        var active = 0;
        long total = 0;
        foreach (var row in _manager.Rows)
        {
            if (row.State == DownloadState.Running)
            {
                active++;
                var speed = row.SpeedBytesPerSec;
                if (speed > 0) total += speed;
            }
        }
        return new CaptureStatusSnapshot(
            Math.Max(0L, total),
            active,
            new Dictionary<string, bool> { ["liveSpeed"] = true });
    }

    internal CaptureSiteRuleResult ApplyCaptureSiteRule(string site, bool block)
    {
        string host;
        try
        {
            host = CaptureIpcProtocol.NormalizeSiteHost(site);
        }
        catch (CaptureProtocolException)
        {
            return new CaptureSiteRuleResult(false, block, "ERR_INVALID_PAYLOAD");
        }

        var blocked = CaptureSiteRulePolicy.Apply(_settings.CaptureRules, host, block);
        try
        {
            _settings.Save();
        }
        catch
        {
            return new CaptureSiteRuleResult(false, block, "ERR_SETTINGS_SAVE_FAILED");
        }
        return new CaptureSiteRuleResult(true, blocked);
    }

    internal void CaptureUrl(CaptureItem item)
    {
        _startupDownloadIntake = true;
        var began = false;
        try
        {
            if (_settings.ShowStartDialog)
            {
                var decision = _windows.DecideCapture(item.Url);
                if (decision == CaptureDecision.ActivateExisting)
                {
                    var existing = Application.Current?.Windows
                        .OfType<FileInfoDialog>()
                        .FirstOrDefault(w => w.IsVisible);
                    existing?.ForceForeground();
                    return;
                }

                if (decision == CaptureDecision.Queue || !_windows.TryBeginCapture(item.Url))
                {
                    _windows.EnqueueCapture(item);
                    var activeDialog = Application.Current?.Windows
                        .OfType<FileInfoDialog>()
                        .FirstOrDefault(w => w.IsVisible);
                    activeDialog?.SetCaptureQueueStatus(_windows.CurrentCapturePosition, _windows.TotalCaptures);
                    return;
                }

                began = true;
                OpenStandaloneCapture(item);
                return;
            }
            _ = AddCapturedUrlAsync(item);
        }
        catch (Exception ex)
        {
            if (began) _windows.FailCurrentCapture(item);
            StatusLine.Text = $"Could not open download dialog for {item.Url}: {ex.Message} The link is kept in the queue.";
        }
    }

    private void OpenStandaloneCapture(CaptureItem item)
    {
        FileInfoDialog? dialog;
        try
        {
            dialog = OpenFileInfoDialog(item.Url, null, null, capture: item, standalone: true);
        }
        catch (Exception ex)
        {
            _windows.FailCurrentCapture(item);
            StatusLine.Text = $"Could not open download dialog for {item.Url}: {ex.Message} The link is kept in the queue.";
            return;
        }

        if (dialog is null)
        {
            _windows.FailCurrentCapture(item);
            StatusLine.Text = $"Could not open download dialog for {item.Url}: The link is kept in the queue.";
            return;
        }

        dialog.SetCaptureQueueStatus(_windows.CurrentCapturePosition, _windows.TotalCaptures);

        dialog.Closed += (_, _) =>
        {
            if (dialog.IsCancelAllRequested)
            {
                _windows.CancelAllCaptures();
            }
            else
            {
                var accepted = dialog.TryGetResult(out _);
                if (_windows.TryCompleteCapture(accepted, out var nextItem))
                {
                    OpenStandaloneCapture(nextItem);
                }
            }
        };
    }

    private async System.Threading.Tasks.Task AddCapturedUrlAsync(CaptureItem item)
    {
        try
        {
            if (item.StagedFilePath is { Length: > 0 } staged && File.Exists(staged))
            {
                var targetName = !string.IsNullOrWhiteSpace(item.Name)
                    ? item.Name
                    : Path.GetFileName(staged);
                var category = _settings.DownloadOrganizationEnabled
                    ? Gannet.Core.Organization.DownloadOrganizer.Categorize(targetName, null)
                    : CategoryTaxonomy.DetectCategory(targetName).Name;
                var targetDir = _settings.DownloadOrganizationEnabled
                    ? Gannet.Core.Organization.DownloadOrganizer.ResolveCategoryDirectory(_settings.OrganizationRoot, category, _settings.OrganizationFolderNames, out _)
                    : CategoryTaxonomy.All.FirstOrDefault(c => string.Equals(c.Name, category, StringComparison.OrdinalIgnoreCase))?.ResolveDir(_settings.DefaultDirectory)
                        ?? _settings.DefaultDirectory;
                var targetPath = DownloadManager.MakeTargetPathNamed(targetName, targetDir);
                try
                {
                    targetPath = await PublishStagedFileAsync(staged, targetPath, item.Url);
                }
                catch (Exception ex)
                {
                    StatusLine.Text = $"Failed to save staged file: {ex.Message}";
                    return;
                }
                var completedRow = _manager.AddCompletedLocalFile(targetPath, item.Url, category, "General", "");
                StatusLine.Text = $"Download complete: {completedRow.FileNameText}";
                NotifyDownloadFinished(completedRow);
                return;
            }
            if (item.StreamBridgeUrl is { Length: > 0 } bridgeUrl)
            {
                var streamName = string.IsNullOrWhiteSpace(item.Name) ? null : CleanMediaName(item.Name);
                var streamRow = await AddDownloadAsync(new AddDownloadRequest(
                    bridgeUrl, null, null, FileNameOverride: streamName,
                    Referrer: item.Referrer.Length > 0 ? item.Referrer : null,
                    StreamType: "browser-stream",
                    UserAgent: item.UserAgent,
                    SourceUrl: item.Url,
                    TorrentExpectedBytes: item.FileSize > 0 ? item.FileSize : -1,
                    Deferred: _settings.AddToQueueOnly));
                if (streamRow is null) return;
                StatusLine.Text = _settings.AddToQueueOnly
                    ? $"Added to queue: {streamRow.FileNameText}"
                    : $"Downloading: {streamRow.FileNameText}";
                return;
            }
            // Same resolution engine as Add URL and the basket: a landing or
            // thank-you page the browser hands us must not be queued as the
            // "file". Resolution failure falls back to the legacy behavior —
            // the capture came from a real browser download and must never
            // be dropped because metadata could not be verified.
            var effectiveUrl = item.Url;
            string? resolvedName = null;
            var hasContext = item.BrowserCookies is { Count: > 0 }
                || item.Referrer.Length > 0
                || item.UserAgent.Length > 0;
            HttpClient? ownedClient = null;
            try
            {
                HttpClient client = _manager.Http;
                if (hasContext)
                {
                    ownedClient = DownloadManager.BuildClient(null, "", "",
                        item.Referrer.Length > 0 ? item.Referrer : null,
                        item.BrowserCookies,
                        item.UserAgent.Length > 0 ? item.UserAgent : null,
                        item.Url);
                    client = ownedClient;
                }
                if (Uri.TryCreate(item.Url, UriKind.Absolute, out var captureUri))
                {
                    if (MegaClient.TryParseMegaUrl(captureUri, out var megaLink)
                        && megaLink.IsFolder && !megaLink.HasSingleNode && !megaLink.AsZip)
                    {
                        var folder = await MegaClient.ResolveFolderAsync(client, megaLink);
                        if (folder.Files.Count > 0)
                        {
                            var baseRoot = string.IsNullOrWhiteSpace(_settings.DefaultDirectory)
                                ? Gannet.Core.Organization.DownloadOrganizer.DefaultRoot()
                                : _settings.DefaultDirectory;
                            var folderDirName = CleanMediaName(folder.FolderName) ?? megaLink.RootId;
                            var added = 0;
                            foreach (var mf in folder.Files)
                            {
                                var relParts = mf.RelativePath.Replace('\\', '/')
                                    .Split('/', StringSplitOptions.RemoveEmptyEntries)
                                    .Where(seg => seg is not ("." or ".."))
                                    .Select(seg => CleanMediaName(seg) ?? "_")
                                    .ToArray();
                                var fileName = relParts.Length > 0 ? relParts[^1] : mf.FileName;
                                var subSegs = relParts.Length > 1 ? relParts[..^1] : Array.Empty<string>();
                                var dirPath = subSegs.Length > 0
                                    ? Path.Combine(new[] { baseRoot, folderDirName }.Concat(subSegs).ToArray())
                                    : Path.Combine(baseRoot, folderDirName);
                                var fRow = await AddDownloadAsync(new AddDownloadRequest(
                                    mf.CanonicalUrl, dirPath, null, FileNameOverride: fileName,
                                    Referrer: item.Referrer.Length > 0 ? item.Referrer : null,
                                    StreamType: "mega",
                                    ContentType: MegaClient.GuessMimeType(mf.FileName),
                                    SourceUrl: megaLink.CanonicalUrl,
                                    TorrentExpectedBytes: mf.Size,
                                    Deferred: _settings.AddToQueueOnly));
                                if (fRow is not null) added++;
                            }
                            StatusLine.Text = $"Queued {added} MEGA folder download{(added == 1 ? "" : "s")}.";
                            return;
                        }
                    }

                    var resolution = await DownloadResolver.ResolveAsync(client, captureUri);
                    if (resolution.Kind is DownloadResolutionKind.Direct or DownloadResolutionKind.LandingResolved)
                    {
                        effectiveUrl = resolution.FinalUrl;
                        resolvedName = resolution.FileName;
                    }
                    else if (resolution.Kind == DownloadResolutionKind.Ambiguous
                        && MegaClient.TryParseMegaUrl(captureUri, out var megaZipLink)
                        && megaZipLink.IsFolder && megaZipLink.AsZip)
                    {
                        effectiveUrl = megaZipLink.CanonicalUrl;
                        resolvedName = resolution.FileName;
                    }
                }
            }
            catch { /* metadata is best-effort on the silent path; the legacy behavior stands */ }
            finally { ownedClient?.Dispose(); }

            var effectiveStream = item.Stream.Length > 0
                ? item.Stream
                : (Uri.TryCreate(effectiveUrl, UriKind.Absolute, out var effUri) && MegaClient.TryParseMegaUrl(effUri, out var effMega)
                    ? (effMega.AsZip ? "mega-zip" : (effMega.HasSingleNode ? "mega" : ""))
                    : "");
            var name = resolvedName ?? (string.IsNullOrWhiteSpace(item.Name) ? null : CleanMediaName(item.Name));
            var row = await AddDownloadAsync(new AddDownloadRequest(
                effectiveUrl, null, null, FileNameOverride: name,
                Referrer: item.Referrer.Length > 0 ? item.Referrer : null,
                StreamType: effectiveStream.Length > 0 ? effectiveStream : null,
                DashVideoId: item.DashVideoId.Length > 0 ? item.DashVideoId : null,
                DashAudioId: item.DashAudioId.Length > 0 ? item.DashAudioId : null,
                DashTextId: item.DashTextId.Length > 0 ? item.DashTextId : null,
                BrowserCookies: item.BrowserCookies, UserAgent: item.UserAgent,
                Deferred: _settings.AddToQueueOnly));
            if (row is null) return; // duplicate policy already reported the skip
            StatusLine.Text = _settings.AddToQueueOnly
                ? $"Added to queue: {row.FileNameText}"
                : $"Downloading: {row.FileNameText}";
        }
        catch (Exception ex)
        {
            StatusLine.Text = "Browser download could not be added: " + ex.Message;
        }
    }

    private static async System.Threading.Tasks.Task<string> PublishStagedFileAsync(
        string source, string destination, string sourceUrl)
    {
        var fullSource = Path.GetFullPath(source);
        var fullDestination = Path.GetFullPath(destination);
        var origin = Uri.TryCreate(sourceUrl, UriKind.Absolute, out var sourceUri) ? sourceUri : null;
        if (string.Equals(fullSource, fullDestination, StringComparison.OrdinalIgnoreCase))
        {
            var motw = await new MotwWriter().WriteInternetZoneAsync(fullDestination, origin);
            if (motw.Status == MotwWriteStatus.Failed)
                throw new IOException(motw.Detail ?? "Mark-of-the-Web could not be written.");
            return fullDestination;
        }

        var destinationDirectory = Path.GetDirectoryName(fullDestination)!;
        Directory.CreateDirectory(destinationDirectory);
        var staged = fullDestination + ".rdmpart";
        var ownsStaging = false;
        try
        {
            try { if (File.Exists(staged)) File.Delete(staged); } catch { }
            for (var attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    await using var input = new FileStream(fullSource, FileMode.Open, FileAccess.Read,
                        FileShare.Read, 1024 * 1024, FileOptions.SequentialScan | FileOptions.Asynchronous);
                    await using var output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write,
                        FileShare.None, 1024 * 1024, FileOptions.SequentialScan | FileOptions.Asynchronous);
                    ownsStaging = true;
                    await input.CopyToAsync(output);
                    await output.FlushAsync();
                    break;
                }
                catch (IOException) when (attempt < 4)
                {
                    await System.Threading.Tasks.Task.Delay(200);
                }
            }
            if (!ownsStaging) throw new IOException("The staged file could not be copied.");

            var length = new FileInfo(staged).Length;
            var finalization = await StagedFileFinalizer.FinalizeCompletedFileAsync(
                destinationDirectory, staged, fullDestination, length, sourceUrl: origin,
                collisionPolicy: DestinationCollisionPolicy.Overwrite);
            if (!finalization.Succeeded)
                throw new IOException(finalization.Reason ?? finalization.ErrorCode ?? "Staged file finalization failed.");
            try { File.Delete(fullSource); } catch { }
            return finalization.FinalFilePath!;
        }
        catch
        {
            if (ownsStaging)
            {
                try { File.Delete(staged); } catch { }
            }
            throw;
        }
    }

    // Media-panel batch (native host -> pipe -> here): each item becomes a row
    // directly - no File Info dialog - carrying the embedding page as Referer.
    // Only an explicit panel confirmation (autoStart) may start the transfers;
    // an unconfirmed batch is held paused so it can never start on its own.
    internal async void CaptureMedia(IReadOnlyList<CaptureItem> items, bool startNow = false)
    {
        _startupDownloadIntake = true;
        var added = 0;
        foreach (var item in items)
        {
            var isStream = item.Stream.Length > 0;
            var isSub = item.Kind == "sub" || item.Name.Contains("[Subtitle", StringComparison.OrdinalIgnoreCase) || item.Name.Contains("[SRT", StringComparison.OrdinalIgnoreCase);
            var isDoc = item.Kind == "doc" || item.Name.Contains("[Document]", StringComparison.OrdinalIgnoreCase);
            var isArchive = item.Kind == "archive" || item.Name.Contains("[Archive]", StringComparison.OrdinalIgnoreCase);
            var isProgram = item.Kind == "file" || item.Name.Contains("[Program]", StringComparison.OrdinalIgnoreCase);
            var isAudio = item.Kind is "music" or "audio" || item.Name.Contains("[Audio only]", StringComparison.OrdinalIgnoreCase);
            var isNoAudio = item.Name.Contains("no audio", StringComparison.OrdinalIgnoreCase)
                || (item.Stream == "hls" && string.IsNullOrEmpty(item.DashAudioId) && (item.Url.Contains("/avc1/") || item.Url.Contains("video-only")));

            var tag = isSub ? (item.Name.Contains("SRT", StringComparison.OrdinalIgnoreCase) ? "[SRT]" : "[Subtitle]")
                : isDoc ? "[Document]"
                : isArchive ? "[Archive]"
                : isProgram ? "[Program]"
                : isAudio ? "[Audio only]"
                : isNoAudio ? "[Video (no audio)]"
                : "[Video + Audio]";

            var descType = isSub ? "Subtitle"
                : isDoc ? "Document"
                : isArchive ? "Archive"
                : isProgram ? "Program"
                : isStream ? "Video stream"
                : isAudio ? "Music"
                : "Video";

            var itemFileName = CleanMediaName(item.Name);
            if (!string.IsNullOrEmpty(itemFileName) && !Path.HasExtension(itemFileName))
            {
                if (Uri.TryCreate(item.Url, UriKind.Absolute, out var parsedUri))
                {
                    var uExt = Path.GetExtension(parsedUri.AbsolutePath);
                    if (!string.IsNullOrEmpty(uExt))
                    {
                        itemFileName += uExt;
                    }
                }
                if (!Path.HasExtension(itemFileName) && isSub)
                {
                    itemFileName += ".srt";
                }
            }

            var description = $"{tag} {descType} from browser";
            var row = await AddDownloadAsync(new AddDownloadRequest(
                item.Url, null, null, description, FileNameOverride: itemFileName,
                Referrer: item.Referrer.Length > 0 ? item.Referrer : null,
                StreamType: isStream ? item.Stream : null,
                DashVideoId: item.DashVideoId.Length > 0 ? item.DashVideoId : null,
                DashAudioId: item.DashAudioId.Length > 0 ? item.DashAudioId : null,
                DashTextId: item.DashTextId.Length > 0 ? item.DashTextId : null,
                BrowserCookies: item.BrowserCookies, UserAgent: item.UserAgent,
                Held: !startNow));
            if (row is not null) added++;
        }
        if (added > 0)
        {
            StatusLine.Text = added == 1
                ? (startNow ? "Added a browser media download." : "Added a browser media download (paused).")
                : (startNow ? $"Added {added} browser media downloads." : $"Added {added} browser media downloads (paused).");
        }
    }

    private static string? CleanMediaName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var trimmed = name.Trim();
        foreach (var bad in Path.GetInvalidFileNameChars())
        {
            trimmed = trimmed.Replace(bad, '_');
        }
        trimmed = trimmed.Trim(' ', '.');
        if (trimmed.Length == 0) return null;
        return trimmed.Length <= 120 ? trimmed : trimmed[..120];
    }

    // Restore check for stream rows: they carry no crash journal, so OnLoaded
    // must keep them from the store alone. Reported after restore, before any
    // new run is started.
    internal void AutoSmokeHlsRestore(string report)
    {
        var rows = Downloads.Items.OfType<DownloadRow>().ToList();
        File.WriteAllLines(report, new[]
        {
            "ROWS=" + rows.Count,
            "STATES=" + string.Join("|", rows.Select(r => ((int)r.State).ToString())),
            "NAMES=" + string.Join("|", rows.Select(r => r.FileNameText)),
            "STREAMTYPES=" + string.Join("|", rows.Select(r => r.StreamType)),
            "CATEGORIES=" + string.Join("|", rows.Select(r => r.Category))
        });
    }

    // --- HLS stream smoke hook --------------------------------------------------
    // Routes a network-style stream item through the same intake the panel uses
    // (kind "stream" + streamType "hls"), then reports the finished target: the
    // DRM playlist (when supplied) must land in Error, never in a partial file.
    internal void AutoSmokeHls(string report, string url, string referrer, string? drmUrl, string? directory)
    {
        if (!string.IsNullOrEmpty(directory)) _settings.DefaultDirectory = directory;
        var items = new List<CaptureItem>
        {
            new(url, referrer, "hls-sample", "video", "hls")
        };
        if (!string.IsNullOrWhiteSpace(drmUrl))
        {
            items.Add(new CaptureItem(drmUrl, referrer, "hls-drm", "video", "hls"));
        }
        CaptureMedia(items, startNow: true);
        var rows = _manager.Rows.TakeLast(items.Count).ToList();
        SmokeWrite(report, new[] { $"ITEMS={items.Count}", $"ROWS={rows.Count}", $"DEFAULT_DIR={_settings.DefaultDirectory}" });

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        var ticks = 0;
        timer.Tick += (_, _) =>
        {
            ticks++;
            if (rows.Any(r => r.State is not (DownloadState.Completed or DownloadState.Error))
                && ticks < 240) return;
            timer.Stop();
            SmokeAppend(report, new[]
            {
                $"STATES={string.Join("|", rows.Select(r => (int)r.State))}",
                $"NAMES={string.Join("|", rows.Select(r => r.FileNameText))}",
                $"TARGETS={string.Join("|", rows.Select(r => r.TargetPath))}",
                $"FILE_BYTES={string.Join("|", rows.Select(r => { try { return File.Exists(r.TargetPath) ? new FileInfo(r.TargetPath).Length : 0; } catch { return -1; } }))}",
                $"ROW_BYTES={string.Join("|", rows.Select(r => r.TotalSize))}",
                $"CATEGORIES={string.Join("|", rows.Select(r => r.Category))}",
                $"REFERRERS={string.Join("|", rows.Select(r => r.Referrer))}",
                $"STREAMTYPES={string.Join("|", rows.Select(r => r.StreamType))}",
                $"STORE_STREAMTYPES={string.Join("|", DownloadStore.Load().Select(d => d.StreamType))}",
                $"STORE_COUNT={DownloadStore.Load().Count}",
                $"ERRORS={string.Join("|", rows.Select(r => r.ErrorMessage ?? ""))}"
            });
        };
        timer.Start();
    }

    // --- Stream pause/resume smoke hook ----------------------------------------
    // Drives the real DownloadManager through the resumable-stream lifecycle.
    // mode=pause  : start a stream row, wait for a completed part, pause, report
    //               the work directory (a later app restart resumes from it).
    // mode=resume : resume the restored HLS row after a restart.
    // mode=cancel : start, wait for a part, cancel; the work directory must go.
    // mode=remove : start, wait for a part, remove the row; the work directory
    //               must go once the active run settles.
    internal void AutoSmokeStreamResume(string report, string url, string? directory, string mode)
    {
        mode = string.IsNullOrWhiteSpace(mode) ? "pause" : mode.Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(directory)) _settings.DefaultDirectory = directory;

        DownloadRow row;
        if (mode == "resume")
        {
            var restored = _manager.Rows.FirstOrDefault(r => r.StreamType == "hls" && r.State == DownloadState.Paused)
                           ?? _manager.Rows.FirstOrDefault(r => r.StreamType == "hls");
            if (restored is null)
            {
                SmokeWrite(report, new[] { "MODE=resume", "ROW_PRESENT=0", "ERROR=no restored HLS row" });
                return;
            }
            row = restored;
        }
        else
        {
            var before = _manager.Rows.Count;
            CaptureMedia(new List<CaptureItem> { new(url, "", "stream-resume", "video", "hls") }, startNow: true);
            var added = _manager.Rows.Skip(before).FirstOrDefault();
            if (added is null)
            {
                SmokeWrite(report, new[] { $"MODE={mode}", "ROW_PRESENT=0", "ERROR=no new row was added" });
                return;
            }
            row = added;
        }

        var work = _manager.StreamWorkDirectoryFor(row);
        var partsAtStart = CountStreamParts(work);
        var bytesAtStart = CountStreamPartBytes(work);
        var canResume = row.CanResume;
        var triggered = false;
        if (mode == "resume")
        {
            triggered = true;
            _manager.Resume(row);
        }

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        var ticks = 0;
        timer.Tick += (_, _) =>
        {
            ticks++;
            if (!triggered)
            {
                var hasPart = CountStreamParts(work) > 0;
                var terminal = row.State is DownloadState.Completed or DownloadState.Error;
                if (!hasPart && !terminal && ticks < 300) return;
                triggered = true;
                switch (mode)
                {
                    case "pause": _manager.Pause(row); break;
                    case "cancel": _manager.Cancel(row); break;
                    case "remove": RemoveRow(row, Gannet.Core.Engine.RowDeleteCleanupMode.NeitherKeepAllFiles); break;
                }
            }

            var workExists = Directory.Exists(work);
            var settled = mode switch
            {
                "pause" => row.State == DownloadState.Paused,
                "cancel" => (row.State is DownloadState.Cancelled or DownloadState.Error) && !workExists,
                "remove" => !workExists && !_manager.Rows.Contains(row),
                _ => row.State is DownloadState.Completed or DownloadState.Error
            };
            if (!settled && ticks < 300) return;

            timer.Stop();
            var targetExists = File.Exists(row.TargetPath);
            SmokeWrite(report, new[]
            {
                $"MODE={mode}",
                $"STATE={(int)row.State}",
                $"STATE_LABEL={row.State}",
                $"CAN_RESUME={(canResume ? 1 : 0)}",
                $"PARTS_AT_START={partsAtStart}",
                $"BYTES_AT_START={bytesAtStart}",
                $"PARTS={CountStreamParts(work)}",
                $"PART_BYTES={CountStreamPartBytes(work)}",
                $"WORK={work}",
                $"WORK_EXISTS={(Directory.Exists(work) ? 1 : 0)}",
                $"TARGET={row.TargetPath}",
                $"TARGET_EXISTS={(targetExists ? 1 : 0)}",
                $"TARGET_BYTES={(targetExists ? new FileInfo(row.TargetPath).Length : 0)}",
                $"ROW_PRESENT={(_manager.Rows.Contains(row) ? 1 : 0)}",
                $"ROWS={_manager.Rows.Count}",
                $"ERROR={row.ErrorMessage ?? ""}"
            });
        };
        timer.Start();
    }

    private static int CountStreamParts(string directory)
    {
        try
        {
            if (!Directory.Exists(directory)) return 0;
            return Directory.EnumerateFiles(directory, "*.init", SearchOption.AllDirectories).Count()
                   + Directory.EnumerateFiles(directory, "*.seg", SearchOption.AllDirectories).Count();
        }
        catch
        {
            return 0;
        }
    }

    private static long CountStreamPartBytes(string directory)
    {
        try
        {
            if (!Directory.Exists(directory)) return 0;
            return Directory.EnumerateFiles(directory, "*.init", SearchOption.AllDirectories)
                .Concat(Directory.EnumerateFiles(directory, "*.seg", SearchOption.AllDirectories))
                .Sum(file => new FileInfo(file).Length);
        }
        catch
        {
            return 0;
        }
    }

    // Restore check for DASH rows: like HLS they carry no crash journal, so
    // OnLoaded must keep them from the store alone, retaining the chosen
    // representation ids as well as the stream type.
    internal void AutoSmokeDashRestore(string report)
    {
        var rows = Downloads.Items.OfType<DownloadRow>().ToList();
        SmokeWrite(report, new[]
        {
            "ROWS=" + rows.Count,
            "STATES=" + string.Join("|", rows.Select(r => ((int)r.State).ToString())),
            "NAMES=" + string.Join("|", rows.Select(r => r.FileNameText)),
            "STREAMTYPES=" + string.Join("|", rows.Select(r => r.StreamType)),
            "CATEGORIES=" + string.Join("|", rows.Select(r => r.Category)),
            "DASH_VIDEO_IDS=" + string.Join("|", rows.Select(r => r.DashVideoId)),
            "DASH_AUDIO_IDS=" + string.Join("|", rows.Select(r => r.DashAudioId))
        });
    }

    // --- DASH stream smoke hook -------------------------------------------------
    // Routes a quality row through the same intake the panel uses (kind "stream",
    // streamType "dash", video/audio representation ids) and reports the muxed
    // target. The name intentionally omits an extension so the shared
    // EnsureTargetExtension path is proven to append ".mp4". An optional
    // protected manifest (when supplied) must land in Error, never in a partial
    // file.
    internal void AutoSmokeDash(string report, string url, string referrer, string videoId,
        string? audioId, string? drmUrl, string? directory, string? textId = null)
    {
        if (!string.IsNullOrEmpty(directory)) _settings.DefaultDirectory = directory;
        var items = new List<CaptureItem>
        {
            new(url, referrer, "dash-sample", "video", "dash", videoId, audioId ?? "")
        };
        if (!string.IsNullOrWhiteSpace(textId))
        {
            items.Add(new CaptureItem(url, referrer, "dash-subs", "sub", "dash", "", "", textId.Trim()));
        }
        if (!string.IsNullOrWhiteSpace(drmUrl))
        {
            items.Add(new CaptureItem(drmUrl, referrer, "dash-drm", "video", "dash", videoId, audioId ?? ""));
        }
        CaptureMedia(items, startNow: true);
        var rows = _manager.Rows.TakeLast(items.Count).ToList();
        SmokeWrite(report, new[] { $"ITEMS={items.Count}", $"ROWS={rows.Count}", $"DEFAULT_DIR={_settings.DefaultDirectory}" });

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        var ticks = 0;
        timer.Tick += (_, _) =>
        {
            ticks++;
            if (rows.Any(r => r.State is not (DownloadState.Completed or DownloadState.Error))
                && ticks < 240) return;
            timer.Stop();
            var stored = DownloadStore.Load();
            SmokeAppend(report, new[]
            {
                $"STATES={string.Join("|", rows.Select(r => (int)r.State))}",
                $"NAMES={string.Join("|", rows.Select(r => r.FileNameText))}",
                $"TARGETS={string.Join("|", rows.Select(r => r.TargetPath))}",
                $"FILE_BYTES={string.Join("|", rows.Select(r => { try { return File.Exists(r.TargetPath) ? new FileInfo(r.TargetPath).Length : 0; } catch { return -1; } }))}",
                $"ROW_BYTES={string.Join("|", rows.Select(r => r.TotalSize))}",
                $"CATEGORIES={string.Join("|", rows.Select(r => r.Category))}",
                $"REFERRERS={string.Join("|", rows.Select(r => r.Referrer))}",
                $"STREAMTYPES={string.Join("|", rows.Select(r => r.StreamType))}",
                $"DASH_VIDEO_IDS={string.Join("|", rows.Select(r => r.DashVideoId))}",
                $"DASH_AUDIO_IDS={string.Join("|", rows.Select(r => r.DashAudioId))}",
                $"DASH_TEXT_IDS={string.Join("|", rows.Select(r => r.DashTextId))}",
                $"STORE_DASH_VIDEO_IDS={string.Join("|", stored.Select(d => d.DashVideoId))}",
                $"STORE_DASH_AUDIO_IDS={string.Join("|", stored.Select(d => d.DashAudioId))}",
                $"STORE_DASH_TEXT_IDS={string.Join("|", stored.Select(d => d.DashTextId))}",
                $"STORE_COUNT={stored.Count}",
                $"ERRORS={string.Join("|", rows.Select(r => r.ErrorMessage ?? ""))}"
            });
        };
        timer.Start();
    }

    // --- Browser video/music panel smoke hook ----------------------------------
    // Feeds the media-batch intake exactly like the native host does: a video
    // item and a music item with the embedding page as Referer (the harness
    // rejects requests without it), plus an optional wrong-referrer item that
    // must fail so the header path is proven, then reports every row.
    internal void AutoSmokeMedia(string report, string videoUrl, string audioUrl,
        string referrer, string? badUrl)
    {
        var items = new List<CaptureItem>
        {
            new(videoUrl, referrer, "clip.mp4", "video"),
            new(audioUrl, referrer, "track.mp3", "music")
        };
        if (!string.IsNullOrWhiteSpace(badUrl))
        {
            items.Add(new CaptureItem(badUrl, "http://127.0.0.1:1/evil.html", "blocked.mp4", "video"));
        }
        CaptureMedia(items, startNow: true);
        var rows = _manager.Rows.TakeLast(items.Count).ToList();
        SmokeWrite(report, new[] { $"ITEMS={items.Count}", $"ROWS={rows.Count}" });

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        var ticks = 0;
        timer.Tick += (_, _) =>
        {
            ticks++;
            if (rows.Any(r => r.State is not (DownloadState.Completed or DownloadState.Error))
                && ticks < 60) return;
            timer.Stop();
            SmokeAppend(report, new[]
            {
                $"STATES={string.Join("|", rows.Select(r => (int)r.State))}",
                $"NAMES={string.Join("|", rows.Select(r => r.FileNameText))}",
                $"SIZES={string.Join("|", rows.Select(r => r.TotalSize))}",
                $"REFERRERS={string.Join("|", rows.Select(r => r.Referrer))}",
                $"CATEGORIES={string.Join("|", rows.Select(r => r.Category))}",
                $"ERRORS={string.Join("|", rows.Select(r => r.ErrorMessage ?? ""))}",
                $"STORE_REFERRERS={string.Join("|", DownloadStore.Load().Select(d => d.Referrer))}",
                $"STORE_COUNT={DownloadStore.Load().Count}"
            });
        };
        timer.Start();
    }

    // Batch intake: every entry (wizard commit, clipboard import, text-file
    // import) funnels through AddFromUrlAsync so category routing, target-path
    // planning and the concurrency gate behave exactly like a manual add.
    private void OpenBatchWizard()
    {
        var dialog = new BatchWizardDialog { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            RunBatchUrls(dialog.BatchUrls);
        }
    }

    private void OnAddBatch(object sender, RoutedEventArgs e) => OpenBatchWizard();

    // TASK 0.60 (Feature F19 / C4): adopt an already-downloaded payload.
    // Picks a local .torrent, then the folder that already holds the complete
    // payload; validation must pass before the job is created (hash-verify
    // in place, never re-download, never a second copy).
    private void OnSeedExistingTorrent(object sender, RoutedEventArgs e) => RunSeedExistingTorrentFlow();

    private void RunSeedExistingTorrentFlow()
    {
        var picker = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Pick the .torrent descriptor to adopt",
            Filter = "Torrent files (*.torrent)|*.torrent",
            CheckFileExists = true,
        };
        if (picker.ShowDialog(this) != true)
        {
            return;
        }

        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(picker.FileName);
        }
        catch (Exception ex)
        {
            StatusLine.Text = $"Could not read the torrent file: {ex.Message}";
            return;
        }

        var preview = Gannet.Core.Engine.TorrentPreview.Parse(bytes);
        if (!preview.Available)
        {
            MessageBox.Show(this, preview.Error ?? Strings.Get("torrent-file-not-valid"),
                Strings.Get("gannet"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // Pick the folder holding the complete payload (or its root).
        var folder = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Pick the folder that already contains the payload (or its root folder)",
        };
        if (folder.ShowDialog(this) != true)
        {
            return;
        }

        var validation = Gannet.Core.Engine.TorrentSeedExistingService.ValidateExistingPayload(preview, folder.FolderName);
        if (!validation.IsValid)
        {
            MessageBox.Show(this, validation.ErrorMessage ?? Strings.Get("no-matching-payload-files"),
                Strings.Get("gannet"), MessageBoxButton.OK, MessageBoxImage.Warning);
            StatusLine.Text = validation.ErrorMessage ?? "Seed existing files: no matching payload found.";
            return;
        }

        var infoHash = preview.InfoHashHex.Trim().ToLowerInvariant();
        var allFiles = preview.Files.ToList();
        var indices = allFiles.Select(f => f.Index).ToArray();
        var totalBytes = 0L;
        foreach (var f in allFiles)
        {
            totalBytes += Math.Max(0, f.Length);
        }

        var multiFile = preview.MultiFile && preview.Files.Count > 1;
        var rootFolder = multiFile
            ? Gannet.Core.Organization.DownloadOrganizer.SanitizeFileName(preview.Name, "torrent")
            : null;
        var fileName = multiFile
            ? rootFolder!
            : (string.IsNullOrWhiteSpace(preview.Name) ? Path.GetFileNameWithoutExtension(picker.FileName) : preview.Name);

        // In-place adoption: no collision rename; the job opens the existing
        // payload and hash-verifies it (check-integrity=true). The DPAPI
        // journal sibling lets the engine re-attach offline, exactly like the
        // watch-folder and magnet flows.
        var row = _manager.AddPendingRow(
            urlText: "magnet:?xt=urn:btih:" + infoHash,
            directory: Path.GetDirectoryName(validation.TargetPath),
            connections: null,
            description: "Seed existing files: " + picker.FileName,
            streamType: "torrent",
            fileNameOverride: fileName,
            forceUniqueName: false,
            allowExistingTarget: true,
            fileSelection: indices,
            expectedFileSize: totalBytes,
            selectedFiles: allFiles,
            privateTorrent: preview.Private,
            removeUnselectedFiles: false,
            allFiles: allFiles,
            torrentRootFolder: rootFolder,
            seedExistingFiles: true,
            seedExistingTargetPath: validation.TargetPath);

        try { Gannet.Core.Engine.TorrentDescriptorStore.Write(row.JournalPath, bytes); }
        catch { /* the engine job re-writes the sibling on submission */ }

        try
        {
            var cacheDir = Gannet.Core.Engine.TorrentStoragePathResolver.ResolveMetadataCacheDirectory(_settings.Torrents, Gannet.Core.Engine.ProfileRoot.Root);
            Directory.CreateDirectory(cacheDir);
            Gannet.Core.Engine.TorrentDescriptorStore.WriteAbsolute(Path.Combine(cacheDir, infoHash + ".torrent"), bytes);
        }
        catch { /* the journal sibling is authoritative */ }

        row.NeedsFreshProbe = true;
        _manager.Enqueue(row);
        StatusLine.Text = $"Seeding existing payload: {preview.Name} (check-integrity=true; bt-seed-unverified never used)";
    }

    // TASK 0.77 (R7): intelligent download queue (F13).
    private void OnOpenQueue(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_queue is null) { ReportPanelError("Queue unavailable."); return; }
            ShowPanelOnce("queue", () => new Gannet.Shell.Views.QueueView(_queue, _liveSettings?.CapsResolver));
        }
        catch (Exception ex)
        {
            ReportPanelError("Queue view unavailable: " + ex.Message);
        }
    }

    // TASK 0.82 (F19 / PANEL-SCHED): Smart Scheduler panel.
    private void OnOpenScheduler(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_liveSettings is null) { ReportPanelError("Smart Scheduler unavailable."); return; }
            ShowPanelOnce("scheduler", () => new Gannet.Shell.Views.SchedulePanel(
                _liveSettings.Scheduler, () => OnOpenCaps(this, new RoutedEventArgs()),
                _liveSettings.SchedulerStore, _liveSettings.SchedulerTimeZone));
        }
        catch (Exception ex) { ReportPanelError("Smart Scheduler unavailable: " + ex.Message); }
    }

    // TASK 0.83 (F18 / PANEL-RULES): Rules engine panel.
    private void OnOpenRules(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_liveSettings is null) { ReportPanelError("Rules unavailable."); return; }
            ShowPanelOnce("rules", () => new Gannet.Shell.Views.RulesPanel(
                _liveSettings.Rules, () => OnOpenCaps(this, new RoutedEventArgs())));
        }
        catch (Exception ex) { ReportPanelError("Rules unavailable: " + ex.Message); }
    }

    // TASK 0.84 (F25 / PANEL-WATCHDOG): Resource Protection panel.
    private void OnOpenWatchdog(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_liveSettings?.Watchdog is null) { ReportPanelError("Resource Protection unavailable."); return; }
            var vm = _liveSettings.Watchdog.BuildPanelViewModel();
            ShowPanelOnce("watchdog", () => new Gannet.Shell.Views.WatchdogPanel(
                vm, () => OnOpenCaps(this, new RoutedEventArgs()), _liveSettings.Watchdog));
        }
        catch (Exception ex) { ReportPanelError("Resource Protection unavailable: " + ex.Message); }
    }

    // TASK 0.85 (F4 / PANEL-PEERS): Swarm Balance Controller panel.
    private void OnOpenBalance(object sender, RoutedEventArgs e)
    {
        try
        {
            var vm = _liveSettings?.Balance is not null
                ? _liveSettings.Balance.BuildPanelViewModel()
                : new Gannet.Shell.ViewModels.BalancePanelViewModel();
            ShowPanelOnce("swarm-balance", () => new Gannet.Shell.Views.BalancePanel(
                vm, () => OnOpenCaps(this, new RoutedEventArgs()), _liveSettings?.Balance));
        }
        catch (Exception ex) { ReportPanelError("Swarm Balance unavailable: " + ex.Message); }
    }

    // Badge click-through: the badge is row-scoped, so select that row first
    // and open the same Health/Piece panel the Advanced Panels menu uses.
    private void OnHealthBadgeClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: DownloadRow row })
        {
            Downloads.SelectedItems.Clear();
            Downloads.SelectedItem = row;
            Downloads.ScrollIntoView(row);
            OnOpenHealth(this, new RoutedEventArgs());
            e.Handled = true;
        }
    }

    private void OnPieceBadgeClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: DownloadRow row })
        {
            Downloads.SelectedItems.Clear();
            Downloads.SelectedItem = row;
            Downloads.ScrollIntoView(row);
            OnOpenPiece(this, new RoutedEventArgs());
            e.Handled = true;
        }
    }

    // TASK 0.86 (F12 / PANEL-HEALTH): read-only Health Score panel.
    private void OnOpenHealth(object sender, RoutedEventArgs e)
    {
        try
        {
            var vm = new Gannet.Shell.ViewModels.HealthPanelViewModel();
            if (_liveSettings?.Health is not null)
            {
                var gid = SelectedRows().FirstOrDefault()?.Aria2Gid;
                if (!string.IsNullOrEmpty(gid) && _liveSettings.Health.Service.LatestByTorrent.TryGetValue(gid, out var result))
                    vm.Update(result);
            }
            ShowPanelOnce("health", () => new Gannet.Shell.Views.HealthPanel(
                vm, _liveSettings?.Health,
                () => SelectedRows().FirstOrDefault()?.Aria2Gid));
        }
        catch (Exception ex) { ReportPanelError("Health Score unavailable: " + ex.Message); }
    }

    // TASK 0.87 (F6 / PANEL-PIECE): Gate-routed piece-priority panel.
    private void OnOpenPiece(object sender, RoutedEventArgs e)
    {
        try
        {
            var gid = SelectedRows().FirstOrDefault()?.Aria2Gid;
            var vm = new Gannet.Shell.ViewModels.PiecePanelViewModel();
            if (_liveSettings?.Piece is not null && !string.IsNullOrEmpty(gid))
            {
                vm.Mode = _liveSettings.Piece.Service.LatestModes.TryGetValue(gid, out var m)
                    ? m : _liveSettings.Piece.Config.DefaultMode;
                vm.PreviewEngaged = _liveSettings.Piece.Service.IsEngaged(gid);
            }
            ShowPanelOnce("piece-priority:" + (gid ?? "none"),
                () => new Gannet.Shell.Views.PiecePanel(vm, _liveSettings?.Piece, gid));
        }
        catch (Exception ex) { ReportPanelError("Piece Priority unavailable: " + ex.Message); }
    }

    // TASK 0.88 (F2 / PANEL-SWARM): Gate-routed swarm recovery panel.
    private void OnOpenSwarm(object sender, RoutedEventArgs e)
    {
        try
        {
            var gid = SelectedRows().FirstOrDefault()?.Aria2Gid;
            var vm = new Gannet.Shell.ViewModels.SwarmPanelViewModel();
            if (_liveSettings?.Swarm is not null)
            {
                if (!string.IsNullOrEmpty(gid)
                    && _liveSettings.Swarm.Service.LatestByTorrent.TryGetValue(gid, out var ev))
                    vm.StallIndicator = ev.CanDetermine
                        ? (ev.IsStalled ? "stalled (heuristic)" : "not stalled") : "cannot determine";
                var last = _liveSettings.Swarm.Service.LastResult;
                if (last is not null)
                    vm.RecoveryStatus = $"{last.Action} — {last.GateReason} ({(last.Applied ? "applied" : "blocked")})";
            }
            ShowPanelOnce("swarm-recovery:" + (gid ?? "none"),
                () => new Gannet.Shell.Views.SwarmPanel(vm, _liveSettings?.Swarm, gid));
        }
        catch (Exception ex) { ReportPanelError("Swarm Recovery unavailable: " + ex.Message); }
    }

    // TASK 0.89 (F23 / PANEL-VPN): event-driven VPN guard panel.
    private void OnOpenVpn(object sender, RoutedEventArgs e)
    {
        try
        {
            var vm = new Gannet.Shell.ViewModels.VpnPanelViewModel();
            if (_liveSettings?.Vpn is not null)
            {
                var last = _liveSettings.Vpn.Service.LastEvaluation;
                vm.BoundStatus = last is null ? "cannot determine"
                    : last.State.ToString();
            }
            ShowPanelOnce("vpn-guard", () => new Gannet.Shell.Views.VpnPanel(
                vm,
                _liveSettings?.Vpn,
                adapter =>
                {
                    _settings.Torrents.BindInterface = adapter.Name;
                    _settings.Save();
                    SharedAria2Engine.RecordStartupSettings(_settings.Torrents);
                }));
        }
        catch (Exception ex) { ReportPanelError("VPN Guard unavailable: " + ex.Message); }
    }

    // TASK 0.90 (F24 / PANEL-SCANNER): post-completion scanner panel.
    private void OnOpenScanner(object sender, RoutedEventArgs e)
    {
        try
        {
            var torrentId = SelectedRows().FirstOrDefault()?.FileNameText;
            var vm = new Gannet.Shell.ViewModels.ScannerPanelViewModel();
            if (_liveSettings?.Scanner is not null)
            {
                var obs = _liveSettings.Scanner.Service.LastObservation;
                vm.ScanStatus = obs is null ? "no scan"
                    : obs.Result == Gannet.Core.Scanner.ScanResult.Error ? "Error — scan could not run"
                    : obs.Result.ToString();
                if (obs is not null && obs.Result == Gannet.Core.Scanner.ScanResult.ThreatDetected)
                    vm.QuarantineStatus = "threat detected — approval required";
            }
            // Per-torrent panel: two different torrents are two different
            // windows, not a stale copy of the first one.
            ShowPanelOnce("scanner:" + (torrentId ?? "none"),
                () => new Gannet.Shell.Views.ScannerPanel(vm, _liveSettings?.Scanner, torrentId));
        }
        catch (Exception ex) { ReportPanelError("Antivirus Scanner unavailable: " + ex.Message); }
    }

    // TASK 0.91 (F13 / PANEL-VARIANT-PICKER): pre-download variant picker.
    private async void OnOpenPicker(object sender, RoutedEventArgs e)
    {
        try
        {
            var row = SelectedRows().FirstOrDefault();
            var id = row?.Url ?? row?.Aria2Gid ?? "manual";
            // A row's own manifest is re-read once (read-only) so the panel
            // shows the tracks that stream declares. The panel's selection is
            // recorded against a non-row id: the switch itself is applied below
            // through the row path, never by the picker's default selector.
            var inspectId = "inspect:" + id;
            Gannet.Core.VariantPicker.VariantEnumeration enumeration;
            var picker = _liveSettings?.Picker;
            if (row is not null && picker is not null
                && (row.Url.Contains(".mpd", StringComparison.OrdinalIgnoreCase)
                    || row.Url.Contains(".m3u8", StringComparison.OrdinalIgnoreCase)))
            {
                enumeration = await picker.EnumerateAsync(row.Url);
            }
            else
            {
                enumeration = new Gannet.Core.VariantPicker.VariantEnumeration(
                    Gannet.Core.VariantPicker.StreamKind.Dash,
                    System.Array.Empty<Gannet.Core.VariantPicker.VariantTrack>(),
                    System.Array.Empty<Gannet.Core.VariantPicker.VariantTrack>(),
                    false, "no-stream-selected");
            }
            var panel = new Gannet.Shell.Views.VariantPickerPanel(inspectId, enumeration, picker) { Owner = this };
            var applied = panel.ShowDialog() == true;
            if (!applied || row is null || picker is null) return;
            var selection = picker.Service.SelectionFor(inspectId);
            if (selection is null) return;
            if (row.StreamType is "dash" or "hls")
                StatusLine.Text = await _manager.SwitchStreamVariantAsync(row, selection);
            else
                StatusLine.Text = "Variant selection does not apply to this row type.";
        }
        catch (Exception ex) { ReportPanelError("Variant Picker unavailable: " + ex.Message); }
    }

    // TASK 0.92 (F14 / PANEL-AUDIO-EXTRACT): pre-download direct-audio quick
    // action. Opening the panel never starts a download — only the panel's
    // user-invoked quick-action button publishes the request edge.
    private void OnOpenAudioExtract(object sender, RoutedEventArgs e)
    {
        try
        {
            ShowPanelOnce("audio-extraction", () => new Gannet.Shell.Views.AudioExtractPanel(_liveSettings?.AudioExtract));
        }
        catch (Exception ex) { ReportPanelError("Audio Extraction unavailable: " + ex.Message); }
    }

    // TASK 0.93 (F15 / PANEL-DVR): one-shot HLS playlist snapshot panel.
    // Opening the panel never captures anything — only the panel's user-invoked
    // Record button publishes the request edge, and Stop ends that one capture.
    private void OnOpenDvr(object sender, RoutedEventArgs e)
    {
        try
        {
            ShowPanelOnce("dvr", () => new Gannet.Shell.Views.DvrPanel(_liveSettings?.Dvr));
        }
        catch (Exception ex) { ReportPanelError("DVR Snapshot Recorder unavailable: " + ex.Message); }
    }

    // TASK 0.93 (F15): consume the shipped one-shot capture request. Build the
    // EXISTING HLS stream state and drive the shipped AddDownloadAsync — no new
    // download method, no refresh loop, no new muxer/probe, no DRM logic.
    private async void OnDvrCaptureRequested(Gannet.Core.DvrRecorder.DvrCaptureRequest request)
    {
        if (request is null) return;
        try
        {
            // TASK 0.93 (F15): a live HLS capture is a ROLLING recording — new
            // segments are appended until Stop & Save. It writes one local file
            // and does not create a download row (nothing is fetched twice).
            if (request.Rolling && _liveSettings?.Dvr is { } dvr)
            {
                var dir = string.IsNullOrWhiteSpace(_settings.DefaultDirectory)
                    ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")
                    : _settings.DefaultDirectory;
                Directory.CreateDirectory(dir);
                // DASH is written as a fragmented MP4 (video + default audio
                // muxed at Stop & Save); HLS keeps its .ts segment container.
                var extension = Gannet.Core.DvrRecorder.DvrLiveProbe.IsDashUrl(request.Url) ? ".mp4" : ".ts";
                var target = Path.Combine(dir, "dvr-" + request.DownloadId + extension);
                if (dvr.StartRollingSession(request, target))
                {
                    StatusLine.Text = "DVR: recording live "
                        + (Gannet.Core.DvrRecorder.DvrLiveProbe.IsDashUrl(request.Url) ? "DASH" : "HLS")
                        + " stream — use Stop & Save in the DVR panel.";
                    return;
                }
            }
            // TASK 0.92 defect lesson: AddFromUrlAsync only accepts stream types
            // "hls"/"dash"/"youtube"/"ytdl"/"torrent" (others normalize to ""),
            // and RunRowAsync routes only hls/dash/torrent (:1357). Use "hls"
            // EXACTLY so the finite HLS segment path is taken. The .ts target
            // flows through the existing remux-to-mp4 path on completion.
            var fileName = "dvr-" + request.DownloadId + ".ts";
            await AddDownloadAsync(new AddDownloadRequest(
                request.Url,
                Description: "DVR",
                CategoryOverride: "DVR",
                FileNameOverride: fileName,
                StreamType: "hls",
                DashVideoId: request.VariantId));
        }
        catch (Exception ex)
        {
            try { DownloadStore.Audit("dvr: add failed (" + ex.Message + ")"); } catch { }
            StatusLine.Text = "DVR snapshot could not start: " + ex.Message;
        }
    }

    // TASK 0.91 (F13): selected HLS subtitle playlist -> EXISTING text-track
    // row (StreamType "hls", .vtt target, "[Subtitle" description so the
    // shipped text path picks it up). No new downloader, no muxer.
    private async void OnPickerSubtitleSidecar(string downloadId, string subtitleUri)
    {
        try
        {
            if (!Uri.TryCreate(subtitleUri, UriKind.Absolute, out var uri)
                || uri.Scheme is not ("http" or "https")) return;
            var name = Path.GetFileNameWithoutExtension(uri.LocalPath);
            if (string.IsNullOrWhiteSpace(name)) name = "subtitle-" + Guid.NewGuid().ToString("N")[..8];
            await AddDownloadAsync(new AddDownloadRequest(
                subtitleUri,
                Description: "[Subtitle] HLS sidecar for " + downloadId,
                FileNameOverride: name + ".vtt",
                StreamType: "hls"));
            StatusLine.Text = $"Subtitle track added: {name}.vtt";
        }
        catch (Exception ex)
        {
            StatusLine.Text = "Subtitle track could not be added: " + ex.Message;
        }
    }

    // TASK 0.92 (F14): consume the shipped quick-action request. Build the
    // EXISTING audio-only state (.m4a/.mp3 target extension, Category "Music",
    // StreamType "music", DashVideoId "audio") and drive the shipped
    // AddDownloadAsync — no new download method, no DRM logic, no engine flag.
    private async void OnAudioExtractRequested(Gannet.Core.AudioExtract.AudioExtractRequest request)
    {
        if (request is null) return;
        try
        {
            var extension = Gannet.Core.AudioExtract.AudioFacts.ExtensionFor(request.Format);
            var fileName = "audio-extract-" + request.DownloadId + extension;
            // TASK 0.92 (F14): the shipped routing in RunRowAsync dispatches
            // stream rows only when StreamType is "hls"/"dash"/"torrent"
            // (DownloadManager.cs:1357). "music" is normalized to "" at
            // AddFromUrlAsync (:474-475), which sent the row down the generic
            // HTTP path (no audio-only branch). Derive the real stream kind
            // from the URL exactly as the File Info flow does — this keeps the
            // existing audio-only path and adds no new download method.
            var streamKind =
                request.Url.Contains(".m3u8", StringComparison.OrdinalIgnoreCase) ? "hls"
                : request.Url.Contains(".mpd", StringComparison.OrdinalIgnoreCase) ? "dash"
                : "music"; // direct audio file: generic HTTP path is correct
            await AddDownloadAsync(new AddDownloadRequest(
                request.Url,
                Description: "Music",
                CategoryOverride: "Music",
                FileNameOverride: fileName,
                StreamType: streamKind,
                DashVideoId: "audio"));
        }
        catch (Exception ex)
        {
            try { DownloadStore.Audit("audio-extract: add failed (" + ex.Message + ")"); } catch { }
            StatusLine.Text = "Audio extraction could not start: " + ex.Message;
        }
    }

    // TASK 0.94 (F22 / PANEL-GRABBER): opening the panel NEVER crawls. Only its
    // explicit Crawl button publishes the request edge the handler below drives.
    private void OnOpenGrabberUi(object sender, RoutedEventArgs e)
    {
        try
        {
            var w = new Gannet.Shell.Views.GrabberUiPanel(_liveSettings?.GrabberUi) { Owner = this };
            w.Show();
        }
        catch (Exception ex) { ReportPanelError("Site Grabber (F22) unavailable: " + ex.Message); }
    }

    // TASK 0.94 (F22): consume one bounded, USER-INITIATED crawl request. The
    // real engine is the SHIPPED GrabberCrawler; this handler only builds the
    // shipped GrabberProject, persists through the shipped GrabberProjectStore
    // and hands checked candidates to the NORMAL add path via AddDownloadAsync.
    // No new crawler engine, no new download method, no polling loop.
    private async void OnGrabberCrawlRequested(Gannet.Core.GrabberUi.GrabberCrawlRequest request)
    {
        if (request is null) return;
        try
        {
            await RunGrabberUiCrawlAsync(request);
        }
        catch (Exception ex)
        {
            try { DownloadStore.Audit("grabber-ui: crawl failed (" + ex.Message + ")"); } catch { }
            StatusLine.Text = "Site Grabber crawl could not complete: " + ex.Message;
        }
    }

    /// <summary>
    /// The one shipped crawl path shared by the UI edge and the TEST-MODE-ONLY
    /// smoke hook: build project -> Crawler.CrawlAsync -> GrabberProjectStore
    /// -> existing AddDownloadAsync (normal file URL, NOT a stream row) ->
    /// change-only StopCrawl. Returns the resulting UI-service crawl result.
    /// </summary>
    internal async Task<Gannet.Core.GrabberUi.GrabberCrawlResult> RunGrabberUiCrawlAsync(
        Gannet.Core.GrabberUi.GrabberCrawlRequest request)
    {
        var host = _liveSettings?.GrabberUi
            ?? throw new InvalidOperationException("grabber-ui-host-not-wired");
        var project = GrabberUiHost.BuildProject(request, _settings.DefaultDirectory);
        var progress = new Progress<GrabberProgress>(_ => { /* status is published on completion */ });
        var crawler = new GrabberCrawler(
            ftpProxy: DownloadManager.ResolveFtpProxyForCrawl(_settings, project.StartUrl));

        Core.Grabber.GrabberCrawlResult result;
        try
        {
            result = await Task.Run(() => crawler.CrawlAsync(project, progress, host.TokenFor(request.ProjectId)));
        }
        catch (OperationCanceledException)
        {
            // A user stop is already journaled by the panel's StopCrawl call;
            // cancellation is never relabelled as scope exhaustion.
            return host.Service.ResultFor(request.ProjectId)
                ?? host.StopCrawl(request.ProjectId, Gannet.Core.GrabberUi.GrabberFacts.StopUser, 0);
        }

        GrabberProjectStore.SaveResult(project.Id, result);
        var discovered = result.Pages.Count + result.Files.Count;

        var planner = new GrabberTargetPlanner(project, _settings,
            _manager.Rows.Select(row => row.TargetPath));
        var existing = _manager.Rows.Select(row => row.Url)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var file in result.Files.Where(file => file.IsChecked))
        {
            if (!existing.Add(file.Url)) continue;
            try
            {
                var plan = planner.Plan(file);
                var row = await AddDownloadAsync(new AddDownloadRequest(
                    file.Url,
                    Directory: plan.Directory,
                    Description: file.Description,
                    FileNameOverride: plan.FileName,
                    Referrer: file.Referrer));
                if (row is not null) row.SourceProject = project.Id;
            }
            catch
            {
                // One failed add never faults the crawl; the shipped pipeline
                // reports its own failure. No new download path is attempted.
            }
        }
        Persist();

        // A naturally ended crawl exhausted its configured depth/breadth scope.
        return host.StopCrawl(request.ProjectId, Gannet.Core.GrabberUi.GrabberFacts.StopScopeExhausted, discovered);
    }

    // TASK 0.81 (R6): effective-cap popover.
    private void OnOpenCaps(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_liveSettings is null) { ReportPanelError("Effective caps unavailable."); return; }
            var w = new Gannet.Shell.Views.EffectiveCapsPopover(
                _liveSettings.CapsResolver.GetEffectiveCaps(), _liveSettings.CapsResolver.GetContributions())
            { Owner = this };
            w.Show();
        }
        catch (Exception ex) { ReportPanelError("Effective caps unavailable: " + ex.Message); }
    }

    // TASK 0.80 (R10): intelligent seeding panel (F16).
    private void OnOpenSeeding(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_liveSettings is null) { ReportPanelError("Seeding panel unavailable."); return; }
            ShowPanelOnce("seeding", () => new Gannet.Shell.Views.SeedingPanel(
                _liveSettings.SeedGoals, _liveSettings.RatioLedger, _liveSettings.Journal,
                _liveSettings.SeedControl, _liveSettings.SeedPause, _liveSettings.SeedResume,
                _liveSettings.SeedStop));
        }
        catch (Exception ex) { ReportPanelError("Seeding panel unavailable: " + ex.Message); }
    }

    // TASK 0.79 (R8): configuration profiles panel (F15).
    private void OnOpenProfiles(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_liveSettings is null) { ReportPanelError("Profiles unavailable."); return; }
            ShowPanelOnce("profiles", () => new Gannet.Shell.Views.ProfilesView(_liveSettings.Profiles, _liveSettings.SwitchProfile));
        }
        catch (Exception ex)
        {
            ReportPanelError("Profiles unavailable: " + ex.Message);
        }
    }

    // TASK 0.78 (R1): live engine settings surface (F14).
    private void OnOpenSettings(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_liveSettings is null) { ReportPanelError("Settings unavailable."); return; }
            ShowPanelOnce("settings-surface", () => new Gannet.Shell.Views.SettingsView(_liveSettings));
        }
        catch (Exception ex)
        {
            ReportPanelError("Settings unavailable: " + ex.Message);
        }
    }

    // TASK 0.76 (D5): torrent doctor card (F11).
    private void OnOpenDoctor(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_doctor is null) { ReportPanelError("Doctor unavailable."); return; }
            ShowPanelOnce("doctor", () => new Gannet.Shell.Views.DoctorCardWindow(_doctor));
        }
        catch (Exception ex)
        {
            ReportPanelError("Doctor card unavailable: " + ex.Message);
        }
    }

    // TASK 0.75 (R3): conflict detection linter panel (F5).
    private void OnOpenLinter(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_linter is null) { ReportPanelError("Linter unavailable."); return; }
            ShowPanelOnce("linter", () => new Gannet.Shell.Views.LinterPanelWindow(_linter));
        }
        catch (Exception ex)
        {
            ReportPanelError("Linter panel unavailable: " + ex.Message);
        }
    }

    // TASK 0.74 (R6): per-torrent override panel (F6).
    private void OnOpenOverrides(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_overrides is null) { ReportPanelError("Overrides unavailable."); return; }
            var row = _manager.Rows.FirstOrDefault(r => r.State == DownloadState.Running
                && !string.IsNullOrWhiteSpace(r.Aria2Gid)) ?? _manager.Rows.FirstOrDefault();
            var hash = Gannet.Core.Engine.TorrentInfoHash.Normalize(row?.TorrentInfoHash);
            var key = hash is null
                ? Gannet.Core.Overrides.IdentityKeyBuilder.BuildBt(new string('0', 40))
                : Gannet.Core.Overrides.IdentityKeyBuilder.BuildBt(hash);
            var gid = string.IsNullOrWhiteSpace(row?.Aria2Gid) ? "gid-panel" : row!.Aria2Gid;
            ShowPanelOnce("overrides:" + gid,
                () => new Gannet.Shell.Views.OverridePanelWindow(_overrides, key, gid));
        }
        catch (Exception ex)
        {
            ReportPanelError("Override panel unavailable: " + ex.Message);
        }
    }

    // TASK 0.73 (R8): Smart Magnet Resolver card (F7).
    private void OnOpenResolver(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_resolver is null) { ReportPanelError("Resolver unavailable."); return; }
            ShowPanelOnce("resolver", () => new Gannet.Shell.Views.ResolverCardWindow(_resolver.Resolver, _resolver.DownloadDir));
        }
        catch (Exception ex)
        {
            ReportPanelError("Resolver card unavailable: " + ex.Message);
        }
    }

    // TASK 0.72 Phase E: read-only Live + Timeline observer view.
    private void OnOpenObserver(object sender, RoutedEventArgs e)
    {
        try
        {
            ShowPanelOnce("observer", () => new Gannet.Shell.Views.ObserverWindow());
        }
        catch (Exception ex)
        {
            ReportPanelError("Observer view unavailable: " + ex.Message);
        }
    }

    // --- Site Grabber -----------------------------------------------------
    private void OnOpenGrabberWizard(object sender, RoutedEventArgs e) => NewGrabberProjectInteractive();

    // Ephemeral browser entry point for an FTP directory URL. The project is
    // never written to Grabber Projects: this is the File Info URL path, not a
    // new saved synchronization. Downloads still flow through the normal Add
    // checked path, with the existing save folder rules.
    private void OpenFtpDirectoryBrowser(Uri directory, string? user, string? password)
    {
        ShowToast($"Opening FTP directory in Site Grabber: {directory.Host}", "📁");
        StatusLine.Text = $"Browsing FTP directory {directory.AbsoluteUri} in Site Grabber.";
        var authProbe = directory.AbsoluteUri;
        var login = _settings.ResolveLoginForUrl(
            authProbe,
            string.IsNullOrWhiteSpace(user) ? null : user.Trim(),
            string.IsNullOrWhiteSpace(password) ? null : password);

        var safeName = directory.AbsolutePath.Trim('/').Replace('/', '-');
        if (safeName.Length == 0) safeName = "root";
        var project = new GrabberProject
        {
            Name = $"FTP {directory.Host} {safeName}",
            StartUrl = directory.AbsoluteUri,
            Template = "custom",
            FileInclude = new List<string> { "*" },
            SaveDirectory = string.IsNullOrWhiteSpace(_settings.DefaultDirectory)
                ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
                : _settings.DefaultDirectory,
            SaveMode = "folder",
            UseRelativeSubfolders = true,
            StartAllMatched = false,
            AddCheckedToMainList = false,
            RespectRobots = false,
            LoginUser = login.user,
            LoginPassword = login.pass
        };
        OpenGrabberProject(project, startNow: true);
    }

    private void NewGrabberProjectInteractive()
    {
        var dialog = new GrabberWizardDialog(_settings) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Project is not { } project) return;
        RebuildTree();
        OpenGrabberProject(project, startNow: true);
    }

    private void OpenGrabberProject(GrabberProject project, bool startNow)
    {
        // The main action window is modeless: several projects can stay open
        // while the main list keeps downloading. Re-opening the same project
        // activates its existing window instead of stacking duplicates.
        if (_grabberWindows.TryGetValue(project.Id, out var existing))
        {
            existing.Activate();
            return;
        }

        var dialog = new GrabberDialog(project, _settings, _manager, Persist, startNow)
        {
            Owner = this
        };
        _grabberWindows[project.Id] = dialog;
        if (_grabberRuntime.TryGetValue(project.Id, out var runtime) && runtime.Active)
        {
            dialog.SetScheduledBusy(true);
            if (runtime.LastStatus.Length > 0) dialog.ShowScheduledStatus(runtime.LastStatus);
        }
        dialog.Closed += (_, _) =>
        {
            _grabberWindows.Remove(project.Id);
            RebuildTree();
        };
        dialog.Show();
        RebuildTree();
    }

    private void ScheduleGrabberProject(GrabberProject project)
    {
        var dialog = new GrabberScheduleDialog(project) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        try
        {
            _settings.Save();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Strings.Format("could-not-save-schedule", ex.Message), Strings.Get("g-site-grabber"),
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        if (GrabberSchedule.ParseMode(project.ScheduleMode) == GrabberScheduleMode.None
            && _grabberRuntime.TryGetValue(project.Id, out var runtime) && runtime.Active)
        {
            StopGrabberRun(project, runtime, "the schedule was cleared", manual: true);
        }
        StatusLine.Text = $"{project.Name}: {GrabberSchedule.Describe(project)}";
        RebuildTree();
        if (_scheduleViewActive) RefreshScheduleView();
    }

    private void StopGrabberSchedule(GrabberProject project)
    {
        if (_grabberRuntime.TryGetValue(project.Id, out var runtime) && runtime.Active)
        {
            StopGrabberRun(project, runtime, "stopped from the project menu", manual: true);
            StatusLine.Text = $"{project.Name}: scheduled run stopped.";
            return;
        }
        StatusLine.Text = $"{project.Name}: no scheduled run is active.";
    }

    private void DeleteGrabberProject(GrabberProject project)
    {
        var answer = MessageBox.Show(this,
            Strings.Format("delete-grabber-project-confirm", project.Name),
            Strings.Get("g-site-grabber"), MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes) return;

        _settings.GrabberProjects.RemoveAll(candidate =>
            string.Equals(candidate.Id, project.Id, StringComparison.OrdinalIgnoreCase));
        try
        {
            _settings.Save();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Strings.Format("could-not-save-project-list", ex.Message), Strings.Get("g-site-grabber"),
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        GrabberProjectStore.DeleteResult(project.Id);
        GrabberProjectStore.DeleteSync(project.Id);
        if (_grabberRuntime.TryGetValue(project.Id, out var runtime))
        {
            if (runtime.Active)
            {
                StopGrabberRun(project, runtime, "the project was deleted", manual: true);
            }
            _grabberRuntime.Remove(project.Id);
        }
        if (_grabberWindows.TryGetValue(project.Id, out var openWindow))
        {
            openWindow.Close();
            _grabberWindows.Remove(project.Id);
        }
        if (string.Equals(_categoryFilter, "G:" + project.Id, StringComparison.Ordinal))
        {
            _categoryFilter = "Grabber";
        }
        RebuildTree();
        StatusLine.Text = $"Deleted the Grabber project \"{project.Name}\".";
    }

    private void OnCategoryDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (CategoryView.SelectedItem is NavigationItem { IsProject: true, ProjectId.Length: > 0 } item)
        {
            var project = _settings.GrabberProjects.FirstOrDefault(candidate =>
                string.Equals(candidate.Id, item.ProjectId, StringComparison.OrdinalIgnoreCase));
            if (project is { })
            {
                OpenGrabberProject(project, startNow: false);
                e.Handled = true;
            }
        }
    }


    private void OnImportClipboard(object sender, RoutedEventArgs e)
    {
        var text = System.Windows.Clipboard.GetText();
        var urls = text
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Where(l => l.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                        l.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (urls.Count == 0)
        {
            MessageBox.Show(this, Strings.Get("clipboard-no-http-urls"), Strings.Get("import"),
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        RunBatchUrls(urls);
    }

    private void OnImportFile(object sender, RoutedEventArgs e)
    {
        var open = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "Text files|*.txt;*.csv;*.lk;*.lst|All files|*.*",
            Title = "Import URL list"
        };
        if (open.ShowDialog(this) != true) return;
        string[] lines;
        try
        {
            lines = File.ReadAllLines(open.FileName);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Strings.Format("import-failed", ex.Message), Strings.Get("import"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var urls = lines.Select(l => l.Trim())
            .Where(l => l.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                        l.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (urls.Count == 0)
        {
            MessageBox.Show(this, Strings.Get("no-http-urls-in-file"), Strings.Get("import"),
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        RunBatchUrls(urls);
    }

    // Export URL list: scope chooser (all / selected / queued), then a save
    // picker; RunExport writes one URL per line and is also the smoke path.
    private void OnExportFile(object sender, RoutedEventArgs e)
    {
        var scopeDialog = new ExportScopeDialog { Owner = this };
        if (scopeDialog.ShowDialog() != true) return;
        var save = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "Text files|*.txt|All files|*.*",
            Title = "Export URL list",
            FileName = "gannet-urls.txt"
        };
        if (save.ShowDialog(this) != true) return;
        var count = RunExport(scopeDialog.Scope, save.FileName);
        StatusLine.Text = $"Exported {count} URL(s) ({scopeDialog.Scope}) to {save.FileName}.";
    }

    internal int RunExport(string scope, string path)
    {
        IEnumerable<DownloadRow> rows = scope switch
        {
            "queued" => _manager.Rows.Where(r => r.State == DownloadState.Queued),
            "selected" => SelectedRows(),
            _ => _manager.Rows
        };
        // D-027: an exported URL list must not carry tracker credentials.
        var lines = rows.Select(r => Gannet.Core.Models.TrackerSecret.RedactUrl(r.Url)).ToList();
        try
        {
            File.WriteAllLines(path, lines);
        }
        catch
        {
            return -1;
        }
        return lines.Count;
    }

    private static string FirstLine(string? text) => QrTransferExportDialog.FirstLine(text);

    private async void OnShareViaQr(object sender, RoutedEventArgs e)
    {
        var rows = SelectedRows();
        if (rows.Count == 0)
        {
            StatusLine.Text = "Select one or more downloads first.";
            return;
        }

        _qrFileShareServer?.Dispose();
        _qrFileShareServer = null;

        QrFileShareServer? fileServer = null;
        string? tunnelWarning = null;
        if (rows.Any(QrFileShareServer.CanShareRow))
        {
            try
            {
                fileServer = QrFileShareServer.Start();
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.Net.Sockets.SocketException)
            {
                MessageBox.Show(this, ex.Message, "Share via QR", MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            if (fileServer is not null)
            {
                var cts = new CancellationTokenSource();
                try
                {
                    var progress = new QrTunnelProgressDialog(cts) { Owner = this };
                    var startTask = QrPublicTunnel.StartAsync(fileServer.Port, fileServer.HealthPath, cts.Token);
                    progress.Track(startTask);
                    progress.ShowDialog();

                    QrPublicTunnel? tunnel = null;
                    try
                    {
                        tunnel = await startTask;
                    }
                    catch (OperationCanceledException)
                    {
                    }
                    catch (Exception ex)
                    {
                        tunnelWarning = FirstLine(ex.Message);
                    }

                    if (progress.CancelRequested)
                    {
                        tunnel?.Dispose();
                        fileServer.Dispose();
                        return;
                    }

                    if (tunnel is not null)
                    {
                        try
                        {
                            fileServer.AttachTunnel(tunnel);
                        }
                        catch (Exception ex)
                        {
                            tunnel.Dispose();
                            tunnelWarning = FirstLine(ex.Message);
                        }
                    }
                }
                finally
                {
                    cts.Dispose();
                }
            }
        }

        var dialog = new QrTransferExportDialog(rows, fileServer, tunnelWarning) { Owner = this };
        if (dialog.ShowDialog() != true)
        {
            fileServer?.Dispose();
            return;
        }

        _qrFileShareServer = fileServer;

        try
        {
            var options = new Gannet.Core.QrTransfer.QrTransferOptions
            {
                Passphrase = dialog.Passphrase
            };
            var payloadJson = Gannet.Core.QrTransfer.DownloadTransferMapper.CreatePayloadJson(
                dialog.Items,
                DateTimeOffset.UtcNow);
            var built = Gannet.Core.QrTransfer.QrTransferProtocol.Build(payloadJson, options);
            new QrTransferDisplayDialog(built.Envelopes) { Owner = this }.ShowDialog();
            _qrFileShareServer?.ArmIdleShutdown(TimeSpan.FromMinutes(10));
            StatusLine.Text = $"Prepared {dialog.Items.Count} download(s) as {built.PartCount} QR code(s).";
        }
        catch (Gannet.Core.QrTransfer.QrTransferException ex)
        {
            _qrFileShareServer?.Dispose();
            _qrFileShareServer = null;
            MessageBox.Show(this, ex.Message, "Share via QR", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch
        {
            _qrFileShareServer?.Dispose();
            _qrFileShareServer = null;
            MessageBox.Show(
                this,
                "Could not prepare the QR transfer. Please verify the selected downloads and try again.",
                "Share via QR",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void OnImportQrTransfer(object sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new QrTransferImportDialog { Owner = this };
            if (dialog.ShowDialog() != true)
            {
                return;
            }

            var imported = 0;
            var skipped = 0;
            foreach (var item in dialog.SelectedItems)
            {
                if (_manager.Rows.Any(r => string.Equals(r.Url, item.Url, StringComparison.OrdinalIgnoreCase)))
                {
                    skipped++;
                    continue;
                }

                var cookies = item.Cookies
                    .Select(c => new BrowserCookie
                    {
                        Name = c.Name,
                        Value = c.Value,
                        Domain = c.Domain,
                        Path = c.Path,
                        Secure = c.Secure,
                        HttpOnly = c.HttpOnly,
                        ExpirationDate = c.ExpirationDate
                    })
                    .ToList();

                _manager.AddPendingRow(
                    item.Url,
                    null,
                    item.Connections,
                    fileNameOverride: item.SafeFileName,
                    authUser: item.AuthUser,
                    authPass: item.AuthPass,
                    browserCookies: cookies,
                    userAgent: item.UserAgent,
                    categoryOverride: item.Category,
                    referrer: item.Referrer,
                    sourceUrl: item.SourceUrl,
                    expectedSha256: item.ExpectedSha256);
                imported++;
            }

            StatusLine.Text = $"Imported {imported} download(s) as pending tasks. {skipped} duplicate(s) skipped.";
        }
        catch (Gannet.Core.QrTransfer.QrTransferException ex)
        {
            MessageBox.Show(this, ex.Message, "Import downloads from QR", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch
        {
            MessageBox.Show(
                this,
                "Could not import the selected QR downloads. Please try again.",
                "Import downloads from QR",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private async void RunBatchUrls(IEnumerable<string> urls)
    {
        var list = urls.ToList();
        var added = 0;
        foreach (var u in list)
        {
            if (await AddDownloadAsync(new AddDownloadRequest(u)) is not null) added++;
        }
        StatusLine.Text = added == list.Count
            ? $"Batch: {list.Count} downloads queued."
            : $"Batch: {added} of {list.Count} downloads queued.";
    }

    internal void AutoSmokeBatch(string template, int from, int to, int pad)
    {
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () =>
        {
            var dialog = new BatchWizardDialog(template, from, to, pad, smokeAutoCommit: true) { Owner = this };
            if (dialog.ShowDialog() == true)
            {
                RunBatchUrls(dialog.BatchUrls);
            }
        });
    }

    // Task-table smoke walk: applies the requested sort/toggle/order/redownload/
    // description edits (the same code paths the menus use), then writes a
    // report: current column order+hidden set, sort state and row order.
    internal void AutoSmokeTable(string report, string? sortSpec, string? toggleCol,
        string? orderSpec, string? redownloadFile, string? propDesc, string? setWidth,
        string? autoFit = null, string? resize = null)
    {
        // The smoke walk must observe seeded/restored rows, so give the shell a
        // moment to finish OnLoaded (store restore) before introspecting.
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            RunTableSmokeWalk(report, sortSpec, toggleCol, orderSpec, redownloadFile, propDesc, setWidth, autoFit, resize);
        };
        timer.Start();
    }

    internal void RunTableSmokeWalk(string report, string? sortSpec, string? toggleCol,
        string? orderSpec, string? redownloadFile, string? propDesc, string? setWidth,
        string? autoFit = null, string? resize = null)
    {
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () =>
        {
            var lines = new List<string>();
            if (propDesc is { } edit)
            {
                if (edit.Contains('|'))
                {
                    var parts = edit.Split('|', 5);
                    if (parts.Length >= 3)
                    {
                        var name = parts[0];
                        var desc = parts[1];
                        var target = parts[2];
                        var user = parts.Length > 3 ? parts[3] : "";
                        var pass = parts.Length > 4 ? parts[4] : "";
                        var row = _manager.Rows.FirstOrDefault(r =>
                            string.Equals(r.FileNameText, name, StringComparison.OrdinalIgnoreCase));
                        if (row is { })
                        {
                            var shotPath = Path.Combine(
                                Path.GetDirectoryName(report) ?? Path.GetTempPath(), "properties.png");
                            var dialog = new PropertiesDialog(row) { Owner = this };
                            dialog.Show();
                            dialog.UpdateLayout();
                            CaptureDialog(dialog, shotPath);
                            lines.Add($"PROP_DIALOG=width={dialog.ActualWidth:0} height={dialog.ActualHeight:0}" +
                                $" url={dialog.Url} save={dialog.SavePath} auth={dialog.AuthUser}" +
                                $" passSet={dialog.AuthPass.Length > 0} urlReadOnly={dialog.UrlBox.IsReadOnly}");
                            lines.Add($"PROP_SHOT={File.Exists(shotPath)}");
                            dialog.Close();
                            var applied = _manager.UpdateProperties(
                                row, row.Url, desc, target, user, pass, clearBrowserCapture: false);
                            lines.Add($"PROPFULL={name} desc={row.Description} path={row.TargetPath}" +
                                $" applied={applied} user={row.AuthUser} passSet={row.AuthPass.Length > 0}");
                            row.RefreshUi();
                        }
                        else lines.Add($"PROPFULL=missing {name}");
                    }
                    else lines.Add("PROPFULL=bad spec");
                }
                else
                {
                    var at = edit.IndexOf(':');
                    if (at > 0)
                    {
                        var name = edit[..at];
                        var desc = edit[(at + 1)..];
                        var row = _manager.Rows.FirstOrDefault(r =>
                            string.Equals(r.FileNameText, name, StringComparison.OrdinalIgnoreCase));
                        if (row is { })
                        {
                            _manager.UpdateDescription(row, desc);
                            lines.Add($"PROP={name} desc={desc}");
                        }
                        else lines.Add($"PROP=missing {name}");
                    }
                }
            }

            if (redownloadFile is { } file)
            {
                var row = _manager.Rows.FirstOrDefault(r =>
                    string.Equals(r.FileNameText, file, StringComparison.OrdinalIgnoreCase));
                if (row is { })
                {
                    _manager.RedownloadRow(row);
                    lines.Add($"REPROBE={file}");
                    row.RefreshUi();
                }
                else lines.Add($"REPROBE=missing {file}");
            }
            if (orderSpec is { } order)
            {
                _settings.TableLayout.Order = order
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .ToList();
                _settings.Save();
                ApplyTableLayout();
                lines.Add($"ORDER={order}");
            }
            if (toggleCol is { } col)
            {
                var layout = _settings.TableLayout;
                var wasVisible = IsColumnVisible(col);
                if (wasVisible)
                {
                    if (!layout.Hidden.Contains(col)) layout.Hidden.Add(col);
                }
                else layout.Hidden.Remove(col);
                _settings.Save();
                ApplyTableLayout();
                lines.Add($"COL={col} wasVisible={wasVisible} nowVisible={IsColumnVisible(col)}");
            }
            if (sortSpec is { } sort)
            {
                var parts = sort.Split(':');
                _tableSort = (parts[0], parts.Length < 2 || parts[1] != "desc");
                ApplyTableSort();
                lines.Add($"SORT={_tableSort?.Id}:{(_tableSort?.Asc == true ? "asc" : "desc")}");
            }
            if (setWidth is { } widthSpec)
            {
                var at = widthSpec.IndexOf(':');
                if (at > 0 && int.TryParse(widthSpec[(at + 1)..], out var wValue))
                {
                    var id0 = widthSpec[..at];
                    if (MainWindow.TableColumnIds.Contains(id0, StringComparer.OrdinalIgnoreCase))
                    {
                        _settings.TableLayout.Widths[id0] = wValue;
                        _settings.Save();
                        lines.Add($"SETW={id0}:{wValue}");
                    }
                    else lines.Add($"SETW=missing {id0}");
                }
            }
            if (autoFit is { } fit)
            {
                if (MainWindow.TableColumnIds.Contains(fit, StringComparer.OrdinalIgnoreCase))
                {
                    var fitId = TableColumns.First(c => string.Equals(c.Id, fit, StringComparison.OrdinalIgnoreCase)).Id;
                    AutoFitColumn(fitId);
                    lines.Add($"AUTOFIT={fit}:{_settings.TableLayout.Widths[fitId]:F0}");
                }
                else lines.Add($"AUTOFIT=missing {fit}");
            }
            if (resize is { } rs)
            {
                var at = rs.IndexOf(':');
                if (at > 0 && double.TryParse(rs[(at + 1)..], out var delta))
                {
                    var idr = rs[..at];
                    if (MainWindow.TableColumnIds.Contains(idr, StringComparer.OrdinalIgnoreCase))
                    {
                        var before = _settings.TableLayout.Widths.TryGetValue(idr, out var savedWidth)
                            ? savedWidth
                            : TableColumns.First(c => string.Equals(c.Id, idr, StringComparison.OrdinalIgnoreCase)).Width;
                        var after = Math.Clamp(before + delta, 24, 900);
                        _settings.TableLayout.Widths[idr] = after;
                        _settings.Save();
                        lines.Add($"RESIZE={idr}:{before:F0}->{after:F0}");
                    }
                    else lines.Add($"RESIZE=missing {idr}");
                }
            }
            // Snapshot the current view order (applied column order, hidden set).
            var layout2 = _settings.TableLayout;
            var order2 = layout2.Order
                .Where(i => MainWindow.TableColumnIds.Contains(i))
                .Concat(MainWindow.TableColumnIds.Where(i => !layout2.Order.Contains(i)))
                .Where(i => !layout2.Hidden.Contains(i));
            lines.Add("VIEW=" + string.Join(",", order2));
            var hidden2 = string.Join(",", layout2.Hidden);
            lines.Add($"HIDDEN={hidden2}");
            lines.Add($"SORTSTATE={_tableSort?.Id}:{(_tableSort?.Asc == true ? "asc" : "desc")}");
            var n = 0;
            foreach (var row in Downloads.Items.OfType<DownloadRow>())
            {
                lines.Add($"ROW{n}={row.FileNameText} state={(int)row.State} size={row.TotalSize} left={row.TimeLeftText}");
                n++;
            }
            lines.Add($"W={string.Join(":", _settings.TableLayout.Widths.OrderBy(kvp => kvp.Key).Select(kvp => $"{kvp.Key}={kvp.Value}"))}");
            try { File.WriteAllLines(report, lines); } catch { }
        });
    }

    internal void AutoSmokeImportFile(string path)
    {
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () =>
        {
            // Scripted walk of the real import path (menu handler minus the
            // file-picker step, which a script cannot press).
            try
            {
                var lines = File.ReadAllLines(path);
                var urls = lines.Select(l => l.Trim())
                    .Where(l => l.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                                l.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    .ToList();
                if (urls.Count == 0)
                {
                    StatusLine.Text = "Import file held no http(s) URLs.";
                    return;
                }
                RunBatchUrls(urls);
            }
            catch (Exception ex)
            {
                StatusLine.Text = $"Import failed: {ex.Message}";
            }
        });
    }


    // Scripted Add via the dialog itself: preloads every field, sets
    // SmokeAutoStart so the dialog closes itself as soon as the probe lands —
    // same Start path a click would take.
    internal void AutoSmokeInfoDialog(string url, string? primeDir, int? conns,
        string? authUser = null, string? authPass = null, bool? saveLogin = null)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            var dialog = new FileInfoDialog(_settings, _manager.Http, url, smokeAutoStart: true,
                smokeAuthUser: authUser, smokeAuthPass: authPass, smokeSaveLogin: saveLogin) { Owner = this };
            if (primeDir is { Length: > 0 })
            {
                dialog.PrimeSaveDir(primeDir);
            }
            if (conns is { } c)
            {
                dialog.ConnectionsBox.SelectedItem = c;
            }
            if (dialog.ShowDialog() == true && dialog.TryGetResult(out var result))
            {
                RunFileInfoResult(result);
            }
        });
    }

    private void OnPause(object sender, RoutedEventArgs e)
    {
        foreach (var row in SelectedRows().Where(r => r.State == DownloadState.Running))
        {
            try { _observer?.RecordPaused(row.CycleId, string.IsNullOrEmpty(row.Aria2Gid) ? null : row.Aria2Gid); } catch { }
            _manager.Pause(row);
        }
    }

    private void OnResume(object sender, RoutedEventArgs e)
    {
        foreach (var row in SelectedRows())
        {
            try { _observer?.RecordResumed(row.CycleId, string.IsNullOrEmpty(row.Aria2Gid) ? null : row.Aria2Gid); } catch { }
            _manager.Resume(row);
            // TASK 0.77 / T3: restore the persisted queue position after every
            // unpause. C-2 negative control: --disable-position-restorer runs
            // the same flow with the restorer off, proving the DP asserts on
            // the real artifact.
            if (!string.IsNullOrWhiteSpace(row.Aria2Gid)
                && !Environment.GetCommandLineArgs().Contains("--disable-position-restorer"))
                try { _queue?.RestoreAfterResume(row.CycleId, row.Aria2Gid); } catch { }
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        var rows = SelectedRows().Where(r => r.State is DownloadState.Running or DownloadState.Probing
            or DownloadState.Queued or DownloadState.Paused or DownloadState.Seeding or DownloadState.Stalled).ToList();
        if (rows.Count == 0) return;

        // One confirmation for the whole selection (never one per row). The
        // "no separate dialog" rule applies to the single-download Progress
        // window; the list has no inline surface.
        if (_settings.ConfirmBeforeCancelling && !App.SmokeMode)
        {
            var prompt = new ConfirmPromptDialog(
                Strings.GetOr("cancel-download", "Cancel download"),
                Strings.Format("cancel-downloads-question", rows.Count),
                null,
                confirmText: Strings.GetOr("cancel-download", "Cancel download"),
                cancelText: Strings.GetOr("keep-downloading", "Keep downloading"))
            { Owner = this };
            if (prompt.ShowDialog() != true) return;
        }

        CancelRowsWithUndo(rows);
    }

    private void OnRedownload(object sender, RoutedEventArgs e)
    {
        foreach (var row in SelectedRows()) _manager.RedownloadRow(row);
        StatusLine.Text = $"Redownload queued for {SelectedRows().Count} row(s).";
    }

    // A completed row offers the metadata viewer only when its target is an
    // existing .torrent file. No path is ever written and no engine is used.
    internal static bool OffersTorrentContents(string? path) =>
        path is { Length: > 0 } value
        && value.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase)
        && File.Exists(value);

    private static bool IsExtractableMedia(string? path, string? fileName = null)
    {
        var ext = Path.GetExtension(path);
        if (string.IsNullOrEmpty(ext) && !string.IsNullOrEmpty(fileName))
        {
            ext = Path.GetExtension(fileName);
        }
        return string.Equals(ext, ".mp4", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ext, ".mkv", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ext, ".webm", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ext, ".ts", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ext, ".avi", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ext, ".mov", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ext, ".flv", StringComparison.OrdinalIgnoreCase);
    }

    private async void OnExtractAudioFromRow(object? sender, RoutedEventArgs e)
    {
        var row = MenuTargetRow();
        if (row is null || !File.Exists(row.TargetPath)) return;

        var inputPath = row.TargetPath;
        var settings = _settings;
        var audioDir = Gannet.Core.Organization.DownloadOrganizer.ResolveCategoryDirectory(
            string.IsNullOrWhiteSpace(settings.OrganizationRoot) ? Gannet.Core.Organization.DownloadOrganizer.DefaultRoot() : settings.OrganizationRoot,
            Gannet.Core.Organization.DownloadOrganizer.Audio,
            settings.OrganizationFolderNames,
            out _);

        Directory.CreateDirectory(audioDir);
        var baseName = Path.GetFileNameWithoutExtension(inputPath);
        var outputPath = Path.Combine(audioDir, baseName + ".mp3");

        var counter = 1;
        while (File.Exists(outputPath))
        {
            outputPath = Path.Combine(audioDir, $"{baseName} ({counter++}).mp3");
        }

        StatusLine.Text = $"Extracting audio from {Path.GetFileName(inputPath)} to MP3...";

        try
        {
            var success = await Task.Run(() => DashMuxer.ExtractAudio(inputPath, outputPath));
            if (success && File.Exists(outputPath))
            {
                var fi = new FileInfo(outputPath);
                StatusLine.Text = $"Audio extracted: {Path.GetFileName(outputPath)} ({fi.Length:N0} bytes)";
                var audioRow = new DownloadRow
                {
                    Url = row.Url,
                    TargetPath = outputPath,
                    State = DownloadState.Completed,
                    Category = Gannet.Core.Organization.DownloadOrganizer.Audio,
                    Connections = 1,
                    Description = $"Extracted audio from {Path.GetFileName(inputPath)}"
                };
                audioRow.NoteProgress(fi.Length, fi.Length);
                audioRow.SetTerminated(DownloadState.Completed);
                _manager.Rows.Add(audioRow);
            }
            else
            {
                StatusLine.Text = "Audio extraction failed. Verify FFmpeg is installed.";
            }
        }
        catch (Exception ex)
        {
            StatusLine.Text = $"Audio extraction error: {ex.Message}";
        }
    }

    private void OnViewTorrentContents(object sender, RoutedEventArgs e)
        => ShowTorrentContents(MenuTargetRow());

    internal void ShowTorrentContents(DownloadRow? row)
    {
        if (row is null) return;
        var (result, message) = LoadLocalTorrent(row.TargetPath);
        if (result is null)
        {
            StatusLine.Text = message;
            return;
        }
        new TorrentPreviewDialog(Path.GetFileName(row.TargetPath), result) { Owner = this }.ShowDialog();
        StatusLine.Text = message;
    }

    // Local metadata read used by the completed-row action and its smoke. The
    // size check happens before ReadAllBytes so an oversized file is never
    // loaded; every failure becomes a status message instead of a crash.
    internal static (TorrentPreviewResult? Result, string Message) LoadLocalTorrent(string path)
    {
        if (string.IsNullOrWhiteSpace(path) ||
            !path.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase))
        {
            return (null, "The selected task is not a .torrent file.");
        }
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return (null, $"Torrent file not found: {path}");
            if (info.Length > TorrentPreview.MaxTorrentBytes)
            {
                return (null, $"Torrent file is too large to list " +
                              $"({info.Length:N0} bytes; limit {TorrentPreview.MaxTorrentBytes:N0}).");
            }
            var result = TorrentPreview.Parse(File.ReadAllBytes(info.FullName));
            return result.Available
                ? (result, $"Listed {result.Files.Count:N0} file(s) from {info.Name}.")
                : (null, "Torrent contents unavailable: " + result.Error);
        }
        catch (Exception ex)
        {
            return (null, "Could not read torrent contents: " + ex.Message);
        }
    }

    private void OnProperties(object sender, RoutedEventArgs e)
    {
        OpenRowProperties(focusUrl: false);
    }

    // Per-connection details: a live per-segment view of the selected task's
    // engine instance, refreshed twice a second while the dialog is open.
    private void OnShowConnections(object sender, RoutedEventArgs e)
    {
        if (MenuTargetRow() is not { } row) return;
        if (row.IsTorrentRow)
        {
            StatusLine.Text = "Per-connection details are not available for torrent jobs.";
            return;
        }
        var dialog = new ConnectionsDialog(row, () => _manager.SnapshotConnections(row)) { Owner = this };
        dialog.ShowDialog();
    }

    private void OnRefreshAddress(object sender, RoutedEventArgs e)
        => RefreshAddressForRow(MenuTargetRow());

    private void RefreshAddressForRow(DownloadRow? row)
    {
        if (row is null) return;
        // A torrent row has no editable source address; route to properties
        // instead of an address refresh that cannot apply.
        if (row.IsTorrentRow)
        {
            OpenRowProperties(row, focusUrl: false);
            return;
        }
        OpenRowProperties(row, focusUrl: true);
    }

    private bool RetryRowFromProperties(DownloadRow row)
    {
        var retried = row.State == DownloadState.Stalled
            ? _manager.RetryStalledRow(row)
            : _manager.RetryRow(row);
        if (retried)
        {
            Services.CrashReportingHost.LogBreadcrumb("download", "retry requested");
            StatusLine.Text = $"Retrying {row.FileNameText}.";
        }
        return retried;
    }

    // Row properties: compact properties sheet with live state controls, inline
    // completed-file rename, category/notes editing, and server sign-in/address
    // edits. Only one Properties window is allowed per row at a time.
    private void OpenRowProperties(bool focusUrl) => OpenRowProperties(MenuTargetRow(), focusUrl);

    private void OpenRowProperties(DownloadRow? row, bool focusUrl)
    {
        if (row is null) return;
        if (_propertiesDialogs.TryGetValue(row, out var existing) && existing.IsLoaded)
        {
            existing.Activate();
            existing.Focus();
            return;
        }

        var dialog = new PropertiesDialog(row, _settings) { Owner = this };
        _propertiesDialogs[row] = dialog;

        if (focusUrl)
        {
            dialog.Loaded += (_, _) =>
            {
                if (dialog.UrlBox.IsVisible)
                {
                    dialog.UrlBox.Focus();
                    dialog.UrlBox.SelectAll();
                }
            };
        }

        if (row.State == DownloadState.Queued)
        {
            var queuedRows = _manager.Rows.Where(r => r.State == DownloadState.Queued).ToList();
            var idx = queuedRows.IndexOf(row);
            var parts = new List<string>();
            if (idx >= 0)
            {
                parts.Add(string.Format(
                    System.Globalization.CultureInfo.CurrentCulture,
                    Strings.GetOr("properties-queue-position", "Position {0}"),
                    idx + 1));
            }
            if (!string.IsNullOrWhiteSpace(row.QueueDisplayShort))
            {
                parts.Add(row.QueueDisplayShort);
            }
            dialog.StateDetailText = string.Join(" · ", parts);
        }

        dialog.PauseRequested = () => _manager.Pause(row);
        dialog.ResumeRequested = () => _manager.Resume(row);
        dialog.RetryRequested = () => RetryRowFromProperties(row);
        dialog.StartNowRequested = () => _manager.Resume(row);
        dialog.LocateRequested = () =>
        {
            var targetPath = row.TargetPath;
            if (string.IsNullOrWhiteSpace(targetPath)) return;
            var targetDir = Path.GetDirectoryName(targetPath);
            var initialDir = !string.IsNullOrWhiteSpace(targetDir) && Directory.Exists(targetDir)
                ? targetDir
                : _settings.DefaultDirectory;
            var open = new Microsoft.Win32.OpenFileDialog
            {
                Title = Strings.GetOr("locate-file", "Locate file"),
                Filter = "All files (*.*)|*.*",
                CheckFileExists = true
            };
            if (!string.IsNullOrWhiteSpace(initialDir) && Directory.Exists(initialDir))
            {
                open.InitialDirectory = initialDir;
            }
            if (open.ShowDialog(this) != true || string.IsNullOrWhiteSpace(open.FileName)) return;

            var chosen = open.FileName;
            try
            {
                if (string.Equals(chosen, targetPath, StringComparison.OrdinalIgnoreCase))
                {
                    row.RefreshUi();
                    return;
                }
                if (!string.IsNullOrWhiteSpace(targetDir))
                {
                    Directory.CreateDirectory(targetDir);
                }
                if (File.Exists(targetPath))
                {
                    MessageBox.Show(
                        this,
                        Strings.GetOr("locate-file-already-exists", "A file already exists at the download location."),
                        Strings.Get("properties"),
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    return;
                }
                File.Move(chosen, targetPath);
                row.RefreshUi();
                StatusLine.Text = Strings.GetOr("locate-file-updated", $"Located file for {row.FileNameText}.");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Strings.Get("properties"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        };
        dialog.DownloadAgainRequested = () => _manager.RedownloadRow(row);
        dialog.MoveToRequested = () =>
        {
            var currentDir = Path.GetDirectoryName(row.TargetPath);
            var picker = new Microsoft.Win32.OpenFolderDialog();
            if (!string.IsNullOrWhiteSpace(currentDir) && Directory.Exists(currentDir))
            {
                picker.InitialDirectory = currentDir;
            }
            if (picker.ShowDialog(this) != true || string.IsNullOrWhiteSpace(picker.FolderName)) return;

            var dir = picker.FolderName.Trim();
            if (row.State is DownloadState.Running or DownloadState.Probing)
            {
                MessageBox.Show(
                    this,
                    Strings.Get("download-running-properties-change"),
                    Strings.Get("properties"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            try
            {
                var fileName = Path.GetFileName(row.TargetPath);
                if (string.IsNullOrWhiteSpace(fileName)) return;

                if (row.State == DownloadState.Completed && File.Exists(row.TargetPath))
                {
                    if (!string.IsNullOrWhiteSpace(currentDir)
                        && string.Equals(
                            Path.GetFullPath(currentDir).TrimEnd('\\', '/'),
                            Path.GetFullPath(dir).TrimEnd('\\', '/'),
                            StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }
                    var newTarget = DownloadManager.MakeTargetPathNamed(
                        fileName,
                        dir,
                        _manager.Rows.Where(r => r != row).Select(r => r.TargetPath));
                    File.Move(row.TargetPath, newTarget);
                    _manager.UpdateProperties(row, row.Url, row.Description, newTarget, row.AuthUser, row.AuthPass, false);
                }
                else
                {
                    _manager.UpdateProperties(
                        row,
                        row.Url,
                        row.Description,
                        Path.Combine(dir, fileName),
                        row.AuthUser,
                        row.AuthPass,
                        false);
                }
                StatusLine.Text = "Properties updated.";
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Strings.Get("properties"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        };
        dialog.RemoveRequested = () => RemoveRowWithConfirmation(row, deleteDefault: false);
        dialog.DeleteFileRequested = () => RemoveRowWithConfirmation(row, deleteDefault: true);

        bool? result;
        try
        {
            result = dialog.ShowDialog();
        }
        finally
        {
            _propertiesDialogs.Remove(row);
            _settings.PropertiesTechnicalDetailsExpanded = dialog.TechnicalDetailsExpanded;
            _settings.Save();
        }
        if (result != true) return;

        var newUrl = dialog.Url;
        var newDesc = dialog.Description;
        var newCat = dialog.Category;
        var newUser = dialog.AuthUser;
        var newPass = dialog.AuthPass;
        var authEdited = dialog.AuthEdited;
        var pendingName = dialog.PendingFileName;

        var isLoginNeeded = PropertiesDialog.IsLoginNeeded(row.State, row.ErrorLogText);
        var urlVisible = (row.State is DownloadState.Error or DownloadState.Paused) && !row.IsTorrentRow;
        var urlChanged = urlVisible && !string.Equals(newUrl.Trim(), row.Url, StringComparison.OrdinalIgnoreCase);
        var authChanged = !string.Equals(newUser, row.AuthUser, StringComparison.Ordinal)
            || !string.Equals(newPass, row.AuthPass, StringComparison.Ordinal);
        var descChanged = !string.Equals(newDesc, row.Description ?? "", StringComparison.Ordinal);
        var catChanged = !string.Equals(newCat, row.Category, StringComparison.OrdinalIgnoreCase);
        var nameChanged = row.State == DownloadState.Completed
            && !string.IsNullOrWhiteSpace(pendingName)
            && !string.Equals(pendingName.Trim(), row.FileNameText, StringComparison.OrdinalIgnoreCase);

        var addressDeclined = false;
        if (urlChanged && MessageBox.Show(
                this,
                Strings.GetOr("change-address-and-restart", "Change address and restart?"),
                Strings.Get("properties"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            urlChanged = false;
            addressDeclined = true;
        }

        if (row.State is DownloadState.Running or DownloadState.Probing && (urlChanged || authChanged))
        {
            if (descChanged)
                _manager.UpdateDescription(row, string.IsNullOrWhiteSpace(newDesc) ? null : newDesc.Trim());
            if (catChanged)
                _manager.SetCategory(row, newCat);
            MessageBox.Show(this,
                Strings.Get("download-running-properties-change"),
                Strings.Get("properties"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (isLoginNeeded && authEdited && (authChanged || newUser.Length > 0))
        {
            if (descChanged)
                _manager.UpdateDescription(row, string.IsNullOrWhiteSpace(newDesc) ? null : newDesc.Trim());
            if (catChanged)
                _manager.SetCategory(row, newCat);
            _manager.UpdateProperties(row, row.Url, row.Description, row.TargetPath, newUser, newPass, false);
            RetryRowFromProperties(row);
            StatusLine.Text = Strings.GetOr("properties-signed-in-retrying", "Signed in - retrying download.");
            return;
        }

        if (descChanged)
            _manager.UpdateDescription(row, string.IsNullOrWhiteSpace(newDesc) ? null : newDesc.Trim());
        if (catChanged)
            _manager.SetCategory(row, newCat);

        var renamed = false;
        if (nameChanged)
        {
            try
            {
                _manager.RenameCompletedFile(row, pendingName);
                renamed = true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Strings.Get("properties"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        if (urlChanged || authChanged)
        {
            var hostChanged = false;
            if (urlChanged
                && Uri.TryCreate(newUrl, UriKind.Absolute, out var newUri)
                && Uri.TryCreate(row.Url, UriKind.Absolute, out var oldUri))
            {
                hostChanged = !string.Equals(oldUri.Scheme, newUri.Scheme, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(oldUri.Host, newUri.Host, StringComparison.OrdinalIgnoreCase)
                    || oldUri.Port != newUri.Port;
            }

            var clearedLogin = false;
            if (hostChanged && !authEdited
                && string.Equals(newUser, row.AuthUser, StringComparison.Ordinal)
                && string.Equals(newPass, row.AuthPass, StringComparison.Ordinal))
            {
                clearedLogin = newUser.Length > 0 || newPass.Length > 0;
                newUser = "";
                newPass = "";
            }

            _ = _manager.UpdateProperties(
                row,
                urlChanged ? newUrl : row.Url,
                row.Description,
                row.TargetPath,
                newUser,
                newPass,
                hostChanged);

            if (urlChanged)
            {
                _manager.RedownloadRow(row);
                var message = "Properties updated - fresh probe scheduled.";
                if (clearedLogin) message += " Server login cleared for the new host.";
                StatusLine.Text = message;
            }
            else
            {
                StatusLine.Text = addressDeclined
                    ? "Properties updated - login applies on the next connection. Address unchanged."
                    : "Properties updated - login applies on the next connection.";
            }
        }
        else if (descChanged || catChanged || renamed)
        {
            StatusLine.Text = addressDeclined ? "Properties updated. Address unchanged." : "Properties updated.";
        }
        else if (addressDeclined)
        {
            StatusLine.Text = "Address unchanged.";
        }
    }

    private void RemoveRowWithConfirmation(DownloadRow row, bool deleteDefault)
    {
        var active = row.State != DownloadState.Completed ? 1 : 0;
        var cleanupMode = deleteDefault
            ? Gannet.Core.Engine.RowDeleteCleanupMode.PayloadAndControlFile
            : Gannet.Core.Engine.RowDeleteCleanupMode.NeitherKeepAllFiles;

        if (!App.SmokeMode)
        {
            var ask = new RemoveDownloadDialog(
                row.FileNameText,
                1,
                includeTorrentOptions: IsTorrentLifecycleRow(row),
                deleteFromDiskDefault: deleteDefault) { Owner = this };

            if (ask.ShowDialog() != true) return;
            cleanupMode = ask.CleanupMode;
        }

        var snapshot = new List<DownloadRow> { row };
        var deletePartial = cleanupMode == Gannet.Core.Engine.RowDeleteCleanupMode.PayloadAndControlFile;

        if (active > 0)
        {
            StatusLine.Text = $"Cancelling {active} task(s)...";
        }

        if (row.State == DownloadState.Completed) RemoveRow(row, cleanupMode);
        else CancelAndDisposeRow(row, cleanupMode);

        StatusLine.Text = active == 0
            ? (deletePartial
                ? "Deleted 1 file(s) from disk and removed from list."
                : (cleanupMode == Gannet.Core.Engine.RowDeleteCleanupMode.ControlFileOnly
                    ? "Deleted .torrent and resume control file for 1 task(s). Downloaded files kept on disk."
                    : "Removed 1 task(s) from the list. Files on disk were kept."))
            : (deletePartial
                ? $"Cancelled {active} task(s) and deleted partial files from disk."
                : (cleanupMode == Gannet.Core.Engine.RowDeleteCleanupMode.ControlFileOnly
                    ? $"Cancelling {active} task(s) and deleting .torrent and resume control file. Partial files were kept."
                    : $"Cancelling {active} task(s) and removing them from the list. Partial files were kept."));

        if (active == 0 && !deletePartial)
        {
            ShowUndoToast("Removed 1 download(s)", "🗑️", () => RestoreRows(snapshot));
        }
        else
        {
            ShowToast("Removing 1 download(s)", "🗑️");
        }
    }


    // Removal confirmation uses the simple RemoveDownloadDialog. Its "Delete file
    // from disk" checkbox decides whether payload/control files are removed;
    // torrent rows also get a .torrent/resume-state checkbox. Active rows are
    // cancelled first; completed rows are removed directly.
    private void OnRemove(object sender, RoutedEventArgs e)
    {
        DoRemoveSelected();
    }

    private void DoRemoveSelected()
    {
        var rows = SelectedRows();
        if (rows.Count == 0) return;
        var active = rows.Count(r => r.State != DownloadState.Completed);
        var cleanupMode = Gannet.Core.Engine.RowDeleteCleanupMode.NeitherKeepAllFiles;

        if (!App.SmokeMode)
        {
            var ask = new RemoveDownloadDialog(
                rows[0].FileNameText,
                rows.Count,
                includeTorrentOptions: rows.Any(IsTorrentLifecycleRow)) { Owner = this };

            if (ask.ShowDialog() != true) return;
            cleanupMode = ask.CleanupMode;
        }

        var snapshot = rows.ToList();
        var deletePartial = cleanupMode == Gannet.Core.Engine.RowDeleteCleanupMode.PayloadAndControlFile;

        if (active > 0)
        {
            StatusLine.Text = $"Cancelling {active} task(s)...";
        }

        foreach (var row in rows)
        {
            if (row.State == DownloadState.Completed) RemoveRow(row, cleanupMode);
            else CancelAndDisposeRow(row, cleanupMode);
        }

        StatusLine.Text = active == 0
            ? (deletePartial
                ? $"Deleted {rows.Count} file(s) from disk and removed from list."
                : (cleanupMode == Gannet.Core.Engine.RowDeleteCleanupMode.ControlFileOnly
                    ? $"Deleted .torrent and resume control file for {rows.Count} task(s). Downloaded files kept on disk."
                    : $"Removed {rows.Count} task(s) from the list. Files on disk were kept."))
            : (deletePartial
                ? $"Cancelled {active} task(s) and deleted partial files from disk."
                : (cleanupMode == Gannet.Core.Engine.RowDeleteCleanupMode.ControlFileOnly
                    ? $"Cancelling {active} task(s) and deleting .torrent and resume control file. Partial files were kept."
                    : $"Cancelling {active} task(s) and removing them from the list. Partial files were kept."));

        // Undo can only put a completed row back truthfully. A cancelled row
        // lost its engine job and journal, and a partial delete cannot restore
        // bytes, so offering Undo there would be a false promise.
        if (active == 0 && !deletePartial)
        {
            ShowUndoToast($"Removed {rows.Count} download(s)", "🗑️", () => RestoreRows(snapshot));
        }
        else
        {
            ShowToast($"Removing {rows.Count} download(s)", "🗑️");
        }
    }

    private sealed record UndoToastEntry(string Message, string Icon, Action Action, DateTime ExpiresUtc);

    private const int UndoToastTimeoutSeconds = 10;
    private readonly List<UndoToastEntry> _undoStack = new();
    private Action? _toastAction;
    private Action? _toastSecondaryAction;
    private DispatcherTimer? _toastTimer;
    private bool _toastIsUndo;
    private IUserInterruptionStateProvider _interruptionProvider = new WindowsUserInterruptionStateProvider();
    internal IUserInterruptionStateProvider InterruptionProvider { get => _interruptionProvider; set => _interruptionProvider = value ?? new WindowsUserInterruptionStateProvider(); }
    private readonly BackgroundNotificationQueue _pendingNotifications = new();
    private readonly GroupedNoticeBuffer _groupedNotices = new();
    private readonly HashSet<string> _payloadNotifiedCycles = new();
    private UserInterruptionKind _lastInterruptionKind = UserInterruptionKind.None;
    private bool _interruptionPolled;

    // Panel failures used to live only in the 11px footer, where they were easy
    // to miss. Report them in both places - but never let reporting itself throw
    // for callers that run before the window chrome exists.
    private void ReportPanelError(string message)
    {
        StatusLine.Text = message;
        if (ToastContainer is null || ToastMessage is null) return;
        ShowToast(message, "⚠");
    }

    internal void ShowToast(string message, string icon = "ℹ", string? actionText = null, Action? action = null, int timeoutSeconds = 6, string? secondaryActionText = null, Action? secondaryAction = null)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(() => ShowToast(message, icon, actionText, action, timeoutSeconds, secondaryActionText, secondaryAction));
            return;
        }

        _toastTimer?.Stop();
        _undoStack.Clear();
        _toastIsUndo = false;
        ToastMessage.Text = message;
        ToastIcon.Text = icon;
        _toastAction = action;

        if (!string.IsNullOrWhiteSpace(actionText) && action is not null)
        {
            ToastActionButton.Content = actionText;
            ToastActionButton.Visibility = Visibility.Visible;
        }
        else
        {
            ToastActionButton.Visibility = Visibility.Collapsed;
        }

        _toastSecondaryAction = (!string.IsNullOrWhiteSpace(secondaryActionText) && secondaryAction is not null) ? secondaryAction : null;
        if (_toastSecondaryAction is not null)
        {
            ToastSecondaryActionButton.Content = secondaryActionText;
            ToastSecondaryActionButton.Visibility = Visibility.Visible;
        }
        else
        {
            ToastSecondaryActionButton.Visibility = Visibility.Collapsed;
        }

        ToastContainer.Visibility = Visibility.Visible;

        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(timeoutSeconds) };
        _toastTimer.Tick += (_, _) => HideToast();
        _toastTimer.Start();
    }

    // Destructive actions push onto a LIFO stack instead of replacing the
    // previous Undo. The toast always shows the newest action; after undoing
    // it, the next unexpired action is surfaced again. Each action keeps its
    // own 10-second deadline, so a rapid burst can be reversed one by one
    // without extending the window indefinitely.
    private void ShowUndoToast(string message, string icon, Action action)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(() => ShowUndoToast(message, icon, action));
            return;
        }

        _undoStack.Add(new UndoToastEntry(message, icon, action,
            DateTime.UtcNow.AddSeconds(UndoToastTimeoutSeconds)));
        _toastTimer?.Stop();
        RefreshUndoToast();
        StartUndoTimer();
    }

    private void StartUndoTimer()
    {
        _toastTimer?.Stop();
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _toastTimer.Tick += (_, _) => RefreshUndoToast();
        _toastTimer.Start();
    }

    private void RefreshUndoToast()
    {
        _undoStack.RemoveAll(entry => entry.ExpiresUtc <= DateTime.UtcNow);
        if (_undoStack.Count == 0)
        {
            HideToast();
            return;
        }

        var entry = _undoStack[^1];
        _toastIsUndo = true;
        _toastAction = entry.Action;
        _toastSecondaryAction = null;
        ToastMessage.Text = entry.Message;
        ToastIcon.Text = entry.Icon;
        ToastActionButton.Content = _undoStack.Count > 1
            ? $"Undo ({_undoStack.Count})"
            : "Undo";
        ToastActionButton.Visibility = Visibility.Visible;
        ToastSecondaryActionButton.Visibility = Visibility.Collapsed;
        ToastContainer.Visibility = Visibility.Visible;
    }

    private void HideToast()
    {
        _toastTimer?.Stop();
        ToastContainer.Visibility = Visibility.Collapsed;
        ToastActionButton.Visibility = Visibility.Collapsed;
        ToastSecondaryActionButton.Visibility = Visibility.Collapsed;
        _toastAction = null;
        _toastSecondaryAction = null;
        _toastIsUndo = false;
    }

    private void OnToastActionClick(object sender, RoutedEventArgs e)
    {
        var wasUndo = _toastIsUndo;
        var act = _toastAction;
        _toastTimer?.Stop();
        ToastContainer.Visibility = Visibility.Collapsed;
        ToastActionButton.Visibility = Visibility.Collapsed;
        ToastSecondaryActionButton.Visibility = Visibility.Collapsed;
        _toastAction = null;
        _toastSecondaryAction = null;
        _toastIsUndo = false;

        if (wasUndo)
        {
            if (_undoStack.Count == 0) return;
            var entry = _undoStack[^1];
            _undoStack.RemoveAt(_undoStack.Count - 1);
            entry.Action();
            if (_undoStack.Count > 0)
            {
                RefreshUndoToast();
                StartUndoTimer();
            }
            return;
        }

        act?.Invoke();
    }

    private void OnToastSecondaryActionClick(object sender, RoutedEventArgs e)
    {
        var act = _toastSecondaryAction;
        _toastTimer?.Stop();
        ToastContainer.Visibility = Visibility.Collapsed;
        _toastAction = null;
        _toastSecondaryAction = null;
        ToastActionButton.Visibility = Visibility.Collapsed;
        ToastSecondaryActionButton.Visibility = Visibility.Collapsed;
        act?.Invoke();
    }

    private void OnToastCloseClick(object sender, RoutedEventArgs e)
    {
        _undoStack.Clear();
        _toastSecondaryAction = null;
        HideToast();
    }

    private void RestoreRows(IEnumerable<DownloadRow> rowsToRestore)
    {
        var restored = 0;
        foreach (var r in rowsToRestore)
        {
            if (!_manager.Rows.Contains(r))
            {
                _manager.Rows.Add(r);
                restored++;
            }
        }
        if (restored > 0)
        {
            DownloadStore.Save(_manager.Rows, allowEmpty: false);
            UpdateButtons();
            StatusLine.Text = $"Restored {restored} download(s).";
        }
    }

    internal void RemoveRow(DownloadRow row, Gannet.Core.Engine.RowDeleteCleanupMode mode)
    {
        // TASK 0.55 (Feature F14 / B8): exactly the artifacts named by the mode
        // are deleted; the journal is always dropped (the resume anchor is gone
        // with the row). The deterministic audit line carries the mode and the
        // component outcomes for machine verification.
        var payloadDeleted = false;
        var controlDeleted = false;
        if (row.State != DownloadState.Running)
        {
            if (mode is Gannet.Core.Engine.RowDeleteCleanupMode.PayloadAndControlFile or Gannet.Core.Engine.RowDeleteCleanupMode.ControlFileOnly)
            {
                var result = mode == Gannet.Core.Engine.RowDeleteCleanupMode.PayloadAndControlFile
                    ? Gannet.Core.Engine.Aria2RowCleanup.PayloadAndControl(row.TargetPath, row.TorrentRootFolder)
                    : Gannet.Core.Engine.Aria2RowCleanup.ControlOnly(row.TargetPath, row.TorrentRootFolder);
                payloadDeleted = result.PayloadDeleted;
                controlDeleted = result.ControlDeleted;
            }
            // Removing the row abandons its resume anchor - drop the journal too
            // so journal/ does not accumulate orphans.
            try { if (File.Exists(row.JournalPath)) File.Delete(row.JournalPath); }
            catch (IOException) { }
        }
        try { DownloadStore.Audit(Gannet.Core.Engine.RowDeleteAudit.RowDelete(row.CycleId, mode, payloadDeleted, controlDeleted)); }
        catch { /* audit is best-effort; removal must proceed */ }
        CloseCompletionDialogForRow(row);
        _manager.RemoveAt(row, allowEmptyStore: true);
    }

    private void OnSettings(object sender, RoutedEventArgs e)
    {
        SettingsDialog.QuickAppearanceHook = () => Dispatcher.BeginInvoke(new Action(() => OnAppearance(this, new RoutedEventArgs())));
        SettingsDialog.QuickToolbarHook = () => Dispatcher.BeginInvoke(new Action(() => OnCustomizeToolbar(this, new RoutedEventArgs())));
        var dialog = new SettingsDialog(_settings,
            engineRestart: () => _manager.RestartTorrentEngineAsync("user-confirmed restart from Settings Torrents page"),
            countRunningTorrentsKeepingValue: () => _manager.CountRunningTorrentsKeepingValue(),
            rowsProvider: () => _manager.Rows.ToList(),
            watchFolderStatusProvider: () => _watchFolderController.StatusText,
            watchFolderScanNow: path => _watchFolderController.ScanNow(path),
            autoUpdateProvider: () => App.Core?.Updates.Policy.AutoCheckEnabled ?? _settings.CheckForUpdatesDaily,
            autoUpdateSetter: enabled => { _ = App.Core?.Updates.SetAutoCheckEnabledAsync(enabled); }) { Owner = this };
        if (dialog.ShowDialog() == true) ApplySettings(dialog);
    }

    private void ApplySettings(SettingsDialog dialog)
    {
        if (!Gannet.Core.Engine.DestinationGuard.ValidateDestination(dialog.DefaultDirectory, out var destErrorDefault))
        {
            // Refusing to save is the honest behaviour; the current setting stays.
            var refusal = destErrorDefault ?? "Default directory is outside the authorized downloads folder; settings not saved.";
            StatusLine.Text = refusal;
            if (!App.SmokeMode)
            {
                MessageBox.Show(this, refusal, Strings.Get("gannet-configuration"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            return;
        }
        _settings.DefaultConnections = dialog.DefaultConnections;
        _settings.DefaultDirectory = dialog.DefaultDirectory;
        _settings.MaxConcurrentDownloads = dialog.MaxConcurrentDownloads;
        _settings.AutoStartWithWindows = dialog.AutoStartWithWindows;
        _settings.CloseToTray = dialog.CloseToTray;
        _tray?.SetCloseToTrayChecked(dialog.CloseToTray);
        _settings.ClipboardMonitoring = dialog.ClipboardMonitoring;
        _settings.ForceCaptureKey = dialog.ForceCaptureKey;
        _settings.PreventCaptureKey = dialog.PreventCaptureKey;
        _settings.TempDirectory = dialog.TempDirectory;
        _settings.UiLanguage = dialog.UiLanguage;
        _ = App.Core?.Updates.SetAutoCheckEnabledAsync(dialog.CheckForUpdatesDaily);
        _settings.ScheduleIdleEnabled = dialog.ScheduleIdleEnabled;
        _settings.ScheduleIdleMinutes = dialog.ScheduleIdleMinutes;
        _settings.ScheduleDailyEnabled = dialog.ScheduleDailyEnabled;
        _settings.ScheduleDailyTime = dialog.ScheduleDailyTime;
        _settings.ScheduleAfterAction = dialog.ScheduleAfterAction;
        _settings.StartImmediatelyWhileInfo = dialog.StartImmediatelyWhileInfo;
        _settings.ShowStartDialog = dialog.ShowStartDialog;
        _settings.AddToQueueOnly = dialog.AddToQueueOnly;
        _settings.ManualUserAgent = dialog.ManualUserAgent;
        _settings.DuplicateLinkPolicy = dialog.DuplicateLinkPolicy;
        // TASK 0.43 (Feature F2 / A2): snapshot the New-torrents change keys
        // BEFORE overwriting the settings below, for the audit line and to
        // verify what this save actually touched.
        var newTorrentsChanges = Gannet.Core.Engine.TorrentNewTorrentsScopeDetector
            .Detect(_settings.Torrents, dialog.Torrents);
        _settings.Torrents = dialog.Torrents;
        // TASK 0.44 (Feature F3 / A3): the Torrents block (incl. Storage and
        // cleanup knobs) is saved -> run the metadata-cache prune against the
        // newly resolved folder/threshold immediately.
        MetadataCacheCleanup.Run(_settings.Torrents, _manager.Rows);
        // TASK 0.59 (Feature F18 / C3): the Torrents block may carry a new
        // watch-folder configuration - re-arm the watcher/poll and scan now.
        _watchFolderController.Reconfigure();
        _settings.TorrentPayloadAsDefault = _settings.Torrents.TorrentLinksAsPayload;
        _settings.CompletedFileAction = dialog.CompletedFileAction;
        _settings.ConfirmDeleteFiles = dialog.ConfirmDeleteFiles;
        _settings.ConfirmBeforeCancelling = dialog.ConfirmBeforeCancelling;
        _settings.SilencePopupsWhenBusy = dialog.SilencePopupsWhenBusy;
        _settings.ProgressStartView = dialog.ProgressStartView;
        _settings.ShowDownloadCompleteDialog = dialog.ShowDownloadCompleteDialog;
        _settings.PlayCompletionSound = dialog.PlayCompletionSound;
        _settings.Sounds = dialog.GetSoundsSettings();
        _settings.ServerExceptions = dialog.WorkingServerExceptions;
        _settings.ApplyServerTimestamp = dialog.ApplyServerTimestamp;
        _settings.AvEnabled = dialog.AvEnabled;
        _settings.AvCommand = dialog.AvCommand;
        _settings.AvParameters = dialog.AvParameters;
        _settings.ProxyProfiles = dialog.WorkingProfiles;
        _settings.DefaultProxyProfile = dialog.DefaultProxyProfile;
        _settings.SavedLogins = dialog.WorkingLogins;
        _settings.CategoryTree = dialog.WorkingCategories;
        _settings.CaptureRules = dialog.GetCaptureRuleSet();
        _settings.MediaPanelMinSizeMb = dialog.MediaPanelMinSizeMb;
        _settings.MediaPanelAllowTs = dialog.MediaPanelAllowTs;
        _settings.IgnoreModificationTimeOnResume = dialog.IgnoreModificationTimeOnResume;
        _settings.SpeedLimitKbPerSec = dialog.SpeedLimitKbPerSec;
        _settings.BytesQuotaPerDay = dialog.BytesQuotaPerDay;
        _settings.ConnectionProfile = dialog.ConnectionProfile;
        _settings.QuotaWindow = dialog.QuotaWindow;
        _settings.UseSystemProxy = dialog.UseSystemProxy;
        _settings.ProxyProfileHttp = dialog.ProxyProfileHttp;
        _settings.ProxyProfileHttps = dialog.ProxyProfileHttps;
        _settings.ProxyProfileFtp = dialog.ProxyProfileFtp;
        _settings.ProxyProfileSocks = dialog.ProxyProfileSocks;
        _settings.CategoryDirMemory = dialog.CategoryDirMemory;
        _settings.DownloadOrganizationEnabled = dialog.OrganizationEnabled;
        _settings.OrganizationRoot = dialog.OrganizationRoot;
        _settings.AllowCustomSaveLocations = dialog.AllowCustomSaveLocations;
        _settings.OrganizationFolderNames = dialog.OrganizationFolderNames;
        foreach (var pair in dialog.CategoryDirOverrides)
        {
            _settings.CategoryDirOverrides[pair.Key] = pair.Value;
        }
        _settings.Save();
        // Re-render every open window (main shell, tray menu) in the chosen
        // language; the setting is already persisted above.
        Strings.SetLocale(_settings.UiLanguage);
        (Application.Current as App)?.SetClipboardMonitoring(dialog.ClipboardMonitoring);
        // Browser Integration: persist any browser the user added, then apply
        // the whole per-browser selection to the registry in one pass.
        _settings.BrowserTargets = dialog.NewBrowserTargets.ToList();
        BrowserIntegration.RegisterTargets(_settings, dialog.EnabledBrowserIds);
        _settings.Save();
        // TASK 0.38 (AT-11 / D-044): push Live torrent-scope settings into
        // the running engine so they take effect immediately (globals via
        // changeGlobalOption, per-gid Live knobs via changeOption). Never
        // starts the engine; no-op when it is not running.
        _ = _manager.ApplyLiveTorrentSettingsAsync(_settings.Torrents);
        // TASK 0.52 (Feature F11 / B3): the saved Speed-schedule values
        // evaluate immediately so the engine/status bar reflect them now
        // (change-only gate still applies; audited).
        _ = OnSpeedScheduleTickAsync("settings-saved");
        // TASK 0.43 (Feature F2 / A2, AT-11 New-torrents scope): the checkbox is
        // a per-save opt-in. When ticked and running torrents exist, each is
        // re-attached against the SAME engine process with the new New-torrents
        // option map (fresh gid, .aria2 piece continuity). When unticked,
        // running jobs keep their captured New-torrents snapshot (and gid).
        if (dialog.ApplyToRunningTorrents)
        {
            _ = _manager.ReconnectRunningTorrentsAsync(_settings.Torrents,
                newTorrentsChanges.ChangedNewTorrentsKeys);
        }
        CategoryTaxonomy.SetUserCategories(dialog.WorkingCategories);
        RebuildTree();
        StartScheduleMonitor();
        UpdateIntegrationStatus();

        if (SharedAria2Engine.TryGet() is not null)
        {
            var restartCheck = Gannet.Core.Engine.TorrentEngineRestartDetector.Detect(SharedAria2Engine.ActiveEngineSettingsSnapshot, _settings.Torrents);
            if (restartCheck.RequiresEngineRestart)
            {
                _ = _manager.RestartTorrentEngineAsync("auto-restart on Settings save");
                ShowToast("Torrent engine restarted with updated settings", "🔄");
            }
            else
            {
                ShowToast("Settings saved and applied to running downloads", "✓");
            }
        }
        else
        {
            ShowToast("Settings saved successfully", "✓");
        }
    }

    // Opt-in once-a-day update check (FF-0012). Never runs in a smoke launch
    // (App.SmokeMode), never when the toggle is off, and never more than once
    internal async Task MaybeAutoUpdateCheckAsync(bool ignoreSmokeMode = false, string? manifestOverride = null)
    {
        if (!ignoreSmokeMode && App.SmokeMode) return;
        var core = App.Core; if (core?.Updates is null) return;
        await MigrateLegacyUpdateSettingsAsync(core.Updates);
        if (!core.Updates.ShouldRunScheduledCheck(DateTimeOffset.UtcNow)) return;
        var uri = string.IsNullOrWhiteSpace(manifestOverride) ? core.UpdateManifestUri : new Uri(manifestOverride);
        try {
            var result = await core.Updates.CheckForUpdatesAsync(uri, core.CurrentVersion.ToString(), isManualCheck: false);
            var updateAvailable = result.Outcome == Gannet.Core.Updates.UpdateCheckOutcome.UpdateAvailable;
            var updateMessage = $"Gannet v{result.Manifest?.Version} is available (\u22EF > Check updates).";
            if (updateAvailable && IsUserBusyNow())
            {
                _pendingNotifications.EnqueueUpdate(updateMessage);
                SyncNotificationBadge();
                StatusLine.Text = "";
            }
            else
            {
                StatusLine.Text = updateAvailable ? updateMessage : "";
                // The automatic check exists to tell the person, not only to
                // write a status line they may never read: when it finds a
                // signed update on a real foreground launch, open the same
                // Updates window the Check updates command opens and present
                // the manifest that was just verified (no second request).
                if (Services.StartupUpdateWindowPolicy.ShouldShow(ignoreSmokeMode, App.SmokeMode,
                        Gannet.Core.Engine.ProfileRoot.TestModeEnabled, App.BackgroundLaunch,
                        App.StartupHasDownloadRequest, result.Outcome))
                {
                    OpenUpdatesPage();
                    if (_updateDialog is not null) await _updateDialog.PresentAutoCheckResultAsync(result);
                }
            }
        } catch { }
    }

    private async Task MigrateLegacyUpdateSettingsAsync(Gannet.Core.Updates.IUpdateClient updates)
    {
        if (!_settings.CheckForUpdatesDaily && string.IsNullOrWhiteSpace(_settings.UpdateFeedUrl)) return;
        try { await updates.SetAutoCheckEnabledAsync(_settings.CheckForUpdatesDaily).ConfigureAwait(false); } catch { }
        _settings.CheckForUpdatesDaily = false;
        _settings.UpdateFeedUrl = "";
        try { _settings.Save(); } catch { }
    }

    // Smoke for the once-a-day gate: exercises the production method with
    // ignoreSmokeMode so the harness launch can still prove toggle-off =
    // zero requests and toggle-on + due = exactly one request.
    internal async Task AutoSmokeAutoUpdateAsync(string report, string feedUrl, bool enabled)
    {
        var lines = new List<string> { $"FEED={feedUrl}", $"ENABLED={enabled}" };
        try
        {
            var core = App.Core;
            if (core?.Updates is null)
            {
                lines.Add("ERR=core unavailable");
            }
            else
            {
                await core.Updates.SetAutoCheckEnabledAsync(enabled);
                lines.Add($"STAMP_BEFORE={(core.Updates.Policy.LastCheckedUtc is null ? "none" : "set")}");
                await MaybeAutoUpdateCheckAsync(ignoreSmokeMode: true, manifestOverride: feedUrl);
                lines.Add($"STATUS={StatusLine.Text}");
                lines.Add($"LAST_CHECK_SAVED={(core.Updates.Policy.LastCheckedUtc is not null ? "True" : "False")}");
                lines.Add($"SETTINGS_TOGGLE={core.Updates.Policy.AutoCheckEnabled}");
            }
        }
        catch (Exception ex)
        {
            lines.Add($"ERR={ex.Message}");
        }
        SmokeWrite(report, lines);
    }

    // --- Localisation smoke hook ---------------------------------------------
    // Proves the shipped catalogs, full key coverage, English fallback, a live
    // (restart-free) language switch on the real toolbar, persistence through
    // the real settings file, the Options picker, and that the migrated XAML
    // has no untranslated literal left. Saves a German screenshot; the settings
    // file and the active locale are restored before returning.
    internal async System.Threading.Tasks.Task AutoSmokeLocalizationAsync(string report)
    {
        var lines = new List<string>();
        var passed = true;
        void Check(string name, bool condition)
        {
            lines.Add($"{name}={condition}");
            passed &= condition;
        }

        var catalogDirectory = Path.Combine(AppContext.BaseDirectory, "local");
        var shipped = new[] { "en", "es", "de", "fr", "ru" };
        var files = shipped.Count(code => File.Exists(Path.Combine(catalogDirectory, code + ".json")));
        lines.Add($"CATALOG_COUNT={files}");
        lines.Add($"CATALOGS={string.Join(",", Strings.Locales)}");
        lines.Add($"KEY_COUNT={Strings.KeyCount}");
        var coverage = Strings.Coverage();
        foreach (var locale in shipped)
            lines.Add($"COVERAGE_{locale}={(coverage.TryGetValue(locale, out var missing) ? missing : -1)}");
        Check("FIVE_CATALOGS", files == 5 && Strings.Locales.Count == 5);
        Check("KEYS_AT_LEAST_200", Strings.KeyCount >= 200);
        Check("COVERAGE_COMPLETE", coverage.Count == 5 && coverage.Values.All(value => value == 0));

        // Unknown keys must never reach the user as a bare token.
        var unknown = Strings.Get("no-such-localization-key");
        lines.Add($"FALLBACK={unknown}");
        Check("FALLBACK_HUMAN", unknown != "no-such-localization-key" && unknown.StartsWith("("));

        var original = Strings.Current;
        var englishLabel = ToolbarSettingsLabel.Text;
        Strings.SetLocale("es");
        await Dispatcher.Yield(DispatcherPriority.Background);
        var spanishLabel = ToolbarSettingsLabel.Text;
        lines.Add($"ES_LABEL={spanishLabel}");
        Check("SWITCH_ES", spanishLabel == Strings.Get("settings") && spanishLabel != englishLabel);

        Strings.SetLocale("de");
        await Dispatcher.Yield(DispatcherPriority.Background);
        var germanLabel = ToolbarSettingsLabel.Text;
        lines.Add($"DE_LABEL={germanLabel}");
        Check("SWITCH_DE", germanLabel == "Einstellungen" && germanLabel != spanishLabel);

        var shot = Path.Combine(Path.GetDirectoryName(report) ?? Path.GetTempPath(), "localization-de.png");
        UpdateLayout();
        CaptureDialog(this, shot);
        Check("SHOT", File.Exists(shot));

        Strings.SetLocale("en");
        await Dispatcher.Yield(DispatcherPriority.Background);
        lines.Add($"EN_LABEL={ToolbarSettingsLabel.Text}");
        Check("RESTORE_EN", ToolbarSettingsLabel.Text == englishLabel);

        // Persist through the real file, then restore the pre-smoke bytes so a
        // developer's own language choice is never left changed.
        var settingsPath = AppSettings.SettingsFilePath;
        var backup = File.Exists(settingsPath) ? File.ReadAllBytes(settingsPath) : null;
        var before = _settings.UiLanguage;
        try
        {
            _settings.UiLanguage = "de";
            _settings.Save();
            var reloaded = AppSettings.Load().UiLanguage;
            lines.Add($"PERSISTED={reloaded}");
            Check("PERSIST", reloaded == "de");
        }
        catch (Exception ex)
        {
            lines.Add($"PERSIST_ERR={ex.Message}");
            Check("PERSIST", false);
        }
        finally
        {
            _settings.UiLanguage = before;
            try
            {
                if (backup is not null) File.WriteAllBytes(settingsPath, backup);
                else if (File.Exists(settingsPath)) File.Delete(settingsPath);
            }
            catch
            {
            }
        }

        // The Options picker lists exactly the shipped locales.
        try
        {
            var dialog = new SettingsDialog(_settings,
                engineRestart: () => _manager.RestartTorrentEngineAsync("user-confirmed restart from Settings"),
                countRunningTorrentsKeepingValue: () => _manager.CountRunningTorrentsKeepingValue());
            lines.Add($"PICKER_OPTIONS={dialog.LanguageOptionCount}");
            Check("PICKER", dialog.LanguageOptionCount == shipped.Length);
            dialog.Close();
        }
        catch (Exception ex)
        {
            lines.Add($"PICKER_ERR={ex.Message}");
            Check("PICKER", false);
        }

        // No user-visible literal remains in the migrated XAML files.
        var root = FindRepositoryRoot();
        if (root is null)
        {
            lines.Add("SOURCE_ROOT=missing");
            Check("ZERO_LITERALS", false);
        }
        else
        {
            var attribute = new Regex("\\b(Text|Content|Header|ToolTip|Title)=\"([^\"]*)\"");
            var leftovers = new List<string>();
            foreach (var name in new[] { "MainWindow.xaml", "SettingsDialog.xaml" })
            {
                var file = Path.Combine(root, "src", "Gannet.Shell", name);
                if (!File.Exists(file))
                {
                    leftovers.Add(name + ":missing");
                    continue;
                }
                foreach (Match match in attribute.Matches(File.ReadAllText(file)))
                {
                    var raw = match.Groups[2].Value;
                    if (raw.StartsWith("{")) continue;
                    var decoded = System.Net.WebUtility.HtmlDecode(raw);
                    if (string.IsNullOrWhiteSpace(decoded)) continue;
                    var trimmed = decoded.Trim();
                    if (trimmed is "•" or "********") continue; // separator / password mask
                    leftovers.Add(name + ":" + decoded);
                }
            }
            lines.Add($"LITERALS={leftovers.Count}");
            foreach (var leftover in leftovers.Take(5)) lines.Add($"LITERAL={leftover}");
            Check("ZERO_LITERALS", leftovers.Count == 0);
        }

        Strings.SetLocale(original);
        lines.Add($"RESULT={(passed ? "pass" : "fail")}");
        SmokeWrite(report, lines);
    }

    // TEST-MODE-ONLY README screenshot hook. Inert unless --test-mode
    // (isolated disposable profile) and ProfileRoot.TestModeEnabled both hold.
    internal async Task AutoSmokeMainShotAsync(string report, string shot)
    {
        if (!Gannet.Core.Engine.ProfileRoot.TestModeEnabled)
        {
            SmokeWrite(report, new[] { "SKIPPED=test-mode-required" });
            return;
        }

        _refreshTimer.Stop();
        _manager.Rows.Clear();
        _categoryFilter = "All";
        _statusFilter = "All";
        _searchText = "";

        var downloadsRoot = Gannet.Core.Engine.ProfileRoot.DownloadsRoot;
        var now = DateTime.UtcNow;

        DownloadRow MakeRow(string fileName, string host, string category) => new()
        {
            Url = $"https://{host}/{category.ToLowerInvariant()}/{fileName}",
            TargetPath = Path.Combine(downloadsRoot, category, fileName),
            Category = category
        };

        var runningRow = MakeRow("nebula-os-2026.1-desktop-amd64.iso", "mirrors.example.net", "Compressed");
        runningRow.Connections = 8;
        runningRow.NoteProgress(3_221_225_472, 8_589_934_592);
        runningRow.State = DownloadState.Running;

        var paused1 = MakeRow("aurora-falls-2160p-hdr.mkv", "media.example.org", "Video");
        paused1.NoteProgress(2_445_554_378, 3_919_157_657);
        paused1.ManualPause = true;
        paused1.State = DownloadState.Paused;

        var paused2 = MakeRow("wallpapers-4k-collection.7z", "assets.example.net", "Compressed");
        paused2.NoteProgress(432_168_501, 1_033_895_936);
        paused2.ManualPause = true;
        paused2.State = DownloadState.Paused;

        var paused3 = MakeRow("documentary-raw-footage.mov", "media.example.org", "Video");
        paused3.NoteProgress(1_331_439_862, 13_314_398_618);
        paused3.ManualPause = true;
        paused3.State = DownloadState.Paused;

        DownloadRow MakeCompleted(string fileName, string host, string category, long totalBytes, TimeSpan ago, double activeMs)
        {
            var row = MakeRow(fileName, host, category);
            row.NoteProgress(totalBytes, totalBytes);
            row.SetTerminated(DownloadState.Completed);
            var completedUtc = now - ago;
            row.RestoreTiming(completedUtc - TimeSpan.FromMilliseconds(activeMs), completedUtc, activeMs);
            row.RefreshUi();
            return row;
        }

        DownloadRow MakeQueued(string fileName, string host, string category, long totalBytes)
        {
            var row = MakeRow(fileName, host, category);
            row.NoteProgress(0, totalBytes);
            row.State = DownloadState.Queued;
            return row;
        }

        var cancelled = MakeRow("podcast-season-03.zip", "audio.example.org", "Compressed");
        cancelled.NoteProgress(0, 450_887_680);
        cancelled.SetTerminated(DownloadState.Cancelled);

        var rows = new[]
        {
            runningRow,
            paused1,
            paused2,
            paused3,
            MakeCompleted("midnight-sessions-flac.tar", "audio.example.org", "Music", 1_385_126_953, TimeSpan.FromMinutes(42.5), 48_000),
            MakeCompleted("field-notes-2026.pdf", "docs.example.org", "Documents", 14_050_918, TimeSpan.FromHours(2.1), 1_400),
            MakeCompleted("studio-toolkit-4.2.1.msi", "software.example.com", "Programs", 342_884_352, TimeSpan.FromHours(5.1), 18_500),
            MakeCompleted("photo-library-export.zip", "files.example.com", "Compressed", 2_254_857_830, TimeSpan.FromHours(7.1), 95_000),
            MakeQueued("open-source-fonts.zip", "files.example.com", "Compressed", 61_551_411),
            MakeQueued("conference-talk-1080p.mp4", "media.example.org", "Video", 851_443_712),
            MakeQueued("dataset-weather-2025.csv", "data.example.org", "Documents", 255_852_544),
            cancelled,
            MakeCompleted("linux-firmware-update.tar.gz", "mirrors.example.net", "Compressed", 288_358_400, TimeSpan.FromDays(1.1), 14_200),
            MakeCompleted("brand-guidelines.pdf", "docs.example.org", "Documents", 9_332_326, TimeSpan.FromDays(2.1), 900)
        };

        foreach (var row in rows)
        {
            _manager.Rows.Add(row);
        }

        await Task.Delay(1200);
        runningRow.NoteProgress(3_255_000_000, 8_589_934_592);
        runningRow.RefreshUi();

        RebuildTree();
        Downloads.SelectedItem = runningRow;
        var seededRunning = rows.Count(r => r.State == DownloadState.Running);
        var seededQueued = rows.Count(r => r.State == DownloadState.Queued);
        StatusLine.Text = Strings.Format("status-running-queued", seededRunning, seededQueued);

        if (EngineStatusText is not null)
        {
            var emeraldBrush = ThemeManager.GetBrush("EmeraldBrush");
            EngineStatusText.Text = "ONLINE";
            EngineStatusText.Foreground = emeraldBrush;
            if (EngineStatusDotOuter is not null) EngineStatusDotOuter.Fill = emeraldBrush;
            if (EngineStatusDotInner is not null) EngineStatusDotInner.Fill = emeraldBrush;
        }
        if (BandwidthStateText is not null)
        {
            BandwidthStateText.Text = "ACTIVE";
        }

        WindowState = WindowState.Normal;
        Width = 1280;
        Height = 960;
        Left = -20000;
        Top = -20000;
        UpdateLayout();
        UpdateHeaderResponsiveLayout(ActualWidth > 0 ? ActualWidth : Width);

        await Dispatcher.Yield(DispatcherPriority.Render);
        await Task.Delay(150);
        UpdateLayout();

        var shotDir = Path.GetDirectoryName(shot);
        if (!string.IsNullOrEmpty(shotDir)) Directory.CreateDirectory(shotDir);
        CaptureDialog(this, shot);

        var prodRoot = Gannet.Core.Engine.ProfileRoot.ProductionRoot;
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var userDownloads = string.IsNullOrWhiteSpace(userProfile)
            ? string.Empty
            : Path.Combine(userProfile, "Downloads");

        static bool ContainsSensitivePath(string? text, string prodRoot, string userDownloads)
        {
            if (string.IsNullOrEmpty(text)) return false;
            if (!string.IsNullOrWhiteSpace(prodRoot)
                && text.Contains(prodRoot, StringComparison.OrdinalIgnoreCase))
                return true;
            if (!string.IsNullOrWhiteSpace(userDownloads)
                && text.Contains(userDownloads, StringComparison.OrdinalIgnoreCase))
                return true;
            return false;
        }

        var pathLeak = _manager.Rows.Any(r =>
            ContainsSensitivePath(r.FileNameText, prodRoot, userDownloads) ||
            ContainsSensitivePath(r.HostText, prodRoot, userDownloads) ||
            ContainsSensitivePath(r.CategoryLabel, prodRoot, userDownloads) ||
            ContainsSensitivePath(r.IdentityMetaText, prodRoot, userDownloads) ||
            ContainsSensitivePath(r.SavePathText, prodRoot, userDownloads) ||
            ContainsSensitivePath(r.FileTooltipText, prodRoot, userDownloads) ||
            ContainsSensitivePath(r.TimelineText, prodRoot, userDownloads) ||
            ContainsSensitivePath(r.TelemetryPrimaryText, prodRoot, userDownloads) ||
            ContainsSensitivePath(r.TelemetrySecondaryText, prodRoot, userDownloads) ||
            ContainsSensitivePath(r.StatusText, prodRoot, userDownloads) ||
            ContainsSensitivePath(r.StateLabel, prodRoot, userDownloads));

        var shotExists = File.Exists(shot);
        var shotBytes = shotExists ? new FileInfo(shot).Length : 0L;
        var runningCount = _manager.Rows.Count(r => r.State == DownloadState.Running);
        var pausedCount = _manager.Rows.Count(r => r.State == DownloadState.Paused);
        var completedCount = _manager.Rows.Count(r => r.State == DownloadState.Completed);
        var queuedCount = _manager.Rows.Count(r => r.State == DownloadState.Queued);
        var cancelledCount = _manager.Rows.Count(r => r.State == DownloadState.Cancelled);
        var hosts = _manager.Rows.Select(r => r.HostText).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var passed = shotExists && shotBytes > 0
            && _manager.Rows.Count == 14
            && runningCount == 1
            && pausedCount == 3
            && completedCount == 6
            && queuedCount == 3
            && cancelledCount == 1
            && !pathLeak;

        var reportDir = Path.GetDirectoryName(report);
        if (!string.IsNullOrEmpty(reportDir)) Directory.CreateDirectory(reportDir);
        SmokeWrite(report, new[]
        {
            $"SHOT={shotExists}",
            $"SHOT_BYTES={shotBytes}",
            $"WIDTH={ActualWidth.ToString("F0", System.Globalization.CultureInfo.InvariantCulture)}",
            $"HEIGHT={ActualHeight.ToString("F0", System.Globalization.CultureInfo.InvariantCulture)}",
            $"ROWS={_manager.Rows.Count}",
            $"RUNNING={runningCount}",
            $"PAUSED={pausedCount}",
            $"COMPLETED={completedCount}",
            $"QUEUED={queuedCount}",
            $"CANCELLED={cancelledCount}",
            $"HOSTS={string.Join(",", hosts)}",
            $"PATH_LEAK={(pathLeak ? "true" : "false")}",
            $"RESULT={(passed ? "pass" : "error")}"
        });

        _bypassCloseToTray = true;
        _bypassExitPrompt = true;
        Close();
    }

    // Walks up from the build output to the checkout that owns the sources.
    // The literal scan is a developer smoke, so a missing checkout is a clear
    // reported failure rather than a silent pass.
    private static string? FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "src", "Gannet.Shell", "MainWindow.xaml")))
                return directory.FullName;
            directory = directory.Parent;
        }
        return null;
    }

    private void OnExit(object sender, RoutedEventArgs e) => QuitApp(force: false);

    private static void SmokeWrite(string report, IEnumerable<string> lines)
    {
        try { File.WriteAllLines(report, lines.ToArray()); } catch { }
    }

    private static void SmokeAppend(string report, IEnumerable<string> lines)
    {
        try { File.AppendAllLines(report, lines.ToArray()); } catch { }
    }

    // --- UI mode smoke hook ---------------------------------------------------
    // Walks both modes through the shipped SetUiMode handler and records
    // REAL control Visibility, so the toggle wiring is proven without a UI
    // automation run. TEST-MODE-ONLY because each step persists the mode.
    internal void AutoSmokeUiMode(string report)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            if (!Gannet.Core.Engine.ProfileRoot.TestModeEnabled)
            {
                SmokeWrite(report, new[] { "SKIPPED=test-mode-required" });
                return;
            }

            var original = _uiMode;
            var lines = new List<string>();
            foreach (var mode in new[]
                     {
                         DownloadUiMode.Normal, DownloadUiMode.Torrent,
                         DownloadUiMode.Normal
                     })
            {
                SetUiMode(mode);
                lines.Add($"MODE={UiModePolicy.Serialize(mode)}");
                lines.Add("TORRENT_ONLY=" + string.Join("|", new[]
                {
                    Vis(ToolbarSeedingButton), Vis(ToolbarCapsButton), Vis(SchedPanelButton),
                    Vis(StatusBarAlternateSpeedToggle), Vis(MenuSeedExistingTorrent),
                    Vis(MenuTorrentDoctor), Vis(MenuVpn)
                }));
                lines.Add("NORMAL_ONLY=" + string.Join("|", new[]
                {
                    Vis(ToolbarGrabberButton), Vis(MenuSiteGrabber), Vis(MenuAddBatch),
                    Vis(MenuVariantPicker), Vis(MenuAudioExtract)
                }));
                lines.Add("SHARED=" + string.Join("|", new[]
                {
                    Vis(ToolbarResumeButton), Vis(ToolbarImportButton), Vis(ToolbarExportButton),
                    Vis(ToolbarSettingsButton), Vis(SearchBox), Vis(Downloads),
                    Vis(CategoryView), Vis(QueueView)
                }));
                lines.Add($"RADIO={UiModeNormalRadio.IsChecked}|{UiModeTorrentRadio.IsChecked}");
                lines.Add($"MENU={UiModeMenuNormal.IsChecked}|{UiModeMenuTorrent.IsChecked}");
                lines.Add($"ADVANCED_MENU={Vis(MenuAdvancedPanels)}");
                lines.Add($"TOOLS={_toolCards.Count(p => p.Card.Visibility == Visibility.Visible)}/{_toolCards.Count}");
                lines.Add($"PERSISTED={_settings.UiMode}|RELOADED={AppSettings.Load().UiMode}");
            }

            // Torrent tools page: search filter, empty result and the mode exit.
            SetUiMode(DownloadUiMode.Torrent);
            ShowTools(true);
            var total = _toolCards.Count;
            var visibleHeadings = _toolGroups.Count(g => g.Heading.Visibility == Visibility.Visible);
            lines.Add($"TOOLS_VIEW={Vis(ToolsView)}|BUTTON={Vis(ToolsButton)}|MENU={Vis(MenuTorrentTools)}|TAG={ToolsButton.Tag}");
            lines.Add($"TOOLS_ALL={_toolCards.Count(p => p.Card.Visibility == Visibility.Visible)}/{total}|HEADINGS={visibleHeadings}/{_toolGroups.Count}");
            ToolsSearchBox.Text = "vpn";
            lines.Add($"SEARCH_VPN={_toolCards.Count(p => p.Card.Visibility == Visibility.Visible)}/{total}"
                + $"|HEADINGS={_toolGroups.Count(g => g.Heading.Visibility == Visibility.Visible)}|EMPTY={Vis(ToolsEmptyText)}");
            ToolsSearchBox.Text = "zzzz";
            lines.Add($"SEARCH_NONE={_toolCards.Count(p => p.Card.Visibility == Visibility.Visible)}/{total}"
                + $"|HEADINGS={_toolGroups.Count(g => g.Heading.Visibility == Visibility.Visible)}|EMPTY={Vis(ToolsEmptyText)}");
            ToolsSearchBox.Text = "Vpn Guard";
            lines.Add($"SEARCH_TITLE_CASE={_toolCards.Count(p => p.Card.Visibility == Visibility.Visible)}/{total}");
            ToolsSearchBox.Text = string.Empty;
            lines.Add($"SEARCH_CLEARED={_toolCards.Count(p => p.Card.Visibility == Visibility.Visible)}/{total}|EMPTY={Vis(ToolsEmptyText)}");
            ShowTools(false);
            ShowTools(true);
            lines.Add($"REOPEN_FILTER={ToolsSearchBox.Text.Length}|VIEW={Vis(ToolsView)}");

            // The right-click list and the count badge follow the same filter.
            ToolsSearchBox.Text = "vpn";
            var menuHeaders = ToolsScroll.ContextMenu is { } menu
                ? menu.Items.OfType<MenuItem>()
                    .Select(m => m.Header?.ToString() ?? string.Empty).ToList()
                : new List<string>();
            lines.Add($"MENU_FILTER={menuHeaders.Count}"
                + $"|VPN={menuHeaders.Any(h => h.Contains("VPN Guard"))}"
                + $"|DOCTOR={menuHeaders.Any(h => h.Contains("Torrent Doctor"))}"
                + $"|BADGE={Vis(ToolsResultBadge)}|COUNT={ToolsResultCount.Text}");
            ToolsSearchBox.Text = string.Empty;
            lines.Add($"MENU_ALL={ToolsScroll.ContextMenu?.Items.Count ?? -1}|BADGE_CLEARED={Vis(ToolsResultBadge)}");

            // One window per tool: a second open focuses instead of stacking.
            OpenTool("vpn-guard");
            OpenTool("vpn-guard");
            lines.Add($"PANEL_SINGLE={Application.Current.Windows.OfType<Gannet.Shell.Views.VpnPanel>().Count()}");
            foreach (var panel in Application.Current.Windows.OfType<Gannet.Shell.Views.VpnPanel>().ToList())
                panel.Close();
            lines.Add($"PANEL_CLOSED={Application.Current.Windows.OfType<Gannet.Shell.Views.VpnPanel>().Count()}");

            SetUiMode(DownloadUiMode.Normal);
            lines.Add($"MODE_EXIT=VIEW:{Vis(ToolsView)}|BUTTON:{Vis(ToolsButton)}|MENU:{Vis(MenuTorrentTools)}|TAG:{ToolsButton.Tag ?? "null"}");

            // Torrent-only F-keys must explain themselves instead of opening a
            // panel Normal mode says is hidden.
            SmokeKey(System.Windows.Input.Key.F12);
            lines.Add($"GUARD_F12={StatusLine.Text.Contains("Torrent-mode", StringComparison.Ordinal)}");

            // List shortcuts must be inert while another view covers the list.
            SetUiMode(DownloadUiMode.Torrent);
            ShowTools(true);
            lines.Add($"GUARD_LISTVIEW_PAGE={IsDownloadListView}");
            if (_manager.Rows.Count > 0)
            {
                Downloads.SelectedIndex = 0;
                var rowsBefore = _manager.Rows.Count;
                SmokeKey(System.Windows.Input.Key.Delete);
                lines.Add($"GUARD_DELETE={_manager.Rows.Count == rowsBefore}|SELECTED={Downloads.SelectedItem is DownloadRow}");
            }
            else
            {
                lines.Add("GUARD_DELETE=skipped-no-rows");
            }
            SmokeKey(System.Windows.Input.Key.Escape);
            lines.Add($"GUARD_ESC_PAGE={Vis(ToolsView)}");
            ToggleScheduleView();
            lines.Add($"SCHEDULE_OPEN={Vis(ScheduleView)}|LISTVIEW={IsDownloadListView}");
            SmokeKey(System.Windows.Input.Key.Escape);
            lines.Add($"GUARD_ESC_SCHEDULE={Vis(ScheduleView)}");
            lines.Add($"GUARD_LISTVIEW_LIST={IsDownloadListView}");
            ShowTools(false);

            // With the rail collapsed the pill disappears; the footer chip must
            // take over so the mode stays visible and switchable.
            var railWidth = CategoryColumn.Width.Value;
            CategoryColumn.Width = new GridLength(0);
            SyncStatusModeChip();
            lines.Add($"MODE_CHIP={Vis(StatusModeButton)}|TEXT={StatusModeButton.Content}");
            CategoryColumn.Width = new GridLength(railWidth > 0 ? railWidth : 248);
            SyncStatusModeChip();
            lines.Add($"MODE_CHIP_RAIL={Vis(StatusModeButton)}");
            SmokeWrite(report, lines);
            SetUiMode(original);
            Close();
        }));
    }

    private static string Vis(FrameworkElement element) => element.Visibility.ToString();

    // Test-mode only: runs the real window key handler so the view/mode guards
    // are verified through the shipped code path rather than by inspection.
    private void SmokeKey(System.Windows.Input.Key key)
    {
        var source = PresentationSource.FromVisual(this);
        if (source is null) return;
        // Simulate focus being on the page/list, not inside a text box: the
        // text boxes handle their own Esc and edit keys before the window does.
        System.Windows.Input.Keyboard.ClearFocus();
        var args = new System.Windows.Input.KeyEventArgs(
            System.Windows.Input.Keyboard.PrimaryDevice, source, 0, key)
        {
            RoutedEvent = System.Windows.Input.Keyboard.KeyDownEvent
        };
        OnWindowKeyDown(this, args);
    }

    // --- Tray smoke hook -----------------------------------------------------
    // TRAY/C2T lines land once; with --smoke-tray-close the window then hides
    // to tray (setting persisted through the real menu-handler code path) and
    // the CLOSE_ lines land after the dispatcher proves still running.
    internal void AutoSmokeTray(string report, bool closeWindow)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            SmokeWrite(report, new[]
            {
                $"TRAY={_tray?.Visible == true}",
                $"C2T={_settings.CloseToTray}",
                $"DROP_Init={_settings.DropTargetVisible}"
            });
            if (!closeWindow) return;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                if (_settings.CloseToTray) _tray?.PerformCloseToTrayToggle();
                _tray?.PerformCloseToTrayToggle();
                Close();
            };
            timer.Start();
            var watch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            watch.Tick += (_, _) =>
            {
                watch.Stop();
                SmokeAppend(report, new[]
                {
                    $"CLOSE_ISVISIBLE={IsVisible}",
                    $"HIDDEN_TO_TRAY={_windowHiddenToTray}",
                    $"C2T_after={_settings.CloseToTray}"
                });
            };
            watch.Start();
        }));
    }

    // --- Drop-basket smoke hook ----------------------------------------------
    internal void AutoSmokeDropTarget(string report, string dropUrl)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            ToggleDropTarget(true);
            SmokeWrite(report, new[]
            {
                $"DROP=visible vis={_dropTarget?.IsVisible == true}"
            });
            var t2 = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            t2.Tick += (_, _) =>
            {
                t2.Stop();
                _dropTarget?.SimulateDrop(dropUrl, smokeAutoStart: true);
                var t3 = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
                t3.Tick += (_, _) =>
                {
                    t3.Stop();
                    var row = _manager.Rows.FirstOrDefault(r =>
                        r.FileNameText.Contains("drbasket", StringComparison.OrdinalIgnoreCase));
                    SmokeAppend(report, new[]
                    {
                        $"DROP_OFFERED={dropUrl}",
                        $"ROW_ADDED={row is not null}",
                        $"ROW_STATE={(int)(row?.State ?? DownloadState.Error)}",
                        $"STORED_VISIBLE={_settings.DropTargetVisible}"
                    });
                };
                t3.Start();
            };
            t2.Start();
        };
        timer.Start();
    }

    // --- Named-queue smoke hook ----------------------------------------------
    // Preseeded rows move into the named lane (persisted immediately), both
    // enqueue behind MaxConcurrentDownloads=1 (one runs, one stays queued),
    // the queue pause holds both, the queue resume finishes both, and the
    // final lines report row/store/menu introspection.
    internal void AutoSmokeQueues(string report, string queueName)
    {
        EnsureQueue(queueName);
        var rows = _manager.Rows.ToList();
        var initial = new List<string>();
        _manager.SetQueue(rows, queueName);
        initial.Add($"MOVED={rows.Count}");
        initial.Add($"QROWALL={string.Join("|", rows.Select(r => r.Queue))}");
        var store = DownloadStore.Load();
        initial.Add($"STORE_Q={string.Join("|", store.Select(d => d.Queue))}");
        initial.Add($"STATE_START={string.Join("|", rows.Select(r => (int)r.State))}");
        // Resume (not raw Enqueue): the user path qualifies the journal first —
        // a planted junk journal is deleted and fresh-probes against the harness.
        foreach (var row in rows) _manager.Resume(row);
        SmokeWrite(report, initial);

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        var tick = 0;
        timer.Tick += (_, _) =>
        {
            tick++;
            if (tick == 1)
            {
                var paused = _manager.PauseQueue(queueName);
                SmokeAppend(report, new[]
                {
                    $"PAUSE_RUNNING={paused.running}",
                    $"PAUSE_QUEUED={paused.queued}",
                    $"STATE_PAUSEQ={string.Join("|", _manager.Rows.Select(r => (int)r.State))}"
                });
                timer.Interval = TimeSpan.FromSeconds(2.5);
            }
            else if (tick == 2)
            {
                var resumed = _manager.ResumeQueue(queueName);
                SmokeAppend(report, new[] { $"RESUMED={resumed}" });
                timer.Interval = TimeSpan.FromSeconds(30);
            }
            else
            {
                timer.Stop();
                var store2 = DownloadStore.Load();
                SmokeAppend(report, new[]
                {
                    $"STATE_FINAL={string.Join("|", _manager.Rows.Select(r => (int)r.State))}",
                    $"ERR={string.Join("|", _manager.Rows.Select(r => r.ErrorMessage ?? "-"))}",
                    $"FILE_ALL={string.Join("|", rows.Select(r => File.Exists(r.TargetPath)))}",
                    $"STORE_FINAL={string.Join("|", store2.Select(d => $"{d.Queue}:{(int)d.State}"))}",
                    $"MENU={string.Join("|", KnownQueues())}"
                });
            }
        };
        timer.Start();
    }

    // --- Search smoke hook ----------------------------------------------------
    // Drives the real TextBox text-change path for one search term, then the
    // real Escape-clear path, reporting visible counts and identities.
    internal void AutoSmokeSearch(string report, string text)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.0) };
        var tick = 0;
        timer.Tick += (_, _) =>
        {
            tick++;
            if (tick == 1)
            {
                SearchBox.Text = text;
                SmokeWrite(report, new[]
                {
                    $"TERMS={text}",
                    $"VISIBLE={_view.Cast<DownloadRow>().Count()}",
                    $"WHO={string.Join("|", _view.Cast<DownloadRow>().Select(r => r.FileNameText))}"
                });
                timer.Interval = TimeSpan.FromSeconds(1.0);
            }
            else
            {
                timer.Stop();
                SearchBox.Text = "";
                SmokeAppend(report, new[]
                {
                    $"VISIBLE_CLEAR={_view.Cast<DownloadRow>().Count()}",
                    $"WHO_CLEAR={string.Join("|", _view.Cast<DownloadRow>().Select(r => r.FileNameText))}"
                });
            }
        };
        timer.Start();
    }

    private void OnMenuResumeAll(object sender, RoutedEventArgs e) => AutoResumeRows();

    private void OnStopAll(object sender, RoutedEventArgs e)
    {
        var running = _manager.Rows.Where(r => r.State == DownloadState.Running).ToList();
        foreach (var r in running) _manager.Pause(r);
        var scheduled = _manager.Rows.Count(r => r.ScheduledStartUtc is not null);
        if (scheduled > 0)
            ShowToast(Strings.Format("stop-all-scheduled-still-start-format", scheduled), "\u23F0");
    }

    private void OnDeleteCompleted(object sender, RoutedEventArgs e)
    {
        var done = _manager.Rows.Where(r => r.State == DownloadState.Completed).ToList();
        if (done.Count == 0) return;
        var snapshot = done.ToList();
        foreach (var r in done) RemoveRow(r, Gannet.Core.Engine.RowDeleteCleanupMode.NeitherKeepAllFiles);
        StatusLine.Text = $"Cleared {done.Count} completed download(s) from the list. Files were kept.";
        ShowUndoToast($"Cleared {done.Count} completed download(s)", "✓", () => RestoreRows(snapshot));
    }

    private void OnScheduler(object sender, RoutedEventArgs e) => ToggleScheduleView();

    private void OnStartQueue(object sender, RoutedEventArgs e) => StartQueueNow(SelectedQueueLane());

    private void OnStopQueue(object sender, RoutedEventArgs e) => StopQueueNow(SelectedQueueLane(), manual: true);

    private void OnTellAFriend(object sender, RoutedEventArgs e)
    {
        var prompt = new ConfirmPromptDialog(
            "Tell a Friend",
            "Share Gannet with friends and colleagues",
            "Gannet — Dives fast. Brings it back. A modern, high-speed, and open-source download manager designed for maximum performance, smart queueing, and multi-stream acceleration.\n\nProject link: https://github.com/gannet",
            confirmText: "Copy Link",
            cancelText: "Close",
            icon: "info"
        ) { Owner = this };

        if (prompt.ShowDialog() == true)
        {
            try { Clipboard.SetText("https://github.com/gannet"); ShowToast("Copied Gannet link to clipboard", "📋"); } catch { }
        }
    }

    private void OnToggleCategories(object sender, RoutedEventArgs e)
    {
        var show = sender is MenuItem item
            ? item.IsChecked
            : CategoryColumn.Width.Value <= 0;
        CategoryColumn.Width = new GridLength(show ? 248 : 0);
        SyncStatusModeChip();
    }

    private void OnRefreshView(object sender, RoutedEventArgs e) => RefreshFilteredView();

    private void OnRegistrationInfo(object sender, RoutedEventArgs e)
    {
        var prompt = new ConfirmPromptDialog(
            "Registration Status",
            "Gannet 1.0 — Free and Open-Source Software",
            "Dives fast. Brings it back.\nLicense: MIT / Apache 2.0\nStatus: Registered, Unrestricted & Active\nNo license key or serial code required.",
            confirmText: "OK",
            cancelText: null,
            icon: "info"
        ) { Owner = this };
        prompt.ShowDialog();
    }

    // --- Appearance smoke hook ------------------------------------------------
    // Seeds the dialog fields as if the operator picked them, runs the same
    // Commit the OK handler uses, then reports the applied surface state.
    internal void AutoSmokeAppearance(string report, string family, double size, string theme)
    {
        var dialog = new AppearanceDialog(_settings);
        dialog.SmokeFill(family, size, theme);
        if (!dialog.Commit(_settings))
        {
            SmokeWrite(report, new[] { "COMMIT=false" });
            return;
        }
        _settings.Save();
        ApplyAppearance();
        var winColor = (System.Windows.Media.Color)Background.GetValue(System.Windows.Media.SolidColorBrush.ColorProperty);
        var listColor = ((System.Windows.Media.SolidColorBrush)Downloads.Background).Color;
        SmokeWrite(report, new[]
        {
            $"FONT={Downloads.FontFamily.Source}",
            $"SIZE={Downloads.FontSize}",
            $"THEME={theme}",
            $"WINBG={winColor}",
            $"LISTBG={listColor}",
            $"STATUSFG={((System.Windows.Media.SolidColorBrush)StatusLine.Foreground).Color}"
        });
    }

    internal void AutoSmokeSettings(string report, bool? autoStart, bool? clipboard,
        bool? showStart = null, bool? queueOnly = null, string? captureTypes = null,
        string? excludedSites = null, string? excludedAddresses = null,
        int? mediaMinSize = null, bool? mediaAllowTs = null,
        string? quotaWindow = null, string? connectionProfile = null,
        bool? useSystemProxy = null, bool? categoryDirMemory = null,
        string? forceCaptureKey = null, string? preventCaptureKey = null, string? tempDirectory = null)
    {
        var before = StartupRegistration.IsEnabled();
        var dialog = new SettingsDialog(_settings,
            engineRestart: () => _manager.RestartTorrentEngineAsync("user-confirmed restart from Settings"),
                countRunningTorrentsKeepingValue: () => _manager.CountRunningTorrentsKeepingValue()) { Owner = this };
        dialog.Show();
        dialog.UpdateLayout();
        dialog.SmokeFill(autoStart ?? dialog.AutoStartWithWindows, clipboard ?? dialog.ClipboardMonitoring,
            showStart, queueOnly, captureTypes, excludedSites, excludedAddresses,
            mediaMinSize, mediaAllowTs, quotaWindow, connectionProfile, useSystemProxy, categoryDirMemory,
            null, forceCaptureKey, preventCaptureKey, tempDirectory);
        // M35 evidence: when file-type policy fields are exercised, capture the
        // File Types & Rules section rather than General & Startup.
        if (captureTypes is not null || excludedSites is not null || excludedAddresses is not null)
            dialog.SelectSection(2);
        // Media panel policy lives in Browser Integration.
        if (mediaMinSize.HasValue || mediaAllowTs.HasValue)
            dialog.SelectSection(1);
        // Connection profile, quota window and the proxy routing live in
        // Network & Proxy, so the captured PNG shows the evidence in place.
        if (quotaWindow is not null || connectionProfile is not null ||
            useSystemProxy.HasValue)
            dialog.SelectSection(4);
        dialog.UpdateLayout();

        var shot = Path.Combine(Path.GetDirectoryName(report) ?? Path.GetTempPath(), "settings.png");
        CaptureDialog(dialog, shot);

        var commit = dialog.SmokeCommit();
        var rules = dialog.GetCaptureRuleSet();
        var lines = new List<string>
        {
            $"SETTINGS_DIALOG=width={dialog.ActualWidth:0} height={dialog.ActualHeight:0} section={dialog.SelectedSectionIndex}",
            $"AUTOSTART_BEFORE={before}",
            $"AUTOSTART_UI={dialog.AutoStartWithWindows}",
            $"CLIPBOARD_UI={dialog.ClipboardMonitoring}",
            $"SHOWSTART_UI={dialog.ShowStartDialog}",
            $"QUEUEONLY_UI={dialog.AddToQueueOnly}",
            $"MANUAL_UA_UI={dialog.ManualUserAgent}",
            $"DUPLICATE_UI={dialog.DuplicateLinkPolicy}",
            $"CAPTURE_TYPES_UI={string.Join(",", rules.FileTypes)}",
            $"EXCLUDED_SITES_UI={string.Join(",", rules.ExcludedSites)}",
            $"EXCLUDED_ADDRESSES_UI={string.Join(",", rules.ExcludedAddresses)}",
            $"MEDIA_MIN_UI={dialog.MediaPanelMinSizeMb}",
            $"MEDIA_TS_UI={dialog.MediaPanelAllowTs}",
            $"SOUND_EVENT_ROWS={dialog.WorkingSounds.Count}",
            $"SOUND_EVENT_IDS={string.Join("|", dialog.WorkingSounds.Select(s => s.EventId))}",
            $"CONNECTION_PROFILE_UI={dialog.ConnectionProfile}",
            $"QUOTA_WINDOW_UI={dialog.QuotaWindow}",
            $"USE_SYSTEM_PROXY_UI={dialog.UseSystemProxy}",
            $"CATEGORY_DIR_MEMORY_UI={dialog.CategoryDirMemory}",
            $"KEYS_UI={dialog.ForceCaptureKey},{dialog.PreventCaptureKey}",
            $"TEMP_UI={dialog.TempDirectory}",
            $"PROXY_HTTP_UI={dialog.ProxyProfileHttp}",
            $"PROXY_HTTPS_UI={dialog.ProxyProfileHttps}",
            $"PROXY_FTP_UI={dialog.ProxyProfileFtp}",
            $"PROXY_SOCKS_UI={dialog.ProxyProfileSocks}",
            $"COMMIT={commit}",
            $"AUTOSTART_REG={StartupRegistration.IsEnabled()}",
            $"SHOT={File.Exists(shot)}"
        };
        if (commit)
        {
            ApplySettings(dialog);
            lines.Add($"AUTOSTART_SAVED={_settings.AutoStartWithWindows}");
            lines.Add($"CLIPBOARD_SAVED={_settings.ClipboardMonitoring}");
            lines.Add($"SHOWSTART_SAVED={_settings.ShowStartDialog}");
            lines.Add($"QUEUEONLY_SAVED={_settings.AddToQueueOnly}");
            lines.Add($"MANUAL_UA_SAVED={_settings.ManualUserAgent}");
            lines.Add($"DUPLICATE_SAVED={_settings.DuplicateLinkPolicy}");
            lines.Add($"CAPTURE_TYPES_SAVED={string.Join(",", _settings.CaptureRules.FileTypes)}");
            lines.Add($"EXCLUDED_SITES_SAVED={string.Join(",", _settings.CaptureRules.ExcludedSites)}");
            lines.Add($"EXCLUDED_ADDRESSES_SAVED={string.Join(",", _settings.CaptureRules.ExcludedAddresses)}");
            lines.Add($"MEDIA_MIN_SAVED={_settings.MediaPanelMinSizeMb}");
            lines.Add($"MEDIA_TS_SAVED={_settings.MediaPanelAllowTs}");
            lines.Add($"CONNECTION_PROFILE_SAVED={_settings.ConnectionProfile}");
            lines.Add($"QUOTA_WINDOW_SAVED={_settings.QuotaWindow}");
            lines.Add($"USE_SYSTEM_PROXY_SAVED={_settings.UseSystemProxy}");
            lines.Add($"CATEGORY_DIR_MEMORY_SAVED={_settings.CategoryDirMemory}");
            lines.Add($"KEYS_SAVED={_settings.ForceCaptureKey},{_settings.PreventCaptureKey}");
            lines.Add($"TEMP_SAVED={_settings.TempDirectory}");
            lines.Add($"TEMP_EFFECTIVE={DownloadStorage.ResolveTempRoot(_settings.TempDirectory, DownloadStorage.DefaultRoot)}");
            var reloaded = new SettingsDialog(AppSettings.Load()) { Owner = this };
            lines.Add($"KEYS_RELOADED={reloaded.ForceCaptureKey},{reloaded.PreventCaptureKey}");
            lines.Add($"TEMP_RELOADED={reloaded.TempDirectory}");
            reloaded.Close();
            lines.Add($"PROXY_HTTP_SAVED={_settings.ProxyProfileHttp}");
            lines.Add($"PROXY_HTTPS_SAVED={_settings.ProxyProfileHttps}");
            lines.Add($"PROXY_FTP_SAVED={_settings.ProxyProfileFtp}");
            lines.Add($"PROXY_SOCKS_SAVED={_settings.ProxyProfileSocks}");
            lines.Add($"CLIPBOARD_ACTIVE={(Application.Current as App)?.ClipboardMonitoringActive == true}");
        }
        SmokeWrite(report, lines);
        dialog.Close();
    }

    // Options > Browser Integration round-trip through the Save path: toggles
    // the dialog rows, feeds EnabledBrowserIds to the same RegisterTargets call
    // MainWindow makes after OK, proves the HKCU key names the allowed_origins
    // manifest, unchecks everything and proves the key is gone, then restores
    // the exact pre-run registration in a finally block. Also proves the
    // Firefox-shape manifest and key path exist, that IE has no host, and
    // captures the Browser Integration pane.
    internal void AutoSmokeBrowserIntegration(string report)
    {
        var lines = new List<string>();
        var every = BrowserIntegration.Targets(_settings);
        var prior = every.Where(t => t.ExtensionCapable && t.Ready).Select(t => t.Id).ToList();
        var priorValues = every
            .Where(t => t.ExtensionCapable && !string.IsNullOrEmpty(t.HostKeyPath))
            .ToDictionary(t => t.Id, t => BrowserIntegration.ReadKeyValue(t.HostKeyPath));
        lines.Add("PRIOR=" + string.Join(",", prior));
        lines.Add("TARGETS=" + string.Join("|", every.Select(t =>
            $"{t.Id}:{t.Name}:capable={t.ExtensionCapable}:installed={t.Installed}:registered={t.Registered}")));

        var ie = every.FirstOrDefault(t => t.Id == "ie");
        lines.Add("IE_ROW=" + (ie is null ? "<missing>" : ie.Name));
        lines.Add("IE_CAPABLE=" + (ie?.ExtensionCapable ?? true));
        lines.Add("IE_KEYPATH=" + (ie?.HostKeyPath ?? "<missing>"));

        var firefox = every.FirstOrDefault(t => t.Id == "firefox");
        lines.Add("FIREFOX_KEY=" + (firefox?.HostKeyPath ?? ""));
        lines.Add("FIREFOX_MANIFEST=" + (firefox?.ManifestPath ?? ""));
        var opera = every.FirstOrDefault(t => t.Id == "opera");
        lines.Add("OPERA_KEY=" + (opera?.HostKeyPath ?? ""));
        lines.Add("OPERA_MANIFEST=" + (opera?.ManifestPath ?? ""));

        SettingsDialog? dialog = null;
        var passed = true;
        try
        {
            // Dialog evidence: IE is an informational, disabled row; Firefox
            // points at the allowed_extensions manifest; both manifests are
            // written by RegisterTargets below, not assumed to pre-exist.
            dialog = new SettingsDialog(_settings,
                engineRestart: () => _manager.RestartTorrentEngineAsync("user-confirmed restart from Settings"),
                countRunningTorrentsKeepingValue: () => _manager.CountRunningTorrentsKeepingValue()) { Owner = this };
            dialog.Show();
            dialog.SelectSection(1);
            dialog.UpdateLayout();
            var ieRow = dialog.BrowserTargetRows.FirstOrDefault(r => r.Id == "ie");
            var firefoxRow = dialog.BrowserTargetRows.FirstOrDefault(r => r.Id == "firefox");
            lines.Add("DIALOG_ROWS=" + dialog.BrowserTargetRows.Count);
            lines.Add("DIALOG_IE_ROW=" + (ieRow?.Name ?? "<missing>"));
            lines.Add("DIALOG_IE_CANTOGGLE=" + (ieRow?.CanToggle ?? true));
            lines.Add("DIALOG_IE_STATUS=" + (ieRow?.StatusLine ?? ""));
            lines.Add("DIALOG_FIREFOX_INSTALLED=" + (firefoxRow?.Installed ?? false));
            lines.Add("DIALOG_FIREFOX_CANTOGGLE=" + (firefoxRow?.CanToggle ?? true));
            var shot = Path.Combine(Path.GetDirectoryName(report) ?? Path.GetTempPath(),
                "browser-integration.png");
            CaptureDialog(dialog, shot);
            lines.Add("SHOT=" + File.Exists(shot));

            // Second frame: the full browser list including the IE fallback row.
            dialog.ScrollBrowserTargetsIntoView();
            dialog.UpdateLayout();
            var rowsShot = Path.Combine(Path.GetDirectoryName(report) ?? Path.GetTempPath(),
                "browser-integration-browsers.png");
            CaptureDialog(dialog, rowsShot);
            lines.Add("SHOT_BROWSERS=" + File.Exists(rowsShot));

            var chromium = every.FirstOrDefault(t => t.ExtensionCapable && t.Chromium && t.Installed);
            if (chromium is null)
            {
                passed = false;
                lines.Add("NO_CHROMIUM=True");
            }
            else
            {
                lines.Add("BROWSER=" + chromium.Name);
                lines.Add("KEY=" + chromium.HostKeyPath);

                // Save path: exactly one checkbox checked.
                foreach (var row in dialog.BrowserTargetRows)
                    row.Enabled = row.ExtensionCapable && row.Installed && row.Id == chromium.Id;
                var enabledIds = dialog.EnabledBrowserIds.ToList();
                lines.Add("SAVE_ENABLE_IDS=" + string.Join(",", enabledIds));
                lines.Add("ENABLE=" + BrowserIntegration.RegisterTargets(_settings, enabledIds));
                passed &= enabledIds.Count == 1 && enabledIds[0] == chromium.Id;
                passed &= BrowserIntegration.ManifestHasArray(
                    BrowserIntegration.ChromiumManifestPath, "allowed_origins");
                passed &= BrowserIntegration.ManifestHasArray(
                    BrowserIntegration.FirefoxManifestPath, "allowed_extensions");
                lines.Add("FIREFOX_MANIFEST_OK=" + BrowserIntegration.ManifestHasArray(
                    BrowserIntegration.FirefoxManifestPath, "allowed_extensions"));
                lines.Add("CHROMIUM_MANIFEST_OK=" + BrowserIntegration.ManifestHasArray(
                    BrowserIntegration.ChromiumManifestPath, "allowed_origins"));
                var afterEnable = BrowserIntegration.ReadKeyValue(chromium.HostKeyPath);
                lines.Add("KEY_AFTER_ENABLE=" + afterEnable);
                lines.Add("KEY_MATCHES_MANIFEST=" + string.Equals(
                    afterEnable, BrowserIntegration.ChromiumManifestPath, StringComparison.OrdinalIgnoreCase));
                passed &= string.Equals(afterEnable, BrowserIntegration.ChromiumManifestPath,
                    StringComparison.OrdinalIgnoreCase);

                // Save path: everything unchecked.
                foreach (var row in dialog.BrowserTargetRows) row.Enabled = false;
                var disabledIds = dialog.EnabledBrowserIds.ToList();
                lines.Add("SAVE_DISABLE_IDS=" + string.Join(",", disabledIds));
                lines.Add("DISABLE=" + BrowserIntegration.RegisterTargets(_settings, disabledIds));
                passed &= disabledIds.Count == 0;
                var afterDisable = BrowserIntegration.ReadKeyValue(chromium.HostKeyPath);
                lines.Add("KEY_AFTER_DISABLE=" + afterDisable);
                lines.Add("KEY_REMOVED=" + afterDisable.Length.Equals(0));
                passed &= afterDisable.Length == 0;
            }
        }
        catch (Exception ex)
        {
            passed = false;
            lines.Add("ERROR=" + ex.Message);
        }
        finally
        {
            dialog?.Close();
            lines.Add("RESTORE=" + BrowserIntegration.RegisterTargets(_settings, prior));
            var restored = BrowserIntegration.Targets(_settings)
                .Where(t => t.ExtensionCapable && t.Ready)
                .Select(t => t.Id)
                .ToList();
            lines.Add("RESTORED=" + string.Join(",", restored));
            var restoredTargets = BrowserIntegration.Targets(_settings).ToDictionary(t => t.Id);
            var sameIds = restored.Count == prior.Count && !restored.Except(prior).Any();
            var sameValues = restored.All(id =>
                priorValues.TryGetValue(id, out var old) &&
                restoredTargets.TryGetValue(id, out var target) &&
                string.Equals(old, BrowserIntegration.ReadKeyValue(target.HostKeyPath),
                    StringComparison.OrdinalIgnoreCase));
            lines.Add("RESTORED_EXACT=" + (sameIds && sameValues));
            passed &= sameIds && sameValues;
            lines.Add("RESULT=" + (passed ? "pass" : "fail"));
            SmokeWrite(report, lines);
        }
    }

    // Clipboard-offer smoke: the real popup plus the real offer path, driven
    // from a scripted clipboard reader so it never reads or writes the operator
    // clipboard, never opens a modal dialog and never creates a download row.
    internal async System.Threading.Tasks.Task AutoSmokeClipboardPopupAsync(string report)
    {
        var lines = new List<string>();
        var passed = true;
        void Check(string name, bool condition)
        {
            lines.Add($"{name}={condition}");
            passed &= condition;
        }

        var rowsBefore = _manager.Rows.Count;
        var directory = Path.GetDirectoryName(report) ?? Path.GetTempPath();
        var shot = Path.Combine(directory, "clipboard-popup.png");
        try
        {
            // 1. The automatic-capture policy rejects before a popup exists.
            var excluded = _settings.CaptureRules.IsAutomaticCaptureAllowed("https://example.com/page.html");
            Check("SKIP_RULES_REJECT", !excluded);
            var skipAccepted = await OfferClipboardAsync("https://example.com/page.html");
            Check("SKIP_NO_POPUP", ClipboardCapturePopup.Current is null);
            Check("SKIP_RESULT_FALSE", !skipAccepted);
            Check("SKIP_MESSAGE", StatusLine.Text.Contains("skipped by the automatic capture rules", StringComparison.Ordinal));
            lines.Add("SKIP_STATUS=" + StatusLine.Text);
            Check("SKIP_NO_FILEINFO", !IsFileInfoOpen());
            Check("SKIP_NO_ROW", _manager.Rows.Count == rowsBefore);

            // 2. OK/Enter accept and Cancel/Esc reject, through the real
            //    handlers and the real key mapping.
            var okTask = ClipboardCapturePopup.OfferAsync("https://example.com/files/clipboard-ok.zip");
            var okPopup = ClipboardCapturePopup.Current!;
            okPopup.UpdateLayout();
            ClickPopupButton(okPopup, "OkButton");
            Check("POPUP_OK", okTask.IsCompleted && okTask.Result);

            var cancelTask = ClipboardCapturePopup.OfferAsync("https://example.com/files/clipboard-cancel.zip");
            var cancelPopup = ClipboardCapturePopup.Current!;
            cancelPopup.UpdateLayout();
            ClickPopupButton(cancelPopup, "CancelButton");
            Check("POPUP_CANCEL", cancelTask.IsCompleted && !cancelTask.Result);

            var enterTask = ClipboardCapturePopup.OfferAsync("https://example.com/files/clipboard-enter.zip");
            var enterPopup = ClipboardCapturePopup.Current!;
            enterPopup.HandleKey(System.Windows.Input.Key.Enter);
            Check("POPUP_ENTER", enterTask.IsCompleted && enterTask.Result);

            var escTask = ClipboardCapturePopup.OfferAsync("https://example.com/files/clipboard-esc.zip");
            var escPopup = ClipboardCapturePopup.Current!;
            escPopup.UpdateLayout();
            CaptureDialog(escPopup, shot);
            lines.Add("POPUP_SHOT=" + File.Exists(shot));
            var area = SystemParameters.WorkArea;
            var inArea = escPopup.Left >= area.Left - 0.5 && escPopup.Top >= area.Top - 0.5
                         && escPopup.Left + escPopup.ActualWidth <= area.Right + 0.5
                         && escPopup.Top + escPopup.ActualHeight <= area.Bottom + 0.5;
            Check("POPUP_IN_WORKAREA", inArea);
            Check("POPUP_NONACTIVATING", !escPopup.ShowActivated);
            Check("POPUP_TOPMOST", escPopup.Topmost);
            escPopup.HandleKey(System.Windows.Input.Key.Escape);
            Check("POPUP_ESC", escTask.IsCompleted && !escTask.Result);

            // 3. Production offer path: while open there is no File Info dialog
            //    and no row; Cancel leaves neither behind.
            var integrationTask = OfferClipboardAsync("https://example.com/files/clipboard-demo.zip");
            var integrationPopup = ClipboardCapturePopup.Current;
            Check("INTEGRATION_POPUP", integrationPopup is not null);
            Check("NO_FILEINFO_WHILE_OPEN", !IsFileInfoOpen());
            Check("NO_ROW_WHILE_OPEN", _manager.Rows.Count == rowsBefore);
            integrationPopup!.Reject();
            var integrationAccepted = await integrationTask;
            Check("INTEGRATION_CANCEL_REJECTED", !integrationAccepted);
            Check("NO_ROW_AFTER_CANCEL", _manager.Rows.Count == rowsBefore);
            Check("NO_FILEINFO_AFTER_CANCEL", !IsFileInfoOpen());
            lines.Add("STATUS_AFTER_CANCEL=" + StatusLine.Text);

            // 4. Monitor behavior with an injected reader: one offer at a time,
            //    the same text is not offered twice, a different URL is.
            var offers = new List<string>();
            var pending = new System.Threading.Tasks.TaskCompletionSource<bool>(
                System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
            string clip = "https://example.com/files/monitor-one.zip";
            var monitor = new ClipboardMonitor(Dispatcher,
                url => { offers.Add(url); return pending.Task; },
                () => clip);
            var firstTick = monitor.ProcessTextAsync(clip);
            var secondTick = monitor.ProcessTextAsync("https://example.com/files/monitor-two.zip");
            Check("MONITOR_AWAITS", offers.Count == 1 && secondTick.IsCompleted && !secondTick.Result);
            pending.SetResult(false);
            Check("MONITOR_REJECTED", !await firstTick);

            var repeatTick = await monitor.ProcessTextAsync(clip);
            Check("DEDUPE_SAME_TEXT", offers.Count == 1 && !repeatTick);

            pending = new System.Threading.Tasks.TaskCompletionSource<bool>(
                System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
            clip = "https://example.com/files/monitor-three.zip";
            var changedTick = monitor.ProcessTextAsync(clip);
            Check("DEDUPE_NEW_TEXT", offers.Count == 2 && offers[1] == clip);
            pending.SetResult(true);
            Check("DEDUPE_NEW_TEXT_ACCEPTED", await changedTick);
            monitor.Dispose();
        }
        catch (Exception ex)
        {
            passed = false;
            lines.Add("ERROR=" + ex.Message);
        }

        lines.Add("RESULT=" + (passed ? "pass" : "fail"));
        SmokeWrite(report, lines);
    }

    private static bool IsFileInfoOpen() =>
        Application.Current.Windows.OfType<FileInfoDialog>().Any(w => w.IsVisible);

    // Dim/lock the floating basket while any File Info modal is open. The
    // drop target itself remains visible and movable, but it refuses drops
    // until a pending URL choice has been dismissed.
    private void SetBasketIntakeBlocked(bool blocked) =>
        _dropTarget?.SetDropEnabled(!blocked);

    private static void ClickPopupButton(Window popup, string name)
    {
        if (popup.FindName(name) is Button button)
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    // Loads the persisted automatic-capture policy and reports the gate result
    // for each URL. Used by the M35 E2E after the settings dialog has committed;
    // a fresh process proves the policy was written to settings.json.
    internal void AutoSmokeCaptureFilter(string report, string urls)
    {
        var lines = new List<string>
        {
            $"TYPES={string.Join(",", _settings.CaptureRules.FileTypes)}",
            $"SITES={string.Join(",", _settings.CaptureRules.ExcludedSites)}",
            $"ADDRESSES={string.Join(",", _settings.CaptureRules.ExcludedAddresses)}"
        };
        foreach (var url in urls.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            lines.Add($"ALLOWED|{url}|{_settings.CaptureRules.IsAutomaticCaptureAllowed(url)}");
        }
        SmokeWrite(report, lines);
    }

    // Direct browser-capture smoke: settings say "don't show the start dialog",
    // the capture lands through CaptureUrl exactly like a host handoff, and the
    // report shows the resulting row without any modal interaction.
    internal async void AutoSmokeCapture(string report, string url, string? directory, bool queueOnly)
    {
        var lines = new List<string>
        {
            $"MODE={(queueOnly ? "queue" : "start")}",
            $"URL={url}",
            $"DIALOG_SETTING=False",
            $"QUEUE_SETTING={queueOnly}"
        };
        DownloadRow? row = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(directory)) _settings.DefaultDirectory = directory!;
            _settings.ShowStartDialog = false;
            _settings.AddToQueueOnly = queueOnly;
            CaptureUrl(new CaptureItem(url, "", "browser-name.bin", "file"));

            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (DateTime.UtcNow < deadline)
            {
                await System.Threading.Tasks.Task.Delay(150);
                row = _manager.Rows.LastOrDefault();
                if (row is null) continue;
                if (queueOnly ? row.State == DownloadState.Queued : row.State is DownloadState.Completed or DownloadState.Error)
                    break;
            }

            if (row is null)
            {
                lines.Add("ROWS=0");
                lines.Add("RESULT=no-row");
                return;
            }
            lines.Add($"ROWS={_manager.Rows.Count}");
            lines.Add($"STATE={(int)row.State}");
            lines.Add($"ERROR={row.ErrorMessage ?? ""}");
            lines.Add($"TARGET={row.TargetPath}");
            lines.Add($"FILE={File.Exists(row.TargetPath)}");
            lines.Add($"SIZE={(File.Exists(row.TargetPath) ? new FileInfo(row.TargetPath).Length : 0)}");
            lines.Add($"RESULT={(queueOnly
                ? row.State == DownloadState.Queued && !File.Exists(row.TargetPath)
                : row.State == DownloadState.Completed && File.Exists(row.TargetPath))}");
        }
        catch (Exception ex)
        {
            lines.Add("ERROR=" + ex.Message);
        }
        finally
        {
            SmokeWrite(report, lines);
        }
    }

    private static void ClickSmokeButton(FileInfoDialog? dialog, string name)
    {
        if (dialog?.FindName(name) is Button button)
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    internal async void AutoSmokeCapture(string report)
    {
        var lines = new List<string>();
        try
        {
            static FileInfoDialog? VisibleCaptureDialog() =>
                Application.Current?.Windows.OfType<FileInfoDialog>().FirstOrDefault(w => w.IsVisible);
            static int VisibleCaptureCount() =>
                Application.Current?.Windows.OfType<FileInfoDialog>().Count(w => w.IsVisible) ?? 0;

            const string urlA = "https://example.com/g1-a.zip";
            const string urlB = "https://example.com/g1-b.zip";
            const string urlC = "https://example.com/g1-c.zip";
            const string urlD = "https://example.com/g1-d.zip";

            _settings.ShowStartDialog = true;
            _settings.Save();

            CaptureUrl(new CaptureItem(urlA, "", "file.bin", "file"));
            await System.Threading.Tasks.Task.Delay(1500);
            var dialogAfterA = VisibleCaptureCount();
            lines.Add($"DIALOG_AFTER_A={dialogAfterA}");
            var dialog1 = VisibleCaptureDialog();
            lines.Add($"DIALOG_ACTIVE_AFTER_A={dialog1?.IsActive}");
            lines.Add($"DIALOG_TOPMOST_AFTER_A={dialog1?.Topmost}");

            CaptureUrl(new CaptureItem(urlA, "", "file.bin", "file"));
            await System.Threading.Tasks.Task.Delay(800);
            var dialogAfterDup = VisibleCaptureCount();
            lines.Add($"DIALOG_AFTER_DUP={dialogAfterDup}");

            CaptureUrl(new CaptureItem(urlB, "", "file.bin", "file"));
            CaptureUrl(new CaptureItem(urlC, "", "file.bin", "file"));
            await System.Threading.Tasks.Task.Delay(800);
            dialog1 = VisibleCaptureDialog();
            var pending1 = _windows.PendingCaptureCount;
            var queueText1 = dialog1?.CaptureQueueStatusText ?? "";
            var cancelAllVisible1 = dialog1?.CancelAllButtonVisible ?? false;
            lines.Add($"PENDING={pending1}");
            lines.Add($"QUEUE_TEXT={queueText1}");
            lines.Add($"CANCELALL_VISIBLE={cancelAllVisible1}");

            ClickSmokeButton(dialog1, "CancelButton");
            lines.Add("CANCEL_VIA=button");
            await System.Threading.Tasks.Task.Delay(1800);
            var dialogAfterCancel = VisibleCaptureCount();
            var dialog2 = VisibleCaptureDialog();
            var queueText2 = dialog2?.CaptureQueueStatusText ?? "";
            var pending2 = _windows.PendingCaptureCount;
            lines.Add($"DIALOG_AFTER_CANCEL={dialogAfterCancel}");
            lines.Add($"QUEUE_TEXT2={queueText2}");
            lines.Add($"PENDING2={pending2}");

            ClickSmokeButton(dialog2, "CancelAllCapturesButton");
            lines.Add("CANCELALL_VIA=button");
            await System.Threading.Tasks.Task.Delay(1500);
            var dialogAfterCancelAll = VisibleCaptureCount();
            var pendingAfterCancelAll = _windows.PendingCaptureCount;
            lines.Add($"DIALOG_AFTER_CANCELALL={dialogAfterCancelAll}");
            lines.Add($"PENDING_AFTER_CANCELALL={pendingAfterCancelAll}");

            CaptureUrl(new CaptureItem(urlD, "", "file.bin", "file"));
            await System.Threading.Tasks.Task.Delay(1200);
            var dialogAfterD = VisibleCaptureCount();
            lines.Add($"DIALOG_AFTER_D={dialogAfterD}");
            VisibleCaptureDialog()?.RequestCancel();
            await System.Threading.Tasks.Task.Delay(1200);

            var smokeUrls = new[] { urlA, urlB, urlC, urlD };
            var orphanRows = _manager.Rows.Count(r =>
                smokeUrls.Any(u => string.Equals(r.Url, u, StringComparison.OrdinalIgnoreCase)));
            lines.Add($"ORPHAN_ROWS={orphanRows}");

            var ok = dialogAfterA == 1
                && dialogAfterDup == 1
                && pending1 == 2
                && string.Equals(queueText1, "1 of 3", StringComparison.Ordinal)
                && cancelAllVisible1
                && dialogAfterCancel == 1
                && string.Equals(queueText2, "2 of 3", StringComparison.Ordinal)
                && pending2 == 1
                && dialogAfterCancelAll == 0
                && pendingAfterCancelAll == 0
                && dialogAfterD == 1
                && orphanRows == 0;
            lines.Add($"CAPTURE_SMOKE_OK={ok}");
        }
        catch (Exception ex)
        {
            lines.Add($"ERR={ex.GetType().Name}: {ex.Message}");
            lines.Add("CAPTURE_SMOKE_OK=False");
        }
        finally
        {
            SmokeWrite(report, lines);
        }
    }

    internal async void AutoSmokeDuplicate(string report, string policy)
    {
        var action = ParseDuplicatePolicy(policy);
        if (action == DuplicateLinkAction.Ask) action = DuplicateLinkAction.Skip;
        var root = Path.Combine(Path.GetTempPath(), "gannet-dup-smoke");
        var url = "http://127.0.0.1:9/gannet-dup.bin";
        var lines = new List<string> { $"POLICY={policy}", $"ACTION={action}" };
        DownloadRow? seed = null;
        DownloadRow? added = null;
        try
        {
            Directory.CreateDirectory(root);
            foreach (var old in _manager.FindDuplicateLinks(url).ToList()) _manager.RemoveAt(old, allowEmptyStore: true);
            seed = _manager.AddPendingRow(url, root, 2, fileNameOverride: "gannet-dup.bin");
            seed.SetTerminated(DownloadState.Completed);
            File.WriteAllText(seed.TargetPath, "seed");
            var seedPath = seed.TargetPath;
            lines.Add($"SEED_PATH={seedPath}");
            lines.Add($"SEED_FILE_BEFORE={File.Exists(seedPath)}");
            added = await AddDownloadAsync(new AddDownloadRequest(url, root, 1,
                FileNameOverride: "gannet-dup.bin", Deferred: true, ForcedAction: action));
            lines.Add($"ADDED={added is not null}");
            lines.Add($"TARGET={(added?.TargetPath ?? "none")}");
            lines.Add($"SEED_REMAINS={_manager.Rows.Contains(seed)}");
            lines.Add($"SEED_FILE_AFTER={File.Exists(seedPath)}");
            lines.Add($"RENAMED={(added is not null && !string.Equals(added.TargetPath, seedPath, StringComparison.OrdinalIgnoreCase))}");
            lines.Add($"ROWS={_manager.Rows.Count}");
            if (added is not null) lines.Add($"ADD_STATE={(int)added.State}");
        }
        catch (Exception ex)
        {
            lines.Add("ERROR=" + ex.Message);
        }
        finally
        {
            if (added is not null) { try { _manager.RemoveAt(added, allowEmptyStore: true); } catch { } }
            if (seed is not null && _manager.Rows.Contains(seed)) { try { _manager.RemoveAt(seed, allowEmptyStore: true); } catch { } }
            try
            {
                if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            }
            catch { }
        }
        SmokeWrite(report, lines);
    }

    private void OnTipOfDay(object sender, RoutedEventArgs e)
    {
        ShowTipOfDay();
    }

    private void ShowTipOfDay(bool modal = true)
    {
        if (!modal && _tipDialog is { IsLoaded: true })
        {
            _tipDialog.Activate();
            return;
        }
        var dialog = new TipOfTheDayDialog(_settings) { Owner = this };
        if (modal)
        {
            dialog.ShowDialog();
        }
        else
        {
            _tipDialog = dialog;
            dialog.Closed += (_, _) => { if (ReferenceEquals(_tipDialog, dialog)) _tipDialog = null; };
            dialog.Show();
        }
    }

    // WP-M4: the two previously missing UX screens.
    private void OnOpenVideoCapture(object sender, RoutedEventArgs e)
    {
        var core = App.Core;
        if (core is null) { ShowNotice("Gannet is still starting up. Please try again.", "ℹ"); return; }
        var dialog = new Views.VideoCaptureDialog(core.Media, core.Categories,
            core.Formatting, core.Localization, dataRoot: core.Options.DataRootPath)
        { Owner = this };
        dialog.Show();
    }

    private Views.UpdateDialog? _updateDialog;

    internal void OpenUpdatesPage()
    {
        if (_windowHiddenToTray) ShowFromTray();
        if (_updateDialog is not null)
        {
            if (!_updateDialog.IsVisible) _updateDialog.Show();
            _updateDialog.Activate();
            return;
        }
        var core = App.Core;
        if (core is null) { ShowNotice("Gannet is still starting up. Please try again.", "ℹ"); return; }
        _updateDialog = new Views.UpdateDialog(
            core.Updates,
            core.Store,
            core.Localization,
            core.CurrentVersion,
            core.UpdateManifestUri,
            core.Options.DataRootPath,
            activeDownloadsProvider: () => _manager.Rows.Count(r => r.State is DownloadState.Running or DownloadState.Probing),
            saveJournalAsync: () => { Persist(); return Task.CompletedTask; },
            closeApplication: () => { _bypassCloseToTray = true; Close(); })
        { Owner = this };
        _updateDialog.Closed += (_, _) => _updateDialog = null;
        _updateDialog.Show();
    }

    private void OnOpenUpdates(object sender, RoutedEventArgs e) => OpenUpdatesPage();

    private void OnAbout(object sender, RoutedEventArgs e)
    {
        var dialog = new AboutDialog(_settings) { Owner = this };
        dialog.OpenUpdatesRequested += OpenUpdatesPage;
        dialog.ShowDialog();
    }

    private void OnOpenKeyboardShortcuts(object sender, RoutedEventArgs e) => OpenKeyboardShortcuts();

    internal void OpenKeyboardShortcuts()
    {
        var dialog = new KeyboardShortcutsDialog { Owner = this };
        dialog.ShowDialog();
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e) => RefreshFilteredView();

    // --- Add-dialog smoke hook ------------------------------------------------
    // Drives the File Info dialog close-to-completion for the add-dialog chunk:
    // auto-close on probe (Start or Add Later per smokeMode), then reports row
    // state at add time, the deferred row's unpumped queue state, the lane
    // selector result, and the URL-history commit after completion.
    internal void AutoSmokeAddDialog(string report, string url, string mode, string? queue)
    {
        // Pin eager pre-transfer off: this chunk verifies the add flows, and
        // its add-time state assertions are about deferred vs started only.
        _settings.StartImmediatelyWhileInfo = false;
        _settings.Save();
        var addDialog = OpenFileInfoDialog(url, null, null, smokeAutoStart: true, smokeMode: mode, presetQueue: queue);
        var row = _manager.Rows[^1];
        var initial = new List<string>
        {
            $"URL={url}",
            $"STATE_ADD={(int)row.State}",
            $"TOPMOST_AT_SHOW={((addDialog?.Topmost ?? false) ? "True" : "False")}"
        };
        if (mode == "later")
        {
            initial.Add($"LATER_OK={row.State == DownloadState.Queued}");
            // User start path for a deferred row: the row-level Resume that the
            // Resume button drives (journal qualification + fresh probe).
            if (row.State == DownloadState.Queued) _manager.Resume(row);
        }
        SmokeWrite(report, initial);

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        var ticks = 0;
        timer.Tick += (_, _) =>
        {
            ticks++;
            if (row.State != DownloadState.Completed && ticks < 30) return;
            timer.Stop();
            var storeRow = DownloadStore.Load()
                .FirstOrDefault(d => d.TargetPath == row.TargetPath);
            SmokeAppend(report, new[]
            {
                $"STATE_FINAL={(int)row.State}",
                $"ERR={(string.IsNullOrWhiteSpace(row.ErrorMessage) ? "none" : row.ErrorMessage)}",
                $"FILE_ALL={File.Exists(row.TargetPath)}",
                $"STORE_Q={storeRow?.Queue ?? row.Queue}",
                $"URLHIST={_settings.UrlHistory.Count}",
                // D-027: diagnostics never carry a tracker credential.
                $"HIST0={Gannet.Core.Models.TrackerSecret.RedactUrl(_settings.UrlHistory.FirstOrDefault()) ?? ""}",
                $"TOPMOST_AFTER_CLOSE={((addDialog?.Topmost ?? false) ? "True" : "False")}"
            });
        };
        timer.Start();
    }

    // --- Delete + completed-action smoke hook ----------------------------------
    // Adds a real row against the harness, waits for its completion edge
    // (exercising the "when a download finishes" action through the recorder
    // seam), then drives the Remove+Delete context action with the row
    // selected and the confirmation prompt suppressed by settings.
    internal void AutoSmokeDeleteOpen(string report, string url, string mode)
    {
        _settings.CompletedFileAction = mode;
        _settings.ConfirmDeleteFiles = false;
        _settings.Save();
        OpenCompletedHook = _ => { };
        _smokeOpenedPath = null;
        _ = _manager.AddFromUrlAsync(url, null, null);
        var row = _manager.Rows[^1];
        SmokeWrite(report, new[] { $"MODE={mode}", $"URL={url}" });

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        var ticks = 0;
        timer.Tick += (_, _) =>
        {
            ticks++;
            if (row.State != DownloadState.Completed && ticks < 45) return;
            timer.Stop();
            var target = row.TargetPath;
            var dir = Path.GetDirectoryName(target) ?? "";
            SmokeAppend(report, new[]
            {
                $"STATE_FINAL={(int)row.State}",
                $"OPENED={_smokeOpenedPath ?? "none"}",
                $"DIR={dir}"
            });
            // Remove+delete on the finished row: select it, then the real
            // context-menu handler with the prompt suppressed above.
            Downloads.SelectedItem = row;
            OnDeleteFileFromDisk(this, new RoutedEventArgs());
            var t2 = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            t2.Tick += (_, _) =>
            {
                t2.Stop();
                SmokeAppend(report, new[]
                {
                    $"DEL_FILE_GONE={!File.Exists(target)}",
                    $"ROWS_REMAIN={_manager.Rows.Count}",
                    $"STORE_ROWS={DownloadStore.Load().Count}"
                });
            };
            t2.Start();
        };
        timer.Start();
    }

    // --- Export smoke hook ------------------------------------------------------
    // With script-preseeded completed rows plus one real deferred (Add Later)
    // row, drives all three export scopes through the real RunExport and
    // reports counts + contents. A preseeded State=6 row cannot stand in for
    // the queued scope: restore maps any non-Completed state to Paused, so the
    // live deferred row is the honest fixture.
    internal void AutoSmokeExport(string report, string path, string? deferredUrl)
    {
        if (!string.IsNullOrWhiteSpace(deferredUrl))
        {
            _ = _manager.AddFromUrlDeferredAsync(deferredUrl, null, null);
        }
        var rows = _manager.Rows.ToList();
        var first = rows.Count > 0 ? rows[0] : null;
        var nAll = RunExport("all", path);
        var allLines = File.ReadAllLines(path);
        var nQueued = RunExport("queued", path);
        var queuedLines = File.ReadAllLines(path);
        Downloads.SelectedItem = first;
        var nSelected = RunExport("selected", path);
        var selectedLines = File.ReadAllLines(path);
        Downloads.SelectedItem = null;
        SmokeWrite(report, new[]
        {
            $"ROWS={rows.Count}",
            $"EXPORT_ALL={nAll}",
            $"ALL_URLS={string.Join("|", allLines)}",
            $"EXPORT_QUEUED={nQueued}",
            $"QUEUED_URLS={string.Join("|", queuedLines)}",
            $"EXPORT_SELECTED={nSelected}",
            $"SELECTED_URLS={string.Join("|", selectedLines)}"
        });
    }

    // --- Start/pause/resume sound smoke hook ------------------------------------
    // Drives the real manager through three downloads:
    //   A: start -> pause -> resume -> complete (exactly one of each sound)
    //   B: start -> cancel (no pause) -> resume -> complete
    //   C: start -> delete (no pause)
    // The timer waits for the recorded event before advancing, so it proves the
    // refresh-loop observer rather than calling the playback sites directly.
    internal void AutoSmokeEventSounds(string report, string url, string? directory, int? connections)
    {
        if (!string.IsNullOrEmpty(directory)) _settings.DefaultDirectory = directory;
        var sounds = _settings.Sounds;
        sounds.DownloadComplete.Enabled = true;
        sounds.DownloadFailed.Enabled = true;
        sounds.DownloadStarted.Enabled = true;
        sounds.DownloadPaused.Enabled = true;
        sounds.DownloadResumed.Enabled = true;
        sounds.QueueStarted.Enabled = true;
        sounds.QueueStopped.Enabled = true;

        var events = new List<string>();
        SoundService.PlayHook = name => events.Add(name);
        int Count(string name) => events.Count(e => string.Equals(e, name, StringComparison.Ordinal));

        var rowA = _manager.AddFromUrlAsync(url, directory, connections).Result;
        DownloadRow? rowB = null;
        DownloadRow? rowC = null;
        var phase = 0;
        var ticks = 0;
        var phaseTicks = 0;
        var failure = "";
        var pauseAfterCancel = -1;

        DispatcherTimer? timer = null;
        void Finish()
        {
            timer?.Stop();
            SoundService.PlayHook = null;
            SmokeWrite(report, new[]
            {
                $"FAILURE={failure}",
                $"PHASE={phase}",
                $"STATE_A={(int)rowA.State}",
                $"STATE_B={(rowB is null ? -1 : (int)rowB.State)}",
                $"C_REMOVED={(rowC is not null && !_manager.Rows.Contains(rowC))}",
                $"START_COUNT={Count("DownloadStarted")}",
                $"PAUSE_COUNT={Count("DownloadPaused")}",
                $"RESUME_COUNT={Count("DownloadResumed")}",
                $"COMPLETE_COUNT={Count("DownloadComplete")}",
                $"FAIL_COUNT={Count("DownloadFailed")}",
                $"PAUSE_AFTER_CANCEL={pauseAfterCancel}",
                $"PAUSE_AFTER_DELETE={Count("DownloadPaused")}",
                $"SOUND_NAMES={string.Join("|", events)}",
                $"TARGET_A={rowA.TargetPath}",
                $"TARGET_B={rowB?.TargetPath ?? ""}"
            });
        }

        timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        timer.Tick += (_, _) =>
        {
            ticks++;
            phaseTicks++;
            if (ticks > 600)
            {
                failure = "TIMEOUT";
                Finish();
                return;
            }

            switch (phase)
            {
                case 0:
                    if (rowA.State is DownloadState.Completed or DownloadState.Error)
                    {
                        failure = "TOO_FAST";
                        Finish();
                        return;
                    }
                    if (Count("DownloadStarted") >= 1 && rowA.State == DownloadState.Running && rowA.Downloaded > 0)
                    {
                        _manager.Pause(rowA);
                        phase = 1;
                        phaseTicks = 0;
                    }
                    break;
                case 1:
                    if (rowA.State == DownloadState.Paused && Count("DownloadPaused") >= 1)
                    {
                        _manager.Resume(rowA);
                        phase = 2;
                        phaseTicks = 0;
                    }
                    else if (rowA.State is DownloadState.Completed or DownloadState.Error)
                    {
                        failure = "PAUSE_MISSED";
                        Finish();
                        return;
                    }
                    break;
                case 2:
                    if (Count("DownloadResumed") >= 1 && rowA.State == DownloadState.Running)
                    {
                        phase = 3;
                        phaseTicks = 0;
                    }
                    else if (rowA.State is DownloadState.Completed or DownloadState.Error)
                    {
                        failure = "RESUME_MISSED";
                        Finish();
                        return;
                    }
                    break;
                case 3:
                    if (rowA.State == DownloadState.Completed && Count("DownloadComplete") >= 1)
                    {
                        rowB = _manager.AddFromUrlAsync(url, directory, connections).Result;
                        phase = 4;
                        phaseTicks = 0;
                    }
                    else if (rowA.State == DownloadState.Error)
                    {
                        failure = "A_FAILED";
                        Finish();
                        return;
                    }
                    break;
                case 4:
                    if (Count("DownloadStarted") >= 2 && rowB!.State == DownloadState.Running)
                    {
                        _manager.Cancel(rowB);
                        phase = 5;
                        phaseTicks = 0;
                    }
                    else if (rowB!.State == DownloadState.Error)
                    {
                        failure = "B_CONNECT_FAILED";
                        Finish();
                        return;
                    }
                    break;
                case 5:
                    if (rowB!.State == DownloadState.Cancelled)
                    {
                        pauseAfterCancel = Count("DownloadPaused");
                        _manager.Resume(rowB);
                        phase = 6;
                        phaseTicks = 0;
                    }
                    else if (rowB.State is DownloadState.Completed or DownloadState.Error)
                    {
                        failure = "CANCEL_MISSED";
                        Finish();
                        return;
                    }
                    break;
                case 6:
                    if (Count("DownloadResumed") >= 2 && rowB!.State == DownloadState.Running)
                    {
                        phase = 7;
                        phaseTicks = 0;
                    }
                    else if (rowB!.State is DownloadState.Completed or DownloadState.Error)
                    {
                        failure = "RESUME_AFTER_CANCEL_MISSED";
                        Finish();
                        return;
                    }
                    break;
                case 7:
                    if (rowB!.State == DownloadState.Completed && Count("DownloadComplete") >= 2)
                    {
                        rowC = _manager.AddFromUrlAsync(url, directory, connections).Result;
                        phase = 8;
                        phaseTicks = 0;
                    }
                    else if (rowB.State == DownloadState.Error)
                    {
                        failure = "B_FAILED";
                        Finish();
                        return;
                    }
                    break;
                case 8:
                    if (Count("DownloadStarted") >= 3 && rowC!.State == DownloadState.Running)
                    {
                        _manager.RemoveAt(rowC);
                        phase = 9;
                        phaseTicks = 0;
                    }
                    else if (rowC!.State == DownloadState.Error)
                    {
                        failure = "C_CONNECT_FAILED";
                        Finish();
                        return;
                    }
                    break;
                case 9:
                    // Let a refresh pass run after the removal; a pause edge
                    // observed before removal would show up in the count.
                    if (phaseTicks >= 6)
                    {
                        failure = "OK";
                        Finish();
                    }
                    break;
            }
        };
        timer.Start();
    }

    // --- Restore-sound smoke hook ----------------------------------------------
    // Startup replay check for the completion-edge extras and the transition
    // sounds: rows that OnLoaded restored from the store are historical and
    // must not replay any event sound while the window is idle.
    // SoundService.PlayHook records every event the session would have played,
    // so the run itself stays silent. SEEN_COMPLETED proves the completion edge
    // still fired for every restored row - a fix must silence the extras, not
    // skip the edge (a redownload re-arms it).
    internal void AutoSmokeRestoreSound(string report)
    {
        _settings.Sounds.DownloadComplete.Enabled = true;
        _settings.Sounds.DownloadFailed.Enabled = true;
        _settings.Sounds.DownloadStarted.Enabled = true;
        _settings.Sounds.DownloadPaused.Enabled = true;
        _settings.Sounds.DownloadResumed.Enabled = true;
        _settings.Sounds.QueueStarted.Enabled = true;
        _settings.Sounds.QueueStopped.Enabled = true;
        var events = new List<string>();
        SoundService.PlayHook = name => events.Add(name);
        var completedRows = _manager.Rows.Count(r => r.State == DownloadState.Completed);
        SmokeWrite(report, new[]
        {
            $"ROWS={_manager.Rows.Count}",
            $"COMPLETED_ROWS={completedRows}",
            $"ROW_STATES={string.Join("|", _manager.Rows.Select(r => $"{r.FileNameText}:{(int)r.State}"))}",
            $"ROW_ERRORS={string.Join("|", _manager.Rows.Where(r => !string.IsNullOrEmpty(r.ErrorMessage)).Select(r => $"{r.FileNameText}:{r.ErrorMessage}"))}"
        });

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        var ticks = 0;
        timer.Tick += (_, _) =>
        {
            ticks++;
            // 5 s spans ~20 refresh cycles: every restored row has been
            // examined long before the verdict is written.
            if (ticks < 5) return;
            timer.Stop();
            SoundService.PlayHook = null;
            SmokeAppend(report, new[]
            {
                $"SOUND_EVENTS={events.Count}",
                $"SOUND_NAMES={string.Join("|", events)}",
                $"SEEN_COMPLETED={_completedSeen.Count}"
            });
        };
        timer.Start();
    }

    // --- Failure-sound smoke hook ----------------------------------------------
    // Adds a URL that cannot complete, records DownloadFailed through
    // SoundService.PlayHook, and reports the terminal state. This proves the
    // restored-error seed silences startup without muting real failures.
    internal void AutoSmokeFailureSound(string report, string url)
    {
        _settings.Sounds.DownloadFailed.Enabled = true;
        var events = new List<string>();
        SoundService.PlayHook = name => events.Add(name);
        var row = _manager.AddPendingRow(url, _settings.DefaultDirectory, null);
        _ = _manager.RunRowAsync(row);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        var ticks = 0;
        var terminalTicks = 0;
        timer.Tick += (_, _) =>
        {
            ticks++;
            if (row.State is DownloadState.Running or DownloadState.Probing
                or DownloadState.Paused or DownloadState.Queued)
            {
                if (ticks < 160) return;
                timer.Stop();
                SoundService.PlayHook = null;
                SmokeWrite(report, new[]
                {
                    "TIMEOUT=1",
                    $"STATE_FINAL={(int)row.State}",
                    $"SOUND_EVENTS={events.Count}",
                    $"SOUND_NAMES={string.Join("|", events)}"
                });
                return;
            }
            terminalTicks++;
            if (terminalTicks < 4) return;
            timer.Stop();
            SoundService.PlayHook = null;
            SmokeWrite(report, new[]
            {
                $"STATE_FINAL={(int)row.State}",
                $"SOUND_EVENTS={events.Count}",
                $"SOUND_NAMES={string.Join("|", events)}",
                $"ERROR={row.ErrorMessage ?? ""}"
            });
        };
        timer.Start();
    }

    // --- Completion-extras smoke hook (stamp + AV + sound) ---------------------
    // Turns all three M19 extras on, adds one real row, waits for the
    // completion edge, then reports the stamp, the sound recorder and the AV
    // proof file content (cmd echo of the {file}-expanded target).
    internal void AutoSmokeFinishers(string report, string url, string proof)
    {
        _settings.ApplyServerTimestamp = true;
        _settings.PlayCompletionSound = true;
        _settings.AvEnabled = true;
        _settings.AvCommand = "cmd.exe";
        _settings.AvParameters = $"/c echo {{file}} > \"{proof}\"";
        _settings.Save();
        PlaySoundHook = () => { };
        _smokeStampedUtc = null;
        _smokeSoundFired = false;
        _smokeAvRan = false;
        _ = _manager.AddFromUrlAsync(url, null, null);
        var row = _manager.Rows[^1];
        SmokeWrite(report, new[] { $"URL={url}", $"TARGET={row.TargetPath}" });

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        var ticks = 0;
        timer.Tick += (_, _) =>
        {
            ticks++;
            if (row.State != DownloadState.Completed && ticks < 45) return;
            // The stamp HEAD lands asynchronously right after the edge; give
            // it a few extra ticks before reporting.
            if (row.State == DownloadState.Completed && _smokeStampedUtc is null && ticks < 55) return;
            timer.Stop();
            SmokeAppend(report, new[]
            {
                $"STATE_FINAL={(int)row.State}",
                $"STAMPED={_smokeStampedUtc?.ToString("o") ?? "none"}",
                $"SOUND={_smokeSoundFired}",
                $"AV_RAN={_smokeAvRan}",
                $"AV_PROOF={(File.Exists(proof) ? File.ReadAllText(proof).Trim() : "missing")}"
            });
        };
        timer.Start();
    }

    // --- Eager pre-transfer smoke hook ----------------------------------------
    // Drives the real File Info dialog with eager start enabled and holds it
    // open, so the transfer accumulates bytes before Start is pressed. Reports
    // the eager start, the bytes observed at dialog close, and — after the
    // confirm path settles — one adopted row at full size. Mode "cancel" closes
    // the dialog with Cancel instead and proves the partial row/file is gone.
    internal void AutoSmokeEager(string report, string url, int holdMs, string mode, string? moveDir)
    {
        _settings.StartImmediatelyWhileInfo = true;
        _settings.Save();
        var cancel = string.Equals(mode, "cancel", StringComparison.OrdinalIgnoreCase);
        var later = string.Equals(mode, "later", StringComparison.OrdinalIgnoreCase);
        var dialog = OpenFileInfoDialog(url, null, null,
            smokeEagerHoldMs: holdMs <= 0 ? 700 : holdMs,
            smokeMode: later ? "later" : "cancel", smokeCancelEager: cancel,
            smokeEagerMoveDir: moveDir);
        var initial = new List<string>
        {
            $"URL={url}",
            $"MODE={(later ? "later" : cancel ? "cancel" : moveDir is null ? "start" : "move")}",
            $"EAGER_STARTED={dialog?.EagerStarted == true}",
            $"BYTES_BEFORE_CLOSE={dialog?.EagerBytesAtClose ?? 0}",
            $"EAGER_TARGET={dialog?.EagerTarget ?? "none"}"
        };
        SmokeWrite(report, initial);

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        var ticks = 0;
        timer.Tick += (_, _) =>
        {
            ticks++;
            var rows = _manager.Rows
                .Where(r => string.Equals(r.Url, url, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (cancel)
            {
                // The discard is asynchronous: wait for it to settle.
                if (rows.Count > 0 && ticks < 10) return;
                timer.Stop();
                var storeRows = DownloadStore.Load()
                    .Count(d => string.Equals(d.Url, url, StringComparison.OrdinalIgnoreCase));
                SmokeAppend(report, new[]
                {
                    $"ROWS_AFTER_CANCEL={rows.Count}",
                    $"STORE_ROWS={storeRows}"
                });
                return;
            }
            if (later)
            {
                if (rows.Count == 0 && ticks < 10) return;
                timer.Stop();
                var deferred = rows.FirstOrDefault(r => r.IsDeferred
                    && string.Equals(r.Url, url, StringComparison.OrdinalIgnoreCase));
                var storeRows = DownloadStore.Load()
                    .Count(d => string.Equals(d.Url, url, StringComparison.OrdinalIgnoreCase));
                var passed = rows.Count == 1 && deferred is not null && deferred.State == DownloadState.Queued;
                SmokeAppend(report, new[]
                {
                    $"ROWS={rows.Count}",
                    $"DEFERRED_ROWS={rows.Count(r => r.IsDeferred)}",
                    $"COMPLETED_ROWS={rows.Count(r => r.State == DownloadState.Completed)}",
                    $"QUEUED_ROWS={rows.Count(r => r.State == DownloadState.Queued)}",
                    $"STATE_FINAL={(rows.Count == 0 ? -1 : (int)rows[0].State)}",
                    $"DEFER_FLAG={(deferred is not null)}",
                    $"STORE_ROWS={storeRows}",
                    $"RESULT={(passed ? "pass" : "fail")}"
                });
                return;
            }
            var completed = rows.FirstOrDefault(r => r.State == DownloadState.Completed);
            if (completed is null)
            {
                if (ticks < 60) return;
                timer.Stop();
                SmokeAppend(report, new[]
                {
                    $"ROWS={rows.Count}",
                    $"COMPLETED_ROWS=0",
                    $"STATE_FINAL={(rows.Count == 0 ? -1 : (int)rows[0].State)}",
                    "TARGET=none",
                    $"FILE_SIZE={(rows.Count > 0 && File.Exists(rows[0].TargetPath)
                        ? new FileInfo(rows[0].TargetPath).Length : -1)}",
                    $"STORE_ROWS={DownloadStore.Load().Count(d =>
                        string.Equals(d.Url, url, StringComparison.OrdinalIgnoreCase))}"
                });
                return;
            }
            // A discarded provisional row may still be settling while the fresh
            // row has already completed; report only once the table is stable.
            if (rows.Count > 1 && ticks < 60) return;
            timer.Stop();
            SmokeAppend(report, new[]
            {
                $"ROWS={rows.Count}",
                $"COMPLETED_ROWS={rows.Count(r => r.State == DownloadState.Completed)}",
                $"STATE_FINAL={(int)completed.State}",
                $"TARGET={completed.TargetPath}",
                $"FILE_SIZE={(File.Exists(completed.TargetPath)
                    ? new FileInfo(completed.TargetPath).Length : -1)}",
                $"STORE_ROWS={DownloadStore.Load().Count(d =>
                    string.Equals(d.Url, url, StringComparison.OrdinalIgnoreCase))}"
            });
        };
        timer.Start();
    }

    // --- Progress/complete dialog smoke hook ----------------------------------
    // Three live transfers: (1) show both dialogs and sample their contents,
    // (2) suppress both through settings, (3) start minimized. The rows live in
    // the caller's temp directory and are removed afterwards.
    internal async void AutoSmokeDialogs(string report, string url, string? directory)
    {
        var lines = new List<string> { $"URL={url}" };
        var created = new List<DownloadRow>();
        try
        {
            directory ??= Path.GetTempPath();
            Directory.CreateDirectory(directory);
            _settings.CompletedFileAction = "none";
            _settings.PlayCompletionSound = false;
            _settings.ApplyServerTimestamp = false;
            _settings.AvEnabled = false;

            _settings.ProgressStartView = "show";
            _settings.ShowDownloadCompleteDialog = true;
            var first = await _manager.AddFromUrlAsync(url, directory, 4);
            created.Add(first);
            DownloadProgressDialog? progress = null;
            for (var i = 0; i < 400; i++)
            {
                if (_windows.ProgressDialogs.TryGetValue(first, out var dialog)
                    && (dialog.ProgressBarControl.Value > 0 || dialog.ProgressBarControl.IsIndeterminate))
                {
                    progress = dialog;
                    break;
                }
                if (first.State is DownloadState.Completed or DownloadState.Error or DownloadState.Cancelled) break;
                await System.Threading.Tasks.Task.Delay(100);
            }
            // Sample after the transfer has visibly advanced so the report
            // proves live updates, not just dialog creation.
            await System.Threading.Tasks.Task.Delay(1600);
            lines.Add($"PROGRESS_SHOWN={progress is not null}");
            lines.Add($"PROGRESS_PERCENT={progress?.ShownPercent ?? "-"}");
            lines.Add($"PROGRESS_BARS={(progress is null ? 0 : 1)}");
            lines.Add($"PROGRESS_CHIPS={progress?.ConnectionsValueText.Text ?? "0"}");
            lines.Add($"PROGRESS_AVG={progress?.SmokeAverageSpeedText ?? "-"}");
            lines.Add($"PROGRESS_SPEED={progress?.SmokeSpeedText ?? "-"}");
            lines.Add($"PROGRESS_LEFT={progress?.SmokeTimeLeftText ?? "-"}");
            lines.Add($"PROGRESS_RESUME={(progress is null ? "-" : (progress.ResumableBadge.Visibility == Visibility.Visible ? "Resumable" : "Not resumable"))}");
            lines.Add($"PROGRESS_WINDOW={progress?.WindowState.ToString() ?? "-"}");
            lines.Add($"PROGRESS_DELETE_DEFAULT={progress?.ConfirmDeletePartialCheck.IsChecked}");
            if (progress is not null)
            {
                CaptureDialog(progress, Path.Combine(directory, "progress.png"));
                lines.Add($"PROGRESS_SHOT={File.Exists(Path.Combine(directory, "progress.png"))}");

                // The Pause button is the leftmost action. Probe the layout at
                // several widths so a narrowed dialog can never hide it.
                var savedWidth = progress.Width;
                foreach (var width in new[] { 600d, 560d, 520d, 480d, 440d, 420d })
                {
                    progress.Width = width;
                    progress.UpdateLayout();
                    var pauseAt = progress.PauseButton.TranslatePoint(new Point(0, 0), progress);
                    var cancelAt = progress.CancelDownloadButton.TranslatePoint(new Point(0, 0), progress);
                    var pauseInside = pauseAt.X >= 0 &&
                        pauseAt.X + progress.PauseButton.ActualWidth <= progress.ActualWidth &&
                        pauseAt.Y >= 0 &&
                        pauseAt.Y + progress.PauseButton.ActualHeight <= progress.ActualHeight;
                    lines.Add($"PROGRESS_LAYOUT_W={width:F0} PAUSE_X={pauseAt.X:F1} " +
                        $"PAUSE_Y={pauseAt.Y:F1} CANCEL_RIGHT={cancelAt.X + progress.CancelDownloadButton.ActualWidth:F1} " +
                        $"CLIENT={progress.ActualWidth:F0}x{progress.ActualHeight:F0} PAUSE_INSIDE={pauseInside}");
                    if (width is 480d or 420d)
                        CaptureDialog(progress, Path.Combine(directory, $"progress-{width:F0}.png"));
                }
                progress.Width = savedWidth;
                progress.UpdateLayout();
            }

            _manager.Pause(first);
            await System.Threading.Tasks.Task.Delay(600);
            lines.Add($"PAUSE_STATUS={progress?.TelemetryText.Text ?? "-"}");
            lines.Add($"PAUSE_BUTTON={progress?.PauseButton.Content ?? "-"}");
            _manager.Resume(first);
            await System.Threading.Tasks.Task.Delay(300);
            lines.Add($"RESUME_STATE={first.State}");

            for (var i = 0; i < 400 && !_windows.HasComplete(first); i++)
            {
                if (first.State is DownloadState.Error or DownloadState.Cancelled) break;
                await System.Threading.Tasks.Task.Delay(100);
            }
            if (_windows.CompleteDialogs.TryGetValue(first, out var complete))
            {
                lines.Add("COMPLETE_SHOWN=True");
                lines.Add($"COMPLETE_FILE={complete.ShownFile}");
                lines.Add($"COMPLETE_AVG={complete.ShownAverage}");
                lines.Add($"COMPLETE_TIME={complete.ShownTime}");
                lines.Add($"COMPLETE_CANOPEN={complete.CanOpen}");
                lines.Add($"COMPLETE_SIZE={(File.Exists(first.TargetPath) ? new FileInfo(first.TargetPath).Length : -1)}");
                CaptureDialog(complete, Path.Combine(directory, "complete.png"));
                lines.Add($"COMPLETE_SHOT={File.Exists(Path.Combine(directory, "complete.png"))}");
                complete.Close();
                await System.Threading.Tasks.Task.Delay(400);
            }
            else
            {
                lines.Add("COMPLETE_SHOWN=False");
            }
            lines.Add($"FIRST_STATE={first.State}");

            _settings.ProgressStartView = "never";
            _settings.ShowDownloadCompleteDialog = false;
            var second = await _manager.AddFromUrlAsync(url, directory, 4);
            created.Add(second);
            var suppressedProgress = false;
            for (var i = 0; i < 400; i++)
            {
                if (_windows.HasProgress(second)) suppressedProgress = true;
                if (second.State is DownloadState.Completed or DownloadState.Error or DownloadState.Cancelled) break;
                await System.Threading.Tasks.Task.Delay(100);
            }
            await System.Threading.Tasks.Task.Delay(800);
            lines.Add($"SUPPRESS_PROGRESS={!suppressedProgress}");
            lines.Add($"SUPPRESS_COMPLETE={!_windows.HasComplete(second)}");
            lines.Add($"SECOND_STATE={second.State}");

            _settings.ProgressStartView = "minimized";
            var third = await _manager.AddFromUrlAsync(url, directory, 4);
            created.Add(third);
            DownloadProgressDialog? minimized = null;
            for (var i = 0; i < 400; i++)
            {
                if (_windows.ProgressDialogs.TryGetValue(third, out var dialog))
                {
                    minimized = dialog;
                    break;
                }
                if (third.State is DownloadState.Completed or DownloadState.Error or DownloadState.Cancelled) break;
                await System.Threading.Tasks.Task.Delay(100);
            }
            lines.Add($"MINIMIZED={minimized?.WindowState == WindowState.Minimized}");
            for (var i = 0; i < 400 &&
                third.State is (DownloadState.Running or DownloadState.Probing or DownloadState.Queued); i++)
            {
                await System.Threading.Tasks.Task.Delay(100);
            }
            lines.Add($"THIRD_STATE={third.State}");

            _settings.ProgressStartView = "never";
            var fourth = await _manager.AddFromUrlAsync(url, directory, 4);
            created.Add(fourth);
            for (var i = 0; i < 100; i++)
            {
                if (fourth.State == DownloadState.Running &&
                    File.Exists(fourth.TargetPath) && new FileInfo(fourth.TargetPath).Length > 0) break;
                await System.Threading.Tasks.Task.Delay(100);
            }
            lines.Add($"PARTIAL_BEFORE={File.Exists(fourth.TargetPath) && new FileInfo(fourth.TargetPath).Length > 0}");
            CancelAndDeleteRow(fourth);
            var removed = false;
            for (var i = 0; i < 100; i++)
            {
                if (!_manager.Rows.Contains(fourth))
                {
                    removed = true;
                    break;
                }
                await System.Threading.Tasks.Task.Delay(100);
            }
            lines.Add($"CANCEL_DELETE_REMOVED={removed}");
            lines.Add($"CANCEL_DELETE_FILE_GONE={!File.Exists(fourth.TargetPath)}");
            lines.Add("DONE=1");

            foreach (var row in created.ToList())
            {
                if (_windows.ProgressDialogs.TryGetValue(row, out var dialog)) dialog.CloseForTerminal();
                if (_windows.CompleteDialogs.TryGetValue(row, out var completeDialog)) completeDialog.Close();
                RemoveRow(row, Gannet.Core.Engine.RowDeleteCleanupMode.PayloadAndControlFile);
            }
        }
        catch (Exception ex)
        {
            lines.Add($"ERR={ex.Message}");
            lines.Add("DONE=0");
        }
        finally
        {
            _settings.ProgressStartView = "show";
            _settings.ShowDownloadCompleteDialog = true;
        }
        SmokeWrite(report, lines);
    }

    // --- Site Grabber smoke hook ---------------------------------------------
    // Renders both Grabber surfaces without a network. The wizard is captured
    // on all four steps; a synthetic crawl result round-trips through the
    // project store and drives the main Grabber window's tree and file list.
    internal void AutoSmokeGrabber(string report, string? directory)
    {
        var lines = new List<string>();
        var projectId = "smoke-" + Guid.NewGuid().ToString("N");
        GrabberWizardDialog? wizard = null;
        GrabberDialog? grabber = null;
        string? placementDir = null;
        var wizardShown = false;
        var grabberShown = false;
        try
        {
            directory ??= Path.GetTempPath();
            Directory.CreateDirectory(directory);

            var project = new GrabberProject
            {
                Id = projectId,
                Name = "Smoke Grabber project",
                StartUrl = "https://example.test/",
                Template = "whole-site",
                SaveMode = "folder",
                SaveDirectory = directory,
                UseRelativeSubfolders = true,
                ConvertLinksForOffline = true,
                AddCheckedToMainList = false,
                CurrentSiteLevels = 2,
                OtherSiteLevels = 0,
                FileInclude = ["*.html", "*.png", "*.pdf"]
            };

            var result = new GrabberCrawlResult
            {
                StartUrl = project.StartUrl,
                CrawledAt = new DateTime(2026, 10, 28, 12, 0, 0, DateTimeKind.Utc),
                Pages =
                [
                    new GrabberPage
                    {
                        Url = "https://example.test/",
                        Depth = 0,
                        Title = "Example home",
                        LinkCount = 3,
                        LocalPath = "index.html"
                    },
                    new GrabberPage
                    {
                        Url = "https://example.test/docs/",
                        ParentUrl = "https://example.test/",
                        Depth = 1,
                        Title = "Documentation",
                        LinkCount = 2,
                        LocalPath = "docs/index.html"
                    },
                    new GrabberPage
                    {
                        Url = "https://example.test/docs/guide.html",
                        ParentUrl = "https://example.test/docs/",
                        Depth = 2,
                        Title = "Guide",
                        LinkCount = 1,
                        LocalPath = "docs/guide.html"
                    }
                ],
                Files =
                [
                    new GrabberFile
                    {
                        Url = "https://example.test/index.html",
                        FileName = "index.html",
                        Referrer = "https://example.test/",
                        Description = "Example home",
                        Size = 18_432,
                        ContentType = "text/html",
                        IsPage = true,
                        LocalPath = "index.html"
                    },
                    new GrabberFile
                    {
                        Url = "https://example.test/docs/guide.html",
                        FileName = "guide.html",
                        Referrer = "https://example.test/docs/",
                        Description = "Documentation guide",
                        Size = 9_216,
                        ContentType = "text/html",
                        IsPage = true,
                        LocalPath = "docs/guide.html"
                    },
                    new GrabberFile
                    {
                        Url = "https://example.test/media/diagram.png",
                        FileName = "diagram.png",
                        Referrer = "https://example.test/docs/guide.html",
                        Description = "Architecture diagram",
                        Size = 148_480,
                        ContentType = "image/png",
                        LocalPath = "media/diagram.png"
                    },
                    new GrabberFile
                    {
                        Url = "https://example.test/files/manual.pdf",
                        FileName = "manual.pdf",
                        Referrer = "https://example.test/docs/guide.html",
                        Description = "User manual",
                        Size = 2_411_724,
                        ContentType = "application/pdf",
                        IsChecked = false,
                        LocalPath = "files/manual.pdf"
                    }
                ],
                Issues =
                [
                    new GrabberIssue
                    {
                        Url = "https://example.test/missing.html",
                        Message = "HTTP 404"
                    }
                ]
            };

            GrabberProjectStore.SaveResult(projectId, result);
            var loaded = GrabberProjectStore.LoadResult(projectId);
            lines.Add($"ROUNDTRIP={loaded is not null}");
            lines.Add($"RESULT_PAGES={loaded?.Pages.Count ?? 0}");
            lines.Add($"RESULT_FILES={loaded?.Files.Count ?? 0}");
            lines.Add($"RESULT_CHECKED={loaded?.Files.Count(file => file.IsChecked) ?? 0}");
            lines.Add($"RESULT_ISSUES={loaded?.Issues.Count ?? 0}");

            // M38c placement: relative subfolders, underscore collisions, and
            // overwrite intent, all against a real temporary output folder.
            placementDir = Path.Combine(directory, "placement");
            Directory.CreateDirectory(Path.Combine(placementDir, "docs"));
            File.WriteAllText(Path.Combine(placementDir, "index.html"), "existing");
            var placementProject = project.Clone();
            placementProject.SaveDirectory = placementDir;

            var guideFile = new GrabberFile
            {
                Url = "https://example.test/docs/guide.html",
                FileName = "guide.html",
                LocalPath = "docs/guide.html",
                IsPage = true
            };
            var indexFile = new GrabberFile
            {
                Url = "https://example.test/index.html",
                FileName = "index.html",
                LocalPath = "index.html",
                IsPage = true
            };

            var planner = new GrabberTargetPlanner(placementProject, _settings);
            var guidePlan = planner.Plan(guideFile);
            var indexPlan = planner.Plan(indexFile);
            lines.Add($"PLAN_RELATIVE={string.Equals(guidePlan.Directory,
                Path.Combine(placementDir, "docs"), StringComparison.OrdinalIgnoreCase)
                && guidePlan.FileName == "guide.html"}");
            lines.Add($"PLAN_COLLISION={indexPlan.FileName == "index_2.html"
                && !indexPlan.AllowExisting}");

            var overwriteProject = placementProject.Clone();
            overwriteProject.OverwriteExisting = true;
            var overwritePlan = new GrabberTargetPlanner(overwriteProject, _settings).Plan(indexFile);
            lines.Add($"PLAN_OVERWRITE={overwritePlan.FileName == "index.html"
                && overwritePlan.AllowExisting}");

            // Real offline conversion: the page links to a URL whose saved
            // path moved into docs/, so the href has to change.
            var indexPath = Path.Combine(placementDir, "index.html");
            var guidePath = Path.Combine(placementDir, "docs", "guide.html");
            File.WriteAllText(indexPath,
                "<html><a href=\"guide.html\">Guide</a><img src=\"logo.png\"></html>");
            File.WriteAllText(guidePath, "<html>Guide</html>");
            var completedRows = new List<DownloadRow>
            {
                new()
                {
                    Url = "https://example.test/",
                    TargetPath = indexPath,
                    State = DownloadState.Completed,
                    SourceProject = projectId
                },
                new()
                {
                    Url = "https://example.test/guide.html",
                    TargetPath = guidePath,
                    State = DownloadState.Completed,
                    SourceProject = projectId
                }
            };
            var rewrittenFiles = GrabberOfflineService.RewriteProject(
                placementProject, _settings, completedRows);
            var rewrittenIndex = File.ReadAllText(indexPath);
            lines.Add($"REWRITE_FILES={rewrittenFiles}");
            lines.Add($"REWRITE_HREF={rewrittenIndex.Contains("href=\"docs/guide.html\"")}");
            lines.Add($"REWRITE_UNMAPPED={rewrittenIndex.Contains("src=\"logo.png\"")}");
            var secondPass = GrabberOfflineService.RewriteProject(
                placementProject, _settings, completedRows);
            lines.Add($"REWRITE_IDEMPOTENT={secondPass == 0}");

            // M38d schedule dialog: a real window, deterministic values, and
            // the same TryCommit path the OK button uses.
            var onceProject = project.Clone();
            var scheduleDialog = new GrabberScheduleDialog(onceProject) { Owner = this };
            scheduleDialog.SmokeConfigure("once", "2026-10-30 09:30", "18:00", "",
                60, GrabberScheduleAction.DownloadChecked, "none");
            scheduleDialog.Show();
            scheduleDialog.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
            scheduleDialog.UpdateLayout();
            CaptureDialog(scheduleDialog, Path.Combine(directory, "grabber-schedule.png"));
            var onceCommitted = scheduleDialog.TryCommit();
            scheduleDialog.Close();
            var onceValid = onceCommitted
                && onceProject.ScheduleMode == "once"
                && onceProject.ScheduleStart == "2026-10-30 09:30"
                && onceProject.ScheduleStop == "18:00"
                && onceProject.ScheduleDownloadChecked
                && !onceProject.OverwriteExisting;
            lines.Add($"SCHEDULE_ONCE={onceValid}");

            var periodicProject = project.Clone();
            var periodicDialog = new GrabberScheduleDialog(periodicProject) { Owner = this };
            periodicDialog.SmokeConfigure("periodic", "08:00", "18:00", "1,3", 30,
                GrabberScheduleAction.DownloadChecked, "none");
            periodicDialog.Show();
            periodicDialog.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
            periodicDialog.UpdateLayout();
            CaptureDialog(periodicDialog, Path.Combine(directory, "grabber-schedule-periodic.png"));
            var periodicCommitted = periodicDialog.TryCommit();
            periodicDialog.Close();
            var periodicValid = periodicCommitted
                && periodicProject.ScheduleMode == "periodic"
                && periodicProject.ScheduleStart == "08:00"
                && periodicProject.ScheduleStop == "18:00"
                && periodicProject.ScheduleDays == "1,3"
                && periodicProject.SchedulePeriodMinutes == 30
                && periodicProject.ScheduleDownloadChecked
                && periodicProject.OverwriteExisting;
            lines.Add($"SCHEDULE_PERIODIC={periodicValid}");
            var scheduleNow = new DateTime(2026, 10, 28, 9, 0, 0, DateTimeKind.Local);
            var due = GrabberSchedule.Evaluate(periodicProject, scheduleNow);
            var afterWindow = GrabberSchedule.Evaluate(periodicProject, scheduleNow.Date.AddHours(19));
            var dueValid = due.Due && due.OverwriteExisting
                && due.Action == GrabberScheduleAction.DownloadChecked;
            lines.Add($"SCHEDULE_DUE={dueValid}");
            lines.Add($"SCHEDULE_NOT_DUE={!afterWindow.Due}");

            // M38d periodic change detection against real local files.
            var syncDir = Path.Combine(placementDir, "sync");
            Directory.CreateDirectory(Path.Combine(syncDir, "media"));
            var syncPath = Path.Combine(syncDir, "media", "diagram.png");
            File.WriteAllBytes(syncPath, new byte[148_480]);
            var syncProject = project.Clone();
            syncProject.SaveDirectory = syncDir;
            syncProject.UseRelativeSubfolders = true;
            syncProject.OverwriteExisting = true;
            var syncFile = new GrabberFile
            {
                Url = "https://example.test/media/diagram.png",
                FileName = "diagram.png",
                LocalPath = "media/diagram.png",
                Size = 148_480,
                LastModified = "Thu, 29 Oct 2026 09:00:00 GMT",
                ETag = "abc"
            };
            var syncManifest = new GrabberSyncManifest();
            syncManifest.Set(syncFile.Url, new GrabberFileStamp(148_480,
                "Thu, 29 Oct 2026 09:00:00 GMT", "abc", syncPath));
            var unchanged = SelectSyncFiles(syncProject, _settings, Array.Empty<DownloadRow>(),
                new[] { syncFile }, syncManifest, GrabberScheduleAction.ExploreAndDownload);
            lines.Add($"SYNC_UNCHANGED={unchanged.Count == 0}");

            // First pass without a stamp: an already listed row at the exact
            // path must be reused, not pushed to name_2 by path reservation.
            var freshManifest = new GrabberSyncManifest();
            var existingSyncRow = new DownloadRow
            {
                Url = syncFile.Url,
                TargetPath = syncPath,
                State = DownloadState.Completed,
                SourceProject = projectId
            };
            var fresh = SelectSyncFiles(syncProject, _settings, new[] { existingSyncRow },
                new[] { syncFile }, freshManifest, GrabberScheduleAction.ExploreAndDownload);
            var freshSeeded = freshManifest.Find(syncFile.Url) is not null;
            lines.Add($"SYNC_ROW_PATH={fresh.Count == 0 && freshSeeded}");

            syncFile.Size = 148_481;
            var freshChanged = SelectSyncFiles(syncProject, _settings, new[] { existingSyncRow },
                new[] { syncFile }, freshManifest, GrabberScheduleAction.ExploreAndDownload);
            var freshChangedPath = freshChanged.Count == 1
                && string.Equals(freshChanged[0].TargetPath, syncPath, StringComparison.OrdinalIgnoreCase);
            lines.Add($"SYNC_ROW_CHANGED={freshChangedPath}");
            syncFile.Size = 148_480;

            GrabberProjectStore.SaveSync(projectId, syncManifest);
            var loadedSync = GrabberProjectStore.LoadSync(projectId);
            lines.Add($"SYNC_ROUNDTRIP={loadedSync.Find(syncFile.Url)?.ETag == "abc"}");

            syncFile.Size = 148_481;
            var changed = SelectSyncFiles(syncProject, _settings, Array.Empty<DownloadRow>(),
                new[] { syncFile }, syncManifest, GrabberScheduleAction.ExploreAndDownload);
            var changedValid = changed.Count == 1
                && string.Equals(changed[0].TargetPath, syncPath, StringComparison.OrdinalIgnoreCase);
            lines.Add($"SYNC_CHANGED={changedValid}");

            syncFile.IsChecked = false;
            var uncheckedFiles = SelectSyncFiles(syncProject, _settings, Array.Empty<DownloadRow>(),
                new[] { syncFile }, syncManifest, GrabberScheduleAction.DownloadChecked);
            lines.Add($"SYNC_CHECKED_FILTER={uncheckedFiles.Count == 0}");

            File.Delete(syncPath);
            syncFile.Size = 148_480;
            var missing = SelectSyncFiles(syncProject, _settings, Array.Empty<DownloadRow>(),
                new[] { syncFile }, syncManifest, GrabberScheduleAction.ExploreAndDownload);
            lines.Add($"SYNC_MISSING={missing.Count == 1}");

            wizard = new GrabberWizardDialog(_settings) { Owner = this };
            wizard.SmokeConfigure(project.StartUrl, project.Name);
            wizard.Show();
            wizardShown = true;
            for (var step = 0; step < 4; step++)
            {
                wizard.SmokeGoToStep(step);
                wizard.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
                wizard.UpdateLayout();
                CaptureDialog(wizard, Path.Combine(directory, $"grabber-wizard-{step + 1}.png"));
            }
            lines.Add("WIZARD_STEPS=4");
            wizard.Close();
            wizardShown = false;

            // Route through the real modeless open path: a modal ShowDialog
            // here would block the smoke forever.
            OpenGrabberProject(project, startNow: false);
            var modeless = _grabberWindows.TryGetValue(project.Id, out var openedWindow);
            grabber = openedWindow;
            grabberShown = modeless;
            lines.Add($"DIALOG_MODELESS={modeless && grabber?.IsVisible == true}");
            var loadedByDialog = grabber?.SmokeRowCount > 0;
            if (grabber is not null && loadedByDialog != true) grabber.SmokeSeed(result);
            grabber?.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
            grabber?.UpdateLayout();
            lines.Add($"DIALOG_LOADED_RESULT={loadedByDialog}");
            lines.Add($"DIALOG_ROWS={grabber?.SmokeRowCount ?? 0}");
            lines.Add($"DIALOG_TREE_ROOTS={grabber?.SmokePageCount ?? 0}");
            if (grabber is not null)
                CaptureDialog(grabber, Path.Combine(directory, "grabber-dialog.png"));
            grabber?.Close();
            grabberShown = false;

            GrabberProjectStore.DeleteResult(projectId);
            GrabberProjectStore.DeleteSync(projectId);
            lines.Add($"RESULT_DELETED={!File.Exists(GrabberProjectStore.ResultPath(projectId))}");
            lines.Add($"SYNC_DELETED={!File.Exists(GrabberProjectStore.SyncPath(projectId))}");
            lines.Add("DONE=1");
        }
        catch (Exception ex)
        {
            lines.Add($"ERR={ex.Message}");
            lines.Add("DONE=0");
        }
        finally
        {
            if (wizardShown) wizard?.Close();
            if (grabberShown) grabber?.Close();
            GrabberProjectStore.DeleteResult(projectId);
            GrabberProjectStore.DeleteSync(projectId);
            if (placementDir is not null)
            {
                try { Directory.Delete(placementDir, recursive: true); } catch { }
            }
        }
        SmokeWrite(report, lines);
    }

    // Grabber thumbnails-view evidence: seeds a deterministic crawl result (a
    // real PNG already on disk, an image served from a loopback listener, an
    // unreachable image, an SVG and a page) and drives the list/thumbnails
    // switch through the real modeless open path. No crawl of a live site and
    // no project-store residue: the project ids are deleted in the finally.
    internal async System.Threading.Tasks.Task AutoSmokeGrabberThumbsAsync(string report)
    {
        var lines = new List<string>();
        var passed = true;
        void Check(string name, bool condition)
        {
            lines.Add($"{name}={condition}");
            passed &= condition;
        }

        var directory = Path.Combine(Path.GetTempPath(), "gannet-grabber-thumbs-smoke");
        Directory.CreateDirectory(directory);
        var projectId = "smoke-thumbs-" + Guid.NewGuid().ToString("N");
        var emptyId = "smoke-thumbs-empty-" + Guid.NewGuid().ToString("N");

        // A real (1x1, red) PNG on disk: proves local reuse decodes without any request.
        var png = new byte[]
        {
            0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D,
            0x49, 0x48, 0x44, 0x52, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01,
            0x08, 0x02, 0x00, 0x00, 0x00, 0x90, 0x77, 0x53, 0xDE, 0x00, 0x00, 0x00,
            0x0C, 0x49, 0x44, 0x41, 0x54, 0x08, 0xD7, 0x63, 0xF8, 0xCF, 0xC0, 0x00,
            0x00, 0x03, 0x01, 0x01, 0x00, 0x18, 0xDD, 0x8D, 0xB0, 0x00, 0x00, 0x00,
            0x00, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82
        };
        File.WriteAllBytes(Path.Combine(directory, "local.png"), png);

        // A served image on loopback, so the fetch path is exercised for real
        // and the cache write can be proven afterwards.
        var server = new System.Net.HttpListener();
        var port = 18765;
        var prefix = $"http://127.0.0.1:{port}/";
        server.Prefixes.Add(prefix);
        string? servedUrl = null;
        try
        {
            server.Start();
            servedUrl = prefix + "served.png";
        }
        catch
        {
            server = null!;
        }

        // An unreachable raster image: proves a failed fetch becomes a
        // placeholder, not a crash or a blank tile.
        var unreachableUrl = $"http://127.0.0.1:{port + 1}/missing.png";
        var cacheDirectory = Path.Combine(GrabberProjectStore.Root, projectId, GrabberThumbnails.CacheFolderName);
        if (Directory.Exists(cacheDirectory))
        {
            try { Directory.Delete(cacheDirectory, recursive: true); } catch { }
        }

        GrabberProjectStore.SaveResult(projectId, new GrabberCrawlResult
        {
            StartUrl = "https://example.test/",
            CrawledAt = new DateTime(2026, 11, 5, 12, 0, 0, DateTimeKind.Utc),
            Pages =
            [
                new GrabberPage { Url = "https://example.test/", Depth = 0, Title = "Home", LinkCount = 1, LocalPath = "index.html" }
            ],
            Files =
            [
                new GrabberFile
                {
                    Url = "https://example.test/media/local.png",
                    FileName = "local.png",
                    LocalPath = "local.png",
                    Size = png.Length,
                    ContentType = "image/png",
                    IsChecked = true
                },
                new GrabberFile
                {
                    Url = unreachableUrl,
                    FileName = "missing.png",
                    LocalPath = "",
                    Size = 200,
                    ContentType = "image/png",
                    IsChecked = true
                },
                new GrabberFile
                {
                    Url = servedUrl ?? unreachableUrl,
                    FileName = "served.png",
                    LocalPath = "",
                    Size = 200,
                    ContentType = "image/png",
                    IsChecked = true
                },
                new GrabberFile
                {
                    Url = "https://example.test/media/art.svg",
                    FileName = "art.svg",
                    LocalPath = "",
                    Size = 200,
                    ContentType = "image/svg+xml",
                    IsChecked = false
                },
                new GrabberFile
                {
                    Url = "https://example.test/page.html",
                    FileName = "page.html",
                    LocalPath = "",
                    Size = 900,
                    ContentType = "text/html",
                    IsChecked = false
                }
            ]
        });

        var project = new GrabberProject
        {
            Id = projectId,
            Name = "Thumbnails smoke",
            StartUrl = "https://example.test/",
            SaveMode = "folder",
            SaveDirectory = directory,
            FileInclude = ["*.png", "*.jpg", "*.svg", "*.html"]
        };
        var emptyProject = new GrabberProject
        {
            Id = emptyId,
            Name = "Empty smoke",
            StartUrl = "https://example.test/",
            SaveMode = "folder",
            SaveDirectory = directory,
            FileInclude = ["*.png"]
        };

        GrabberDialog? grabber = null;
        GrabberDialog? emptyDialog = null;
        try
        {
            if (server is not null)
            {
                _ = ServeThumbAsync(server, png);
            }

            OpenGrabberProject(project, startNow: false);
            var opened = _grabberWindows.TryGetValue(projectId, out var tile);
            grabber = tile;
            lines.Add($"DIALOG_MODELESS={opened && grabber?.IsVisible == true}");

            var seeds = grabber?.SmokeRowCount ?? 0;
            lines.Add($"SEED_ROWS={seeds}");
            var listFiles = grabber?.SmokeVisibleFileCount ?? -1;
            lines.Add($"LIST_FILES={listFiles}");

            if (grabber is not null)
            {
                grabber.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
                grabber.UpdateLayout();
                var listShot = Path.Combine(directory, "grabber-thumbs-list.png");
                CaptureDialog(grabber, listShot);
                ArchiveShot(listShot, report);
                lines.Add($"LIST_SHOT={File.Exists(listShot)}");

                // Round trip: thumbnails on, assert the grid, off, assert the list.
                var thumbnailsButton = grabber.ThumbnailsToggle;
                thumbnailsButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                grabber.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
                grabber.UpdateLayout();
                Check("THUMB_SWITCH_ON", grabber.IsThumbnailsMode);
                Check("THUMB_GRID_SHOWN", grabber.ThumbPanel.Visibility == Visibility.Visible);
                Check("THUMB_LIST_HIDDEN", grabber.FilesList.Visibility == Visibility.Collapsed);

                var thumbFiles = grabber.SmokeVisibleFileCount;
                var thumbsLoaded = grabber.SmokeThumbnailsLoadedCount;
                lines.Add($"THUMB_LIST_FILES={thumbFiles}");
                Check("THUMB_TILES", grabber.SmokeTileCount == seeds);
                Check("THUMB_VIEW_PARITY", thumbFiles == listFiles);
                lines.Add($"THUMB_PANEL_H={grabber.ThumbPanel.ActualHeight:F1}");
                var firstTile = grabber.ThumbList.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem;
                lines.Add($"TILE0_H={(firstTile?.ActualHeight ?? -1):F1}");

                // Nothing is a silent hole: every tile either shows an image or
                // names why it cannot.
                Check("NO_BLANK_TILES", grabber.SmokeThumbnailsLoadedCount
                    + grabber.SmokeThumbnailsPlaceholderCount == seeds);

                // Wait for hydration to finish: local PNG decode, served fetch
                // with a cache write, and the unreachable image plus the
                // non-raster rows staying placeholders.
                Check("HYDRATION_STARTED", grabber.HydrationTask is not null);
                if (grabber.HydrationTask is not null)
                {
                    var finished = await System.Threading.Tasks.Task.WhenAny(
                        grabber.HydrationTask, System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(30)));
                    Check("THUMBS_HYDRATED", finished == grabber.HydrationTask);
                }
                if (grabber.ThumbnailError is { Length: > 0 } err)
                {
                    lines.Add("THUMB_ERROR=" + err);
                }
                var summary = grabber.LastThumbnailSummary;
                lines.Add($"LOCAL_REUSED={summary?.LocalReused ?? -1}");
                lines.Add($"FETCHED={summary?.Fetched ?? -1}");
                lines.Add($"FETCH_FAILURES={summary?.FetchFailures ?? -1}");
                lines.Add($"PLACEHOLDERS={summary?.Placeholders ?? -1}");
                Check("LOCAL_REUSED_OK", (summary?.LocalReused ?? 0) >= 1);
                Check("FETCHED_UNDER_CAP", (summary?.Fetched ?? 0) >= 1);
                Check("PLACEHOLDER_NON_IMAGE", grabber.SmokeThumbnailsPlaceholderCount >= 2);
                Check("THUMBS_DECODED", grabber.SmokeThumbnailsLoadedCount >= 2);
                var cacheFiles = Directory.Exists(cacheDirectory)
                    ? Directory.GetFiles(cacheDirectory, "*.png").Length
                    : 0;
                lines.Add($"CACHE_FILES={cacheFiles}");
                Check("CACHE_FILE", cacheFiles >= 1);

                // Re-entering the view must reuse the cache and issue no HTTP.
                var beforeCache = GrabberThumbnails.TryReadCache(
                    Path.Combine(cacheDirectory,
                        GrabberThumbnails.ThumbnailCachePath(servedUrl ?? unreachableUrl)
                            .Replace('/', Path.DirectorySeparatorChar)))?.Length ?? -1;
                grabber.ListToggle.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                grabber.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
                grabber.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
                grabber.UpdateLayout();
                Check("THUMB_SWITCH_OFF", !grabber.IsThumbnailsMode);
                Check("THUMB_LIST_RESTORED", grabber.FilesList.Visibility == Visibility.Visible);
                Check("LIST_FILES_AFTER_RETURN", grabber.SmokeVisibleFileCount == listFiles);
                Check("THUMBS_LOADED_LEFTOVER", grabber.SmokeThumbnailsLoadedCount >= 2);
                var afterFiles = Directory.Exists(cacheDirectory)
                    ? Directory.GetFiles(cacheDirectory, "*.png").Length
                    : 0;
                Check("CACHE_STABLE", afterFiles == cacheFiles);
                var afterCache = Directory.Exists(cacheDirectory)
                    ? GrabberThumbnails.TryReadCache(
                        Path.Combine(cacheDirectory,
                            GrabberThumbnails.ThumbnailCachePath(servedUrl ?? unreachableUrl)
                                .Replace('/', Path.DirectorySeparatorChar)))?.Length ?? -1
                    : -1;
                Check("CACHE_UNCHANGED", afterCache == beforeCache);

                var thumbsShot = Path.Combine(directory, "grabber-thumbs.png");
                grabber.ThumbnailsToggle.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                grabber.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
                grabber.UpdateLayout();
                CaptureDialog(grabber, thumbsShot);
                ArchiveShot(thumbsShot, report);
                lines.Add($"THUMB_SHOT={File.Exists(thumbsShot)}");

                grabber.Close();
            }

            OpenGrabberProject(emptyProject, startNow: false);
            _grabberWindows.TryGetValue(emptyId, out emptyDialog);
            lines.Add($"EMPTY_DIALOG={emptyDialog != null}");
            if (emptyDialog is not null)
            {
                emptyDialog.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
                emptyDialog.UpdateLayout();
                emptyDialog.ThumbnailsToggle.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                emptyDialog.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
                Check("EMPTY_TOGGLE_OK", emptyDialog.IsThumbnailsMode);
                Check("EMPTY_HINT_VISIBLE", emptyDialog.EmptyHint.Visibility == Visibility.Visible);
                Check("EMPTY_TILES_ZERO", emptyDialog.SmokeTileCount == 0);
                var emptyShot = Path.Combine(directory, "grabber-thumbs-empty.png");
                CaptureDialog(emptyDialog, emptyShot);
                ArchiveShot(emptyShot, report);
                lines.Add($"EMPTY_SHOT={File.Exists(emptyShot)}");
                emptyDialog.Close();
            }
        }
        catch (Exception ex)
        {
            passed = false;
            lines.Add("EXCEPTION=" + ex.GetType().Name + ": " + ex.Message);
            lines.Add("DETAIL=" + (ex.InnerException?.Message ?? ""));
        }
        finally
        {
            grabber?.Close();
            emptyDialog?.Close();
            if (server is not null)
            {
                try { server.Stop(); } catch { }
                try { server.Close(); } catch { }
            }
            GrabberProjectStore.DeleteResult(projectId);
            GrabberProjectStore.DeleteSync(projectId);
            GrabberProjectStore.DeleteResult(emptyId);
            GrabberProjectStore.DeleteSync(emptyId);
            var thumbsRoot = Path.Combine(GrabberProjectStore.Root, projectId);
            if (Directory.Exists(thumbsRoot))
            {
                try { Directory.Delete(thumbsRoot, recursive: true); } catch { }
            }
            try { Directory.Delete(directory, recursive: true); } catch { }
        }

        lines.Add("RESULT=" + (passed ? "pass" : "fail"));
        SmokeWrite(report, lines);
    }

    // The smoke's working folder is deleted at the end, so each screenshot is
    // copied next to the report for the evidence archive.
    private static void ArchiveShot(string path, string report)
    {
        try
        {
            var target = Path.Combine(Path.GetDirectoryName(report) ?? Path.GetTempPath(),
                Path.GetFileName(path));
            File.Copy(path, target, overwrite: true);
        }
        catch
        {
            // A missing or busy screenshot must never fail the functional smoke.
        }
    }

    // One image per request, until the smoke closes the window.
    private static async System.Threading.Tasks.Task ServeThumbAsync(
        System.Net.HttpListener listener, byte[] payload)
    {
        while (listener.IsListening)
        {
            System.Net.HttpListenerContext context;
            try
            {
                context = await listener.GetContextAsync();
            }
            catch
            {
                return;
            }
            context.Response.ContentType = "image/png";
            context.Response.ContentLength64 = payload.Length;
            await context.Response.OutputStream.WriteAsync(payload);
            context.Response.Close();
        }
    }

    // Hydration is fire-and-forget in the dialog; the smoke awaits the dialog's
    // own task, because polling from the UI thread would starve the very
    // continuations it is waiting for.
    private static System.Threading.Tasks.Task PumpWhileAsync(GrabberDialog dialog,
        System.Threading.Tasks.Task task, TimeSpan cap)
    {
        return System.Threading.Tasks.Task.WhenAny(task, System.Threading.Tasks.Task.Delay(cap));
    }

    private static void CaptureDialog(Window window, string path)
    {
        try
        {
            window.UpdateLayout();
            var dpi = VisualTreeHelper.GetDpi(window);
            var width = Math.Max(1, (int)Math.Round(window.ActualWidth * dpi.DpiScaleX));
            var height = Math.Max(1, (int)Math.Round(window.ActualHeight * dpi.DpiScaleY));
            var bitmap = new RenderTargetBitmap(width, height, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY,
                PixelFormats.Pbgra32);
            bitmap.Render(window);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(path);
            encoder.Save(stream);
        }
        catch
        {
            // A screenshot failure must never fail the functional smoke.
        }
    }

    // --- Per-connection details smoke hook ------------------------------------
    // Starts a live 8 MiB transfer, waits until the engine is running, then
    // samples the per-segment snapshot twice to prove real progress, opens the
    // real ConnectionsDialog non-modally and captures its rows, then waits for
    // the transfer to finish. Reports everything the dialog is built from.
    internal async void AutoSmokeConnections(string report, string url)
    {
        var lines = new List<string> { $"URL={url}" };
        try
        {
            var row = await _manager.AddFromUrlAsync(url, null, 8);
            double? sum1 = null;
            var waited = 0;
            while (row.State != DownloadState.Running && waited < 80)
            {
                await System.Threading.Tasks.Task.Delay(100);
                waited++;
            }
            lines.Add($"SNAP_STATE={row.State}");
            // Let the workers claim their first segments before sampling.
            await System.Threading.Tasks.Task.Delay(300);
            var snap1 = _manager.SnapshotConnections(row);
            sum1 = snap1.Sum(s => s.Downloaded);
            lines.Add($"CONNS_ACTIVE={snap1.Count(s => s.Status == SegmentStatus.Running)}");
            lines.Add($"SEGMENTS_TOTAL={snap1.Count}");
            lines.Add($"OWNERS={snap1.Where(s => s.Status == SegmentStatus.Running).Select(s => s.Connection).Distinct().Count()}");
            lines.Add($"SUM_D1={sum1}");
            await System.Threading.Tasks.Task.Delay(1200);
            var snap2 = _manager.SnapshotConnections(row);
            lines.Add($"SUM_D2={snap2.Sum(s => s.Downloaded)}");
            lines.Add($"SEGMENTS_TOTAL_2={snap2.Count}");
            var dialog = new ConnectionsDialog(row, () => _manager.SnapshotConnections(row))
            {
                Owner = this,
                ShowInTaskbar = false
            };
            dialog.Show();
            dialog.Refresh();
            lines.Add($"DIALOG_ROWS={dialog.RowCount}");
            lines.Add($"DIALOG_HEADER={dialog.HeaderText.Text}");
            var first = (dialog.Grid.Items.Count > 0 ? dialog.Grid.Items[0] as ConnectionsDialog.ConnectionRow : null);
            lines.Add($"DIALOG_FIRST={(first is null ? "none" : $"{first.Connection} | {first.Segment} | {first.Status}")}");
            dialog.Close();
            var ticks = 0;
            while (row.State is DownloadState.Running or DownloadState.Probing && ticks < 120)
            {
                await System.Threading.Tasks.Task.Delay(500);
                ticks++;
            }
            lines.Add($"STATE_FINAL={(int)row.State}");
            lines.Add($"FILE_SIZE={(File.Exists(row.TargetPath) ? new FileInfo(row.TargetPath).Length : -1)}");
        }
        catch (Exception ex)
        {
            lines.Add($"ERR={ex.Message}");
        }
        SmokeWrite(report, lines);
    }

    // ZIP preview smoke: drive the real File Info dialog to its probe, run the
    // range-based central-directory fetch, record the entries and close as
    // Cancel. No download row must be created by a preview.
    internal void AutoSmokeZip(string report, string url)
    {
        var lines = new List<string> { $"URL={url}" };
        try
        {
            _settings.StartImmediatelyWhileInfo = false;
            _settings.Save();
            var dialog = OpenFileInfoDialog(url, null, null, smokePreview: true);
            var result = dialog?.SmokeZipResult;
            lines.Add($"PREVIEW_AVAILABLE={(result is { Available: true } ? "True" : "False")}");
            if (result is null)
            {
                lines.Add("REASON=not-zip-like");
            }
            else if (!result.Available)
            {
                lines.Add($"REASON={result.Error}");
            }
            else
            {
                lines.Add($"ENTRIES={result.TotalEntries}");
                lines.Add($"DIR_BYTES={result.DirectoryBytes}");
                lines.Add($"NAMES={string.Join("|", result.Entries.Select(en => en.Name))}");
                var first = result.Entries.FirstOrDefault(en => !en.IsDirectory);
                lines.Add($"FIRST={(first is null ? "none" : first.Name)}");
                lines.Add($"FIRST_SIZE={first?.UncompressedSize ?? -1}");
            }
            lines.Add($"ROWS={_manager.Rows.Count(r => string.Equals(r.Url, url, StringComparison.OrdinalIgnoreCase))}");
        }
        catch (Exception ex)
        {
            lines.Add($"ERR={ex.Message}");
        }
        SmokeWrite(report, lines);
    }

    // Torrent preview smoke: drive the real File Info dialog through its
    // capped metadata fetch, record the listing, and close as Cancel. The
    // .torrent file is the only network request; the path contains no tracker,
    // peer, or payload activity.
    internal void AutoSmokeTorrent(string report, string url)
    {
        var lines = new List<string> { $"URL={url}" };
        try
        {
            _settings.StartImmediatelyWhileInfo = false;
            _settings.Save();
            var dialog = OpenFileInfoDialog(url, null, null, smokePreview: true);
            var result = dialog?.SmokeTorrentResult;
            lines.Add($"PREVIEW_AVAILABLE={(result is { Available: true } ? "True" : "False")}");
            if (result is null)
            {
                lines.Add("REASON=preview-not-enabled");
            }
            else if (!result.Available)
            {
                lines.Add($"REASON={result.Error}");
            }
            else
            {
                lines.Add($"NAME={result.Name}");
                lines.Add($"FILES={result.Files.Count}");
                lines.Add($"MULTI_FILE={(result.MultiFile ? "True" : "False")}");
                lines.Add($"TOTAL_SIZE={result.TotalSize}");
                lines.Add($"PATHS={string.Join("|", result.Files.Select(f => f.Path))}");
                lines.Add($"SIZES={string.Join("|", result.Files.Select(f => f.Length))}");
                lines.Add($"ANNOUNCE={result.Announce ?? "none"}");

                // Render the real dialog once so the report and screenshot
                // prove the header, grid and footer actually shown to the user.
                var previewDialog = new TorrentPreviewDialog("fixture.torrent", result)
                {
                    Owner = this,
                    ShowInTaskbar = false
                };
                previewDialog.Show();
                previewDialog.UpdateLayout();
                previewDialog.Dispatcher.Invoke(() => { },
                    System.Windows.Threading.DispatcherPriority.ContextIdle);
                previewDialog.UpdateLayout();
                lines.Add($"DIALOG_HEADER={previewDialog.HeaderText.Text}");
                lines.Add($"DIALOG_META={previewDialog.MetaText.Text}");
                lines.Add($"DIALOG_FOOTER={previewDialog.FooterText.Text}");
                var dialogRows = (previewDialog.Grid.ItemsSource as IEnumerable<TorrentPreviewDialog.TorrentRow>)
                    ?.ToList() ?? [];
                lines.Add($"DIALOG_ROWS={dialogRows.Count}");
                lines.Add($"DIALOG_FIRST={(dialogRows.Count > 0
                    ? $"{dialogRows[0].Path}|{dialogRows[0].Size}" : "none")}");
                var shot = Path.Combine(Path.GetDirectoryName(report) ?? ".",
                    Path.GetFileNameWithoutExtension(report) + ".png");
                CaptureDialog(previewDialog, shot);
                lines.Add($"DIALOG_SHOT={File.Exists(shot)}");
                previewDialog.Close();
            }
            lines.Add($"ROWS={_manager.Rows.Count(r => string.Equals(r.Url, url, StringComparison.OrdinalIgnoreCase))}");
        }
        catch (Exception ex)
        {
            lines.Add($"ERR={ex.Message}");
        }
        SmokeWrite(report, lines);
    }

    // Completed-row torrent smoke: build the real context menu for synthetic
    // completed rows, prove the action's visibility rules, and exercise every
    // local read outcome without touching downloads.json.
    internal void AutoSmokeTorrentRow(string report, string directory)
    {
        var lines = new List<string> { $"DIR={directory}" };
        try
        {
            var valid = Path.Combine(directory, "fixture.torrent");
            var invalid = Path.Combine(directory, "invalid.torrent");
            var other = Path.Combine(directory, "other.txt");
            var missing = Path.Combine(directory, "missing.torrent");

            DownloadRow MakeRow(string path, DownloadState state) => new()
            {
                Url = "http://local/" + Path.GetFileName(path),
                TargetPath = path,
                State = state
            };
            bool MenuOffers(string path, DownloadState state = DownloadState.Completed)
            {
                BuildRowMenu(MakeRow(path, state));
                return RowMenu.Items.OfType<MenuItem>().Any(item =>
                    string.Equals(item.Header as string, "View torrent contents",
                        StringComparison.Ordinal));
            }

            lines.Add($"MENU_VALID={MenuOffers(valid)}");
            lines.Add($"MENU_INVALID={MenuOffers(invalid)}");
            lines.Add($"MENU_MISSING={MenuOffers(missing)}");
            lines.Add($"MENU_OTHER={MenuOffers(other)}");
            lines.Add($"MENU_RUNNING={MenuOffers(valid, DownloadState.Running)}");

            var validLoad = LoadLocalTorrent(valid);
            lines.Add($"LOCAL_VALID={validLoad.Result is { Available: true }}");
            lines.Add($"LOCAL_VALID_FILES={validLoad.Result?.Files.Count ?? -1}");
            lines.Add($"LOCAL_VALID_MESSAGE={validLoad.Message}");
            lines.Add($"LOCAL_INVALID_REASON={LoadLocalTorrent(invalid).Message}");
            lines.Add($"LOCAL_MISSING_REASON={LoadLocalTorrent(missing).Message}");
            lines.Add($"LOCAL_OTHER_REASON={LoadLocalTorrent(other).Message}");

            if (validLoad.Result is { Available: true } parsed)
            {
                var dialog = new TorrentPreviewDialog(Path.GetFileName(valid), parsed)
                {
                    Owner = this,
                    ShowInTaskbar = false
                };
                dialog.Show();
                dialog.UpdateLayout();
                dialog.Dispatcher.Invoke(() => { },
                    System.Windows.Threading.DispatcherPriority.ContextIdle);
                dialog.UpdateLayout();
                lines.Add($"LOCAL_HEADER={dialog.HeaderText.Text}");
                lines.Add($"LOCAL_FOOTER={dialog.FooterText.Text}");
                var shot = Path.Combine(directory, "local-torrent-dialog.png");
                CaptureDialog(dialog, shot);
                lines.Add($"LOCAL_SHOT={File.Exists(shot)}");
                dialog.Close();
            }
            lines.Add($"ROWS={_manager.Rows.Count}");
        }
        catch (Exception ex)
        {
            lines.Add($"ERR={ex.Message}");
        }
        SmokeWrite(report, lines);
    }

    // Update check + changelog smoke: open the real About dialog against an
    // in-memory settings object (live settings.json is never touched), run the
    // real check path, and record what the user would see. An empty feed URL
    // proves the "not configured" branch performs no network call at all.
    internal async Task AutoSmokeUpdateAsync(string report, string feedUrl)
    {
        var lines = new List<string> { $"FEED={feedUrl}" };
        try
        {
            var scratch = new AppSettings();
            var dialog = new AboutDialog(scratch) { Owner = this, ShowInTaskbar = false };
            var openPageEvent = false;
            dialog.OpenUpdatesRequested += () => openPageEvent = true;
            dialog.Show();
            dialog.UpdateLayout();
            lines.Add($"ABOUT_VERSION={dialog.VersionText.Text}");
            lines.Add($"STATUS_INITIAL={dialog.UpdateStatusText.Text}");
            lines.Add($"OPEN_PAGE_EVENT={openPageEvent}");

            var aboutShot = Path.Combine(Path.GetDirectoryName(report) ?? ".",
                Path.GetFileNameWithoutExtension(report) + "-about.png");
            CaptureDialog(dialog, aboutShot);
            lines.Add($"ABOUT_SHOT={File.Exists(aboutShot)}");

            dialog.SimulateCheckUpdatesClick();
            lines.Add($"EVENT_RAISED={openPageEvent}");

            if (App.Core is not null && Uri.TryCreate(feedUrl, UriKind.Absolute, out var manifestUri))
            {
                var result = await App.Core.Updates.CheckForUpdatesAsync(
                    manifestUri, App.Core.CurrentVersion.ToString(), true);
                lines.Add($"OUTCOME={result.Outcome}");
                lines.Add($"VERSION={result.Manifest?.Version ?? ""}");
            }
            else
            {
                lines.Add("OUTCOME=Disabled");
                lines.Add("VERSION=");
            }

            var changelog = new ChangelogDigest { Owner = this, ShowInTaskbar = false };
            changelog.Show();
            changelog.UpdateLayout();
            var text = changelog.PlainText;
            lines.Add($"CHANGELOG_CHARS={text.Length}");
            lines.Add($"CHANGELOG_LINES={text.Split('\n').Length}");
            lines.Add($"CHANGELOG_HAS_1_0_0={text.Contains("[1.0.0]", StringComparison.Ordinal)}");
            lines.Add($"CHANGELOG_READONLY={changelog.NotesBox.IsReadOnly}");
            lines.Add($"CHANGELOG_EMPTY_STATE={text.Contains("not available", StringComparison.OrdinalIgnoreCase)}");
            var changelogShot = Path.Combine(Path.GetDirectoryName(report) ?? ".",
                Path.GetFileNameWithoutExtension(report) + "-changelog.png");
            CaptureDialog(changelog, changelogShot);
            lines.Add($"CHANGELOG_SHOT={File.Exists(changelogShot)}");
            changelog.Close();

            lines.Add($"ROWS={_manager.Rows.Count}");
        }
        catch (Exception ex)
        {
            lines.Add($"ERR={ex.Message}");
        }
        SmokeWrite(report, lines);
    }

    // Restore the last normal placement, clamped to SystemParameters.WorkArea
    // so a monitor that disappeared cannot strand the window off-screen.
    private void RestoreWindowPlacement()
    {
        var workArea = SystemParameters.WorkArea;
        if (_settings.WindowWidth is { } savedWidth && savedWidth > 0
            && _settings.WindowHeight is { } savedHeight && savedHeight > 0)
        {
            var maxWidth = Math.Max(MinWidth, workArea.Width);
            var maxHeight = Math.Max(MinHeight, workArea.Height);
            Width = Math.Min(Math.Max(MinWidth, savedWidth), maxWidth);
            Height = Math.Min(Math.Max(MinHeight, savedHeight), maxHeight);
        }

        if (_settings.WindowLeft is { } savedLeft && _settings.WindowTop is { } savedTop)
        {
            var left = workArea.Left;
            var top = workArea.Top;
            var right = workArea.Right;
            var bottom = workArea.Bottom;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = Math.Min(Math.Max(savedLeft, left), Math.Max(left, right - Width));
            Top = Math.Min(Math.Max(savedTop, top), Math.Max(top, bottom - Height));
        }

        if (_settings.WindowMaximized) WindowState = WindowState.Maximized;
    }

    private void SaveWindowPlacement()
    {
        var bounds = RestoreBounds;
        if (bounds.IsEmpty || double.IsNaN(bounds.Width) || double.IsNaN(bounds.Height)
            || bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }
        _settings.WindowLeft = bounds.Left;
        _settings.WindowTop = bounds.Top;
        _settings.WindowWidth = bounds.Width;
        _settings.WindowHeight = bounds.Height;
        _settings.WindowMaximized = WindowState == WindowState.Maximized;
        _settings.Save();
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        var fromMainCaption = _closeFromMainCaption;
        _closeFromMainCaption = false;
        if (!_bypassCloseToTray && !fromMainCaption && Application.Current is { } app && !IsActive &&
            app.Windows.Cast<Window>().Any(w => !ReferenceEquals(w, this) && w.IsLoaded))
        {
            e.Cancel = true;
            return;
        }
        SaveWindowPlacement();
        if (_settings.CloseToTray && !_bypassCloseToTray)
        {
            if (_tray is null || !_tray.IsAdded)
            {
                // Tray icon registration failed: disable close-to-tray to avoid stranding the app invisibly
                _settings.CloseToTray = false;
                ReportPanelError("System tray icon is unavailable; closing normally.");
            }
            else
            {
                e.Cancel = true;
                _windowHiddenToTray = true;
                CloseTrackedTipDialog();
                Hide();
                if (!_settings.HasSeenCloseToTrayNotification)
                {
                    _tray.ShowBalloon("Gannet is still running", "Gannet has minimized to the system tray. Click the tray icon to restore.");
                    _settings.HasSeenCloseToTrayNotification = true;
                    _settings.Save();
                }
                return;
            }
        }

        AudioExtractHost.AudioExtractRequested -= OnAudioExtractRequested;
        DvrHost.DvrCaptureRequested -= OnDvrCaptureRequested;
        VariantPickerHost.SubtitleSidecarRequested -= OnPickerSubtitleSidecar;
        GrabberUiHost.GrabberCrawlRequested -= OnGrabberCrawlRequested;
        ToolbarResponsiveHost.DensityChangeRequested -= OnToolbarDensityChangeRequested;
        // TASK 0.96 (F26): detach every row sampler and the static edge.
        SpeedGraphHost.DisplayToggleRequested -= OnSpeedGraphDisplayToggleRequested;
        // TASK 0.97 (F27): detach the additive toast edges on close. No toast is
        // queued or delivered after Gannet exits (OQ7).
        CompletionActionDispatcher.ToastEventHook -= OnToastDispatcherEvent;
        ToastPreferencesHost.ToggleRequested -= OnToastToggleRequested;
        // TASK 0.98 (F28): detach the additive soak invocation edge on close.
        SoakHost.SoakInvocationRequested -= OnSoakInvocationRequested;
        if (_liveSettings?.NativeToast is { } nt) nt.ActivationRequested -= OnNativeToastActivation;
        try
        {
            _manager.Rows.CollectionChanged -= OnSpeedGraphRowsCollectionChanged;
            foreach (var kv in _speedGraphRowHandlers.ToList()) UnsubscribeSpeedGraphRow(kv.Key);
            _speedGraphPanel?.Close();
            _speedGraphPanel = null;
            _toastPreferencesPanel?.Close();
            _toastPreferencesPanel = null;
            _soakPanel?.Close();
            _soakPanel = null;
            _toolWindowRegistry.CloseAllOnShutdownOrReset();
        }
        catch { /* cleanup must never fault the shell */ }
        try { _observer?.Dispose(); _observer = null; } catch { }
        try { _resolver?.Dispose(); _resolver = null; } catch { }
        try { _overrides?.Dispose(); _overrides = null; } catch { }
        try { _linter?.Dispose(); _linter = null; } catch { }
        try { _doctor?.Dispose(); _doctor = null; } catch { }
        try { _queue?.Dispose(); _queue = null; } catch { }

        var runningCount = _manager.Rows.Count(r => r.State is DownloadState.Running or DownloadState.Probing);
        if (runningCount > 0 && !_bypassExitPrompt && !App.SmokeMode && _settings.ConfirmExitWhenDownloading)
        {
            if (_windowHiddenToTray || !IsVisible || WindowState == WindowState.Minimized)
            {
                Show();
                WindowState = WindowState.Normal;
                Activate();
            }

            var prompt = new ConfirmPromptDialog(
                "Active Downloads Running",
                $"You have {runningCount} download(s) currently in progress.",
                "Exiting will pause your active downloads. They can be resumed when you launch Gannet again.",
                confirmText: "Pause & Exit",
                cancelText: "Keep Running",
                isDestructive: false
            ) { Owner = this };

            if (prompt.ShowDialog() != true)
            {
                e.Cancel = true;
                _bypassCloseToTray = false;
                return;
            }
        }
        // Pause anywhere running so journals stay CANCEL-safe across app restarts.
        // The refresh loop must not treat this shutdown park as a user pause.
        _shuttingDown = true;
        foreach (var row in _manager.Rows)
        {
            if (row.State == DownloadState.Running) _manager.Pause(row);
        }
        _tray?.Dispose();
        _dropTarget?.Close();
        // TASK 0.59 (Feature F18 / C3): stop the watcher and the poll timer.
        _watchFolderController.Dispose();
        SharedAria2Engine.Shutdown();
        PersistForShutdown();
    }

    // FF-0008 resume-integrity smoke. The orchestrator seeds downloads.json,
    // two journals and two partial files before launch: a changed Last-Modified
    // with the ignore option off must Restart, the same shape with the option
    // on must Continue, and a row with no journal must fresh-probe with no
    // resume-guard decision. Each row is resumed only after the previous one
    // settles. The harness request log (appended by the orchestrator) proves
    // the probe count, that the restart requested byte 0, and that the
    // continue run skipped the saved prefix.
    internal void AutoSmokeResumeGuard(string report, string? directory, string source)
    {
        _ = AutoSmokeResumeGuardAsync(report, directory, source);
    }

    private async Task AutoSmokeResumeGuardAsync(string report, string? directory, string source)
    {
        var dir = directory ?? Path.GetDirectoryName(report) ?? Path.GetTempPath();
        SmokeWrite(report, new[] { "STATUS=running", $"DIR={dir}", $"SOURCE={source}" });
        try
        {
            if (!string.IsNullOrEmpty(directory)) _settings.DefaultDirectory = directory;
            // No completion dialog or sound may interleave with the scripted
            // runs; the settings round-trip below still exercises the real
            // dialog and ApplySettings save path.
            _settings.ShowDownloadCompleteDialog = false;
            _settings.PlayCompletionSound = false;

            var lines = new List<string>();
            lines.Add($"LEGACY_SETTING_DEFAULT_FALSE={AppSettings.Load().IgnoreModificationTimeOnResume == false}");

            var dialog = new SettingsDialog(_settings,
                engineRestart: () => _manager.RestartTorrentEngineAsync("user-confirmed restart from Settings"),
                countRunningTorrentsKeepingValue: () => _manager.CountRunningTorrentsKeepingValue()) { Owner = this };
            dialog.Show();
            dialog.SelectSection(3);
            dialog.UpdateLayout();
            lines.Add($"IGNORE_CHECKBOX_VISIBLE={dialog.IgnoreModTimeVisible}");
            lines.Add($"IGNORE_CHECKBOX_INITIAL={dialog.IgnoreModificationTimeOnResume}");
            dialog.SmokeSetIgnoreModTime(true);
            lines.Add($"IGNORE_CHECKBOX_TOGGLED={dialog.IgnoreModificationTimeOnResume}");
            ApplySettings(dialog);
            lines.Add($"IGNORE_SAVED_MEMORY={_settings.IgnoreModificationTimeOnResume}");
            lines.Add($"IGNORE_RELOADED_TRUE={AppSettings.Load().IgnoreModificationTimeOnResume}");
            dialog.Close();
            SmokeAppend(report, lines);

            var expected = HashFileSha256(source);
            SmokeAppend(report, new[] { $"EXPECTED_SHA256={expected}" });

            DownloadRow? FindRow(string suffix) => _manager.Rows.FirstOrDefault(
                r => r.Url.EndsWith("/" + suffix, StringComparison.OrdinalIgnoreCase));

            var restartRow = FindRow("restart.bin");
            var continueRow = FindRow("continue.bin");
            var freshRow = FindRow("fresh.bin");
            SmokeAppend(report, new[]
            {
                $"ROWS={_manager.Rows.Count}",
                $"RESTART_ROW={(restartRow is null ? 0 : 1)}",
                $"CONTINUE_ROW={(continueRow is null ? 0 : 1)}",
                $"FRESH_ROW={(freshRow is null ? 0 : 1)}"
            });
            if (restartRow is null || continueRow is null || freshRow is null)
                throw new InvalidOperationException("seeded resume-guard rows were not restored");

            async Task<List<string>> RunScenario(DownloadRow row, string label)
            {
                var seeded = row.Downloaded;
                var journalAtStart = File.Exists(row.JournalPath);
                var targetAtStart = File.Exists(row.TargetPath) ? new FileInfo(row.TargetPath).Length : 0;
                var started = DateTime.UtcNow;
                _manager.Resume(row);
                var deadline = started.AddSeconds(90);
                long firstRunning = -1;
                while (DateTime.UtcNow < deadline)
                {
                    if (row.State is DownloadState.Completed or DownloadState.Error or DownloadState.Cancelled)
                        break;
                    if (firstRunning < 0 && row.State == DownloadState.Running) firstRunning = row.Downloaded;
                    await Task.Delay(50);
                }
                if (row.State is not (DownloadState.Completed or DownloadState.Error or DownloadState.Cancelled))
                    throw new InvalidOperationException(
                        $"{label} did not settle (state={row.State}) after {DateTime.UtcNow - started}");

                var exists = File.Exists(row.TargetPath);
                var actual = exists ? HashFileSha256(row.TargetPath) : "";
                return
                [
                    $"SCENARIO={label}",
                    $"DECISION={row.LastResumeDecision?.ToString() ?? "None"}",
                    $"STATE={row.State}",
                    $"SEEDED_BYTES={seeded}",
                    $"TARGET_BYTES_AT_START={targetAtStart}",
                    $"JOURNAL_AT_START={journalAtStart}",
                    $"FIRST_RUNNING_BYTES={firstRunning}",
                    $"TARGET_EXISTS={exists}",
                    $"TARGET_BYTES={(exists ? new FileInfo(row.TargetPath).Length : 0)}",
                    $"JOURNAL_AFTER={File.Exists(row.JournalPath)}",
                    $"SHA256={actual}",
                    $"HASH_MATCH={string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase)}",
                    $"SETTLED=True"
                ];
            }

            _settings.IgnoreModificationTimeOnResume = false;
            SmokeAppend(report, await RunScenario(restartRow, "RESTART"));

            _settings.IgnoreModificationTimeOnResume = true;
            SmokeAppend(report, await RunScenario(continueRow, "CONTINUE"));

            // The fresh row has no journal, so PrepareResume takes the
            // LaunchFresh path and never asks the guard.
            SmokeAppend(report, await RunScenario(freshRow, "FRESH"));

            SmokeAppend(report, new[] { "STATUS=done" });
        }
        catch (Exception ex)
        {
            SmokeAppend(report, new[] { $"STATUS=error", $"ERROR={ex.GetType().Name}: {ex.Message}" });
        }
    }

    private static string HashFileSha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    internal void AutoResumeRows()
    {
        foreach (var row in _manager.Rows)
        {
            if ((row.State is DownloadState.Paused or DownloadState.Cancelled or DownloadState.Error) && row.ScheduledStartUtc is null)
            {
                _manager.Resume(row);
            }
        }
    }

    // Smoke-test hooks (used by automated UI checks only).
    private string? _smokeUrl;
    private string? _smokeDir;
    private int? _smokeConns;
    private (string action, int delayMs)[]? _smokeSeq;
    private string? _smokeRemoveMode;
    private string? _smokeQueueUrls;
    private string? _smokeQueueReport;
    private int _smokeQueueMax = 1;
    private string? _smokeScheduleReport;
    private string? _smokeScheduleActiveReport;
    private string? _smokeQueueSchedulerReport;
    private int _scheduleIdleOverrideSec;
    private string? _scheduleDailyOverride;
    private DispatcherTimer? _scheduleTimer;
    private DateTime? _idleSince;
    private DateTime? _scheduleStartedAt;
    private DateTime _smokeScheduleLastSample = DateTime.MinValue;
    private bool _afterActionEligible;

    internal void AutoAdd(string url, string? dir, int? conns, (string action, int delayMs)[]? sequence = null,
        string? removeMode = null)
    {
        if (_refreshTimer.IsEnabled)
        {
            RunSmoke(url, dir, conns, sequence, removeMode);
        }
        else
        {
            _smokeUrl = url;
            _smokeDir = dir;
            _smokeConns = conns;
            _smokeSeq = sequence;
            _smokeRemoveMode = removeMode;
        }
    }

    internal void AutoSmokeSchedule(string report, int idleSec, string? dailyTime)
    {
        _scheduleIdleOverrideSec = Math.Clamp(idleSec, 0, 3600);
        _scheduleDailyOverride = dailyTime;
        if (_refreshTimer.IsEnabled)
        {
            _smokeScheduleActiveReport = report;
            _scheduleStartedAt = DateTime.UtcNow;
            try { File.AppendAllText(report, $"sampler=1s idleSec={idleSec} daily={dailyTime ?? "-"}\n"); } catch { }
            StartScheduleMonitor();
            return;
        }
        _smokeScheduleReport = report;
    }

    // Schedule triggers mirror the behavioral reference: (1) idle - when no
    // download is running for the configured idle window and Paused/Error rows
    // exist, enqueue them (queue preserves store order and honors the global
    // max-concurrent gate); (2) daily - at/after a HH:MM wall-clock time, once
    // per calendar day (LastScheduleTriggerDate persists the guard).
    private void StartScheduleMonitor()
    {
        var idleEnabled = _scheduleIdleOverrideSec > 0 || _settings.ScheduleIdleEnabled;
        var dailyEnabled = _scheduleDailyOverride is not null || _settings.ScheduleDailyEnabled;
        if (!idleEnabled && !dailyEnabled)
        {
            _scheduleTimer?.Stop();
            return;
        }
        _scheduleStartedAt ??= DateTime.UtcNow;
        _scheduleTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _scheduleTimer.Tick -= OnScheduleTick;
        _scheduleTimer.Tick += OnScheduleTick;
        _scheduleTimer.Start();
        if (_smokeScheduleActiveReport is { } dbg)
        {
            try { File.AppendAllText(dbg, $"monitor=attached rows={_manager.Rows.Count} idle={idleEnabled} daily={dailyEnabled}\n"); } catch { }
        }
    }

    private void OnScheduleTick(object? sender, EventArgs e)
    {
        var idleEnabled = _scheduleIdleOverrideSec > 0 || _settings.ScheduleIdleEnabled;
        var dailyEnabled = _scheduleDailyOverride is not null || _settings.ScheduleDailyEnabled;

        if (idleEnabled)
        {
            var idleSpan = _scheduleIdleOverrideSec > 0
                ? TimeSpan.FromSeconds(_scheduleIdleOverrideSec)
                : TimeSpan.FromMinutes(Math.Clamp(_settings.ScheduleIdleMinutes, 1, 1440));
            if (_manager.ActiveRuns > 0)
            {
                _idleSince = null;
            }
            else
            {
                _idleSince ??= DateTime.UtcNow;
                var idle = DateTime.UtcNow - _idleSince.Value;
                if (idle >= idleSpan && _manager.QueuedCount == 0)
                {
                    TriggerSchedule("idle");
                    _idleSince = null;
                }
            }
        }

        if (dailyEnabled)
        {
            var hhmm = _scheduleDailyOverride ?? _settings.ScheduleDailyTime;
            var now = DateTime.Now;
            var today = now.ToString("yyyy-MM-dd");
            if (hhmm is { } parsed && TimeSpan.TryParse(parsed, System.Globalization.CultureInfo.InvariantCulture, out var at)
                && now.TimeOfDay >= at && _settings.LastScheduleTriggerDate != today)
            {
                _settings.LastScheduleTriggerDate = today;
                _settings.Save();
                TriggerSchedule("daily");
            }
        }

        var rep = _smokeScheduleActiveReport;
        if (rep is null) return;

        var probes = string.Empty;
        if ((DateTime.UtcNow - _smokeScheduleLastSample).TotalSeconds >= 5)
        {
            probes = SampleScheduleText();
        }

        var rows = _manager.Rows.ToList();
        if (rows.Count > 0 && rows.All(r => r.State == DownloadState.Completed))
        {
            _scheduleTimer?.Stop();
            probes += $"FINAL rows={rows.Count}\n";
            _smokeScheduleActiveReport = null;
            // After-action: only for scheduler-originated runs that actually
            // pulled the trigger; a lingering list of Completed rows alone
            // must not exit the app.
            if (_afterActionEligible)
            {
                _afterActionEligible = false;
                switch (_settings.ScheduleAfterAction)
                {
                    case "exit":
                        probes += "AFTER_ACTION=exit\n";
                        try { if (probes.Length > 0) File.AppendAllText(rep, probes); } catch { }
                        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => Close());
                        return;
                }
            }
        }
        try { if (probes.Length > 0) File.AppendAllText(rep, probes); } catch { }
    }

    private void TriggerSchedule(string reason)
    {
        var count = _manager.PendingScheduleRows().Count;
        if (count == 0 && _manager.QueuedCount == 0) return;
        _afterActionEligible = true;
        _manager.EnqueueForSchedule();
        if (_smokeScheduleActiveReport is { } rep)
        {
            try { File.AppendAllText(rep, $"TRIGGER {reason} rows={count}\n"); } catch { }
        }
    }

    private string SampleScheduleText()
    {
        _smokeScheduleLastSample = DateTime.UtcNow;
        var idleTxt = _idleSince is { } i ? ((int)(DateTime.UtcNow - i).TotalSeconds).ToString() : "-";
        var elapsed = _scheduleStartedAt is { } s ? (int)(DateTime.UtcNow - s).TotalSeconds : 0;
        var errs = string.Join(";", _manager.Rows.Select(r =>
        {
            var st = r.StatusText;
            return r.State == DownloadState.Error || (r.State == DownloadState.Paused && r.ErrorMessage is not null)
                ? $"{r.FileNameText}={st}"
                : null;
        }).Where(x => x is not null).Take(2));
        return $"t{elapsed} idle={idleTxt} pend={_manager.PendingScheduleRows().Count} q={_manager.QueuedCount} run={_manager.ActiveRuns}" +
               (errs.Length > 0 ? " err=" + errs : string.Empty) + "\n";
    }

    internal void AutoSmokeQueue(string urls, string? dir, string report, int max = 1)
    {
        if (_refreshTimer.IsEnabled)
        {
            RunSmokeQueue(urls, dir, report, max);
            return;
        }
        _smokeQueueUrls = urls;
        _smokeQueueReport = report;
        _smokeDir = dir;
        _smokeQueueMax = max;
    }

    // Queue concurrency gate check: adds the URLs in order with the gate clamped
    // to `max` and samples row states into the report; a correct pump never
    // starts more than `max` downloads at once and drains everything terminal.
    private void RunSmokeQueue(string urls, string? dir, string report, int max = 1)
    {
        _settings.MaxConcurrentDownloads = Math.Clamp(max, 1, 20);
        foreach (var u in urls.Split(','))
        {
            _ = _manager.AddFromUrlAsync(u.Trim(), dir, null);
        }
        var sw = Stopwatch.StartNew();
        var sampler = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(350) };
        sampler.Tick += (_, _) =>
        {
            var parts = new List<string>();
            var allTerminal = true;
            foreach (var row in _manager.Rows)
            {
                var name = row.State == DownloadState.Queued ? $"queue:{row.FileNameText}" : row.FileNameText;
                parts.Add($"{name}={row.State}");
                if (row.State is not (DownloadState.Completed or DownloadState.Cancelled or DownloadState.Error)) allTerminal = false;
            }
            try { File.AppendAllText(report, $"t{sw.ElapsedMilliseconds} " + string.Join(" | ", parts) + "\n"); } catch { }
            if (allTerminal)
            {
                sampler.Stop();
                try { File.AppendAllText(report, $"FINAL {string.Join(" | ", parts)}\n"); } catch { }
            }
            else if (sw.ElapsedMilliseconds > 90000)
            {
                sampler.Stop();
                try { File.AppendAllText(report, "TIMEOUT\n"); } catch { }
            }
        };
        sampler.Start();
    }

    private void RunSmoke(string url, string? dir, int? conns, (string action, int delayMs)[]? sequence,
        string? removeMode = null)
    {
        var row = _manager.AddPendingRow(url, dir, conns);
        if (sequence is null && removeMode is null)
        {
            _ = _manager.RunRowAsync(row);
            return;
        }
        if (removeMode is { } mode)
        {
            // Wait for the run to reach a terminal state, then exercise the
            // real removal path (RemoveRow) with the scripted file choice.
            var waitTimer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(250)
            };
            waitTimer.Tick += (_, _) =>
            {
                if (row.State is DownloadState.Running or DownloadState.Probing) return;
                waitTimer.Stop();
                RemoveRow(row, mode == "delete"
                    ? Gannet.Core.Engine.RowDeleteCleanupMode.PayloadAndControlFile
                    : Gannet.Core.Engine.RowDeleteCleanupMode.NeitherKeepAllFiles);
            };
            waitTimer.Start();
        }
        if (sequence is not null)
        {
            foreach (var (action, delayMs) in sequence)
            {
                var timer = new DispatcherTimer(DispatcherPriority.Background)
                {
                    Interval = TimeSpan.FromMilliseconds(delayMs)
                };
                timer.Tick += (_, _) =>
                {
                    timer.Stop();
                    switch (action)
                    {
                        case "pause": _manager.Pause(row); break;
                        case "resume": _manager.Resume(row); break;
                        case "cancel": _manager.Cancel(row); break;
                    }
                };
                timer.Start();
            }
        }
        _ = _manager.RunRowAsync(row);
    }

    // --- Drag-drop intake (M2, structured in docs/14-drop-acceptance.md) ---
    // Accepted drags enter the same offer path as a manual Add - the File
    // Info dialog with suggestion machinery - so no separate intake UI logic.
    // Rejection is always explicit: DragOver shows a no-drop cursor plus a
    // red basket shell with the reason, and OnDrop/Drop answers with the
    // status bar + an alert sound instead of silently swallowing the item.

    private void OnListDragOver(object sender, DragEventArgs e)
    {
        e.Effects = CanHandleDrop(e.Data) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    internal static DropClassification EvaluateDrop(IDataObject data) =>
        DropPayloadClassifier.Classify(GetDropText(data), GetDropPaths(data), IsFileInfoOpen());

    internal static bool CanHandleDrop(IDataObject data) => EvaluateDrop(data).Accepted;

    private static string? GetDropText(IDataObject data) =>
        data.GetDataPresent(DataFormats.Text, true) && data.GetData(DataFormats.Text, true) is string text
            ? text
            : null;

    private static string[]? GetDropPaths(IDataObject data) =>
        data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] files
            ? files
            : null;

    private async System.Threading.Tasks.Task CopyLocalFilesAsync(IReadOnlyList<string> paths)
    {
        var copied = 0;
        var failed = 0;
        foreach (var path in paths)
        {
            try
            {
                await _manager.AddLocalFileCopyAsync(path);
                copied++;
            }
            catch
            {
                failed++;
            }
        }
        StatusLine.Text = failed == 0
            ? $"Copied {copied} local file{(copied == 1 ? "" : "s")} into Downloads."
            : $"Copied {copied} local file{(copied == 1 ? "" : "s")}; {failed} failed.";
    }

    private void OnListDrop(object sender, DragEventArgs e) => QueueDroppedData(e);

    // The empty state, the tools page and the week view sit above the download
    // list, so each needs its own drop target: a drag over them would otherwise
    // be swallowed by an element with no AllowDrop. An accepted drop returns to
    // the list first so the new row is visible behind the Add dialog.
    private void OnOverlayDrop(object sender, DragEventArgs e) => QueueDroppedData(e, revealList: true);

    // Drop events are OLE callbacks: they run inside the SOURCE app's
    // DoDragDrop loop, and that loop cannot return until this handler does.
    // Opening the File Info dialog here (ShowDialog) therefore held the source
    // application blocked for as long as the dialog stayed open - Explorer and
    // browsers went "not responding" mid-drag and their next drag started from
    // a dead OLE loop (the "works once, then it sticks" report).
    //
    // The verdict is snapshotted while the OLE data object is still guaranteed
    // valid (the classifier copies text/paths into plain strings), and the
    // intake - which may open a modal dialog - runs on the dispatcher after
    // the drop has already been acknowledged.
    private void QueueDroppedData(DragEventArgs e, bool revealList = false, Window? basketOwner = null)
    {
        var verdict = EvaluateDrop(e.Data);
        e.Handled = true;
        QueueDroppedVerdict(verdict, revealList, basketOwner);
    }

    internal void QueueDroppedData(IDataObject data, Window? basketOwner = null)
        => QueueDroppedVerdict(EvaluateDrop(data), revealList: false, basketOwner);

    private void QueueDroppedVerdict(DropClassification verdict, bool revealList, Window? basketOwner)
    {
        if (!verdict.Accepted)
        {
            // Rejection is explicit: status bar text + alert sound. The
            // basket hot path shows the same reason as a red drag-over shell.
            ShowDropHint(verdict.Detail ?? "That item isn't a supported download.");
            return;
        }
        if (revealList)
        {
            if (_toolsViewActive) ShowTools(false);
            if (_scheduleViewActive) ToggleScheduleView();
        }
        Dispatcher.BeginInvoke(DispatcherPriority.Input,
            () => ApplyDroppedVerdict(verdict, smokeAutoStart: false, basketOwner));
    }

    private void OnOverlayDragOver(object sender, DragEventArgs e) => OnListDragOver(sender, e);

    // Scripted hooks reuse the exact production pipeline: --smoke-drop feeds
    // application text, --smoke-drop-file feeds a FileDrop data object. With
    // --smoke-info also passed, the offered dialog auto-Starts after probe.
    internal void AutoSmokeDropText(string text, bool smokeAutoStart = false)
    {
        var data = new DataObject();
        data.SetData(DataFormats.Text, text);
        OfferDroppedData(data, smokeAutoStart);
    }

    internal void AutoSmokeDropFile(string path, bool smokeAutoStart = false)
    {
        var data = new DataObject();
        data.SetData(DataFormats.FileDrop, new[] { path });
        OfferDroppedData(data, smokeAutoStart);
    }

    // Scripted drag-out probe: --smoke-dragout runs the same data builder
    // the real MouseMove drag uses and reports the offer/decline outcome on
    // the status line, so headless tests can assert the decision path.
    internal void AutoSmokeDragOutProbe()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            if (_manager.Rows.Count == 0)
            {
                StatusLine.Text = "dragout-declined: no rows";
                return;
            }
            // Probe the multi-row path with up to two completed files.
            var probeRows = _manager.Rows
                .Where(r => r.State is DownloadState.Completed or DownloadState.Seeding)
                .Take(2)
                .ToList();
            var list = probeRows.Count == 0 ? null : TryBuildFileDropList(probeRows);
            StatusLine.Text = list is null
                ? "dragout-declined"
                : "dragout-ok: " + string.Join(";", list.Cast<string>());
        });
    }

    internal void OfferDroppedData(IDataObject data, bool smokeAutoStart = false, Window? basketOwner = null)
        => ApplyDroppedVerdict(EvaluateDrop(data), smokeAutoStart, basketOwner);

    private void ApplyDroppedVerdict(DropClassification verdict, bool smokeAutoStart, Window? basketOwner)
    {
        if (!verdict.Accepted)
        {
            // Rejection is explicit: status bar text + alert sound. The
            // basket hot path shows the same reason as a red drag-over shell.
            ShowDropHint(verdict.Detail ?? "That item isn't a supported download.");
            return;
        }

        if (verdict.Url is { } url)
        {
            // Dropped links are implicit captures, so they follow the start-dialog
            // preference too; a manual Add URL still always opens the dialog.
            if (!_settings.ShowStartDialog)
            {
                CaptureUrl(url);
                return;
            }
            OpenFileInfoDialog(url, null, null, smokeAutoStart, ownerOverride: basketOwner);
            return;
        }

        if (verdict.Files is { } files)
        {
            if (verdict.Detail is { } note)
            {
                StatusLine.Text = note;
            }
            _ = CopyLocalFilesAsync(files);
        }
    }

    private void ShowDropHint(string message)
    {
        StatusLine.Text = message;
        try { System.Media.SystemSounds.Exclamation.Play(); } catch { }
    }

    // IDM's grid behavior: a right-click operates on the row under the
    // cursor, so pre-select that row before the context menu opens.
    private void OnListPreviewRightButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (HitListItem(e.OriginalSource as DependencyObject) is { } item)
        {
            if (!item.IsSelected)
            {
                Downloads.SelectedItems.Clear();
                item.IsSelected = true;
            }
            if (item.DataContext is DownloadRow row)
            {
                _rowMenuRow = row;
                // The right-click may land anywhere on the row; the popover
                // still hangs from the same top-right ⋯ trigger.
                _rowMenuAnchor = (FrameworkElement?)FindDescendant<Button>(item, b =>
                    System.Windows.Automation.AutomationProperties.GetName(b) == "More row actions")
                    ?? item;
            }
        }
    }

    private static T? FindDescendant<T>(DependencyObject? root, Func<T, bool> predicate)
        where T : DependencyObject
    {
        if (root is null) return null;
        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T match && predicate(match)) return match;
            if (FindDescendant<T>(child, predicate) is { } nested) return nested;
        }
        return null;
    }

    private static IEnumerable<T> EnumerateVisualDescendants<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is not System.Windows.Media.Visual) yield break;
        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in EnumerateVisualDescendants<T>(child)) yield return nested;
        }
    }

    private static DependencyObject? GetParentSafe(DependencyObject dep)
    {
        if (dep is System.Windows.ContentElement contentElement)
            return System.Windows.ContentOperations.GetParent(contentElement)
                ?? System.Windows.LogicalTreeHelper.GetParent(contentElement);
        if (dep is System.Windows.Media.Visual visual)
            return (DependencyObject?)System.Windows.Media.VisualTreeHelper.GetParent(visual)
                ?? System.Windows.LogicalTreeHelper.GetParent(visual);
        return System.Windows.LogicalTreeHelper.GetParent(dep);
    }

    private static ListViewItem? HitListItem(DependencyObject? source)
    {
        var dep = source;
        while (dep is not null && dep is not ListViewItem)
        {
            dep = GetParentSafe(dep);
        }
        return dep as ListViewItem;
    }

    private static T? FindAncestor<T>(DependencyObject? source) where T : DependencyObject
    {
        var dep = source;
        while (dep is not null && dep is not T)
        {
            dep = GetParentSafe(dep);
        }
        return dep as T;
    }

    private static bool IsRowActionSource(DependencyObject? source)
        => FindAncestor<Button>(source) is not null;

    // Drag-out (M2): pressing the left button inside a row and moving past
    // the system drag threshold offers the pressed row - or every selected
    // row when the press lands in a multi-row selection - as a FileDrop list,
    // draggable into Explorer or any shell drop target. Rows whose file is
    // missing on disk (error / cancelled without partial) are skipped.
    //
    // Two rules keep the second (and every later) drag alive:
    //  * DoDragDrop runs an OLE modal loop that owns the mouse until the drop.
    //    Called straight from WPF's MouseMove while the row still holds mouse
    //    capture, the loop ends without WPF ever seeing the mouse-up, the list
    //    keeps its press/selection gesture armed and the next press is eaten -
    //    the reported "first drag works, the second one sticks". Capture is
    //    released and the drag is queued on the dispatcher so it starts after
    //    WPF has finished the current input event.
    //  * Exactly one OLE drag at a time. Re-entering DoDragDrop nests two drag
    //    loops on the single STA thread and freezes the window.
    private System.Windows.Point? _dragStart;
    // Selection as it was before WPF processed the press. Clicking an already
    // selected row in Extended mode collapses the selection to that row, so the
    // multi-row list has to be captured here to keep the whole selection
    // draggable.
    private List<DownloadRow>? _dragRows;
    private bool _dragInProgress;

    // Drag-to-select (marquee), Explorer-style: press on empty space or
    // Alt+press a row, drag a rectangle, and every row it crosses is selected.
    // Ctrl or Shift keeps the pre-gesture selection and adds to it; Esc cancels
    // and restores it. Near the top/bottom edge the list auto-scrolls.
    private System.Windows.Point? _marqueeStart;
    private System.Windows.Point _marqueeCurrent;
    private List<DownloadRow>? _marqueeBaseSelection;
    private List<DownloadRow> _marqueeOriginalSelection = new();
    private readonly HashSet<DownloadRow> _marqueeSelected = new();
    private bool _marqueeActive;
    private DispatcherTimer? _marqueeScrollTimer;
    private ScrollViewer? _marqueeScrollViewer;

    private void OnListMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        // Row action buttons own the click; arming the drag tracker here would
        // turn a button drag into an OLE drag-out of the download file.
        if (IsRowActionSource(e.OriginalSource as DependencyObject))
        {
            _dragStart = null;
            return;
        }
        // Scrollbar presses scroll, they never select.
        if (FindAncestor<System.Windows.Controls.Primitives.ScrollBar>(e.OriginalSource as DependencyObject) is not null)
        {
            _dragStart = null;
            return;
        }
        var pressedItem = HitListItem(e.OriginalSource as DependencyObject);
        var altMarquee = (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Alt) != 0;
        if (pressedItem is null || altMarquee)
        {
            // Empty space (or Alt on a row, for a list with no empty space)
            // starts a selection rectangle instead of a file drag.
            BeginMarqueeSelection(e);
            return;
        }
        EndMarqueeSelection(releaseCapture: true);
        _dragStart = e.GetPosition(Downloads);
        _dragRows = Downloads.ItemContainerGenerator.ItemFromContainer(pressedItem) is DownloadRow row
                    && Downloads.SelectedItems.Contains(row)
                    && Downloads.SelectedItems.Count > 1
            ? Downloads.SelectedItems.Cast<DownloadRow>().ToList()
            : null;
    }

    // A completed press ends the gesture even when no drag ever ran, so a later
    // move cannot start a drag from a click the user already finished.
    private void OnListMouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (_marqueeActive)
        {
            EndMarqueeSelection(releaseCapture: true);
            return;
        }
        _dragStart = null;
        _dragRows = null;
    }

    private void OnListLostMouseCapture(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _dragStart = null;
        _dragRows = null;
        if (_marqueeActive) EndMarqueeSelection(releaseCapture: false);
    }

    private void BeginMarqueeSelection(System.Windows.Input.MouseButtonEventArgs e)
    {
        _dragStart = null;
        _dragRows = null;
        _marqueeStart = e.GetPosition(Downloads);
        _marqueeCurrent = _marqueeStart.Value;
        _marqueeOriginalSelection = Downloads.SelectedItems.Cast<DownloadRow>().ToList();
        var additive = (System.Windows.Input.Keyboard.Modifiers
            & (System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift)) != 0;
        _marqueeBaseSelection = additive ? new List<DownloadRow>(_marqueeOriginalSelection) : null;
        _marqueeSelected.Clear();
        // An explicit clear (rather than relying on WPF's click handling) is
        // what makes a plain empty-space press deselect everything.
        if (!additive) Downloads.SelectedItems.Clear();
        _marqueeActive = true;
        SelectionMarquee.Visibility = Visibility.Collapsed;
        Downloads.Focus();
        _marqueeScrollViewer ??= FindDescendant<ScrollViewer>(Downloads, _ => true);
        EnsureMarqueeScrollTimer();
        _marqueeScrollTimer!.Start();
        Downloads.CaptureMouse();
    }

    private void EndMarqueeSelection(bool releaseCapture)
    {
        var wasActive = _marqueeActive;
        _marqueeActive = false;
        _marqueeStart = null;
        _marqueeBaseSelection = null;
        _marqueeSelected.Clear();
        _marqueeScrollTimer?.Stop();
        SelectionMarquee.Visibility = Visibility.Collapsed;
        if (releaseCapture && Downloads.IsMouseCaptured) Downloads.ReleaseMouseCapture();
        if (wasActive && Downloads.SelectedItems.Count > 0)
            StatusLine.Text = $"{Downloads.SelectedItems.Count} selected.";
    }

    // Esc during a marquee restores the selection the gesture started with.
    private void CancelMarqueeSelection()
    {
        var original = _marqueeOriginalSelection.ToList();
        EndMarqueeSelection(releaseCapture: true);
        Downloads.SelectedItems.Clear();
        foreach (var row in original) Downloads.SelectedItems.Add(row);
        StatusLine.Text = "Selection canceled.";
    }

    private void EnsureMarqueeScrollTimer()
    {
        if (_marqueeScrollTimer is not null) return;
        _marqueeScrollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        _marqueeScrollTimer.Tick += (_, _) => MarqueeScrollTick();
    }

    private void MarqueeScrollTick()
    {
        if (!_marqueeActive || _marqueeScrollViewer is null) return;
        var direction = MarqueeSelection.AutoScrollDirection(
            _marqueeCurrent.Y, Downloads.ActualHeight, edge: 28);
        if (direction == 0) return;
        var before = _marqueeScrollViewer.VerticalOffset;
        _marqueeScrollViewer.ScrollToVerticalOffset(before + direction * 20);
        if (Math.Abs(_marqueeScrollViewer.VerticalOffset - before) < 0.5) return;
        Downloads.UpdateLayout();
        UpdateMarqueeSelection(_marqueeStart ?? _marqueeCurrent, _marqueeCurrent);
    }

    private void UpdateMarqueeSelection(System.Windows.Point start, System.Windows.Point current)
    {
        _marqueeCurrent = current;
        var rect = new Rect(start, current);
        if (rect.Width < SystemParameters.MinimumHorizontalDragDistance
            && rect.Height < SystemParameters.MinimumVerticalDragDistance) return;
        Canvas.SetLeft(SelectionMarquee, rect.X);
        Canvas.SetTop(SelectionMarquee, rect.Y);
        SelectionMarquee.Width = rect.Width;
        SelectionMarquee.Height = rect.Height;
        SelectionMarquee.Visibility = Visibility.Visible;

        var realized = new List<(DownloadRow Row, Rect Bounds)>();
        foreach (var item in EnumerateVisualDescendants<ListViewItem>(Downloads))
        {
            if (Downloads.ItemContainerGenerator.ItemFromContainer(item) is not DownloadRow row) continue;
            realized.Add((row, item.TransformToAncestor(Downloads)
                .TransformBounds(new Rect(item.RenderSize))));
        }
        var selection = MarqueeSelection.Resolve(
            realized, rect,
            _marqueeBaseSelection ?? Enumerable.Empty<DownloadRow>(),
            _marqueeSelected);
        ApplyMarqueeSelection(selection);
    }

    // Change only the rows whose membership changed; clearing and re-adding the
    // whole selection on every mouse move reset the list's anchor and fired a
    // burst of selection notifications.
    private void ApplyMarqueeSelection(HashSet<DownloadRow> desired)
    {
        foreach (var row in Downloads.SelectedItems.Cast<DownloadRow>().ToList())
            if (!desired.Contains(row)) Downloads.SelectedItems.Remove(row);
        foreach (var row in desired)
            if (!Downloads.SelectedItems.Contains(row)) Downloads.SelectedItems.Add(row);
    }

    // Entry-point mapping (Download Properties redesign spec):
    // - Completed + existing file on disk -> OpenFileOrFolder(row)
    // - Completed + missing file, or any other state (incl. Downloading/Paused) -> OpenRowProperties(focusUrl: false)
    // Progress dialog keeps its other entry points; double-click no longer activates it.
    private void OnRowDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (IsRowActionSource(e.OriginalSource as DependencyObject)) return;
        if (HitListItem(e.OriginalSource as DependencyObject) is null) return;
        if (Downloads.SelectedItem is not DownloadRow row) return;
        if (row.State == DownloadState.Completed && File.Exists(row.TargetPath))
        {
            OpenFileOrFolder(row);
            return;
        }
        OpenRowProperties(focusUrl: false);
    }

    private void OnListMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_marqueeActive)
        {
            if (e.LeftButton == System.Windows.Input.MouseButtonState.Pressed && _marqueeStart is { } marqueeStart)
                UpdateMarqueeSelection(marqueeStart, e.GetPosition(Downloads));
            return;
        }
        if (_dragInProgress) return;
        if (e.LeftButton != System.Windows.Input.MouseButtonState.Pressed || _dragStart is not { } start) return;
        var pos = e.GetPosition(Downloads);
        if (Math.Abs(pos.X - start.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(pos.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _dragStart = null; // a press starts at most one OLE drag
        var rows = _dragRows;
        _dragRows = null;
        if (HitListItem(e.OriginalSource as DependencyObject) is not { } item) return;
        if (Downloads.ItemContainerGenerator.ItemFromContainer(item) is not DownloadRow pressed) return;
        // Only reuse the snapshot when the drag still starts on a row that was
        // part of it; a press outside the selection drags just the pressed row.
        var dragRows = rows is not null && rows.Contains(pressed)
            ? rows
            : new List<DownloadRow> { pressed };
        if (TryBuildFileDropList(dragRows, out var skipped) is not { } list)
        {
            StatusLine.Text = "Drag-out skipped: no completed file is available on disk.";
            return;
        }
        // Never let a partial drop look like a full one.
        if (skipped > 0)
            StatusLine.Text = $"Dragging {list.Count} of {list.Count + skipped} files; "
                              + $"{skipped} skipped (not completed or missing).";
        var data = new DataObject();
        data.SetFileDropList(list);
        BeginDragOut(data);
    }

    private void BeginDragOut(IDataObject data)
    {
        if (_dragInProgress) return;
        _dragInProgress = true;
        // Hand the mouse back before OLE takes it: otherwise the row's capture
        // change happens inside the drag loop and WPF keeps the press armed.
        System.Windows.Input.Mouse.Capture(null);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            try
            {
                // Copy only. Allowing Move let Explorer relocate a completed
                // download out of its folder, after which the row's file was
                // gone and every later drag of that row declined.
                _ = DragDrop.DoDragDrop(Downloads, data, DragDropEffects.Copy);
            }
            catch
            {
                // no external receiver accepted the drag; nothing more to do
            }
            finally
            {
                _dragStart = null;
                _dragRows = null;
                _dragInProgress = false;
                System.Windows.Input.Mouse.Capture(null);
            }
        });
    }

    private static System.Collections.Specialized.StringCollection? TryBuildFileDropList(DownloadRow row)
        => TryBuildFileDropList(new[] { row }, out _);

    internal static System.Collections.Specialized.StringCollection? TryBuildFileDropList(IReadOnlyList<DownloadRow> rows)
        => TryBuildFileDropList(rows, out _);

    // Multi-row drag: one FileDrop entry per selected file whose payload is
    // complete on disk, without duplicates. A Running or Paused row may have a
    // partial target, so those are skipped rather than copied as a truncated
    // file. `skipped` counts rows that could not be offered.
    internal static System.Collections.Specialized.StringCollection? TryBuildFileDropList(
        IReadOnlyList<DownloadRow> rows, out int skipped)
    {
        var list = new System.Collections.Specialized.StringCollection();
        skipped = 0;
        foreach (var row in rows)
        {
            if (row.State is not (DownloadState.Completed or DownloadState.Seeding))
            {
                skipped++;
                continue;
            }
            if (string.IsNullOrEmpty(row.TargetPath) || !File.Exists(row.TargetPath))
            {
                skipped++;
                continue;
            }
            if (!list.Contains(row.TargetPath)) list.Add(row.TargetPath);
        }
        return list.Count == 0 ? null : list;
    }

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        if (Downloads.SelectedItem is DownloadRow row) OpenContainingFolder(row);
    }

    internal async void HandleCliCommand(
        string? url,
        string? savePath,
        string? fileName,
        bool silent,
        bool addToQueue,
        bool startQueue,
        bool exitOnComplete)
    {
        _startupDownloadIntake = true;
        ShowFromTray();

        if (!string.IsNullOrWhiteSpace(url))
        {
            var trimmedUrl = url.Trim();
            if (!Uri.TryCreate(trimmedUrl, UriKind.Absolute, out var uri) ||
                (uri.Scheme is not ("http" or "https") && !Gannet.Core.Engine.FtpProtocol.IsFtp(uri)))
            {
                StatusLine.Text = $"Ignored invalid CLI URL: {url}";
                if (!silent)
                {
                    MessageBox.Show(this,
                        Strings.Format("invalid-cli-url", url),
                        Strings.Get("gannet"), MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                return;
            }

            var targetDir = !string.IsNullOrWhiteSpace(savePath) ? savePath.Trim() : null;
            var targetName = !string.IsNullOrWhiteSpace(fileName) ? fileName.Trim() : null;

            if (silent)
            {
                var row = await AddDownloadAsync(new AddDownloadRequest(trimmedUrl, targetDir, null,
                    FileNameOverride: targetName, Deferred: addToQueue, Silent: true));
                if (row is not null)
                {
                    if (addToQueue)
                    {
                        StatusLine.Text = $"Added to queue (deferred): {targetName ?? trimmedUrl}";
                        // /q means "exit once this row finishes", so a deferred
                        // row is watched too: /a /s /q exits after the queue
                        // starts it and it completes.
                        if (exitOnComplete) WatchForExitOnComplete(row);
                    }
                    else
                    {
                        StatusLine.Text = $"Downloading: {targetName ?? trimmedUrl}";
                        if (exitOnComplete) WatchForExitOnComplete(row);
                    }
                }
            }
            else
            {
                var dialog = OpenFileInfoDialog(trimmedUrl, targetDir, null,
                    smokeMode: addToQueue ? "later" : null,
                    presetQueue: addToQueue ? "General" : null,
                    primeFileName: targetName);

                if (exitOnComplete && dialog?.TryGetResult(out _) == true && dialog.EagerRow is { } eager)
                {
                    WatchForExitOnComplete(eager);
                }
            }
        }

        if (startQueue)
        {
            StartQueueNow(SelectedQueueLane());
        }
    }

    private void WatchForExitOnComplete(DownloadRow row)
    {
        if (row.State == DownloadState.Completed)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                Application.Current.Shutdown();
            }));
            return;
        }

        System.ComponentModel.PropertyChangedEventHandler? handler = null;
        handler = (s, e) =>
        {
            if (e.PropertyName == nameof(DownloadRow.State) && row.State == DownloadState.Completed)
            {
                row.PropertyChanged -= handler;
                Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
                {
                    Application.Current.Shutdown();
                }));
            }
        };
        row.PropertyChanged += handler;
    }

    // --- Temporal queue matrix ------------------------------------------------
    // Monday normalization and midnight splitting/clipping live in Core so both
    // the canvas and the scheduler reason about one implementation.
    private static DateTime WeekStartFor(DateTime date) => ScheduleTimeline.WeekStart(date);

    private void ToggleScheduleView()
    {
        if (ScheduleView is null || DownloadView is null || SchedulerButton is null) return;
        if (_toolsViewActive) ShowTools(false);
        _scheduleViewActive = !_scheduleViewActive;
        ScheduleView.Visibility = _scheduleViewActive ? Visibility.Visible : Visibility.Collapsed;
        DownloadView.Visibility = _scheduleViewActive ? Visibility.Collapsed : Visibility.Visible;
        SchedulerButton.Tag = _scheduleViewActive ? "active" : null;
        if (!_scheduleViewActive)
        {
            RestoreNormalSidebarFromSchedule();
            StatusLine.Text = "Ready";
            return;
        }

        if (CategoryView is not null)
        {
            _categoryViewWasVisible = CategoryView.Visibility;
            CategoryView.Visibility = Visibility.Collapsed;
        }
        if (QueueView is not null)
        {
            _queueViewWasVisible = QueueView.Visibility;
            QueueView.Visibility = Visibility.Collapsed;
        }
        if (LibrarySectionLabel is not null) LibrarySectionLabel.Visibility = Visibility.Collapsed;
        if (RailSectionDivider is not null) RailSectionDivider.Visibility = Visibility.Collapsed;
        if (TransfersSectionLabel is not null) TransfersSectionLabel.Visibility = Visibility.Collapsed;
        if (ScheduleQueuesLabel is not null) ScheduleQueuesLabel.Visibility = Visibility.Visible;
        if (ScheduleQueueList is not null) ScheduleQueueList.Visibility = Visibility.Visible;

        _scheduleWeekStart = WeekStartFor(DateTime.Today);
        RefreshScheduleView();
        var offset = Math.Max(0, (DateTime.Now.Hour - 1) * ScheduleGrid.HourHeight);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,
            new Action(() => ScheduleScroll.ScrollToVerticalOffset(offset)));
        StatusLine.Text = "Schedule matrix: queue and Grabber windows for the selected week.";
    }

    private void RestoreNormalSidebarFromSchedule()
    {
        if (CategoryView is not null) CategoryView.Visibility = _categoryViewWasVisible;
        if (QueueView is not null) QueueView.Visibility = _queueViewWasVisible;
        if (LibrarySectionLabel is not null) LibrarySectionLabel.Visibility = _categoryViewWasVisible;
        if (RailSectionDivider is not null) RailSectionDivider.Visibility = _queueViewWasVisible;
        if (TransfersSectionLabel is not null) TransfersSectionLabel.Visibility = _queueViewWasVisible;
        if (ScheduleQueuesLabel is not null) ScheduleQueuesLabel.Visibility = Visibility.Collapsed;
        if (ScheduleQueueList is not null) ScheduleQueueList.Visibility = Visibility.Collapsed;
    }

    private void OnSchedulePrevWeek(object sender, RoutedEventArgs e)
    {
        _scheduleWeekStart = _scheduleWeekStart.AddDays(-7);
        RefreshScheduleView();
    }

    private void OnScheduleNextWeek(object sender, RoutedEventArgs e)
    {
        _scheduleWeekStart = _scheduleWeekStart.AddDays(7);
        RefreshScheduleView();
    }

    private void OnScheduleToday(object sender, RoutedEventArgs e)
    {
        _scheduleWeekStart = WeekStartFor(DateTime.Today);
        RefreshScheduleView();
        var offset = Math.Max(0, (DateTime.Now.Hour - 1) * ScheduleGrid.HourHeight);
        ScheduleScroll.ScrollToVerticalOffset(offset);
    }

    private void OnScheduleHowItWorks(object sender, RoutedEventArgs e)
    {
        if (HowItWorksPopup is null) return;
        HowItWorksPopup.IsOpen = !HowItWorksPopup.IsOpen;
    }

    private void OnScheduleOpenDialog(object sender, RoutedEventArgs e)
    {
        OpenQueueScheduler();
        if (_scheduleViewActive) RefreshScheduleView();
    }

    private void OnScheduleBlockClicked(object? sender, ScheduleBlockClickedEventArgs e)
        => OpenScheduleBlockEditor(e.Block);

    private void OpenScheduleBlockEditor(ScheduleBlock block)
    {
        if (block.Payload is GrabberProject project)
        {
            ScheduleGrabberProject(project);
        }
        else if (block.Payload is QueueDefinition definition)
        {
            OpenQueueScheduler(definition.Name);
        }
        if (_scheduleViewActive) RefreshScheduleView();
    }

    private void OnScheduleCreateRequested(object? sender, ScheduleCreateRequestedEventArgs e)
    {
        if (ScheduleCreatePopup is null || DragCreateQueueBox is null
            || DragCreateRangeText is null || DragCreateThisWeekRadio is null
            || DragCreateEveryWeekRadio is null || DragCreateErrorText is null) return;

        _dragCreateStart = e.Start;
        _dragCreateEnd = e.End;

        EnsureQueueDefinitions();
        DragCreateQueueBox.Items.Clear();
        var preferredIdx = -1;
        var mainIdx = -1;
        var idx = 0;
        foreach (var def in _settings.Queues)
        {
            if (string.IsNullOrWhiteSpace(def.Name)) continue;
            var item = new ComboBoxItem
            {
                Content = QueueDisplayName(def.Name),
                Tag = def.Name
            };
            DragCreateQueueBox.Items.Add(item);
            if (preferredIdx < 0 && TryParseClock(def.StartTime, out _)) preferredIdx = idx;
            if (mainIdx < 0 && QueueNames.IsMainQueue(def.Name)) mainIdx = idx;
            idx++;
        }

        if (DragCreateQueueBox.Items.Count > 0)
        {
            DragCreateQueueBox.SelectedIndex = preferredIdx >= 0 ? preferredIdx : (mainIdx >= 0 ? mainIdx : 0);
        }

        DragCreateRangeText.Text = $"{e.Start.ToString("ddd d MMM", CultureInfo.CurrentCulture)} {ScheduleFormat.FormatTimeRange(e.Start, e.End)}";
        DragCreateThisWeekRadio.IsChecked = false;
        DragCreateEveryWeekRadio.IsChecked = true;
        DragCreateErrorText.Visibility = Visibility.Collapsed;
        ScheduleCreatePopup.IsOpen = true;
    }

    private void OnDragCreateConfirm(object sender, RoutedEventArgs e)
    {
        var key = (DragCreateQueueBox?.SelectedItem as ComboBoxItem)?.Tag as string;
        var def = string.IsNullOrWhiteSpace(key) ? null : FindQueueDefinition(key);
        if (def is null)
        {
            if (DragCreateErrorText is not null)
            {
                DragCreateErrorText.Text = Strings.IsReady
                    ? Strings.GetOr("drag-create-no-queue", "Choose a queue.")
                    : "Choose a queue.";
                DragCreateErrorText.Visibility = Visibility.Visible;
            }
            return;
        }

        var end = _dragCreateEnd;
        var startText = _dragCreateStart.ToString("HH:mm", CultureInfo.InvariantCulture);
        var stopText = end.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (string.Equals(startText, stopText, StringComparison.Ordinal))
        {
            stopText = end.AddMinutes(-15).ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        def.StartTime = startText;
        def.StopTime = stopText;

        var dayMask = _dragCreateStart.DayOfWeek.ToMask();
        if (DragCreateThisWeekRadio?.IsChecked == true)
        {
            def.Days = (int)dayMask;
            def.OneTimeDate = _dragCreateStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        else
        {
            def.Days = def.Days == 0 ? (int)dayMask : (int)(((ScheduleDays)def.Days) | dayMask);
            def.OneTimeDate = "";
        }

        def.SchedulePaused = false;
        def.LastStartDay = "";
        // Periodic repeats are supported for every queue (see QueueScheduler.EvaluateQueue); preserve the queue's existing setting.

        _settings.Save();
        ScheduleNextWake();
        if (ScheduleCreatePopup is not null) ScheduleCreatePopup.IsOpen = false;
        RefreshScheduleView();
    }

    private void OnDragCreateCancel(object sender, RoutedEventArgs e)
    {
        if (ScheduleCreatePopup is not null) ScheduleCreatePopup.IsOpen = false;
    }

    private void OnPaintedSlotClicked(object? sender, SchedulePaintedSlotClickedEventArgs e)
    {
        if (PaintedSlotPopup is null || PaintedSlotQueueBox is null
            || PaintedSlotDaysText is null || PaintedSlotTimeText is null
            || PaintedSlotStatusText is null || PaintedSlotReasonText is null) return;

        _paintedSlotStart = e.Start;
        _paintedSlotEnd = e.End;

        EnsureQueueDefinitions();
        PaintedSlotQueueBox.Items.Clear();
        var mainIdx = -1;
        var idx = 0;
        foreach (var def in _settings.Queues)
        {
            if (string.IsNullOrWhiteSpace(def.Name)) continue;
            var item = new ComboBoxItem
            {
                Content = QueueDisplayName(def.Name),
                Tag = def.Name
            };
            PaintedSlotQueueBox.Items.Add(item);
            if (mainIdx < 0 && QueueNames.IsMainQueue(def.Name)) mainIdx = idx;
            idx++;
        }

        if (PaintedSlotQueueBox.Items.Count > 0)
        {
            PaintedSlotQueueBox.SelectedIndex = mainIdx >= 0 ? mainIdx : 0;
        }

        var recurring = ScheduledPainterMigration.HasRecurring(_settings.ScheduledPainters);
        var everyWeekText = Strings.IsReady
            ? Strings.GetOr("painted-slot-every-week", "Every week")
            : "Every week";
        var daysValue = recurring
            ? $"{e.Start.ToString("dddd", CultureInfo.CurrentCulture)} \u00b7 {everyWeekText}"
            : e.Start.ToString("dddd d MMM yyyy", CultureInfo.CurrentCulture);
        var daysLabel = Strings.IsReady ? Strings.GetOr("days-label", "Days") : "Days";
        var timeLabel = Strings.IsReady ? Strings.GetOr("start-time", "Start time") : "Start time";
        var statusValue = Strings.IsReady
            ? Strings.GetOr("painted-slot-inactive-status", "Inactive")
            : "Inactive";
        var reasonValue = Strings.IsReady
            ? Strings.GetOr("painted-slot-inactive-reason",
                "Painted slots don't run anything. Turn this into a schedule to run it automatically.")
            : "Painted slots don't run anything. Turn this into a schedule to run it automatically.";

        PaintedSlotDaysText.Text = $"{daysLabel}: {daysValue}";
        PaintedSlotTimeText.Text = $"{timeLabel}: {ScheduleFormat.FormatTimeRange(e.Start, e.End)}";
        PaintedSlotStatusText.Text = statusValue;
        PaintedSlotReasonText.Text = reasonValue;
        PaintedSlotPopup.IsOpen = true;
    }

    private void OnPaintedSlotDelete(object sender, RoutedEventArgs e)
    {
        ScheduleGrid?.RemovePaintedRange(_paintedSlotStart, _paintedSlotEnd);
        if (PaintedSlotPopup is not null) PaintedSlotPopup.IsOpen = false;
    }

    private void OnPaintedSlotClose(object sender, RoutedEventArgs e)
    {
        if (PaintedSlotPopup is not null) PaintedSlotPopup.IsOpen = false;
    }

    private void OnPaintedSlotEdit(object sender, RoutedEventArgs e)
    {
        var key = (PaintedSlotQueueBox?.SelectedItem as ComboBoxItem)?.Tag as string;
        var def = string.IsNullOrWhiteSpace(key) ? null : FindQueueDefinition(key);
        if (def is null) return;

        var startText = _paintedSlotStart.ToString("HH:mm", CultureInfo.InvariantCulture);
        var stopText = _paintedSlotEnd.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (string.Equals(startText, stopText, StringComparison.Ordinal))
        {
            stopText = _paintedSlotEnd.AddMinutes(-15).ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        def.StartTime = startText;
        def.StopTime = stopText;

        var dayMask = (ScheduleDays)_paintedSlotStart.DayOfWeek.ToMask();
        if (ScheduledPainterMigration.HasRecurring(_settings.ScheduledPainters))
        {
            def.Days = def.Days == 0 ? (int)dayMask : (int)(((ScheduleDays)def.Days) | dayMask);
            def.OneTimeDate = "";
        }
        else
        {
            def.Days = (int)dayMask;
            def.OneTimeDate = _paintedSlotStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        def.SchedulePaused = false;
        def.LastStartDay = "";
        def.IsPeriodic = false;

        _settings.Save();
        ScheduleNextWake();
        ScheduleGrid?.RemovePaintedRange(_paintedSlotStart, _paintedSlotEnd);
        if (PaintedSlotPopup is not null) PaintedSlotPopup.IsOpen = false;
        RefreshScheduleView();
    }

    private void OnScheduleBlockMoved(object? sender, ScheduleBlockMovedEventArgs e)
    {
        if (e.Block.Payload is QueueDefinition def0)
        {
            var def = FindQueueDefinition(def0.Name) ?? def0;
            def.StartTime = e.NewStart.ToString("HH:mm", CultureInfo.InvariantCulture);
            def.StopTime = e.NewEnd.ToString("HH:mm", CultureInfo.InvariantCulture);
            var oldMask = e.Block.Start.DayOfWeek.ToMask();
            var newMask = e.NewStart.DayOfWeek.ToMask();
            if (oldMask != newMask)
            {
                var m = ((ScheduleDays)def.Days & ~oldMask) | newMask;
                def.Days = (int)(m == ScheduleDays.None ? newMask : m);
            }
            if (!string.IsNullOrEmpty(def.OneTimeDate))
            {
                def.OneTimeDate = e.NewStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }
            def.LastStartDay = "";
            _settings.Save();
            ScheduleNextWake();
        }
        RefreshScheduleView();
    }

    private void OnScheduleBlockMenuAction(object? sender, ScheduleBlockMenuActionEventArgs e)
    {
        switch (e.Action)
        {
            case "edit":
                OpenScheduleBlockEditor(e.Block);
                break;
            case "start":
                if (e.Block.Payload is QueueDefinition startDef)
                {
                    StartQueueNow(startDef.Name);
                    RefreshScheduleView();
                }
                else if (e.Block.Payload is GrabberProject startProject)
                {
                    ScheduleGrabberProject(startProject);
                }
                break;
            case "skip":
                if (e.Block.Payload is QueueDefinition skipDef0)
                {
                    var def = FindQueueDefinition(skipDef0.Name) ?? skipDef0;
                    if (def.IsPeriodic)
                    {
                        RuntimeFor(def.Name).LastPeriodicStart = DateTime.Now;
                    }
                    else
                    {
                        def.LastStartDay = e.Block.Start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                        _settings.Save();
                    }
                    RefreshScheduleView();
                }
                break;
            case "pause":
                if (e.Block.Payload is QueueDefinition pauseDef0)
                {
                    var def = FindQueueDefinition(pauseDef0.Name) ?? pauseDef0;
                    def.SchedulePaused = !def.SchedulePaused;
                    _settings.Save();
                    ScheduleNextWake();
                    RefreshScheduleView();
                }
                break;
            case "delete":
                DeleteScheduleBlock(e.Block);
                break;
        }
    }

    private void OnScheduleBlockDeleteRequested(object? sender, ScheduleBlockClickedEventArgs e)
        => DeleteScheduleBlock(e.Block);

    private void DeleteScheduleBlock(ScheduleBlock block)
    {
        var confirm = new ConfirmPromptDialog(
            Strings.Get("scheduler"),
            Strings.Format("delete-schedule-confirm-format", block.Title),
            null,
            confirmText: Strings.Get("delete-schedule"),
            cancelText: Strings.Get("cancel"),
            isDestructive: true)
        {
            Owner = this
        };
        if (confirm.ShowDialog() != true) return;
        if (block.Payload is QueueDefinition delDef0)
        {
            var def = FindQueueDefinition(delDef0.Name) ?? delDef0;
            def.StartTime = "";
            def.StopTime = "";
            def.OneTimeDate = "";
            def.IsPeriodic = false;
            _settings.Save();
            ScheduleNextWake();
        }
        else if (block.Payload is GrabberProject delProject)
        {
            delProject.ScheduleMode = "none";
            _settings.Save();
        }
        RefreshScheduleView();
    }

    private void OnDismissScheduleHint(object sender, RoutedEventArgs e)
    {
        _settings.ScheduleHintDismissed = true;
        _settings.Save();
        if (ScheduleHintBar is not null)
            ScheduleHintBar.Visibility = Visibility.Collapsed;
    }

    private sealed class ScheduleQueueNavItem
    {
        public string Key { get; init; } = "";
        public string DisplayName { get; init; } = "";
        public Brush DotBrush { get; init; } = Brushes.Gray;
        public string NextText { get; init; } = "";
        public FrameworkElement Content { get; init; } = null!;
        public string AutomationName => string.IsNullOrEmpty(NextText) ? DisplayName : $"{DisplayName}, {NextText}";
    }

    private void RefreshScheduleSidebarQueues(IReadOnlyList<ScheduleBlock> blocks)
    {
        if (ScheduleQueueList is null) return;
        EnsureQueueDefinitions();

        var tz = TimeZoneInfo.Local;
        var nowUtc = DateTimeOffset.UtcNow;
        var rangeEndUtc = nowUtc.AddDays(14);

        var nameBrush = (TryFindResource("TextPrimaryBrush") as Brush) ?? Brushes.White;
        var subBrush = (TryFindResource("TextMutedBrush") as Brush) ?? Brushes.Gray;

        ScheduleQueueNavItem MakeNavItem(string key, string displayName, Brush dotBrush, string nextText)
        {
            var textCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center, MaxWidth = 175 };
            textCol.Children.Add(new TextBlock
            {
                Text = displayName,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = nameBrush,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            textCol.Children.Add(new TextBlock
            {
                Text = nextText,
                FontSize = 11,
                Foreground = subBrush,
                Margin = new Thickness(0, 1, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(new System.Windows.Shapes.Ellipse
            {
                Width = 8,
                Height = 8,
                Fill = dotBrush,
                Margin = new Thickness(2, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            row.Children.Add(textCol);

            return new ScheduleQueueNavItem
            {
                Key = key,
                DisplayName = displayName,
                DotBrush = dotBrush,
                NextText = nextText,
                Content = row
            };
        }

        var items = new List<ScheduleQueueNavItem>();
        var customIndex = 0;
        foreach (var def in _settings.Queues)
        {
            if (string.IsNullOrWhiteSpace(def.Name)) continue;
            var accent = QueueColors.AccentFor(def.Name, customIndex++);
            var dotBrush = QueueColors.Brush(accent, 0xFF);
            var displayName = QueueDisplayName(def.Name);

            string nextText;
            if (def.SchedulePaused)
            {
                nextText = Strings.IsReady ? Strings.GetOr("chip-paused", "Paused") : "Paused";
            }
            else if (!TryParseClock(def.StartTime, out var start))
            {
                nextText = Strings.IsReady ? Strings.GetOr("manual", "Manual") : "Manual";
            }
            else
            {
                var hasStop = TryParseClock(def.StopTime, out var stop) && stop != start;
                var days = (ScheduleDays)def.Days & ScheduleDays.EveryDay;
                var windows = QueueWindowCalculator.GetWindows(
                    days,
                    TimeOnly.FromTimeSpan(start),
                    hasStop ? TimeOnly.FromTimeSpan(stop) : null,
                    nowUtc,
                    rangeEndUtc,
                    tz);
                if (!string.IsNullOrEmpty(def.OneTimeDate))
                {
                    windows = windows.Where(w =>
                        w.StartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) == def.OneTimeDate).ToList();
                }
                var future = windows.FirstOrDefault(occ => occ.StartUtc > nowUtc);
                if (future is null)
                {
                    nextText = Strings.IsReady ? Strings.GetOr("nothing-scheduled", "Nothing scheduled") : "Nothing scheduled";
                }
                else
                {
                    var startLocal = TimeZoneInfo.ConvertTime(future.StartUtc, tz).DateTime;
                    var whenText = startLocal.ToString("ddd HH:mm", CultureInfo.CurrentCulture);
                    var relative = ScheduleFormat.FormatRelative(future.StartUtc, nowUtc);
                    nextText = Strings.IsReady
                        ? Strings.Format("sidebar-next-format", whenText, relative)
                        : $"{whenText} ({relative})";
                }
            }

            items.Add(MakeNavItem(def.Name, displayName, dotBrush, nextText));
        }

        var emerald = (TryFindResource("EmeraldBrush") as Brush) ?? QueueColors.Brush(0x34, 0xD3, 0x99);
        var grabberLabel = Strings.IsReady ? Strings.GetOr("grabber", "Grabber") : "Grabber";
        var nowLocal = DateTime.Now;
        var nextGrabber = blocks
            .Where(b => b.Payload is GrabberProject && b.Start > nowLocal)
            .OrderBy(b => b.Start)
            .FirstOrDefault();
        string grabberNextText;
        if (nextGrabber is not null)
        {
            var whenText = nextGrabber.Start.ToString("ddd HH:mm", CultureInfo.CurrentCulture);
            var startUtc = new DateTimeOffset(DateTime.SpecifyKind(nextGrabber.Start, DateTimeKind.Local));
            var relative = ScheduleFormat.FormatRelative(startUtc, nowUtc);
            grabberNextText = Strings.IsReady
                ? Strings.Format("sidebar-next-format", whenText, relative)
                : $"{whenText} ({relative})";
        }
        else
        {
            grabberNextText = Strings.IsReady ? Strings.GetOr("nothing-scheduled", "Nothing scheduled") : "Nothing scheduled";
        }
        items.Add(MakeNavItem("grabber", grabberLabel, emerald, grabberNextText));

        _suppressScheduleQueueNavSelection = true;
        try
        {
            ScheduleQueueList.Items.Clear();
            foreach (var item in items)
                ScheduleQueueList.Items.Add(item);

            if (_scheduleHighlightKey is not null)
            {
                ScheduleQueueList.SelectedItem = items.FirstOrDefault(i =>
                    string.Equals(i.Key, _scheduleHighlightKey, StringComparison.Ordinal));
            }
        }
        finally
        {
            _suppressScheduleQueueNavSelection = false;
        }
    }

    private void OnScheduleQueueListPreviewMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is not ListView list || e.OriginalSource is not DependencyObject dep) return;
        var container = ItemsControl.ContainerFromElement(list, dep) as ListViewItem;
        if (container?.DataContext is ScheduleQueueNavItem item
            && container.IsSelected
            && string.Equals(_scheduleHighlightKey, item.Key, StringComparison.Ordinal))
        {
            _scheduleHighlightKey = null;
            _suppressScheduleQueueNavSelection = true;
            try
            {
                list.SelectedIndex = -1;
            }
            finally
            {
                _suppressScheduleQueueNavSelection = false;
            }
            RefreshScheduleView();
            e.Handled = true;
        }
    }

    private void OnScheduleQueueNavSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressScheduleQueueNavSelection) return;
        if (ScheduleQueueList?.SelectedItem is not ScheduleQueueNavItem item)
        {
            if (_scheduleHighlightKey is not null)
            {
                _scheduleHighlightKey = null;
                RefreshScheduleView();
            }
            return;
        }
        _scheduleHighlightKey = string.Equals(_scheduleHighlightKey, item.Key, StringComparison.Ordinal)
            ? null
            : item.Key;
        RefreshScheduleView();
    }

    private void RefreshScheduleView()
    {
        if (ScheduleGrid is null || ScheduleDayHeaders is null || ScheduleRangeText is null
            || ScheduleZoneText is null || ScheduleNextText is null
            || ScheduleEmpty is null) return;

        var headers = new List<ScheduleDayHeader>();
        for (var day = 0; day < 7; day++)
        {
            var date = _scheduleWeekStart.AddDays(day);
            headers.Add(new ScheduleDayHeader
            {
                DayLabel = date.ToString("ddd").ToUpperInvariant(),
                DateLabel = date.ToString("MMM d"),
                IsToday = date.Date == DateTime.Today
            });
        }
        ScheduleDayHeaders.ItemsSource = headers;
        ScheduleRangeText.Text = ScheduleFormat.FormatWeekRange(_scheduleWeekStart);
        ScheduleZoneText.Text = ScheduleFormat.FormatZoneLabel(TimeZoneInfo.Local);
        ScheduleNextText.Text = BuildNextRunChipText();

        var blocks = BuildScheduleBlocks();
        RebuildScheduleLegend(blocks);
        RefreshScheduleSidebarQueues(blocks);
        RefreshScheduleSpeedBox();

        ScheduleGrid.Now = DateTime.Now;
        var keepRecurring = ScheduledPainterMigration.HasRecurring(_settings.ScheduledPainters);
        ScheduleGrid.SetSchedule(_scheduleWeekStart, blocks, preservePaintedAcrossWeeks: keepRecurring);
        if (!keepRecurring)
        {
            var persisted = ScheduledPainterMigration.Find(_settings.ScheduledPainters, _scheduleWeekStart);
            ScheduleGrid.RestorePaintedState(persisted);
        }
        ScheduleEmpty.Visibility = blocks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (ScheduleHintBar is not null)
        {
            ScheduleHintBar.Visibility = (_scheduleViewActive && !_settings.ScheduleHintDismissed && blocks.Count > 0)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
    }

    private void RebuildScheduleLegend(IReadOnlyList<ScheduleBlock> blocks)
    {
        if (ScheduleLegendChips is null) return;
        ScheduleLegendChips.Children.Clear();
        EnsureQueueDefinitions();

        Button MakeChip(string key, string display, int count, Brush dotBrush)
        {
            var hidden = _scheduleHiddenLanes.Contains(key);
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(new TextBlock
            {
                Text = "\u25CF",
                Foreground = dotBrush,
                FontSize = 10,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 5, 0)
            });
            content.Children.Add(new TextBlock
            {
                Text = $"{display} ({count})",
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center
            });

            var chip = new Button
            {
                Content = content,
                Tag = key,
                Height = 26,
                Padding = new Thickness(8, 0, 8, 0),
                Margin = new Thickness(0, 0, 6, 0),
                Opacity = hidden ? 0.45 : 1.0
            };
            if (TryFindResource("GhostButtonStyle") is Style ghostStyle)
                chip.Style = ghostStyle;
            System.Windows.Automation.AutomationProperties.SetName(chip, display);
            chip.Click += (_, _) =>
            {
                if (!_scheduleHiddenLanes.Add(key))
                    _scheduleHiddenLanes.Remove(key);
                RefreshScheduleView();
            };
            return chip;
        }

        var customIndex = 0;
        foreach (var def in _settings.Queues)
        {
            if (string.IsNullOrWhiteSpace(def.Name)) continue;
            var accent = QueueColors.AccentFor(def.Name, customIndex++);
            var count = blocks.Count(b => ReferenceEquals(b.Payload, def));
            var hasSchedule = TryParseClock(def.StartTime, out _);
            if (count == 0 && !hasSchedule && !_scheduleHiddenLanes.Contains(def.Name)) continue;

            var dotBrush = new SolidColorBrush(accent);
            dotBrush.Freeze();
            ScheduleLegendChips.Children.Add(MakeChip(def.Name, QueueDisplayName(def.Name), count, dotBrush));
        }

        var grabberCount = blocks.Count(b => b.Payload is GrabberProject);
        var hasScheduledGrabber = _settings.GrabberProjects.Any(
            p => GrabberSchedule.ParseMode(p.ScheduleMode) != GrabberScheduleMode.None);
        if (grabberCount > 0 || hasScheduledGrabber || _scheduleHiddenLanes.Contains("grabber"))
        {
            var emerald = (TryFindResource("EmeraldBrush") as Brush) ?? Brushes.Gray;
            var grabberLabel = Strings.IsReady ? Strings.GetOr("grabber", "Grabber") : "Grabber";
            ScheduleLegendChips.Children.Add(MakeChip("grabber", grabberLabel, grabberCount, emerald));
        }
    }

    private void RefreshScheduleSpeedBox()
    {
        if (ScheduleSpeedBox is null) return;
        _suppressSpeedEvent = true;
        try
        {
            ScheduleSpeedBox.Items.Clear();
            var unlimitedText = Strings.IsReady
                ? Strings.GetOr("speed-unlimited", "Unlimited")
                : "Unlimited";
            var presets = new (int Kb, string Label)[]
            {
                (0, unlimitedText),
                (512, "512 KB/s"),
                (1024, "1 MB/s"),
                (2048, "2 MB/s"),
                (5120, "5 MB/s"),
                (10240, "10 MB/s")
            };

            var currentKb = Math.Max(0, _settings.SpeedLimitKbPerSec);
            var hasCurrent = false;
            ComboBoxItem? selected = null;
            foreach (var (kb, label) in presets)
            {
                var item = new ComboBoxItem { Content = label, Tag = kb };
                ScheduleSpeedBox.Items.Add(item);
                if (kb == currentKb)
                {
                    hasCurrent = true;
                    selected = item;
                }
            }

            if (!hasCurrent)
            {
                var customItem = new ComboBoxItem { Content = $"{currentKb} KB/s", Tag = currentKb };
                ScheduleSpeedBox.Items.Add(customItem);
                selected = customItem;
            }

            ScheduleSpeedBox.SelectedItem = selected;
        }
        finally
        {
            _suppressSpeedEvent = false;
        }
    }

    private void OnScheduleSpeedChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSpeedEvent) return;
        if (ScheduleSpeedBox?.SelectedItem is ComboBoxItem { Tag: int kb })
        {
            _settings.SpeedLimitKbPerSec = Math.Max(0, kb);
            _settings.Save();
        }
    }

    private void OnSchedulePaintedSlotsChanged(object? sender, EventArgs e)
    {
        // Persistence is the explicit contract of this grid: the painted mask
        // survives closing/reopening Gannet. Recurring masks are replaced as one
        // unit; a one-time mask is keyed to its Monday-based week.
        var recurring = ScheduledPainterMigration.HasRecurring(_settings.ScheduledPainters);
        var kind = recurring ? "recurring-weekly" : "one-time";
        var snapshot = ScheduleGrid.CapturePaintedState(kind, DateTimeOffset.UtcNow);
        _settings.ScheduledPainters = ScheduledPainterMigration.Replace(
            _settings.ScheduledPainters, snapshot, replaceRecurring: recurring);
        _settings.Save();
    }

    private string BuildNextRunChipText()
    {
        EnsureQueueDefinitions();
        var tz = TimeZoneInfo.Local;
        var nowUtc = DateTimeOffset.UtcNow;
        var rangeEndUtc = nowUtc.AddDays(14);
        (string DisplayName, DateTimeOffset StartUtc)? best = null;

        foreach (var def in _settings.Queues)
        {
            if (def.SchedulePaused || string.IsNullOrWhiteSpace(def.Name)) continue;
            if (!TryParseClock(def.StartTime, out var start)) continue;

            var hasStop = TryParseClock(def.StopTime, out var stop) && stop != start;
            var days = (ScheduleDays)def.Days & ScheduleDays.EveryDay;
            var windows = QueueWindowCalculator.GetWindows(
                days,
                TimeOnly.FromTimeSpan(start),
                hasStop ? TimeOnly.FromTimeSpan(stop) : null,
                nowUtc,
                rangeEndUtc,
                tz);
            if (!string.IsNullOrEmpty(def.OneTimeDate))
            {
                windows = windows.Where(w =>
                    w.StartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) == def.OneTimeDate).ToList();
            }
            var displayName = QueueDisplayName(def.Name);

            var running = windows.FirstOrDefault(occ => occ.StartUtc <= nowUtc && nowUtc < occ.EndUtc);
            if (running is not null)
            {
                var endLocal = TimeZoneInfo.ConvertTime(running.EndUtc, tz).DateTime;
                var endShort = ScheduleFormat.FormatClock(endLocal);
                return Strings.IsReady
                    ? Strings.Format("next-chip-running-format", displayName, endShort)
                    : $"{displayName} \u00b7 running until {endShort}";
            }

            var future = windows.FirstOrDefault(occ => occ.StartUtc > nowUtc);
            if (future is not null && (best is null || future.StartUtc < best.Value.StartUtc))
            {
                best = (displayName, future.StartUtc);
            }
        }

        if (best is null)
        {
            return Strings.IsReady
                ? Strings.GetOr("nothing-scheduled", "Nothing scheduled")
                : "Nothing scheduled";
        }

        var bestStartLocal = TimeZoneInfo.ConvertTime(best.Value.StartUtc, tz).DateTime;
        var whenText = bestStartLocal.ToString("ddd HH:mm", CultureInfo.CurrentCulture);
        var relative = ScheduleFormat.FormatRelative(best.Value.StartUtc, nowUtc);
        return Strings.IsReady
            ? Strings.Format("next-chip-format", best.Value.DisplayName, whenText, relative)
            : $"Next: {best.Value.DisplayName} \u00b7 {whenText} ({relative})";
    }

    private List<ScheduleBlock> BuildScheduleBlocks()
    {
        var blocks = new List<ScheduleBlock>();
        EnsureQueueDefinitions();
        var customIndex = 0;

        var tz = TimeZoneInfo.Local;
        var rangeStartUtc = new DateTimeOffset(_scheduleWeekStart.Date, tz.GetUtcOffset(_scheduleWeekStart.Date));

        foreach (var def in _settings.Queues)
        {
            if (string.IsNullOrWhiteSpace(def.Name)) continue;
            var colors = ScheduleQueueColors(def.Name, customIndex++);
            if (_scheduleHiddenLanes.Contains(def.Name)) continue;
            if (!TryParseClock(def.StartTime, out var start)) continue;

            var hasStop = TryParseClock(def.StopTime, out var stop) && stop != start;
            var waiting = _manager.Rows.Count(row =>
                string.Equals(row.Queue, def.Name, StringComparison.Ordinal)
                && row.State == DownloadState.Queued);
            var title = ScheduleQueueLabel(def.Name);
            var detail = def.IsPeriodic
                ? $"Every {Math.Max(1, def.PeriodMinutes)} min \u00b7 {waiting} waiting"
                : $"{waiting} {(waiting == 1 ? "file" : "files")} waiting";

            var windows = QueueWindowCalculator.GetWindows(
                (ScheduleDays)def.Days & ScheduleDays.EveryDay,
                TimeOnly.FromTimeSpan(start),
                hasStop ? TimeOnly.FromTimeSpan(stop) : null,
                rangeStartUtc.AddDays(-1),
                rangeStartUtc.AddDays(8),
                tz);
            if (!string.IsNullOrEmpty(def.OneTimeDate))
            {
                windows = windows.Where(w =>
                    w.StartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) == def.OneTimeDate).ToList();
            }
            var highlighted = _scheduleHighlightKey is not null
                && string.Equals(def.Name, _scheduleHighlightKey, StringComparison.Ordinal);
            foreach (var occ in windows)
            {
                AddScheduleSegments(blocks, occ.StartUtc.LocalDateTime, occ.EndUtc.LocalDateTime,
                    title, detail, colors, def, compact: false, highlighted: highlighted);
            }
        }

        if (_scheduleHiddenLanes.Contains("grabber")) return blocks;

        var grabberHighlighted = string.Equals(_scheduleHighlightKey, "grabber", StringComparison.Ordinal);
        var blockText = ThemeManager.GetBrush("TextPrimaryBrush");
        var grabberColors = (QueueColors.Brush(0x34, 0xD3, 0x99, 0x24),
            QueueColors.Brush(0x34, 0xD3, 0x99, 0x80),
            blockText);

        foreach (var project in _settings.GrabberProjects)
        {
            var mode = GrabberSchedule.ParseMode(project.ScheduleMode);
            if (mode == GrabberScheduleMode.None) continue;

            var action = GrabberSchedule.ActionFor(project) switch
            {
                GrabberScheduleAction.ExploreOnly => "Explore only",
                GrabberScheduleAction.DownloadChecked => "Download checked",
                _ => "Explore + download"
            };

            if (mode == GrabberScheduleMode.Once)
            {
                if (!GrabberSchedule.TryParseOnceStart(project.ScheduleStart, out var from)) continue;
                var to = from.AddMinutes(30);
                if (GrabberSchedule.TryParseClock(project.ScheduleStop, out var onceStop))
                {
                    to = from.Date + onceStop;
                    if (to <= from) to = to.AddDays(1);
                }
                AddScheduleSegments(blocks, from, to, project.Name, action, grabberColors,
                    project, compact: true, highlighted: grabberHighlighted);
                continue;
            }

            if (!GrabberSchedule.TryParseClock(project.ScheduleStart, out var start)) continue;
            var hasStop = GrabberSchedule.TryParseClock(project.ScheduleStop, out var stop);
            for (var day = 0; day < 7; day++)
            {
                var dayStart = _scheduleWeekStart.AddDays(day);
                if (!GrabberSchedule.IsDaySelected(project.ScheduleDays, dayStart.DayOfWeek)) continue;
                var from = dayStart + start;
                var to = hasStop ? dayStart + stop : from.AddHours(1);
                if (to <= from) to = to.AddDays(1);
                var detail = $"Every {Math.Max(1, project.SchedulePeriodMinutes)} min \u00b7 {action}";
                AddScheduleSegments(blocks, from, to, project.Name, detail, grabberColors,
                    project, compact: false, highlighted: grabberHighlighted);
            }
        }

        return blocks;
    }

    private void AddScheduleSegments(List<ScheduleBlock> blocks, DateTime from, DateTime to,
        string title, string detail, (Brush Fill, Brush Stroke, Brush Text) colors,
        object payload, bool compact, bool highlighted = false)
    {
        var effectiveEnd = to <= from ? from.AddMinutes(30) : to;
        foreach (var (start, end) in ScheduleTimeline.SplitAndClip(from, to, _scheduleWeekStart))
        {
            blocks.Add(new ScheduleBlock
            {
                Title = title,
                Detail = detail,
                Start = start,
                End = end,
                Fill = colors.Fill,
                Stroke = colors.Stroke,
                Foreground = colors.Text,
                Payload = payload,
                IsCompact = compact,
                ContinuesFromPreviousDay = start > from,
                ContinuesToNextDay = end < effectiveEnd,
                IsHighlighted = highlighted
            });
        }
    }

    private static (Brush Fill, Brush Stroke, Brush Text) ScheduleQueueColors(string lane, int index)
        => QueueColors.ForQueue(lane, index);

    private static string ScheduleQueueLabel(string lane) => QueueDisplayName(lane);

    // --- FF-0018 FTP listing smoke -----------------------------------------
    // Runs the real Site Grabber against an ftp:// directory served by the
    // harness fixture: explores the listing, checks exactly one file, starts
    // its download through the existing FTP path, and reports the listing
    // mode, the entry counts, the selected/downloaded rows and the number of
    // LIST/MLSD commands the server saw. Zero recursion is proven by the
    // server log: exactly one listing command for one directory.
    internal async System.Threading.Tasks.Task AutoSmokeGrabberFtpAsync(
        string report, string ftpUrl, string? outDirectory, string? serverLogPath)
    {
        var lines = new List<string>();
        GrabberDialog? grabber = null;
        DownloadRow? downloaded = null;
        try
        {
            outDirectory ??= Path.Combine(Path.GetTempPath(), "gannet-ftp-grabber-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(outDirectory);

            var project = new GrabberProject
            {
                Id = "smoke-ftp-" + Guid.NewGuid().ToString("N"),
                Name = "Smoke FTP listing project",
                StartUrl = ftpUrl,
                Template = "custom",
                SaveMode = "folder",
                SaveDirectory = outDirectory,
                UseRelativeSubfolders = false,
                AddCheckedToMainList = false,
                FileInclude = ["*"]
            };

            grabber = new GrabberDialog(project, _settings, _manager, Persist) { Owner = this };
            grabber.Show();
            grabber.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var result = await new GrabberCrawler(
                ftpProxy: DownloadManager.ResolveFtpProxyForCrawl(_settings, project.StartUrl))
                .CrawlAsync(project, null, cts.Token);
            grabber.ApplyScheduledResult(result, "Exploration finished");
            grabber.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);

            lines.Add($"URL={result.StartUrl}");
            lines.Add($"LISTING_MODE={result.ListingMode}");
            lines.Add($"DIRECTORIES={result.Pages.Count}");
            lines.Add($"FILES={result.Files.Count}");
            lines.Add($"ISSUES={result.Issues.Count}");

            var target = result.Files.FirstOrDefault(file => !file.IsPage);
            if (target is null)
            {
                lines.Add("RESULT=no-files");
                SmokeWrite(report, lines.ToArray());
                return;
            }

            // One file selected, one download started, through the same
            // mapping the "Download checked" button uses.
            grabber.SmokeCheckOnly(target.Url);
            grabber.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
            grabber.SmokeDownloadChecked();
            grabber.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
            downloaded = _manager.Rows.LastOrDefault(row => row.Url == target.Url);

            lines.Add($"SELECTED={target.FileName}");
            lines.Add($"ROW={(downloaded is null ? "none" : ((int)downloaded.State).ToString())}");
            lines.Add($"ROW_TARGET={downloaded?.TargetPath ?? ""}");

            var waited = 0;
            while (waited < 1200
                   && downloaded is not null
                   && downloaded.State is DownloadState.Running or DownloadState.Probing or DownloadState.Queued
                        or DownloadState.Paused)
            {
                await System.Threading.Tasks.Task.Delay(250);
                waited += 250;
            }

            lines.Add($"ROW_STATE={(downloaded is null ? "none" : ((int)downloaded.State).ToString())}");
            lines.Add($"ROW_BYTES={downloaded?.Downloaded ?? 0}");
            var expectedBytes = File.Exists(downloaded?.TargetPath)
                ? new FileInfo(downloaded!.TargetPath).Length
                : 0;
            lines.Add($"FILE_BYTES={expectedBytes}");
            lines.Add($"BYTES_MATCH={downloaded is not null
                && downloaded.TargetPath.Length > 0
                && (downloaded.Downloaded > 0 || expectedBytes > 0)}");

            // Counted after the download settles so the log includes the
            // transfer commands, not only the opening transaction.
            var recursion = CountServerListingCommands(serverLogPath);
            lines.Add($"LISTING_COMMANDS={recursion.mlsd + recursion.list}");
            lines.Add($"MLSD_COMMANDS={recursion.mlsd}");
            lines.Add($"LIST_COMMANDS={recursion.list}");
            lines.Add($"RETR_COMMANDS={recursion.retr}");
            // A recursive crawl would have listed the child directory too.
            lines.Add($"RECURSIVE={recursion.recursionRejected}");
            lines.Add($"DIRECTORY_LISTED_ONE={recursion.list + recursion.mlsd >= 1 && !recursion.recursionRejected}");
            lines.Add($"RESULT={(downloaded is not null
                && downloaded.State == DownloadState.Completed
                && !recursion.recursionRejected
                && (downloaded.Downloaded > 0 || expectedBytes > 0)
                && recursion.retr >= 1
                ? "pass" : "fail")}");
        }
        catch (Exception ex)
        {
            lines.Add($"ERROR={ex.GetType().Name}: {ex.Message}");
            lines.Add("RESULT=fail");
        }
        finally
        {
            if (downloaded is not null && downloaded.State != DownloadState.Completed)
            {
                try { _manager.Cancel(downloaded); } catch { }
            }
            if (grabber is not null)
            {
                grabber.Close();
                grabber = null;
            }
        }
        SmokeWrite(report, lines.ToArray());
    }

    private static (int mlsd, int list, int retr, bool recursionRejected)
        CountServerListingCommands(string? logPath)
    {
        if (logPath is null || !File.Exists(logPath)) return (0, 0, 0, false);
        var mlsd = 0;
        var list = 0;
        var retr = 0;
        var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in File.ReadAllLines(logPath))
        {
            var parts = line.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;
            var command = parts[1].ToUpperInvariant();
            if (command == "MLSD")
            {
                mlsd++;
                directories.Add(parts[2]);
            }
            else if (command == "LIST")
            {
                list++;
                directories.Add(parts[2]);
            }
            else if (command == "RETR")
            {
                retr++;
            }
        }
        // One unique directory listed: no child was ever requested.
        return (mlsd, list, retr, directories.Count != 1);
    }

    // --- FF-0018 quota day-roll smoke --------------------------------------
    // Seeds one quota-stopped row, one ManualPause row and one held row inside
    // an active queue lane, rolls the quota window, then reports the state of
    // each. Only the quota row may resume; ManualPause and held rows stay
    // paused. The rows are seeded as Paused with the discriminators already
    // set, which is exactly what DownloadStore.Save persists, so the report
    // also covers the restore-map path.
    internal void AutoSmokeQuotaDayRoll(string report, string queueName)
    {
        var lines = new List<string>();
        try
        {
            EnsureQueue(queueName);
            var quotaRow = new DownloadRow
            {
                Url = "http://127.0.0.1:1/quota.bin",
                TargetPath = Path.Combine(Path.GetTempPath(), "gannet-quota-quota.bin"),
                Queue = queueName,
                State = DownloadState.Paused,
                ManualPause = false,
                IsHeld = false
            };
            var manualRow = new DownloadRow
            {
                Url = "http://127.0.0.1:1/manual.bin",
                TargetPath = Path.Combine(Path.GetTempPath(), "gannet-quota-manual.bin"),
                Queue = queueName,
                State = DownloadState.Paused,
                ManualPause = true,
                IsHeld = false
            };
            var heldRow = new DownloadRow
            {
                Url = "http://127.0.0.1:1/held.bin",
                TargetPath = Path.Combine(Path.GetTempPath(), "gannet-quota-held.bin"),
                Queue = queueName,
                State = DownloadState.Paused,
                ManualPause = false,
                IsHeld = true
            };

            _manager.Rows.Add(quotaRow);
            _manager.Rows.Add(manualRow);
            _manager.Rows.Add(heldRow);

            if (!_queueRuntime.TryGetValue(queueName, out var runtime))
            {
                runtime = new QueueRuntime();
                _queueRuntime[queueName] = runtime;
            }
            runtime.Active = true;
            runtime.Tracked.Clear();
            runtime.Tracked.Add(quotaRow);
            runtime.Tracked.Add(manualRow);
            runtime.Tracked.Add(heldRow);

            // A full quota meter so the first pass must not resume anything,
            // then an empty meter plus a fresh day stamp to roll the window.
            _settings.BytesQuotaPerDay = 4_000_000;
            _settings.BytesToday = _settings.BytesQuotaPerDay;
            _settings.QuotaDayStamp = "2000-01-01";
            _manager.EnsureQuotaWindow(_settings);
            ResumeAfterQuotaDayRoll();
            lines.Add($"BEFORE_ROLL={StateSummary()}");

            _settings.QuotaDayStamp = "2000-01-01";
            _manager.EnsureQuotaWindow(_settings);
            ResumeAfterQuotaDayRoll();
            lines.Add($"AFTER_ROLL={StateSummary()}");

            lines.Add($"QUOTA_ROW={(int)quotaRow.State}");
            lines.Add($"MANUAL_ROW={(int)manualRow.State}");
            lines.Add($"HELD_ROW={(int)heldRow.State}");
            lines.Add($"MANUAL_REASON={QuotaResumePolicy.Classify(manualRow.ManualPause, manualRow.IsHeld, true)}");
            lines.Add($"HELD_REASON={QuotaResumePolicy.Classify(heldRow.ManualPause, heldRow.IsHeld, true)}");

            var persisted = DownloadStore.Load()
                .FirstOrDefault(d => d.Url == manualRow.Url);
            lines.Add($"PERSISTED_MANUAL_PAUSE={persisted?.ManualPause ?? false}");

            lines.Add($"RESULT={(quotaRow.State != DownloadState.Paused
                && manualRow.State == DownloadState.Paused
                && heldRow.State == DownloadState.Paused
                ? "pass" : "fail")}");
        }
        catch (Exception ex)
        {
            lines.Add($"ERROR={ex.GetType().Name}: {ex.Message}");
            lines.Add("RESULT=fail");
        }
        SmokeWrite(report, lines.ToArray());
    }

    private string StateSummary() => string.Join("|",
        _manager.Rows.Select(r => $"{r.FileNameText}:{(int)r.State}"));

    // --- FF-0018 startup-restore smoke -------------------------------------
    // Seeds downloads.json with one Completed, one Cancelled and one Error
    // row, re-opens the window (OnLoaded restores from the store) and reports
    // the states, the restored error text, and whether any failure sound was
    // replayed. Proves restore does not rewrite Error into Paused and does not
    // replay the startup failure sound.
    internal void AutoSmokeRestoreStates(string report)
    {
        var allLoaded = DownloadStore.Load();
        var seeded = allLoaded
            .Where(d => d.Url.Contains("restore-seed-", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (seeded.Count == 0)
        {
            // A first launch seeds; every later launch (which restores those
            // rows in OnLoaded) verifies.
            SeedRestoreStates();
            SmokeWrite(report, new[]
            {
                "SEEDED=1",
                $"LOADED={allLoaded.Count}",
                "RESULT=pending-restart"
            });
            return;
        }

        var lines = new List<string>();
        var events = new List<string>();
        SoundService.PlayHook = name => events.Add(name);

        // OnLoaded has already restored the store into live rows, so the live
        // collection is what proves the mapping.
        var persisted = seeded.ToDictionary(d => d.Url, StringComparer.OrdinalIgnoreCase);
        var live = _manager.Rows.ToList();

        var completed = live.FirstOrDefault(r => r.FileNameText == "restore-seed-completed.txt");
        var cancelled = live.FirstOrDefault(r => r.FileNameText == "restore-seed-cancelled.txt");
        var error = live.FirstOrDefault(r => r.FileNameText == "restore-seed-error.txt");
        var deadend = live.FirstOrDefault(r => r.FileNameText == "restore-seed-deadend.bin");
        var restoredCount = live.Count(r => persisted.ContainsKey(r.Url));

        lines.Add($"STORE_ROWS={seeded.Count}");
        lines.Add($"RESTORED_ROWS={restoredCount}");
        lines.Add($"COMPLETED={(completed is null ? "missing" : ((int)completed.State).ToString())}");
        lines.Add($"CANCELLED={(cancelled is null ? "missing" : ((int)cancelled.State).ToString())}");
        lines.Add($"ERROR={(error is null ? "missing" : ((int)error.State).ToString())}");
        lines.Add($"DEADEND={(deadend is null ? "missing" : ((int)deadend.State).ToString())}");
        lines.Add($"ERROR_TEXT={error?.ErrorMessage ?? ""}");
        lines.Add($"DEADEND_TEXT={deadend?.ErrorMessage ?? ""}");

        var verdict = error is not null
            && deadend is not null
            && error.State == DownloadState.Error
            && !string.IsNullOrEmpty(error.ErrorMessage)
            && deadend.State == DownloadState.Error
            && completed is not null
            && completed.State == DownloadState.Completed
            && cancelled is not null
            && cancelled.State == DownloadState.Cancelled
            && restoredCount == 4;
        lines.Add($"SOUND_EVENTS={events.Count}");
        lines.Add($"SOUND_NAMES={string.Join("|", events)}");
        SoundService.PlayHook = null;
        lines.Add($"RESULT={(verdict && events.Count == 0 ? "pass" : "fail")}");
        SmokeWrite(report, lines.ToArray());
    }

    private void SeedRestoreStates()
    {
        var rows = new List<PersistedDownload>
        {
            new()
            {
                Url = "http://127.0.0.1:1/restore-seed-completed.txt",
                TargetPath = Path.Combine(Path.GetTempPath(), "restore-seed-completed.txt"),
                FileName = "restore-seed-completed.txt",
                TotalSize = 24,
                State = DownloadState.Completed,
                AllowOverwrite = true,
                Description = "restore seed",
                CompletedUtc = DateTime.UtcNow
            },
            new()
            {
                Url = "http://127.0.0.1:1/restore-seed-cancelled.txt",
                TargetPath = Path.Combine(Path.GetTempPath(), "restore-seed-cancelled.txt"),
                FileName = "restore-seed-cancelled.txt",
                TotalSize = 8,
                State = DownloadState.Cancelled
            },
            new()
            {
                Url = "http://127.0.0.1:1/restore-seed-error.txt",
                TargetPath = Path.Combine(Path.GetTempPath(), "restore-seed-error.txt"),
                FileName = "restore-seed-error.txt",
                TotalSize = 12,
                State = DownloadState.Error,
                Error = "seeded failure: restore must keep this text"
            },
            new()
            {
                // A dead-end restore candidate: no bytes, error state, must
                // not silently become Paused.
                Url = "http://127.0.0.1:1/restore-seed-deadend.bin",
                TargetPath = Path.Combine(Path.GetTempPath(), "restore-seed-deadend.bin"),
                FileName = "restore-seed-deadend.bin",
                State = DownloadState.Error,
                Error = "seeded failure"
            }
        };
        DownloadStore.SaveRows(rows);
    }
}



