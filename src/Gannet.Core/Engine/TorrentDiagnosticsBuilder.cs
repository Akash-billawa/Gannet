using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Gannet.Core.Engine;

// TASK 0.56 (Feature F15 / B9, spec - "Diagnostics Copy Button & Full AT-15
// Integrated Gate", Page 12 & Page 24): the machine-readable diagnostics
// report that the "Copy diagnostics" button places on the clipboard.
//
// Content: the bundled engine's identity (version / enabled features /
// accepted --file-allocation values / binary sha256 from the one-time
// capability probe), the effective global torrent configuration, the live
// engine global options when the shared engine is running, and - per torrent
// row - the effective option map with the peer / seeder / tracker tier /
// tracker URL counts.
//
// Safety Invariant 7 (zero secrets in an exported/logged surface, AT-15):
// THIS REPORT IS FOR EXPORT. Every tracker URL (bt-tracker,
// bt-exclude-tracker), every magnet/source URL, every value that looks like
// an announce URL and the whole final document pass through Gannet's
// centralized secret/passkey redactor (TrackerSecret.RedactUrl):
//   ?passkey=SECRET  ->  ?passkey=[REDACTED]   (or full query redaction)
//   /announce/<token> / /<token>/announce  ->  /[REDACTED]/announce
// and - defense in depth - any literal occurrence of the live RPC secret
// (activeRpcSecretToScrub) anywhere in the output is replaced with
// [REDACTED]. Host names are never touched. The redaction marker written to
// the output is exactly "[REDACTED]".
public sealed record TorrentRowDiagnosticEntry(
    string CycleId,
    string Name,
    string InfoHash,
    string State,
    bool IsPrivate,
    int PeerCount,
    int SeederCount,
    int TrackerTierCount,
    int TrackerUrlCount,
    IReadOnlyDictionary<string, string> EffectiveOptions);

public static class TorrentDiagnosticsBuilder
{
    /// <summary>Marker used for every redacted value in the output.</summary>
    public const string Redacted = "[REDACTED]";

    /// <summary>
    /// Build the diagnostics report. Never throws on bad input (falls back to
    /// "unknown" placeholders); pure; deterministic apart from the
    /// GeneratedUtc line and the row order supplied by the caller.
    /// </summary>
    public static string BuildDiagnosticsReport(
        Aria2EngineCapabilities? capabilities,
        TorrentSettings settings,
        IReadOnlyDictionary<string, string>? liveGlobalOptions,
        IReadOnlyList<TorrentRowDiagnosticEntry> rows,
        string? activeRpcSecretToScrub = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var rpcSecret = string.IsNullOrWhiteSpace(activeRpcSecretToScrub) ? null : activeRpcSecretToScrub;
        var rowList = rows ?? Array.Empty<TorrentRowDiagnosticEntry>();

        var sb = new StringBuilder(4096);
        sb.AppendLine("Gannet Torrent Diagnostics");
        sb.Append("GeneratedUtc=")
          .AppendLine(DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
        sb.AppendLine();

        // ---------------- [Engine] ----------------
        sb.AppendLine("[Engine]");
        sb.Append("aria2Version=").AppendLine(string.IsNullOrEmpty(capabilities?.Version) ? "unknown" : capabilities!.Version);
        sb.Append("enabledFeatures=").AppendLine(
            capabilities is { EnabledFeatures.Count: > 0 } ? string.Join(" ", capabilities.EnabledFeatures) : "unknown");
        sb.Append("acceptedFileAllocation=").AppendLine(
            capabilities is { SupportedFileAllocationValues.Count: > 0 }
                ? string.Join(",", capabilities.SupportedFileAllocationValues)
                : "unknown");
        sb.Append("binarySha256=").AppendLine(
            string.IsNullOrEmpty(capabilities?.BinarySha256) ? "unknown" : capabilities!.BinarySha256);
        sb.AppendLine();

        // ---------------- [GlobalConfig] ----------------
        sb.AppendLine("[GlobalConfig]");
        sb.Append("preset=").AppendLine(settings.SelectedPreset.ToString());
        sb.Append("speedSchedule=").AppendLine(FormatSpeedSchedule(settings));
        sb.Append("diskCacheMb=").AppendLine(settings.DiskCacheMegabytes.ToString(CultureInfo.InvariantCulture));
        sb.Append("dhtFilePath=").AppendLine(string.IsNullOrWhiteSpace(settings.DhtRoutingTableFile) ? "(default)" : settings.DhtRoutingTableFile.Trim());
        // Reserved spec slot; this build has a single DHT routing-table file setting.
        sb.AppendLine("dhtFilePath6=(unsupported)");
        sb.Append("adapterBinding=").AppendLine(
            !string.IsNullOrWhiteSpace(settings.BoundNetworkAdapterName) ? settings.BoundNetworkAdapterName.Trim()
            : !string.IsNullOrWhiteSpace(settings.BindInterface) ? settings.BindInterface.Trim()
            : "(default)");
        if (liveGlobalOptions is { Count: > 0 })
        {
            foreach (var kvp in liveGlobalOptions.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                sb.Append("liveGlobalOption ").Append(kvp.Key).Append('=')
                  .AppendLine(RedactValue(kvp.Value, rpcSecret));
            }
        }
        sb.AppendLine();

        // ---------------- [Torrents] ----------------
        sb.Append("[Torrents] (count=").Append(rowList.Count).AppendLine(")");
        if (rowList.Count == 0)
        {
            sb.AppendLine("(no torrent rows)");
        }
        for (var i = 0; i < rowList.Count; i++)
        {
            var row = rowList[i];
            var name = OneLine(row?.Name);
            var infoHash = string.IsNullOrWhiteSpace(row?.InfoHash) ? "n/a" : row!.InfoHash;
            sb.Append("torrent[").Append(i.ToString(CultureInfo.InvariantCulture))
              .Append("] name=").Append(name)
              .Append(" infoHash=").Append(infoHash)
              .Append(" state=").Append(OneLine(row?.State))
              .Append(" private=").Append(row is not null && row.IsPrivate ? "true" : "false")
              .Append(" peers=").Append(row?.PeerCount.ToString(CultureInfo.InvariantCulture) ?? "0")
              .Append(" seeders=").Append(row?.SeederCount.ToString(CultureInfo.InvariantCulture) ?? "0")
              .Append(" trackerTiers=").Append(row?.TrackerTierCount.ToString(CultureInfo.InvariantCulture) ?? "0")
              .Append(" trackers=").Append(row?.TrackerUrlCount.ToString(CultureInfo.InvariantCulture) ?? "0")
              .AppendLine();
            sb.Append("  CycleId=").AppendLine(row?.CycleId ?? "n/a");
            sb.AppendLine("  EffectiveOptions:");
            var options = row?.EffectiveOptions;
            if (options is null || options.Count == 0)
            {
                sb.AppendLine("    (none captured)");
                continue;
            }
            foreach (var kvp in options.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                sb.Append("    ").Append(kvp.Key).Append('=')
                  .AppendLine(RedactValue(kvp.Value, rpcSecret));
            }
        }

        // ---------------- Defense in depth ----------------
        // Every line so far came through RedactValue for URLs; the final pass is
        // the unconditional backstop: any literal occurrence of the live RPC
        // secret anywhere in the output, any escaped-asterisk marker RedactUrl
        // produces for query credentials, and any literal asterisk triple it
        // produces for path tokens.
        var report = sb.ToString();
        report = report.Replace("%2A%2A%2A", Redacted, StringComparison.OrdinalIgnoreCase);
        report = report.Replace("***", Redacted, StringComparison.Ordinal);
        if (rpcSecret is not null)
        {
            report = report.Replace(rpcSecret, Redacted, StringComparison.Ordinal);
        }
        return report;
    }

    private static string FormatSpeedSchedule(TorrentSettings settings)
    {
        if (!settings.SpeedScheduleEnabled) return "disabled";
        static string Fmt(int minutes)
        {
            var m = Math.Clamp(minutes, 0, 24 * 60 - 1);
            return $"{m / 60:00}:{m % 60:00}";
        }
        return $"enabled window={Fmt(settings.SpeedScheduleStartMinutes)}-{Fmt(settings.SpeedScheduleEndMinutes)} days={settings.SpeedScheduleDays}";
    }

    private static string OneLine(string? value)
        => (value ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();

    // Redact a single value that may itself be a URL / magnet / announce list.
    // TrackerSecret.RedactUrl handles query-parameter credentials (passkey,
    // auth, key, token, ...) and high-entropy path tokens inside tracker
    // announce contexts (/announce/<token>, /<token>/announce) and is
    // idempotent; the escaped-asterisk marker it writes is then swapped for
    // the spec marker "[REDACTED]". The live RPC secret is scrubbed literally
    // here as well. aria2's bt-tracker / bt-exclude-tracker hold COMMA-joined
    // URLs, so multi-URL values are redacted element-by-element (treating the
    // joined string as one pseudo-URL would corrupt it).
    private static string RedactValue(string? value, string? rpcSecret)
    {
        var v = value ?? string.Empty;
        if (v.Contains(',') && v.Contains("://", StringComparison.Ordinal))
        {
            var pieces = v.Split(',');
            for (var i = 0; i < pieces.Length; i++)
            {
                pieces[i] = RedactSingle(pieces[i], rpcSecret);
            }
            return string.Join(",", pieces);
        }
        return RedactSingle(v, rpcSecret);

        static string RedactSingle(string single, string? secret)
        {
            var redacted = Gannet.Core.Models.TrackerSecret.RedactUrl(single)
                .Replace("%2A%2A%2A", Redacted, StringComparison.OrdinalIgnoreCase)
                .Replace("***", Redacted, StringComparison.Ordinal);
            if (secret is not null)
            {
                redacted = redacted.Replace(secret, Redacted, StringComparison.Ordinal);
            }
            return redacted;
        }
    }
}
