using System.Security.Cryptography;
using System.Text;
using Gannet.Core.Engine;

namespace Gannet.Core.Tests;

public sealed class TorrentGoldenOptionMapTests
{
    private static string InfoHashFor(TorrentSettings settings)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(settings, System.Text.Json.JsonSerializerOptions.Default);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))).ToLowerInvariant();
    }

    private static string GoldenFor(TorrentSettings settings, bool isPrivate)
    {
        var result = TorrentOptionBuilder.Build(settings, isPrivate);
        var ordered = result.Options
            .Where(kvp => !string.IsNullOrEmpty(kvp.Value))
            .OrderBy(kvp => kvp.Key, StringComparer.Ordinal)
            .Select(kvp => $"{kvp.Key}={kvp.Value}");
        return string.Join("\n", ordered);
    }

    [Fact]
    public void Golden_DefaultProfile_MatchesCapturedBaseline()
    {
        var settings = new TorrentSettings();
        var actual = GoldenFor(settings, isPrivate: false);
        const string expected =
"""
auto-save-interval=60
bt-detach-seed-only=true
bt-enable-lpd=false
bt-max-open-files=100
bt-max-peers=55
bt-min-crypto-level=plain
bt-request-peer-speed-limit=50K
bt-require-crypto=false
bt-save-metadata=true
bt-tracker-connect-timeout=60
bt-tracker-timeout=60
dht-listen-port=6881-6999
disk-cache=16
enable-dht=true
enable-dht6=false
enable-peer-exchange=true
file-allocation=none
follow-torrent=mem
listen-port=6881-6999
max-download-limit=0
max-overall-download-limit=0
max-overall-upload-limit=0
max-upload-limit=0
seed-time=0
""";
        Assert.Equal(expected.Replace("\r\n", "\n"), actual.Replace("\r\n", "\n"));
    }

    [Fact]
    public void Golden_FastPreset_MatchesCapturedBaseline()
    {
        var settings = new TorrentSettings
        {
            MaxPeersPerTorrent = 100,
            RequestPeerSpeedLimitKbps = 10 * 1024,
            OverallUploadLimitBytes = 80 * 1024 * 1024
        };
        var actual = GoldenFor(settings, isPrivate: false);
        var expected =
"""
auto-save-interval=60
bt-detach-seed-only=true
bt-enable-lpd=false
bt-max-open-files=100
bt-max-peers=100
bt-min-crypto-level=plain
bt-request-peer-speed-limit=10240K
bt-require-crypto=false
bt-save-metadata=true
bt-tracker-connect-timeout=60
bt-tracker-timeout=60
dht-listen-port=6881-6999
disk-cache=16
enable-dht=true
enable-dht6=false
enable-peer-exchange=true
file-allocation=none
follow-torrent=mem
listen-port=6881-6999
max-download-limit=0
max-overall-download-limit=0
max-overall-upload-limit=83886080
max-upload-limit=0
seed-time=0
""";
        Assert.Equal(expected.Replace("\r\n", "\n"), actual.Replace("\r\n", "\n"));
    }

    [Fact]
    public void Golden_PrivateTrackersPreset_MatchesCapturedBaseline()
    {
        var settings = new TorrentSettings
        {
            SeedGoal = TorrentSeedGoalMode.UntilRatio,
            SeedRatio = 1.0,
            MaxPeersPerTorrent = 55,
            RequestPeerSpeedLimitKbps = 50,
            OverallUploadLimitBytes = 80 * 1024 * 1024
        };
        var actual = GoldenFor(settings, isPrivate: false);
        var expected =
"""
auto-save-interval=60
bt-detach-seed-only=true
bt-enable-lpd=false
bt-max-open-files=100
bt-max-peers=55
bt-min-crypto-level=plain
bt-request-peer-speed-limit=50K
bt-require-crypto=false
bt-save-metadata=true
bt-tracker-connect-timeout=60
bt-tracker-timeout=60
dht-listen-port=6881-6999
disk-cache=16
enable-dht=true
enable-dht6=false
enable-peer-exchange=true
file-allocation=none
follow-torrent=mem
listen-port=6881-6999
max-download-limit=0
max-overall-download-limit=0
max-overall-upload-limit=83886080
max-upload-limit=0
seed-ratio=1
""";
        Assert.Equal(expected.Replace("\r\n", "\n"), actual.Replace("\r\n", "\n"));
    }

    [Fact]
    public void Golden_PrivateTorrent_MatchesCapturedBaseline()
    {
        var settings = new TorrentSettings
        {
            SeedGoal = TorrentSeedGoalMode.UntilRatio,
            SeedRatio = 1.0
        };
        var actual = GoldenFor(settings, isPrivate: true);
        const string expected =
"""
auto-save-interval=60
bt-detach-seed-only=true
bt-enable-lpd=false
bt-max-open-files=100
bt-max-peers=55
bt-min-crypto-level=plain
bt-request-peer-speed-limit=50K
bt-require-crypto=false
bt-save-metadata=true
bt-tracker-connect-timeout=60
bt-tracker-timeout=60
dht-listen-port=6881-6999
disk-cache=16
enable-dht=false
enable-dht6=false
enable-peer-exchange=false
file-allocation=none
follow-torrent=mem
listen-port=6881-6999
max-download-limit=0
max-overall-download-limit=0
max-overall-upload-limit=0
max-upload-limit=0
seed-ratio=1
""";
        Assert.Equal(expected.Replace("\r\n", "\n"), actual.Replace("\r\n", "\n"));
    }
}