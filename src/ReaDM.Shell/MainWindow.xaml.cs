using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ReaDM.Core.Drop;
using ReaDM.Core.Engine;
using ReaDM.Core.Grabber;
using ReaDM.Core.Models;
using ReaDM.Core.Scheduling;
using ReaDM.Shell.Controls;

namespace ReaDM.Shell;

public partial class MainWindow : Window
{
    private readonly AppSettings _settings;
    private readonly DownloadManager _manager;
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
    private bool _forceExit;
    private bool _windowHiddenToTray;
    private readonly Dictionary<DownloadRow, DownloadProgressDialog> _progressDialogs = new();
    private readonly Dictionary<DownloadRow, DownloadCompleteDialog> _completeDialogs = new();
    private readonly HashSet<DownloadRow> _cancelDelete = new();
    private readonly HashSet<DownloadRow> _cancelRemove = new();
    // The row whose ⋯ button (or right-click) opened the menu. Kept apart from
    // SelectedItem so a multi-selection survives a right-click on a member.
    private DownloadRow? _rowMenuRow;
    // The ⋯ button that should anchor the next row popover. A right-click
    // anywhere on the row still opens the menu under the row's own trigger.
    private FrameworkElement? _rowMenuAnchor;
    private readonly DateTime _runStartedUtc = DateTime.UtcNow;
    // Grabber projects waiting for the debounced offline-link pass after a
    // completed page download. A batch completion restarts the timer so the
    // pages are rewritten once, after the last row settles.
    private readonly HashSet<string> _pendingOfflineProjects = new(StringComparer.OrdinalIgnoreCase);
    private readonly DispatcherTimer _offlineRewriteTimer;
    // In-canvas temporal matrix state. The week always starts on Monday.
    private readonly DispatcherTimer _scheduleClockTimer;
    private DateTime _scheduleWeekStart = WeekStartFor(DateTime.Today);
    private bool _scheduleViewActive;
    // One modeless Grabber window per project, keyed by project id.
    private readonly Dictionary<string, GrabberDialog> _grabberWindows = new(StringComparer.OrdinalIgnoreCase);
    private bool DialogUiEnabled => !App.SmokeMode || App.DialogSmoke;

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
        ScheduleGrid.BlockClicked += OnScheduleBlockClicked;
        ScheduleGrid.PaintedSlotsChanged += OnSchedulePaintedSlotsChanged;
        PreviewKeyDown += OnWindowKeyDown;
        InitTray();
        if (_settings.DropTargetVisible)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, ShowDropTarget);
        }
    }

    // Re-renders every string this window builds in code after the user
    // changes language in Options. XAML attributes update through the merged
    // resource dictionary; these projections need an explicit refresh.
    private void OnUiLanguageChanged()
    {
        SearchBox.Tag = Strings.Get("search-placeholder");
        foreach (var row in _manager.Rows) row.RefreshUi();
        RebuildTree();
        UpdateSortLabel();
        UpdateViewState();
        UpdateStatusSummary();
    }

    // --- Tray (M13) ---------------------------------------------------------
    // Shell notification-area icon with a context menu; the "close to tray"
    // setting keeps ReaDM running when the main window closes. The icon is
    // drawn at runtime (dark disc + green arrow) so no asset is shipped.
    private void InitTray()
    {
        _tray = new TrayIconService(_settings.DropTargetVisible, _settings.CloseToTray);
        _tray.ShowRequested += ShowFromTray;
        _tray.QuitRequested += () => QuitApp(force: true);
        _tray.DropTargetToggled += ToggleDropTarget;
        _tray.CloseToTrayToggled += value =>
        {
            _settings.CloseToTray = value;
            _settings.Save();
        };
    }

    internal void ShowFromTray()
    {
        _windowHiddenToTray = false;
        Show();
        if (WindowState == System.Windows.WindowState.Minimized) WindowState = System.Windows.WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    internal void QuitApp(bool force)
    {
        if (force) _forceExit = true;
        Application.Current.Shutdown();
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

    private void UpdateSortLabel()
    {
        if (SortButtonLabel is null) return;
        var id = _tableSort?.Id;
        SortButtonLabel.Text = _tableSort is { } sort
            ? $"{SortLabel(id)} {(sort.Asc ? "\u2191" : "\u2193")}"
            : Strings.Get("default");
        if (SortButton?.ContextMenu is not { } menu) return;
        foreach (var item in menu.Items.OfType<MenuItem>())
        {
            if (item.Tag is not string tag) continue;
            item.IsChecked = tag == "none" ? _tableSort is null
                : string.Equals(tag, id, StringComparison.OrdinalIgnoreCase);
        }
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

    // The left rail is two flat lists backed by one model: library categories
    // above the divider and queue lanes below it. RebuildTree refreshes the
    // counts/context menus while preserving whichever lane was selected.
    private void RebuildTree()
    {
        var previousTag = _categoryFilter;

        var categories = new List<NavigationItem>
        {
            CreateNavItem(Strings.Get("all-categories"), "All", CategoryGlyphs.All, CategoryGlyphs.AccentFor("All")),
            CreateNavItem(Strings.Get("nav-compressed"), "Compressed", CategoryGlyphs.Compressed, CategoryGlyphs.AccentFor("Compressed")),
            CreateNavItem(Strings.Get("nav-documents"), "Documents", CategoryGlyphs.Documents, CategoryGlyphs.AccentFor("Documents")),
            CreateNavItem(Strings.Get("nav-music"), "Music", CategoryGlyphs.Music, CategoryGlyphs.AccentFor("Music")),
            CreateNavItem(Strings.Get("nav-programs"), "Programs", CategoryGlyphs.Programs, CategoryGlyphs.AccentFor("Programs")),
            CreateNavItem(Strings.Get("nav-video"), "Video", CategoryGlyphs.Video, CategoryGlyphs.AccentFor("Video"))
        };

        // User-defined categories render between the built-ins and Grabber
        // Projects. Names are unique and may not shadow a built-in lane, since
        // rows only carry the category name as their filter key.
        var usedCategoryNames = new HashSet<string>(
            categories.Select(c => c.Tag), StringComparer.OrdinalIgnoreCase)
        {
            "General",
            "Grabber",
            "All Categories",
            "Grabber Projects"
        };
        foreach (var category in _settings.CategoryTree)
        {
            var name = category.Name?.Trim();
            if (string.IsNullOrEmpty(name) || name.StartsWith("Q:", StringComparison.OrdinalIgnoreCase)) continue;
            if (!usedCategoryNames.Add(name)) continue;
            categories.Add(CreateNavItem(name, name, CategoryGlyphs.Custom, "#9CA3AF"));
        }

        categories.Add(CreateGrabberHeaderItem());
        foreach (var project in _settings.GrabberProjects
                     .Where(project => !string.IsNullOrWhiteSpace(project.Id))
                     .OrderBy(project => project.Name, StringComparer.OrdinalIgnoreCase))
        {
            categories.Add(CreateGrabberProjectItem(project));
        }

        var queues = new List<NavigationItem>
        {
            CreateQueueNavItem("Main", "General", sync: false),
            CreateQueueNavItem("Sync", "Synchronization queue", sync: true)
        };
        foreach (var def in _settings.Queues)
        {
            if (string.IsNullOrWhiteSpace(def.Name)) continue;
            if (string.Equals(def.Name, "General", StringComparison.Ordinal)) continue;
            if (string.Equals(def.Name, "Synchronization queue", StringComparison.Ordinal)) continue;
            queues.Add(CreateQueueNavItem(QueueDisplayName(def.Name), def.Name, def.IsPeriodic));
        }

        _categoryNav = categories;
        _queueNav = queues;

        _suppressNavSelection = true;
        try
        {
            CategoryView.ItemsSource = categories;
            QueueView.ItemsSource = queues;

            var queueItem = queues.FirstOrDefault(i =>
                string.Equals(i.Tag, previousTag, StringComparison.Ordinal));
            if (queueItem is { })
            {
                QueueView.SelectedItem = queueItem;
                CategoryView.SelectedIndex = -1;
                _categoryFilter = queueItem.Tag;
            }
            else
            {
                var categoryItem = categories.FirstOrDefault(i =>
                    string.Equals(i.Tag, previousTag, StringComparison.Ordinal)) ?? categories[0];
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

    private NavigationItem CreateQueueNavItem(string label, string lane, bool sync)
        => new()
        {
            Label = label,
            Tag = "Q:" + lane,
            IconData = sync ? CategoryGlyphs.Sync : CategoryGlyphs.Queue,
            Accent = sync ? "#06B6D4" : "#F59E0B",
            IsQueue = true,
            QueueName = lane,
            IsSync = sync,
            ContextMenu = BuildQueueContextMenu(lane),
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
        var delete = new MenuItem { Header = "Delete queue", IsEnabled = queueName != "General" };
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
        copy.Name = UniqueQueueName(queueName == "General" ? "Main download queue copy" : queueName + " copy");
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
        if (string.Equals(queueName, "General", StringComparison.Ordinal)) return;
        StopQueueNow(queueName, manual: true);
        var rows = _manager.Rows.Where(r => string.Equals(r.Queue, queueName, StringComparison.Ordinal)).ToList();
        if (rows.Count > 0) _manager.SetQueue(rows, "General");
        _settings.Queues.RemoveAll(q => string.Equals(q.Name, queueName, StringComparison.Ordinal));
        _settings.NamedQueues.RemoveAll(n => string.Equals(n, queueName, StringComparison.Ordinal));
        _queueRuntime.Remove(queueName);
        _settings.Save();
        RebuildTree();
    }

    private bool FilterRows(object item)
    {
        if (item is not DownloadRow row) return false;
        if (!MatchesSearch(row) || !MatchesStatus(row)) return false;

        if (string.IsNullOrEmpty(_categoryFilter) || _categoryFilter == "All") return true;
        if (_categoryFilter.StartsWith("Q:", StringComparison.Ordinal))
        {
            return string.Equals(row.Queue, _categoryFilter[2..], StringComparison.Ordinal);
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
        return string.Equals(row.Category, _categoryFilter, StringComparison.OrdinalIgnoreCase);
    }

    private bool MatchesStatus(DownloadRow row)
        => _statusFilter switch
        {
            "Unfinished" => row.State != DownloadState.Completed,
            "Finished" => row.State == DownloadState.Completed,
            _ => true
        };

    // Toolbar search: one case-insensitive substring across the row's identity
    // fields (file name, URL, description, category and queue lane); combined
    // with the active navigation lane and status segment rather than replacing
    // them.
    private string _searchText = "";

    private bool MatchesSearch(DownloadRow row)
    {
        if (_searchText.Length == 0) return true;
        var haystack = string.Concat(row.FileNameText, "\n", row.Url, "\n", row.Description ?? "",
            "\n", row.Category, "\n", row.Queue);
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

    // Counts follow the search/status slice so the rail stays a live summary,
    // not a stale total. One pass over the model feeds both lists.
    private void UpdateNavigationCounts()
    {
        if (_categoryNav.Count == 0 && _queueNav.Count == 0) return;
        var byCategory = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var byQueue = new Dictionary<string, int>(StringComparer.Ordinal);
        var byProject = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var total = 0;
        var grabberTotal = 0;
        foreach (var row in _manager.Rows)
        {
            if (!MatchesSearch(row) || !MatchesStatus(row)) continue;
            total++;
            byCategory[row.Category] = byCategory.GetValueOrDefault(row.Category) + 1;
            byQueue[row.Queue] = byQueue.GetValueOrDefault(row.Queue) + 1;
            if (row.SourceProject.Length > 0)
            {
                byProject[row.SourceProject] = byProject.GetValueOrDefault(row.SourceProject) + 1;
                grabberTotal++;
            }
        }

        foreach (var item in _categoryNav)
        {
            if (item.IsProject)
            {
                item.Count = byProject.GetValueOrDefault(item.ProjectId);
                continue;
            }
            item.Count = string.Equals(item.Tag, "All", StringComparison.Ordinal)
                ? total
                : string.Equals(item.Tag, "Grabber", StringComparison.Ordinal)
                    ? grabberTotal
                    : byCategory.GetValueOrDefault(item.Tag);
        }
        foreach (var item in _queueNav)
        {
            item.Count = byQueue.GetValueOrDefault(item.QueueName);
        }
    }

    private string CurrentNavLabel()
    {
        var item = _categoryNav.Concat(_queueNav)
            .FirstOrDefault(i => string.Equals(i.Tag, _categoryFilter, StringComparison.Ordinal));
        return item?.Label ?? (_categoryFilter == "All" ? Strings.Get("all-downloads") : _categoryFilter);
    }

    // Segment filters are model values ("All", "Unfinished", "Finished"); the
    // header shows their translated labels.
    private static string StatusFilterLabel(string filter) => filter switch
    {
        "All" => Strings.Get("all"),
        "Unfinished" => Strings.Get("unfinished"),
        "Finished" => Strings.Get("finished"),
        _ => filter
    };

    private void UpdateViewState()
    {
        if (Downloads is null || ViewTitle is null || ViewCount is null || ViewCountBadge is null || HeaderCount is null) return;

        var total = _manager.Rows.Count;
        var visible = _view.Cast<DownloadRow>().Count();
        var label = string.Equals(_categoryFilter, "All", StringComparison.Ordinal)
            ? Strings.Get("all-downloads")
            : CurrentNavLabel();
        ViewTitle.Text = string.Equals(_statusFilter, "All", StringComparison.Ordinal)
            ? label
            : string.Equals(_categoryFilter, "All", StringComparison.Ordinal)
                ? StatusFilterLabel(_statusFilter)
                : $"{label} · {StatusFilterLabel(_statusFilter)}";
        // The unfiltered header states the real total; a filtered slice swaps
        // that count for the existing visible-of-total badge.
        HeaderCount.Visibility = visible == total ? Visibility.Visible : Visibility.Collapsed;
        HeaderCount.Text = total == 1
            ? Strings.Get("download-count-one")
            : Strings.Format("download-count-many", total);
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
            EmptyStateTitle.Text = Strings.Get("nothing-here-yet");
            EmptyStateBody.Text = Strings.Get("empty-no-downloads");
        }
        else if (_searchText.Length > 0)
        {
            EmptyStateTitle.Text = Strings.Get("empty-no-matches");
            EmptyStateBody.Text = Strings.Format("empty-nothing-matches-query", _searchText);
        }
        else if (string.Equals(_statusFilter, "Finished", StringComparison.Ordinal))
        {
            EmptyStateTitle.Text = Strings.Get("empty-nothing-finished");
            EmptyStateBody.Text = Strings.Get("empty-completed-here");
        }
        else if (string.Equals(_statusFilter, "Unfinished", StringComparison.Ordinal))
        {
            EmptyStateTitle.Text = Strings.Get("empty-all-caught-up");
            EmptyStateBody.Text = Strings.Get("empty-nothing-queued");
        }
        else
        {
            EmptyStateTitle.Text = Strings.Get("empty-nothing-view");
            EmptyStateBody.Text = Strings.Get("empty-try-another");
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
            RowMenu.Items.Add(RowMenuItem("Redownload", OnRedownload));
            RowMenu.Items.Add(BuildMoveToQueueMenu(row));
            RowMenu.Items.Add(RowMenuItem("Copy download URL", OnCopyDownloadUrl));
            RowMenu.Items.Add(RowMenuItem("Copy referrer URL", OnCopyReferrerMenu,
                enabled: row.HasReferrer));
            if (OffersTorrentContents(row.TargetPath))
            {
                RowMenu.Items.Add(RowMenuItem("View torrent contents", OnViewTorrentContents));
            }
            RowMenu.Items.Add(RowMenuItem("Properties…", OnProperties));
            RowMenu.Items.Add(new Separator());
            RowMenu.Items.Add(RowMenuItem("Remove from list", OnRemove, "Del"));
            RowMenu.Items.Add(RowMenuItem("Delete file from disk", OnDeleteFileFromDisk,
                "Shift+Del", destructive: true));
            return;
        }

        // Template B - live, paused, queued, probing and error rows. Pause,
        // Resume and Retry already live beside the trigger on the row itself.
        RowMenu.Items.Add(RowMenuItem("Refresh download address…", OnRefreshAddress));
        RowMenu.Items.Add(RowMenuItem("Connections…", OnShowConnections));
        RowMenu.Items.Add(BuildMoveToQueueMenu(row));
        RowMenu.Items.Add(RowMenuItem("Copy referrer URL", OnCopyReferrerMenu,
            enabled: row.HasReferrer));
        RowMenu.Items.Add(RowMenuItem("Properties…", OnProperties));
        RowMenu.Items.Add(new Separator());
        RowMenu.Items.Add(RowMenuItem("Cancel & remove", OnRemove, "Del"));
        RowMenu.Items.Add(RowMenuItem("Delete partial file", OnDeleteFileFromDisk,
            "Shift+Del", destructive: true));
    }

    private static MenuItem RowMenuItem(string header, RoutedEventHandler click,
        string? gesture = null, bool destructive = false, bool enabled = true)
    {
        var item = new MenuItem
        {
            Header = header,
            InputGestureText = gesture ?? string.Empty,
            IsEnabled = enabled
        };
        if (destructive) item.Tag = "destructive";
        item.Click += click;
        return item;
    }

    private MenuItem BuildMoveToQueueMenu(DownloadRow row)
    {
        var move = new MenuItem { Header = "Move to queue" };
        foreach (var name in KnownQueues())
        {
            var item = new MenuItem
            {
                Header = QueueDisplayName(name),
                IsCheckable = true,
                Tag = name,
                IsChecked = string.Equals(row.Queue, name, StringComparison.OrdinalIgnoreCase)
            };
            item.Click += OnQueueMove;
            move.Items.Add(item);
        }
        move.Items.Add(new Separator());
        var neu = new MenuItem { Header = "New queue…" };
        neu.Click += OnQueueNew;
        move.Items.Add(neu);
        return move;
    }

    private List<string> KnownQueues()
    {
        var names = new List<string> { "General" };
        foreach (var def in _settings.Queues)
        {
            if (!string.IsNullOrWhiteSpace(def.Name) && !names.Contains(def.Name, StringComparer.Ordinal))
            {
                names.Add(def.Name);
            }
        }
        foreach (var name in _settings.NamedQueues) if (!names.Contains(name, StringComparer.Ordinal)) names.Add(name);
        foreach (var row in _manager.Rows) if (!names.Contains(row.Queue, StringComparer.Ordinal)) names.Add(row.Queue);
        return names;
    }

    private bool EnsureQueue(string name)
    {
        name = name.Trim();
        if (name.Length == 0) return false;
        if (string.Equals(name, "General", StringComparison.Ordinal)) return true;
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
        if (rows.Count == 0) return;
        EnsureQueue(name);
        _manager.SetQueue(rows, name);
    }

    private void OnQueueNew(object sender, RoutedEventArgs e)
    {
        var dialog = new QueueNameDialog { Owner = this };
        if (dialog.ShowDialog() != true) return;
        if (!EnsureQueue(dialog.QueueName)) return;
        var rows = SelectedRows();
        if (rows.Count > 0) _manager.SetQueue(rows, dialog.QueueName);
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
        _categoryFilter = item.Tag;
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
        _categoryFilter = item.Tag;
        RefreshFilteredView();
    }

    private void OnStatusFilterChanged(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized) return;
        if (sender is not RadioButton { IsChecked: true, Tag: string tag }) return;
        _statusFilter = tag;
        RefreshFilteredView();
    }

    private void OnNewQueue(object sender, RoutedEventArgs e) => NewQueueInteractive();

    // The rail's ListBoxes have their own scroll viewers disabled so the outer
    // viewer can size to content. WPF still consumes Wheel events inside a
    // ListBox, so forward them to the rail viewer explicitly; otherwise a long
    // user-category list would hide the queue section from the wheel.
    private void OnRailPreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        if (sender is not ScrollViewer viewer) return;
        var step = e.Delta / 120.0 * 96.0;
        viewer.ScrollToVerticalOffset(viewer.VerticalOffset - step);
        e.Handled = true;
    }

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

    private void OnMinimizeClick(object sender, RoutedEventArgs e)
        => WindowState = WindowState.Minimized;

    private void OnMaximizeClick(object sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;

    private void OnCloseCaptionClick(object sender, RoutedEventArgs e) => Close();

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        ThemeManager.ApplyWindowChrome(this, _settings.AppearanceTheme);
        UpdateWindowStateGlyphs();
    }

    private void OnWindowStateChanged(object? sender, EventArgs e) => UpdateWindowStateGlyphs();

    private void UpdateWindowStateGlyphs()
    {
        if (MaximizeGlyph is null || RestoreGlyph is null || MaximizeButton is null) return;
        var maximized = WindowState == WindowState.Maximized;
        MaximizeGlyph.Visibility = maximized ? Visibility.Collapsed : Visibility.Visible;
        RestoreGlyph.Visibility = maximized ? Visibility.Visible : Visibility.Collapsed;
        MaximizeButton.ToolTip = maximized ? "Restore" : "Maximize";
        System.Windows.Automation.AutomationProperties.SetName(MaximizeButton, maximized ? "Restore" : "Maximize");
    }

    private static DownloadRow? RowFrom(object sender)
        => (sender as FrameworkElement)?.DataContext as DownloadRow;

    private void OnRowPauseClick(object sender, RoutedEventArgs e)
    {
        if (RowFrom(sender) is not { } row) return;
        _manager.Pause(row);
        StatusLine.Text = $"Pausing {row.FileNameText}.";
        e.Handled = true;
    }

    private void OnRowResumeClick(object sender, RoutedEventArgs e)
    {
        if (RowFrom(sender) is not { } row) return;
        _manager.Resume(row);
        StatusLine.Text = $"Resuming {row.FileNameText}.";
        e.Handled = true;
    }

    private void OnRowRetryClick(object sender, RoutedEventArgs e)
    {
        if (RowFrom(sender) is not { } row) return;
        if (_manager.RetryRow(row))
        {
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
        RemoveRow(row, deleteFile: false);
        StatusLine.Text = $"Removed {row.FileNameText} from the list. The file was kept.";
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

    private void ApplyToolbar()
    {
        var style = Math.Clamp(_settings.ToolbarStyle, 0, 3);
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
            var show = items.Contains(commandIds[i]);
            commandButtons[i].Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            labels[i].Visibility = show && style is not 0 and not 3 ? Visibility.Visible : Visibility.Collapsed;
            labels[i].FontSize = style == 2 ? 13 : 11;
            icons[i].Width = icons[i].Height = style switch
            {
                0 => 15,
                1 => 13,
                2 => 17,
                3 => 20,
                _ => 13
            };
            commandButtons[i].Height = style switch
            {
                0 => 28,
                1 => 32,
                2 => 36,
                3 => 36,
                _ => 32
            };
            commandButtons[i].MinWidth = style == 0 ? 28 : 30;
        }

        var anyLeft = items.Contains("resume") || items.Contains("stop") || items.Contains("clear-completed");
        var anyMiddle = items.Contains("grabber") || items.Contains("import") || items.Contains("export");
        var anyRight = items.Contains("appearance") || items.Contains("settings");
        ToolbarSeparator1.Visibility = anyLeft && anyMiddle ? Visibility.Visible : Visibility.Collapsed;
        ToolbarSeparator2.Visibility = anyMiddle && anyRight ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnCustomizeToolbar(object sender, RoutedEventArgs e)
    {
        var dialog = new ToolbarCustomizationDialog(_settings) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        if (!dialog.Commit(_settings)) return;
        _settings.Save();
        ApplyToolbar();
    }


    private void OnWindowKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        // Text-entry controls keep their editing keys; otherwise Backspace in
        // the search box would remove the selected download.
        var editing = System.Windows.Input.Keyboard.FocusedElement
            is System.Windows.Controls.Primitives.TextBoxBase
            or PasswordBox;
        switch (e.Key)
        {
            case System.Windows.Input.Key.N when System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control:
                OpenFileInfoDialog(null, null, null);
                e.Handled = true;
                break;
            case System.Windows.Input.Key.B when System.Windows.Input.Keyboard.Modifiers == (System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift):
                OpenBatchWizard();
                e.Handled = true;
                break;
            case System.Windows.Input.Key.A when !editing
                && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control:
                Downloads.SelectAll();
                e.Handled = true;
                break;
            case System.Windows.Input.Key.F5:
                RefreshFilteredView();
                e.Handled = true;
                break;
            case System.Windows.Input.Key.Delete or System.Windows.Input.Key.Back
                when !editing
                && System.Windows.Input.Keyboard.Modifiers == (System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift):
                OnDeleteCompleted(this, new RoutedEventArgs());
                e.Handled = true;
                break;
            case System.Windows.Input.Key.Delete or System.Windows.Input.Key.Back
                when !editing && Downloads.SelectedItem is DownloadRow:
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
        var restoredCount = 0;
        foreach (var saved in DownloadStore.Load())
        {
            var row = new DownloadRow
            {
                Url = saved.Url,
                TargetPath = saved.TargetPath,
                JournalPath = saved.JournalPath,
                Connections = saved.Connections,
                StreamType = saved.StreamType ?? "",
                TorrentPayloadIndex = saved.TorrentPayloadIndex,
                DashVideoId = saved.DashVideoId ?? "",
                DashAudioId = saved.DashAudioId ?? "",
                DashTextId = saved.DashTextId ?? "",
                Category = string.IsNullOrEmpty(saved.Category) ? "General" : saved.Category,
                Queue = string.IsNullOrEmpty(saved.Queue) ? "General" : saved.Queue,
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
                    _ => DownloadState.Paused
                },
                IsHeld = saved.Held && saved.State != DownloadState.Completed
            };
            row.ManualPause = saved.ManualPause && saved.State == DownloadState.Paused;
            row.IsDeferred = saved.IsDeferred && saved.State == DownloadState.Queued;
            row.ConnectionsUseGlobal = saved.ConnectionsUseGlobal;
            row.SpeedLimitKbPerSec = saved.SpeedLimitKbPerSec;
            row.ShutdownOnComplete = saved.ShutdownOnComplete;
            row.ShowCompletionDialog = saved.ShowCompletionDialog;
            if (saved.LastAttemptUtc is { } la) row.StampLastAttempt(la);
            row.RestoreTiming(saved.StartedUtc, saved.CompletedUtc, saved.ActiveMilliseconds);
            if (saved.State == DownloadState.Error)
            {
                // Failed rows keep their Error status and message across a
                // restart (the store already persists both); they must not
                // replay the failure sound on the first refresh tick.
                row.SetTerminated(DownloadState.Error, saved.Error);
                _failedSeen.Add(row);
            }
            if (TryReadRowSize(saved, out var total, out var done)) row.NoteProgress(done, total);
            _manager.Rows.Add(row);
            restoredCount++;
        }
        EnsureQueueDefinitions();
        RebuildTree();
        if (restoredCount > 0) Persist();
        _refreshTimer.Start();
        UpdateButtons();
        ApplyAppearance();
        ApplyToolbar();
        FirstRunSetup();
        if (_settings.ShowTipsOnStartup && _smokeUrl is null && _smokeQueueUrls is null && _smokeScheduleReport is null)
        {
            ShowTipOfDay();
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
            var rep = _smokeQueueReport ?? Path.Combine(Path.GetTempPath(), "readm-queue-report.txt");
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
    }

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

    private void Persist() => Persist(allowEmpty: false);

    private void Persist(bool allowEmpty)
    {
        DownloadStore.Save(_manager.Rows, allowEmpty);
        UpdateStatusSummary();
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
    }

    private void OnRefreshTick(object? sender, EventArgs e)
    {
        var running = new List<DownloadRow>();
        var completionShift = false;
        foreach (var row in _manager.Rows)
        {
            row.RefreshUi();
            // Completion edge: fire the per-task "when a download finishes"
            // action exactly once per completed cycle. A redownload moves the
            // row out of Completed, which re-arms the edge for the next run.
            if (row.State == DownloadState.Completed)
            {
                if (_completedSeen.Add(row))
                {
                    completionShift = true;
                    InvokeCompletedAction(row);
                    ShowCompleteDialog(row);
                    CheckShutdownOnCompletion(row);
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
            }
            if (row.State == DownloadState.Error)
            {
                if (_failedSeen.Add(row))
                {
                    SoundService.Play(_settings.Sounds.DownloadFailed, System.Media.SystemSounds.Hand, "DownloadFailed");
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
        UpdateButtons();
        UpdateViewState();
    }

    // Emits at most one sound per event type per refresh tick. That keeps a
    // multi-row queue start or pause from stacking the same cue several times,
    // while still letting a start and a resume in the same tick both report.
    private void ObserveRunSoundTransitions()
    {
        var started = false;
        var paused = false;
        var resumed = false;
        var live = new HashSet<DownloadRow>();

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
        foreach (var stale in _soundLastState.Keys.Where(key => !live.Contains(key)).ToList())
        {
            _soundLastState.Remove(stale);
        }
        _soundRunEdgeSeen.RemoveWhere(key => !live.Contains(key));

        if (started)
        {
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
        if (!DialogUiEnabled || _settings.ProgressStartView == "never")
        {
            foreach (var dialog in _progressDialogs.Values.ToList()) dialog.CloseForTerminal();
            return;
        }

        foreach (var row in running)
        {
            if (_progressDialogs.ContainsKey(row) || row.StartedUtc is null) continue;
            var dialog = new DownloadProgressDialog(row,
                () => _manager.SnapshotConnections(row),
                _manager.Pause, _manager.Resume, _manager.Cancel, CancelAndDeleteRow,
                _settings, () => { _settings.Save(); Persist(); })
            {
                Owner = this
            };
            _progressDialogs[row] = dialog;
            dialog.Closed += (_, _) => _progressDialogs.Remove(row);
            dialog.Show();
            if (_settings.ProgressStartView == "minimized") dialog.WindowState = WindowState.Minimized;
        }

        foreach (var pair in _progressDialogs.ToList())
        {
            var row = pair.Key;
            if (!_manager.Rows.Contains(row) ||
                row.State is DownloadState.Completed or DownloadState.Cancelled or DownloadState.Error)
            {
                pair.Value.CloseForTerminal();
            }
        }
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
            var queueArmed = _settings.ShutdownWhenAllComplete;
            if (!rowArmed && !queueArmed) return;
            // Only completions observed in this session arm the countdown.
            if (completedRow.CompletedUtc is not { } completedAt
                || completedAt < _runStartedUtc.AddSeconds(-1)) return;

            if (!rowArmed && queueArmed)
            {
                var remaining = _manager.Rows.Any(r => r.State is DownloadState.Probing
                    or DownloadState.Running
                    or DownloadState.Queued
                    or DownloadState.Paused);
                if (remaining) return;
            }
            _shutdownArmed = true;
            var scope = rowArmed ? ShutdownArmScope.PerDownload : ShutdownArmScope.AllDownloads;
            ShutdownCountdownDialog.ShowShutdownCountdown(this, scope);
        }
        catch (Exception ex)
        {
            StatusLine.Text = "Shutdown scheduling failed: " + ex.Message;
        }
    }

    private bool _shutdownArmed;

    private void ShowCompleteDialog(DownloadRow row)
    {
        var wantsDialog = row.ShowCompletionDialog ?? _settings.ShowDownloadCompleteDialog;
        if (!DialogUiEnabled || !wantsDialog) return;
        // Restored completed tasks are historical: only a completion observed
        // in this session gets a fresh complete window.
        if (row.CompletedUtc is not { } completed || completed < _runStartedUtc.AddSeconds(-1)) return;
        if (_completeDialogs.ContainsKey(row)) return;
        var dialog = new DownloadCompleteDialog(row) { Owner = this };
        _completeDialogs[row] = dialog;
        dialog.Closed += (_, _) => _completeDialogs.Remove(row);
        dialog.Show();
    }

    internal void CancelAndDeleteRow(DownloadRow row) => CancelAndDisposeRow(row, deleteFile: true);

    internal void CancelAndRemoveRow(DownloadRow row) => CancelAndDisposeRow(row, deleteFile: false);

    // A live writer owns the target file, so destructive/remove-only actions
    // are deferred until the run reaches a terminal state. Queued rows cancel
    // synchronously and are disposed immediately.
    private void CancelAndDisposeRow(DownloadRow row, bool deleteFile)
    {
        if (row.State is DownloadState.Running or DownloadState.Probing or DownloadState.Queued)
        {
            if (deleteFile) _cancelDelete.Add(row); else _cancelRemove.Add(row);
            _manager.Cancel(row);
            if (row.State is DownloadState.Cancelled or DownloadState.Paused or DownloadState.Error)
            {
                _cancelDelete.Remove(row);
                _cancelRemove.Remove(row);
                RemoveRow(row, deleteFile);
            }
            return;
        }
        RemoveRow(row, deleteFile);
    }

    private void ProcessCancelDelete()
    {
        ProcessCancelDispose(_cancelDelete, deleteFile: true);
        ProcessCancelDispose(_cancelRemove, deleteFile: false);

        void ProcessCancelDispose(HashSet<DownloadRow> pending, bool deleteFile)
        {
            if (pending.Count == 0) return;
            foreach (var row in pending.ToList())
            {
                if (!_manager.Rows.Contains(row))
                {
                    pending.Remove(row);
                    continue;
                }
                if (row.State is DownloadState.Running or DownloadState.Probing or DownloadState.Queued) continue;
                pending.Remove(row);
                // A cancellation that lost the race against success keeps its
                // file and, for the destructive path, stays in the list.
                if (deleteFile && row.State == DownloadState.Completed) continue;
                RemoveRow(row, deleteFile);
            }
        }
    }

    private readonly HashSet<DownloadRow> _completedSeen = new();
    private readonly HashSet<DownloadRow> _failedSeen = new();
    // Start/pause/resume sounds are driven by observed state transitions, not
    // by call sites: the manager can settle a row asynchronously after a pause
    // or a cancelled probe. _soundLastState keeps the last observed stable
    // state (Queued/Probing are skipped), so a run that re-enters Running after
    // Paused/Cancelled/Error is a resume while a fresh row or a redownload is a
    // start.
    private readonly Dictionary<DownloadRow, DownloadState> _soundLastState = new();
    private readonly HashSet<DownloadRow> _soundRunEdgeSeen = new();
    private bool _shuttingDown;

    // Smoke seams for the completion-edge extras: the opener and the sound
    // are suppressible; the stamp and AV record their outcomes in fields.
    internal Action<string>? OpenCompletedHook { get; set; }
    internal Action? PlaySoundHook { get; set; }
    private string? _smokeOpenedPath;
    private DateTime? _smokeStampedUtc;
    private bool _smokeSoundFired;
    private bool _smokeAvRan;

    private void InvokeCompletedAction(DownloadRow row)
    {
        // Restored completed rows are historical: only a completion observed in
        // this session runs the "when a download finishes" extras (timestamp
        // stamp, AV scan, completion sound, open-file/folder), mirroring the
        // ShowCompleteDialog guard below. Without this, every app start
        // replayed the completion extras - one sound per restored finished row.
        if (row.CompletedUtc is not { } completedAt || completedAt < _runStartedUtc.AddSeconds(-1)) return;
        // M19 extras, all on the once-per-row completion edge: stamp the file
        // with the server's Last-Modified, run the configured AV command, play
        // the completion sound, then the M18 open-file/open-folder action.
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
        switch (_settings.CompletedFileAction)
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
    // Neither path prompts with a remove-only middle option anymore: Del is
    // always remove-only and Shift+Del is always delete-from-disk.
    private void OnDeleteFileFromDisk(object sender, RoutedEventArgs e)
    {
        var rows = SelectedRows();
        if (rows.Count == 0) return;
        if (_settings.ConfirmDeleteFiles)
        {
            var ask = new ConfirmDeleteDialog(rows.Count) { Owner = this };
            if (ask.ShowDialog() != true) return;
        }
        foreach (var row in rows) CancelAndDisposeRow(row, deleteFile: true);
        StatusLine.Text = $"Deleting the file data for {rows.Count} task(s) and removing them from the list.";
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
            browserReferrer: capture?.Referrer)
        {
            // Standalone captures (browser link, main window hidden) must not
            // drag the full ReaDM window to the foreground; the dialog is a
            // topmost window of its own and floats above everything else.
            Owner = standalone ? null : ownerOverride ?? this
        };
        if (standalone)
        {
            dialog.WindowStartupLocation = System.Windows.WindowStartupLocation.CenterScreen;
        }
        // Eager pre-transfer: the dialog asks the shell to start a real row as
        // soon as the probe lands, so data accumulates while it is still open.
        dialog.EagerStartHook = provisional =>
        {
            if (_manager.FindDuplicateLinks(provisional.Url).Count > 0) return null;
            return _manager
                .AddFromUrlAsync(provisional.Url, provisional.SaveDir, provisional.Connections,
                    provisional.Description, provisional.Category, provisional.FileName,
                    authUser: provisional.AuthUser, authPass: provisional.AuthPass, queue: "General",
                    referrer: provisional.Referrer, browserCookies: provisional.BrowserCookies,
                    userAgent: provisional.UserAgent)
                .GetAwaiter().GetResult();
        };
        dialog.EagerDiscardHook = DiscardEagerRow;
        dialog.FtpDirectoryRequested = (directory, user, pass) =>
            OpenFtpDirectoryBrowser(directory, user, pass);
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
        try
        {
            if (dialog.ShowDialog() != true)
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
        string? SourceUrl = null);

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
                    StatusLine.Text = $"Duplicate link skipped: {duplicates[0].FileNameText}";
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
                payloadIndex: request.PayloadIndex,
                contentType: request.ContentType, sourceUrl: request.SourceUrl);
        }
        if (request.Deferred)
        {
            return await _manager.AddFromUrlDeferredAsync(request.Url, request.Directory, request.Connections,
                request.Description, request.CategoryOverride, request.FileNameOverride,
                request.AuthUser, request.AuthPass, request.Queue, request.Referrer,
                request.BrowserCookies, request.UserAgent,
                request.StreamType, request.DashVideoId, request.DashAudioId, request.DashTextId, forceUnique,
                payloadIndex: request.PayloadIndex,
                contentType: request.ContentType, sourceUrl: request.SourceUrl);
        }
        return await _manager.AddFromUrlAsync(request.Url, request.Directory, request.Connections,
            request.Description, request.CategoryOverride, request.FileNameOverride,
            request.AuthUser, request.AuthPass, request.Queue, request.Referrer,
            request.StreamType, request.DashVideoId, request.DashAudioId, request.DashTextId,
            request.BrowserCookies, request.UserAgent, forceUnique,
            payloadIndex: request.PayloadIndex,
            contentType: request.ContentType, sourceUrl: request.SourceUrl);
    }

    // Applies the composed File Info result: optional saved-login persistence,
    // URL-history commit, lane persistence, then the queued add — started
    // immediately (Start) or deferred without a pump call (Add Later).
    private async void RunFileInfoResult(FileInfoDialog.Result result, bool startNow = true, FileInfoDialog? dialog = null)
    {
        DownloadRow? discardedEager = null;
        if (dialog?.EagerRow is { } deferredEager && !startNow)
        {
            // Add Later reuses the provisional row instead of discarding it and
            // re-adding a second row. The download can pause at its current
            // byte count and resume later through the normal queue path. A
            // row that happened to complete while the dialog sat open remains
            // that one completed entry; it is never torn down just because
            // the user chose Add Later.
            var deferredQueue = ApplyResultMeta(result);
            _manager.AdoptEagerRow(deferredEager, result.Description ?? "", result.Category, deferredQueue);
            if (deferredEager.State is DownloadState.Running or DownloadState.Probing)
                _manager.Pause(deferredEager);
            if (deferredEager.State != DownloadState.Completed)
                _manager.EnqueueDeferred(deferredEager);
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
        await AddDownloadAsync(new AddDownloadRequest(
            result.Url, result.SaveDir, result.Connections, result.Description, result.Category, result.FileName,
            result.AuthUser, result.AuthPass, queue, result.Referrer,
            BrowserCookies: result.BrowserCookies, UserAgent: result.UserAgent,
            StreamType: result.StreamType is { Length: > 0 } st ? st : null,
            Deferred: !startNow, Except: discardedEager,
            PayloadIndex: result.PayloadIndex,
            ContentType: result.ContentType, SourceUrl: result.SourceUrl));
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
        var queue = string.IsNullOrWhiteSpace(result.Queue) ? "General" : result.Queue.Trim();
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

    internal void CaptureUrl(CaptureItem item)
    {
        // A capture coming from the native messaging host (Edge) may arrive
        // while ReaDM is behind Edge or minimized. The File Info dialog is a
        // persistent topmost window of its own, so the main window is no
        // longer restored/activated to carry it into view - only the small
        // dialog appears, never the full ReaDM window.
        if (_settings.ShowStartDialog)
        {
            // Always standalone: an owned dialog would drag the main window
            // into the foreground with it (SetForegroundWindow raises the
            // whole owned chain). The dialog is a topmost window of its
            // own; the full ReaDM window never appears for a browser
            // capture.
            OpenFileInfoDialog(item.Url, null, null, capture: item, standalone: true);
            return;
        }
        // Silent capture (dialog off): add the row without raising the main
        // window. The tray carries the notification.
        _ = AddCapturedUrlAsync(item);
    }

    private async System.Threading.Tasks.Task AddCapturedUrlAsync(CaptureItem item)
    {
        try
        {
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
                    var resolution = await DownloadResolver.ResolveAsync(client, captureUri);
                    if (resolution.Kind is DownloadResolutionKind.Direct or DownloadResolutionKind.LandingResolved)
                    {
                        effectiveUrl = resolution.FinalUrl;
                        resolvedName = resolution.FileName;
                    }
                }
            }
            catch { /* metadata is best-effort on the silent path; the legacy behavior stands */ }
            finally { ownedClient?.Dispose(); }

            var name = resolvedName ?? (string.IsNullOrWhiteSpace(item.Name) ? null : CleanMediaName(item.Name));
            var row = await AddDownloadAsync(new AddDownloadRequest(
                effectiveUrl, null, null, FileNameOverride: name,
                Referrer: item.Referrer.Length > 0 ? item.Referrer : null,
                StreamType: item.Stream.Length > 0 ? item.Stream : null,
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

    // Media-panel batch (native host -> pipe -> here): each item becomes a row
    // directly - no File Info dialog - carrying the embedding page as Referer.
    // Only an explicit panel confirmation (autoStart) may start the transfers;
    // an unconfirmed batch is held paused so it can never start on its own.
    internal async void CaptureMedia(IReadOnlyList<CaptureItem> items, bool startNow = false)
    {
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
                    case "remove": RemoveRow(row, deleteFile: false); break;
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

    // --- Site Grabber -----------------------------------------------------
    private void OnOpenGrabberWizard(object sender, RoutedEventArgs e) => NewGrabberProjectInteractive();

    // Ephemeral browser entry point for an FTP directory URL. The project is
    // never written to Grabber Projects: this is the File Info URL path, not a
    // new saved synchronization. Downloads still flow through the normal Add
    // checked path, with the existing save folder rules.
    private void OpenFtpDirectoryBrowser(Uri directory, string? user, string? password)
    {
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
            MessageBox.Show(this, $"Could not save the schedule: {ex.Message}", "Site Grabber",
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
            $"Delete the Grabber project \"{project.Name}\" and its saved explore results?",
            "Site Grabber", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes) return;

        _settings.GrabberProjects.RemoveAll(candidate =>
            string.Equals(candidate.Id, project.Id, StringComparison.OrdinalIgnoreCase));
        try
        {
            _settings.Save();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not save the project list: {ex.Message}", "Site Grabber",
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
            MessageBox.Show(this, "Clipboard holds no http(s) URL lines.", "Import",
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
            MessageBox.Show(this, $"Import failed: {ex.Message}", "Import",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var urls = lines.Select(l => l.Trim())
            .Where(l => l.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                        l.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (urls.Count == 0)
        {
            MessageBox.Show(this, "No http(s) URL lines in that file.", "Import",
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
            FileName = "readm-urls.txt"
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
        var lines = rows.Select(r => r.Url).ToList();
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
        foreach (var row in SelectedRows().Where(r => r.State == DownloadState.Running)) _manager.Pause(row);
    }

    private void OnResume(object sender, RoutedEventArgs e)
    {
        foreach (var row in SelectedRows()) _manager.Resume(row);
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        foreach (var row in SelectedRows()) _manager.Cancel(row);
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
        var dialog = new ConnectionsDialog(row, () => _manager.SnapshotConnections(row)) { Owner = this };
        dialog.ShowDialog();
    }

    private void OnRefreshAddress(object sender, RoutedEventArgs e)
    {
        OpenRowProperties(focusUrl: true);
    }

    // Row properties: task details with editable URL, description, save path,
    // and server login. Description/login changes apply in place; an address or
    // save-location edit re-probes the row from scratch on OK.
    private void OpenRowProperties(bool focusUrl)
    {
        var row = MenuTargetRow();
        if (row is null) return;
        var dialog = new PropertiesDialog(row) { Owner = this };
        if (focusUrl)
        {
            dialog.Loaded += (_, _) => { dialog.UrlBox.Focus(); dialog.UrlBox.SelectAll(); };
        }
        if (dialog.ShowDialog() != true) return;

        var newUrl = dialog.Url;
        var newDesc = dialog.Description;
        var newPath = dialog.SavePath;
        var newUser = dialog.AuthUser;
        var newPass = dialog.AuthPass;
        var urlChanged = !string.Equals(newUrl, row.Url, StringComparison.OrdinalIgnoreCase);
        var pathChanged = !string.Equals(newPath, row.TargetPath, StringComparison.OrdinalIgnoreCase);
        var authChanged = !string.Equals(newUser, row.AuthUser, StringComparison.Ordinal)
            || !string.Equals(newPass, row.AuthPass, StringComparison.Ordinal);
        var descChanged = !string.Equals(newDesc, row.Description ?? "", StringComparison.Ordinal);
        if (!urlChanged && !pathChanged && !authChanged && !descChanged) return;

        if (row.State is DownloadState.Running or DownloadState.Probing
            && (urlChanged || pathChanged || authChanged))
        {
            if (descChanged)
                _manager.UpdateDescription(row, newDesc.Length > 0 ? newDesc : null);
            MessageBox.Show(this,
                "The download started while Properties was open. Stop it before changing the address, save location, or login.",
                "Properties", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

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
        if (hostChanged && !dialog.AuthEdited
            && string.Equals(newUser, row.AuthUser, StringComparison.Ordinal)
            && string.Equals(newPass, row.AuthPass, StringComparison.Ordinal))
        {
            clearedLogin = newUser.Length > 0 || newPass.Length > 0;
            newUser = "";
            newPass = "";
        }

        var appliedPath = _manager.UpdateProperties(row, newUrl, newDesc, newPath, newUser, newPass, hostChanged);
        if (urlChanged || pathChanged)
        {
            _manager.RedownloadRow(row);
            var message = pathChanged && !string.Equals(appliedPath, newPath, StringComparison.OrdinalIgnoreCase)
                ? "Properties updated - target renamed to avoid overwrite; fresh probe scheduled."
                : "Properties updated - fresh probe scheduled.";
            if (clearedLogin) message += " Server login cleared for the new host.";
            StatusLine.Text = message;
        }
        else if (authChanged || clearedLogin)
        {
            StatusLine.Text = "Properties updated - login applies on the next connection.";
        }
        else
        {
            StatusLine.Text = "Properties updated.";
        }
    }


    // Remove-only: never prompts and never touches the downloaded data.
    // Del/Obsidian "Remove from list" on a completed row removes the record;
    // on a live row it is "Cancel & remove" and the partial file stays.
    private void OnRemove(object sender, RoutedEventArgs e)
    {
        DoRemoveSelected();
    }

    private void DoRemoveSelected()
    {
        var rows = SelectedRows();
        if (rows.Count == 0) return;
        var active = rows.Count(r => r.State != DownloadState.Completed);
        foreach (var row in rows)
        {
            if (row.State == DownloadState.Completed) RemoveRow(row, deleteFile: false);
            else CancelAndRemoveRow(row);
        }
        StatusLine.Text = active == 0
            ? $"Removed {rows.Count} task(s) from the list. Files on disk were kept."
            : $"Cancelling {active} task(s) and removing them from the list. Partial files were kept.";
    }

    internal void RemoveRow(DownloadRow row, bool deleteFile)
    {
        // Only touch disk state for non-running rows: a running row's engine
        // task still owns both files; its removal is remove-only (existing).
        if (row.State != DownloadState.Running)
        {
            if (deleteFile) DeleteTaskArtifacts(row.TargetPath);
            // Removing the row abandons its resume anchor — drop the journal too
            // so journal/ does not accumulate orphans.
            try { if (File.Exists(row.JournalPath)) File.Delete(row.JournalPath); }
            catch (IOException) { }
        }
        _manager.RemoveAt(row, allowEmptyStore: true);
    }

    // Destructive removal also takes yt-dlp/HLS part files, which are not the
    // final target but are still data this task wrote.
    private static void DeleteTaskArtifacts(string targetPath)
    {
        if (string.IsNullOrWhiteSpace(targetPath)) return;
        TryDeleteFile(targetPath);
        TryDeleteFile(targetPath + ".ytdl");
        var directory = Path.GetDirectoryName(targetPath);
        var name = Path.GetFileName(targetPath);
        if (string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(name) || !Directory.Exists(directory)) return;
        try
        {
            foreach (var part in Directory.EnumerateFiles(directory, name + ".part*"))
            {
                TryDeleteFile(part);
            }
            // aria2's resume bitmap for a torrent payload (and the Hls/Dash
            // equivalents are covered by .part* above).
            foreach (var ctrl in Directory.EnumerateFiles(directory, name + ".aria2"))
            {
                TryDeleteFile(ctrl);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static void TryDeleteFile(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private void OnSettings(object sender, RoutedEventArgs e)
    {
        var dialog = new SettingsDialog(_settings) { Owner = this };
        if (dialog.ShowDialog() == true) ApplySettings(dialog);
    }

    private void ApplySettings(SettingsDialog dialog)
    {
        _settings.DefaultConnections = dialog.DefaultConnections;
        _settings.DefaultDirectory = dialog.DefaultDirectory;
        _settings.MaxConcurrentDownloads = dialog.MaxConcurrentDownloads;
        _settings.AutoStartWithWindows = dialog.AutoStartWithWindows;
        _settings.ClipboardMonitoring = dialog.ClipboardMonitoring;
        _settings.ForceCaptureKey = dialog.ForceCaptureKey;
        _settings.PreventCaptureKey = dialog.PreventCaptureKey;
        _settings.TempDirectory = dialog.TempDirectory;
        _settings.UiLanguage = dialog.UiLanguage;
        _settings.CheckForUpdatesDaily = dialog.CheckForUpdatesDaily;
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
        _settings.CompletedFileAction = dialog.CompletedFileAction;
        _settings.ConfirmDeleteFiles = dialog.ConfirmDeleteFiles;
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
        CategoryTaxonomy.SetUserCategories(dialog.WorkingCategories);
        RebuildTree();
        StartScheduleMonitor();
        UpdateIntegrationStatus();
    }

    // Opt-in once-a-day update check (FF-0012). Never runs in a smoke launch
    // (App.SmokeMode), never when the toggle is off, and never more than once
    // per 24h. The single request goes to the configured feed only; nothing
    // modal and no installer is ever launched from here.
    internal async Task MaybeAutoUpdateCheckAsync(bool ignoreSmokeMode = false)
    {
        if (!ignoreSmokeMode && App.SmokeMode) return;
        if (!_settings.CheckForUpdatesDaily) return;
        if (string.IsNullOrWhiteSpace(_settings.UpdateFeedUrl)) return;
        var now = DateTime.UtcNow;
        if (_settings.LastUpdateCheckUtc is { } last && now - last < TimeSpan.FromHours(24)) return;

        // Stamp before awaiting so a crash mid-check cannot loop tomorrow.
        _settings.LastUpdateCheckUtc = now;
        _settings.Save();
        try
        {
            var version = typeof(App).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
            var result = await UpdateChecker.CheckAsync(_settings.UpdateFeedUrl, version);
            StatusLine.Text = result.Kind switch
            {
                UpdateCheckKind.Available => $"ReaDM v{result.Version} is available (About > Check for updates).",
                UpdateCheckKind.UpToDate => "You're on the latest version.",
                _ => ""
            };
        }
        catch
        {
            // A failed background check is silent by design; the timestamp is
            // already saved so it retries tomorrow, not on every launch.
        }
    }

    // Smoke for the once-a-day gate: exercises the production method with
    // ignoreSmokeMode so the harness launch can still prove toggle-off =
    // zero requests and toggle-on + due = exactly one request.
    internal async Task AutoSmokeAutoUpdateAsync(string report, string feedUrl, bool enabled)
    {
        var lines = new List<string> { $"FEED={feedUrl}", $"ENABLED={enabled}" };
        try
        {
            _settings.CheckForUpdatesDaily = enabled;
            _settings.UpdateFeedUrl = feedUrl;
            _settings.LastUpdateCheckUtc = null;
            _settings.Save();
            lines.Add("STAMP_BEFORE=none");
            await MaybeAutoUpdateCheckAsync(ignoreSmokeMode: true);
            lines.Add($"STATUS={StatusLine.Text}");
            lines.Add($"LAST_CHECK_SAVED={(_settings.LastUpdateCheckUtc is not null ? "True" : "False")}");
            lines.Add($"SETTINGS_TOGGLE={_settings.CheckForUpdatesDaily}");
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
            var dialog = new SettingsDialog(_settings);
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
                var file = Path.Combine(root, "src", "ReaDM.Shell", name);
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

    // Walks up from the build output to the checkout that owns the sources.
    // The literal scan is a developer smoke, so a missing checkout is a clear
    // reported failure rather than a silent pass.
    private static string? FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "src", "ReaDM.Shell", "MainWindow.xaml")))
                return directory.FullName;
            directory = directory.Parent;
        }
        return null;
    }

    private void OnExit(object sender, RoutedEventArgs e) => QuitApp(force: true);

    private static void SmokeWrite(string report, IEnumerable<string> lines)
    {
        try { File.WriteAllLines(report, lines.ToArray()); } catch { }
    }

    private static void SmokeAppend(string report, IEnumerable<string> lines)
    {
        try { File.AppendAllLines(report, lines.ToArray()); } catch { }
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
    }

    private void OnDeleteCompleted(object sender, RoutedEventArgs e)
    {
        var done = _manager.Rows.Where(r => r.State == DownloadState.Completed).ToList();
        foreach (var r in done) RemoveRow(r, deleteFile: false);
        if (done.Count > 0)
        {
            StatusLine.Text = $"Removed {done.Count} completed task(s) from the list. Files were kept.";
        }
    }

    private void OnScheduler(object sender, RoutedEventArgs e) => ToggleScheduleView();

    private void OnStartQueue(object sender, RoutedEventArgs e) => StartQueueNow(SelectedQueueLane());

    private void OnStopQueue(object sender, RoutedEventArgs e) => StopQueueNow(SelectedQueueLane(), manual: true);

    private void OnTellAFriend(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(this,
            "ReaDM - Modern High-Speed Download Manager\n\nRecommend ReaDM to your friends and colleagues!",
            "Tell a Friend", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void OnToggleCategories(object sender, RoutedEventArgs e)
    {
        var show = sender is MenuItem item
            ? item.IsChecked
            : CategoryColumn.Width.Value <= 0;
        CategoryColumn.Width = new GridLength(show ? 200 : 0);
    }

    private void OnRefreshView(object sender, RoutedEventArgs e) => RefreshFilteredView();

    private void OnRegistrationInfo(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(this,
            "ReaDM 1.0\nStatus: Registered & Active\nFree and Open-Source Software",
            "Registration", MessageBoxButton.OK, MessageBoxImage.Information);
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
        var dialog = new SettingsDialog(_settings) { Owner = this };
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
            dialog = new SettingsDialog(_settings) { Owner = this };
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

    internal async void AutoSmokeDuplicate(string report, string policy)
    {
        var action = ParseDuplicatePolicy(policy);
        if (action == DuplicateLinkAction.Ask) action = DuplicateLinkAction.Skip;
        var root = Path.Combine(Path.GetTempPath(), "readm-dup-smoke");
        var url = "http://127.0.0.1:9/readm-dup.bin";
        var lines = new List<string> { $"POLICY={policy}", $"ACTION={action}" };
        DownloadRow? seed = null;
        DownloadRow? added = null;
        try
        {
            Directory.CreateDirectory(root);
            foreach (var old in _manager.FindDuplicateLinks(url).ToList()) _manager.RemoveAt(old, allowEmptyStore: true);
            seed = _manager.AddPendingRow(url, root, 2, fileNameOverride: "readm-dup.bin");
            seed.SetTerminated(DownloadState.Completed);
            File.WriteAllText(seed.TargetPath, "seed");
            var seedPath = seed.TargetPath;
            lines.Add($"SEED_PATH={seedPath}");
            lines.Add($"SEED_FILE_BEFORE={File.Exists(seedPath)}");
            added = await AddDownloadAsync(new AddDownloadRequest(url, root, 1,
                FileNameOverride: "readm-dup.bin", Deferred: true, ForcedAction: action));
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

    private void ShowTipOfDay()
    {
        var dialog = new TipOfTheDayDialog(_settings) { Owner = this };
        dialog.ShowDialog();
    }

    private void OnAbout(object sender, RoutedEventArgs e)
    {
        new AboutDialog(_settings) { Owner = this }.ShowDialog();
    }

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
                $"HIST0={_settings.UrlHistory.FirstOrDefault() ?? ""}",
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
                if (_progressDialogs.TryGetValue(first, out var dialog) && dialog.SegmentBarCount > 0)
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
            lines.Add($"PROGRESS_BARS={progress?.SegmentBarCount ?? 0}");
            lines.Add($"PROGRESS_CHIPS={progress?.ConnectionChipCount ?? 0}");
            lines.Add($"PROGRESS_AVG={progress?.AverageValue.Text ?? "-"}");
            lines.Add($"PROGRESS_SPEED={progress?.SpeedValue.Text ?? "-"}");
            lines.Add($"PROGRESS_LEFT={progress?.TimeLeftValue.Text ?? "-"}");
            lines.Add($"PROGRESS_RESUME={progress?.ResumeValue.Text ?? "-"}");
            lines.Add($"PROGRESS_WINDOW={progress?.WindowState.ToString() ?? "-"}");
            lines.Add($"PROGRESS_DELETE_DEFAULT={progress?.DeletePartialCheck.IsChecked}");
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
                    var cancelAt = progress.CancelButton.TranslatePoint(new Point(0, 0), progress);
                    var pauseInside = pauseAt.X >= 0 &&
                        pauseAt.X + progress.PauseButton.ActualWidth <= progress.ActualWidth &&
                        pauseAt.Y >= 0 &&
                        pauseAt.Y + progress.PauseButton.ActualHeight <= progress.ActualHeight;
                    lines.Add($"PROGRESS_LAYOUT_W={width:F0} PAUSE_X={pauseAt.X:F1} " +
                        $"PAUSE_Y={pauseAt.Y:F1} CANCEL_RIGHT={cancelAt.X + progress.CancelButton.ActualWidth:F1} " +
                        $"CLIENT={progress.ActualWidth:F0}x{progress.ActualHeight:F0} PAUSE_INSIDE={pauseInside}");
                    if (width is 480d or 420d)
                        CaptureDialog(progress, Path.Combine(directory, $"progress-{width:F0}.png"));
                }
                progress.Width = savedWidth;
                progress.UpdateLayout();
            }

            _manager.Pause(first);
            await System.Threading.Tasks.Task.Delay(600);
            lines.Add($"PAUSE_STATUS={progress?.StatusText.Text ?? "-"}");
            lines.Add($"PAUSE_BUTTON={progress?.PauseButton.Content ?? "-"}");
            _manager.Resume(first);
            await System.Threading.Tasks.Task.Delay(300);
            lines.Add($"RESUME_STATE={first.State}");

            for (var i = 0; i < 400 && !_completeDialogs.ContainsKey(first); i++)
            {
                if (first.State is DownloadState.Error or DownloadState.Cancelled) break;
                await System.Threading.Tasks.Task.Delay(100);
            }
            if (_completeDialogs.TryGetValue(first, out var complete))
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
                if (_progressDialogs.ContainsKey(second)) suppressedProgress = true;
                if (second.State is DownloadState.Completed or DownloadState.Error or DownloadState.Cancelled) break;
                await System.Threading.Tasks.Task.Delay(100);
            }
            await System.Threading.Tasks.Task.Delay(800);
            lines.Add($"SUPPRESS_PROGRESS={!suppressedProgress}");
            lines.Add($"SUPPRESS_COMPLETE={!_completeDialogs.ContainsKey(second)}");
            lines.Add($"SECOND_STATE={second.State}");

            _settings.ProgressStartView = "minimized";
            var third = await _manager.AddFromUrlAsync(url, directory, 4);
            created.Add(third);
            DownloadProgressDialog? minimized = null;
            for (var i = 0; i < 400; i++)
            {
                if (_progressDialogs.TryGetValue(third, out var dialog))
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
                if (_progressDialogs.TryGetValue(row, out var dialog)) dialog.CloseForTerminal();
                if (_completeDialogs.TryGetValue(row, out var completeDialog)) completeDialog.Close();
                RemoveRow(row, deleteFile: true);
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

        var directory = Path.Combine(Path.GetTempPath(), "readm-grabber-thumbs-smoke");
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
            var scratch = new AppSettings { UpdateFeedUrl = feedUrl };
            var dialog = new AboutDialog(scratch) { Owner = this, ShowInTaskbar = false };
            dialog.Show();
            dialog.UpdateLayout();
            lines.Add($"ABOUT_VERSION={dialog.VersionText.Text}");
            lines.Add($"STATUS_INITIAL={dialog.UpdateStatusText.Text}");
            lines.Add($"OPEN_VISIBLE_INITIAL={dialog.OpenDownloadButton.Visibility}");

            await dialog.RunCheckAsync();
            lines.Add($"STATUS={dialog.UpdateStatusText.Text}");
            lines.Add($"OPEN_VISIBLE={dialog.OpenDownloadButton.Visibility == Visibility.Visible}");

            var aboutShot = Path.Combine(Path.GetDirectoryName(report) ?? ".",
                Path.GetFileNameWithoutExtension(report) + "-about.png");
            CaptureDialog(dialog, aboutShot);
            lines.Add($"ABOUT_SHOT={File.Exists(aboutShot)}");
            dialog.Close();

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

    // Restore the last normal placement, clamped to the current virtual screen
    // so a monitor that disappeared cannot strand the window off-screen.
    private void RestoreWindowPlacement()
    {
        if (_settings.WindowWidth is { } savedWidth && savedWidth > 0
            && _settings.WindowHeight is { } savedHeight && savedHeight > 0)
        {
            var maxWidth = Math.Max(640, SystemParameters.VirtualScreenWidth);
            var maxHeight = Math.Max(480, SystemParameters.VirtualScreenHeight);
            Width = Math.Min(Math.Max(640, savedWidth), maxWidth);
            Height = Math.Min(Math.Max(480, savedHeight), maxHeight);
        }

        if (_settings.WindowLeft is { } savedLeft && _settings.WindowTop is { } savedTop)
        {
            var left = SystemParameters.VirtualScreenLeft;
            var top = SystemParameters.VirtualScreenTop;
            var right = left + SystemParameters.VirtualScreenWidth;
            var bottom = top + SystemParameters.VirtualScreenHeight;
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
        SaveWindowPlacement();
        if (_settings.CloseToTray && !_forceExit)
        {
            e.Cancel = true;
            _windowHiddenToTray = true;
            Hide();
            return;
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
        Persist();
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

            var dialog = new SettingsDialog(_settings) { Owner = this };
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
            if (row.State is DownloadState.Paused or DownloadState.Cancelled or DownloadState.Error)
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
                RemoveRow(row, deleteFile: mode == "delete");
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

    private void OnListDrop(object sender, DragEventArgs e) => OfferDroppedData(e.Data);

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
            var list = TryBuildFileDropList(_manager.Rows[0]);
            StatusLine.Text = list is null
                ? "dragout-declined"
                : "dragout-ok: " + string.Join(";", list.Cast<string>());
        });
    }

    internal void OfferDroppedData(IDataObject data, bool smokeAutoStart = false, Window? basketOwner = null)
    {
        var verdict = EvaluateDrop(data);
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

    private static ListViewItem? HitListItem(DependencyObject? source)
    {
        var dep = source;
        while (dep is not null && dep is not ListViewItem)
        {
            dep = System.Windows.Media.VisualTreeHelper.GetParent(dep);
        }
        return dep as ListViewItem;
    }

    private static T? FindAncestor<T>(DependencyObject? source) where T : DependencyObject
    {
        var dep = source;
        while (dep is not null && dep is not T)
        {
            dep = System.Windows.Media.VisualTreeHelper.GetParent(dep);
        }
        return dep as T;
    }

    private static bool IsRowActionSource(DependencyObject? source)
        => FindAncestor<Button>(source) is not null;

    // Drag-out (M2): pressing the left button inside a row and moving past
    // the system drag threshold offers that row's file as a FileDrop list,
    // draggable into Explorer or any shell drop target. Rows whose file is
    // missing on disk (error / cancelled without partial) decline.
    private System.Windows.Point? _dragStart;

    private void OnListMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        // Row action buttons own the click; arming the drag tracker here would
        // turn a button drag into an OLE drag-out of the download file.
        if (IsRowActionSource(e.OriginalSource as DependencyObject))
        {
            _dragStart = null;
            return;
        }
        _dragStart = e.GetPosition(Downloads);
    }

    // IDM behavior: double-clicking a list row opens its properties dialog.
    private void OnRowDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (IsRowActionSource(e.OriginalSource as DependencyObject)) return;
        if (HitListItem(e.OriginalSource as DependencyObject) is null) return;
        if (Downloads.SelectedItem is DownloadRow row &&
            _progressDialogs.TryGetValue(row, out var progress))
        {
            progress.Show();
            progress.WindowState = WindowState.Normal;
            progress.Activate();
            return;
        }
        if (Downloads.SelectedItem is DownloadRow) OpenRowProperties(focusUrl: false);
    }

    private void OnListMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (e.LeftButton != System.Windows.Input.MouseButtonState.Pressed || _dragStart is not { } start) return;
        var pos = e.GetPosition(Downloads);
        if (Math.Abs(pos.X - start.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(pos.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _dragStart = null; // a press starts at most one OLE drag
        if (HitListItem(e.OriginalSource as DependencyObject) is not { } item) return;
        if (Downloads.ItemContainerGenerator.ItemFromContainer(item) is not DownloadRow row) return;
        if (TryBuildFileDropList(row) is not { } list) return;
        var data = new DataObject();
        data.SetFileDropList(list);
        try
        {
            _ = DragDrop.DoDragDrop(Downloads, data, DragDropEffects.Copy | DragDropEffects.Move);
        }
        catch
        {
            // no external receiver accepted the drag; nothing more to do
        }
    }

    private static System.Collections.Specialized.StringCollection? TryBuildFileDropList(DownloadRow row)
    {
        if (string.IsNullOrEmpty(row.TargetPath) || !File.Exists(row.TargetPath)) return null;
        return new System.Collections.Specialized.StringCollection { row.TargetPath };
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
        ShowFromTray();

        if (!string.IsNullOrWhiteSpace(url))
        {
            var trimmedUrl = url.Trim();
            if (!Uri.TryCreate(trimmedUrl, UriKind.Absolute, out var uri) ||
                (uri.Scheme is not ("http" or "https") && !ReaDM.Core.Engine.FtpProtocol.IsFtp(uri)))
            {
                StatusLine.Text = $"Ignored invalid CLI URL: {url}";
                if (!silent)
                {
                    MessageBox.Show(this,
                        $"The URL '{url}' is not a valid HTTP, HTTPS, or FTP address.",
                        "ReaDM", MessageBoxButton.OK, MessageBoxImage.Warning);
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
        _scheduleViewActive = !_scheduleViewActive;
        ScheduleView.Visibility = _scheduleViewActive ? Visibility.Visible : Visibility.Collapsed;
        DownloadView.Visibility = _scheduleViewActive ? Visibility.Collapsed : Visibility.Visible;
        SchedulerButton.Tag = _scheduleViewActive ? "active" : null;
        if (!_scheduleViewActive)
        {
            StatusLine.Text = "Ready";
            return;
        }

        _scheduleWeekStart = WeekStartFor(DateTime.Today);
        RefreshScheduleView();
        var offset = Math.Max(0, (DateTime.Now.Hour - 2) * ScheduleGrid.HourHeight);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,
            new Action(() => ScheduleScroll.ScrollToVerticalOffset(offset)));
        StatusLine.Text = "Schedule matrix: queue and Grabber windows for the selected week.";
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
        var offset = Math.Max(0, (DateTime.Now.Hour - 2) * ScheduleGrid.HourHeight);
        ScheduleScroll.ScrollToVerticalOffset(offset);
    }

    private void OnScheduleOpenDialog(object sender, RoutedEventArgs e)
    {
        OpenQueueScheduler();
        if (_scheduleViewActive) RefreshScheduleView();
    }

    private void OnScheduleBlockClicked(object? sender, ScheduleBlockClickedEventArgs e)
    {
        if (e.Block.Payload is GrabberProject project)
        {
            ScheduleGrabberProject(project);
        }
        else if (e.Block.Payload is QueueDefinition definition)
        {
            OpenQueueScheduler(definition.Name);
        }
        if (_scheduleViewActive) RefreshScheduleView();
    }

    private void RefreshScheduleView()
    {
        if (ScheduleGrid is null || ScheduleDayHeaders is null || ScheduleRangeText is null
            || ScheduleBandwidthText is null || ScheduleEmpty is null) return;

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
        ScheduleRangeText.Text = FormatScheduleRange(_scheduleWeekStart);
        ScheduleBandwidthText.Text = FormatBandwidthCap();

        var blocks = BuildScheduleBlocks();
        ScheduleGrid.Now = DateTime.Now;
        var keepRecurring = ScheduledPainterMigration.HasRecurring(_settings.ScheduledPainters);
        ScheduleGrid.SetSchedule(_scheduleWeekStart, blocks, preservePaintedAcrossWeeks: keepRecurring);
        if (!keepRecurring)
        {
            var persisted = ScheduledPainterMigration.Find(_settings.ScheduledPainters, _scheduleWeekStart);
            ScheduleGrid.RestorePaintedState(persisted);
        }
        ScheduleEmpty.Visibility = blocks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnSchedulePaintedSlotsChanged(object? sender, EventArgs e)
    {
        // Persistence is the explicit contract of this grid: the painted mask
        // survives closing/reopening ReaDM. Recurring masks are replaced as one
        // unit; a one-time mask is keyed to its Monday-based week.
        var recurring = ScheduledPainterMigration.HasRecurring(_settings.ScheduledPainters);
        var kind = recurring ? "recurring-weekly" : "one-time";
        var snapshot = ScheduleGrid.CapturePaintedState(kind, DateTimeOffset.UtcNow);
        _settings.ScheduledPainters = ScheduledPainterMigration.Replace(
            _settings.ScheduledPainters, snapshot, replaceRecurring: recurring);
        _settings.Save();
    }

    private static string FormatScheduleRange(DateTime weekStart)
    {
        var end = weekStart.AddDays(6);
        return weekStart.Month == end.Month
            ? $"{weekStart:MMM d} \u2013 {end:d}"
            : $"{weekStart:MMM d} \u2013 {end:MMM d}";
    }

    private string FormatBandwidthCap()
    {
        var kb = Math.Max(0, _settings.SpeedLimitKbPerSec);
        if (kb == 0) return "Unlimited";
        return kb >= 1024 ? $"{kb / 1024d:0.#} MB/s" : $"{kb} KB/s";
    }

    private List<ScheduleBlock> BuildScheduleBlocks()
    {
        var blocks = new List<ScheduleBlock>();
        EnsureQueueDefinitions();
        var customIndex = 0;

        foreach (var def in _settings.Queues)
        {
            if (string.IsNullOrWhiteSpace(def.Name)) continue;
            var colors = ScheduleQueueColors(def.Name, customIndex++);
            if (!TryParseClock(def.StartTime, out var start)) continue;

            var hasStop = TryParseClock(def.StopTime, out var stop)
                          && stop > TimeSpan.Zero && stop != start;
            var waiting = _manager.Rows.Count(row =>
                string.Equals(row.Queue, def.Name, StringComparison.Ordinal)
                && row.State == DownloadState.Queued);
            var title = ScheduleQueueLabel(def.Name);
            var detail = def.IsPeriodic
                ? $"Every {Math.Max(1, def.PeriodMinutes)} min \u00b7 {waiting} waiting"
                : $"{waiting} {(waiting == 1 ? "file" : "files")} waiting";

            for (var day = 0; day < 7; day++)
            {
                var dayStart = _scheduleWeekStart.AddDays(day);
                var from = dayStart + start;
                var to = hasStop ? dayStart + stop : from.AddHours(1);
                if (to <= from) to = to.AddDays(1);
                AddScheduleSegments(blocks, from, to, title, detail, colors, def, compact: false);
            }
        }

        var blockText = ThemeManager.GetBrush("TextPrimaryBrush");
        var grabberColors = (ScheduleBrush(0x34, 0xD3, 0x99, 0x24),
            ScheduleBrush(0x34, 0xD3, 0x99, 0x80),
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
                    project, compact: true);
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
                    project, compact: false);
            }
        }

        return blocks;
    }

    private void AddScheduleSegments(List<ScheduleBlock> blocks, DateTime from, DateTime to,
        string title, string detail, (Brush Fill, Brush Stroke, Brush Text) colors,
        object payload, bool compact)
    {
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
                IsCompact = compact
            });
        }
    }

    private static (Brush Fill, Brush Stroke, Brush Text) ScheduleQueueColors(string lane, int index)
    {
        var text = ThemeManager.GetBrush("TextPrimaryBrush");
        if (string.Equals(lane, "General", StringComparison.Ordinal))
        {
            return (ScheduleBrush(0x3B, 0x82, 0xF6, 0x2E),
                ScheduleBrush(0x3B, 0x82, 0xF6, 0x80),
                text);
        }
        if (string.Equals(lane, "Synchronization queue", StringComparison.Ordinal))
        {
            return (ScheduleBrush(0xA7, 0x8B, 0xFA, 0x2A),
                ScheduleBrush(0xA7, 0x8B, 0xFA, 0x80),
                text);
        }

        var palette = new (byte R, byte G, byte B)[]
        {
            (0xF5, 0x9E, 0x0B), (0xF4, 0x72, 0xB6), (0x22, 0xD3, 0xEE),
            (0xF9, 0x73, 0x16), (0x84, 0xCC, 0x16)
        };
        var color = palette[Math.Abs(index) % palette.Length];
        return (ScheduleBrush(color.R, color.G, color.B, 0x24),
            ScheduleBrush(color.R, color.G, color.B, 0x78),
            text);
    }

    private static string ScheduleQueueLabel(string lane) => lane switch
    {
        "General" => "Main queue",
        "Synchronization queue" => "Sync queue",
        _ => lane
    };

    private static SolidColorBrush ScheduleBrush(byte r, byte g, byte b, byte a = 0xFF)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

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
            outDirectory ??= Path.Combine(Path.GetTempPath(), "readm-ftp-grabber-" + Guid.NewGuid().ToString("N"));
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
            var result = await new GrabberCrawler().CrawlAsync(project, null, cts.Token);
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
                TargetPath = Path.Combine(Path.GetTempPath(), "readm-quota-quota.bin"),
                Queue = queueName,
                State = DownloadState.Paused,
                ManualPause = false,
                IsHeld = false
            };
            var manualRow = new DownloadRow
            {
                Url = "http://127.0.0.1:1/manual.bin",
                TargetPath = Path.Combine(Path.GetTempPath(), "readm-quota-manual.bin"),
                Queue = queueName,
                State = DownloadState.Paused,
                ManualPause = true,
                IsHeld = false
            };
            var heldRow = new DownloadRow
            {
                Url = "http://127.0.0.1:1/held.bin",
                TargetPath = Path.Combine(Path.GetTempPath(), "readm-quota-held.bin"),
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
