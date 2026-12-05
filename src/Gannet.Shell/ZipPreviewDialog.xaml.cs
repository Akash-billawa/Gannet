using System.Windows;
using Gannet.Core.Engine;

namespace Gannet.Shell;

// Archive preview entries: name, uncompressed/packed sizes and the stored
// timestamp. Read-only, populated from the engine's range-fetched metadata
// (a ZIP central directory, or the header blocks at the start of a TAR/OVA).
public partial class ZipPreviewDialog : Window
{
    internal sealed record ZipRow(string Name, string Size, string Packed, string Modified);

    public ZipPreviewDialog(string fileName, ZipPreviewResult result)
        : this($"ZIP preview - {fileName}",
            $"{fileName} - {result.TotalEntries:N0} entries, {Human(result.Entries.Where(e => !e.IsDirectory).Sum(e => e.UncompressedSize))} unpacked" +
            (result.Entries.Count < result.TotalEntries
                ? $" (showing first {result.Entries.Count:N0})" : ""),
            result.Entries.Select(e => new ZipRow(e.Name, Human(e.UncompressedSize), Human(e.CompressedSize),
                e.Modified?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? "--")),
            "Only the archive's central directory was read; no file data has been downloaded.")
    {
    }

    public ZipPreviewDialog(string fileName, TarPreviewResult result)
        : this($"TAR preview - {fileName}",
            $"{fileName} - {result.TotalEntries:N0} entries listed, {Human(result.Entries.Sum(e => e.Size))} unpacked" +
            (result.Truncated ? " (archive continues past the preview window)" : ""),
            result.Entries.Select(e => new ZipRow(e.Name, Human(e.Size), Human(e.Size),
                e.Modified?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? "--")),
            "Only the entry headers at the start of the archive were read; the contents were not downloaded.")
    {
    }

    private ZipPreviewDialog(string title, string header, IEnumerable<ZipRow> rows, string note)
    {
        InitializeComponent();
        Title = title;
        HeaderText.Text = header;
        NoteText.Text = note;
        Grid.ItemsSource = rows.ToList();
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
