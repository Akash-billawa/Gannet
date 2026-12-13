using Gannet.Core.Ui;
using Xunit;

namespace Gannet.Core.Tests.UiMode;

// The main-window Normal/Torrent switch is chrome only. These tests pin the
// whole decision surface: persisted-value parsing, the surface registry and the
// visibility truth table. Unknown/new surfaces must fail open so a later control
// can never be hidden by an outdated registry.
public sealed class UiModePolicyTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("both")]
    [InlineData("2")]
    [InlineData("torrent-ish")]
    [InlineData("all")] // retired value from earlier builds
    public void Parse_MissingUnknownOrRetiredValue_FallsBackToNormal(string? value)
    {
        Assert.Equal(DownloadUiMode.Normal, UiModePolicy.Parse(value));
    }

    [Theory]
    [InlineData("normal")]
    [InlineData("NORMAL")]
    [InlineData(" Normal ")]
    public void Parse_NormalValue_IsCaseAndWhitespaceTolerant(string value)
    {
        Assert.Equal(DownloadUiMode.Normal, UiModePolicy.Parse(value));
    }

    [Theory]
    [InlineData("torrent")]
    [InlineData("TORRENT")]
    [InlineData(" Torrent ")]
    public void Parse_TorrentValue_IsCaseAndWhitespaceTolerant(string value)
    {
        Assert.Equal(DownloadUiMode.Torrent, UiModePolicy.Parse(value));
    }

    [Theory]
    [InlineData(DownloadUiMode.Normal)]
    [InlineData(DownloadUiMode.Torrent)]
    public void Serialize_RoundTripsEveryMode(DownloadUiMode mode)
    {
        Assert.Equal(mode, UiModePolicy.Parse(UiModePolicy.Serialize(mode)));
    }

    [Fact]
    public void Serialize_UsesStableLowercaseValues()
    {
        Assert.Equal("normal", UiModePolicy.Serialize(DownloadUiMode.Normal));
        Assert.Equal("torrent", UiModePolicy.Serialize(DownloadUiMode.Torrent));
    }

    [Fact]
    public void Registry_HasNoBlankOrDuplicateKeys()
    {
        Assert.Equal(26, UiModePolicy.Surfaces.Count);
        Assert.All(UiModePolicy.Surfaces.Keys, key => Assert.False(string.IsNullOrWhiteSpace(key)));
    }

    [Theory]
    [InlineData("toolbar.grabber")]
    [InlineData("menu.site-grabber")]
    [InlineData("menu.add-batch-download")]
    [InlineData("menu.stream-variant-picker")]
    [InlineData("menu.audio-extraction")]
    [InlineData("menu.dvr")]
    [InlineData("menu.advanced-panels")]
    public void Registry_NormalMediaSurfaces_AreNormalOnly(string key)
    {
        Assert.Equal(UiSurfaceScope.NormalOnly, UiModePolicy.ScopeOf(key));
    }

    [Theory]
    [InlineData("toolbar.seeding")]
    [InlineData("toolbar.caps")]
    [InlineData("header.smart-scheduler-panel")]
    [InlineData("status.alternate-speed")]
    [InlineData("menu.seed-existing-torrent")]
    [InlineData("menu.smart-magnet-resolver")]
    [InlineData("menu.torrent-doctor")]
    [InlineData("menu.intelligent-seeding")]
    [InlineData("menu.smart-scheduler")]
    [InlineData("menu.rules")]
    [InlineData("menu.resource-protection")]
    [InlineData("menu.swarm-balance")]
    [InlineData("menu.health-score")]
    [InlineData("menu.piece-priority")]
    [InlineData("menu.swarm-recovery")]
    [InlineData("menu.vpn-guard")]
    [InlineData("menu.per-torrent-overrides")]
    [InlineData("toolbar.torrent-tools")]
    [InlineData("menu.torrent-tools")]
    public void Registry_TorrentEngineSurfaces_AreTorrentOnly(string key)
    {
        Assert.Equal(UiSurfaceScope.TorrentOnly, UiModePolicy.ScopeOf(key));
    }

    [Theory]
    [InlineData(DownloadUiMode.Normal, UiSurfaceScope.Shared, true)]
    [InlineData(DownloadUiMode.Normal, UiSurfaceScope.NormalOnly, true)]
    [InlineData(DownloadUiMode.Normal, UiSurfaceScope.TorrentOnly, false)]
    [InlineData(DownloadUiMode.Torrent, UiSurfaceScope.Shared, true)]
    [InlineData(DownloadUiMode.Torrent, UiSurfaceScope.NormalOnly, false)]
    [InlineData(DownloadUiMode.Torrent, UiSurfaceScope.TorrentOnly, true)]
    public void IsSurfaceVisible_TruthTable(DownloadUiMode mode, UiSurfaceScope scope, bool expected)
    {
        Assert.Equal(expected, UiModePolicy.IsSurfaceVisible(mode, scope));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("toolbar.resume")]
    [InlineData("menu.download-queue")]
    [InlineData("surface.not-registered.yet")]
    public void UnregisteredSurface_IsSharedAndNeverHidden(string? key)
    {
        Assert.Equal(UiSurfaceScope.Shared, UiModePolicy.ScopeOf(key));
        Assert.True(UiModePolicy.IsSurfaceVisible(DownloadUiMode.Normal, key));
        Assert.True(UiModePolicy.IsSurfaceVisible(DownloadUiMode.Torrent, key));
    }

    [Fact]
    public void FocusedModes_HideOnlyTheOppositeScope()
    {
        foreach (var (key, scope) in UiModePolicy.Surfaces)
        {
            if (scope == UiSurfaceScope.NormalOnly)
            {
                Assert.True(UiModePolicy.IsSurfaceVisible(DownloadUiMode.Normal, key));
                Assert.False(UiModePolicy.IsSurfaceVisible(DownloadUiMode.Torrent, key));
            }
            else
            {
                Assert.True(UiModePolicy.IsSurfaceVisible(DownloadUiMode.Torrent, key));
                Assert.False(UiModePolicy.IsSurfaceVisible(DownloadUiMode.Normal, key));
            }
        }
    }
}
