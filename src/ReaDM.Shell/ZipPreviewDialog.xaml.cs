using System.Windows;
using ReaDM.Core.Engine;

namespace ReaDM.Shell;

// ZIP preview entries: name, uncompressed/packed sizes and the DOS timestamp.
// Read-only, populated from the engine's range-fetched central directory.
public partial class ZipPreviewDialog : Window
{
    internal sealed record ZipRow(string Name, string Size, string Packed, string Modified);

    public ZipPreviewDialog(string fileName, ZipPreviewResult result)
    {
        InitializeComponent();
        Title = $"ZIP preview - {fileName}";
        var totalUnpacked = result.Entries.Where(e => !e.IsDirectory).Sum(e => e.UncompressedSize);
        HeaderText.Text = $"{fileName} - {result.TotalEntries:N0} entries, {Human(totalUnpacked)} unpacked" +
                          (result.Entries.Count < result.TotalEntries
                              ? $" (showing first {result.Entries.Count:N0})" : "");
        Grid.ItemsSource = result.Entries
            .Select(e => new ZipRow(e.Name, Human(e.UncompressedSize), Human(e.CompressedSize),
                e.Modified?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? "--"))
            .ToList();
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
