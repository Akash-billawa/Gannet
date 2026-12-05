using System.Linq;
using System.Text.Json;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.58 (Feature F17 / C2, spec - "Peer and Tracker Inspector UI",
// AT-10 + Page 4/8/14/18/20/23): pins the peer parser, the bitfield
// progress computation, the private-torrent discovery lock, the peerId
// escaping (Safety Invariant 5) and the tier redaction contract.
public sealed class TorrentPeerInspectorTests
{
    [Fact]
    public void ParseGetPeersJson_ParsesTwoMixedPeers_AndBitfieldProgress()
    {
        const string json = """
        [
          { "ip": "127.0.0.1", "port": "6977", "peerId": "-qB0001-abcdefg",
            "bitfield": "ffff", "downloadSpeed": "51200", "uploadSpeed": "0",
            "seeder": "true", "amChoking": "false", "peerChoking": "false" },
          { "ip": "10.0.0.9", "port": "6881", "peerId": "-AZ1234-zzzzz",
            "bitfield": "f000", "downloadSpeed": "4096", "uploadSpeed": "2048",
            "seeder": "false", "amChoking": "true", "peerChoking": "true" }
        ]
        """;
        var parsed = JsonSerializer.Deserialize<JsonElement>(json);
        var peers = TorrentPeerInspector.ParseGetPeersJson(parsed);

        Assert.Equal(2, peers.Count);
        var seeder = peers[0];
        Assert.True(seeder.IsSeeder);
        Assert.Equal("127.0.0.1:6977", seeder.Endpoint);
        Assert.Equal(51200, seeder.DownloadSpeedBytes);
        Assert.Equal(100d, seeder.ProgressPercent, 1); // "ffff" -> every bit set

        var leecher = peers[1];
        Assert.False(leecher.IsSeeder);
        Assert.Equal(25d, leecher.ProgressPercent, 1); // "f000" -> one nibble set in 4
        Assert.True(leecher.AmChoking);
        Assert.True(leecher.PeerChoking);
        Assert.Equal(4096, leecher.DownloadSpeedBytes);
        Assert.Equal(2048, leecher.UploadSpeedBytes);
    }

    [Fact]
    public void ParseGetPeersJson_NeverThrows_OnMalformedAndPartialEntries()
    {
        const string json = """
        [
          { "ip": "1.2.3.4", "port": "9999" },
          "i am not an object",
          { "port": "6881" },
          { "ip": "", "port": "0" }
        ]
        """;
        var parsed = JsonSerializer.Deserialize<JsonElement>(json);
        // Must not throw; only entries with an IP survive.
        var peers = TorrentPeerInspector.ParseGetPeersJson(parsed);
        Assert.Single(peers);
        Assert.Equal("1.2.3.4:9999", peers[0].Endpoint);
        Assert.Equal(0d, peers[0].ProgressPercent, 1);

        var empty = JsonSerializer.Deserialize<JsonElement>("[]");
        Assert.Empty(TorrentPeerInspector.ParseGetPeersJson(empty));

        var notArray = JsonSerializer.Deserialize<JsonElement>("{\"a\":1}");
        Assert.Empty(TorrentPeerInspector.ParseGetPeersJson(notArray));
    }

    [Fact]
    public void PeerId_ControlCharacters_AreEscaped_PerSafetyInvariant5()
    {
        var sanitized = TorrentPeerInspector.SanitizeClientId("peer\u0001id\u007fdel\u202eel");
        Assert.DoesNotContain('\u0001', sanitized);
        Assert.DoesNotContain('\u007f', sanitized);
        Assert.DoesNotContain('\u202e', sanitized);
        Assert.Contains("\\u0001", sanitized);
        Assert.Contains("\\u007F", sanitized);
        Assert.Contains("\\u202E", sanitized);
    }

    [Fact]
    public void BuildDiscoveryStatus_PrivateTorrent_ShowsOffPrivate_EvenWithGlobalOn()
    {
        var settings = new TorrentSettings
        {
            EnableDht = true,
            EnablePeerExchange = true,
            EnableLocalPeerDiscovery = true
        };
        var (dht, pex, lpd) = TorrentPeerInspector.BuildDiscoveryStatus(settings, isPrivate: true);
        Assert.Equal("Off (Private torrent)", dht);
        Assert.Equal("Off (Private torrent)", pex);
        Assert.Equal("Off (Private torrent)", lpd);
    }

    [Fact]
    public void BuildDiscoveryStatus_PublicTorrent_ReflectsGlobalSettings()
    {
        var all = new TorrentSettings { EnableDht = true, EnablePeerExchange = true, EnableLocalPeerDiscovery = true };
        Assert.Equal("On", TorrentPeerInspector.BuildDiscoveryStatus(all, false).DhtStatus);
        Assert.Equal("On", TorrentPeerInspector.BuildDiscoveryStatus(all, false).PexStatus);
        Assert.Equal("On", TorrentPeerInspector.BuildDiscoveryStatus(all, false).LpdStatus);

        var some = new TorrentSettings { EnableDht = false, EnablePeerExchange = true, EnableLocalPeerDiscovery = false };
        Assert.Equal("Off", TorrentPeerInspector.BuildDiscoveryStatus(some, false).DhtStatus);
        Assert.Equal("On", TorrentPeerInspector.BuildDiscoveryStatus(some, false).PexStatus);
        Assert.Equal("Off", TorrentPeerInspector.BuildDiscoveryStatus(some, false).LpdStatus);
    }

    [Fact]
    public void FormatPeerLine_EmitsSeederAndChokeDistinctly()
    {
        var line = TorrentPeerInspector.FormatPeerLine(new TorrentPeerEntry(
            "127.0.0.1", 6977, "127.0.0.1:6977", IsSeeder: true,
            DownloadSpeedBytes: 51200, UploadSpeedBytes: 0,
            AmChoking: false, PeerChoking: true, ProgressPercent: 100d,
            ClientOrPeerId: "-qB0001-"));
        Assert.Contains("127.0.0.1:6977", line);
        Assert.Contains("Seeder", line);
        Assert.Contains("50.0 KB/s", line);
        Assert.Contains("Progress: 100%", line);
        Assert.Contains("Open/PeerChoking", line);
    }

    [Fact]
    public void FormatSpeed_FormatsAllMagnitudeBands()
    {
        Assert.Equal("512 B/s", TorrentPeerInspector.FormatSpeed(512));
        Assert.Equal("50.0 KB/s", TorrentPeerInspector.FormatSpeed(51200));
        Assert.Equal("2.0 MB/s", TorrentPeerInspector.FormatSpeed(2 * 1024 * 1024));
        Assert.Equal("1.0 GB/s", TorrentPeerInspector.FormatSpeed(1024L * 1024 * 1024));
    }

    [Fact]
    public void RedactUrlForDisplay_PasskeyAndToken_NeverLeaveTheScreenClear()
    {
        var bt = TorrentPeerInspector.RedactUrlForDisplay(
            "http://tracker.example/announce?passkey=SUPER_SECRET_PASSKEY_999&uid=42");
        Assert.DoesNotContain("SUPER_SECRET_PASSKEY_999", bt);
        Assert.Contains("[REDACTED]", bt);
        Assert.Contains("uid=42", bt);
        Assert.Contains("tracker.example", bt);

        var path = TorrentPeerInspector.RedactUrlForDisplay(
            "https://private.tracker.org/0123456789abcdef0123456789abcdef/announce");
        Assert.DoesNotContain("0123456789abcdef0123456789abcdef", path);
        Assert.Contains("[REDACTED]", path);
        Assert.Contains("private.tracker.org", path);
    }
}
