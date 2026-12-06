using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.42 (Feature F1 / A1): pins the exact aria2 startup arguments the
// engine child is spawned with for the Engine-restart-scope settings.
// The startup command line is golden-testable by design: a restart with
// unchanged settings must reproduce a byte-identical command line.
public sealed class TorrentEngineStartupOptionsTests
{
    [Fact]
    public void RangeMode_EmitsBothRangeFlags()
    {
        var s = new TorrentSettings { PortMode = TorrentPortMode.Range, ListenPortMin = 6881, ListenPortMax = 6999 };

        var args = TorrentEngineStartupOptions.Build(s);

        Assert.Contains("--listen-port=6881-6999", args);
        Assert.Contains("--dht-listen-port=6881-6999", args);
    }

    [Fact]
    public void RangeMode_ClampedAndNormalized()
    {
        var s = new TorrentSettings { PortMode = TorrentPortMode.Range, ListenPortMin = 90000, ListenPortMax = 100 };

        var args = TorrentEngineStartupOptions.Build(s);

        // min clamps to 65535, max clamps to >= min (never inverted).
        Assert.Contains("--listen-port=65535-65535", args);
        Assert.Contains("--dht-listen-port=65535-65535", args);
    }

    [Fact]
    public void FixedMode_EmitsSingleConfiguredPorts()
    {
        var s = new TorrentSettings { PortMode = TorrentPortMode.Fixed, FixedTcpPort = 6889, FixedUdpPort = 6890 };

        var args = TorrentEngineStartupOptions.Build(s);

        Assert.Contains("--listen-port=6889", args);
        Assert.Contains("--dht-listen-port=6890", args);
        // Range flags must not appear in Fixed mode.
        foreach (var a in args)
        {
            if (a.StartsWith("--listen-port=", StringComparison.Ordinal))
            {
                Assert.DoesNotContain('-', a.Substring("--listen-port=".Length));
            }
        }
    }

    [Fact]
    public void BooleanFlags_EmitExplicitTrueFalse()
    {
        var defaults = new TorrentSettings();
        var args = TorrentEngineStartupOptions.Build(defaults);
        Assert.Contains("--enable-dht=true", args);
        Assert.Contains("--enable-dht6=false", args);
        Assert.Contains("--disable-ipv6=false", args);
        Assert.Contains("--bt-detach-seed-only=true", args);

        var on = new TorrentSettings
        {
            EnableDht = false,
            EnableDht6 = true,
            DisableIpv6 = true,
            SeedDetachFromQueue = false,
        };
        var args2 = TorrentEngineStartupOptions.Build(on);
        Assert.Contains("--enable-dht=false", args2);
        Assert.Contains("--enable-dht6=true", args2);
        Assert.Contains("--disable-ipv6=true", args2);
        Assert.Contains("--bt-detach-seed-only=false", args2);
    }

    [Fact]
    public void DiskCache_AlwaysEmittedWithMegabyteSuffix_ZeroAllowed()
    {
        var d = TorrentEngineStartupOptions.Build(new TorrentSettings { DiskCacheMegabytes = 16 });
        Assert.Contains("--disk-cache=16M", d);

        var zero = TorrentEngineStartupOptions.Build(new TorrentSettings { DiskCacheMegabytes = 0 });
        Assert.Contains("--disk-cache=0M", zero);
    }

    [Fact]
    public void AutoSaveInterval_ClampedToAria2Range()
    {
        var high = TorrentEngineStartupOptions.Build(new TorrentSettings { ControlFileSaveIntervalSeconds = 999 });
        Assert.Contains("--auto-save-interval=600", high);

        var normal = TorrentEngineStartupOptions.Build(new TorrentSettings { ControlFileSaveIntervalSeconds = 60 });
        Assert.Contains("--auto-save-interval=60", normal);

        var zero = TorrentEngineStartupOptions.Build(new TorrentSettings { ControlFileSaveIntervalSeconds = 0 });
        Assert.Contains("--auto-save-interval=0", zero);
    }

    [Fact]
    public void Interface_EmittedOnlyWhenConfigured()
    {
        var empty = TorrentEngineStartupOptions.Build(new TorrentSettings { BindInterface = "" });
        Assert.DoesNotContain(empty, a => a.StartsWith("--interface=", StringComparison.Ordinal));

        var half = TorrentEngineStartupOptions.Build(new TorrentSettings { BindInterface = "   " });
        Assert.DoesNotContain(half, a => a.StartsWith("--interface=", StringComparison.Ordinal));

        var bound = TorrentEngineStartupOptions.Build(new TorrentSettings { BindInterface = " 192.168.1.10 " });
        Assert.Contains("--interface=192.168.1.10", bound);
    }

    [Fact]
    public void DhtRoutingTableFile_BlankResolvesProfileDefaults()
    {
        var empty = TorrentEngineStartupOptions.Build(new TorrentSettings { DhtRoutingTableFile = "" });
        Assert.Contains($"--dht-file-path={System.IO.Path.Combine(Gannet.Core.Engine.ProfileRoot.Root, "dht.dat")}", empty);
        Assert.Contains($"--dht-file-path6={System.IO.Path.Combine(Gannet.Core.Engine.ProfileRoot.Root, "dht6.dat")}", empty);

        var table = TorrentEngineStartupOptions.Build(new TorrentSettings { DhtRoutingTableFile = "C:\\Gannet\\my-dht.dat" });
        Assert.Contains("--dht-file-path=C:\\Gannet\\my-dht.dat", table);
        Assert.Contains("--dht-file-path6=C:\\Gannet\\my-dht6.dat", table);
    }

    [Fact]
    public void Flags_AreDeterministic_SameInputsSameCommandLine()
    {
        var a = new TorrentSettings { PortMode = TorrentPortMode.Fixed, FixedTcpPort = 7000, FixedUdpPort = 7001, EnableDht6 = true };
        var b = new TorrentSettings { PortMode = TorrentPortMode.Fixed, FixedTcpPort = 7000, FixedUdpPort = 7001, EnableDht6 = true };

        Assert.Equal(TorrentEngineStartupOptions.Build(a), TorrentEngineStartupOptions.Build(b));
    }
}
