using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using ReaDM.Core.Models;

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
    private const string NoProxyName = "(No proxy)";

    public int DefaultConnections =>
        ConnsCombo.SelectedItem is string text && int.TryParse(text, out var c) ? Math.Clamp(c, 1, 32) : 8;

    public int MaxConcurrentDownloads => int.TryParse(MaxBox.Text, out var m) ? Math.Clamp(m, 1, 20) : 3;

    public string DefaultDirectory => DirBox.Text.Trim();

    public bool AutoStartWithWindows => AutoStartCheck.IsChecked == true;

    public bool ClipboardMonitoring => ClipboardCheck.IsChecked == true;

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

    public List<string> WorkingExcludedAddresses { get; private set; } = new();

    public CaptureRuleSet GetCaptureRuleSet() => new()
    {
        FileTypes = CaptureRuleSet.ParseTypes(FileTypesBox.Text),
        ExcludedSites = CaptureRuleSet.ParsePatterns(ExcludedSitesBox.Text),
        ExcludedAddresses = WorkingExcludedAddresses
            .Where(a => !string.IsNullOrWhiteSpace(a))
            .Select(a => a.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList()
    };

    public int SpeedLimitKbPerSec => int.TryParse(SpeedBox.Text, out var s) ? Math.Clamp(s, 0, 100000) : 0;

    public long BytesQuotaPerDay => long.TryParse(QuotaBox.Text, out var q)
        ? Math.Clamp(q, 0, long.MaxValue / (1024L * 1024L)) * (1024L * 1024L)
        : 0;

    public SettingsDialog(AppSettings settings)
    {
        InitializeComponent();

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

        WorkingProfiles = settings.ProxyProfiles.Select(CloneProfile).ToList();
        RebuildProxyCombo(string.IsNullOrWhiteSpace(settings.DefaultProxyProfile) ? null : settings.DefaultProxyProfile);
        var useProfile = !string.IsNullOrWhiteSpace(settings.DefaultProxyProfile) &&
                         WorkingProfiles.Any(p => p.Name == settings.DefaultProxyProfile);
        ProxyProfileRadio.IsChecked = useProfile;
        ProxyNoneRadio.IsChecked = !useProfile;
        UpdateProxyEnabled();

        WorkingLogins = settings.SavedLogins
            .Select(l => new SavedLogin { HostPattern = l.HostPattern, Username = l.Username, Password = l.Password })
            .ToList();
        LoginsList.ItemsSource = WorkingLogins;

        WorkingCategories = settings.CategoryTree
            .Select(c => new UserCategory { Name = c.Name, SaveDir = c.SaveDir, Extensions = c.Extensions.ToList() })
            .ToList();
        RefreshCategories();

        FileTypesBox.Text = string.Join("   ", (settings.CaptureRules?.FileTypes ?? new List<string>())
            .Select(t => "." + t));
        ExcludedSitesBox.Text = string.Join("   ", settings.CaptureRules?.ExcludedSites ?? new List<string>());
        WorkingExcludedAddresses = (settings.CaptureRules?.ExcludedAddresses ?? new List<string>())
            .Where(a => !string.IsNullOrWhiteSpace(a))
            .Select(a => a.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        UpdateExcludedAddressesStatus();

        BrowserStatusText.Text = BrowserIntegration.StatusText();
        ChromeCheck.IsChecked = BrowserIntegration.ChromeDetected();
        EdgeCheck.IsChecked = BrowserIntegration.EdgeDetected();
        TempDirBox.Text = Path.Combine(BrowserIntegration.DataRoot, "journal");

        Tabs.SelectedIndex = 0;
    }

    private static void SelectTag(ComboBox combo, string value)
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
            : string.Join("  ", category.Extensions.Select(e => "." + e));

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
        FileTypesBox.Text = string.Join("   ", CaptureRuleSet.DefaultFileTypes.Select(t => "." + t));
    }

    private void OnDefaultExcludedSites(object sender, RoutedEventArgs e)
    {
        ExcludedSitesBox.Text = "";
    }

    private void OnEditExcludedAddresses(object sender, RoutedEventArgs e)
    {
        var dialog = new AddressExceptionsDialog(WorkingExcludedAddresses) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        WorkingExcludedAddresses = dialog.Patterns;
        UpdateExcludedAddressesStatus();
    }

    private void UpdateExcludedAddressesStatus()
    {
        ExcludedAddressesStatus.Text = WorkingExcludedAddresses.Count == 0
            ? "No excluded addresses."
            : $"{WorkingExcludedAddresses.Count} excluded address pattern(s).";
    }

    private void OnRegisterIntegration(object sender, RoutedEventArgs e)
    {
        try
        {
            var result = BrowserIntegration.RegisterAll();
            BrowserStatusText.Text = result + "\n" + BrowserIntegration.StatusText();
            ChromeCheck.IsChecked = BrowserIntegration.ChromeDetected();
            EdgeCheck.IsChecked = BrowserIntegration.EdgeDetected();
        }
        catch (Exception ex)
        {
            BrowserStatusText.Text = "Registration failed: " + ex.Message;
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

        if (WorkingCategories
            .GroupBy(c => c.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .Any(g => g.Count() > 1 || CategoryTaxonomy.IsBuiltin(g.Key)))
        {
            MessageBox.Show(this, "A category collides with a built-in name.", "Settings",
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
        string? captureTypes = null, string? excludedSites = null, string? excludedAddresses = null)
    {
        AutoStartCheck.IsChecked = autoStart;
        ClipboardCheck.IsChecked = clipboard;
        if (showStart.HasValue) ShowStartCheck.IsChecked = showStart.Value;
        if (queueOnly.HasValue) QueueOnlyCheck.IsChecked = queueOnly.Value;
        if (captureTypes is not null)
        {
            FileTypesBox.Text = string.Join("   ",
                CaptureRuleSet.ParseTypes(captureTypes).Select(t => "." + t));
        }
        if (excludedSites is not null) ExcludedSitesBox.Text = excludedSites;
        if (excludedAddresses is not null)
        {
            WorkingExcludedAddresses = CaptureRuleSet.ParsePatterns(
                excludedAddresses.Replace('|', ' '));
            UpdateExcludedAddressesStatus();
        }
    }

    internal bool SmokeCommit() => ApplyAutoStart();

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
