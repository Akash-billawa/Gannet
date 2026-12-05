namespace Gannet.Core.Tests;

public sealed class ShellSegmentedMotwTests
{
    [Fact]
    public void SegmentedRun_StagesValidatesAndFinalizesBeforeCompletion()
    {
        var source = ReadShellFile("DownloadManager.cs");
        var start = source.IndexOf("public async Task StartRunAsync(", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var end = source.IndexOf("public IReadOnlyList<ConnectionSnapshot>", start, StringComparison.Ordinal);
        Assert.True(end > start);
        var method = source[start..end];

        Assert.Contains("RunAsync(stagedPath, token)", method, StringComparison.Ordinal);
        Assert.Contains("ValidateDownloadedFile(stagedPath, row.FileNameText", method, StringComparison.Ordinal);
        var finalizeIndex = method.IndexOf("FinalizeCompletedFileAsync(", StringComparison.Ordinal);
        var targetIndex = method.IndexOf("row.TargetPath = finalization.FinalFilePath", StringComparison.Ordinal);
        var completedIndex = method.IndexOf("row.SetTerminated(DownloadState.Completed)", StringComparison.Ordinal);
        Assert.True(finalizeIndex >= 0);
        Assert.True(targetIndex > finalizeIndex);
        Assert.True(completedIndex > targetIndex);
        Assert.Contains("row.AllowOverwrite || row.OverwriteOnPublish", method, StringComparison.Ordinal);
    }

    [Fact]
    public void ResumeAndDiscard_AreStagingAware()
    {
        var source = ReadShellFile("DownloadManager.cs");
        Assert.Contains("private static string StagingPath(DownloadRow row) => row.TargetPath + \".rdmpart\";", source, StringComparison.Ordinal);
        Assert.Contains("File.Exists(staged) ? staged : row.TargetPath", source, StringComparison.Ordinal);
        Assert.Contains("File.Move(row.TargetPath, staged, overwrite: false)", source, StringComparison.Ordinal);
        Assert.Contains("if (File.Exists(staged)) File.Delete(staged);", source, StringComparison.Ordinal);
    }

    [Fact]
    public void YouTubeSubtitleRun_ValidatesAndFinalizesBeforeCompletedAndQuota()
    {
        var source = ReadShellFile("DownloadManager.cs");
        var start = source.IndexOf("private async Task RunYouTubeSubtitleRowAsync(", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var method = source[start..];

        var partIndex = method.IndexOf("var part = row.TargetPath + \".part\";", StringComparison.Ordinal);
        var lengthIndex = method.IndexOf("new FileInfo(part).Length", partIndex, StringComparison.Ordinal);
        var finalizeIndex = method.IndexOf("FinalizeCompletedFileAsync(", lengthIndex, StringComparison.Ordinal);
        var completedIndex = method.IndexOf("row.SetTerminated(DownloadState.Completed)", finalizeIndex, StringComparison.Ordinal);
        var quotaIndex = method.IndexOf("RegisterQuotaBytes(row)", completedIndex, StringComparison.Ordinal);
        Assert.True(partIndex >= 0);
        Assert.True(lengthIndex > partIndex);
        Assert.True(finalizeIndex > lengthIndex);
        Assert.True(completedIndex > finalizeIndex);
        Assert.True(quotaIndex > completedIndex);
        Assert.Contains("if (!finalization.Succeeded)", method, StringComparison.Ordinal);
        Assert.DoesNotContain("File.Move(part, row.TargetPath", method, StringComparison.Ordinal);
    }

    [Fact]
    public void LocalBasketCopy_StagesAndFinalizesBeforeCompleted()
    {
        var source = ReadShellFile("DownloadManager.cs");
        var start = source.IndexOf("public async Task<DownloadRow> AddLocalFileCopyAsync(", StringComparison.Ordinal);
        var end = source.IndexOf("// Adds a file that was already saved", start, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start);
        var method = source[start..end];

        Assert.Contains("var stagedPath = StagingPath(row);", method, StringComparison.Ordinal);
        Assert.Contains("new FileStream(stagedPath, FileMode.CreateNew", method, StringComparison.Ordinal);
        Assert.Contains("DestinationCollisionPolicy.FailIfExists", method, StringComparison.Ordinal);
        var finalizeIndex = method.IndexOf("FinalizeCompletedFileAsync(", StringComparison.Ordinal);
        var completedIndex = method.IndexOf("row.SetTerminated(DownloadState.Completed)", StringComparison.Ordinal);
        Assert.True(finalizeIndex >= 0 && completedIndex > finalizeIndex);
        Assert.DoesNotContain("File.Delete(row.TargetPath)", method, StringComparison.Ordinal);
    }

    [Fact]
    public void BrowserStagedPublication_UsesDestinationStagingAndOverwrite()
    {
        var source = ReadShellFile("MainWindow.xaml.cs");
        var start = source.IndexOf("private static async System.Threading.Tasks.Task<string> PublishStagedFileAsync(", StringComparison.Ordinal);
        var end = source.IndexOf("// Media-panel batch", start, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start);
        var method = source[start..end];

        Assert.Contains("fullDestination + \".rdmpart\"", method, StringComparison.Ordinal);
        Assert.Contains("new FileStream(staged, FileMode.CreateNew", method, StringComparison.Ordinal);
        Assert.Contains("DestinationCollisionPolicy.Overwrite", method, StringComparison.Ordinal);
        Assert.Contains("FinalizeCompletedFileAsync(", method, StringComparison.Ordinal);
        Assert.Contains("File.Delete(fullSource)", method, StringComparison.Ordinal);
        Assert.Contains("return finalization.FinalFilePath!", method, StringComparison.Ordinal);
        Assert.Equal(2, source.Split("await PublishStagedFileAsync(", StringSplitOptions.None).Length - 1);
    }

    [Fact]
    public void StreamingFallback_StagesValidatesAndFinalizesBeforeCompletion()
    {
        var source = ReadShellFile("DownloadManager.cs");
        var start = source.IndexOf("private async Task RunStreamingDownloadAsync(", StringComparison.Ordinal);
        var end = source.IndexOf("private void EnsureTargetExtension(", start, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start);
        var method = source[start..end];

        Assert.Contains("var stagedPath = StagingPath(row);", method, StringComparison.Ordinal);
        Assert.Contains("FileAccessRetry.Open(stagedPath, FileMode.Create", method, StringComparison.Ordinal);
        Assert.DoesNotContain("FileAccessRetry.Open(row.TargetPath", method, StringComparison.Ordinal);
        Assert.Contains("ValidateDownloadedFile(stagedPath, row.FileNameText", method, StringComparison.Ordinal);
        var finalizeIndex = method.IndexOf("FinalizeCompletedFileAsync(", StringComparison.Ordinal);
        var targetIndex = method.IndexOf("row.TargetPath = finalization.FinalFilePath", StringComparison.Ordinal);
        var completedIndex = method.IndexOf("row.SetTerminated(DownloadState.Completed)", StringComparison.Ordinal);
        var quotaIndex = method.IndexOf("RegisterQuotaBytes(row)", StringComparison.Ordinal);
        var cleanupIndex = method.IndexOf("CompleteAndCleanupByDownloadUrl", StringComparison.Ordinal);
        Assert.True(finalizeIndex >= 0);
        Assert.True(targetIndex > finalizeIndex);
        Assert.True(completedIndex > targetIndex);
        Assert.True(quotaIndex > completedIndex);
        Assert.True(cleanupIndex > quotaIndex);
        Assert.Contains("row.AllowOverwrite || row.OverwriteOnPublish", method, StringComparison.Ordinal);
        Assert.Contains("File.Delete(stagedPath)", method, StringComparison.Ordinal);
        Assert.DoesNotContain("File.Delete(row.TargetPath)", method, StringComparison.Ordinal);
    }

    private static string ReadShellFile(string name)
    {
        var root = FindRepoRoot();
        return File.ReadAllText(Path.Combine(root, "src", "Gannet.Shell", name));
    }

    private static string FindRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Gannet.sln")))
                return directory.FullName;
            directory = directory.Parent;
        }
        throw new InvalidOperationException("Repository root (Gannet.sln) not found.");
    }
}
