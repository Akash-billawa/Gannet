using System.Linq;
using System.Text.Json.Serialization;

namespace Gannet.Core.Engine;

// TASK 0.51 (Feature F10 / B2, spec pages 13-14, 19, 24): the per-torrent
// override model. One `TorrentPerTorrentOverrides` travels with the row
// (both in Row and in the infohash-keyed profile store) so the same
// overrides apply across app restarts and re-adds of the same infohash.
// All slots are nullable; null = "inherit from the global TorrentSettings".
//
// Covered overrides (spec table, Page 13):
//   1 Upload limit        max-upload-limit          Live         Always allowed
//   2 Download limit      max-download-limit        Live         Always allowed
//   3 Max peers           bt-max-peers              Live         Always allowed
//   4 Seeding goal        seed-time, seed-ratio    Restarts    Always allowed
//   5 Fallback trackers   bt-tracker                Restarts    Locked (private)
//   5 Excluded trackers   bt-exclude-tracker        Restarts    Locked (private)
//   6 File selection      select-file               Restarts    >=1 file; preflight again
//   7 Preview priority    bt-prioritize-piece      Restarts    Always allowed
//   8 Delete unselected   bt-remove-unselected-file Live/guard   AT-13 + confirmation
//   9 Peer exchange       enable-peer-exchange     Restarts    Locked (private)
//  10 Local peer discovery bt-enable-lpd            Restarts    Locked (private)
//
// "Locked" is computed (not persisted): tracker slots on private torrents
// are reported as Locked with reason "Private torrent" and cannot be set,
// not even via bulk edits.

public enum OverrideSlotState
{
    Inherit = 0,
    Set = 1,
    Locked = 2
}

public enum TorrentOverrideSlot
{
    UploadLimit = 0,
    DownloadLimit = 1,
    MaxPeers = 2,
    SeedGoal = 3,
    PreviewPriority = 4,
    Trackers = 5,
    FileSelection = 6,
    DeleteUnselectedFiles = 7,
    PeerExchange = 8,
    LocalPeerDiscovery = 9
}

public sealed class TorrentPerTorrentOverrides
{
    // Slot 1: upload cap in bytes (aria2 max-upload-limit = bytes). null = inherit.
    public long? UploadLimitBytes { get; set; }

    // Slot 2: download cap in bytes (aria2 max-download-limit = bytes). null = inherit.
    public long? DownloadLimitBytes { get; set; }

    // Slot 3: max peers for THIS torrent (bt-max-peers). null = inherit.
    public int? MaxPeers { get; set; }

    // Slot 4: seed goal (seed-time / seed-ratio). null = inherit.
    public TorrentSeedGoalMode? SeedGoal { get; set; }
    public double? SeedRatio { get; set; }
    public double? SeedTimeMinutes { get; set; }

    // Slot 5: trackers for THIS torrent. Always null on private torrents
    // (the lock invariant). Lists ship as additive-or-replace lists, never
    // mixed with global tracker exclusions in public rows.
    public List<string>? AdditionalTrackers { get; set; }
    public List<string>? ExcludedTrackers { get; set; }

    // Slot 6: 1-based indices selected for download (select-file = 1,2,3).
    public List<int>? SelectedFileIndices { get; set; }

    // Slot 7: preview priority head=1M,tail=1M (bt-prioritize-piece).
    public bool? PreviewPriority { get; set; }

    // TASK 0.87 (F6): an explicit bt-prioritize-piece value produced by the
    // Gate-routed piece-priority controller (e.g. "head=200,tail=200"). When set
    // it takes precedence over the legacy bool; the legacy path is unchanged.
    public string? PiecePriorityValue { get; set; }

    // Slot 8: delete unselected files when finished (bt-remove-unselected-file).
    // Off by default; enforced with the AT-13 preflight guard at every set.
    public bool? DeleteUnselectedFiles { get; set; }

    // Slot 9: per-torrent Peer Exchange (enable-peer-exchange). null = inherit
    // the global discovery switch. Locked off for private torrents.
    public bool? EnablePeerExchange { get; set; }

    // Slot 10: per-torrent Local Peer Discovery (bt-enable-lpd). null = inherit
    // the global discovery switch. Locked off for private torrents.
    public bool? EnableLocalPeerDiscovery { get; set; }

    public bool HasAnySetSlot()
        => UploadLimitBytes is not null || DownloadLimitBytes is not null
        || MaxPeers is not null
        || SeedGoal is not null || SeedRatio is not null || SeedTimeMinutes is not null
        || AdditionalTrackers is not null || ExcludedTrackers is not null
        || SelectedFileIndices is not null
        || PreviewPriority is not null || PiecePriorityValue is not null
        || DeleteUnselectedFiles is not null
        || EnablePeerExchange is not null || EnableLocalPeerDiscovery is not null;

    // Slot classifier: Set whenever the slot has an explicit value;
    // otherwise Inherit. Tracker slots are Locked on private torrents
    // regardless of value (defense-in-depth, never persist or honor them).
    public OverrideSlotState Classify(TorrentOverrideSlot slot, bool isPrivate)
        => slot switch
        {
            TorrentOverrideSlot.Trackers => isPrivate
                ? OverrideSlotState.Locked
                : (AdditionalTrackers is not null || ExcludedTrackers is not null)
                    ? OverrideSlotState.Set
                    : OverrideSlotState.Inherit,
            TorrentOverrideSlot.PeerExchange => isPrivate
                ? OverrideSlotState.Locked
                : EnablePeerExchange is not null ? OverrideSlotState.Set : OverrideSlotState.Inherit,
            TorrentOverrideSlot.LocalPeerDiscovery => isPrivate
                ? OverrideSlotState.Locked
                : EnableLocalPeerDiscovery is not null ? OverrideSlotState.Set : OverrideSlotState.Inherit,
            TorrentOverrideSlot.UploadLimit =>
                UploadLimitBytes is not null ? OverrideSlotState.Set : OverrideSlotState.Inherit,
            TorrentOverrideSlot.DownloadLimit =>
                DownloadLimitBytes is not null ? OverrideSlotState.Set : OverrideSlotState.Inherit,
            TorrentOverrideSlot.MaxPeers =>
                MaxPeers is not null ? OverrideSlotState.Set : OverrideSlotState.Inherit,
            TorrentOverrideSlot.SeedGoal =>
                (SeedGoal is not null || SeedRatio is not null || SeedTimeMinutes is not null)
                    ? OverrideSlotState.Set
                    : OverrideSlotState.Inherit,
            TorrentOverrideSlot.FileSelection =>
                SelectedFileIndices is not null ? OverrideSlotState.Set : OverrideSlotState.Inherit,
            TorrentOverrideSlot.PreviewPriority =>
                (PreviewPriority is not null || PiecePriorityValue is not null) ? OverrideSlotState.Set : OverrideSlotState.Inherit,
            TorrentOverrideSlot.DeleteUnselectedFiles =>
                DeleteUnselectedFiles is not null ? OverrideSlotState.Set : OverrideSlotState.Inherit,
            _ => OverrideSlotState.Inherit
        };

    public bool SlotIsLocked(TorrentOverrideSlot slot, bool isPrivate)
        => isPrivate && slot is TorrentOverrideSlot.Trackers
            or TorrentOverrideSlot.PeerExchange
            or TorrentOverrideSlot.LocalPeerDiscovery;

    // True if any restriction-picking slot (slot 4/5/6/7/8) has an explicit
    // value - these need a torrent reconnect on save; slots 1..3 are Live.
    public bool HasRestartScopeOverride()
        => SeedGoal is not null || SeedRatio is not null || SeedTimeMinutes is not null
        || AdditionalTrackers is not null || ExcludedTrackers is not null
        || SelectedFileIndices is not null
        || PreviewPriority is not null || PiecePriorityValue is not null
        || DeleteUnselectedFiles is not null
        || EnablePeerExchange is not null || EnableLocalPeerDiscovery is not null;

    public TorrentPerTorrentOverrides Clone()
        => new()
        {
            UploadLimitBytes = UploadLimitBytes,
            DownloadLimitBytes = DownloadLimitBytes,
            MaxPeers = MaxPeers,
            SeedGoal = SeedGoal,
            SeedRatio = SeedRatio,
            SeedTimeMinutes = SeedTimeMinutes,
            AdditionalTrackers = AdditionalTrackers?.ToList(),
            ExcludedTrackers = ExcludedTrackers?.ToList(),
            SelectedFileIndices = SelectedFileIndices?.ToList(),
            PreviewPriority = PreviewPriority,
            PiecePriorityValue = PiecePriorityValue,
            DeleteUnselectedFiles = DeleteUnselectedFiles,
            EnablePeerExchange = EnablePeerExchange,
            EnableLocalPeerDiscovery = EnableLocalPeerDiscovery
        };
}

// Normalizes a BitTorrent info hash from any common shape
// (urn:btih: prefix, uppercase, whitespace) to a 40-char lowercase hex v1
// infohash when possible; returns null otherwise. Used for infohash-keyed
// override persistence so the same torrent re-added later restores them.
public static class TorrentInfoHash
{
    public static string? Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var hex = raw.Trim();
        if (hex.StartsWith("urn:btih:", StringComparison.OrdinalIgnoreCase))
            hex = hex["urn:btih:".Length..];
        if (hex.StartsWith("urn:btih", StringComparison.OrdinalIgnoreCase))
            hex = hex["urn:btih".Length..];
        hex = hex.Trim();
        // v1 = 40 hex chars; v2 = 64 hex chars; both live in the same store.
        if (hex.Length != 40 && hex.Length != 64) return null;
        if (hex.Any(c => !System.Uri.IsHexDigit(c))) return null;
        return hex.ToLowerInvariant();
    }
}

// JSON profile-store codec for the infohash-keyed override map.
//   <profileRoot>\torrent-overrides.json
// Key = normalized infohash (v1 or v2 hex), value = TorrentPerTorrentOverrides.
public static class TorrentOverridesStore
{
    public const string FileName = "torrent-overrides.json";

    public static string FilePath => Path.Combine(Gannet.Core.Engine.ProfileRoot.Root, FileName);

    public static Dictionary<string, TorrentPerTorrentOverrides> Load()
    {
        var result = new Dictionary<string, TorrentPerTorrentOverrides>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var file = FilePath;
            if (!File.Exists(file)) return result;
            var dto = System.Text.Json.JsonSerializer
                .Deserialize<OverridesStoreDto>(File.ReadAllText(file));
            if (dto?.Entries is null) return result;
            foreach (var (key, value) in dto.Entries)
            {
                if (value is not null)
                    result[key] = value;
            }
        }
        catch { /* malformed store -> treat as empty */ }
        return result;
    }

    public static void Save(IReadOnlyDictionary<string, TorrentPerTorrentOverrides> map)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var dto = new OverridesStoreDto
            {
                Entries = map.ToDictionary(k => k.Key, v => v.Value, StringComparer.OrdinalIgnoreCase)
            };
            var json = System.Text.Json.JsonSerializer.Serialize(dto,
                new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
            System.IO.File.WriteAllText(FilePath, json);
        }
        catch { /* best-effort */ }
    }

    private sealed class OverridesStoreDto
    {
        public Dictionary<string, TorrentPerTorrentOverrides>? Entries { get; set; }
    }
}
