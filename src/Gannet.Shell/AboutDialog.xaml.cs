using System.Diagnostics;
using System.Windows;
using Gannet.Core.Engine;

namespace Gannet.Shell;

// Frameless Obsidian About modal. Replaces the OS MessageBox so the app keeps
// one palette and one type scale even for the smallest informational surface.
// Also hosts the opt-in update check (FF-0012): no network call happens unless
// the user presses the button, an empty feed URL is reported as "not
// configured", and a newer release only ever adds a status line and a link.
public partial class AboutDialog : Window
{
    private readonly AppSettings _settings;
    private string _currentVersion = "1.0.0";
    private UpdateCheckResult? _lastResult;

    public AboutDialog(AppSettings settings)
    {
        _settings = settings;
        InitializeComponent();
        var version = typeof(App).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
        _currentVersion = version;
        VersionText.Text = "v" + version;
        if (string.IsNullOrWhiteSpace(_settings.UpdateFeedUrl))
        {
            UpdateStatusText.Text =
                "Online update checks are unavailable until a release feed is configured. You can still view the bundled changelog.";
        }
        else
        {
            UpdateStatusText.Text = "Update checks are optional - press Check for updates when you want to look.";
        }
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnOk(object sender, RoutedEventArgs e) => Close();

    // "A newer version is available: vX.Y.Z (you're on vA.B.C)" plus a short
    // notes preview so the user sees what changed without a second dialog.
    private string BuildAvailableText(UpdateCheckResult result)
    {
        var head = $"A newer version is available: v{result.Version}. You're on v{_currentVersion}.";
        var notes = result.Notes?.Trim();
        if (string.IsNullOrWhiteSpace(notes)) return head;
        var single = notes.ReplaceLineEndings(" ");
        const int limit = 140;
        if (single.Length > limit)
        {
            single = single[..limit].TrimEnd() + "...";
        }
        return head + " " + single;
    }

    private void OnViewChangelog(object sender, RoutedEventArgs e)
    {
        new ChangelogDigest { Owner = this }.ShowDialog();
    }

    // Fully manual: the only way anything here touches the network. The button
    // is disabled while in flight so a double-click cannot start two checks,
    // and failures land in the status line rather than a modal.
    private async void OnCheckUpdates(object sender, RoutedEventArgs e)
    {
        CheckUpdatesButton.IsEnabled = false;
        try
        {
            await RunCheckAsync();
        }
        finally
        {
            CheckUpdatesButton.IsEnabled = true;
        }
    }

    // The check itself, awaitable so the smoke harness can drive the exact
    // production path deterministically instead of polling the status line.
    internal async Task RunCheckAsync()
    {
        UpdateStatusText.Text = "Checking for updates...";
        try
        {
            _lastResult = await UpdateChecker.CheckAsync(
                _settings.UpdateFeedUrl, _currentVersion);
            switch (_lastResult.Kind)
            {
                case UpdateCheckKind.NotConfigured:
                    UpdateStatusText.Text =
                        "Online update checks are unavailable until a release feed is configured. You can still view the bundled changelog.";
                    OpenDownloadButton.Visibility = Visibility.Collapsed;
                    break;
                case UpdateCheckKind.Available:
                    UpdateStatusText.Text = BuildAvailableText(_lastResult);
                    OpenDownloadButton.Visibility = Visibility.Visible;
                    break;
                case UpdateCheckKind.UpToDate:
                    UpdateStatusText.Text = $"You're on the latest version (v{_currentVersion}).";
                    OpenDownloadButton.Visibility = Visibility.Collapsed;
                    break;
                default:
                    UpdateStatusText.Text = "Couldn't check for updates: " + _lastResult.Error;
                    OpenDownloadButton.Visibility = Visibility.Collapsed;
                    break;
            }
        }
        catch (Exception ex)
        {
            UpdateStatusText.Text = "Couldn't check for updates: " + ex.Message;
        }
    }

    // Only ever reached when the status line says a newer version exists; the
    // browser opens the release page, nothing is downloaded from inside Gannet.
    private void OnOpenDownload(object sender, RoutedEventArgs e)
    {
        var url = _lastResult?.Url;
        if (string.IsNullOrWhiteSpace(url)) return;
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            UpdateStatusText.Text = "Couldn't open the download page: " + ex.Message;
        }
    }
}
