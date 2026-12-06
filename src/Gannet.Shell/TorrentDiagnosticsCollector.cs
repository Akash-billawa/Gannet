using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Gannet.Core.Engine;

namespace Gannet.Shell;

// TASK 0.56 (Feature F15 / B9, spec - "Diagnostics Copy Button & Full AT-15
// Integrated Gate"): gathers the live diagnostics inputs for the torrent rows
// and produces builder-ready entries. Async, bounded, never throws - any
// unreadable engine fact degrades to 0/empty for that row, not an error.
//
// Attached rows (row.Aria2Gid non-blank, shared engine running): peers/seeders
// from aria2.tellStatus (["numPeers","numSeeders","connections","bittorrent"]),
// the effective option map from aria2.getOption (live, exact), and the tracker
// tier structure from bittorrent.announceList. Unattached rows fall back to the
// offline computation: the descriptor's native announce tiers via
// TorrentDescriptorStore + TorrentPreview + ComputeEffectiveTiers (F13), and
// the option map from TorrentOptionBuilder.Build (with the row's
// TorrentPerTorrentOverrides applied) exactly as a submission would build it.
internal static class TorrentDiagnosticsCollector
{
    // A row is a torrent row exactly when the tracker-merge surface treats it
    // as one (StreamType == "torrent" or a magnet source URL).
    public static bool IsTorrentRow(DownloadRow row)
        => row is not null
           && (string.Equals(row.StreamType, "torrent", StringComparison.OrdinalIgnoreCase)
               || MagnetLink.IsMagnet(row.Url));

    public static async Task<IReadOnlyList<TorrentRowDiagnosticEntry>> CollectAsync(
        IReadOnlyList<DownloadRow> rows,
        TorrentSettings settings,
        Aria2EngineCapabilities? capabilities)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var engine = SharedAria2Engine.TryGet();
        var entries = new List<TorrentRowDiagnosticEntry>();
        foreach (var row in rows ?? Array.Empty<DownloadRow>())
        {
            if (!IsTorrentRow(row)) continue;
            var gid = row.Aria2Gid;
            var attached = engine is not null && !string.IsNullOrWhiteSpace(gid);

            int peers = 0, seeders = 0;
            IReadOnlyDictionary<string, string>? options = null;
            IReadOnlyList<IReadOnlyList<string>>? tiers = null;

            if (attached)
            {
                try
                {
                    var status = await engine!.TellStatusAsync(gid!).ConfigureAwait(false);
                    peers = ReadCount(status, "numPeers", "connections");
                    seeders = ReadCount(status, "numSeeders");
                    tiers = TorrentEffectiveTiers.ParseFromTellStatusNode(status);
                }
                catch { peers = 0; seeders = 0; tiers = null; }
                try
                {
                    var node = await engine!.GetOptionsAsync(gid!).ConfigureAwait(false);
                    var map = ReadOptionMap(node);
                    options = map.Count > 0 ? map : null;
                }
                catch { options = null; }
            }

            // Offline fallback (spec): applies when the row is unattached - or when
            // the engine cannot answer for it (e.g. a stale gid from a previous
            // process lifetime). Restored paused jobs keep FilePersistedGid values
            // that are dead in the new engine; the report stays honest either way.
            if (tiers is null || tiers.Count == 0)
            {
                tiers = ComputeOfflineTiers(row, settings);
            }
            options ??= ComputeOfflineOptions(row, settings, capabilities);

            var tierList = tiers ?? Array.Empty<IReadOnlyList<string>>();
            var urlCount = tierList.Sum(t => t?.Count ?? 0);
            entries.Add(new TorrentRowDiagnosticEntry(
                CycleId: row.CycleId,
                Name: row.FileNameText ?? "n/a",
                InfoHash: string.IsNullOrWhiteSpace(row.TorrentInfoHash) ? "n/a" : row.TorrentInfoHash,
                State: row.State.ToString(),
                IsPrivate: row.TorrentIsPrivate,
                PeerCount: peers,
                SeederCount: seeders,
                TrackerTierCount: tierList.Count,
                TrackerUrlCount: urlCount,
                EffectiveOptions: options));
        }
        return entries;
    }

    /// <summary>aria2.getGlobalOption as a sorted string dictionary, values as reported. Never throws.</summary>
    public static async Task<IReadOnlyDictionary<string, string>?> CollectLiveGlobalOptionsAsync()
    {
        try
        {
            var engine = SharedAria2Engine.TryGet();
            if (engine is null) return null;
            var node = await engine.RpcAsync("aria2.getGlobalOption").ConfigureAwait(false);
            if (node is not JsonObject obj) return null;
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var kvp in obj)
            {
                if (kvp.Value is null) continue;
                var value = kvp.Value is JsonValue ? kvp.Value.ToString() : kvp.Value.ToJsonString();
                if (value is not null) map[kvp.Key] = value;
            }
            return map;
        }
        catch { return null; }
    }

    /// <summary>The live RPC secret of the running shared engine, when there is one.</summary>
    public static string? ActiveEngineRpcSecret() => SharedAria2Engine.TryGet()?.Secret;

    /// <summary>
    /// TASK 0.58 (Feature F17 / C2): effective announce tiers for a row -
    /// live bittorrent.announceList when the row has an attached gid and the
    /// engine answers (already redacted), else the deterministic offline
    /// composition (descriptor tiers + current exclusion/fallback settings,
    /// private-tier strip handled by ComputeEffectiveTiers). Never throws.
    /// </summary>
    public static async Task<IReadOnlyList<IReadOnlyList<string>>> CollectEffectiveTiersAsync(
        DownloadRow row, TorrentSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (row is null) return Array.Empty<IReadOnlyList<string>>();
        var engine = SharedAria2Engine.TryGet();
        if (engine is not null && !string.IsNullOrWhiteSpace(row.Aria2Gid))
        {
            try
            {
                var status = await engine.TellStatusAsync(row.Aria2Gid!).ConfigureAwait(false);
                var live = TorrentEffectiveTiers.ParseFromTellStatusNode(status);
                if (live.Count > 0) return live;
            }
            catch { /* offline fallback below */ }
        }
        return ComputeOfflineTiers(row, settings);
    }

    private static int ReadCount(JsonNode? status, params string[] keys)
    {
        if (status is not JsonObject obj) return 0;
        foreach (var key in keys)
        {
            try
            {
                var node = obj[key];
                if (node is null) continue;
                var s = node.ToString();
                if (int.TryParse(s, System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture, out var n))
                {
                    return n < 0 ? 0 : n;
                }
            }
            catch { /* try next key */ }
        }
        return 0;
    }

    private static IReadOnlyDictionary<string, string> ReadOptionMap(JsonNode? node)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (node is not JsonObject obj) return map;
        foreach (var kvp in obj)
        {
            if (kvp.Value is null) continue;
            var value = kvp.Value is JsonValue ? kvp.Value.ToString() : kvp.Value.ToJsonString();
            if (value is not null) map[kvp.Key] = value;
        }
        return map;
    }

    private static IReadOnlyList<IReadOnlyList<string>> ComputeOfflineTiers(DownloadRow row, TorrentSettings settings)
    {
        IReadOnlyList<IReadOnlyList<string>> native = Array.Empty<IReadOnlyList<string>>();
        try
        {
            var bytes = TorrentDescriptorStore.TryRead(row.JournalPath, row.TorrentInfoHash);
            if (bytes is not null)
            {
                var preview = TorrentPreview.Parse(bytes);
                if (preview.Available)
                {
                    native = preview.AnnounceList.Count > 0
                        ? preview.AnnounceList
                        : preview.Announce is { Length: > 0 } single
                            ? new[] { new[] { single } }
                            : Array.Empty<IReadOnlyList<string>>();
                }
            }
        }
        catch { native = Array.Empty<IReadOnlyList<string>>(); }

        try
        {
            return TorrentEffectiveTiers.ComputeEffectiveTiers(
                native, settings.ExcludedTrackers, settings.FallbackTrackers, row.TorrentIsPrivate);
        }
        catch { return Array.Empty<IReadOnlyList<string>>(); }
    }

    private static IReadOnlyDictionary<string, string> ComputeOfflineOptions(
        DownloadRow row, TorrentSettings settings, Aria2EngineCapabilities? capabilities)
    {
        try
        {
            var result = TorrentOptionBuilder.Build(
                settings, row.TorrentIsPrivate, inspector: null, targetDirectory: null,
                capabilities: capabilities, overrides: row.TorrentOverrides);
            return result?.Options
                ?? (IReadOnlyDictionary<string, string>)new Dictionary<string, string>();
        }
        catch { return new Dictionary<string, string>(); }
    }
}
