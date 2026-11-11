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

    public SettingsDialog(AppSettings settings)
    {
        InitializeComponent();
        _settingsTemplate = settings;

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

    private void ShowSection(int index)
    {
        if (GeneralPane is null) return;
        var panes = new[] { GeneralPane, BrowserPane, FileTypesPane, DownloadsPane, NetworkPane };
        for (var i = 0; i < panes.Length; i++)
        {
            panes[i].Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
        }
        if (index >= 0 && index < panes.Length)
        {
            panes[index].ScrollToTop();
        }
    }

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

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(DefaultDirectory))
        {
            MessageBox.Show(this, "Download folder is required.", "Settings",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!string.IsNullOrWhiteSpace(FileTypesBox.Text) && GetCaptureRuleSet().FileTypes.Count == 0)
        {
            MessageBox.Show(this, "Enter at least one valid file extension (for example: zip exe mp4).", "Settings",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!int.TryParse(MediaMinSizeBox.Text.Trim(), out _))
        {
            MessageBox.Show(this, "Minimum media panel size must be a whole number of megabytes (0-10240).", "Settings",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (WorkingCategories
            .GroupBy(c => c.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .Any(g => g.Count() > 1 || CategoryTaxonomy.IsBuiltin(g.Key)))
        {
            MessageBox.Show(this, "A category collides with a built-in name.", "Settings",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!DownloadStorage.TryCreateConfigured(TempDirectory, out _, out var tempError))
        {
            MessageBox.Show(this, tempError + " Set an absolute path, or leave the field empty to use the default.", "Settings",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (ScheduleDailyEnabled &&
            (!TimeSpan.TryParse(ScheduleDailyTime, out var t) ||
             t < TimeSpan.Zero || t >= TimeSpan.FromHours(24)))
        {
            MessageBox.Show(this, "Daily time must be HH:MM (00:00-23:59).", "Settings",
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
        if (StartupRegistration.TrySetEnabled(AutoStartWithWindows, out var error)) return true;
        MessageBox.Show(this, "Windows startup could not be updated: " + error, "Settings",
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
