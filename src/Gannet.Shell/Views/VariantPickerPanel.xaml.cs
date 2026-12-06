using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using Gannet.Core.VariantPicker;

namespace Gannet.Shell.Views;

// TASK 0.91 (F13): pre-download picker and explicit variant switch. User-
// initiated only; no auto-switch. Selecting a different variant on a running
// download is handled by MainWindow as a restart (the stream downloaders cannot
// swap tracks in place).
public partial class VariantPickerPanel : Window
{
    private readonly VariantPickerHost? _host;
    private readonly string _downloadId;
    private readonly VariantEnumeration _enumeration;
    private readonly IReadOnlyList<VariantTrack> _videos;
    private readonly IReadOnlyList<VariantTrack> _audio;
    private readonly IReadOnlyList<VariantTrack> _subtitles;
    private bool _applied;

    public VariantPickerPanel(string downloadId, VariantEnumeration enumeration, VariantPickerHost? host = null)
    {
        InitializeComponent();
        _downloadId = downloadId;
        _enumeration = enumeration;
        _host = host;
        _videos = enumeration.Videos;
        _audio = enumeration.Audio;
        _subtitles = enumeration.Subtitles;

        VideoList.ItemsSource = _videos.Select(v => v.Display).ToList();
        AudioList.ItemsSource = _audio.Select(a => a.Display).ToList();
        SubtitleList.ItemsSource = _subtitles.Select(t => t.Display).ToList();

        VideoEmptyText.Visibility = _videos.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        AudioEmptyText.Visibility = _audio.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SubtitleEmptyText.Visibility = _subtitles.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        // The manifest's own default (or the pipeline default) starts selected;
        // nothing is preselected that the manifest did not report.
        VideoList.SelectedIndex = IndexOfDefault(_videos);
        AudioList.SelectedIndex = IndexOfDefault(_audio);

        AudioExtractionCheck.IsChecked = host?.Config.EnableAudioExtraction ?? false;
        HonestLimitsText.Text = PickerFacts.HonestLimitsDisclosure;
        SelectionText.Text = enumeration.StatusText;
        host?.OnDownloadStart(downloadId, enumeration);
    }

    private static int IndexOfDefault(IReadOnlyList<VariantTrack> tracks)
    {
        if (tracks.Count == 0) return -1;
        for (var i = 0; i < tracks.Count; i++)
            if (tracks[i].IsDefault) return i;
        return -1;
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        var video = Selected(_videos, VideoList.SelectedIndex)?.Id;
        var audio = Selected(_audio, AudioList.SelectedIndex)?.Id;
        var text = Selected(_subtitles, SubtitleList.SelectedIndex)?.Id;
        var selection = _host?.RecordSelection(_downloadId, audio, text, "picker", video);
        _applied = selection is not null;
        SelectionText.Text = selection is null
            ? "no selection"
            : $"video={selection.VideoId} audio={selection.AudioId} text={selection.TextId}";
        DialogResult = true;
        Close();
    }

    private void OnDefault(object sender, RoutedEventArgs e)
    {
        _host?.RecordNoInteraction(_downloadId);
        _applied = true;
        DialogResult = true;
        Close();
    }

    private static VariantTrack? Selected(IReadOnlyList<VariantTrack> tracks, int index)
        => index >= 0 && index < tracks.Count ? tracks[index] : null;

    private void OnCaptionClose(object sender, RoutedEventArgs e) => Close();

    // Closing without choosing applies the existing default pipeline behavior
    // and releases the pre-download hold, so a dismissed picker never parks a
    // row forever.
    protected override void OnClosed(EventArgs e)
    {
        if (!_applied) _host?.RecordNoInteraction(_downloadId);
        base.OnClosed(e);
    }
}
