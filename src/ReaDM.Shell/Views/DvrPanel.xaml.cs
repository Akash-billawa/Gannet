using System.Threading.Tasks;
using System.Windows;
using ReaDM.Core.DvrRecorder;

namespace ReaDM.Shell.Views;

// TASK 0.93 (F15 / PANEL-DVR): pre-capture ONE-SHOT HLS playlist snapshot.
// USER-INITIATED ONLY. No automatic action on load, no mid-capture switching,
// no rolling DVR, no refresh/polling loop, no new muxer/probe/download path.
// The click records one-shot intent through the shipped host, then publishes
// the request on the static UI edge MainWindow consumes to drive the shipped
// AddDownloadAsync HLS path. Stop ends the one-shot capture (user_stop).
public partial class DvrPanel : Window
{
    private const string RecordSource = "dvr-record-button";
    private readonly DvrHost? _host;
    private string? _activeId;

    public DvrPanel(DvrHost? host = null)
    {
        InitializeComponent();
        _host = host;

        // No download starts here — the panel only prepares user intent.
        MasterToggle.IsChecked = _host?.Config.MasterEnabled ?? true;
        // Honest one-shot limits, shown VERBATIM from the shipped fact record.
        HonestLimitsText.Text = DvrFacts.HonestLimitsDisclosure;
        // Pre-capture variant selection reuses the shipped 0.91 picker; this
        // panel only shows an integration hint and adds no new picker.
        VariantHint.Text =
            "Variant selection reuses the Stream Variant Picker added in 0.91 before the download is added — " +
            "this panel adds no new picker. Capture covers only the finite segment list present when you start.";
    }

    private void OnMasterToggleChanged(object sender, RoutedEventArgs e)
    {
        if (_host is null) return;
        var enabled = MasterToggle.IsChecked == true;
        _host.ApplyConfigNow(_host.Config with { MasterEnabled = enabled });
        StatusDisplay.Text = enabled
            ? "DVR snapshot recorder enabled."
            : "DVR snapshot recorder disabled — existing default behavior applies.";
    }

    private async void OnRecordStop(object sender, RoutedEventArgs e)
    {
        if (_activeId is not null)
        {
            // Stop is a change-only event on the ACTIVE one-shot capture.
            var result = _host?.StopCapture(_activeId, DvrFacts.StopUser);
            StatusDisplay.Text = "Capture stopped (" + (result?.StopReason ?? DvrFacts.StopUser)
                + "). Snapshot exhaustion is never reported as a stream end.";
            _activeId = null;
            RecordStopButton.Content = "Record snapshot";
            return;
        }

        var url = UrlBox.Text?.Trim() ?? "";
        if (url.Length == 0)
        {
            StatusDisplay.Text = "Enter a live HLS (.m3u8) playlist URL first.";
            return;
        }
        if (_host is null)
        {
            StatusDisplay.Text = "DVR snapshot recorder is unavailable (host not wired).";
            return;
        }

        // Host resolves live classification with ONE read-only fetch when it is
        // not known. Run off the UI thread so the bounded fetch never blocks the
        // window; the request returns null for master off / DASH / non-live HLS.
        var request = await Task.Run(() => _host.StartCapture(url, "", RecordSource));
        if (request is null)
        {
            // Classify is read-only and makes no further network request. With
            // live unknown here the honest result is not_live / dash_live_cannot
            // / rejected — all three mean "no capture started".
            var classification = _host.Service.Classify(url, false);
            StatusDisplay.Text = "Capture refused (" + classification
                + ") — live HLS only. Live DASH and non-live playlists are refused; see honest limits below.";
            return;
        }

        _activeId = request.DownloadId;
        RecordStopButton.Content = "Stop";
        StatusDisplay.Text = "One-shot snapshot requested — download queued via the shipped HLS path.";

        // Publish on the static UI edge; MainWindow builds the existing HLS
        // stream state and calls the shipped AddDownloadAsync.
        DvrHost.DvrCaptureRequested?.Invoke(request);
    }
}
