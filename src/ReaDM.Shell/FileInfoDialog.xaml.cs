using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ReaDM.Core.Engine;
using ReaDM.Core.Models;

namespace ReaDM.Shell;

// Download File Info dialog: the interactive Add flow. The URL is editable;
// typing one and tabbing away re-derives the filename/category suggestion and
// restarts the background probe (size + resumable shown live). Start validates
// the URL and hands the composed values back via TryGetResult. SmokeAutoStart
// closes the dialog automatically once the first probe lands after the window
// is shown, so automated tests traverse the same path as a user click.
internal enum EagerDiscardReason { Retarget, Cancel }

public partial class FileInfoDialog : Window
{
    public record Result(string Url, string Category, string SaveDir, int Connections, string? Description,
        string FileName, string AuthUser, string AuthPass, bool SaveLogin, string Queue = "General",
        string Referrer = "", IReadOnlyList<BrowserCookie>? BrowserCookies = null, string UserAgent = "",
        string SourceUrl = "", string? StreamType = null, int? PayloadIndex = null, string? ContentType = null);

    private readonly AppSettings _settings;
    private readonly HttpClient _http;
    private readonly bool _smokeAutoStart;
    private readonly string? _smokeAuthUser;
    private readonly string? _smokeAuthPass;
    private readonly CancellationTokenSource _probeCts = new();
    private readonly List<HttpClient> _probeClients = new();
    private IReadOnlyList<BrowserCookie>? _browserCookies;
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
    // True only when the transfer would target a verified downloadable
    // URL (or an explicit operator override). The confirmed download
    // never transfers an unverified landing page silently.
    private bool _resolutionOk;
    private bool _categoryChanged;
    private bool _programmaticCategory;
    private bool _dirEdited;
    // Programmatic writes to SaveDirBox must NOT count as user edits; the
    // dialog re-derives the destination as it resolves the file.
    private bool _programmaticDir;
    private bool _programmaticName;
    private bool _userTouchedName;
    private bool _startNow;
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

    private string EffectiveUserAgent =>
        _browserUserAgent.Length > 0 ? _browserUserAgent : _manualUserAgent;

    public FileInfoDialog(AppSettings settings, HttpClient http, string? presetUrl = null,
        bool smokeAutoStart = false, string? smokeAuthUser = null, string? smokeAuthPass = null,
        bool? smokeSaveLogin = null, bool smokeLater = false, string? presetQueue = null,
        bool eagerStart = false, int smokeEagerHoldMs = 0, bool smokeCancelEager = false,
        string? smokeEagerMoveDir = null, bool smokePreview = false,
        IReadOnlyList<BrowserCookie>? browserCookies = null, string? browserUserAgent = null,
        string? browserReferrer = null)
    {
        InitializeComponent();
        _settings = settings;
        _http = http;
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
            _probeCts.Cancel();
            EagerBytesAtClose = EagerRow?.Downloaded ?? 0;
            foreach (var client in _probeClients) client.Dispose();
            _probeClients.Clear();
        };
        if (smokeSaveLogin is { } savelogin) SaveLoginCheck.IsChecked = savelogin;
        // Prior URLs feed the editable URL combo; history is committed by the
        // MainWindow add path after the dialog closes with Start/Later.
        UrlBox.ItemsSource = settings.UrlHistory
            .Where(u => !string.IsNullOrWhiteSpace(u))
            .Take(20)
            .ToList();
        UrlBox.Text = presetUrl ?? "";
        var lanes = new List<string> { "General" };
        foreach (var lane in settings.NamedQueues)
        {
            if (!lanes.Contains(lane)) lanes.Add(lane);
        }
        if (!string.IsNullOrWhiteSpace(presetQueue) && !lanes.Contains(presetQueue))
        {
            lanes.Add(presetQueue);
        }
        QueueBox.ItemsSource = lanes;
        QueueBox.SelectedItem = string.IsNullOrWhiteSpace(presetQueue) ? "General" : presetQueue;
        CategoryBox.ItemsSource = _settings.DownloadOrganizationEnabled
            ? [.. ReaDM.Core.Organization.DownloadOrganizer.Categories]
            : CategoryTaxonomy.All.Select(c => c.Name).Append(CategoryTaxonomy.General.Name).ToArray();
        ConnectionsBox.ItemsSource = new[] { 1, 2, 4, 8, 16, 24, 32 };
        ConnectionsBox.SelectedItem = settings.ResolveConnectionsForUrl(presetUrl);
        if (!_settings.AllowCustomSaveLocations)
        {
            BrowseButton.IsEnabled = false;
            SaveDirBox.IsReadOnly = true;
            SaveDirBox.ToolTip = "Custom save locations are disabled in Options. Downloads use their category folder.";
        }
        var initialCategory = _settings.DownloadOrganizationEnabled
            ? ReaDM.Core.Organization.DownloadOrganizer.Other
            : CategoryTaxonomy.General.Name;
        SaveDirBox.TextChanged += (_, _) =>
        {
            // Programmatic writes during resolution/probes don't count as
            // user edits; the auto save-to must keep updating until the user
            // types or browses their own destination.
            if (_programmaticDir) return;
            if (IsLoaded) _dirEdited = true;
        };
        SetSaveDirSilently(CategorySaveDir(initialCategory));
        FileNameBox.TextChanged += (_, _) =>
        {
            _derivedName = FileNameBox.Text;
            FileNameBox.ToolTip = string.IsNullOrWhiteSpace(FileNameBox.Text) ? null : FileNameBox.Text;
            _userTouchedName = !_programmaticName;
            UpdatePreviewState();
        };
        TorrentPayloadOption.Checked += (_, _) => SyncTorrentMode();
        TorrentDescriptorOption.Checked += (_, _) => SyncTorrentMode();
        CategoryBox.SelectionChanged += (_, _) =>
        {
            // Only auto-update the save dir while the user has not typed one;
            // programmatic presets during construction do not count as a user choice.
            if (_programmaticCategory) return;
            _categoryChanged = true;
            if (!_dirEdited)
            {
                SetSaveDirSilently(CategorySaveDir((CategoryBox.SelectedItem as string) ?? "General"));
            }
        };
        _programmaticCategory = true;
        CategoryBox.SelectedItem = _settings.DownloadOrganizationEnabled
            ? ReaDM.Core.Organization.DownloadOrganizer.Other
            : CategoryTaxonomy.General.Name;
        _programmaticCategory = false;
        if (!string.IsNullOrWhiteSpace(presetUrl) && TryDeriveFromUrl(presetUrl))
        {
            _pendingProbe = true;
        }
    }

    private string CategorySaveDir(string categoryName)
    {
        if (_settings.DownloadOrganizationEnabled)
        {
            var root = string.IsNullOrWhiteSpace(_settings.OrganizationRoot)
                ? ReaDM.Core.Organization.DownloadOrganizer.DefaultRoot()
                : _settings.OrganizationRoot;
            return ReaDM.Core.Organization.DownloadOrganizer.ResolveCategoryDirectory(
                root, categoryName, _settings.OrganizationFolderNames,
                out _, createDirectory: false);
        }
        return CategoryTaxonomy.All.FirstOrDefault(c => c.Name == categoryName)
            ?.ResolveDir(_settings.DefaultDirectory) ?? _settings.DefaultDirectory;
    }

    private void SetSaveDirSilently(string dir)
    {
        _programmaticDir = true;
        SaveDirBox.Text = dir;
        _programmaticDir = false;
    }

    private string DetectOrganizerCategory(string fileName)
    {
        if (_settings.DownloadOrganizationEnabled)
            return ReaDM.Core.Organization.DownloadOrganizer.Categorize(fileName, _probeContentType);
        return CategoryTaxonomy.DetectCategory(fileName).Name;
    }

    private void UpdateSaveDirForDetectedFile(string fileName)
    {
        if (_categoryChanged || _dirEdited)
            return;
        var detected = DetectOrganizerCategory(fileName);
        _programmaticCategory = true;
        CategoryBox.SelectedItem = detected;
        _programmaticCategory = false;
        SetSaveDirSilently(CategorySaveDir(detected));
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
        var client = DownloadManager.BuildClient(null,
            UseAuth ? AuthUserBox.Text.Trim() : "",
            UseAuth ? AuthPassBox.Password : "",
            _browserReferrer, _browserCookies, userAgent, _probeTarget);
        _probeClients.Add(client);
        return client;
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
        if (TryDeriveFromUrl(UrlBox.Text))
        {
            BeginProbe();
        }
    }

    // Refresh re-resolves the URL exactly as tabbing away from the field
    // would — use this when metadata looks wrong (e.g. an 86.7 KB landing
    // page was probed before the resolution engine ran). The resolver then
    // replaces stale size/filename/probe text in place.
    private void OnRefreshUrl(object sender, RoutedEventArgs e)
    {
        if (TorrentPickerBorder.Visibility == Visibility.Visible)
        {
            // Refresh re-probes the descriptor URL exactly the same; the
            // picker setting persists, so we don't need a special re-route.
        }
        var url = UrlBox.Text?.Trim() ?? "";
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !IsSupportedUrl(uri))
        {
            SetInlineHint("Enter a valid http(s) or ftp URL before refreshing.");
            return;
        }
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

    private void SyncTorrentMode()
    {
        var payload = TorrentPayloadOption.IsChecked == true;
        // Only act when the dialog actually has a torrent pending; otherwise
        // this is a no-op (non-torrent URLs).
        if (_torrentDescriptorFileName is null) return;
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
            if (!_dirEdited)
            {
                SetSaveDirSilently(CategorySaveDir(detected));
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
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || !IsSupportedUrl(uri))
        {
            return false;
        }
        if (string.Equals(_probeTarget, uri.AbsoluteUri, StringComparison.OrdinalIgnoreCase))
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
        _probeTarget = uri.AbsoluteUri;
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
        _derivedName = DownloadManager.ExtractFileName(uri.AbsoluteUri);
        PrefillSavedLogin(uri);
        ConnectionsBox.SelectedItem = _settings.ResolveConnectionsForUrl(uri.AbsoluteUri);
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
            if (!_dirEdited)
            {
                SetSaveDirSilently(CategorySaveDir(detected));
            }
        }
        SetResolutionPending();
        return true;
    }

    // Provisional composition for the eager start: the dialog's current values
    // with a General lane and no description (both finalized on adoption).
    private Result? ComposeProvisional()
    {
        var urlText = UrlBox.Text.Trim();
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
        var dir = string.IsNullOrWhiteSpace(SaveDirBox.Text)
            ? CategorySaveDir(category)
            : SaveDirBox.Text.Trim();
        var conns = ConnectionsBox.SelectedItem is int c ? c : _settings.DefaultConnections;
        return new Result(effectiveUrl, category, dir, conns, null, name,
            UseAuth ? AuthUserBox.Text.Trim() : "",
            UseAuth ? AuthPassBox.Password : "",
            false, "General",
            _browserReferrer, _browserCookies, EffectiveUserAgent,
            "", null, null, _probeContentType);
    }

    private void TryStartEager()
    {
        // No eager transfer before the resolver verified what this URL
        // downloads. An eager row for an unverified landing page would
        // download the 86 KB HTML, not the resource the user wants.
        if (!_resolutionOk) return;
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

    private async void BeginProbe()
    {
        var tick = ++_probeTick;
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
                DialogResult = false;
                return;
            }
            SetResolutionPending();
            if (FtpProtocol.IsFtp(probeUri))
            {
                // FTP login is not an HttpClient credential: hand the dialog's
                // fields to the protocol client so the probe sees the same file
                // the confirmed transfer will request.
                var probeCredentials = FtpProtocol.CredentialsFor(probeUri, AuthUserBox.Text.Trim(), AuthPassBox.Password);
                var ftpProbe = await SegmentedDownloader.ProbeAsync(ProbeClient(), probeUri, probeCredentials, _probeCts.Token);
                _probeCts.Token.ThrowIfCancellationRequested();
                if (tick != _probeTick || _probeTarget is null) return;
                _probe = ftpProbe;
                _resolvedUrl = probeUri.AbsoluteUri;
                _resolutionOk = true;
                DescribeProbe(ftpProbe);
                SetResolutionInfo("FTP file", "Probed by the FTP protocol client.", ResolutionOutcome.Direct);
                FinishProbeAfterResolution(tick);
                return;
            }
            var resolution = await DownloadResolver.ResolveAsync(ProbeClient(), probeUri, _probeCts.Token);
            _probeCts.Token.ThrowIfCancellationRequested();
            if (tick != _probeTick || _probeTarget is null) return;
            ApplyResolution(resolution);
            FinishProbeAfterResolution(tick);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (tick != _probeTick) return;
            _resolutionOk = false;
            UpdateResolutionButtons();
            SetResolutionError("Resolution failed", ex.Message);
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
        ResolutionStateText.Text = "Identifying the actual downloadable file…";
        ResolutionStateText.Foreground = (Brush)FindResource("TextSecondaryBrush");
        ResolutionDetailText.Text = "";
        ResolutionDetailText.ToolTip = null;
        ResolutionTextPanel.Visibility = Visibility.Visible;
        CandidatesBox.Visibility = Visibility.Collapsed;
        TorrentPickerBorder.Visibility = Visibility.Collapsed;
        ResolutionActions.Visibility = Visibility.Collapsed;
        ProbeText.Text = "resolving…";
        ProbeText.ToolTip = null;
        ProbeText.Foreground = (Brush)FindResource("TextSecondaryBrush");
        UpdateResolutionButtons();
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
                    // A .torrent URL can legitimately be downloaded two ways:
                    // the payload via aria2c (the default), or the descriptor
                    // itself as a small plain-HTTP file. Persist the choice
                    // so the user's pick survives across torrent links.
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
                if (resolution.Kind == DownloadResolutionKind.LandingResolved)
                {
                    SetResolutionInfo("Landing page resolved", $"→ {resolution.FinalUrl}", ResolutionOutcome.Direct);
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
                _probe = null;
                _resolvedUrl = null;
                _resolutionOk = false;
                ResolutionActions.Visibility = Visibility.Collapsed;
                SetResolutionInfo("Multiple downloads found",
                    "Choose the intended file — ReaDM will not pick one.",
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
                _probe = null;
                _resolvedUrl = null;
                _resolutionOk = false;
                SetResolutionError("Resolution failed", resolution.Diagnostic);
                ProbeText.Text = "not resolved";
                ProbeText.Foreground = (Brush)FindResource("ErrorTextBrush");
                break;
        }
        UpdateResolutionButtons();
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
            if (!_dirEdited)
            {
                SetSaveDirSilently(CategorySaveDir(detected));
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

    private void UpdateResolutionButtons()
    {
        StartButton.IsEnabled = _resolutionOk;
        LaterButton.IsEnabled = _resolutionOk;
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
        if (Uri.TryCreate(UrlBox.Text, UriKind.Absolute, out var uri) && IsSupportedUrl(uri))
        {
            if (string.Equals(_probeTarget, uri.AbsoluteUri, StringComparison.OrdinalIgnoreCase))
            {
                // Same URL: re-run with the current auth fields (a fresh
                // client is built so new credentials are honoured).
                BeginProbe();
                return;
            }
            if (TryDeriveFromUrl(UrlBox.Text))
            {
                BeginProbe();
            }
        }
    }

    private void OnDownloadPageAnyway(object sender, RoutedEventArgs e)
    {
        var raw = UrlBox.Text?.Trim() ?? "";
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

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        // Clamp before first paint: the dialog must never appear partially
        // off-screen on a monitor edge or taskbar.
        WindowWorkArea.ClampIntoView(this, RootLayout, 520);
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

    private static bool IsSupportedUrl(Uri uri) => uri.Scheme is "http" or "https" or "ftp";

    // Trailing '/' marks an FTP directory URL. A query or fragment does not
    // make the directory request different, and no guess is made for URLs
    // without the slash because a file and a directory would be impossible to
    // distinguish safely before the listing answers.
    private static bool IsFtpDirectoryUrl(Uri uri) =>
        string.Equals(uri.Scheme, "ftp", StringComparison.OrdinalIgnoreCase)
        && uri.AbsolutePath.EndsWith("/", StringComparison.Ordinal);

    private void UpdatePreviewState()
    {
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
            return;
        }
        if (TarLikeExtensions.Contains(ext))
        {
            PreviewButton.IsEnabled = previewableTarget && _probe is not null
                                      && TarPreview.IsPreviewable(true, _probe.AcceptRanges, _probe.TotalSize);
            return;
        }
        PreviewButton.IsEnabled = previewableTarget
                                  && _probe is { AcceptRanges: true, TotalSize: >= 22 }
                                  && ZipLikeExtensions.Contains(ext);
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

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Choose save folder",
            FolderName = SaveDirBox.Text is { Length: > 0 } existing && Directory.Exists(existing)
                ? existing
                : _settings.DefaultDirectory
        };
        if (dialog.ShowDialog(this) == true)
        {
            // User explicitly chose a destination: subsequent resolution-time
            // auto-updates must not overwrite it.
            _programmaticDir = true;
            SaveDirBox.Text = dialog.FolderName;
            _programmaticDir = false;
            _dirEdited = true;
        }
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
        var rawUrl = UrlBox.Text?.Trim() ?? "";
        if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri)
            || !IsSupportedUrl(uri))
        {
            SetInlineHint("Enter a valid http(s) or ftp URL before starting.");
            return;
        }
        if (!_resolutionOk)
        {
            SetInlineHint("ReaDM has not verified this URL yet — resolve it (or pick a candidate / “Page anyway”) first.");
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
            DialogResult = true;
            return;
        }
        SetInlineHint("Enter a file name before starting.");
    }

    public bool TryGetResult(out Result result)
    {
        var original = UrlBox.Text.Trim();
        if (DialogResult != true
            || !_resolutionOk
            || !Uri.TryCreate(original, UriKind.Absolute, out var uri)
            || !IsSupportedUrl(uri))
        {
            result = null!;
            return false;
        }
        var finalUrl = _resolvedUrl ?? original;
        var name = FileNameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name)) name = _derivedName;
        var category = (CategoryBox.SelectedItem as string) ?? "General";
        var connections = ConnectionsBox.SelectedItem is int c ? c : _settings.DefaultConnections;
        var dir = string.IsNullOrWhiteSpace(SaveDirBox.Text)
            ? CategorySaveDir(category)
            : SaveDirBox.Text.Trim();
        var description = string.IsNullOrWhiteSpace(DescriptionBox.Text) ? null : DescriptionBox.Text.Trim();
        var queue = (QueueBox.SelectedItem as string) ?? "General";
        var (finalUser, finalPass) = UseAuth
            ? _settings.ResolveLoginForUrl(uri.AbsoluteUri, AuthUserBox.Text.Trim(), AuthPassBox.Password)
            : ("", "");
        var sourceUrl = string.Equals(finalUrl, original, StringComparison.OrdinalIgnoreCase) ? "" : original;
        result = new Result(finalUrl, category, dir, connections, description, name,
            finalUser, finalPass, UseAuth && SaveLoginCheck.IsChecked == true, queue,
            _browserReferrer, _browserCookies, EffectiveUserAgent, sourceUrl,
            _resolvedStreamType,
            _resolvedStreamType == "torrent" ? _torrentPayloadIndex : null,
            _probeContentType);
        return true;
    }
}

