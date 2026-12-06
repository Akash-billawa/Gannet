using System.Text;
using Gannet.Core.Engine;

namespace Gannet.Core.Tests;

public sealed class BitTorrentDownloaderTests
{
    [Fact]
    public void ProgressLine_ParsesBinaryCount()
    {
        var ok = BitTorrentDownloader.TryParseProgressLine(
            "[#104e4a 173MiB/712MiB(24%) CN:28 SD:7 DL:36MiB ETA:14s]",
            out var downloaded, out var total, out var percent);

        Assert.True(ok);
        Assert.Equal((long)(173 * 1024 * 1024), downloaded);
        Assert.Equal((long)(712L * 1024 * 1024), total);
        Assert.Equal(24.0, percent, 3);
    }

    [Fact]
    public void ProgressLine_ParsesDecimalAndGiB()
    {
        var ok = BitTorrentDownloader.TryParseProgressLine(
            "[#cff1e1 1.5GiB/3.0GiB(50%) CN:5 DL:10MiB ETA:90s]",
            out var downloaded, out var total, out var percent);

        Assert.True(ok);
        Assert.Equal((long)(1.5 * 1024 * 1024 * 1024), downloaded);
        Assert.Equal((long)(3.0 * 1024 * 1024 * 1024), total);
        Assert.Equal(50.0, percent, 3);
    }

    [Fact]
    public void ProgressLine_RejectsNoise()
    {
        Assert.False(BitTorrentDownloader.TryParseProgressLine(
            " *** Download Progress Summary as of Tue Nov 10 18:07:59 2026 *** ",
            out _, out _, out _));
        Assert.False(BitTorrentDownloader.TryParseProgressLine(
            "FILE: C:/Users/test/Downloads/kali-linux-2026.3-iso",
            out _, out _, out _));
        Assert.False(BitTorrentDownloader.TryParseProgressLine("", out _, out _, out _));
    }

    [Fact]
    public void Arguments_CarryTheTorrentContract()
    {
        var args = BitTorrentDownloader.BuildArguments(@"C:\dl", "payload (4).iso", 1, false,
            "https://kali.download/base-images/kali-2026.3/x.iso.torrent");

        Assert.Contains("--follow-torrent=mem", args);
        Assert.Contains("--select-file=1", args);
        Assert.Contains("--index-out=1=", args);
        Assert.Contains("--check-integrity=true", args);
        Assert.Contains("--allow-overwrite=false", args);
        Assert.DoesNotContain("--out=", args);
        Assert.DoesNotContain("--allow-overwrite=true", args);
        Assert.DoesNotContain("--file-allocation=prealloc", args);
        Assert.Contains("--seed-time=0", args);
    }

    [Fact]
    public void Arguments_ForMagnet_DoNotCarryFollowTorrentMem()
    {
        var args = BitTorrentDownloader.BuildArguments(@"C:\dl", "movie.mkv", 2, false,
            "magnet:?xt=urn:btih:abc&dn=movie");

        Assert.DoesNotContain("--follow-torrent=mem", args);
        Assert.Contains("--select-file=2", args);
        Assert.Contains("--index-out=2=", args);
    }

    [Fact]
    public void Arguments_WithSeveralSelectedFiles_DoNotForceTheSameOutName()
    {
        var args = BitTorrentDownloader.BuildArguments(@"C:\dl", "bundle", 1, false,
            "magnet:?xt=urn:btih:abc&dn=bundle",
            new[] { 1, 2 });

        Assert.Contains("--select-file=1,2", args);
        Assert.DoesNotContain("--index-out=", args);
    }

    [Fact]
    public void Arguments_WithOneExplicitlySelectedFile_UsesThatFileIndex()
    {
        var args = BitTorrentDownloader.BuildArguments(@"C:\dl", "movie.mkv", 1, false,
            "magnet:?xt=urn:btih:abc&dn=bundle",
            new[] { 2 });

        Assert.Contains("--select-file=2", args);
        Assert.Contains("--index-out=2=", args);
    }

    [Fact]
    public void Arguments_ForExplicitOverwriteRun_OnlyThenAllowsOverwrite()
    {
        var args = BitTorrentDownloader.BuildArguments(@"C:\dl", "p.iso", 1, true, "https://x/y.torrent");
        Assert.Contains("--allow-overwrite=true", args);
    }

    [Fact]
    public void ExitCode13_ExplainsDestinationConflict()
    {
        var target = Path.Combine(Path.GetTempPath(), $"gannet-test-{Guid.NewGuid():N}.iso");
        File.WriteAllBytes(target, new byte[123]);
        try
        {
            var message = BitTorrentDownloader.MapExitCode(13, target, 0);

            Assert.Contains("destination already contains a file", message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(target, message);
            Assert.Contains("123", message); // existing size is reported
            Assert.Contains("another filename", message, StringComparison.OrdinalIgnoreCase);
        }
        finally { try { File.Delete(target); } catch { } }
    }

    [Fact]
    public void ExitCode13_WithControlFile_MentionsResumeData()
    {
        var target = Path.Combine(Path.GetTempPath(), $"gannet-test-{Guid.NewGuid():N}.iso");
        File.WriteAllBytes(target, new byte[45]);
        File.WriteAllBytes(target + ".aria2", new byte[] { 1, 2, 3 });
        try
        {
            var message = BitTorrentDownloader.MapExitCode(13, target, 0);
            Assert.Contains(".aria2", message);
        }
        finally { try { File.Delete(target); } catch { } try { File.Delete(target + ".aria2"); } catch { } }
    }

    [Theory]
    [InlineData(9, "disk space")]
    [InlineData(12, "same info hash")]
    [InlineData(16, "create or truncate")]
    [InlineData(25, "bad bencode")]
    [InlineData(26, "corrupted")]
    [InlineData(32, "verification failed")]
    public void KnownExitCodes_MapToActionableMessages(int code, string fragment)
    {
        var message = BitTorrentDownloader.MapExitCode(code, Path.Combine(Path.GetTempPath(), "x.iso"), 0);
        Assert.Contains(fragment, message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void UnknownExitCode_StillNamesTheCodeAndPath()
    {
        var path = Path.Combine(Path.GetTempPath(), "x.iso");
        var message = BitTorrentDownloader.MapExitCode(99, path, 0);
        Assert.Contains("99", message);
        Assert.Contains(path, message);
    }

    [Fact]
    public void LooksLikeTorrentDescriptor_DetectsBencodeOnly()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"gannet-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var descriptor = Path.Combine(dir, "descriptor.iso");
        var payload = Path.Combine(dir, "payload.iso");
        try
        {
            File.WriteAllBytes(descriptor, Encoding.ASCII.GetBytes("d8:announce35:http://bittorrent.kali.org/announce14:creation datei1700000000e4:infod4:infod6:lengthi746586112eee"));
            File.WriteAllBytes(payload, new byte[] { 0x45, 0x52, 0x08, 0x00, 0x00, 0x00, 0x90, 0x90, 0xCD, 0x00, 0x01, 0x01 });

            Assert.True(BitTorrentDownloader.LooksLikeTorrentDescriptor(descriptor));
            Assert.False(BitTorrentDownloader.LooksLikeTorrentDescriptor(payload));
            Assert.False(BitTorrentDownloader.LooksLikeTorrentDescriptor(Path.Combine(dir, "missing.iso")));
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch { } }
    }

    [Fact]
    public void ProgressLine_ParsesExactBytes()
    {
        var ok = BitTorrentDownloader.TryParseProgressLine(
            "[#a1b2c3 67108864B/134217728B(50%) CN:0 DL:1MiB ETA:60s]",
            out var downloaded, out var total, out var percent);

        Assert.True(ok);
        Assert.Equal(67_108_864L, downloaded);
        Assert.Equal(134_217_728L, total);
        Assert.Equal(50.0, percent, 3);
    }
}
