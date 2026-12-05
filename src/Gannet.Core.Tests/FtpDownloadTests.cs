using System.Security.Cryptography;
using System.Text.Json;
using Gannet.Core.Engine;
using Gannet.Core.Models;

namespace Gannet.Core.Tests;

[Collection("LoopbackSerial")]
public class FtpDownloadTests
{
    private const int Seed = 29;

    [Fact]
    public async Task Probe_ReportsSizeResumeAndSanitizedUrl()
    {
        var length = 1L << 20;
        var data = TestContent.MakeContent(length, Seed);
        await using var server = new FtpTestServer(data);
        using var http = new HttpClient();

        var plan = await SegmentedDownloader.ProbeAsync(http, server.UrlWithCredentials("alice", "s3cret"));

        Assert.Equal(length, plan.TotalSize);
        Assert.True(plan.AcceptRanges);
        Assert.DoesNotContain("alice", plan.Url, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("s3cret", plan.Url, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith("/pub/file.bin", plan.Url);
        Assert.Contains("alice", server.Users);
        Assert.Contains("s3cret", server.Passwords);
        Assert.True(server.SawRest);
    }

    [Fact]
    public async Task Download_Segmented_MatchesContent()
    {
        var length = 8L << 20;
        var data = TestContent.MakeContent(length, Seed);
        await using var server = new FtpTestServer(data);
        using var http = new HttpClient();
        var plan = await SegmentedDownloader.ProbeAsync(http, server.Url);
        var dir = NewTempDir();
        var target = Path.Combine(dir, "file.bin");
        try
        {
            var downloader = new SegmentedDownloader(
                FtpProtocol.CreateRangeSource(server.Url, FtpCredentials.Anonymous),
                plan, Path.Combine(dir, "file.json"),
                new SegmentedDownloaderOptions { ConnectionCount = 4 });

            var result = await downloader.RunAsync(target);

            Assert.True(result.Completed);
            Assert.Equal(TestContent.Sha256Of(length, Seed), await Sha256Async(target));
            Assert.True(server.Transfers >= 4, $"expected several RETR transfers, saw {server.Transfers}");
            Assert.True(server.SawRest, "segmented FTP must use REST offsets");
        }
        finally
        {
            TryDeleteDir(dir);
        }
    }

    [Fact]
    public async Task Download_Resume_FromJournal_KeepsPrefixAndCompletes()
    {
        var length = 4L << 20;
        var data = TestContent.MakeContent(length, Seed);
        await using var server = new FtpTestServer(data);
        using var http = new HttpClient();
        var plan = await SegmentedDownloader.ProbeAsync(http, server.Url);
        Assert.True(plan.AcceptRanges);
        Assert.True(plan.Segments.Count > 2);

        var first = plan.Segments[0];
        var second = plan.Segments[1];
        first.Status = SegmentStatus.Completed;
        first.Downloaded = first.End - first.Start + 1;
        second.Status = SegmentStatus.Pending;
        second.Downloaded = (second.End - second.Start + 1) / 2;

        var dir = NewTempDir();
        var target = Path.Combine(dir, "file.bin");
        var journal = Path.Combine(dir, "file.json");
        try
        {
            using (var fs = new FileStream(target, FileMode.Create, FileAccess.Write))
            {
                fs.SetLength(length);
            }
            WriteRange(target, data, first.Start, first.Downloaded);
            WriteRange(target, data, second.Start, second.Downloaded);
            File.WriteAllText(journal, JsonSerializer.Serialize(plan));

            var downloader = new SegmentedDownloader(
                FtpProtocol.CreateRangeSource(server.Url, FtpCredentials.Anonymous),
                plan, journal,
                new SegmentedDownloaderOptions { ConnectionCount = 8 });

            var result = await downloader.RunAsync(target);

            Assert.True(result.Completed);
            Assert.Equal(TestContent.Sha256Of(length, Seed), await Sha256Async(target));
            Assert.True(server.RestMax >= second.Start + second.Downloaded,
                $"resume REST offset was {server.RestMax}, expected at least {second.Start + second.Downloaded}");
        }
        finally
        {
            TryDeleteDir(dir);
        }
    }

    [Fact]
    public async Task Download_WithoutRest_ReplaysPrefixAndCompletes()
    {
        var length = 1L << 20;
        var data = TestContent.MakeContent(length, Seed);
        await using var server = new FtpTestServer(data, supportRest: false);
        using var http = new HttpClient();
        var plan = await SegmentedDownloader.ProbeAsync(http, server.Url);

        Assert.False(plan.AcceptRanges);
        Assert.Single(plan.Segments);

        var prefix = 300_000L;
        plan.Segments[0].Downloaded = prefix;

        var dir = NewTempDir();
        var target = Path.Combine(dir, "file.bin");
        try
        {
            using (var fs = new FileStream(target, FileMode.Create, FileAccess.Write))
            {
                fs.SetLength(length);
            }
            WriteRange(target, data, 0, prefix);

            var downloader = new SegmentedDownloader(
                FtpProtocol.CreateRangeSource(server.Url, FtpCredentials.Anonymous),
                plan, Path.Combine(dir, "file.json"),
                new SegmentedDownloaderOptions { ConnectionCount = 4 });

            var result = await downloader.RunAsync(target);

            Assert.True(result.Completed);
            Assert.Equal(TestContent.Sha256Of(length, Seed), await Sha256Async(target));
            Assert.False(server.SawRest, "the server never accepted REST");
        }
        finally
        {
            TryDeleteDir(dir);
        }
    }

    [Fact]
    public async Task Download_ActiveMode_UsedWhenPassiveIsRefused()
    {
        var length = 1L << 20;
        var data = TestContent.MakeContent(length, Seed);
        await using var server = new FtpTestServer(data, refusePassive: true);
        using var http = new HttpClient();
        var plan = await SegmentedDownloader.ProbeAsync(http, server.Url);
        Assert.True(plan.AcceptRanges);

        var dir = NewTempDir();
        var target = Path.Combine(dir, "file.bin");
        try
        {
            var downloader = new SegmentedDownloader(
                FtpProtocol.CreateRangeSource(server.Url, FtpCredentials.Anonymous),
                plan, Path.Combine(dir, "file.json"),
                new SegmentedDownloaderOptions { ConnectionCount = 2 });

            var result = await downloader.RunAsync(target);

            Assert.True(result.Completed);
            Assert.Equal(TestContent.Sha256Of(length, Seed), await Sha256Async(target));
            Assert.True(server.PortCommands > 0, "client must fall back to PORT when PASV is refused");
        }
        finally
        {
            TryDeleteDir(dir);
        }
    }

    [Fact]
    public void Credentials_PreferExplicitThenUrlThenAnonymous()
    {
        var uri = new Uri("ftp://bob:pw@example.com/file.bin");
        Assert.Equal(new FtpCredentials("alice", "secret"), FtpCredentials.Resolve(uri, "alice", "secret"));
        Assert.Equal(new FtpCredentials("bob", "pw"), FtpCredentials.Resolve(uri));
        Assert.Equal(FtpCredentials.Anonymous, FtpCredentials.Resolve(new Uri("ftp://example.com/file.bin")));
    }

    [Fact]
    public async Task Probe_WithoutSize_ReportsFriendlyError()
    {
        await using var server = new FtpTestServer(new byte[1024], refuseSize: true);
        using var http = new HttpClient();

        var ex = await Assert.ThrowsAsync<FtpProtocolException>(
            () => SegmentedDownloader.ProbeAsync(http, server.Url));

        Assert.Contains("SIZE", ex.Message);
    }

    [Fact]
    public async Task Download_EpsvReplyToPasv_IsAccepted()
    {
        var length = 1L << 20;
        var data = TestContent.MakeContent(length, Seed);
        await using var server = new FtpTestServer(data, replyEpsv: true);
        using var http = new HttpClient();
        var plan = await SegmentedDownloader.ProbeAsync(http, server.Url);

        var dir = NewTempDir();
        var target = Path.Combine(dir, "file.bin");
        try
        {
            var downloader = new SegmentedDownloader(
                FtpProtocol.CreateRangeSource(server.Url, FtpCredentials.Anonymous),
                plan, Path.Combine(dir, "file.json"),
                new SegmentedDownloaderOptions { ConnectionCount = 2 });

            var result = await downloader.RunAsync(target);

            Assert.True(result.Completed);
            Assert.Equal(TestContent.Sha256Of(length, Seed), await Sha256Async(target));
        }
        finally
        {
            TryDeleteDir(dir);
        }
    }

    private static string NewTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"gannet-ftp-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void WriteRange(string path, byte[] source, long start, long count)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
        fs.Position = start;
        fs.Write(source, (int)start, (int)count);
    }

    private static async Task<string> Sha256Async(string path)
    {
        await using var fs = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(fs)).ToLowerInvariant();
    }

    private static void TryDeleteDir(string dir)
    {
        try { Directory.Delete(dir, recursive: true); } catch { }
    }
}
