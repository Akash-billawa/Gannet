using System.Windows;
using System.Windows.Controls;

namespace Gannet.Shell;

// TASK 0.55 (Feature F14 / B8): the orphaned .aria2 control files tool.
// The dialog only lists what the Core scanner returned and deletes exactly
// those paths that end with .aria2 - it never re-resolves rows and never
// touches a payload. A zero-result scan disables the confirm button.
public sealed partial class OrphanControlFilesDialog : Window
{
    private IReadOnlyList<Gannet.Core.Engine.OrphanedControlFileEntry> _entries =
        Array.Empty<Gannet.Core.Engine.OrphanedControlFileEntry>();

    public OrphanControlFilesDialog()
    {
        InitializeComponent();
        // TASK 0.37 (AT-13)-style deterministic UIA handle.
        System.Windows.Automation.AutomationProperties.SetAutomationId(this, "OrphanControlFilesDialog");
        System.Windows.Automation.AutomationProperties.SetName(this, "Orphaned .aria2 control files");
    }

    /// <summary>Number of listed orphan files actually deleted by this dialog.</summary>
    public int DeletedCount { get; private set; }

    public void SetOrphans(IReadOnlyList<Gannet.Core.Engine.OrphanedControlFileEntry> orphans)
    {
        _entries = orphans ?? Array.Empty<Gannet.Core.Engine.OrphanedControlFileEntry>();
        var totalBytes = _entries.Sum(e => e.SizeBytes);
        OrphanControlFilesSummaryText.Text =
            $"Found {_entries.Count} orphaned .aria2 control file(s) ({totalBytes:N0} bytes) with no matching download row.";

        var lines = _entries
            .Select(e => $"{e.Path}  ({FormatSize(e.SizeBytes)})")
            .ToList();
        OrphanControlFilesList.ItemsSource = lines;
        OrphanControlFilesConfirmDeleteButton.IsEnabled = _entries.Count > 0;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => OrphanControlFilesList.Focus();

    private void OnConfirmDelete(object sender, RoutedEventArgs e)
    {
        var deleted = 0;
        foreach (var entry in _entries)
        {
            // Safety guard re-check at delete time: only .aria2 paths, only the listed ones.
            if (!Gannet.Core.Engine.OrphanedAria2Scanner.IsAria2Path(entry.Path)) continue;
            if (Gannet.Core.Engine.Aria2RowCleanup.TryDeleteFile(entry.Path)) deleted++;
        }
        try { DownloadStore.Audit(Gannet.Core.Engine.RowDeleteAudit.OrphanAria2Cleanup(deleted)); }
        catch { /* best effort - the deletion itself already happened */ }
        DeletedCount = deleted;

        // The caller (Settings) writes the deterministic audit line exactly once.
        DialogResult = true;
        Close();
    }

    private static string FormatSize(long bytes)
    {
        if (bytes >= 1024 * 1024) return $"{bytes / (1024.0 * 1024.0):0.0} MB";
        if (bytes >= 1024) return $"{bytes / 1024.0:0.0} KB";
        return $"{bytes} B";
    }
}
