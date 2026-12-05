using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gannet.Shell;
using Xunit;

namespace Gannet.Shell.Tests;

// Behavior of the drag-out payload: a multi-row selection becomes one
// FileDrop entry per file that is actually on disk, in selection order.
public class DragOutFileDropListTests
{
    [Fact]
    public void MultipleSelectedFiles_AreOfferedInSelectionOrder()
    {
        using var dir = new TempFiles();
        var first = dir.Add("first.bin");
        var second = dir.Add("second.bin");
        var third = dir.Add("third.bin");

        var list = MainWindow.TryBuildFileDropList(new[] { Row(first), Row(second), Row(third) });

        Assert.NotNull(list);
        Assert.Equal(new[] { first, second, third }, list!.Cast<string>());
    }

    [Fact]
    public void MissingFiles_AreSkipped_WithoutDroppingTheRest()
    {
        using var dir = new TempFiles();
        var present = dir.Add("present.bin");
        var gone = Path.Combine(dir.Path, "gone.bin");

        var list = MainWindow.TryBuildFileDropList(new[] { Row(gone), Row(present) }, out var skipped);

        Assert.NotNull(list);
        Assert.Equal(new[] { present }, list!.Cast<string>());
        Assert.Equal(1, skipped);
    }

    [Fact]
    public void InProgressRows_AreNeverOffered_BecauseTheirFileIsPartial()
    {
        using var dir = new TempFiles();
        var path = dir.Add("partial.bin");
        var running = Row(path);
        running.State = DownloadState.Running;
        var paused = Row(path);
        paused.State = DownloadState.Paused;
        var completed = Row(path);

        var list = MainWindow.TryBuildFileDropList(new[] { running, paused, completed }, out var skipped);

        Assert.NotNull(list);
        Assert.Single(list!.Cast<string>());
        Assert.Equal(2, skipped);
    }

    [Fact]
    public void AllFilesMissing_DeclinesTheDrag()
    {
        using var dir = new TempFiles();

        var list = MainWindow.TryBuildFileDropList(new[]
        {
            Row(Path.Combine(dir.Path, "a.bin")),
            Row(Path.Combine(dir.Path, "b.bin")),
        });

        Assert.Null(list);
    }

    [Fact]
    public void DuplicateAndEmptyPaths_ProduceOneEntryPerFile()
    {
        using var dir = new TempFiles();
        var path = dir.Add("same.bin");

        var list = MainWindow.TryBuildFileDropList(new[]
        {
            Row(path), Row(path), Row(""), Row(null!),
        });

        Assert.NotNull(list);
        Assert.Equal(new[] { path }, list!.Cast<string>());
    }

    private static DownloadRow Row(string targetPath)
        => new() { TargetPath = targetPath, State = DownloadState.Completed };

    private sealed class TempFiles : System.IDisposable
    {
        public TempFiles()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "gannet-dragout-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public string Add(string name)
        {
            var full = System.IO.Path.Combine(Path, name);
            File.WriteAllBytes(full, new byte[] { 1 });
            return full;
        }

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); }
            catch { /* best-effort cleanup */ }
        }
    }
}
