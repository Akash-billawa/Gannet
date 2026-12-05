using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;

namespace Gannet.Installer
{
    internal static class ConnectorSetup
    {
        public static string ConnectorRoot
        {
            get
            {
                var overrideRoot = Environment.GetEnvironmentVariable("GANNET_CONNECTOR_ROOT");
                return !string.IsNullOrWhiteSpace(overrideRoot)
                    ? overrideRoot
                    : Path.Combine(InstallerOps.InstallRoot, "connector");
            }
        }

        public static string ChromiumFolder => Path.Combine(ConnectorRoot, "chromium");
        public static string FirefoxFolder => Path.Combine(ConnectorRoot, "firefox");

        internal sealed record ConnectorBrowser(string Id, string Name, string ExePath, string ExtensionsUrl, bool Chromium);

        private sealed record BrowserProbe(string Id, string Name, string ExeName, string[] RelativeDirs, string ExtensionsUrl, bool Chromium);

        private static readonly BrowserProbe[] Probes =
        {
            new("chrome", "Google Chrome", "chrome.exe", new[] { @"Google\Chrome\Application" }, "chrome://extensions/", true),
            new("edge", "Microsoft Edge", "msedge.exe", new[] { @"Microsoft\Edge\Application" }, "edge://extensions/", true),
            new("firefox", "Mozilla Firefox", "firefox.exe", new[] { "Mozilla Firefox" }, "about:debugging#/runtime/this-firefox", false),
            new("opera", "Opera", "opera.exe", new[] { @"Programs\Opera", "Opera" }, "opera://extensions/", true),
            new("brave", "Brave", "brave.exe", new[] { @"BraveSoftware\Brave-Browser\Application" }, "brave://extensions/", true),
            new("vivaldi", "Vivaldi", "vivaldi.exe", new[] { @"Vivaldi\Application" }, "vivaldi://extensions/", true),
        };

        private static readonly string[] StoreKeys = { "chromium", "edge", "firefox" };

        public static IReadOnlyList<ConnectorBrowser> DetectBrowsers()
        {
            var roots = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
            };

            var found = new List<ConnectorBrowser>();
            foreach (var probe in Probes)
            {
                var exePath = FindBrowserExe(roots, probe.RelativeDirs, probe.ExeName);
                if (exePath != null)
                    found.Add(new ConnectorBrowser(probe.Id, probe.Name, exePath, probe.ExtensionsUrl, probe.Chromium));
            }
            return found;
        }

        private static string FindBrowserExe(string[] roots, string[] relativeDirs, string exeName)
        {
            foreach (var root in roots)
            {
                if (string.IsNullOrWhiteSpace(root)) continue;
                foreach (var rel in relativeDirs)
                {
                    var candidate = Path.Combine(root, rel, exeName);
                    if (File.Exists(candidate))
                        return candidate;
                }
            }
            return null;
        }

        public static bool SetUpBrowser(ConnectorBrowser browser)
        {
            if (browser == null || string.IsNullOrWhiteSpace(browser.ExePath))
                return false;

            var folder = browser.Chromium ? ChromiumFolder : FirefoxFolder;
            CopyPath(folder);
            OpenFolder(folder);

            try
            {
                var psi = new ProcessStartInfo(browser.ExePath) { UseShellExecute = false };
                if (!browser.Chromium)
                    psi.ArgumentList.Add("-new-tab");
                psi.ArgumentList.Add(browser.ExtensionsUrl);
                using var proc = Process.Start(psi);
                return proc != null;
            }
            catch
            {
                return false;
            }
        }

        public static bool OpenFolder(string folder)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
                return false;

            try
            {
                var psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
                psi.ArgumentList.Add(folder);
                using var proc = Process.Start(psi);
                return proc != null;
            }
            catch
            {
                return false;
            }
        }

        public static bool CopyPath(string folder)
        {
            if (string.IsNullOrWhiteSpace(folder))
                return false;

            try
            {
                Clipboard.SetText(folder);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool OpenUrl(string url)
        {
            if (!TryGetHttpsUrl(url, out var safeUrl))
                return false;

            try
            {
                var psi = new ProcessStartInfo(safeUrl) { UseShellExecute = true };
                using var proc = Process.Start(psi);
                return proc != null;
            }
            catch
            {
                return false;
            }
        }

        public static IReadOnlyDictionary<string, string> ReadStoreLinks()
        {
            var links = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var path = Path.Combine(ConnectorRoot, "links.json");
                if (!File.Exists(path))
                    return links;

                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                    return links;

                foreach (var key in StoreKeys)
                {
                    if (doc.RootElement.TryGetProperty(key, out var prop)
                        && prop.ValueKind == JsonValueKind.String
                        && TryGetHttpsUrl(prop.GetString(), out var safeUrl))
                    {
                        links[key] = safeUrl;
                    }
                }
            }
            catch
            {
            }
            return links;
        }

        private static bool TryGetHttpsUrl(string raw, out string safeUrl)
        {
            safeUrl = null;
            if (string.IsNullOrWhiteSpace(raw))
                return false;

            if (Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var uri)
                && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                safeUrl = uri.AbsoluteUri;
                return true;
            }
            return false;
        }
    }
}
