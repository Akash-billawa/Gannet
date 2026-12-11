using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace Gannet.Shell.Tests;

public class ProgressCancelContractTests
{
    private static string ShellRootDir =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Gannet.Shell"));

    private static string ReadShellFile(string relative) =>
        File.ReadAllText(Path.Combine(ShellRootDir, relative));

    private static DownloadRow MakeRow(long downloaded, long total)
    {
        var row = new DownloadRow { Url = "https://example.com/file.bin" };
        row.NoteProgress(downloaded, total);
        return row;
    }

    [Fact]
    public void Policy_Under10MiB_NoConfirmation()
    {
        var row = MakeRow(5L * 1024 * 1024, 100L * 1024 * 1024);
        var settings = new AppSettings();

        Assert.False(CancelConfirmationPolicy.RequiresInlineConfirmation(settings, row));
    }

    [Fact]
    public void Policy_AtExactly10MiB_RequiresConfirmation()
    {
        var row = MakeRow(10L * 1024 * 1024, 100L * 1024 * 1024);
        var settings = new AppSettings();

        Assert.True(CancelConfirmationPolicy.RequiresInlineConfirmation(settings, row));
    }

    [Fact]
    public void Policy_UnknownTotal_UsesDownloadedAmount()
    {
        var settings = new AppSettings();

        var atThreshold = MakeRow(10L * 1024 * 1024, 0);
        Assert.True(CancelConfirmationPolicy.RequiresInlineConfirmation(settings, atThreshold));

        var justBelow = MakeRow(10L * 1024 * 1024 - 1, 0);
        Assert.False(CancelConfirmationPolicy.RequiresInlineConfirmation(settings, justBelow));
    }

    [Fact]
    public void Policy_TorrentRows_AlwaysRequireConfirmation_WhenSettingOn()
    {
        var settings = new AppSettings();

        var byStreamType = new DownloadRow { StreamType = "torrent", Url = "https://example.com/a" };
        var byMagnet = new DownloadRow { Url = "magnet:?xt=urn:btih:abc" };
        var byCategory = new DownloadRow { Category = "Torrents", Url = "https://example.com/b" };
        var byExtension = new DownloadRow { TargetPath = @"C:\downloads\x.torrent", Url = "https://example.com/c" };

        Assert.True(CancelConfirmationPolicy.RequiresInlineConfirmation(settings, byStreamType));
        Assert.True(CancelConfirmationPolicy.RequiresInlineConfirmation(settings, byMagnet));
        Assert.True(CancelConfirmationPolicy.RequiresInlineConfirmation(settings, byCategory));
        Assert.True(CancelConfirmationPolicy.RequiresInlineConfirmation(settings, byExtension));
    }

    [Fact]
    public void Policy_SettingOff_NeverRequiresConfirmation()
    {
        var settings = new AppSettings { ConfirmBeforeCancelling = false };

        var large = MakeRow(50L * 1024 * 1024, 100L * 1024 * 1024);
        var byStreamType = new DownloadRow { StreamType = "torrent", Url = "https://example.com/a" };
        var byMagnet = new DownloadRow { Url = "magnet:?xt=urn:btih:abc" };
        var byCategory = new DownloadRow { Category = "Torrents", Url = "https://example.com/b" };
        var byExtension = new DownloadRow { TargetPath = @"C:\downloads\x.torrent", Url = "https://example.com/c" };

        Assert.False(CancelConfirmationPolicy.RequiresInlineConfirmation(settings, large));
        Assert.False(CancelConfirmationPolicy.RequiresInlineConfirmation(settings, byStreamType));
        Assert.False(CancelConfirmationPolicy.RequiresInlineConfirmation(settings, byMagnet));
        Assert.False(CancelConfirmationPolicy.RequiresInlineConfirmation(settings, byCategory));
        Assert.False(CancelConfirmationPolicy.RequiresInlineConfirmation(settings, byExtension));
    }

    [Fact]
    public void Default_ConfirmBeforeCancelling_IsTrue()
    {
        Assert.True(new AppSettings().ConfirmBeforeCancelling);
    }

    [Fact]
    public void SettingsDialogXaml_HasCheckbox_BoundToKey()
    {
        var xaml = ReadShellFile("SettingsDialog.xaml");

        Assert.Contains("ConfirmBeforeCancellingCheck", xaml, StringComparison.Ordinal);
        Assert.Contains("loc.confirm-before-cancelling", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void ProgressDialogXaml_HasInlinePanel_AndSafeDefaults()
    {
        var xaml = ReadShellFile("DownloadProgressDialog.xaml");

        string[] expectedIds =
        [
            "CancelConfirmPanel",
            "KeepDownloadingButton",
            "PauseFromConfirmButton",
            "ConfirmCancelButton",
            "ConfirmDeletePartialCheck",
            "TorrentRemoveKeepButton",
            "TorrentRemoveDeleteButton",
            "CancelDownloadButton"
        ];
        foreach (var id in expectedIds)
            Assert.Contains(id, xaml, StringComparison.Ordinal);

        Assert.DoesNotContain(@"x:Name=""StopButton""", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain(@"x:Name=""DeletePartialCheck""", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Closing=", xaml, StringComparison.Ordinal);

        var keepButtonTag = Regex.Match(xaml, @"<Button\b[^>]*x:Name=""KeepDownloadingButton""[^>]*>", RegexOptions.Singleline);
        Assert.True(keepButtonTag.Success);
        Assert.Contains(@"IsCancel=""True""", keepButtonTag.Value, StringComparison.Ordinal);

        var deleteCheckTag = Regex.Match(xaml, @"<CheckBox\b[^>]*x:Name=""ConfirmDeletePartialCheck""[^>]*>", RegexOptions.Singleline);
        Assert.True(deleteCheckTag.Success);
        Assert.Contains(@"IsChecked=""False""", deleteCheckTag.Value, StringComparison.Ordinal);
        Assert.Contains(@"Visibility=""Collapsed""", deleteCheckTag.Value, StringComparison.Ordinal);
    }

    [Fact]
    public void ProgressDialogSource_KeepsButtonNeverCancels()
    {
        var source = ReadShellFile("DownloadProgressDialog.xaml.cs");
        var start = source.IndexOf("private void OnKeepDownloading(", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var openBrace = source.IndexOf('{', start);
        var closeBrace = source.IndexOf('}', openBrace);
        Assert.True(closeBrace > openBrace);

        var body = source[(openBrace + 1)..closeBrace];
        Assert.Contains("HideCancelConfirm", body, StringComparison.Ordinal);
        Assert.DoesNotContain("_cancelWithUndo", body, StringComparison.Ordinal);
        Assert.DoesNotContain("_cancelDeletePartial", body, StringComparison.Ordinal);
        Assert.DoesNotContain("_torrentRemove", body, StringComparison.Ordinal);
    }

    [Fact]
    public void ListCancel_OneConfirmationAndOneUndo()
    {
        var source = ReadShellFile("MainWindow.xaml.cs");
        var start = source.IndexOf("private void OnCancel(", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var next = source.IndexOf("private void", start + "private void OnCancel(".Length, StringComparison.Ordinal);
        Assert.True(next > start);

        var body = source[start..next];
        Assert.Contains("ConfirmPromptDialog", body, StringComparison.Ordinal);
        Assert.Contains("CancelRowsWithUndo", body, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(body, @"ShowDialog\(\)"));
    }

    [Fact]
    public void CancelFlows_SourceHasFinishRaceGuards()
    {
        var source = ReadShellFile("MainWindow.xaml.cs");
        Assert.Contains("_pendingDeletePartial", source, StringComparison.Ordinal);
        Assert.Contains("ProcessPendingCancelCleanup", source, StringComparison.Ordinal);

        var cleanupStart = source.IndexOf("private void ProcessPendingCancelCleanup()", StringComparison.Ordinal);
        Assert.True(cleanupStart >= 0);
        var discardStart = source.IndexOf("private void DiscardCancelledPartial(", cleanupStart, StringComparison.Ordinal);
        Assert.True(discardStart > cleanupStart);

        var cleanupRegion = source[cleanupStart..discardStart];
        Assert.True(Regex.Matches(cleanupRegion, @"row\.State == DownloadState\.Completed").Count >= 2);
        Assert.Contains("DiscardCancelledPartial(row);", cleanupRegion, StringComparison.Ordinal);

        var openBrace = source.IndexOf('{', discardStart);
        var depth = 1;
        var pos = openBrace + 1;
        while (pos < source.Length && depth > 0)
        {
            if (source[pos] == '{') depth++;
            else if (source[pos] == '}') depth--;
            pos++;
        }
        Assert.Equal(0, depth);
        var discardBody = source[(openBrace + 1)..(pos - 1)];
        Assert.Contains("PayloadAndControl(row.TargetPath", discardBody, StringComparison.Ordinal);
        Assert.DoesNotContain("RemoveRow", discardBody, StringComparison.Ordinal);
    }

    [Fact]
    public void SyncProgress_WiresUndoCallbacks()
    {
        var source = ReadShellFile("MainWindow.xaml.cs");
        var start = source.IndexOf("private void SyncProgressDialogs(", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var next = source.IndexOf("private ", start + "private void SyncProgressDialogs(".Length, StringComparison.Ordinal);
        Assert.True(next > start);

        var region = source[start..next];
        Assert.Contains("CancelRowWithUndo,", region, StringComparison.Ordinal);
        Assert.Contains("CancelRowDeletePartial,", region, StringComparison.Ordinal);
    }

    [Fact]
    public void DownloadManagerCancel_HandlesPaused()
    {
        var source = ReadShellFile("DownloadManager.cs");
        var start = source.IndexOf("public void Cancel(DownloadRow row)", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var next = source.IndexOf("public ", start + "public void Cancel(DownloadRow row)".Length, StringComparison.Ordinal);
        Assert.True(next > start);

        var body = source[start..next];
        Assert.Contains("DownloadState.Paused", body, StringComparison.Ordinal);
        Assert.Contains("DownloadState.Cancelled", body, StringComparison.Ordinal);
    }

    [Fact]
    public void CancelledRow_RestartTooltipAndLabel()
    {
        var row = new DownloadRow { Url = "https://example.com/a.bin" };
        row.NoteProgress(5, 100);
        row.SetTerminated(DownloadState.Cancelled);

        Assert.Contains("restart", row.ResumeActionTooltip, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ancel", row.StateLabel, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MainWindowXaml_ResumeTooltipBindsRowProperty()
    {
        var xaml = ReadShellFile("MainWindow.xaml");
        Assert.Contains("{Binding ResumeActionTooltip}", xaml, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("es")]
    [InlineData("de")]
    [InlineData("fr")]
    [InlineData("ru")]
    public void LocaleKeys_CancelRestartPresentInAll(string locale)
    {
        var path = Path.GetFullPath(Path.Combine(ShellRootDir, "..", "..", "local", locale + ".json"));
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement;

        Assert.True(root.TryGetProperty("cancel-downloads-question", out var question));
        Assert.Contains("{0}", question.GetString(), StringComparison.Ordinal);

        Assert.True(root.TryGetProperty("restart-download", out var restart));
        Assert.False(string.IsNullOrWhiteSpace(restart.GetString()));
    }
}
