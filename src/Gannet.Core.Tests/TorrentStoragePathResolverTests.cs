using System;
using System.IO;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.44 (Feature F3 / A3): pins the resolution rules for the two
// Gannet-scope storage knobs: TorrentFileFolder (default <downloads>\Torrents)
// and MetadataCacheFolder (default <profileRoot>\metadata-cache).
public sealed class TorrentStoragePathResolverTests
{
    [Fact]
    public void TorrentFileFolder_BlankFallsBackToDownloadsTorrents()
    {
        var settings = new TorrentSettings { TorrentFileFolder = "" };

        var dir = TorrentStoragePathResolver.ResolveTorrentFileDirectory(settings, @"C:\Users\me\Downloads");

        Assert.Equal(Path.Combine(@"C:\Users\me\Downloads", "Torrents"), dir);
    }

    [Fact]
    public void TorrentFileFolder_CustomAbsolutePathWins()
    {
        var custom = Path.Combine(Path.GetTempPath(), "gannet-torrentfile-" + Guid.NewGuid().ToString("N"));
        var settings = new TorrentSettings { TorrentFileFolder = custom };

        var dir = TorrentStoragePathResolver.ResolveTorrentFileDirectory(settings, @"C:\Users\me\Downloads");

        Assert.Equal(Path.GetFullPath(custom), dir);
        Assert.True(Directory.Exists(dir));
        try { Directory.Delete(custom, recursive: true); } catch { }
    }

    [Fact]
    public void TorrentFileFolder_UnsafePathFallsBack()
    {
        var relative = new TorrentSettings { TorrentFileFolder = "relative\\folder" };
        var dir = TorrentStoragePathResolver.ResolveTorrentFileDirectory(relative, @"C:\Users\me\Downloads");
        Assert.Equal(Path.Combine(@"C:\Users\me\Downloads", "Torrents"), dir);

        var wildcard = new TorrentSettings { TorrentFileFolder = @"C:\tl\*" };
        dir = TorrentStoragePathResolver.ResolveTorrentFileDirectory(wildcard, @"C:\Users\me\Downloads");
        Assert.Equal(Path.Combine(@"C:\Users\me\Downloads", "Torrents"), dir);
    }

    [Fact]
    public void MetadataCacheFolder_BlankFallsBackToProfileCache()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-prof-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var settings = new TorrentSettings { MetadataCacheFolder = "" };

        var dir = TorrentStoragePathResolver.ResolveMetadataCacheDirectory(settings, root);

        Assert.Equal(Path.Combine(root, "metadata-cache"), dir);
        try { Directory.Delete(root, recursive: true); } catch { }
    }

    [Fact]
    public void MetadataCacheFolder_CustomAbsolutePathWins()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-prof-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var custom = Path.Combine(Path.GetTempPath(), "gannet-metacache-" + Guid.NewGuid().ToString("N"));
        var settings = new TorrentSettings { MetadataCacheFolder = custom };

        var dir = TorrentStoragePathResolver.ResolveMetadataCacheDirectory(settings, root);

        Assert.Equal(Path.GetFullPath(custom), dir);
        Assert.True(Directory.Exists(dir));
        try { Directory.Delete(root, recursive: true); } catch { }
        try { Directory.Delete(custom, recursive: true); } catch { }
    }

    [Fact]
    public void MetadataCacheFolder_UnsafePathFallsBackToProfileCache()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-prof-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var relative = new TorrentSettings { MetadataCacheFolder = "relative-cache" };

        var dir = TorrentStoragePathResolver.ResolveMetadataCacheDirectory(relative, root);

        Assert.Equal(Path.Combine(root, "metadata-cache"), dir);
        try { Directory.Delete(root, recursive: true); } catch { }
    }
}
