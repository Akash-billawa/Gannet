namespace Gannet.Core.Ui;

/// <summary>
/// The two focused main-window modes. <see cref="Normal"/> is the default for
/// missing settings and for settings files written before this feature.
/// </summary>
public enum DownloadUiMode
{
    Normal = 0,
    Torrent = 1
}

/// <summary>Which mode(s) a single UI surface belongs to.</summary>
public enum UiSurfaceScope
{
    Shared = 0,
    NormalOnly = 1,
    TorrentOnly = 2
}

/// <summary>
/// Pure, WPF-free policy for the Normal/Torrent UI switch. The shell maps
/// named controls to the surface keys registered here and asks
/// <see cref="IsSurfaceVisible(DownloadUiMode, string?)"/> for visibility.
///
/// Design rules:
/// - Unregistered keys are <see cref="UiSurfaceScope.Shared"/> (fail open): a
///   control added later is never silently hidden by an old registry.
/// - Both modes keep every shared surface; each mode only hides the opposite
///   scope's options. Transfer rows are never filtered.
/// - Unknown/missing persisted values (including the retired "all" value)
///   parse to <see cref="DownloadUiMode.Normal"/>.
/// </summary>
public static class UiModePolicy
{
    public const string NormalValue = "normal";
    public const string TorrentValue = "torrent";

    /// <summary>Every surface whose visibility depends on the mode.</summary>
    /// <remarks>
    /// Shared surfaces (Resume, Stop, Import/Export, Search, status filters,
    /// queues, settings, Observer, Linter, Scanner, ...) are intentionally not
    /// listed; they are shared by default.
    /// </remarks>
    private static readonly IReadOnlyDictionary<string, UiSurfaceScope> Scopes =
        new Dictionary<string, UiSurfaceScope>(StringComparer.OrdinalIgnoreCase)
        {
            // Normal-download-only surfaces: HTTP/FTP and HLS/DASH media paths.
            ["toolbar.grabber"] = UiSurfaceScope.NormalOnly,
            ["menu.site-grabber"] = UiSurfaceScope.NormalOnly,
            ["menu.add-batch-download"] = UiSurfaceScope.NormalOnly,
            ["menu.stream-variant-picker"] = UiSurfaceScope.NormalOnly,
            ["menu.audio-extraction"] = UiSurfaceScope.NormalOnly,
            ["menu.dvr"] = UiSurfaceScope.NormalOnly,

            // Torrent-only surfaces: everything backed by the torrent engine or
            // its cap contributors (C1/F4/F6/F12/F16/F18/F19/F21/F23/F25).
            ["toolbar.seeding"] = UiSurfaceScope.TorrentOnly,
            ["toolbar.caps"] = UiSurfaceScope.TorrentOnly,
            ["header.smart-scheduler-panel"] = UiSurfaceScope.TorrentOnly,
            ["status.alternate-speed"] = UiSurfaceScope.TorrentOnly,
            ["menu.seed-existing-torrent"] = UiSurfaceScope.TorrentOnly,
            ["menu.smart-magnet-resolver"] = UiSurfaceScope.TorrentOnly,
            ["menu.torrent-doctor"] = UiSurfaceScope.TorrentOnly,
            ["menu.intelligent-seeding"] = UiSurfaceScope.TorrentOnly,
            ["menu.smart-scheduler"] = UiSurfaceScope.TorrentOnly,
            ["menu.rules"] = UiSurfaceScope.TorrentOnly,
            ["menu.resource-protection"] = UiSurfaceScope.TorrentOnly,
            ["menu.swarm-balance"] = UiSurfaceScope.TorrentOnly,
            ["menu.health-score"] = UiSurfaceScope.TorrentOnly,
            ["menu.piece-priority"] = UiSurfaceScope.TorrentOnly,
            ["menu.swarm-recovery"] = UiSurfaceScope.TorrentOnly,
            ["menu.vpn-guard"] = UiSurfaceScope.TorrentOnly,
            ["menu.per-torrent-overrides"] = UiSurfaceScope.TorrentOnly,

            // The organised Torrent tools page is torrent chrome: it is not
            // reachable in Normal mode, and leaving Torrent closes it.
            ["toolbar.torrent-tools"] = UiSurfaceScope.TorrentOnly,
            ["menu.torrent-tools"] = UiSurfaceScope.TorrentOnly,

            // The classic submenu is the Normal-mode fallback. Every entry it
            // holds also exists on the Torrent tools page, so in Torrent mode
            // the page is the single place panels are opened from.
            ["menu.advanced-panels"] = UiSurfaceScope.NormalOnly
        };

    /// <summary>Read-only view of the registered mode-scoped surfaces.</summary>
    public static IReadOnlyDictionary<string, UiSurfaceScope> Surfaces => Scopes;

    /// <summary>
    /// Parses a persisted mode. Missing, blank, unknown and retired values
    /// ("all") fall back to <see cref="DownloadUiMode.Normal"/>.
    /// </summary>
    public static DownloadUiMode Parse(string? value)
    {
        var trimmed = value?.Trim();
        if (string.Equals(trimmed, TorrentValue, StringComparison.OrdinalIgnoreCase))
            return DownloadUiMode.Torrent;
        return DownloadUiMode.Normal;
    }

    /// <summary>Stable lowercase value written to <c>settings.json</c>.</summary>
    public static string Serialize(DownloadUiMode mode)
        => mode == DownloadUiMode.Torrent ? TorrentValue : NormalValue;

    /// <summary>Scope of a registered surface; unknown keys are shared.</summary>
    public static UiSurfaceScope ScopeOf(string? surfaceKey)
        => surfaceKey is not null && Scopes.TryGetValue(surfaceKey, out var scope)
            ? scope
            : UiSurfaceScope.Shared;

    /// <summary>The single visibility truth table for the whole shell.</summary>
    public static bool IsSurfaceVisible(DownloadUiMode mode, UiSurfaceScope scope)
        => mode == DownloadUiMode.Torrent
            ? scope != UiSurfaceScope.NormalOnly
            : scope != UiSurfaceScope.TorrentOnly;

    /// <summary>Convenience overload for controls identified by registry key.</summary>
    public static bool IsSurfaceVisible(DownloadUiMode mode, string? surfaceKey)
        => IsSurfaceVisible(mode, ScopeOf(surfaceKey));
}
