using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;
using ReaDM.Core.Networking;

namespace ReaDM.Shell;

// Chromium native messaging is a public per-user protocol: an HKCU registry key
// maps the host id to a manifest JSON that points at the host exe and lists the
// extension origins allowed to talk to it. Firefox uses the same registry
// layout on Windows but reads a different allow-list key, so two manifests are
// written and each browser's key points at its own. Same on-disk conventions as
// the installer, implemented independently so a dev-run shell can self-integrate.
public static partial class BrowserIntegration
{
    public const string HostId = NativeMessagingHost.HostId;
    public const string DevExtensionId = NativeMessagingHost.DefaultChromiumExtensionId;

    // TASK 0.8 (D-021): one authority decides whether the production repair may
    // run. The choke point is BrowserRegistrationService (Core); this shell is
    // a thin façade that exposes the same surface to the UI.
    public static string DataRoot => ReaDM.Core.Networking.BrowserRegistrationService.DataRoot;

    // Two manifests, one directory: the Chromium shape (allowed_origins) and
    // the Firefox shape (allowed_extensions). Both name the same host exe.
    public static string ChromiumManifestPath =>
        Path.Combine(DataRoot, NativeMessagingHost.ChromiumManifestFile);

    public static string FirefoxManifestPath =>
        Path.Combine(DataRoot, NativeMessagingHost.FirefoxManifestFile);

    // Historical single-manifest accessor; kept so older call sites and the
    // settings summary keep reading the Chromium manifest.
    public static string ManifestPath => ChromiumManifestPath;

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

    internal static bool KeyIsManifest(string keyPath) => KeyIsManifest(keyPath, ChromiumManifestPath);

    // True only when the key exists and its default value names this manifest -
    // a key pointing at a different host's manifest is not ours and stays alone.
    internal static bool KeyIsManifest(string keyPath, string manifestPath)
    {
        if (string.IsNullOrEmpty(keyPath)) return false;
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(keyPath);
            return k is not null &&
                string.Equals(Convert.ToString(k.GetValue(null)), manifestPath, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    // Installed layout: the host exe sits in ..\host\ next to app\; dev runs
    // fall back to walking up to the repo tree. Delegates to the Core service,
    // which owns the resolver and its (identical) default behaviour.
    public static string ResolveHostExe()
        => ReaDM.Core.Networking.BrowserRegistrationService.HostExePath;

    // Writes both manifests (Chromium + Firefox shapes) and returns "" or an
    // error string; the caller decides how to report. Never writes registry
    // keys for browsers - that is RegisterTargets' job.
    // Fail-closed in test mode (TASK 0.8, D-021): refused before touching any file.
    public static string WriteManifests()
    {
        var outcome = ReaDM.Core.Networking.BrowserRegistrationService.WriteManifests();
        if (!outcome.Applied)
        {
            if (outcome.Diagnostic == ReaDM.Core.Networking.BrowserRegistrationService.TestModeSkipDiagnostic)
                return outcome.Diagnostic;
            return outcome.Diagnostic == "host executable not found"
                ? Strings.Get("bi-host-not-found")
                : outcome.Diagnostic;
        }
        return string.Empty;
    }

    public static string RegisterAll()
    {
        if (ReaDM.Core.Networking.BrowserRegistrationService.RegistrationSkipped)
        {
            ReaDM.Core.Networking.BrowserRegistrationService.LogSkip();
            return ReaDM.Core.Networking.BrowserRegistrationService.TestModeSkipDiagnostic;
        }
        var manifestResult = WriteManifests();
        if (manifestResult.Length > 0) return manifestResult;
        var parts = new List<string>();
        foreach (var target in BuiltIns().Where(target => target.ExtensionCapable && target.Installed))
        {
            SetKey(target.HostKeyPath, target.ManifestPath);
            parts.Add(target.Name);
        }
        return parts.Count == 0
            ? Strings.Get("bi-manifest-no-browser")
            : Strings.Format("bi-registered", string.Join(" + ", parts));
    }

    static void SetKey(string keyPath) => SetKey(keyPath, ChromiumManifestPath);

    static void SetKey(string keyPath, string manifestPath)
    {
        using var k = Registry.CurrentUser.CreateSubKey(keyPath, true);
        k.SetValue(null, manifestPath);
    }

    // Default value of a native-messaging key, or "" when the key is absent.
    // Used by the smoke harness to prove a Save wrote what the UI promised.
    internal static string ReadKeyValue(string keyPath)
    {
        if (string.IsNullOrEmpty(keyPath)) return string.Empty;
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(keyPath);
            return Convert.ToString(k?.GetValue(null)) ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    // True when the manifest JSON exists and carries a non-empty array under the
    // given browser-specific key ("allowed_origins" or "allowed_extensions").
    internal static bool ManifestHasArray(string manifestPath, string propertyName)
    {
        try
        {
            if (!File.Exists(manifestPath)) return false;
            using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
            return doc.RootElement.TryGetProperty(propertyName, out var arr) &&
                   arr.ValueKind == JsonValueKind.Array &&
                   arr.GetArrayLength() > 0;
        }
        catch
        {
            return false;
        }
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
            return Strings.Format("bi-ready", string.Join(" + ", registered));

        var known = new List<string>();
        if (ChromeDetected()) known.Add("Chrome");
        if (EdgeDetected()) known.Add("Edge");
        return known.Count == 0
            ? Strings.Get("bi-no-browser")
            : Strings.Get("bi-not-registered");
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
            return Strings.Format("bi-ready", string.Join(" + ", registered));

        var known = Targets(settings)
            .Where(t => t.ExtensionCapable && t.Installed)
            .Select(t => t.Name)
            .ToList();
        return known.Count == 0
            ? Strings.Get("bi-no-browser")
            : Strings.Get("bi-not-registered");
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
            if (known.Count == 0) return Strings.Get("bi-no-browser-full");
            return Strings.Format("bi-not-registered-full", string.Join(" + ", known));
        }
        return Strings.Format("bi-ready-full", string.Join(" + ", parts));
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
            var known = Targets(settings)
                .Where(t => t.ExtensionCapable && t.Installed)
                .Select(t => t.Name)
                .ToList();
            if (known.Count == 0) return Strings.Get("bi-no-browser-full");
            return Strings.Format("bi-not-registered-full", string.Join(" + ", known));
        }
        return Strings.Format("bi-ready-full", string.Join(" + ", registered));
    }
}
