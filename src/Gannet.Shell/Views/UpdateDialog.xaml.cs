using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Gannet.Core.I18n;
using Gannet.Core.Persistence;
using Gannet.Core.Processes;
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
    private readonly SemanticVersion _currentVersion;
    private readonly Func<int>? _activeDownloadsProvider;
    private readonly Func<Task>? _saveJournalAsync;
    private readonly Action? _closeApplication;
    private readonly List<string> _logLines = new();

    private UpdatePolicyState _policy = UpdatePolicyState.Default;
    private UpdateManifest? _manifest;
    private string? _stagedPath;
    private CancellationTokenSource? _downloadCts;
    private bool _downloading;
    private bool _cancelAndDiscard;
    private bool _allowClose;
    private bool _installing;
    private string? _lastStageText;
    private UpdateDownloadResult? _lastDownloadResult;

    public bool AutoCheckEnabled => AutoCheckBox?.IsChecked == true;
    public string Status => StatusText?.Text ?? string.Empty;
    public UpdateManifest? Manifest => _manifest;
    public bool CanDownload => DownloadButton?.IsEnabled == true;
    public bool CanSnooze => SnoozeButton?.IsEnabled == true;
    public bool InstallVisible => InstallButton?.Visibility == Visibility.Visible;
    public string LastChecked => LastCheckedText?.Text ?? string.Empty;
    public bool IsDownloading => _downloading;
    public string LogText => LogBox?.Text ?? string.Empty;

    public UpdateDialog(IUpdateClient updates, IAtomicJsonStore store, ILocalizationService localization,
        SemanticVersion currentVersion, Uri manifestUrl, string? dataRoot = null,
        SemanticVersion? installedVersion = null, Func<int>? activeDownloadsProvider = null,
        Func<Task>? saveJournalAsync = null, Action? closeApplication = null)
    {
        InitializeComponent();
        _updates = updates;
        _store = store;
        _localization = localization;
        _manifestUrl = manifestUrl;
        _stagingRoot = Path.Combine(string.IsNullOrWhiteSpace(dataRoot)
            ? Path.GetTempPath() : dataRoot, "update-staging");
        _currentVersion = installedVersion ?? currentVersion;
        _activeDownloadsProvider = activeDownloadsProvider;
        _saveJournalAsync = saveJournalAsync;
        _closeApplication = closeApplication;

        CurrentVersionRun.Text = _currentVersion.ToString();
        LogEmptyText.Text = Strings.GetOr("upd-log-empty", "No update activity yet. Run a check to see activity here.");
        if (localization.IsRightToLeft) FlowDirection = FlowDirection.RightToLeft;
        _ = LoadPolicyAsync();
    }

    public Task InitializeAsync(CancellationToken ct = default)
        => ReloadPolicyAsync(updateStatus: true, ct);

    private async Task LoadPolicyAsync()
    {
        try { await ReloadPolicyAsync(updateStatus: true).ConfigureAwait(true); }
        catch { }
    }

    private async Task ReloadPolicyAsync(bool updateStatus, CancellationToken ct = default)
    {
        var loaded = await _store.LoadAsync<UpdatePolicyState>("update_state.json", ct).ConfigureAwait(true);
        ApplyPolicy(loaded, updateStatus);
    }

    private void ApplyPolicy(StoreLoadResult<UpdatePolicyState> loaded, bool updateStatus = true)
    {
        if (loaded.Status == StoreLoadStatus.Valid && loaded.Value is not null) _policy = loaded.Value;
        AutoCheckBox.IsChecked = _policy.AutoCheckEnabled;
        UpdateLastCheckedText();
        if (updateStatus && _policy.SnoozeUntilUtc is { } until && until > DateTimeOffset.UtcNow
            && !string.IsNullOrWhiteSpace(_policy.SnoozedVersion))
            SetStatus(FormatLocalized("upd-status-snoozed-version", "Updates to {0} are snoozed until {1}.",
                _policy.SnoozedVersion, until.ToString("g")));
    }

    private void UpdateLastCheckedText()
    {
        LastCheckedText.Text = _policy.LastCheckedUtc is { } value
            ? FormatLocalized("upd-last-checked-format", "Last checked: {0}", value.ToString("g"))
            : Strings.GetOr("upd-last-checked-never", "Last checked: never");
    }

    private void Log(string message)
    {
        if (LogEmptyText is not null) LogEmptyText.Visibility = Visibility.Collapsed;
        if (LogBox is not null) LogBox.Visibility = Visibility.Visible;
        var line = "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + message;
        _logLines.Add(line);
        if (LogBox is not null)
        {
            LogBox.AppendText(line + Environment.NewLine);
            try { LogBox.ScrollToEnd(); } catch { }
        }
    }

    public async Task CheckNowAsync(CancellationToken ct = default)
    {
        if (_downloading || _installing)
        {
            SetStatus(Strings.GetOr("upd-status-download-in-progress", "An update is already downloading. Check again when it finishes."));
            Log(Strings.GetOr("upd-log-check-skipped-downloading", "Check skipped: an update download is in progress."));
            return;
        }

        var stagedPath = _stagedPath;
        var stagedManifest = _manifest;
        var stagedResult = _lastDownloadResult;
        var wasReady = !string.IsNullOrWhiteSpace(stagedPath)
            && stagedResult?.IsSuccess == true
            && stagedManifest is not null;

        CheckBusyText.Visibility = Visibility.Visible;
        AvailablePanel.Visibility = Visibility.Collapsed;
        ReleaseNotesPanel.Visibility = Visibility.Collapsed;
        DownloadButton.Visibility = Visibility.Collapsed;
        LaterButton.Visibility = Visibility.Collapsed;
        TryAgainButton.Visibility = Visibility.Collapsed;
        OpenReleaseButton.Visibility = Visibility.Collapsed;
        if (!wasReady)
        {
            InstallButton.Visibility = Visibility.Collapsed;
            ReadyPanel.Visibility = Visibility.Collapsed;
        }
        DownloadPanel.Visibility = Visibility.Collapsed;
        VerificationPanel.Visibility = Visibility.Collapsed;
        CheckNowButton.IsEnabled = false;
        TryAgainButton.IsEnabled = false;
        SetStatus(Strings.GetOr("upd-status-checking", "Checking for updates..."));
        Log(Strings.GetOr("upd-log-checking", "Checking signed manifest..."));
        try
        {
            var result = await _updates.CheckForUpdatesAsync(_manifestUrl, _currentVersion.ToString(),
                isManualCheck: true, ct).ConfigureAwait(true);
            _manifest = result.Outcome == UpdateCheckOutcome.UpdateAvailable ? result.Manifest : null;
            AvailablePanel.Visibility = _manifest is null ? Visibility.Collapsed : Visibility.Visible;
            ReleaseNotesPanel.Visibility = _manifest is null ? Visibility.Collapsed : Visibility.Visible;
            DownloadButton.IsEnabled = _manifest is not null;
            SnoozeButton.IsEnabled = _manifest is not null;
            DownloadButton.Visibility = _manifest is null ? Visibility.Collapsed : Visibility.Visible;
            LaterButton.Visibility = _manifest is null ? Visibility.Collapsed : Visibility.Visible;

            switch (result.Outcome)
            {
                case UpdateCheckOutcome.UpToDate:
                    SetStatus(Strings.GetOr("upd-status-up-to-date", "You're using the latest version of Gannet."));
                    Log(Strings.GetOr("upd-log-up-to-date", "Up to date."));
                    break;
                case UpdateCheckOutcome.UpdateAvailable when _manifest is not null:
                    ShowAvailableUpdate(_manifest);
                    break;
                case UpdateCheckOutcome.Snoozed:
                    SetStatus(FormatLocalized("upd-status-snoozed", "Updates are snoozed until {0}.",
                        _policy.SnoozeUntilUtc?.ToString("g") ?? string.Empty));
                    Log(Strings.GetOr("upd-log-snoozed", "Update check snoozed."));
                    break;
                case UpdateCheckOutcome.Disabled:
                    SetStatus(Strings.GetOr("upd-status-disabled", "Automatic update checks are turned off. Use Check Now any time."));
                    Log(Strings.GetOr("upd-log-disabled", "Automatic update checks are disabled."));
                    break;
                default:
                    var presentation = Services.ShellErrorPresenter.Present(
                        errorCode: result.ErrorCode, localization: _localization);
                    SetStatus(StatusForFailure(result.ErrorCode, result.UserMessage));
                    TryAgainButton.Visibility = string.Equals(result.ErrorCode, "ERR_UPDATE_DOWNGRADE_BLOCKED", StringComparison.Ordinal)
                        ? Visibility.Collapsed
                        : Visibility.Visible;
                    OpenReleaseButton.Visibility = Visibility.Visible;
                    var checkDetail = $"{result.ErrorCode ?? Strings.GetOr("upd-error-unknown-code", "unknown")} {result.UserMessage ?? presentation.Message}".Trim();
                    Log(FormatLocalized("upd-log-check-failed", "Update check failed: {0}", checkDetail));
                    break;
            }

            if (!wasReady && result.Outcome == UpdateCheckOutcome.UpdateAvailable && _manifest is not null)
            {
                var candidate = Path.Combine(_stagingRoot, "update-" + _manifest.Version + ".exe");
                if (File.Exists(candidate))
                {
                    try
                    {
                        var diskVerify = await _updates.VerifyStagedInstallerAsync(
                            _manifest, candidate, _stagingRoot, requirePublisherSignature: false, ct).ConfigureAwait(true);
                        if (diskVerify.SizeOk && diskVerify.Sha256Ok)
                        {
                            stagedPath = candidate;
                            stagedManifest = _manifest;
                            stagedResult = new UpdateDownloadResult(true, candidate, null, null,
                                diskVerify, _manifest.InstallerUrl, false, false);
                            wasReady = true;
                            Log(Strings.GetOr("upd-log-staged-found-on-disk", "Found the already-downloaded update on disk; it is ready to install."));
                        }
                        else
                        {
                            Log(Strings.GetOr("upd-log-staged-invalid", "A downloaded update file is present but did not verify; download it again."));
                        }
                    }
                    catch { /* fall through to the normal Available UI */ }
                }
            }

            var superseded = wasReady
                && result.Outcome == UpdateCheckOutcome.UpdateAvailable
                && _manifest is not null
                && stagedManifest is not null
                && !string.Equals(_manifest.Version, stagedManifest.Version, StringComparison.OrdinalIgnoreCase);
            if (wasReady && superseded)
            {
                _stagedPath = null;
                _lastDownloadResult = null;
                InstallButton.Visibility = Visibility.Collapsed;
                ReadyPanel.Visibility = Visibility.Collapsed;
                Log(Strings.GetOr("upd-log-check-superseded", "A newer update superseded the downloaded one."));
            }
            else if (wasReady)
            {
                _manifest = stagedManifest;
                _stagedPath = stagedPath;
                _lastDownloadResult = stagedResult;
                AvailablePanel.Visibility = Visibility.Collapsed;
                ReleaseNotesPanel.Visibility = Visibility.Collapsed;
                DownloadPanel.Visibility = Visibility.Collapsed;
                DownloadButton.Visibility = Visibility.Collapsed;
                LaterButton.Visibility = Visibility.Visible;
                if (stagedResult?.Verification is not null) ShowVerification(stagedResult.Verification);
                ShowReady();
                InstallButton.Visibility = Visibility.Visible;
                OpenReleaseButton.Visibility = Visibility.Collapsed;
                SetStatus(Strings.GetOr("upd-status-installed-verified", "The update was verified. Review it, then install when you are ready."));
                Log(Strings.GetOr("upd-log-check-kept-ready", "Check complete: the downloaded update is still ready to install."));
            }

            await ReloadPolicyAsync(updateStatus: false, ct).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            if (wasReady && stagedResult?.Verification is not null) ShowVerification(stagedResult.Verification);
            var presentation = Services.ShellErrorPresenter.Present(exception: ex, localization: _localization);
            SetStatus(presentation.Message);
            TryAgainButton.Visibility = Visibility.Visible;
            OpenReleaseButton.Visibility = Visibility.Visible;
            Log(FormatLocalized("upd-log-check-failed", "Update check failed: {0}", ex.Message));
        }
        finally
        {
            CheckBusyText.Visibility = Visibility.Collapsed;
            CheckNowButton.IsEnabled = true;
            TryAgainButton.IsEnabled = true;
        }
    }

    // Shared by a manual Check Now and by the startup automatic check, so both
    // render a verified available release identically.
    private void ShowAvailableUpdate(UpdateManifest manifest)
    {
        AvailableVersionText.Text = FormatLocalized("upd-available-version", "Version {0} is available.", manifest.Version);
        ReleaseNotesBox.Text = manifest.ReleaseNotesMarkdown;
        ReleaseDateText.Text = manifest.PublishedUtc.ToString("yyyy-MM-dd");
        if (Uri.TryCreate(manifest.InstallerUrl, UriKind.Absolute, out var installerUri))
        {
            FileNameText.Text = Path.GetFileName(installerUri.AbsolutePath);
            SourceHostText.Text = installerUri.Host;
        }
        else
        {
            FileNameText.Text = manifest.InstallerUrl;
            SourceHostText.Text = string.Empty;
        }
        FileSizeText.Text = FormatLocalized("upd-size-mb", "{0} MB", FormatMb(manifest.InstallerSizeBytes));
        OpenReleaseButton.Visibility = Visibility.Visible;
        SetStatus(Strings.GetOr("upd-status-available", "A cryptographically signed update is available."));
        Log(FormatLocalized("upd-log-available", "Update available: version {0}.", manifest.Version));
    }

    // Startup automatic check (FF-0012): the shell already fetched and verified
    // the signed manifest, so this presents that exact result instead of
    // re-requesting it. A manual Check Now keeps using CheckNowAsync.
    internal async Task PresentAutoCheckResultAsync(UpdateCheckResult result, CancellationToken ct = default)
    {
        if (_downloading || _installing) return;
        if (result.Outcome != UpdateCheckOutcome.UpdateAvailable || result.Manifest is null) return;

        _manifest = result.Manifest;
        CheckBusyText.Visibility = Visibility.Collapsed;
        CheckNowButton.IsEnabled = true;
        TryAgainButton.IsEnabled = true;
        TryAgainButton.Visibility = Visibility.Collapsed;
        DownloadPanel.Visibility = Visibility.Collapsed;
        VerificationPanel.Visibility = Visibility.Collapsed;
        ReadyPanel.Visibility = Visibility.Collapsed;
        InstallButton.Visibility = Visibility.Collapsed;
        AvailablePanel.Visibility = Visibility.Visible;
        ReleaseNotesPanel.Visibility = Visibility.Visible;
        DownloadButton.IsEnabled = true;
        SnoozeButton.IsEnabled = true;
        DownloadButton.Visibility = Visibility.Visible;
        LaterButton.Visibility = Visibility.Visible;

        ShowAvailableUpdate(result.Manifest);
        await ReloadPolicyAsync(updateStatus: false, ct).ConfigureAwait(true);
    }

    public async Task DownloadAsync(CancellationToken ct = default)
    {
        if (_manifest is null || _downloading) return;
        _downloading = true;
        _cancelAndDiscard = false;
        _lastStageText = null;
        _downloadCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        CheckNowButton.IsEnabled = false;
        TryAgainButton.IsEnabled = false;

        DownloadButton.IsEnabled = false;
        TryAgainButton.Visibility = Visibility.Collapsed;
        InstallButton.Visibility = Visibility.Collapsed;
        VerificationPanel.Visibility = Visibility.Collapsed;
        ReadyPanel.Visibility = Visibility.Collapsed;
        DownloadPanel.Visibility = Visibility.Visible;
        AvailablePanel.Visibility = Visibility.Collapsed;
        ReleaseNotesPanel.Visibility = Visibility.Collapsed;
        DownloadButton.Visibility = Visibility.Collapsed;
        LaterButton.Visibility = Visibility.Collapsed;
        BodyScroll.ScrollToEnd();
        ResumeButton.Visibility = Visibility.Collapsed;
        PauseButton.Visibility = Visibility.Visible;
        CancelDownloadButton.Visibility = Visibility.Visible;
        SpeedSeparator.Visibility = Visibility.Visible;
        Progress.IsIndeterminate = true;
        Progress.Value = 0;
        SetStatus(Strings.GetOr("upd-status-downloading", "Downloading update..."));

        var partPath = GetPartPath(_manifest.Version);
        Log(File.Exists(partPath)
            ? FormatLocalized("upd-log-resuming-download", "Resuming download for version {0} from partial file...", _manifest.Version)
            : FormatLocalized("upd-log-starting-download", "Starting download for version {0}...", _manifest.Version));

        var progress = new DispatcherProgress(Dispatcher, OnDownloadProgress);
        UpdateDownloadResult result;
        try
        {
            var installerUri = new Uri(_manifest.InstallerUrl, UriKind.Absolute);
            result = await _updates.DownloadAndStageUpdateAsync(
                    _manifest, installerUri, _stagingRoot, requirePublisherSignature: false,
                    progress, _downloadCts.Token, resume: true)
                .ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            _downloading = false;
            if (_cancelAndDiscard)
            {
                TryDeletePartFile();
                ApplyCancelledAndDiscardedUi();
            }
            else
            {
                SetStatus(Strings.GetOr("upd-status-download-paused", "Download paused/cancelled. Resume when ready - downloaded data is kept."));
                ResumeButton.Visibility = Visibility.Visible;
                PauseButton.Visibility = Visibility.Collapsed;
                DownloadButton.IsEnabled = true;
                Log(Strings.GetOr("upd-log-download-paused", "Download cancelled; partial data kept for resume."));
            }
            return;
        }
        catch (Exception ex)
        {
            _downloading = false;
            Progress.IsIndeterminate = false;
            SetStatus(PlainError(null, ex.Message));
            DownloadButton.IsEnabled = true;
            AvailablePanel.Visibility = Visibility.Visible;
            ReleaseNotesPanel.Visibility = Visibility.Visible;
            DownloadButton.Visibility = Visibility.Visible;
            LaterButton.Visibility = Visibility.Visible;
            TryAgainButton.Visibility = Visibility.Visible;
            OpenReleaseButton.Visibility = Visibility.Visible;
            Log(FormatLocalized("upd-log-download-failed", "Download failed: {0}", ex.Message));
            return;
        }
        finally
        {
            _downloadCts?.Dispose();
            _downloadCts = null;
            _downloading = false;
            CheckNowButton.IsEnabled = true;
            TryAgainButton.IsEnabled = true;
        }

        _lastDownloadResult = result;
        if (result.IsSuccess && result.StagedPath is not null)
        {
            _stagedPath = result.StagedPath;
            Progress.IsIndeterminate = false;
            Progress.Value = 100;
            PauseButton.Visibility = Visibility.Collapsed;
            ResumeButton.Visibility = Visibility.Collapsed;
            ShowVerification(result.Verification);
            ShowReady();
            LaterButton.Visibility = Visibility.Visible;
            BodyScroll.ScrollToEnd();
            CancelDownloadButton.Visibility = Visibility.Collapsed;
            SpeedText.Text = string.Empty;
            TimeLeftText.Text = string.Empty;
            SpeedSeparator.Visibility = Visibility.Collapsed;
            OpenReleaseButton.Visibility = Visibility.Collapsed;
            InstallButton.Visibility = Visibility.Visible;
            SetStatus(Strings.GetOr("upd-status-installed-verified", "The update was verified. Review it, then install when you are ready."));
            Log(Strings.GetOr("upd-log-download-verified", "Download verified and ready to install."));
        }
        else
        {
            if (result.Verification is not null) ShowVerification(result.Verification);
            Progress.IsIndeterminate = false;
            SetStatus(StatusForFailure(result.ErrorCode, result.Reason));
            DownloadButton.IsEnabled = true;
            AvailablePanel.Visibility = Visibility.Visible;
            ReleaseNotesPanel.Visibility = Visibility.Visible;
            DownloadButton.Visibility = Visibility.Visible;
            LaterButton.Visibility = Visibility.Visible;
            TryAgainButton.Visibility = Visibility.Visible;
            OpenReleaseButton.Visibility = Visibility.Visible;
            Log(FormatLocalized("upd-log-download-failed", "Download failed: {0}", $"{result.ErrorCode} {result.Reason}".Trim()));
        }
    }

    private void OnDownloadProgress(UpdateProgress p)
    {
        if (p.TotalBytes is > 0)
        {
            var total = p.TotalBytes.Value;
            var percent = Math.Clamp(p.BytesDownloaded * 100.0 / total, 0, 100);
            var pct = (int)Math.Round(percent);
            Progress.IsIndeterminate = false;
            Progress.Value = percent;
            DownloadedText.Text = FormatLocalized("upd-downloaded-progress", "{0} / {1} MB ({2}%)",
                FormatMb(p.BytesDownloaded), FormatMb(total), pct);
        }
        else
        {
            Progress.IsIndeterminate = true;
            DownloadedText.Text = FormatLocalized("upd-downloaded-unknown-total", "{0} MB downloaded",
                FormatMb(p.BytesDownloaded));
        }

        SpeedText.Text = FormatLocalized("upd-speed-mbps", "{0} MB/s", FormatMb(p.SpeedBytesPerSecond));
        TimeLeftText.Text = p.TimeLeft is { } tl
            ? FormatLocalized("upd-time-left", "Time left: {0}", $"{(int)tl.TotalMinutes:D2}:{tl.Seconds:D2}")
            : string.Empty;

        if (p.Stage == UpdateStage.Verifying)
            SetStatus(Strings.GetOr("upd-status-verifying", "Verifying downloaded installer..."));

        var stageNote = !string.IsNullOrWhiteSpace(p.Message)
            ? $"{p.Stage}: {p.Message}"
            : p.Stage != UpdateStage.Downloading
                ? p.Stage.ToString()
                : null;
        if (stageNote is not null && !string.Equals(stageNote, _lastStageText, StringComparison.Ordinal))
        {
            _lastStageText = stageNote;
            Log(stageNote);
        }
    }

    private void ShowVerification(UpdateVerificationResult? v)
    {
        VerificationPanel.Visibility = Visibility.Visible;
        if (v is null)
        {
            VerifySizeText.Text = Strings.GetOr("upd-verify-size-not-run", "\u2014 File size: not run");
            VerifyShaText.Text = Strings.GetOr("upd-verify-sha256-not-run", "\u2014 SHA-256: not run");
            VerifyManifestText.Text = Strings.GetOr("upd-verify-manifest-signature-not-run", "\u2014 Manifest signature: not run");
            VerifyPublisherText.Text = Strings.GetOr("upd-verify-publisher-signature-not-run", "\u2014 Windows publisher signature: not run");
            return;
        }

        VerifySizeText.Text = (v.SizeOk ? "\u2713 " : "\u2717 ") + Strings.GetOr("upd-verify-size", "File size check");
        VerifyShaText.Text = (v.Sha256Ok ? "\u2713 " : "\u2717 ") + Strings.GetOr("upd-verify-sha256", "SHA-256 hash check");
        VerifyManifestText.Text = (v.ManifestSignatureOk ? "\u2713 " : "\u2717 ") + Strings.GetOr("upd-verify-manifest-signature", "Manifest signature check");
        VerifyPublisherText.Text = v.PublisherSignature switch
        {
            PublisherSignatureStatus.None => Strings.GetOr("upd-publisher-none", "Windows publisher signature: none"),
            PublisherSignatureStatus.Valid => Strings.GetOr("upd-publisher-valid", "Windows publisher signature: valid"),
            _ => string.IsNullOrWhiteSpace(v.PublisherDetail)
                ? "\u2717 " + FormatLocalized("upd-verify-publisher-signature", "Windows publisher signature: {0}", v.PublisherSignature)
                : "\u2717 " + FormatLocalized("upd-verify-publisher-signature-detail", "Windows publisher signature: {0} ({1})", v.PublisherSignature, v.PublisherDetail)
        };
    }

    private void ShowReady()
    {
        ReadyPanel.Visibility = Visibility.Visible;
        var text = Strings.GetOr("upd-ready-summary",
            "Installing closes Gannet, keeps your downloads and settings, then restarts the new version.");
        if (_activeDownloadsProvider is not null)
        {
            var count = Math.Max(0, _activeDownloadsProvider());
            text += " " + FormatLocalized("upd-ready-active-downloads",
                "{0} download(s) are active and will continue after restart.", count);
        }
        ReadyText.Text = text;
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

    private string StatusForFailure(string? errorCode, string? userMessage)
    {
        if (string.Equals(errorCode, "ERR_UPDATE_DOWNGRADE_BLOCKED", StringComparison.Ordinal))
            return Strings.GetOr("upd-status-newer-than-latest", "You're using a newer version than the latest published release.");
        if (!string.IsNullOrWhiteSpace(userMessage))
            return userMessage.Trim() + FormatLocalized("upd-error-code-suffix", " (Error code: {0})", errorCode ?? "unknown");
        return Services.ShellErrorPresenter.Present(errorCode: errorCode, localization: _localization).Message;
    }

    private string GetPartPath(string version)
        => Path.Combine(_stagingRoot, "update-" + version + ".exe.rdmpart");

    private void TryDeletePartFile()
    {
        if (_manifest is null) return;
        try
        {
            var partPath = GetPartPath(_manifest.Version);
            if (File.Exists(partPath)) File.Delete(partPath);
        }
        catch { }
    }

    private void ApplyCancelledAndDiscardedUi()
    {
        DownloadPanel.Visibility = Visibility.Collapsed;
        AvailablePanel.Visibility = Visibility.Visible;
        ReleaseNotesPanel.Visibility = Visibility.Visible;
        DownloadButton.Visibility = Visibility.Visible;
        LaterButton.Visibility = Visibility.Visible;
        ResumeButton.Visibility = Visibility.Collapsed;
        PauseButton.Visibility = Visibility.Visible;
        Progress.IsIndeterminate = false;
        Progress.Value = 0;
        DownloadButton.IsEnabled = _manifest is not null;
        SetStatus(Strings.GetOr("upd-status-download-cancelled", "Download cancelled."));
        Log(Strings.GetOr("upd-log-download-cancelled", "Download cancelled."));
    }

    private static string FormatMb(double bytes)
        => (bytes / (1024.0 * 1024.0)).ToString("0.0");

    private static string FormatLocalized(string key, string fallback, params object?[] args) =>
        Strings.IsReady
            ? Strings.Format(key, args)
            : string.Format(CultureInfo.InvariantCulture, fallback, args);

    private static string PlainError(string? code, string? reason)
    {
        var safeReason = string.IsNullOrWhiteSpace(reason)
            ? Strings.GetOr("upd-error-default-reason", "Something went wrong.")
            : reason;
        var safeCode = string.IsNullOrWhiteSpace(code)
            ? Strings.GetOr("upd-error-unknown-code", "unknown")
            : code;
        return FormatLocalized("upd-plain-error", "{0} (Error code: {1}) Try again, or open the release page.", safeReason, safeCode);
    }

    private async void OnCheckNow(object sender, RoutedEventArgs e) => await CheckNowAsync();
    private async void OnDownload(object sender, RoutedEventArgs e) => await DownloadAsync();
    private async void OnRemindMeLater(object sender, RoutedEventArgs e) => await RemindMeLaterAsync();
    private void OnClose(object sender, RoutedEventArgs e) => Close();
    private void OnPause(object sender, RoutedEventArgs e)
    {
        _cancelAndDiscard = false;
        _downloadCts?.Cancel();
    }
    private void OnResume(object sender, RoutedEventArgs e) => _ = DownloadAsync();

    private void OnCancelDownload(object sender, RoutedEventArgs e)
    {
        _cancelAndDiscard = true;
        _downloadCts?.Cancel();
        TryDeletePartFile();
        if (!_downloading) ApplyCancelledAndDiscardedUi();
    }

    private async void OnInstall(object sender, RoutedEventArgs e)
    {
        if (_installing) return;
        if (_manifest is null || string.IsNullOrWhiteSpace(_stagedPath))
        {
            SetStatus(Strings.GetOr("upd-status-missing-staged", "The verified update is no longer available. Please download it again."));
            TryAgainButton.Visibility = Visibility.Visible;
            return;
        }

        _installing = true;
        SetStatus(Strings.GetOr("upd-status-verifying-before-install", "Verifying installer before install..."));
        Log(Strings.GetOr("upd-log-rechecking-before-install", "Rechecking staged installer before install..."));
        try
        {
            var verify = await _updates.VerifyStagedInstallerAsync(
                _manifest, _stagedPath, _stagingRoot, requirePublisherSignature: false, CancellationToken.None)
                .ConfigureAwait(true);
            ShowVerification(verify);
            if (!(verify.SizeOk && verify.Sha256Ok))
            {
                SetStatus(Strings.GetOr("upd-status-verify-failed-before-install", "Verification failed before install. Nothing was installed."));
                Log(Strings.GetOr("upd-log-preinstall-verify-failed", "Pre-install verification failed."));
                _installing = false;
                return;
            }

            if (_saveJournalAsync is not null)
                await _saveJournalAsync().ConfigureAwait(true);

            SetStatus(Strings.GetOr("upd-status-installing", "Installing... Gannet will close and restart."));
            Log(Strings.GetOr("upd-log-launching-installer", "Launching installer in update mode."));
            Process.Start(SafeChildWorkingDirectory.Apply(new ProcessStartInfo(_stagedPath)
            {
                UseShellExecute = true,
                Arguments = "--update --from-version " + _currentVersion + " --to-version " + _manifest.Version + " --restart" + " --progress-file \"" + Path.Combine(Path.GetTempPath(), "gannet-update-progress.txt") + "\""
            }));

            _allowClose = true;
            if (_closeApplication is not null) _closeApplication();
            else Close();
        }
        catch (Exception ex)
        {
            SetStatus(PlainError(null, ex.Message));
            TryAgainButton.Visibility = Visibility.Visible;
            Log(FormatLocalized("upd-log-install-failed", "Install failed: {0}", ex.Message));
            _installing = false;
        }
    }

    private void OnLater(object sender, RoutedEventArgs e)
    {
        _allowClose = true;
        Close();
    }

    private void OnOpenRelease(object sender, RoutedEventArgs e)
    {
        var url = "https://github.com/Akash-billawa/Gannet/releases/tag/v" + (_manifest?.Version ?? "");
        try
        {
            Process.Start(SafeChildWorkingDirectory.Apply(new ProcessStartInfo(url) { UseShellExecute = true }));
        }
        catch (Exception ex)
        {
            SetStatus(PlainError(null, ex.Message));
            Log(FormatLocalized("upd-log-open-release-failed", "Could not open release page: {0}", ex.Message));
        }
    }

    private void OnCopyLog(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(LogText); } catch { }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_downloading && !_allowClose)
        {
            e.Cancel = true;
            Log(Strings.GetOr("upd-log-hidden-while-downloading",
                "Page hidden while download continues. Reopen Updates to monitor or cancel."));
            Hide();
            return;
        }
        base.OnClosing(e);
    }

    private async void OnAutoCheckChanged(object sender, RoutedEventArgs e)
    {
        var enabled = AutoCheckEnabled;
        _policy = _policy with { AutoCheckEnabled = enabled };
        try
        {
            // Route the write through the shared UpdateClient: it owns the
            // in-memory policy that a later check persists. Writing
            // update_state.json directly here left that copy stale, so the next
            // Check Now reverted the toggle to off.
            await _updates.SetAutoCheckEnabledAsync(enabled).ConfigureAwait(true);
        }
        catch
        {
            // A failed save must not leave the box claiming a persisted choice.
            await ReloadPolicyAsync(updateStatus: false).ConfigureAwait(true);
        }
    }

    private sealed class DispatcherProgress(Dispatcher dispatcher, Action<UpdateProgress> handler)
        : IProgress<UpdateProgress>
    {
        public void Report(UpdateProgress value)
        {
            if (dispatcher.CheckAccess()) handler(value);
            else dispatcher.BeginInvoke(() => handler(value));
        }
    }
}
