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
        string Referrer = "", IReadOnlyList<BrowserCookie>? BrowserCookies = null, string UserAgent = "");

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
    private bool _categoryChanged;
    private bool _programmaticCategory;
    private bool _dirEdited;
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
        CategoryBox.ItemsSource = CategoryTaxonomy.All.Select(c => c.Name)
            .Append(CategoryTaxonomy.General.Name).ToArray();
        ConnectionsBox.ItemsSource = new[] { 1, 2, 4, 8, 16, 24, 32 };
        ConnectionsBox.SelectedItem = settings.ResolveConnectionsForUrl(presetUrl);
        SaveDirBox.Text = CategorySaveDir("General");
        SaveDirBox.TextChanged += (_, _) =>
        {
            // Programmatic writes during construction do not count as user edits.
            if (IsLoaded) _dirEdited = true;
        };
        FileNameBox.TextChanged += (_, _) =>
        {
            _derivedName = FileNameBox.Text;
            _userTouchedName = !_programmaticName;
            UpdatePreviewState();
        };
        CategoryBox.SelectionChanged += (_, _) =>
        {
            // Only auto-update the save dir while the user has not typed one;
            // programmatic presets during construction do not count as a user choice.
            if (_programmaticCategory) return;
            _categoryChanged = true;
            if (!_dirEdited)
            {
                SaveDirBox.Text = CategorySaveDir((CategoryBox.SelectedItem as string) ?? "General");
            }
        };
        _programmaticCategory = true;
        CategoryBox.SelectedItem = CategoryTaxonomy.General.Name;
        _programmaticCategory = false;
        if (!string.IsNullOrWhiteSpace(presetUrl) && TryDeriveFromUrl(presetUrl))
        {
            _pendingProbe = true;
        }
    }

    private string CategorySaveDir(string categoryName)
        => CategoryTaxonomy.All.FirstOrDefault(c => c.Name == categoryName)
            ?.ResolveDir(_settings.DefaultDirectory) ?? _settings.DefaultDirectory;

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

    internal void PrimeSaveDir(string dir) => SaveDirBox.Text = dir;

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
            var detected = CategoryTaxonomy.DetectCategory(_derivedName);
            _programmaticCategory = true;
            CategoryBox.SelectedItem = detected.Name;
            _programmaticCategory = false;
            // Keep the save dir in step with the derived category while the
            // user has not typed a directory of their own.
            if (!_dirEdited)
            {
                SaveDirBox.Text = CategorySaveDir(detected.Name);
            }
        }
        ProbeText.Text = "probing...";
        ProbeText.ToolTip = null;
        ProbeText.Foreground = (Brush)FindResource("TextSecondaryBrush");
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
        var name = FileNameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name)) name = _derivedName;
        if (string.IsNullOrWhiteSpace(name)) return null;
        var category = (CategoryBox.SelectedItem as string) ?? "General";
        var dir = string.IsNullOrWhiteSpace(SaveDirBox.Text)
            ? CategorySaveDir(category)
            : SaveDirBox.Text.Trim();
        var conns = ConnectionsBox.SelectedItem is int c ? c : _settings.DefaultConnections;
        return new Result(uri.AbsoluteUri, category, dir, conns, null, name,
            UseAuth ? AuthUserBox.Text.Trim() : "",
            UseAuth ? AuthPassBox.Password : "",
            false, "General",
            _browserReferrer, _browserCookies, EffectiveUserAgent);
    }

    private void TryStartEager()
    {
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
            // FTP login is not an HttpClient credential: hand the dialog's
            // fields to the protocol client so the probe sees the same file
            // the confirmed transfer will request.
            var probeCredentials = FtpProtocol.IsFtp(probeUri)
                ? FtpProtocol.CredentialsFor(probeUri, AuthUserBox.Text.Trim(), AuthPassBox.Password)
                : null;
            var probe = await SegmentedDownloader.ProbeAsync(ProbeClient(), probeUri, probeCredentials, _probeCts.Token);
            _probeCts.Token.ThrowIfCancellationRequested();
            if (tick != _probeTick || _probeTarget is null) return;
            DescribeProbe(probe);
            _probe = probe;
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
                    if (_smokeEagerMoveDir is { Length: > 0 } moved) SaveDirBox.Text = moved;
                    DialogResult = true;
                };
                hold.Start();
                return;
            }
            if (_smokeAutoStart)
            {
                DialogResult = true;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (tick != _probeTick) return;
            ProbeText.Text = "probe failed";
            ProbeText.ToolTip = ex.Message;
            ProbeText.Foreground = (Brush)FindResource("ErrorTextBrush");
        }
    }

    private void DescribeProbe(DownloadJournalData probe)
    {
        var size = probe.TotalSize switch
        {
            >= 1L << 30 => $"{probe.TotalSize / (double)(1L << 30):F2} GB",
            >= 1L << 20 => $"{probe.TotalSize / (double)(1L << 20):F1} MB",
            >= 1L << 10 => $"{probe.TotalSize / (double)(1L << 10):F1} KB",
            _ => $"{probe.TotalSize} B"
        };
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
            SaveDirBox.Text = dialog.FolderName;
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

    private void CloseWithMode(bool startNow)
    {
        var rawUrl = UrlBox.Text?.Trim() ?? "";
        if (Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri)
            && IsSupportedUrl(uri))
        {
            if (string.IsNullOrWhiteSpace(_derivedName))
            {
                _derivedName = DownloadManager.ExtractFileName(uri.AbsoluteUri);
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
        }
        MessageBox.Show(this, "Enter a valid http(s) or ftp URL and file name.", "Download File Info",
            MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    public bool TryGetResult(out Result result)
    {
        if (DialogResult != true
            || !Uri.TryCreate(UrlBox.Text.Trim(), UriKind.Absolute, out var uri)
            || !IsSupportedUrl(uri))
        {
            result = null!;
            return false;
        }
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
        result = new Result(uri.AbsoluteUri, category, dir, connections, description, name,
            finalUser, finalPass, UseAuth && SaveLoginCheck.IsChecked == true, queue,
            _browserReferrer, _browserCookies, EffectiveUserAgent);
        return true;
    }
}

