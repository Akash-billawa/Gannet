using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using ReaDM.Core.Engine;
using ReaDM.Core.Localization;
using ReaDM.Core.Models;
using ReaDM.Core.Networking;

namespace ReaDM.Shell;

public sealed class SoundEventRow : INotifyPropertyChanged
{
    private bool _enabled;
    private string _soundPath = "";

    public string EventId { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public bool Enabled
    {
        get => _enabled;
        set { _enabled = value; OnPropertyChanged(nameof(Enabled)); }
    }
    public string SoundPath
    {
        get => _soundPath;
        set
        {
            _soundPath = value;
            OnPropertyChanged(nameof(SoundPath));
            OnPropertyChanged(nameof(FileDisplayText));
        }
    }
    public string FileDisplayText => string.IsNullOrWhiteSpace(SoundPath)
        ? "Default"
        : Path.GetFileName(SoundPath);

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged(string prop) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
}

public partial class SettingsDialog : Window
{
    // One checkbox row in Options > Browser Integration. Descriptive text shows
    // both intent and truth: not installed / registered / not registered yet.
    public sealed class BrowserTargetRow : INotifyPropertyChanged
    {
        private bool _enabled;
        public string Id { get; init; } = "";
        public string Name { get; init; } = "";
        public string ExePath { get; init; } = "";
        public string VendorPath { get; init; } = "";
        public bool Chromium { get; init; } = true;
        public bool Installed { get; init; }
        public bool IsCustom { get; init; }

        // False only for a browser that cannot host an extension at all
        // (legacy Internet Explorer). The row is informational: no checkbox.
        public bool ExtensionCapable { get; init; } = true;

        public bool CanToggle => ExtensionCapable && Installed;

        public bool Enabled
        {
            get => _enabled;
            set { _enabled = value; OnPropertyChanged(nameof(Enabled)); OnPropertyChanged(nameof(StatusLine)); }
        }

        public string StatusLine
        {
            get
            {
                if (!ExtensionCapable) return "no extension host - use clipboard monitor, Add URL or /d";
                if (!Installed) return "not installed";
                return Enabled ? "registered" : "not registered";
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged(string prop) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
    }
    private const string NoProxyName = "(No proxy)";

    // The settings snapshot this dialog was opened with; "Register / Repair"
    // re-applies the currently checked browsers against it.
    private readonly AppSettings _settingsTemplate = new();

    // TASK 0.9 (D-022): unchanged autostart preference must never touch the
    // registry; captured when the dialog loads.
    private bool _initialAutoStart;
    private ReaDM.Core.Engine.TorrentSettings _torrentsWorking = new();

    // TASK 0.70 (Safety Invariant 8): process-local, one-time "unlimited upload
    // while seeding" hint. Not a settings field, so settings.json and the
    // golden export/import shape stay byte-identical. Re-armed by seeding
    // reset / Restore defaults.
    private readonly UnlimitedUploadSeedingHintState _unlimitedUploadHintState = new();

    // The two modifiers for browser link clicks. The persisted values pass
    // through SpecialKeyPolicy once here so the dialog and the connector agree.
    private string _forceCaptureKey = SpecialKeyPolicy.DefaultForce;
    private string _preventCaptureKey = SpecialKeyPolicy.DefaultPrevent;

    // The exclusions field unifies site patterns and URL-fragment address
    // patterns. Original membership is remembered so an existing address
    // pattern that happens to look like a bare host is never silently
    // re-filed (or dropped) when the combined text is committed.
    private HashSet<string> _knownSites = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _knownAddresses = new(StringComparer.OrdinalIgnoreCase);
    // Save To: the folder last chosen per category. Written by the Add/File Info
    // dialog while CategoryDirMemory is on; cleared by "Reset remembered folders".
    private Dictionary<string, string> _categoryDirOverrides = new(StringComparer.OrdinalIgnoreCase);
    // Browser Integration: one toggle row per selectable browser. The checkbox
    // is the user's intent; Save applies it and reports the outcome.
    private List<BrowserTargetRow> _browserTargets = new();

    public int DefaultConnections =>
        ConnsCombo.SelectedItem is string text && int.TryParse(text, out var c) ? Math.Clamp(c, 1, 32) : 8;

    public int MaxConcurrentDownloads => int.TryParse(MaxBox.Text, out var m) ? Math.Clamp(m, 1, 20) : 3;

    public string DefaultDirectory => DirBox.Text.Trim();

    public string ForceCaptureKey => _forceCaptureKey;

    public string PreventCaptureKey => _preventCaptureKey;

    public string TempDirectory => TempDirBox.Text.Trim();

    public string TempDirectoryEffective =>
        DownloadStorage.ResolveTempRoot(TempDirectory, DownloadStorage.DefaultRoot);

    public bool AutoStartWithWindows => AutoStartCheck.IsChecked == true;

    public bool ClipboardMonitoring => ClipboardCheck.IsChecked == true;

    // Opt-in once-a-day background update check (FF-0012). Off by default and
    // additive in settings.json, so an existing install never gains a check.
    public bool CheckForUpdatesDaily => AutoUpdateCheck?.IsChecked == true;

    public bool ScheduleIdleEnabled => IdleCheck.IsChecked == true;

    public int ScheduleIdleMinutes => int.TryParse(IdleBox.Text, out var m) ? Math.Clamp(m, 1, 1440) : 1;

    public bool ScheduleDailyEnabled => DailyCheck.IsChecked == true;

    public string ScheduleDailyTime => DailyBox.Text.Trim();

    public string ScheduleAfterAction =>
        AfterActionCombo.SelectedItem is ComboBoxItem c && c.Tag is string tag ? tag : "none";

    public string CompletedFileAction =>
        CompletedActionCombo.SelectedItem is ComboBoxItem c && c.Tag is string tag ? tag : "none";

    public bool ConfirmDeleteFiles => ConfirmDeleteCheck.IsChecked == true;

    public bool StartImmediatelyWhileInfo => EagerCheck.IsChecked == true;

    public bool ShowStartDialog => ShowStartCheck.IsChecked == true;

    public bool AddToQueueOnly => QueueOnlyCheck.IsChecked == true;

    // 0 = always show the panel; out-of-range numbers clamp while non-numeric
    // text is rejected in OnOk before the dialog can commit.
    public int MediaPanelMinSizeMb =>
        int.TryParse(MediaMinSizeBox.Text.Trim(), out var mb) ? Math.Clamp(mb, 0, 10240) : 1;

    public bool MediaPanelAllowTs => MediaTsCheck.IsChecked == true;

    public string ManualUserAgent => ManualUserAgentBox.Text.Trim();

    public string DuplicateLinkPolicy =>
        DuplicateLinkCombo.SelectedItem is ComboBoxItem c && c.Tag is string tag ? tag : "ask";

    public bool PlayCompletionSound =>
        WorkingSounds.FirstOrDefault(s => s.EventId == "DownloadComplete")?.Enabled == true;

    public List<SoundEventRow> WorkingSounds { get; private set; } = new();

    public SoundSettings GetSoundsSettings()
    {
        var result = new SoundSettings();
        foreach (var row in WorkingSounds)
        {
            switch (row.EventId)
            {
                case "DownloadComplete":
                    result.DownloadComplete.Enabled = row.Enabled;
                    result.DownloadComplete.SoundPath = row.SoundPath;
                    break;
                case "DownloadFailed":
                    result.DownloadFailed.Enabled = row.Enabled;
                    result.DownloadFailed.SoundPath = row.SoundPath;
                    break;
                case "DownloadStarted":
                    result.DownloadStarted.Enabled = row.Enabled;
                    result.DownloadStarted.SoundPath = row.SoundPath;
                    break;
                case "DownloadPaused":
                    result.DownloadPaused.Enabled = row.Enabled;
                    result.DownloadPaused.SoundPath = row.SoundPath;
                    break;
                case "DownloadResumed":
                    result.DownloadResumed.Enabled = row.Enabled;
                    result.DownloadResumed.SoundPath = row.SoundPath;
                    break;
                case "QueueStarted":
                    result.QueueStarted.Enabled = row.Enabled;
                    result.QueueStarted.SoundPath = row.SoundPath;
                    break;
                case "QueueStopped":
                    result.QueueStopped.Enabled = row.Enabled;
                    result.QueueStopped.SoundPath = row.SoundPath;
                    break;
            }
        }
        return result;
    }

    public List<ServerConnectionException> WorkingServerExceptions { get; private set; } = new();

    public string ProgressStartView =>
        ProgressViewCombo.SelectedItem is ComboBoxItem c && c.Tag is string tag ? tag : "show";

    public bool ShowDownloadCompleteDialog => ShowCompleteCheck.IsChecked == true;

    public bool ApplyServerTimestamp => StampCheck.IsChecked == true;

    public bool OrganizationEnabled => OrganizationToggle?.IsChecked == true;
    public string OrganizationRoot => OrganizationRootBox?.Text.Trim() ?? "";
    public bool AllowCustomSaveLocations => OrganizationCustomSavesCheck?.IsChecked == true;

    // Folder-name overrides, keyed by category name. Empty entries and
    // default-valued entries are dropped so older settings never carry noise.
    public Dictionary<string, string> OrganizationFolderNames => CollectOrganizationFolderNames();

    // One row per category: the default folder name (or the user's override),
    // editable text box. Built fresh on load and on reset.
    private readonly Dictionary<string, System.Windows.Controls.TextBox> _organizationFolderBoxes = new();

    private void BuildOrganizationFolderRows(IReadOnlyDictionary<string, string>? folderNameOverrides)
    {
        if (OrganizationFolderList is null) return;
        OrganizationFolderList.Children.Clear();
        _organizationFolderBoxes.Clear();
        foreach (var category in ReaDM.Core.Organization.DownloadOrganizer.Categories)
        {
            string value = ReaDM.Core.Organization.DownloadOrganizer.DefaultFolderNameFor(category);
            if (folderNameOverrides is not null
                && folderNameOverrides.TryGetValue(category, out var custom)
                && !string.IsNullOrWhiteSpace(custom))
            {
                value = custom;
            }
            var row = new System.Windows.Controls.Grid
            {
                Margin = new System.Windows.Thickness(0, 2, 0, 2),
            };
            row.ColumnDefinitions.Add(new System.Windows.Controls.ColumnDefinition { Width = new System.Windows.GridLength(150) });
            row.ColumnDefinitions.Add(new System.Windows.Controls.ColumnDefinition { Width = new System.Windows.GridLength(1, System.Windows.GridUnitType.Star) });
            var label = new System.Windows.Controls.TextBlock
            {
                Text = category,
                VerticalAlignment = System.Windows.VerticalAlignment.Center,
                TextTrimming = System.Windows.TextTrimming.CharacterEllipsis,
                ToolTip = category,
            };
            System.Windows.Controls.Grid.SetColumn(label, 0);
            var box = new System.Windows.Controls.TextBox
            {
                Style = (System.Windows.Style)FindResource("DialogMonoInputStyle"),
                Text = value,
                ToolTip = $"Folder name for the {category} category",
                TabIndex = 40,
            };
            System.Windows.Controls.Grid.SetColumn(box, 1);
            row.Children.Add(label);
            row.Children.Add(box);
            OrganizationFolderList.Children.Add(row);
            _organizationFolderBoxes[category] = box;
        }
    }

    private Dictionary<string, string> CollectOrganizationFolderNames()
    {
        var overrides = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (category, box) in _organizationFolderBoxes)
        {
            var name = box.Text.Trim();
            var def = ReaDM.Core.Organization.DownloadOrganizer.DefaultFolderNameFor(category);
            if (name.Length > 0 && !string.Equals(name, def, StringComparison.Ordinal))
            {
                overrides[category] = name;
            }
        }
        return overrides;
    }

    private void OnOrganizationBrowse(object sender, System.Windows.RoutedEventArgs e)
    {
        var initial = OrganizationRootBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(initial) || !Directory.Exists(initial))
        {
            initial = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }
        var folder = new OpenFolderDialog { InitialDirectory = initial };
        if (folder.ShowDialog(this) == true) OrganizationRootBox.Text = folder.FolderName;
    }

    private void OnOrganizationReset(object sender, System.Windows.RoutedEventArgs e)
    {
        OrganizationRootBox.Text = "";
        OrganizationToggle.IsChecked = true;
        OrganizationCustomSavesCheck.IsChecked = true;
        BuildOrganizationFolderRows(new Dictionary<string, string>());
    }

    public bool AvEnabled => AvCheck.IsChecked == true;

    public string AvCommand => AvCommandBox.Text.Trim();

    public string AvParameters =>
        string.IsNullOrWhiteSpace(AvParamsBox.Text) ? "{file}" : AvParamsBox.Text.Trim();

    // Working copy so Manage... edits only land when Settings OKs overall.
    public List<ProxyProfile> WorkingProfiles { get; private set; } = new();

    public string DefaultProxyProfile =>
        ProxyProfileRadio.IsChecked == true &&
        ProxyCombo.SelectedItem is ProxyProfile profile &&
        profile.Name != NoProxyName
            ? profile.Name
            : "";

    public List<SavedLogin> WorkingLogins { get; private set; } = new();

    public List<UserCategory> WorkingCategories { get; private set; } = new();

    public CaptureRuleSet GetCaptureRuleSet()
    {
        var (sites, addresses) = SplitExclusions();
        return new CaptureRuleSet
        {
            FileTypes = CaptureRuleSet.ParseTypes(FileTypesBox.Text),
            ExcludedSites = sites,
            ExcludedAddresses = addresses
        };
    }

    public int SpeedLimitKbPerSec => int.TryParse(SpeedBox.Text, out var s) ? Math.Clamp(s, 0, 100000) : 0;

    // Options > Connection: profile label (metadata only).
    public string ConnectionProfile =>
        ConnectionProfileCombo?.SelectedItem is ComboBoxItem cbi && cbi.Tag is string tag ? tag : "auto";

    // Options > Connection: quota metering window.
    public string QuotaWindow =>
        QuotaWindowCombo?.SelectedItem is ComboBoxItem cbi && cbi.Tag is string tag ? tag : "day";

    // Options > Proxy/Socks: Windows system proxy (PAC / WPAD).
    public bool UseSystemProxy => UseSystemProxyCheck?.IsChecked == true;

    // Options > Save To: remember the last folder chosen per category.
    public bool CategoryDirMemory => CategoryDirMemoryCheck?.IsChecked != false;

    public IReadOnlyDictionary<string, string> CategoryDirOverrides => _categoryDirOverrides;

    private void UpdateSpecialKeysSummary()
    {
        if (SpecialKeysSummary is null) return;
        SpecialKeysSummary.Text = Strings.Format("special-keys-summary",
            Strings.Get(KeyLabel(_forceCaptureKey)),
            Strings.Get(KeyLabel(_preventCaptureKey)));
    }

    private void UpdateTempDirHint()
    {
        if (TempDirHint is null) return;
        TempDirHint.Text = Strings.Format("temp-dir-hint",
            DownloadStorage.DefaultRoot);
    }

    private static string KeyLabel(string key) => key switch
    {
        SpecialKeyPolicy.CtrlKey => "key-ctrl",
        SpecialKeyPolicy.ShiftKey => "key-shift",
        SpecialKeyPolicy.AltKey => "key-alt",
        _ => "key-none"
    };

    // Options > Browser Integration: the user's per-browser selection plus any
    // browsers they added during this session (returned so MainWindow can
    // persist them before applying the registry change).
    public IReadOnlyList<BrowserTargetRow> BrowserTargetRows => _browserTargets;

    public IEnumerable<string> EnabledBrowserIds =>
        _browserTargets.Where(r => r.ExtensionCapable && r.Enabled && r.Installed).Select(r => r.Id);

    public IReadOnlyList<UserBrowserTarget> NewBrowserTargets =>
        _browserTargets.Where(r => r.IsCustom).Select(r => new UserBrowserTarget
        {
            Name = r.Name,
            ExePath = r.ExePath,
            VendorPath = r.VendorPath,
            Chromium = r.Chromium
        }).ToList();

    // Per-protocol profile mapping. A combobox equaling the shared default means
    // "no override"; anything else is stored in the matching settings field.
    public string ProxyProfileHttp => PickProtocolCombo(ProxyHttpCombo);
    public string ProxyProfileHttps => PickProtocolCombo(ProxyHttpsCombo);
    public string ProxyProfileFtp => PickProtocolCombo(ProxyFtpCombo);
    public string ProxyProfileSocks => PickProtocolCombo(ProxySocksCombo);

    private string PickProtocolCombo(ComboBox? combo) =>
        combo?.SelectedItem is ProxyProfile p && p.Name != NoProxyName ? p.Name : "";

    public long BytesQuotaPerDay => long.TryParse(QuotaBox.Text, out var q)
        ? Math.Clamp(q, 0, long.MaxValue / (1024L * 1024L)) * (1024L * 1024L)
        : 0;

    public bool IgnoreModificationTimeOnResume => IgnoreModTimeCheck.IsChecked == true;

    // Selected shipped locale code ("" only if the picker was never built).
    public string UiLanguage =>
        LanguageCombo.SelectedItem is ComboBoxItem { Tag: string code } ? code : "";

    internal int LanguageOptionCount => LanguageCombo.Items.Count;

    private readonly Func<Task<string>>? _engineRestart;
    private readonly Func<int>? _countRunningTorrentsKeepingValue;
    private readonly Func<IReadOnlyList<DownloadRow>>? _rowsProvider;
    private readonly Func<string>? _watchFolderStatusProvider;
    private readonly Action<string?>? _watchFolderScanNow;
    private ReaDM.Core.Engine.TorrentSettings _torrentsBaseline = new();

    public SettingsDialog(AppSettings settings, Func<Task<string>>? engineRestart = null, Func<int>? countRunningTorrentsKeepingValue = null, Func<IReadOnlyList<DownloadRow>>? rowsProvider = null, Func<string>? watchFolderStatusProvider = null, Action<string?>? watchFolderScanNow = null)
    {
        InitializeComponent();
        _settingsTemplate = settings;
        _engineRestart = engineRestart;
        _countRunningTorrentsKeepingValue = countRunningTorrentsKeepingValue;
        _rowsProvider = rowsProvider;
        _watchFolderStatusProvider = watchFolderStatusProvider;
        _watchFolderScanNow = watchFolderScanNow;

        // TASK 0.34 (D-010 / AT-10): any edit to the tracker boxes clears the
        // inline validation error. A stale banner must never outlive the
        // mistake it reports (matches the per-Torrent dialog's reject flow).
        FallbackTrackersBox.TextChanged += (_, _) => TorrentTrackerErrorLine.Visibility = Visibility.Collapsed;
        ExcludedTrackersBox.TextChanged += (_, _) => TorrentTrackerErrorLine.Visibility = Visibility.Collapsed;
        // TASK 0.59 (Feature F18 / C3): the status text tracks the checkbox
        // and the path box live while the dialog is open.
        TorrentWatchFolderEnableCheck.Checked += (_, _) => UpdateTorrentWatchFolderStatus();
        TorrentWatchFolderEnableCheck.Unchecked += (_, _) => UpdateTorrentWatchFolderStatus();
        TorrentWatchFolderPathBox.TextChanged += (_, _) => UpdateTorrentWatchFolderStatus();

        var connectionValues = new List<int> { 1, 2, 4, 8, 16, 24, 32 };
        if (settings.DefaultConnections is >= 1 and <= 32 && !connectionValues.Contains(settings.DefaultConnections))
        {
            connectionValues.Add(settings.DefaultConnections);
        }
        connectionValues.Sort();
        ConnsCombo.ItemsSource = connectionValues.Select(v => v.ToString()).ToList();
        ConnsCombo.SelectedItem = settings.DefaultConnections.ToString();
        if (ConnsCombo.SelectedItem is null) ConnsCombo.SelectedItem = "8";

        MaxBox.Text = settings.MaxConcurrentDownloads.ToString();
        DirBox.Text = settings.DefaultDirectory;
        AutoStartCheck.IsChecked = StartupRegistration.IsEnabled(settings.AutoStartWithWindows);
        _initialAutoStart = AutoStartWithWindows;
        ClipboardCheck.IsChecked = settings.ClipboardMonitoring;

        // Language picker: endonyms only, tagged with the shipped locale code.
        // The selection is applied when the dialog is saved, like every other
        // value on this page.
        LanguageCombo.Items.Clear();
        foreach (var locale in LocaleCodes.Shipped)
        {
            LanguageCombo.Items.Add(new ComboBoxItem { Content = locale.Endonym, Tag = locale.Code });
        }
        var activeLanguage = Strings.IsReady ? Strings.Current : LocaleCodes.English;
        LanguageCombo.SelectedIndex = 0;
        foreach (ComboBoxItem item in LanguageCombo.Items)
        {
            if (string.Equals(item.Tag as string, activeLanguage, StringComparison.OrdinalIgnoreCase))
            {
                LanguageCombo.SelectedItem = item;
                break;
            }
        }
        if (AutoUpdateCheck is not null) AutoUpdateCheck.IsChecked = settings.CheckForUpdatesDaily;
        MediaMinSizeBox.Text = Math.Clamp(settings.MediaPanelMinSizeMb, 0, 10240).ToString();
        MediaTsCheck.IsChecked = settings.MediaPanelAllowTs;

        IdleCheck.IsChecked = settings.ScheduleIdleEnabled;
        IdleBox.Text = settings.ScheduleIdleMinutes.ToString();
        DailyCheck.IsChecked = settings.ScheduleDailyEnabled;
        DailyBox.Text = settings.ScheduleDailyTime;
        SelectTag(AfterActionCombo, settings.ScheduleAfterAction);
        SelectTag(CompletedActionCombo, settings.CompletedFileAction);

        ConfirmDeleteCheck.IsChecked = settings.ConfirmDeleteFiles;
        EagerCheck.IsChecked = settings.StartImmediatelyWhileInfo;
        ShowStartCheck.IsChecked = settings.ShowStartDialog;
        QueueOnlyCheck.IsChecked = settings.AddToQueueOnly;
        ManualUserAgentBox.Text = settings.ManualUserAgent ?? "";
        SelectTag(DuplicateLinkCombo, settings.DuplicateLinkPolicy);
        SelectTag(ProgressViewCombo, settings.ProgressStartView);
        ShowCompleteCheck.IsChecked = settings.ShowDownloadCompleteDialog;
        IgnoreModTimeCheck.IsChecked = settings.IgnoreModificationTimeOnResume;
        // Connection Exceptions
        WorkingServerExceptions = settings.ServerExceptions
            .Select(e => new ServerConnectionException
            {
                ServerPattern = e.ServerPattern,
                Protocol = e.Protocol,
                MaxConnections = e.MaxConnections
            })
            .ToList();
        ServerExceptionsList.ItemsSource = WorkingServerExceptions;

        // Sounds
        WorkingSounds = new List<SoundEventRow>
        {
            new() { EventId = "DownloadComplete", DisplayName = "Download complete", Enabled = settings.Sounds.DownloadComplete.Enabled, SoundPath = settings.Sounds.DownloadComplete.SoundPath },
            new() { EventId = "DownloadFailed", DisplayName = "Download failed", Enabled = settings.Sounds.DownloadFailed.Enabled, SoundPath = settings.Sounds.DownloadFailed.SoundPath },
            new() { EventId = "DownloadStarted", DisplayName = "Download started", Enabled = settings.Sounds.DownloadStarted.Enabled, SoundPath = settings.Sounds.DownloadStarted.SoundPath },
            new() { EventId = "DownloadPaused", DisplayName = "Download paused", Enabled = settings.Sounds.DownloadPaused.Enabled, SoundPath = settings.Sounds.DownloadPaused.SoundPath },
            new() { EventId = "DownloadResumed", DisplayName = "Download resumed", Enabled = settings.Sounds.DownloadResumed.Enabled, SoundPath = settings.Sounds.DownloadResumed.SoundPath },
            new() { EventId = "QueueStarted", DisplayName = "Queue processing started", Enabled = settings.Sounds.QueueStarted.Enabled, SoundPath = settings.Sounds.QueueStarted.SoundPath },
            new() { EventId = "QueueStopped", DisplayName = "Queue processing stopped", Enabled = settings.Sounds.QueueStopped.Enabled, SoundPath = settings.Sounds.QueueStopped.SoundPath }
        };
        SoundsList.ItemsSource = WorkingSounds;
        SoundsList.SelectedIndex = 0;
        StampCheck.IsChecked = settings.ApplyServerTimestamp;
        AvCheck.IsChecked = settings.AvEnabled;
        AvCommandBox.Text = settings.AvCommand;
        AvParamsBox.Text = settings.AvParameters;

        SpeedBox.Text = settings.SpeedLimitKbPerSec.ToString();
        QuotaBox.Text = (settings.BytesQuotaPerDay / (1024L * 1024L)).ToString();
        SelectTag(QuotaWindowCombo, string.Equals(settings.QuotaWindow, "hour") ? "hour" : "day");
        SelectTag(ConnectionProfileCombo, string.IsNullOrWhiteSpace(settings.ConnectionProfile) ? "auto" : settings.ConnectionProfile);

        WorkingProfiles = settings.ProxyProfiles.Select(CloneProfile).ToList();
        RebuildProxyCombo(string.IsNullOrWhiteSpace(settings.DefaultProxyProfile) ? null : settings.DefaultProxyProfile);
        var useProfile = !string.IsNullOrWhiteSpace(settings.DefaultProxyProfile) &&
                         WorkingProfiles.Any(p => p.Name == settings.DefaultProxyProfile);
        ProxyProfileRadio.IsChecked = useProfile;
        ProxyNoneRadio.IsChecked = !useProfile;
        UpdateProxyEnabled();
        // Per-protocol routing combos share the working profile list.
        RebuildProtocolCombo(ProxyHttpCombo, settings.ProxyProfileHttp);
        RebuildProtocolCombo(ProxyHttpsCombo, settings.ProxyProfileHttps);
        RebuildProtocolCombo(ProxyFtpCombo, settings.ProxyProfileFtp);
        RebuildProtocolCombo(ProxySocksCombo, settings.ProxyProfileSocks);
        UseSystemProxyCheck.IsChecked = settings.UseSystemProxy;

        // Save To: per-category folder memory.
        _categoryDirOverrides = settings.CategoryDirOverrides is null
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(settings.CategoryDirOverrides, StringComparer.OrdinalIgnoreCase);
        CategoryDirMemoryCheck.IsChecked = settings.CategoryDirMemory;

        // Browser Integration: build one row per target; a browser registered on
        // this machine starts enabled so the list shows the truth.
        _browserTargets = BrowserIntegration.Targets(settings)
            .Select(t => new BrowserTargetRow
            {
                Id = t.Id,
                Name = t.Name,
                ExePath = t.ExePath ?? "",
                VendorPath = t.VendorPath,
                Chromium = t.Chromium,
                Installed = t.Installed,
                IsCustom = t.IsCustom,
                ExtensionCapable = t.ExtensionCapable,
                Enabled = t.ExtensionCapable && t.Installed && t.Ready
            })
            .ToList();
        if (BrowserTargetList is not null)
        {
            BrowserTargetList.ItemsSource = _browserTargets;
            BrowserTargetList.Items.Refresh();
        }

        WorkingLogins = settings.SavedLogins
            .Select(l => new SavedLogin { HostPattern = l.HostPattern, Username = l.Username, Password = l.Password })
            .ToList();
        LoginsList.ItemsSource = WorkingLogins;

        WorkingCategories = settings.CategoryTree
            .Select(c => new UserCategory { Name = c.Name, SaveDir = c.SaveDir, Extensions = c.Extensions.ToList() })
            .ToList();
        RefreshCategories();

        // Extensions are displayed (and parsed) as bare tokens: "mp4 webm", so
        // a wrapped line never tears a leading dot away from its extension.
        FileTypesBox.Text = string.Join("   ", (settings.CaptureRules?.FileTypes ?? new List<string>())
            .Select(CaptureRuleSet.NormalizeType)
            .Where(t => t.Length > 0));
        LoadExclusions(
            CaptureRuleSet.ParsePatterns(string.Join(" ", settings.CaptureRules?.ExcludedSites ?? new List<string>())),
            CaptureRuleSet.ParsePatterns(string.Join(" ", settings.CaptureRules?.ExcludedAddresses ?? new List<string>())));

        RefreshBrowserStatus();
        _forceCaptureKey = SpecialKeyPolicy.Normalize(settings.ForceCaptureKey);
        _preventCaptureKey = SpecialKeyPolicy.Normalize(settings.PreventCaptureKey);
        (_forceCaptureKey, _preventCaptureKey) = SpecialKeyPolicy.Resolve(_forceCaptureKey, _preventCaptureKey);
        UpdateSpecialKeysSummary();
        TempDirBox.Text = settings.TempDirectory ?? "";
        UpdateTempDirHint();

        // Automatic category folders.
        OrganizationToggle.IsChecked = settings.DownloadOrganizationEnabled;
        OrganizationRootBox.Text = settings.OrganizationRoot ?? "";
        OrganizationCustomSavesCheck.IsChecked = settings.AllowCustomSaveLocations;
        BuildOrganizationFolderRows(settings.OrganizationFolderNames);
        // TASK 0.42 (Feature F1 / A1) + TASK 0.43 (Feature F2 / A2): live
        // evaluation of the staged bars while the user edits any Engine-
        // restart-scoped or New-torrents-scoped control on the Torrents page.
        foreach (var tb in new TextBox[]
        {
            ListenPortMinBox, ListenPortMaxBox, FixedTcpPortBox, FixedUdpPortBox,
            DiskCacheBox, ControlFileIntervalBox, DhtRoutingTableFileBox, BindAdapterBox,
            TrackerConnectTimeoutBox, TrackerTimeoutBox, TrackerIntervalBox, StallTimeoutBox,
            SeedRatioBox, SeedTimeMinutesBox, MetadataUnusedDaysBox,
            AutoStartSizeLimitGbBox, FreeSpaceReserveBox, FallbackTrackersBox, ExcludedTrackersBox
        })
        {
            tb.TextChanged += (_, _) => { UpdateEngineRestartBarVisibility(); UpdateApplyToRunningBarVisibility(); };
        }
        if (TorrentEngineRestartBarText is not null)
        {
            // TASK 0.47 (Feature F6 / A6): zero drift between the Page-4 copy,
            // the Core helper constant, and what the bar displays.
            TorrentEngineRestartBarText.Text = ReaDM.Core.Engine.TorrentWarningCopyHelper.EngineRestartWarning;
        }
        PortModeCombo.SelectionChanged += (_, _) => { UpdateEngineRestartBarVisibility(); UpdateApplyToRunningBarVisibility(); RefreshFixedPortForwardHelper(); };
        FixedTcpPortBox.TextChanged += (_, _) => RefreshFixedPortForwardHelper();
        FixedUdpPortBox.TextChanged += (_, _) => RefreshFixedPortForwardHelper();
        // TASK 0.47 (Feature F6 / A6): Page-4 warning banners re-evaluate live.
        OverallUploadLimitKbBox.TextChanged += (_, _) => RefreshTorrentWarningBanners();
        TorrentUploadLimitKbBox.TextChanged += (_, _) => RefreshTorrentWarningBanners();
        SeedGoalCombo.SelectionChanged += (_, _) => RefreshTorrentWarningBanners();
        EncryptionCombo.SelectionChanged += (_, _) => RefreshTorrentWarningBanners();
        EnableDhtCheck.Checked += (_, _) => RefreshTorrentWarningBanners();
        EnableDhtCheck.Unchecked += (_, _) => RefreshTorrentWarningBanners();
        SeedDetachFromQueueCheck.Checked += (_, _) => RefreshTorrentPresetBanners();
        SeedDetachFromQueueCheck.Unchecked += (_, _) => RefreshTorrentPresetBanners();
        // TASK 0.50 (Feature F9 / B1): live re-evaluation of the preset's covered
        // field chrome (status text + Seeder ask + line-speed note).
        foreach (var tb in new TextBox[]
        {
            MaxPeersBox, RequestPeersBox, OverallUploadLimitKbBox, OverallDownloadLimitKbBox,
            ConcurrentTorrentsBox, StallTimeoutBox, SeedRatioBox, SeedTimeMinutesBox, TorrentLineSpeedMbpsBox
        })
        {
            tb.TextChanged += (_, _) => RefreshTorrentPresetBanners();
        }
        SeedGoalCombo.SelectionChanged += (_, _) => RefreshTorrentPresetBanners();
        foreach (var cb in new ComboBox[]
        {
            AfterMetadataCombo, ReverifyExistingDataCombo, FileAllocationCombo,
            EncryptionCombo, SeedGoalCombo, SeedCompletionCombo, PreviewPriorityCombo
        })
        {
            cb.SelectionChanged += (_, _) => { UpdateEngineRestartBarVisibility(); UpdateApplyToRunningBarVisibility(); };
        }
        foreach (var cb in new CheckBox[]
        {
            EnableDhtCheck, EnableDht6Check, DisableIpv6Check, SeedDetachFromQueueCheck,
            TorrentLinksAsPayloadCheck, AutoStartAfterSelectionCheck, KeepFetchedMetadataCheck,
            EnablePeerExchangeCheck, EnableLocalPeerDiscoveryCheck
        })
        {
            cb.Checked += (_, _) => { UpdateEngineRestartBarVisibility(); UpdateApplyToRunningBarVisibility(); };
            cb.Unchecked += (_, _) => { UpdateEngineRestartBarVisibility(); UpdateApplyToRunningBarVisibility(); };
        }

        TorrentNetworkAdapterCombo.SelectionChanged += (_, _) =>
        {
            if (TorrentNetworkAdapterCombo.SelectedItem is not ComboBoxItem item) return;
            var rawTag = item.Tag as string ?? string.Empty;
            var parts = rawTag.Split('|');
            _torrentsWorking.BoundNetworkAdapterId = parts.ElementAtOrDefault(0) ?? string.Empty;
            _torrentsWorking.BoundNetworkAdapterName = parts.ElementAtOrDefault(1) ?? string.Empty;
            _torrentsWorking.BindInterface = parts.ElementAtOrDefault(2) ?? string.Empty;
            BindAdapterBox.Text = _torrentsWorking.BindInterface;
            UpdateEngineRestartBarVisibility();
            UpdateApplyToRunningBarVisibility();
            RefreshAdapterNotFoundBanner();
        };
        _torrentsWorking = settings.Torrents?.Clone() ?? new ReaDM.Core.Engine.TorrentSettings();
        // TASK 0.48 (Feature F7 / B5, spec page 6, 0Q-03): the capability probe
        // hides every File-allocation choice the bundled aria2c.exe cannot
        // perform. "auto" and "none" always remain (the factory default).
        try
        {
            if (Aria2EngineCapabilityCache.Current is { } capabilities)
            {
                foreach (ComboBoxItem item in FileAllocationCombo.Items)
                {
                    if (item.Tag is not string tag) continue;
                    if (tag is "auto" or "none") continue;
                    if (!capabilities.SupportsFileAllocation(tag)) item.Visibility = Visibility.Collapsed;
                }
            }
        }
        catch { }
        // TASK 0.43 (Feature F2 / A2): the saved baseline for the New-torrents
        // diff detector - captured at dialog construction, i.e. identical to
        // what is persisted right now.
        _torrentsBaseline = settings.Torrents?.Clone() ?? new ReaDM.Core.Engine.TorrentSettings();
        PopulateNetworkAdapterCombo();
        LoadTorrentWorking();

        SectionsList.SelectedIndex = 0;
    }

    // ---- section rail ------------------------------------------------------
    public int SelectedSectionIndex => SectionsList.SelectedIndex;

    public void SelectSection(int index)
    {
        if (index >= 0 && index < SectionsList.Items.Count) SectionsList.SelectedIndex = index;
    }

    // Smoke/UI evidence: bring the whole per-browser list into view without
    // changing any state, so a screenshot shows every row (including IE).
    internal void ScrollBrowserTargetsIntoView()
    {
        BrowserTargetList.BringIntoView();
        BrowserPane.UpdateLayout();
    }

    private void OnSectionChanged(object sender, SelectionChangedEventArgs e) => ShowSection(SectionsList.SelectedIndex);

    private void OnTorrentReset(object sender, RoutedEventArgs e)
    {
        _torrentsWorking = new ReaDM.Core.Engine.TorrentSettings();
        // TASK 0.70: Restore defaults re-arms the one-time seeding hint.
        _unlimitedUploadHintState.ReArm();
        LoadTorrentWorking();
    }

    // Individual and section reset affordances on the Torrents page
    // (AT-01 spec rule 10). Reset only touches the in-memory working
    // copy; Save persists, Cancel discards. Restore defaults on the
    // same page resets every property of the model.
    //
    // ReadTorrentWorking() is captured from the controls first, so an
    // individual/section Reset preserves every other unsaved edit on
    // the page (the working copy alone does not reflect control state
    // until something reads it).
    private void OnTorrentSettingReset(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string key }) return;
        // TASK 0.50 (Feature F9 / B1): the Line speed row's Reset button restores
        // the factory "unset" state (0 Mbit/s) directly — the shared reset
        // catalog carries no LineSpeedMbps entry by design (presets are not a
        // section).
        if (string.Equals(key, "LineSpeedMbps", StringComparison.OrdinalIgnoreCase))
        {
            var lineWorking = ReadTorrentWorking();
            lineWorking.LineSpeedMbps = 0;
            _torrentsWorking = lineWorking;
            LoadTorrentWorking();
            return;
        }
        var working = ReadTorrentWorking();
        ReaDM.Core.Engine.TorrentSettingsResets.TryResetSetting(working, key);
        // TASK 0.70: resetting the seeding goal re-arms the one-time hint.
        if (string.Equals(key, "SeedGoal", StringComparison.OrdinalIgnoreCase))
            _unlimitedUploadHintState.ReArm();
        // TASK 0.49 (Feature F8 / B4): resetting the bind clears ALL THREE bound
        // fields together (raw IP + adapter id + friendly name), matching the
        // individual Reset affordances of the combined option.
        if (string.Equals(key, "BindInterface", StringComparison.OrdinalIgnoreCase))
        {
            working.BoundNetworkAdapterId = string.Empty;
            working.BoundNetworkAdapterName = string.Empty;
        }
        _torrentsWorking = working;
        LoadTorrentWorking();
    }

    private void OnTorrentSectionReset(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string sectionId }) return;
        var working = ReadTorrentWorking();
        ReaDM.Core.Engine.TorrentSettingsResets.TryResetSection(working, sectionId);
        _torrentsWorking = working;
        LoadTorrentWorking();
    }

    // TASK 0.59 (Feature F18 / C3): status line for the watch folder row.
    // Prefers the live controller status (which carries the last-scan
    // counters); falls back to a working-copy description when the dialog
    // is built without the MainWindow controller (e.g. smoke harness).
    private void UpdateTorrentWatchFolderStatus()
    {
        if (TorrentWatchFolderStatusText is null) return;
        var enabled = TorrentWatchFolderEnableCheck?.IsChecked == true;
        var path = (TorrentWatchFolderPathBox?.Text ?? "").Trim();
        var fallback = enabled
            ? (path.Length == 0 ? "Watch folder for .torrent files is on, but no folder is configured" : $"Watching {path}")
            : "Watch folder is off";
        var text = _watchFolderStatusProvider?.Invoke();
        if (string.IsNullOrWhiteSpace(text))
        {
            text = fallback;
        }

        TorrentWatchFolderStatusText.Text = text;
        System.Windows.Automation.AutomationProperties.SetName(TorrentWatchFolderStatusText, text);
    }

    // TASK 0.59 (Feature F18 / C3): individual reset restores both the
    // enabled flag and the configured folder (factory: off / "").
    private void OnTorrentWatchFolderReset(object sender, RoutedEventArgs e)
    {
        var working = ReadTorrentWorking();
        ReaDM.Core.Engine.TorrentSettingsResets.TryResetSetting(working, nameof(ReaDM.Core.Engine.TorrentSettings.WatchFolderEnabled));
        ReaDM.Core.Engine.TorrentSettingsResets.TryResetSetting(working, nameof(ReaDM.Core.Engine.TorrentSettings.WatchFolderPath));
        _torrentsWorking = working;
        LoadTorrentWorking();
    }

    private void OnTorrentWatchFolderScanNow(object sender, RoutedEventArgs e)
    {
        // Scans the folder currently typed into the path box (with the same
        // test-mode containment and validation as the live watcher); never
        // persists settings and never throws into the UI.
        try { _watchFolderScanNow?.Invoke(TorrentWatchFolderPathBox?.Text); }
        catch { /* the status line reports the failure; never throw into the UI */ }
        UpdateTorrentWatchFolderStatus();
    }

    private void ShowSection(int index)
    {
        if (GeneralPane is null) return;
        var panes = new[] { GeneralPane, BrowserPane, FileTypesPane, DownloadsPane, TorrentsPane, NetworkPane };
        for (var i = 0; i < panes.Length; i++)
        {
            panes[i].Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
        }
        if (index >= 0 && index < panes.Length)
        {
            panes[index].ScrollToTop();
        }
    }

    // TASK 0.43 (Feature F2 / A2): the staged "Apply to running torrents" panel
    // appears while ANY New-torrents-scoped setting differs from the saved
    // baseline. The checkbox is deliberately unchecked by default and resets
    // to unchecked whenever the bar hides (the user must opt in per edit, and
    // a clean reset of every modified New-torrents setting hides the panel).
    private void UpdateApplyToRunningBarVisibility()
    {
        if (TorrentApplyToRunningBar is null) return;
        var baseline = _torrentsBaseline;
        var candidate = ReadTorrentWorking();
        var detect = ReaDM.Core.Engine.TorrentNewTorrentsScopeDetector.Detect(baseline, candidate);
        if (!detect.HasNewTorrentsChanges)
        {
            TorrentApplyToRunningBar.Visibility = Visibility.Collapsed;
            if (TorrentApplyToRunningCheck is not null) TorrentApplyToRunningCheck.IsChecked = false;
            return;
        }
        TorrentApplyToRunningBar.Visibility = Visibility.Visible;
        if (TorrentKeepOwnValueCountText is not null)
        {
            var count = _countRunningTorrentsKeepingValue?.Invoke() ?? 0;
            TorrentKeepOwnValueCountText.Text = FormatKeepOwnValueCount(count);
        }
    }

    private static string FormatKeepOwnValueCount(int count) =>
        count == 1 ? "1 torrent keeps its own value" : $"{count} torrents keep their own value";

    // TASK 0.43 (Feature F2 / A2): exposed to the host (MainWindow ApplySettings)
    // so it can honor the checkbox on Save: when true, the currently-running
    // torrents are re-attached through brief per-row reconnects adopting the
    // NEW New-torrents option map; when false, they keep their own captured
    // TorrentJobOptionsSnapshot (and their current gid) untouched.
    public bool ApplyToRunningTorrents => TorrentApplyToRunningCheck?.IsChecked == true;

    // TASK 0.42 (Feature F1 / A1): the staged "Restart engine to apply" bar is
    // visible if and only if the working settings differ from the snapshot of
    // the settings the running engine was started with, across the
    // Engine-restart scope (see TorrentEngineRestartDetector). The running
    // engine's baseline is published by SharedAria2Engine at spawn time.
    private void UpdateEngineRestartBarVisibility()
    {
        if (TorrentEngineRestartBar is null) return;
        var baseline = SharedAria2Engine.ActiveEngineSettingsSnapshot;
        var candidate = ReadTorrentWorking();
        var detect = ReaDM.Core.Engine.TorrentEngineRestartDetector.Detect(baseline, candidate);
        TorrentEngineRestartBar.Visibility = detect.RequiresEngineRestart
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    // TASK 0.42 (Feature F1 / A1): the confirm action saves any pending working
    // changes FIRST (staged restart), then executes the engine-restart
    // orchestrator, then hides the bar once the new engine has been started
    // with the saved settings. Wired by the host (MainWindow) which owns the
    // DownloadManager.
    private async void OnEngineRestartConfirm(object sender, RoutedEventArgs e)
    {
        var button = sender as Button;
        if (_engineRestart is null)
        {
            // No restart surface wired: keep the staged settings persisted but
            // announce nothing; bar re-evaluates on the next load.
            UpdateEngineRestartBarVisibility();
            return;
        }
        if (button is not null) button.IsEnabled = false;
        try
        {
            var working = ReadTorrentWorking();
            _settingsTemplate.Torrents = working;
            _torrentsWorking = working;
            _settingsTemplate.Save();
            // RestartTorrentEngineAsync pauses Running rows, stops our child
            // engine only, spawns a fresh engine with the new settings
            // (re-applying live globals), and re-attaches the previously
            // active rows.
            await _engineRestart().ConfigureAwait(true);
            // The new engine was started with these settings; baseline now matches.
            UpdateEngineRestartBarVisibility();
        }
        catch
        {
            // Keep the bar visible so the user can retry; never hide silently.
        }
        finally
        {
            if (button is not null) button.IsEnabled = true;
        }
    }

    private static string? SelectedTag(ComboBox? combo) =>
        combo?.SelectedItem is ComboBoxItem item ? item.Tag?.ToString() : null;

    private void SelectEnums<T>(ComboBox? combo, T value) where T : struct, Enum
    {
        if (combo is null) return;
        var tag = value switch
        {
            TorrentAfterMetadataAction.Ask => "ask",
            TorrentAfterMetadataAction.LargestOnly => "largest",
            TorrentAfterMetadataAction.AllFiles => "all",
            TorrentVerificationMode.Off => "off",
            TorrentVerificationMode.OnResume => "on-resume",
            TorrentVerificationMode.Always => "always",
            TorrentFileAllocationMode.None => "none",
            TorrentFileAllocationMode.Prealloc => "prealloc",
            TorrentFileAllocationMode.Falloc => "falloc",
            TorrentFileAllocationMode.AutoByVolume => "auto",
            TorrentPortMode.Range => "range",
            TorrentPortMode.Fixed => "fixed",
            TorrentEncryptionMode.LegacyAllowed => "legacy",
            TorrentEncryptionMode.RequireObfuscation => "obf",
            TorrentEncryptionMode.RequireEncryptedPayload => "payload",
            TorrentSeedGoalMode.NoSeed => "none",
            TorrentSeedGoalMode.UntilRatio => "ratio",
            TorrentSeedGoalMode.ForMinutes => "time",
            TorrentSeedGoalMode.RatioOrMinutes => "both",
            TorrentSeedGoalMode.UntilStopped => "until-stop",
            TorrentCompletionAction.StopAndKeep => "stop-keep",
            TorrentCompletionAction.RemoveAndKeepFiles => "remove-keep",
            TorrentPreviewPriority.Off => "off",
            TorrentPreviewPriority.Head => "head",
            TorrentPreviewPriority.Tail => "tail",
            TorrentPreviewPriority.HeadAndTail => "head-tail",
            _ => value.ToString()
        };
        foreach (ComboBoxItem item in combo.Items)
        {
            if (string.Equals(item.Tag as string, tag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }
    }

    private void LoadTorrentWorking()
    {
        var s = _torrentsWorking;
        TorrentLinksAsPayloadCheck.IsChecked = s.TorrentLinksAsPayload;
        // TASK 0.70: mirror the effective follow-torrent mode into the explicit
        // 3-mode selector. Factory defaults resolve to PayloadInMemory ("mem").
        SelectTag(TorrentLinkFollowModeCombo, s.LinkFollowMode switch
        {
            ReaDM.Core.Engine.TorrentLinkFollowMode.Payload => "payload",
            ReaDM.Core.Engine.TorrentLinkFollowMode.TorrentFileOnly => "file-only",
            _ => "mem"
        });
        SelectEnums(AfterMetadataCombo, s.AfterMetadataAction);
        AutoStartAfterSelectionCheck.IsChecked = s.AutoStartAfterSelection;
        AutoStartSizeLimitGbBox.Text = (s.AutoStartSizeLimitBytes / (1024d * 1024d * 1024d)).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        KeepFetchedMetadataCheck.IsChecked = s.KeepFetchedMetadata;
        SelectEnums(ReverifyExistingDataCombo, s.ReverifyExistingData);
        if (s.AutoFileAllocationByVolume) SelectTag(FileAllocationCombo, "auto");
        else SelectEnums(FileAllocationCombo, s.FileAllocation);
        SelectEnums(PortModeCombo, s.PortMode);
        ListenPortMinBox.Text = s.ListenPortMin.ToString();
        ListenPortMaxBox.Text = s.ListenPortMax.ToString();
        FixedTcpPortBox.Text = s.FixedTcpPort.ToString();
        FixedUdpPortBox.Text = s.FixedUdpPort.ToString();
        EnableDhtCheck.IsChecked = s.EnableDht;
        EnableDht6Check.IsChecked = s.EnableDht6;
        EnablePeerExchangeCheck.IsChecked = s.EnablePeerExchange;
        EnableLocalPeerDiscoveryCheck.IsChecked = s.EnableLocalPeerDiscovery;
        BindAdapterBox.Text = s.BindInterface;
        MaxPeersBox.Text = s.MaxPeersPerTorrent.ToString();
        RequestPeersBox.Text = s.RequestPeerSpeedLimitKbps.ToString();
        FallbackTrackersBox.Text = string.Join(Environment.NewLine, s.FallbackTrackers.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        ExcludedTrackersBox.Text = string.Join(Environment.NewLine, s.ExcludedTrackers.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        UpdateEffectiveFallbackTiersPreview();
        TrackerConnectTimeoutBox.Text = s.TrackerConnectTimeoutSeconds.ToString();
        TrackerTimeoutBox.Text = s.TrackerTimeoutSeconds.ToString();
        TrackerIntervalBox.Text = s.TrackerIntervalSeconds.ToString();
        SelectEnums(EncryptionCombo, s.EncryptionMode);
        OverallDownloadLimitKbBox.Text = (s.OverallDownloadLimitBytes / 1024).ToString();
        OverallUploadLimitKbBox.Text = (s.OverallUploadLimitBytes / 1024).ToString();
        TorrentUploadLimitKbBox.Text = (s.PerTorrentUploadLimitBytes / 1024).ToString();
        TorrentDownloadLimitKbBox.Text = (s.PerTorrentDownloadLimitBytes / 1024).ToString();
        ConcurrentTorrentsBox.Text = s.ConcurrentTorrents.ToString();
        StallTimeoutBox.Text = FormatStallTimeout(s.StallTimeoutSeconds);
        SelectEnums(SeedGoalCombo, s.SeedGoal);
        SeedRatioBox.Text = s.SeedRatio.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        SeedTimeMinutesBox.Text = s.SeedTimeMinutes.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        SeedDetachFromQueueCheck.IsChecked = s.SeedDetachFromQueue;
        SelectEnums(SeedCompletionCombo, s.SeedCompletionAction);
        MaxOpenFilesBox.Text = s.MaxOpenFiles.ToString();
        SelectEnums(PreviewPriorityCombo, s.PreviewPriority);
        DisableIpv6Check.IsChecked = s.DisableIpv6;
        DiskCacheBox.Text = s.DiskCacheMegabytes.ToString();
        MetadataUnusedDaysBox.Text = s.MetadataUnusedDays.ToString();
        FreeSpaceReserveBox.Text = (s.FreeSpaceReserveBytes / (1024d * 1024d * 1024d)).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        ControlFileIntervalBox.Text = s.ControlFileSaveIntervalSeconds.ToString();
        DhtRoutingTableFileBox.Text = s.DhtRoutingTableFile;
        TorrentFileFolderBox.Text = s.TorrentFileFolder;
        MetadataCacheFolderBox.Text = s.MetadataCacheFolder;
        // TASK 0.59 (Feature F18 / C3): watch folder working-copy sync.
        TorrentWatchFolderEnableCheck.IsChecked = s.WatchFolderEnabled;
        TorrentWatchFolderPathBox.Text = s.WatchFolderPath;
        UpdateTorrentWatchFolderStatus();
        UpdateEngineRestartBarVisibility();
        UpdateApplyToRunningBarVisibility();
        RefreshFixedPortForwardHelper();
        // TASK 0.47 (Feature F6 / A6): seed the Page-4 warning banners from the
        // loaded working copy.
        if (TorrentLineSpeedMbpsBox is not null) TorrentLineSpeedMbpsBox.Text = s.LineSpeedMbps.ToString();
        // TASK 0.52 (Feature F11 / B3): Speed schedule re-sync from the
        // working copy.
        if (TorrentSpeedScheduleEnableCheck is not null)
        {
            TorrentSpeedScheduleEnableCheck.IsChecked = s.SpeedScheduleEnabled;
            TorrentAltDownloadLimitBox.Text = (s.AlternateOverallDownloadLimitBytes / 1024).ToString();
            TorrentAltUploadLimitBox.Text = (s.AlternateOverallUploadLimitBytes / 1024).ToString();
            TorrentSpeedScheduleStartBox.Text = FormatClock(s.SpeedScheduleStartMinutes);
            TorrentSpeedScheduleEndBox.Text = FormatClock(s.SpeedScheduleEndMinutes);
            TorrentScheduleDayMonCheck.IsChecked = (s.SpeedScheduleDays & ReaDM.Core.Engine.TorrentWeekdayMask.Monday) != 0;
            TorrentScheduleDayTueCheck.IsChecked = (s.SpeedScheduleDays & ReaDM.Core.Engine.TorrentWeekdayMask.Tuesday) != 0;
            TorrentScheduleDayWedCheck.IsChecked = (s.SpeedScheduleDays & ReaDM.Core.Engine.TorrentWeekdayMask.Wednesday) != 0;
            TorrentScheduleDayThuCheck.IsChecked = (s.SpeedScheduleDays & ReaDM.Core.Engine.TorrentWeekdayMask.Thursday) != 0;
            TorrentScheduleDayFriCheck.IsChecked = (s.SpeedScheduleDays & ReaDM.Core.Engine.TorrentWeekdayMask.Friday) != 0;
            TorrentScheduleDaySatCheck.IsChecked = (s.SpeedScheduleDays & ReaDM.Core.Engine.TorrentWeekdayMask.Saturday) != 0;
            TorrentScheduleDaySunCheck.IsChecked = (s.SpeedScheduleDays & ReaDM.Core.Engine.TorrentWeekdayMask.Sunday) != 0;
        }
        SelectPresetComboForWorking();
        RefreshTorrentWarningBanners();
        // TASK 0.50 (Feature F9 / B1): re-sync the preset bar from the working copy.
        RefreshTorrentPresetBanners();
        // TASK 0.49 (Feature F8 / B4): re-sync the adapter combo + banner from
        // the working copy (reached on every Reset flow as well).
        SelectAdapterComboForWorking();
        RefreshAdapterNotFoundBanner();
    }

    // TASK 0.49 (Feature F8 / B4): enumerate adapters once at dialog construction.
    // Includes a synthetic "Adapter not found" entry for a bound adapter that
    // has since vanished (the exact text the UI banner carries).
    private void PopulateNetworkAdapterCombo()
    {
        if (TorrentNetworkAdapterCombo is null) return;
        try
        {
            // Preserve the default "Off" entry as the first option.
            for (var i = TorrentNetworkAdapterCombo.Items.Count - 1; i >= 1; i--)
            {
                TorrentNetworkAdapterCombo.Items.RemoveAt(i);
            }
            IReadOnlyList<ReaDM.Core.Engine.NetworkAdapterInfo> adapters;
            try { adapters = new ReaDM.Core.Engine.SystemNetworkAdapterInspector().GetAdapters(); }
            catch { adapters = Array.Empty<ReaDM.Core.Engine.NetworkAdapterInfo>(); }
            foreach (var a in adapters)
            {
                var firstIp = a.UnicastAddresses.FirstOrDefault() ?? string.Empty;
                var label = string.IsNullOrWhiteSpace(firstIp) ? a.Name : $"{a.Name} ({firstIp})";
                var safeId = (a.Id ?? string.Empty).Replace("|", "/");
                var safeName = (a.Name ?? string.Empty).Replace("|", "/");
                TorrentNetworkAdapterCombo.Items.Add(new ComboBoxItem
                {
                    Content = label,
                    Tag = $"{safeId}|{safeName}|{firstIp}",
                    ToolTip = a.Description
                });
            }
            // Preserve the currently-bound adapter as a visible choice even when it vanished.
            if (_torrentsWorking is { } w
                && (!string.IsNullOrWhiteSpace(w.BoundNetworkAdapterId) || !string.IsNullOrWhiteSpace(w.BindInterface)))
            {
                var boundIp = (w.BindInterface ?? string.Empty).Trim();
                var alreadyListed = false;
                foreach (var item in TorrentNetworkAdapterCombo.Items)
                {
                    if (item is ComboBoxItem cb
                        && cb.Tag is string tag
                        && string.Equals((tag.Split('|').Length > 0 ? tag.Split('|')[0] : string.Empty), w.BoundNetworkAdapterId, StringComparison.OrdinalIgnoreCase))
                    {
                        alreadyListed = true;
                        break;
                    }
                }
                if (!alreadyListed)
                {
                    var boundName = string.IsNullOrWhiteSpace(w.BoundNetworkAdapterName) ? "Bind (missing adapter)" : w.BoundNetworkAdapterName;
                    var safeId = (w.BoundNetworkAdapterId ?? string.Empty).Replace("|", "/");
                    var safeName = boundName.Replace("|", "/");
                    TorrentNetworkAdapterCombo.Items.Add(new ComboBoxItem
                    {
                        Content = $"{boundName} ({boundIp}) - Adapter not found",
                        Tag = $"{safeId}|{safeName}|{boundIp}",
                        Foreground = (Brush)FindResource("ErrorTextBrush")
                    });
                }
            }
        }
        catch { /* combo stays with just the "Off" entry; raw IP box remains the fallback */ }
    }

    private void SelectAdapterComboForWorking()
    {
        if (TorrentNetworkAdapterCombo is null) return;
        var wantId = (_torrentsWorking?.BoundNetworkAdapterId ?? string.Empty).Trim();
        var wantIp = (_torrentsWorking?.BindInterface ?? string.Empty).Trim();
        foreach (var item in TorrentNetworkAdapterCombo.Items)
        {
            if (item is not ComboBoxItem cb || cb.Tag is not string tag) continue;
            var parts = tag.Split('|');
            var id = parts.ElementAtOrDefault(0) ?? string.Empty;
            var ip = parts.ElementAtOrDefault(2) ?? string.Empty;
            if (wantId.Length == 0 && wantIp.Length == 0 && id.Length == 0 && ip.Length == 0)
            {
                TorrentNetworkAdapterCombo.SelectedItem = cb;
                return;
            }
            if (string.Equals(id, wantId, StringComparison.OrdinalIgnoreCase)
                || string.Equals(ip, wantIp, StringComparison.OrdinalIgnoreCase))
            {
                TorrentNetworkAdapterCombo.SelectedItem = cb;
                return;
            }
        }
        TorrentNetworkAdapterCombo.SelectedItem = TorrentNetworkAdapterCombo.Items.OfType<ComboBoxItem>().FirstOrDefault();
    }

    private void RefreshAdapterNotFoundBanner()
    {
        if (TorrentAdapterNotFoundText is null) return;
        try
        {
            var resolution = ReaDM.Core.Engine.TorrentNetworkAdapterGuard.Resolve(
                _torrentsWorking?.BoundNetworkAdapterId,
                _torrentsWorking?.BoundNetworkAdapterName,
                _torrentsWorking?.BindInterface);
            var show = !resolution.AllowedToStart && resolution.IsBound;
            TorrentAdapterNotFoundText.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show)
            {
                System.Windows.Automation.AutomationProperties.SetName(
                    TorrentAdapterNotFoundText, resolution.ErrorMessage ?? "Adapter not found");
            }
        }
        catch { }
    }

    // TASK 0.46 (Feature F5 / A5, spec pages 2, 4, 7, 8, 17): the visible
    // "Forward TCP {t} and UDP {u} on your router" note + Copy button.
    // Shown iff Port mode == Fixed; collapsed in Range. The text updates as
    // the user types (invalid intermediate input falls back to the last
    // valid/clamped ports so the string is always well-formed).
    private void RefreshFixedPortForwardHelper()
    {
        if (TorrentFixedPortForwardPanel is null) return;
        var fixedMode = PortModeCombo?.SelectedIndex == 1;
        TorrentFixedPortForwardPanel.Visibility = fixedMode ? Visibility.Visible : Visibility.Collapsed;
        var tcp = ParsePortFallback(FixedTcpPortBox?.Text, _lastValidTcpPort);
        var udp = ParsePortFallback(FixedUdpPortBox?.Text, _lastValidUdpPort);
        _lastValidTcpPort = tcp;
        _lastValidUdpPort = udp;
        var note = ReaDM.Core.Engine.TorrentPortForwardingHelper.FormatFixedPortForwardingNote(tcp, udp);
        TorrentFixedPortForwardText.Text = note;
        // Spec: the TextBlock's AutomationProperties.Name tracks the current
        // .Text exactly, so UIA/DeskPet always read the live value.
        System.Windows.Automation.AutomationProperties.SetName(TorrentFixedPortForwardText, note);
    }

    // TASK 0.50 (Feature F9 / B1): the Preset bar.
    private bool _suppressPresetSelection;

    private void SelectPresetComboForWorking()
    {
        if (TorrentPresetCombo is null) return;
        var want = (_torrentsWorking?.SelectedPreset ?? ReaDM.Core.Engine.TorrentPresetKind.Default).ToString();
        try
        {
            _suppressPresetSelection = true;
            foreach (var item in TorrentPresetCombo.Items)
            {
                if (item is ComboBoxItem cb && string.Equals(cb.Tag as string, want, StringComparison.OrdinalIgnoreCase))
                {
                    TorrentPresetCombo.SelectedItem = cb;
                    return;
                }
            }
            TorrentPresetCombo.SelectedItem = TorrentPresetCombo.Items.OfType<ComboBoxItem>().FirstOrDefault();
        }
        finally
        {
            _suppressPresetSelection = false;
        }
    }

    private int ReadLineSpeedMbps() =>
        TorrentLineSpeedMbpsBox is null
            ? 0
            : Math.Clamp(ParseInt(TorrentLineSpeedMbpsBox.Text?.Trim() ?? "0", 0), 0, 100000);

    // TASK 0.53 (Feature F12 / B6): Stall timeout is stored as seconds. The
    // dialog accepts bare whole minutes (unchanged legacy behavior) or an
    // explicit seconds suffix ("5s") so a live DeskPet verification can use a
    // five-second stall window without waiting half an hour.
    private static string FormatStallTimeout(int totalSeconds)
        => totalSeconds > 0 && totalSeconds % 60 != 0
            ? totalSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture) + "s"
            : (totalSeconds / 60).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static int ParseStallTimeoutSeconds(string? text)
    {
        var s = (text ?? string.Empty).Trim().ToLowerInvariant();
        if (s.Length == 0) return 0;
        const int hardCapSeconds = 7 * 24 * 3600;
        if (s.EndsWith("s", StringComparison.Ordinal)
            && int.TryParse(s[..^1], System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out var secs))
        {
            return Math.Clamp(secs, 0, hardCapSeconds);
        }
        if (s.EndsWith("m", StringComparison.Ordinal) || s.EndsWith("min", StringComparison.Ordinal))
        {
            var raw = s.EndsWith("min", StringComparison.Ordinal) ? s[..^3] : s[..^1];
            if (int.TryParse(raw, System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out var mins))
            {
                return Math.Clamp(mins, 0, hardCapSeconds / 60) * 60;
            }
            return 0;
        }
        return Math.Clamp(ParseInt(s, 0), 0, hardCapSeconds / 60) * 60;
    }

    // TASK 0.54 (Feature F13 / B7): like NormalizeBlock, but '*' is accepted
    // as a line in the excluded trackers list (clears every native tracker).
    // Fallback trackers are validated strictly - no wildcard there.
    private static (List<string> Normalized, List<string> Invalid) NormalizeExcludedBlock(string? text)
    {
        var normalized = new List<string>();
        var invalid = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return (normalized, invalid);
        foreach (var raw in text.Split(new[] { '\r', '\n', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (string.Equals(raw, "*", StringComparison.Ordinal))
            {
                if (!normalized.Contains("*", StringComparer.Ordinal)) normalized.Add("*");
                continue;
            }
            if (!ReaDM.Core.Engine.TorrentTrackers.IsValidAnnounce(raw))
            {
                invalid.Add(raw);
                continue;
            }
            if (!normalized.Contains(raw, StringComparer.OrdinalIgnoreCase)) normalized.Add(raw);
        }
        return (normalized, invalid);
    }

    // TASK 0.54 (Feature F13 / B7): the Fallback trackers box gets a live
    // singleton-tiers preview: each valid fallback line is its own later
    // tier in the order aria2 would try them (after exclusions run).
    private void UpdateEffectiveFallbackTiersPreview()
    {
        if (SettingsEffectiveFallbackTiersPreview is null) return;
        var (valid, _) = ReaDM.Core.Engine.TorrentTrackers.NormalizeBlock(FallbackTrackersBox.Text);
        if (valid.Count == 0)
        {
            SettingsEffectiveFallbackTiersPreview.Visibility = Visibility.Collapsed;
            return;
        }
        var tiers = valid.Select(u => (IReadOnlyList<string>)new[] { u }).ToList();
        SettingsEffectiveFallbackTiersPreview.Text =
            "Fallback tiers preview (each configured fallback is its own later tier; only public torrents):\n"
            + ReaDM.Core.Engine.TorrentEffectiveTiers.FormatTiersForDisplay(tiers);
        SettingsEffectiveFallbackTiersPreview.Visibility = Visibility.Visible;
    }

    private void OnFallbackExcludedTextChanged(object sender, TextChangedEventArgs e)
        => UpdateEffectiveFallbackTiersPreview();

    private void ImportTrackersFromFile(bool intoExcluded)
    {
        var box = intoExcluded ? ExcludedTrackersBox : FallbackTrackersBox;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*",
            Title = intoExcluded ? "Import excluded trackers" : "Import fallback trackers",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != true) return;
        var result = ReaDM.Core.Engine.TorrentTrackerFileImporter.ImportFromFile(
            dialog.FileName, box.Text, allowWildcardStar: intoExcluded);
        if (!result.IsValid)
        {
            TorrentTrackerErrorLine.Text = result.ErrorMessage ?? "Import failed.";
            TorrentTrackerErrorLine.Visibility = Visibility.Visible;
            box.Focus();
            return;
        }
        box.Text = string.Join(Environment.NewLine, result.Merged);
        TorrentTrackerErrorLine.Visibility = Visibility.Collapsed;
        UpdateEffectiveFallbackTiersPreview();
    }

    private void OnImportFallbackTrackers(object sender, RoutedEventArgs e) => ImportTrackersFromFile(intoExcluded: false);

    private void OnImportExcludedTrackers(object sender, RoutedEventArgs e) => ImportTrackersFromFile(intoExcluded: true);

    // TASK 0.55 (Feature F14 / B8): the "Scan for orphaned .aria2 files" tool
    // on the Storage and cleanup section. The Core scanner decides what an
    // orphan is; this handler only gathers the candidate directories (profile
    // default downloads folder, the TorrentFileFolder, and the distinct
    // destination dirs of every known row), asks which internal trees to
    // exclude, and shows the result in a modal that can delete exactly the
    // listed orphans (never a payload, never a row).
    private void OnScanOrphanControlFiles(object sender, RoutedEventArgs e)
    {
        var torrents = _settingsTemplate?.Torrents;
        var profileRoot = ReaDM.Core.Engine.ProfileRoot.Root;
        var rows = _rowsProvider?.Invoke() ?? Array.Empty<DownloadRow>();

        var defaultDir = _settingsTemplate?.DefaultDirectory;
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(defaultDir)) candidates.Add(defaultDir!);
        var torrentFolder = ResolveTorrentFileFolderNoCreate(torrents, defaultDir);
        if (!string.IsNullOrWhiteSpace(torrentFolder)) candidates.Add(torrentFolder!);
        foreach (var row in rows)
        {
            var dir = SafeDirectoryName(row?.TargetPath);
            if (dir is not null) candidates.Add(dir);
            var effectiveRoot = EffectiveTorrentRootDir(row);
            if (effectiveRoot is not null) candidates.Add(effectiveRoot);
        }

        var activePaths = rows.Select(r => r?.TargetPath)
            .OfType<string>()
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .ToList();
        var activeRoots = rows.Select(EffectiveTorrentRootDir)
            .OfType<string>()
            .ToList();

        // Internal trees ReaDM prunes itself are never reported as orphans.
        var excludeRoots = new List<string>();
        try
        {
            var configured = torrents?.MetadataCacheFolder?.Trim();
            if (!string.IsNullOrWhiteSpace(configured) && Path.IsPathRooted(configured))
            {
                excludeRoots.Add(Path.GetFullPath(configured));
            }
            else if (!string.IsNullOrWhiteSpace(profileRoot))
            {
                excludeRoots.Add(Path.Combine(profileRoot, "metadata-cache"));
            }
            if (!string.IsNullOrWhiteSpace(profileRoot))
            {
                excludeRoots.Add(ReaDM.Core.Engine.ProfileRoot.MetadataCacheDirectory);
            }
        }
        catch { /* exclude list is best effort */ }

        var result = ReaDM.Core.Engine.OrphanedAria2Scanner.Scan(
            candidates, activePaths, activeRoots, excludeRoots);

        var dialog = new OrphanControlFilesDialog { Owner = this };
        dialog.SetOrphans(result.Orphans);
        if (dialog.ShowDialog() == true)
        {
            TorrentOrphanControlFilesStatusText.Text = dialog.DeletedCount == 0
                ? "Nothing deleted."
                : $"Deleted {dialog.DeletedCount} orphaned .aria2 control file(s). Payload files were not touched.";
        }
        else
        {
            TorrentOrphanControlFilesStatusText.Text = result.Orphans.Count == 0
                ? "No orphaned .aria2 control files found."
                : $"Found {result.Orphans.Count} orphaned .aria2 control file(s) that have no matching download row; nothing deleted.";
        }
    }

    private static string? SafeDirectoryName(string? path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            var dir = Path.GetDirectoryName(Path.GetFullPath(path));
            return string.IsNullOrWhiteSpace(dir) ? null : dir;
        }
        catch { return null; }
    }

    private static string? EffectiveTorrentRootDir(DownloadRow? row)
    {
        if (row is null) return null;
        var root = (row.TorrentRootFolder ?? string.Empty).Trim();
        if (root.Length == 0) return null;
        if (Path.IsPathRooted(root)
            || root.IndexOf('/') >= 0 || root.IndexOf('\\') >= 0
            || string.Equals(root, ".", StringComparison.Ordinal)
            || string.Equals(root, "..", StringComparison.Ordinal))
        {
            return null;
        }
        var dir = SafeDirectoryName(row.TargetPath);
        if (dir is null) return null;
        try { return Path.GetFullPath(Path.Combine(dir, root)); }
        catch { return null; }
    }

    private static string? ResolveTorrentFileFolderNoCreate(ReaDM.Core.Engine.TorrentSettings? torrents, string? defaultDownloadDir)
    {
        var configured = torrents?.TorrentFileFolder?.Trim();
        if (!string.IsNullOrWhiteSpace(configured) && Path.IsPathRooted(configured))
        {
            try { return Path.GetFullPath(configured); } catch { /* fall through to default */ }
        }
        if (string.IsNullOrWhiteSpace(defaultDownloadDir)) return null;
        return Path.Combine(defaultDownloadDir, "Torrents");
    }

    // TASK 0.52 (Feature F11 / B3): "HH:mm" (24h) / bare minutes parsing for the
    // schedule window; tolerant fallbacks keep the dialog honest on bad input.
    private static int ParseClockMinutes(string? text, int fallback)
    {
        var s = (text ?? string.Empty).Trim();
        if (s.Length == 0) return fallback;
        if (int.TryParse(s, System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out var raw))
            return Math.Clamp(raw, 0, 1439);
        if (TimeSpan.TryParseExact(s, new[] { @"h\:mm", @"hh\:mm", @"h\:mm\:ss", @"hh\:mm\:ss" },
                System.Globalization.CultureInfo.InvariantCulture, out var ts))
            return Math.Clamp((int)ts.TotalMinutes, 0, 1439);
        return fallback;
    }

    private static string FormatClock(int minutes)
    {
        var clamped = Math.Clamp(minutes, 0, 1439);
        return $"{clamped / 60:00}:{clamped % 60:00}";
    }

    private ReaDM.Core.Engine.TorrentWeekdayMask ReadWeekdayMask()
    {
        var mask = ReaDM.Core.Engine.TorrentWeekdayMask.None;
        if (TorrentScheduleDayMonCheck?.IsChecked == true) mask |= ReaDM.Core.Engine.TorrentWeekdayMask.Monday;
        if (TorrentScheduleDayTueCheck?.IsChecked == true) mask |= ReaDM.Core.Engine.TorrentWeekdayMask.Tuesday;
        if (TorrentScheduleDayWedCheck?.IsChecked == true) mask |= ReaDM.Core.Engine.TorrentWeekdayMask.Wednesday;
        if (TorrentScheduleDayThuCheck?.IsChecked == true) mask |= ReaDM.Core.Engine.TorrentWeekdayMask.Thursday;
        if (TorrentScheduleDayFriCheck?.IsChecked == true) mask |= ReaDM.Core.Engine.TorrentWeekdayMask.Friday;
        if (TorrentScheduleDaySatCheck?.IsChecked == true) mask |= ReaDM.Core.Engine.TorrentWeekdayMask.Saturday;
        if (TorrentScheduleDaySunCheck?.IsChecked == true) mask |= ReaDM.Core.Engine.TorrentWeekdayMask.Sunday;
        return mask;
    }

    private void OnSpeedScheduleReset(object sender, RoutedEventArgs e)
    {
        var working = ReadTorrentWorking();
        foreach (var key in new[]
        {
            nameof(ReaDM.Core.Engine.TorrentSettings.SpeedScheduleEnabled),
            nameof(ReaDM.Core.Engine.TorrentSettings.AlternateOverallDownloadLimitBytes),
            nameof(ReaDM.Core.Engine.TorrentSettings.AlternateOverallUploadLimitBytes),
            nameof(ReaDM.Core.Engine.TorrentSettings.SpeedScheduleStartMinutes),
            nameof(ReaDM.Core.Engine.TorrentSettings.SpeedScheduleEndMinutes),
            nameof(ReaDM.Core.Engine.TorrentSettings.SpeedScheduleDays),
        })
        {
            ReaDM.Core.Engine.TorrentSettingsResets.TryResetSetting(working, key);
        }
        _torrentsWorking = working;
        LoadTorrentWorking();
    }

    private void RefreshTorrentPresetBanners()
    {
        try
        {
            // Always a fresh snapshot from the live controls (the same source
            // ReadTorrentWorking consumes), so "<Preset>, modified" and the
            // unset note reflect every keystroke immediately.
            var current = ReadTorrentWorking();
            if (TorrentPresetStatusText is not null)
            {
                var text = ReaDM.Core.Engine.TorrentPresetService.FormatPresetDisplayStatus(current);
                TorrentPresetStatusText.Text = text;
                System.Windows.Automation.AutomationProperties.SetName(TorrentPresetStatusText, text);
            }
            if (TorrentLineSpeedUnsetNote is not null)
            {
                var unset = current.LineSpeedMbps <= 0;
                TorrentLineSpeedUnsetNote.Visibility = unset ? Visibility.Visible : Visibility.Collapsed;
            }
            if (TorrentSeederDetachAskPanel is not null)
            {
                // TASK 0.67: the preset switch itself never mutates an
                // engine-restart setting - the pure helper only DESCRIBES the
                // separate, non-blocking ask.
                var companion = ReaDM.Core.Engine.TorrentPresetService
                    .GetCompanionRecommendation(current.SelectedPreset, current);
                TorrentSeederDetachAskPanel.Visibility = companion is not null
                    ? Visibility.Visible : Visibility.Collapsed;
            }
        }
        catch { /* preset chrome never breaks the page */ }
    }

    private void OnTorrentPresetComboChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressPresetSelection) return;
        if (sender is not ComboBox combo || combo.SelectedItem is not ComboBoxItem item) return;
        if (!Enum.TryParse<ReaDM.Core.Engine.TorrentPresetKind>(item.Tag as string, ignoreCase: true, out var kind)) return;
        var working = ReadTorrentWorking();
        working.LineSpeedMbps = ReadLineSpeedMbps();
        // ApplyPreset stamps working.SelectedPreset itself.
        ReaDM.Core.Engine.TorrentPresetService.ApplyPreset(
            working, kind, working.LineSpeedMbps, baselineConcurrentTorrents: working.ConcurrentTorrents);
        _torrentsWorking = working;
        LoadTorrentWorking();
    }

    private void OnTorrentPresetReset(object sender, RoutedEventArgs e)
    {
        var working = ReadTorrentWorking();
        ReaDM.Core.Engine.TorrentPresetService.ApplyPreset(
            working, working.SelectedPreset, working.LineSpeedMbps, baselineConcurrentTorrents: working.ConcurrentTorrents);
        _torrentsWorking = working;
        LoadTorrentWorking();
    }

    private void OnTorrentSeederDetachAskAccept(object sender, RoutedEventArgs e)
    {
        if (SeedDetachFromQueueCheck is not null) SeedDetachFromQueueCheck.IsChecked = true;
        RefreshTorrentPresetBanners();
    }

    private void OnTorrentSeederDetachAskDismiss(object sender, RoutedEventArgs e)
    {
        if (TorrentSeederDetachAskPanel is not null) TorrentSeederDetachAskPanel.Visibility = Visibility.Collapsed;
    }

    private static int ParsePortFallback(string? text, int fallback) =>
        int.TryParse(text?.Trim(), System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out var v)
            ? ReaDM.Core.Engine.TorrentPortForwardingHelper.ClampPort(v)
            : ReaDM.Core.Engine.TorrentPortForwardingHelper.ClampPort(fallback);

    // TASK 0.47 (Feature F6 / A6, spec page 4): the three Page-4 warnings,
    // re-evaluated live from the controls (exactly what ReadTorrentWorking
    // consumes). AutomationProperties.Name carries the exact .Text so
    // UIA/DeskPet always read the live value.
    private void RefreshTorrentWarningBanners()
    {
        if (TorrentDhtOffWarningText is not null)
        {
            var show = ReaDM.Core.Engine.TorrentWarningCopyHelper.ShouldShowDhtOffWarning(
                EnableDhtCheck?.IsChecked == true);
            TorrentDhtOffWarningText.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            System.Windows.Automation.AutomationProperties.SetName(
                TorrentDhtOffWarningText, ReaDM.Core.Engine.TorrentWarningCopyHelper.DhtOffWarning);
        }
        if (TorrentEncryptedPayloadWarningText is not null)
        {
            var mode = SelectedTag(EncryptionCombo) switch
            {
                "obf" => ReaDM.Core.Engine.TorrentEncryptionMode.RequireObfuscation,
                "payload" => ReaDM.Core.Engine.TorrentEncryptionMode.RequireEncryptedPayload,
                _ => ReaDM.Core.Engine.TorrentEncryptionMode.LegacyAllowed,
            };
            var show = ReaDM.Core.Engine.TorrentWarningCopyHelper.ShouldShowRequireEncryptedPayloadWarning(mode);
            TorrentEncryptedPayloadWarningText.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            System.Windows.Automation.AutomationProperties.SetName(
                TorrentEncryptedPayloadWarningText, ReaDM.Core.Engine.TorrentWarningCopyHelper.RequireEncryptedPayloadWarning);
        }
        if (TorrentUnlimitedUploadSeedingWarningText is not null)
        {
            var seedGoal = SelectedTag(SeedGoalCombo) switch
            {
                "ratio" => ReaDM.Core.Engine.TorrentSeedGoalMode.UntilRatio,
                "time" => ReaDM.Core.Engine.TorrentSeedGoalMode.ForMinutes,
                "both" => ReaDM.Core.Engine.TorrentSeedGoalMode.RatioOrMinutes,
                "until-stop" => ReaDM.Core.Engine.TorrentSeedGoalMode.UntilStopped,
                _ => ReaDM.Core.Engine.TorrentSeedGoalMode.NoSeed,
            };
            var warningApplies = ReaDM.Core.Engine.TorrentWarningCopyHelper.ShouldShowUnlimitedUploadWhileSeedingWarning(
                seedGoal,
                ParseBytesFromKb(OverallUploadLimitKbBox?.Text ?? ""),
                ParseBytesFromKb(TorrentUploadLimitKbBox?.Text ?? ""));
            // TASK 0.70 Safety Invariant 8: the hint is one-time. Once the user
            // dismisses it, it stays hidden until seeding is reset or defaults
            // are restored (which re-arm the state).
            var show = ReaDM.Core.Engine.TorrentWarningCopyHelper.ShouldShowUnlimitedUploadHintOnce(
                warningApplies, _unlimitedUploadHintState.Dismissed);
            if (TorrentUnlimitedUploadSeedingHintBar is not null)
                TorrentUnlimitedUploadSeedingHintBar.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            TorrentUnlimitedUploadSeedingWarningText.Visibility = Visibility.Visible;
            System.Windows.Automation.AutomationProperties.SetName(
                TorrentUnlimitedUploadSeedingWarningText,
                ReaDM.Core.Engine.TorrentWarningCopyHelper.UnlimitedUploadWhileSeedingWarning);
        }
    }

    // TASK 0.70: one-time acknowledgement of the unlimited-upload seeding hint.
    // Hides the whole bar (text + "Got it") until the next re-arm.
    private void OnDismissUnlimitedUploadSeedingHint(object sender, RoutedEventArgs e)
    {
        _unlimitedUploadHintState.Dismiss();
        if (TorrentUnlimitedUploadSeedingHintBar is not null)
            TorrentUnlimitedUploadSeedingHintBar.Visibility = Visibility.Collapsed;
    }

    private int _lastValidTcpPort = 6881;
    private int _lastValidUdpPort = 6881;

    // TASK 0.46 (Feature F5 / A5): copy the exact port-forwarding note to the
    // Windows clipboard with a retry-safe wrapper (transient clipboard locks
    // are common), then audit + briefly flip the button label so a human and
    // an automated check can both see that the copy happened.
    private void OnCopyPortForwardNote(object sender, RoutedEventArgs e)
    {
        var note = TorrentFixedPortForwardText?.Text ?? string.Empty;
        if (string.IsNullOrWhiteSpace(note)) return;
        var copied = TrySetClipboard(note);
        try { DownloadStore.Audit($"port-forward-copied: {note}"); } catch { }
        if (copied && TorrentFixedPortForwardCopyButton is not null)
        {
            var original = TorrentFixedPortForwardCopyButton.Content;
            TorrentFixedPortForwardCopyButton.Content = "Copied";
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
            timer.Tick += (_, _) =>
            {
                TorrentFixedPortForwardCopyButton.Content = original;
                timer.Stop();
            };
            timer.Start();
        }
    }

    // TASK 0.56 (Feature F15 / B9): "Copy diagnostics". Collects the live
    // diagnostics inputs (capability cache + aria2.getVersion/getGlobalOption
    // when the shared engine is running, per-torrent tellStatus/getOption for
    // attached rows, offline option-map build + descriptor-based tier compute
    // for unattached rows), builds the secret-free report via
    // TorrentDiagnosticsBuilder, writes it to the clipboard with the F5
    // retry-safe helper, audits exactly once, and flips the status text.
    private async void OnCopyTorrentDiagnostics(object sender, RoutedEventArgs e)
    {
        try
        {
            var settings = _settingsTemplate?.Torrents ?? new ReaDM.Core.Engine.TorrentSettings();
            var capabilities = Aria2EngineCapabilityCache.Current;
            var rows = _rowsProvider?.Invoke() ?? Array.Empty<DownloadRow>();

            var entries = await TorrentDiagnosticsCollector.CollectAsync(
                rows, settings, capabilities).ConfigureAwait(true);
            var liveGlobal = await TorrentDiagnosticsCollector.CollectLiveGlobalOptionsAsync()
                .ConfigureAwait(true);
            var rpcSecret = TorrentDiagnosticsCollector.ActiveEngineRpcSecret();

            var report = ReaDM.Core.Engine.TorrentDiagnosticsBuilder.BuildDiagnosticsReport(
                capabilities, settings, liveGlobal, entries, rpcSecret);

            var copied = TrySetClipboard(report);
            if (!copied)
            {
                SetDiagnosticsStatus("Diagnostics were NOT copied - the clipboard was unavailable.");
                return;
            }

            try { DownloadStore.Audit($"diagnostics-copied: rows={entries.Count} bytes={report.Length} redacted=true"); }
            catch { /* audit is best effort */ }
            SetDiagnosticsStatus("Copied diagnostics to clipboard (secrets redacted).");

            if (sender is Button button && button.Content is string original)
            {
                button.Content = "Copied";
                var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
                timer.Tick += (_, _) => { button.Content = original; timer.Stop(); };
                timer.Start();
            }
        }
        catch
        {
            SetDiagnosticsStatus("Diagnostics copy failed unexpectedly; no secrets left the app.");
        }

        void SetDiagnosticsStatus(string text)
        {
            if (TorrentDiagnosticsStatusText is not null)
            {
                TorrentDiagnosticsStatusText.Text = text;
                System.Windows.Automation.AutomationProperties.SetName(TorrentDiagnosticsStatusText, text);
            }
        }
    }

    // ---- TASK 0.61 (Feature F20 / C5): redacted settings export & import ----

    private void SetTorrentSettingsExportImportStatus(string text, bool error)
    {
        if (TorrentSettingsExportImportStatusText is null) return;
        TorrentSettingsExportImportStatusText.Text = text;
        TorrentSettingsExportImportStatusText.Foreground = (Brush)FindResource(error ? "ErrorTextBrush" : "EmeraldBrush");
        System.Windows.Automation.AutomationProperties.SetName(TorrentSettingsExportImportStatusText, text);
    }

    private static string OneLineSettingsBackup(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "unknown error";
        var chars = text.Select(c => char.IsControl(c) ? ' ' : c).ToArray();
        return new string(chars).Trim();
    }

    private void OnTorrentSettingsExport(object sender, RoutedEventArgs e)
    {
        var torrents = ReadTorrentWorking();
        string? target = null;
        try
        {
            if (ReaDM.Core.Engine.ProfileRoot.TestModeEnabled)
            {
                var pointer = Path.Combine(ReaDM.Core.Engine.ProfileRoot.Root, "test-export-settings-path.txt");
                if (File.Exists(pointer))
                {
                    target = File.ReadAllText(pointer).Trim();
                }
            }

            if (target is null)
            {
                var dialog = new Microsoft.Win32.SaveFileDialog
                {
                    Title = "Export torrent settings",
                    Filter = "JSON files (*.json)|*.json|All files (*.*)|*.*",
                    FileName = "readm-torrent-settings.json",
                    OverwritePrompt = true,
                };
                if (dialog.ShowDialog(this) != true)
                {
                    return;
                }

                target = dialog.FileName;
            }
            else if (!Path.IsPathFullyQualified(target))
            {
                SetTorrentSettingsExportImportStatus("Export refused: the test path pointer is not absolute.", true);
                return;
            }

            ReaDM.Core.Configuration.TorrentSettingsExportImportService.ExportToFile(target, torrents);
            try { DownloadStore.Audit($"torrent-settings-exported: file={Path.GetFileName(target)} bytes={new FileInfo(target).Length} redacted=true"); }
            catch { /* audit is best effort */ }
            SetTorrentSettingsExportImportStatus("Exported torrent settings (secrets redacted).", false);
        }
        catch (Exception ex)
        {
            SetTorrentSettingsExportImportStatus($"Export failed: {OneLineSettingsBackup(ex.Message)}", true);
        }
    }

    private void OnTorrentSettingsImport(object sender, RoutedEventArgs e)
    {
        string? target = null;
        try
        {
            if (ReaDM.Core.Engine.ProfileRoot.TestModeEnabled)
            {
                var pointer = Path.Combine(ReaDM.Core.Engine.ProfileRoot.Root, "test-import-settings-path.txt");
                if (File.Exists(pointer))
                {
                    target = File.ReadAllText(pointer).Trim();
                }
            }

            if (target is null)
            {
                var dialog = new Microsoft.Win32.OpenFileDialog
                {
                    Title = "Import torrent settings",
                    Filter = "JSON files (*.json)|*.json|All files (*.*)|*.*",
                    CheckFileExists = true,
                };
                if (dialog.ShowDialog(this) != true)
                {
                    return;
                }

                target = dialog.FileName;
            }
            else if (!Path.IsPathFullyQualified(target))
            {
                SetTorrentSettingsExportImportStatus("Import refused: the test path pointer is not absolute.", true);
                return;
            }

            string json;
            try
            {
                json = File.ReadAllText(target);
            }
            catch (Exception ex)
            {
                SetTorrentSettingsExportImportStatus($"Could not read the file: {OneLineSettingsBackup(ex.Message)}", true);
                return;
            }

            var result = ReaDM.Core.Configuration.TorrentSettingsExportImportService.ImportFromJson(json);
            if (!result.Success)
            {
                SetTorrentSettingsExportImportStatus(result.ErrorMessage ?? "Import failed: the file is not a valid torrent settings export.", true);
                return;
            }

            var working = result.Settings!;
            _torrentsWorking = working;
            // LoadTorrentWorking re-reads every control from the working copy and
            // re-evaluates the F1 (engine restart), F2 (apply to running), F6
            // warning banners and F9 preset status bars - the AT-11 apply-scope
            // integration mandated by the F20 contract.
            LoadTorrentWorking();
            var note = result.StrippedRedactedTrackersCount > 0
                ? $" ({result.StrippedRedactedTrackersCount} redacted tracker placeholder(s) skipped)"
                : string.Empty;
            try { DownloadStore.Audit($"torrent-settings-imported: file={Path.GetFileName(target)} strippedRedacted={result.StrippedRedactedTrackersCount}"); }
            catch { /* audit is best effort */ }
            SetTorrentSettingsExportImportStatus($"Imported torrent settings{note}.", false);
        }
        catch (Exception ex)
        {
            SetTorrentSettingsExportImportStatus($"Import failed: {OneLineSettingsBackup(ex.Message)}", true);
        }
    }

    private static bool TrySetClipboard(string text)
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                Clipboard.SetDataObject(text, true);
                return true;
            }
            catch
            {
                try { Clipboard.SetText(text); return true; }
                catch { }
                try { System.Threading.Thread.Sleep(60); } catch { }
            }
        }
        return false;
    }

    private T ComboEnum<T>(ComboBox? combo, T fallback) where T : struct, Enum
    {
        var tag = SelectedTag(combo);
        if (string.IsNullOrEmpty(tag)) return fallback;
        return Enum.TryParse<T>(tag.Replace('-', '_'), ignoreCase: true, out var value) ? value : fallback;
    }

    private static long ParseBytesFromKb(string text) =>
        long.TryParse(text?.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var kb)
            ? Math.Max(0, kb) * 1024L : 0;

    private static long ParseBytesFromGb(string text) =>
        double.TryParse(text?.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var gb)
            ? (long)Math.Max(0, gb * 1024L * 1024L * 1024L) : 0;

    private static int ParseInt(string text, int fallback = 0) =>
        int.TryParse(text?.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var value)
            ? value : fallback;

    private static double ParseDouble(string text, double fallback = 0) =>
        double.TryParse(text?.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value)
            ? value : fallback;

    private ReaDM.Core.Engine.TorrentSettings ReadTorrentWorking()
    {
        // TASK 0.70: the 3-mode selector is authoritative; the hidden legacy
        // checkbox stays in sync for compatibility only.
        var followMode = SelectedTag(TorrentLinkFollowModeCombo) switch
        {
            "payload" => ReaDM.Core.Engine.TorrentLinkFollowMode.Payload,
            "file-only" => ReaDM.Core.Engine.TorrentLinkFollowMode.TorrentFileOnly,
            _ => ReaDM.Core.Engine.TorrentLinkFollowMode.PayloadInMemory
        };
        var s = new ReaDM.Core.Engine.TorrentSettings
        {
            LinkFollowMode = followMode,
            AfterMetadataAction = string.Equals(SelectedTag(AfterMetadataCombo), "largest", StringComparison.OrdinalIgnoreCase) ? ReaDM.Core.Engine.TorrentAfterMetadataAction.LargestOnly
                : string.Equals(SelectedTag(AfterMetadataCombo), "all", StringComparison.OrdinalIgnoreCase) ? ReaDM.Core.Engine.TorrentAfterMetadataAction.AllFiles
                : ReaDM.Core.Engine.TorrentAfterMetadataAction.Ask,
            AutoStartAfterSelection = AutoStartAfterSelectionCheck.IsChecked == true,
            AutoStartSizeLimitBytes = ParseBytesFromGb(AutoStartSizeLimitGbBox.Text),
            KeepFetchedMetadata = KeepFetchedMetadataCheck.IsChecked == true,
            ReverifyExistingData = SelectedTag(ReverifyExistingDataCombo) == "off" ? ReaDM.Core.Engine.TorrentVerificationMode.Off
                : SelectedTag(ReverifyExistingDataCombo) == "always" ? ReaDM.Core.Engine.TorrentVerificationMode.Always
                : ReaDM.Core.Engine.TorrentVerificationMode.OnResume,
            FileAllocation = SelectedTag(FileAllocationCombo) switch
            {
                "none" => ReaDM.Core.Engine.TorrentFileAllocationMode.None,
                "prealloc" => ReaDM.Core.Engine.TorrentFileAllocationMode.Prealloc,
                "falloc" => ReaDM.Core.Engine.TorrentFileAllocationMode.Falloc,
                "auto" => ReaDM.Core.Engine.TorrentFileAllocationMode.AutoByVolume,
                _ => _torrentsWorking.FileAllocation
            },
            AutoFileAllocationByVolume = string.Equals(SelectedTag(FileAllocationCombo), "auto", StringComparison.OrdinalIgnoreCase),
            PortMode = string.Equals(SelectedTag(PortModeCombo), "fixed", StringComparison.OrdinalIgnoreCase)
                ? ReaDM.Core.Engine.TorrentPortMode.Fixed
                : ReaDM.Core.Engine.TorrentPortMode.Range,
            ListenPortMin = ParseInt(ListenPortMinBox.Text, 6881),
            ListenPortMax = ParseInt(ListenPortMaxBox.Text, 6999),
            FixedTcpPort = ParseInt(FixedTcpPortBox.Text, 6881),
            FixedUdpPort = ParseInt(FixedUdpPortBox.Text, 6881),
            EnableDht = EnableDhtCheck.IsChecked == true,
            EnableDht6 = EnableDht6Check.IsChecked == true,
            EnablePeerExchange = EnablePeerExchangeCheck.IsChecked == true,
            EnableLocalPeerDiscovery = EnableLocalPeerDiscoveryCheck.IsChecked == true,
            BindInterface = BindAdapterBox.Text.Trim(),
            // F8: preserve the adapter identity fields through every control-
            // driven working-copy read; only the F8 combo and the paired Reset
            // ever change them.
            BoundNetworkAdapterId = _torrentsWorking?.BoundNetworkAdapterId ?? string.Empty,
            BoundNetworkAdapterName = _torrentsWorking?.BoundNetworkAdapterName ?? string.Empty,
            // F9: preserve the preset state through every control-driven read;
            // only the preset combo / Reset to preset / Line-speed box change it.
            PrivateSeedGoal = _torrentsWorking?.PrivateSeedGoal ?? ReaDM.Core.Engine.TorrentSeedGoalMode.NoSeed,
            PrivateSeedRatio = _torrentsWorking?.PrivateSeedRatio ?? 1.0,
            SelectedPreset = _torrentsWorking?.SelectedPreset ?? ReaDM.Core.Engine.TorrentPresetKind.Default,
            LineSpeedMbps = ReadLineSpeedMbps(),
            MaxPeersPerTorrent = ParseInt(MaxPeersBox.Text, 55),
            RequestPeerSpeedLimitKbps = ParseInt(RequestPeersBox.Text, 50),
            FallbackTrackers = string.Join(",", ReaDM.Core.Engine.TorrentTrackers.NormalizeBlock(FallbackTrackersBox.Text).Normalized),
            // TASK 0.54 (Feature F13 / B7): '*' is a legal wildcard only in
            // the excluded trackers list (clears every native tracker).
            ExcludedTrackers = string.Join(",", NormalizeExcludedBlock(ExcludedTrackersBox.Text).Normalized),
            TrackerConnectTimeoutSeconds = ParseInt(TrackerConnectTimeoutBox.Text, 60),
            TrackerTimeoutSeconds = ParseInt(TrackerTimeoutBox.Text, 60),
            TrackerIntervalSeconds = ParseInt(TrackerIntervalBox.Text, 0),
            EncryptionMode = SelectedTag(EncryptionCombo) switch
            {
                "obf" => ReaDM.Core.Engine.TorrentEncryptionMode.RequireObfuscation,
                "payload" => ReaDM.Core.Engine.TorrentEncryptionMode.RequireEncryptedPayload,
                _ => ReaDM.Core.Engine.TorrentEncryptionMode.LegacyAllowed
            },
            OverallDownloadLimitBytes = ParseBytesFromKb(OverallDownloadLimitKbBox.Text),
            OverallUploadLimitBytes = ParseBytesFromKb(OverallUploadLimitKbBox.Text),
            PerTorrentUploadLimitBytes = ParseBytesFromKb(TorrentUploadLimitKbBox.Text),
            PerTorrentDownloadLimitBytes = ParseBytesFromKb(TorrentDownloadLimitKbBox.Text),
            ConcurrentTorrents = ParseInt(ConcurrentTorrentsBox.Text, 0),
            StallTimeoutSeconds = ParseStallTimeoutSeconds(StallTimeoutBox.Text),
            SpeedScheduleEnabled = TorrentSpeedScheduleEnableCheck?.IsChecked == true,
            AlternateOverallDownloadLimitBytes = ParseBytesFromKb(TorrentAltDownloadLimitBox?.Text ?? string.Empty),
            AlternateOverallUploadLimitBytes = ParseBytesFromKb(TorrentAltUploadLimitBox?.Text ?? string.Empty),
            SpeedScheduleStartMinutes = ParseClockMinutes(TorrentSpeedScheduleStartBox?.Text, 9 * 60),
            SpeedScheduleEndMinutes = ParseClockMinutes(TorrentSpeedScheduleEndBox?.Text, 17 * 60),
            SpeedScheduleDays = ReadWeekdayMask(),
            SeedGoal = SelectedTag(SeedGoalCombo) switch
            {
                "ratio" => ReaDM.Core.Engine.TorrentSeedGoalMode.UntilRatio,
                "time" => ReaDM.Core.Engine.TorrentSeedGoalMode.ForMinutes,
                "both" => ReaDM.Core.Engine.TorrentSeedGoalMode.RatioOrMinutes,
                "until-stop" => ReaDM.Core.Engine.TorrentSeedGoalMode.UntilStopped,
                _ => ReaDM.Core.Engine.TorrentSeedGoalMode.NoSeed
            },
            SeedRatio = ParseDouble(SeedRatioBox.Text, 1),
            SeedTimeMinutes = ParseDouble(SeedTimeMinutesBox.Text, 0),
            SeedDetachFromQueue = SeedDetachFromQueueCheck.IsChecked == true,
            SeedCompletionAction = string.Equals(SelectedTag(SeedCompletionCombo), "remove-keep", StringComparison.OrdinalIgnoreCase)
                ? ReaDM.Core.Engine.TorrentCompletionAction.RemoveAndKeepFiles
                : ReaDM.Core.Engine.TorrentCompletionAction.StopAndKeep,
            MaxOpenFiles = ParseInt(MaxOpenFilesBox.Text, 100),
            PreviewPriority = SelectedTag(PreviewPriorityCombo) switch
            {
                "head" => ReaDM.Core.Engine.TorrentPreviewPriority.Head,
                "tail" => ReaDM.Core.Engine.TorrentPreviewPriority.Tail,
                "head-tail" => ReaDM.Core.Engine.TorrentPreviewPriority.HeadAndTail,
                _ => ReaDM.Core.Engine.TorrentPreviewPriority.Off
            },
            DisableIpv6 = DisableIpv6Check.IsChecked == true,
            DiskCacheMegabytes = ParseInt(DiskCacheBox.Text, 16),
            MetadataUnusedDays = ParseInt(MetadataUnusedDaysBox.Text, 90),
            FreeSpaceReserveBytes = ParseBytesFromGb(FreeSpaceReserveBox.Text),
            ControlFileSaveIntervalSeconds = ParseInt(ControlFileIntervalBox.Text, 60),
            DhtRoutingTableFile = DhtRoutingTableFileBox.Text.Trim(),
            MetadataHintTimeoutSeconds = _torrentsWorking?.MetadataHintTimeoutSeconds ?? 45,
            MetadataCancelTimeoutSeconds = _torrentsWorking?.MetadataCancelTimeoutSeconds ?? 300,
            TorrentFileFolder = TorrentFileFolderBox.Text.Trim(),
            MetadataCacheFolder = MetadataCacheFolderBox.Text.Trim(),
            WatchFolderEnabled = TorrentWatchFolderEnableCheck.IsChecked == true,
            WatchFolderPath = (TorrentWatchFolderPathBox.Text ?? "").Trim()
        };
        return s;
    }

    public ReaDM.Core.Engine.TorrentSettings Torrents => ReadTorrentWorking();

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    // ---- combined exclusions ------------------------------------------------
    private void LoadExclusions(List<string> sites, List<string> addresses)
    {
        _knownSites = new HashSet<string>(sites, StringComparer.OrdinalIgnoreCase);
        _knownAddresses = new HashSet<string>(addresses, StringComparer.OrdinalIgnoreCase);
        ExclusionsBox.Text = string.Join("   ",
            sites.Concat(addresses).Distinct(StringComparer.OrdinalIgnoreCase));
    }

    private (List<string> Sites, List<string> Addresses) SplitExclusions()
    {
        var sites = new List<string>();
        var addresses = new List<string>();
        foreach (var token in CaptureRuleSet.ParsePatterns(ExclusionsBox.Text))
        {
            var knownSite = _knownSites.Contains(token);
            var knownAddress = _knownAddresses.Contains(token);
            // New tokens that carry URL structure become address patterns;
            // bare hosts and wildcards stay site patterns.
            var looksLikeAddress = token.Contains("://", StringComparison.Ordinal)
                || token.Contains('/') || token.Contains('?');
            if (knownAddress || (!knownSite && looksLikeAddress)) addresses.Add(token);
            if (knownSite || !looksLikeAddress) sites.Add(token);
        }
        return (
            sites.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            addresses.Distinct(StringComparer.OrdinalIgnoreCase).ToList()
        );
    }

    // ---- browser integration ------------------------------------------------
    private void RefreshBrowserStatus(string? detail = null)
    {
        // The dot follows the rows the user can see, so a browser registered by
        // an earlier session and a browser toggled on both read as ready.
        var registered = _browserTargets.Any(r => r.ExtensionCapable && r.Enabled);
        BrowserStatusDot.Fill = (Brush)FindResource(registered ? "EmeraldBrush" : "AmberBrush");
        BrowserStatusHeadline.Text = registered
            ? "Native Messaging Host: Registered"
            : "Native Messaging Host: Not Registered";
        var status = PolishStatus(BrowserIntegration.StatusText());
        BrowserStatusText.Text = string.IsNullOrWhiteSpace(detail) ? status : detail + "  ·  " + status;
    }

    // StatusText() is shared with the main-window status line, so the dialog
    // only adjusts presentation: sentence case on the lead clause and an em
    // dash instead of the ASCII separator.
    private static string PolishStatus(string status)
    {
        const string lead = "browser integration:";
        if (status.StartsWith(lead, StringComparison.OrdinalIgnoreCase))
            status = "Browser integration:" + status[lead.Length..];
        return status.Replace(" - ", " — ");
    }

    // Per-protocol combos reuse the working profile list plus a "(No proxy)"
    // entry, so "" means "no override" and never collides with a real name.
    private void RebuildProtocolCombo(ComboBox? combo, string? selectName)
    {
        if (combo is null) return;
        var none = new ProxyProfile { Name = NoProxyName };
        combo.ItemsSource = new[] { none }.Concat(WorkingProfiles).ToList();
        combo.DisplayMemberPath = "Name";
        if (!string.IsNullOrWhiteSpace(selectName))
        {
            combo.SelectedItem = WorkingProfiles.FirstOrDefault(p => string.Equals(p.Name, selectName, StringComparison.Ordinal));
        }
        if (combo.SelectedItem is null) combo.SelectedItem = none;
    }

    private void SelectTag(ComboBox combo, string value)
    {
        foreach (ComboBoxItem item in combo.Items)
        {
            if (value == (string)item.Tag)
            {
                combo.SelectedItem = item;
                return;
            }
        }
        if (combo.SelectedItem is null) combo.SelectedIndex = 0;
    }

    private static ProxyProfile CloneProfile(ProxyProfile p) => new()
    {
        Name = p.Name, Type = p.Type, Address = p.Address,
        Port = p.Port, Username = p.Username, Password = p.Password
    };

    private void RebuildProxyCombo(string? selectName)
    {
        var none = new ProxyProfile { Name = NoProxyName };
        ProxyCombo.ItemsSource = new[] { none }.Concat(WorkingProfiles).ToList();
        ProxyCombo.DisplayMemberPath = "Name";
        if (selectName is { } want)
        {
            ProxyCombo.SelectedItem = WorkingProfiles.FirstOrDefault(p => p.Name == want);
        }
        if (ProxyCombo.SelectedItem is null) ProxyCombo.SelectedIndex = 0;
    }

    private void OnProxyManage(object sender, RoutedEventArgs e)
    {
        var keep = DefaultProxyProfile;
        var dialog = new ProxyProfilesDialog(WorkingProfiles) { Owner = this };
        if (dialog.ShowDialog() != true) return;

        WorkingProfiles = dialog.Profiles;
        RebuildProxyCombo(string.IsNullOrEmpty(keep) ? null : keep);
        var selectedProfile = ProxyCombo.SelectedItem is ProxyProfile profile && profile.Name != NoProxyName;
        ProxyProfileRadio.IsChecked = selectedProfile;
        ProxyNoneRadio.IsChecked = !selectedProfile;
        UpdateProxyEnabled();
    }

    private void OnProxyModeChanged(object sender, RoutedEventArgs e) => UpdateProxyEnabled();

    private void UpdateProxyEnabled()
    {
        if (ProxyCombo is null) return;
        ProxyCombo.IsEnabled = ProxyProfileRadio.IsChecked == true;
    }

    // Options > Proxy/Socks: "Get System..." reads this user's Windows proxy
    // configuration and selects the matching profile for each protocol, so a
    // machine already set up for the network needs no retyping here.
    private void OnGetSystemProxy(object sender, RoutedEventArgs e)
    {
        var system = SystemProxyReader.Read();
        if (system.Enabled)
        {
            var match = WorkingProfiles.FirstOrDefault(p =>
                string.Equals(p.Name, "System", StringComparison.OrdinalIgnoreCase)
                && string.Equals(p.Address, system.Http, StringComparison.OrdinalIgnoreCase));
            if (match is null && !string.IsNullOrWhiteSpace(system.Http))
            {
                var parts = system.Http.Split(':', 2);
                var host = parts.Length > 0 ? parts[0] : "";
                var port = parts.Length > 1 && int.TryParse(parts[1], out var parsed) ? parsed : 8080;
                match = new ProxyProfile
                {
                    Name = "System",
                    Type = ProxyType.HTTP,
                    Address = host,
                    Port = port
                };
                WorkingProfiles.Add(match);
            }
            RebuildProtocolCombo(ProxyHttpCombo, match?.Name);
            RebuildProtocolCombo(ProxyHttpsCombo, match?.Name);
            RebuildProtocolCombo(ProxySocksCombo,
                string.IsNullOrWhiteSpace(system.Socks) ? null : FindProfileAddress(system.Socks));
            if (match is not null)
            {
                RebuildProxyCombo(match.Name);
                ProxyProfileRadio.IsChecked = true;
                ProxyNoneRadio.IsChecked = false;
                UpdateProxyEnabled();
            }
        }
        UseSystemProxyCheck.IsChecked = system.Enabled;
    }

    private string? FindProfileAddress(string address)
    {
        var parts = address.Split(':', 2);
        var found = WorkingProfiles.FirstOrDefault(p =>
            string.Equals(p.Address, parts[0], StringComparison.OrdinalIgnoreCase));
        return found?.Name;
    }

    // Save To: forget the per-category folder memory.
    private void OnResetCategoryDirs(object sender, RoutedEventArgs e)
    {
        _categoryDirOverrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        CategoryDirMemoryCheck.IsChecked = true;
    }

    // Options > Browser Integration: pick a browser executable, then add a row
    // for it. Nothing is registered until Save applies the whole list.
    private void OnAddBrowser(object sender, RoutedEventArgs e)
    {
        var dialog = new AddBrowserDialog { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Result is not { } added) return;
        _browserTargets.Add(new BrowserTargetRow
        {
            Id = "custom:" + added.Name,
            Name = added.Name,
            ExePath = added.ExePath,
            VendorPath = added.VendorPath,
            Chromium = added.Chromium,
            Installed = true,
            IsCustom = true,
            Enabled = true
        });
        BrowserTargetList.ItemsSource = null;
        BrowserTargetList.ItemsSource = _browserTargets;
        BrowserTargetList.Items.Refresh();
    }

    private void OnLoginSelected(object sender, SelectionChangedEventArgs e)
    {
        var has = LoginsList.SelectedItem is not null;
        EditLoginBtn.IsEnabled = has;
        DeleteLoginBtn.IsEnabled = has;
    }

    private void RefreshLogins()
    {
        LoginsList.ItemsSource = null;
        LoginsList.ItemsSource = WorkingLogins;
        OnLoginSelected(LoginsList, null!);
    }

    private void OnNewLogin(object sender, RoutedEventArgs e)
    {
        var dlg = new SiteLoginEditDialog { Owner = this };
        if (dlg.ShowDialog() == true)
        {
            WorkingLogins.Add(dlg.Login);
            RefreshLogins();
        }
    }

    private void OnEditLogin(object sender, RoutedEventArgs e)
    {
        if (LoginsList.SelectedItem is SavedLogin selected)
        {
            var dlg = new SiteLoginEditDialog(selected) { Owner = this };
            if (dlg.ShowDialog() == true)
            {
                selected.HostPattern = dlg.Login.HostPattern;
                selected.Username = dlg.Login.Username;
                selected.Password = dlg.Login.Password;
                RefreshLogins();
            }
        }
    }

    private void OnDeleteLogin(object sender, RoutedEventArgs e)
    {
        if (LoginsList.SelectedItem is SavedLogin dead)
        {
            WorkingLogins.Remove(dead);
            RefreshLogins();
        }
    }

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var folder = new OpenFolderDialog { InitialDirectory = DefaultDirectory };
        if (folder.ShowDialog(this) == true) DirBox.Text = folder.FolderName;
    }

    private void OnSpecialKeys(object sender, RoutedEventArgs e)
    {
        var dialog = new KeysDialog(_forceCaptureKey, _preventCaptureKey) { Owner = this };
        if (dialog.ShowDialog() != true) return;

        _forceCaptureKey = dialog.ForceKey;
        _preventCaptureKey = dialog.PreventKey;
        UpdateSpecialKeysSummary();
    }

    private void OnBrowseTemp(object sender, RoutedEventArgs e)
    {
        var initial = TempDirBox.Text.Trim();
        if (!Path.IsPathFullyQualified(initial) || !Directory.Exists(initial))
            initial = DownloadStorage.DefaultRoot;

        var folder = new OpenFolderDialog { InitialDirectory = initial };
        if (folder.ShowDialog(this) == true)
        {
            TempDirBox.Text = folder.FolderName;
            UpdateTempDirHint();
        }
    }

    private void OnDefaultTemp(object sender, RoutedEventArgs e)
    {
        TempDirBox.Text = "";
        UpdateTempDirHint();
    }

    private void OnTempDirChanged(object sender, TextChangedEventArgs e) => UpdateTempDirHint();

    private void OnDirChanged(object sender, TextChangedEventArgs e) => UpdateCategoryDetails();

    private void OnCategoryChanged(object sender, SelectionChangedEventArgs e) => UpdateCategoryDetails();

    private List<DownloadCategory> CategorySnapshot()
    {
        var builtins = new[] { CategoryTaxonomy.General }
            .Concat(CategoryTaxonomy.All
                .Where(c => CategoryTaxonomy.IsBuiltin(c.Name) && c.Name != CategoryTaxonomy.General.Name))
            .ToList();
        var user = WorkingCategories
            .Where(u => !string.IsNullOrWhiteSpace(u.Name))
            .Select(u => new DownloadCategory(
                u.Name.Trim(),
                string.IsNullOrWhiteSpace(u.SaveDir) ? "" : u.SaveDir.Trim(),
                u.Extensions
                    .Where(e => !string.IsNullOrWhiteSpace(e))
                    .Select(e => e.Trim().TrimStart('.'))
                    .ToArray()));
        return builtins.Concat(user).ToList();
    }

    private void RefreshCategories()
    {
        var previous = CategoryCombo.SelectedItem as string;
        var snapshot = CategorySnapshot();
        var names = snapshot.Select(c => c.Name).ToList();
        CategoryCombo.ItemsSource = names;
        CategoryCombo.SelectedItem = previous is not null && names.Contains(previous)
            ? previous
            : names.FirstOrDefault();

        UpdateCategoryDetails();
    }

    private void UpdateCategoryDetails()
    {
        if (CategoryCombo.SelectedItem is not string name)
        {
            CategoryTypesBox.Text = "";
            CategoryDirBox.Text = "";
            return;
        }

        var category = CategorySnapshot().FirstOrDefault(c => c.Name == name);
        if (category is null) return;

        CategoryTypesBox.Text = category.Extensions.Length == 0
            ? "(all other file types)"
            : string.Join("  ", category.Extensions);

        var root = DirBox.Text.Trim();
        CategoryDirBox.Text = string.IsNullOrWhiteSpace(root)
            ? "(default download folder)"
            : category.ResolveDir(root);
    }

    private void OnCategoriesManage(object sender, RoutedEventArgs e)
    {
        var dialog = new CategoryTreeDialog(WorkingCategories) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        WorkingCategories = dialog.Working;
        RefreshCategories();
    }

    private void OnDefaultFileTypes(object sender, RoutedEventArgs e)
    {
        FileTypesBox.Text = string.Join("   ", CaptureRuleSet.DefaultFileTypes);
    }

    private void OnDefaultExclusions(object sender, RoutedEventArgs e)
    {
        LoadExclusions(new List<string>(), new List<string>());
    }

    private void OnRegisterIntegration(object sender, RoutedEventArgs e)
    {
        try
        {
            // Repair honours the checkboxes: exactly the enabled browsers get a
            // key, everything else has its key removed (never Chrome+Edge blindly).
            var result = BrowserIntegration.RegisterTargets(_settingsTemplate, EnabledBrowserIds);
            var registeredById = BrowserIntegration.Targets(_settingsTemplate)
                .ToDictionary(t => t.Id, t => t.Installed && t.Ready);
            foreach (var row in _browserTargets)
            {
                if (!row.ExtensionCapable) continue;
                if (registeredById.TryGetValue(row.Id, out var registered)) row.Enabled = registered;
            }
            RefreshBrowserStatus(result);
        }
        catch (Exception ex)
        {
            RefreshBrowserStatus("Registration failed: " + ex.Message);
        }
    }

    public static Action? QuickAppearanceHook { get; set; }
    public static Action? QuickToolbarHook { get; set; }

    private void OnResetCurrentSection(object sender, RoutedEventArgs e)
    {
        var defaults = new AppSettings();
        if (GeneralPane.Visibility == Visibility.Visible)
        {
            AutoStartCheck.IsChecked = defaults.AutoStartWithWindows;
            ClipboardCheck.IsChecked = defaults.ClipboardMonitoring;
            if (AutoUpdateCheck is not null) AutoUpdateCheck.IsChecked = defaults.CheckForUpdatesDaily;
        }
        else if (NetworkPane.Visibility == Visibility.Visible)
        {
            ConnsCombo.SelectedItem = defaults.DefaultConnections.ToString();
            MaxBox.Text = defaults.MaxConcurrentDownloads.ToString();
            SpeedBox.Text = defaults.SpeedLimitKbPerSec.ToString();
        }
        else if (DownloadsPane.Visibility == Visibility.Visible)
        {
            DirBox.Text = defaults.DefaultDirectory;
            TempDirBox.Text = defaults.TempDirectory ?? "";
            if (ShowCompleteCheck is not null) ShowCompleteCheck.IsChecked = defaults.ShowDownloadCompleteDialog;
            if (ConfirmDeleteCheck is not null) ConfirmDeleteCheck.IsChecked = defaults.ConfirmDeleteFiles;
            SelectTag(ProgressViewCombo, "minimized");
        }
        else if (TorrentsPane.Visibility == Visibility.Visible)
        {
            _torrentsWorking = new ReaDM.Core.Engine.TorrentSettings();
            LoadTorrentWorking();
            UpdateEngineRestartBarVisibility();
        }
        else if (FileTypesPane.Visibility == Visibility.Visible)
        {
            FileTypesBox.Text = string.Join(" ", defaults.CaptureRules.FileTypes);
        }
    }

    private void OnQuickAppearance(object sender, RoutedEventArgs e)
    {
        Close();
        QuickAppearanceHook?.Invoke();
    }

    private void OnQuickToolbar(object sender, RoutedEventArgs e)
    {
        Close();
        QuickToolbarHook?.Invoke();
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(DefaultDirectory))
        {
            MessageBox.Show(this, Strings.Get("settings-download-folder-required"), Strings.Get("settings"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!string.IsNullOrWhiteSpace(FileTypesBox.Text) && GetCaptureRuleSet().FileTypes.Count == 0)
        {
            MessageBox.Show(this, Strings.Get("settings-file-extension-required"), Strings.Get("settings"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!int.TryParse(MediaMinSizeBox.Text.Trim(), out _))
        {
            MessageBox.Show(this, Strings.Get("settings-media-min-size-invalid"), Strings.Get("settings"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (WorkingCategories
            .GroupBy(c => c.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .Any(g => g.Count() > 1 || CategoryTaxonomy.IsBuiltin(g.Key)))
        {
            MessageBox.Show(this, Strings.Get("settings-category-name-collision"), Strings.Get("settings"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!DownloadStorage.TryCreateConfigured(TempDirectory, out _, out var tempError))
        {
            MessageBox.Show(this, Strings.Format("settings-temp-dir-hint", tempError), Strings.Get("settings"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (ScheduleDailyEnabled &&
            (!TimeSpan.TryParse(ScheduleDailyTime, out var t) ||
             t < TimeSpan.Zero || t >= TimeSpan.FromHours(24)))
        {
            MessageBox.Show(this, Strings.Get("settings-daily-time-invalid"), Strings.Get("settings"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // TASK 0.34 (D-010 / AT-10): in-app malformed-tracker rejection,
        // surfaced inline (CrimsonBrush, UIA-readable, LiveSetting=Assertive)
        // rather than silently stripping/merging invalid lines. Save is
        // refused; the on-disk settings.json is left untouched. '*' is only
        // legal in the excluded trackers list (TASK 0.54 / Feature F13).
        var trackerErrors = ReaDM.Core.Engine.TorrentTrackers.NormalizeBlock(FallbackTrackersBox.Text).Invalid
            .Concat(NormalizeExcludedBlock(ExcludedTrackersBox.Text).Invalid)
            .ToList();
        if (trackerErrors.Count > 0)
        {
            TorrentTrackerErrorLine.Text = "Invalid tracker URL(s) - every line must be an http, https or udp announce URL: "
                + string.Join("; ", trackerErrors.Select(e => e.Length <= 64 ? e : e[..61] + "..."));
            TorrentTrackerErrorLine.Visibility = Visibility.Visible;
            FallbackTrackersBox.Focus();
            return;
        }
        TorrentTrackerErrorLine.Visibility = Visibility.Collapsed;

        var torrents = ReadTorrentWorking();
        var torrentResult = TorrentSettingsValidator.Validate(torrents);
        if (!torrentResult.IsValid)
        {
            MessageBox.Show(this, string.Join("\n", torrentResult.Errors), Strings.Get("torrent-settings"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!ApplyAutoStart()) return;
        DialogResult = true;
    }

    internal void SmokeFill(bool autoStart, bool clipboard, bool? showStart = null, bool? queueOnly = null,
        string? captureTypes = null, string? excludedSites = null, string? excludedAddresses = null,
        int? mediaMinSizeMb = null, bool? mediaAllowTs = null,
        string? quotaWindow = null, string? connectionProfile = null, bool? useSystemProxy = null,
        bool? categoryDirMemory = null, bool? checkUpdatesDaily = null,
        string? forceCaptureKey = null, string? preventCaptureKey = null, string? tempDirectory = null)
    {
        AutoStartCheck.IsChecked = autoStart;
        ClipboardCheck.IsChecked = clipboard;
        if (AutoUpdateCheck is not null && checkUpdatesDaily.HasValue)
            AutoUpdateCheck.IsChecked = checkUpdatesDaily.Value;
        if (showStart.HasValue) ShowStartCheck.IsChecked = showStart.Value;
        if (queueOnly.HasValue) QueueOnlyCheck.IsChecked = queueOnly.Value;
        if (mediaMinSizeMb.HasValue) MediaMinSizeBox.Text = mediaMinSizeMb.Value.ToString();
        if (mediaAllowTs.HasValue) MediaTsCheck.IsChecked = mediaAllowTs.Value;
        if (quotaWindow is not null) SelectTag(QuotaWindowCombo, quotaWindow);
        if (connectionProfile is not null) SelectTag(ConnectionProfileCombo, connectionProfile);
        if (useSystemProxy.HasValue) UseSystemProxyCheck.IsChecked = useSystemProxy.Value;
        if (categoryDirMemory.HasValue) CategoryDirMemoryCheck.IsChecked = categoryDirMemory.Value;
        if (forceCaptureKey is not null || preventCaptureKey is not null)
        {
            (_forceCaptureKey, _preventCaptureKey) = SpecialKeyPolicy.Resolve(
                forceCaptureKey ?? _forceCaptureKey,
                preventCaptureKey ?? _preventCaptureKey);
            UpdateSpecialKeysSummary();
        }
        if (tempDirectory is not null) TempDirBox.Text = tempDirectory;
        if (captureTypes is not null)
        {
            FileTypesBox.Text = string.Join("   ", CaptureRuleSet.ParseTypes(captureTypes));
        }
        if (excludedSites is not null || excludedAddresses is not null)
        {
            var sites = excludedSites is null
                ? _knownSites.ToList()
                : CaptureRuleSet.ParsePatterns(excludedSites);
            var addresses = excludedAddresses is null
                ? _knownAddresses.ToList()
                : CaptureRuleSet.ParsePatterns(excludedAddresses.Replace('|', ' '));
            LoadExclusions(sites, addresses);
        }
    }

    internal bool SmokeCommit() =>
        DownloadStorage.TryCreateConfigured(TempDirectory, out _, out _) && ApplyAutoStart();

    internal void SmokeSetIgnoreModTime(bool value) => IgnoreModTimeCheck.IsChecked = value;

    internal bool IgnoreModTimeVisible => IgnoreModTimeCheck.IsVisible;

    private bool ApplyAutoStart()
    {
        // TASK 0.9 (D-022): an unrelated settings save must never rewrite the
        // Run key. When the preference is unchanged the registry is not
        // touched at all — not written, not repaired, not messaged.
        if (AutoStartWithWindows == _initialAutoStart)
            return true;
        if (StartupRegistration.TrySetEnabled(AutoStartWithWindows, out var error)) return true;
        MessageBox.Show(this, Strings.Format("windows-startup-update-failed", error), Strings.Get("settings"),
            MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }

    private void OnServerExceptionSelected(object sender, SelectionChangedEventArgs e)
    {
        var hasSel = ServerExceptionsList.SelectedItem is not null;
        EditServerExBtn.IsEnabled = hasSel;
        DeleteServerExBtn.IsEnabled = hasSel;
    }

    private void OnNewServerException(object sender, RoutedEventArgs e)
    {
        var dialog = new ServerExceptionEditDialog { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            WorkingServerExceptions.Add(dialog.Exception);
            RefreshServerExceptions();
        }
    }

    private void OnEditServerException(object sender, RoutedEventArgs e)
    {
        if (ServerExceptionsList.SelectedItem is ServerConnectionException selected)
        {
            var dialog = new ServerExceptionEditDialog(selected) { Owner = this };
            if (dialog.ShowDialog() == true)
            {
                selected.ServerPattern = dialog.Exception.ServerPattern;
                selected.Protocol = dialog.Exception.Protocol;
                selected.MaxConnections = dialog.Exception.MaxConnections;
                RefreshServerExceptions();
            }
        }
    }

    private void OnDeleteServerException(object sender, RoutedEventArgs e)
    {
        if (ServerExceptionsList.SelectedItem is ServerConnectionException selected)
        {
            WorkingServerExceptions.Remove(selected);
            RefreshServerExceptions();
        }
    }

    private void RefreshServerExceptions()
    {
        ServerExceptionsList.ItemsSource = null;
        ServerExceptionsList.ItemsSource = WorkingServerExceptions;
        var hasSel = ServerExceptionsList.SelectedItem is not null;
        EditServerExBtn.IsEnabled = hasSel;
        DeleteServerExBtn.IsEnabled = hasSel;
    }

    private void OnSoundSelected(object sender, SelectionChangedEventArgs e)
    {
        var hasSel = SoundsList.SelectedItem is not null;
        BrowseSoundBtn.IsEnabled = hasSel;
        PlaySoundBtn.IsEnabled = hasSel;
        DefaultSoundBtn.IsEnabled = hasSel;
    }

    private void OnBrowseSound(object sender, RoutedEventArgs e)
    {
        if (SoundsList.SelectedItem is not SoundEventRow row) return;
        var dialog = new OpenFileDialog
        {
            Title = $"Select sound file for {row.DisplayName}",
            Filter = "WAV sound files (*.wav)|*.wav|All files (*.*)|*.*",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) == true)
        {
            row.SoundPath = dialog.FileName;
        }
    }

    private void OnPlaySound(object sender, RoutedEventArgs e)
    {
        if (SoundsList.SelectedItem is not SoundEventRow row) return;
        var fallback = row.EventId switch
        {
            "DownloadFailed" => System.Media.SystemSounds.Hand,
            "DownloadStarted" => System.Media.SystemSounds.Question,
            "DownloadPaused" => System.Media.SystemSounds.Beep,
            "DownloadResumed" => System.Media.SystemSounds.Asterisk,
            "QueueStarted" => System.Media.SystemSounds.Exclamation,
            "QueueStopped" => System.Media.SystemSounds.Beep,
            _ => System.Media.SystemSounds.Asterisk
        };
        SoundService.Preview(row.SoundPath, fallback);
    }

    private void OnDefaultSound(object sender, RoutedEventArgs e)
    {
        if (SoundsList.SelectedItem is not SoundEventRow row) return;
        row.SoundPath = "";
    }
}

