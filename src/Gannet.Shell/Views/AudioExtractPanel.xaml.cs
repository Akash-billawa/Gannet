using System.Windows;
using System.Windows.Controls;
using Gannet.Core.AudioExtract;

namespace Gannet.Shell.Views;

// TASK 0.92 (F14): pre-download direct-audio quick action. USER-INITIATED ONLY.
// No automatic action on load, no mid-download switching, no new muxer/probe or
// download path. The click records intent + format attribution through the
// shipped host, then publishes the request on the static UI edge that
// MainWindow consumes to drive the shipped AddDownloadAsync audio path.
public partial class AudioExtractPanel : Window
{
    private const string QuickActionSource = "audio-quick-action-button";
    private readonly AudioExtractHost? _host;

    public AudioExtractPanel(AudioExtractHost? host = null)
    {
        InitializeComponent();
        _host = host;

        // No download starts here — the panel only prepares state.
        MasterToggle.IsChecked = _host?.Config.MasterEnabled ?? true;
        Mp3Option.IsEnabled = _host?.Service.IsFormatAvailable(AudioFormat.MP3) ?? false;
        HonestLimitsText.Text = AudioFacts.HonestLimitsDisclosure;
    }

    private void OnMasterToggleChanged(object sender, RoutedEventArgs e)
    {
        if (_host is null) return;
        var enabled = MasterToggle.IsChecked == true;
        _host.ApplyConfigNow(_host.Config with { MasterEnabled = enabled });
        StatusDisplay.Text = enabled
            ? "Audio quick action enabled."
            : "Audio quick action disabled — existing default behavior applies.";
    }

    private void OnQuickAction(object sender, RoutedEventArgs e)
    {
        var url = UrlBox.Text?.Trim() ?? "";
        if (url.Length == 0)
        {
            StatusDisplay.Text = "Enter a DASH or HLS stream URL first.";
            return;
        }
        if (_host is null)
        {
            StatusDisplay.Text = "Audio extraction is unavailable (host not wired).";
            return;
        }

        var format = FormatSelector.SelectedItem == Mp3Option ? AudioFormat.MP3 : AudioFormat.M4A;

        // Invoke records the user-initiated intent (journal audio.extraction_invoked)
        // and returns null when master off / config invalid / format unavailable.
        var request = _host.Invoke(url, format, QuickActionSource);
        if (request is null)
        {
            StatusDisplay.Text = "Quick action unavailable — master off, invalid config, or format not available.";
            return;
        }

        // Format attribution (journal audio.format_selected). The shipped state
        // (target extension) is reused, no new per-download schema.
        _host.RecordSelection(request.DownloadId, request.Url, format, QuickActionSource);

        StatusDisplay.Text = $"Requested {format} ({AudioFacts.ExtensionFor(format)}) extraction — download queued.";

        // Publish on the static UI edge; MainWindow builds the existing
        // audio-only state and calls the shipped AddDownloadAsync.
        AudioExtractHost.AudioExtractRequested?.Invoke(request);
        Close();
    }

    private void OnCaptionClose(object sender, RoutedEventArgs e) => Close();
}
