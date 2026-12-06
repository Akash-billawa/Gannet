using System.IO;
using System.Text;
using System.Text.Json;
using Gannet.Core.Configuration;
using Gannet.Core.Engine;

namespace Gannet.Core.Tests;

// TASK 0.61 (Feature F20 / C5, spec - "Redacted Settings Export & Import"):
// unit pins for the export/import round trip and the redaction contract.
public sealed class TorrentSettingsExportImportTests
{
    private const string Secret = "SECRET_EXPORT_061";

    [Fact]
    public void Export_RoundTrip_RedactsTrackers_AndReimportsCleanly()
    {
        var settings = MakeNonDefaultSettings();
        settings.FallbackTrackers = $"http://tracker.example/announce?passkey={Secret},udp://open.tracker:1337/announce";
        settings.ExcludedTrackers = $"*,http://excluded.example/announce?auth={Secret},udp://public.tracker:1337/announce";

        var json = TorrentSettingsExportImportService.ExportRedactedJson(settings);

        Assert.Contains("[REDACTED]", json, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, json, StringComparison.Ordinal);
        Assert.Contains("udp://open.tracker:1337/announce", json, StringComparison.Ordinal);

        var result = TorrentSettingsExportImportService.ImportFromJson(json);

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Equal(2, result.StrippedRedactedTrackersCount);
        // Fallback kept only the clean public tracker; Excluded kept '*' and the clean tracker.
        Assert.Equal("udp://open.tracker:1337/announce", result.Settings!.FallbackTrackers);
        Assert.Equal("*, udp://public.tracker:1337/announce", result.Settings!.ExcludedTrackers);
    }

    [Fact]
    public void Export_ScrubsActiveRpcSecret_LiteralOccurrences()
    {
        const string rpcSecret = "rpc-secret-abc123";
        var settings = MakeNonDefaultSettings();
        // The literal secret appears in a path segment (common leakage channel).
        settings.FallbackTrackers = $"http://tracker.example/{rpcSecret}/announce,udp://open.tracker:1337/announce";

        var json = TorrentSettingsExportImportService.ExportRedactedJson(settings, rpcSecret);

        Assert.DoesNotContain(rpcSecret, json, StringComparison.Ordinal);
        Assert.Contains("[REDACTED]", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Export_ScrubsEverySecretParameter_ByQueryName()
    {
        var settings = MakeNonDefaultSettings();
        settings.FallbackTrackers = string.Join(",",
            $"udp://a.example/announce?passkey={Secret}",
            $"udp://b.example/announce?authkey={Secret}",
            $"udp://c.example/announce?apikey={Secret}",
            $"udp://d.example/announce?api_key={Secret}",
            $"udp://e.example/announce?token={Secret}",
            $"udp://f.example/announce?access_token={Secret}",
            $"udp://g.example/announce?secret={Secret}",
            $"udp://h.example/announce?password={Secret}",
            $"udp://i.example/announce?pd_key={Secret}",
            $"udp://j.example/announce?auth={Secret}",
            $"udp://k.example/announce?key={Secret}",
            "udp://clean.example/announce");

        var json = TorrentSettingsExportImportService.ExportRedactedJson(settings);

        Assert.DoesNotContain(Secret, json, StringComparison.Ordinal);
        Assert.Contains("udp://clean.example/announce", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Export_AnnouncePathToken_IsRedacted()
    {
        var settings = MakeNonDefaultSettings();
        settings.FallbackTrackers = $"http://tracker.example/announce/{Secret},udp://open.tracker:1337/announce";

        var json = TorrentSettingsExportImportService.ExportRedactedJson(settings);

        Assert.DoesNotContain(Secret, json, StringComparison.Ordinal);
        Assert.Contains("/announce/[REDACTED]", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Export_PreservesNonSecretFields_ForRoundTrip()
    {
        var settings = MakeNonDefaultSettings();
        settings.LineSpeedMbps = 200;
        settings.MaxPeersPerTorrent = 90;
        settings.DiskCacheMegabytes = 32;
        settings.SeedRatio = 3.5;
        settings.SpeedScheduleStartMinutes = 500;

        var json = TorrentSettingsExportImportService.ExportRedactedJson(settings);
        var result = TorrentSettingsExportImportService.ImportFromJson(json);

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Equal(200, result.Settings!.LineSpeedMbps);
        Assert.Equal(90, result.Settings!.MaxPeersPerTorrent);
        Assert.Equal(32, result.Settings!.DiskCacheMegabytes);
        Assert.Equal(3.5, result.Settings!.SeedRatio);
        Assert.Equal(500, result.Settings!.SpeedScheduleStartMinutes);
    }

    [Fact]
    public void ExportFile_ProducesRedactedJsonWithEnvelope()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gannet-export-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "export.json");
            TorrentSettingsExportImportService.ExportToFile(path, MakeNonDefaultSettings());

            var json = File.ReadAllText(path, Encoding.UTF8);
            Assert.Contains("\"Format\": \"Gannet.TorrentSettings\"", json, StringComparison.Ordinal);
            Assert.Contains("\"SchemaVersion\": 1", json, StringComparison.Ordinal);
            Assert.DoesNotContain(Secret, json, StringComparison.Ordinal);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void Import_MalformedJson_ReturnsErrorAndUntouchedSettings()
    {
        var result = TorrentSettingsExportImportService.ImportFromJson("{ not valid json");

        Assert.False(result.Success);
        Assert.Null(result.Settings);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
        Assert.Equal(0, result.StrippedRedactedTrackersCount);
    }

    [Fact]
    public void Import_UnrelatedJsonObject_Rejected()
    {
        var result = TorrentSettingsExportImportService.ImportFromJson("{\"hello\":\"world\"}");

        Assert.False(result.Success);
        Assert.Contains("Not a valid Gannet torrent settings file", result.ErrorMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void Import_OutOfRangeNumbers_ClampToSpecBounds()
    {
        var envelope = new
        {
            SchemaVersion = 1,
            Format = "Gannet.TorrentSettings",
            Torrents = new Dictionary<string, object>
            {
                ["FixedTcpPort"] = 80,
                ["FixedUdpPort"] = 99999,
                ["ListenPortMin"] = 70000,
                ["ListenPortMax"] = 0,
                ["DiskCacheMegabytes"] = 9999,
                ["ControlFileSaveIntervalSeconds"] = 99999,
                ["SpeedScheduleStartMinutes"] = 9999,
                ["SpeedScheduleEndMinutes"] = -5,
                ["LineSpeedMbps"] = 99999999,
                ["MaxPeersPerTorrent"] = 0,
                ["SeedRatio"] = -5.0,
            },
        };
        var json = JsonSerializer.Serialize(envelope);

        var result = TorrentSettingsExportImportService.ImportFromJson(json);

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Equal(1024, result.Settings!.FixedTcpPort);
        Assert.Equal(65535, result.Settings!.FixedUdpPort);
        Assert.Equal(1024, result.Settings!.ListenPortMin);
        Assert.Equal(65535, result.Settings!.ListenPortMax);
        Assert.Equal(256, result.Settings!.DiskCacheMegabytes);
        Assert.Equal(600, result.Settings!.ControlFileSaveIntervalSeconds);
        Assert.Equal(1439, result.Settings!.SpeedScheduleStartMinutes);
        Assert.Equal(0, result.Settings!.SpeedScheduleEndMinutes);
        Assert.Equal(100000, result.Settings!.LineSpeedMbps);
        Assert.Equal(1, result.Settings!.MaxPeersPerTorrent);
        Assert.Equal(0.0, result.Settings!.SeedRatio);
    }

    [Fact]
    public void Import_WrongSchemaVersion_FailsClearly()
    {
        var json = "{\"SchemaVersion\": 2, \"Format\": \"Gannet.TorrentSettings\", \"Torrents\": {}}";

        var result = TorrentSettingsExportImportService.ImportFromJson(json);

        Assert.False(result.Success);
        Assert.Contains("schema version", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Import_StandaloneTorrentSettingsJson_RoundTrips()
    {
        var settings = MakeNonDefaultSettings();
        settings.FallbackTrackers = "udp://open.tracker:1337/announce";
        var json = JsonSerializer.Serialize(settings);

        var result = TorrentSettingsExportImportService.ImportFromJson(json);

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Equal(200, result.Settings!.LineSpeedMbps);
        Assert.Equal("udp://open.tracker:1337/announce", result.Settings!.FallbackTrackers);
    }

    [Fact]
    public void Import_EmptyFile_Rejected()
    {
        Assert.False(TorrentSettingsExportImportService.ImportFromJson("").Success);
        Assert.False(TorrentSettingsExportImportService.ImportFromJson("   ").Success);
        Assert.False(TorrentSettingsExportImportService.ImportFromJson(null!).Success);
    }

    [Fact]
    public void Import_RedactedAnnouncePathToken_SkippedNotKept()
    {
        // Hand-authored export-style file carrying a redacted path token.
        var envelope = new
        {
            SchemaVersion = 1,
            Format = "Gannet.TorrentSettings",
            Torrents = new Dictionary<string, object>
            {
                ["FallbackTrackers"] = "http://tracker.example/announce/[REDACTED],udp://open.tracker:1337/announce",
            },
        };
        var json = JsonSerializer.Serialize(envelope);

        var result = TorrentSettingsExportImportService.ImportFromJson(json);

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Equal(1, result.StrippedRedactedTrackersCount);
        Assert.DoesNotContain("[REDACTED]", result.Settings!.FallbackTrackers, StringComparison.Ordinal);
        Assert.Contains("udp://open.tracker:1337/announce", result.Settings!.FallbackTrackers, StringComparison.Ordinal);
    }

    [Fact]
    public void Export_NormalizesPercentEncodedRedactionMarker()
    {
        var settings = MakeNonDefaultSettings();
        settings.FallbackTrackers = $"udp://a.example/announce?passkey=%2A%2A%2A";

        var json = TorrentSettingsExportImportService.ExportRedactedJson(settings);

        // The marker is normalized to [REDACTED]; no raw %2A%2A%2A survives.
        Assert.DoesNotContain("%2A%2A%2A", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("[REDACTED]", json, StringComparison.Ordinal);
    }

    private static TorrentSettings MakeNonDefaultSettings() => new()
    {
        LineSpeedMbps = 200,
        MaxPeersPerTorrent = 90,
        DiskCacheMegabytes = 32,
        SeedRatio = 3.5,
        FallbackTrackers = $"http://tracker.example/announce?passkey={Secret}",
    };
}
