using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using Gannet.Core.Categories;
using Gannet.Core.I18n;
using Gannet.Core.Security;
using Gannet.Core.MediaCapture;

namespace Gannet.Shell.Views;

/// <summary>
/// WP-M4 / REQ-UX-113: honest, non-DRM-bypassing video capture screen. Every
/// stream decision is delegated to the hardened Core coordinator.
/// </summary>
public sealed partial class VideoCaptureDialog : Window
{
    private readonly IMediaCaptureCoordinator _media;
    private readonly ICategoryMatcher _categories;
    private readonly CultureFormattingService _formatting;
    private readonly ILocalizationService _localization;
    private CancellationTokenSource? _cts;
    private MediaInspectionResult? _inspection;

    public ObservableCollection<MediaQualityOption> Qualities { get; } = new();

    public bool IsDrmProtected => _inspection?.DrmProtected == true;
    public bool IsBusy { get; private set; }
    public bool CanDownload => DownloadButton?.IsEnabled == true;
    public string Status => StatusText?.Text ?? string.Empty;
    public MediaQualityOption? SelectedQuality => QualityList?.SelectedItem as MediaQualityOption;
    public string Url => UrlBox?.Text ?? string.Empty;
    public string Destination => DestinationBox?.Text ?? string.Empty;

    public VideoCaptureDialog(IMediaCaptureCoordinator media, ICategoryMatcher categories,
        CultureFormattingService formatting, ILocalizationService localization,
        string? prefilledUrl = null, string? dataRoot = null)
    {
        InitializeComponent();
        _media = media;
        _categories = categories;
        _formatting = formatting;
        _localization = localization;
        QualityList.ItemsSource = Qualities;
        if (!string.IsNullOrWhiteSpace(prefilledUrl)) UrlBox.Text = prefilledUrl;
        DestinationBox.Text = string.IsNullOrWhiteSpace(dataRoot)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Videos")
            : _categories.BuildSafeFolder("Video", dataRoot);
        if (localization.IsRightToLeft) FlowDirection = FlowDirection.RightToLeft;
    }

    public async Task InspectAsync(CancellationToken ct = default)
    {
        if (IsBusy) return;
        if (!Uri.TryCreate(Url, UriKind.Absolute, out var uri))
        {
            ShowStatus("Enter a valid video link to continue.");
            TryAgainButton.Visibility = Visibility.Visible;
            return;
        }
        IsBusy = true;
        BusyText.Visibility = Visibility.Visible;
        DownloadButton.IsEnabled = false;
        TryAgainButton.Visibility = Visibility.Collapsed;
        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            var result = await _media.InspectAsync(uri, UrlSourceKind.BrowserCaptured, _cts.Token)
                .ConfigureAwait(true);
            _inspection = result;
            Qualities.Clear();
            if (result.DrmProtected)
            {
                DrmText.Text = result.UserMessage ?? DrmDetectionPolicy.RefusalMessage(result.DrmScheme);
                DrmBanner.Visibility = Visibility.Visible;
                ShowStatus("Protected video — nothing was downloaded.");
                return;
            }
            DrmBanner.Visibility = Visibility.Collapsed;
            if (!result.IsSuccess)
            {
                ShowStatus(result.UserMessage ?? "The video could not be checked. Please try again.");
                TryAgainButton.Visibility = Visibility.Visible;
                return;
            }
            foreach (var q in result.Qualities) Qualities.Add(q);
            if (Qualities.Count > 0)
            {
                QualityList.SelectedIndex = 0;
                DownloadButton.IsEnabled = true;
                ShowStatus($"{Qualities.Count} quality option(s) available.");
            }
            else ShowStatus("No downloadable video qualities were found.");
        }
        catch (OperationCanceledException) { ShowStatus("The check was canceled."); }
        catch (Exception ex)
        {
            var presentation = Services.ShellErrorPresenter.Present(exception: ex, localization: _localization);
            ShowStatus(presentation.Message);
            TryAgainButton.Visibility = Visibility.Visible;
        }
        finally
        {
            IsBusy = false;
            BusyText.Visibility = Visibility.Collapsed;
        }
    }

    public async Task DownloadAsync(CancellationToken ct = default)
    {
        if (SelectedQuality is null || IsDrmProtected || IsBusy) return;
        if (!Uri.TryCreate(Url, UriKind.Absolute, out var source)) return;
        IsBusy = true;
        DownloadButton.IsEnabled = false;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            var name = _categories.Match(Path.GetFileName(source.AbsolutePath)).CategoryName;
            var fileName = SanitizeFileName(_inspection?.SanitizedFileName ?? Path.GetFileName(source.AbsolutePath));
            Directory.CreateDirectory(Destination);
            var request = new MediaDownloadRequest(source, Guid.NewGuid(), Destination, fileName, SelectedQuality);
            var result = await _media.DownloadAsync(request,
                new Progress<MediaProgressEvent>(p => Progress.Value = p.TotalBytes is > 0
                    ? Math.Clamp(100.0 * p.BytesDownloaded / p.TotalBytes.Value, 0, 100) : 0),
                linked.Token).ConfigureAwait(true);
            if (result.IsSuccess)
                ShowStatus($"Saved {Path.GetFileName(result.FinalFilePath)} " +
                           $"({_formatting.FormatBytes(result.BytesDownloaded)}).");
            else
            {
                ShowStatus(result.UserMessage ?? "The video could not be downloaded.");
                TryAgainButton.Visibility = Visibility.Visible;
            }
        }
        catch (OperationCanceledException) { ShowStatus("The download was canceled."); }
        catch (Exception ex)
        {
            var presentation = Services.ShellErrorPresenter.Present(exception: ex, localization: _localization);
            ShowStatus(presentation.Message);
        }
        finally { IsBusy = false; }
    }

    public void Cancel()
    {
        _cts?.Cancel();
        Close();
    }

    private static string SanitizeFileName(string? name)
    {
        var safe = new Gannet.Core.Security.FilenameSanitizer().Sanitize(name).SafeFileName;
        return string.IsNullOrWhiteSpace(safe) ? "video.mp4" : safe;
    }

    private void ShowStatus(string message)
    {
        StatusText.Text = message;
        StatusText.Visibility = Visibility.Visible;
    }

    private async void OnInspect(object sender, RoutedEventArgs e) => await InspectAsync();
    private async void OnDownload(object sender, RoutedEventArgs e) => await DownloadAsync();
    private void OnCancel(object sender, RoutedEventArgs e) => Cancel();
    private void OnQualityChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        => DownloadButton.IsEnabled = SelectedQuality is not null && !IsDrmProtected && !IsBusy;

    private void OnChooseFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { InitialDirectory = Destination };
        if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
            DestinationBox.Text = dialog.FolderName;
    }
}
