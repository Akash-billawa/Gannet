using System;
using Xunit;

namespace Gannet.Shell.Tests;

public sealed class QrPublicTunnelTests
{
    [Fact]
    public void ParsePublicUrls_ExtractsBothPinggyDomainsIgnoresDashboardAndDedupes()
    {
        const string banner = """
            You are not authenticated.
            Your tunnel will expire in 60 minutes.
            Visit dashboard: https://dashboard.pinggy.io for stats.
            http://ignored-insecure.free.pinggy.net
            https://abc-1-2-3-4.free.pinggy.net/
            Banner text -> https://abc-1-2-3-4.run.pinggy-free.link/some/path?x=1 <- trailing text
            Duplicate: https://abc-1-2-3-4.free.pinggy.net
            Second link again: https://ABC-1-2-3-4.run.pinggy-free.link
            """;

        var urls = QrPublicTunnel.ParsePublicUrls(banner);

        Assert.Equal(2, urls.Count);
        Assert.Equal("https://abc-1-2-3-4.free.pinggy.net", urls[0]);
        Assert.Equal("https://abc-1-2-3-4.run.pinggy-free.link", urls[1]);
        Assert.DoesNotContain(urls, u => u.Contains("dashboard.pinggy.io", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void NormalizeBaseUrl_TrimsTrailingSlashAndRejectsInvalidUrls()
    {
        Assert.Equal(
            "https://abc-1-2-3-4.free.pinggy.net",
            QrPublicTunnel.NormalizeBaseUrl("  https://abc-1-2-3-4.free.pinggy.net///  "));

        Assert.Equal(
            "https://abc-1-2-3-4.run.pinggy-free.link",
            QrPublicTunnel.NormalizeBaseUrl("https://abc-1-2-3-4.run.pinggy-free.link/extra/path"));

        Assert.Throws<ArgumentException>(() => QrPublicTunnel.NormalizeBaseUrl("http://abc.free.pinggy.net"));
        Assert.Throws<ArgumentException>(() => QrPublicTunnel.NormalizeBaseUrl("/relative/path"));
        Assert.Throws<ArgumentException>(() => QrPublicTunnel.NormalizeBaseUrl("not a url"));
        Assert.Throws<ArgumentException>(() => QrPublicTunnel.NormalizeBaseUrl("https://abc.free.pinggy.net/?q=1"));
        Assert.Throws<ArgumentException>(() => QrPublicTunnel.NormalizeBaseUrl("https://abc.free.pinggy.net/#frag"));
        Assert.Throws<ArgumentException>(() => QrPublicTunnel.NormalizeBaseUrl(""));
    }

    [Fact]
    public void BuildSshArguments_ContainsExpectedOpenSshFlagsAndTarget()
    {
        const string keyPath = @"C:\Users\Test\AppData\Local\Gannet\tunnel\id_ed25519";
        const string knownHostsPath = @"C:\Users\Test\AppData\Local\Gannet\tunnel\known_hosts";

        var args = QrPublicTunnel.BuildSshArguments(keyPath, knownHostsPath, 23456);

        Assert.Contains("-T", args);
        Assert.Contains("-p", args);
        Assert.Contains("443", args);
        Assert.Contains("-i", args);
        Assert.Contains(keyPath, args);
        Assert.Contains("-R0:127.0.0.1:23456", args);
        Assert.Contains("-o", args);
        Assert.Contains("BatchMode=yes", args);
        Assert.Contains("StrictHostKeyChecking=accept-new", args);
        Assert.Contains($"UserKnownHostsFile={knownHostsPath}", args);
        Assert.Contains("a.pinggy.io", args);
    }
}
