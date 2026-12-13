namespace Gannet.Core.Ui;

/// <summary>One card on the Torrent tools page.</summary>
/// <param name="Id">Stable identifier used by the shell to pick the opener.</param>
/// <param name="Group">Section heading the card belongs to.</param>
/// <param name="Title">Card title (the panel name).</param>
/// <param name="Description">One line explaining what the panel is for.</param>
/// <param name="Shortcut">
/// Keyboard shortcut label, or null when the panel has none.
/// Only keys the main window actually handles belong here: the F18/F19/F25/F4
/// numbers in older menu gestures are feature IDs, not shortcuts.
/// </param>
/// <param name="SurfaceKey">UiModePolicy surface key that decides the card's mode scope.</param>
public sealed record TorrentTool(
    string Id,
    string Group,
    string Title,
    string Description,
    string? Shortcut,
    string SurfaceKey);

/// <summary>
/// Pure metadata for the organised Torrent tools page. Kept out of WPF so the
/// grouping, ordering and identifiers are unit-tested; the shell only supplies
/// the opener for each <see cref="TorrentTool.Id"/>.
/// </summary>
public static class TorrentToolCatalog
{
    public const string Diagnose = "Diagnose";
    public const string SeedingAndPeers = "Seeding & peers";
    public const string Automation = "Automation";
    public const string FindAndFix = "Find & fix";
    public const string Configuration = "Configuration";
    public const string Utilities = "Utilities";
    // Verification-only surfaces live at the end so they never sit between a
    // user and the panels they open every day.
    public const string Diagnostics = "Diagnostics";

    /// <summary>Section order on the page. Cards keep this order inside a group.</summary>
    public static readonly IReadOnlyList<string> GroupOrder = new[]
    {
        Diagnose, SeedingAndPeers, Automation, FindAndFix, Configuration, Utilities, Diagnostics
    };

    public static readonly IReadOnlyList<TorrentTool> Tools = new[]
    {
        new TorrentTool("doctor", Diagnose, "Torrent Doctor", "Diagnose a stalled or unhealthy torrent and get a next step.", "F12", "menu.torrent-doctor"),
        new TorrentTool("health", Diagnose, "Health Score", "Score swarm health and explain which signals drag it down.", null, "menu.health-score"),
        new TorrentTool("linter", Diagnose, "Conflict Linter", "Find conflicting settings across profiles, caps and schedules.", "F8", "menu.tools.conflict-linter"),
        new TorrentTool("swarm-recovery", Diagnose, "Swarm Recovery", "Recover peers for a torrent that lost its swarm.", null, "menu.swarm-recovery"),
        new TorrentTool("observer", Diagnose, "Live & Timeline Observer", "Watch live state changes and the event timeline.", "F9", "menu.tools.observer"),

        // F13-F16 are handled but not advertised: most keyboards cannot send
        // those keys, so a chip would promise a shortcut the user cannot press.
        new TorrentTool("seeding", SeedingAndPeers, "Intelligent Seeding", "Control seeding goals, ratios and stop rules.", null, "menu.intelligent-seeding"),
        new TorrentTool("piece-priority", SeedingAndPeers, "Piece Priority", "Bias piece selection for streaming or first/last pieces.", null, "menu.piece-priority"),
        new TorrentTool("swarm-balance", SeedingAndPeers, "Swarm Balance", "Balance peers and connections across active torrents.", null, "menu.swarm-balance"),
        new TorrentTool("vpn-guard", SeedingAndPeers, "VPN Guard", "Pause torrents after the VPN link drops; protection takes >1 s (engine restart), not 200 ms.", null, "menu.vpn-guard"),

        new TorrentTool("scheduler", Automation, "Smart Scheduler", "Time-windowed speed and concurrency caps.", null, "menu.smart-scheduler"),
        new TorrentTool("rules", Automation, "Rules", "Automatic actions on torrent state, ratio or time.", null, "menu.rules"),
        new TorrentTool("watchdog", Automation, "Resource Protection", "Throttle or pause when the machine is under pressure.", null, "menu.resource-protection"),

        new TorrentTool("resolver", FindAndFix, "Smart Magnet Resolver", "Find the right files for a magnet link before downloading.", "F7", "menu.smart-magnet-resolver"),
        new TorrentTool("overrides", FindAndFix, "Per-Torrent Overrides", "Pin settings for one torrent without touching the defaults.", "F6", "menu.per-torrent-overrides"),

        new TorrentTool("settings-surface", Configuration, "Live Settings Surface", "See and change the settings that are in effect right now.", null, "menu.tools.live-settings"),
        new TorrentTool("profiles", Configuration, "Configuration Profiles", "Switch between saved setting profiles.", null, "menu.tools.profiles"),
        new TorrentTool("queue", Configuration, "Download Queue", "Inspect and reorder the queue.", null, "menu.tools.queue"),
        new TorrentTool("scanner", Configuration, "Antivirus Scanner", "Scan completed files with the Windows scanner.", null, "menu.tools.scanner"),

        // Everything else the Advanced Panels submenu used to hold. These are
        // shared tools, so the page can list them and the submenu can be retired
        // in Torrent mode without stranding anything.
        new TorrentTool("variant-picker", Utilities, "Stream Variant Picker", "Choose the video or audio variant before a stream download starts.", null, "menu.stream-variant-picker"),
        new TorrentTool("audio-extraction", Utilities, "Audio Extraction", "Pull the audio track from a media URL instead of the whole file.", null, "menu.tools.audio-extraction"),
        new TorrentTool("dvr", Utilities, "DVR Snapshot Recorder", "Record a one-shot HLS snapshot of a live stream.", null, "menu.dvr"),
        new TorrentTool("site-grabber", Utilities, "Site Grabber", "Mirror a site or FTP directory with include and exclude rules.", null, "menu.site-grabber"),
        new TorrentTool("speed-graph", Utilities, "Speed Graph", "Plot live download and upload throughput.", null, "menu.tools.speed-graph"),
        new TorrentTool("toast-preferences", Utilities, "Toast Preferences", "Choose which completion events raise an in-app toast.", null, "menu.tools.toast-preferences"),

        new TorrentTool("toolbar-responsive", Diagnostics, "Responsive Toolbar", "Preview how the toolbar behaves at narrow widths.", null, "menu.tools.toolbar-responsive"),
        new TorrentTool("soak", Diagnostics, "Final Soak", "Run the bounded end-to-end soak check.", null, "menu.tools.soak")
    };

    /// <summary>Cards for one section, in catalog order.</summary>
    public static IEnumerable<TorrentTool> InGroup(string group)
        => Tools.Where(tool => string.Equals(tool.Group, group, StringComparison.Ordinal));

    /// <summary>Looks a card up by its stable id; null when unknown.</summary>
    public static TorrentTool? Find(string? id)
        => id is null ? null : Tools.FirstOrDefault(tool => string.Equals(tool.Id, id, StringComparison.Ordinal));
}
