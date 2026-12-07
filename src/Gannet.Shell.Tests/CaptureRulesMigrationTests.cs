using System.Text.Json;
using Gannet.Core.Models;
using Xunit;

namespace Gannet.Shell.Tests;

public class CaptureRulesMigrationTests
{
    private static readonly string[] PreChangeDefaultFileTypes =
    {
        "mp4", "webm", "mkv", "mov", "m4v", "avi", "flv", "wmv", "ts", "ogv",
        "mp3", "m4a", "aac", "opus", "ogg", "oga", "wav", "flac", "wma",
        "srt", "vtt", "sub", "ass", "ttml", "dfxp", "lrc",
        "pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "txt", "epub", "mobi", "azw3",
        "zip", "rar", "7z", "tar", "gz", "tgz", "bz2", "xz", "iso",
        "exe", "msi", "msix", "appx", "apk", "dmg", "pkg", "deb", "rpm", "torrent"
    };

    [Fact]
    public void LegacyOldDefaultList_GainsNewTypesOnce()
    {
        var legacyJson = JsonSerializer.Serialize(new
        {
            CloseToTrayDefaultMigrated = true,
            CaptureRules = new
            {
                FileTypes = PreChangeDefaultFileTypes
            }
        });

        var migrated = AppSettings.DeserializeAndMigrate(legacyJson, out var needsSave);
        Assert.True(needsSave);
        Assert.Equal(AppSettings.CurrentCaptureRulesVersion, migrated.CaptureRulesVersion);

        string[] expectedNew =
        {
            "svg", "png", "ico", "woff2", "eot", "csv", "cab", "z", "xapk", "apkm", "jar", "bin", "img"
        };
        foreach (var ext in expectedNew)
        {
            Assert.Contains(ext, migrated.CaptureRules.FileTypes);
        }

        var countAfterMigration = migrated.CaptureRules.FileTypes.Count;
        var savedJson = JsonSerializer.Serialize(migrated);
        var reloaded = AppSettings.DeserializeAndMigrate(savedJson, out var needsSaveAgain);
        Assert.False(needsSaveAgain);
        Assert.Equal(countAfterMigration, reloaded.CaptureRules.FileTypes.Count);
        Assert.Equal(AppSettings.CurrentCaptureRulesVersion, reloaded.CaptureRulesVersion);
    }

    [Fact]
    public void CustomList_KeepsUserRemovals()
    {
        const string json = """
            {
              "CloseToTrayDefaultMigrated": true,
              "CaptureRules": {
                "FileTypes": ["pdf", "zip"]
              }
            }
            """;

        var migrated = AppSettings.DeserializeAndMigrate(json, out var needsSave);
        Assert.True(needsSave);
        Assert.Equal(AppSettings.CurrentCaptureRulesVersion, migrated.CaptureRulesVersion);
        Assert.Contains("pdf", migrated.CaptureRules.FileTypes);
        Assert.Contains("zip", migrated.CaptureRules.FileTypes);
        Assert.Contains("svg", migrated.CaptureRules.FileTypes);
        Assert.Contains("woff2", migrated.CaptureRules.FileTypes);
        Assert.DoesNotContain("exe", migrated.CaptureRules.FileTypes);
        Assert.DoesNotContain("mp4", migrated.CaptureRules.FileTypes);
        Assert.DoesNotContain("rar", migrated.CaptureRules.FileTypes);
    }

    [Fact]
    public void EmptyList_StaysEmpty_AndRecordsVersion()
    {
        const string json = """
            {
              "CloseToTrayDefaultMigrated": true,
              "CaptureRules": {
                "FileTypes": []
              }
            }
            """;

        var migrated = AppSettings.DeserializeAndMigrate(json, out var needsSave);
        Assert.True(needsSave);
        Assert.Empty(migrated.CaptureRules.FileTypes);
        Assert.Equal(AppSettings.CurrentCaptureRulesVersion, migrated.CaptureRulesVersion);
    }

    [Fact]
    public void NullFileTypes_GetsFullDefaults()
    {
        const string json = """
            {
              "CloseToTrayDefaultMigrated": true,
              "CaptureRules": {
                "FileTypes": null
              }
            }
            """;

        var migrated = AppSettings.DeserializeAndMigrate(json, out var needsSave);
        Assert.True(needsSave);
        Assert.Equal(CaptureRuleSet.DefaultFileTypes, migrated.CaptureRules.FileTypes);
        Assert.Equal(AppSettings.CurrentCaptureRulesVersion, migrated.CaptureRulesVersion);
    }
}
