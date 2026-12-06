using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gannet.Core.Networking;

namespace Gannet.Shell;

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

    public static RepairOutcome RepairTargets(
        IEnumerable<BrowserTarget> targets,
        Func<BrowserTarget, bool> enabled,
        INativeMessagingRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(enabled);
        ArgumentNullException.ThrowIfNull(registry);

        var nativeTargets = targets
            .Where(t => t is not null && t.ExtensionCapable)
            .Select(t => new NativeMessagingTarget(
                t.Id,
                t.Name,
                t.HostKeyPath,
                t.ManifestPath,
                t.Installed,
                enabled(t)))
            .ToArray();

        var outcome = BrowserRegistrationService.Repair(nativeTargets, registry);
        LogRepair(outcome);
        return outcome;
    }

    public static RepairOutcome Repair(
        AppSettings settings,
        IEnumerable<string> enabledIds,
        INativeMessagingRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(enabledIds);
        ArgumentNullException.ThrowIfNull(registry);

        var wanted = new HashSet<string>(enabledIds, StringComparer.Ordinal);
        return RepairTargets(Targets(settings), t => wanted.Contains(t.Id), registry);
    }

    // Registers both manifests, then enables exactly <paramref name="enabledIds"/>
    // and removes the owned host key for every other extension-capable browser.
    // Each Chromium browser's key points at the allowed_origins manifest; Firefox's
    // key points at the allowed_extensions one. Internet Explorer has no key.
    public static string RegisterTargets(AppSettings settings, IEnumerable<string> enabledIds)
    {
        var outcome = Repair(settings, enabledIds, new WindowsNativeMessagingRegistry());
        if (!outcome.Success)
            return outcome.Diagnostic;
        if (outcome.Registration.Registered.Count == 0)
            return "manifest written; no browser selected";
        return "registered for " + string.Join(" + ", outcome.Registration.Registered);
    }

    private static void LogRepair(RepairOutcome outcome)
    {
        if (BrowserRegistrationService.RegistrationSkipped)
            return;

        try
        {
            var logsDir = Path.Combine(DataRoot, "logs");
            Directory.CreateDirectory(logsDir);
            var line = string.Join(" | ",
                DateTimeOffset.UtcNow.ToString("o"),
                "success=" + outcome.Success,
                "manifest=" + SanitizeLogField(outcome.ManifestPath),
                "host=" + SanitizeLogField(outcome.HostExePath),
                "origins=" + SanitizeLogField(string.Join(",", outcome.AllowedOrigins ?? Array.Empty<string>())),
                "diagnostic=" + SanitizeLogField(outcome.Diagnostic));
            File.AppendAllText(Path.Combine(logsDir, "browser-integration.log"), line + Environment.NewLine);
        }
        catch
        {
        }
    }

    private static string SanitizeLogField(string? value) =>
        string.IsNullOrEmpty(value)
            ? string.Empty
            : value.Replace('\r', ' ').Replace('\n', ' ').Trim();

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
