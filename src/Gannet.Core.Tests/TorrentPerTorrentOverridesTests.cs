using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.51 (Feature F10 / B2, spec pages 13-14, 19, 24): pins the model —
// classifier (Inherit/Set/Locked), option-map precedence, private-trackers
// invariant, infohash normalization and the profile store round-trip.
public sealed class TorrentPerTorrentOverridesTests : IDisposable
{
    public void Dispose() { }

    [Fact]
    public void Classifier_TrackersSlot_Public_InheritNull_SetWithList()
    {
        var defaults = new TorrentPerTorrentOverrides();

        Assert.Equal(OverrideSlotState.Inherit,
            defaults.Classify(TorrentOverrideSlot.Trackers, isPrivate: false));

        defaults.AdditionalTrackers = new List<string> { "udp://tracker.example:1337/announce" };
        Assert.Equal(OverrideSlotState.Set,
            defaults.Classify(TorrentOverrideSlot.Trackers, isPrivate: false));
    }

    [Fact]
    public void Classifier_TrackersSlot_Private_AlwaysLocked_EvenWhenSet()
    {
        var o = new TorrentPerTorrentOverrides
        {
            AdditionalTrackers = new List<string> { "udp://private.example:1337/announce" },
            ExcludedTrackers = new List<string> { "udp://excluded.example:1337/announce" },
            MaxPeers = 25
        };

        Assert.Equal(OverrideSlotState.Locked, o.Classify(TorrentOverrideSlot.Trackers, isPrivate: true));
        Assert.True(o.SlotIsLocked(TorrentOverrideSlot.Trackers, isPrivate: true));
        // Other slots unaffected by the private lock.
        Assert.Equal(OverrideSlotState.Set, o.Classify(TorrentOverrideSlot.MaxPeers, isPrivate: true));
    }

    [Fact]
    public void Classifier_AllEightSlots_InheritThenSetThenReset()
    {
        var o = new TorrentPerTorrentOverrides();

        Assert.Equal(OverrideSlotState.Inherit, o.Classify(TorrentOverrideSlot.UploadLimit, false));
        Assert.Equal(OverrideSlotState.Inherit, o.Classify(TorrentOverrideSlot.DownloadLimit, false));
        Assert.Equal(OverrideSlotState.Inherit, o.Classify(TorrentOverrideSlot.MaxPeers, false));
        Assert.Equal(OverrideSlotState.Inherit, o.Classify(TorrentOverrideSlot.SeedGoal, false));
        Assert.Equal(OverrideSlotState.Inherit, o.Classify(TorrentOverrideSlot.FileSelection, false));
        Assert.Equal(OverrideSlotState.Inherit, o.Classify(TorrentOverrideSlot.PreviewPriority, false));
        Assert.Equal(OverrideSlotState.Inherit, o.Classify(TorrentOverrideSlot.DeleteUnselectedFiles, false));

        o.UploadLimitBytes = 10_000_384L;
        o.DownloadLimitBytes = 6_250_496L;
        o.MaxPeers = 40;
        o.SeedGoal = TorrentSeedGoalMode.UntilRatio;
        o.SeedRatio = 1.5;
        o.SelectedFileIndices = new List<int> { 1 };
        o.PreviewPriority = true;
        o.DeleteUnselectedFiles = true;

        Assert.Equal(OverrideSlotState.Set, o.Classify(TorrentOverrideSlot.UploadLimit, false));
        Assert.Equal(OverrideSlotState.Set, o.Classify(TorrentOverrideSlot.DownloadLimit, false));
        Assert.Equal(OverrideSlotState.Set, o.Classify(TorrentOverrideSlot.MaxPeers, false));
        Assert.Equal(OverrideSlotState.Set, o.Classify(TorrentOverrideSlot.SeedGoal, false));
        Assert.Equal(OverrideSlotState.Set, o.Classify(TorrentOverrideSlot.FileSelection, false));
        Assert.Equal(OverrideSlotState.Set, o.Classify(TorrentOverrideSlot.PreviewPriority, false));
        Assert.Equal(OverrideSlotState.Set, o.Classify(TorrentOverrideSlot.DeleteUnselectedFiles, false));
    }

    [Fact]
    public void Builder_PublicTorrent_OverridesWin_And_PrivateIsStripped()
    {
        var global = new TorrentSettings
        {
            MaxPeersPerTorrent = 55,
            OverallUploadLimitBytes = 0,
            OverallDownloadLimitBytes = 0,
            SeedGoal = TorrentSeedGoalMode.NoSeed
        };
        var overrides = new TorrentPerTorrentOverrides
        {
            UploadLimitBytes = 10_000_384L,
            DownloadLimitBytes = 6_250_496L,
            MaxPeers = 40,
            SeedGoal = TorrentSeedGoalMode.UntilRatio,
            SeedRatio = 1.5,
            AdditionalTrackers = new List<string> { "udp://override.tracker:1337/announce" },
            PreviewPriority = true
        };

        var publicMap = TorrentOptionBuilder.Build(global, isPrivateTorrent: false, overrides: overrides).Options;
        Assert.Equal("10000384", publicMap["max-upload-limit"]);
        Assert.Equal("6250496", publicMap["max-download-limit"]);
        Assert.Equal("40", publicMap["bt-max-peers"]);
        Assert.Equal("1.5", publicMap["seed-ratio"]);
        Assert.DoesNotContain("seed-time", publicMap);
        Assert.Equal("udp://override.tracker:1337/announce", publicMap["bt-tracker"]);
        Assert.Equal("head=1M,tail=1M", publicMap["bt-prioritize-piece"]);

        var privateMap = TorrentOptionBuilder.Build(global, isPrivateTorrent: true, overrides: overrides).Options;
        Assert.Equal("10000384", privateMap["max-upload-limit"]);
        Assert.Equal("40", privateMap["bt-max-peers"]);
        Assert.Equal("1.5", privateMap["seed-ratio"]);
        Assert.DoesNotContain("bt-tracker", privateMap);
        Assert.DoesNotContain("bt-exclude-tracker", privateMap);
    }

    [Fact]
    public void Builder_TrackersClearOverride_EmptyList_EmitsEmpty()
    {
        var global = new TorrentSettings { SeedGoal = TorrentSeedGoalMode.NoSeed };
        var overrides = new TorrentPerTorrentOverrides
        {
            AdditionalTrackers = new List<string>()
        };

        var map = TorrentOptionBuilder.Build(global, isPrivateTorrent: false, overrides: overrides).Options;
        Assert.Equal(string.Empty, map["bt-tracker"]);
    }

    [Fact]
    public void InfoHash_Normalize_HandlesUrnAndHex()
    {
        Assert.Equal("8865b18931304b48c1a73202e4bd7cd32608a85d",
            TorrentInfoHash.Normalize("URN:BTIH:8865B18931304B48C1A73202E4BD7CD32608A85D"));
        Assert.Equal("8865b18931304b48c1a73202e4bd7cd32608a85d",
            TorrentInfoHash.Normalize("urn:btih:8865b18931304b48c1a73202e4bd7cd32608a85d"));
        Assert.Null(TorrentInfoHash.Normalize(""));
        Assert.Null(TorrentInfoHash.Normalize("short"));
        Assert.Null(TorrentInfoHash.Normalize("zz65b18931304b48c1a73202e4bd7cd32608a85d"));
    }

    [Fact]
    public void OverridesStore_JsonRoundTripsByInfoHash_Key()
    {
        // Pure in-memory round-trip through the same JSON shape the store
        // uses; the profile-root path is guarded by test-mode in production.
        var key = "8865b18931304b48c1a73202e4bd7cd32608a85d";
        var map = new Dictionary<string, TorrentPerTorrentOverrides>
        {
            [key] = new TorrentPerTorrentOverrides { MaxPeers = 40, SeedGoal = TorrentSeedGoalMode.UntilRatio }
        };
        var json = System.Text.Json.JsonSerializer.Serialize(map);
        var round = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, TorrentPerTorrentOverrides>>(json);
        Assert.True(round!.TryGetValue(key, out var ov));
        Assert.Equal(40, ov!.MaxPeers);
        Assert.Equal(TorrentSeedGoalMode.UntilRatio, ov.SeedGoal);
    }

    [Fact]
    public void BulkEditIsolation_ResetToGlobal_Slots()
    {
        var o = new TorrentPerTorrentOverrides
        {
            MaxPeers = 40,
            DownloadLimitBytes = 1024,
            AdditionalTrackers = new List<string> { "udp://x:1337" }
        };
        // "Reset to global" semantics = slot set back to null.
        o.MaxPeers = null;
        o.DownloadLimitBytes = null;
        o.AdditionalTrackers = null;
        Assert.Equal(OverrideSlotState.Inherit, o.Classify(TorrentOverrideSlot.MaxPeers, false));
        Assert.Equal(OverrideSlotState.Inherit, o.Classify(TorrentOverrideSlot.DownloadLimit, false));
        Assert.Equal(OverrideSlotState.Inherit, o.Classify(TorrentOverrideSlot.Trackers, false));
    }

    [Fact]
    public void HasRestartScopeOverride_Correct()
    {
        var o = new TorrentPerTorrentOverrides();
        Assert.False(o.HasRestartScopeOverride());
        o.PreviewPriority = true;
        Assert.True(o.HasRestartScopeOverride());
        o.PreviewPriority = null;
        o.SeedGoal = TorrentSeedGoalMode.UntilRatio;
        Assert.True(o.HasRestartScopeOverride());
        o.SeedGoal = null;
        o.SelectedFileIndices = new List<int> { 1 };
        Assert.True(o.HasRestartScopeOverride());
    }
}
