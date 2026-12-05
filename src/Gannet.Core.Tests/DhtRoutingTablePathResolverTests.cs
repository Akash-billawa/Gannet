using System;
using System.IO;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.44 (Feature F3 / A3): pins the DhtRoutingTableFile resolution rules.
// The aria2 spawn must NEVER fall back to $HOME/$XDG_CACHE_HOME; blank resolves
// to the profile; directories resolve to <dir>\dht(6).dat; file paths get "6"
// inserted before the extension. And editing the knob lights up F1's bar.
public sealed class DhtRoutingTablePathResolverTests : IDisposable
{
    private readonly string _root;

    public DhtRoutingTablePathResolverTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "gannet-dht-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public void Blank_ResolvesProfileDefaults()
    {
        var (p1, p6) = TorrentStoragePathResolver.ResolveDhtFilePaths("", _root);

        Assert.Equal(Path.Combine(_root, "dht.dat"), p1);
        Assert.Equal(Path.Combine(_root, "dht6.dat"), p6);

        var (blankNull1, blankNull6) = TorrentStoragePathResolver.ResolveDhtFilePaths(null, _root);
        Assert.Equal(Path.Combine(_root, "dht.dat"), blankNull1);
        Assert.Equal(Path.Combine(_root, "dht6.dat"), blankNull6);
    }

    [Fact]
    public void ExistingDirectory_ResolvesDistinctV4V6Files()
    {
        var dir = Path.Combine(_root, "tables");
        Directory.CreateDirectory(dir);

        var (p1, p6) = TorrentStoragePathResolver.ResolveDhtFilePaths(dir, _root);

        Assert.Equal(Path.Combine(dir, "dht.dat"), p1);
        Assert.Equal(Path.Combine(dir, "dht6.dat"), p6);
        Assert.NotEqual(p1, p6);
    }

    [Fact]
    public void TrailingSlashString_ResolvesDirectoryPaths()
    {
        var (p1, p6) = TorrentStoragePathResolver.ResolveDhtFilePaths("C:\\tables\\", _root);

        Assert.Equal("C:\\tables\\dht.dat", p1.Replace('/', '\\'), StringComparer.OrdinalIgnoreCase);
        Assert.Equal("C:\\tables\\dht6.dat", p6.Replace('/', '\\'), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void FilePath_Inserts6BeforeExtension()
    {
        var (p1, p6) = TorrentStoragePathResolver.ResolveDhtFilePaths("C:\\seed\\my-dht.dat", _root);

        Assert.Equal("C:\\seed\\my-dht.dat", p1.Replace('/', '\\'), StringComparer.OrdinalIgnoreCase);
        Assert.Equal("C:\\seed\\my-dht6.dat", p6.Replace('/', '\\'), StringComparer.OrdinalIgnoreCase);

        var (p1b, p6b) = TorrentStoragePathResolver.ResolveDhtFilePaths("C:\\seed\\table.rotating.toml", _root);
        Assert.Equal("C:\\seed\\table.rotating.toml", p1b.Replace('/', '\\'), StringComparer.OrdinalIgnoreCase);
        Assert.Equal("C:\\seed\\table.rotating6.toml", p6b.Replace('/', '\\'), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void FilePathWithoutExtension_Gets6Appended()
    {
        var (p1, p6) = TorrentStoragePathResolver.ResolveDhtFilePaths("C:\\seed\\dhttable", _root);

        Assert.Equal("C:\\seed\\dhttable", p1.Replace('/', '\\'), StringComparer.OrdinalIgnoreCase);
        Assert.Equal("C:\\seed\\dhttable6", p6.Replace('/', '\\'), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void FilePath_CreatesParentDirectoryWhenMissing()
    {
        var missingDir = Path.Combine(_root, "does-not-exist-yet", "deep");
        var file = Path.Combine(missingDir, "my-dht.dat");

        var (p1, p6) = TorrentStoragePathResolver.ResolveDhtFilePaths(file, _root);

        Assert.True(Directory.Exists(missingDir));
        Assert.Equal(file, p1);
        Assert.Equal(Path.Combine(missingDir, "my-dht6.dat"), p6);
    }

    [Fact]
    public void ChangingDhtRoutingTableFile_TriggersEngineRestartBar()
    {
        var baseline = new TorrentSettings { DhtRoutingTableFile = "" };
        var edited = new TorrentSettings { DhtRoutingTableFile = "C:\\tbl\\custom.dat" };

        Assert.True(TorrentEngineRestartDetector.RequiresEngineRestart(baseline, edited));
        Assert.Contains(
            nameof(TorrentSettings.DhtRoutingTableFile),
            TorrentEngineRestartDetector.Detect(baseline, edited).ChangedRestartKeys);
    }
}
