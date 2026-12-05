using System.Security.Cryptography;
using Gannet.Core.Engine;

namespace Gannet.Core.Tests;

[Collection("LoopbackSerial")]
public class FtpProxyTests
{
    private const int Seed = 41;

    [Theory]
    [InlineData(FtpProxyKind.HttpConnect)]
    [InlineData(FtpProxyKind.Socks4)]
    [InlineData(FtpProxyKind.Socks4a)]
    [InlineData(FtpProxyKind.Socks5)]
    public async Task ProbeAndSegmentedDownload_WorkThroughProxy(FtpProxyKind kind)
    {
        var length = 4L << 20;
        var content = TestContent.MakeContent(length, Seed);
        await using var server = new FtpTestServer(content);
        await using var proxy = new FtpProxyTestServer(kind);
        var settings = new FtpProxySettings(kind, "127.0.0.1", proxy.Port);
        var url = server.Url;

        using var http = new HttpClient();
        var plan = await SegmentedDownloader.ProbeAsync(http, url, null, ftpProxy: settings);
        Assert.Equal(length, plan.TotalSize);
        Assert.True(proxy.Connections > 0);

        var dir = NewTempDir();
        try
        {
            var target = Path.Combine(dir, "file.bin");
            var downloader = new SegmentedDownloader(
                FtpProtocol.CreateRangeSource(url, FtpCredentials.Anonymous, settings),
                plan,
                Path.Combine(dir, "file.json"),
                new SegmentedDownloaderOptions { ConnectionCount = 3 });

            var result = await downloader.RunAsync(target);

            Assert.True(result.Completed);
            Assert.Equal(TestContent.Sha256Of(length, Seed), await Sha256Async(target));
            Assert.True(server.Transfers >= 2, $"expected proxied transfers, saw {server.Transfers}");
        }
        finally
        {
            TryDeleteDir(dir);
        }
    }

    [Fact]
    public async Task EpsvPassiveReply_WorksThroughHttpConnectProxy()
    {
        var content = TestContent.MakeContent(96 * 1024, Seed);
        await using var server = new FtpTestServer(content, replyEpsv: true);
        await using var proxy = new FtpProxyTestServer(FtpProxyKind.HttpConnect);
        var settings = new FtpProxySettings(FtpProxyKind.HttpConnect, "127.0.0.1", proxy.Port);
        var source = FtpProtocol.CreateRangeSource(
            server.Url, FtpCredentials.Anonymous, settings);

        await using var stream = await source.OpenAsync(0, content.Length - 1, CancellationToken.None);
        using var received = new MemoryStream();
        await stream.CopyToAsync(received);

        Assert.Equal(content, received.ToArray());
        Assert.True(proxy.Connections >= 2);
    }

    [Fact]
    public async Task HttpConnect_UsesProxyCredentials()
    {
        var content = TestContent.MakeContent(64 * 1024, Seed);
        await using var server = new FtpTestServer(content);
        await using var proxy = new FtpProxyTestServer(
            FtpProxyKind.HttpConnect, "alice", "s3cret");
        var settings = new FtpProxySettings(
            FtpProxyKind.HttpConnect, "127.0.0.1", proxy.Port, "alice", "s3cret");

        var plan = await FtpProtocol.ProbeAsync(server.Url, FtpCredentials.Anonymous, settings);

        Assert.Equal(content.Length, plan.TotalSize);
        Assert.True(proxy.Connections > 0);
    }

    [Fact]
    public async Task Proxy_DoesNotFallBackToActiveMode()
    {
        var content = TestContent.MakeContent(32 * 1024, Seed);
        await using var server = new FtpTestServer(content, refusePassive: true);
        await using var proxy = new FtpProxyTestServer(FtpProxyKind.HttpConnect);
        var settings = new FtpProxySettings(FtpProxyKind.HttpConnect, "127.0.0.1", proxy.Port);

        await Assert.ThrowsAsync<FtpProtocolException>(async () =>
        {
            var source = FtpProtocol.CreateRangeSource(
                server.Url, FtpCredentials.Anonymous, settings);
            await using var stream = await source.OpenAsync(0, 1, CancellationToken.None);
        });

        Assert.Equal(0, server.PortCommands);
    }

    [Fact]
    public async Task Listing_WorksThroughHttpConnectProxy()
    {
        await using var server = new FtpTestServer(Array.Empty<byte>(), entries:
        [
            new FtpTestServer.FtpTestEntry("file.bin", IsDirectory: false, Size: 4)
        ]);
        await using var proxy = new FtpProxyTestServer(FtpProxyKind.HttpConnect);
        var settings = new FtpProxySettings(FtpProxyKind.HttpConnect, "127.0.0.1", proxy.Port);
        var directory = new Uri($"ftp://127.0.0.1:{server.Port}/pub/");

        var listing = await FtpListingClient.ListAsync(
            directory, FtpCredentials.Anonymous, settings);

        Assert.Single(listing.Entries);
        Assert.Equal("file.bin", listing.Entries[0].Name);
        Assert.True(proxy.Connections >= 2);
    }

    private static string NewTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(),
            "gannet-ftp-proxy-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static async Task<string> Sha256Async(string path)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream)).ToLowerInvariant();
    }

    private static void TryDeleteDir(string dir)
    {
        try { Directory.Delete(dir, recursive: true); } catch { }
    }
}
