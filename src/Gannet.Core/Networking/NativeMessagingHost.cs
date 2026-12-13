using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gannet.Core.Networking;

// One native-messaging host manifest in the two shapes browsers accept.
// Chromium browsers (Chrome, Edge, Opera, forks) read "allowed_origins" - an
// array of "chrome-extension://<id>/" origins - while Firefox reads
// "allowed_extensions" - the add-on id declared in browser_specific_settings
// .gecko.id. Neither browser tolerates the other key, and both point at the
// same Gannet.Host.exe, so the shell writes two files: one Chromium manifest and
// one Firefox manifest, and each browser's registry key points at its own.
public sealed class NativeMessagingHost
{
    public const string HostId = "com.gannet.host";
    public const string ChromiumManifestFile = HostId + ".json";
    public const string FirefoxManifestFile = HostId + ".firefox.json";
    public const string ExtensionConnectionsFile = "extension-connections.json";

    // The key-derived id of the unpacked connector in a developer Chromium
    // profile (the "key" value in extension/manifest.json).
    public const string DefaultChromiumExtensionId = "haeddpbbkachpmpefgcpcpifedljcicm";

    // The officially published Microsoft Edge extension id (Gannet Connector).
    public const string DefaultEdgeExtensionId = "lipeffkghnaemgfdccaemgnkngoimglj";

    public static string DefaultEdgeOrigin => "chrome-extension://" + DefaultEdgeExtensionId + "/";

    private static readonly IReadOnlyList<string> BuiltInIds = Array.AsReadOnly(new[]
    {
        DefaultChromiumExtensionId,
        DefaultEdgeExtensionId
    });

    public static IReadOnlyList<string> BuiltInChromiumExtensionIds => BuiltInIds;

    // The id the Firefox build declares in browser_specific_settings.gecko.id.
    // A stable id is what makes a sideloaded (temporary) add-on connectable,
    // so it lives in source and is documented in the install README.
    public const string DefaultFirefoxExtensionId = "gannet-connector@example.com";

    private const string ChromeExtensionPrefix = "chrome-extension://";
    private const int ExtensionIdLength = 32;

    public string HostExePath { get; init; } = string.Empty;

    public IReadOnlyList<string> ChromiumExtensionIds { get; init; } = BuiltInIds;

    public IReadOnlyList<string> FirefoxExtensionIds { get; init; } =
        new[] { DefaultFirefoxExtensionId };

    public string Description => "Gannet native messaging host";

    public string PrimaryFirefoxExtensionId =>
        FirefoxExtensionIds.Count > 0 ? FirefoxExtensionIds[0] : DefaultFirefoxExtensionId;

    public IReadOnlyList<string> ChromiumAllowedOrigins => ChromiumOrigins(ChromiumExtensionIds);

    public static bool IsValidChromiumExtensionId(string? id) =>
        id is not null && IsValidExtensionIdSpan(id.AsSpan());

    private static bool IsValidExtensionIdSpan(ReadOnlySpan<char> id)
    {
        if (id.Length != ExtensionIdLength)
            return false;
        foreach (var ch in id)
        {
            if (ch is < 'a' or > 'p')
                return false;
        }
        return true;
    }

    // Accepts a bare 32-char [a-p] id or a "chrome-extension://<id>" origin
    // (with optional single trailing slash), returning canonical "chrome-extension://<id>/".
    public static bool TryNormalizeChromiumOrigin(string? raw, out string origin)
    {
        origin = string.Empty;
        if (string.IsNullOrEmpty(raw))
            return false;

        var span = raw.AsSpan();
        if (IsValidExtensionIdSpan(span))
        {
            origin = ChromeExtensionPrefix + raw + "/";
            return true;
        }

        if (!span.StartsWith(ChromeExtensionPrefix.AsSpan(), StringComparison.Ordinal))
            return false;

        var rest = span.Slice(ChromeExtensionPrefix.Length);
        if (rest.EndsWith("/".AsSpan(), StringComparison.Ordinal))
            rest = rest.Slice(0, rest.Length - 1);

        if (!IsValidExtensionIdSpan(rest))
            return false;

        origin = string.Concat(ChromeExtensionPrefix, rest, "/");
        return true;
    }

    // Origin form Chromium expects; valid bare ids and origins are normalized,
    // invalid entries dropped, duplicates removed in input order. Falls back to
    // the built-in origins only when no valid entry remains.
    public static IReadOnlyList<string> ChromiumOrigins(IEnumerable<string?> ids)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (ids is not null)
        {
            foreach (var raw in ids)
            {
                if (TryNormalizeChromiumOrigin(raw, out var origin) && seen.Add(origin))
                    result.Add(origin);
            }
        }
        if (result.Count > 0)
            return result;

        return BuiltInIds.Select(id => ChromeExtensionPrefix + id + "/").ToArray();
    }

    public string ChromiumManifestJson() => Json(new ManifestDto
    {
        Path = HostExePath,
        AllowedOrigins = ChromiumOrigins(ChromiumExtensionIds).ToList()
    });

    public string FirefoxManifestJson() => Json(new ManifestDto
    {
        Path = HostExePath,
        AllowedExtensions = Normalize(FirefoxExtensionIds).ToList()
    });

    // Atomically replaces manifestPath via a uniquely named temp file in the same
    // directory and a disk flush before move. Never throws and never leaves partial
    // destination files or temp residue.
    public static bool TryWriteManifestAtomic(string manifestPath, string json)
    {
        if (string.IsNullOrWhiteSpace(manifestPath) || json is null)
            return false;

        string? tempPath = null;
        try
        {
            var fullPath = Path.GetFullPath(manifestPath);
            var dir = Path.GetDirectoryName(fullPath);
            if (string.IsNullOrEmpty(dir))
                return false;

            Directory.CreateDirectory(dir);
            tempPath = Path.Combine(dir, $"{Path.GetFileName(fullPath)}.tmp.{Guid.NewGuid():N}");
            var bytes = Encoding.UTF8.GetBytes(json);

            using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(flushToDisk: true);
            }

            File.Move(tempPath, fullPath, overwrite: true);
            return true;
        }
        catch
        {
            try
            {
                if (tempPath is not null && File.Exists(tempPath))
                    File.Delete(tempPath);
            }
            catch { }
            return false;
        }
    }

    public sealed record ExtensionConnectionRecord(
        [property: JsonPropertyName("originId")] string OriginId,
        [property: JsonPropertyName("version")] string Version,
        [property: JsonPropertyName("utc")] DateTime Utc);

    public static string DefaultDataRoot => Gannet.Core.Engine.ProfileRoot.ProductionRoot;

    // Parses an inbound native-messaging frame for an extension "hello" handshake
    // ({"type":"hello","extensionId":"...","version":"..."}). Requires a non-empty
    // string extensionId; version is optional (empty when omitted or null, rejected
    // if present with a non-string JSON type). Never throws on malformed frames.
    public static bool TryParseExtensionHello(
        ReadOnlyMemory<byte> frame,
        out string extensionId,
        out string version)
    {
        extensionId = string.Empty;
        version = string.Empty;
        if (frame.IsEmpty)
            return false;

        try
        {
            using var document = JsonDocument.Parse(frame, new JsonDocumentOptions { MaxDepth = 64 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return false;

            if (!root.TryGetProperty("type", out var typeProp)
                || typeProp.ValueKind != JsonValueKind.String
                || !string.Equals(typeProp.GetString(), "hello", StringComparison.Ordinal))
            {
                return false;
            }

            if (!root.TryGetProperty("extensionId", out var idProp)
                || idProp.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            var rawId = idProp.GetString();
            if (string.IsNullOrWhiteSpace(rawId))
                return false;

            var parsedVersion = string.Empty;
            if (root.TryGetProperty("version", out var versionProp))
            {
                if (versionProp.ValueKind == JsonValueKind.String)
                {
                    parsedVersion = versionProp.GetString()?.Trim() ?? string.Empty;
                }
                else if (versionProp.ValueKind != JsonValueKind.Null)
                {
                    return false;
                }
            }

            extensionId = rawId.Trim();
            version = parsedVersion;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    // Appends or updates the latest handshake signal record per originId in
    // <dataDir>\extension-connections.json using the same atomic temp+replace write.
    // Never throws so signal-write failures cannot disrupt native messaging.
    public static bool RecordExtensionConnection(string? dataDir, string? originId, string? version, DateTime utc)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(dataDir) || string.IsNullOrWhiteSpace(originId))
                return false;

            var cleanOrigin = originId.Trim();
            var cleanVersion = version?.Trim() ?? string.Empty;
            var normalizedUtc = utc.Kind switch
            {
                DateTimeKind.Utc => utc,
                DateTimeKind.Local => utc.ToUniversalTime(),
                _ => DateTime.SpecifyKind(utc, DateTimeKind.Utc)
            };

            var signalPath = Path.Combine(dataDir, ExtensionConnectionsFile);
            var recordsByOrigin = new Dictionary<string, ExtensionConnectionRecord>(StringComparer.OrdinalIgnoreCase);

            if (File.Exists(signalPath))
            {
                try
                {
                    var existingText = File.ReadAllText(signalPath);
                    var existing = JsonSerializer.Deserialize<List<ExtensionConnectionRecord>>(existingText);
                    if (existing is not null)
                    {
                        foreach (var item in existing)
                        {
                            if (item is null || string.IsNullOrWhiteSpace(item.OriginId))
                                continue;
                            var id = item.OriginId.Trim();
                            var itemUtc = item.Utc.Kind switch
                            {
                                DateTimeKind.Utc => item.Utc,
                                DateTimeKind.Local => item.Utc.ToUniversalTime(),
                                _ => DateTime.SpecifyKind(item.Utc, DateTimeKind.Utc)
                            };
                            var normalized = new ExtensionConnectionRecord(id, item.Version?.Trim() ?? string.Empty, itemUtc);
                            if (!recordsByOrigin.TryGetValue(id, out var prev) || normalized.Utc >= prev.Utc)
                                recordsByOrigin[id] = normalized;
                        }
                    }
                }
                catch
                {
                    // Corrupt signal file is replaced cleanly with the new record.
                    recordsByOrigin.Clear();
                }
            }

            if (!recordsByOrigin.TryGetValue(cleanOrigin, out var current) || normalizedUtc >= current.Utc)
                recordsByOrigin[cleanOrigin] = new ExtensionConnectionRecord(cleanOrigin, cleanVersion, normalizedUtc);

            var payload = recordsByOrigin.Values
                .OrderBy(r => r.OriginId, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
            return TryWriteManifestAtomic(signalPath, json);
        }
        catch
        {
            return false;
        }
    }

    // Stable, indented output so a diff on the generated manifest is readable
    // and an accidental rewrite (id churn) is obvious in review.
    private static string Json(ManifestDto manifest) => JsonSerializer.Serialize(manifest, new JsonSerializerOptions
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    });

    private static List<string> Normalize(IEnumerable<string?> ids) =>
        ids.Select(i => (i ?? string.Empty).Trim())
            .Where(i => i.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();

    // The optional ids file beside the manifest lets an owner record additional
    // store ids without a rebuild: {"allowed_origins":[...],"allowed_extensions":[...]}.
    // Chromium entries are merged onto the built-in dev + Edge ids (ignoring invalid
    // entries); Firefox entries override as before.
    public static NativeMessagingHost Load(string hostExePath, string? idsFileText)
    {
        if (string.IsNullOrWhiteSpace(hostExePath))
            throw new ArgumentException("host exe path is required", nameof(hostExePath));

        var chromium = new List<string>(BuiltInIds);
        var seenChromiumOrigins = new HashSet<string>(StringComparer.Ordinal);
        foreach (var builtInId in BuiltInIds)
        {
            if (TryNormalizeChromiumOrigin(builtInId, out var builtInOrigin))
                seenChromiumOrigins.Add(builtInOrigin);
        }

        var firefox = new List<string> { DefaultFirefoxExtensionId };
        if (!string.IsNullOrWhiteSpace(idsFileText))
        {
            try
            {
                using var doc = JsonDocument.Parse(idsFileText);
                var root = doc.RootElement;
                if (TryGetStrings(root, "allowed_origins", out var origins))
                {
                    foreach (var entry in origins)
                    {
                        if (TryNormalizeChromiumOrigin(entry, out var canonical) && seenChromiumOrigins.Add(canonical))
                        {
                            var normalizedId = canonical.Substring(ChromeExtensionPrefix.Length, ExtensionIdLength);
                            chromium.Add(normalizedId);
                        }
                    }
                }
                if (TryGetStrings(root, "allowed_extensions", out var extensions) && extensions.Count > 0)
                    firefox = extensions;
            }
            catch (JsonException)
            {
                // A corrupt file must not break registration; defaults apply.
            }
        }
        return new NativeMessagingHost
        {
            HostExePath = hostExePath,
            ChromiumExtensionIds = chromium,
            FirefoxExtensionIds = firefox
        };
    }

    private static bool TryGetStrings(JsonElement root, string name, out List<string> values)
    {
        values = new List<string>();
        if (!root.TryGetProperty(name, out var arr) || arr.ValueKind != JsonValueKind.Array)
            return false;
        foreach (var e in arr.EnumerateArray())
        {
            if (e.ValueKind == JsonValueKind.String) values.Add(e.GetString() ?? string.Empty);
        }
        return true;
    }

    private sealed class ManifestDto
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = HostId;

        [JsonPropertyName("description")]
        public string Description { get; set; } = "Gannet native messaging host";

        [JsonPropertyName("path")]
        public string Path { get; set; } = string.Empty;

        [JsonPropertyName("type")]
        public string Type { get; set; } = "stdio";

        // Chromium shape.
        [JsonPropertyName("allowed_origins")]
        public List<string>? AllowedOrigins { get; set; }

        // Firefox shape; null so the key is absent instead of empty.
        [JsonPropertyName("allowed_extensions")]
        public List<string>? AllowedExtensions { get; set; }
    }
}
