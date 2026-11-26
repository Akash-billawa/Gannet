using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace ReaDM.Shell;

// Options > Browser Integration: the per-browser toggle list and the exe picker
// that registers the native-messaging host for a browser that is not one of the
// built-ins (a Chromium fork, a portable build, ...). Registration writes the
// manifest once and one HKCU key per selected browser, so a browser can be
// enabled or disabled without touching the others.
public static partial class BrowserIntegration
{
    // Browsers nobody needs a file picker for. ExePath is resolved at runtime so
    // a machine where the browser lives on another drive still reports installed.
    public static IReadOnlyList<BrowserTarget> BuiltIns() => new[]
    {
        new BrowserTarget("chrome", "Google Chrome", FindExe(
                "Google", "Chrome", "Application", "chrome.exe"),
            Chromium: true, IsCustom: false)
        { VendorPath = "Google\\Chrome" },
        new BrowserTarget("edge", "Microsoft Edge", FindExe(
                "Microsoft", "Edge", "Application", "msedge.exe"),
            Chromium: true, IsCustom: false)
        { VendorPath = "Microsoft\\Edge" },
        // Firefox reads the same HKCU key on Windows; its own manifest directory
        // is the alternative, with no functional difference for a per-user host.
        new BrowserTarget("firefox", "Mozilla Firefox", FindExe(
                "Mozilla Firefox", "firefox.exe"),
            Chromium: false, IsCustom: false)
        { VendorPath = "Mozilla" },
        new BrowserTarget("opera", "Opera",
            FindExe("Opera Software", "opera.exe")
            ?? FindExe("Programs", "Opera", "opera.exe"),
            Chromium: true, IsCustom: false)
        { VendorPath = "Opera Software" },
        // Legacy Internet Explorer has neither a Chromium engine nor a
        // WebExtension host, so no native-messaging key can ever exist for it.
        // The row stays visible (as IDM shows IE) and states the real fallback:
        // clipboard monitoring, Add URL, or the /d command line.
        new BrowserTarget("ie", "Internet Explorer (legacy)", FindExe(
                "Internet Explorer", "iexplore.exe"),
            Chromium: false, IsCustom: false)
        { VendorPath = "", ExtensionCapable = false }
    };

    private static string? FindExe(params string[] segments)
    {
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
                .Replace(" (x86)", string.Empty)
        };
        foreach (var root in roots)
        {
            if (string.IsNullOrEmpty(root)) continue;
            var candidate = Path.Combine(new[] { root }.Concat(segments).ToArray());
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    // Every selectable browser: built-ins plus what the user added. IDs are
    // stable, so disabling and re-enabling keeps the same registry key.
    public static List<BrowserTarget> Targets(AppSettings settings)
    {
        var all = new List<BrowserTarget>(BuiltIns());
        foreach (var entry in settings.BrowserTargets)
        {
            all.Add(new BrowserTarget("custom:" + entry.Name, entry.Name, entry.ExePath,
                Chromium: entry.Chromium, IsCustom: true)
            { VendorPath = entry.VendorPath });
        }
        return all;
    }

    // Registers both manifests, then enables exactly <paramref name="enabledIds"/>
    // and removes the host key for every other extension-capable browser. Each
    // Chromium browser's key points at the allowed_origins manifest; Firefox's
    // key points at the allowed_extensions one. Internet Explorer has no key.
    public static string RegisterTargets(AppSettings settings, IEnumerable<string> enabledIds)
    {
        if (ReaDM.Core.Networking.BrowserRegistrationService.RegistrationSkipped)
        {
            ReaDM.Core.Networking.BrowserRegistrationService.LogSkip();
            return ReaDM.Core.Networking.BrowserRegistrationService.TestModeSkipDiagnostic;
        }
        var wanted = new HashSet<string>(enabledIds, StringComparer.Ordinal);
        var manifestResult = WriteManifests();
        if (manifestResult.Length > 0) return manifestResult;
        var enabled = new List<string>();
        foreach (var target in Targets(settings))
        {
            if (!target.ExtensionCapable) continue;
            if (wanted.Contains(target.Id) && target.Installed)
            {
                SetKey(target.HostKeyPath, target.ManifestPath);
                enabled.Add(target.Name);
            }
            else
            {
                RemoveKey(target.HostKeyPath);
            }
        }
        if (enabled.Count == 0) return "manifest written; no browser selected";
        return "registered for " + string.Join(" + ", enabled);
    }

    static void RemoveKey(string keyPath)
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(keyPath, writable: true);
            if (k is not null) Registry.CurrentUser.DeleteSubKey(keyPath, throwOnMissingSubKey: false);
        }
        catch
        {
            // A key we cannot remove still shows as "not registered" only if it
            // was ours; a subkey owned by another host is left alone.
        }
    }

    // Derives the HKCU vendor path from a browser executable path so the picker
    // needs no typing. Only the shape of well-known install layouts is mapped;
    // everything else falls back to the user's explicit override.
    public static string VendorForExe(string exePath)
    {
        var normalized = exePath.Replace('/', '\\');
        if (normalized.Contains("BraveSoftware", StringComparison.OrdinalIgnoreCase))
            return "BraveSoftware\\Brave-Browser";
        if (normalized.Contains("Vivaldi", StringComparison.OrdinalIgnoreCase))
            return "Vivaldi";
        if (normalized.Contains("Opera Software", StringComparison.OrdinalIgnoreCase))
            return "Opera Software";
        if (normalized.Contains("Google\\Chrome", StringComparison.OrdinalIgnoreCase))
            return "Google\\Chrome";
        if (normalized.Contains("Microsoft\\Edge", StringComparison.OrdinalIgnoreCase))
            return "Microsoft\\Edge";
        if (normalized.Contains("Mozilla Firefox", StringComparison.OrdinalIgnoreCase))
            return "Mozilla";
        return string.Empty;
    }

    // Extension origins are the same for every browser; a Chromium fork whose
    // origin differs needs the ids file, not another code path.
    public static bool LooksChromium(string exePath) =>
        exePath.EndsWith("chrome.exe", System.StringComparison.OrdinalIgnoreCase)
        || exePath.EndsWith("msedge.exe", System.StringComparison.OrdinalIgnoreCase)
        || exePath.EndsWith("brave.exe", System.StringComparison.OrdinalIgnoreCase)
        || exePath.EndsWith("opera.exe", System.StringComparison.OrdinalIgnoreCase)
        || exePath.EndsWith("vivaldi.exe", System.StringComparison.OrdinalIgnoreCase)
        || exePath.EndsWith("chromium.exe", System.StringComparison.OrdinalIgnoreCase);
}
