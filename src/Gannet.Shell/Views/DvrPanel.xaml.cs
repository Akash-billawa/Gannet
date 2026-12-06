using System;
using System.Threading.Tasks;
using System.Windows;
using Gannet.Core.DvrRecorder;
using Gannet.Core.Engine;

namespace Gannet.Shell.Views;

// TASK 0.93 (F15 / PANEL-DVR): rolling live HLS and live DASH recording.
// USER-INITIATED ONLY. No automatic action on load, no mid-capture variant
// switching, no new muxer/probe/download path. Record starts a rolling session
// on the shipped host (manifest refresh + append); Stop & Save ends it and
// keeps the partial file. A non-live source is refused by the read-only probe.
public partial class DvrPanel : Window
{
    private const string RecordSource = "dvr-record-button";
    private readonly DvrHost? _host;
    private string? _activeId;

    public DvrPanel(DvrHost? host = null)
    {
        InitializeComponent();
        _host = host;

        // No capture starts here — the panel only prepares user intent.
        MasterToggle.IsChecked = _host?.Config.MasterEnabled ?? true;
        // Honest rolling limits, shown VERBATIM from the shipped fact record.
        HonestLimitsText.Text = DvrFacts.HonestLimitsDisclosure;
        VariantHint.Text =
            "Paste an HLS playlist (.m3u8) or a live DASH manifest (.mpd). Variant selection reuses the " +
            "Stream Variant Picker added in 0.91 before recording starts — this panel adds no new picker. " +
            "Rolling capture appends every new segment until Stop & Save.";
        if (_host is not null)
        {
            _host.RollingProgress += OnRollingProgress;
            _host.RollingCompleted += OnRollingCompleted;
        }
        Closed += (_, _) =>
        {
            if (_host is null) return;
            _host.RollingProgress -= OnRollingProgress;
            _host.RollingCompleted -= OnRollingCompleted;
        };
    }

    private void OnRollingProgress(object? sender, long bytes)
        => StatusDisplay.Text = "Recording live " + (_host?.IsDashRecording == true ? "DASH" : "HLS") + " — "
            + FormatBytes(bytes) + " written. Press Stop & Save to finish.";

    private void OnRollingCompleted(object? sender, LiveRecordingResult result)
        => StatusDisplay.Text = "Recording " + result.StopReason + " — "
            + FormatBytes(result.Bytes) + " in " + result.SegmentCount + " segment(s) [" + result.Kind + "]. "
            + (string.IsNullOrEmpty(result.Note) ? "" : result.Note + ". ")
            + "Saved: " + result.TargetPath;

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return bytes + " B";
        if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.0") + " KB";
        if (bytes < 1024L * 1024 * 1024) return (bytes / (1024.0 * 1024)).ToString("0.0") + " MB";
        return (bytes / (1024.0 * 1024 * 1024)).ToString("0.00") + " GB";
    }

    private void OnMasterToggleChanged(object sender, RoutedEventArgs e)
    {
        if (_host is null) return;
        var enabled = MasterToggle.IsChecked == true;
        _host.ApplyConfigNow(_host.Config with { MasterEnabled = enabled });
        StatusDisplay.Text = enabled
            ? "DVR rolling recorder enabled."
            : "DVR recorder disabled — existing default behavior applies.";
    }

    private async void OnRecordStop(object sender, RoutedEventArgs e)
    {
        if (_activeId is not null)
        {
            // Stop & Save: cancel the refresh loop, wait for the last segment,
            // keep the partial file. The recording is never truncated silently.
            var result = _host is not null && _host.IsRecording
                ? await _host.StopRollingAsync(_activeId)
                : _host?.StopCapture(_activeId, DvrFacts.StopUser);
            var recorded = _host?.LastRollingResult;
            StatusDisplay.Text = "Recording stopped (" + (result?.StopReason ?? DvrFacts.StopUser) + ")"
                + (recorded is null ? "." : $": {FormatBytes(recorded.Bytes)} in {recorded.SegmentCount} segment(s) [{recorded.Kind}] — saved to {recorded.TargetPath}")
                + (recorded is null || string.IsNullOrEmpty(recorded.Note) ? "" : ". " + recorded.Note);
            _activeId = null;
            RecordStopButton.Content = "Record live";
            return;
        }

        var url = UrlBox.Text?.Trim() ?? "";
        if (url.Length == 0)
        {
            StatusDisplay.Text = "Enter a live HLS (.m3u8) playlist or DASH (.mpd) manifest URL first.";
            return;
        }
        if (_host is null)
        {
            StatusDisplay.Text = "DVR recorder is unavailable (host not wired).";
            return;
        }

        // Host resolves live classification with ONE read-only fetch when it is
        // not known. Run off the UI thread so the bounded fetch never blocks the
        // window; the request returns null for master off / non-live sources.
        var request = await Task.Run(() => _host.StartCapture(url, "", RecordSource));
        if (request is null)
        {
            // Classify is read-only and makes no further network request. With
            // live unknown here the honest result is not_live / rejected — both
            // mean "no capture started".
            var classification = _host.Service.Classify(url, false);
            StatusDisplay.Text = "Capture refused (" + classification
                + ") — live HLS or DASH only. Static manifests and non-live playlists are refused; see honest limits below.";
            return;
        }

        _activeId = request.DownloadId;
        RecordStopButton.Content = "Stop & Save";

        // Publish on the static UI edge; MainWindow starts the rolling session
        // (live) or the shipped one-shot HLS row path (non-rolling config).
        DvrHost.DvrCaptureRequested?.Invoke(request);
        StatusDisplay.Text = _host.IsRecording
            ? "Recording live " + (_host.IsDashRecording ? "DASH" : "HLS")
                + " — appending new segments. Press Stop & Save to finish."
            : "Capture requested through the shipped segment path.";
    }

    private void OnCaptionClose(object sender, RoutedEventArgs e) => Close();
}
