using System.Windows.Automation;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Gannet.Core.Engine;
using Gannet.Core.Models;

namespace Gannet.Shell;

// Download File Info dialog: the interactive Add flow. The URL is editable;
// typing one and tabbing away re-derives the filename/category suggestion and
// restarts the background probe (size + resumable shown live). Start validates
// the URL and hands the composed values back via TryGetResult. SmokeAutoStart
// closes the dialog automatically once the first probe lands after the window
// is shown, so automated tests traverse the same path as a user click.
internal enum EagerDiscardReason { Retarget, Cancel }

public partial class FileInfoDialog : Window
{
    public sealed record QueueLaneOption(string Key, string Label)
    {
        public override string ToString() => Label;
    }

    internal static IReadOnlyList<QueueLaneOption> BuildQueueOptions(AppSettings settings, string? presetQueue)
    {
        var keys = new List<string> { QueueNames.MainQueueKey };
        foreach (var lane in settings.NamedQueues)
        {
            if (string.IsNullOrWhiteSpace(lane)) continue;
            var key = QueueNames.NormalizeKey(lane);
            if (!keys.Contains(key, StringComparer.Ordinal)) keys.Add(key);
        }
        if (!string.IsNullOrWhiteSpace(presetQueue))
        {
            var presetKey = QueueNames.NormalizeKey(presetQueue);
            if (!keys.Contains(presetKey, StringComparer.Ordinal)) keys.Add(presetKey);
        }
        return keys.Select(key => new QueueLaneOption(key, QueueNames.DisplayName(key))).ToList();
    }

    public sealed record MegaBatchFile(string Url, string RelativePath, long Size, string? ContentType);

    public record Result(string Url, string Category, string SaveDir, int Connections, string? Description,
        string FileName, string AuthUser, string AuthPass, bool SaveLogin, string Queue = "General",
        string Referrer = "", IReadOnlyList<BrowserCookie>? BrowserCookies = null, string UserAgent = "",
        string SourceUrl = "", string? StreamType = null, int? PayloadIndex = null, string? ContentType = null,
        int[]? TorrentFileSelection = null, long TorrentExpectedBytes = -1,
        List<TorrentFileInfo>? TorrentSelectedFiles = null, bool IsPrivateTorrent = false,
        bool TorrentRemoveUnselectedFiles = false, List<TorrentFileInfo>? TorrentAllFiles = null,
        string? TorrentRootFolder = null,
        bool SeedExistingFiles = false, string? SeedExistingTargetPath = null,
        bool AudioOnly = false,
        IReadOnlyList<string>? MetalinkMirrors = null, string? ExpectedSha256 = null,
        IReadOnlyList<MegaBatchFile>? MegaBatchFiles = null);

    private readonly AppSettings _settings;
    private readonly HttpClient _http;
    private readonly bool _smokeAutoStart;
    private readonly string? _smokeAuthUser;
    private readonly string? _smokeAuthPass;
    private readonly CancellationTokenSource _probeCts = new();
    private CancellationTokenSource? _activeProbeCts;
    private HttpClient? _cachedProbeClient;
    private ProbeClientKey? _cachedProbeClientKey;
    private static readonly TimeSpan RefreshGuardWindow = TimeSpan.FromMilliseconds(150);
    private DateTime _lastRefreshAt = DateTime.MinValue;

    private sealed record ProbeClientKey(
        bool UseAuth,
        string AuthUser,
        string AuthPass,
        string Referrer,
        string UserAgent,
        string TargetUrl,
        IReadOnlyList<BrowserCookie>? BrowserCookies);
    private IReadOnlyList<BrowserCookie>? _browserCookies;
    private IReadOnlyList<string>? _metalinkMirrors;
    private string? _metalinkSha256;
    private readonly string _browserUserAgent;
    private readonly string _manualUserAgent;
    private string _browserReferrer;
    private string _captureHost;
    private int _probeTick;
    private bool _pendingProbe;
    private string _derivedName = "";
    private string? _probeTarget;
    // URL the confirmed download actually transfers when resolution
    // succeeded (landing pages resolve to their real file). Null until
    // the resolver answers; the input combo keeps the pasted URL.
    // True when this resolution is a magnet: there is no descriptor to
    // download — aria2 fetches metadata from the swarm on connect. The
    // payload/descriptor chooser is hidden; the row behaves as payload.
    private bool _isMegaFolder;
    private bool _megaFolderZip;
    private MegaLinkInfo? _megaFolderLink;
    private string _megaRootName = "";
    private IReadOnlyList<DownloadCandidate> _megaCandidates = Array.Empty<DownloadCandidate>();

    private bool _isMagnet;
    private bool _removeUnselectedArmed;
    private bool _suppressRemoveUnselectedHandler;

    private string? _resolvedUrl;
    private string? _probeContentType;
    // "torrent" when a .torrent resolved: routes the row to the aria2c engine
    // instead of the HTTP path; null otherwise.
    private string? _resolvedStreamType;
    // .torrent URLs carry two legitimate options: download the payload via the
    // aria2 engine (payload), or fetch the descriptor itself (plain HTTP).
    // The user picks per link; the last choice is persisted in settings.json.
    private string? _torrentDescriptorFileName;
    private string? _torrentPayloadFileName;
    private long _torrentDescriptorSize;
    private long _torrentPayloadSize;
    private int _torrentPayloadIndex = 1;
    // Magnet metadata (file list) fetched once from the swarm. The operator may
    // pick any subset; RunMagnetRowAsync passes the 1-based indices to aria2 as
    // --select-file=N,... . For one picked file aria2 renames via --index-out;
    // for several it creates the torrent's root folder instead.
    // D-027: the history dropdown shows redacted URLs; the real (credential
    // bearing) value stays in this lookup so a picked entry still authenticates.
    private readonly Dictionary<string, string> _historyLookup = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<TorrentFileInfo> _magnetFiles = Array.Empty<TorrentFileInfo>();
    private string _magnetRawName = "";
    private readonly HashSet<int> _magnetSelectedIndices = new();
    private long _magnetSelectedSize = -1;
    private string _magnetRootFolder = "";
    private bool _magnetIsPrivate;
    private CancellationTokenSource? _magnetProbeCts;
    private DispatcherTimer? _magnetProbeTimer;
    private DateTime _magnetProbeStartedAt = DateTime.UtcNow;

    private void StopMagnetProbeTimers()
    {
        _magnetProbeTimer?.Stop();
        _magnetProbeTimer = null;
    }

    private void StartMagnetProbeTimers(int requestTick)
    {
        StopMagnetProbeTimers();
        _magnetProbeStartedAt = DateTime.UtcNow;
        if (MagnetLoadingContainer is not null) MagnetLoadingContainer.Visibility = Visibility.Visible;
        if (MagnetFilesScrollViewer is not null) MagnetFilesScrollViewer.Visibility = Visibility.Collapsed;
        if (MagnetElapsedText is not null) MagnetElapsedText.Text = "00:00";
        if (MagnetPeersCount is not null) MagnetPeersCount.Text = "0";
        if (MagnetSeedersCount is not null) MagnetSeedersCount.Text = "0";
        if (MagnetStageTitle is not null) MagnetStageTitle.Text = "Connecting to BitTorrent Swarm...";
        if (MagnetStageDetail is not null) MagnetStageDetail.Text = "Querying DHT distributed routing table and public trackers for peers...";
        _magnetProbeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _magnetProbeTimer.Tick += (_, _) => CheckMagnetProbeTimeout(requestTick);
        _magnetProbeTimer.Start();
    }

    private void CheckMagnetProbeTimeout(int requestTick)
    {
        if (requestTick != _probeTick || !_isMagnet)
        {
            StopMagnetProbeTimers();
            return;
        }
        var elapsed = DateTime.UtcNow - _magnetProbeStartedAt;
        if (MagnetElapsedText is not null)
        {
            MagnetElapsedText.Text = $"{elapsed.Minutes:D2}:{elapsed.Seconds:D2}";
        }
        if (elapsed >= TimeSpan.FromSeconds(300))
        {
            // Hard cancel: stop the actual probe process. Retry stays available.
            ++_probeTick;
            CancelMagnetProbe();
            StopMagnetProbeTimers();
            if (MagnetLoadingContainer is not null) MagnetLoadingContainer.Visibility = Visibility.Collapsed;
            if (MagnetFilesScrollViewer is not null) MagnetFilesScrollViewer.Visibility = Visibility.Collapsed;
            _resolutionOk = false;
            _magnetSelectedIndices.Clear();
            MagnetFilesPanel.Children.Clear();
            MagnetLargestButton.IsEnabled = false;
            MagnetSelectAllButton.IsEnabled = false;
            MagnetSelectNoneButton.IsEnabled = false;
            MagnetFilesHint.Text = "Metadata timed out after 5 minutes.";
            _magnetFiles = Array.Empty<TorrentFileInfo>();
            _magnetRawName = "";
            _removeUnselectedArmed = false;
            MagnetRemoveUnselectedCheck.IsChecked = false;
            MagnetRemoveUnselectedCheck.Visibility = Visibility.Collapsed;
            MagnetRemoveUnselectedStatus.Visibility = Visibility.Collapsed;
            MagnetPieceNote.Visibility = Visibility.Collapsed;
            MagnetSelectionSummary.Text = "No file was downloaded. Retry when the swarm has more peers, or cancel.";
            SetResolutionInfo("Magnet metadata timed out", "No response after 300 seconds from the swarm.", ResolutionOutcome.Blocked);
            ResolutionActions.Visibility = Visibility.Visible;
            RetryButton.Visibility = Visibility.Visible;
            KeepWaitingButton.Visibility = Visibility.Collapsed;
            FallbackButton.Visibility = Visibility.Collapsed;
            ProbeText.Text = "magnet · timed out";
            ProbeText.Foreground = (Brush)FindResource("ErrorTextBrush");
            UpdateResolutionButtons();
            return;
        }
        if (elapsed >= TimeSpan.FromSeconds(30))
        {
            MagnetFilesHint.Text = $"Fetching file list ({elapsed.TotalSeconds:0}s elapsed) — more swarm peers may be needed.";
            MagnetSelectionSummary.Text = "Waiting for swarm metadata. You can cancel the probe or queue unverified.";
            ResolutionActions.Visibility = Visibility.Visible;
            RetryButton.Visibility = Visibility.Visible;
            KeepWaitingButton.Visibility = Visibility.Visible;
            CancelProbeButton.Visibility = Visibility.Visible;
            FallbackButton.Visibility = Visibility.Visible;
        }
    }

    private void OnKeepWaiting(object sender, RoutedEventArgs e)
    {
        ResolutionActions.Visibility = Visibility.Collapsed;
        KeepWaitingButton.Visibility = Visibility.Collapsed;
        ProbeText.Text = "magnet · waiting for peers";
    }

    private void CancelMagnetProbe()
    {
        StopMagnetProbeTimers();
        try { _magnetProbeCts?.Cancel(); } catch { }
        try { _magnetProbeCts?.Dispose(); } catch { }
        _magnetProbeCts = null;
    }
    // TASK 0.44 (Feature F3 / A3): preview-close cleanup. Deletes the magnet
    // probe's cached <infohash>.torrent (and .aria2 sidecar) when the
    // operator did NOT start the download and KeepFetchedMetadata=false.
    // Best-effort; never throws from a Closed handler.
    private void TryDeleteProbedCachedMetadata()
    {
        try
        {
            if (_settings.Torrents.KeepFetchedMetadata) return;
            if (_probeTarget is null) return;
            if (!Gannet.Core.Engine.MagnetLink.TryParse(_probeTarget, out var magnetInfo, out _)) return;
            var hash = magnetInfo.InfoHash;
            if (string.IsNullOrWhiteSpace(hash)) return;
            var cacheDir = Gannet.Core.Engine.TorrentStoragePathResolver.ResolveMetadataCacheDirectory(
                _settings.Torrents, Gannet.Core.Engine.ProfileRoot.Root);
            foreach (var suffix in new[] { ".torrent", ".torrent.aria2" })
            {
                try { System.IO.File.Delete(System.IO.Path.Combine(cacheDir, hash + suffix)); } catch { }
            }
        }
        catch { }
    }

    // True only when the transfer would target a verified downloadable
    // URL (or an explicit operator override). The confirmed download
    // never transfers an unverified landing page silently.
    private bool _resolutionOk;
    private bool _categoryChanged;
    private bool _programmaticCategory;
    // Save folder is auto-derived from category/Options and is never user-edited in the dialog.
    private string _saveDir = "";
    // The save folder is always auto-derived now (no picker in the dialog),
    // so the old "user edited the folder" state is permanently false.
    private const bool DirEdited = false;
    private bool _programmaticName;
    private bool _userTouchedName;
    private bool _startNow;
    private bool _dialogAccepted;
    private bool IsDialogAccepted => DialogResult == true || _dialogAccepted;

    internal string CaptureQueueStatusText => CaptureQueueText.Text;
    internal bool CancelAllButtonVisible => CancelAllCapturesButton.Visibility == Visibility.Visible;
    internal bool IsCancelAllRequested { get; private set; }
    internal bool IsStandaloneModeless { get; set; }

    private bool _attentionTopmostPinned;

    internal void ForceForeground()
    {
        if (!IsStandaloneModeless)
        {
            Activate();
            return;
        }

        // Activate first: when Windows denies foreground rights, WPF's activation
        // fallback can demote a window that is already topmost. Pin after the attempt
        // so the capture prompt stays above the browser for its whole lifetime.
        Activate();
        if (!_attentionTopmostPinned)
        {
            _attentionTopmostPinned = true;
            Topmost = true;
        }
    }

    internal void SetCaptureQueueStatus(int position, int total)
    {
        if (total <= 1)
        {
            CaptureQueuePanel.Visibility = Visibility.Collapsed;
            return;
        }

        CaptureQueuePanel.Visibility = Visibility.Visible;
        CaptureQueueText.Text = position + " of " + total;
        CancelAllCapturesButton.Visibility = total > 1 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        if (!IsStandaloneModeless)
            return;

        RequestCancel();
    }

    private void OnDialogKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (IsStandaloneModeless && e.Key == System.Windows.Input.Key.Escape)
        {
            e.Handled = true;
            RequestCancel();
        }
    }

    private void OnCancelAllCaptures(object sender, RoutedEventArgs e)
    {
        RequestCancelAll();
    }

    internal void RequestCancel() => SetDialogResultSafe(false);

    internal void RequestCancelAll()
    {
        IsCancelAllRequested = true;
        SetDialogResultSafe(false);
    }

    private void SetDialogResultSafe(bool accepted)
    {
        _dialogAccepted = accepted;
        try
        {
            DialogResult = accepted;
        }
        catch (InvalidOperationException)
        {
            Close();
        }
    }
    private readonly bool _eagerEnabled;
    private readonly int _smokeEagerHoldMs;
    private readonly bool _smokeCancelEager;
    private readonly string? _smokeEagerMoveDir;
    private readonly bool _smokePreview;
    private DownloadJournalData? _probe;

    // ZIP preview: enabled only for ZIP-like names whose probe showed Range
    // support. The smoke path records the parsed result instead of showing the
    // entry dialog, so the same fetch code is exercised headlessly.
    internal ZipPreviewResult? SmokeZipResult { get; private set; }

    // Torrent preview: metadata only. No engine, tracker, peer, or payload
    // request exists; the smoke path records the parsed listing the same way.
    internal TorrentPreviewResult? SmokeTorrentResult { get; private set; }

    // Eager pre-transfer plumbing: the owner supplies a starter (creates and
    // runs a real row) and a discarder (pauses/removes a provisional row and
    // its partial file). The dialog snapshots the provisional fields so the
    // owner can tell an adoption (same URL/dir/name/auth) from a restart.
    internal Func<Result, DownloadRow?>? EagerStartHook { get; set; }
    internal Action<DownloadRow, EagerDiscardReason>? EagerDiscardHook { get; set; }
    internal DownloadRow? EagerRow { get; private set; }
    internal bool EagerStarted { get; private set; }
    internal long EagerBytesAtClose { get; private set; }
    internal string? EagerDir { get; private set; }
    internal string? EagerName { get; private set; }
    internal string? EagerUser { get; private set; }
    internal string? EagerPass { get; private set; }
    internal string? EagerTarget { get; private set; }

    // Outcome of the dialog: Start launches immediately, Later joins the
    // selected lane unpumped (deferred add). SmokeLater closes the dialog as
    // if Add Later was clicked so automated tests use the same close path.
    public bool StartNow => _startNow;

    private readonly bool _isStaged;
    private readonly string? _stagedPath;
    private readonly long _stagedSize;
    private readonly bool _isBrowserStream;
    private readonly string? _bridgeUrl;
    private readonly string? _bridgeStreamId;
    private readonly string? _presetUrl;
    private readonly CaptureItem? _capture;
    public string? StagedPath => _isStaged ? _stagedPath : null;

    private string EffectiveUserAgent =>
        _browserUserAgent.Length > 0 ? _browserUserAgent : _manualUserAgent;

    public FileInfoDialog(AppSettings settings, HttpClient http, string? presetUrl = null,
        bool smokeAutoStart = false, string? smokeAuthUser = null, string? smokeAuthPass = null,
        bool? smokeSaveLogin = null, bool smokeLater = false, string? presetQueue = null,
        bool eagerStart = false, int smokeEagerHoldMs = 0, bool smokeCancelEager = false,
        string? smokeEagerMoveDir = null, bool smokePreview = false,
        IReadOnlyList<BrowserCookie>? browserCookies = null, string? browserUserAgent = null,
        string? browserReferrer = null, CaptureItem? capture = null)
    {
        InitializeComponent();
        _settings = settings;
        _http = http;
        _presetUrl = presetUrl;
        _capture = capture;
        if (capture is { StagedFilePath.Length: > 0 } staged && File.Exists(staged.StagedFilePath))
        {
            _isStaged = true;
            _stagedPath = staged.StagedFilePath;
            _stagedSize = staged.FileSize > 0 ? staged.FileSize : new FileInfo(staged.StagedFilePath).Length;
        }
        else if (capture is { StreamBridgeUrl.Length: > 0 })
        {
            _isBrowserStream = true;
            _bridgeUrl = capture.StreamBridgeUrl;
            _bridgeStreamId = capture.StreamId;
            _resolvedStreamType = "browser-stream";
        }
        _browserCookies = browserCookies;
        _browserUserAgent = browserUserAgent?.Trim() ?? "";
        _manualUserAgent = settings.ManualUserAgent?.Trim() ?? "";
        _browserReferrer = browserReferrer?.Trim() ?? "";
        _captureHost = Uri.TryCreate(presetUrl, UriKind.Absolute, out var captureUri) ? captureUri.Host : "";
        _smokeAutoStart = smokeAutoStart;
        _smokeAuthUser = smokeAuthUser;
        _smokeAuthPass = smokeAuthPass;
        _startNow = !smokeLater;
        _eagerEnabled = eagerStart;
        _smokeEagerHoldMs = smokeEagerHoldMs;
        _smokeCancelEager = smokeCancelEager;
        _smokeEagerMoveDir = smokeEagerMoveDir;
        _smokePreview = smokePreview;
        Closed += (_, _) =>
        {
            _urlPoll.Stop();
            _urlChangeDebounce.Stop();
            CancelMagnetProbe();
            _probeCts.Cancel();
            EagerBytesAtClose = EagerRow?.Downloaded ?? 0;
            _cachedProbeClient?.Dispose();
            _cachedProbeClient = null;
            _cachedProbeClientKey = null;
            // TASK 0.44 (Feature F3 / A3): the preview is closing without a
            // Start - KeepFetchedMetadata=false means the probe's cached
            // <infohash>.torrent is not retained. The Start path deletes its
            // own copy after the payload job is created (DownloadManager).
            if (!IsDialogAccepted)
            {
                TryDeleteProbedCachedMetadata();
                if (_isStaged && !string.IsNullOrEmpty(_stagedPath))
                {
                    try { if (File.Exists(_stagedPath)) File.Delete(_stagedPath); } catch { }
                }
                if (_isBrowserStream && !string.IsNullOrEmpty(_bridgeStreamId))
                {
                    BrowserStreamServer.Current?.CancelSession(_bridgeStreamId);
                }
            }
        };
        if (smokeSaveLogin is { } savelogin) SaveLoginCheck.IsChecked = savelogin;
        // Prior URLs feed the editable URL combo; history is committed by the
        // MainWindow add path after the dialog closes with Start/Later.
        var historyItems = new List<string>();
        foreach (var entry in settings.UrlHistory.Where(u => !string.IsNullOrWhiteSpace(u)).Take(20))
        {
            // D-027: the dropdown must not display a tracker credential.
            var display = Gannet.Core.Models.TrackerSecret.RedactUrl(entry);
            if (historyItems.Contains(display, StringComparer.OrdinalIgnoreCase)) continue;
            historyItems.Add(display);
            _historyLookup[display] = entry;
        }
        UrlBox.ItemsSource = historyItems;
        UrlBox.Text = presetUrl ?? "";
        var options = BuildQueueOptions(settings, presetQueue);
        QueueBox.DisplayMemberPath = nameof(QueueLaneOption.Label);
        QueueBox.SelectedValuePath = nameof(QueueLaneOption.Key);
        QueueBox.ItemsSource = options;
        QueueBox.SelectedValue = QueueNames.NormalizeKey(presetQueue);
        CategoryBox.ItemsSource = _settings.DownloadOrganizationEnabled
            ? (new[] { CategoryTaxonomy.General.Name }).Concat(Gannet.Core.Organization.DownloadOrganizer.Categories.Where(c => c != "General")).ToArray()
            : CategoryTaxonomy.All.Select(c => c.Name).Append(CategoryTaxonomy.General.Name).Distinct().ToArray();
        ConnectionsBox.ItemsSource = new[] { 1, 2, 4, 8, 16, 24, 32 };
        ConnectionsBox.SelectedItem = settings.ResolveConnectionsForUrl(presetUrl);
        var initialCategory = CategoryTaxonomy.General.Name;
        SetSaveDirSilently(CategorySaveDir(initialCategory));
        FileNameBox.TextChanged += (_, _) =>
        {
            _derivedName = FileNameBox.Text;
            FileNameBox.ToolTip = string.IsNullOrWhiteSpace(FileNameBox.Text) ? null : FileNameBox.Text;
            _userTouchedName = !_programmaticName;
            UpdatePreviewState();
            UpdateResolutionButtons();
            UpdateAudioOnlyVisibility();
        };
        TorrentPayloadOption.Checked += (_, _) => SyncTorrentMode();
        TorrentDescriptorOption.Checked += (_, _) => SyncTorrentMode();
        CategoryBox.SelectionChanged += (_, _) =>
        {
            // Only auto-update the save dir while the user has not typed one;
            // programmatic presets during construction do not count as a user choice.
            if (_programmaticCategory) return;
            _categoryChanged = true;
            if (!DirEdited)
            {
                SetSaveDirSilently(DefaultDirFor(FileNameBox.Text, (CategoryBox.SelectedItem as string) ?? "General"));
            }
            UpdateAudioOnlyVisibility();
        };
        _programmaticCategory = true;
        CategoryBox.SelectedItem = CategoryTaxonomy.General.Name;
        _programmaticCategory = false;
        if (_isStaged && capture is not null)
        {
            ApplyStagedCapture(capture, presetUrl);
        }
        else if (_isBrowserStream && capture is not null)
        {
            ApplyBrowserStreamCapture(capture, presetUrl);
        }
        else if (!string.IsNullOrWhiteSpace(presetUrl) && TryDeriveFromUrl(presetUrl))
        {
            _pendingProbe = true;
        }
        UrlBox.Loaded += (_, _) =>
        {
            _editableUrlTextBox = UrlBox.Template.FindName("PART_EditableTextBox", UrlBox) as TextBox;
            if (_editableUrlTextBox is not null)
            {
                _editableUrlTextBox.TextChanged += OnUrlBoxTextChanged;
            }
        };
        UrlBox.AddHandler(TextBox.TextChangedEvent,
            new TextChangedEventHandler(OnUrlBoxTextChanged), handledEventsToo: true);
        _urlChangeDebounce.Tick += OnUrlChangeDebounce;
        _urlPoll.Tick += OnUrlPoll;
        _lastUrlText = GetUrlBoxText() ?? "";
    }

    // Resolve a long-enough URL automatically after the user pauses typing or
    // pasting. Focus-out and Refresh still work exactly as before.
    private readonly DispatcherTimer _urlChangeDebounce = new() { Interval = TimeSpan.FromMilliseconds(800) };
    private readonly DispatcherTimer _urlPoll = new() { Interval = TimeSpan.FromMilliseconds(750) };
    private string _lastUrlText = "";
    private TextBox? _editableUrlTextBox;

    private string CategorySaveDir(string categoryName)
    {
        if (_settings.DownloadOrganizationEnabled)
        {
            var root = string.IsNullOrWhiteSpace(_settings.OrganizationRoot)
                ? Gannet.Core.Organization.DownloadOrganizer.DefaultRoot()
                : _settings.OrganizationRoot;
            return Gannet.Core.Organization.DownloadOrganizer.ResolveCategoryDirectory(
                root, categoryName, _settings.OrganizationFolderNames,
                out _, createDirectory: false);
        }
        return CategoryTaxonomy.All.FirstOrDefault(c => c.Name == categoryName)
            ?.ResolveDir(_settings.DefaultDirectory) ?? _settings.DefaultDirectory;
    }

    // TASK 0.44 (Feature F3 / A3): the default save dir for the dialog.
    // Saving a .torrent descriptor file (the ".torrent only" mode, or a URL
    // whose file name is a .torrent descriptor) defaults to the configured
    // TorrentFileFolder (or <downloads>\Torrents); everything else to the
    // detected/picked category folder. Used at every point the dialog resets
    // the Save-to box while the user has not typed a custom folder.
    private string DefaultDirFor(string? fileName, string? category = null)
    {
        var isDescriptor = !string.IsNullOrWhiteSpace(fileName)
            && fileName.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase)
            && (TorrentDescriptorOption is null
                || TorrentDescriptorOption.IsChecked == true
                || _torrentDescriptorFileName is null);
        if (isDescriptor)
        {
            return Gannet.Core.Engine.TorrentStoragePathResolver.ResolveTorrentFileDirectory(
                _settings.Torrents, _settings.DefaultDirectory);
        }
        return CategorySaveDir(category ?? (CategoryBox.SelectedItem as string) ?? "General");
    }

    private void SetSaveDirSilently(string dir)
    {
        _saveDir = dir ?? "";
        if (SaveDirText is not null)
        {
            SaveDirText.Text = _saveDir;
            SaveDirText.ToolTip = string.IsNullOrWhiteSpace(_saveDir) ? null : _saveDir;
        }
        if (IsLoaded) UpdateTorrentSeedExistingStatus();
    }

    private string DetectOrganizerCategory(string fileName)
    {
        if (_settings.DownloadOrganizationEnabled)
            return Gannet.Core.Organization.DownloadOrganizer.Categorize(fileName, _probeContentType);
        return CategoryTaxonomy.DetectCategory(fileName).Name;
    }

    private void UpdateSaveDirForDetectedFile(string fileName)
    {
        if (_categoryChanged || DirEdited)
            return;
        var detected = DetectOrganizerCategory(fileName);
        _programmaticCategory = true;
        CategoryBox.SelectedItem = detected;
        _programmaticCategory = false;
        // TASK 0.44 (Feature F3 / A3): a .torrent descriptor save defaults to
        // the configured TorrentFileFolder (or <downloads>\Torrents), not the
        // category folder. Explicit user edits still win (the guard above).
        SetSaveDirSilently(
            fileName.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase)
                ? Gannet.Core.Engine.TorrentStoragePathResolver.ResolveTorrentFileDirectory(
                    _settings.Torrents, _settings.DefaultDirectory)
                : CategorySaveDir(detected));
    }

    // Probe client: carries site credentials and browser-capture cookies/UA/
    // Referer through the same builder the download engine uses, so the probe
    // sees the same protected resource the confirmed transfer will see.
    private bool UseAuth => UseAuthCheck.IsChecked == true;

    private HttpClient ProbeClient()
    {
        var hasAuth = UseAuth && !string.IsNullOrWhiteSpace(AuthUserBox.Text);
        var userAgent = EffectiveUserAgent;
        var needsCustomClient = hasAuth
            || _browserCookies is { Count: > 0 }
            || !string.IsNullOrWhiteSpace(userAgent)
            || !string.IsNullOrWhiteSpace(_browserReferrer);
        if (!needsCustomClient) return _http;
        var authUser = UseAuth ? AuthUserBox.Text.Trim() : "";
        var authPass = UseAuth ? AuthPassBox.Password : "";
        var key = new ProbeClientKey(
            UseAuth,
            authUser,
            authPass,
            _browserReferrer,
            userAgent,
            _probeTarget ?? "",
            _browserCookies);
        if (_cachedProbeClient is not null && Equals(_cachedProbeClientKey, key))
        {
            return _cachedProbeClient;
        }
        _cachedProbeClient?.Dispose();
        _cachedProbeClient = DownloadManager.BuildClient(null,
            authUser,
            authPass,
            _browserReferrer, _browserCookies, userAgent, _probeTarget);
        _cachedProbeClientKey = key;
        return _cachedProbeClient;
    }

    internal void PrimeSaveDir(string dir) => SetSaveDirSilently(dir);

    internal void PrimeFileName(string name)
    {
        _userTouchedName = true;
        _programmaticName = false;
        FileNameBox.Text = name;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        UpdateAudioOnlyVisibility();
        _urlPoll.Start();
        if (_pendingProbe)
        {
            _pendingProbe = false;
            BeginProbe();
        }
        // A dropped basket link is user input, but OLE can leave the main UI in
        // an odd foreground state. Retry activation/focus until the modal is
        // actually foreground; just typing without Activate can leave keyboard
        // messages on the browser/Explorer window behind it.
        var attempts = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        timer.Tick += (_, _) =>
        {
            attempts++;
            if (IsStandaloneModeless)
                ForceForeground();
            else
                Activate();
            if (IsActive)
            {
                Keyboard.Focus(UrlBox);
                timer.Stop();
                return;
            }
            if (attempts >= 15) timer.Stop();
        };
        timer.Start();
    }

    private void OnUrlLostFocus(object sender, RoutedEventArgs e)
    {
        if (TryDeriveFromUrl(GetUrlBoxText()))
        {
            BeginProbe();
        }
    }

    // The visible URL can come from WPF's ComboBox Text DP *or* the editable
    // TextBlock's inner TextBox DP depending on which paste/automation path
    // was used. Always read from the inner TextBox once it exists; fall back to
    // UrlBox.Text before the template is materialized.
    private string GetUrlBoxText()
    {
        var text = (_editableUrlTextBox?.Text ?? UrlBox.Text ?? "").Trim();
        // A picked history entry is displayed redacted; the engine still needs
        // the real credential, so map it back here (in memory only).
        if (_historyLookup.TryGetValue(text, out var real)) return real;
        return text;
    }

    // Typing, pasting or programmatic edits all end at the same place: the
    // dialog's URL differs from the URL the verification belongs to. Mark the
    // stale result immediately and restart the auto-resolve debounce.
    private void OnUrlBoxTextChanged(object? sender, TextChangedEventArgs e)
    {
        var raw = GetUrlBoxText()?.Trim() ?? "";
        if (string.Equals(raw, _lastUrlText, StringComparison.Ordinal)) return;
        _lastUrlText = raw;
        InvalidateUrlState();
    }

    // Belt and braces for paste paths that bypass routed TextChanged events
    // (UIA ValuePattern, IME composition, some combo-box virtualization): poll
    // the visible text at a cheap interval and invalidate exactly the same
    // way. This is what makes "pasted link looks stale" impossible to start.
    private void OnUrlPoll(object? sender, EventArgs e)
    {
        if (!IsVisible) return;
        var raw = GetUrlBoxText()?.Trim() ?? "";
        if (string.Equals(raw, _lastUrlText, StringComparison.Ordinal)) return;
        _lastUrlText = raw;
        InvalidateUrlState();
    }

    private bool IsPresetBrowserHandledUrl(string? raw) =>
        (_isStaged || _isBrowserStream) && !string.IsNullOrEmpty(_presetUrl)
        && string.Equals(raw?.Trim(), _presetUrl.Trim(), StringComparison.OrdinalIgnoreCase);

    private void InvalidateUrlState()
    {
        var raw = GetUrlBoxText()?.Trim() ?? "";
        if (IsPresetBrowserHandledUrl(raw))
        {
            _urlChangeDebounce.Stop();
            return;
        }
        if (Uri.TryCreate(raw, UriKind.Absolute, out var uri)
            && IsSupportedUrl(uri)
            && string.Equals(_probeTarget, uri.AbsoluteUri, StringComparison.OrdinalIgnoreCase))
        {
            _urlChangeDebounce.Stop(); // same URL that is already verified
            return;
        }

        ++_probeTick; // invalidate any in-flight probe started for the old URL
        _resolutionOk = false;
        UpdateResolutionButtons();
        SetResolutionPending();
        _urlChangeDebounce.Stop();
        _urlChangeDebounce.Start();
    }

    private void OnUrlChangeDebounce(object? sender, EventArgs e)
    {
        _urlChangeDebounce.Stop();
        if (!IsVisible) return; // dialog was closed while the timer ran
        var raw = GetUrlBoxText()?.Trim() ?? "";
        if (TryDeriveFromUrl(raw))
        {
            BeginProbe();
        }
    }

    // Shared freshness check for the Start/Add Later path and for the final
    // result hand-off: a row must never be produced for a URL that is not the
    // one the resolver and magnet file list belong to.
    private bool TryGetFreshUrl(out Uri uri)
    {
        uri = null!;
        var raw = GetUrlBoxText()?.Trim() ?? "";
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var parsed) || !IsSupportedUrl(parsed)) return false;
        uri = parsed;
        if (IsPresetBrowserHandledUrl(raw)) return true;
        return string.Equals(_probeTarget, parsed.AbsoluteUri, StringComparison.OrdinalIgnoreCase);
    }

    private string? MagnetPreflightError()
    {
        if (!_isMagnet || _magnetFiles.Count == 0) return null;
        var selected = _magnetFiles.Where(f => _magnetSelectedIndices.Contains(f.Index))
            .OrderBy(f => f.Index)
            .ToList();
        if (selected.Count == 0) return "Select at least one file before starting.";
        var dir = _saveDir.Trim();
        if (string.IsNullOrWhiteSpace(dir)) return "Choose a save folder before starting.";
        var fileName = FileNameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(fileName)) fileName = _derivedName;
        if (string.IsNullOrWhiteSpace(fileName)) return "Choose a file name before starting.";
        // D-034: the duplicate-infohash diagnostic is evaluated BEFORE the
        // member-name filesystem check, not after it. The deep per-member
        // name check (e.g. reserved `CON.txt`) no longer masks an identical
        // infohash already in the store — the operator always sees the
        // duplicate twin's name and status first, per the AT-06 bar.
        if (MagnetLink.TryParse(_probeTarget, out var magnetInfo, out var magnetError))
        {
            var duplicate = DownloadStore.Load().FirstOrDefault(saved =>
                !string.IsNullOrEmpty(saved.TorrentInfoHash)
                && string.Equals(saved.TorrentInfoHash, magnetInfo.InfoHash, StringComparison.OrdinalIgnoreCase)
                && saved.State is not (DownloadState.Cancelled));
            if (duplicate is not null)
            {
                return $"Duplicate torrent: {duplicate.FileName} is already in the list ({duplicate.State}). Gannet will not create a second payload.";
            }
        }
        var target = Path.Combine(dir, fileName);
        var preflight = Gannet.Core.Engine.TorrentPreflight.CheckFileSystem(
            target, selected, selected.Sum(f => Math.Max(f.Length, 0)),
            _settings.Torrents.FreeSpaceReserveBytes);
        if (preflight is not null) return preflight;
        return null;
    }

    // Refresh re-resolves the URL exactly as tabbing away from the field
    // would — use this when metadata looks wrong (e.g. an 86.7 KB landing
    // page was probed before the resolution engine ran). The resolver then
    // replaces stale size/filename/probe text in place.
    private void OnRefreshUrl(object sender, RoutedEventArgs e)
    {
        var now = DateTime.UtcNow;
        if (now - _lastRefreshAt < RefreshGuardWindow) return;
        _lastRefreshAt = now;

        if (TorrentPickerBorder.Visibility == Visibility.Visible)
        {
            // Refresh re-probes the descriptor URL exactly the same; the
            // picker setting persists, so we don't need a special re-route.
        }
        var url = GetUrlBoxText()?.Trim() ?? "";
        if (_isStaged && string.Equals(url, _presetUrl, StringComparison.OrdinalIgnoreCase) && _capture is not null)
        {
            ApplyStagedCapture(_capture, _presetUrl);
            return;
        }
        if (_isBrowserStream && string.Equals(url, _presetUrl, StringComparison.OrdinalIgnoreCase) && _capture is not null)
        {
            ApplyBrowserStreamCapture(_capture, _presetUrl);
            return;
        }
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !IsSupportedUrl(uri))
        {
            SetInlineHint("Enter a valid http(s) or ftp URL before refreshing.");
            return;
        }
        // Cancel any active HTTP/FTP probe before clearing _probeTarget and
        // re-deriving so an overlapping request cannot race or outlive Refresh.
        CancelActiveProbe();
        // Force a full re-resolve of the same URL: clear the processed marker
        // first so the equal-comparison in TryDeriveFromUrl cannot no-op it.
        _probeTarget = null;
        if (TryDeriveFromUrl(url))
        {
            BeginProbe();
        }
    }

    // Descriptor downloads must keep the torrent extension. Without this,
    // a descriptor payload named .iso would silently overwrite an ISO byte
    // pattern (or block the payload path) — the exact bug that leaves a
    // 56 KB bencode file at .iso and fails every later payload attempt.
    private static string? TorrentDescriptorFileNameWithSuffix(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return name;
        return name.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase)
            ? name
            : name + ".torrent";
    }

    private void OnTorrentModeChanged(object sender, RoutedEventArgs e) => SyncTorrentMode();

    // Magnet metadata probe: runs once a magnet resolution lands. It fetches
    // ONLY the metadata dictionary (a few KB) so the operator can pick the
    // files they actually want before committing to the payload download.
    private async Task ProbeMagnetMetadataAsync(int tick, CancellationTokenSource probeCts)
    {
        MagnetMetadataProbeResult result;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(_probeCts.Token, probeCts.Token);
        try
        {
            if (_probeTarget is null)
            {
                result = new MagnetMetadataProbeResult(false, "The magnet URL was lost before the metadata probe started.", null);
            }
            else if (Gannet.Core.Engine.BitTorrentV2Detector.IsV2OnlyMagnet(_probeTarget))
            {
                // TASK 0.45 (Feature F4 / A4): never start a metadata probe for
                // a v2-only magnet - refuse with the exact spec message.
                result = new MagnetMetadataProbeResult(false, Gannet.Core.Engine.BitTorrentV2Detector.NotSupportedMessage, null);
            }
            else
            {
                // D-030: the probe reaches the authenticated tracker with a
                // credential-bearing magnet. It runs on a dedicated ephemeral
                // engine with no session persistence at all; the shared
                // engine's session only ever carries credential-free jobs.
                // The probe GID is a metadata-only operation; it is force-removed
                // after parsing and never requests payload pieces.
                var probeEngine = await SharedAria2Engine.GetProbeEngineAsync(linked.Token);
                try
                {
                    var progress = new Progress<MagnetProbeProgress>(p =>
                    {
                        if (tick != _probeTick || !_isMagnet) return;
                        if (MagnetPeersCount is not null) MagnetPeersCount.Text = p.Connections.ToString();
                        if (MagnetSeedersCount is not null) MagnetSeedersCount.Text = p.Seeders.ToString();
                        if (p.Connections > 0)
                        {
                            if (MagnetStageTitle is not null)
                                MagnetStageTitle.Text = $"Receiving metadata ({p.Connections} peer{(p.Connections == 1 ? "" : "s")})...";
                            if (MagnetStageDetail is not null)
                                MagnetStageDetail.Text = p.DownloadSpeed > 0
                                    ? $"Transferring metadata dictionary at {DescribeSize(p.DownloadSpeed)}/s..."
                                    : $"Connected to {p.Connections} peer{(p.Connections == 1 ? "" : "s")}. Requesting metadata manifest...";
                        }
                    });

                    result = await MagnetMetadataProbe.ScanWithEngineAsync(probeEngine, _probeTarget, linked.Token, settings: _settings.Torrents, progress: progress);
                }
                finally
                {
                    await SharedAria2Engine.ReleaseProbeEngineAsync(probeEngine);
                }
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            result = new MagnetMetadataProbeResult(false, ex.Message, null);
        }
        if (tick != _probeTick || !_isMagnet) return; // a new take reset the UI already
        StopMagnetProbeTimers();
        KeepWaitingButton.Visibility = Visibility.Collapsed;
        ResolutionActions.Visibility = Visibility.Collapsed;

        if (result.Available && result.Preview is { Files.Count: > 0 } preview)
        {
            if (MagnetLoadingContainer is not null) MagnetLoadingContainer.Visibility = Visibility.Collapsed;
            if (MagnetFilesScrollViewer is not null) MagnetFilesScrollViewer.Visibility = Visibility.Visible;
            var files = preview.Files.OrderBy(f => f.Index).ToList();
            _magnetFiles = files;
            _magnetRawName = preview.Name ?? "torrent";
            _magnetIsPrivate = preview.Private;
            SyncPrivateNotes();
            _magnetRootFolder = Gannet.Core.Organization.DownloadOrganizer.SanitizeFileName(preview.Name ?? "torrent", "torrent");
            var totalBytes = files.Sum(f => Math.Max(f.Length, 0));
            MagnetFilesPanel.Children.Clear();
            foreach (var file in files)
            {
                var fileText = new TextBlock
                {
                    Text = $"{DescribeSize(file.Length)}   {file.Path}",
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    ToolTip = file.Path,
                    FontSize = 11.5
                };
                fileText.SetResourceReference(TextBlock.ForegroundProperty, "InvertedTextPrimaryBrush");
                var checkBox = new CheckBox
                {
                    Tag = file.Index,
                    Margin = new Thickness(4, 2, 4, 2),
                    ToolTip = file.Path,
                    Content = fileText
                };
                checkBox.SetResourceReference(Control.ForegroundProperty, "InvertedTextPrimaryBrush");
                AutomationProperties.SetName(checkBox, file.Path);
                checkBox.Checked += OnMagnetFileSelectionChanged;
                checkBox.Unchecked += OnMagnetFileSelectionChanged;
                MagnetFilesPanel.Children.Add(checkBox);
            }
            var largest = files.OrderByDescending(f => f.Length).ThenBy(f => f.Index).First();
            SetMagnetSelection(files.Select(f => f.Index).Where(i => i == largest.Index));
            MagnetLargestButton.IsEnabled = files.Count > 1;
            MagnetSelectAllButton.IsEnabled = true;
            MagnetSelectNoneButton.IsEnabled = true;
            var countLabel = files.Count == 1 ? "1 file" : $"{files.Count:N0} files";
            MagnetFilesHint.Text = files.Count == 1
                ? $"1 file · {DescribeSize(totalBytes)}"
                : $"{countLabel} · {DescribeSize(totalBytes)} · pick any";
            MagnetFilesHint.ToolTip = files.Count == 1
                ? "Checked files are downloaded; unchecked files are never requested."
                : "Checked files are downloaded; unchecked files are never requested. The largest file is checked by default.";
            UpdateMagnetResolutionDetail();
            var selectedSummary = SelectedMagnetSummary();
            ProbeText.Text = $"magnet · {selectedSummary} · aria2c";
            ProbeText.Foreground = (Brush)FindResource("EmeraldBrush");
            // Start stays enabled because SetMagnetSelection checked one file.
        }
        else
        {
            if (MagnetLoadingContainer is not null) MagnetLoadingContainer.Visibility = Visibility.Collapsed;
            if (MagnetFilesScrollViewer is not null) MagnetFilesScrollViewer.Visibility = Visibility.Collapsed;
            // Metadata is REQUIRED for a magnet row: without it Gannet cannot
            // pass --select-file, cannot learn the payload size, and cannot
            // verify the finished file. Do not enable Start; the operator can
            // retry the metadata probe instead of downloading an
            // unverifiable file to disk and calling it complete.
            var reason = string.IsNullOrWhiteSpace(result.Error)
                ? "the swarm did not deliver the metadata dictionary"
                : result.Error.Trim();
            var isV2Refusal = Gannet.Core.Engine.BitTorrentV2Detector.IsNotSupportedMessage(reason);
            _magnetFiles = Array.Empty<TorrentFileInfo>();
            _magnetRawName = "";
            _removeUnselectedArmed = false;
            MagnetRemoveUnselectedCheck.IsChecked = false;
            MagnetRemoveUnselectedCheck.Visibility = Visibility.Collapsed;
            MagnetRemoveUnselectedStatus.Visibility = Visibility.Collapsed;
            MagnetPieceNote.Visibility = Visibility.Collapsed;
            _magnetIsPrivate = false;
            MagnetPrivateNote.Visibility = Visibility.Collapsed;
            TorrentPrivateNote.Visibility = Visibility.Collapsed;
            _magnetSelectedIndices.Clear();
            _magnetSelectedSize = -1;
            _magnetRootFolder = "";
            MagnetFilesPanel.Children.Clear();
            MagnetFilesHint.Text = isV2Refusal ? reason : $"File list unavailable: {reason}";
            MagnetFilesHint.ToolTip = reason;
            MagnetSelectionSummary.Text = isV2Refusal
                ? "BitTorrent v2-only torrents and magnets cannot be downloaded by this engine."
                : "Retry - the finished file cannot be verified without the file list.";
            MagnetLargestButton.IsEnabled = false;
            MagnetSelectAllButton.IsEnabled = false;
            MagnetSelectNoneButton.IsEnabled = false;
            SetResolutionInfo(isV2Refusal ? "Torrent not supported" : "Magnet metadata unavailable", reason, ResolutionOutcome.Blocked);
            ResolutionDetailText.ToolTip = isV2Refusal
                ? reason + "\n\nOnly BitTorrent v1 (and BEP 52 hybrid v1+v2) torrents are supported."
                : $"The metadata dictionary could not be fetched:\n{reason}\n\nRetry - or wait for more peers/seeders to appear. Without the list, Gannet cannot select the payload file or verify what aria2 writes to disk.";
            ResolutionActions.Visibility = isV2Refusal ? Visibility.Collapsed : Visibility.Visible;
            FallbackButton.Visibility = Visibility.Collapsed;
            RetryButton.Visibility = isV2Refusal ? Visibility.Collapsed : Visibility.Visible;
            ProbeText.Text = isV2Refusal ? "magnet - not supported by the download engine" : "magnet - metadata unavailable - retry";
            _resolutionOk = false;
        }
        UpdateResolutionButtons();
        UpdatePreviewState();
        if (result.Available && result.Preview is { Files.Count: > 0 })
        {
            TryAutoStartAfterSelection();
        }
    }

    private void TryAutoStartAfterSelection()
    {
        if (_settings.Torrents.AutoStartAfterSelection != true) return;
        if (!_resolutionOk || MagnetPreflightError() is not null) return;
        var selected = _magnetFiles.Where(f => _magnetSelectedIndices.Contains(f.Index)).ToList();
        if (selected.Count == 0) return;
        var bytes = selected.Sum(f => Math.Max(f.Length, 0));
        if (bytes <= 0 || bytes > _settings.Torrents.AutoStartSizeLimitBytes) return;
        _startNow = true;
        SetDialogResultSafe(true);
    }

    private void OnMagnetDownloadAnyway(object sender, RoutedEventArgs e)
    {
        _resolutionOk = true;
        _startNow = true;
        if (string.IsNullOrWhiteSpace(FileNameBox.Text) || FileNameBox.Text == "download")
        {
            FileNameBox.Text = !string.IsNullOrWhiteSpace(_magnetRawName) ? _magnetRawName : "torrent";
        }
        CloseWithMode(true);
    }

    private void OnMagnetFileSelectionChanged(object sender, RoutedEventArgs e)
    {
        UpdateMagnetSelectionFromCheckBoxes();
    }

    private void OnMagnetSelectAll(object sender, RoutedEventArgs e) =>
        SetMagnetSelection(_magnetFiles.Select(f => f.Index));

    private void OnMagnetSelectNone(object sender, RoutedEventArgs e) =>
        SetMagnetSelection(Enumerable.Empty<int>());

    private void OnMagnetSelectLargest(object sender, RoutedEventArgs e)
    {
        if (_magnetFiles.Count == 0) return;
        var largest = _magnetFiles.OrderByDescending(f => f.Length).ThenBy(f => f.Index).First();
        SetMagnetSelection(new[] { largest.Index });
    }

    private void SetMagnetSelection(IEnumerable<int> indices)
    {
        var wanted = indices.Where(i => _magnetFiles.Any(f => f.Index == i)).ToHashSet();
        var updating = MagnetFilesPanel.Tag as string == "updating";
        if (updating) return;
        MagnetFilesPanel.Tag = "updating";
        try
        {
            foreach (var child in MagnetFilesPanel.Children)
            {
                if (child is CheckBox checkBox && checkBox.Tag is int tag)
                {
                    checkBox.IsChecked = wanted.Contains(tag);
                }
            }
        }
        finally
        {
            MagnetFilesPanel.Tag = null;
        }
        _magnetSelectedIndices.Clear();
        foreach (var i in wanted) _magnetSelectedIndices.Add(i);
        ApplyMagnetSelection();
    }

    private void ApplyMegaFolderResolution(DownloadResolution resolution, MegaLinkInfo megaLink)
    {
        _isMegaFolder = true;
        _megaFolderZip = megaLink.AsZip;
        _megaFolderLink = megaLink;
        _megaCandidates = resolution.Candidates;

        var rawRoot = megaLink.AsZip
            ? Path.GetFileNameWithoutExtension(resolution.FileName ?? "")
            : resolution.FileName;
        _megaRootName = Gannet.Core.Organization.DownloadOrganizer.SanitizeFileName(
            string.IsNullOrWhiteSpace(rawRoot) ? megaLink.RootId : rawRoot, "mega");

        _magnetFiles = resolution.Candidates
            .Select((c, idx) => new TorrentFileInfo
            {
                Index = idx + 1,
                Path = string.IsNullOrWhiteSpace(c.AnchorText) ? $"file_{idx + 1}" : c.AnchorText,
                Length = Math.Max(c.ContentLength, 0)
            })
            .ToList();

        if (FilesListTitle is not null)
            FilesListTitle.Text = _megaFolderZip ? "Files to include in MEGA ZIP" : "Files in this MEGA folder";
        if (MagnetLoadingContainer is not null) MagnetLoadingContainer.Visibility = Visibility.Collapsed;
        if (MagnetFilesScrollViewer is not null) MagnetFilesScrollViewer.Visibility = Visibility.Visible;
        if (MagnetPieceNote is not null) MagnetPieceNote.Visibility = Visibility.Collapsed;
        if (MagnetPrivateNote is not null) MagnetPrivateNote.Visibility = Visibility.Collapsed;
        if (TorrentPrivateNote is not null) TorrentPrivateNote.Visibility = Visibility.Collapsed;
        if (MagnetRemoveUnselectedCheck is not null) MagnetRemoveUnselectedCheck.Visibility = Visibility.Collapsed;
        if (MagnetRemoveUnselectedStatus is not null) MagnetRemoveUnselectedStatus.Visibility = Visibility.Collapsed;

        MagnetFilesPanel.Children.Clear();
        foreach (var file in _magnetFiles)
        {
            var fileText = new TextBlock
            {
                Text = $"{DescribeSize(file.Length)}   {file.Path}",
                TextTrimming = TextTrimming.CharacterEllipsis,
                ToolTip = file.Path,
                FontSize = 11.5
            };
            fileText.SetResourceReference(TextBlock.ForegroundProperty, "InvertedTextPrimaryBrush");
            var checkBox = new CheckBox
            {
                Tag = file.Index,
                Margin = new Thickness(4, 2, 4, 2),
                ToolTip = file.Path,
                Content = fileText
            };
            checkBox.SetResourceReference(Control.ForegroundProperty, "InvertedTextPrimaryBrush");
            AutomationProperties.SetName(checkBox, file.Path);
            checkBox.Checked += OnMagnetFileSelectionChanged;
            checkBox.Unchecked += OnMagnetFileSelectionChanged;
            MagnetFilesPanel.Children.Add(checkBox);
        }

        MagnetFilesBorder.Visibility = Visibility.Visible;
        MagnetLargestButton.IsEnabled = _magnetFiles.Count > 1;
        MagnetSelectAllButton.IsEnabled = true;
        MagnetSelectNoneButton.IsEnabled = true;

        var totalBytes = _magnetFiles.Sum(f => Math.Max(f.Length, 0));
        MagnetFilesHint.Text = $"{_magnetFiles.Count:N0} files · {DescribeSize(totalBytes)} · pick any";
        MagnetFilesHint.ToolTip = "Checked files will be downloaded and decrypted directly from MEGA.";

        SetMagnetSelection(_magnetFiles.Select(f => f.Index));
    }

    private void ApplyMegaFolderSelection()
    {
        var selected = _magnetFiles.Where(f => _magnetSelectedIndices.Contains(f.Index))
            .OrderBy(f => f.Index).ToList();
        _magnetSelectedSize = selected.Sum(f => Math.Max(f.Length, 0));

        if (selected.Count == 0)
        {
            _resolutionOk = false;
            _resolvedUrl = null;
            _resolvedStreamType = null;
            MagnetSelectionSummary.Text = "Select at least one file to download.";
            MagnetSelectionSummary.Foreground = (Brush)FindResource("AmberBrush");
            ProbeText.Text = "MEGA · no files selected";
            ProbeText.Foreground = (Brush)FindResource("AmberBrush");
            FileNameBox.IsReadOnly = true;
            UpdateResolutionButtons();
            UpdatePreviewState();
            return;
        }

        _resolutionOk = true;
        if (selected.Count == 1 && !_megaFolderZip && _megaCandidates.Count >= selected[0].Index)
        {
            var chosen = _megaCandidates[selected[0].Index - 1];
            _resolvedUrl = chosen.Url;
            _resolvedStreamType = "mega";
            _probeContentType = chosen.ContentType;
            var singleName = Path.GetFileName(selected[0].Path);
            _derivedName = singleName;
            _programmaticName = true;
            FileNameBox.Text = singleName;
            _programmaticName = false;
            FileNameBox.IsReadOnly = false;
            if (!_categoryChanged)
            {
                var cat = DetectOrganizerCategory(singleName);
                _programmaticCategory = true;
                CategoryBox.SelectedItem = cat;
                _programmaticCategory = false;
                if (!DirEdited) SetSaveDirSilently(DefaultDirFor(singleName, cat));
            }
            MagnetSelectionSummary.Text = $"Selected: {selected[0].Path} · {DescribeSize(selected[0].Length)}";
        }
        else if (_megaFolderZip && _megaFolderLink is not null)
        {
            List<string>? selectedIds = null;
            if (selected.Count < _megaCandidates.Count || _megaFolderLink.SelectedNodeIds is { Count: > 0 })
            {
                selectedIds = selected
                    .Select(s => _megaCandidates[s.Index - 1].Url.Split('/').LastOrDefault())
                    .Where(id => !string.IsNullOrWhiteSpace(id))
                    .Cast<string>()
                    .ToList();
            }
            _resolvedUrl = (_megaFolderLink with { AsZip = true, SelectedNodeIds = selectedIds }).CanonicalUrl;
            _resolvedStreamType = "mega-zip";
            _probeContentType = "application/zip";
            var zipName = _megaRootName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                ? _megaRootName
                : _megaRootName + ".zip";
            _derivedName = zipName;
            _programmaticName = true;
            FileNameBox.Text = zipName;
            _programmaticName = false;
            FileNameBox.IsReadOnly = false;
            if (!_categoryChanged)
            {
                var cat = DetectOrganizerCategory(zipName);
                _programmaticCategory = true;
                CategoryBox.SelectedItem = cat;
                _programmaticCategory = false;
                if (!DirEdited) SetSaveDirSilently(DefaultDirFor(zipName, cat));
            }
            MagnetSelectionSummary.Text = $"ZIP archive: {selected.Count:N0} files · {DescribeSize(_magnetSelectedSize)}";
        }
        else
        {
            _resolvedUrl = _megaFolderLink?.CanonicalUrl ?? _probeTarget;
            _resolvedStreamType = "mega-folder";
            _probeContentType = "inode/directory";
            var folderLabel = $"{_megaRootName} ({selected.Count:N0} files)";
            _derivedName = _megaRootName;
            _programmaticName = true;
            FileNameBox.Text = folderLabel;
            _programmaticName = false;
            FileNameBox.IsReadOnly = true;
            if (!_categoryChanged && !DirEdited)
            {
                SetSaveDirSilently(_settings.DefaultDirectory);
            }
            MagnetSelectionSummary.Text = $"Selected: {selected.Count:N0} files · {DescribeSize(_magnetSelectedSize)}";
        }

        MagnetSelectionSummary.Foreground = (Brush)FindResource("TextSecondaryBrush");
        MagnetSelectionSummary.ToolTip = null;
        SetResolutionInfo($"MEGA folder · {_megaRootName}",
            $"{selected.Count:N0} of {_magnetFiles.Count:N0} files · {DescribeSize(_magnetSelectedSize)}",
            ResolutionOutcome.Direct);
        ProbeText.Text = $"MEGA · {selected.Count:N0} {(selected.Count == 1 ? "file" : "files")} · {DescribeSize(_magnetSelectedSize)}";
        ProbeText.Foreground = (Brush)FindResource("EmeraldBrush");
        UpdateResolutionButtons();
        UpdatePreviewState();
    }

    private void UpdateMagnetSelectionFromCheckBoxes()
    {
        _magnetSelectedIndices.Clear();
        foreach (var child in MagnetFilesPanel.Children)
        {
            if (child is CheckBox checkBox && checkBox.Tag is int index && checkBox.IsChecked == true)
            {
                _magnetSelectedIndices.Add(index);
            }
        }
        ApplyMagnetSelection();
    }

    private void ApplyMagnetSelection()
    {
        if (_isMegaFolder)
        {
            ApplyMegaFolderSelection();
            return;
        }
        var selected = _magnetFiles.Where(f => _magnetSelectedIndices.Contains(f.Index))
            .OrderBy(f => f.Index).ToList();
        _magnetSelectedSize = selected.Sum(f => Math.Max(f.Length, 0));
        if (selected.Count == 0)
        {
            _torrentPayloadIndex = 0;
            _torrentPayloadFileName = null;
            _torrentPayloadSize = -1;
            _resolutionOk = false;
            MagnetSelectionSummary.Text = "Select at least one file to download.";
            ProbeText.Text = "magnet · no files selected";
            ProbeText.Foreground = (Brush)FindResource("AmberBrush");
            FileNameBox.IsReadOnly = true;
            UpdateMagnetResolutionDetail();
            UpdateResolutionButtons();
            UpdatePreviewState();
            return;
        }

        _resolutionOk = true;
        _torrentPayloadSize = _magnetSelectedSize;
        var selectedSummary = SelectedMagnetSummary(selected);
        ProbeText.Text = $"magnet · {selectedSummary} · aria2c";
        ProbeText.Foreground = (Brush)FindResource("EmeraldBrush");

        if (selected.Count == 1)
        {
            var file = selected[0];
            _torrentPayloadIndex = file.Index;
            _torrentPayloadFileName = SanitizeMagnetFileName(file, $"magnet-{file.Index}");
            FileNameBox.IsReadOnly = false;
            if (!_userTouchedName)
            {
                SetFileNameFromMagnet(_torrentPayloadFileName);
            }
            else
            {
                _derivedName = _torrentPayloadFileName;
            }
            SetMagnetCategoryAndDir(_torrentPayloadFileName);
            MagnetSelectionSummary.Text = $"Selected: {file.Path} · {DescribeSize(file.Length)}";
        }
        else
        {
            // aria2 creates the torrent root folder; the File name box shows
            // that folder name and is read-only while several files are picked.
            _torrentPayloadIndex = 0;
            _torrentPayloadFileName = string.IsNullOrWhiteSpace(_magnetRootFolder) ? "torrent" : _magnetRootFolder;
            FileNameBox.IsReadOnly = true;
            SetFileNameFromMagnet(_torrentPayloadFileName);
            var largestSelected = selected.OrderByDescending(f => f.Length).ThenBy(f => f.Index).First();
            SetMagnetCategoryAndDir(SanitizeMagnetFileName(largestSelected, "torrent-payload"));
            MagnetSelectionSummary.Text =
                $"Selected: {selected.Count:N0} files · {DescribeSize(_magnetSelectedSize)}";
        }
        UpdateMagnetResolutionDetail();
        UpdateResolutionButtons();
        UpdatePreviewState();
        RefreshDeleteUnselectedState();
    }

    private void UpdateMagnetResolutionDetail()
    {
        if (_magnetFiles.Count == 0) return;

        var totalBytes = _magnetFiles.Sum(f => Math.Max(f.Length, 0));
        var selected = _magnetFiles.Where(f => _magnetSelectedIndices.Contains(f.Index)).ToList();
        var selectedBytes = selected.Sum(f => Math.Max(f.Length, 0));
        var largest = _magnetFiles.OrderByDescending(f => f.Length).ThenBy(f => f.Index).First();
        var isLargestSelected = selected.Count == 1 && selected[0].Index == largest.Index;

        var detail = Gannet.Core.Engine.TorrentSelectionSummaryHelper.FormatResolutionDetail(
            _magnetFiles.Count,
            totalBytes,
            selected.Count,
            selectedBytes,
            largest.Length,
            isLargestSelected);

        SetResolutionInfo("Magnet link", detail, selected.Count > 0 ? ResolutionOutcome.Direct : ResolutionOutcome.Ambiguous);
        ResolutionDetailText.ToolTip = _magnetFiles.Count == 1
            ? $"1 file ({DescribeSize(totalBytes)}) found in the torrent metadata."
            : $"{_magnetFiles.Count:N0} files ({DescribeSize(totalBytes)}) found in the torrent metadata.\n\nChecked files are downloaded through aria2c with --select-file. Unchecked files are never requested.";
    }

    private string SelectedMagnetSummary(IReadOnlyList<TorrentFileInfo>? selected = null)
    {
        var files = selected ?? _magnetFiles.Where(f => _magnetSelectedIndices.Contains(f.Index)).OrderBy(f => f.Index).ToList();
        if (files.Count == 0) return "no files selected";
        var bytes = files.Sum(f => Math.Max(f.Length, 0));
        return files.Count == 1 ? DescribeSize(bytes) : $"{files.Count:N0} files · {DescribeSize(bytes)}";
    }

    private static string SanitizeMagnetFileName(TorrentFileInfo file, string fallback)
    {
        var name = file.Path.Replace('/', '\\');
        name = System.IO.Path.GetFileName(name);
        if (string.IsNullOrWhiteSpace(name)) return fallback;
        var sanitized = Gannet.Core.Organization.DownloadOrganizer.SanitizeFileName(name, fallback);
        return string.IsNullOrWhiteSpace(sanitized) ? fallback : sanitized;
    }

    private void SetFileNameFromMagnet(string name)
    {
        _programmaticName = true;
        FileNameBox.Text = name;
        _programmaticName = false;
        _derivedName = name;
        _torrentPayloadFileName = name;
    }

    private void SetMagnetCategoryAndDir(string fileName)
    {
        if (_categoryChanged) return;
        var detected = DetectOrganizerCategory(fileName);
        _programmaticCategory = true;
        CategoryBox.SelectedItem = detected;
        _programmaticCategory = false;
        if (!DirEdited)
        {
            SetSaveDirSilently(DefaultDirFor(fileName, detected));
        }
    }
    private void SyncTorrentMode()
    {
        var payload = TorrentPayloadOption.IsChecked == true;
        // Only act when the dialog actually has a torrent pending; otherwise
        // this is a no-op (non-torrent URLs). Magnet links always behave as
        // payload: the picker is hidden because there is no descriptor.
        if (_torrentDescriptorFileName is null && !_isMagnet) return;
        if (_isMagnet)
        {
            payload = true;
            _resolvedStreamType = "torrent";
        }
        // Persist the preference immediately; the window might close before
        // Start is pressed — we want the choice to survive.
        _settings.TorrentPayloadAsDefault = payload;
        _settings.Save();
        var name = payload
            ? (_torrentPayloadFileName ?? _torrentDescriptorFileName)
            : TorrentDescriptorFileNameWithSuffix(_torrentDescriptorFileName);
        if (!_userTouchedName)
        {
            _programmaticName = true;
            FileNameBox.Text = name ?? _derivedName;
            _programmaticName = false;
            _derivedName = name ?? _derivedName;
        }
        _resolvedStreamType = payload ? "torrent" : null;
        var size = payload ? _torrentPayloadSize : _torrentDescriptorSize;
        SyncPrivateNotes();
        // Keep category and save-to in step with the picked mode. Payload
        // files classify by payload name (an .iso is Disk Images, never
        // Torrents); a descriptor file is Torrents. Only while the user
        // hasn't customized category or folder.
        if (!_categoryChanged)
        {
            var detected = DetectOrganizerCategory(name ?? _derivedName ?? "");
            _programmaticCategory = true;
            CategoryBox.SelectedItem = detected;
            _programmaticCategory = false;
            if (!DirEdited)
            {
                SetSaveDirSilently(DefaultDirFor(name, detected));
            }
        }
        ProbeText.Text = payload
            ? $"payload {DescribeSize(Math.Max(size, 0))} · aria2c"
            : $".torrent {DescribeSize(Math.Max(size, 0))} · plain HTTP";
        ProbeText.Foreground = (Brush)FindResource("EmeraldBrush");
        ProbeText.ToolTip = payload
            ? "Saved as the payload file; aria2 downloads it from the torrent using the descriptor you pasted."
            : "Saved as the .torrent descriptor file only. No payload is downloaded.";
        UpdatePreviewState();
        UpdateResolutionButtons();
        UpdateTorrentSeedExistingStatus();
    }

    private void PrefillSavedLogin(Uri uri)
    {
        // Site-login parity: a login bound to the URL host prefills the auth
        // fields; host with no match clears them (fresh host starts clean).
        if (_smokeAuthUser is { } forcedUser)
        {
            AuthUserBox.Text = forcedUser;
            AuthPassBox.Password = _smokeAuthPass ?? "";
            UseAuthCheck.IsChecked = true;
            SetAuthExpanded(true);
            return;
        }
        var (user, pass) = _settings.ResolveLoginForUrl(uri.AbsoluteUri);
        AuthUserBox.Text = user;
        AuthPassBox.Password = pass;
        var hasLogin = !string.IsNullOrWhiteSpace(user) || !string.IsNullOrWhiteSpace(pass);
        UseAuthCheck.IsChecked = hasLogin;
        SetAuthExpanded(hasLogin);
    }

    private void OnAuthChanged(object sender, RoutedEventArgs e)
    {
        if (AuthFields is null) return;
        SetAuthExpanded(UseAuthCheck.IsChecked == true);
    }

    // Progressive disclosure: the username/password block occupies no layout
    // height until the server-login toggle is on, so anonymous downloads do not
    // pay for credentials they will never use.
    private void SetAuthExpanded(bool expanded)
    {
        if (expanded)
        {
            AuthFields.Visibility = Visibility.Visible;
            AuthFields.Height = double.NaN;
        }
        else
        {
            AuthFields.Visibility = Visibility.Collapsed;
            AuthFields.Height = 0;
        }
    }

    private bool TryDeriveFromUrl(string? urlText)
    {
        var url = urlText?.Trim() ?? "";
        if (IsPresetBrowserHandledUrl(url))
        {
            return false;
        }
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || !IsSupportedUrl(uri))
        {
            return false;
        }
        var canonicalTarget = uri.Scheme is "ipfs" or "ipns"
            ? url
            : uri.AbsoluteUri;
        if (string.Equals(_probeTarget, canonicalTarget, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        // Browser cookies belong to the captured URL's host. If the operator
        // edits the URL to a different host, drop them rather than leaking the
        // original site's credentials to the new one.
        if (_captureHost.Length > 0 && !string.Equals(_captureHost, uri.Host, StringComparison.OrdinalIgnoreCase))
        {
            _browserCookies = null;
            _browserReferrer = "";
            _captureHost = "";
        }
        _probeTarget = canonicalTarget;
        _probe = null;
        _resolvedUrl = null;
        // A new URL invalidates any torrent marking: the next probe answers.
        _resolvedStreamType = null;
        _resolutionOk = false;
        _probeContentType = null;
        UpdatePreviewState();
        // A new URL invalidates the provisional eager transfer: discard it (and
        // its partial file) before the next probe can start a fresh one.
        DiscardEager();
        var extractedFromUrl = DownloadManager.ExtractFileName(canonicalTarget);
        if (_capture is { Name.Length: > 0 } && string.Equals(url, _presetUrl, StringComparison.OrdinalIgnoreCase))
        {
            _derivedName = _capture.Name;
        }
        else
        {
            _derivedName = extractedFromUrl;
        }
        PrefillSavedLogin(uri);
        ConnectionsBox.SelectedItem = _settings.ResolveConnectionsForUrl(canonicalTarget);
        if (string.IsNullOrWhiteSpace(FileNameBox.Text) || !_userTouchedName)
        {
            _programmaticName = true;
            FileNameBox.Text = _derivedName;
            _programmaticName = false;
        }
        if (!_categoryChanged)
        {
            var detected = DetectOrganizerCategory(_derivedName);
            _programmaticCategory = true;
            CategoryBox.SelectedItem = detected;
            _programmaticCategory = false;
            if (!DirEdited)
            {
                SetSaveDirSilently(DefaultDirFor(_derivedName, detected));
            }
        }
        if (_capture is { FileSize: > 0 } && string.Equals(url, _presetUrl, StringComparison.OrdinalIgnoreCase))
        {
            _probe = new DownloadJournalData { TotalSize = _capture.FileSize };
            ProbeText.Text = DescribeSize(_capture.FileSize);
        }
        SetResolutionPending();
        return true;
    }

    // Provisional composition for the eager start: the dialog's current values
    // with a General lane and no description (both finalized on adoption).
    private Result? ComposeProvisional()
    {
        var urlText = GetUrlBoxText().Trim();
        if (!Uri.TryCreate(urlText, UriKind.Absolute, out var uri)
            || !IsSupportedUrl(uri))
        {
            return null;
        }
        // Eager pre-transfer and the confirmed row must hit the same URL the
        // resolver verified — never the bare landing page when they differ.
        var effectiveUrl = _resolvedUrl ?? uri.AbsoluteUri;
        var name = FileNameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name)) name = _derivedName;
        if (string.IsNullOrWhiteSpace(name)) return null;
        var category = (CategoryBox.SelectedItem as string) ?? "General";
        var dir = string.IsNullOrWhiteSpace(_saveDir)
            ? CategorySaveDir(category)
            : _saveDir.Trim();
        var conns = ConnectionsBox.SelectedItem is int c ? c : _settings.DefaultConnections;
        return new Result(effectiveUrl, category, dir, conns, null, name,
            UseAuth ? AuthUserBox.Text.Trim() : "",
            UseAuth ? AuthPassBox.Password : "",
            false, "General",
            _browserReferrer, _browserCookies, EffectiveUserAgent,
            "", _resolvedStreamType, null, _probeContentType);
    }

    private void TryStartEager()
    {
        // No eager transfer before the resolver verified what this URL
        // downloads. An eager row for an unverified landing page would
        // download the 86 KB HTML, not the resource the user wants.
        if (!_resolutionOk || _isMegaFolder) return;
        if (!_eagerEnabled || EagerStartHook is null || EagerRow is not null) return;
        if (ComposeProvisional() is not { } provisional) return;
        var row = EagerStartHook(provisional);
        if (row is null) return;
        EagerRow = row;
        EagerDir = provisional.SaveDir;
        EagerName = provisional.FileName;
        EagerUser = provisional.AuthUser;
        EagerPass = provisional.AuthPass;
        EagerTarget = row.TargetPath;
        EagerStarted = true;
        ProbeText.Text += " - download started";
    }

    internal void DiscardEager(EagerDiscardReason reason = EagerDiscardReason.Retarget)
    {
        if (EagerRow is not { } row) return;
        EagerRow = null;
        EagerDiscardHook?.Invoke(row, reason);
    }

    internal Action<Uri, string, string>? FtpDirectoryRequested { get; set; }

    private void CancelActiveProbe()
    {
        try { _activeProbeCts?.Cancel(); } catch { }
        try { _activeProbeCts?.Dispose(); } catch { }
        _activeProbeCts = null;
    }

    private async void BeginProbe()
    {
        var tick = ++_probeTick;
        CancelActiveProbe();
        var probeCts = CancellationTokenSource.CreateLinkedTokenSource(_probeCts.Token);
        _activeProbeCts = probeCts;
        var token = probeCts.Token;
        try
        {
            var probeUri = new Uri(_probeTarget!);
            if (Uri.TryCreate(_probeTarget, UriKind.Absolute, out var directoryProbe)
                && IsFtpDirectoryUrl(directoryProbe))
            {
                // An FTP directory is a browser surface, not a byte stream.
                // Open it with the user's dialog credentials and leave the
                // direct FTP file path untouched.
                FtpDirectoryRequested?.Invoke(
                    directoryProbe,
                    AuthUserBox.Text.Trim(),
                    AuthPassBox.Password);
                ProbeText.Text = "Opening FTP directory…";
                ProbeText.ToolTip = null;
                ProbeText.Foreground = (Brush)FindResource("TextSecondaryBrush");
                SetDialogResultSafe(false);
                return;
            }
            SetResolutionPending();
            if (FtpProtocol.IsFtp(probeUri))
            {
                // FTP login is not an HttpClient credential: hand the dialog's
                // fields to the protocol client so the probe sees the same file
                // the confirmed transfer will request.
                var probeCredentials = FtpProtocol.CredentialsFor(probeUri, AuthUserBox.Text.Trim(), AuthPassBox.Password);
                var ftpProbe = await SegmentedDownloader.ProbeAsync(ProbeClient(), probeUri, probeCredentials, token);
                token.ThrowIfCancellationRequested();
                if (tick != _probeTick || _probeTarget is null) return;
                _probe = ftpProbe;
                _resolvedUrl = probeUri.AbsoluteUri;
                _resolutionOk = true;
                DescribeProbe(ftpProbe);
                SetResolutionInfo("FTP file", "Probed by the FTP protocol client.", ResolutionOutcome.Direct);
                FinishProbeAfterResolution(tick);
                return;
            }
            var resolution = await DownloadResolver.ResolveAsync(ProbeClient(), probeUri, token);
            token.ThrowIfCancellationRequested();
            if (tick != _probeTick || _probeTarget is null) return;
            ApplyResolution(resolution);
            FinishProbeAfterResolution(tick);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            if (tick != _probeTick) return;
            _resolutionOk = false;
            UpdateResolutionButtons();
            SetResolutionError("Resolution failed", ex.Message);
        }
        finally
        {
            if (ReferenceEquals(_activeProbeCts, probeCts))
            {
                _activeProbeCts = null;
                probeCts.Dispose();
            }
        }
    }

    // Shared tail once resolution landed (or was skipped for FTP): preview
    // smoke, eager pre-transfer and scripted auto-start. The eager transfer
    // only starts for a verified downloadable URL — never for an unresolved
    // landing page or a candidate the user still has to pick.
    private void FinishProbeAfterResolution(int tick)
    {
        UpdatePreviewState();
        if (_smokePreview)
        {
            _ = RunSmokePreviewAsync();
            return;
        }
        TryStartEager();
        if (_smokeEagerHoldMs > 0)
        {
            // Keep the dialog open so scripted runs can observe the eager
            // bytes accumulating, then close via Start (or Cancel).
            var hold = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(_smokeEagerHoldMs) };
            hold.Tick += (_, _) =>
            {
                hold.Stop();
                if (_smokeCancelEager)
                {
                    DialogResult = false;
                    return;
                }
                if (_smokeEagerMoveDir is { Length: > 0 } moved) SetSaveDirSilently(moved);
                DialogResult = true;
            };
            hold.Start();
            return;
        }
        if (_smokeAutoStart && _resolutionOk)
        {
            DialogResult = true;
        }
    }

    private enum ResolutionOutcome { Direct, Ambiguous, Blocked, Fallback }

    private void SetResolutionPending()
    {
        CancelMagnetProbe();
        _isMegaFolder = false;
        _megaFolderZip = false;
        _megaFolderLink = null;
        _megaRootName = "";
        _megaCandidates = Array.Empty<DownloadCandidate>();
        FilesListTitle?.SetResourceReference(TextBlock.TextProperty, "loc.files-in-this-torrent");
        ResolutionStateText.Text = "Identifying the actual downloadable file…";
        ResolutionStateText.Foreground = (Brush)FindResource("TextSecondaryBrush");
        ResolutionDetailText.Text = "";
        ResolutionDetailText.ToolTip = null;
        ResolutionTextPanel.Visibility = Visibility.Visible;
        CandidatesBox.Visibility = Visibility.Collapsed;
        TorrentPickerBorder.Visibility = Visibility.Collapsed;
        MagnetFilesBorder.Visibility = Visibility.Collapsed;
        ResolutionActions.Visibility = Visibility.Visible;
        CancelProbeButton.Visibility = Visibility.Visible;
        FallbackButton.Visibility = Visibility.Visible;
        RetryButton.Visibility = Visibility.Collapsed;
        KeepWaitingButton.Visibility = Visibility.Collapsed;
        ProbeText.Text = "resolving…";
        ProbeText.ToolTip = null;
        ProbeText.Foreground = (Brush)FindResource("TextSecondaryBrush");
        UpdateResolutionButtons();
    }

    private void ApplyStagedCapture(CaptureItem capture, string? presetUrl)
    {
        var rawUrl = presetUrl?.Trim() ?? "";
        var fallbackName = Path.GetFileName(_stagedPath) ?? "download";
        ApplyPreResolvedCapture(
            capture,
            rawUrl,
            resolvedUrl: rawUrl,
            fallbackName: fallbackName,
            probeLabel: $"{DescribeSize(_stagedSize)} (ready)",
            detailText: $"File ready to save ({DescribeSize(_stagedSize)})",
            streamLabel: "Telegram Web download");
    }

    private void ApplyBrowserStreamCapture(CaptureItem capture, string? presetUrl)
    {
        var rawUrl = presetUrl?.Trim() ?? "";
        _resolvedStreamType = "browser-stream";
        _probeContentType = string.IsNullOrWhiteSpace(capture.Mime) ? null : capture.Mime;
        _probe = capture.FileSize > 0 ? new DownloadJournalData { TotalSize = capture.FileSize } : null;
        ConnectionsBox.SelectedItem = 1;
        var sizeLabel = capture.FileSize > 0 ? DescribeSize(capture.FileSize) : "streaming";
        var detail = capture.FileSize > 0
            ? $"Browser stream ready ({DescribeSize(capture.FileSize)})"
            : "Browser stream ready to download";
        ApplyPreResolvedCapture(
            capture,
            rawUrl,
            resolvedUrl: _bridgeUrl ?? rawUrl,
            fallbackName: DownloadManager.ExtractFileName(rawUrl),
            probeLabel: sizeLabel,
            detailText: detail,
            streamLabel: "Telegram Web stream");
    }

    private void ApplyPreResolvedCapture(
        CaptureItem capture,
        string rawUrl,
        string resolvedUrl,
        string fallbackName,
        string probeLabel,
        string detailText,
        string streamLabel)
    {
        _probeTarget = rawUrl;
        _resolvedUrl = resolvedUrl;
        _resolutionOk = true;
        _pendingProbe = false;
        _derivedName = !string.IsNullOrWhiteSpace(capture.Name)
            ? capture.Name
            : fallbackName;

        _programmaticName = true;
        FileNameBox.Text = _derivedName;
        _programmaticName = false;

        var detected = DetectOrganizerCategory(_derivedName);
        _programmaticCategory = true;
        CategoryBox.SelectedItem = detected;
        _programmaticCategory = false;
        SetSaveDirSilently(DefaultDirFor(_derivedName, detected));

        ProbeText.Text = probeLabel;
        ProbeText.Foreground = (Brush)FindResource("AccentBrush");

        ResolutionActions.Visibility = Visibility.Collapsed;
        TorrentPickerBorder.Visibility = Visibility.Collapsed;
        MagnetFilesBorder.Visibility = Visibility.Collapsed;
        var sourceTitle = string.Equals(capture.Source, "whatsapp", StringComparison.OrdinalIgnoreCase)
            || capture.Url.Contains("whatsapp", StringComparison.OrdinalIgnoreCase)
            || capture.Referrer.Contains("whatsapp", StringComparison.OrdinalIgnoreCase)
            ? "WhatsApp Web media"
            : (string.Equals(capture.Source, "telegram", StringComparison.OrdinalIgnoreCase)
                || capture.Url.Contains("telegram", StringComparison.OrdinalIgnoreCase)
                || capture.Referrer.Contains("telegram", StringComparison.OrdinalIgnoreCase)
                ? streamLabel
                : "Browser download");
        SetResolutionInfo(sourceTitle, detailText, ResolutionOutcome.Direct);
        UpdateResolutionButtons();
        UpdatePreviewState();
        UpdateAudioOnlyVisibility();
    }

    private void SetResolutionInfo(string state, string detail, ResolutionOutcome outcome)
    {
        ResolutionStateText.Text = state;
        ResolutionStateText.Foreground = outcome switch
        {
            ResolutionOutcome.Direct or ResolutionOutcome.Fallback => (Brush)FindResource("EmeraldBrush"),
            ResolutionOutcome.Ambiguous => (Brush)FindResource("AmberBrush"),
            _ => (Brush)FindResource("ErrorTextBrush")
        };
        ResolutionDetailText.Text = detail;
        ResolutionDetailText.ToolTip = detail;
        ResolutionTextPanel.Visibility = Visibility.Visible;
        CandidatesBox.Visibility = Visibility.Collapsed;
    }

    private void SetResolutionError(string state, string detail)
    {
        SetResolutionInfo(state, detail, ResolutionOutcome.Blocked);
        ResolutionActions.Visibility = Visibility.Visible;
        FallbackButton.Visibility = Visibility.Visible;
        RetryButton.Visibility = Visibility.Visible;
        UpdateResolutionButtons();
    }

    private void ApplyResolution(DownloadResolution resolution)
    {
        // A new resolution supersedes any stale torrent/magnet/mega state. Branches
        // below re-enable what they need.
        _isMagnet = false;
        _magnetIsPrivate = false;
        _isMegaFolder = false;
        _megaFolderZip = false;
        _megaFolderLink = null;
        _megaRootName = "";
        _megaCandidates = Array.Empty<DownloadCandidate>();
        FilesListTitle?.SetResourceReference(TextBlock.TextProperty, "loc.files-in-this-torrent");
        _metalinkMirrors = resolution.MetalinkMirrors;
        _metalinkSha256 = resolution.MetalinkHashSha256;
            MagnetPrivateNote.Visibility = Visibility.Collapsed;
            TorrentPrivateNote.Visibility = Visibility.Collapsed;
        MagnetFilesBorder.Visibility = Visibility.Collapsed;
        FileNameBox.IsReadOnly = false;
        switch (resolution.Kind)
        {
            case DownloadResolutionKind.Direct:
            case DownloadResolutionKind.LandingResolved:
            {
                _resolvedUrl = resolution.FinalUrl;
                _resolutionOk = true;
                _probeContentType = resolution.ContentType;
                _probe = SynthesizeProbe(resolution);
                PrefillNameFromResolution(resolution);
                ResolutionActions.Visibility = Visibility.Collapsed;
                if (resolution.IsTorrent)
                {
                    // A .torrent URL (or a magnet) carries torrent payload
                    // metadata. A magnet also carries a magnet URI as the URL —
                    // there is no separate descriptor artifact, so the
                    // payload/descriptor chooser is hidden and payload mode
                    // is forced.
                    _isMagnet = resolution.IsMagnet;
                    if (_isMagnet)
                    {
                        _torrentDescriptorFileName = null;
                        _resolvedStreamType = "torrent"; // no .torrent fallback; route through BitTorrent
                        _torrentPayloadFileName = resolution.PayloadName
                            ?? DownloadManager.ExtractFileName(resolution.FinalUrl);
                        _torrentDescriptorSize = -1; // no descriptor artifact
                        _torrentPayloadSize = resolution.PayloadSize;
                        _torrentPayloadIndex = resolution.PayloadIndex > 0 ? resolution.PayloadIndex : 1;
                        TorrentPickerBorder.Visibility = Visibility.Collapsed;
                        // Reset the per-magnet selection state and ask the swarm
                        // for the file list. The row is not startable until at
                        // least one file is checked.
                        _magnetFiles = Array.Empty<TorrentFileInfo>();
                        _magnetRawName = "";
                        _removeUnselectedArmed = false;
                        MagnetRemoveUnselectedCheck.IsChecked = false;
                        MagnetRemoveUnselectedCheck.Visibility = Visibility.Collapsed;
                        MagnetRemoveUnselectedStatus.Visibility = Visibility.Collapsed;
            _magnetIsPrivate = false;
            MagnetPrivateNote.Visibility = Visibility.Collapsed;
            TorrentPrivateNote.Visibility = Visibility.Collapsed;
                        _magnetSelectedIndices.Clear();
                        _magnetSelectedSize = -1;
                        _magnetRootFolder = "";
                        MagnetFilesPanel.Children.Clear();
                        MagnetFilesHint.Text = "Fetching the file list from peers…";
                        MagnetFilesHint.ToolTip = "aria2 fetches only the metadata dictionary (a few KB), not the payload.";
                        MagnetSelectionSummary.Text = "";
                        MagnetLargestButton.IsEnabled = false;
                        MagnetSelectAllButton.IsEnabled = false;
                        MagnetSelectNoneButton.IsEnabled = false;
                        MagnetFilesBorder.Visibility = Visibility.Visible;
                        _resolutionOk = false;
                        var magnetDetail = string.IsNullOrWhiteSpace(_torrentPayloadFileName)
                            ? "Magnet link"
                            : _torrentPayloadFileName;
                        SetResolutionInfo("Magnet link", magnetDetail + " · fetching file list…", ResolutionOutcome.Direct);
                        ResolutionDetailText.ToolTip =
                            magnetDetail + "\n\nMetadata (file list, sizes, checksums) is fetched from the swarm — direct HTTP probing does not work for magnet links.";
                        ProbeText.ToolTip = null;
                        ProbeText.Foreground = (Brush)FindResource("EmeraldBrush");
                        ProbeText.Text = "magnet · fetching file list · aria2c";
                        CancelMagnetProbe();
                        _magnetProbeCts = new CancellationTokenSource();
                        StartMagnetProbeTimers(_probeTick);
                        _ = ProbeMagnetMetadataAsync(_probeTick, _magnetProbeCts);
                        break;
                    }
                    // .torrent preview from the resolution path may reveal
                    // Private=i1e; thread it so the payload row is blocked
                    // from DHT/PEX/LPD and injected trackers too.
                    _magnetIsPrivate = resolution.IsPrivateTorrent;
                    SyncPrivateNotes();
                    _torrentDescriptorFileName = resolution.FileName
                        ?? DownloadManager.ExtractFileName(resolution.FinalUrl);
                    _torrentPayloadFileName = resolution.PayloadName is { Length: > 0 } pName
                        ? pName
                        : _torrentDescriptorFileName;
                    _torrentDescriptorSize = resolution.ContentLength;
                    _torrentPayloadSize = resolution.PayloadSize;
                    _torrentPayloadIndex = resolution.PayloadIndex > 0 ? resolution.PayloadIndex : 1;

                    var payload = new System.Text.StringBuilder();
                    payload.Append(_torrentPayloadFileName);
                    if (_torrentPayloadSize >= 0)
                    {
                        payload.Append(" · ");
                        payload.Append(DescribeSize(_torrentPayloadSize));
                    }
                    var countLabel = resolution.PayloadFileCount == 1 ? "1 file" : $"{resolution.PayloadFileCount:N0} files";
                    payload.Append(" · ");
                    payload.Append(countLabel);
                    var detail = payload.ToString();
                    SetResolutionInfo("Torrent link", detail, ResolutionOutcome.Direct);
                    ResolutionDetailText.ToolTip =
                        detail + "\n\nPick 'Payload' to download the real file via aria2c, or '.torrent only' for just the descriptor. Your choice is remembered.";
                    ProbeText.ToolTip = null;
                    ProbeText.Foreground = (Brush)FindResource("EmeraldBrush");
                    TorrentPickerBorder.Visibility = Visibility.Visible;
                    if (_settings.TorrentPayloadAsDefault) TorrentPayloadOption.IsChecked = true;
                    else TorrentDescriptorOption.IsChecked = true;
                    // SyncTorrentMode sets ProbeText, filename and stream type
                    // from whichever option just became checked.
                    SyncTorrentMode();
                    break;
                }
                if (MegaClient.IsMegaFileUrl(resolution.FinalUrl))
                {
                    _resolvedStreamType = "mega";
                }
                if (resolution.Kind == DownloadResolutionKind.LandingResolved)
                {
                    var label = resolution.IsMetalink
                        ? (resolution.Diagnostic ?? "Metalink swarm resolved")
                        : (resolution.IsIpfs
                            ? (resolution.Diagnostic ?? "IPFS content resolved")
                            : (resolution.Diagnostic?.StartsWith("Cloud storage", StringComparison.OrdinalIgnoreCase) == true
                                ? resolution.Diagnostic
                                : "Landing page resolved"));
                    SetResolutionInfo(label, $"→ {resolution.FinalUrl}", ResolutionOutcome.Direct);
                }
                else if (!string.Equals(resolution.FinalUrl, _probeTarget, StringComparison.OrdinalIgnoreCase))
                {
                    SetResolutionInfo("Resolved address", $"→ {resolution.FinalUrl}", ResolutionOutcome.Direct);
                }
                else
                {
                    SetResolutionInfo("Direct download", DirectDetail(resolution), ResolutionOutcome.Direct);
                }
                DescribeProbe(_probe);
                break;
            }
            case DownloadResolutionKind.Ambiguous:
            {
                if (Uri.TryCreate(_probeTarget, UriKind.Absolute, out var megaUri)
                    && MegaClient.TryParseMegaUrl(megaUri, out var megaLink)
                    && megaLink.IsFolder
                    && (resolution.Candidates.Count > 1 || (megaLink.AsZip && resolution.Candidates.Count == 1)))
                {
                    ApplyMegaFolderResolution(resolution, megaLink);
                    break;
                }
                _probe = null;
                _resolvedUrl = null;
                _resolutionOk = false;
                ResolutionActions.Visibility = Visibility.Collapsed;
                SetResolutionInfo("Multiple downloads found",
                    "Choose the intended file — Gannet will not pick one.",
                    ResolutionOutcome.Ambiguous);
                // The candidate list is the user's explicit choice — never a
                // silent pick of the first plausible link.
                PopulateCandidates(resolution.Candidates);
                ProbeText.Text = "choose one";
                ProbeText.Foreground = (Brush)FindResource("AmberBrush");
                break;
            }
            case DownloadResolutionKind.AuthenticationRequired:
                _probe = null;
                _resolvedUrl = null;
                _resolutionOk = false;
                SetResolutionError("Sign-in required", resolution.Diagnostic);
                ProbeText.Text = "auth required";
                ProbeText.Foreground = (Brush)FindResource("ErrorTextBrush");
                break;
            case DownloadResolutionKind.Unclassified:
                _probe = null;
                _resolvedUrl = null;
                _resolutionOk = false;
                SetResolutionError("File could not be verified", resolution.Diagnostic);
                ProbeText.Text = "not verified";
                ProbeText.Foreground = (Brush)FindResource("ErrorTextBrush");
                break;
            case DownloadResolutionKind.Cancelled:
                return;
            case DownloadResolutionKind.Failed:
            default:
                if (_capture is { Name.Length: > 0 }
                    && !string.IsNullOrWhiteSpace(Path.GetExtension(_capture.Name))
                    && string.Equals(_probeTarget, _presetUrl, StringComparison.OrdinalIgnoreCase))
                {
                    _resolvedUrl = _probeTarget;
                    _resolutionOk = true;
                    if (_capture.FileSize > 0)
                    {
                        _probe = new DownloadJournalData { TotalSize = _capture.FileSize };
                        ProbeText.Text = DescribeSize(_capture.FileSize);
                        ProbeText.Foreground = (Brush)FindResource("TextSecondaryBrush");
                        SetResolutionInfo("Browser download", $"File ready to download ({DescribeSize(_capture.FileSize)})", ResolutionOutcome.Direct);
                    }
                    else
                    {
                        ProbeText.Text = "ready";
                        ProbeText.Foreground = (Brush)FindResource("TextSecondaryBrush");
                        SetResolutionInfo("Browser download", "Link captured from browser", ResolutionOutcome.Direct);
                    }
                }
                else
                {
                    _probe = null;
                    _resolvedUrl = null;
                    _resolutionOk = false;
                    SetResolutionError("Resolution failed", resolution.Diagnostic);
                    ProbeText.Text = "not resolved";
                    ProbeText.Foreground = (Brush)FindResource("ErrorTextBrush");
                }
                break;
        }
        UpdateResolutionButtons();
        UpdateAudioOnlyVisibility();
    }

    private static string DirectDetail(DownloadResolution resolution)
    {
        var parts = new List<string> { "Direct link" };
        if (resolution.ContentLength > 0)
            parts.Add(DescribeSize(resolution.ContentLength));
        if (!string.IsNullOrWhiteSpace(resolution.ContentType))
            parts.Add(resolution.ContentType.Split(';')[0]);
        return string.Join(" · ", parts);
    }

    private static string DescribeSize(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):F2} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):F1} MB",
        >= 1L << 10 => $"{bytes / (double)(1L << 10):F1} KB",
        _ => $"{bytes} B"
    };

    private static DownloadJournalData SynthesizeProbe(DownloadResolution resolution)
    {
        var length = resolution.ContentLength >= 0 ? resolution.ContentLength : 0;
        return new DownloadJournalData
        {
            Url = resolution.FinalUrl,
            TotalSize = length,
            AcceptRanges = resolution.AcceptRanges,
            FileName = resolution.FileName,
            StartedAt = DateTime.UtcNow,
            SavedAt = DateTime.UtcNow,
            Segments = Segmentation.PlanSegments(Math.Max(length, 1), resolution.AcceptRanges ? 8 : 1)
        };
    }

    private void PrefillNameFromResolution(DownloadResolution resolution)
    {
        var name = resolution.FileName;
        if (string.IsNullOrWhiteSpace(name))
        {
            name = DownloadManager.ExtractFileName(resolution.FinalUrl);
        }
        if (string.IsNullOrWhiteSpace(name)) return;
        _derivedName = name;
        if (_userTouchedName) return;
        _programmaticName = true;
        FileNameBox.Text = name;
        _programmaticName = false;
        var detected = DetectOrganizerCategory(name);
        if (!_categoryChanged)
        {
            _programmaticCategory = true;
            CategoryBox.SelectedItem = detected;
            _programmaticCategory = false;
            if (!DirEdited)
            {
                SetSaveDirSilently(DefaultDirFor(name, detected));
            }
        }
    }

    private void PopulateCandidates(IReadOnlyList<DownloadCandidate> candidates)
    {
        ResolutionTextPanel.Visibility = Visibility.Collapsed;
        CandidatesBox.ItemsSource = candidates.ToList();
        CandidatesBox.DisplayMemberPath = nameof(DownloadCandidate.Url);
        CandidatesBox.SelectedIndex = -1;
        CandidatesBox.Visibility = Visibility.Visible;
    }

    private string CurrentSaveDir()
        => string.IsNullOrWhiteSpace(_saveDir) ? CategorySaveDir((CategoryBox.SelectedItem as string) ?? "General") : _saveDir.Trim();

    private void SyncPrivateNotes()
    {
        MagnetPrivateNote.Visibility = _isMagnet && _magnetIsPrivate ? Visibility.Visible : Visibility.Collapsed;
        TorrentPrivateNote.Visibility = !_isMagnet && _magnetIsPrivate && _resolvedStreamType == "torrent" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshDeleteUnselectedState()
    {
        _suppressRemoveUnselectedHandler = true;
        try {
        var unselected = _magnetFiles
            .Where(f => !_magnetSelectedIndices.Contains(f.Index))
            .OrderBy(f => f.Index)
            .ToList();

        var torrentVisible = _isMagnet && _magnetFiles.Count > 0;
        if (_magnetIsPrivate)
        {
            MagnetPrivateNote.Visibility = torrentVisible ? Visibility.Visible : Visibility.Collapsed;
            TorrentPrivateNote.Visibility = !_isMagnet && _resolvedStreamType == "torrent" ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            MagnetPrivateNote.Visibility = Visibility.Collapsed;
            TorrentPrivateNote.Visibility = Visibility.Collapsed;
        }
        MagnetPieceNote.Visibility = torrentVisible ? Visibility.Visible : Visibility.Collapsed;

        if (!torrentVisible || unselected.Count == 0)
        {
            MagnetRemoveUnselectedCheck.IsChecked = false;
            MagnetRemoveUnselectedCheck.IsEnabled = false;
            MagnetRemoveUnselectedCheck.Visibility = Visibility.Collapsed;
            MagnetRemoveUnselectedStatus.Visibility = Visibility.Collapsed;
            _removeUnselectedArmed = false;
            return;
        }

        // aria2 names the torrent's root folder from the metadata's `name`.
        // If that name needs filesystem sanitization the Gannet effective root
        // and aria2's actual layout diverge — the guard cannot cover it, so
        // the option is not offered.
        var sanitized = _magnetRootFolder;
        var rawSafe = _magnetRawName.Length > 0 && _magnetRawName == sanitized;
        MagnetRemoveUnselectedCheck.Visibility = Visibility.Visible;
        MagnetRemoveUnselectedCheck.Content =
            $"Delete {unselected.Count} unselected file{(unselected.Count == 1 ? "" : "s")} ({DescribeSize(unselected.Sum(f => Math.Max(f.Length, 0)))}) when this torrent finishes";
        MagnetRemoveUnselectedCheck.IsEnabled = rawSafe;
        if (!rawSafe)
        {
            MagnetRemoveUnselectedCheck.IsChecked = false;
            _removeUnselectedArmed = false;
            MagnetRemoveUnselectedStatus.Text = "Not offered: this torrent's metadata name is not filesystem-safe.";
            MagnetRemoveUnselectedStatus.Foreground = (Brush)FindResource("AmberBrush");
            MagnetRemoveUnselectedStatus.Visibility = Visibility.Visible;
            return;
        }

        if (_removeUnselectedArmed)
        {
            var count = unselected.Count;
            MagnetRemoveUnselectedStatus.Text =
                $"Enabled for this torrent: when it finishes, Gannet will delete {count} unselected file{(count == 1 ? "" : "s")}.";
            MagnetRemoveUnselectedStatus.Visibility = Visibility.Visible;
        }
        else
        {
            MagnetRemoveUnselectedCheck.IsChecked = false;
            MagnetRemoveUnselectedStatus.Visibility = Visibility.Collapsed;
        }
        }
        finally { _suppressRemoveUnselectedHandler = false; }
    }

    private void OnMagnetRemoveUnselectedUnchecked(object sender, RoutedEventArgs e)
    {
        if (_suppressRemoveUnselectedHandler) return;
        _removeUnselectedArmed = false;
        MagnetRemoveUnselectedStatus.Visibility = Visibility.Collapsed;
    }

    private void OnMagnetRemoveUnselectedChecked(object sender, RoutedEventArgs e)
    {
        if (_suppressRemoveUnselectedHandler) return;
        var checkBox = (CheckBox)sender;

        // Guard before even offering the confirmation.
        var isMulti = _magnetFiles.Count > 1;
        var effectiveRoot = isMulti
            ? Path.Combine(CurrentSaveDir(), _magnetRootFolder)
            : CurrentSaveDir();
        var result = Gannet.Core.Engine.TorrentUnselectedFileGuard.Evaluate(
            effectiveRoot, _magnetFiles, _magnetSelectedIndices);
        if (!result.Ok)
        {
            _suppressRemoveUnselectedHandler = true;
            checkBox.IsChecked = false;
            _suppressRemoveUnselectedHandler = false;
            _removeUnselectedArmed = false;
            MagnetRemoveUnselectedStatus.Text = result.Diagnostic;
            MagnetRemoveUnselectedStatus.Visibility = Visibility.Visible;
            return;
        }

        var count = result.UnselectedCount;
        var sizeText = DescribeSize(result.UnselectedBytes);
        var answer = MessageBox.Show(this,
            Strings.Format("delete-unselected-files-confirm",
                Gannet.Core.Engine.TorrentWarningCopyHelper.FormatDeleteUnselectedFilesWarning(count, sizeText)),
            Strings.Get("delete-unselected-files-title"),
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning,
            MessageBoxResult.Cancel);
        if (answer != MessageBoxResult.OK)
        {
            _suppressRemoveUnselectedHandler = true;
            checkBox.IsChecked = false;
            _suppressRemoveUnselectedHandler = false;
            _removeUnselectedArmed = false;
            MagnetRemoveUnselectedStatus.Text = "Destructive option not enabled.";
            MagnetRemoveUnselectedStatus.Visibility = Visibility.Visible;
            return;
        }

        _removeUnselectedArmed = true;
        MagnetRemoveUnselectedStatus.Text = $"Enabled for this torrent: {count} file{(count == 1 ? "" : "s")} ({sizeText}) will be deleted when it completes.";
        MagnetRemoveUnselectedStatus.Visibility = Visibility.Visible;
    }

    private bool _magnetPreflightBlockShown;

    private Gannet.Core.Engine.SeedExistingValidationResult? _seedExistingValidation;
    private bool _seedExistingPreviewLoading;

    // ---- TASK 0.60 (Feature F19 / C4): seed existing files -----------------
    private TorrentPreviewResult? _seedExistingPreview;

    // Current payload preview for the seed-existing validation. Magnets
    // synthesize it from the resolved file list; .torrent HTTP links re-read
    // the descriptor once (cheap, cached) on demand.
    private TorrentPreviewResult? CurrentTorrentPayloadPreview()
    {
        if (_isMagnet)
        {
            if (_magnetFiles.Count == 0)
            {
                return null;
            }

            return new TorrentPreviewResult
            {
                Available = true,
                Name = _magnetRawName ?? "torrent",
                Files = _magnetFiles,
                TotalSize = _magnetFiles.Sum(f => Math.Max(0, f.Length)),
                MultiFile = _magnetFiles.Count > 1,
                Private = _magnetIsPrivate
            };
        }

        return _seedExistingPreview;
    }

    private void OnTorrentSeedExistingChanged(object sender, RoutedEventArgs e) => UpdateTorrentSeedExistingStatus();

    private async Task LoadSeedExistingPreviewAsync(string url)
    {
        try
        {
            _seedExistingPreview = await TorrentPreview.FetchAsync(ProbeClient(), url, TorrentPreview.MaxTorrentBytes).ConfigureAwait(false);
        }
        catch
        {
            _seedExistingPreview = new TorrentPreviewResult { Available = false, Error = "could not read the torrent metadata" };
        }
        finally
        {
            _seedExistingPreviewLoading = false;
        }

        _ = Dispatcher.BeginInvoke(new Action(UpdateTorrentSeedExistingStatus));
    }

    // Chat-faithful seed-existing status rendering. The panel only shows
    // for payload torrents (.torrent payload mode or resolved magnets).
    private void UpdateTorrentSeedExistingStatus()
    {
        if (TorrentSeedExistingPanel is null || TorrentSeedExistingFilesCheck is null || TorrentSeedExistingStatusText is null) return;
        if (_seedExistingUpdating) { UpdateResolutionButtons(); return; }
        _seedExistingUpdating = true;
        try
        {
            var isPayloadTorrent = string.Equals(_resolvedStreamType, "torrent", StringComparison.OrdinalIgnoreCase);
            TorrentSeedExistingPanel.Visibility = isPayloadTorrent ? Visibility.Visible : Visibility.Collapsed;
            if (!isPayloadTorrent)
            {
                if (TorrentSeedExistingFilesCheck.IsChecked == true)
                {
                    TorrentSeedExistingFilesCheck.IsChecked = false;
                }

                TorrentSeedExistingStatusText.Text = "";
                AutomationProperties.SetName(TorrentSeedExistingStatusText, "Seed existing files status");
                _seedExistingValidation = null;
                return;
            }

            var isChecked = TorrentSeedExistingFilesCheck.IsChecked == true;
            if (!isChecked)
            {
                TorrentSeedExistingStatusText.Text = "";
                AutomationProperties.SetName(TorrentSeedExistingStatusText, "Seed existing files status");
                TorrentSeedExistingStatusText.Foreground = (Brush)FindResource("TextSecondaryBrush");
                _seedExistingValidation = null;
                return;
            }

            var saveDir = _saveDir.Trim();
            var preview = CurrentTorrentPayloadPreview();
            if (preview is null)
            {
                if (!_isMagnet && _probeTarget is string url && !_seedExistingPreviewLoading)
                {
                    _seedExistingPreviewLoading = true;
                    TorrentSeedExistingStatusText.Text = "Reading the torrent metadata...";
                    AutomationProperties.SetName(TorrentSeedExistingStatusText, TorrentSeedExistingStatusText.Text);
                    _seedExistingValidation = null;
                    UpdateResolutionButtons();
                    _ = LoadSeedExistingPreviewAsync(url);
                    return;
                }

                TorrentSeedExistingStatusText.Text = "Fetching the torrent metadata...";
                AutomationProperties.SetName(TorrentSeedExistingStatusText, TorrentSeedExistingStatusText.Text);
                _seedExistingValidation = null;
                return;
            }

            IReadOnlyList<int>? selected = _isMagnet && _magnetSelectedIndices.Count > 0 ? _magnetSelectedIndices.ToList() : null;
            var result = Gannet.Core.Engine.TorrentSeedExistingService.ValidateExistingPayload(preview, saveDir, selected);
            _seedExistingValidation = result;
            string text;
            if (result.IsValid)
            {
                text = $"Found {result.MatchedFileCount}/{result.TotalFileCount} existing file(s) ({DescribeSize(result.MatchedBytes)}). Gannet will run check-integrity=true hash verification before seeding (bt-seed-unverified is never used).";
                TorrentSeedExistingStatusText.Foreground = (Brush)FindResource("EmeraldBrush");
            }
            else
            {
                text = result.ErrorMessage ?? "No matching payload files found.";
                TorrentSeedExistingStatusText.Foreground = (Brush)FindResource("ErrorTextBrush");
            }

            TorrentSeedExistingStatusText.Text = text;
            AutomationProperties.SetName(TorrentSeedExistingStatusText, text);
        }
        finally
        {
            _seedExistingUpdating = false;
        }

        UpdateResolutionButtons();
    }

    private bool _seedExistingUpdating;

    private void UpdateResolutionButtons()
    {
        var preflightError = _isMagnet ? MagnetPreflightError() : null;
        var magnetOk = !_isMagnet || preflightError is null;
        // TASK 0.60 (Feature F19 / C4): seed-existing validation blocks
        // Start (and Add Later) whenever the operator armed the flow but
        // the Save-to folder does not hold the expected bytes.
        var seedExistingBlock = TorrentSeedExistingFilesCheck?.IsChecked == true
            && string.Equals(_resolvedStreamType, "torrent", StringComparison.OrdinalIgnoreCase)
            && _seedExistingValidation is not { IsValid: true };
        StartButton.IsEnabled = _resolutionOk && magnetOk && !seedExistingBlock;
        LaterButton.IsEnabled = _resolutionOk && magnetOk && !seedExistingBlock;
        if (!_isMagnet || !_resolutionOk)
        {
            _magnetPreflightBlockShown = false;
            return;
        }
        if (preflightError is { } reason)
        {
            // D-024: a disabled Start must always explain itself. Surface the
            // preflight diagnostic in the summary, its tooltip and the inline
            // hint whenever it becomes non-null.
            MagnetSelectionSummary.Text = reason;
            MagnetSelectionSummary.ToolTip = reason;
            MagnetSelectionSummary.Foreground = (Brush)FindResource("ErrorTextBrush");
            SetInlineHint(reason);
            _magnetPreflightBlockShown = true;
            return;
        }
        if (_magnetPreflightBlockShown && _magnetFiles.Count > 0)
        {
            // The block cleared: put the truthful success surface back instead
            // of leaving a stale "Cannot start yet" message in place.
            _magnetPreflightBlockShown = false;
            var selected = _magnetFiles.Where(f => _magnetSelectedIndices.Contains(f.Index))
                .OrderBy(f => f.Index).ToList();
            if (selected.Count == 0) return;
            var total = selected.Sum(f => Math.Max(f.Length, 0));
            UpdateMagnetResolutionDetail();
            MagnetSelectionSummary.Text = selected.Count == 1
                ? $"Selected: {selected[0].Path} · {DescribeSize(selected[0].Length)}"
                : $"Selected: {selected.Count:N0} files · {DescribeSize(total)}";
            MagnetSelectionSummary.Foreground = (Brush)FindResource("TextSecondaryBrush");
            MagnetSelectionSummary.ToolTip = null;
        }
    }

    private void OnCandidateSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CandidatesBox.SelectedItem is not DownloadCandidate candidate) return;
        _resolvedUrl = candidate.Url;
        _resolutionOk = true;
        var length = candidate.ContentLength >= 0 ? candidate.ContentLength : 0;
        var probe = new DownloadJournalData
        {
            Url = candidate.Url,
            TotalSize = length,
            AcceptRanges = false,
            FileName = DownloadManager.ExtractFileName(candidate.Url),
            StartedAt = DateTime.UtcNow,
            SavedAt = DateTime.UtcNow,
            Segments = Segmentation.PlanSegments(Math.Max(length, 1), 1)
        };
        _probe = probe;
        _derivedName = probe.FileName ?? _derivedName;
        if (!_userTouchedName)
        {
            _programmaticName = true;
            FileNameBox.Text = _derivedName;
            _programmaticName = false;
        }
        ResolutionTextPanel.Visibility = Visibility.Visible;
        CandidatesBox.Visibility = Visibility.Collapsed;
        SetResolutionInfo("Candidate selected", $"→ {candidate.Url}", ResolutionOutcome.Direct);
        ProbeText.Text = length > 0 ? DescribeSize(length) : "candidate selected";
        ProbeText.Foreground = (Brush)FindResource("TextSecondaryBrush");
        UpdateResolutionButtons();
        UpdatePreviewState();
        TryStartEager();
    }

    private void OnRetryResolution(object sender, RoutedEventArgs e)
    {
        if (Uri.TryCreate(GetUrlBoxText(), UriKind.Absolute, out var uri) && IsSupportedUrl(uri))
        {
            if (string.Equals(_probeTarget, uri.AbsoluteUri, StringComparison.OrdinalIgnoreCase))
            {
                // Same URL: re-run with the current auth fields (a fresh
                // client is built so new credentials are honoured).
                BeginProbe();
                return;
            }
            if (TryDeriveFromUrl(GetUrlBoxText()))
            {
                BeginProbe();
            }
        }
    }

    private void OnDownloadPageAnyway(object sender, RoutedEventArgs e)
    {
        var raw = GetUrlBoxText()?.Trim() ?? "";
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri) || !IsSupportedUrl(uri))
        {
            SetResolutionError("Cannot queue the page", "Enter a valid http(s) or ftp URL.");
            return;
        }
        // Explicit operator override: queue the page itself, unverified.
        _resolvedUrl = uri.AbsoluteUri;
        _resolutionOk = true;
        _probe = null;
        ResolutionActions.Visibility = Visibility.Collapsed;
        SetResolutionInfo("Page will be downloaded",
            "The landing page itself (not the identified file) will be queued — verified explicitly.",
            ResolutionOutcome.Fallback);
        ProbeText.Text = "page (unverified)";
        ProbeText.Foreground = (Brush)FindResource("AmberBrush");
        UpdateResolutionButtons();
        UpdatePreviewState();
        TryStartEager();
    }

    private void OnCancelProbe(object sender, RoutedEventArgs e)
    {
        ++_probeTick;
        try { _magnetProbeCts?.Cancel(); } catch { }
        try { _probeCts.Cancel(); } catch { }
        SetResolutionError("Probe cancelled", "Probe was cancelled by user. Click 'Queue unverified' to download anyway, or Retry.");
        ResolutionActions.Visibility = Visibility.Visible;
        FallbackButton.Visibility = Visibility.Visible;
        RetryButton.Visibility = Visibility.Visible;
        CancelProbeButton.Visibility = Visibility.Collapsed;
        UpdateResolutionButtons();
    }

    private void OnPasteUrl(object sender, RoutedEventArgs e)
    {
        try
        {
            if (Clipboard.ContainsText())
            {
                var text = Clipboard.GetText()?.Trim();
                if (!string.IsNullOrWhiteSpace(text))
                {
                    UrlBox.Text = text;
                    if (_editableUrlTextBox is not null) _editableUrlTextBox.Text = text;
                    if (TryDeriveFromUrl(text))
                    {
                        BeginProbe();
                    }
                }
            }
        }
        catch { }
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        // The body scrolls, so the window can keep a stable, resizable height
        // instead of growing until a tall magnet form runs off a short monitor.
        // Cap the initial height to the current monitor's work area; the user
        // can still resize down to MinHeight and scroll the body.
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            var work = WindowWorkArea.WorkAreaDips(hwnd);
            var maxHeight = Math.Max(MinHeight, work.Height - 20);
            if (Height > maxHeight) Height = maxHeight;
        }
        RootLayout.UpdateLayout();
        // Clamp before first paint: the dialog must never appear partially
        // off-screen on a monitor edge or taskbar. Use the real window width;
        // a narrower value mis-centres the 620px dialog near a monitor edge.
        WindowWorkArea.ClampIntoView(this, RootLayout, double.IsNaN(Width) ? 620 : Width);
    }

    private void DescribeProbe(DownloadJournalData probe)
    {
        if (probe.TotalSize <= 0)
        {
            ProbeText.Text = "size unknown";
            ProbeText.ToolTip = null;
            ProbeText.Foreground = (Brush)FindResource("TextSecondaryBrush");
            return;
        }
        var size = DescribeSize(probe.TotalSize);
        ProbeText.Text = $"{size} ({(probe.AcceptRanges ? "resumable" : "no resume")})";
        ProbeText.ToolTip = null;
        ProbeText.Foreground = (Brush)FindResource("EmeraldBrush");
    }

    // ZIP-like types the reference offers a preview for: plain archives plus
    // the OPC/ODF containers, which share the same central-directory layout.
    private static readonly string[] ZipLikeExtensions =
        { ".zip", ".jar", ".docx", ".xlsx", ".pptx", ".odt", ".ods", ".apk", ".epub", ".xpi" };

    // A .ova is a plain TAR: the .ovf descriptor, manifests and disk images are
    // sequential members with no central directory.
    private static readonly string[] TarLikeExtensions = { ".tar", ".ova" };

    private const string TorrentExtension = ".torrent";

    private static bool IsSupportedUrl(Uri uri)
        => uri.Scheme is "http" or "https" or "ftp" or "magnet" or "ipfs" or "ipns" or "metalink" or "metalink4" or "blob";

    // Trailing '/' marks an FTP directory URL. A query or fragment does not
    // make the directory request different, and no guess is made for URLs
    // without the slash because a file and a directory would be impossible to
    // distinguish safely before the listing answers.
    private static bool IsFtpDirectoryUrl(Uri uri) =>
        string.Equals(uri.Scheme, "ftp", StringComparison.OrdinalIgnoreCase)
        && uri.AbsolutePath.EndsWith("/", StringComparison.Ordinal);

    private void UpdatePreviewState()
    {
        var badge = global::Gannet.Shell.FileTypeBadge.For(CurrentName());
        FileTypeBadgeText.Text = badge.Label;
        FileTypeBadge.ToolTip = badge.Tooltip;
        AutomationProperties.SetName(FileTypeBadge, $"File type: {badge.Label}");
        var inlineExt = Path.GetExtension(CurrentName()).ToLowerInvariant();
        var inlineAllowed = InlinePreview.IsSupported(inlineExt)
            && _probeTarget is { } inlineTarget
            && Uri.TryCreate(inlineTarget, UriKind.Absolute, out var inlineUri)
            && inlineUri.Scheme is "http" or "https"
            && _probe is { TotalSize: > 0 and <= InlinePreview.MaxBytes };
        var name = CurrentName();
        var ext = Path.GetExtension(name).ToLowerInvariant();
        var previewableTarget = _probeTarget is { } target
            && Uri.TryCreate(target, UriKind.Absolute, out var uri)
            && uri.Scheme is "http" or "https";
        if (ext == TorrentExtension)
        {
            // A .torrent is small and fetched with one capped GET, so Range
            // support is not required - only the http/https target and the
            // metadata size cap.
            PreviewButton.IsEnabled = TorrentPreview.IsPreviewable(
                previewableTarget, _probe?.TotalSize ?? -1);
            PreviewButton.Visibility = PreviewButton.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
            return;
        }
        if (TarLikeExtensions.Contains(ext))
        {
            PreviewButton.IsEnabled = previewableTarget && _probe is not null
                                      && TarPreview.IsPreviewable(true, _probe.AcceptRanges, _probe.TotalSize);
            PreviewButton.Visibility = PreviewButton.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
            return;
        }
        PreviewButton.IsEnabled = previewableTarget
                                  && _probe is { AcceptRanges: true, TotalSize: >= 22 }
                                  && ZipLikeExtensions.Contains(ext);
        if (inlineAllowed)
        {
            PreviewButton.IsEnabled = true;
            PreviewButton.Visibility = Visibility.Visible;
            return;
        }
        PreviewButton.Visibility = PreviewButton.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
    }

    private string CurrentName()
    {
        var name = FileNameBox.Text.Trim();
        return name.Length > 0 ? name : _derivedName;
    }

    private async void OnPreview(object sender, RoutedEventArgs e)
    {
        if (_probe is null || _probeTarget is null) return;
        var ext = Path.GetExtension(CurrentName()).ToLowerInvariant();
        var isTorrent = ext == TorrentExtension;
        var isTar = TarLikeExtensions.Contains(ext);
        PreviewButton.IsEnabled = false;
        PreviewButton.Content = "Previewing...";
        try
        {
            if (isTorrent)
            {
                var torrent = await TorrentPreview.FetchAsync(ProbeClient(), _probeTarget,
                    _probe.TotalSize, _probeCts.Token);
                if (torrent.Available)
                {
                    new TorrentPreviewDialog(CurrentName(), torrent) { Owner = this }.ShowDialog();
                }
                else
                {
                    ProbeText.Text += " - preview unavailable";
                    ProbeText.ToolTip = torrent.Error;
                }
            }
            else if (isTar)
            {
                var tar = await TarPreview.FetchAsync(ProbeClient(), _probeTarget, _probe.TotalSize, _probeCts.Token);
                if (tar.Available)
                {
                    new ZipPreviewDialog(CurrentName(), tar) { Owner = this }.ShowDialog();
                }
                else
                {
                    ProbeText.Text += " - preview unavailable";
                    ProbeText.ToolTip = tar.Error;
                }
            }
            else if (InlinePreview.IsSupported(ext))
            {
                var inline = await InlinePreview.FetchAsync(ProbeClient(), _probeTarget, CurrentName(), _probe.TotalSize, _probeCts.Token);
                if (inline.Available) new InlinePreviewDialog(CurrentName(), inline) { Owner = this }.ShowDialog();
                else { ProbeText.Text += " - preview unavailable"; ProbeText.ToolTip = inline.Error; }
            }
            else
            {
                var result = await ZipPreview.FetchAsync(ProbeClient(), _probeTarget, _probe.TotalSize, _probeCts.Token);
                if (result.Available)
                {
                    new ZipPreviewDialog(CurrentName(), result) { Owner = this }.ShowDialog();
                }
                else
                {
                    ProbeText.Text += " - preview unavailable";
                    ProbeText.ToolTip = result.Error;
                }
            }
        }
        catch (Exception ex)
        {
            ProbeText.ToolTip = ex.Message;
        }
        finally
        {
            PreviewButton.Content = "_Preview";
            UpdatePreviewState();
        }
    }

    // Headless preview: parse the same metadata the Preview button uses,
    // record the result for the smoke report, then close as Cancel so no
    // download row is created.
    private async System.Threading.Tasks.Task RunSmokePreviewAsync()
    {
        if (_probe is null || _probeTarget is null || !PreviewButton.IsEnabled)
        {
            SmokeZipResult = null;
            SmokeTorrentResult = null;
            DialogResult = false;
            return;
        }
        var isTorrent = Path.GetExtension(CurrentName())
            .Equals(TorrentExtension, StringComparison.OrdinalIgnoreCase);
        if (isTorrent)
        {
            try
            {
                SmokeTorrentResult = await TorrentPreview.FetchAsync(ProbeClient(), _probeTarget, _probe.TotalSize);
            }
            catch (Exception ex)
            {
                SmokeTorrentResult = new TorrentPreviewResult { Available = false, Error = ex.Message };
            }
            DialogResult = false;
            return;
        }
        try
        {
            SmokeZipResult = TarLikeExtensions.Contains(Path.GetExtension(CurrentName()).ToLowerInvariant())
                ? null
                : await ZipPreview.FetchAsync(ProbeClient(), _probeTarget, _probe.TotalSize);
        }
        catch (Exception ex)
        {
            SmokeZipResult = new ZipPreviewResult { Available = false, Error = ex.Message };
        }
        DialogResult = false;
    }

    private void OnStart(object sender, RoutedEventArgs e)
    {
        CloseWithMode(true);
    }

    // Add Later: the dialog closes like Start but the composed row joins its
    // lane without opening the limiter — deferred start.
    private void OnLater(object sender, RoutedEventArgs e)
    {
        CloseWithMode(false);
    }

    private void SetInlineHint(string detail)
    {
        ResolutionStateText.Text = "Cannot start yet";
        ResolutionStateText.Foreground = (Brush)FindResource("AmberBrush");
        ResolutionDetailText.Text = detail;
        ResolutionDetailText.ToolTip = detail;
        ResolutionTextPanel.Visibility = Visibility.Visible;
        CandidatesBox.Visibility = Visibility.Collapsed;
    }

    private void CloseWithMode(bool startNow)
    {
        // TASK 0.60 (Feature F19 / C4): defense in depth. When the operator
        // armed the seed-existing flow, Start/Add Later are refused unless
        // the Save-to folder provably holds the expected payload bytes.
        if (TorrentSeedExistingFilesCheck?.IsChecked == true
            && string.Equals(_resolvedStreamType, "torrent", StringComparison.OrdinalIgnoreCase))
        {
            var preview = CurrentTorrentPayloadPreview();
            var saveDir = _saveDir.Trim();
            var selected = _isMagnet && _magnetSelectedIndices.Count > 0 ? _magnetSelectedIndices.ToList() : null;
            var result = preview is null
                ? null
                : Gannet.Core.Engine.TorrentSeedExistingService.ValidateExistingPayload(preview, saveDir, selected);
            if (result is not { IsValid: true })
            {
                var text = result?.ErrorMessage ?? "Fetching the torrent metadata...";
                TorrentSeedExistingStatusText.Text = text;
                AutomationProperties.SetName(TorrentSeedExistingStatusText, text);
                TorrentSeedExistingStatusText.Foreground = (Brush)FindResource("ErrorTextBrush");
                SetInlineHint(text);
                UpdateResolutionButtons();
                return;
            }

            _seedExistingValidation = result;
        }

        var rawUrl = GetUrlBoxText()?.Trim() ?? "";
        if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri)
            || !IsSupportedUrl(uri))
        {
            SetInlineHint("Enter a valid http(s) or ftp URL before starting.");
            return;
        }
        if (!TryGetFreshUrl(out _))
        {
            // The user pasted/typed a different URL without tabbing away or
            // pressing Refresh. Never act on the stale probe: resolve the new
            // URL now and require one more Start click.
            var started = TryDeriveFromUrl(rawUrl);
            if (started) BeginProbe();
            SetInlineHint(started
                ? "URL changed — Gannet is re-resolving the new link. Review the refreshed file list, then press Start again."
                : "URL changed — enter a valid link or press Refresh before starting.");
            return;
        }
        if (!_resolutionOk)
        {
            SetInlineHint("Gannet has not verified this URL yet — resolve it (or pick a candidate / “Page anyway”) first.");
            return;
        }
        if (_isMagnet && MagnetPreflightError() is { } preflightError)
        {
            MagnetSelectionSummary.Text = preflightError;
            MagnetSelectionSummary.ToolTip = preflightError;
            MagnetSelectionSummary.Foreground = (Brush)FindResource("ErrorTextBrush");
            ProbeText.Text = "preflight blocked";
            ProbeText.Foreground = (Brush)FindResource("ErrorTextBrush");
            StartButton.IsEnabled = false;
            LaterButton.IsEnabled = false;
            SetInlineHint(preflightError);
            return;
        }
        var finalUrl = _resolvedUrl ?? uri.AbsoluteUri;
        if (string.IsNullOrWhiteSpace(_derivedName))
        {
            _derivedName = DownloadManager.ExtractFileName(finalUrl);
        }
        if (string.IsNullOrWhiteSpace(FileNameBox.Text))
        {
            FileNameBox.Text = _derivedName;
        }
        // Only prefill for a URL the dialog has not processed yet; a user
        // who deliberately unchecked server login keeps it unchecked.
        if (!string.Equals(_probeTarget, uri.AbsoluteUri, StringComparison.OrdinalIgnoreCase))
        {
            PrefillSavedLogin(uri);
        }

        if (!string.IsNullOrWhiteSpace(FileNameBox.Text))
        {
            _startNow = startNow;
            SetDialogResultSafe(true);
            return;
        }
        SetInlineHint("Enter a file name before starting.");
    }

    public bool TryGetResult(out Result result)
    {
        var original = GetUrlBoxText().Trim();
        if (!IsDialogAccepted
            || !_resolutionOk
            || _isMagnet && MagnetPreflightError() is not null
            || !TryGetFreshUrl(out var uri))
        {
            result = null!;
            return false;
        }
        var isBrowserStreamPreset = _isBrowserStream && IsPresetBrowserHandledUrl(original);
        var finalUrl = isBrowserStreamPreset ? (_bridgeUrl ?? _resolvedUrl ?? original) : (_resolvedUrl ?? original);
        var name = FileNameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name)) name = _derivedName;
        var category = (CategoryBox.SelectedItem as string) ?? "General";
        var connections = ConnectionsBox.SelectedItem is int c ? c : _settings.DefaultConnections;
        var dir = string.IsNullOrWhiteSpace(_saveDir)
            ? CategorySaveDir(category)
            : _saveDir.Trim();
        var description = string.IsNullOrWhiteSpace(DescriptionBox.Text) ? null : DescriptionBox.Text.Trim();
        var queue = (QueueBox.SelectedValue as string)
            ?? (QueueBox.SelectedItem as QueueLaneOption)?.Key
            ?? QueueNames.MainQueueKey;
        var (finalUser, finalPass) = UseAuth
            ? _settings.ResolveLoginForUrl(uri.AbsoluteUri, AuthUserBox.Text.Trim(), AuthPassBox.Password)
            : ("", "");
        var sourceUrl = string.Equals(finalUrl, original, StringComparison.OrdinalIgnoreCase) ? "" : original;
        int? payloadIndex = null;
        int[]? torrentFileSelection = null;
        List<TorrentFileInfo>? torrentSelectedFiles = null;
        List<TorrentFileInfo>? torrentAllFiles = null;
        long torrentExpectedBytes = isBrowserStreamPreset && _capture is { FileSize: > 0 } ? _capture.FileSize : -1;
        // Both the magnet path (_magnetIsPrivate = preview.Private) and the
        // direct .torrent path (_magnetIsPrivate = resolution.IsPrivateTorrent,
        // threaded from the parsed metainfo private=i1e) set this flag. The
        // previous _isMagnet && _magnetIsPrivate gate silently dropped the
        // flag for direct .torrent rows, leaving private payloads without the
        // DHT/PEX/LPD and injected-tracker protections at engine time.
        bool isPrivateTorrent = _magnetIsPrivate;
        bool removeUnselectedFiles = false;
        if (_resolvedStreamType == "torrent")
        {
            if (_isMagnet)
            {
                var selected = _magnetFiles.Where(f => _magnetSelectedIndices.Contains(f.Index))
                    .OrderBy(f => f.Index).ToList();
                if (selected.Count > 0)
                {
                    // aria2 gets the exact 1-based indices. One picked file
                    // also gets PayloadIndex so --index-out can rename it to
                    // the file name field; several picked files are laid out
                    // under the torrent root folder by aria2.
                    payloadIndex = selected.Count == 1 ? selected[0].Index : null;
                    torrentFileSelection = selected.Select(f => f.Index).ToArray();
                    torrentExpectedBytes = selected.Sum(f => Math.Max(f.Length, 0));
                    torrentSelectedFiles = selected.Select(f => new TorrentFileInfo
                    {
                        Index = f.Index,
                        Path = f.Path,
                        Length = f.Length
                    }).ToList();
                    torrentAllFiles = _magnetFiles.OrderBy(f => f.Index)
                        .Select(f => new TorrentFileInfo { Index = f.Index, Path = f.Path, Length = f.Length })
                        .ToList();
                    removeUnselectedFiles = _removeUnselectedArmed;
                }
            }
            else
            {
                payloadIndex = _torrentPayloadIndex > 0 ? _torrentPayloadIndex : null;
            }
        }
        IReadOnlyList<MegaBatchFile>? megaBatchFiles = null;
        if (_isMegaFolder && _megaCandidates.Count > 0)
        {
            var picked = _magnetFiles.Where(f => _magnetSelectedIndices.Contains(f.Index))
                .OrderBy(f => f.Index)
                .Select(f => _megaCandidates[f.Index - 1])
                .ToList();
            if (picked.Count > 0)
            {
                torrentExpectedBytes = picked.Sum(c => Math.Max(c.ContentLength, 0L));
                if (_resolvedStreamType == "mega-folder")
                {
                    name = string.IsNullOrWhiteSpace(_megaRootName) ? "MEGA" : _megaRootName;
                    megaBatchFiles = picked.Select(c => new MegaBatchFile(c.Url, c.AnchorText, c.ContentLength, c.ContentType)).ToList();
                }
            }
        }
        result = new Result(finalUrl, category, dir, connections, description, name,
            finalUser, finalPass, UseAuth && SaveLoginCheck.IsChecked == true, queue,
            _browserReferrer, _browserCookies, EffectiveUserAgent, sourceUrl,
            _resolvedStreamType,
            payloadIndex,
            _probeContentType,
            torrentFileSelection,
            torrentExpectedBytes,
            torrentSelectedFiles,
            isPrivateTorrent,
            removeUnselectedFiles,
            torrentAllFiles,
            _isMagnet && _magnetRootFolder.Length > 0 ? _magnetRootFolder : null,
            TorrentSeedExistingFilesCheck?.IsChecked == true,
            _seedExistingValidation is { IsValid: true } ? _seedExistingValidation.TargetPath : null,
            AudioOnlyCheck?.IsChecked == true,
            _metalinkMirrors,
            _metalinkSha256,
            megaBatchFiles);
        return true;
    }

    private string _previousExtensionBeforeAudioOnly = "";
    private string _previousCategoryBeforeAudioOnly = "";
    private string _previousSaveDirBeforeAudioOnly = "";

    private void OnAudioOnlyChecked(object sender, RoutedEventArgs e)
    {
        var fn = FileNameBox.Text?.Trim() ?? "";
        if (!string.IsNullOrEmpty(fn))
        {
            var ext = Path.GetExtension(fn);
            if (string.Equals(ext, ".mp4", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ext, ".mkv", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ext, ".webm", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ext, ".ts", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ext, ".avi", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ext, ".mov", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ext, ".flv", StringComparison.OrdinalIgnoreCase))
            {
                _previousExtensionBeforeAudioOnly = ext;
                FileNameBox.Text = Path.ChangeExtension(fn, ".m4a");
            }
        }

        _previousCategoryBeforeAudioOnly = (CategoryBox.SelectedItem as string) ?? "General";
        _previousSaveDirBeforeAudioOnly = _saveDir;

        _programmaticCategory = true;
        CategoryBox.SelectedItem = Gannet.Core.Organization.DownloadOrganizer.Audio;
        _programmaticCategory = false;

        var audioDir = CategorySaveDir(Gannet.Core.Organization.DownloadOrganizer.Audio);
        SetSaveDirSilently(audioDir);
    }

    private void OnAudioOnlyUnchecked(object sender, RoutedEventArgs e)
    {
        var fn = FileNameBox.Text?.Trim() ?? "";
        if (!string.IsNullOrEmpty(fn) && !string.IsNullOrEmpty(_previousExtensionBeforeAudioOnly))
        {
            var ext = Path.GetExtension(fn);
            if (string.Equals(ext, ".m4a", StringComparison.OrdinalIgnoreCase) || string.Equals(ext, ".mp3", StringComparison.OrdinalIgnoreCase))
            {
                FileNameBox.Text = Path.ChangeExtension(fn, _previousExtensionBeforeAudioOnly);
            }
        }

        if (!string.IsNullOrEmpty(_previousCategoryBeforeAudioOnly))
        {
            _programmaticCategory = true;
            CategoryBox.SelectedItem = _previousCategoryBeforeAudioOnly;
            _programmaticCategory = false;
        }

        if (!string.IsNullOrEmpty(_previousSaveDirBeforeAudioOnly))
        {
            SetSaveDirSilently(_previousSaveDirBeforeAudioOnly);
        }
        else
        {
            var cat = (CategoryBox.SelectedItem as string) ?? "General";
            SetSaveDirSilently(CategorySaveDir(cat));
        }
    }

    private void UpdateAudioOnlyVisibility()
    {
        if (AudioOnlyBorder is null) return;

        var url = _probeTarget ?? _resolvedUrl ?? "";
        var isStreaming = Gannet.Core.Engine.StreamingUrlHelper.IsStreamingPlatformUrl(url)
            || Gannet.Core.Engine.StreamingUrlHelper.IsYouTubeWatchUrl(url)
            || string.Equals(_resolvedStreamType, "dash", StringComparison.OrdinalIgnoreCase)
            || string.Equals(_resolvedStreamType, "hls", StringComparison.OrdinalIgnoreCase);

        var fileName = FileNameBox?.Text?.Trim();
        if (string.IsNullOrEmpty(fileName)) fileName = _derivedName;
        var ext = Path.GetExtension(fileName).ToLowerInvariant();

        var isVideoExtension = ext is ".mp4" or ".mkv" or ".webm" or ".ts" or ".avi" or ".mov" or ".flv" or ".wmv" or ".m4v" or ".3gp";
        var isAudioExtension = ext is ".m4a" or ".mp3" or ".aac" or ".flac" or ".wav" or ".ogg" or ".opus";

        var isVideoContentType = _probeContentType?.StartsWith("video/", StringComparison.OrdinalIgnoreCase) == true;

        var isVideoCategory = string.Equals(CategoryBox?.SelectedItem as string, "Videos", StringComparison.OrdinalIgnoreCase)
            || string.Equals(CategoryBox?.SelectedItem as string, "Video", StringComparison.OrdinalIgnoreCase);

        // Explicitly exclude non-media documents, images, and archives from audio conversion
        var isKnownNonMedia = ext is ".pdf" or ".doc" or ".docx" or ".xls" or ".xlsx" or ".ppt" or ".pptx" or ".txt"
            or ".zip" or ".rar" or ".7z" or ".tar" or ".gz" or ".iso" or ".exe" or ".msi" or ".apk"
            or ".jpg" or ".jpeg" or ".png" or ".gif" or ".webp" or ".svg";

        // Show only for media that can actually be converted or extracted to MP3/audio
        var canConvertToMp3 = !isKnownNonMedia && (isVideoExtension || isVideoContentType || (isStreaming && (string.IsNullOrEmpty(ext) || isVideoExtension || isAudioExtension)) || (isVideoCategory && isVideoExtension));

        if (canConvertToMp3)
        {
            AudioOnlyBorder.Visibility = Visibility.Visible;
        }
        else
        {
            if (AudioOnlyCheck?.IsChecked == true)
            {
                AudioOnlyCheck.IsChecked = false;
            }
            AudioOnlyBorder.Visibility = Visibility.Collapsed;
        }
    }
}




