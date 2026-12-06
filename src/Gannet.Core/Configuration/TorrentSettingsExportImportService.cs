using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Gannet.Core.Engine;
using Gannet.Core.Models;

namespace Gannet.Core.Configuration;

// TASK 0.61 (Feature F20 / C5, spec pages 4, 20, 24, 26 - v2 closing feature):
// full round-trip of TorrentSettings with all passkeys, path tokens and RPC
// secrets stripped/redacted.
//
// Contract (Gemini F20 roadmap, "Deep Spec Research" items 1-3):
//
//   Export (ExportRedactedJson):
//     * Clones the current TorrentSettings into a versioned envelope document
//       TorrentSettingsExportDocument (SchemaVersion = 1, ExportedAtUtc,
//       Torrents = redactedClone).
//     * Mandatory Secret & Passkey Scrubbing on Export:
//       every tracker URL in FallbackTrackers and ExcludedTrackers is scrubbed
//       element-wise through TrackerSecret.RedactUrl (with *** / %2A%2A%2A
//       normalized to [REDACTED], or query strings / path tokens stripped so
//       zero passkeys, auth tokens, or secret path segments ever appear in
//       the exported JSON!).
//       Any literal occurrence of an active rpcSecret (if passed in) is
//       scrubbed to [REDACTED].
//       Machine-local or user-profile-identifying absolute paths
//       (TorrentFileFolder, MetadataCacheFolder, DhtRoutingTableFile,
//       WatchFolderPath) and BoundNetworkAdapterId / BindInterface are
//       preserved cleanly for round-trip (or sanitized if containing
//       query/secret tokens), and the final JSON string is verified through
//       a defense-in-depth pass so no ?passkey=..., ?auth=..., ?key=...,
//       /announce/<secret>, or rpc-secret ever leaves the exporter.
//
//   Import (TryImportFromJson / ImportFromJson):
//     * Enforces a safe file-size cap (1 MiB max) and parses either the
//       versioned TorrentSettingsExportDocument envelope
//       ({ "SchemaVersion": 1, "Torrents": { ... } }) OR a standalone
//       TorrentSettings JSON object.
//     * Handles redacted tracker placeholders on import: strips/skips
//       redacted placeholder URLs containing [REDACTED] or *** (keeping clean
//       public tracker URLs like udp://tracker.opentrackr.org:1337/announce
//       intact) so importing a redacted bundle never poisons
//       FallbackTrackers / ExcludedTrackers with literal [REDACTED] strings.
//     * Validation & clamping (AT-01 / Safety Invariant 9): runs all imported
//       fields through TorrentSettings validation/clamping (port ranges
//       1024..65535, DiskCacheMb 0..256, AutoSaveIntervalSeconds 0..600,
//       SeedRatio >= 0, SpeedScheduleStartMinutes / EndMinutes 0..1439,
//       valid FallbackTrackers / ExcludedTrackers URIs) so importing a
//       hand-edited JSON file with out-of-range numbers clamps safely and
//       never corrupts the engine!
//
// Import never throws: every failure is a TorrentSettingsImportResult with
// Success = false and a clear ErrorMessage; a hand-edited or hostile file
// can never corrupt the live working copy.
public sealed class TorrentSettingsExportDocument
{
    public int SchemaVersion { get; set; } = 1;
    public string Format { get; set; } = "Gannet.TorrentSettings";
    public DateTime ExportedAtUtc { get; set; } = DateTime.UtcNow;
    public TorrentSettings Torrents { get; set; } = new();
}

public sealed record TorrentSettingsImportResult(
    bool Success,
    TorrentSettings? Settings,
    int StrippedRedactedTrackersCount,
    string? ErrorMessage);

public static class TorrentSettingsExportImportService
{
    public const int MaxExportBytes = 1 << 20; // 1 MiB
    public const string ExportFormat = "Gannet.TorrentSettings";
    private const string RedactedMarker = "[REDACTED]";
    private static readonly char[] TrackerFieldSeparators = { '\r', '\n', ',' };
    private static readonly JsonSerializerOptions ExportOptions = new() { WriteIndented = true };
    private static readonly JsonSerializerOptions ImportOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
    };
    private static readonly Regex SecretParamRegex = new(
        @"([?&])([A-Za-z0-9_.\-]{1,32})=([^"",&\\s]{4,})",
        RegexOptions.Compiled);
    private static readonly Regex AnnouncePathRegex = new(
        @"/([Aa]nnounce)/([^"",/?\\s]{8,})",
        RegexOptions.Compiled);

    // ---- export ----------------------------------------------------------

    // Contractary: produces the redacted JSON text. Never emits unverified
    // output: the returned string has passed the defense-in-depth pass.
    public static string ExportRedactedJson(TorrentSettings source, string? activeRpcSecretToScrub = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        var clone = source.Clone();
        clone.FallbackTrackers = ScrubTrackerBlock(clone.FallbackTrackers, isExcluded: false);
        clone.ExcludedTrackers = ScrubTrackerBlock(clone.ExcludedTrackers, isExcluded: true);
        clone.TorrentFileFolder = ScrubPathLike(clone.TorrentFileFolder);
        clone.MetadataCacheFolder = ScrubPathLike(clone.MetadataCacheFolder);
        clone.DhtRoutingTableFile = ScrubPathLike(clone.DhtRoutingTableFile);
        clone.WatchFolderPath = ScrubPathLike(clone.WatchFolderPath);
        clone.BindInterface = ScrubPathLike(clone.BindInterface);
        clone.BoundNetworkAdapterId = ScrubPathLike(clone.BoundNetworkAdapterId);
        clone.BoundNetworkAdapterName = ScrubPathLike(clone.BoundNetworkAdapterName);

        var document = new TorrentSettingsExportDocument
        {
            SchemaVersion = 1,
            Format = ExportFormat,
            ExportedAtUtc = DateTime.UtcNow,
            Torrents = clone,
        };

        var json = JsonSerializer.Serialize(document, ExportOptions);
        return DefenseInDepth(json, activeRpcSecretToScrub);
    }

    // Contractary: writes the redacted JSON to filePath. The caller owns
    // auditing (the audit line is emitted by the Shell export handler).
    public static void ExportToFile(string filePath, TorrentSettings source, string? activeRpcSecretToScrub = null)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !Path.IsPathFullyQualified(filePath))
        {
            throw new ArgumentException("The export path must be absolute.", nameof(filePath));
        }

        var json = ExportRedactedJson(source, activeRpcSecretToScrub);
        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        // UTF-8 without BOM so the file is byte-stable for round trips.
        File.WriteAllText(filePath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    // ---- import ----------------------------------------------------------

    public static TorrentSettingsImportResult ImportFromJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Fail("The settings file is empty.");
        }

        long bytes;
        try { bytes = Encoding.UTF8.GetByteCount(json); }
        catch { bytes = json.Length; }

        if (bytes > MaxExportBytes)
        {
            return Fail("The settings file is too large (limit 1 MiB).");
        }

        var isEnvelope = false;
        JsonDocument? probe = null;
        try
        {
            probe = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true });
        }
        catch (JsonException ex)
        {
            return Fail($"The file is not valid JSON: {ex.Message}");
        }

        using (probe)
        {
            var root = probe.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return Fail("The file is not a Gannet torrent settings export.");
            }

            isEnvelope = HasProperty(root, "Torrents");
            if (isEnvelope)
            {
                if (HasProperty(root, "SchemaVersion") && root.GetProperty("SchemaVersion").ValueKind == JsonValueKind.Number)
                {
                    var version = root.GetProperty("SchemaVersion").GetInt32();
                    if (version != 1)
                    {
                        return Fail($"The settings export uses schema version {version}, which this build does not support.");
                    }
                }

                if (HasProperty(root, "Format"))
                {
                    var format = root.GetProperty("Format").GetString();
                    if (!string.Equals(format, ExportFormat, StringComparison.Ordinal))
                    {
                        return Fail("The file is not a Gannet torrent settings export.");
                    }
                }
            }
            else if (!HasAnyKnownSettingKey(root))
            {
                return Fail("Not a valid Gannet torrent settings file.");
            }
        }

        TorrentSettingsExportDocument? document;
        try
        {
            document = isEnvelope
                ? JsonSerializer.Deserialize<TorrentSettingsExportDocument>(json, ImportOptions)
                : new TorrentSettingsExportDocument { Torrents = JsonSerializer.Deserialize<TorrentSettings>(json, ImportOptions)! };
        }
        catch (JsonException ex)
        {
            return Fail($"The file is not valid JSON: {ex.Message}");
        }
        catch (NotSupportedException ex)
        {
            return Fail($"The file could not be read as torrent settings: {ex.Message}");
        }

        var settings = document?.Torrents;
        if (settings is null)
        {
            return Fail("The export contains no settings.");
        }

        var stripped = 0;
        settings.FallbackTrackers = ScrubTrackersOnImport(settings.FallbackTrackers, excluded: false, ref stripped);
        settings.ExcludedTrackers = ScrubTrackersOnImport(settings.ExcludedTrackers, excluded: true, ref stripped);

        settings.TorrentFileFolder = ScrubPathLike(settings.TorrentFileFolder);
        settings.MetadataCacheFolder = ScrubPathLike(settings.MetadataCacheFolder);
        settings.DhtRoutingTableFile = ScrubPathLike(settings.DhtRoutingTableFile);
        settings.WatchFolderPath = ScrubPathLike(settings.WatchFolderPath);
        settings.BindInterface = ScrubPathLike(settings.BindInterface);
        settings.BoundNetworkAdapterId = ScrubPathLike(settings.BoundNetworkAdapterId);
        settings.BoundNetworkAdapterName = ScrubPathLike(settings.BoundNetworkAdapterName);

        ClampToSpecBounds(settings);
        return new TorrentSettingsImportResult(true, settings, stripped, null);
    }

    // ---- redaction helpers ------------------------------------------------

    private static string ScrubTrackerBlock(string? text, bool isExcluded)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var entries = text.Split(TrackerFieldSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var scrubbed = new List<string>(entries.Length);
        foreach (var raw in entries)
        {
            var entry = raw.Trim();
            if (entry.Length == 0) continue;
            if (isExcluded && entry == "*")
            {
                scrubbed.Add("*");
                continue;
            }

            // Every URI runs through the central redactor; remaining
            // redacted markers normalize to the [REDACTED] placeholder.
            var redacted = TrackerSecret.RedactUrl(entry);
            scrubbed.Add(NormalizeRedactedMarkers(redacted));
        }

        return string.Join(", ", scrubbed);
    }

    private static string ScrubTrackersOnImport(string? text, bool excluded, ref int strippedRedacted)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var entries = text.Split(TrackerFieldSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var kept = new List<string>(entries.Length);
        foreach (var raw in entries)
        {
            var entry = raw.Trim();
            if (entry.Length == 0) continue;
            if (excluded && entry == "*")
            {
                kept.Add("*");
                continue;
            }

            if (ContainsRedactedMarker(entry))
            {
                // Redacted placeholder: importing it would poison the list
                // with a literal [REDACTED] that fails IsValidAnnounce.
                strippedRedacted++;
                continue;
            }

            if (!Engine.TorrentTrackers.IsValidAnnounce(entry))
            {
                // Invalid (hand-edited, corrupted or unrelated) entry; drop
                // without counting as a redacted skip.
                continue;
            }

            kept.Add(entry);
        }

        return string.Join(", ", kept);
    }

    private static string ScrubPathLike(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return value ?? "";
        if (value.Contains("://", StringComparison.Ordinal))
        {
            return NormalizeRedactedMarkers(TrackerSecret.RedactUrl(value));
        }

        // No scheme: a plain filesystem path (or adapter id). Sanitize any
        // embedded secret-parameter-looking substrings and normalize any
        // stray redaction markers.
        var scrubbed = SecretParamRegex.Replace(value, match =>
        {
            var name = match.Groups[2].Value;
            var val = match.Groups[3].Value;
            if (TrackerSecret.IsSecretParameter(name) && !IsRedactedMarkerValue(val))
            {
                return match.Groups[1].Value + name + "=" + RedactedMarker;
            }

            return match.Value;
        });
        return NormalizeRedactedMarkers(scrubbed);
    }

    // Defense in depth for the serialized document: after the element-wise
    // scrubbing, no ?passkey=..., ?auth=..., ?key=..., /announce/<secret>,
    // or literal rpc-secret may remain anywhere in the output string.
    private static string DefenseInDepth(string json, string? activeRpcSecretToScrub)
    {
        if (!string.IsNullOrEmpty(activeRpcSecretToScrub) && activeRpcSecretToScrub.Length >= 6)
        {
            json = json.Replace(activeRpcSecretToScrub, RedactedMarker, StringComparison.Ordinal);
        }

        json = SecretParamRegex.Replace(json, match =>
        {
            var name = match.Groups[2].Value;
            var value = match.Groups[3].Value;
            if (TrackerSecret.IsSecretParameter(name) && !IsRedactedMarkerValue(value))
            {
                return match.Groups[1].Value + name + "=" + RedactedMarker;
            }

            return match.Value;
        });

        // /announce/<token> path secrets only inside URL-ish values. Applied
        // to the whole document text: plain filesystem paths do not contain
        // /announce/ segments.
        json = AnnouncePathRegex.Replace(json, match => $"/{match.Groups[1].Value}/{RedactedMarker}");
        return NormalizeRedactedMarkers(json);
    }

    private static string NormalizeRedactedMarkers(string text)
        => text
            .Replace("%2A%2A%2A", RedactedMarker, StringComparison.OrdinalIgnoreCase)
            .Replace(TrackerSecret.Redacted, RedactedMarker, StringComparison.Ordinal);

    private static bool ContainsRedactedMarker(string entry)
        => entry.Contains(RedactedMarker, StringComparison.OrdinalIgnoreCase)
            || entry.Contains("***", StringComparison.Ordinal)
            || entry.Contains("%2A%2A%2A", StringComparison.OrdinalIgnoreCase);

    private static bool IsRedactedMarkerValue(string value)
        => string.Equals(value, RedactedMarker, StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "***", StringComparison.Ordinal)
            || string.Equals(value, "%2A%2A%2A", StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "REDACTED", StringComparison.OrdinalIgnoreCase);

    // ---- validation & clamping -------------------------------------------

    private static readonly PropertyInfo[] TorrentSettingsProperties =
        typeof(TorrentSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance);

    private static bool HasProperty(JsonElement element, string name)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasAnyKnownSettingKey(JsonElement root)
    {
        foreach (var property in root.EnumerateObject())
        {
            foreach (var known in TorrentSettingsProperties)
            {
                if (string.Equals(property.Name, known.Name, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static void ClampToSpecBounds(TorrentSettings s)
    {
        // Port ranges 1024..65535 (spec; AT-01).
        s.ListenPortMin = Clamp(s.ListenPortMin, 1024, 65535);
        s.ListenPortMax = Clamp(s.ListenPortMax, 1024, 65535);
        if (s.ListenPortMin > s.ListenPortMax)
        {
            (s.ListenPortMin, s.ListenPortMax) = (s.ListenPortMax, s.ListenPortMin);
        }

        s.FixedTcpPort = Clamp(s.FixedTcpPort, 1024, 65535);
        s.FixedUdpPort = Clamp(s.FixedUdpPort, 1024, 65535);

        // Disk cache 0..256 MiB; control-file interval 0..600 s (spec).
        s.DiskCacheMegabytes = Clamp(s.DiskCacheMegabytes, 0, 256);
        s.ControlFileSaveIntervalSeconds = Clamp(s.ControlFileSaveIntervalSeconds, 0, 600);

        // Speed schedule minutes of day 0..1439 (spec).
        s.SpeedScheduleStartMinutes = Clamp(s.SpeedScheduleStartMinutes, 0, 1439);
        s.SpeedScheduleEndMinutes = Clamp(s.SpeedScheduleEndMinutes, 0, 1439);

        // Line speed 0..100000 Mbit/s (spec) and peer cap >= 1 (spec).
        s.LineSpeedMbps = Clamp(s.LineSpeedMbps, 0, 100000);
        s.MaxPeersPerTorrent = Clamp(s.MaxPeersPerTorrent, 1, 100000);

        // Seed ratios never negative; NaN/Infinity collapse to the factory
        // ratio so a hand-edited file cannot corrupt the seeding engine.
        s.SeedRatio = ClampNonNegativeFinite(s.SeedRatio, fallback: 1.0);
        s.PrivateSeedRatio = ClampNonNegativeFinite(s.PrivateSeedRatio, fallback: 1.0);
        s.SeedTimeMinutes = ClampNonNegativeFinite(s.SeedTimeMinutes, fallback: 0.0);

        // Remaining byte limits and timeout-ish fields never negative.
        s.OverallDownloadLimitBytes = Math.Max(0, s.OverallDownloadLimitBytes);
        s.OverallUploadLimitBytes = Math.Max(0, s.OverallUploadLimitBytes);
        s.PerTorrentDownloadLimitBytes = Math.Max(0, s.PerTorrentDownloadLimitBytes);
        s.PerTorrentUploadLimitBytes = Math.Max(0, s.PerTorrentUploadLimitBytes);
        s.AlternateOverallDownloadLimitBytes = Math.Max(0, s.AlternateOverallDownloadLimitBytes);
        s.AlternateOverallUploadLimitBytes = Math.Max(0, s.AlternateOverallUploadLimitBytes);
        s.AutoStartSizeLimitBytes = Math.Max(0, s.AutoStartSizeLimitBytes);
        s.FreeSpaceReserveBytes = Math.Max(0, s.FreeSpaceReserveBytes);
        s.ConcurrentTorrents = Math.Max(0, s.ConcurrentTorrents);
        s.StallTimeoutSeconds = Math.Max(0, s.StallTimeoutSeconds);
        s.MetadataHintTimeoutSeconds = Math.Max(0, s.MetadataHintTimeoutSeconds);
        s.MetadataCancelTimeoutSeconds = Math.Max(0, s.MetadataCancelTimeoutSeconds);
        s.MetadataUnusedDays = Math.Max(0, s.MetadataUnusedDays);
        s.MaxOpenFiles = Math.Max(0, s.MaxOpenFiles);
        s.TrackerConnectTimeoutSeconds = Math.Max(0, s.TrackerConnectTimeoutSeconds);
        s.TrackerIntervalSeconds = Math.Max(0, s.TrackerIntervalSeconds);
        s.TrackerTimeoutSeconds = Math.Max(0, s.TrackerTimeoutSeconds);
        s.RequestPeerSpeedLimitKbps = Math.Max(0, s.RequestPeerSpeedLimitKbps);

        // Enum sanity: an out-of-range numeric enum from a hand-edited file
        // resets to the factory default instead of an undefined value.
        s.AfterMetadataAction = IsDefinedOrDefault(s.AfterMetadataAction, TorrentAfterMetadataAction.Ask);
        s.ReverifyExistingData = IsDefinedOrDefault(s.ReverifyExistingData, TorrentVerificationMode.OnResume);
        s.FileAllocation = IsDefinedOrDefault(s.FileAllocation, TorrentFileAllocationMode.None);
        s.PortMode = IsDefinedOrDefault(s.PortMode, TorrentPortMode.Range);
        s.EncryptionMode = IsDefinedOrDefault(s.EncryptionMode, TorrentEncryptionMode.LegacyAllowed);
        s.SeedGoal = IsDefinedOrDefault(s.SeedGoal, TorrentSeedGoalMode.NoSeed);
        s.PrivateSeedGoal = IsDefinedOrDefault(s.PrivateSeedGoal, TorrentSeedGoalMode.NoSeed);
        s.SeedCompletionAction = IsDefinedOrDefault(s.SeedCompletionAction, TorrentCompletionAction.StopAndKeep);
        s.PreviewPriority = IsDefinedOrDefault(s.PreviewPriority, TorrentPreviewPriority.Off);
        s.SelectedPreset = IsDefinedOrDefault(s.SelectedPreset, TorrentPresetKind.Default);
    }

    private static int Clamp(int value, int min, int max) => Math.Clamp(value, min, max);

    private static double ClampNonNegativeFinite(double value, double fallback)
        => double.IsNaN(value) || double.IsInfinity(value) ? fallback : Math.Max(0.0, value);

    private static T IsDefinedOrDefault<T>(T value, T fallback) where T : struct, Enum
        => Enum.IsDefined(value) ? value : fallback;

    private static TorrentSettingsImportResult Fail(string error)
        => new(false, null, 0, error);
}
