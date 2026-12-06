using System;
using System.Linq;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.57 (Feature F16 / C1, spec - "Separate Torrent Engine Process"):
// pins the role enum ordinals and the HTTP-engine role-defining argument
// contract (the base launcher owns the RPC flags).
public sealed class Aria2EngineRoleAndHttpArgsTests
{
    [Fact]
    public void Aria2EngineRole_Ordinals_MatchTheSpec()
    {
        Assert.Equal(0, (int)Aria2EngineRole.Torrent);
        Assert.Equal(1, (int)Aria2EngineRole.Http);
        Assert.Equal(2, (int)Aria2EngineRole.MetadataProbe);
    }

    [Fact]
    public void HttpEngineArgs_ContainExactlyTheRoleFlags_AndNoBitTorrentSurface()
    {
        var args = HttpEngineStartupOptions.Build(@"C:\profile\sessions\http-engine.session");

        Assert.Contains("--enable-dht=false", args);
        Assert.Contains("--enable-dht6=false", args);
        Assert.Contains("--bt-enable-lpd=false", args);
        Assert.Contains("--enable-peer-exchange=false", args);
        Assert.Contains("--pause=true", args);

        var saveSession = Assert.Single(args, a => a.StartsWith("--save-session=", StringComparison.Ordinal));
        Assert.Equal("--save-session=C:/profile/sessions/http-engine.session", saveSession);

        // NEVER any BitTorrent surface or RPC collision on the HTTP lane.
        var joined = string.Join("\n", args);
        foreach (var forbidden in new[]
        {
            "enable-dht=true", "enable-dht6=true", "bt-enable-lpd=true", "enable-peer-exchange=true",
            "dht.dat", "dht6.dat", "listen-port=", "dht-listen-port=",
            "rpc-listen-port=", "rpc-secret=", "enable-rpc="
        })
        {
            Assert.DoesNotContain(forbidden, joined);
        }
    }

    [Fact]
    public void SessionFileName_DistinguishesTheLanes()
    {
        Assert.Equal("torrent-engine.session", HttpEngineStartupOptions.SessionFileName(Aria2EngineRole.Torrent));
        Assert.Equal("http-engine.session", HttpEngineStartupOptions.SessionFileName(Aria2EngineRole.Http));
        var path = HttpEngineStartupOptions.SessionFilePath(@"C:\x", Aria2EngineRole.Http);
        Assert.EndsWith(System.IO.Path.Combine("sessions", "http-engine.session"), path);
    }

    [Fact]
    public void HttpEngineArgs_ForwardSlashSessionPath_IsUsedVerbatim()
    {
        var args = HttpEngineStartupOptions.Build(@"C:/profile/sessions/http-engine.session");
        Assert.Single(args, a => a == "--save-session=C:/profile/sessions/http-engine.session");
    }

    [Fact]
    public void HttpEngineArgs_InterfaceOverride_IsAddedVerbatim()
    {
        var args = HttpEngineStartupOptions.Build(@"C:\s\http-engine.session", "10.0.0.7");
        Assert.Contains("--interface=10.0.0.7", args);
    }
}
