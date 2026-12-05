using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using Gannet.Core.Models;

namespace Gannet.Core.Engine;

// TASK 0.58 (Feature F17 / C2, spec - "Peer and Tracker Inspector UI",
// Page 4 / Page 8 / Page 14 / Page 18 / Page 20 / Page 23 + AT-10): the
// machine-readable peer and tracker-tier inspector model.
//
// The one inviolable rule (spec Page 18): aria2 tellStatus lists tiers
// (bittorrent.announceList) but NOT per-tracker health - the UI therefore
// shows tiers with zero green or red dots, and NEVER claims a tracker is
// healthy or broken (AT-10 pass criterion).
//
// Private torrents (spec Page 14): once the private flag is seen, DHT, PEX
// and LPD are shown as Off for that torrent, because aria2 ignores them there.
//
// Safety Invariant 5: peerId text that reaches the UI is escaped - no raw
// control characters anywhere in the report/list.
public sealed record TorrentPeerEntry(
    string Ip,
    int Port,
    string Endpoint,
    bool IsSeeder,
    long DownloadSpeedBytes,
    long UploadSpeedBytes,
    bool AmChoking,
    bool PeerChoking,
    double ProgressPercent,
    string ClientOrPeerId);

public sealed record TorrentInspectorSnapshot(
    string RowName,
    string InfoHash,
    string State,
    bool IsPrivate,
    bool IsEngineAttached,
    int ConnectedPeerCount,
    int SeederCount,
    string DhtStatus,
    string PexStatus,
    string LpdStatus,
    IReadOnlyList<TorrentPeerEntry> Peers,
    IReadOnlyList<IReadOnlyList<string>> EffectiveTiers);

public static class TorrentPeerInspector
{
    /// <summary>Choice strings shown in the discovery status line.</summary>
    public const string OffPrivate = "Off (Private torrent)";
    public const string On = "On";
    public const string Off = "Off";

    /// <summary>
    /// Parse aria2.getPeers output. Never throws on malformed or partial
    /// JSON - a broken entry is skipped, not fatal; an empty array yields
    /// an empty list.
    /// </summary>
    public static IReadOnlyList<TorrentPeerEntry> ParseGetPeersJson(JsonElement peersArray)
    {
        var entries = new List<TorrentPeerEntry>();
        if (peersArray.ValueKind != JsonValueKind.Array) return entries;

        foreach (var node in peersArray.EnumerateArray())
        {
            if (node.ValueKind != JsonValueKind.Object) continue;
            try
            {
                var ip = ReadString(node, "ip") ?? string.Empty;
                if (ip.Length == 0) continue;
                var port = ReadInt(node, "port");
                var seeder = ReadBool(node, "seeder");
                var downloadSpeed = ReadLong(node, "downloadSpeed");
                var uploadSpeed = ReadLong(node, "uploadSpeed");
                var amChoking = ReadBool(node, "amChoking");
                var peerChoking = ReadBool(node, "peerChoking");
                var progress = ComputeProgressFromBitfield(ReadString(node, "bitfield"));
                var client = SanitizeClientId(ReadString(node, "peer-id")
                    ?? ReadString(node, "peerId")
                    ?? ReadString(node, "peer_id"));

                entries.Add(new TorrentPeerEntry(
                    Ip: ip,
                    Port: port,
                    Endpoint: $"{ip}:{port.ToString(CultureInfo.InvariantCulture)}",
                    IsSeeder: seeder,
                    DownloadSpeedBytes: downloadSpeed,
                    UploadSpeedBytes: uploadSpeed,
                    AmChoking: amChoking,
                    PeerChoking: peerChoking,
                    ProgressPercent: progress,
                    ClientOrPeerId: client));
            }
            catch
            {
                // Never throw on malformed or partial JSON fields.
            }
        }
        return entries;
    }

    /// <summary>
    /// Escape any control / bidi characters for display (Safety Invariant 5).
    /// </summary>
    public static string SanitizeClientId(string? value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        var sb = new StringBuilder(value.Length + 16);
        foreach (var ch in value)
        {
            if (ch < 0x20 || char.IsControl(ch) || ch == 0x202E || ch == 0x202D)
            {
                sb.Append(ch switch
                {
                    '\n' => "\\n",
                    '\r' => "\\r",
                    '\t' => "\\t",
                    _ => $"\\u{(int)ch:X4}"
                });
                continue;
            }
            if (ch == 0x2028 || ch == 0x2029)
            {
                sb.Append($"\\u{(int)ch:X4}");
                continue;
            }
            sb.Append(ch);
        }
        return sb.ToString();
    }

    /// <summary>
    /// Compute the set-bits ratio of the aria2 hex bitfield string as a
    /// 0..100 progress value. Tolerates odd lengths and hex letters;
    /// invalid hex fragments decode as 0 bits.
    /// </summary>
    public static double ComputeProgressFromBitfield(string? bitfieldHex)
    {
        if (string.IsNullOrWhiteSpace(bitfieldHex)) return 0d;
        var hex = bitfieldHex.Trim();
        if (hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) hex = hex[2..];
        if (hex.Length == 0) return 0d;

        var bitsPerNibble = 4 * hex.Length;
        if (bitsPerNibble == 0) return 0d;

        var set = 0;
        foreach (var ch in hex)
        {
            if (!TryNibble(ch, out var nibble)) continue;
            set += PopCount(nibble);
        }
        var progress = 100.0 * set / bitsPerNibble;
        if (progress >= 100d) return 100d;
        if (progress <= 0d) return 0d;
        return Math.Round(progress, 1);
    }

    private static bool TryNibble(char ch, out int nibble)
    {
        if (ch >= '0' && ch <= '9') { nibble = ch - '0'; return true; }
        if (ch >= 'a' && ch <= 'f') { nibble = 10 + (ch - 'a'); return true; }
        if (ch >= 'A' && ch <= 'F') { nibble = 10 + (ch - 'A'); return true; }
        nibble = 0;
        return false;
    }

    private static int PopCount(int nibble) => nibble switch
    {
        0 => 0, 1 => 1, 2 => 1, 3 => 2, 4 => 1, 5 => 2, 6 => 2, 7 => 3,
        8 => 1, 9 => 2, 10 => 2, 11 => 3, 12 => 2, 13 => 3, 14 => 3, 15 => 4,
        _ => 0
    };

    /// <summary>
    /// Build the DHT/PEX/LPD status text for a row (spec Page 14).
    /// Private torrents: all three are Off for that torrent, because aria2
    /// ignores them there. Public torrents: On/Off from the global settings.
    /// </summary>
    public static (string DhtStatus, string PexStatus, string LpdStatus) BuildDiscoveryStatus(
        TorrentSettings settings, bool isPrivate)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (isPrivate)
        {
            return (OffPrivate, OffPrivate, OffPrivate);
        }
        return (
            settings.EnableDht ? On : Off,
            settings.EnablePeerExchange ? On : Off,
            settings.EnableLocalPeerDiscovery ? On : Off);
    }

    /// <summary>
    /// Format a single peer line for the inspector list, e.g.
    /// "127.0.0.1:6977 | Seeder | DL: 50.0 KB/s | UL: 0 B/s | Progress: 100% | Choke: Open/Open".
    /// </summary>
    public static string FormatPeerLine(TorrentPeerEntry peer)
    {
        var choke = (peer.AmChoking ? "AmChoking" : "Open") + "/" + (peer.PeerChoking ? "PeerChoking" : "Open");
        return string.Create(CultureInfo.InvariantCulture,
            $"{peer.Endpoint} | {(peer.IsSeeder ? "Seeder" : "Peer")} | DL: {FormatSpeed(peer.DownloadSpeedBytes)} | UL: {FormatSpeed(peer.UploadSpeedBytes)} | Progress: {peer.ProgressPercent:0}% | Choke: {choke}");
    }

    /// <summary>Human-friendly B/s KB/s MB/s GB/s string, culture-invariant.</summary>
    public static string FormatSpeed(long bytesPerSecond)
    {
        if (bytesPerSecond < 1024) return $"{bytesPerSecond} B/s";
        if (bytesPerSecond < 1024L * 1024) return $"{bytesPerSecond / 1024.0:0.0} KB/s";
        if (bytesPerSecond < 1024L * 1024 * 1024) return $"{bytesPerSecond / (1024.0 * 1024):0.0} MB/s";
        return $"{bytesPerSecond / (1024.0 * 1024 * 1024):0.0} GB/s";
    }

    private static string? ReadString(JsonElement node, string key)
    {
        if (!node.TryGetProperty(key, out var e)) return null;
        return e.ValueKind switch
        {
            JsonValueKind.String => e.GetString(),
            JsonValueKind.Number => e.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => e.GetRawText()
        };
    }

    private static int ReadInt(JsonElement node, string key)
    {
        if (!node.TryGetProperty(key, out var e)) return 0;
        return e.ValueKind switch
        {
            JsonValueKind.Number => e.TryGetInt32(out var n) ? n : 0,
            JsonValueKind.String => int.TryParse(e.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0,
            _ => 0
        };
    }

    private static long ReadLong(JsonElement node, string key)
    {
        if (!node.TryGetProperty(key, out var e)) return 0;
        return e.ValueKind switch
        {
            JsonValueKind.Number => e.TryGetInt64(out var n) ? n : 0,
            JsonValueKind.String => long.TryParse(e.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0,
            _ => 0
        };
    }

    private static bool ReadBool(JsonElement node, string key)
    {
        if (!node.TryGetProperty(key, out var e)) return false;
        return e.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String => string.Equals(e.GetString(), "true", StringComparison.OrdinalIgnoreCase),
            _ => false
        };
    }

    /// <summary>
    /// Redact a tracker / announce URL list for display. Delegates to the
    /// centralized redactor so no host or passkey leaks through any other
    /// code path. Returns the redacted string for direct binding.
    /// </summary>
    public static string RedactUrlForDisplay(string? url)
        => url is null ? string.Empty : TrackerSecret.RedactUrl(url).Replace("%2A%2A%2A", "[REDACTED]", StringComparison.OrdinalIgnoreCase).Replace("***", "[REDACTED]", StringComparison.Ordinal);
}
