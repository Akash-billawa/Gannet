using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Gannet.Core.Processes;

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

#nullable enable
        internal enum BrowserFamily
        {
            Chromium,
            Firefox
        }

        internal enum DiscoveryTier
        {
            CatalogPath = 0,
            CatalogRegistry = 1,
            DynamicRegistry = 2
        }

        internal sealed record BrowserCatalogEntry(
            string Id,
            string Name,
            string[] ExeNames,
            string[] RelativeDirs,
            string? RegistryVendorPath,
            string? ProfileRelPath,
            string ExtensionsUrl,
            BrowserFamily Family,
            InstallerOps.ConnectorStrategy DefaultStrategy,
            string? RoamingProfileRelPath = null);

        internal sealed record ConnectorBrowser(
            string Id,
            string Name,
            string ExePath,
            string ExtensionsUrl,
            bool Chromium,
            string? NmKeyPath = null,
            string? ProfileRelPath = null,
            BrowserFamily Family = BrowserFamily.Chromium,
            InstallerOps.ConnectorStrategy DefaultStrategy = InstallerOps.ConnectorStrategy.UnpackedGuided,
            string? RoamingProfileRelPath = null);

        internal sealed record BrowserCandidate(
            DiscoveryTier Tier,
            ConnectorBrowser Browser);

        // Curated catalog of maintained Windows Chromium- and Firefox-family browsers with
        // WebExtension + NativeMessaging support.
        // Excluded intentionally:
        // - citrio: discontinued (~2017) / unmaintained.
        // - sidekick: shut down August 2025 (team acquired by Perplexity).
        // - duckduckgo: Windows app uses Edge WebView2 without general third-party Chrome WebExtensions / NativeMessaging.
        // - falkon: QtWebEngine browser without Chrome WebExtensions or Firefox WebExtensions support.
        // - tor-browser: Firefox ESR portable bundle whose anonymity model isolates profiles and discourages/blocks external NativeMessaging IPC.
        // - IE / legacy EdgeHTML / Safari / WebKit-only browsers: no supported WebExtension + NativeMessaging host.
        private static readonly BrowserCatalogEntry[] CatalogEntries =
        {
            // Chromium-family (42)
            new("chrome", "Google Chrome", new[] { "chrome.exe" },
                new[] { @"Google\Chrome\Application" }, @"Google\Chrome",
                @"Google\Chrome\User Data", "chrome://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),
            new("chrome-beta", "Google Chrome Beta", new[] { "chrome.exe" },
                new[] { @"Google\Chrome Beta\Application" }, @"Google\Chrome",
                @"Google\Chrome Beta\User Data", "chrome://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),
            new("chrome-dev", "Google Chrome Dev", new[] { "chrome.exe" },
                new[] { @"Google\Chrome Dev\Application" }, @"Google\Chrome",
                @"Google\Chrome Dev\User Data", "chrome://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),
            new("chrome-canary", "Google Chrome Canary", new[] { "chrome.exe" },
                new[] { @"Google\Chrome SxS\Application" }, @"Google\Chrome",
                @"Google\Chrome SxS\User Data", "chrome://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),

            new("edge", "Microsoft Edge", new[] { "msedge.exe" },
                new[] { @"Microsoft\Edge\Application" }, @"Microsoft\Edge",
                @"Microsoft\Edge\User Data", "edge://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.StoreInstall),
            new("edge-beta", "Microsoft Edge Beta", new[] { "msedge.exe" },
                new[] { @"Microsoft\Edge Beta\Application" }, @"Microsoft\Edge",
                @"Microsoft\Edge Beta\User Data", "edge://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.StoreInstall),
            new("edge-dev", "Microsoft Edge Dev", new[] { "msedge.exe" },
                new[] { @"Microsoft\Edge Dev\Application" }, @"Microsoft\Edge",
                @"Microsoft\Edge Dev\User Data", "edge://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.StoreInstall),
            new("edge-canary", "Microsoft Edge Canary", new[] { "msedge.exe" },
                new[] { @"Microsoft\Edge SxS\Application" }, @"Microsoft\Edge",
                @"Microsoft\Edge SxS\User Data", "edge://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.StoreInstall),

            new("brave", "Brave", new[] { "brave.exe" },
                new[] { @"BraveSoftware\Brave-Browser\Application" }, @"BraveSoftware\Brave-Browser",
                @"BraveSoftware\Brave-Browser\User Data", "brave://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),
            new("brave-beta", "Brave Beta", new[] { "brave.exe" },
                new[] { @"BraveSoftware\Brave-Browser-Beta\Application" }, @"BraveSoftware\Brave-Browser-Beta",
                @"BraveSoftware\Brave-Browser-Beta\User Data", "brave://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),
            new("brave-nightly", "Brave Nightly", new[] { "brave.exe" },
                new[] { @"BraveSoftware\Brave-Browser-Nightly\Application" }, @"BraveSoftware\Brave-Browser-Nightly",
                @"BraveSoftware\Brave-Browser-Nightly\User Data", "brave://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),

            new("opera", "Opera", new[] { "opera.exe" },
                new[] { @"Programs\Opera", "Opera" }, "Opera Software",
                "Opera Software", "opera://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided,
                RoamingProfileRelPath: "Opera Software"),
            new("opera-gx", "Opera GX", new[] { "opera.exe" },
                new[] { @"Programs\Opera GX", "Opera GX" }, "Opera Software",
                "Opera Software", "opera://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided,
                RoamingProfileRelPath: "Opera Software"),
            new("opera-air", "Opera Air", new[] { "opera.exe" },
                new[] { @"Programs\Opera Air", "Opera Air" }, "Opera Software",
                "Opera Software", "opera://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided,
                RoamingProfileRelPath: "Opera Software"),

            new("vivaldi", "Vivaldi", new[] { "vivaldi.exe" },
                new[] { @"Vivaldi\Application" }, "Vivaldi",
                @"Vivaldi\User Data", "vivaldi://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),

            // MSIX-packaged Arc stores User Data under a publisher-hashed Packages\TheBrowserCompany.Arc_* path.
            new("arc", "Arc", new[] { "Arc.exe" },
                new[] { @"TheBrowserCompany\Arc\Application", @"Microsoft\WindowsApps" }, @"Google\Chrome",
                null, "arc://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),

            new("yandex", "Yandex Browser", new[] { "browser.exe" },
                new[] { @"Yandex\YandexBrowser\Application" }, @"Yandex\YandexBrowser",
                @"Yandex\YandexBrowser\User Data", "browser://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),
            new("srware-iron", "SRWare Iron", new[] { "iron.exe" },
                new[] { "SRWare Iron", "SRWare Iron (64-Bit)" }, "Chromium",
                @"Chromium\User Data", "chrome://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),
            new("comodo-dragon", "Comodo Dragon", new[] { "dragon.exe" },
                new[] { @"Comodo\Dragon" }, @"Comodo\Dragon",
                @"Comodo\Dragon\User Data", "chrome://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),
            new("epic", "Epic Privacy Browser", new[] { "epic.exe" },
                new[] { @"Epic Privacy Browser\Application", "Epic Privacy Browser" }, "Epic Privacy Browser",
                @"Epic Privacy Browser\User Data", "chrome://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),
            new("slimjet", "Slimjet", new[] { "slimjet.exe" },
                new[] { "Slimjet" }, "Slimjet",
                @"Slimjet\User Data", "chrome://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),
            new("maxthon", "Maxthon", new[] { "maxthon.exe" },
                new[] { "Maxthon", @"Maxthon\Application" }, "Maxthon",
                @"Maxthon\User Data", "chrome://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),
            new("sleipnir", "Sleipnir", new[] { "Sleipnir.exe" },
                new[] { @"Fenrir Inc\Sleipnir\bin", @"Fenrir & Co\Sleipnir\bin", @"Fenrir Inc\Sleipnir" }, @"Google\Chrome",
                @"Fenrir Inc\Sleipnir5", "chrome://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),
            new("ungoogled-chromium", "Ungoogled Chromium", new[] { "chrome.exe" },
                new[] { "ungoogled-chromium", @"ungoogled-chromium\Application" }, "Chromium",
                @"Chromium\User Data", "chrome://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),
            new("chromium", "Chromium", new[] { "chrome.exe" },
                new[] { @"Chromium\Application" }, "Chromium",
                @"Chromium\User Data", "chrome://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),
            new("thorium", "Thorium", new[] { "thorium.exe" },
                new[] { @"Thorium\Application", "Thorium" }, "Chromium",
                @"Thorium\User Data", "chrome://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),
            new("supermium", "Supermium", new[] { "chrome.exe" },
                new[] { "Supermium", @"Supermium\Application" }, "Chromium",
                @"Supermium\User Data", "chrome://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),
            new("iridium", "Iridium Browser", new[] { "iridium.exe" },
                new[] { @"Iridium\Browser\Application", "Iridium" }, "Iridium",
                @"Iridium\User Data", "chrome://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),
            new("naver-whale", "Naver Whale", new[] { "whale.exe" },
                new[] { @"Naver\Naver Whale\Application" }, @"Naver\Naver Whale",
                @"Naver\Naver Whale\User Data", "whale://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),
            new("avast-secure", "Avast Secure Browser", new[] { "AvastBrowser.exe" },
                new[] { @"AVAST Software\Browser\Application" }, @"AVAST Software\Browser",
                @"AVAST Software\Browser\User Data", "secure://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),
            new("avg-secure", "AVG Secure Browser", new[] { "Avgbrowser.exe" },
                new[] { @"AVG\Browser\Application" }, @"AVG\Browser",
                @"AVG Software\Browser\User Data", "secure://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),
            new("ccleaner", "CCleaner Browser", new[] { "CCleanerBrowser.exe" },
                new[] { @"CCleaner Browser\Application" }, "CCleaner Browser",
                @"CCleaner Browser\User Data", "secure://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),
            new("norton-private", "Norton Private Browser", new[] { "NortonPrivateBrowser.exe" },
                new[] { @"Norton\Browser\Application" }, @"Norton\Browser",
                @"Norton\Browser\User Data", "chrome://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),
            new("comet", "Perplexity Comet", new[] { "comet.exe" },
                new[] { @"Perplexity\Comet\Application" }, @"Perplexity\Comet",
                @"Perplexity\Comet\User Data", "chrome://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),
            new("wavebox", "Wavebox", new[] { "wavebox.exe" },
                new[] { @"WaveboxApp\Application", "WaveboxApp" }, "WaveboxApp",
                @"WaveboxApp\User Data", "chrome://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),
            new("cent", "Cent Browser", new[] { "centbrowser.exe" },
                new[] { @"CentBrowser\Application" }, "CentBrowser",
                @"CentBrowser\User Data", "chrome://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),
            new("coccoc", "Coc Coc Browser", new[] { "browser.exe", "coccoc.exe" },
                new[] { @"CocCoc\Browser\Application" }, @"CocCoc\Browser",
                @"CocCoc\Browser\User Data", "coccoc://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),
            new("blisk", "Blisk", new[] { "blisk.exe" },
                new[] { @"Blisk\Application" }, "Blisk",
                @"Blisk\User Data", "chrome://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),
            new("ghost-browser", "Ghost Browser", new[] { "ghost-browser.exe", "Ghost Browser.exe" },
                new[] { @"Ghost Browser\Application" }, "Ghost Browser",
                @"Ghost Browser\User Data", "chrome://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),
            new("aloha", "Aloha Browser", new[] { "Aloha.exe" },
                new[] { @"Aloha Mobile\Aloha\Application" }, @"Aloha Mobile\Aloha",
                @"Aloha Mobile\Aloha\User Data", "chrome://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),
            new("ur-browser", "UR Browser", new[] { "urbrowser.exe" },
                new[] { @"URBrowser\Application" }, "URBrowser",
                @"URBrowser\User Data", "chrome://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),
            new("catsxp", "Catsxp", new[] { "catsxp.exe" },
                new[] { @"Catsxp-Browser\Application" }, "Catsxp-Browser",
                @"Catsxp-Browser\User Data", "chrome://extensions/",
                BrowserFamily.Chromium, InstallerOps.ConnectorStrategy.UnpackedGuided),

            // Firefox-family (9)
            new("firefox", "Mozilla Firefox", new[] { "firefox.exe" },
                new[] { "Mozilla Firefox" }, "Mozilla",
                null, "about:debugging#/runtime/this-firefox",
                BrowserFamily.Firefox, InstallerOps.ConnectorStrategy.TemporaryAddon,
                RoamingProfileRelPath: @"Mozilla\Firefox"),
            new("firefox-dev-programme", "Firefox Developer Edition", new[] { "firefox.exe" },
                new[] { "Firefox Developer Edition" }, "Mozilla",
                null, "about:debugging#/runtime/this-firefox",
                BrowserFamily.Firefox, InstallerOps.ConnectorStrategy.TemporaryAddon,
                RoamingProfileRelPath: @"Mozilla\Firefox"),
            new("firefox-nightly", "Firefox Nightly", new[] { "firefox.exe" },
                new[] { "Firefox Nightly" }, "Mozilla",
                null, "about:debugging#/runtime/this-firefox",
                BrowserFamily.Firefox, InstallerOps.ConnectorStrategy.TemporaryAddon,
                RoamingProfileRelPath: @"Mozilla\Firefox"),
            new("waterfox", "Waterfox", new[] { "waterfox.exe" },
                new[] { "Waterfox" }, "Mozilla",
                null, "about:debugging#/runtime/this-firefox",
                BrowserFamily.Firefox, InstallerOps.ConnectorStrategy.TemporaryAddon,
                RoamingProfileRelPath: "Waterfox"),
            new("zen", "Zen Browser", new[] { "zen.exe" },
                new[] { @"Programs\zen", "Zen Browser" }, "Mozilla",
                null, "about:debugging#/runtime/this-firefox",
                BrowserFamily.Firefox, InstallerOps.ConnectorStrategy.TemporaryAddon,
                RoamingProfileRelPath: "zen"),
            new("floorp", "Floorp", new[] { "floorp.exe" },
                new[] { "Floorp", @"Programs\Floorp" }, "Mozilla",
                null, "about:debugging#/runtime/this-firefox",
                BrowserFamily.Firefox, InstallerOps.ConnectorStrategy.TemporaryAddon,
                RoamingProfileRelPath: "Floorp"),
            new("librewolf", "LibreWolf", new[] { "librewolf.exe" },
                new[] { "LibreWolf" }, "Mozilla",
                null, "about:debugging#/runtime/this-firefox",
                BrowserFamily.Firefox, InstallerOps.ConnectorStrategy.TemporaryAddon,
                RoamingProfileRelPath: "librewolf"),
            // Mullvad Browser isolates its profile inside the install tree rather than Roaming AppData.
            new("mullvad", "Mullvad Browser", new[] { "mullvadbrowser.exe" },
                new[] { @"Mullvad Browser\Browser", "Mullvad Browser" }, "Mozilla",
                null, "about:debugging#/runtime/this-firefox",
                BrowserFamily.Firefox, InstallerOps.ConnectorStrategy.TemporaryAddon),
            // Modern Astian Midori (v11+) is Gecko/Floorp-based rather than Chromium.
            new("midori", "Midori", new[] { "midori.exe" },
                new[] { @"Programs\Midori", "Midori" }, "Mozilla",
                null, "about:debugging#/runtime/this-firefox",
                BrowserFamily.Firefox, InstallerOps.ConnectorStrategy.TemporaryAddon,
                RoamingProfileRelPath: "Midori"),
        };

        private static readonly IReadOnlyDictionary<string, BrowserCatalogEntry> CatalogById =
            CatalogEntries.ToDictionary(e => e.Id, StringComparer.OrdinalIgnoreCase);

        private static readonly string[] DynamicAppPathTokens =
        {
            "chrom", "brave", "opera", "vivaldi", "firefox", "waterfox",
            "zen", "floorp", "librewolf", "whale", "yandex"
        };

        private static readonly string[] FirefoxFamilyTokens =
        {
            "firefox", "waterfox", "zen", "floorp", "libre", "mullvad", "tor"
        };

        internal static IReadOnlyList<BrowserCatalogEntry> Catalog => CatalogEntries;

        internal static BrowserCatalogEntry? FindCatalogEntry(string? browserId)
        {
            if (string.IsNullOrWhiteSpace(browserId))
                return null;
            return CatalogById.TryGetValue(browserId.Trim(), out var entry) ? entry : null;
        }

        internal static bool TryGetCatalogFamily(string? browserId, out BrowserFamily family)
        {
            var entry = FindCatalogEntry(browserId);
            if (entry is not null)
            {
                family = entry.Family;
                return true;
            }
            family = BrowserFamily.Chromium;
            return false;
        }

        internal static string? BuildNmKeyPath(string? registryVendorPath)
        {
            if (string.IsNullOrWhiteSpace(registryVendorPath))
                return null;
            return $"Software\\{registryVendorPath.Trim().Trim('\\')}\\NativeMessagingHosts\\{InstallerOps.NmHostId}";
        }

        internal static ConnectorBrowser ToConnectorBrowser(BrowserCatalogEntry entry, string exePath)
        {
            return new ConnectorBrowser(
                entry.Id,
                entry.Name,
                exePath,
                entry.ExtensionsUrl,
                entry.Family == BrowserFamily.Chromium,
                BuildNmKeyPath(entry.RegistryVendorPath),
                entry.ProfileRelPath,
                entry.Family,
                entry.DefaultStrategy,
                entry.RoamingProfileRelPath);
        }
#nullable restore

        private static readonly string[] StoreKeys = { "chromium", "edge", "firefox" };

        private const uint SHGFI_ICON = 0x000000100;
        private const uint SHGFI_LARGEICON = 0x000000000;
        private const uint LOAD_LIBRARY_AS_DATAFILE = 0x00000002;
        private static readonly IntPtr RT_ICON = new(3);
        private static readonly IntPtr RT_GROUP_ICON = new(14);
        private static readonly byte[] PngSignature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        private const string AppPathsSubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths";
        private const string HttpUserChoiceSubKey = @"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\http\UserChoice";

        private static readonly (string Prefix, string BrowserId)[] ProgIdBrowserPrefixes =
        {
            ("ChromeBHTML", "chrome-beta"),
            ("ChromeDHTML", "chrome-dev"),
            ("ChromeSSHTML", "chrome-canary"),
            ("ChromeHTML", "chrome"),
            ("MSEdgeBHTM", "edge-beta"),
            ("MSEdgeDHTM", "edge-dev"),
            ("MSEdgeSHTM", "edge-canary"),
            ("MSEdgeHTM", "edge"),
            ("FirefoxURL", "firefox"),
            ("FirefoxHTML", "firefox"),
            ("BraveBHTML", "brave-beta"),
            ("BraveNHTML", "brave-nightly"),
            ("BraveHTML", "brave"),
            ("VivaldiHTM", "vivaldi"),
            ("OperaGX", "opera-gx"),
            ("OperaAir", "opera-air"),
            ("OperaStable", "opera"),
            ("OperaHTML", "opera"),
            ("WaterfoxURL", "waterfox"),
            ("Waterfox", "waterfox"),
            ("ZenURL", "zen"),
            ("ZenHTML", "zen"),
            ("FloorpURL", "floorp"),
            ("LibreWolfURL", "librewolf"),
            ("YandexHTML", "yandex"),
            ("CometHTML", "comet"),
            ("ThoriumHTML", "thorium"),
            ("ChromiumHTM", "chromium")
        };

#nullable enable
        private static readonly ConcurrentDictionary<(string Path, long MtimeTicks), ImageSource?> IconCache = new();
#nullable restore

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHFILEINFO
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
            public string szTypeName;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SHGetFileInfo(
            string pszPath,
            uint dwFileAttributes,
            ref SHFILEINFO psfi,
            uint cbFileInfo,
            uint uFlags);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryExW(string lpLibFileName, IntPtr hFile, uint dwFlags);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool FreeLibrary(IntPtr hModule);

        private delegate bool EnumResTypeProc(IntPtr hModule, IntPtr lpszType, IntPtr lParam);
        private delegate bool EnumResNameProc(IntPtr hModule, IntPtr lpszType, IntPtr lpszName, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumResourceTypesW(IntPtr hModule, EnumResTypeProc lpEnumFunc, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumResourceNamesW(IntPtr hModule, IntPtr lpszType, EnumResNameProc lpEnumFunc, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr FindResourceW(IntPtr hModule, IntPtr lpName, IntPtr lpType);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr LoadResource(IntPtr hModule, IntPtr hResInfo);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LockResource(IntPtr hResData);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint SizeofResource(IntPtr hModule, IntPtr hResInfo);

#nullable enable
        public static IReadOnlyList<ConnectorBrowser> DetectBrowsers()
        {
            var roots = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
            };

            // Precedence (first wins): catalog path probe > catalog App Paths registry > dynamic App Paths discovery.
            // Portable installs with neither a registry App Paths entry nor a standard probe hit remain undetected.
            var candidates = new List<BrowserCandidate>();

            // (a) Catalog path probes
            foreach (var entry in CatalogEntries)
            {
                var exePath = FindBrowserExe(roots, entry.RelativeDirs, entry.ExeNames);
                if (exePath is not null)
                    candidates.Add(new BrowserCandidate(DiscoveryTier.CatalogPath, ToConnectorBrowser(entry, exePath)));
            }

            // (b) Catalog App Paths fast path (per entry exe-name key)
            foreach (var entry in CatalogEntries)
            {
                foreach (var exeName in entry.ExeNames)
                {
                    var exePath = FindBrowserExeFromRegistry(exeName);
                    if (exePath is not null)
                    {
                        var matched = ResolveCatalogEntryForExePath(exePath, exeName) ?? entry;
                        candidates.Add(new BrowserCandidate(DiscoveryTier.CatalogRegistry, ToConnectorBrowser(matched, exePath)));
                        break;
                    }
                }
            }

            // (b2 + c) Enumerate all HKCU + HKLM App Paths subkeys
            foreach (var (subKeyName, exePath) in EnumerateAppPathsEntries())
            {
                var exeBaseName = Path.GetFileName(exePath);
                var catalogMatch = ResolveCatalogEntryForExePath(exePath, exeBaseName)
                    ?? ResolveCatalogEntryForExePath(exePath, subKeyName);
                if (catalogMatch is not null)
                {
                    candidates.Add(new BrowserCandidate(
                        DiscoveryTier.CatalogRegistry,
                        ToConnectorBrowser(catalogMatch, exePath)));
                    continue;
                }

                if (ContainsAnyToken(exeBaseName, DynamicAppPathTokens))
                {
                    var dynamicBrowser = CreateDynamicBrowser(exePath);
                    candidates.Add(new BrowserCandidate(DiscoveryTier.DynamicRegistry, dynamicBrowser));
                }
            }

            return MergeBrowserCandidates(candidates);
        }

        internal static IReadOnlyList<ConnectorBrowser> MergeBrowserCandidates(IEnumerable<BrowserCandidate>? candidates)
        {
            if (candidates is null)
                return Array.Empty<ConnectorBrowser>();

            var ordered = candidates
                .Where(c => c is not null && c.Browser is not null && !string.IsNullOrWhiteSpace(c.Browser.ExePath))
                .Select((c, idx) => (Candidate: c, Index: idx))
                .OrderBy(x => (int)x.Candidate.Tier)
                .ThenBy(x => x.Index);

            var result = new List<ConnectorBrowser>();
            var seenExePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var item in ordered)
            {
                var browser = item.Candidate.Browser;
                var normalized = NormalizeExePath(browser.ExePath);
                if (string.IsNullOrEmpty(normalized))
                    continue;
                if (!seenExePaths.Add(normalized))
                    continue;
                if (!seenIds.Add(browser.Id))
                    continue;

                result.Add(browser);
            }

            return result;
        }

        internal static string NormalizeExePath(string? exePath)
        {
            if (string.IsNullOrWhiteSpace(exePath))
                return string.Empty;
            try
            {
                return Path.GetFullPath(exePath.Trim()).TrimEnd('\\', '/');
            }
            catch
            {
                return exePath.Trim().TrimEnd('\\', '/');
            }
        }

        private static BrowserCatalogEntry? ResolveCatalogEntryForExePath(string exePath, string exeName)
        {
            if (string.IsNullOrWhiteSpace(exeName))
                return null;

            var matches = CatalogEntries
                .Where(e => e.ExeNames.Any(n => string.Equals(n, exeName, StringComparison.OrdinalIgnoreCase)))
                .ToList();
            if (matches.Count == 0)
                return null;
            if (matches.Count == 1)
                return matches[0];

            var normalized = exePath.Replace('/', '\\');
            foreach (var candidate in matches)
            {
                if (candidate.RelativeDirs.Any(dir =>
                    !string.IsNullOrWhiteSpace(dir)
                    && normalized.Contains(dir, StringComparison.OrdinalIgnoreCase)))
                {
                    return candidate;
                }
            }

            return matches[0];
        }

        internal static ConnectorBrowser CreateDynamicBrowser(string exePath)
        {
            var baseName = Path.GetFileNameWithoutExtension(exePath) ?? "browser";
            var id = SanitizeBrowserId(baseName);
            var name = TitleCaseBrowserName(baseName);
            var family = ContainsAnyToken(baseName, FirefoxFamilyTokens)
                ? BrowserFamily.Firefox
                : BrowserFamily.Chromium;
            var strategy = family == BrowserFamily.Firefox
                ? (InstallerOps.HasSignedFirefoxXpi(FirefoxFolder)
                    ? InstallerOps.ConnectorStrategy.SignedXpi
                    : InstallerOps.ConnectorStrategy.TemporaryAddon)
                : InstallerOps.ConnectorStrategy.UnpackedGuided;
            var nmKeyPath = family == BrowserFamily.Firefox
                ? InstallerOps.FirefoxNmKey
                : InstallerOps.ChromeNmKey;
            var extensionsUrl = family == BrowserFamily.Firefox
                ? "about:debugging#/runtime/this-firefox"
                : "chrome://extensions/";

            return new ConnectorBrowser(
                id,
                name,
                exePath,
                extensionsUrl,
                family == BrowserFamily.Chromium,
                nmKeyPath,
                ProfileRelPath: null,
                Family: family,
                DefaultStrategy: strategy);
        }

        internal static string SanitizeBrowserId(string? rawBaseName)
        {
            if (string.IsNullOrWhiteSpace(rawBaseName))
                return "browser";

            var sb = new StringBuilder(rawBaseName.Length);
            var lastHyphen = false;
            foreach (var ch in rawBaseName.Trim().ToLowerInvariant())
            {
                if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
                {
                    sb.Append(ch);
                    lastHyphen = false;
                }
                else if (!lastHyphen && sb.Length > 0)
                {
                    sb.Append('-');
                    lastHyphen = true;
                }
            }

            var result = sb.ToString().Trim('-');
            return result.Length == 0 ? "browser" : result;
        }

        internal static string TitleCaseBrowserName(string? rawBaseName)
        {
            if (string.IsNullOrWhiteSpace(rawBaseName))
                return "Browser";
            var spaced = rawBaseName.Trim().Replace('-', ' ').Replace('_', ' ');
            return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(spaced.ToLowerInvariant());
        }

        internal static bool IsFirefoxFamilyName(string? nameOrId)
            => ContainsAnyToken(nameOrId, FirefoxFamilyTokens);

        private static bool ContainsAnyToken(string? text, string[] tokens)
        {
            if (string.IsNullOrWhiteSpace(text))
                return false;
            foreach (var token in tokens)
            {
                if (text.Contains(token, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static IEnumerable<(string SubKeyName, string ExePath)> EnumerateAppPathsEntries()
        {
            var list = new List<(string SubKeyName, string ExePath)>();
            CollectAppPathsFromHive(Registry.CurrentUser, list);
            CollectAppPathsFromHive(Registry.LocalMachine, list);
            return list;
        }

        private static void CollectAppPathsFromHive(RegistryKey hive, List<(string SubKeyName, string ExePath)> target)
        {
            try
            {
                using var appPaths = hive.OpenSubKey(AppPathsSubKey);
                if (appPaths is null)
                    return;

                foreach (var subName in appPaths.GetSubKeyNames())
                {
                    try
                    {
                        using var sub = appPaths.OpenSubKey(subName);
                        var candidate = ParseAppPathValue(sub?.GetValue(null) as string);
                        if (candidate is not null)
                            target.Add((subName, candidate));
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }
        }

        private static string? FindBrowserExeFromRegistry(string exeName)
        {
            if (string.IsNullOrWhiteSpace(exeName))
                return null;

            var subKeyPath = AppPathsSubKey + @"\" + exeName;
            return TryReadAppPath(Registry.CurrentUser, subKeyPath)
                ?? TryReadAppPath(Registry.LocalMachine, subKeyPath);
        }

        private static string? TryReadAppPath(RegistryKey hive, string subKeyPath)
        {
            try
            {
                using var key = hive.OpenSubKey(subKeyPath);
                return ParseAppPathValue(key?.GetValue(null) as string);
            }
            catch
            {
                return null;
            }
        }

        private static string? ParseAppPathValue(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return null;

            var candidate = raw.Trim().Trim('"').Trim();
            if (string.IsNullOrWhiteSpace(candidate) || !Path.IsPathRooted(candidate))
                return null;

            return File.Exists(candidate) ? candidate : null;
        }

        private static string? FindBrowserExe(string[] roots, string[] relativeDirs, string[] exeNames)
        {
            foreach (var root in roots)
            {
                if (string.IsNullOrWhiteSpace(root)) continue;
                foreach (var rel in relativeDirs)
                {
                    if (string.IsNullOrWhiteSpace(rel)) continue;
                    foreach (var exeName in exeNames)
                    {
                        if (string.IsNullOrWhiteSpace(exeName)) continue;
                        var candidate = Path.Combine(root, rel, exeName);
                        if (File.Exists(candidate))
                            return candidate;
                    }
                }
            }
            return null;
        }

        internal static string? GetDefaultBrowserId()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(HttpUserChoiceSubKey);
                var progId = key?.GetValue("ProgId") as string;
                return MapProgIdToBrowserId(progId, ReadProgIdOpenCommand);
            }
            catch
            {
                return null;
            }
        }

        internal static string? MapProgIdToBrowserId(
            string? progId,
            Func<string, string?>? resolveProgIdCommand = null)
        {
            if (string.IsNullOrWhiteSpace(progId))
                return null;

            var trimmed = progId.Trim();
            foreach (var (prefix, browserId) in ProgIdBrowserPrefixes)
            {
                if (trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return browserId;
            }

            if (resolveProgIdCommand is null)
                return null;

            var command = resolveProgIdCommand(trimmed);
            var exePath = ExtractExePathFromCommand(command);
            if (string.IsNullOrWhiteSpace(exePath))
                return null;

            var exeBaseName = Path.GetFileName(exePath);
            if (string.IsNullOrWhiteSpace(exeBaseName)
                || !exeBaseName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return ResolveCatalogEntryForExePath(exePath, exeBaseName)?.Id;
        }

        private static string? ReadProgIdOpenCommand(string progId)
        {
            if (string.IsNullOrWhiteSpace(progId))
                return null;
            try
            {
                using var key = Registry.ClassesRoot.OpenSubKey($"{progId.Trim()}\\shell\\open\\command");
                return key?.GetValue(null) as string;
            }
            catch
            {
                return null;
            }
        }

        internal static string? ExtractExePathFromCommand(string? command)
        {
            if (string.IsNullOrWhiteSpace(command))
                return null;

            var s = command.Trim();
            if (s[0] == '"')
            {
                var endQuote = s.IndexOf('"', 1);
                if (endQuote > 1)
                    return s.Substring(1, endQuote - 1).Trim();
                return null;
            }

            var exeIdx = s.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exeIdx >= 0)
            {
                var end = exeIdx + 4;
                if (end == s.Length || char.IsWhiteSpace(s[end]))
                    return s.Substring(0, end).Trim();
            }

            var spaceIdx = s.IndexOf(' ');
            return (spaceIdx > 0 ? s.Substring(0, spaceIdx) : s).Trim();
        }

        internal static int SelectLargestIconVariant(IReadOnlyList<(int Width, int Height, int Bytes)>? variants)
        {
            if (variants is null || variants.Count == 0)
                return -1;

            var bestIndex = 0;
            var best = variants[0];
            for (var i = 1; i < variants.Count; i++)
            {
                var current = variants[i];
                if (current.Width > best.Width
                    || (current.Width == best.Width && current.Height > best.Height)
                    || (current.Width == best.Width && current.Height == best.Height && current.Bytes > best.Bytes))
                {
                    best = current;
                    bestIndex = i;
                }
            }
            return bestIndex;
        }

        internal static ImageSource? BrowserIcon(string? exePath)
        {
            if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
                return null;

            long mtimeTicks;
            try
            {
                mtimeTicks = File.GetLastWriteTimeUtc(exePath).Ticks;
            }
            catch
            {
                mtimeTicks = 0;
            }

            var key = (NormalizeExePath(exePath).ToUpperInvariant(), mtimeTicks);
            return IconCache.GetOrAdd(key, _ => ExtractBestBrowserIcon(exePath));
        }

        private static ImageSource? ExtractBestBrowserIcon(string exePath)
        {
            return TryExtractLargestPeIcon(exePath) ?? TryExtractShellIcon(exePath);
        }

        private static ImageSource? TryExtractLargestPeIcon(string exePath)
        {
            IntPtr hModule = IntPtr.Zero;
            try
            {
                hModule = LoadLibraryExW(exePath, IntPtr.Zero, LOAD_LIBRARY_AS_DATAFILE);
                if (hModule == IntPtr.Zero)
                    return null;

                var hasGroupIcon = false;
                var hasIcon = false;
                EnumResTypeProc typeProc = (_, lpszType, _) =>
                {
                    if (lpszType == RT_GROUP_ICON)
                        hasGroupIcon = true;
                    else if (lpszType == RT_ICON)
                        hasIcon = true;
                    return !(hasGroupIcon && hasIcon);
                };
                EnumResourceTypesW(hModule, typeProc, IntPtr.Zero);
                GC.KeepAlive(typeProc);

                if (!hasGroupIcon || !hasIcon)
                    return null;

                ImageSource? extracted = null;
                EnumResNameProc nameProc = (mod, _, lpszName, _) =>
                {
                    extracted = TryDecodeGroupIcon(mod, lpszName);
                    return extracted is null;
                };
                EnumResourceNamesW(hModule, RT_GROUP_ICON, nameProc, IntPtr.Zero);
                GC.KeepAlive(nameProc);

                return extracted;
            }
            catch
            {
                return null;
            }
            finally
            {
                if (hModule != IntPtr.Zero)
                    FreeLibrary(hModule);
            }
        }

        private static ImageSource? TryDecodeGroupIcon(IntPtr hModule, IntPtr groupName)
        {
            var groupBytes = ReadResourceBytes(hModule, groupName, RT_GROUP_ICON);
            if (groupBytes is null || groupBytes.Length < 6)
                return null;

            var reserved = BitConverter.ToUInt16(groupBytes, 0);
            var type = BitConverter.ToUInt16(groupBytes, 2);
            var count = BitConverter.ToUInt16(groupBytes, 4);
            if (reserved != 0 || type != 1 || count == 0)
                return null;

            const int entrySize = 14;
            if (groupBytes.Length < 6 + count * entrySize)
                return null;

            var variants = new List<(int Width, int Height, int Bytes)>(count);
            var entries = new List<(byte RawW, byte RawH, byte ColorCount, ushort Planes, ushort BitCount, ushort IconId)>(count);

            for (var i = 0; i < count; i++)
            {
                var offset = 6 + i * entrySize;
                var rawW = groupBytes[offset];
                var rawH = groupBytes[offset + 1];
                var colorCount = groupBytes[offset + 2];
                var planes = BitConverter.ToUInt16(groupBytes, offset + 4);
                var bitCount = BitConverter.ToUInt16(groupBytes, offset + 6);
                var bytesInRes = BitConverter.ToInt32(groupBytes, offset + 8);
                var nId = BitConverter.ToUInt16(groupBytes, offset + 12);

                var width = rawW == 0 ? 256 : rawW;
                var height = rawH == 0 ? 256 : rawH;
                variants.Add((width, height, bytesInRes));
                entries.Add((rawW, rawH, colorCount, planes, bitCount, nId));
            }

            var bestIdx = SelectLargestIconVariant(variants);
            if (bestIdx < 0)
                return null;

            var chosen = entries[bestIdx];
            var iconBytes = ReadResourceBytes(hModule, new IntPtr(chosen.IconId), RT_ICON);
            if (iconBytes is null || iconBytes.Length == 0)
                return null;

            return DecodeIconResourceBytes(iconBytes, chosen.RawW, chosen.RawH, chosen.ColorCount, chosen.Planes, chosen.BitCount);
        }

        private static byte[]? ReadResourceBytes(IntPtr hModule, IntPtr lpName, IntPtr lpType)
        {
            var hResInfo = FindResourceW(hModule, lpName, lpType);
            if (hResInfo == IntPtr.Zero)
                return null;

            var size = SizeofResource(hModule, hResInfo);
            if (size == 0 || size > 64 * 1024 * 1024)
                return null;

            var hResData = LoadResource(hModule, hResInfo);
            if (hResData == IntPtr.Zero)
                return null;

            var ptr = LockResource(hResData);
            if (ptr == IntPtr.Zero)
                return null;

            var buffer = new byte[size];
            Marshal.Copy(ptr, buffer, 0, (int)size);
            return buffer;
        }

        private static ImageSource? DecodeIconResourceBytes(
            byte[] iconBytes,
            byte rawW,
            byte rawH,
            byte colorCount,
            ushort planes,
            ushort bitCount)
        {
            try
            {
                if (IsPngCompressed(iconBytes))
                {
                    using var pngStream = new MemoryStream(iconBytes, writable: false);
                    var frame = BitmapFrame.Create(pngStream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                    frame.Freeze();
                    return frame;
                }

                // Wrap raw DIB RT_ICON payload in a single-entry .ico container so WPF decodes it reliably.
                var icoBytes = new byte[22 + iconBytes.Length];
                icoBytes[2] = 1; // idType = 1 (icon)
                icoBytes[4] = 1; // idCount = 1
                icoBytes[6] = rawW;
                icoBytes[7] = rawH;
                icoBytes[8] = colorCount;
                BitConverter.TryWriteBytes(icoBytes.AsSpan(10, 2), planes);
                BitConverter.TryWriteBytes(icoBytes.AsSpan(12, 2), bitCount);
                BitConverter.TryWriteBytes(icoBytes.AsSpan(14, 4), iconBytes.Length);
                BitConverter.TryWriteBytes(icoBytes.AsSpan(18, 4), 22);
                Buffer.BlockCopy(iconBytes, 0, icoBytes, 22, iconBytes.Length);

                using var icoStream = new MemoryStream(icoBytes, writable: false);
                var icoFrame = BitmapFrame.Create(icoStream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                icoFrame.Freeze();
                return icoFrame;
            }
            catch
            {
                return null;
            }
        }

        private static bool IsPngCompressed(byte[] bytes)
        {
            if (bytes.Length < PngSignature.Length)
                return false;
            for (var i = 0; i < PngSignature.Length; i++)
            {
                if (bytes[i] != PngSignature[i])
                    return false;
            }
            return true;
        }

        private static ImageSource? TryExtractShellIcon(string exePath)
        {
            var shfi = new SHFILEINFO();
            try
            {
                var res = SHGetFileInfo(
                    exePath,
                    0,
                    ref shfi,
                    (uint)Marshal.SizeOf<SHFILEINFO>(),
                    SHGFI_ICON | SHGFI_LARGEICON);
                if (res == IntPtr.Zero || shfi.hIcon == IntPtr.Zero)
                    return null;

                var source = Imaging.CreateBitmapSourceFromHIcon(
                    shfi.hIcon,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                source.Freeze();
                return source;
            }
            catch
            {
                return null;
            }
            finally
            {
                if (shfi.hIcon != IntPtr.Zero)
                    DestroyIcon(shfi.hIcon);
            }
        }

        internal static IReadOnlyList<string> ConnectedProfileNames(ConnectorBrowser browser)
            => ConnectedProfileNames(
                browser,
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                FirefoxFolder);

        internal static IReadOnlyList<string> ConnectedProfileNames(
            ConnectorBrowser? browser,
            string localAppData,
            string appData,
            string? firefoxConnectorFolder = null)
        {
            if (browser is null)
                return Array.Empty<string>();

            if (browser.Family == BrowserFamily.Firefox)
            {
                if (string.IsNullOrWhiteSpace(browser.RoamingProfileRelPath))
                    return Array.Empty<string>();
                return InstallerOps.ScanFirefoxProfiles(
                    Path.Combine(appData ?? string.Empty, browser.RoamingProfileRelPath),
                    InstallerOps.ReadFirefoxGeckoId(firefoxConnectorFolder ?? FirefoxFolder));
            }

            var extensionId = string.Equals(browser.Id, "edge", StringComparison.OrdinalIgnoreCase)
                || browser.DefaultStrategy == InstallerOps.ConnectorStrategy.StoreInstall
                ? InstallerOps.ParseExtensionIdFromOrigin(Gannet.Core.Networking.NativeMessagingHost.DefaultEdgeOrigin)
                : InstallerOps.DefaultExtensionId();

            var roots = new List<string>(2);
            if (!string.IsNullOrWhiteSpace(browser.ProfileRelPath))
                roots.Add(Path.Combine(localAppData ?? string.Empty, browser.ProfileRelPath));
            if (!string.IsNullOrWhiteSpace(browser.RoamingProfileRelPath))
                roots.Add(Path.Combine(appData ?? string.Empty, browser.RoamingProfileRelPath));

            if (roots.Count == 0)
                return Array.Empty<string>();

            return InstallerOps.ScanChromiumProfiles(roots, extensionId);
        }
#nullable restore

        public static bool SetUpBrowser(ConnectorBrowser browser)
        {
            if (browser == null || string.IsNullOrWhiteSpace(browser.ExePath))
                return false;

            var folder = browser.Chromium ? ChromiumFolder : FirefoxFolder;
            CopyPath(folder);
            OpenFolder(folder);

            return LaunchBrowser(browser, browser.ExtensionsUrl);
        }

#nullable enable
        internal static bool LaunchBrowser(ConnectorBrowser? browser, string? targetArg = null)
        {
            if (browser == null || string.IsNullOrWhiteSpace(browser.ExePath))
                return false;

            var arg = string.IsNullOrWhiteSpace(targetArg) ? browser.ExtensionsUrl : targetArg;
            if (string.IsNullOrWhiteSpace(arg))
                return false;

            try
            {
                var psi = SafeChildWorkingDirectory.Apply(new ProcessStartInfo(browser.ExePath) { UseShellExecute = false });
                if (!browser.Chromium && !arg.EndsWith(".xpi", StringComparison.OrdinalIgnoreCase))
                    psi.ArgumentList.Add("-new-tab");
                psi.ArgumentList.Add(arg);
                using var proc = Process.Start(psi);
                return proc != null;
            }
            catch
            {
                return false;
            }
        }
#nullable restore

        public static bool OpenFolder(string folder)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
                return false;

            try
            {
                var psi = SafeChildWorkingDirectory.Apply(new ProcessStartInfo("explorer.exe") { UseShellExecute = false });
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
                var psi = SafeChildWorkingDirectory.Apply(new ProcessStartInfo(safeUrl) { UseShellExecute = true });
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
