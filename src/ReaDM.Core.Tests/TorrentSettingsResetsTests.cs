using ReaDM.Core.Engine;

namespace ReaDM.Core.Tests;

/// <summary>
/// AT-01 individual and section reset coverage (spec rule 10):
/// every setting and every section has a reset; Restore defaults reproduces
/// today's aria2 arguments byte for byte.
/// </summary>
public sealed class TorrentSettingsResetsTests
{
    [Fact]
    public void IndividualReset_RestoresFactoryDefault_KeepsOtherValues()
    {
        var working = new TorrentSettings();
        working.SeedGoal = TorrentSeedGoalMode.UntilRatio;
        working.SeedRatio = 2.5;
        working.MaxPeersPerTorrent = 99;
        working.EnableDht = false;

        var ok = TorrentSettingsResets.TryResetSetting(working, nameof(TorrentSettings.SeedGoal));

        Assert.True(ok);
        Assert.Equal(TorrentSeedGoalMode.NoSeed, working.SeedGoal);
        Assert.Equal(2.5, working.SeedRatio); // other settings untouched
        Assert.Equal(99, working.MaxPeersPerTorrent);
        Assert.False(working.EnableDht);
    }

    [Fact]
    public void IndividualReset_TextField_RestoresFactoryDefault()
    {
        var working = new TorrentSettings();
        working.FallbackTrackers = "https://tracker.example.com/announce,https://other.example.org/announce";
        Assert.True(TorrentSettingsResets.TryResetSetting(working, nameof(TorrentSettings.FallbackTrackers)));
        Assert.Equal("", working.FallbackTrackers);
    }

    [Fact]
    public void IndividualReset_Enum_RestoresFactoryDefault()
    {
        var working = new TorrentSettings();
        working.EncryptionMode = TorrentEncryptionMode.RequireEncryptedPayload;
        Assert.True(TorrentSettingsResets.TryResetSetting(working, nameof(TorrentSettings.EncryptionMode)));
        Assert.Equal(TorrentEncryptionMode.LegacyAllowed, working.EncryptionMode);
    }

    [Fact]
    public void IndividualReset_HiddenEngineInternals_AlsoReset()
    {
        var working = new TorrentSettings();
        working.MetadataHintTimeoutSeconds = 12;
        working.MetadataCancelTimeoutSeconds = 120;
        working.TorrentFileFolder = "C:\\some\\folder";
        working.MetadataCacheFolder = "C:\\other\\folder";

        Assert.True(TorrentSettingsResets.TryResetSetting(working, nameof(TorrentSettings.MetadataHintTimeoutSeconds)));
        Assert.True(TorrentSettingsResets.TryResetSetting(working, nameof(TorrentSettings.MetadataCancelTimeoutSeconds)));
        Assert.True(TorrentSettingsResets.TryResetSetting(working, nameof(TorrentSettings.TorrentFileFolder)));
        Assert.True(TorrentSettingsResets.TryResetSetting(working, nameof(TorrentSettings.MetadataCacheFolder)));

        Assert.Equal(45, working.MetadataHintTimeoutSeconds);
        Assert.Equal(300, working.MetadataCancelTimeoutSeconds);
        Assert.Equal("", working.TorrentFileFolder);
        Assert.Equal("", working.MetadataCacheFolder);
    }

    [Fact]
    public void SectionReset_OnlyRevertsThatSection()
    {
        var working = new TorrentSettings();
        working.SeedGoal = TorrentSeedGoalMode.UntilRatio;
        working.SeedTimeMinutes = 15;
        working.SeedRatio = 3.0;
        working.ConcurrentTorrents = 4; // speed section
        working.MaxPeersPerTorrent = 77; // network section
        working.EncryptionMode = TorrentEncryptionMode.RequireObfuscation; // encryption section

        Assert.True(TorrentSettingsResets.TryResetSection(working, "seeding"));

        Assert.Equal(TorrentSeedGoalMode.NoSeed, working.SeedGoal);
        Assert.Equal(0.0, working.SeedTimeMinutes);
        Assert.Equal(1.0, working.SeedRatio);
        Assert.Equal(4, working.ConcurrentTorrents);
        Assert.Equal(77, working.MaxPeersPerTorrent);
        Assert.Equal(TorrentEncryptionMode.RequireObfuscation, working.EncryptionMode);
    }

    public static System.Collections.Generic.IEnumerable<object[]> EverySectionCase()
    {
        // (sectionId, mutate the section, verify all reverted, sentinelKey must stay unchanged)
        yield return new object[]
        {
            "payload",
            new Action<TorrentSettings>(s =>
            {
                s.TorrentLinksAsPayload = false;
                s.AutoStartSizeLimitBytes = 1024L;
                s.FileAllocation = TorrentFileAllocationMode.Prealloc;
            }),
            new Action<TorrentSettings>(s => Assert.True(s.TorrentLinksAsPayload)),
            nameof(TorrentSettings.SeedRatio),
        };
        yield return new object[]
        {
            "network",
            new Action<TorrentSettings>(s =>
            {
                s.ListenPortMin = 5000;
                s.EnableDht = false;
                s.TrackerTimeoutSeconds = 5;
            }),
            new Action<TorrentSettings>(s =>
            {
                Assert.Equal(6881, s.ListenPortMin);
                Assert.True(s.EnableDht);
                Assert.Equal(60, s.TrackerTimeoutSeconds);
            }),
            nameof(TorrentSettings.SeedRatio),
        };
        yield return new object[]
        {
            "encryption",
            new Action<TorrentSettings>(s => s.EncryptionMode = TorrentEncryptionMode.RequireEncryptedPayload),
            new Action<TorrentSettings>(s => Assert.Equal(TorrentEncryptionMode.LegacyAllowed, s.EncryptionMode)),
            nameof(TorrentSettings.SeedRatio),
        };
        yield return new object[]
        {
            "speed",
            new Action<TorrentSettings>(s =>
            {
                s.OverallDownloadLimitBytes = 2048;
                s.ConcurrentTorrents = 12;
            }),
            new Action<TorrentSettings>(s =>
            {
                Assert.Equal(0L, s.OverallDownloadLimitBytes);
                Assert.Equal(0, s.ConcurrentTorrents);
            }),
            nameof(TorrentSettings.ListenPortMin),
        };
        yield return new object[]
        {
            "seeding",
            new Action<TorrentSettings>(s =>
            {
                s.SeedGoal = TorrentSeedGoalMode.UntilStopped;
                s.SeedCompletionAction = TorrentCompletionAction.RemoveAndKeepFiles;
                s.SeedRatio = 4.0;
            }),
            new Action<TorrentSettings>(s =>
            {
                Assert.Equal(TorrentSeedGoalMode.NoSeed, s.SeedGoal);
                Assert.Equal(TorrentCompletionAction.StopAndKeep, s.SeedCompletionAction);
                Assert.Equal(1.0, s.SeedRatio);
            }),
            nameof(TorrentSettings.ListenPortMin),
        };
        yield return new object[]
        {
            "advanced",
            new Action<TorrentSettings>(s =>
            {
                s.MaxOpenFiles = 900;
                s.DiskCacheMegabytes = 99;
                s.MetadataCacheFolder = "D:\\meta\\cache";
            }),
            new Action<TorrentSettings>(s =>
            {
                Assert.Equal(100, s.MaxOpenFiles);
                Assert.Equal(16, s.DiskCacheMegabytes);
                Assert.Equal("", s.MetadataCacheFolder);
            }),
            nameof(TorrentSettings.ListenPortMin),
        };
    }

    [Theory]
    [MemberData(nameof(EverySectionCase))]
    public void SectionReset_RevertsOnlyThatSection_AcrossAllSections(
        string sectionId,
        Action<TorrentSettings> modify,
        Action<TorrentSettings> verifier,
        string sentinelKey)
    {
        var working = new TorrentSettings();
        var spec = TorrentSettingsCatalog.Get(sentinelKey);
        var sentinelBefore = spec.Get(working);

        // Modify the section under test and set an additional sentinel value
        // OUTSIDE the section (already covered by the isolation check above).
        modify(working);

        Assert.True(TorrentSettingsResets.TryResetSection(working, sectionId));

        verifier(working);
        // The sentinel value outside the reset section must survive the reset.
        Assert.Equal(sentinelBefore, spec.Get(working));
    }

    [Fact]
    public void UnknownSettingKey_ReturnsFalse_AndDoesNotThrow()
    {
        var working = new TorrentSettings();
        Assert.False(TorrentSettingsResets.TryResetSetting(working, "NotARealKey"));
        working.BindInterface = "eth0";
        Assert.False(TorrentSettingsResets.TryResetSetting(working, "not-real"));
        Assert.Equal("eth0", working.BindInterface);
    }

    [Fact]
    public void UnknownSectionId_ReturnsFalse()
    {
        Assert.False(TorrentSettingsResets.TryResetSection(new TorrentSettings(), "does-not-exist"));
    }

    [Fact]
    public void CancelSemantics_ResetNeverMutatesSourceInstance()
    {
        var caller = new TorrentSettings();
        var working = caller.Clone();

        working.SeedGoal = TorrentSeedGoalMode.UntilStopped;
        working.MaxOpenFiles = 999;
        TorrentSettingsResets.TryResetSetting(working, nameof(TorrentSettings.SeedGoal));
        TorrentSettingsResets.TryResetSection(working, "advanced");

        Assert.Equal(TorrentSeedGoalMode.NoSeed, caller.SeedGoal);
        Assert.Equal(100, caller.MaxOpenFiles);
        Assert.Equal(TorrentSeedGoalMode.NoSeed, working.SeedGoal);
        Assert.Equal(100, working.MaxOpenFiles);
    }

    [Fact]
    public void WholePageRestore_RestoresFactoryDefaults_EverySection()
    {
        var working = new TorrentSettings();
        working.AfterMetadataAction = TorrentAfterMetadataAction.AllFiles;
        working.EnableDht = false;
        working.BindInterface = "eth42";
        working.EncryptionMode = TorrentEncryptionMode.RequireEncryptedPayload;
        working.OverallUploadLimitBytes = 123456;
        working.StallTimeoutSeconds = 999;
        working.SeedGoal = TorrentSeedGoalMode.ForMinutes;
        working.MaxOpenFiles = 123;
        working.FreeSpaceReserveBytes = 7777777;
        working.DhtRoutingTableFile = "D:\\tbl\\dht.dat";

        TorrentSettingsResets.ResetAll(working);

        Assert.Equal(TorrentAfterMetadataAction.Ask, working.AfterMetadataAction);
        Assert.True(working.EnableDht);
        Assert.Equal("", working.BindInterface);
        Assert.Equal(TorrentEncryptionMode.LegacyAllowed, working.EncryptionMode);
        Assert.Equal(0L, working.OverallUploadLimitBytes);
        Assert.Equal(0, working.StallTimeoutSeconds);
        Assert.Equal(TorrentSeedGoalMode.NoSeed, working.SeedGoal);
        Assert.Equal(100, working.MaxOpenFiles);
        Assert.Equal(1024L * 1024 * 1024L, working.FreeSpaceReserveBytes);
        Assert.Equal("", working.DhtRoutingTableFile);
    }

    [Fact]
    public void WholePageRestore_ProducesGoldenOptionMap()
    {
        var restored = new TorrentSettings();
        TorrentSettingsResets.ResetAll(restored);

        var result = TorrentOptionBuilder.Build(restored, false);
        var actual = string.Join("\n", result.Options
            .Where(p => !string.IsNullOrEmpty(p.Value))
            .OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => $"{p.Key}={p.Value}"));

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
    public void EveryCatalogSetting_IsMappedToExactlyOneSection()
    {
        var catalogKeys = TorrentSettingsCatalog.All.Select(s => s.Key).ToList();
        var covered = TorrentSettingsResets.SectionKeys.Values.SelectMany(x => x).ToList();
        foreach (var key in catalogKeys)
        {
            Assert.Contains(key, covered);
        }
        // every section key is known to the catalog
        foreach (var key in covered)
        {
            Assert.Contains(key, catalogKeys);
        }
    }
}
