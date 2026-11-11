using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows.Media;
using ReaDM.Core.Engine;
using ReaDM.Core.Grabber;
using ReaDM.Core.Models;

namespace ReaDM.Shell;

public enum DownloadState
{
    Probing,
    Running,
    Paused,
    Completed,
    Cancelled,
    Error,
    Queued
}

public enum ProxyType
{
    HTTP,
    SOCKS4,
    SOCKS4a,
    SOCKS5
}

public enum DuplicateLinkAction
{
    Ask,
    Overwrite,
    Rename,
    Skip
}

// One named proxy profile ("profile set"): all fields live until edited via the
// ProxyProfilesDialog. The password is DPAPI-protected at rest in the local
// settings.json (SecretProtector, CurrentUser scope); the public property still
// yields plaintext to callers. Never written to logs, never synced anywhere.
public sealed class ProxyProfile
{
    private string _password = string.Empty;

    public string Name { get; set; } = "";
    public ProxyType Type { get; set; } = ProxyType.HTTP;
    public string Address { get; set; } = "";
    public int Port { get; set; }
    public string Username { get; set; } = "";

    /// <summary>Plaintext password for callers; assigning stores it protected.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Password
    {
        get => _password;
        set => _password = value ?? "";
    }

    /// <summary>
    /// Serialized form of <see cref="Password"/>: always DPAPI-protected. A legacy
    /// plaintext value is unprotected on read, so the next save writes ciphertext.
    /// </summary>
    [System.Text.Json.Serialization.JsonPropertyName("Password")]
    public string ProtectedPassword
    {
        get => ReaDM.Core.Models.SecretProtector.Protect(_password);
        set => _password = ReaDM.Core.Models.SecretProtector.Unprotect(value);
    }
}

public sealed class AppSettings
{
    public int DefaultConnections { get; set; } = 8;
    public int MaxConcurrentDownloads { get; set; } = 3;
    public string DefaultDirectory { get; set; } =
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) is { } profile && !string.IsNullOrEmpty(profile)
            ? Path.Combine(profile, "Downloads")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ReaDM");

    // Browser link takeover modifiers (Options > General > Keys). Defaults
    // match the connector's built-in behavior; Control == Ctrl/Cmd on Windows.
    public string ForceCaptureKey { get; set; } = SpecialKeyPolicy.DefaultForce;
    public string PreventCaptureKey { get; set; } = SpecialKeyPolicy.DefaultPrevent;

    // Blank means %LOCALAPPDATA%\ReaDM. Only fresh work goes here; existing
    // rows keep the journal path they already recorded.
    public string TempDirectory { get; set; } = "";

    public bool FirstRunDone { get; set; }
    public bool ShowTipsOnStartup { get; set; } = true;
    public int NextTipIndex { get; set; }
    public bool AutoStartWithWindows { get; set; }
    public bool ClipboardMonitoring { get; set; } = true;

    public List<ProxyProfile> ProxyProfiles { get; set; } = new();
    // Name of the profile stamped onto new downloads; "" = direct connection.
    public string DefaultProxyProfile { get; set; } = "";

    public List<SavedLogin> SavedLogins { get; set; } = new();

    public (string user, string pass) ResolveLoginForUrl(string? url, string? requestedUser = null, string? requestedPass = null)
    {
        if (!string.IsNullOrWhiteSpace(requestedUser))
        {
            return (requestedUser.Trim(), requestedPass ?? "");
        }
        if (!string.IsNullOrWhiteSpace(url) && SavedLogins is { Count: > 0 })
        {
            foreach (var login in SavedLogins)
            {
                if (login.Matches(url))
                {
                    return (login.Username, login.Password);
                }
            }
        }
        return ("", "");
    }

    // Folder-tree categories: user-defined category entries layered over the
    // fixed built-ins. A rooted SaveDir overrides <DefaultDirectory>\Dir.
    public List<UserCategory> CategoryTree { get; set; } = new();

    // Automatic category-based organization under a Windows root. On by
    // default: every downloads lands in its category folder (Documents,
    // Images, ..., Other) without the user creating anything. The root is
    // blank => Windows Downloads. Custom folder names are keyed by category
    // name and sanitized on read. Disabling reverts to flat routing exactly
    // as before; no files are ever moved by flipping this toggle.
    public bool DownloadOrganizationEnabled { get; set; } = true;
    public string OrganizationRoot { get; set; } = "";
    public Dictionary<string, string> OrganizationFolderNames { get; set; } = new();
    public bool AllowCustomSaveLocations { get; set; } = true;

    // Global aggregate speed limit for all running downloads, KB/s; 0 = off.
    public int SpeedLimitKbPerSec { get; set; }

    // Daily byte quota: counted from completed downloads; 0 = no quota.
    public long BytesQuotaPerDay { get; set; }
    public long BytesToday { get; set; }
    public string QuotaDayStamp { get; set; } = "";

    public bool ScheduleIdleEnabled { get; set; }
    public int ScheduleIdleMinutes { get; set; } = 1;
    public bool ScheduleDailyEnabled { get; set; }
    public string ScheduleDailyTime { get; set; } = "";
    public string LastScheduleTriggerDate { get; set; } = "";
    // After-action when a scheduler-triggered queue drains: "none" or "exit".
    public string ScheduleAfterAction { get; set; } = "none";

    // Task-table layout: column order, hidden columns, widths.
    public TableLayoutState TableLayout { get; set; } = new();

    // Tray behavior: closing the main window parks it in the notification
    // area instead of exiting; the floating drop basket visibility persists.
    public bool CloseToTray { get; set; }
    public bool DropTargetVisible { get; set; }

    // Painted ScheduleGrid state. Additive and normalized on every access;
    // older settings.json files simply have no entries. Snapshots keep their
    // own week boundaries and local weekday/slot mask, so opening the schedule
    // after a restart restores exactly what the user painted.
    public List<ScheduledPainter> ScheduledPainters { get; set; } = new();

    // Main window placement saved from RestoreBounds on close; null means use
    // the XAML default (1135x719 centered). Maximized restores the saved
    // normal bounds, not the full-screen rectangle.
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public bool WindowMaximized { get; set; }

    // User-created named download queues; "General" is always implicit.
    public List<string> NamedQueues { get; set; } = new();

    // Per-queue scheduler settings. "General" is the built-in main queue;
    // every NamedQueues lane gets an entry when first seen. Kept alongside
    // NamedQueues for backward compatibility with older settings files.
    public List<QueueDefinition> Queues { get; set; } = new();

    // Add-dialog URL history: most-recent-first, deduplicated, capped by the
    // commit path in MainWindow (CommitUrlHistory).
    public List<string> UrlHistory { get; set; } = new();

    // Per-completion action (none | open-file | open-folder) applied when a
    // task's edge to Completed fires; separate from the scheduler after-action.
    public string CompletedFileAction { get; set; } = "none";

    // Delete-from-disk confirmation prompt (Remove+delete tasks). Task-only
    // removal is never prompted.
    public bool ConfirmDeleteFiles { get; set; } = true;

    // Eager pre-transfer: while the File Info dialog is open the download
    // already starts, so bytes accumulate before Start is pressed. Default OFF:
    // bytes must not accumulate before an explicit Start/Download action
    // (owner decision 2026-11-08). Opt in via Options; Start still adopts an
    // in-flight row.
    public bool StartImmediatelyWhileInfo { get; set; } = false;

    // Start-dialog behavior for implicit intakes (browser capture, clipboard,
    // dropped links). Manual Add URL always opens the dialog because that is
    // where the URL is typed. Queue-only leaves implicit adds waiting in the
    // General lane instead of pumping them; an explicit Start/Download action
    // still starts normally.
    public bool ShowStartDialog { get; set; } = true;
    public bool AddToQueueOnly { get; set; } = false;

    public string ManualUserAgent { get; set; } = "";

    // Automatic browser/clipboard capture policy (Options -> File types):
    // allowed extensions plus site/address exclusions. Explicit user actions
    // (context menu, media panel, manual Add URL, drop target, CLI) bypass it.
    public CaptureRuleSet CaptureRules { get; set; } = new();

    // Browser media panel policy: hide the pill when every known stream size
    // is below this many megabytes (0 = always show), and allow transport
    // stream output. With TS off, direct .ts candidates are hidden and HLS
    // transport streams are delivered as MP4.
    public int MediaPanelMinSizeMb { get; set; } = 1;
    public bool MediaPanelAllowTs { get; set; } = true;

    // Resume integrity: a Last-Modified-only change normally restarts the
    // partial download. This option deliberately ignores that one validator
    // for servers that synthesize a fresh timestamp per request.
    public bool IgnoreModificationTimeOnResume { get; set; }

    // Duplicate-link handling for user-facing adds: ask | overwrite | rename | skip.
    public string DuplicateLinkPolicy { get; set; } = "ask";

    // Per-completion extras (M19 cluster): sound, server Last-Modified stamp,
    // and an external antivirus command ({file} placeholder = target path).
    // Per-server connection exceptions (IDM Connection -> Exceptions table).
    public List<ServerConnectionException> ServerExceptions { get; set; } = new();

    public int ResolveConnectionsForUrl(string? url, int? requestedConnections = null)
    {
        if (!string.IsNullOrWhiteSpace(url) && ServerExceptions is { Count: > 0 })
        {
            foreach (var ex in ServerExceptions)
            {
                if (ex.Matches(url))
                {
                    var max = Math.Clamp(ex.MaxConnections, 1, 32);
                    return requestedConnections.HasValue
                        ? Math.Min(requestedConnections.Value, max)
                        : max;
                }
            }
        }
        return requestedConnections ?? DefaultConnections;
    }

    // Per-event sound notifications (IDM Options -> Sounds tab).
    public SoundSettings Sounds { get; set; } = new();

    public bool PlayCompletionSound
    {
        get => Sounds.DownloadComplete.Enabled;
        set => Sounds.DownloadComplete.Enabled = value;
    }
    public bool ApplyServerTimestamp { get; set; } = false;
    public bool AvEnabled { get; set; } = false;
    public string AvCommand { get; set; } = "";
    public string AvParameters { get; set; } = "{file}";

    // Download progress/complete dialog presentation: "show", "minimized" or
    // "never"; the complete dialog can be suppressed independently.
    public string ProgressStartView { get; set; } = "show";
    public bool ShowDownloadCompleteDialog { get; set; } = true;
    // "Download payload (ISO)" = start aria2c for the descriptor's payload
    // file; "Download .torrent" = fetch the descriptor as a plain HTTP file.
    // Persisted so the user's choice survives across links.
    public bool TorrentPayloadAsDefault { get; set; } = true;
    // "Shutdown System When All Downloads Complete" arm (AB DM semantics,
    // On Completion tab, queue-level). Fires only after every row reaching a
    // non-terminal state in this session ends in Completed (never on
    // Error/Cancelled).
    public bool ShutdownWhenAllComplete { get; set; }

    // UI language: one of the shipped locale codes (en, es, de, fr, ru).
    // Empty means English, so existing settings files stay valid.
    public string UiLanguage { get; set; } = "";

    // Appearance: task-table font family/size (0 = unset) and a "dark"/"light"
    // color scheme for the chrome surfaces named in ApplyAppearance.
    public string AppearanceFontFamily { get; set; } = "Segoe UI";
    public double AppearanceFontSize { get; set; }
    public string AppearanceTheme { get; set; } = "dark";
    // Toolbar: IDM-style 4 styles and the visible command set.
    public int ToolbarStyle { get; set; } = 1; // 0 icons only, 1 small buttons+text, 2 large buttons+text, 3 large buttons
    public List<string> ToolbarItems { get; set; } =
        new() { "resume", "stop", "clear-completed", "grabber", "import", "export", "appearance", "settings" };

    // Options > Connection: the "Connection Type/Speed" dropdown. Metadata the
    // user selects; the engine always transfers at the configured connection
    // count, so this value is stored and displayed only. "auto" = default.
    public string ConnectionProfile { get; set; } = "auto";

    // Options > Proxy/Socks: per-protocol routing. Each field names a
    // ProxyProfile applied to that URL scheme; empty means "fall back to
    // DefaultProxyProfile". Rows stamped with an explicit profile keep it.
    public string ProxyProfileHttp { get; set; } = "";
    public string ProxyProfileHttps { get; set; } = "";
    public string ProxyProfileFtp { get; set; } = "";
    public string ProxyProfileSocks { get; set; } = "";

    // Options > Proxy/Socks: "Get System..." / PAC support. When on, HTTP(S)
    // clients route through the Windows system proxy, which resolves PAC and
    // WPAD scripts exactly as Edge/Chrome do on this machine.
    public bool UseSystemProxy { get; set; }

    // Options > Connection: Download Limits window. "day" (default) is the
    // MB/day quota; "hour" meters the same cap per clock hour (IDM "MB/h").
    public string QuotaWindow { get; set; } = "day";
    public long BytesThisHour { get; set; }
    public string QuotaHourStamp { get; set; } = "";

    // Options > Save To: remember the folder the user last chose for each
    // category (IDM "Change folder for ... on last selected"). The Add/File
    // Info dialog writes an entry when CategoryDirMemory is on; the Manage
    // dialog can clear them back to the category default.
    public bool CategoryDirMemory { get; set; } = true;
    public Dictionary<string, string> CategoryDirOverrides { get; set; } = new();

    // Options > Browser Integration: browsers added by the user (Chromium forks,
    // portable builds) with the executable path and HKCU vendor key derived from
    // it. Built-ins are resolved at runtime and are never persisted.
    public List<UserBrowserTarget> BrowserTargets { get; set; } = new();

    // Update check (FF-0012): opt-in and unconfigured by default. An empty
    // UpdateFeedUrl means the check is never attempted and no network call is
    // ever made; the owner fills this with the public releases feed URL once
    // the repository is published (docs record that endpoint as pending).
    // These keys are additive, so an existing settings.json loads unchanged.
    public string UpdateFeedUrl { get; set; } = "";

    // Once-a-day background check on non-smoke launches. Off by default and
    // additive, so nothing changes for existing installs.
    public bool CheckForUpdatesDaily { get; set; }

    // When the last update check ran (UTC); null when never checked. Only this
    // value is persisted; feed bodies are never written to disk.
    public DateTime? LastUpdateCheckUtc { get; set; }

    // Saved Site Grabber projects. Definitions only; crawl results live in
    // %LOCALAPPDATA%\ReaDM\grabber\<id>.json (GrabberProjectStore).
    public List<GrabberProject> GrabberProjects { get; set; } = new();

    private static string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ReaDM", "settings.json");

    // The localisation smoke snapshots and restores this exact file so proving
    // the persisted language never changes the user's real settings.
    internal static string SettingsFilePath => SettingsPath;

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath)) ?? new AppSettings();
                loaded.ScheduledPainters ??= new List<ScheduledPainter>();
                loaded.OrganizationFolderNames ??= new Dictionary<string, string>();
                return loaded;
            }
        }
        catch
        {
        }
        return new AppSettings();
    }

    public void Save()
    {
        ScheduledPainters ??= new List<ScheduledPainter>();
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}

// One row per download. Engine events arrive on worker threads and only update
// the internal counters under a small lock; the UI timer calls RefreshUi on
// the main thread to compute derived display strings and raise INPC.


// One user-defined folder-tree category. Name is unique; Extensions is a
// lowercase extension list (no dots); SaveDir may be rooted (absolute) or a
// subfolder of the default download directory.
// A browser the user added through Options > Browser Integration: the chosen
// executable and the HKCU vendor key derived from its path.
public sealed class UserBrowserTarget
{
    public string Name { get; set; } = "";
    public string ExePath { get; set; } = "";
    public string VendorPath { get; set; } = "";
    public bool Chromium { get; set; } = true;
}

public sealed class UserCategory
{
    public string Name { get; set; } = "";
    public string SaveDir { get; set; } = "";
    public List<string> Extensions { get; set; } = new();
}

// One queue's scheduler configuration. The built-in "General" lane is the
// main download queue; every other lane is a custom queue. Only custom queues
// may switch to periodic synchronization (IDM rule). Times are local HH:MM;
// empty StartTime means the queue is manual-only.
public sealed class QueueDefinition
{
    public string Name { get; set; } = "";
    public bool IsPeriodic { get; set; }
    public string StartTime { get; set; } = "";
    public string StopTime { get; set; } = "";
    public int PeriodMinutes { get; set; } = 60;
    // 0 = unlimited retries (the reference defaults to endless 30 s retries).
    public int RetryLimit { get; set; }
    // none | exit | shutdown | sleep | hibernate | open-file | hangup
    public string AfterAction { get; set; } = "none";
    public string AfterActionFile { get; set; } = "";
    public bool ForceClose { get; set; }
    public bool WakeToStart { get; set; } = true;
    // Daily guard for a one-time schedule (yyyy-MM-dd).
    public string LastStartDay { get; set; } = "";

    public QueueDefinition Clone() => new()
    {
        Name = Name,
        IsPeriodic = IsPeriodic,
        StartTime = StartTime,
        StopTime = StopTime,
        PeriodMinutes = PeriodMinutes,
        RetryLimit = RetryLimit,
        AfterAction = AfterAction,
        AfterActionFile = AfterActionFile,
        ForceClose = ForceClose,
        WakeToStart = WakeToStart,
        LastStartDay = LastStartDay
    };
}

// One connection's slice of the overall progress bar. Values are normalized
// 0..1 against the file size so the custom bar can paint every worker's chunk
// in a single render pass.
public sealed class DownloadSegment
{
    public double Start { get; init; }
    public double End { get; init; }
    public double Ratio { get; init; }
}

public sealed class DownloadRow : INotifyPropertyChanged
{
    public string Url { get; set; } = string.Empty;
    // Settable so the probe-time collision hardening can resolve a fresh row's
    // target to a free name (e.g. "f (1).bin") before any write. Resumable rows
    // keep their journal-recorded path untouched.
    public string TargetPath
    {
        get => _targetPath;
        internal set
        {
            if (string.Equals(_targetPath, value, StringComparison.Ordinal)) return;
            _targetPath = value;
            OnPropertyChanged(nameof(TargetPath));
            OnPropertyChanged(nameof(FileNameText));
            OnPropertyChanged(nameof(SavePathText));
            OnPropertyChanged(nameof(FileTooltipText));
            OnPropertyChanged(nameof(IdentityMetaText));
            OnPropertyChanged(nameof(MediaTypeBadgeText));
            OnPropertyChanged(nameof(MediaTypeBadgeBackground));
            OnPropertyChanged(nameof(MediaTypeBadgeForeground));
        }
    }
    public string JournalPath { get; init; } = string.Empty;
    public int Connections { get; internal set; }
    // "hls" for segmented stream captures; "" for a plain HTTP file.
    public string StreamType { get; init; } = "";
    // 1-based file index of the selected payload inside the .torrent
    // descriptor (matches aria2's --select-file / --index-out index). Null
    // for non-torrent rows; 1 for single-file torrents.
    public int? TorrentPayloadIndex { get; init; }
    // Per-download thread-count policy: false = use the row's own Connections
    // value (default); true = follow the global per-URL resolution at run
    // time. AB DM's "Use Global Settings" toggle.
    public bool ConnectionsUseGlobal { get; internal set; }
    // Per-download speed limit in KB/s; null = Unlimited for this row (the
    // global aggregate cap, if set in Options, still applies to everything).
    public int? SpeedLimitKbPerSec { get; internal set; }
    // Per-download "Shutdown System On Completion" toggle (AB DM's On
    // Completion tab). Only fires for a completed (not error/cancelled) row.
    public bool ShutdownOnComplete { get; internal set; }
    // Tri-state: null = follow the global ShowDownloadCompleteDialog
    // setting; explicit true/false overrides it for this row only.
    public bool? ShowCompletionDialog { get; internal set; }
    public string DashVideoId { get; internal set; } = "";
    public string DashAudioId { get; internal set; } = "";
    public string DashTextId { get; internal set; } = "";
    private string _category = "General";
    public string Category
    {
        get => _category;
        set
        {
            if (string.Equals(_category, value, StringComparison.Ordinal)) return;
            _category = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CategoryText));
            OnPropertyChanged(nameof(CategoryIconGeometry));
            OnPropertyChanged(nameof(CategoryColorBrush));
            OnPropertyChanged(nameof(CategoryTileBrush));
            OnPropertyChanged(nameof(CategoryLabel));
            OnPropertyChanged(nameof(IdentityMetaText));
            OnPropertyChanged(nameof(MediaTypeBadgeText));
            OnPropertyChanged(nameof(MediaTypeBadgeBackground));
            OnPropertyChanged(nameof(MediaTypeBadgeForeground));
        }
    }
    public string CategoryText => Category;
    public string CategoryLabel => string.IsNullOrWhiteSpace(Category) ? "General" : Category;
    private string? _description;
    public string? Description
    {
        get => _description;
        set
        {
            if (string.Equals(_description, value, StringComparison.Ordinal)) return;
            _description = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DescriptionText));
            OnPropertyChanged(nameof(MediaTypeBadgeText));
            OnPropertyChanged(nameof(MediaTypeBadgeBackground));
            OnPropertyChanged(nameof(MediaTypeBadgeForeground));
            OnPropertyChanged(nameof(FileTooltipText));
        }
    }
    public string? ErrorMessage => _errorMessage;
    // Row provenance from the intake source: the referring page and the URL of
    // the document the link came from (browser capture); empty when unknown.
    private string _referrer = "";
    public string Referrer
    {
        get => _referrer;
        set
        {
            var next = value ?? "";
            if (string.Equals(_referrer, next, StringComparison.Ordinal)) return;
            _referrer = next;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ReferrerText));
            OnPropertyChanged(nameof(HasReferrer));
            OnPropertyChanged(nameof(ReferrerTooltipText));
        }
    }
    public string ParentUrl { get; set; } = "";
    // Original URL before any redirect chain resolution. The resolved URL is
    // Url; the landing page is Referrer. Persisted for history/export fidelity.
    public string SourceUrl { get; init; } = "";
    // Set when the last engine run started (fresh probe or journal resume).
    public DateTime? LastAttemptUtc { get; private set; }
    internal void StampLastAttempt(DateTime utc) => LastAttemptUtc = utc;
    // Transfer timing: wall-clock start/finish for the latest run plus active
    // Running milliseconds, accumulated across pause/resume cycles. Probe time
    // is intentionally excluded so the average speed reflects transfer only.
    public DateTime? StartedUtc { get; private set; }
    public DateTime? CompletedUtc { get; private set; }
    // Proxy profile stamped onto the row at add time; the manager builds a
    // cached HttpClient per profile so journal runs use the same route.
    public string ProxyProfileName { get; internal set; } = "";
    // Site credentials bound to the row at add time (empty = anonymous).
    public string AuthUser { get; internal set; } = "";
    public string AuthPass { get; internal set; } = "";
    // Cookies scoped to the download URL. Browser captures carry their own
    // User-Agent; manual adds use AppSettings.ManualUserAgent (empty = the
    // HTTP client default). Legacy persisted rows may have neither.
    public List<BrowserCookie> BrowserCookies { get; internal set; } = new();
    public string UserAgent { get; internal set; } = "";

    internal readonly object _lock = new();
    private string _targetPath = string.Empty;
    private long _downloaded;
    private long _total;
    private DownloadState _state = DownloadState.Probing;
    private string? _errorMessage;
    private List<(long ticks, long bytes)> _ticks = new();
    private long _activeStartedTicks;
    private long _activeElapsedTicks;
    // Monotonic display floor: the highest percentage this run has shown, so a
    // growing size estimate can never walk the bar or readout backward. It
    // resets only when a run genuinely restarts from zero (fresh start,
    // retry, redownload) - a resume reports seeded bytes and keeps it.
    private double _percentFloor;
    // True while the reported total is a live estimate (yt-dlp "~" sizes);
    // SizeText prefixes those with ~ until an exact total arrives.
    private bool _totalIsEstimate;
    // Optional stage label for multi-stream jobs ("Downloading video (1/2)",
    // "Downloading audio (2/2)", "Merging streams...").
    private string? _phaseText;

    private string FileName => Path.GetFileName(TargetPath);
    public DownloadState State
    {
        get => _state;
        set
        {
            if (_state == value) return;
            _state = value;
            OnPropertyChanged();
            RefreshUi();
        }
    }
    public long TotalSize { get { lock (_lock) return _total; } }
    public long Downloaded { get { lock (_lock) return _downloaded; } }
    public bool IsPauseRequested { get; internal set; }
    // True when the user paused this row by hand (row menu / toolbar / shortcut)
    // rather than the queue scheduler or the quota limiter. A manual pause is a
    // decision that stays out of the queue's reach: the lane can drain, but the
    // row is never retried or resumed by the scheduler.
    internal bool ManualPause { get; set; }
    // True while the row waits in the lane queue without ever being started
    // (Add Later / CLI /a). A deferred row holds its place in the queue but the
    // pump must not start it: it runs only on an explicit Resume or lane Start.
    internal bool IsDeferred { get; set; }
    // Non-persisted one-shot: set when a running row is paused only so a
    // delete or overwrite can settle it before removal. The pause sound is a
    // user-facing cue for a real pause, not for a row that is going away.
    internal bool SuppressPauseSound { get; set; }
    // True while the row has not yet been probed and the queued launch must
    // probe first; resumed rows run journal-backed without a probe.
    internal bool NeedsFreshProbe { get; set; }

    // Last resume-integrity decision applied to this row; null when the row
    // took the fresh-probe path (or has not run since restore).
    public ResumeDecision? LastResumeDecision { get; internal set; }

    // Unconfirmed browser batches stay held: listed and persisted, but excluded
    // from every automatic scheduler path. An explicit start (Resume, Start
    // Queue, Resume Queue) clears it in Enqueue.
    public bool IsHeld { get; internal set; }

    // One-shot redownload intent: an explicit redownload rewrites THIS target
    // path (junk replace), while a plain fresh add still collides safely.
    internal bool ForceOverwrite { get; set; }
    // Set when a stream row is removed while its run is still winding down:
    // the run deletes its resumable work directory when it settles.
    internal bool DiscardStreamWorkOnFinish { get; set; }
    // Site Grabber overwrite intent: the project planned this exact path and a
    // fresh run must replace the old file instead of renaming around it.
    public bool AllowOverwrite { get; init; }
    internal int RunGeneration;

    public string FileNameText => FileName;
    public override string ToString() => FileNameText;
    public string SizeText => (_totalIsEstimate ? "~" : "") + HumanSize(Math.Max(_total, _downloaded));
    public string PercentText => _total <= 0 && _downloaded <= 0 ? "--" : $"{Percent:F1}%";
    public double Percent
    {
        get
        {
            if (_total <= 0 && _downloaded <= 0) return 0;
            var current = Math.Min(100.0, 100.0 * _downloaded / Math.Max(Math.Max(_total, _downloaded), 1));
            return Math.Max(current, _percentFloor);
        }
    }
    public string ConnectionsText => State is DownloadState.Running ? $"{Connections} conns" : "-";
    // Queue marker: numbered queue label while the row waits in the pending
    // queue (our single scheduler queue), blank while active or terminal.
    // Queue marker: associated named queue lane render, sorted and reported through the queue column.
    private string _queue = "General";
    public string Queue
    {
        get => _queue;
        set
        {
            var next = string.IsNullOrWhiteSpace(value) ? "General" : value;
            if (string.Equals(_queue, next, StringComparison.Ordinal)) return;
            _queue = next;
            RaiseQueueChanged();
        }
    }
    public string QueueText => Queue;
    public string QueueDisplayShort => Queue switch
    {
        "General" => "Main Queue",
        "Synchronization queue" => "Sync Queue",
        _ => Queue
    };
    // Empty for ordinary adds; the Grabber project id for rows that came from
    // a checked Grabber file. Persisted with the row so the rail keeps grouping
    // downloads after a restart.
    public string SourceProject { get; set; } = "";
    internal void RaiseQueueChanged()
    {
        OnPropertyChanged(nameof(Queue));
        OnPropertyChanged(nameof(QueueText));
        OnPropertyChanged(nameof(QueueDisplayShort));
        OnPropertyChanged(nameof(TelemetrySecondaryText));
    }
    public string DescriptionText
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Description))
            {
                return MediaTypeBadgeText;
            }
            if (!Description.Contains("[Audio only]") && !Description.Contains("[No Audio]") && !Description.Contains("[Video (no audio)]") && !Description.Contains("[Video + Audio]"))
            {
                return $"{MediaTypeBadgeText} {Description}";
            }
            return Description;
        }
    }

    public string MediaTypeTag
    {
        get
        {
            var fn = FileNameText;
            var desc = Description;
            if (!string.IsNullOrEmpty(fn) && (fn.EndsWith(".srt", StringComparison.OrdinalIgnoreCase) || fn.EndsWith(".vtt", StringComparison.OrdinalIgnoreCase) || fn.EndsWith(".sub", StringComparison.OrdinalIgnoreCase) || fn.EndsWith(".ass", StringComparison.OrdinalIgnoreCase) || fn.EndsWith(".ttml", StringComparison.OrdinalIgnoreCase))
                || (desc != null && (desc.Contains("[Subtitle", StringComparison.OrdinalIgnoreCase) || desc.Contains("[SRT", StringComparison.OrdinalIgnoreCase) || desc.Contains("[VTT", StringComparison.OrdinalIgnoreCase) || desc.Contains("Subtitle", StringComparison.OrdinalIgnoreCase))))
            {
                return "sub";
            }

            if (!string.IsNullOrEmpty(fn) && (fn.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) || fn.EndsWith(".doc", StringComparison.OrdinalIgnoreCase) || fn.EndsWith(".docx", StringComparison.OrdinalIgnoreCase) || fn.EndsWith(".xls", StringComparison.OrdinalIgnoreCase) || fn.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) || fn.EndsWith(".ppt", StringComparison.OrdinalIgnoreCase) || fn.EndsWith(".pptx", StringComparison.OrdinalIgnoreCase) || fn.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) || fn.EndsWith(".epub", StringComparison.OrdinalIgnoreCase))
                || (desc != null && desc.Contains("[Document]", StringComparison.OrdinalIgnoreCase)))
            {
                return "doc";
            }

            if (!string.IsNullOrEmpty(fn) && (fn.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || fn.EndsWith(".rar", StringComparison.OrdinalIgnoreCase) || fn.EndsWith(".7z", StringComparison.OrdinalIgnoreCase) || fn.EndsWith(".tar", StringComparison.OrdinalIgnoreCase) || fn.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) || fn.EndsWith(".iso", StringComparison.OrdinalIgnoreCase))
                || (desc != null && desc.Contains("[Archive]", StringComparison.OrdinalIgnoreCase)))
            {
                return "archive";
            }

            if (!string.IsNullOrEmpty(fn) && (fn.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || fn.EndsWith(".msi", StringComparison.OrdinalIgnoreCase) || fn.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
                || (desc != null && desc.Contains("[Program]", StringComparison.OrdinalIgnoreCase)))
            {
                return "file";
            }

            if (Category == "Music" || StreamType == "music"
                || (!string.IsNullOrEmpty(fn) && (fn.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase) || fn.EndsWith(".m4a", StringComparison.OrdinalIgnoreCase) || fn.EndsWith(".flac", StringComparison.OrdinalIgnoreCase) || fn.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) || fn.EndsWith(".opus", StringComparison.OrdinalIgnoreCase) || fn.EndsWith(".aac", StringComparison.OrdinalIgnoreCase)))
                || (desc != null && (desc.Contains("Audio only", StringComparison.OrdinalIgnoreCase) || desc.Contains("[Audio", StringComparison.OrdinalIgnoreCase)))
                || DashVideoId == "audio")
            {
                return "audio";
            }

            if ((desc != null && (desc.Contains("no audio", StringComparison.OrdinalIgnoreCase) || desc.Contains("Video only", StringComparison.OrdinalIgnoreCase)))
                || (StreamType == "hls" && string.IsNullOrEmpty(DashAudioId) && (Url.Contains("/avc1/") || Url.Contains("video-only") || fn.Contains("(no audio)", StringComparison.OrdinalIgnoreCase)))
                || (Url.Contains("itag=137") || Url.Contains("itag=136") || Url.Contains("itag=135") || Url.Contains("itag=134") || Url.Contains("itag=133") || Url.Contains("itag=160") || Url.Contains("itag=399") || Url.Contains("itag=398") || Url.Contains("itag=248") || Url.Contains("itag=247") || Url.Contains("itag=313")))
            {
                return "video";
            }

            if (Category == "Video" || StreamType is "hls" or "dash" or "youtube" or "ytdl" || (!string.IsNullOrEmpty(fn) && (fn.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) || fn.EndsWith(".mkv", StringComparison.OrdinalIgnoreCase) || fn.EndsWith(".webm", StringComparison.OrdinalIgnoreCase) || fn.EndsWith(".ts", StringComparison.OrdinalIgnoreCase))))
            {
                return "both";
            }

            return "file";
        }
    }

    public string MediaTypeBadgeText => MediaTypeTag switch
    {
        "sub" => FileNameText.EndsWith(".srt", StringComparison.OrdinalIgnoreCase) ? "[SRT]" : "[Subtitle]",
        "doc" => "[Document]",
        "archive" => "[Archive]",
        "file" => "[File]",
        "audio" => "[Audio only]",
        "video" => "[No Audio]",
        _ => "[Video + Audio]"
    };

    public System.Windows.Media.Brush MediaTypeBadgeBackground => MediaTypeTag switch
    {
        "sub" => new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(50, 6, 182, 212)),
        "doc" => new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(50, 59, 130, 246)),
        "archive" => new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(50, 100, 116, 139)),
        "file" => new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(50, 71, 85, 105)),
        "audio" => new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(50, 139, 92, 246)),
        "video" => new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(60, 245, 158, 11)),
        _ => new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(50, 16, 185, 129))
    };

    public System.Windows.Media.Brush MediaTypeBadgeForeground => MediaTypeTag switch
    {
        "sub" => new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(34, 211, 238)),
        "doc" => new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(147, 197, 253)),
        "archive" => new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(203, 213, 225)),
        "file" => new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(226, 232, 240)),
        "audio" => new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(196, 181, 253)),
        "video" => new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(252, 211, 77)),
        _ => new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(110, 231, 183))
    };

    public System.Windows.Visibility MediaTypeBadgeVisibility => System.Windows.Visibility.Visible;

    public string FileTooltipText =>
        $"{FileNameText}\nType: {(MediaTypeTag == "sub" ? "Subtitle file" : MediaTypeTag == "doc" ? "Document" : MediaTypeTag == "archive" ? "Archive" : MediaTypeTag == "file" ? "File" : MediaTypeTag == "audio" ? "Audio only" : MediaTypeTag == "video" ? "Video only (no audio)" : "Video + Audio")}\nSize: {SizeText}\nStatus: {StatusText}\nFolder: {SavePathText}";

    public string SavePathText => TargetPath;
    public string ReferrerText => Referrer;
    public string ParentText => ParentUrl;
    public string LastAttemptText => LastAttemptUtc is { } t
        ? t.ToLocalTime().ToString("MMM dd HH:mm", System.Globalization.CultureInfo.InvariantCulture)
        : "--";
    public long Remaining => Math.Max(_total - _downloaded, 0);
    public string StatusText
    {
        get
        {
            return State switch
            {
                DownloadState.Probing => "probing...",
                DownloadState.Running => _errorMessage ?? "downloading...",
                DownloadState.Paused when IsHeld => "held (waiting for confirmation)",
                DownloadState.Paused => "paused (resumable)",
                DownloadState.Completed => "Complete",
                DownloadState.Cancelled => "cancelled",
                DownloadState.Error => "error: " + (_errorMessage ?? "?"),
                DownloadState.Queued => "queued",
                _ => "?"
            };
        }
    }
    public string CategoryIconGeometry => CategoryGlyphs.For(Category);
    public string CategoryColorBrush => CategoryGlyphs.AccentFor(Category);

    // ---- Obsidian row surface ------------------------------------------------
    // All of these are presentation-only projections of the existing model so
    // the composite row can bind without a value converter chain per cell.
    private static readonly Brush RunningStateBrush = FrozenBrush(0x3B, 0x82, 0xF6);
    private static readonly Brush RunningTintBrush = FrozenBrush(0x3B, 0x82, 0xF6, 0x24);
    private static readonly Brush ProbingStateBrush = FrozenBrush(0x06, 0xB6, 0xD4);
    private static readonly Brush ProbingTintBrush = FrozenBrush(0x06, 0xB6, 0xD4, 0x20);
    private static readonly Brush PausedStateBrush = FrozenBrush(0xFB, 0xBF, 0x24);
    private static readonly Brush PausedTintBrush = FrozenBrush(0xF5, 0x9E, 0x0B, 0x1A);
    private static readonly Brush CompleteStateBrush = FrozenBrush(0x34, 0xD3, 0x99);
    private static readonly Brush CompleteTintBrush = FrozenBrush(0x10, 0xB9, 0x81, 0x14);
    private static readonly Brush ErrorStateBrush = FrozenBrush(0xF8, 0x71, 0x71);
    private static readonly Brush ErrorTintBrush = FrozenBrush(0xEF, 0x44, 0x44, 0x1F);
    private static readonly Brush ErrorProgressBrush = FrozenBrush(0xEF, 0x44, 0x44);
    private static readonly Brush MutedStateBrush = FrozenBrush(0x9C, 0xA3, 0xAF);
    private static readonly Brush MutedTintBrush = FrozenBrush(0x9C, 0xA3, 0xAF, 0x18);

    private static Brush FrozenBrush(byte r, byte g, byte b, byte a = 0xFF)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    public string HostText
    {
        get
        {
            if (!Uri.TryCreate(Url, UriKind.Absolute, out var uri)) return "download";
            var host = uri.Host;
            if (host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) host = host[4..];
            return string.IsNullOrWhiteSpace(host) ? uri.Scheme : host;
        }
    }

    public string IdentityMetaText => $"{HostText}  ·  {CategoryLabel}";

    public Brush CategoryTileBrush
    {
        get
        {
            var color = (Color)ColorConverter.ConvertFromString(CategoryColorBrush);
            var brush = new SolidColorBrush(Color.FromArgb(0x24, color.R, color.G, color.B));
            brush.Freeze();
            return brush;
        }
    }

    public bool IsRunning => State == DownloadState.Running;
    public bool IsPaused => State == DownloadState.Paused;
    public bool IsCompleted => State == DownloadState.Completed;
    public bool IsError => State == DownloadState.Error;
    public bool ShowPauseAction => State == DownloadState.Running;
    public bool ShowResumeAction => State is DownloadState.Paused or DownloadState.Cancelled
        or DownloadState.Queued || (State == DownloadState.Error && CanResume);
    public bool ShowRetryAction => State == DownloadState.Error && !CanResume;
    public bool ShowDeleteAction => State == DownloadState.Completed;
    public bool ShowTelemetryDetail => !IsError;
    public bool ShowPercentDisplay => State != DownloadState.Error || (Downloaded > 0 && TotalSize > 0);
    // The fixed 160px timeline track gets one short, scannable line. Keeping
    // the sentence here (instead of composing it in XAML) guarantees every
    // state starts at the same X coordinate with the same vocabulary.
    public string TimelineText => State switch
    {
        DownloadState.Running => TimeLeftText is "--" or ""
            ? Strings.Format("connections-count", Connections)
            : Strings.Format("time-left", TimeLeftText),
        DownloadState.Paused when IsHeld => Strings.Get("waiting-confirmation"),
        DownloadState.Paused => Strings.Get("timeline-resumable"),
        DownloadState.Completed => string.IsNullOrEmpty(CompletedAgoText)
            ? Strings.Get("timeline-completed")
            : Strings.Format("timeline-completed-ago", CompletedAgoText),
        DownloadState.Queued => Strings.Format("timeline-in-queue", QueueDisplayShort),
        DownloadState.Error => ErrorLogText,
        DownloadState.Cancelled => Strings.Get("timeline-cancelled"),
        DownloadState.Probing => Strings.Get("timeline-contacting"),
        _ => ""
    };
    // The payload track shows the total on top and the live percentage beneath
    // it only while a transfer has meaningful progress to report.
    public bool ShowInlinePercent => (State is DownloadState.Running or DownloadState.Paused
        or DownloadState.Probing) && Percent > 0;
    public string ErrorLogText => string.IsNullOrWhiteSpace(_errorMessage)
        ? Strings.Get("download-failed") : _errorMessage!;
    public bool HasReferrer => !string.IsNullOrWhiteSpace(Referrer);
    public string ReferrerTooltipText => HasReferrer ? Referrer : Strings.Get("no-referrer");

    public string StateLabel => State switch
    {
        DownloadState.Probing => Strings.Get("state-probing"),
        DownloadState.Running => _errorMessage is null
            ? Strings.Get("state-downloading") : Strings.Get("state-retrying"),
        DownloadState.Paused => IsHeld ? Strings.Get("state-held") : Strings.Get("state-paused"),
        DownloadState.Completed => Strings.Get("state-complete"),
        DownloadState.Cancelled => Strings.Get("state-cancelled"),
        DownloadState.Error => Strings.Get("state-error"),
        DownloadState.Queued => Strings.Get("state-queued"),
        _ => Strings.Get("state-unknown")
    };

    public Brush StateBrush => State switch
    {
        DownloadState.Running => RunningStateBrush,
        DownloadState.Probing => ProbingStateBrush,
        DownloadState.Paused => PausedStateBrush,
        DownloadState.Completed => CompleteStateBrush,
        DownloadState.Error => ErrorStateBrush,
        _ => MutedStateBrush
    };

    public Brush StateTintBrush => State switch
    {
        DownloadState.Running => RunningTintBrush,
        DownloadState.Probing => ProbingTintBrush,
        DownloadState.Paused => PausedTintBrush,
        DownloadState.Completed => CompleteTintBrush,
        DownloadState.Error => ErrorTintBrush,
        _ => MutedTintBrush
    };

    public Brush ProgressBrush => State switch
    {
        DownloadState.Running => RunningStateBrush,
        DownloadState.Probing => ProbingStateBrush,
        DownloadState.Paused => PausedStateBrush,
        DownloadState.Completed => CompleteStateBrush,
        DownloadState.Error => ErrorProgressBrush,
        DownloadState.Queued or DownloadState.Cancelled => MutedStateBrush,
        _ => RunningStateBrush
    };

    public double ProgressValue => State == DownloadState.Completed ? 1d
        : Math.Clamp(Percent / 100d, 0d, 1d);

    public string PercentDisplayText => State == DownloadState.Completed ? "100%" : PercentText;

    public string CompletedAgoText
    {
        get
        {
            if (CompletedUtc is not { } completed) return "";
            var span = DateTime.UtcNow - completed;
            if (span.TotalMinutes < 1) return Strings.Get("just-now");
            if (span.TotalHours < 1) return Strings.Format("minutes-ago", (int)span.TotalMinutes);
            if (span.TotalDays < 1) return Strings.Format("hours-ago", (int)span.TotalHours);
            return Strings.Format("days-ago", (int)span.TotalDays);
        }
    }

    public string TelemetryPrimaryText => State switch
    {
        DownloadState.Running => SpeedText is "--" or "" ? "Starting" : SpeedText,
        DownloadState.Paused => $"{PercentText} of {SizeText}",
        DownloadState.Completed => SizeText,
        DownloadState.Queued => "Queued",
        DownloadState.Error => "Failed",
        DownloadState.Probing => "Probing",
        DownloadState.Cancelled => SizeText,
        _ => SizeText
    };

    public string TelemetrySecondaryText => State switch
    {
        DownloadState.Running => TimeLeftText is "--" or ""
            ? $"{Connections} conns"
            : $"{TimeLeftText} left  ·  {Connections} conns",
        DownloadState.Paused when IsHeld => "Waiting for confirmation",
        DownloadState.Paused => "Resumable",
        DownloadState.Completed => string.IsNullOrEmpty(CompletedAgoText)
            ? "Completed"
            : $"Completed {CompletedAgoText}",
        DownloadState.Queued => $"In {QueueDisplayShort}",
        DownloadState.Error => string.IsNullOrWhiteSpace(_errorMessage) ? "Download failed" : _errorMessage!,
        DownloadState.Cancelled => "Cancelled",
        DownloadState.Probing => "Contacting server",
        _ => ""
    };

    public string QueueSummaryText => QueueText;

    private IReadOnlyList<DownloadSegment> _connectionSegments = Array.Empty<DownloadSegment>();
    public IReadOnlyList<DownloadSegment> ConnectionSegments
    {
        get => _connectionSegments;
        private set
        {
            _connectionSegments = value;
            OnPropertyChanged();
        }
    }

    internal void UpdateConnectionSegments(IReadOnlyList<ConnectionSnapshot> snapshots)
    {
        if (snapshots.Count == 0)
        {
            ClearConnectionSegments();
            return;
        }
        var total = TotalSize;
        if (total <= 0)
        {
            ClearConnectionSegments();
            return;
        }
        var next = new List<DownloadSegment>(snapshots.Count);
        foreach (var snapshot in snapshots)
        {
            var start = Math.Clamp(snapshot.Start / (double)total, 0d, 1d);
            var end = Math.Clamp((snapshot.End + 1) / (double)total, 0d, 1d);
            if (end <= start) continue;
            var span = Math.Max(snapshot.End - snapshot.Start + 1, 1);
            var ratio = Math.Clamp(snapshot.Downloaded / (double)span, 0d, 1d);
            next.Add(new DownloadSegment { Start = start, End = end, Ratio = ratio });
        }
        next.Sort((a, b) => a.Start.CompareTo(b.Start));
        if (next.Count == _connectionSegments.Count)
        {
            var same = true;
            for (var i = 0; i < next.Count; i++)
            {
                var a = next[i];
                var b = _connectionSegments[i];
                if (Math.Abs(a.Start - b.Start) > 0.0005 ||
                    Math.Abs(a.End - b.End) > 0.0005 ||
                    Math.Abs(a.Ratio - b.Ratio) > 0.0005)
                {
                    same = false;
                    break;
                }
            }
            if (same) return;
        }
        ConnectionSegments = next;
    }

    internal void ClearConnectionSegments()
    {
        if (_connectionSegments.Count == 0) return;
        ConnectionSegments = Array.Empty<DownloadSegment>();
    }
    public string SpeedText { get; private set; } = "--";
    private long _rateBytesPerSec;

    private double ActiveSeconds
    {
        get
        {
            lock (_lock)
            {
                var ticks = _activeElapsedTicks;
                if (_activeStartedTicks != 0)
                {
                    ticks += Stopwatch.GetTimestamp() - _activeStartedTicks;
                }
                return ticks / (double)Stopwatch.Frequency;
            }
        }
    }

    public double ActiveMilliseconds
    {
        get
        {
            lock (_lock)
            {
                var ticks = _activeElapsedTicks;
                if (_activeStartedTicks != 0)
                {
                    ticks += Stopwatch.GetTimestamp() - _activeStartedTicks;
                }
                return ticks * 1000d / Stopwatch.Frequency;
            }
        }
    }

    // Average speed over active transfer time (not wall clock), used by the
    // progress and complete dialogs.
    public string AverageSpeedText
    {
        get
        {
            var seconds = ActiveSeconds;
            var bytes = Downloaded;
            if (State == DownloadState.Completed) bytes = Math.Max(TotalSize, bytes);
            if (seconds < 0.5 || bytes <= 0) return "--";
            return HumanRate(bytes / seconds);
        }
    }

    public string ElapsedText => FormatSpan(ActiveSeconds);
    // HLS/DASH keep completed parts in a stable work directory, so pause and
    // restart-resume are supported for them too. yt-dlp owns its own partial
    // files and is restarted from scratch by this app.
    public bool CanResume => StreamType is not ("youtube" or "ytdl");
    public string ResumeText => CanResume ? "Resume supported" : "Resume not supported";

    // Estimated time remaining from the same tick history the speed readout
    // uses; "--" while not running or without rate/size knowledge.
    public string TimeLeftText { get; private set; } = "--";

    private CancellationTokenSource? _cts;
    internal CancellationTokenSource Cts
    {
        get => _cts ??= new CancellationTokenSource();
        set => _cts = value;
    }

    // The live engine instance while this row is running (null otherwise);
    // the Connections dialog reads its per-segment snapshot from here.
    internal SegmentedDownloader? ActiveDownloader { get; set; }

    public event PropertyChangedEventHandler? PropertyChanged;

    public void NoteProgress(long downloaded, long total)
    {
        NoteProgress(downloaded, total, estimate: false);
    }

    // Core progress intake. `estimate` marks a live size estimate (yt-dlp's
    // "~" totals): those display with a tilde and are smoothed - jitter below
    // the stability threshold is absorbed so the denominator does not wobble
    // between ticks, and the displayed percentage never moves backward unless
    // the run genuinely restarts from zero (which also resets the floor).
    public void NoteProgress(long downloaded, long total, bool estimate)
    {
        lock (_lock)
        {
            if (downloaded == 0 && _downloaded > 0) _percentFloor = 0;
            _downloaded = downloaded;
            if (total > 0)
            {
                if (_total > 0 && Math.Abs(total - _total) < Math.Max(64 * 1024, _total / 100))
                {
                    total = _total;
                }
                _total = Math.Max(total, downloaded);
            }
            else
            {
                _total = total;
            }
            _totalIsEstimate = estimate;
            if (_total > 0 && _downloaded > 0)
            {
                var pct = Math.Min(100.0, 100.0 * _downloaded / _total);
                if (pct > _percentFloor) _percentFloor = pct;
            }
            _ticks.Add((Stopwatch.GetTimestamp(), downloaded));
            if (_ticks.Count > 256) _ticks.RemoveAt(0);
        }
    }

    public string? PhaseText { get { lock (_lock) return _phaseText; } }

    // Stage label for multi-stream jobs; null clears it. Terminal states clear
    // it in SetTerminated, so a completed row never advertises a stale stage.
    public void NotePhase(string? text)
    {
        lock (_lock)
        {
            if (_phaseText == text) return;
            _phaseText = text;
        }
        OnPropertyChanged(nameof(PhaseText));
    }

    public string ComputeSpeed()
    {
        UpdateRate();
        return _rateBytesPerSec <= 0 ? "--" : $"{_rateBytesPerSec / (1024d * 1024d):F1} MB/s";
    }

    private void UpdateRate()
    {
        lock (_lock)
        {
            _rateBytesPerSec = 0;
            if (_ticks.Count < 2) return;
            var last = _ticks[^1];
            for (var i = _ticks.Count - 2; i >= 0; i--)
            {
                var dt = (last.ticks - _ticks[i].ticks) / (double)Stopwatch.Frequency;
                if (dt >= 0.9)
                {
                    var bps = (last.bytes - _ticks[i].bytes) / dt;
                    if (bps > 0) _rateBytesPerSec = (long)bps;
                    return;
                }
            }
        }
    }

    private static string FormatLeft(double seconds)
    {
        if (seconds < 0) return "--";
        if (seconds < 10) return "<10s";
        if (seconds < 3600) return $"{(int)seconds / 60}:{(int)seconds % 60:00}";
        return $"{(int)seconds / 3600}:{(int)seconds % 3600 / 60:00}:{(int)seconds % 60:00}";
    }

    public void TouchLastAttempt() => LastAttemptUtc = DateTime.UtcNow;

    public void RefreshUi()
    {
        OnPropertyChanged(nameof(PercentText));
        OnPropertyChanged(nameof(SizeText));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(ConnectionsText));
        OnPropertyChanged(nameof(QueueText));
        OnPropertyChanged(nameof(QueueDisplayShort));
        OnPropertyChanged(nameof(LastAttemptText));
        OnPropertyChanged(nameof(Remaining));
        SpeedText = ComputeSpeed();
        OnPropertyChanged(nameof(SpeedText));
        var wasLeft = TimeLeftText;
        TimeLeftText = State is DownloadState.Running && TotalSize > 0 && _rateBytesPerSec > 0
            ? FormatLeft(Remaining / (double)_rateBytesPerSec)
            : "--";
        if (!string.Equals(wasLeft, TimeLeftText, StringComparison.Ordinal))
        {
            OnPropertyChanged(nameof(TimeLeftText));
        }

        // Composite-row projections.
        OnPropertyChanged(nameof(IdentityMetaText));
        OnPropertyChanged(nameof(PhaseText));
        OnPropertyChanged(nameof(IsRunning));
        OnPropertyChanged(nameof(IsPaused));
        OnPropertyChanged(nameof(IsCompleted));
        OnPropertyChanged(nameof(IsError));
        OnPropertyChanged(nameof(ShowPauseAction));
        OnPropertyChanged(nameof(ShowResumeAction));
        OnPropertyChanged(nameof(ShowRetryAction));
        OnPropertyChanged(nameof(ShowDeleteAction));
        OnPropertyChanged(nameof(ShowTelemetryDetail));
        OnPropertyChanged(nameof(ShowPercentDisplay));
        OnPropertyChanged(nameof(TimelineText));
        OnPropertyChanged(nameof(ShowInlinePercent));
        OnPropertyChanged(nameof(ErrorLogText));
        OnPropertyChanged(nameof(StateLabel));
        OnPropertyChanged(nameof(StateBrush));
        OnPropertyChanged(nameof(StateTintBrush));
        OnPropertyChanged(nameof(ProgressBrush));
        OnPropertyChanged(nameof(ProgressValue));
        OnPropertyChanged(nameof(PercentDisplayText));
        OnPropertyChanged(nameof(CompletedAgoText));
        OnPropertyChanged(nameof(TelemetryPrimaryText));
        OnPropertyChanged(nameof(TelemetrySecondaryText));
        OnPropertyChanged(nameof(DescriptionText));
        OnPropertyChanged(nameof(MediaTypeBadgeText));
        OnPropertyChanged(nameof(MediaTypeBadgeBackground));
        OnPropertyChanged(nameof(MediaTypeBadgeForeground));
        OnPropertyChanged(nameof(FileTooltipText));
        OnPropertyChanged(nameof(CategoryIconGeometry));
        OnPropertyChanged(nameof(CategoryColorBrush));
        OnPropertyChanged(nameof(CategoryTileBrush));
        OnPropertyChanged(nameof(CategoryLabel));
    }

    internal void SetTerminated(DownloadState state, string? error = null)
    {
        lock (_lock)
        {
            var wasRunning = _state == DownloadState.Running;
            _state = state;
            _errorMessage = error;
            _ticks.Clear();
            if (state is DownloadState.Completed or DownloadState.Error or DownloadState.Cancelled)
            {
                _phaseText = null;
            }
            if (state == DownloadState.Running && !wasRunning)
            {
                if (_activeStartedTicks == 0) _activeStartedTicks = Stopwatch.GetTimestamp();
                StartedUtc ??= DateTime.UtcNow;
            }
            else if (state != DownloadState.Running && wasRunning)
            {
                if (_activeStartedTicks != 0)
                {
                    _activeElapsedTicks += Stopwatch.GetTimestamp() - _activeStartedTicks;
                    _activeStartedTicks = 0;
                }
            }
            if (state == DownloadState.Completed) CompletedUtc ??= DateTime.UtcNow;
        }
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(AverageSpeedText));
        OnPropertyChanged(nameof(ElapsedText));
        OnPropertyChanged(nameof(PhaseText));
        RefreshUi();
    }

    internal void RestoreTiming(DateTime? startedUtc, DateTime? completedUtc, double activeMilliseconds)
    {
        lock (_lock)
        {
            StartedUtc = startedUtc;
            CompletedUtc = completedUtc;
            _activeElapsedTicks = (long)(Math.Max(activeMilliseconds, 0) / 1000d * Stopwatch.Frequency);
            _activeStartedTicks = 0;
        }
    }

    internal void ResetTiming()
    {
        lock (_lock)
        {
            StartedUtc = null;
            CompletedUtc = null;
            _activeElapsedTicks = 0;
            _activeStartedTicks = 0;
        }
        OnPropertyChanged(nameof(AverageSpeedText));
        OnPropertyChanged(nameof(ElapsedText));
    }

    private static string HumanSize(long v)
    {
        return v switch
        {
            >= 1L << 30 => $"{v / (double)(1L << 30):F2} GB",
            >= 1L << 20 => $"{v / (double)(1L << 20):F1} MB",
            >= 1L << 10 => $"{v / (double)(1L << 10):F1} KB",
            _ => $"{v} B"
        };
    }

    private static string HumanRate(double bytesPerSecond) => bytesPerSecond switch
    {
        >= 1024d * 1024 * 1024 => $"{bytesPerSecond / (1024d * 1024 * 1024):F2} GB/s",
        >= 1024d * 1024 => $"{bytesPerSecond / (1024d * 1024):F1} MB/s",
        >= 1024d => $"{bytesPerSecond / 1024d:F1} KB/s",
        _ => $"{bytesPerSecond:F0} B/s"
    };

    private static string FormatSpan(double seconds)
    {
        if (seconds < 1) return "0s";
        if (seconds < 60) return $"{(int)seconds}s";
        if (seconds < 3600) return $"{(int)seconds / 60}:{(int)seconds % 60:00}";
        return $"{(int)seconds / 3600}:{(int)seconds % 3600 / 60:00}:{(int)seconds % 60:00}";
    }

    private void Raise<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        OnPropertyChanged(name);
    }
    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class PersistedDownload
{
    public string Url { get; set; } = string.Empty;
    public string TargetPath { get; set; } = string.Empty;
    public string JournalPath { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public long TotalSize { get; set; }
    public int Connections { get; set; }
    public string Category { get; set; } = "General";
    public string Queue { get; set; } = "General";
    public string SourceProject { get; set; } = "";
    // Grabber overwrite mode: the fresh run writes into TargetPath even when
    // the file already exists. Older stores omit this field (false).
    public bool AllowOverwrite { get; set; }
    public string? Description { get; set; }
    public string ProxyProfile { get; set; } = "";
    public string AuthUser { get; set; } = "";
    public string AuthPass { get; set; } = "";
    public string Referrer { get; set; } = "";
    public string ParentUrl { get; set; } = "";
    // Original URL before resolution; Url is the resolved one. Older stores
    // omit this field.
    public string SourceUrl { get; set; } = "";
    public List<BrowserCookie>? BrowserCookies { get; set; }
    public string UserAgent { get; set; } = "";
    public DateTime? LastAttemptUtc { get; set; }
    public DateTime? StartedUtc { get; set; }
    public DateTime? CompletedUtc { get; set; }
    public double ActiveMilliseconds { get; set; }
    public DownloadState State { get; set; }
    public string? Error { get; set; }
    public string StreamType { get; set; } = "";
    // 1-based file index of the selected payload inside the .torrent
    // descriptor (matches aria2's --select-file / --index-out selector).
    // Older stores omit this field (null), which the restore path treats
    // as 1 (single-file torrent semantics).
    public int? TorrentPayloadIndex { get; set; }
    public string DashVideoId { get; set; } = "";
    public string DashAudioId { get; set; } = "";
    public string DashTextId { get; set; } = "";
    // Unconfirmed browser batch row. Older stores omit this field (false).
    public bool Held { get; set; }
    // A pause the user asked for by hand. The quota day-roll must never resume
    // it, so it has to survive a restart. Older stores omit this field (false),
    // which reproduces the old behaviour for rows saved before it existed.
    public bool ManualPause { get; set; }
    // A row added with Add Later / CLI /a: queued but not started, so it must
    // survive a restart without being pumped. Older stores omit it (false).
    public bool IsDeferred { get; set; }
    // Per-download thread-count policy (AB DM's "Use Global Settings"); older
    // stores omit it (false).
    public bool ConnectionsUseGlobal { get; set; }
    // Per-download speed limit in KB/s; null = Unlimited for this row. Older
    // stores omit it (null).
    public int? SpeedLimitKbPerSec { get; set; }
    // Per-download "Shutdown System On Completion" arm (AB DM's On
    // Completion tab); fires only on a genuine successful completion.
    public bool ShutdownOnComplete { get; set; }
    // Tri-state per-download override of the global ShowDownloadCompleteDialog
    // setting; null = follow the global setting.
    public bool? ShowCompletionDialog { get; set; }
}

// Persisted task-table layout: column order, hidden columns and widths,
// restored on the next session (our model of a saved list settings payload).
public sealed class TableLayoutState
{
    // Canonical list order (prefix order wins; unlisted ids keep canonical
    // order after the prefix).
    public List<string> Order { get; set; } = new();

    // Extra provenance columns start hidden; the operator reveals them later.
    public List<string> Hidden { get; set; } = new() { "progress", "cat", "conns", "savepath", "referrer", "parent" };
    public Dictionary<string, double> Widths { get; set; } = new();

    // Sort state restored with the layout: column id + ascending flag.
    public string? SortId { get; set; }
    public bool SortAsc { get; set; } = true;
}

public static class DownloadStore
{
    private static string StorePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ReaDM", "downloads.json");
    private static string BackupPath => StorePath + ".bak";
    private static string AuditPath => Path.Combine(Path.GetDirectoryName(StorePath)!, "store-audit.log");

    public static bool Save(ObservableCollection<DownloadRow> rows, bool allowEmpty = false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
        List<PersistedDownload> list = new();
        foreach (var row in rows)
        {
            var rowSize = row.TotalSize > 0 ? row.TotalSize : row.Downloaded;
            if (rowSize <= 0 && File.Exists(row.TargetPath))
            {
                try { rowSize = new FileInfo(row.TargetPath).Length; } catch { }
            }
            list.Add(new PersistedDownload
            {
                Url = row.Url,
                TargetPath = row.TargetPath,
                JournalPath = row.JournalPath,
                FileName = row.FileNameText,
                TotalSize = rowSize,
                Connections = row.Connections,
                Category = row.Category,
                Queue = row.Queue,
                SourceProject = row.SourceProject,
                AllowOverwrite = row.AllowOverwrite,
                Description = row.Description,
                ProxyProfile = row.ProxyProfileName,
                AuthUser = row.AuthUser,
                AuthPass = row.AuthPass,
                Referrer = row.Referrer,
                ParentUrl = row.ParentUrl,
                SourceUrl = row.SourceUrl ?? "",
                BrowserCookies = row.BrowserCookies.Count > 0 ? row.BrowserCookies : null,
                UserAgent = row.UserAgent,
                LastAttemptUtc = row.LastAttemptUtc,
                StartedUtc = row.StartedUtc,
                CompletedUtc = row.CompletedUtc,
                ActiveMilliseconds = row.ActiveMilliseconds,
                State = row.State,
                Error = row.State == DownloadState.Error ? row.ErrorMessage : null,
                StreamType = row.StreamType,
                TorrentPayloadIndex = row.TorrentPayloadIndex,
                DashVideoId = row.DashVideoId,
                DashAudioId = row.DashAudioId,
                DashTextId = row.DashTextId,
                Held = row.IsHeld,
                ManualPause = row.ManualPause,
                IsDeferred = row.IsDeferred,
                ConnectionsUseGlobal = row.ConnectionsUseGlobal,
                SpeedLimitKbPerSec = row.SpeedLimitKbPerSec,
                ShutdownOnComplete = row.ShutdownOnComplete,
                ShowCompletionDialog = row.ShowCompletionDialog
            });
        }
        return SaveRows(list, allowEmpty);
    }

    /// <summary>
    /// Writes already-mapped rows. The restore-state smoke uses this to seed
    /// the store with terminal states the live row collection cannot produce.
    /// </summary>
    public static bool SaveRows(List<PersistedDownload> list, bool allowEmpty = false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
        if (list.Count == 0 && !allowEmpty)
        {
            Audit(StoreHasRows() ? "skip-empty" : "skip-empty-clean");
            return false;
        }
        var json = JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true });
        // The store is advisory UI state: an external reader holding the file
        // must never abort a running download. Retry briefly, then move on -
        // the next lifecycle persist rewrites the full list anyway.
        var tempPath = StorePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(tempPath, json);
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    if (File.Exists(StorePath))
                    {
                        File.Replace(tempPath, StorePath, BackupPath, ignoreMetadataErrors: true);
                    }
                    else
                    {
                        File.Move(tempPath, StorePath);
                    }
                    if (list.Count == 0) Audit("save-empty-allowed");
                    return true;
                }
                catch (IOException) when (attempt < 8)
                {
                    Thread.Sleep(50 * (attempt + 1));
                }
                catch (UnauthorizedAccessException) when (attempt < 8)
                {
                    Thread.Sleep(50 * (attempt + 1));
                }
                catch (IOException ex)
                {
                    Audit("save-failed " + ex.GetType().Name);
                    return false;
                }
                catch (UnauthorizedAccessException ex)
                {
                    Audit("save-failed " + ex.GetType().Name);
                    return false;
                }
            }
        }
        catch (IOException ex)
        {
            Audit("temp-write-failed " + ex.GetType().Name);
            return false;
        }
        catch (UnauthorizedAccessException ex)
        {
            Audit("temp-write-failed " + ex.GetType().Name);
            return false;
        }
        finally
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
        }
    }

    public static List<PersistedDownload> Load()
    {
        if (TryLoad(StorePath, out var rows)) return rows;
        if (TryLoad(BackupPath, out var backupRows)) return backupRows;
        return [];
    }

    private static bool TryLoad(string path, out List<PersistedDownload> rows)
    {
        rows = [];
        try
        {
            if (!File.Exists(path)) return false;
            var parsed = JsonSerializer.Deserialize<List<PersistedDownload>>(File.ReadAllText(path));
            if (parsed is null) return false;
            rows = parsed;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool StoreHasRows()
    {
        foreach (var path in new[] { StorePath, BackupPath })
        {
            try
            {
                if (!File.Exists(path)) continue;
                using var document = JsonDocument.Parse(File.ReadAllText(path));
                if (document.RootElement.ValueKind == JsonValueKind.Array
                    && document.RootElement.GetArrayLength() > 0) return true;
            }
            catch
            {
                try { if (new FileInfo(path).Length > 2) return true; } catch { }
            }
        }
        return false;
    }

    private static void Audit(string message)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(AuditPath)!);
            File.AppendAllText(AuditPath,
                $"{DateTime.UtcNow:O} pid={Environment.ProcessId} {message}{Environment.NewLine}");
        }
        catch
        {
        }
    }
}
