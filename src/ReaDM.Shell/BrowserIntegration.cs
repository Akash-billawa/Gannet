using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace ReaDM.Shell;

// Chromium native messaging is a public per-user protocol: an HKCU registry key
// maps the host id to a manifest JSON that points at the host exe and lists the
// extension origins allowed to talk to it. Same on-disk conventions as the
// installer, implemented independently so a dev-run shell can self-integrate.
public static partial class BrowserIntegration
{
    public const string HostId = "com.readm.host";
    public const string DevExtensionId = "haeddpbbkachpmpefgcpcpifedljcicm";

    public static string DataRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ReaDM");

    public static string ManifestPath => Path.Combine(DataRoot, HostId + ".json");

    public static string IdsFile => Path.Combine(DataRoot, "extension-ids.json");

    public static string ChromeKey => "Software\\Google\\Chrome\\NativeMessagingHosts\\" + HostId;

    public static string EdgeKey => "Software\\Microsoft\\Edge\\NativeMessagingHosts\\" + HostId;

    public static bool ChromeDetected() => File.Exists(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        "Google", "Chrome", "Application", "chrome.exe"));

    public static bool EdgeDetected() => File.Exists(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        "Microsoft", "Edge", "Application", "msedge.exe"));

    public static bool HostRegistered()
    {
        return File.Exists(ManifestPath) && (KeyIsManifest(ChromeKey) || KeyIsManifest(EdgeKey));
    }

    internal static bool KeyIsManifest(string keyPath)
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(keyPath);
            return k is not null &&
                string.Equals(Convert.ToString(k.GetValue(null)), ManifestPath, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    // Installed layout: the host exe sits in ..\host\ next to app\; dev runs
    // fall back to walking up to the repo tree.
    public static string ResolveHostExe()
    {
        var baseDir = AppContext.BaseDirectory;
        var candidate = Path.Combine(baseDir, "ReaDM.Host.exe");
        if (File.Exists(candidate)) return candidate;
        var sibling = Path.GetFullPath(Path.Combine(baseDir, "..", "host", "ReaDM.Host.exe"));
        if (File.Exists(sibling)) return sibling;
        string? dir = Path.TrimEndingDirectorySeparator(baseDir);
        for (var i = 0; i < 6 && dir is not null; i++)
        {
            dir = Path.GetDirectoryName(dir);
            if (dir is null) break;
            var dev = Path.Combine(dir, "ReaDM.Host", "bin", "Debug", "net8.0", "ReaDM.Host.exe");
            if (File.Exists(dev)) return dev;
        }
        return string.Empty;
    }

    // allowed_origins: the persisted ids file wins (the owner appends store
    // ids without a rebuild); otherwise the dev key-derived id.
    public static List<string> GetOrigins()
    {
        try
        {
            if (File.Exists(IdsFile))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(IdsFile));
                if (doc.RootElement.TryGetProperty("allowed_origins", out var arr) &&
                    arr.ValueKind == JsonValueKind.Array && arr.GetArrayLength() > 0)
                {
                    var list = new List<string>();
                    foreach (var e in arr.EnumerateArray())
                    {
                        if (e.ValueKind == JsonValueKind.String) list.Add(e.GetString()!);
                    }
                    if (list.Count > 0) return list;
                }
            }
        }
        catch
        {
        }
        return new List<string> { "chrome-extension://" + DevExtensionId + "/" };
    }

    public static string RegisterAll()
    {
        Directory.CreateDirectory(DataRoot);
        var hostExe = ResolveHostExe();
        if (hostExe.Length == 0) return "host exe not found beside shell";
        var manifest = new HostManifest
        {
            Name = HostId,
            Description = "ReaDM native messaging host",
            Path = hostExe,
            Type = "stdio",
            AllowedOrigins = GetOrigins()
        };
        File.WriteAllText(
            ManifestPath,
            JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
        var parts = new List<string>();
        if (ChromeDetected())
        {
            SetKey(ChromeKey);
            parts.Add("Chrome");
        }
        if (EdgeDetected())
        {
            SetKey(EdgeKey);
            parts.Add("Edge");
        }
        return parts.Count == 0
            ? "manifest written; no supported browser detected"
            : "registered for " + string.Join(" + ", parts);
    }

    static void SetKey(string keyPath)
    {
        using var k = Registry.CurrentUser.CreateSubKey(keyPath, true);
        k.SetValue(null, ManifestPath);
    }

    // Locate the developer register script in both the installed layout and a
    // dev run. Empty when the script is not shipped beside the app.
    public static string ResolveRegisterScript()
    {
        var baseDir = AppContext.BaseDirectory;
        var direct = Path.Combine(baseDir, "register-host.ps1");
        if (File.Exists(direct)) return direct;
        var besideExtension = Path.Combine(baseDir, "extension", "register-host.ps1");
        if (File.Exists(besideExtension)) return besideExtension;
        var installed = Path.GetFullPath(Path.Combine(baseDir, "..", "extension", "register-host.ps1"));
        if (File.Exists(installed)) return installed;
        string? dir = Path.TrimEndingDirectorySeparator(baseDir);
        for (var i = 0; i < 6 && dir is not null; i++)
        {
            dir = Path.GetDirectoryName(dir);
            if (dir is null) break;
            var dev = Path.Combine(dir, "extension", "register-host.ps1");
            if (File.Exists(dev)) return dev;
        }
        return string.Empty;
    }

    public static string StatusSummary()
    {
        var registered = new List<string>();
        if (KeyIsManifest(ChromeKey)) registered.Add("Chrome");
        if (KeyIsManifest(EdgeKey)) registered.Add("Edge");
        if (registered.Count > 0)
            return "Extension ready · " + string.Join(" + ", registered);

        var known = new List<string>();
        if (ChromeDetected()) known.Add("Chrome");
        if (EdgeDetected()) known.Add("Edge");
        return known.Count == 0
            ? "No supported browser detected"
            : "Extension not registered";
    }

    // Same, including the browsers the user added (their keys carry the host id).
    public static string StatusSummary(AppSettings settings)
    {
        var registered = new List<string>();
        foreach (var target in Targets(settings))
        {
            if (target.Registered) registered.Add(target.Name);
        }
        if (registered.Count > 0)
            return "Extension ready · " + string.Join(" + ", registered);

        var known = Targets(settings).Where(t => t.Installed).Select(t => t.Name).ToList();
        return known.Count == 0
            ? "No supported browser detected"
            : "Extension not registered";
    }

    public static string StatusText()
    {
        var parts = new List<string>();
        if (KeyIsManifest(ChromeKey)) parts.Add("Chrome");
        if (KeyIsManifest(EdgeKey)) parts.Add("Edge");
        if (parts.Count == 0)
        {
            var known = new List<string>();
            if (ChromeDetected()) known.Add("Chrome");
            if (EdgeDetected()) known.Add("Edge");
            if (known.Count == 0) return "browser integration: no supported browser detected";
            return "browser integration: not registered (" + string.Join(" + ", known) + " detected) - press Register";
        }
        return "browser integration: ready for " + string.Join(" + ", parts) +
               " - load the extension in the browser (see install README)";
    }

    // Same, including the browsers the user added.
    public static string StatusText(AppSettings settings)
    {
        var registered = new List<string>();
        foreach (var target in Targets(settings))
        {
            if (target.Registered) registered.Add(target.Name);
        }
        if (registered.Count == 0)
        {
            var known = Targets(settings).Where(t => t.Installed).Select(t => t.Name).ToList();
            if (known.Count == 0) return "browser integration: no supported browser detected";
            return "browser integration: not registered (" + string.Join(" + ", known) +
                   " detected) - press Register";
        }
        return "browser integration: ready for " + string.Join(" + ", registered) +
               " - load the extension in the browser (see install README)";
    }

    public sealed class HostManifest
    {
        [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
        [JsonPropertyName("description")] public string Description { get; set; } = string.Empty;
        [JsonPropertyName("path")] public string Path { get; set; } = string.Empty;
        [JsonPropertyName("type")] public string Type { get; set; } = string.Empty;
        [JsonPropertyName("allowed_origins")] public List<string> AllowedOrigins { get; set; } = new();
    }
}
