using Gannet.Core.Ui;
using Xunit;

namespace Gannet.Core.Tests.UiMode;

// The Torrent tools page is driven by pure catalog data. These tests pin the
// grouping, identifiers and mode keys so the shell can stay a thin renderer.
public sealed class TorrentToolCatalogTests
{
    [Fact]
    public void Ids_AreUnique()
    {
        var ids = TorrentToolCatalog.Tools.Select(tool => tool.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void EveryTool_HasTitleDescriptionAndKnownGroup()
    {
        Assert.All(TorrentToolCatalog.Tools, tool =>
        {
            Assert.False(string.IsNullOrWhiteSpace(tool.Title));
            Assert.False(string.IsNullOrWhiteSpace(tool.Description));
            Assert.Contains(tool.Group, TorrentToolCatalog.GroupOrder);
        });
    }

    [Fact]
    public void EveryGroup_HasAtLeastOneCard()
    {
        Assert.All(TorrentToolCatalog.GroupOrder, group =>
            Assert.NotEmpty(TorrentToolCatalog.InGroup(group)));
    }

    [Fact]
    public void InGroup_PreservesCatalogOrderAndFiltersOtherGroups()
    {
        var diagnose = TorrentToolCatalog.InGroup(TorrentToolCatalog.Diagnose).ToList();
        Assert.Equal(new[] { "doctor", "health", "linter", "swarm-recovery", "observer" },
            diagnose.Select(tool => tool.Id));
        Assert.All(diagnose, tool => Assert.Equal(TorrentToolCatalog.Diagnose, tool.Group));
    }

    [Fact]
    public void TorrentKeys_AreRegistered_AndSharedKeysFailOpen()
    {
        foreach (var tool in TorrentToolCatalog.Tools)
        {
            if (tool.SurfaceKey.StartsWith("menu.tools."))
            {
                // Shared tool: deliberately not in the registry, so it is shared.
                Assert.Equal(UiSurfaceScope.Shared, UiModePolicy.ScopeOf(tool.SurfaceKey));
            }
            else
            {
                Assert.Contains(tool.SurfaceKey, UiModePolicy.Surfaces.Keys);
                // Torrent cards use torrent-only keys; the media utilities use
                // their Normal-only keys so they disappear from this page in
                // Torrent mode.
                Assert.NotEqual(UiSurfaceScope.Shared, UiModePolicy.ScopeOf(tool.SurfaceKey));
            }
        }
    }

    [Fact]
    public void SharedTools_AreVisibleInBothModes()
    {
        foreach (var tool in TorrentToolCatalog.Tools.Where(t => t.SurfaceKey.StartsWith("menu.tools.")))
        {
            Assert.True(UiModePolicy.IsSurfaceVisible(DownloadUiMode.Normal, tool.SurfaceKey));
            Assert.True(UiModePolicy.IsSurfaceVisible(DownloadUiMode.Torrent, tool.SurfaceKey));
        }
    }

    [Fact]
    public void ScopedTools_FollowTheirSurfaceScope()
    {
        foreach (var tool in TorrentToolCatalog.Tools.Where(t => !t.SurfaceKey.StartsWith("menu.tools.")))
        {
            var scope = UiModePolicy.ScopeOf(tool.SurfaceKey);
            if (scope == UiSurfaceScope.NormalOnly)
            {
                Assert.True(UiModePolicy.IsSurfaceVisible(DownloadUiMode.Normal, tool.SurfaceKey));
                Assert.False(UiModePolicy.IsSurfaceVisible(DownloadUiMode.Torrent, tool.SurfaceKey));
            }
            else
            {
                Assert.False(UiModePolicy.IsSurfaceVisible(DownloadUiMode.Normal, tool.SurfaceKey));
                Assert.True(UiModePolicy.IsSurfaceVisible(DownloadUiMode.Torrent, tool.SurfaceKey));
            }
        }
    }

    [Fact]
    public void MediaUtilities_UseNormalOnlyKeys_AndDiagnosticsAreLast()
    {
        Assert.Equal("menu.stream-variant-picker", TorrentToolCatalog.Find("variant-picker")?.SurfaceKey);
        Assert.Equal("menu.dvr", TorrentToolCatalog.Find("dvr")?.SurfaceKey);
        Assert.Equal("menu.site-grabber", TorrentToolCatalog.Find("site-grabber")?.SurfaceKey);
        Assert.Equal(TorrentToolCatalog.Diagnostics, TorrentToolCatalog.Find("soak")?.Group);
        Assert.Equal(TorrentToolCatalog.Diagnostics, TorrentToolCatalog.Find("toolbar-responsive")?.Group);
        Assert.Equal(TorrentToolCatalog.Diagnostics, TorrentToolCatalog.GroupOrder[^1]);
    }

    [Fact]
    public void Shortcuts_AreOnlyWiredKeys_AndNeverDuplicated()
    {
        // Mirrors the keys MainWindow.OnWindowKeyDown actually handles. The
        // F18/F19/F25/F4 numbers in older menu gestures are feature IDs, so a
        // chip advertising one of them would be a dead shortcut.
        var wired = new[] { "F6", "F7", "F8", "F9", "F12", "F13", "F14", "F15", "F16" };
        var shortcuts = TorrentToolCatalog.Tools
            .Select(tool => tool.Shortcut)
            .Where(shortcut => shortcut is not null)
            .ToList();
        Assert.All(shortcuts, shortcut => Assert.Contains(shortcut, wired));
        Assert.Equal(shortcuts.Count, shortcuts.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Find_ReturnsTheCardOrNull()
    {
        Assert.Equal("Torrent Doctor", TorrentToolCatalog.Find("doctor")?.Title);
        Assert.Null(TorrentToolCatalog.Find("nope"));
        Assert.Null(TorrentToolCatalog.Find(null));
    }
}
