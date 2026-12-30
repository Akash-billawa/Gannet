using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media;
using Gannet.Core.Engine;
using Gannet.Core.Grabber;
using Gannet.Core.Models;

namespace Gannet.Shell;

public enum DownloadState
{
    Probing,
    Running,
    Paused,
    Completed,
    Cancelled,
    Error,
    Queued,
    // Torrent payload is complete and verified while the engine keeps seeding.
    // Reaches Completed only on aria2.onDownloadComplete (or when the engine
    // confirms seeding is not active, which includes the Don't-seed goal).
    Seeding,
    // TASK 0.53 (Feature F12 / B6, spec pages 9, 16, 19, 24, 26): a torrent
    // job that aria2 aborted for bt-stop-timeout (zero download speed for
    // StallTimeoutSeconds while the payload is incomplete) is NOT an error.
    // Appended last so the existing integer values 0..7 in persisted
    // downloads.json stay 100% backward-compatible.
    Stalled
}

// Single source of truth for the list's status segments. Seeding is its own
// segment: a seeding torrent is payload-complete but still active, so it is
// neither "finished" nor "downloading".
internal static class DownloadStatusFilter
{
    public static bool Matches(string? filter, DownloadState state) => filter switch
    {
        "Unfinished" => state != DownloadState.Completed,
        "Finished" => state == DownloadState.Completed,
        "Downloading" => state is DownloadState.Running or DownloadState.Probing,
        "Seeding" => state == DownloadState.Seeding,
        "Paused" => state == DownloadState.Paused,
        "Queued" => state == DownloadState.Queued,
        "Failed" => state == DownloadState.Error,
        _ => true
    };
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

// Intent of a torrent row across application restarts. The engine's last
// observed paused/active state is a separate fact from what the user intended.
public enum TorrentRecoveryIntent
{
    Active,
    Waiting,
    UserPaused,
    Stopped,
    Failed,
    RecoveryRequired
}

// One named proxy profile ("profile set"): all fields live until edited via the
// ProxyProfilesDialog. The password is DPAPI-protected at rest in the local
// settings.json (SecretProtector, CurrentUser scope); the public property still
// yields plaintext to callers. Never written to logs, never synced anywhere.
public sealed record ProgressWindowPlacement(double Left, double Top, double Width = 0, double Height = 0);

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
        get => Gannet.Core.Models.SecretProtector.Protect(_password);
        set => _password = Gannet.Core.Models.SecretProtector.Unprotect(value);
    }
}

public sealed class AppSettings
{
    public int DefaultConnections { get; set; } = 8;
    public int MaxConcurrentDownloads { get; set; } = 3;
    public string DefaultDirectory { get; set; } =
        Gannet.Core.Engine.ProfileRoot.TestModeEnabled && Gannet.Core.Engine.ProfileRoot.Root is { Length: > 0 } root
            ? Path.Combine(root, "downloads")
            : (Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) is { } profile && !string.IsNullOrEmpty(profile)
                ? Path.Combine(profile, "Downloads")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Gannet"));

    // Browser link takeover modifiers (Options > General > Keys). Defaults
    // match the connector's built-in behavior; Control == Ctrl/Cmd on Windows.
    public string ForceCaptureKey { get; set; } = SpecialKeyPolicy.DefaultForce;
    public string PreventCaptureKey { get; set; } = SpecialKeyPolicy.DefaultPrevent;

    // Blank means %LOCALAPPDATA%\Gannet. Only fresh work goes here; existing
    // rows keep the journal path they already recorded.
    public string TempDirectory { get; set; } = "";

    public bool FirstRunDone { get; set; }
    public bool ShowTipsOnStartup { get; set; } = true;
    public int NextTipIndex { get; set; }
    public bool AutoStartWithWindows { get; set; }
    public bool ClipboardMonitoring { get; set; } = true;
    public bool CompactRowDensity { get; set; }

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

    // Extra Library entries are opt-in; the default rail stays focused on the
    // five common categories while custom and less-used categories remain available.
    public List<string> LibraryAdditionalCategories { get; set; } = new();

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
    public bool CloseToTray { get; set; } = true;
    // Distinguishes legacy settings.json files written before CloseToTray
    // defaulted to true from an explicit user opt-out.
    public bool CloseToTrayDefaultMigrated { get; set; }
    public bool MinimizeToTray { get; set; } = false;
    public bool HasSeenCloseToTrayNotification { get; set; } = false;
    public bool ConfirmExitWhenDownloading { get; set; } = true;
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
    public double? SchedulerDialogLeft { get; set; }
    public double? SchedulerDialogTop { get; set; }
    public double? SchedulerDialogWidth { get; set; }
    public double? SchedulerDialogHeight { get; set; }
    // Dismisses the one-time scheduling workflow hint bar above the timeline.
    public bool ScheduleHintDismissed { get; set; }

    // User-created named download queues; "General" is always implicit.
    public List<string> NamedQueues { get; set; } = new();

    // Per-queue scheduler settings. "General" is the built-in main queue;
    // every NamedQueues lane gets an entry when first seen. Kept alongside
    // NamedQueues for backward compatibility with older settings files.
    public List<QueueDefinition> Queues { get; set; } = new();

    // Add-dialog URL history: most-recent-first, deduplicated, capped by the
    // commit path in MainWindow (CommitUrlHistory).
    // D-027: stored entries carry encrypted tracker credentials; the in-memory
    // list keeps the runtime (clear) value so the engine can still authenticate.
    [System.Text.Json.Serialization.JsonConverter(typeof(Gannet.Core.Models.TrackerSecretListConverter))]
    public List<string> UrlHistory { get; set; } = new();

    // Per-completion action (none | open-file | open-folder) applied when a
    // task's edge to Completed fires; separate from the scheduler after-action.
    public string CompletedFileAction { get; set; } = "none";

    // Delete-from-disk confirmation prompt (Remove+delete tasks). Task-only
    // removal is never prompted.
    public bool ConfirmDeleteFiles { get; set; } = true;

    // Cancel prompt for large downloads and torrents. On by default; when off,
    // cancelling is immediate and offers Undo instead.
    public bool ConfirmBeforeCancelling { get; set; } = true;

    // While the user should not be interrupted (fullscreen app/game,
    // presentation mode, screen sharing, or Windows Do Not Disturb),
    // background notifications are queued instead of shown and released as
    // one summary. On by default.
    public bool SilencePopupsWhenBusy { get; set; } = true;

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
    public const int CurrentCaptureRulesVersion = 1;
    public int CaptureRulesVersion { get; set; } = CurrentCaptureRulesVersion;
    public CaptureRuleSet CaptureRules { get; set; } = new();

    // Browser media panel policy: hide the pill when every known stream size
    // is below this many megabytes (0 = always show), and allow transport
    // stream output. With TS off, direct .ts candidates are hidden and HLS
    // transport streams are delivered as MP4.
    public int MediaPanelMinSizeMb { get; set; } = 1;
    public bool MediaPanelAllowTs { get; set; } = false;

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
    public string ProgressStartView { get; set; } = "minimized";
    public bool ShowDownloadCompleteDialog { get; set; } = false;
    public bool PropertiesTechnicalDetailsExpanded { get; set; } = false;
    // “Download payload (ISO)” = start aria2c for the descriptor's payload
    // file; “Download .torrent” = fetch the descriptor as a plain HTTP file.
    // Persisted so the user's choice survives across links.
    public bool TorrentPayloadAsDefault { get; set; } = true;
    // Options > Torrents: typed settings, migration and defaults for the
    // v1 torrent page. Absent settings use the built-in defaults.
    public Gannet.Core.Engine.TorrentSettings Torrents { get; set; } = new();
    // Progress dialog placement remembered per key ("progress"), and drawer/post-queue preferences.
    public bool ProgressDetailsExpanded { get; set; }
    public string WhenAllDownloadsFinish { get; set; } = "none";
    [JsonIgnore]
    public string? WhenAllFinishOneShot { get; set; }
    public Dictionary<string, ProgressWindowPlacement>? ProgressWindowPlacements { get; set; }

    internal static string EffectiveWhenAllFinish(AppSettings? settings)
    {
        if (settings is null) return "none";
        if (!string.IsNullOrWhiteSpace(settings.WhenAllFinishOneShot))
        {
            return settings.WhenAllFinishOneShot;
        }
        if (!string.IsNullOrWhiteSpace(settings.WhenAllDownloadsFinish)
            && !string.Equals(settings.WhenAllDownloadsFinish, "none", StringComparison.OrdinalIgnoreCase))
        {
            return settings.WhenAllDownloadsFinish;
        }
        return settings.ShutdownWhenAllComplete ? "shutdown" : "none";
    }

    internal static bool IsPowerActionTag(string? tag) =>
        string.Equals(tag, "sleep", StringComparison.OrdinalIgnoreCase)
        || string.Equals(tag, "hibernate", StringComparison.OrdinalIgnoreCase)
        || string.Equals(tag, "shutdown", StringComparison.OrdinalIgnoreCase);

    internal static bool IsLiveForPowerAction(DownloadRow? row)
    {
        if (row is null) return false;
        return row.State is DownloadState.Probing or DownloadState.Running or DownloadState.Queued or DownloadState.Seeding
            || ProgressDisplayStateMapper.Map(row) == ProgressDisplayState.Finalizing;
    }

    internal static bool HasLiveDownloads(IEnumerable<DownloadRow>? rows)
    {
        if (rows is null) return false;
        foreach (var row in rows)
        {
            if (IsLiveForPowerAction(row)) return true;
        }
        return false;
    }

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
    // Main-window mode: "all" (default), "normal" or "torrent". Organises
    // the toolbar/menu/status chrome; transfer rows are never filtered. An
    // older settings file has no value and opens the full "all" UI unchanged.
    public string UiMode { get; set; } = Gannet.Core.Ui.UiModePolicy.NormalValue;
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

    // Download File Info dialog preferences: whether "More options" is expanded,
    // MRU save folders (capped at 8), and explicit per-category folder overrides.
    public bool FileInfoMoreOptionsExpanded { get; set; }
    public List<string> RecentSaveFolders { get; set; } = new();
    public Dictionary<string, string> CategoryFolderOverrides { get; set; } = new();

    // Options > Browser Integration: browsers added by the user (Chromium forks,
    // portable builds) with the executable path and HKCU vendor key derived from
    // it. Built-ins are resolved at runtime and are never persisted.
    public List<UserBrowserTarget> BrowserTargets { get; set; } = new();

    // Deprecated legacy fields (FF-0012). Migrated at startup to Core update_state.json (UpdatePolicyState). Do not read/write from new code; kept only so old settings.json loads unchanged.
    public string UpdateFeedUrl { get; set; } = "";

    // Deprecated legacy fields (FF-0012). Migrated at startup to Core update_state.json (UpdatePolicyState). Do not read/write from new code; kept only so old settings.json loads unchanged.
    public bool CheckForUpdatesDaily { get; set; }

    // Deprecated legacy fields (FF-0012). Migrated at startup to Core update_state.json (UpdatePolicyState). Do not read/write from new code; kept only so old settings.json loads unchanged.
    public DateTime? LastUpdateCheckUtc { get; set; }

    // Saved Site Grabber projects. Definitions only; crawl results live in
    // %LOCALAPPDATA%\Gannet\grabber\<id>.json (GrabberProjectStore).
    public List<GrabberProject> GrabberProjects { get; set; } = new();

    public int CrashFreezeSeconds { get; set; } = 10;

    private static string SettingsPath => Path.Combine(
        Gannet.Core.Engine.ProfileRoot.Root, "settings.json");

    // The localisation smoke snapshots and restores this exact file so proving
    // the persisted language never changes the user's real settings.
    internal static string SettingsFilePath => SettingsPath;

    internal static AppSettings DeserializeAndMigrate(string json, out bool needsSave)
    {
        var loaded = JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
        loaded.ScheduledPainters ??= new List<ScheduledPainter>();
        loaded.OrganizationFolderNames ??= new Dictionary<string, string>();
        needsSave = false;
        if (!loaded.CloseToTrayDefaultMigrated)
        {
            // Legacy settings.json omitted CloseToTrayDefaultMigrated and
            // persisted the old false default; migrate once to close-to-tray.
            loaded.CloseToTray = true;
            loaded.CloseToTrayDefaultMigrated = true;
            needsSave = true;
        }
        using (var doc = JsonDocument.Parse(json))
        {
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && !doc.RootElement.TryGetProperty(nameof(CaptureRulesVersion), out _))
            {
                loaded.CaptureRulesVersion = 0;
            }
        }
        if (loaded.CaptureRulesVersion < AppSettings.CurrentCaptureRulesVersion)
        {
            loaded.CaptureRules ??= new CaptureRuleSet();
            if (loaded.CaptureRules.FileTypes is null)
            {
                loaded.CaptureRules.FileTypes = CaptureRuleSet.DefaultFileTypes.ToList();
            }
            else
            {
                CaptureRuleSet.AddMissingDefaultFileTypes(loaded.CaptureRules.FileTypes);
            }
            loaded.CaptureRulesVersion = AppSettings.CurrentCaptureRulesVersion;
            needsSave = true;
        }
        return loaded;
    }

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var loaded = DeserializeAndMigrate(File.ReadAllText(SettingsPath), out var needsSave);
                if (needsSave || loaded.UrlHistory.Any(Gannet.Core.Models.TrackerSecret.ContainsPlaintextSecret))
                {
                    try { loaded.Save(); }
                    catch
                    {
                        // Never silent: the legacy plaintext stays in the file
                        // (credential preserved), and the failure is logged
                        // without the credential itself.
                        try { DownloadStore.Audit("migrate-settings-secrets-failed"); } catch { }
                    }
                }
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
        CloseToTrayDefaultMigrated = true;
        ScheduledPainters ??= new List<ScheduledPainter>();
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
        // Atomic replace: a crash mid-write can never leave a half-written
        // settings file (D-027 migration safety).
        var tempPath = SettingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, SettingsPath, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            throw;
        }
    }
}

// One selected file inside a multi-file torrent. Persisted alongside the row so
// a resumed/restarted download can verify every picked file by path and size —
// not just the ones aria2 happened to report at completion time.
public sealed class PersistedTorrentFile
{
    public int Index { get; set; }
    public string Path { get; set; } = "";
    public long Length { get; set; }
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
// main download queue; every other lane is a custom queue. Any queue may run
// periodically inside its window (repeats every PeriodMinutes while the window
// is open); definitions default to non-periodic. Times are local HH:MM; empty
// StartTime means the queue is manual-only.
public sealed class QueueDefinition
{
    public string Name { get; set; } = "";
    public bool IsPeriodic { get; set; }
    public string StartTime { get; set; } = "";
    public string StopTime { get; set; } = "";
    public int PeriodMinutes { get; set; } = 60;
    // 0 = retry until it works; >0 = that many retries; <0 = do not retry.
    public int RetryLimit { get; set; }
    // none | exit | shutdown | sleep | hibernate | open-file | hangup
    public string AfterAction { get; set; } = "none";
    public string AfterActionFile { get; set; } = "";
    public bool ForceClose { get; set; }
    public bool WakeToStart { get; set; } = true;
    // Daily guard for a one-time schedule (yyyy-MM-dd).
    public string LastStartDay { get; set; } = "";
    // Day mask (Gannet.Core.Schedules.ScheduleDays values). Legacy settings
    // without this field keep the old every-day behaviour.
    public int Days { get; set; } = 127;
    // Seconds between automatic retries of a failed row in this queue.
    public int RetryDelaySeconds { get; set; } = 30;
    // "start" = run when Gannet opens inside the window (legacy behaviour);
    // "skip" = miss this occurrence entirely if Gannet was not running at its start.
    public string MissedPolicy { get; set; } = "start";
    public bool SchedulePaused { get; set; }
    public bool KeepAwakeWhileRunning { get; set; }
    public bool DontRunOnMetered { get; set; }
    // yyyy-MM-dd of the single occurrence when set (drag-created 'this week only' schedules); empty = recurring weekly mask applies.
    public string OneTimeDate { get; set; } = "";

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
        LastStartDay = LastStartDay,
        Days = Days,
        RetryDelaySeconds = RetryDelaySeconds,
        MissedPolicy = MissedPolicy,
        SchedulePaused = SchedulePaused,
        KeepAwakeWhileRunning = KeepAwakeWhileRunning,
        DontRunOnMetered = DontRunOnMetered,
        OneTimeDate = OneTimeDate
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
    // Stable identity of one download cycle for a row. Bumped on deliberate
    // redownload; kept otherwise. Used as part of the durable outbox
    // idempotency keys so a redownload is allowed new completion actions.
    public string CycleId { get; internal set; } = Guid.NewGuid().ToString("N");
    public int Connections { get; internal set; }
    // TASK 0.86 (F12): read-only Health Score badge text ("—" when Unknown/None).
    // Both badges are assigned from the UI thread after background publication;
    // without Change notification the bound TextBlock keeps its initial empty text.
    private string _healthBadgeText = "";
    public string HealthBadgeText
    {
        get => _healthBadgeText;
        internal set
        {
            if (_healthBadgeText == value) return;
            _healthBadgeText = value;
            OnPropertyChanged();
        }
    }
    // TASK 0.87 (F6): Gate-budgeted piece-priority mode badge text (read-only
    // display of the last Gate-approved mode; never drives an engine write).
    private string _pieceModeBadgeText = "";
    public string PieceModeBadgeText
    {
        get => _pieceModeBadgeText;
        internal set
        {
            if (_pieceModeBadgeText == value) return;
            _pieceModeBadgeText = value;
            OnPropertyChanged();
        }
    }
    // TASK 0.84 (F25): the OBSERVED aria2 `connections` value from TellStatusAsync,
    // distinct from the nominal/configured `Connections` above. Feeds the watchdog's
    // aggregate pressure signal so it uses measured connections, never nominal ones.
    public long? ObservedConnections { get; private set; }
    // "hls" for segmented stream captures; "" for a plain HTTP file.
    public string StreamType { get; init; } = "";
    // 1-based file index of the selected payload inside the .torrent
    // descriptor (matches aria2's --select-file / --index-out index). Null
    // for non-torrent rows; 1 for single-file torrents.
    public int? TorrentPayloadIndex { get; init; }
    // Magnet rows: which files in the magnet we intend to keep. Persisted as
    // comma-separated 1-based indices so a resumed download re-applies the
    // same subset. Null = all files.
    // Explicit recovery intent, persisted with the row.
    public TorrentRecoveryIntent RecoveryIntent { get; internal set; } = TorrentRecoveryIntent.RecoveryRequired;
    // TASK 0.10 (D-006): per-torrent opt-in for bt-remove-unselected-file.
    // Never a global default, never a preset value, only ever set from the
    // explicit per-torrent destructive-confirm dialog.
    public bool TorrentRemoveUnselectedFiles { get; internal set; }
    // Multi-mirror swarm transfer (RFC 5854 Metalink): list of verified mirror URLs.
    public IReadOnlyList<string>? MetalinkMirrors { get; set; }
    // Cryptographic hash (SHA-256) expected from the Metalink specification for automatic file validation.
    public string? ExpectedSha256 { get; set; }
    // TASK 0.60 (Feature F19 / C4): seed-existing-files adoption row.
    // Created only by the explicit "Seed existing files" flow: the payload
    // already exists on disk; the job hash-verifies in place
    // (check-integrity=true) instead of downloading it again. Persisted.
    public bool SeedExistingFiles { get; internal set; } = false;
    // aria2 lays a multi-file torrent's contents under the info-dict name.
    // Persisted (sanitized) root folder so restore/re-validation can find the
    // same effective root aria2 will use. Empty on legacy/single-file rows ->
    // the destructive option refuses to run (fail-closed).
    public string TorrentRootFolder { get; internal set; } = "";
    // Full file list (selected and unselected) of the torrent as shown at
    // add time. Required for re-validating the destructive option at every
    // important boundary. Null on legacy rows -> the destructive option
    // refuses to run (fail-closed).
    public List<PersistedTorrentFile>? TorrentAllFiles { get; internal set; }
    // Separate lifecycle facts. Engine status alone is ambiguous during seeding.
    public DateTimeOffset? PayloadCompleteAtUtc { get; internal set; }
    public bool SeedingActive { get; internal set; }
    public bool SeedingStopped { get; internal set; }
    // TASK 0.69: uploaded bytes from EARLIER sessions. aria2 starts each new
    // engine with uploadedLength back at 0; the displayed share ratio must
    // divide (prior + current) by completed size (ShareRatioSeedCriteria.cc).
    public long PriorSessionUploadedBytes { get; internal set; }
    // Live swarm telemetry from the existing TellStatus poll (no new RPC or
    // timer). Covers both the download phase (downloadSpeed/uploadSpeed) and
    // the seeding phase (uploadLength/seeders/connected peers).
    private long _torrentUploadSpeedBytes;
    private long _torrentDownloadSpeedBytes;
    private long _torrentUploadedBytes;
    private int _torrentSeeders;
    private int _torrentConnections;
    private DateTimeOffset? _seedingSinceUtc;
    // Duplicate-notification guard. Not a logical identity check alone.
    public DateTimeOffset? PayloadCompletionNotifiedAtUtc { get; internal set; }
    public int[]? TorrentFileSelection { get; init; }
    public bool TorrentIsPrivate { get; init; }
    // Canonical BitTorrent v1 infohash (40-char lowercase hex) when known.
    public string TorrentInfoHash { get; internal set; } = "";
    // GID assigned by the shared aria2 engine while this row is active.
    // It is authoritative only for this process lifetime.
    public string Aria2Gid { get; internal set; } = "";
    // Full selection (index, torrent-relative path and byte length) used to
    // verify multi-file torrent payloads after resume or restart.
    public List<PersistedTorrentFile>? TorrentSelectedFiles { get; init; }
    // Per-torrent tracker announce URLs added by the operator via the
    // "Add trackers" action. Merged into the engine job's bt-tracker
    // option at submission time (live changeOption for active jobs; new-
    // job merge for restored rows). Persisted, so a restart restores
    // operator intent. Null on legacy rows.
    public List<string>? TorrentTrackers { get; internal set; }
    // TASK 0.43 (Feature F2 / A2, AT-11 New-torrents scope): serialized
    // TorrentJobOptionsSnapshot (Gannet.Core.Engine) stamped at every torrent
    // job (re)submission. Keeps the option map the job started with until the
    // user opts into "Apply to running torrents". Null = no capture yet
    // (legacy rows / fresh rows before first submit).
    // TASK 0.51 (Feature F10 / B2): per-torrent overrides (typed).
    // null = no overrides on this row. Serialized into the infohash-keyed
    // profile store on every persist so AT-15 restarts restore them 1:1.
    public Gannet.Core.Engine.TorrentPerTorrentOverrides? TorrentOverrides { get; internal set; }
    public string? TorrentJobOptionsSnapshotJson { get; internal set; }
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
    // Per-download completion action override (null = use global CompletedFileAction;
    // "none" | "open-file" | "open-folder") and whether to close the progress window on complete.
    public string? CompletionActionOverride { get; internal set; }
    public bool CloseProgressOnComplete { get; internal set; }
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
    public string SourceUrl { get; internal set; } = "";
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
    // Transient DPAPI blob retained when an existing store entry failed to
    // decrypt on load, so later saves do not overwrite or erase it.
    internal string? PreservedProtectedAuthPass { get; set; }
    // Cookies scoped to the download URL. Browser captures carry their own
    // User-Agent; manual adds use AppSettings.ManualUserAgent (empty = the
    // HTTP client default). Legacy persisted rows may have neither.
    public List<BrowserCookie> BrowserCookies { get; internal set; } = new();
    public string UserAgent { get; internal set; } = "";

    internal readonly object _lock = new();
    private string _targetPath = string.Empty;
    private long _downloaded;
    private long _total;
    private bool _unknownSize;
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
    public bool UnknownSize
    {
        get { lock (_lock) return _unknownSize; }
        set { lock (_lock) _unknownSize = value; }
    }
    public bool IsPauseRequested { get; internal set; }
    public int ReconnectAttempt { get; internal set; }
    public int ReconnectMaxAttempts { get; internal set; }
    public DateTime? ReconnectNextRetryUtc { get; internal set; }
    // True when the user paused this row by hand (row menu / toolbar / shortcut)
    // rather than the queue scheduler or the quota limiter. A manual pause is a
    // decision that stays out of the queue's reach: the lane can drain, but the
    // row is never retried or resumed by the scheduler.
    internal bool ManualPause { get; set; }
    // True while the row waits in the lane queue without ever being started
    // (Add Later / CLI /a). A deferred row holds its place in the queue but the
    // pump must not start it: it runs only on an explicit Resume or lane Start.
    internal bool IsDeferred { get; set; }
    private DateTime? _scheduledStartUtc;
    public DateTime? ScheduledStartUtc
    {
        get => _scheduledStartUtc;
        internal set
        {
            var normalized = value is { } dt
                ? (dt.Kind == DateTimeKind.Local ? dt.ToUniversalTime() : DateTime.SpecifyKind(dt, DateTimeKind.Utc))
                : (DateTime?)null;
            if (_scheduledStartUtc == normalized) return;
            _scheduledStartUtc = normalized;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowScheduledBadge));
            OnPropertyChanged(nameof(ScheduledBadgeText));
            OnPropertyChanged(nameof(StateLabel));
            OnPropertyChanged(nameof(FileTooltipText));
        }
    }
    public bool ShowScheduledBadge => _scheduledStartUtc is not null;
    public string ScheduledBadgeText => _scheduledStartUtc is { } utc
        ? string.Format(
            System.Globalization.CultureInfo.CurrentCulture,
            Strings.GetOr("schedule-row-badge", "Scheduled · {0}"),
            ScheduleTimeFormat.DayTime(utc))
        : "";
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
    internal bool OverwriteOnPublish { get; set; }
    // TASK 0.42 (Feature F1 / A1): in-place engine restart reattach. Set by the
    // engine-restart orchestrator on torrent rows whose engine jobs died with the
    // old child. The torrent submission path skips the startup-recovery gate and
    // the TryReuse adoption for these rows (their GIDs are stale by construction),
    // because the orchestrator re-creates the jobs itself.
    internal bool EngineRestartReattach { get; set; }
    // TASK 0.42 (Feature F1 / A1): previously-paused rows (RecoveryIntent
    // UserPaused, engine job orphaned by the swap) are re-created as jobs but
    // must NOT run: the submission path pauses the new job immediately and
    // settles the row back to Paused without entering the poll loop's run path.
    internal bool EngineRestartReattachPaused { get; set; }
    // Set when a stream row is removed while its run is still winding down:
    // the run deletes its resumable work directory when it settles.
    internal bool DiscardStreamWorkOnFinish { get; set; }
    // Site Grabber overwrite intent: the project planned this exact path and a
    // fresh run must replace the old file instead of renaming around it.
    public bool AllowOverwrite { get; init; }
    internal int RunGeneration;

    public string FileNameText => FileName;
    public override string ToString() => FileNameText;
    public string SizeText => UnknownSize
        ? Strings.GetOr("size-unknown", "Unknown")
        : (_totalIsEstimate ? "~" : "") + HumanSize(Math.Max(_total, _downloaded));
    public string PercentText => _total <= 0 && _downloaded <= 0 ? "--" : $"{Percent:F1}%";
    public double Percent
    {
        get
        {
            if (_total <= 0 && _downloaded <= 0) return 0;
            var current = Math.Min(100.0, 100.0 * _downloaded / Math.Max(Math.Max(_total, _downloaded), 1));
            var floor = State == DownloadState.Running ? Math.Min(_percentFloor, 99.9) : _percentFloor;
            var val = Math.Max(current, floor);
            if (State == DownloadState.Running && val >= 100.0)
            {
                // While still actively downloading or merging streams, never falsely advertise 100.0%
                return 99.9;
            }
            return val;
        }
    }
    public string ConnectionsText => State is DownloadState.Running ? $"{Connections} conns" : "-";
    // Queue marker: numbered queue label while the row waits in the pending
    // queue (our single scheduler queue), blank while active or terminal.
    // Queue marker: associated named queue lane render, sorted and reported through the queue column.
    private string _queue = QueueNames.MainQueueKey;
    public string Queue
    {
        get => _queue;
        set
        {
            var next = QueueNames.NormalizeKey(value);
            if (string.Equals(_queue, next, StringComparison.Ordinal)) return;
            _queue = next;
            RaiseQueueChanged();
        }
    }
    public string QueueText => Queue;
    public string QueueDisplayShort => QueueNames.DisplayName(Queue);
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

    public System.Windows.Media.Brush MediaTypeBadgeBackground => ThemeManager.GetBrush("AccentMutedBrush");

    public System.Windows.Media.Brush MediaTypeBadgeForeground => ThemeManager.GetBrush("TextSecondaryBrush");

    public System.Windows.Visibility MediaTypeBadgeVisibility => System.Windows.Visibility.Visible;

    public string FileTooltipText =>
        $"{FileNameText}\nType: {(MediaTypeTag == "sub" ? "Subtitle file" : MediaTypeTag == "doc" ? "Document" : MediaTypeTag == "archive" ? "Archive" : MediaTypeTag == "file" ? "File" : MediaTypeTag == "audio" ? "Audio only" : MediaTypeTag == "video" ? "Video only (no audio)" : "Video + Audio")}\nSize: {SizeText}\nStatus: {StatusText}\nFolder: {SavePathText}"
        + (_scheduledStartUtc is { } scheduledUtc ? $"\nStarts: {ScheduleTimeFormat.DayTime(scheduledUtc)}" : "");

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
                DownloadState.Seeding => "Seeding",
                DownloadState.Cancelled => "cancelled",
                DownloadState.Error => "error: " + (_errorMessage ?? "?"),
                DownloadState.Queued => "queued",
                _ => "?"
            };
        }
    }
    public string CategoryIconGeometry => CategoryGlyphs.For(Category);
    public string CategoryColorBrush => CategoryGlyphs.AccentFor(Category);

    internal void RefreshAppearance()
    {
        OnPropertyChanged(nameof(StateBrush));
        OnPropertyChanged(nameof(StateTintBrush));
        OnPropertyChanged(nameof(ProgressBrush));
        OnPropertyChanged(nameof(MediaTypeBadgeBackground));
        OnPropertyChanged(nameof(MediaTypeBadgeForeground));
        OnPropertyChanged(nameof(CategoryColorBrush));
        OnPropertyChanged(nameof(CategoryTileBrush));
    }

    // ---- Obsidian row surface ------------------------------------------------
    // All of these are presentation-only projections of the existing model so
    // the composite row can bind without a value converter chain per cell.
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

    public string IdentityMetaText
    {
        get
        {
            if (!IsTorrentRow) return $"{HostText}  ·  {CategoryLabel}";
            var kind = Url.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase)
                ? Strings.GetOr("torrent-meta-magnet", "Magnet")
                : Strings.GetOr("torrent-meta-torrent", "Torrent");
            var privacy = TorrentIsPrivate ? "  ·  " + Strings.GetOr("private", "Private") : "";
            return $"{kind}{privacy}  ·  {CategoryLabel}";
        }
    }

    public Brush CategoryTileBrush
    {
        get
        {
            var color = (Color)ColorConverter.ConvertFromString(CategoryColorBrush);
            var brush = new SolidColorBrush(Color.FromArgb(0x1F, color.R, color.G, color.B));
            brush.Freeze();
            return brush;
        }
    }

    public bool IsRunning => State == DownloadState.Running;
    public bool IsPaused => State == DownloadState.Paused;
    public bool IsCompleted => State == DownloadState.Completed;
    public bool IsSeeding => State == DownloadState.Seeding;
    public bool IsTorrentRow => string.Equals(StreamType, "torrent", StringComparison.OrdinalIgnoreCase)
        || Url.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase);
    public bool ShowPrivateBadge => IsTorrentRow && TorrentIsPrivate;

    // ---- Swarm / seeding readouts -------------------------------------------
    // All values arrive from the existing aria2 tellStatus poll. Nothing here
    // is inferred from a UI timer or a second engine query.
    public long TorrentUploadSpeedBytes { get { lock (_lock) return _torrentUploadSpeedBytes; } }
    public long TorrentDownloadSpeedBytes { get { lock (_lock) return _torrentDownloadSpeedBytes; } }
    public long TorrentUploadedBytes { get { lock (_lock) return _torrentUploadedBytes; } }
    public int TorrentSeeders { get { lock (_lock) return _torrentSeeders; } }
    public int TorrentConnections { get { lock (_lock) return _torrentConnections; } }
    public DateTimeOffset? SeedingSinceUtc { get { lock (_lock) return _seedingSinceUtc; } }

    public string TorrentUploadText => TorrentUploadSpeedBytes <= 0
        ? "--" : HumanRate(TorrentUploadSpeedBytes);

    public string TorrentRatioText
    {
        get
        {
            var total = TotalSize;
            if (total <= 0) return "--";
            var uploaded = Math.Max(0, PriorSessionUploadedBytes) + Math.Max(0, TorrentUploadedBytes);
            return (uploaded / (double)total).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    // Seed goal captured with the job. Older rows have no snapshot, so the
    // line is simply omitted rather than guessed from current global settings.
    public string TorrentSeedGoalText
    {
        get
        {
            if (!IsTorrentRow || string.IsNullOrWhiteSpace(TorrentJobOptionsSnapshotJson)) return "";
            try
            {
                var snapshot = JsonSerializer.Deserialize<TorrentJobOptionsSnapshot>(TorrentJobOptionsSnapshotJson);
                if (snapshot is null) return "";
                return snapshot.SeedGoal switch
                {
                    TorrentSeedGoalMode.NoSeed => Strings.GetOr("torrent-goal-no-seed", "no seeding"),
                    TorrentSeedGoalMode.UntilRatio => $"ratio {snapshot.SeedRatio:0.00}",
                    TorrentSeedGoalMode.ForMinutes => $"{snapshot.SeedTimeMinutes:0} min",
                    TorrentSeedGoalMode.RatioOrMinutes => $"ratio {snapshot.SeedRatio:0.00} / {snapshot.SeedTimeMinutes:0} min",
                    TorrentSeedGoalMode.UntilStopped => Strings.GetOr("torrent-goal-until-stopped", "until stopped"),
                    _ => ""
                };
            }
            catch { return ""; }
        }
    }

    public string TorrentSwarmText
    {
        get
        {
            if (!IsTorrentRow) return "";
            var seeders = TorrentSeeders;
            var peers = TorrentConnections;
            if (seeders <= 0 && peers <= 0) return "";
            return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                Strings.GetOr("torrent-swarm-counts", "{0} seeds · {1} peers"), seeders, peers);
        }
    }

    public string TorrentSeedingForText
    {
        get
        {
            if (!IsSeeding) return "";
            var since = SeedingSinceUtc;
            if (since is null) return "";
            var span = DateTimeOffset.UtcNow - since.Value;
            if (span < TimeSpan.Zero) span = TimeSpan.Zero;
            return FormatSpan(span.TotalSeconds);
        }
    }

    // One compact line for the row. Only real observations are shown; unknown
    // values are omitted rather than rendered as zero.
    public string TorrentTelemetryText
    {
        get
        {
            if (!IsTorrentRow) return "";
            var parts = new List<string>(4);
            if (TorrentUploadSpeedBytes > 0)
                parts.Add("UL " + TorrentUploadText);
            var ratio = TorrentRatioText;
            if (ratio != "--")
            {
                var goal = TorrentSeedGoalText;
                parts.Add(goal.Length > 0 ? $"ratio {ratio} / {goal}" : "ratio " + ratio);
            }
            var swarm = TorrentSwarmText;
            if (swarm.Length > 0) parts.Add(swarm);
            if (SeedingSinceUtc is not null && IsSeeding)
                parts.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    Strings.GetOr("torrent-seeding-for", "seeding {0}"), TorrentSeedingForText));
            return string.Join("  ·  ", parts);
        }
    }

    public bool ShowTorrentTelemetry => IsTorrentRow
        && State is DownloadState.Running or DownloadState.Seeding
        && TorrentTelemetryText.Length > 0;
    public bool IsError => State == DownloadState.Error;
    public bool IsStalled => State == DownloadState.Stalled;
    public bool ShowPauseAction => State is DownloadState.Running or DownloadState.Seeding;
    public bool ShowResumeAction => State is DownloadState.Paused or DownloadState.Cancelled
        or DownloadState.Queued || (State is DownloadState.Error or DownloadState.Stalled && CanResume);
    public string ResumeActionTooltip => State == DownloadState.Cancelled
        ? Strings.Get("restart-download")
        : Strings.Get("resume-download");
    public bool ShowRetryAction => State is DownloadState.Error or DownloadState.Stalled && !CanResume;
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
        DownloadState.Seeding => Strings.Get("timeline-seeding"),
        DownloadState.Queued => Strings.Format("timeline-in-queue", QueueDisplayShort),
        DownloadState.Error => ErrorLogText,
        DownloadState.Stalled => ErrorLogText,
        DownloadState.Cancelled => Strings.Get("timeline-cancelled"),
        DownloadState.Probing => Strings.Get("timeline-contacting"),
        _ => ""
    };
    // The payload track shows the total on top and the live percentage beneath
    // it only while a transfer has meaningful progress to report.
    public bool ShowInlinePercent => (State is DownloadState.Running or DownloadState.Paused
        or DownloadState.Probing or DownloadState.Seeding) && Percent > 0;
    public string ErrorLogText => string.IsNullOrWhiteSpace(_errorMessage)
        ? Strings.Get("download-failed") : _errorMessage!;
    public bool HasReferrer => !string.IsNullOrWhiteSpace(Referrer);
    public string ReferrerTooltipText => HasReferrer ? Referrer : Strings.Get("no-referrer");

    public string StateLabel => State == DownloadState.Queued && _scheduledStartUtc is not null
        ? Strings.GetOr("state-scheduled", "Scheduled")
        : State switch
    {
        DownloadState.Probing => Strings.Get("state-probing"),
        DownloadState.Running => _errorMessage is null
            ? Strings.Get("state-downloading") : Strings.Get("state-retrying"),
        DownloadState.Paused => IsHeld ? Strings.Get("state-held") : Strings.Get("state-paused"),
        DownloadState.Completed => Strings.Get("state-complete"),
        DownloadState.Seeding => Strings.Get("state-seeding"),
        DownloadState.Cancelled => Strings.Get("state-cancelled"),
        DownloadState.Error => Strings.Get("state-error"),
        DownloadState.Stalled => Strings.Get("state-stalled"),
        DownloadState.Queued => Strings.Get("state-queued"),
        _ => Strings.Get("state-unknown")
    };

    public Brush StateBrush => State switch
    {
        DownloadState.Running => ThemeManager.GetBrush("RunningStateBrush"),
        DownloadState.Probing => ThemeManager.GetBrush("ProbingStateBrush"),
        DownloadState.Paused => ThemeManager.GetBrush("PausedStateBrush"),
        DownloadState.Completed or DownloadState.Seeding => ThemeManager.GetBrush("CompleteStateBrush"),
        DownloadState.Error => ThemeManager.GetBrush("ErrorStateBrush"),
        DownloadState.Stalled => ThemeManager.GetBrush("StalledStateBrush"),
        _ => ThemeManager.GetBrush("MutedStateBrush")
    };

    public Brush StateTintBrush => State switch
    {
        DownloadState.Running => ThemeManager.GetBrush("RunningTintBrush"),
        DownloadState.Probing => ThemeManager.GetBrush("ProbingTintBrush"),
        DownloadState.Paused => ThemeManager.GetBrush("PausedTintBrush"),
        DownloadState.Completed or DownloadState.Seeding => ThemeManager.GetBrush("CompleteTintBrush"),
        DownloadState.Error => ThemeManager.GetBrush("ErrorTintBrush"),
        DownloadState.Stalled => ThemeManager.GetBrush("StalledTintBrush"),
        _ => ThemeManager.GetBrush("MutedTintBrush")
    };

    public Brush ProgressBrush => State switch
    {
        DownloadState.Running => ThemeManager.GetBrush("RunningStateBrush"),
        DownloadState.Probing => ThemeManager.GetBrush("ProbingStateBrush"),
        DownloadState.Paused => ThemeManager.GetBrush("PausedStateBrush"),
        DownloadState.Completed or DownloadState.Seeding => ThemeManager.GetBrush("CompleteStateBrush"),
        DownloadState.Error => ThemeManager.GetBrush("ErrorStateBrush"),
        DownloadState.Stalled => ThemeManager.GetBrush("StalledStateBrush"),
        DownloadState.Queued or DownloadState.Cancelled => ThemeManager.GetBrush("MutedStateBrush"),
        _ => ThemeManager.GetBrush("RunningStateBrush")
    };

    public double ProgressValue => State is DownloadState.Completed or DownloadState.Seeding ? 1d
        : Math.Clamp(Percent / 100d, 0d, 1d);

    public string PercentDisplayText => State is DownloadState.Completed or DownloadState.Seeding ? "100%"
        : PercentText;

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
        DownloadState.Seeding => TorrentUploadSpeedBytes > 0 ? "UL " + TorrentUploadText : SizeText,
        DownloadState.Queued => "Queued",
        DownloadState.Error => "Failed",
        DownloadState.Stalled => "Stalled",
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
        DownloadState.Seeding => TorrentSwarmText.Length > 0
            ? TorrentSwarmText
            : (TorrentSeedGoalText.Length > 0 ? TorrentSeedGoalText : "Seeding"),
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
            if (State is DownloadState.Completed or DownloadState.Seeding) bytes = Math.Max(TotalSize, bytes);
            if (seconds < 0.5 || bytes <= 0) return "--";
            return HumanRate(bytes / seconds);
        }
    }

    public string ElapsedText => FormatSpan(ActiveSeconds);
    // HLS/DASH keep completed parts in a stable work directory, so pause and
    // restart-resume are supported for them too. yt-dlp owns its own partial
    // files and is restarted from scratch by this app. Unknown-length direct
    // streams (TotalSize == 0) cannot safely resume by byte offset.
    public bool CanResume => StreamType is not ("youtube" or "ytdl")
        && (StreamType is ("hls" or "dash") || TotalSize > 0);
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

    // TASK 0.84 (F25): intake of the REAL per-row `connections` from aria2
    // TellStatusAsync. Null = not yet observed (watchdog treats it as Unknown).
    public void NoteObservedConnections(long? observed) => ObservedConnections = observed;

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
            // Segment workers raise progress from parallel threads, so a
            // cumulative event can arrive after a newer one. Honouring the
            // older value would roll the row (and a later pause) backward.
            if (downloaded > 0 && _downloaded > 0 && downloaded < _downloaded) return;
            if (downloaded == 0 && _downloaded > 0) _percentFloor = 0;
            _downloaded = downloaded;
            if (total > 0)
            {
                if (_unknownSize && total <= downloaded && _state != DownloadState.Completed)
                {
                    _total = 0;
                }
                else
                {
                    if (total > downloaded)
                    {
                        _unknownSize = false;
                    }
                    if (_total > 0 && Math.Abs(total - _total) < Math.Max(64 * 1024, _total / 100))
                    {
                        total = _total;
                    }
                    _total = Math.Max(total, downloaded);
                }
            }
            else
            {
                _unknownSize = true;
                _total = 0;
            }
            _totalIsEstimate = estimate;
            if (_total > 0 && _downloaded > 0)
            {
                var pct = Math.Min(100.0, 100.0 * _downloaded / _total);
                // When denominator grows (e.g. secondary audio stream discovered), re-anchor floor
                if (pct < _percentFloor) _percentFloor = pct;
                var maxFloor = State == DownloadState.Running ? 99.9 : 100.0;
                var cappedPct = Math.Min(pct, maxFloor);
                if (cappedPct > _percentFloor) _percentFloor = cappedPct;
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
        return _rateBytesPerSec <= 0 ? "--" : HumanRate(_rateBytesPerSec);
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
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0) return "--";
        return ProgressFormat.FormatDurationShort(TimeSpan.FromSeconds(seconds));
    }

    public void TouchLastAttempt() => LastAttemptUtc = DateTime.UtcNow;

    private string? _lastPercentText;
    private string? _lastSizeText;
    private string? _lastStatusText;
    private string? _lastConnectionsText;
    private string? _lastQueueText;
    private string? _lastQueueDisplayShort;
    private string? _lastAttemptText;
    private long _lastRemaining = -1;
    private string? _lastIdentityMetaText;
    private string? _lastPhaseText;
    private bool? _lastIsRunning;
    private bool? _lastIsPaused;
    private bool? _lastIsCompleted;
    private bool? _lastIsError;
    private bool? _lastShowPauseAction;
    private bool? _lastShowResumeAction;
    private string? _lastResumeActionTooltip;
    private bool? _lastShowRetryAction;
    private bool? _lastShowDeleteAction;
    private bool? _lastShowTelemetryDetail;
    private bool? _lastShowPercentDisplay;
    private string? _lastTimelineText;
    private bool? _lastShowInlinePercent;
    private string? _lastErrorLogText;
    private string? _lastStateLabel;
    private Brush? _lastStateBrush;
    private Brush? _lastStateTintBrush;
    private Brush? _lastProgressBrush;
    private double _lastProgressValue = double.NaN;
    private string? _lastPercentDisplayText;
    private string? _lastCompletedAgoText;
    private string? _lastTelemetryPrimaryText;
    private string? _lastTelemetrySecondaryText;
    private string? _lastDescriptionText;
    private string? _lastMediaTypeBadgeText;
    private Brush? _lastMediaTypeBadgeBackground;
    private Brush? _lastMediaTypeBadgeForeground;
    private string? _lastFileTooltipText;
    private string? _lastCategoryIconGeometry;
    private string? _lastCategoryColorBrush;
    private string? _lastCategoryLabel;
    private bool? _lastShowScheduledBadge;
    private string? _lastScheduledBadgeText;

    public void RefreshUi()
    {
        Raise(ref _lastPercentText, PercentText, nameof(PercentText));
        Raise(ref _lastSizeText, SizeText, nameof(SizeText));
        Raise(ref _lastStatusText, StatusText, nameof(StatusText));
        Raise(ref _lastConnectionsText, ConnectionsText, nameof(ConnectionsText));
        Raise(ref _lastQueueText, QueueText, nameof(QueueText));
        Raise(ref _lastQueueDisplayShort, QueueDisplayShort, nameof(QueueDisplayShort));
        Raise(ref _lastAttemptText, LastAttemptText, nameof(LastAttemptText));
        Raise(ref _lastRemaining, Remaining, nameof(Remaining));
        var wasSpeed = SpeedText;
        SpeedText = ComputeSpeed();
        if (!string.Equals(wasSpeed, SpeedText, StringComparison.Ordinal))
        {
            OnPropertyChanged(nameof(SpeedText));
        }
        var wasLeft = TimeLeftText;
        TimeLeftText = State is DownloadState.Running && TotalSize > 0 && _rateBytesPerSec > 0
            ? FormatLeft(Remaining / (double)_rateBytesPerSec)
            : "--";
        if (!string.Equals(wasLeft, TimeLeftText, StringComparison.Ordinal))
        {
            OnPropertyChanged(nameof(TimeLeftText));
        }

        // Composite-row projections.
        Raise(ref _lastIdentityMetaText, IdentityMetaText, nameof(IdentityMetaText));
        Raise(ref _lastPhaseText, PhaseText, nameof(PhaseText));
        Raise(ref _lastIsRunning, IsRunning, nameof(IsRunning));
        Raise(ref _lastIsPaused, IsPaused, nameof(IsPaused));
        Raise(ref _lastIsCompleted, IsCompleted, nameof(IsCompleted));
        Raise(ref _lastIsError, IsError, nameof(IsError));
        Raise(ref _lastShowPauseAction, ShowPauseAction, nameof(ShowPauseAction));
        Raise(ref _lastShowResumeAction, ShowResumeAction, nameof(ShowResumeAction));
        Raise(ref _lastResumeActionTooltip, ResumeActionTooltip, nameof(ResumeActionTooltip));
        Raise(ref _lastShowRetryAction, ShowRetryAction, nameof(ShowRetryAction));
        Raise(ref _lastShowDeleteAction, ShowDeleteAction, nameof(ShowDeleteAction));
        Raise(ref _lastShowTelemetryDetail, ShowTelemetryDetail, nameof(ShowTelemetryDetail));
        Raise(ref _lastShowPercentDisplay, ShowPercentDisplay, nameof(ShowPercentDisplay));
        Raise(ref _lastTimelineText, TimelineText, nameof(TimelineText));
        Raise(ref _lastShowInlinePercent, ShowInlinePercent, nameof(ShowInlinePercent));
        Raise(ref _lastErrorLogText, ErrorLogText, nameof(ErrorLogText));
        Raise(ref _lastStateLabel, StateLabel, nameof(StateLabel));
        Raise(ref _lastStateBrush, StateBrush, nameof(StateBrush));
        Raise(ref _lastStateTintBrush, StateTintBrush, nameof(StateTintBrush));
        Raise(ref _lastProgressBrush, ProgressBrush, nameof(ProgressBrush));
        Raise(ref _lastProgressValue, ProgressValue, nameof(ProgressValue));
        Raise(ref _lastPercentDisplayText, PercentDisplayText, nameof(PercentDisplayText));
        Raise(ref _lastCompletedAgoText, CompletedAgoText, nameof(CompletedAgoText));
        Raise(ref _lastTelemetryPrimaryText, TelemetryPrimaryText, nameof(TelemetryPrimaryText));
        Raise(ref _lastTelemetrySecondaryText, TelemetrySecondaryText, nameof(TelemetrySecondaryText));
        Raise(ref _lastDescriptionText, DescriptionText, nameof(DescriptionText));
        Raise(ref _lastMediaTypeBadgeText, MediaTypeBadgeText, nameof(MediaTypeBadgeText));
        Raise(ref _lastMediaTypeBadgeBackground, MediaTypeBadgeBackground, nameof(MediaTypeBadgeBackground));
        Raise(ref _lastMediaTypeBadgeForeground, MediaTypeBadgeForeground, nameof(MediaTypeBadgeForeground));
        Raise(ref _lastFileTooltipText, FileTooltipText, nameof(FileTooltipText));
        Raise(ref _lastCategoryIconGeometry, CategoryIconGeometry, nameof(CategoryIconGeometry));
        var categoryColorBrush = CategoryColorBrush;
        if (!string.Equals(_lastCategoryColorBrush, categoryColorBrush, StringComparison.Ordinal))
        {
            _lastCategoryColorBrush = categoryColorBrush;
            OnPropertyChanged(nameof(CategoryColorBrush));
            OnPropertyChanged(nameof(CategoryTileBrush));
        }
        Raise(ref _lastCategoryLabel, CategoryLabel, nameof(CategoryLabel));
        Raise(ref _lastShowScheduledBadge, ShowScheduledBadge, nameof(ShowScheduledBadge));
        Raise(ref _lastScheduledBadgeText, ScheduledBadgeText, nameof(ScheduledBadgeText));
    }

    internal void SetTerminated(DownloadState state, string? error = null)
    {
        lock (_lock)
        {
            // Keep scheduled rows Queued so stale cancellation or poll handlers
            // from an earlier run cannot flip them to another state. Real
            // clearing paths (release, Resume, Cancel, RemoveSchedule) clear
            // ScheduledStartUtc before transitioning.
            if (_scheduledStartUtc is not null && state != DownloadState.Queued)
                return;
            var wasRunning = _state == DownloadState.Running;
            _state = state;
            // D-027: an engine/parse error can quote the URL it was given
            // (a magnet with a tracker passkey). The row keeps only a redacted
            // message, so it is safe in the UI, in the store and in reports.
            _errorMessage = error is null ? null : Gannet.Core.Models.TrackerSecret.RedactUrl(error);
            _ticks.Clear();
            if (state != DownloadState.Running)
            {
                ReconnectAttempt = 0;
                ReconnectMaxAttempts = 0;
                ReconnectNextRetryUtc = null;
            }
            if (state is DownloadState.Completed or DownloadState.Error or DownloadState.Cancelled
                or DownloadState.Seeding or DownloadState.Stalled)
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
            if (string.Equals(StreamType, "torrent", StringComparison.OrdinalIgnoreCase))
            {
                RecoveryIntent = state switch
                {
                    DownloadState.Running or DownloadState.Probing => TorrentRecoveryIntent.Active,
                    DownloadState.Queued => TorrentRecoveryIntent.Waiting,
                    DownloadState.Paused => ManualPause ? TorrentRecoveryIntent.UserPaused : TorrentRecoveryIntent.Stopped,
                    DownloadState.Seeding => TorrentRecoveryIntent.Active,
                    DownloadState.Completed => TorrentRecoveryIntent.Stopped,
                    DownloadState.Cancelled => TorrentRecoveryIntent.Stopped,
                    DownloadState.Error => TorrentRecoveryIntent.Failed,
                    DownloadState.Stalled => TorrentRecoveryIntent.Failed,
                    _ => TorrentRecoveryIntent.RecoveryRequired
                };
            }
        }
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(AverageSpeedText));
        OnPropertyChanged(nameof(ElapsedText));
        OnPropertyChanged(nameof(PhaseText));
        RefreshUi();
    }

    // Torrent payload is complete and verified while the engine keeps seeding.
    // The row stays in the list in the Seeding state until aria2.onDownloadComplete
    // (Event B) transitions it to Completed; HTTP rows never enter this state.
    internal void SetTorrentSeeding()
    {
        lock (_lock)
        {
            if (_state == DownloadState.Seeding) return; // idempotent across duplicate notifications
            var wasRunning = _state == DownloadState.Running;
            _state = DownloadState.Seeding;
            _seedingSinceUtc ??= PayloadCompleteAtUtc ?? DateTimeOffset.UtcNow;
            _errorMessage = null;
            _ticks.Clear();
            _phaseText = null;
            if (wasRunning && _activeStartedTicks != 0)
            {
                _activeElapsedTicks += Stopwatch.GetTimestamp() - _activeStartedTicks;
                _activeStartedTicks = 0;
            }
            if (string.Equals(StreamType, "torrent", StringComparison.OrdinalIgnoreCase))
            {
                RecoveryIntent = TorrentRecoveryIntent.Active;
            }
        }
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(AverageSpeedText));
        OnPropertyChanged(nameof(ElapsedText));
        OnPropertyChanged(nameof(PhaseText));
        NotifyTorrentTelemetry();
        RefreshUi();
    }

    // Called from the single existing tellStatus poll. The row never starts a
    // second engine query just to render these numbers.
    internal void NoteTorrentSwarm(long uploadSpeedBytes, long downloadSpeedBytes,
        long uploadedBytes, int seeders, int connections)
    {
        lock (_lock)
        {
            _torrentUploadSpeedBytes = Math.Max(0, uploadSpeedBytes);
            _torrentDownloadSpeedBytes = Math.Max(0, downloadSpeedBytes);
            _torrentUploadedBytes = Math.Max(0, uploadedBytes);
            _torrentSeeders = Math.Max(0, seeders);
            _torrentConnections = Math.Max(0, connections);
        }
        NotifyTorrentTelemetry();
    }

    internal void ResetTorrentSwarmTelemetry()
    {
        lock (_lock)
        {
            _torrentUploadSpeedBytes = 0;
            _torrentDownloadSpeedBytes = 0;
            _torrentUploadedBytes = 0;
            _torrentSeeders = 0;
            _torrentConnections = 0;
            _seedingSinceUtc = null;
        }
        NotifyTorrentTelemetry();
    }

    private void NotifyTorrentTelemetry()
    {
        OnPropertyChanged(nameof(TorrentUploadSpeedBytes));
        OnPropertyChanged(nameof(TorrentDownloadSpeedBytes));
        OnPropertyChanged(nameof(TorrentUploadedBytes));
        OnPropertyChanged(nameof(TorrentSeeders));
        OnPropertyChanged(nameof(TorrentConnections));
        OnPropertyChanged(nameof(TorrentUploadText));
        OnPropertyChanged(nameof(TorrentRatioText));
        OnPropertyChanged(nameof(TorrentSeedGoalText));
        OnPropertyChanged(nameof(TorrentSwarmText));
        OnPropertyChanged(nameof(TorrentSeedingForText));
        OnPropertyChanged(nameof(TorrentTelemetryText));
        OnPropertyChanged(nameof(ShowTorrentTelemetry));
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

    internal static string HumanSize(long v)
    {
        return v switch
        {
            >= 1L << 40 => $"{v / (double)(1L << 40):F2} TB",
            >= 1L << 30 => $"{v / (double)(1L << 30):F1} GB",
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
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds <= 0)
        {
            return ProgressFormat.FormatDurationShort(TimeSpan.Zero);
        }
        return ProgressFormat.FormatDurationShort(TimeSpan.FromSeconds(seconds));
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

internal static class ScheduleTimeFormat
{
    public static string DayTime(DateTime utc)
    {
        var normalized = utc.Kind == DateTimeKind.Local
            ? utc.ToUniversalTime()
            : DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        var local = normalized.ToLocalTime();
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        return $"{culture.DateTimeFormat.GetAbbreviatedDayName(local.DayOfWeek)} {local.ToString("t", culture)}";
    }

    public static string DayDateTime(DateTime utc)
    {
        var normalized = utc.Kind == DateTimeKind.Local
            ? utc.ToUniversalTime()
            : DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        var local = normalized.ToLocalTime();
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        var abbrevDay = culture.DateTimeFormat.GetAbbreviatedDayName(local.DayOfWeek);
        var abbrevMonth = culture.DateTimeFormat.GetAbbreviatedMonthName(local.Month);
        var shortTime = local.ToString("t", culture);
        return $"{abbrevDay} {local.Day} {abbrevMonth}, {shortTime}";
    }

    public static string StartsText(DateTime utc)
    {
        var normalized = utc.Kind == DateTimeKind.Local
            ? utc.ToUniversalTime()
            : DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        var local = normalized.ToLocalTime();
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        return Strings.Format(
            "eta-starts-format",
            culture.DateTimeFormat.GetAbbreviatedDayName(local.DayOfWeek),
            local.ToString("t", culture));
    }
}

public sealed class PersistedDownload
{
    public string Url { get; set; } = string.Empty;
    public string TargetPath { get; set; } = string.Empty;
    public string JournalPath { get; set; } = string.Empty;
    // Stable identity of one download cycle for a row; see DownloadRow.CycleId.
    public string CycleId { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public long TotalSize { get; set; }
    public bool UnknownSize { get; set; }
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
    // Transient only: carries an undecryptable DPAPI blob from Load to the
    // runtime DownloadRow so later saves preserve it verbatim.
    [System.Text.Json.Serialization.JsonIgnore]
    public string? AuthPassPreservedProtected { get; set; }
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
    public int[]? TorrentFileSelection { get; set; }
    public string? TorrentRecoveryIntent { get; set; }
    public DateTimeOffset? PayloadCompleteAtUtc { get; set; }
    public List<string>? TorrentTrackers { get; set; } // operator-added announce URLs; merged into bt-tracker on submit/restore
    public bool SeedingActive { get; set; }
    public bool SeedingStopped { get; set; }
    public long PriorSessionUploadedBytes { get; set; }
    public DateTimeOffset? PayloadCompletionNotifiedAtUtc { get; set; }
    public bool IsPrivateTorrent { get; set; }
    public string TorrentInfoHash { get; set; } = "";
    public bool TorrentRemoveUnselectedFiles { get; set; }
    public bool SeedExistingFiles { get; set; }
    public List<PersistedTorrentFile>? TorrentAllFiles { get; set; }
    public string TorrentRootFolder { get; set; } = "";
    public string? Aria2Gid { get; set; }
    // TASK 0.51 (Feature F10 / B2): per-torrent overrides for this row.
    // Keyed by normalized infohash in the profile store
    // (torrent-overrides.json) so re-adds of the same torrent restore them.
    // Older stores omit it; readers treat null as "no overrides".
    public TorrentPerTorrentOverrides? TorrentOverrides { get; set; }
    public List<PersistedTorrentFile>? TorrentSelectedFiles { get; set; }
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
    // Optional UTC instant when a scheduled queued row should start automatically.
    // Older stores omit it (null).
    public DateTime? ScheduledStartUtc { get; set; }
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
    public string? CompletionActionOverride { get; set; }
    public bool CloseProgressOnComplete { get; set; }
    // TASK 0.43 (Feature F2 / A2, AT-11 New-torrents scope): serialized
    // TorrentJobOptionsSnapshot captured at job submission. Older stores omit
    // this field (null); readers treat a missing snapshot as "no capture".
    public string? TorrentJobOptionsSnapshot { get; set; }

    internal static PersistedDownload ToPersisted(DownloadRow row, long? totalSizeOverride = null)
    {
        ArgumentNullException.ThrowIfNull(row);
        var rowSize = totalSizeOverride ?? (row.TotalSize > 0 ? row.TotalSize : row.Downloaded);
        return new PersistedDownload
        {
            // D-027: tracker credentials (passkey/authkey/...) are encrypted
            // before they reach the store; the runtime row keeps the clear
            // value so the engine can still authenticate.
            Url = Gannet.Core.Models.TrackerSecret.ProtectUrl(row.Url),
            TargetPath = row.TargetPath,
            JournalPath = row.JournalPath,
            CycleId = row.CycleId,
            FileName = row.FileNameText,
            TotalSize = rowSize,
            UnknownSize = row.UnknownSize,
            Connections = row.Connections,
            Category = row.Category,
            Queue = row.Queue,
            SourceProject = row.SourceProject,
            AllowOverwrite = row.AllowOverwrite,
            Description = row.Description,
            ProxyProfile = row.ProxyProfileName,
            AuthUser = row.AuthUser,
            AuthPass = StoredCredentialProtection.PersistAuth(row),
            Referrer = Gannet.Core.Models.TrackerSecret.ProtectUrl(row.Referrer),
            ParentUrl = Gannet.Core.Models.TrackerSecret.ProtectUrl(row.ParentUrl),
            SourceUrl = row.SourceUrl is null ? "" : Gannet.Core.Models.TrackerSecret.ProtectUrl(row.SourceUrl),
            BrowserCookies = StoredCredentialProtection.PersistCookies(row),
            UserAgent = row.UserAgent,
            LastAttemptUtc = row.LastAttemptUtc,
            StartedUtc = row.StartedUtc,
            CompletedUtc = row.CompletedUtc,
            ActiveMilliseconds = row.ActiveMilliseconds,
            State = row.State,
            // TASK 0.53 (Feature F12 / B6): the Stalled diagnostic is a
            // persisting user-facing message, not a transient error.
            Error = row.State is DownloadState.Error or DownloadState.Stalled ? row.ErrorMessage : null,
            StreamType = row.StreamType,
            TorrentPayloadIndex = row.TorrentPayloadIndex,
            TorrentFileSelection = row.TorrentFileSelection,
            TorrentRecoveryIntent = row.RecoveryIntent.ToString(),
            PayloadCompleteAtUtc = row.PayloadCompleteAtUtc,
            SeedingActive = row.SeedingActive,
            SeedingStopped = row.SeedingStopped,
            PriorSessionUploadedBytes = row.PriorSessionUploadedBytes,
            PayloadCompletionNotifiedAtUtc = row.PayloadCompletionNotifiedAtUtc,
            TorrentInfoHash = row.TorrentInfoHash,
            TorrentTrackers = row.TorrentTrackers?.Count > 0 ? new List<string>(row.TorrentTrackers) : null,
            IsPrivateTorrent = row.TorrentIsPrivate,
            TorrentRemoveUnselectedFiles = row.TorrentRemoveUnselectedFiles,
            TorrentAllFiles = row.TorrentAllFiles?.Select(f => new PersistedTorrentFile
            {
                Index = f.Index,
                Path = f.Path,
                Length = f.Length
            }).ToList(),
            TorrentRootFolder = row.TorrentRootFolder,
            SeedExistingFiles = row.SeedExistingFiles,
            Aria2Gid = row.Aria2Gid,
            TorrentSelectedFiles = row.TorrentSelectedFiles?.Select(f => new PersistedTorrentFile
            {
                Index = f.Index,
                Path = f.Path,
                Length = f.Length
            }).ToList(),
            DashVideoId = row.DashVideoId,
            DashAudioId = row.DashAudioId,
            DashTextId = row.DashTextId,
            Held = row.IsHeld,
            ManualPause = row.ManualPause,
            IsDeferred = row.IsDeferred,
            ScheduledStartUtc = row.ScheduledStartUtc,
            ConnectionsUseGlobal = row.ConnectionsUseGlobal,
            SpeedLimitKbPerSec = row.SpeedLimitKbPerSec,
            ShutdownOnComplete = row.ShutdownOnComplete,
            ShowCompletionDialog = row.ShowCompletionDialog,
            CompletionActionOverride = row.CompletionActionOverride,
            CloseProgressOnComplete = row.CloseProgressOnComplete,
            // TASK 0.43 (Feature F2 / A2, AT-11 New-torrents scope):
            // per-row job option snapshot (see TorrentJobOptionsSnapshot).
            TorrentJobOptionsSnapshot = row.TorrentJobOptionsSnapshotJson,
            // TASK 0.51 (Feature F10 / B2): per-torrent overrides.
            TorrentOverrides = row.TorrentOverrides
        };
    }

    internal static DownloadRow FromPersisted(PersistedDownload saved)
    {
        ArgumentNullException.ThrowIfNull(saved);
        var authSource = new PersistedDownload
        {
            AuthPass = saved.AuthPass,
            AuthPassPreservedProtected = saved.AuthPassPreservedProtected
        };
        var clearAuthPass = StoredCredentialProtection.UnprotectAuth(authSource);
        var cookies = saved.BrowserCookies ?? new();
        StoredCredentialProtection.UnprotectCookies(cookies);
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
            AuthPass = clearAuthPass,
            PreservedProtectedAuthPass = authSource.AuthPassPreservedProtected,
            Referrer = saved.Referrer ?? "",
            ParentUrl = saved.ParentUrl ?? "",
            SourceUrl = saved.SourceUrl ?? "",
            BrowserCookies = cookies,
            UserAgent = saved.UserAgent ?? "",
            State = saved.State,
            IsHeld = saved.Held && saved.State != DownloadState.Completed,
            ManualPause = saved.ManualPause && saved.State == DownloadState.Paused,
            IsDeferred = saved.IsDeferred && saved.State == DownloadState.Queued,
            ScheduledStartUtc = saved.ScheduledStartUtc is { } scheduledStart
                ? (scheduledStart.Kind == DateTimeKind.Local ? scheduledStart.ToUniversalTime() : DateTime.SpecifyKind(scheduledStart, DateTimeKind.Utc))
                : null,
            ConnectionsUseGlobal = saved.ConnectionsUseGlobal,
            SpeedLimitKbPerSec = saved.SpeedLimitKbPerSec,
            ShutdownOnComplete = saved.ShutdownOnComplete,
            ShowCompletionDialog = saved.ShowCompletionDialog,
            CompletionActionOverride = saved.CompletionActionOverride,
            CloseProgressOnComplete = saved.CloseProgressOnComplete,
            UnknownSize = saved.UnknownSize
        };
        if (Enum.TryParse<TorrentRecoveryIntent>(saved.TorrentRecoveryIntent, ignoreCase: true, out var intent))
        {
            row.RecoveryIntent = intent;
        }
        if (saved.LastAttemptUtc is { } la) row.StampLastAttempt(la);
        row.RestoreTiming(saved.StartedUtc, saved.CompletedUtc, saved.ActiveMilliseconds);
        if (saved.UnknownSize && saved.State != DownloadState.Completed)
        {
            row.NoteProgress(saved.TotalSize, 0);
        }
        else
        {
            row.NoteProgress(0, saved.TotalSize);
        }
        if (saved.State is DownloadState.Error or DownloadState.Stalled)
        {
            row.SetTerminated(saved.State, saved.Error);
        }
        return row;
    }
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

internal static class StoredCredentialProtection
{
    internal static string UnprotectAuth(PersistedDownload row) => UnprotectAuth(row, out _);

    internal static string UnprotectAuth(PersistedDownload row, out bool failed)
    {
        failed = false;
        var stored = row.AuthPass ?? "";
        if (string.IsNullOrEmpty(stored) || !SecretProtector.IsProtected(stored))
            return stored;
        var clear = SecretProtector.Unprotect(stored);
        if (string.IsNullOrEmpty(clear))
        {
            row.AuthPassPreservedProtected = stored;
            failed = true;
            return "";
        }
        row.AuthPassPreservedProtected = null;
        return clear;
    }

    internal static int UnprotectCookies(List<BrowserCookie>? cookies)
    {
        if (cookies is null || cookies.Count == 0) return 0;
        var failures = 0;
        foreach (var cookie in cookies)
        {
            if (cookie is null) continue;
            var stored = cookie.Value ?? "";
            if (string.IsNullOrEmpty(stored) || !SecretProtector.IsProtected(stored))
                continue;
            try
            {
                var clear = SecretProtector.Unprotect(stored);
                if (string.IsNullOrEmpty(clear))
                {
                    cookie.Value = "";
                    cookie.PreservedProtectedValue = stored;
                    failures++;
                }
                else
                {
                    cookie.Value = clear;
                    cookie.PreservedProtectedValue = null;
                }
            }
            catch
            {
                cookie.Value = "";
                cookie.PreservedProtectedValue = stored;
                failures++;
            }
        }
        return failures;
    }

    internal static string PersistAuth(DownloadRow row) =>
        string.IsNullOrEmpty(row.AuthPass)
            ? (row.PreservedProtectedAuthPass ?? "")
            : SecretProtector.Protect(row.AuthPass);

    internal static List<BrowserCookie>? PersistCookies(DownloadRow row)
    {
        if (row.BrowserCookies.Count == 0) return null;
        var result = new List<BrowserCookie>(row.BrowserCookies.Count);
        foreach (var c in row.BrowserCookies)
        {
            result.Add(new BrowserCookie
            {
                Name = c.Name,
                Value = string.IsNullOrEmpty(c.Value)
                    ? (c.PreservedProtectedValue ?? "")
                    : SecretProtector.Protect(c.Value),
                Domain = c.Domain,
                Path = c.Path,
                Secure = c.Secure,
                HttpOnly = c.HttpOnly,
                ExpirationDate = c.ExpirationDate
            });
        }
        return result;
    }
}

public static class DownloadStore
{
    private static string StorePath => Path.Combine(
        Gannet.Core.Engine.ProfileRoot.Root, "downloads.json");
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
            list.Add(PersistedDownload.ToPersisted(row, rowSize));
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
                    try
                    {
                        // TASK 0.51 (Feature F10 / B2): keep the infohash-keyed
                        // override map in step with the persisted rows so a
                        // re-add of the same torrent later offers its saved
                        // Inherit/Set/Locked overrides again.
                        var map = Gannet.Core.Engine.TorrentOverridesStore.Load();
                        foreach (var row in list)
                        {
                            var key = Gannet.Core.Engine.TorrentInfoHash.Normalize(row.TorrentInfoHash);
                            if (key is null) continue;
                            if (row.TorrentOverrides is null || !row.TorrentOverrides.HasAnySetSlot())
                                map.Remove(key);
                            else
                                map[key] = row.TorrentOverrides;
                        }
                        Gannet.Core.Engine.TorrentOverridesStore.Save(map);
                    }
                    catch { /* best-effort store sync */ }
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
        // D-027 migration: legacy stores may hold plaintext tracker credentials.
        // Detect + protect them before anything else reads the file, and make
        // the backup carry the protected form too.
        MigratePlaintextSecrets();
        // D-029 migration: plaintext descriptors (and a plaintext session
        // file) are re-protected here as well. Idempotent and atomic; never
        // strands the only copy (failures keep the artifact and audit it).
        try
        {
            Gannet.Core.Engine.TorrentDescriptorStore.MigratePlaintext(
                new[]
                {
                    Gannet.Core.Engine.ProfileRoot.JournalRoot,
                    Gannet.Core.Engine.ProfileRoot.MetadataCacheDirectory
                },
                Audit);
        }
        catch (Exception ex)
        {
            Audit("migrate-descriptor-failed:" + ex.GetType().Name);
        }
        try
        {
            Gannet.Core.Engine.SessionSanitizer.Sanitize(
                Path.Combine(Gannet.Core.Engine.ProfileRoot.SessionsDirectory, "aria2-session.txt"),
                Audit);
        }
        catch (Exception ex)
        {
            Audit("session-sanitize-failed:" + ex.GetType().Name);
        }
        if (TryLoad(StorePath, out var rows)) return UnprotectRows(rows);
        if (TryLoad(BackupPath, out var backupRows)) return UnprotectRows(backupRows);
        return [];
    }

    /// <summary>
    /// Restores the runtime (decrypted) URL and credential values of restored rows.
    /// </summary>
    private static List<PersistedDownload> UnprotectRows(List<PersistedDownload> rows)
    {
        var authFailures = 0;
        foreach (var row in rows)
        {
            row.Url = Gannet.Core.Models.TrackerSecret.UnprotectUrl(row.Url);
            row.Referrer = Gannet.Core.Models.TrackerSecret.UnprotectUrl(row.Referrer);
            row.ParentUrl = Gannet.Core.Models.TrackerSecret.UnprotectUrl(row.ParentUrl);
            row.SourceUrl = Gannet.Core.Models.TrackerSecret.UnprotectUrl(row.SourceUrl);
            row.AuthPass = StoredCredentialProtection.UnprotectAuth(row, out var authFailed);
            if (authFailed) authFailures++;
            authFailures += StoredCredentialProtection.UnprotectCookies(row.BrowserCookies);
        }
        if (authFailures > 0)
        {
            Audit($"auth-unprotect-failed:{authFailures}");
        }
        return rows;
    }

    /// <summary>
    /// D-027 migration: rewrites the store (and its backup) so no plaintext
    /// tracker credential survives. Idempotent, atomic, and never discards a
    /// credential silently: a value that cannot be protected keeps the row but
    /// is reported through the audit log (without the credential itself).
    /// </summary>
    private static void MigratePlaintextSecrets()
    {
        foreach (var path in new[] { StorePath, BackupPath })
        {
            try
            {
                if (!File.Exists(path)) continue;
                var raw = File.ReadAllText(path);
                if (raw.Length == 0) continue;
                var parsed = JsonSerializer.Deserialize<List<PersistedDownload>>(raw);
                if (parsed is null || parsed.Count == 0) continue;

                var changed = false;
                var authChanged = false;
                var protectFailed = false;
                var authProtectFailed = false;
                foreach (var row in parsed)
                {
                    var newUrl = ProtectField(row.Url, ref protectFailed);
                    if (newUrl is not null) { row.Url = newUrl; changed = true; }
                    var newReferrer = ProtectField(row.Referrer, ref protectFailed);
                    if (newReferrer is not null) { row.Referrer = newReferrer; changed = true; }
                    var newParent = ProtectField(row.ParentUrl, ref protectFailed);
                    if (newParent is not null) { row.ParentUrl = newParent; changed = true; }
                    var newSource = ProtectField(row.SourceUrl, ref protectFailed);
                    if (newSource is not null) { row.SourceUrl = newSource; changed = true; }

                    var newAuth = ProtectAuthValue(row.AuthPass, ref authProtectFailed);
                    if (newAuth is not null) { row.AuthPass = newAuth; authChanged = true; }
                    if (row.BrowserCookies is not null)
                    {
                        foreach (var cookie in row.BrowserCookies)
                        {
                            if (cookie is null) continue;
                            var newCookieValue = ProtectAuthValue(cookie.Value, ref authProtectFailed);
                            if (newCookieValue is not null) { cookie.Value = newCookieValue; authChanged = true; }
                        }
                    }
                }
                if (!changed && !authChanged)
                {
                    if (protectFailed)
                    {
                        // Credential kept as-is, nothing rewritten, but the
                        // failure must leave an actionable (credential-free)
                        // diagnostic in the audit log.
                        Audit("migrate-tracker-secrets-partial");
                    }
                    if (authProtectFailed)
                    {
                        Audit("migrate-auth-secrets-partial");
                    }
                    continue;
                }

                var json = JsonSerializer.Serialize(parsed, new JsonSerializerOptions { WriteIndented = true });
                var tempPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllText(tempPath, json);
                File.Move(tempPath, path, overwrite: true);
                if (changed)
                {
                    Audit(protectFailed ? "migrated-tracker-secrets-partial" : "migrated-tracker-secrets");
                }
                else if (protectFailed)
                {
                    Audit("migrate-tracker-secrets-partial");
                }
                if (authChanged)
                {
                    Audit(authProtectFailed ? "migrated-auth-secrets-partial" : "migrated-auth-secrets");
                }
                else if (authProtectFailed)
                {
                    Audit("migrate-auth-secrets-partial");
                }
            }
            catch (Exception ex)
            {
                // Never let the migration abort the load, and never echo the
                // credential: report only the failure shape.
                Audit("migrate-tracker-secrets-failed:" + ex.GetType().Name);
            }
        }

        // The backup must not keep a plaintext copy of a credential that the
        // store no longer holds in the clear.
        try
        {
            if (!File.Exists(StorePath) || !File.Exists(BackupPath)) return;
            var storeRaw = File.ReadAllText(StorePath);
            var backupRaw = File.ReadAllText(BackupPath);
            if (!ContainsPlaintextSecret(backupRaw) && !ContainsPlaintextAuthSecrets(backupRaw)) return;
            if (ContainsPlaintextSecret(storeRaw) || ContainsPlaintextAuthSecrets(storeRaw))
            {
                // Store still holds plaintext (protection failed): keep the
                // backup as-is rather than losing the only copy.
                Audit("migrate-tracker-secrets-backup-kept");
                return;
            }
            var tempPath = BackupPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(tempPath, storeRaw);
            File.Move(tempPath, BackupPath, overwrite: true);
            Audit("migrated-tracker-secrets-backup");
        }
        catch (Exception ex)
        {
            Audit("migrate-tracker-secrets-backup-failed:" + ex.GetType().Name);
        }
    }

    private static string? ProtectAuthValue(string? value, ref bool protectFailed)
    {
        if (string.IsNullOrEmpty(value) || Gannet.Core.Models.SecretProtector.IsProtected(value)) return null;
        var protectedValue = Gannet.Core.Models.SecretProtector.Protect(value);
        if (!Gannet.Core.Models.SecretProtector.IsProtected(protectedValue))
        {
            protectFailed = true;
            return null;
        }
        return protectedValue;
    }

    /// <summary>
    /// Returns the protected form of a URL, or null when nothing had to
    /// change. When protection cannot take effect the value is left untouched
    /// and the caller is told via <paramref name="protectFailed"/>; the
    /// credential is never silently discarded.
    /// </summary>
    private static string? ProtectField(string value, ref bool protectFailed)
    {
        if (!Gannet.Core.Models.TrackerSecret.ContainsPlaintextSecret(value)) return null;
        var protectedValue = Gannet.Core.Models.TrackerSecret.ProtectUrl(value);
        if (Gannet.Core.Models.TrackerSecret.ContainsPlaintextSecret(protectedValue))
        {
            // Protection did not take effect (no DPAPI on this host): keep the
            // value as it is, report it, and never write it out as
            // protected-but-plain.
            protectFailed = true;
            return null;
        }
        return protectedValue;
    }

    private static bool ContainsPlaintextSecret(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return false;
        try
        {
            var parsed = JsonSerializer.Deserialize<List<PersistedDownload>>(raw);
            if (parsed is null) return false;
            foreach (var row in parsed)
            {
                if (Gannet.Core.Models.TrackerSecret.ContainsPlaintextSecret(row.Url)
                    || Gannet.Core.Models.TrackerSecret.ContainsPlaintextSecret(row.Referrer)
                    || Gannet.Core.Models.TrackerSecret.ContainsPlaintextSecret(row.ParentUrl)
                    || Gannet.Core.Models.TrackerSecret.ContainsPlaintextSecret(row.SourceUrl))
                {
                    return true;
                }
            }
        }
        catch
        {
            return false;
        }
        return false;
    }

    private static bool ContainsPlaintextAuthSecrets(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return false;
        try
        {
            var parsed = JsonSerializer.Deserialize<List<PersistedDownload>>(raw);
            if (parsed is null) return false;
            foreach (var row in parsed)
            {
                if (!string.IsNullOrEmpty(row.AuthPass)
                    && !Gannet.Core.Models.SecretProtector.IsProtected(row.AuthPass))
                {
                    return true;
                }
                if (row.BrowserCookies is null) continue;
                foreach (var cookie in row.BrowserCookies)
                {
                    if (cookie is not null
                        && !string.IsNullOrEmpty(cookie.Value)
                        && !Gannet.Core.Models.SecretProtector.IsProtected(cookie.Value))
                    {
                        return true;
                    }
                }
            }
        }
        catch
        {
            return false;
        }
        return false;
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

    internal static void Audit(string message)
    {
        ShellDiagnosticLog.Default.Append(AuditPath,
            $"{DateTime.UtcNow:O} pid={Environment.ProcessId} {message}{Environment.NewLine}");
    }
}
