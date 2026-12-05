using System.IO;
using System.Windows;
using Gannet.Core.I18n;
using Gannet.Core.Persistence;
using Gannet.Core.Updates;

namespace Gannet.Shell.Views;

/// <summary>
/// WP-M4 / REQ-UX-117: private, opt-in update screen. All verification is
/// delegated to the hardened Core UpdateClient; release notes stay read-only text.
/// </summary>
public sealed partial class UpdateDialog : Window
{
    private readonly IUpdateClient _updates;
    private readonly IAtomicJsonStore _store;
    private readonly ILocalizationService _localization;
    private readonly Uri _manifestUrl;
    private readonly string _stagingRoot;
    private UpdatePolicyState _policy = UpdatePolicyState.Default;
    private UpdateManifest? _manifest;
    private string? _stagedPath;

    public bool AutoCheckEnabled => AutoCheckBox?.IsChecked == true;
    public string Status => StatusText?.Text ?? string.Empty;
    public UpdateManifest? Manifest => _manifest;
    public bool CanDownload => DownloadButton?.IsEnabled == true;
    public bool CanSnooze => SnoozeButton?.IsEnabled == true;
    public bool InstallVisible => InstallButton?.Visibility == Visibility.Visible;

    public UpdateDialog(IUpdateClient updates, IAtomicJsonStore store, ILocalizationService localization,
        SemanticVersion currentVersion, Uri manifestUrl, string? dataRoot = null)
    {
        InitializeComponent();
        _updates = updates;
        _store = store;
        _localization = localization;
        _manifestUrl = manifestUrl;
        _stagingRoot = Path.Combine(string.IsNullOrWhiteSpace(dataRoot)
            ? Path.GetTempPath() : dataRoot, "update-staging");
        CurrentVersionRun.Text = currentVersion.ToString();
        if (localization.IsRightToLeft) FlowDirection = FlowDirection.RightToLeft;
        // Load synchronously off-context: no fire-and-forget continuation may
        // ever touch UI controls from a worker thread.
        ApplyPolicy(_store.LoadAsync<UpdatePolicyState>("update_state.json")
            .ConfigureAwait(false).GetAwaiter().GetResult());
    }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        var loaded = await _store.LoadAsync<UpdatePolicyState>("update_state.json", ct).ConfigureAwait(true);
        ApplyPolicy(loaded);
    }

    private void ApplyPolicy(StoreLoadResult<UpdatePolicyState> loaded)
    {
        if (loaded.Status == StoreLoadStatus.Valid && loaded.Value is not null) _policy = loaded.Value;
        AutoCheckBox.IsChecked = _policy.AutoCheckEnabled;
        if (_policy.SnoozeUntilUtc is { } until && until > DateTimeOffset.UtcNow
            && !string.IsNullOrWhiteSpace(_policy.SnoozedVersion))
            SetStatus($"Updates to {_policy.SnoozedVersion} are snoozed until {until:g}.");
    }

    public async Task CheckNowAsync(CancellationToken ct = default)
    {
        CheckBusyText.Visibility = Visibility.Visible;
        TryAgainButton.Visibility = Visibility.Collapsed;
        try
        {
            var result = await _updates.CheckForUpdatesAsync(_manifestUrl, CurrentVersionRun.Text,
                isManualCheck: true, ct).ConfigureAwait(true);
            _manifest = result.Outcome == UpdateCheckOutcome.UpdateAvailable ? result.Manifest : null;
            AvailablePanel.Visibility = _manifest is null ? Visibility.Collapsed : Visibility.Visible;
            ReleaseNotesBox.Visibility = _manifest is null ? Visibility.Collapsed : Visibility.Visible;
            DownloadButton.IsEnabled = _manifest is not null;
            SnoozeButton.IsEnabled = _manifest is not null;

            switch (result.Outcome)
            {
                case UpdateCheckOutcome.UpToDate:
                    SetStatus("You're using the latest version of Gannet.");
                    break;
                case UpdateCheckOutcome.UpdateAvailable when _manifest is not null:
                    AvailableVersionText.Text = $"Version {_manifest.Version} is available.";
                    ReleaseNotesBox.Text = _manifest.ReleaseNotesMarkdown;
                    SetStatus("A cryptographically signed update is available.");
                    break;
                case UpdateCheckOutcome.Snoozed:
                    SetStatus($"Updates are snoozed until {_policy.SnoozeUntilUtc:g}.");
                    break;
                case UpdateCheckOutcome.Disabled:
                    SetStatus("Automatic update checks are turned off. Use Check Now any time.");
                    break;
                default:
                    var presentation = Services.ShellErrorPresenter.Present(
                        errorCode: result.ErrorCode, localization: _localization);
                    SetStatus(presentation.Message);
                    TryAgainButton.Visibility = Visibility.Visible;
                    break;
            }
        }
        catch (System.Exception ex)
        {
            var presentation = Services.ShellErrorPresenter.Present(exception: ex, localization: _localization);
            SetStatus(presentation.Message);
            TryAgainButton.Visibility = Visibility.Visible;
        }
        finally { CheckBusyText.Visibility = Visibility.Collapsed; }
    }

    public async Task DownloadAsync(CancellationToken ct = default)
    {
        if (_manifest is null) return;
        DownloadButton.IsEnabled = false;
        try
        {
            var installerUri = new Uri(_manifest.InstallerUrl, UriKind.Absolute);
            var result = await _updates.DownloadAndStageUpdateAsync(_manifest, installerUri, _stagingRoot, ct)
                .ConfigureAwait(true);
            if (result.IsSuccess && result.StagedPath is not null)
            {
                _stagedPath = result.StagedPath;
                InstallButton.Visibility = Visibility.Visible;
                SetStatus("The update was verified. Review it, then install when you are ready.");
            }
            else
            {
                var presentation = Services.ShellErrorPresenter.Present(
                    errorCode: result.ErrorCode, localization: _localization, technicalDetails: result.Reason);
                SetStatus(presentation.Message);
                DownloadButton.IsEnabled = true;
                TryAgainButton.Visibility = Visibility.Visible;
            }
        }
        catch (System.Exception ex)
        {
            var presentation = Services.ShellErrorPresenter.Present(exception: ex, localization: _localization);
            SetStatus(presentation.Message);
            DownloadButton.IsEnabled = true;
        }
    }

    public async Task RemindMeLaterAsync(CancellationToken ct = default)
    {
        if (_manifest is not null
            && SemanticVersion.TryParse(_manifest.Version, out var version))
            await _updates.SnoozeUpdateAsync(version, TimeSpan.FromDays(7), ct).ConfigureAwait(true);
        Close();
    }

    private void SetStatus(string message)
    {
        StatusText.Text = message;
        StatusText.Visibility = Visibility.Visible;
    }

    private async void OnCheckNow(object sender, RoutedEventArgs e) => await CheckNowAsync();
    private async void OnDownload(object sender, RoutedEventArgs e) => await DownloadAsync();
    private async void OnRemindMeLater(object sender, RoutedEventArgs e) => await RemindMeLaterAsync();
    private void OnClose(object sender, RoutedEventArgs e) => Close();
    private void OnInstall(object sender, RoutedEventArgs e)
        => SetStatus(_stagedPath is null
            ? "The verified update is no longer available. Please download it again."
            : "The verified update is ready. Close Gannet to complete installation.");

    private async void OnAutoCheckChanged(object sender, RoutedEventArgs e)
    {
        _policy = _policy with { AutoCheckEnabled = AutoCheckEnabled };
        await _store.SaveAsync("update_state.json", "update-state", 1, _policy).ConfigureAwait(true);
    }
}
