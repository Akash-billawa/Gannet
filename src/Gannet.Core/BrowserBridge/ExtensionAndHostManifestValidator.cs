using System.Text.Json;
using System.Text.RegularExpressions;

namespace Gannet.Core.BrowserBridge;

/// <summary>
/// Least-privilege allowlist validation for native-host and MV3 extension
/// manifests (REQ-BRW-001 / REQ-SEC-005 / THR-012). Pure and read-only.
/// </summary>
public static partial class ExtensionAndHostManifestValidator
{
    private static readonly HashSet<string> DangerousPermissions = new(StringComparer.OrdinalIgnoreCase)
    {
        "debugger", "proxy", "management", "history", "bookmarks", "webRequestBlocking"
    };

    // REQ-BRW-001/003: cookies/tabs may be needed for authenticated browser
    // downloads, but belong in optional_permissions (Warning in required).
    private static readonly HashSet<string> PreferOptionalPermissions = new(StringComparer.OrdinalIgnoreCase)
    {
        "cookies", "tabs"
    };

    [GeneratedRegex(@"^[a-z0-9_]+(\.[a-z0-9_]+)+$", RegexOptions.CultureInvariant, 250)]
    private static partial Regex NativeHostNameRegex();

    [GeneratedRegex(@"^chrome-extension://[a-p]{32}/$", RegexOptions.CultureInvariant, 250)]
    private static partial Regex ChromeOriginRegex();

    [GeneratedRegex(@"^(?:[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}|\{[0-9a-fA-F-]{36}\})$",
        RegexOptions.CultureInvariant, 250)]
    private static partial Regex FirefoxIdRegex();

    public static NativeHostRegistrationSpec? ValidateNativeHostManifest(string json,
        NativeHostTargetBrowser? target = null)
    {
        var report = AuditNativeHostManifest(json, target);
        if (report.Findings.Any(f => f.Severity == ManifestAuditSeverity.Critical)) return null;
        using var document = Parse(json);
        if (document is null) return null;
        var root = document.RootElement;
        return new NativeHostRegistrationSpec(
            String(root, "name")!, String(root, "type")!, String(root, "path")!,
            Strings(root, "allowed_origins"), Strings(root, "allowed_extensions"));
    }

    /// <summary>
    /// Read-only granular findings. Chromium uses allowed_origins only; Firefox
    /// uses allowed_extensions only. A null target auto-detects (legacy manifests
    /// with both keys keep the original both-keys validation).
    /// </summary>
    public static ManifestAuditReport AuditNativeHostManifest(string json,
        NativeHostTargetBrowser? target = null)
    {
        using var document = Parse(json);
        if (document is null)
            return new ManifestAuditReport(new[]
            {
                new ManifestAuditFinding("MANIFEST_UNREADABLE", ManifestAuditSeverity.Critical,
                    "The native host manifest is not a valid JSON object.")
            });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            return new ManifestAuditReport(new[]
            {
                new ManifestAuditFinding("MANIFEST_NOT_OBJECT", ManifestAuditSeverity.Critical,
                    "The native host manifest root must be a JSON object.")
            });

        var findings = new List<ManifestAuditFinding>();
        var name = String(root, "name");
        var type = String(root, "type");
        var path = String(root, "path");
        var origins = Strings(root, "allowed_origins");
        var extensions = Strings(root, "allowed_extensions");
        var hasOrigins = root.TryGetProperty("allowed_origins", out _);
        var hasExtensions = root.TryGetProperty("allowed_extensions", out _);

        if (name is null || !NativeHostNameRegex().IsMatch(name))
            findings.Add(new ManifestAuditFinding("HOST_NAME_INVALID", ManifestAuditSeverity.Critical,
                "The native host name must use lowercase letters, digits, dots and underscores.", "name"));
        if (!string.Equals(type, "stdio", StringComparison.Ordinal))
            findings.Add(new ManifestAuditFinding("HOST_TYPE_NOT_STDIO", ManifestAuditSeverity.Critical,
                "Native messaging type must be 'stdio'.", "type"));
        if (path is null || !System.IO.Path.IsPathFullyQualified(path))
            findings.Add(new ManifestAuditFinding("HOST_PATH_NOT_ABSOLUTE", ManifestAuditSeverity.Critical,
                "The native host executable path must be absolute.", "path"));

        NativeHostTargetBrowser? effective = target;
        if (effective is null)
        {
            if (hasOrigins && !hasExtensions) effective = NativeHostTargetBrowser.Chromium;
            else if (hasExtensions && !hasOrigins) effective = NativeHostTargetBrowser.Firefox;
            // Both keys present: legacy manifest, validate both below.
        }

        if (effective != NativeHostTargetBrowser.Firefox)
        {
            var invalid = origins.Where(o => o == "*" || !ChromeOriginRegex().IsMatch(o)).ToArray();
            if (origins.Count == 0)
                findings.Add(new ManifestAuditFinding("HOST_ORIGINS_EMPTY", ManifestAuditSeverity.Critical,
                    "At least one exact chrome-extension origin is required.", "allowed_origins"));
            else if (invalid.Length > 0)
                findings.Add(new ManifestAuditFinding("HOST_ORIGINS_INVALID", ManifestAuditSeverity.Critical,
                    "Wildcards and non-canonical chrome-extension origins are forbidden.", "allowed_origins"));

            if (effective == NativeHostTargetBrowser.Chromium && extensions.Count > 0)
                findings.Add(new ManifestAuditFinding("MIXED_ALLOWLIST", ManifestAuditSeverity.Warning,
                    "A Chromium native host manifest should not declare allowed_extensions.", "allowed_extensions"));
        }

        if (effective != NativeHostTargetBrowser.Chromium)
        {
            var invalid = extensions.Where(e => e == "*" || !FirefoxIdRegex().IsMatch(e)).ToArray();
            if (extensions.Count == 0)
                findings.Add(new ManifestAuditFinding("HOST_EXTENSIONS_EMPTY", ManifestAuditSeverity.Critical,
                    "At least one exact Firefox add-on ID is required.", "allowed_extensions"));
            else if (invalid.Length > 0)
                findings.Add(new ManifestAuditFinding("HOST_EXTENSIONS_INVALID", ManifestAuditSeverity.Critical,
                    "Wildcards and non-pinned Firefox add-on IDs are forbidden.", "allowed_extensions"));

            if (effective == NativeHostTargetBrowser.Firefox && origins.Count > 0)
                findings.Add(new ManifestAuditFinding("MIXED_ALLOWLIST", ManifestAuditSeverity.Warning,
                    "A Firefox native host manifest should not declare allowed_origins.", "allowed_origins"));
        }

        return new ManifestAuditReport(findings);
    }

    public static ManifestAuditReport ValidateExtensionManifest(string json)
    {
        var findings = new List<ManifestAuditFinding>();
        using var document = Parse(json);
        if (document is null)
            return new ManifestAuditReport(new[]
            {
                new ManifestAuditFinding("MANIFEST_UNREADABLE", ManifestAuditSeverity.Critical,
                    "The manifest is not a valid JSON object.")
            });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            return new ManifestAuditReport(new[]
            {
                new ManifestAuditFinding("MANIFEST_NOT_OBJECT", ManifestAuditSeverity.Critical,
                    "The manifest root must be a JSON object.")
            });

        if (!root.TryGetProperty("manifest_version", out var version)
            || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var mv) || mv != 3)
            findings.Add(new ManifestAuditFinding("MV3_REQUIRED", ManifestAuditSeverity.Critical,
                "Manifest V3 is required.", "manifest_version"));

        var required = Strings(root, "permissions");
        var allowNativeMessaging = Strings(root, "host_permissions").Count > 0;
        foreach (var permission in required)
        {
            if (DangerousPermissions.Contains(permission))
                findings.Add(new ManifestAuditFinding("DANGEROUS_PERMISSION", ManifestAuditSeverity.Critical,
                    $"The permission '{permission}' is not permitted.", "permissions"));
            if (string.Equals(permission, "nativeMessaging", StringComparison.OrdinalIgnoreCase) && !allowNativeMessaging)
                findings.Add(new ManifestAuditFinding("NATIVE_MESSAGING_WITHOUT_ORIGIN",
                    ManifestAuditSeverity.Critical,
                    "nativeMessaging requires an explicit host_permissions allowlist.", "permissions"));
            if (PreferOptionalPermissions.Contains(permission))
                findings.Add(new ManifestAuditFinding("LEAST_PRIVILEGE_PERMISSION", ManifestAuditSeverity.Warning,
                    $"The permission '{permission}' should be moved to optional_permissions (or activeTab for tabs).",
                    "permissions"));
        }

        var requiredHosts = Strings(root, "host_permissions");
        if (requiredHosts.Any(h => h == "<all_urls>" || h == "*://*/*"))
            findings.Add(new ManifestAuditFinding("ALL_URLS_REQUIRED", ManifestAuditSeverity.Critical,
                "<all_urls> must not be a required host permission.", "host_permissions"));

        if (root.TryGetProperty("content_security_policy", out var csp)
            && csp.TryGetProperty("extension_pages", out var pages)
            && pages.ValueKind == JsonValueKind.String)
        {
            var policy = pages.GetString() ?? string.Empty;
            if (policy.Contains("unsafe-eval", StringComparison.OrdinalIgnoreCase)
                || policy.Contains("unsafe-inline", StringComparison.OrdinalIgnoreCase)
                || Regex.IsMatch(policy, @"script-src[^;]*https?://", RegexOptions.IgnoreCase))
                findings.Add(new ManifestAuditFinding("CSP_UNSAFE", ManifestAuditSeverity.Critical,
                    "The extension CSP allows unsafe or remote script execution.", "content_security_policy"));
        }

        return new ManifestAuditReport(findings);
    }

    /// <summary>Read-only audit helper used by CI/tests; never mutates the manifest.</summary>
    public static ManifestAuditReport AuditHostManifestFile(string path, NativeHostTargetBrowser? target = null)
        => AuditNativeHostManifest(File.ReadAllText(path), target);

    public static NativeHostRegistrationSpec? ValidateNativeHostManifestFile(string path,
        NativeHostTargetBrowser? target = null)
        => ValidateNativeHostManifest(File.ReadAllText(path), target);

    private static JsonDocument? Parse(string json)
    {
        try { return JsonDocument.Parse(json); }
        catch (JsonException) { return null; }
    }

    private static string? String(JsonElement root, string name)
        => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static IReadOnlyList<string> Strings(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Array)
            return Array.Empty<string>();
        return value.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String)
            .Select(e => e.GetString()!).ToArray();
    }
}
