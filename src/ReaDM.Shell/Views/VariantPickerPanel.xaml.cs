using System.Linq;
using System.Windows;
using ReaDM.Core.VariantPicker;

namespace ReaDM.Shell.Views;

// TASK 0.91 (F13): pre-download picker. User-initiated only; no auto-switch,
// no mid-download switching, no pipeline mutation.
public partial class VariantPickerPanel : Window
{
    private readonly VariantPickerHost? _host;
    private readonly string _downloadId;
    private readonly VariantEnumeration _enumeration;

    public VariantPickerPanel(string downloadId, VariantEnumeration enumeration, VariantPickerHost? host = null)
    {
        InitializeComponent();
        _downloadId = downloadId;
        _enumeration = enumeration;
        _host = host;
        AudioList.ItemsSource = enumeration.Audio.Select(a => a.Id).ToList();
        SubtitleList.ItemsSource = enumeration.Subtitles.Select(t => t.Id).ToList();
        AudioEmptyText.Visibility = enumeration.Audio.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SubtitleEmptyText.Visibility = enumeration.Subtitles.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (enumeration.Audio.Count > 0) AudioList.SelectedIndex = 0;
        AudioExtractionCheck.IsChecked = host?.Config.EnableAudioExtraction ?? false;
        HonestLimitsText.Text = PickerFacts.HonestLimitsDisclosure;
        host?.OnDownloadStart(downloadId, enumeration);
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        var audio = AudioList.SelectedItem?.ToString();
        var text = SubtitleList.SelectedItem?.ToString();
        var selection = _host?.RecordSelection(_downloadId, audio, text, "picker");
        SelectionText.Text = selection is null ? "no selection" : $"audio={selection.AudioId} text={selection.TextId}";
        DialogResult = true;
        Close();
    }

    private void OnDefault(object sender, RoutedEventArgs e)
    {
        _host?.RecordNoInteraction(_downloadId);
        DialogResult = true;
        Close();
    }
}
