using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

public sealed class TorrentPreflightTests
{
    [Fact]
    public void SafeTargetReturnsNull()
    {
        using var temp = new TempFolder();
        var selected = new[]
        {
            new TorrentFileInfo { Index = 1, Path = "dir/movie.mkv", Length = 1234 }
        };

        var error = TorrentPreflight.CheckFileSystem(
            Path.Combine(temp.Path, "torrent-root"), selected, 1234, 1024);

        Assert.Null(error);
        try { Directory.Delete(Path.Combine(temp.Path, "torrent-root")); } catch { }
    }

    [Fact]
    public void RejectsTraversalComponents()
    {
        using var temp = new TempFolder();
        var selected = new[]
        {
            new TorrentFileInfo { Index = 1, Path = "../../escape.bin", Length = 10 }
        };

        var error = TorrentPreflight.CheckFileSystem(
            Path.Combine(temp.Path, "torrent-root"), selected, 10, 0);

        Assert.NotNull(error);
        Assert.Contains("traversal", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RejectsReservedNames()
    {
        using var temp = new TempFolder();
        var selected = new[]
        {
            new TorrentFileInfo { Index = 1, Path = "CON.txt", Length = 10 }
        };

        var error = TorrentPreflight.CheckFileSystem(
            Path.Combine(temp.Path, "torrent-root"), selected, 10, 0);

        Assert.NotNull(error);
        Assert.Contains("reserved", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RejectsIllegalCharacters()
    {
        using var temp = new TempFolder();
        var selected = new[]
        {
            new TorrentFileInfo { Index = 1, Path = "bad:name.mp4", Length = 10 }
        };

        var error = TorrentPreflight.CheckFileSystem(
            Path.Combine(temp.Path, "torrent-root"), selected, 10, 0);

        Assert.NotNull(error);
        Assert.Contains("illegal", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LargeSelectedSizeIsAllowedOnNormalVolume()
    {
        using var temp = new TempFolder();
        var selected = new[]
        {
            new TorrentFileInfo { Index = 1, Path = "movie.mkv", Length = 1024 }
        };

        var error = TorrentPreflight.CheckFileSystem(
            Path.Combine(temp.Path, "torrent-root"), selected, 1024, 0);

        Assert.Null(error);
        try { Directory.Delete(Path.Combine(temp.Path, "torrent-root")); } catch { }
    }

    [Fact]
    public void RejectsTargetPathExceedingMaxPath()
    {
        using var temp = new TempFolder();
        // The save dir itself is deep enough that <dir>\<file> lands past 259.
        var deep = Path.Combine(temp.Path, "a", new string('b', 50), new string('c', 50), new string('d', 50), new string('e', 50));
        Directory.CreateDirectory(deep);
        var selected = new[]
        {
            new TorrentFileInfo { Index = 1, Path = "file.bin", Length = 10 }
        };

        var error = TorrentPreflight.CheckFileSystem(
            Path.Combine(deep, "file.bin"), selected, 10, 0);

        Assert.NotNull(error);
        Assert.Contains("too long", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RejectsTargetPathExceedingMaxPathViaTorrentMemberPath()
    {
        using var temp = new TempFolder();
        // Short save dir and short payload root; the torrent member path pushes
        // the deepest destination past 259. This is the multi-file case the
        // original root-only estimate missed.
        var member = new string('m', 230) + "/nested/payload.bin";
        var selected = new[]
        {
            new TorrentFileInfo { Index = 1, Path = member, Length = 10 }
        };

        var error = TorrentPreflight.CheckFileSystem(
            Path.Combine(temp.Path, "root"), selected, 10, 0);

        Assert.NotNull(error);
        Assert.Contains("too long", error, StringComparison.OrdinalIgnoreCase);
    }

    // Exact arithmetic with actual Windows path strings. The temp folder path
    // drives the arithmetic; the free-space DriveInfo leg is exercised because
    // it sits ahead of the 259-char rule in CheckFileSystem.
    [Theory]
    [InlineData(258, true)]
    [InlineData(259, true)]
    [InlineData(260, false)]
    [InlineData(261, false)]
    public void BoundaryPathLengthsAreExact(int totalLength, bool accepted)
    {
        using var temp = new TempFolder();
        var fileName = new string('f', 30);
        var targetDirLen = totalLength - 1 - fileName.Length;
        var segments = new List<string>();
        var current = temp.Path.Length;
        var dir = temp.Path;
        while (current < targetDirLen)
        {
            var remaining = targetDirLen - current - 1; // '-' for '\\' added by Combine
            var piece = Math.Min(remaining, 60);
            var segment = new string('d', piece);
            segments.Add(segment);
            dir = Path.Combine(new[] { temp.Path }.Concat(segments).ToArray());
            current = dir.Length;
        }
        Directory.CreateDirectory(dir);

        var target = Path.Combine(dir, fileName);
        Assert.Equal(totalLength, target.Length);

        var error = TorrentPreflight.CheckFileSystem(target, null, 10, 0);

        if (accepted)
        {
            Assert.Null(error);
        }
        else
        {
            Assert.NotNull(error);
            Assert.Contains("too long", error, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(totalLength.ToString(), error);
        }
    }

    // NOTE (TASK 0.36, AT-07 / D-025): a drive-root boundary theory used to live
    // here (C:\<name> at 258/260 chars). It was removed because the new
    // zero-footprint writability probe now honestly refuses drive-root writes
    // whenever the ACL denies them (the normal case for a non-elevated user) -
    // making the assertion ACL-dependent. The temp-dir boundary theory above
    // covers identical arithmetic on a real, deterministic volume. The drive-root
    // refusal itself is verified by the live TEST E protocol (handoff).

    private sealed class TempFolder : IDisposable
    {
        public TempFolder()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "gannet-preflight-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); } catch { }
        }
    }
}