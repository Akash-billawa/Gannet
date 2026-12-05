using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.49 (Feature F8 / B4, spec page 7/20): deterministic pins for the
// engine-start adapter guard - unbound default, present adapter with chosen
// IP, re-resolution after VPN reconnect, missing/down adapters blocking the
// engine, and the F1 engine-restart detector integration.
public sealed class TorrentNetworkAdapterGuardTests
{
    private sealed class FakeNetworkAdapterInspector : INetworkAdapterInspector
    {
        private readonly List<NetworkAdapterInfo> _adapters;

        public FakeNetworkAdapterInspector(params NetworkAdapterInfo[] adapters)
            => _adapters = adapters.ToList();

        public IReadOnlyList<NetworkAdapterInfo> GetAdapters() => _adapters;
    }

    private static NetworkAdapterInfo Adapter(string id, string name, bool isUp, params string[] addresses)
        => new(id, name, $"{name} description", isUp, addresses);

    private const string VpnId = "VPN-WG0";
    private const string EthernetId = "ETHERNET-0";

    [Fact]
    public void UnboundDefault_ReturnsAllowedToStartTrue_NullEffectiveIp()
    {
        var result = TorrentNetworkAdapterGuard.Resolve("", "", "");

        Assert.False(result.IsBound);
        Assert.True(result.AllowedToStart);
        Assert.Null(result.EffectiveIpAddress);
        Assert.Null(result.ErrorMessage);
    }

    [Fact]
    public void BoundAdapterPresent_MatchingIp_AllowsStart()
    {
        var inspector = new FakeNetworkAdapterInspector(
            Adapter(VpnId, "WireGuard VPN - 10.8.0.2", true, "10.8.0.2", "10.8.0.99"));

        var result = TorrentNetworkAdapterGuard.Resolve(VpnId, "WireGuard VPN - 10.8.0.2", "10.8.0.2", inspector);

        Assert.True(result.IsBound);
        Assert.True(result.AllowedToStart);
        Assert.Equal("10.8.0.2", result.EffectiveIpAddress);
        Assert.Null(result.ErrorMessage);
    }

    [Fact]
    public void MultiAddressAdapter_ChoosesStoredSpecificIp()
    {
        var inspector = new FakeNetworkAdapterInspector(
            Adapter(VpnId, "WireGuard VPN - 10.8.0.2", true, "10.8.0.2", "10.8.0.99"));

        var result = TorrentNetworkAdapterGuard.Resolve(VpnId, "WireGuard VPN - 10.8.0.2", "10.8.0.2", inspector);

        Assert.True(result.AllowedToStart);
        Assert.Equal("10.8.0.2", result.EffectiveIpAddress);
    }

    [Fact]
    public void VpnReconnect_IpChanges_ReresolvesSameAdapterSameFamily()
    {
        var inspector = new FakeNetworkAdapterInspector(
            Adapter(VpnId, "WireGuard VPN - 10.8.0.55", true, "10.8.0.55"));

        var result = TorrentNetworkAdapterGuard.Resolve(VpnId, "WireGuard VPN - 10.8.0.2", "10.8.0.2", inspector);

        Assert.True(result.AllowedToStart);
        Assert.Equal("10.8.0.55", result.EffectiveIpAddress);
        Assert.Contains("re-resolved", result.AuditReason);
    }

    [Fact]
    public void MissingAdapter_BlocksEngineStart_WithAdapterNotFound()
    {
        var inspector = new FakeNetworkAdapterInspector(
            Adapter(EthernetId, "Ethernet", true, "192.168.1.10"));

        var result = TorrentNetworkAdapterGuard.Resolve(VpnId, "WireGuard VPN - 10.8.0.2", "10.8.0.2", inspector);

        Assert.True(result.IsBound);
        Assert.False(result.AllowedToStart);
        Assert.Null(result.EffectiveIpAddress);
        Assert.Equal("Adapter not found", result.ErrorMessage);
    }

    [Fact]
    public void DownAdapter_BlocksEngineStart()
    {
        var inspector = new FakeNetworkAdapterInspector(
            Adapter(VpnId, "WireGuard VPN - 10.8.0.2", isUp: false, "10.8.0.2"));

        var result = TorrentNetworkAdapterGuard.Resolve(VpnId, "WireGuard VPN - 10.8.0.2", "10.8.0.2", inspector);

        Assert.False(result.AllowedToStart);
        Assert.Equal("Adapter not found", result.ErrorMessage);
    }

    [Fact]
    public void BoundByIpOnly_ResolvesMatchingActiveAdapter()
    {
        var inspector = new FakeNetworkAdapterInspector(
            Adapter(EthernetId, "Ethernet", true, "192.168.1.10"),
            Adapter(VpnId, "WireGuard VPN - 10.8.0.2", true, "10.8.0.2"));

        // Only a raw IP was stored (no id/name); the guard must bind to the
        // active adapter owning it.
        var result = TorrentNetworkAdapterGuard.Resolve(string.Empty, string.Empty, "10.8.0.2", inspector);

        Assert.True(result.AllowedToStart);
        Assert.Equal("10.8.0.2", result.EffectiveIpAddress);
    }

    [Fact]
    public void TorrentEngineRestartDetector_TracksBoundAdapterIdAndInterface()
    {
        var baseline = new TorrentSettings();
        // Factory default (BindInterface="", BoundNetworkAdapterId="") is
        // identical to a freshly-persisted default; any change lights up the bar.
        Assert.False(TorrentEngineRestartDetector.RequiresEngineRestart(baseline,
            new TorrentSettings { BindInterface = "", BoundNetworkAdapterId = "", BoundNetworkAdapterName = "" }));

        var withBinding = new TorrentSettings
        {
            BoundNetworkAdapterId = "VPN-WG0",
            BoundNetworkAdapterName = "WireGuard VPN - 10.8.0.2",
            BindInterface = "10.8.0.2"
        };
        Assert.True(TorrentEngineRestartDetector.RequiresEngineRestart(baseline, withBinding));
        var changed = TorrentEngineRestartDetector.Detect(baseline, withBinding).ChangedRestartKeys;
        Assert.Contains(nameof(TorrentSettings.BoundNetworkAdapterId), changed);
        Assert.Contains(nameof(TorrentSettings.BoundNetworkAdapterName), changed);
        Assert.Contains(nameof(TorrentSettings.BindInterface), changed);
    }

    [Fact]
    public void SettingsReset_ClearsAllThreeBoundFieldsTogether()
    {
        var working = new TorrentSettings
        {
            BoundNetworkAdapterId = "VPN-WG0",
            BoundNetworkAdapterName = "WireGuard",
            BindInterface = "10.8.0.2"
        };

        Assert.True(TorrentSettingsResets.TryResetSetting(working, nameof(TorrentSettings.BindInterface)));
        // The paired bound fields are the caller's responsibility (see Shell); the
        // catalog Reset semantics stay per-key, so test each paired key here too.
        Assert.True(TorrentSettingsResets.TryResetSetting(working, nameof(TorrentSettings.BoundNetworkAdapterId)));
        Assert.True(TorrentSettingsResets.TryResetSetting(working, nameof(TorrentSettings.BoundNetworkAdapterName)));
        Assert.Equal(string.Empty, working.BindInterface);
        Assert.Equal(string.Empty, working.BoundNetworkAdapterId);
        Assert.Equal(string.Empty, working.BoundNetworkAdapterName);
    }
}
