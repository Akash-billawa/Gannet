using System.Text.Json;
using Gannet.Core.Engine;

namespace Gannet.Core.Tests;

// F2 follow-up: per-torrent Peer Exchange / Local Peer Discovery toggles.
// Pins the ten-slot model, add-time option precedence, the hard private-torrent
// off invariant, and the nullable JSON contract used by downloads.json.
public sealed class TorrentDiscoveryOverrideTests
{
    [Fact]
    public void Defaults_InheritBothDiscoverySwitches()
    {
        var o = new TorrentPerTorrentOverrides();

        Assert.Equal(OverrideSlotState.Inherit, o.Classify(TorrentOverrideSlot.PeerExchange, false));
        Assert.Equal(OverrideSlotState.Inherit, o.Classify(TorrentOverrideSlot.LocalPeerDiscovery, false));
        Assert.False(o.HasAnySetSlot());
        Assert.False(o.HasRestartScopeOverride());
    }

    [Fact]
    public void PublicTorrent_RowValuesWinOverGlobalSwitches()
    {
        var settings = new TorrentSettings
        {
            EnablePeerExchange = false,
            EnableLocalPeerDiscovery = false
        };
        var overrides = new TorrentPerTorrentOverrides
        {
            EnablePeerExchange = true,
            EnableLocalPeerDiscovery = true
        };

        var map = TorrentOptionBuilder.Build(settings, isPrivateTorrent: false, overrides: overrides).Options;

        Assert.Equal("true", map["enable-peer-exchange"]);
        Assert.Equal("true", map["bt-enable-lpd"]);
        Assert.Equal(OverrideSlotState.Set, overrides.Classify(TorrentOverrideSlot.PeerExchange, false));
        Assert.Equal(OverrideSlotState.Set, overrides.Classify(TorrentOverrideSlot.LocalPeerDiscovery, false));
    }

    [Fact]
    public void PublicTorrent_RowValuesCanDisableGloballyEnabledSwitches()
    {
        var settings = new TorrentSettings
        {
            EnablePeerExchange = true,
            EnableLocalPeerDiscovery = true
        };
        var overrides = new TorrentPerTorrentOverrides
        {
            EnablePeerExchange = false,
            EnableLocalPeerDiscovery = false
        };

        var map = TorrentOptionBuilder.Build(settings, isPrivateTorrent: false, overrides: overrides).Options;

        Assert.Equal("false", map["enable-peer-exchange"]);
        Assert.Equal("false", map["bt-enable-lpd"]);
    }

    [Fact]
    public void NullRowValues_KeepGlobalSwitches()
    {
        var settings = new TorrentSettings
        {
            EnablePeerExchange = true,
            EnableLocalPeerDiscovery = false
        };
        var overrides = new TorrentPerTorrentOverrides();

        var map = TorrentOptionBuilder.Build(settings, isPrivateTorrent: false, overrides: overrides).Options;

        Assert.Equal("true", map["enable-peer-exchange"]);
        Assert.Equal("false", map["bt-enable-lpd"]);
    }

    [Fact]
    public void PrivateTorrent_ForcesBothOff_EvenWithExplicitOverrides()
    {
        var overrides = new TorrentPerTorrentOverrides
        {
            EnablePeerExchange = true,
            EnableLocalPeerDiscovery = true
        };
        var settings = new TorrentSettings
        {
            EnablePeerExchange = true,
            EnableLocalPeerDiscovery = true
        };

        var map = TorrentOptionBuilder.Build(settings, isPrivateTorrent: true, overrides: overrides).Options;

        Assert.Equal("false", map["enable-peer-exchange"]);
        Assert.Equal("false", map["bt-enable-lpd"]);
        Assert.Equal(OverrideSlotState.Locked, overrides.Classify(TorrentOverrideSlot.PeerExchange, true));
        Assert.Equal(OverrideSlotState.Locked, overrides.Classify(TorrentOverrideSlot.LocalPeerDiscovery, true));
        Assert.True(overrides.SlotIsLocked(TorrentOverrideSlot.PeerExchange, true));
        Assert.True(overrides.SlotIsLocked(TorrentOverrideSlot.LocalPeerDiscovery, true));
        Assert.False(overrides.SlotIsLocked(TorrentOverrideSlot.PeerExchange, false));
    }

    [Fact]
    public void JsonRoundTrip_PreservesNullAndExplicitValues()
    {
        var original = new TorrentPerTorrentOverrides
        {
            EnablePeerExchange = false,
            EnableLocalPeerDiscovery = null
        };

        var json = JsonSerializer.Serialize(original);
        var restored = JsonSerializer.Deserialize<TorrentPerTorrentOverrides>(json);

        Assert.NotNull(restored);
        Assert.False(restored!.EnablePeerExchange);
        Assert.Null(restored.EnableLocalPeerDiscovery);
        Assert.True(restored.HasAnySetSlot());
        Assert.True(restored.HasRestartScopeOverride());
    }

    [Fact]
    public void Clone_CopiesDiscoveryOverrides()
    {
        var original = new TorrentPerTorrentOverrides
        {
            EnablePeerExchange = true,
            EnableLocalPeerDiscovery = false
        };

        var clone = original.Clone();

        Assert.True(clone.EnablePeerExchange);
        Assert.False(clone.EnableLocalPeerDiscovery);
        Assert.NotSame(original, clone);
    }
}
