using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ReaDM.Core.Networking;

// One native-messaging host manifest in the two shapes browsers accept.
// Chromium browsers (Chrome, Edge, Opera, forks) read "allowed_origins" - an
// array of "chrome-extension://<id>/" origins - while Firefox reads
// "allowed_extensions" - the add-on id declared in browser_specific_settings
// .gecko.id. Neither browser tolerates the other key, and both point at the
// same ReaDM.Host.exe, so the shell writes two files: one Chromium manifest and
// one Firefox manifest, and each browser's registry key points at its own.
public sealed class NativeMessagingHost
{
    public const string HostId = "com.readm.host";
    public const string ChromiumManifestFile = HostId + ".json";
    public const string FirefoxManifestFile = HostId + ".firefox.json";

    // The key-derived id of the unpacked connector in a developer Chromium
    // profile (the "key" value in extension/manifest.json).
    public const string DefaultChromiumExtensionId = "haeddpbbkachpmpefgcpcpifedljcicm";

    // The id the Firefox build declares in browser_specific_settings.gecko.id.
    // A stable id is what makes a sideloaded (temporary) add-on connectable,
    // so it lives in source and is documented in the install README.
    public const string DefaultFirefoxExtensionId = "readm-connector@example.com";

    public string HostExePath { get; init; } = string.Empty;

    public IReadOnlyList<string> ChromiumExtensionIds { get; init; } =
        new[] { DefaultChromiumExtensionId };

    public IReadOnlyList<string> FirefoxExtensionIds { get; init; } =
        new[] { DefaultFirefoxExtensionId };

    public string Description => "ReaDM native messaging host";

    public string PrimaryFirefoxExtensionId =>
        FirefoxExtensionIds.Count > 0 ? FirefoxExtensionIds[0] : DefaultFirefoxExtensionId;

    // Origin form Chromium expects; a bare id (from a stored ids file, a
    // paste, or a store listing) is expanded so the manifest stays valid.
    public static IReadOnlyList<string> ChromiumOrigins(IEnumerable<string?> ids)
    {
        var result = new List<string>();
        foreach (var id in Normalize(ids))
        {
            var origin = id.StartsWith("chrome-extension://", StringComparison.Ordinal)
                ? id
                : "chrome-extension://" + id + "/";
            if (!result.Contains(origin)) result.Add(origin);
        }
        return result.Count > 0 ? result : new[] { "chrome-extension://" + DefaultChromiumExtensionId + "/" };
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

    // The optional ids file beside the manifest lets an owner record the real
    // store ids without a rebuild: {"allowed_origins":[...],"allowed_extensions":[...]}.
    // Any missing or malformed part falls back to the built-in defaults.
    public static NativeMessagingHost Load(string hostExePath, string? idsFileText)
    {
        if (string.IsNullOrWhiteSpace(hostExePath))
            throw new ArgumentException("host exe path is required", nameof(hostExePath));

        var chromium = new List<string> { DefaultChromiumExtensionId };
        var firefox = new List<string> { DefaultFirefoxExtensionId };
        if (!string.IsNullOrWhiteSpace(idsFileText))
        {
            try
            {
                using var doc = JsonDocument.Parse(idsFileText);
                var root = doc.RootElement;
                if (TryGetStrings(root, "allowed_origins", out var origins) && origins.Count > 0)
                    chromium = origins;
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
        public string Description { get; set; } = "ReaDM native messaging host";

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
