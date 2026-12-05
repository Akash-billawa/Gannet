using System.Windows;
using Gannet.Core.Engine;

namespace Gannet.Shell;

// Read-only .torrent contents: the file list comes from the metadata's info
// dictionary. There is no torrent engine behind this dialog; nothing is
// fetched beyond the .torrent file itself.
public partial class TorrentPreviewDialog : Window
{
    internal sealed record TorrentRow(string Path, string Size);

    public TorrentPreviewDialog(string fileName, TorrentPreviewResult result)
    {
        InitializeComponent();
        Title = $"Torrent contents - {fileName}";
        var kind = result.MultiFile ? $"{result.Files.Count:N0} files" : "1 file";
        HeaderText.Text = $"{result.Name} - {kind}, {Human(result.TotalSize)} total";
        MetaText.Text = BuildMeta(result);
        MetaText.Visibility = MetaText.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        Grid.ItemsSource = result.Files
            .Select(file => new TorrentRow(file.Path, Human(file.Length)))
            .ToList();
        Loaded += (_, _) => Grid.Focus();
    }

    private static string BuildMeta(TorrentPreviewResult result)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(result.CreatedBy)) parts.Add($"Created by {result.CreatedBy}");
        if (result.CreationDate is { } created) parts.Add(created.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
        if (!string.IsNullOrWhiteSpace(result.Comment)) parts.Add(result.Comment);
        if (!string.IsNullOrWhiteSpace(result.Announce)) parts.Add($"Tracker: {result.Announce}");
        return string.Join(" \u00b7 ", parts);
    }

    private static string Human(long bytes) => bytes switch
    {
        >= 1024L * 1024 * 1024 => $"{bytes / (1024d * 1024 * 1024):F1} GB",
        >= 1024L * 1024 => $"{bytes / (1024d * 1024):F1} MB",
        >= 1024 => $"{bytes / 1024d:F1} KB",
        _ => $"{bytes} B"
    };

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
