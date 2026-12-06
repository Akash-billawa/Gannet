using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Gannet.Core.Grabber;

namespace Gannet.Shell;

/// <summary>
/// Site Grabber main action window. It runs the Core crawler for one saved
/// project, shows the explored site tree and the file candidates, and hands
/// checked files to the normal DownloadManager. Check state and results are
/// persisted per project under %LOCALAPPDATA%\Gannet\grabber.
///
/// M38b keeps the download mapping flat: files are named from the crawler's
/// sanitized local name and land in the project's folder/category. Relative
/// subfolders and offline link rewriting are the M38c increment.
/// </summary>
public partial class GrabberDialog : Window
{
    private readonly GrabberProject _project;
    private readonly AppSettings _settings;
    private readonly DownloadManager _manager;
    private readonly Action _persist;
    private readonly bool _startOnOpen;

    private GrabberCrawlResult? _result;
    private List<GrabberFileRow> _rows = new();
    private CancellationTokenSource? _crawlCts;
    private bool _isExploring;
    private bool _scheduledBusy;
    private bool _addedChecked;
    private int _lastCheckIndex = -1;
    private bool _thumbnailsMode;
    private CancellationTokenSource? _thumbCts;
    private ThumbnailLoadSummary? _lastThumbSummary;
    private System.Threading.Tasks.Task? _hydrationTask;

    public GrabberDialog(GrabberProject project, AppSettings settings, DownloadManager manager,
        Action persist, bool startOnOpen = false)
    {
        InitializeComponent();
        _project = project;
        _settings = settings;
        _manager = manager;
        _persist = persist;
        _startOnOpen = startOnOpen;

        ProjectTitleText.Text = project.Name;
        _result = GrabberProjectStore.LoadResult(project.Id);
        BuildViews();
        UpdateActionState();
        if (_result is { } loaded)
        {
            StatusLine.Text = loaded.Pages.Count > 0
                ? Strings.Format("g-saved-results", loaded.CrawledAt.ToLocalTime().ToString("g"))
                : Strings.Get("g-choose-start-explore");
        }
    }

    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        if (_startOnOpen && !_scheduledBusy) _ = ExploreAsync(preserveChecks: false);
    }

    // Scripted verification builds a dialog from a deterministic result without
    // touching the network or the live project store.
    internal void SmokeSeed(GrabberCrawlResult result)
    {
        _result = result;
        BuildViews();
        UpdateActionState();
        StatusLine.Text = Strings.Get("g-seeded-smoke");
    }

    /// <summary>
    /// Checks one file row by its URL and unchecks the rest. The Grabber smoke
    /// uses this to prove only the selected file is downloaded.
    /// </summary>
    internal void SmokeCheckOnly(string url)
    {
        foreach (var row in _rows)
        {
            row.IsChecked = string.Equals(row.Url, url, StringComparison.OrdinalIgnoreCase);
        }
        UpdateActionState();
        UpdateSummary();
    }

    /// <summary>Runs the same path the "Download checked" button runs.</summary>
    internal void SmokeDownloadChecked() => AddChecked(startNow: true);

    internal int SmokeRowCount => _rows.Count;
    internal int SmokePageCount => PageTree.Items.Count;

    internal bool IsExploring => _isExploring;

    /// <summary>The result currently shown, including unsaved check edits.</summary>
    internal GrabberCrawlResult? CurrentResult => _result;

    /// <summary>
    /// Marks the window as driven by the scheduler. The user-facing action
    /// buttons stay disabled until the scheduled run ends, but closing the
    /// window remains safe: the run continues without it.
    /// </summary>
    internal void SetScheduledBusy(bool busy)
    {
        _scheduledBusy = busy;
        UpdateActionState();
    }

    internal void ShowScheduledStatus(string status)
    {
        StatusLine.Text = status;
    }

    internal void ApplyScheduledResult(GrabberCrawlResult result, string status)
    {
        _result = result;
        BuildViews();
        StatusLine.Text = status;
    }

    private async void OnExplore(object sender, RoutedEventArgs e)
    {
        if (_isExploring)
        {
            _crawlCts?.Cancel();
            StatusLine.Text = Strings.Get("g-stopping");
            return;
        }
        await ExploreAsync(preserveChecks: false);
    }

    private async void OnUpdateAll(object sender, RoutedEventArgs e)
    {
        if (_isExploring) return;
        await ExploreAsync(preserveChecks: true);
    }

    private async Task ExploreAsync(bool preserveChecks)
    {
        if (_isExploring || _scheduledBusy) return;

        Dictionary<string, bool>? previousChecks = null;
        if (preserveChecks && _result is { } previous)
        {
            previousChecks = previous.Files.ToDictionary(file => file.Url, file => file.IsChecked,
                StringComparer.OrdinalIgnoreCase);
        }

        _isExploring = true;
        UpdateActionState();
        using var cts = new CancellationTokenSource();
        _crawlCts = cts;

        try
        {
            var progress = new Progress<GrabberProgress>(value =>
            {
                StatusLine.Text = Strings.Format("g-exploring", value.Pages, value.Files) +
                    Shorten(value.CurrentUrl);
            });

            var crawler = new GrabberCrawler(
                ftpProxy: DownloadManager.ResolveFtpProxyForCrawl(_settings, _project.StartUrl));
            var result = await crawler.CrawlAsync(_project, progress, cts.Token);
            var listingNote = result.ListingMode.Length > 0
                ? $" (FTP {result.ListingMode})"
                : "";

            if (previousChecks is not null)
            {
                foreach (var file in result.Files)
                {
                    if (previousChecks.TryGetValue(file.Url, out var isChecked))
                    {
                        file.IsChecked = isChecked;
                    }
                }
            }

            _result = result;
            TrySaveResult();
            BuildViews();
            StatusLine.Text = result.Truncated
                ? Strings.Format("g-stopped-at-limit", result.Pages.Count, result.Files.Count)
                : Strings.Format("g-finished", result.Pages.Count, result.Files.Count, listingNote);
        }
        catch (OperationCanceledException)
        {
            StatusLine.Text = Strings.Get("g-stopped");
        }
        catch (Exception ex)
        {
            StatusLine.Text = Strings.Format("g-failed", ex.Message);
        }
        finally
        {
            if (ReferenceEquals(_crawlCts, cts)) _crawlCts = null;
            _isExploring = false;
            UpdateActionState();
            UpdateSummary();
        }
    }

    private void BuildViews()
    {
        var pages = _result?.Pages ?? new List<GrabberPage>();
        var nodes = new Dictionary<string, GrabberTreeNode>(StringComparer.OrdinalIgnoreCase);
        var roots = new ObservableCollection<GrabberTreeNode>();

        foreach (var page in pages
                     .OrderBy(page => page.Depth)
                     .ThenBy(page => page.Url, StringComparer.OrdinalIgnoreCase))
        {
            var node = new GrabberTreeNode(page);
            if (page.ParentUrl.Length > 0 && nodes.TryGetValue(page.ParentUrl, out var parent))
            {
                parent.Children.Add(node);
            }
            else
            {
                roots.Add(node);
            }
            nodes[page.Url] = node;
        }

        PageTree.ItemsSource = roots;

        var files = _result?.Files ?? new List<GrabberFile>();
        _rows = files.Select(file => new GrabberFileRow(file, UpdateSummary)).ToList();
        foreach (var row in _rows) row.ResetThumbnail();
        FilesList.ItemsSource = _rows;
        ThumbList.ItemsSource = _rows;
        _lastCheckIndex = -1;
        UpdateSummary();
        UpdateActionState();
    }

    private void UpdateSummary()
    {
        if (SummaryText is null) return;
        if (_result is null)
        {
            SummaryText.Text = "";
            // A project with no cached result yet has no rows either; the hint
            // must show before any explore, not only after an empty crawl.
            if (EmptyHint is not null)
            {
                EmptyHint.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            return;
        }

        var pageCount = _result.Pages.Count;
        var fileCount = _rows.Count;
        var checkedCount = _rows.Count(row => row.IsChecked);
        var bytes = _rows.Sum(row => row.File.Size ?? 0);
        var issues = _result.Issues.Count;

        var parts = new List<string>
        {
            Strings.Format("g-summary-pages", pageCount),
            Strings.Format("g-summary-files", fileCount),
            Strings.Format("g-summary-checked", checkedCount),
            FormatSize(bytes)
        };
        if (issues > 0) parts.Add(Strings.Format("g-summary-issues", issues));
        if (_result.Truncated) parts.Add(Strings.Get("g-summary-limit"));
        if (_result.ListingMode.Length > 0) parts.Add(Strings.Format("g-summary-ftp", _result.ListingMode));
        SummaryText.Text = string.Join(" · ", parts);
        if (EmptyHint is not null)
        {
            EmptyHint.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void UpdateActionState()
    {
        if (ExploreButton is null) return;

        var hasRows = _rows.Count > 0;
        var hasChecked = _rows.Any(row => row.IsChecked);
        var idle = !_isExploring && !_scheduledBusy;
        ExploreButton.Content = _isExploring ? Strings.Get("g-stop-exploring") : Strings.Get("g-start-exploring");
        ExploreButton.ToolTip = _isExploring
            ? Strings.Get("g-stop-explore-tip")
            : Strings.Get("g-start-explore-tip");
        ExploreButton.IsEnabled = !_scheduledBusy;
        CheckAllButton.IsEnabled = hasRows && idle;
        UncheckAllButton.IsEnabled = hasChecked && idle;
        UpdateAllButton.IsEnabled = _result is not null && idle;
        AddCheckedButton.IsEnabled = hasChecked && idle;
        DownloadCheckedButton.IsEnabled = hasChecked && idle;
        StatisticsButton.IsEnabled = _result is not null;
        if (ListToggle is not null && ThumbnailsToggle is not null)
        {
            ListToggle.IsEnabled = _thumbnailsMode;
            ThumbnailsToggle.IsEnabled = !_thumbnailsMode;
        }
    }

    // Both views read the same row collection, so switching never touches
    // check state or selection - it only decides which control is visible.
    private void OnListMode(object sender, RoutedEventArgs e) => SetThumbnailsMode(false);

    private void OnThumbnailsMode(object sender, RoutedEventArgs e) => SetThumbnailsMode(true);

    private void SetThumbnailsMode(bool thumbnails)
    {
        _thumbnailsMode = thumbnails;
        FilesList.Visibility = thumbnails ? Visibility.Collapsed : Visibility.Visible;
        ThumbPanel.Visibility = thumbnails ? Visibility.Visible : Visibility.Collapsed;
        if (thumbnails)
        {
            // The panel starts collapsed, so item containers are only built on
            // first show. Re-binding once forces the measure pass; ItemsSource
            // is the same collection, so check state is untouched.
            var rows = _rows;
            ThumbList.ItemsSource = null;
            ThumbList.ItemsSource = rows;
            _hydrationTask = HydrateThumbnailsAsync();
        }
        else
        {
            _thumbCts?.Cancel();
        }
        UpdateActionState();
    }

    // Core decides what needs a thumbnail and where the cache lives; this only
    // fetches and decodes. Local raster files are read from disk, the rest are
    // fetched one at a time and cached, so the next open does no network call.
    private async Task HydrateThumbnailsAsync()
    {
        var previous = _thumbCts;
        previous?.Cancel();
        _thumbCts = new CancellationTokenSource();
        var cancellation = _thumbCts.Token;

        try
        {
            var plans = GrabberThumbnails.Plan(_rows.Select(row => row.File), maxFetches: 12,
                // Crawl results store the site-relative path; the file lives
                // under the project's save folder.
                relative => File.Exists(ResolveLocalPath(_project, relative)));
            var loader = new GrabberThumbnailLoader(_project);
            var summary = await loader.HydrateAsync(plans,
                plan => _rows.FirstOrDefault(row =>
                    string.Equals(row.File.Url, plan.Url, StringComparison.OrdinalIgnoreCase))!,
                () => GrabberCrawler.CreateClient(_project.LoginUser, _project.LoginPassword),
                cancellation);
            if (cancellation.IsCancellationRequested) return;
            _lastThumbSummary = summary;
            ThumbnailError = null;
        }
        catch (Exception ex)
        {
            // A hydration failure must be visible, not swallowed: the smoke
            // reports it and the operator sees it in the status line.
            ThumbnailError = ex.Message;
            StatusLine.Text = "Thumbnails could not be loaded: " + ex.Message;
        }
        finally
        {
            ThumbnailsHydrated?.Invoke();
        }
    }

    /// <summary>Load summary of the last hydration, for the smoke harness.</summary>
    internal ThumbnailLoadSummary? LastThumbnailSummary => _lastThumbSummary;

    /// <summary>Hydration failure message, or null when the last pass succeeded.</summary>
    internal string? ThumbnailError { get; private set; }

    /// <summary>
    /// The in-flight (or last finished) hydration task. Awaiting it is the
    /// deterministic way to know every thumbnail decision has landed.
    /// </summary>
    internal System.Threading.Tasks.Task? HydrationTask => _hydrationTask;

    /// <summary>True while the thumbnails grid is the visible file view.</summary>
    internal bool IsThumbnailsMode => _thumbnailsMode;

    /// <summary>
    /// Resolves a crawl local path against the project's save folder, mirroring
    /// the download planner. Absolute paths are returned untouched, so a smoke
    /// or a future migration can supply a full path directly.
    /// </summary>
    internal static string ResolveLocalPath(GrabberProject project, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative)) return "";
        if (Path.IsPathRooted(relative)) return relative;
        if (string.IsNullOrWhiteSpace(project.SaveDirectory)) return relative;
        try
        {
            return Path.GetFullPath(Path.Combine(project.SaveDirectory, relative));
        }
        catch
        {
            return relative;
        }
    }

    /// <summary>Fires when hydration finished, so scripted runs can wait for it.</summary>
    internal event Action? ThumbnailsHydrated;

    /// <summary>Tile count in the thumbnails view, or -1 when it is hidden.</summary>
    internal int SmokeTileCount => _thumbnailsMode ? ThumbList.Items.Count : -1;

    /// <summary>File count in the visible list, for view-parity assertions.</summary>
    internal int SmokeVisibleFileCount => _thumbnailsMode ? ThumbList.Items.Count : FilesList.Items.Count;

    /// <summary>Rows with a decoded thumbnail image.</summary>
    internal int SmokeThumbnailsLoadedCount => _rows.Count(row => row.HasThumbnail);

    /// <summary>Rows still showing a placeholder hint.</summary>
    internal int SmokeThumbnailsPlaceholderCount => _rows.Count(row => !row.HasThumbnail);

    protected override void OnClosed(EventArgs e)
    {
        if (_thumbnailsMode) ThumbnailsHydrated?.Invoke();
        _thumbCts?.Cancel();
        base.OnClosed(e);
    }

    private void OnCheckAll(object sender, RoutedEventArgs e)
    {
        foreach (var row in _rows) row.IsChecked = true;
        UpdateSummary();
        UpdateActionState();
    }

    private void OnUncheckAll(object sender, RoutedEventArgs e)
    {
        foreach (var row in _rows) row.IsChecked = false;
        UpdateSummary();
        UpdateActionState();
    }

    private void OnFileCheckClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: GrabberFileRow row }) return;
        var index = _rows.IndexOf(row);
        if (index < 0) return;

        // The documented shift-range check: the clicked row's new state is
        // applied to every row between the previous click and this one.
        if (_lastCheckIndex >= 0 && index != _lastCheckIndex
            && (Keyboard.Modifiers & ModifierKeys.Shift) != 0)
        {
            var state = row.IsChecked;
            var from = Math.Min(_lastCheckIndex, index);
            var to = Math.Max(_lastCheckIndex, index);
            for (var i = from; i <= to; i++) _rows[i].IsChecked = state;
        }

        _lastCheckIndex = index;
        UpdateSummary();
        UpdateActionState();
    }

    private void OnAddChecked(object sender, RoutedEventArgs e) => AddChecked(startNow: false);

    private void OnDownloadChecked(object sender, RoutedEventArgs e) => AddChecked(startNow: true);

    private void AddChecked(bool startNow)
    {
        var checkedRows = _rows.Where(row => row.IsChecked).ToList();
        if (checkedRows.Count == 0)
        {
            StatusLine.Text = Strings.Get("g-no-checked");
            return;
        }

        var planner = new GrabberTargetPlanner(_project, _settings,
            _manager.Rows.Select(row => row.TargetPath));
        if (!planner.CanPlace)
        {
            StatusLine.Text = Strings.Get("g-choose-save");
            return;
        }

        var existing = _manager.Rows
            .Select(row => row.Url)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = 0;
        var skipped = 0;
        var failed = 0;

        foreach (var row in checkedRows)
        {
            if (!existing.Add(row.Url))
            {
                skipped++;
                continue;
            }

            try
            {
                var plan = planner.Plan(row.File);
                var request = startNow
                    ? _manager.AddFromUrlAsync(
                        urlText: row.Url,
                        directory: plan.Directory,
                        connections: null,
                        description: row.File.Description,
                        categoryOverride: CategoryOverride(),
                        fileNameOverride: plan.FileName,
                        authUser: _project.LoginUser,
                        authPass: _project.LoginPassword,
                        referrer: row.File.Referrer,
                        allowExistingTarget: plan.AllowExisting)
                    : _manager.AddFromUrlDeferredAsync(
                        urlText: row.Url,
                        directory: plan.Directory,
                        connections: null,
                        description: row.File.Description,
                        categoryOverride: CategoryOverride(),
                        fileNameOverride: plan.FileName,
                        authUser: _project.LoginUser,
                        authPass: _project.LoginPassword,
                        referrer: row.File.Referrer,
                        allowExistingTarget: plan.AllowExisting);
                var addedRow = request.GetAwaiter().GetResult();
                addedRow.SourceProject = _project.Id;
                added++;
            }
            catch
            {
                failed++;
            }
        }

        _persist();
        _addedChecked = true;

        var parts = new List<string>
        {
            Strings.Format("g-checked-started-added", Strings.Get(startNow ? "g-started-word" : "g-added-word"), added, (added == 1 ? "" : "s"))
        };
        if (skipped > 0) parts.Add(Strings.Format("g-already-list", skipped));
        if (failed > 0) parts.Add(Strings.Format("g-failed-count", failed));
        StatusLine.Text = string.Join(" · ", parts) + ".";
    }

    private string? CategoryOverride()
        => string.Equals(_project.SaveMode, "category", StringComparison.OrdinalIgnoreCase)
           && !string.IsNullOrWhiteSpace(_project.SaveCategory)
            ? _project.SaveCategory
            : null;

    private void OnStatistics(object sender, RoutedEventArgs e)
    {
        if (_result is null) return;

        var files = _result.Files;
        var bytes = files.Sum(file => file.Size ?? 0);
        var checkedCount = files.Count(file => file.IsChecked);
        var lines = new List<string>
        {
            _project.Name,
            _project.StartUrl,
            "",
            Strings.Format("g-stats-pages", _result.Pages.Count),
            Strings.Format("g-stats-files", files.Count, checkedCount),
            Strings.Format("g-stats-total-size", FormatSize(bytes)),
            Strings.Format("g-stats-issues", _result.Issues.Count),
            Strings.Format("g-stats-explored", _result.CrawledAt.ToLocalTime().ToString("g"))
        };

        var byType = files
            .GroupBy(file => GrabberFileRow.TypeLabel(file))
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
            .Take(8)
            .ToList();
        if (byType.Count > 0)
        {
            lines.Add("");
            lines.Add(Strings.Get("g-stats-top-types"));
            lines.AddRange(byType.Select(group => $"  {group.Key}: {group.Count()}"));
        }
        if (_result.Issues.Count > 0)
        {
            lines.Add("");
            lines.Add(Strings.Get("g-stats-first-issues"));
            lines.AddRange(_result.Issues.Take(5).Select(issue =>
                $"  {issue.Message} — {Shorten(issue.Url)}"));
        }

        MessageBox.Show(this, string.Join(Environment.NewLine, lines), Strings.Get("g-stats-title"),
            MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void OnFileSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isExploring) return;
        if (FilesList.SelectedItem is GrabberFileRow row)
        {
            StatusLine.Text = row.Url;
        }
    }

    private void OnCopyFileUrl(object sender, RoutedEventArgs e)
    {
        if (FilesList.SelectedItem is GrabberFileRow row)
        {
            TrySetClipboard(row.Url);
        }
    }

    private void OnCopyLocalPath(object sender, RoutedEventArgs e)
    {
        if (FilesList.SelectedItem is GrabberFileRow row)
        {
            TrySetClipboard(row.LocalPath);
        }
    }

    private void TrySetClipboard(string text)
    {
        try
        {
            Clipboard.SetText(text);
            StatusLine.Text = Strings.Get("g-copied-clipboard");
        }
        catch (Exception ex)
        {
            StatusLine.Text = "Clipboard unavailable: " + ex.Message;
        }
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnSchedule(object sender, RoutedEventArgs e)
    {
        var dialog = new GrabberScheduleDialog(_project) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        try
        {
            _settings.Save();
            StatusLine.Text = GrabberSchedule.Describe(_project);
        }
        catch (Exception ex)
        {
            StatusLine.Text = "Could not save the schedule: " + ex.Message;
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        _crawlCts?.Cancel();
        TrySaveResult();

        // Step 2's "add checked files to the main list when closing" option.
        if (_project.AddCheckedToMainList && !_addedChecked && _rows.Count > 0
            && !_scheduledBusy)
        {
            AddChecked(startNow: false);
        }
    }

    private void TrySaveResult()
    {
        if (_result is null) return;
        try
        {
            GrabberProjectStore.SaveResult(_project.Id, _result);
        }
        catch (Exception ex)
        {
            StatusLine.Text = "Could not save the explore results: " + ex.Message;
        }
    }

    private static string Shorten(string url)
        => url.Length <= 90 ? url : url[..87] + "…";

    internal static string FormatSize(long bytes)
    {
        if (bytes <= 0) return "0 B";
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var value = (double)bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return unit == 0
            ? $"{bytes} B"
            : $"{value:0.#} {units[unit]}";
    }
}

/// <summary>One checkbox row in the Grabber file list.</summary>
public sealed class GrabberFileRow : INotifyPropertyChanged
{
    private readonly Action? _changed;
    private bool _isChecked;

    public GrabberFileRow(GrabberFile file, Action? changed)
    {
        File = file;
        _isChecked = file.IsChecked;
        _changed = changed;
    }

    public GrabberFile File { get; }

    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (_isChecked == value) return;
            _isChecked = value;
            File.IsChecked = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked)));
            _changed?.Invoke();
        }
    }

    public string Name => File.FileName;
    public string Url => File.Url;
    public string LocalPath => File.LocalPath;
    public string TypeText => TypeLabel(File);
    public string SizeText => File.Size is { } size ? GrabberDialog.FormatSize(size) : "-";

    private System.Windows.Media.ImageSource? _thumbnailImage;
    private string _thumbnailHint = "";

    /// <summary>The decoded thumbnail, or null while none is available.</summary>
    public System.Windows.Media.ImageSource? ThumbnailImage
    {
        get => _thumbnailImage;
        private set
        {
            _thumbnailImage = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ThumbnailImage)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasThumbnail)));
        }
    }

    /// <summary>
    /// Why the tile has no image. Non-raster formats (SVG, ICO) never get one;
    /// raster images that cannot be read get a fetching/failed note.
    /// </summary>
    public string ThumbnailHint
    {
        get => _thumbnailHint;
        private set
        {
            _thumbnailHint = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ThumbnailHint)));
        }
    }

    public bool HasThumbnail => ThumbnailImage is not null;

    /// <summary>Sets a decoded image and clears the placeholder.</summary>
    internal void SetThumbnail(System.Windows.Media.ImageSource image)
    {
        ThumbnailImage = image;
        ThumbnailHint = "";
    }

    /// <summary>Clears any image and records why, so the tile is not a silent blank.</summary>
    internal void ClearThumbnail(string hint)
    {
        ThumbnailImage = null;
        ThumbnailHint = hint;
    }

    /// <summary>Restores the initial state: no image, no unexplained blank.</summary>
    internal void ResetThumbnail()
    {
        ThumbnailImage = null;
        ThumbnailHint = GrabberThumbnails.IsImageFile(Name) ? Strings.Get("g-thumbnail-not-available") : Strings.Get("g-thumbnail-not-image");
    }

    public static string TypeLabel(GrabberFile file)
    {
        var extension = Path.GetExtension(file.FileName).TrimStart('.');
        if (extension.Length > 0) return extension.ToUpperInvariant();

        var contentType = file.ContentType;
        var slash = contentType.IndexOf('/');
        if (slash >= 0 && slash + 1 < contentType.Length) return contentType[(slash + 1)..].ToUpperInvariant();
        return contentType.Length > 0 ? contentType.ToUpperInvariant() : Strings.Get("g-col-file");
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>One explored page in the Grabber's site tree.</summary>
public sealed class GrabberTreeNode
{
    public GrabberTreeNode(GrabberPage page) => Page = page;

    public GrabberPage Page { get; }
    public ObservableCollection<GrabberTreeNode> Children { get; } = new();
    public string Url => Page.Url;

    public string Label
    {
        get
        {
            var title = Page.Title.Trim();
            if (title.Length > 0) return title;

            if (Uri.TryCreate(Page.Url, UriKind.Absolute, out var uri))
            {
                var path = uri.AbsolutePath;
                var name = path[(path.LastIndexOf('/') + 1)..];
                if (name.Length > 0) return Uri.UnescapeDataString(name);
                return uri.Host + "/";
            }
            return Page.Url;
        }
    }
}
