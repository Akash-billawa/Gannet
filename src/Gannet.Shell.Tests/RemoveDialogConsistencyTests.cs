using System.IO;
using Xunit;

namespace Gannet.Shell.Tests;

/// <summary>
/// Source-contract tests verifying that all row-removal confirmations use RemoveDownloadDialog
/// with the optional torrent descriptor/resume-state checkbox and unified CleanupMode mapping.
/// </summary>
public class RemoveDialogConsistencyTests
{
    private static string ShellSourcePath(string relative) => Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Gannet.Shell", relative));

    private static string ReadShellSource(string relative) =>
        File.ReadAllText(ShellSourcePath(relative));

    private static string ExtractSlice(string source, string startMarker, string endMarker)
    {
        var start = source.IndexOf(startMarker, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Marker '{startMarker}' not found.");

        var end = source.IndexOf(endMarker, start, StringComparison.Ordinal);
        Assert.True(end > start, $"End marker '{endMarker}' not found after '{startMarker}'.");

        return source[start..end];
    }

    [Fact]
    public void DoRemoveSelected_UsesRemoveDownloadDialogAndNotConfirmPromptDialog()
    {
        var source = ReadShellSource("MainWindow.xaml.cs");
        var methodBody = ExtractSlice(
            source,
            "private void DoRemoveSelected()",
            "private sealed record UndoToastEntry");

        Assert.Contains("new RemoveDownloadDialog(", methodBody, StringComparison.Ordinal);
        Assert.DoesNotContain("ConfirmPromptDialog", methodBody, StringComparison.Ordinal);
        Assert.Contains("IsTorrentLifecycleRow", methodBody, StringComparison.Ordinal);
        Assert.Contains("ask.CleanupMode", methodBody, StringComparison.Ordinal);
        Assert.Contains("if (!App.SmokeMode)", methodBody, StringComparison.Ordinal);
        Assert.DoesNotContain("active > 0 && !App.SmokeMode", methodBody, StringComparison.Ordinal);
        Assert.Contains("RowDeleteCleanupMode.NeitherKeepAllFiles", methodBody, StringComparison.Ordinal);
    }

    [Fact]
    public void OnDeleteFileFromDisk_UsesRemoveDownloadDialogAndNotConfirmDeleteDialog()
    {
        var source = ReadShellSource("MainWindow.xaml.cs");
        var methodBody = ExtractSlice(
            source,
            "private void OnDeleteFileFromDisk(object sender, RoutedEventArgs e)",
            "private void UpdateButtons()");

        Assert.Contains("new RemoveDownloadDialog(", methodBody, StringComparison.Ordinal);
        Assert.DoesNotContain("ConfirmDeleteDialog", methodBody, StringComparison.Ordinal);
        Assert.Contains("IsTorrentLifecycleRow", methodBody, StringComparison.Ordinal);
        Assert.Contains("ask.CleanupMode", methodBody, StringComparison.Ordinal);
        Assert.Contains("_settings.ConfirmDeleteFiles || !App.SmokeMode", methodBody, StringComparison.Ordinal);
        Assert.Contains("RowDeleteCleanupMode.ControlFileOnly", methodBody, StringComparison.Ordinal);
    }

    [Fact]
    public void RemoveDownloadDialog_DeclaresTorrentOptionsAndControlFileOnlyMapping()
    {
        var source = ReadShellSource("RemoveDownloadDialog.cs");

        Assert.Contains("bool includeTorrentOptions = false", source, StringComparison.Ordinal);
        Assert.Contains("RemoveDownload_TorrentState", source, StringComparison.Ordinal);
        Assert.Contains("Delete .torrent & resume state", source, StringComparison.Ordinal);
        Assert.Contains("public bool DeleteTorrentState", source, StringComparison.Ordinal);
        Assert.Contains("RowDeleteCleanupMode CleanupMode", source, StringComparison.Ordinal);
        Assert.Contains("RowDeleteCleanupMode.PayloadAndControlFile", source, StringComparison.Ordinal);
        Assert.Contains("RowDeleteCleanupMode.ControlFileOnly", source, StringComparison.Ordinal);
        Assert.Contains("RowDeleteCleanupMode.NeitherKeepAllFiles", source, StringComparison.Ordinal);
    }

    [Fact]
    public void RemoveDownloadDialog_PreservesOriginalDeleteFromDiskCheckboxContract()
    {
        var source = ReadShellSource("RemoveDownloadDialog.cs");

        Assert.Contains("bool deleteFromDiskDefault = false", source, StringComparison.Ordinal);
        Assert.Contains("\"Delete file from disk\"", source, StringComparison.Ordinal);
        Assert.Contains("\"Also delete the file from disk\"", source, StringComparison.Ordinal);
        Assert.Contains("IsChecked = deleteFromDiskDefault", source, StringComparison.Ordinal);
        Assert.Contains("RemoveDownload_DeleteFromDisk", source, StringComparison.Ordinal);
        Assert.Contains("public bool DeleteFromDisk", source, StringComparison.Ordinal);
    }
}
