using System.Text.RegularExpressions;
using System.Windows.Automation;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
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

    public enum ScheduleSelection { None, StartAt, Queue }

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
        IReadOnlyList<MegaBatchFile>? MegaBatchFiles = null,
        string DestinationAction = "rename",
        bool DuplicateAcknowledged = false,
        FileInfoDialog.ScheduleSelection Schedule = ScheduleSelection.None,
        DateTime? ScheduledStartUtc = null);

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
        if (MagnetPieceNote is not null) MagnetPieceNote.Visibility = Visibility.Collapsed;
        if (MagnetElapsedText is not null) MagnetElapsedText.Text = "00:00";
        if (MagnetPeersCount is not null) MagnetPeersCount.Text = "0";
        if (MagnetSeedersCount is not null) MagnetSeedersCount.Text = "0";
        if (MagnetNetworkStatus is not null) MagnetNetworkStatus.Text = _settings.Torrents.EnableDht ? Strings.Get("dht-trackers") : Strings.Get("trackers-only");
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
            ResolutionBorder.Visibility = Visibility.Visible;
            _resolutionFailed = true;
            SetResolutionInfo("Magnet metadata timed out", "No response after 300 seconds from the swarm.", ResolutionOutcome.Blocked);
            ResolutionActions.Visibility = Visibility.Collapsed;
            RetryButton.Visibility = Visibility.Collapsed;
            KeepWaitingButton.Visibility = Visibility.Collapsed;
            ProbeText.Text = "magnet · timed out";
            ProbeText.Foreground = (Brush)FindResource("ErrorTextBrush");
            UpdateResolutionButtons();
            return;
        }
        if (elapsed >= TimeSpan.FromSeconds(30))
        {
            MagnetFilesHint.Text = $"Fetching file list ({elapsed.TotalSeconds:0}s elapsed) — more swarm peers may be needed.";
            MagnetSelectionSummary.Text = "Waiting for swarm metadata. You can cancel the probe or queue unverified.";
            ResolutionBorder.Visibility = Visibility.Visible;
            SetResolutionInfo("Magnet link", "Fetching file list from peers…", ResolutionOutcome.Direct);
            ResolutionActions.Visibility = Visibility.Visible;
            RetryButton.Visibility = Visibility.Collapsed;
            KeepWaitingButton.Visibility = Visibility.Visible;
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
    private enum PrimaryState { NoUrl, Checking, Ready, Failed, LoginNeeded, NoDiskSpace }

    private bool _resolutionOk;
    private bool _authRequired;
    private bool _resolutionFailed;
    private string? _errorDetailFull;
    private bool _errorDetailExpanded;
    private Exception? _lastProbeError;
    private Storyboard? _metadataSpinnerStoryboard;
    private bool _metadataSpinnerRunning;
    private bool _startMenuOffsetPending;
    private bool _fileNameValid;
    private bool _nameHintArmed;
    private bool _targetExists;
    private bool _freeSpaceBlocked;
    private bool _allowUnresolvedStart;
    private string? _folderValidForDir;
    private bool _folderValid;
    private enum NoticeMode { None, DuplicateUnfinished, DuplicateFinished, FileExistsOnly }
    private NoticeMode _noticeMode = NoticeMode.None;
    private DownloadRow? _duplicateRow;
    internal Func<string, DownloadRow?>? DuplicateHook;
    internal Action<DownloadRow>? DuplicateResumeHook;
    internal Action<DownloadRow>? DuplicateOpenHook;
    internal Action<DownloadRow>? DuplicateOpenFileHook { get; set; }
    private bool _categoryChanged;
    private bool _programmaticCategory;
    private string _saveDir = "";
    private bool _dirEdited;
    private bool DirEdited => _dirEdited;
    private bool _settingSaveDirProgrammatically;
    private bool _updatingAlwaysUseCheck;
    private bool _suppressMoreOptionsSave;
    private bool _isProbing;
    private bool _metadataChecked;
    private bool _urlEditing;
    private bool _clampingIntoView;
    private bool _initialFocusDone;
    private TextBox? _editableSaveDirTextBox;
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
        if (_schedulePanelOpen && e.Key == Key.Escape)
        {
            e.Handled = true;
            CloseSchedulePanel();
            return;
        }
        if (e.Key == Key.Enter && FocusManager.GetFocusedElement(this) == ExistsReplaceOption)
        {
            e.Handled = true;
            StartButton.Focus();
            return;
        }
        if (IsStandaloneModeless && e.Key == System.Windows.Input.Key.Escape)
        {
            e.Handled = true;
            RequestCancel();
            return;
        }
        if (Keyboard.Modifiers == ModifierKeys.Alt)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            switch (key)
            {
                case Key.D:
                    if (StartButton.IsEnabled)
                    {
                        e.Handled = true;
                        OnStart(StartButton, new RoutedEventArgs());
                    }
                    break;
                case Key.L:
                    if (AddToQueueMenuItem is { IsEnabled: true })
                    {
                        e.Handled = true;
                        OnLater(AddToQueueMenuItem, new RoutedEventArgs());
                    }
                    break;
                case Key.M:
                    e.Handled = true;
                    MoreOptionsExpander.IsExpanded = !MoreOptionsExpander.IsExpanded;
                    break;
            }
        }
    }

    private void OnExistsReplacePreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            StartButton.Focus();
        }
    }

    private void OnSignInFieldPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            OnSignInPrimary();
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
        StartButton.Content = Strings.GetOr("download", "Download");
        FallbackMenuItem.Header = Strings.GetOr("add-to-queue-anyway", "Add to queue anyway");
        SignInUserBox.PreviewKeyDown += OnSignInFieldPreviewKeyDown;
        SignInPassBox.PreviewKeyDown += OnSignInFieldPreviewKeyDown;
        ExistsReplaceOption.PreviewKeyDown += OnExistsReplacePreviewKeyDown;
        ExeWarningText.Text = Strings.GetOr("exe-warning", "This file is an executable or script. Only download it if you trust the source.");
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
        ConnectionsBox.ItemsSource = new object[] { "Auto", 1, 2, 4, 8, 16, 24, 32 };
        ConnectionsBox.SelectedItem = "Auto";
        var initialCategory = CategoryTaxonomy.General.Name;
        SetSaveDirSilently(CategorySaveDir(initialCategory));
        _suppressMoreOptionsSave = true;
        MoreOptionsExpander.IsExpanded = string.IsNullOrWhiteSpace(presetUrl) || settings.FileInfoMoreOptionsExpanded;
        _suppressMoreOptionsSave = false;
        ChecksumLabel?.SetResourceReference(TextBlock.TextProperty, "loc.checksum-sha256");
        FileNameBox.TextChanged += (_, _) =>
        {
            _derivedName = FileNameBox.Text;
            FileNameBox.ToolTip = string.IsNullOrWhiteSpace(FileNameBox.Text) ? null : FileNameBox.Text;
            _userTouchedName = !_programmaticName;
            if (!_programmaticName)
            {
                _nameHintArmed = true;
            }
            UpdatePreviewState();
            UpdateMetadataLine();
            RefreshNameValidation();
            RefreshExeWarning();
            RefreshExistsChoice();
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
            UpdateAlwaysUseCategoryFolderState(syncCheck: true);
            UpdateAudioOnlyVisibility();
        };
        _programmaticCategory = true;
        CategoryBox.SelectedItem = CategoryTaxonomy.General.Name;
        _programmaticCategory = false;
        UpdateAlwaysUseCategoryFolderState();
        SaveDirBox.Loaded += (_, _) =>
        {
            _editableSaveDirTextBox = SaveDirBox.Template.FindName("PART_EditableTextBox", SaveDirBox) as TextBox;
            if (_editableSaveDirTextBox is not null)
            {
                _editableSaveDirTextBox.TextChanged += OnSaveDirBoxTextChanged;
            }
            RefreshSaveDirElidedText();
        };
        SaveDirBox.SizeChanged += (_, _) => RefreshSaveDirElidedText();
        SaveDirBox.AddHandler(TextBoxBase.TextChangedEvent,
            new TextChangedEventHandler(OnSaveDirBoxTextChanged), handledEventsToo: true);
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
        SizeChanged += OnWindowSizeChanged;
        RefreshUrlEntryVisibility();
        RefreshAlwaysUseVisibility();
        RefreshNameValidation();
        RefreshExeWarning();
        RefreshExistsChoice();
        UpdateResolutionButtons();
    }

    // Resolve a long-enough URL automatically after the user pauses typing or
    // pasting. Focus-out and Refresh still work exactly as before.
    private readonly DispatcherTimer _urlChangeDebounce = new() { Interval = TimeSpan.FromMilliseconds(800) };
    private readonly DispatcherTimer _urlPoll = new() { Interval = TimeSpan.FromMilliseconds(750) };
    private string _lastUrlText = "";
    private TextBox? _editableUrlTextBox;

    private string CategorySaveDir(string categoryName)
    {
        if (_settings.CategoryFolderOverrides is { } overrides
            && overrides.TryGetValue(categoryName, out var customDir)
            && !string.IsNullOrWhiteSpace(customDir)
            && Path.IsPathRooted(customDir.Trim()))
        {
            return customDir.Trim();
        }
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

    private string GetSaveDirBoxText()
        => (_editableSaveDirTextBox?.Text ?? SaveDirBox?.Text ?? "").Trim();

    private void RefreshSaveDirItems(string? currentDir)
    {
        if (SaveDirBox is null) return;
        var items = new List<string>();
        if (!string.IsNullOrWhiteSpace(currentDir))
            items.Add(currentDir.Trim());
        if (_settings.RecentSaveFolders is { Count: > 0 })
        {
            foreach (var recent in _settings.RecentSaveFolders)
            {
                if (string.IsNullOrWhiteSpace(recent)) continue;
                var trimmed = recent.Trim();
                if (!items.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
                    items.Add(trimmed);
            }
        }
        var existing = SaveDirBox.ItemsSource as IReadOnlyList<string>;
        if (existing is null || !existing.SequenceEqual(items, StringComparer.Ordinal))
        {
            SaveDirBox.ItemsSource = items;
        }
    }

    internal static string MiddleElide(string? path, int maxChars = 46)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        if (maxChars <= 1) return path[..Math.Min(path.Length, Math.Max(0, maxChars))];
        return MiddleElideByWidth(path, maxChars, static s => s.Length);
    }

    internal static string MiddleElideByWidth(string? path, double availWidth, Func<string, double> measure)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        if (availWidth <= 0) return "…";
        if (measure(path) <= availWidth) return path;

        var lo = 0;
        var hi = path.Length - 1;
        var best = "…";
        while (lo <= hi)
        {
            var k = lo + (hi - lo) / 2;
            var head = (k + 1) / 2;
            var tail = k - head;
            var candidate = string.Concat(path.AsSpan(0, head), "…", path.AsSpan(path.Length - tail, tail));
            if (measure(candidate) <= availWidth)
            {
                best = candidate;
                lo = k + 1;
            }
            else
            {
                hi = k - 1;
            }
        }
        return best;
    }

    private string ComputeElidedSaveDir(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        if (SaveDirBox is null || SaveDirElidedText is null || SaveDirBox.ActualWidth <= 0)
            return MiddleElide(path);
        var margin = SaveDirElidedText.Margin;
        var availWidth = SaveDirBox.ActualWidth - margin.Left - margin.Right - 6.0;
        try
        {
            var typeface = new Typeface(
                SaveDirElidedText.FontFamily,
                SaveDirElidedText.FontStyle,
                SaveDirElidedText.FontWeight,
                SaveDirElidedText.FontStretch);
            var fontSize = SaveDirElidedText.FontSize > 0 ? SaveDirElidedText.FontSize : 12.5;
            var pixelsPerDip = VisualTreeHelper.GetDpi(SaveDirElidedText).PixelsPerDip;
            if (pixelsPerDip <= 0) pixelsPerDip = 1.0;
            var formattingMode = TextOptions.GetTextFormattingMode(SaveDirElidedText);
            return MiddleElideByWidth(path, availWidth, text =>
            {
                var ft = new FormattedText(
                    text,
                    System.Globalization.CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight,
                    typeface,
                    fontSize,
                    Brushes.Black,
                    null,
                    formattingMode,
                    pixelsPerDip);
                return ft.WidthIncludingTrailingWhitespace;
            });
        }
        catch
        {
            return MiddleElide(path);
        }
    }

    private void RefreshSaveDirElidedText()
    {
        if (SaveDirBox is null || SaveDirElidedText is null) return;
        var focused = SaveDirBox.IsKeyboardFocusWithin;
        var elided = ComputeElidedSaveDir(_saveDir);
        var showElided = !focused && !string.IsNullOrWhiteSpace(_saveDir)
            && !string.Equals(elided, _saveDir, StringComparison.Ordinal);
        SaveDirElidedText.Text = showElided ? elided : "";
        SaveDirElidedText.Visibility = showElided ? Visibility.Visible : Visibility.Collapsed;
        if (_editableSaveDirTextBox is not null)
        {
            _editableSaveDirTextBox.Opacity = showElided ? 0.0 : 1.0;
        }
    }

    private void OnSaveDirGotFocus(object sender, RoutedEventArgs e)
    {
        if (SaveDirElidedText is not null) SaveDirElidedText.Visibility = Visibility.Collapsed;
        if (_editableSaveDirTextBox is not null) _editableSaveDirTextBox.Opacity = 1.0;
    }

    private void OnSaveDirLostFocus(object sender, RoutedEventArgs e)
    {
        RefreshSaveDirElidedText();
    }

    private void RefreshAlwaysUseVisibility()
    {
        if (AlwaysUseCategoryFolderCheck is null) return;
        AlwaysUseCategoryFolderCheck.Visibility = _dirEdited ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetSaveDirSilently(string dir)
    {
        _saveDir = dir ?? "";
        if (SaveDirBox is not null)
        {
            _settingSaveDirProgrammatically = true;
            try
            {
                RefreshSaveDirItems(_saveDir);
                SaveDirBox.Text = _saveDir;
                if (_editableSaveDirTextBox is not null)
                    _editableSaveDirTextBox.Text = _saveDir;
                SaveDirBox.ToolTip = string.IsNullOrWhiteSpace(_saveDir) ? null : _saveDir;
            }
            finally
            {
                _settingSaveDirProgrammatically = false;
            }
        }
        RefreshSaveDirElidedText();
        UpdateFreeSpaceText();
        RefreshExistsChoice();
        UpdateAlwaysUseCategoryFolderState(syncCheck: !_dirEdited);
        if (IsLoaded)
        {
            UpdateTorrentSeedExistingStatus();
            UpdateResolutionButtons();
        }
    }

    private void OnSaveDirBoxTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_settingSaveDirProgrammatically) return;
        var text = GetSaveDirBoxText();
        if (string.Equals(text, _saveDir, StringComparison.Ordinal)) return;
        _saveDir = text;
        _dirEdited = true;
        RefreshAlwaysUseVisibility();
        RefreshSaveDirElidedText();
        SaveDirBox.ToolTip = string.IsNullOrWhiteSpace(_saveDir) ? null : _saveDir;
        UpdateFreeSpaceText();
        RefreshExistsChoice();
        if (IsLoaded)
        {
            UpdateTorrentSeedExistingStatus();
            UpdateResolutionButtons();
        }
    }

    private void OnSaveDirSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_settingSaveDirProgrammatically) return;
        if (SaveDirBox.SelectedItem is string picked && !string.IsNullOrWhiteSpace(picked))
        {
            _saveDir = picked.Trim();
            _dirEdited = true;
            RefreshAlwaysUseVisibility();
            RefreshSaveDirElidedText();
            SaveDirBox.ToolTip = _saveDir;
            UpdateFreeSpaceText();
            RefreshExistsChoice();
            if (IsLoaded)
            {
                UpdateTorrentSeedExistingStatus();
                UpdateResolutionButtons();
            }
        }
    }

    private void OnBrowseSaveDir(object sender, RoutedEventArgs e)
    {
        var initial = CurrentSaveDir();
        var dialog = new Microsoft.Win32.OpenFolderDialog();
        if (!string.IsNullOrWhiteSpace(initial) && Directory.Exists(initial))
        {
            dialog.InitialDirectory = initial;
        }
        if (dialog.ShowDialog(this) != true || string.IsNullOrWhiteSpace(dialog.FolderName))
            return;

        var chosen = dialog.FolderName.Trim();
        _dirEdited = true;
        RefreshAlwaysUseVisibility();
        var recents = _settings.RecentSaveFolders ??= new List<string>();
        recents.RemoveAll(r => string.Equals(r, chosen, StringComparison.OrdinalIgnoreCase));
        recents.Insert(0, chosen);
        if (recents.Count > 8) recents.RemoveRange(8, recents.Count - 8);
        SetSaveDirSilently(chosen);
    }

    private void OnAlwaysUseCategoryFolderChanged(object sender, RoutedEventArgs e)
    {
        if (_updatingAlwaysUseCheck) return;
        // Persisted on accepted close in CloseWithMode.
    }

    private void UpdateAlwaysUseCategoryFolderState(bool syncCheck = true)
    {
        if (AlwaysUseCategoryFolderCheck is null || CategoryBox is null) return;
        var category = (CategoryBox.SelectedItem as string) ?? "General";
        var format = Strings.GetOr("always-use-folder", "Always use this folder for {0}");
        string label;
        try
        {
            label = string.Format(System.Globalization.CultureInfo.CurrentCulture, format, category);
        }
        catch (FormatException)
        {
            label = $"Always use this folder for {category}";
        }
        AlwaysUseCategoryFolderCheck.Content = label;
        if (!syncCheck) return;
        var hasOverride = _settings.CategoryFolderOverrides is { } overrides
            && overrides.TryGetValue(category, out var customDir)
            && !string.IsNullOrWhiteSpace(customDir)
            && Path.IsPathRooted(customDir.Trim());
        _updatingAlwaysUseCheck = true;
        try
        {
            AlwaysUseCategoryFolderCheck.IsChecked = hasOverride;
        }
        finally
        {
            _updatingAlwaysUseCheck = false;
        }
    }

    private void OnMoreOptionsExpandedChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressMoreOptionsSave || !IsLoaded) return;
        _settings.FileInfoMoreOptionsExpanded = MoreOptionsExpander.IsExpanded;
        try { _settings.Save(); } catch { }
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
        SelectFileNameStem();
        RefreshNameValidation();
        RefreshExeWarning();
        RefreshExistsChoice();
        UpdateResolutionButtons();
    }

    private void SelectFileNameStem()
    {
        if (FileNameBox is null) return;
        var t = FileNameBox.Text ?? "";
        var ext = Path.GetExtension(t);
        FileNameBox.Select(0, Math.Max(0, t.Length - ext.Length));
    }

    private void RefreshUrlEntryVisibility()
    {
        if (UrlEntryPanel is null || UrlBox is null) return;
        var empty = string.IsNullOrWhiteSpace(GetUrlBoxText());
        UrlEntryPanel.Visibility = empty || _urlEditing ? Visibility.Visible : Visibility.Collapsed;
    }

    private void FocusUrlBox(bool selectAll = false)
    {
        if (UrlBox is null) return;
        UrlBox.ApplyTemplate();
        _editableUrlTextBox ??= UrlBox.Template?.FindName("PART_EditableTextBox", UrlBox) as TextBox;
        if (_editableUrlTextBox is not null)
        {
            _editableUrlTextBox.Focus();
            Keyboard.Focus(_editableUrlTextBox);
            if (selectAll) _editableUrlTextBox.SelectAll();
        }
        else
        {
            UrlBox.Focus();
            Keyboard.Focus(UrlBox);
        }
    }

    private void OnUrlEntryRequestBringIntoView(object sender, RequestBringIntoViewEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, UrlEntryPanel) || UrlEntryPanel is null) return;
        if (e.OriginalSource is DependencyObject dep
            && (ReferenceEquals(dep, UrlBox) || (UrlBox is not null && IsDescendantOf(dep, UrlBox))))
        {
            e.Handled = true;
            UrlEntryPanel.BringIntoView();
        }
    }

    private static bool IsDescendantOf(DependencyObject? node, DependencyObject ancestor)
    {
        while (node is not null)
        {
            if (ReferenceEquals(node, ancestor)) return true;
            node = VisualTreeHelper.GetParent(node) ?? LogicalTreeHelper.GetParent(node);
        }
        return false;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        RefreshUrlEntryVisibility();
        RefreshAlwaysUseVisibility();
        RefreshSaveDirElidedText();
        UpdateAudioOnlyVisibility();
        UpdateAlwaysUseCategoryFolderState(syncCheck: true);
        UpdateFreeSpaceText();
        UpdateMetadataLine();
        RefreshNameValidation();
        RefreshExeWarning();
        RefreshExistsChoice();
        UpdateResolutionButtons();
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
                if (string.IsNullOrWhiteSpace(GetUrlBoxText()))
                {
                    FocusUrlBox();
                }
                else if (StartButton.IsEnabled && !_authRequired)
                {
                    _initialFocusDone = true;
                    StartButton.Focus();
                }
                timer.Stop();
                return;
            }
            if (attempts >= 15) timer.Stop();
        };
        timer.Start();
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (string.IsNullOrWhiteSpace(GetUrlBoxText()))
            {
                FocusUrlBox();
            }
            else if (StartButton.IsEnabled && !_authRequired)
            {
                _initialFocusDone = true;
                StartButton.Focus();
            }
        });
    }

    private void OnUrlLostFocus(object sender, RoutedEventArgs e)
    {
        var raw = GetUrlBoxText();
        if (TryDeriveFromUrl(raw))
        {
            BeginProbe();
        }
        else if (_urlEditing && Uri.TryCreate(raw, UriKind.Absolute, out var u) && IsSupportedUrl(u))
        {
            _urlEditing = false;
            RefreshUrlEntryVisibility();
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
        if (UrlBox.IsKeyboardFocusWithin && !string.IsNullOrWhiteSpace(raw))
            _urlEditing = true;
        RefreshUrlEntryVisibility();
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
        RefreshUrlEntryVisibility();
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
        _allowUnresolvedStart = false;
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
                                MagnetStageTitle.Text = "Receiving metadata...";
                            if (MagnetStageDetail is not null)
                                MagnetStageDetail.Text = p.DownloadSpeed > 0
                                    ? $"Transferring metadata dictionary at {DescribeSize(p.DownloadSpeed)}/s..."
                                    : "Requesting metadata dictionary from the swarm...";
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
            ResolutionBorder.Visibility = Visibility.Collapsed;
            if (MagnetLoadingContainer is not null) MagnetLoadingContainer.Visibility = Visibility.Collapsed;
            if (MagnetFilesScrollViewer is not null) MagnetFilesScrollViewer.Visibility = Visibility.Visible;
            MagnetPieceNote.Visibility = Visibility.Visible;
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
            ResolutionBorder.Visibility = Visibility.Visible;
            SetResolutionInfo(isV2Refusal ? "Torrent not supported" : "Magnet metadata unavailable", reason, ResolutionOutcome.Blocked);
            ResolutionDetailText.ToolTip = isV2Refusal
                ? reason + "\n\nOnly BitTorrent v1 (and BEP 52 hybrid v1+v2) torrents are supported."
                : $"The metadata dictionary could not be fetched:\n{reason}\n\nRetry - or wait for more peers/seeders to appear. Without the list, Gannet cannot select the payload file or verify what aria2 writes to disk.";
            ResolutionActions.Visibility = Visibility.Collapsed;
            RetryButton.Visibility = Visibility.Collapsed;
            ProbeText.Text = isV2Refusal ? "magnet - not supported by the download engine" : "magnet - metadata unavailable - retry";
            _resolutionOk = false;
            _resolutionFailed = !isV2Refusal;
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
        ResolutionBorder.Visibility = Visibility.Collapsed;
        _isProbing = false;
        ProbeText.Text = $"MEGA · {selected.Count:N0} {(selected.Count == 1 ? "file" : "files")} · {DescribeSize(_magnetSelectedSize)}";
        ProbeText.Foreground = (Brush)FindResource("EmeraldBrush");
        UpdatePreviewState();
        UpdateMetadataLine();
        UpdateFreeSpaceText();
        RefreshNameValidation();
        RefreshExeWarning();
        RefreshExistsChoice();
        UpdateResolutionButtons();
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
        _isProbing = false;
        UpdatePreviewState();
        UpdateMetadataLine();
        UpdateFreeSpaceText();
        RefreshNameValidation();
        RefreshExeWarning();
        RefreshExistsChoice();
        UpdateResolutionButtons();
        RefreshDeleteUnselectedState();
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
        UpdateMetadataLine();
        UpdateFreeSpaceText();
        RefreshNameValidation();
        RefreshExeWarning();
        RefreshExistsChoice();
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
            RefreshScheduleRefreshNote();
        }
        _probeTarget = canonicalTarget;
        _probe = null;
        _resolvedUrl = null;
        // A new URL invalidates any torrent marking: the next probe answers.
        _resolvedStreamType = null;
        _resolutionOk = false;
        _allowUnresolvedStart = false;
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
        if (SignInUserBox is not null) SignInUserBox.Text = "";
        if (SignInPassBox is not null) SignInPassBox.Password = "";
        PrefillSavedLogin(uri);
        if (ConnectionsBox.SelectedItem is null or string)
            ConnectionsBox.SelectedItem = "Auto";
        if (!string.IsNullOrWhiteSpace(_metalinkSha256) && ChecksumBox is not null
            && string.Equals(ChecksumBox.Text?.Trim(), _metalinkSha256, StringComparison.OrdinalIgnoreCase))
        {
            ChecksumBox.Text = "";
        }
        _metalinkSha256 = null;
        if (string.IsNullOrWhiteSpace(FileNameBox.Text) || !_userTouchedName)
        {
            _programmaticName = true;
            FileNameBox.Text = _derivedName;
            _programmaticName = false;
            SelectFileNameStem();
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

    private int EffectiveAutoConnections(string url)
    {
        if (_probe is null)
            return _settings.ResolveConnectionsForUrl(url);
        if (!_probe.AcceptRanges || _probe.TotalSize < (8L << 20))
            return 1;
        return _settings.ResolveConnectionsForUrl(url);
    }

    private int ResolveEffectiveConnections(string url) => ConnectionsBox.SelectedItem switch
    {
        int c => c,
        string s when string.Equals(s, "Auto", StringComparison.OrdinalIgnoreCase) => EffectiveAutoConnections(url),
        _ => _settings.DefaultConnections
    };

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
        var conns = ResolveEffectiveConnections(effectiveUrl);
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
        _metadataChecked = true;
        _urlEditing = false;
        _authRequired = false;
        _resolutionFailed = false;
        _lastProbeError = null;
        SyncSignInFieldsToAuth();
        RefreshUrlEntryVisibility();
        _nameHintArmed = true;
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
            _resolutionFailed = true;
            _lastProbeError = ex;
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
        RefreshUrlEntryVisibility();
        UpdatePreviewState();
        if (_smokePreview)
        {
            _ = RunSmokePreviewAsync();
            return;
        }
        TryStartEager();
        RefreshDuplicateBar();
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
        _isProbing = true;
        _authRequired = false;
        _resolutionFailed = false;
        _errorDetailFull = null;
        _errorDetailExpanded = false;
        if (SourcePopup is not null) SourcePopup.IsOpen = false;
        _isMegaFolder = false;
        _megaFolderZip = false;
        _megaFolderLink = null;
        _megaRootName = "";
        _megaCandidates = Array.Empty<DownloadCandidate>();
        FilesListTitle?.SetResourceReference(TextBlock.TextProperty, "loc.files-in-this-torrent");
        ResolutionBorder.Visibility = _isMagnet ? Visibility.Visible : Visibility.Collapsed;
        ResolutionStateText.Text = "Identifying the actual downloadable file…";
        ResolutionStateText.Foreground = (Brush)FindResource("TextSecondaryBrush");
        ResolutionDetailText.Text = "";
        ResolutionDetailText.ToolTip = null;
        ResolutionDetailText.Visibility = Visibility.Collapsed;
        if (SignInFieldsPanel is not null) SignInFieldsPanel.Visibility = Visibility.Collapsed;
        ResolutionTextPanel.Visibility = Visibility.Visible;
        CandidatesBox.Visibility = Visibility.Collapsed;
        TorrentPickerBorder.Visibility = Visibility.Collapsed;
        MagnetFilesBorder.Visibility = Visibility.Collapsed;
        ResolutionActions.Visibility = Visibility.Collapsed;
        RetryButton.Visibility = Visibility.Collapsed;
        KeepWaitingButton.Visibility = Visibility.Collapsed;
        if (ErrorDetailsButton is not null) ErrorDetailsButton.Visibility = Visibility.Collapsed;
        ProbeText.Text = "resolving…";
        ProbeText.ToolTip = null;
        ProbeText.Foreground = (Brush)FindResource("TextSecondaryBrush");
        _duplicateRow = null;
        if (DuplicateBar is not null) DuplicateBar.Visibility = Visibility.Collapsed;
        UpdateMetadataLine();
        RefreshNameValidation();
        RefreshExeWarning();
        RefreshExistsChoice();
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
        if (ConnectionsBox.SelectedItem is null or string)
            ConnectionsBox.SelectedItem = "Auto";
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
        _authRequired = false;
        _resolutionFailed = false;
        _metadataChecked = true;
        _urlEditing = false;
        _pendingProbe = false;
        _isProbing = false;
        if (SignInFieldsPanel is not null) SignInFieldsPanel.Visibility = Visibility.Collapsed;
        RefreshUrlEntryVisibility();
        _derivedName = !string.IsNullOrWhiteSpace(capture.Name)
            ? capture.Name
            : fallbackName;

        _programmaticName = true;
        FileNameBox.Text = _derivedName;
        _programmaticName = false;
        SelectFileNameStem();

        var detected = DetectOrganizerCategory(_derivedName);
        _programmaticCategory = true;
        CategoryBox.SelectedItem = detected;
        _programmaticCategory = false;
        SetSaveDirSilently(DefaultDirFor(_derivedName, detected));

        ProbeText.Text = probeLabel;
        ProbeText.Foreground = (Brush)FindResource("AccentBrush");

        ResolutionBorder.Visibility = Visibility.Collapsed;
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
        UpdatePreviewState();
        UpdateMetadataLine();
        UpdateFreeSpaceText();
        UpdateAudioOnlyVisibility();
        RefreshNameValidation();
        RefreshExeWarning();
        RefreshExistsChoice();
        UpdateResolutionButtons();
    }

    private void SetResolutionInfo(string state, string detail, ResolutionOutcome outcome)
    {
        _errorDetailFull = null;
        _errorDetailExpanded = false;
        ResolutionStateText.Text = state;
        ResolutionStateText.Foreground = outcome switch
        {
            ResolutionOutcome.Direct or ResolutionOutcome.Fallback => (Brush)FindResource("EmeraldBrush"),
            ResolutionOutcome.Ambiguous => (Brush)FindResource("AmberBrush"),
            _ => (Brush)FindResource("ErrorTextBrush")
        };
        ResolutionDetailText.Text = detail;
        ResolutionDetailText.ToolTip = detail;
        ResolutionDetailText.Visibility = string.IsNullOrWhiteSpace(detail) ? Visibility.Collapsed : Visibility.Visible;
        if (ErrorDetailsButton is not null) ErrorDetailsButton.Visibility = Visibility.Collapsed;
        ResolutionTextPanel.Visibility = Visibility.Visible;
        CandidatesBox.Visibility = Visibility.Collapsed;
    }

    private static bool IsNetworkError(Exception? ex, string? diagnostic)
    {
        for (var cur = ex; cur is not null; cur = cur.InnerException)
        {
            if (cur is HttpRequestException or System.Net.Sockets.SocketException or TaskCanceledException or TimeoutException)
                return true;
        }
        if (string.IsNullOrWhiteSpace(diagnostic)) return false;
        return diagnostic.Contains("refused", StringComparison.OrdinalIgnoreCase)
            || diagnostic.Contains("timed out", StringComparison.OrdinalIgnoreCase)
            || diagnostic.Contains("could not connect", StringComparison.OrdinalIgnoreCase)
            || diagnostic.Contains("name resolution", StringComparison.OrdinalIgnoreCase)
            || diagnostic.Contains("unreachable", StringComparison.OrdinalIgnoreCase);
    }

    private string FriendlyHostForError()
    {
        if (Uri.TryCreate(_probeTarget, UriKind.Absolute, out var uri) && !string.IsNullOrWhiteSpace(uri.Host))
            return uri.Host;
        var raw = GetUrlBoxText()?.Trim() ?? "";
        if (Uri.TryCreate(raw, UriKind.Absolute, out var rawUri) && !string.IsNullOrWhiteSpace(rawUri.Host))
            return rawUri.Host;
        return "server";
    }

    private void OnErrorDetailsClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_errorDetailFull)) return;
        _errorDetailExpanded = !_errorDetailExpanded;
        ResolutionDetailText.Text = _errorDetailFull;
        ResolutionDetailText.Visibility = _errorDetailExpanded ? Visibility.Visible : Visibility.Collapsed;
        if (_errorDetailExpanded)
        {
            ErrorDetailsButton.Content = Strings.GetOr("hide-details", "Hide details");
        }
        else
        {
            ErrorDetailsButton.SetResourceReference(ContentProperty, "loc.details");
        }
    }

    private void SetResolutionError(string state, string detail)
    {
        var probeError = _lastProbeError;
        _lastProbeError = null;
        _isProbing = false;
        if (!string.Equals(state, "Sign-in required", StringComparison.Ordinal))
        {
            _resolutionFailed = true;
        }
        RefreshUrlEntryVisibility();
        ResolutionBorder.Visibility = Visibility.Visible;
        var isNetwork = (state is "Resolution failed" or "File could not be verified")
            && !MentionsAuthStatusCode(detail)
            && IsNetworkError(probeError, detail);
        if (isNetwork)
        {
            var host = FriendlyHostForError();
            var headline = string.Format(
                System.Globalization.CultureInfo.CurrentCulture,
                Strings.GetOr("cant-reach", "Can't reach {0}"),
                host);
            var trimmedDetail = detail?.Trim() ?? "";
            var fullDetail = !string.IsNullOrEmpty(trimmedDetail)
                && !string.Equals(trimmedDetail, headline, StringComparison.Ordinal)
                ? trimmedDetail
                : null;
            SetResolutionInfo(headline, fullDetail ?? "", ResolutionOutcome.Blocked);
            _errorDetailFull = fullDetail;
            _errorDetailExpanded = false;
            ResolutionDetailText.Visibility = Visibility.Collapsed;
            if (ErrorDetailsButton is not null)
            {
                ErrorDetailsButton.Visibility = !string.IsNullOrEmpty(_errorDetailFull) ? Visibility.Visible : Visibility.Collapsed;
                ErrorDetailsButton.SetResourceReference(ContentProperty, "loc.details");
            }
        }
        else
        {
            SetResolutionInfo(state, detail, ResolutionOutcome.Blocked);
        }
        RetryButton.Visibility = Visibility.Collapsed;
        ResolutionActions.Visibility = ErrorDetailsButton?.Visibility == Visibility.Visible
            ? Visibility.Visible
            : Visibility.Collapsed;
        UpdateMetadataLine();
        RefreshNameValidation();
        RefreshExeWarning();
        RefreshExistsChoice();
        UpdateResolutionButtons();
    }

    private void SyncSignInFieldsToAuth()
    {
        if (SignInUserBox is null) return;
        var user = SignInUserBox.Text?.Trim() ?? "";
        var pass = SignInPassBox?.Password ?? "";
        if (string.IsNullOrWhiteSpace(user) && string.IsNullOrEmpty(pass)) return;
        if (AuthUserBox is not null) AuthUserBox.Text = user;
        if (AuthPassBox is not null) AuthPassBox.Password = pass;
        if (UseAuthCheck is not null) UseAuthCheck.IsChecked = true;
    }

    private void AutoExpandAuthForError()
    {
        _authRequired = true;
        _resolutionFailed = false;
        _errorDetailFull = null;
        _errorDetailExpanded = false;
        if (ErrorDetailsButton is not null) ErrorDetailsButton.Visibility = Visibility.Collapsed;
        if (ResolutionActions is not null) ResolutionActions.Visibility = Visibility.Collapsed;
        if (ResolutionBorder is not null) ResolutionBorder.Visibility = Visibility.Visible;
        if (ResolutionTextPanel is not null) ResolutionTextPanel.Visibility = Visibility.Visible;
        if (ResolutionStateText is not null) ResolutionStateText.Text = "Sign-in required";
        if (SignInFieldsPanel is not null) SignInFieldsPanel.Visibility = Visibility.Visible;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (SignInFieldsPanel?.Visibility == Visibility.Visible)
                SignInUserBox?.Focus();
        });
        UpdateResolutionButtons();
    }

    private static bool MentionsAuthStatusCode(string? diagnostic) =>
        !string.IsNullOrWhiteSpace(diagnostic)
        && (diagnostic.Contains("401", StringComparison.Ordinal)
            || diagnostic.Contains("407", StringComparison.Ordinal));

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
        if (!string.IsNullOrWhiteSpace(_metalinkSha256) && ChecksumBox is not null)
        {
            ChecksumBox.Text = _metalinkSha256.Trim().ToLowerInvariant();
        }
            MagnetPrivateNote.Visibility = Visibility.Collapsed;
            TorrentPrivateNote.Visibility = Visibility.Collapsed;
        MagnetFilesBorder.Visibility = Visibility.Collapsed;
        FileNameBox.IsReadOnly = false;
        switch (resolution.Kind)
        {
            case DownloadResolutionKind.Direct:
            case DownloadResolutionKind.LandingResolved:
            {
                _isProbing = false;
                _authRequired = false;
                _resolutionFailed = false;
                SyncSignInFieldsToAuth();
                if (SignInFieldsPanel is not null) SignInFieldsPanel.Visibility = Visibility.Collapsed;
                _resolvedUrl = resolution.FinalUrl;
                _resolutionOk = true;
                _probeContentType = resolution.ContentType;
                _probe = SynthesizeProbe(resolution);
                PrefillNameFromResolution(resolution);
                ResolutionBorder.Visibility = Visibility.Collapsed;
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
                        ResolutionBorder.Visibility = Visibility.Collapsed;
                        _resolutionOk = false;
                        ProbeText.ToolTip = null;
                        ProbeText.Foreground = (Brush)FindResource("EmeraldBrush");
                        ProbeText.Text = "magnet · fetching file list · aria2c";
                        CancelMagnetProbe();
                        _magnetProbeCts = new CancellationTokenSource();
                        StartMagnetProbeTimers(_probeTick);
                        _ = ProbeMagnetMetadataAsync(_probeTick, _magnetProbeCts);
                        UpdateMetadataLine();
                        RefreshNameValidation();
                        RefreshExeWarning();
                        RefreshExistsChoice();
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
                    SetResolutionInfo(label, $"→ {MaskSensitiveQuery(resolution.FinalUrl)}", ResolutionOutcome.Direct);
                }
                else if (!string.Equals(resolution.FinalUrl, _probeTarget, StringComparison.OrdinalIgnoreCase))
                {
                    SetResolutionInfo("Resolved address", $"→ {MaskSensitiveQuery(resolution.FinalUrl)}", ResolutionOutcome.Direct);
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
                _isProbing = false;
                _authRequired = false;
                _resolutionFailed = false;
                if (SignInFieldsPanel is not null) SignInFieldsPanel.Visibility = Visibility.Collapsed;
                if (Uri.TryCreate(_probeTarget, UriKind.Absolute, out var megaUri)
                    && MegaClient.TryParseMegaUrl(megaUri, out var megaLink)
                    && megaLink.IsFolder
                    && (resolution.Candidates.Count > 1 || (megaLink.AsZip && resolution.Candidates.Count == 1)))
                {
                    ResolutionBorder.Visibility = Visibility.Collapsed;
                    ApplyMegaFolderResolution(resolution, megaLink);
                    break;
                }
                _probe = null;
                _resolvedUrl = null;
                _resolutionOk = false;
                ResolutionBorder.Visibility = Visibility.Visible;
                ResolutionActions.Visibility = Visibility.Collapsed;
                SetResolutionInfo("Multiple downloads found",
                    "Choose the intended file — Gannet will not pick one.",
                    ResolutionOutcome.Ambiguous);
                // The candidate list is the user's explicit choice — never a
                // silent pick of the first plausible link.
                PopulateCandidates(resolution.Candidates);
                ProbeText.Text = "choose one";
                ProbeText.Foreground = (Brush)FindResource("AmberBrush");
                UpdateMetadataLine();
                RefreshNameValidation();
                RefreshExeWarning();
                RefreshExistsChoice();
                break;
            }
            case DownloadResolutionKind.AuthenticationRequired:
                _isProbing = false;
                _probe = null;
                _resolvedUrl = null;
                _resolutionOk = false;
                SetResolutionError("Sign-in required", resolution.Diagnostic);
                ProbeText.Text = "auth required";
                ProbeText.Foreground = (Brush)FindResource("ErrorTextBrush");
                AutoExpandAuthForError();
                break;
            case DownloadResolutionKind.Unclassified:
                _isProbing = false;
                _probe = null;
                _resolvedUrl = null;
                _resolutionOk = false;
                _resolutionFailed = true;
                SetResolutionError("File could not be verified", resolution.Diagnostic);
                ProbeText.Text = "not verified";
                ProbeText.Foreground = (Brush)FindResource("ErrorTextBrush");
                if (MentionsAuthStatusCode(resolution.Diagnostic)) AutoExpandAuthForError();
                break;
            case DownloadResolutionKind.Cancelled:
                return;
            case DownloadResolutionKind.Failed:
            default:
                _isProbing = false;
                if (_capture is { Name.Length: > 0 }
                    && !string.IsNullOrWhiteSpace(Path.GetExtension(_capture.Name))
                    && string.Equals(_probeTarget, _presetUrl, StringComparison.OrdinalIgnoreCase))
                {
                    _authRequired = false;
                    _resolutionFailed = false;
                    if (SignInFieldsPanel is not null) SignInFieldsPanel.Visibility = Visibility.Collapsed;
                    _resolvedUrl = _probeTarget;
                    _resolutionOk = true;
                    ResolutionBorder.Visibility = Visibility.Collapsed;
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
                    UpdateMetadataLine();
                    UpdateFreeSpaceText();
                    RefreshNameValidation();
                    RefreshExeWarning();
                    RefreshExistsChoice();
                }
                else
                {
                    _probe = null;
                    _resolvedUrl = null;
                    _resolutionOk = false;
                    _resolutionFailed = true;
                    SetResolutionError("Resolution failed", resolution.Diagnostic);
                    ProbeText.Text = "not resolved";
                    ProbeText.Foreground = (Brush)FindResource("ErrorTextBrush");
                    if (MentionsAuthStatusCode(resolution.Diagnostic)) AutoExpandAuthForError();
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
        SelectFileNameStem();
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

        // Say exactly what will be added before the magnet is submitted. The
        // same setting also disables the metadata probe's bt-tracker list.
        var trackerless = _isMagnet && !_magnetIsPrivate
            && !TorrentPublicTrackers.HasTrackers(GetUrlBoxText());
        if (trackerless && _settings.Torrents.AutoAddPublicTrackers)
        {
            MagnetPublicTrackerNote.Text = Strings.Format(
                "magnet-public-tracker-disclosure", TorrentPublicTrackers.Trackers.Count);
            MagnetPublicTrackerNote.Visibility = Visibility.Visible;
        }
        else
        {
            MagnetPublicTrackerNote.Visibility = Visibility.Collapsed;
        }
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

    private static readonly HashSet<string> WindowsReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    private static readonly HashSet<string> ExecutableOrScriptExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".msi", ".bat", ".cmd", ".ps1", ".psm1", ".sh", ".jar", ".com",
        ".scr", ".vbs", ".js", ".jse", ".wsf", ".hta", ".msp", ".msix", ".appx"
    };

    private static readonly char[] InvalidFileNameChars = Path.GetInvalidFileNameChars();

    internal static string? ValidateDialogFileName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "Enter a file name.";
        foreach (var ch in name)
        {
            if (char.IsControl(ch) || Array.IndexOf(InvalidFileNameChars, ch) >= 0)
                return "File name contains characters that cannot be used in Windows.";
        }
        if (name.EndsWith('.') || name.EndsWith(' '))
            return "File name cannot end with a dot or space.";
        var dot = name.IndexOf('.');
        var baseName = dot >= 0 ? name[..dot] : name;
        if (WindowsReservedNames.Contains(baseName))
            return "That name is reserved by Windows.";
        if (name.Length > 240)
            return "File name is too long.";
        return null;
    }

    internal static bool IsExecutableOrScript(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        var ext = Path.GetExtension(name.Trim());
        return !string.IsNullOrEmpty(ext) && ExecutableOrScriptExtensions.Contains(ext);
    }

    internal static bool ExceedsFreeSpace(long size, long free) => size > 0 && free >= 0 && free < size;

    internal string DestinationAction =>
        _duplicateRow is not null ? "rename"
        : ExistsReplaceOption?.IsChecked == true ? "replace"
        : "rename";

    private void RefreshNameValidation()
    {
        var error = ValidateDialogFileName(CurrentName());
        _fileNameValid = error is null;
        if (FileNameHintText is null) return;
        if (error is not null)
        {
            FileNameHintText.Text = error;
            FileNameHintText.Visibility = _nameHintArmed
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
        else
        {
            FileNameHintText.Text = "";
            FileNameHintText.Visibility = Visibility.Collapsed;
        }
    }

    private void RefreshExeWarning()
    {
        if (ExeWarningText is null) return;
        ExeWarningText.Visibility = IsExecutableOrScript(CurrentName())
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void RefreshExistsChoice()
    {
        var dir = CurrentSaveDir();
        var name = CurrentName();
        var exists = false;
        if (!string.IsNullOrWhiteSpace(dir) && !string.IsNullOrWhiteSpace(name))
        {
            try
            {
                exists = File.Exists(Path.Combine(dir, name));
            }
            catch
            {
                exists = false;
            }
        }
        var wasExists = _targetExists;
        _targetExists = exists;
        if ((!wasExists && exists || !exists) && ExistsRenameOption is not null)
        {
            ExistsRenameOption.IsChecked = true;
        }
        RefreshNotice();
    }

    private bool ValidateSaveFolderCached()
    {
        var dir = CurrentSaveDir();
        if (!string.Equals(dir, _folderValidForDir, StringComparison.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(dir))
            {
                _folderValid = false;
            }
            else
            {
                try
                {
                    Directory.CreateDirectory(dir);
                    var probe = Path.Combine(dir, ".gannet-write-test-" + Guid.NewGuid().ToString("N") + ".tmp");
                    File.WriteAllBytes(probe, new byte[] { 1 });
                    File.Delete(probe);
                    _folderValid = true;
                }
                catch
                {
                    _folderValid = false;
                }
            }
            _folderValidForDir = dir;
        }
        if (!_folderValid && !string.IsNullOrWhiteSpace(dir) && FreeSpaceText is not null)
        {
            FreeSpaceText.Text = Strings.GetOr("folder-not-writable", "Save folder is not writable: ") + dir;
            FreeSpaceText.Foreground = (Brush)FindResource("ErrorTextBrush");
            FreeSpaceText.Visibility = Visibility.Visible;
        }
        return _folderValid;
    }

    private void OnDestinationActionChanged(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) UpdateResolutionButtons();
    }

    private void RefreshDuplicateBar()
    {
        if (DuplicateHook is null)
        {
            _duplicateRow = null;
            RefreshNotice();
            return;
        }
        var original = GetUrlBoxText()?.Trim() ?? "";
        var url1 = !string.IsNullOrWhiteSpace(_resolvedUrl) ? _resolvedUrl : original;
        var row = !string.IsNullOrWhiteSpace(url1) ? DuplicateHook(url1) : null;
        if (row is null && !string.IsNullOrWhiteSpace(original)
            && !string.Equals(original, url1, StringComparison.OrdinalIgnoreCase))
        {
            row = DuplicateHook(original);
        }
        if (row is null || ReferenceEquals(row, EagerRow))
        {
            _duplicateRow = null;
            RefreshNotice();
            return;
        }
        _duplicateRow = row;
        RefreshNotice();
    }

    private void RefreshNotice()
    {
        if (_duplicateRow is { } row)
        {
            var finished = row.State == DownloadState.Completed || row.State == DownloadState.Seeding;
            _noticeMode = finished ? NoticeMode.DuplicateFinished : NoticeMode.DuplicateUnfinished;
            if (DuplicateBar is not null) DuplicateBar.Visibility = Visibility.Visible;
            if (ExistsPanel is not null) ExistsPanel.Visibility = Visibility.Collapsed;
            if (DuplicateText is not null)
            {
                var fmt = finished
                    ? Strings.GetOr("already-downloaded", "Already downloaded: {0}")
                    : Strings.GetOr("already-downloading", "Already downloading: {0}");
                DuplicateText.Text = string.Format(
                    System.Globalization.CultureInfo.CurrentCulture,
                    fmt,
                    row.FileNameText);
            }
            if (DuplicateResumeButton is not null)
            {
                var resumeLabel = finished
                    ? Strings.GetOr("open-file", "Open file")
                    : Strings.GetOr("resume-existing", "Resume existing");
                DuplicateResumeButton.Content = resumeLabel;
                AutomationProperties.SetName(DuplicateResumeButton, resumeLabel);
            }
            if (DuplicateOpenButton is not null)
            {
                var openLabel = finished
                    ? Strings.GetOr("download-again", "Download again")
                    : Strings.GetOr("download-as-new-copy", "Download as new copy");
                DuplicateOpenButton.Content = openLabel;
                AutomationProperties.SetName(DuplicateOpenButton, openLabel);
            }
            return;
        }
        if (_targetExists)
        {
            _noticeMode = NoticeMode.FileExistsOnly;
            if (ExistsHeadingText is not null)
            {
                ExistsHeadingText.Text = Strings.GetOr("file-already-exists", "A file with this name already exists in the save folder.");
            }
            if (ExistsPanel is not null) ExistsPanel.Visibility = Visibility.Visible;
            if (DuplicateBar is not null) DuplicateBar.Visibility = Visibility.Collapsed;
            return;
        }
        _noticeMode = NoticeMode.None;
        if (DuplicateBar is not null) DuplicateBar.Visibility = Visibility.Collapsed;
        if (ExistsPanel is not null) ExistsPanel.Visibility = Visibility.Collapsed;
    }

    private void OnDuplicateResumeClick(object sender, RoutedEventArgs e)
    {
        if (_duplicateRow is { } r)
        {
            if (_noticeMode == NoticeMode.DuplicateFinished)
                DuplicateOpenFileHook?.Invoke(r);
            else
                DuplicateResumeHook?.Invoke(r);
        }
        SetDialogResultSafe(false);
    }

    private void OnDuplicateOpenClick(object sender, RoutedEventArgs e)
    {
        CloseWithMode(true);
    }

    private bool BasicsValidForStart() =>
        Uri.TryCreate(GetUrlBoxText()?.Trim(), UriKind.Absolute, out var u)
        && IsSupportedUrl(u)
        && TryGetFreshUrl(out _);

    private PrimaryState CurrentPrimaryState()
    {
        if (!BasicsValidForStart()) return PrimaryState.NoUrl;
        if (_isProbing) return PrimaryState.Checking;
        if (_authRequired) return PrimaryState.LoginNeeded;
        if (_resolutionFailed) return PrimaryState.Failed;
        if (_freeSpaceBlocked) return PrimaryState.NoDiskSpace;
        return PrimaryState.Ready;
    }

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
        var folderOk = ValidateSaveFolderCached();
        var wasStartEnabled = StartButton.IsEnabled;
        var state = CurrentPrimaryState();
        if (_schedulePanelOpen)
        {
            StartButton.Content = Strings.Get("schedule-confirm");
            StartButton.ToolTip = string.IsNullOrWhiteSpace(ScheduleSummaryText?.Text) ? null : ScheduleSummaryText.Text;
        }
        else
        {
            switch (state)
            {
                case PrimaryState.Failed:
                    StartButton.Content = Strings.GetOr("retry", "Retry");
                    break;
                case PrimaryState.LoginNeeded:
                    StartButton.Content = Strings.GetOr("sign-in", "Sign in");
                    break;
                default:
                    StartButton.Content = Strings.GetOr("download", "Download");
                    break;
            }
        }
        var canCommit = _fileNameValid && folderOk && magnetOk && !seedExistingBlock;
        StartButton.IsEnabled = state switch
        {
            PrimaryState.NoUrl or PrimaryState.NoDiskSpace => false,
            PrimaryState.Failed or PrimaryState.LoginNeeded => magnetOk && !seedExistingBlock,
            _ => canCommit
        };
        if (StartMenuButton is not null)
        {
            StartMenuButton.IsEnabled = !_schedulePanelOpen && state != PrimaryState.NoUrl && magnetOk && !seedExistingBlock;
        }
        var canQueueLater = _resolutionOk && magnetOk && !seedExistingBlock && !_freeSpaceBlocked;
        if (AddToQueueMenuItem is not null) AddToQueueMenuItem.IsEnabled = canQueueLater;
        if (ScheduleMenuItem is not null) ScheduleMenuItem.IsEnabled = canQueueLater;
        if (FallbackMenuItem is not null)
        {
            var showFallback = state == PrimaryState.Failed;
            FallbackMenuItem.Visibility = showFallback ? Visibility.Visible : Visibility.Collapsed;
            FallbackMenuItem.IsEnabled = showFallback;
        }
        if (!_initialFocusDone && !wasStartEnabled && StartButton.IsEnabled && IsLoaded && !_authRequired)
        {
            var focused = FocusManager.GetFocusedElement(this);
            if (focused is null || ReferenceEquals(focused, this) || ReferenceEquals(focused, RootLayout))
            {
                _initialFocusDone = true;
                Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
                {
                    if (StartButton.IsEnabled && !_authRequired) StartButton.Focus();
                });
            }
        }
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
        _isProbing = false;
        _authRequired = false;
        _resolutionFailed = false;
        if (SignInFieldsPanel is not null) SignInFieldsPanel.Visibility = Visibility.Collapsed;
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
            SelectFileNameStem();
        }
        ResolutionBorder.Visibility = Visibility.Collapsed;
        ResolutionTextPanel.Visibility = Visibility.Visible;
        CandidatesBox.Visibility = Visibility.Collapsed;
        SetResolutionInfo("Candidate selected", $"→ {MaskSensitiveQuery(candidate.Url)}", ResolutionOutcome.Direct);
        ProbeText.Text = length > 0 ? DescribeSize(length) : "candidate selected";
        ProbeText.Foreground = (Brush)FindResource("TextSecondaryBrush");
        UpdatePreviewState();
        UpdateMetadataLine();
        UpdateFreeSpaceText();
        RefreshNameValidation();
        RefreshExeWarning();
        RefreshExistsChoice();
        UpdateResolutionButtons();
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
        _isProbing = false;
        _authRequired = false;
        _resolutionFailed = false;
        if (SignInFieldsPanel is not null) SignInFieldsPanel.Visibility = Visibility.Collapsed;
        _resolvedUrl = uri.AbsoluteUri;
        _resolutionOk = true;
        _probe = null;
        ResolutionBorder.Visibility = Visibility.Collapsed;
        ResolutionActions.Visibility = Visibility.Collapsed;
        SetResolutionInfo("Page will be downloaded",
            "The landing page itself (not the identified file) will be queued — verified explicitly.",
            ResolutionOutcome.Fallback);
        ProbeText.Text = "page (unverified)";
        ProbeText.Foreground = (Brush)FindResource("AmberBrush");
        UpdatePreviewState();
        UpdateMetadataLine();
        UpdateFreeSpaceText();
        RefreshNameValidation();
        RefreshExeWarning();
        RefreshExistsChoice();
        UpdateResolutionButtons();
        TryStartEager();
    }

    private void OnCancelProbe(object sender, RoutedEventArgs e)
    {
        ++_probeTick;
        try { _magnetProbeCts?.Cancel(); } catch { }
        try { _probeCts.Cancel(); } catch { }
        _resolutionFailed = true;
        SetResolutionError("Probe cancelled", "Probe was cancelled by user. Use 'Add to queue anyway' in the menu to download anyway, or Retry.");
        RetryButton.Visibility = Visibility.Collapsed;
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
            var maxHeight = Math.Min(780, Math.Max(MinHeight, work.Height - 20));
            MaxHeight = maxHeight;
            if (Height > maxHeight) Height = maxHeight;
        }
        RootLayout.UpdateLayout();
        // Clamp before first paint: the dialog must never appear partially
        // off-screen on a monitor edge or taskbar. Use the real window width;
        // a narrower value mis-centres the 540px dialog near a monitor edge.
        WindowWorkArea.ClampIntoView(this, RootLayout, double.IsNaN(Width) ? 540 : Width);
    }

    private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_clampingIntoView || !IsLoaded || RootLayout is null) return;
        _clampingIntoView = true;
        try
        {
            var width = ActualWidth > 0 ? ActualWidth : (double.IsNaN(Width) ? 540 : Width);
            WindowWorkArea.ClampIntoView(this, RootLayout, width);
        }
        finally
        {
            _clampingIntoView = false;
        }
    }

    private void DescribeProbe(DownloadJournalData probe)
    {
        if (probe.TotalSize <= 0)
        {
            ProbeText.Text = "size unknown";
            ProbeText.ToolTip = null;
            ProbeText.Foreground = (Brush)FindResource("TextSecondaryBrush");
        }
        else
        {
            var size = DescribeSize(probe.TotalSize);
            ProbeText.Text = $"{size} ({(probe.AcceptRanges ? "resumable" : "no resume")})";
            ProbeText.ToolTip = null;
            ProbeText.Foreground = (Brush)FindResource("EmeraldBrush");
        }
        UpdateMetadataLine();
        UpdateFreeSpaceText();
        RefreshNameValidation();
        RefreshExeWarning();
        RefreshExistsChoice();
    }

    private static readonly Regex SensitiveQueryKeyRegex = new(
        "^(token|sig|signature|auth|key|secret|expires|session|password|jwt|access_token)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    internal static string MaskSensitiveQuery(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "";
        var qIdx = url.IndexOf('?');
        if (qIdx < 0) return url;
        var prefix = url[..(qIdx + 1)];
        var rest = url[(qIdx + 1)..];
        var fragIdx = rest.IndexOf('#');
        var query = fragIdx >= 0 ? rest[..fragIdx] : rest;
        var fragment = fragIdx >= 0 ? rest[fragIdx..] : "";
        if (query.Length == 0) return url;

        var parts = query.Split('&');
        for (var i = 0; i < parts.Length; i++)
        {
            var eqIdx = parts[i].IndexOf('=');
            if (eqIdx <= 0) continue;
            var key = parts[i][..eqIdx];
            if (!SensitiveQueryKeyRegex.IsMatch(key)) continue;
            var val = parts[i][(eqIdx + 1)..];
            if (val.Length == 0) continue;
            var masked = val.Length <= 4 ? val + "..." : val[..4] + "...";
            parts[i] = key + "=" + masked;
        }
        return prefix + string.Join("&", parts) + fragment;
    }

    private void SetMetadataSpinnerVisible(bool visible)
    {
        if (MetadataSpinner is null) return;
        MetadataSpinner.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (!visible)
        {
            if (_metadataSpinnerRunning && _metadataSpinnerStoryboard is not null)
            {
                _metadataSpinnerStoryboard.Stop(MetadataSpinner);
                _metadataSpinnerRunning = false;
            }
            if (MetadataSpinnerRotate is not null) MetadataSpinnerRotate.Angle = 0;
            return;
        }
        if (_metadataSpinnerRunning || MetadataSpinnerRotate is null) return;
        var duration = ThemeManager.FastMotionDuration;
        if (!duration.HasTimeSpan || duration.TimeSpan <= TimeSpan.Zero) return;
        if (_metadataSpinnerStoryboard is null)
        {
            var anim = new DoubleAnimation(0, 360, duration)
            {
                RepeatBehavior = RepeatBehavior.Forever
            };
            Storyboard.SetTarget(anim, MetadataSpinner);
            Storyboard.SetTargetProperty(anim, new PropertyPath("(UIElement.RenderTransform).(RotateTransform.Angle)"));
            _metadataSpinnerStoryboard = new Storyboard();
            _metadataSpinnerStoryboard.Children.Add(anim);
        }
        _metadataSpinnerStoryboard.Begin(MetadataSpinner, isControllable: true);
        _metadataSpinnerRunning = true;
    }

    private void UpdateMetadataLine()
    {
        if (MetadataText is null || MetadataSpinner is null) return;
        if (_isProbing)
        {
            if (HeaderCard is not null) HeaderCard.Visibility = Visibility.Visible;
            if (FileTypeBadge is not null) FileTypeBadge.Visibility = Visibility.Visible;
            MetadataText.Text = Strings.GetOr("checking-link", "Checking link...");
            MetadataText.Foreground = (Brush)FindResource("TextSecondaryBrush");
            SetMetadataSpinnerVisible(true);
            if (SourceDomainButton is not null) SourceDomainButton.Visibility = Visibility.Collapsed;
            if (DomainSeparatorText is not null) DomainSeparatorText.Visibility = Visibility.Collapsed;
            return;
        }

        if (!_metadataChecked)
        {
            // No file yet: drop the whole header card so the dialog starts at URL.
            if (HeaderCard is not null) HeaderCard.Visibility = Visibility.Collapsed;
            if (FileTypeBadge is not null) FileTypeBadge.Visibility = Visibility.Collapsed;
            MetadataText.Text = "";
            SetMetadataSpinnerVisible(false);
            if (SourceDomainButton is not null) SourceDomainButton.Visibility = Visibility.Collapsed;
            if (DomainSeparatorText is not null) DomainSeparatorText.Visibility = Visibility.Collapsed;
            return;
        }

        if (HeaderCard is not null) HeaderCard.Visibility = Visibility.Visible;
        if (FileTypeBadge is not null) FileTypeBadge.Visibility = Visibility.Visible;
        SetMetadataSpinnerVisible(false);
        var parts = new List<string>();
        var sizeBytes = _probe is { TotalSize: > 0 }
            ? _probe.TotalSize
            : (_isMagnet && _magnetSelectedSize > 0
                ? _magnetSelectedSize
                : (_isStaged && _stagedSize > 0 ? _stagedSize : -1));
        parts.Add(sizeBytes > 0
            ? DescribeSize(sizeBytes)
            : Strings.GetOr("size-unknown", "Size unknown"));

        var badge = global::Gannet.Shell.FileTypeBadge.For(CurrentName());
        if (!string.IsNullOrWhiteSpace(badge.Label))
        {
            parts.Add(badge.Label);
        }

        if (_probe is not null && !_isMagnet && !_isStaged)
        {
            parts.Add(_probe.AcceptRanges
                ? Strings.GetOr("timeline-resumable", "Resumable")
                : Strings.GetOr("non-resumable", "Non-resumable"));
        }

        MetadataText.Text = string.Join(" · ", parts);
        MetadataText.Foreground = (Brush)FindResource("TextSecondaryBrush");

        if (SourceDomainButton is not null)
        {
            var origRaw = GetUrlBoxText();
            var finalRaw = _resolvedUrl ?? _probeTarget ?? origRaw;
            var origHost = Uri.TryCreate(origRaw, UriKind.Absolute, out var origUri) ? origUri.Host : "";
            var finalHost = Uri.TryCreate(finalRaw, UriKind.Absolute, out var finalUri) ? finalUri.Host : "";
            if (!string.IsNullOrWhiteSpace(finalHost))
            {
                SourceDomainButton.Content = !string.IsNullOrWhiteSpace(origHost)
                    && !string.Equals(origHost, finalHost, StringComparison.OrdinalIgnoreCase)
                    ? $"{origHost} -> {finalHost}"
                    : finalHost;
                SourceDomainButton.Visibility = Visibility.Visible;
                if (DomainSeparatorText is not null) DomainSeparatorText.Visibility = Visibility.Visible;
            }
            else
            {
                SourceDomainButton.Visibility = Visibility.Collapsed;
                if (DomainSeparatorText is not null) DomainSeparatorText.Visibility = Visibility.Collapsed;
            }
        }
    }

    private void UpdateFreeSpaceText()
    {
        if (FreeSpaceText is null) return;
        try
        {
            var dir = CurrentSaveDir();
            if (string.IsNullOrWhiteSpace(dir))
            {
                _freeSpaceBlocked = false;
                FreeSpaceText.Text = "";
                FreeSpaceText.Visibility = Visibility.Collapsed;
                return;
            }
            var root = Path.GetPathRoot(dir);
            if (string.IsNullOrWhiteSpace(root)) root = dir;
            var freeBytes = new DriveInfo(root).AvailableFreeSpace;
            var formatted = DescribeSize(freeBytes);
            var text = string.Format(
                System.Globalization.CultureInfo.CurrentCulture,
                Strings.GetOr("free-space-format", "{0} free"),
                formatted);
            var needed = _probe is { TotalSize: > 0 }
                ? _probe.TotalSize
                : (_isMagnet && _magnetSelectedSize > 0 ? _magnetSelectedSize : (_isStaged ? _stagedSize : -1));
            _freeSpaceBlocked = ExceedsFreeSpace(needed, freeBytes);
            if (_freeSpaceBlocked)
            {
                var warn = Strings.GetOr("not-enough-space", "not enough space for this file");
                FreeSpaceText.Text = $"{text} - {warn}";
                FreeSpaceText.Foreground = (Brush)FindResource("ErrorTextBrush");
            }
            else
            {
                FreeSpaceText.Text = text;
                FreeSpaceText.Foreground = (Brush)FindResource("ModalHelperTextBrush");
            }
            FreeSpaceText.Visibility = Visibility.Visible;
        }
        catch
        {
            _freeSpaceBlocked = false;
            FreeSpaceText.Text = "";
            FreeSpaceText.Visibility = Visibility.Collapsed;
        }
    }

    private void OnSourceDomainClick(object sender, RoutedEventArgs e)
    {
        if (SourcePopup is null) return;
        if (SourcePopup.IsOpen)
        {
            SourcePopup.IsOpen = false;
            return;
        }
        var orig = GetUrlBoxText();
        var final = _resolvedUrl ?? _probeTarget ?? orig;
        if (OriginalUrlText is not null) OriginalUrlText.Text = MaskSensitiveQuery(orig);
        if (FinalUrlLabelText is not null) FinalUrlLabelText.Text = Strings.GetOr("final-url", "Final URL");
        if (FinalUrlText is not null) FinalUrlText.Text = MaskSensitiveQuery(final);
        SourcePopup.IsOpen = true;
    }

    private void OnEditSourceClick(object sender, RoutedEventArgs e)
    {
        if (SourcePopup is not null) SourcePopup.IsOpen = false;
        _urlEditing = true;
        RefreshUrlEntryVisibility();
        FocusUrlBox(selectAll: true);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => FocusUrlBox(selectAll: true));
    }

    private void OnCopyFinalUrl(object sender, RoutedEventArgs e)
    {
        var final = _resolvedUrl ?? _probeTarget ?? GetUrlBoxText();
        if (!string.IsNullOrWhiteSpace(final))
        {
            try { Clipboard.SetText(final); } catch { }
        }
    }

    private void OnStartMenuClick(object sender, RoutedEventArgs e)
    {
        if (StartMenuButton?.ContextMenu is { } menu)
        {
            menu.PlacementTarget = StartSplitGroup ?? (UIElement)StartMenuButton;
            menu.Placement = PlacementMode.Top;
            menu.IsOpen = true;
        }
    }

    private void OnStartContextMenuOpened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu) return;
        ApplyStartContextMenuOffset(menu, allowDefer: true);
    }

    private void ApplyStartContextMenuOffset(ContextMenu menu, bool allowDefer)
    {
        if (StartButton is null || StartMenuButton is null) return;
        if (menu.ActualWidth <= 0)
        {
            menu.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        }
        var menuWidth = menu.ActualWidth;
        if (menuWidth <= 0)
        {
            if (allowDefer && !_startMenuOffsetPending)
            {
                _startMenuOffsetPending = true;
                Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
                {
                    _startMenuOffsetPending = false;
                    if (menu.IsOpen) ApplyStartContextMenuOffset(menu, allowDefer: false);
                });
            }
            return;
        }
        var splitWidth = StartButton.ActualWidth + 2 + StartMenuButton.ActualWidth;
        menu.HorizontalOffset = ReferenceEquals(menu.PlacementTarget, StartMenuButton)
            ? StartMenuButton.ActualWidth - menuWidth
            : splitWidth - menuWidth;
    }

    private void OnScheduleMenu(object sender, RoutedEventArgs e)
    {
        OpenSchedulePanel();
    }

    private static string FileTypeIconPathData(string kind) => kind switch
    {
        "pdf" => "M 6,2 H 13 L 17,6 V 18 H 6 Z M 13,2 V 6 H 17 M 8.5,11 H 14.5 M 8.5,14 H 12.5",
        "document" or "presentation" or "spreadsheet" => "M 6,2 H 13 L 17,6 V 18 H 6 Z M 13,2 V 6 H 17 M 8.5,10 H 14.5 M 8.5,13 H 14.5 M 8.5,16 H 12",
        "text" => "M 6,2 H 13 L 17,6 V 18 H 6 Z M 13,2 V 6 H 17 M 8.5,10.5 H 14.5 M 8.5,14 H 14.5",
        "image" or "sticker" => "M 3,4 H 17 V 16 H 3 Z M 5.5,13 L 8.5,9.5 L 11,12 L 13,10 L 15,13 M 7,7.5 A 1,1 0 1 1 7.01,7.5",
        "video" => "M 3,4 H 17 V 16 H 3 Z M 8.5,7.5 L 13,10 L 8.5,12.5 Z",
        "audio" => "M 8,14.5 A 2,2 0 1 1 8,10.5 A 2,2 0 1 1 8,14.5 M 15,13.5 A 2,2 0 1 1 15,9.5 A 2,2 0 1 1 15,13.5 M 10,12.5 V 5 L 17,3.5 V 11.5",
        "archive" or "disc" => "M 3,5 H 17 V 16 H 3 Z M 3,8.5 H 17 M 10,5 V 16",
        "installer-windows" or "installer-mac" or "installer-linux" or "installer-android" => "M 4,4 H 16 V 16 H 4 Z M 7.5,8.5 L 10,11 L 12.5,8.5 M 10,6 V 11 M 7,13.5 H 13",
        "torrent" => "M 6,5 V 11 A 4,4 0 0 0 14,11 V 5 M 6,8 H 8.5 M 11.5,8 H 14",
        _ => "M 6,2 H 13 L 17,6 V 18 H 6 Z M 13,2 V 6 H 17"
    };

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
        if (FileTypeIcon is not null)
        {
            FileTypeIcon.Data = Geometry.Parse(FileTypeIconPathData(badge.Kind));
        }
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
            if (PreviewSeparatorText is not null) PreviewSeparatorText.Visibility = PreviewButton.Visibility;
            return;
        }
        if (TarLikeExtensions.Contains(ext))
        {
            PreviewButton.IsEnabled = previewableTarget && _probe is not null
                                      && TarPreview.IsPreviewable(true, _probe.AcceptRanges, _probe.TotalSize);
            PreviewButton.Visibility = PreviewButton.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
            if (PreviewSeparatorText is not null) PreviewSeparatorText.Visibility = PreviewButton.Visibility;
            return;
        }
        PreviewButton.IsEnabled = previewableTarget
                                  && _probe is { AcceptRanges: true, TotalSize: >= 22 }
                                  && ZipLikeExtensions.Contains(ext);
        if (inlineAllowed)
        {
            PreviewButton.IsEnabled = true;
            PreviewButton.Visibility = Visibility.Visible;
            if (PreviewSeparatorText is not null) PreviewSeparatorText.Visibility = PreviewButton.Visibility;
            return;
        }
        PreviewButton.Visibility = PreviewButton.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
        if (PreviewSeparatorText is not null) PreviewSeparatorText.Visibility = PreviewButton.Visibility;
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
        if (_schedulePanelOpen)
        {
            OnScheduleConfirm();
            return;
        }
        ResetConfirmedSchedule();
        switch (CurrentPrimaryState())
        {
            case PrimaryState.Failed:
                OnRetryResolution(sender, e);
                break;
            case PrimaryState.LoginNeeded:
                OnSignInPrimary();
                break;
            default:
                CloseWithMode(true);
                break;
        }
    }

    private void OnSignInPrimary()
    {
        var signInVisible = SignInFieldsPanel?.Visibility == Visibility.Visible;
        var signInUser = SignInUserBox?.Text?.Trim() ?? "";
        var authUser = AuthUserBox?.Text?.Trim() ?? "";
        if (!string.IsNullOrWhiteSpace(signInUser))
        {
            SyncSignInFieldsToAuth();
            CloseWithMode(true);
            return;
        }
        if (UseAuthCheck?.IsChecked == true && !string.IsNullOrWhiteSpace(authUser))
        {
            CloseWithMode(true);
            return;
        }
        if (signInVisible)
        {
            SignInUserBox?.Focus();
            return;
        }
        if (MoreOptionsExpander is not null) MoreOptionsExpander.IsExpanded = true;
        if (UseAuthCheck is not null) UseAuthCheck.IsChecked = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => AuthUserBox?.Focus());
    }

    // Add Later: the dialog closes like Start but the composed row joins its
    // lane without opening the limiter — deferred start.
    private void OnLater(object sender, RoutedEventArgs e)
    {
        ResetConfirmedSchedule();
        CloseWithMode(false);
    }

    private void SetInlineHint(string detail)
    {
        if (ResolutionBorder is not null) ResolutionBorder.Visibility = Visibility.Visible;
        ResolutionStateText.Text = "Cannot start yet";
        ResolutionStateText.Foreground = (Brush)FindResource("AmberBrush");
        ResolutionDetailText.Text = detail;
        ResolutionDetailText.ToolTip = detail;
        ResolutionTextPanel.Visibility = Visibility.Visible;
        CandidatesBox.Visibility = Visibility.Collapsed;
    }

    private static bool IsValidSha256Hex(string value)
    {
        if (value.Length != 64) return false;
        foreach (var ch in value)
        {
            if (!((ch is >= '0' and <= '9') || (ch is >= 'a' and <= 'f') || (ch is >= 'A' and <= 'F')))
                return false;
        }
        return true;
    }

    private void PersistSaveFolderPreferences()
    {
        var dirty = false;
        var dir = CurrentSaveDir();
        var category = (CategoryBox.SelectedItem as string) ?? "General";
        if (!string.IsNullOrWhiteSpace(dir))
        {
            var defaultCatDir = CategorySaveDir(category);
            if (_dirEdited || !string.Equals(dir, defaultCatDir, StringComparison.OrdinalIgnoreCase))
            {
                var recents = _settings.RecentSaveFolders ??= new List<string>();
                var existingIdx = recents.FindIndex(r => string.Equals(r, dir, StringComparison.OrdinalIgnoreCase));
                if (existingIdx != 0)
                {
                    if (existingIdx > 0) recents.RemoveAt(existingIdx);
                    recents.Insert(0, dir);
                    if (recents.Count > 8) recents.RemoveRange(8, recents.Count - 8);
                    dirty = true;
                }
            }
            var overrides = _settings.CategoryFolderOverrides ??= new Dictionary<string, string>();
            if (AlwaysUseCategoryFolderCheck?.IsChecked == true)
            {
                if (!overrides.TryGetValue(category, out var existing)
                    || !string.Equals(existing, dir, StringComparison.OrdinalIgnoreCase))
                {
                    overrides[category] = dir;
                    dirty = true;
                }
            }
            else if (overrides.TryGetValue(category, out var existing)
                && string.Equals(existing, dir, StringComparison.OrdinalIgnoreCase))
            {
                overrides.Remove(category);
                dirty = true;
            }
        }
        if (dirty)
        {
            try { _settings.Save(); } catch { }
        }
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
            if (!BasicsValidForStart() || !_fileNameValid || !ValidateSaveFolderCached())
            {
                SetInlineHint("Gannet has not verified this URL yet — resolve it (or pick a candidate / “Page anyway”) first.");
                return;
            }
            _allowUnresolvedStart = true;
        }
        if (_isMagnet && MagnetPreflightError() is { } preflightError)
        {
            MagnetSelectionSummary.Text = preflightError;
            MagnetSelectionSummary.ToolTip = preflightError;
            MagnetSelectionSummary.Foreground = (Brush)FindResource("ErrorTextBrush");
            ProbeText.Text = "preflight blocked";
            ProbeText.Foreground = (Brush)FindResource("ErrorTextBrush");
            StartButton.IsEnabled = false;
            if (AddToQueueMenuItem is not null) AddToQueueMenuItem.IsEnabled = false;
            if (ScheduleMenuItem is not null) ScheduleMenuItem.IsEnabled = false;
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
            if (SignInUserBox is not null) SignInUserBox.Text = "";
        if (SignInPassBox is not null) SignInPassBox.Password = "";
        PrefillSavedLogin(uri);
        }

        var rawChecksum = ChecksumBox?.Text?.Trim() ?? "";
        if (rawChecksum.Length > 0 && !IsValidSha256Hex(rawChecksum))
        {
            if (MoreOptionsExpander is not null) MoreOptionsExpander.IsExpanded = true;
            SetInlineHint("SHA-256 checksum must be 64 hexadecimal characters.");
            ChecksumBox?.Focus();
            return;
        }

        if (!string.IsNullOrWhiteSpace(FileNameBox.Text))
        {
            PersistSaveFolderPreferences();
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
            || (!_resolutionOk && !_allowUnresolvedStart)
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
        var connections = ResolveEffectiveConnections(finalUrl);
        var dir = string.IsNullOrWhiteSpace(_saveDir)
            ? CategorySaveDir(category)
            : _saveDir.Trim();
        var description = string.IsNullOrWhiteSpace(DescriptionBox.Text) ? null : DescriptionBox.Text.Trim();
        var queue = (QueueBox.SelectedValue as string)
            ?? (QueueBox.SelectedItem as QueueLaneOption)?.Key
            ?? QueueNames.MainQueueKey;
        if (_confirmedScheduleSelection == ScheduleSelection.Queue && !string.IsNullOrWhiteSpace(_confirmedQueueKey))
        {
            queue = _confirmedQueueKey;
        }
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
        var duplicateAcknowledged = false;
        if (_duplicateRow is not null && DuplicateHook is not null)
        {
            var stillThere = DuplicateHook(finalUrl)
                ?? (!string.Equals(original, finalUrl, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(original)
                    ? DuplicateHook(original)
                    : null);
            duplicateAcknowledged = stillThere is not null && ReferenceEquals(stillThere, _duplicateRow);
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
            (ChecksumBox?.Text?.Trim() is { Length: 64 } hex && IsValidSha256Hex(hex))
                ? hex.ToLowerInvariant()
                : _metalinkSha256,
            megaBatchFiles,
            DestinationAction,
            duplicateAcknowledged,
            _confirmedScheduleSelection,
            _confirmedScheduleSelection == ScheduleSelection.StartAt ? _confirmedScheduleUtc : null);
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




