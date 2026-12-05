using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.54 (Feature F13 / B7, spec pages 2, 8, 18, 19, 23): pins the tracker
// file importer and the effective announce tiers builder / tellStatus parser.
public sealed class TorrentTrackerImportTests
{
    private static string WriteTempFile(string content, string? fileName = null)
    {
        var path = Path.Combine(Path.GetTempPath(), (fileName ?? Guid.NewGuid().ToString("N")) + ".txt");
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public void ImportFromFile_MergesCommentsBlanksAndDuplicates()
    {
        var path = WriteTempFile(
            "# curated list\nhttp://tracker-a.test/announce\n\nHTTPS://tracker-b.test/announce\nhttp://tracker-a.test/announce\n");
        var result = TorrentTrackerFileImporter.ImportFromFile(path, "http://existing.test/announce\nUDP://udp.test:1337/announce");
        Assert.True(result.IsValid);
        Assert.Equal(new[]
        {
            "http://existing.test/announce",
            "UDP://udp.test:1337/announce",
            "http://tracker-a.test/announce",
            "HTTPS://tracker-b.test/announce"
        }, result.Merged);
        Assert.Empty(result.InvalidEntries);
        File.Delete(path);
    }

    [Fact]
    public void ImportFromFile_MalformedLine_FailsAtomically()
    {
        var path = WriteTempFile("http://good.test/announce\nftp://bad.tracker/announce\nnot-a-uri\n");
        var result = TorrentTrackerFileImporter.ImportFromFile(path, "http://existing.test/announce");
        Assert.False(result.IsValid);
        Assert.Empty(result.Merged);
        Assert.Contains("ftp://bad.tracker/announce", result.InvalidEntries);
        Assert.Contains("not-a-uri", result.InvalidEntries);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
        File.Delete(path);
    }

    [Fact]
    public void ImportFromFile_TooLarge_Refused()
    {
        var path = WriteTempFile(new string('a', (int)TorrentTrackerFileImporter.MaxFileSizeBytes + 1));
        var result = TorrentTrackerFileImporter.ImportFromFile(path, null);
        Assert.False(result.IsValid);
        Assert.Contains("too large", result.ErrorMessage);
        File.Delete(path);
    }

    [Fact]
    public void ImportFromFile_FileNotFound()
    {
        var result = TorrentTrackerFileImporter.ImportFromFile(
            Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".txt"), null);
        Assert.False(result.IsValid);
        Assert.Contains("not found", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ImportFromFile_ExcludedWildcardStar_AcceptsStar()
    {
        var path = WriteTempFile("*\nhttp://exclude.test/announce\n");
        var result = TorrentTrackerFileImporter.ImportFromFile(path, null, allowWildcardStar: true);
        Assert.True(result.IsValid);
        Assert.Equal(new[] { "*", "http://exclude.test/announce" }, result.Merged);
        File.Delete(path);
    }

    [Fact]
    public void ImportFromFile_FallbackWildcardStar_Rejected()
    {
        var path = WriteTempFile("*\nhttp://ok.test/announce\n");
        var result = TorrentTrackerFileImporter.ImportFromFile(path, null, allowWildcardStar: false);
        Assert.False(result.IsValid);
        Assert.Contains("*", result.InvalidEntries);
        File.Delete(path);
    }

    [Fact]
    public void ParseFromTellStatusJson_NestedTiers_ParseAndFormat()
    {
        using var doc = JsonDocument.Parse("""
            {
              "bittorrent": {
                "announceList": [["http://a.test/announce"], ["http://b.test/announce", "udp://c.test:80/announce"]]
              }
            }
            """);
        var tiers = TorrentEffectiveTiers.ParseFromTellStatusJson(doc.RootElement);
        Assert.Equal(2, tiers.Count);
        Assert.Equal(new[] { "http://a.test/announce" }, tiers[0]);
        Assert.Equal(new[] { "http://b.test/announce", "udp://c.test:80/announce" }, tiers[1]);

        var display = TorrentEffectiveTiers.FormatTiersForDisplay(tiers);
        Assert.Contains("Tier 1: http://a.test/announce", display);
        Assert.Contains("Tier 2: http://b.test/announce, udp://c.test:80/announce", display);
        Assert.DoesNotContain("health", display, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ComputeEffectiveTiers_ExclusionsBeforeFallbacks_ExactStringRemoval()
    {
        var native = new[]
        {
            new[] { "http://native1.test/announce", "http://native2.test/announce" },
            new[] { "http://excluded.test/announce" },
        } as IReadOnlyList<IReadOnlyList<string>>;

        var tiers = TorrentEffectiveTiers.ComputeEffectiveTiers(
            native,
            "http://excluded.test/announce",
            "http://fallback1.test/announce\nhttp://fallback2.test/announce",
            isPrivate: false);

        Assert.Equal(3, tiers.Count);
        Assert.Equal(new[] { "http://native1.test/announce", "http://native2.test/announce" }, tiers[0]);
        Assert.Equal(new[] { "http://fallback1.test/announce" }, tiers[1]);
        Assert.Equal(new[] { "http://fallback2.test/announce" }, tiers[2]);
    }

    [Fact]
    public void ComputeEffectiveTiers_StarClearsNative_FallbacksStillAppended()
    {
        var native = new[] { new[] { "http://native.test/announce" } } as IReadOnlyList<IReadOnlyList<string>>;
        var tiers = TorrentEffectiveTiers.ComputeEffectiveTiers(native, "*", "http://fallback.test/announce", isPrivate: false);
        Assert.Single(tiers);
        Assert.Equal(new[] { "http://fallback.test/announce" }, tiers[0]);

        // The fallback URI that ALSO appears in the excluded block is still appended.
        var tiers2 = TorrentEffectiveTiers.ComputeEffectiveTiers(native, "http://fallback.test/announce", "http://fallback.test/announce", isPrivate: false);
        Assert.Contains(tiers2, tier => tier.Count == 1 && tier[0] == "http://fallback.test/announce");
    }

    [Fact]
    public void ComputeEffectiveTiers_PrivateReturnsNativeVerbatim()
    {
        var native = new[] { new[] { "http://a.test/announce", "http://b.test/announce" } } as IReadOnlyList<IReadOnlyList<string>>;
        var tiers = TorrentEffectiveTiers.ComputeEffectiveTiers(native, "*", "http://fallback.test/announce", isPrivate: true);
        Assert.Single(tiers);
        Assert.Equal(new[] { "http://a.test/announce", "http://b.test/announce" }, tiers[0]);
    }

    [Fact]
    public void ComputeEffectiveTiers_FallbackAlreadyPresent_NotDuplicated()
    {
        var native = new[] { new[] { "http://shared.test/announce" } } as IReadOnlyList<IReadOnlyList<string>>;
        var tiers = TorrentEffectiveTiers.ComputeEffectiveTiers(native, null, "http://shared.test/announce\nhttp://other.test/announce", isPrivate: false);
        Assert.Equal(2, tiers.Count);
        Assert.Equal(new[] { "http://shared.test/announce" }, tiers[0]);
        Assert.Equal(new[] { "http://other.test/announce" }, tiers[1]);
    }
}
