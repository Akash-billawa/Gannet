using System.IO;
using System.Xml.Linq;
using Xunit;

namespace Gannet.Shell.Tests;

/// <summary>
/// Source-contract tests verifying row-menu simplification and the RemoveDownloadDialog delete checkbox flow.
/// </summary>
public class DeleteCheckboxContractTests
{
    private static string ShellSourcePath(string relative) => Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Gannet.Shell", relative));

    private static string ReadShellSource(string relative) =>
        File.ReadAllText(ShellSourcePath(relative));

    [Fact]
    public void BuildRowMenu_DoesNotContainDeleteFileFromDiskItem()
    {
        var source = ReadShellSource("MainWindow.xaml.cs");

        Assert.DoesNotContain("RowMenuItem(\"Delete file from disk\"", source, StringComparison.Ordinal);
    }

    [Fact]
    public void OnRowDeleteClick_UsesRemoveDownloadDialogAndBothCleanupModes()
    {
        var source = ReadShellSource("MainWindow.xaml.cs");
        const string signature = "private void OnRowDeleteClick(object sender, RoutedEventArgs e)";
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, "OnRowDeleteClick method not found in MainWindow.xaml.cs.");

        var nextMethod = source.IndexOf("private void OnRowMoreClick", start, StringComparison.Ordinal);
        Assert.True(nextMethod > start, "Expected OnRowMoreClick after OnRowDeleteClick.");

        var methodBody = source[start..nextMethod];
        Assert.Contains("new RemoveDownloadDialog(", methodBody, StringComparison.Ordinal);
        Assert.Contains("RowDeleteCleanupMode.PayloadAndControlFile", methodBody, StringComparison.Ordinal);
        Assert.Contains("RowDeleteCleanupMode.NeitherKeepAllFiles", methodBody, StringComparison.Ordinal);
        Assert.Contains("ask.DeleteFromDisk", methodBody, StringComparison.Ordinal);
    }

    [Fact]
    public void RemoveDownloadDialog_HasUncheckedDeleteCheckboxContract()
    {
        var source = ReadShellSource("RemoveDownloadDialog.cs");

        Assert.Contains("bool deleteFromDiskDefault = false", source, StringComparison.Ordinal);
        Assert.Contains("\"Delete file from disk\"", source, StringComparison.Ordinal);
        Assert.Contains("\"Also delete the file from disk\"", source, StringComparison.Ordinal);
        Assert.Contains("IsChecked = deleteFromDiskDefault", source, StringComparison.Ordinal);
        Assert.Contains("RemoveDownload_DeleteFromDisk", source, StringComparison.Ordinal);
        Assert.Contains("public bool DeleteFromDisk", source, StringComparison.Ordinal);
    }

    [Fact]
    public void MainWindowXaml_RowTrashButtonStillRoutesToOnRowDeleteClick()
    {
        var doc = XDocument.Load(ShellSourcePath("MainWindow.xaml"));

        var deleteButton = Assert.Single(doc.Descendants()
            .Where(e => e.Name.LocalName == "Button" && (string?)e.Attribute("Click") == "OnRowDeleteClick"));

        Assert.Equal("OnRowDeleteClick", (string?)deleteButton.Attribute("Click"));
    }
}
