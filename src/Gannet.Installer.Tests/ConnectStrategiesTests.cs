#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows.Media.Imaging;
using Xunit.Abstractions;

namespace Gannet.Installer.Tests
{
    public sealed class ConnectStrategiesTests : IDisposable
    {
        private readonly string _root;
        private readonly ITestOutputHelper _output;

        public ConnectStrategiesTests(ITestOutputHelper output)
        {
            _output = output;
            _root = Path.Combine(Path.GetTempPath(), "gannet-connect-strategies-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Gannet.sln")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate Gannet.sln from " + AppContext.BaseDirectory);
        }

        private static string ReadProductionManifestKey()
        {
            var manifestPath = Path.Combine(FindRepoRoot(), "extension", "manifest.json");
            using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
            return doc.RootElement.GetProperty("key").GetString()!;
        }

        public void Dispose()
        {
            try { Directory.Delete(_root, recursive: true); } catch { }
        }

        [Theory]
        [InlineData("store", "chrome", false, "StoreInstall")]
        [InlineData("STORE", "edge", false, "StoreInstall")]
        [InlineData("unpacked", "edge", false, "UnpackedGuided")]
        [InlineData("UnPacked", "chrome", false, "UnpackedGuided")]
        [InlineData("signed-xpi", "firefox", false, "SignedXpi")]
        [InlineData("SIGNED-XPI", "firefox", false, "SignedXpi")]
        [InlineData("temporary", "firefox", true, "TemporaryAddon")]
        [InlineData("TEMPORARY", "firefox", false, "TemporaryAddon")]
        [InlineData(null, "edge", false, "StoreInstall")]
        [InlineData("", "edge", false, "StoreInstall")]
        [InlineData("bogus", "edge", false, "StoreInstall")]
        [InlineData(null, "chrome", false, "UnpackedGuided")]
        [InlineData("unknown", "brave", false, "UnpackedGuided")]
        [InlineData(null, "vivaldi", false, "UnpackedGuided")]
        [InlineData(null, "opera", false, "UnpackedGuided")]
        [InlineData(null, "firefox", false, "TemporaryAddon")]
        [InlineData("unknown", "firefox", false, "TemporaryAddon")]
        [InlineData(null, "firefox", true, "SignedXpi")]
        [InlineData("unknown", "firefox", true, "SignedXpi")]
        public void StrategyFromConfigValue_MapsExplicitAndFallbackValues(
            string? raw,
            string browserId,
            bool signedXpiPresent,
            string expected)
        {
            Assert.Equal(
                Enum.Parse<InstallerOps.ConnectorStrategy>(expected),
                InstallerOps.StrategyFromConfigValue(raw, browserId, signedXpiPresent));
        }

        [Fact]
        public void BrowserStrategyFor_AndReadPayloadConnectorVersion_ReadConnectorRoot()
        {
            var connectorRoot = Path.Combine(_root, "connector");
            var chromiumDir = Path.Combine(connectorRoot, "chromium");
            var firefoxDir = Path.Combine(connectorRoot, "firefox");
            Directory.CreateDirectory(chromiumDir);
            Directory.CreateDirectory(firefoxDir);

            File.WriteAllText(Path.Combine(chromiumDir, "manifest.json"), "{\"version\":\"1.2.3\"}");
            File.WriteAllText(Path.Combine(firefoxDir, "manifest.json"), "{\"version\":\"1.2.4\"}");
            File.WriteAllText(Path.Combine(connectorRoot, "links.json"), JsonSerializer.Serialize(new
            {
                edge = "https://example.test/edge",
                strategies = new
                {
                    edge = "store",
                    chrome = "unpacked"
                }
            }));

            var priorEnv = Environment.GetEnvironmentVariable("GANNET_CONNECTOR_ROOT");
            try
            {
                Environment.SetEnvironmentVariable("GANNET_CONNECTOR_ROOT", connectorRoot);

                Assert.Equal(InstallerOps.ConnectorStrategy.StoreInstall, InstallerOps.BrowserStrategyFor("edge"));
                Assert.Equal(InstallerOps.ConnectorStrategy.UnpackedGuided, InstallerOps.BrowserStrategyFor("chrome"));
                Assert.Equal(InstallerOps.ConnectorStrategy.TemporaryAddon, InstallerOps.BrowserStrategyFor("firefox"));

                // Dropping a signed .xpi under connector/firefox switches missing firefox config to SignedXpi.
                File.WriteAllBytes(Path.Combine(firefoxDir, "gannet-connector.xpi"), new byte[] { 0x50, 0x4b, 0x03, 0x04 });
                Assert.Equal(InstallerOps.ConnectorStrategy.SignedXpi, InstallerOps.BrowserStrategyFor("firefox"));

                Assert.Equal("1.2.3", InstallerOps.ReadPayloadConnectorVersion("chrome"));
                Assert.Equal("1.2.4", InstallerOps.ReadPayloadConnectorVersion("firefox"));
                Assert.Null(InstallerOps.ReadPayloadConnectorVersion("unknown-browser"));
            }
            finally
            {
                Environment.SetEnvironmentVariable("GANNET_CONNECTOR_ROOT", priorEnv);
            }
        }

        [Theory]
        [InlineData(true, true, true, "1.0.0", "1.0.0", true, "Failed")]
        [InlineData(false, false, false, null, null, true, "Failed")]
        [InlineData(false, true, true, "1.0.0", "1.0.0", false, "NotConnected")]
        [InlineData(true, false, false, "1.0.0", "1.0.0", false, "NotConnected")]
        [InlineData(true, true, false, null, "1.0.0", false, "Connected")]
        [InlineData(true, false, true, "1.0.0", null, false, "Connected")]
        [InlineData(true, false, true, "1.0.0", "1.0.0", false, "Connected")]
        [InlineData(true, true, false, "1.0.0", "1.0.1", false, "UpdateReady")]
        [InlineData(true, false, true, " 1.0.0 ", "1.0.1", false, "UpdateReady")]
        [InlineData(true, true, true, " 1.0.1 ", "1.0.1", false, "Connected")]
        public void RowStateFor_CoversPrecedenceAndVersionComparison(
            bool nmVerified,
            bool extensionPresent,
            bool handshakeRecent,
            string? loadedVersion,
            string? payloadVersion,
            bool registrationFailed,
            string expected)
        {
            Assert.Equal(
                Enum.Parse<InstallerOps.BrowserRowState>(expected),
                InstallerOps.RowStateFor(
                    nmVerified,
                    extensionPresent,
                    handshakeRecent,
                    loadedVersion,
                    payloadVersion,
                    registrationFailed));
        }

        [Fact]
        public void IsHandshakeTimedOut_Respects89sAnd90sBoundaries()
        {
            var start = new DateTime(2026, 12, 12, 12, 0, 0, DateTimeKind.Utc);
            Assert.False(InstallerOps.IsHandshakeTimedOut(start, start.AddSeconds(89)));
            Assert.True(InstallerOps.IsHandshakeTimedOut(start, start.AddSeconds(90)));
            Assert.True(InstallerOps.IsHandshakeTimedOut(start, start.AddSeconds(120)));

            var info = new InstallerOps.HandshakeInfo("ext-id", "1.0.0", start.AddSeconds(5));
            Assert.True(InstallerOps.IsHandshakeFresh(info, start));
            Assert.False(InstallerOps.IsHandshakeFresh(info, start.AddSeconds(5)));
            Assert.True(InstallerOps.IsHandshakeRecent(info, start.AddHours(48)));
            Assert.False(InstallerOps.IsHandshakeRecent(info, start.AddHours(48).AddSeconds(6)));
        }

        [Fact]
        public void GetLastHandshake_HandlesMissingMalformedAndLatestPerOrigin()
        {
            var missing = Path.Combine(_root, "missing.json");
            Assert.Null(InstallerOps.GetLastHandshake("abc", missing));

            var malformed = Path.Combine(_root, "malformed.json");
            File.WriteAllText(malformed, "{ bad json");
            Assert.Null(InstallerOps.GetLastHandshake("abc", malformed));

            var signal = Path.Combine(_root, "extension-connections.json");
            var t1 = new DateTime(2026, 12, 12, 10, 0, 0, DateTimeKind.Utc);
            var t2 = new DateTime(2026, 12, 12, 10, 15, 0, DateTimeKind.Utc);
            File.WriteAllText(signal, JsonSerializer.Serialize(new[]
            {
                new { originId = "haeddpbbkachpmpefgcpcpifedljcicm", version = "1.0.0", utc = t1 },
                new { originId = "haeddpbbkachpmpefgcpcpifedljcicm", version = "1.0.2", utc = t2 },
                new { originId = "gannet-connector@example.com", version = "1.0.1", utc = t1 }
            }));

            var chrome = InstallerOps.GetLastHandshake("haeddpbbkachpmpefgcpcpifedljcicm", signal);
            Assert.NotNull(chrome);
            Assert.Equal("1.0.2", chrome!.Version);
            Assert.Equal(t2, chrome.Utc);

            var firefox = InstallerOps.GetLastHandshake("gannet-connector@example.com", signal);
            Assert.NotNull(firefox);
            Assert.Equal("1.0.1", firefox!.Version);
            Assert.Equal(t1, firefox.Utc);

            Assert.Null(InstallerOps.GetLastHandshake("nonexistent", signal));
        }

        [Fact]
        public void ConnectedProfileNames_ScansFakeChromiumAndFirefoxProfileTrees()
        {
            var localAppData = Path.Combine(_root, "LocalAppData");
            var appData = Path.Combine(_root, "AppData");
            var chromeUserData = Path.Combine(localAppData, "Google", "Chrome", "User Data");
            var extId = InstallerOps.DefaultExtensionId();

            Directory.CreateDirectory(Path.Combine(chromeUserData, "Profile 2", "Extensions", extId));
            Directory.CreateDirectory(Path.Combine(chromeUserData, "Default", "Extensions", extId));
            Directory.CreateDirectory(Path.Combine(chromeUserData, "Profile 3", "Extensions", "otherid"));

            var chromeProfiles = InstallerOps.ConnectedProfileNames("chrome", localAppData, appData);
            Assert.Equal(new[] { "Default", "Profile 2" }, chromeProfiles);

            var firefoxRoot = Path.Combine(appData, "Mozilla", "Firefox");
            var relProfile = Path.Combine(firefoxRoot, "Profiles", "abcd.default-release");
            var absProfile = Path.Combine(_root, "ExternalFirefoxProfile");
            var emptyProfile = Path.Combine(firefoxRoot, "Profiles", "empty.default");
            Directory.CreateDirectory(Path.Combine(relProfile, "extensions"));
            Directory.CreateDirectory(Path.Combine(absProfile, "extensions", "gannet-connector@example.com"));
            Directory.CreateDirectory(Path.Combine(emptyProfile, "extensions"));
            File.WriteAllBytes(
                Path.Combine(relProfile, "extensions", "gannet-connector@example.com.xpi"),
                new byte[] { 1, 2, 3 });

            File.WriteAllText(Path.Combine(firefoxRoot, "profiles.ini"), string.Join(Environment.NewLine, new[]
            {
                "[General]",
                "StartWithLastProfile=1",
                "",
                "[Profile0]",
                "Name=default-release",
                "IsRelative=1",
                "Path=Profiles/abcd.default-release",
                "",
                "[Profile1]",
                "Name=external",
                "IsRelative=0",
                "Path=" + absProfile,
                "",
                "[Profile2]",
                "Name=empty",
                "IsRelative=1",
                "Path=Profiles/empty.default"
            }));

            var ffFolder = Path.Combine(_root, "ff-connector");
            Directory.CreateDirectory(ffFolder);
            File.WriteAllText(
                Path.Combine(ffFolder, "manifest.json"),
                "{\"browser_specific_settings\":{\"gecko\":{\"id\":\"gannet-connector@example.com\"}}}");

            var firefoxProfiles = InstallerOps.ConnectedProfileNames("firefox", localAppData, appData, ffFolder);
            Assert.Equal(new[] { "abcd.default-release", "ExternalFirefoxProfile" }, firefoxProfiles);
        }

        [Fact]
        public void ElidePathSegments_PreservesSegmentsAndHandlesTinyWidth()
        {
            const string path = @"C:\Users\Akash\AppData\Local\Programs\Gannet\connector\chromium";
            Assert.Equal(path, InstallerOps.ElidePathSegments(path, 200, s => s.Length));

            var elided = InstallerOps.ElidePathSegments(path, 38, s => s.Length);
            Assert.True(elided.Length <= 38, $"Expected <= 38 chars, got '{elided}' ({elided.Length})");
            Assert.StartsWith(@"C:\", elided, StringComparison.Ordinal);
            Assert.EndsWith(@"\chromium", elided, StringComparison.Ordinal);
            Assert.Contains("…", elided, StringComparison.Ordinal);

            var zeroAvail = InstallerOps.ElidePathSegments(path, 0, s => s.Length);
            Assert.Equal(@"C:\…\chromium", zeroAvail);

            var tinyAvail = InstallerOps.ElidePathSegments(path, 8, s => s.Length);
            Assert.True(tinyAvail.Length <= 8);
            Assert.Contains("…", tinyAvail, StringComparison.Ordinal);

            Assert.Equal(string.Empty, InstallerOps.ElidePathSegments(null, 40, s => s.Length));
        }

        [Fact]
        public void TryCopyPath_ReturnsSuccessOrFallbackText()
        {
            string? captured = null;
            var ok = InstallerOps.TryCopyPath(@"C:\Gannet\connector\chromium", text => captured = text);
            Assert.True(ok.Copied);
            Assert.Null(ok.FallbackText);
            Assert.Equal(@"C:\Gannet\connector\chromium", captured);

            var fail = InstallerOps.TryCopyPath(
                @"C:\Gannet\connector\chromium",
                _ => throw new InvalidOperationException("Clipboard locked"));
            Assert.False(fail.Copied);
            Assert.Equal(@"C:\Gannet\connector\chromium", fail.FallbackText);
        }

        [Fact]
        public void BrowserCatalog_EntriesAreValidUniqueAndSubstantiated()
        {
            var catalog = ConnectorSetup.Catalog;
            _output.WriteLine($"Catalog count: {catalog.Count}");
            Assert.True(catalog.Count >= 40, $"Expected >= 40 distinct catalog browsers, actual count: {catalog.Count}");

            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in catalog)
            {
                Assert.False(string.IsNullOrWhiteSpace(entry.Id));
                Assert.Equal(entry.Id.Trim().ToLowerInvariant(), entry.Id);
                Assert.True(seenIds.Add(entry.Id), $"Duplicate catalog id: {entry.Id}");
                Assert.False(string.IsNullOrWhiteSpace(entry.Name), $"Missing Name for {entry.Id}");
                Assert.NotEmpty(entry.ExeNames);
                Assert.All(entry.ExeNames, exe => Assert.EndsWith(".exe", exe, StringComparison.OrdinalIgnoreCase));
                Assert.False(string.IsNullOrWhiteSpace(entry.ExtensionsUrl), $"Missing ExtensionsUrl for {entry.Id}");
            }

            foreach (var requiredId in new[] { "chrome", "edge", "firefox", "brave", "vivaldi", "opera" })
            {
                Assert.Contains(catalog, e => e.Id == requiredId);
            }

            Assert.Equal(InstallerOps.ConnectorStrategy.StoreInstall, InstallerOps.BrowserStrategyFor("edge"));
            Assert.Equal(InstallerOps.ConnectorStrategy.UnpackedGuided, InstallerOps.BrowserStrategyFor("chrome"));
            Assert.Equal(InstallerOps.ConnectorStrategy.TemporaryAddon, InstallerOps.BrowserStrategyFor("firefox"));
            Assert.Equal(InstallerOps.ConnectorStrategy.TemporaryAddon, InstallerOps.BrowserStrategyFor("zen"));
            Assert.Equal(InstallerOps.ConnectorStrategy.TemporaryAddon, InstallerOps.BrowserStrategyFor("waterfox"));
            Assert.Equal(InstallerOps.ConnectorStrategy.UnpackedGuided, InstallerOps.BrowserStrategyFor("arc"));

            var connectorRoot = Path.Combine(_root, "catalog-connector");
            Directory.CreateDirectory(Path.Combine(connectorRoot, "chromium"));
            Directory.CreateDirectory(Path.Combine(connectorRoot, "firefox"));
            File.WriteAllText(Path.Combine(connectorRoot, "chromium", "manifest.json"), "{\"version\":\"2.0.0\"}");
            File.WriteAllText(Path.Combine(connectorRoot, "firefox", "manifest.json"), "{\"version\":\"2.0.1\"}");
            var priorEnv = Environment.GetEnvironmentVariable("GANNET_CONNECTOR_ROOT");
            try
            {
                Environment.SetEnvironmentVariable("GANNET_CONNECTOR_ROOT", connectorRoot);
                Assert.Equal("2.0.0", InstallerOps.ReadPayloadConnectorVersion("thorium"));
                Assert.Equal("2.0.1", InstallerOps.ReadPayloadConnectorVersion("librewolf"));
            }
            finally
            {
                Environment.SetEnvironmentVariable("GANNET_CONNECTOR_ROOT", priorEnv);
            }
        }

        [Fact]
        public void SelectLargestIconVariant_PicksMaxWidthThenHeightThenBytes()
        {
            Assert.Equal(-1, ConnectorSetup.SelectLargestIconVariant(null));
            Assert.Equal(-1, ConnectorSetup.SelectLargestIconVariant(Array.Empty<(int, int, int)>()));

            Assert.Equal(2, ConnectorSetup.SelectLargestIconVariant(new[]
            {
                (16, 16, 100),
                (48, 48, 500),
                (256, 256, 4000),
                (32, 32, 300)
            }));

            // Width tie -> larger height wins.
            Assert.Equal(1, ConnectorSetup.SelectLargestIconVariant(new[]
            {
                (128, 64, 9000),
                (128, 128, 5000)
            }));

            // Width and height tie -> larger byte count wins.
            Assert.Equal(1, ConnectorSetup.SelectLargestIconVariant(new[]
            {
                (256, 256, 4096),
                (256, 256, 16384)
            }));

            // Full tie -> first wins.
            Assert.Equal(0, ConnectorSetup.SelectLargestIconVariant(new[]
            {
                (64, 64, 1000),
                (64, 64, 1000)
            }));
        }

        [Fact]
        public void MergeBrowserCandidates_EnforcesPrecedenceAndNormalizesExePath()
        {
            var chromeCatalogPath = new ConnectorSetup.ConnectorBrowser(
                "chrome", "Google Chrome", @"C:\Program Files\Google\Chrome\Application\chrome.exe",
                "chrome://extensions/", true, InstallerOps.ChromeNmKey);
            var chromeRegistrySamePath = new ConnectorSetup.ConnectorBrowser(
                "chrome", "Google Chrome (Reg)", @"c:\program files\google\chrome\application\chrome.exe\",
                "chrome://extensions/", true, InstallerOps.ChromeNmKey);
            var chromeDynamicSamePath = ConnectorSetup.CreateDynamicBrowser(
                @"C:\Program Files\Google\Chrome\Application\chrome.exe");

            var ungoogledOtherPath = new ConnectorSetup.ConnectorBrowser(
                "ungoogled-chromium", "Ungoogled Chromium", @"D:\Browsers\Ungoogled\chrome.exe",
                "chrome://extensions/", true);

            var customReg = ConnectorSetup.CreateDynamicBrowser(@"D:\Apps\my-chrom-browser.exe");
            var zenDynamic = ConnectorSetup.CreateDynamicBrowser(@"D:\Apps\custom_zen_build.exe");

            var merged = ConnectorSetup.MergeBrowserCandidates(new[]
            {
                new ConnectorSetup.BrowserCandidate(ConnectorSetup.DiscoveryTier.DynamicRegistry, chromeDynamicSamePath),
                new ConnectorSetup.BrowserCandidate(ConnectorSetup.DiscoveryTier.CatalogRegistry, chromeRegistrySamePath),
                new ConnectorSetup.BrowserCandidate(ConnectorSetup.DiscoveryTier.CatalogPath, chromeCatalogPath),
                new ConnectorSetup.BrowserCandidate(ConnectorSetup.DiscoveryTier.CatalogPath, ungoogledOtherPath),
                new ConnectorSetup.BrowserCandidate(ConnectorSetup.DiscoveryTier.DynamicRegistry, customReg),
                new ConnectorSetup.BrowserCandidate(ConnectorSetup.DiscoveryTier.DynamicRegistry, zenDynamic),
            });

            Assert.Equal(4, merged.Count);
            Assert.Equal("Google Chrome", merged[0].Name);
            Assert.Equal("ungoogled-chromium", merged[1].Id);
            Assert.Equal("my-chrom-browser", merged[2].Id);
            Assert.Equal("My Chrom Browser", merged[2].Name);
            Assert.Equal(ConnectorSetup.BrowserFamily.Chromium, merged[2].Family);
            Assert.Equal(InstallerOps.ChromeNmKey, merged[2].NmKeyPath);
            Assert.Null(merged[2].ProfileRelPath);

            Assert.Equal("custom-zen-build", merged[3].Id);
            Assert.Equal(ConnectorSetup.BrowserFamily.Firefox, merged[3].Family);
            Assert.Equal(InstallerOps.FirefoxNmKey, merged[3].NmKeyPath);
            Assert.Null(merged[3].ProfileRelPath);
        }

        [Fact]
        public void ConnectedProfileNames_UsesCatalogProfilePathsForChromiumAndFirefoxForks()
        {
            var localAppData = Path.Combine(_root, "LocalAppData");
            var appData = Path.Combine(_root, "AppData");
            var extId = InstallerOps.DefaultExtensionId();

            var braveEntry = Assert.Single(ConnectorSetup.Catalog, e => e.Id == "brave");
            var braveBrowser = ConnectorSetup.ToConnectorBrowser(braveEntry, @"C:\brave.exe");
            Directory.CreateDirectory(Path.Combine(localAppData, "BraveSoftware", "Brave-Browser", "User Data", "Default", "Extensions", extId));
            Assert.Equal(new[] { "Default" }, ConnectorSetup.ConnectedProfileNames(braveBrowser, localAppData, appData));

            var operaGxEntry = Assert.Single(ConnectorSetup.Catalog, e => e.Id == "opera-gx");
            var operaGxBrowser = ConnectorSetup.ToConnectorBrowser(operaGxEntry, @"C:\opera.exe");
            Directory.CreateDirectory(Path.Combine(appData, "Opera Software", "Opera GX Stable", "Extensions", extId));
            Assert.Equal(new[] { "Opera GX Stable" }, ConnectorSetup.ConnectedProfileNames(operaGxBrowser, localAppData, appData));

            var zenEntry = Assert.Single(ConnectorSetup.Catalog, e => e.Id == "zen");
            var zenBrowser = ConnectorSetup.ToConnectorBrowser(zenEntry, @"C:\zen.exe");
            var zenRoot = Path.Combine(appData, "zen");
            var zenProfile = Path.Combine(zenRoot, "Profiles", "z1.default");
            Directory.CreateDirectory(Path.Combine(zenProfile, "extensions", "gannet-connector@example.com"));
            File.WriteAllText(Path.Combine(zenRoot, "profiles.ini"), string.Join(Environment.NewLine, new[]
            {
                "[Profile0]",
                "IsRelative=1",
                "Path=Profiles/z1.default"
            }));
            var ffFolder = Path.Combine(_root, "ff-zen");
            Directory.CreateDirectory(ffFolder);
            File.WriteAllText(Path.Combine(ffFolder, "manifest.json"), "{\"browser_specific_settings\":{\"gecko\":{\"id\":\"gannet-connector@example.com\"}}}");
            Assert.Equal(new[] { "z1.default" }, ConnectorSetup.ConnectedProfileNames(zenBrowser, localAppData, appData, ffFolder));

            var mullvadEntry = Assert.Single(ConnectorSetup.Catalog, e => e.Id == "mullvad");
            var mullvadBrowser = ConnectorSetup.ToConnectorBrowser(mullvadEntry, @"C:\mullvadbrowser.exe");
            Assert.Empty(ConnectorSetup.ConnectedProfileNames(mullvadBrowser, localAppData, appData, ffFolder));

            var dynamicBrowser = ConnectorSetup.CreateDynamicBrowser(@"C:\Custom\my-chrom.exe");
            Assert.Empty(ConnectorSetup.ConnectedProfileNames(dynamicBrowser, localAppData, appData, ffFolder));
        }

        private static string? FindChromeExePath()
        {
            var candidates = new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Google", "Chrome", "Application", "chrome.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Google", "Chrome", "Application", "chrome.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Google", "Chrome", "Application", "chrome.exe"),
            };
            return candidates.FirstOrDefault(File.Exists);
        }

        private sealed class ChromeExeFactAttribute : FactAttribute
        {
            public ChromeExeFactAttribute()
            {
                if (FindChromeExePath() is null)
                {
                    Skip = "chrome.exe not found on this machine";
                }
            }
        }

        [ChromeExeFact]
        public void BrowserIcon_ExtractsHighResolutionBitmapFromChromeExeWhenPresent()
        {
            var chromeExe = FindChromeExePath();
            Assert.NotNull(chromeExe);

            var icon = ConnectorSetup.BrowserIcon(chromeExe);
            var bitmap = Assert.IsAssignableFrom<BitmapSource>(icon);
            _output.WriteLine($"chrome.exe icon extracted: {bitmap.PixelWidth}x{bitmap.PixelHeight} from {chromeExe}");
            Assert.True(bitmap.PixelWidth >= 128, $"Expected PixelWidth >= 128 for chrome.exe, got {bitmap.PixelWidth}");
            Assert.True(bitmap.PixelHeight >= 128, $"Expected PixelHeight >= 128 for chrome.exe, got {bitmap.PixelHeight}");
            Assert.Same(icon, ConnectorSetup.BrowserIcon(chromeExe));
        }

        private static string? FindDibOnlySystemExePath()
        {
            var system32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
            if (string.IsNullOrWhiteSpace(system32))
                return null;

            var candidates = new[]
            {
                Path.Combine(system32, "certutil.exe"),
                Path.Combine(system32, "cliconfg.exe"),
                Path.Combine(system32, "cmdl32.exe"),
            };
            return candidates.FirstOrDefault(File.Exists);
        }

        private sealed class DibSystemExeFactAttribute : FactAttribute
        {
            public DibSystemExeFactAttribute()
            {
                if (FindDibOnlySystemExePath() is null)
                {
                    Skip = "DIB-only system exe not found on this machine";
                }
            }
        }

        [DibSystemExeFact]
        public void BrowserIcon_ExtractsBitmapFromDibOnlySystemExeWhenPresent()
        {
            var exePath = FindDibOnlySystemExePath();
            Assert.NotNull(exePath);

            var icon = ConnectorSetup.BrowserIcon(exePath);
            var bitmap = Assert.IsAssignableFrom<BitmapSource>(icon);
            _output.WriteLine($"DIB-only exe icon extracted: {bitmap.PixelWidth}x{bitmap.PixelHeight} from {exePath}");
            Assert.True(bitmap.PixelWidth >= 16, $"Expected PixelWidth >= 16, got {bitmap.PixelWidth}");
            Assert.True(bitmap.PixelHeight >= 16, $"Expected PixelHeight >= 16, got {bitmap.PixelHeight}");
            Assert.Same(icon, ConnectorSetup.BrowserIcon(exePath));
        }

        private static string? FindNoPeIconSystemExePath()
        {
            var system32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
            if (string.IsNullOrWhiteSpace(system32))
                return null;

            var candidate = Path.Combine(system32, "agentactivationruntimestarter.exe");
            return File.Exists(candidate) ? candidate : null;
        }

        private sealed class NoPeIconSystemExeFactAttribute : FactAttribute
        {
            public NoPeIconSystemExeFactAttribute()
            {
                if (FindNoPeIconSystemExePath() is null)
                {
                    Skip = "No-PE-icon system exe not found on this machine";
                }
            }
        }

        [NoPeIconSystemExeFact]
        public void BrowserIcon_ExtractsShellFallbackBitmapFromExeWithoutPeIconWhenPresent()
        {
            var exePath = FindNoPeIconSystemExePath();
            Assert.NotNull(exePath);

            var icon = ConnectorSetup.BrowserIcon(exePath);
            var bitmap = Assert.IsAssignableFrom<BitmapSource>(icon);
            _output.WriteLine($"Shell fallback exe icon extracted: {bitmap.PixelWidth}x{bitmap.PixelHeight} from {exePath}");
            Assert.True(bitmap.PixelWidth > 0, $"Expected PixelWidth > 0, got {bitmap.PixelWidth}");
            Assert.True(bitmap.PixelHeight > 0, $"Expected PixelHeight > 0, got {bitmap.PixelHeight}");
            Assert.Same(icon, ConnectorSetup.BrowserIcon(exePath));
        }

        [Fact]
        public void BrowserIcon_ReturnsNullForEmptyOrMissingPath()
        {
            Assert.Null(ConnectorSetup.BrowserIcon(null));
            Assert.Null(ConnectorSetup.BrowserIcon(string.Empty));
            Assert.Null(ConnectorSetup.BrowserIcon(Path.Combine(_root, "missing-browser.exe")));
        }

        [Fact]
        public void ExtractEnabledUnpackedProfileIds_EnforcesStatePathStoreAndMalformedGuards()
        {
            var stableFolder = Path.Combine(_root, "connector", "chromium");
            var otherFolder = Path.Combine(_root, "other", "extension");
            var extId = InstallerOps.DefaultExtensionId();
            var edgeId = InstallerOps.ParseExtensionIdFromOrigin(Gannet.Core.Networking.NativeMessagingHost.DefaultEdgeOrigin);

            // Enabled + canonical equal path (different case, forward slashes, trailing separator, dot segment).
            var normalizedVariant = (Path.Combine(_root, "connector", "sub", "..", "chromium") + "/")
                .Replace('\\', '/')
                .ToUpperInvariant();
            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(new Dictionary<string, object>
            {
                [extId] = new { state = 1, from_webstore = false, path = normalizedVariant },
                ["unrelatedid"] = new { state = 1, path = stableFolder }
            })))
            {
                var matched = InstallerOps.ExtractEnabledUnpackedProfileIds(
                    doc.RootElement,
                    new[] { extId },
                    stableFolder);
                Assert.Equal(new[] { extId }, matched);
            }

            // Disabled (state == 0) -> no match.
            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(new Dictionary<string, object>
            {
                [extId] = new { state = 0, from_webstore = false, path = stableFolder }
            })))
            {
                Assert.Empty(InstallerOps.ExtractEnabledUnpackedProfileIds(doc.RootElement, new[] { extId }, stableFolder));
            }

            // Enabled + other path -> no match.
            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(new Dictionary<string, object>
            {
                [extId] = new { state = 1, from_webstore = false, path = otherFolder }
            })))
            {
                Assert.Empty(InstallerOps.ExtractEnabledUnpackedProfileIds(doc.RootElement, new[] { extId }, stableFolder));
            }

            // Store entry (from_webstore == true, state == 1) -> match; state == 0 -> no match.
            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(new Dictionary<string, object>
            {
                [edgeId] = new { state = 1, from_webstore = true, path = edgeId + "\\1.0.0_0" },
                [extId] = new { state = 0, from_webstore = true, path = extId + "\\1.0.0_0" }
            })))
            {
                var matched = InstallerOps.ExtractEnabledUnpackedProfileIds(
                    doc.RootElement,
                    new[] { edgeId, extId },
                    stableFolder);
                Assert.Equal(new[] { edgeId }, matched);
            }

            // Missing id -> no match.
            using (var doc = JsonDocument.Parse("{}"))
            {
                Assert.Empty(InstallerOps.ExtractEnabledUnpackedProfileIds(doc.RootElement, new[] { extId }, stableFolder));
            }

            // Malformed shapes: settings not object, entry not object, state as string, path as number -> no match, no throw.
            using (var notObjectDoc = JsonDocument.Parse("[]"))
            {
                Assert.Empty(InstallerOps.ExtractEnabledUnpackedProfileIds(notObjectDoc.RootElement, new[] { extId }, stableFolder));
            }
            using (var badEntryDoc = JsonDocument.Parse(JsonSerializer.Serialize(new Dictionary<string, object>
            {
                [extId] = "not-an-object"
            })))
            {
                Assert.Empty(InstallerOps.ExtractEnabledUnpackedProfileIds(badEntryDoc.RootElement, new[] { extId }, stableFolder));
            }
            using (var badTypesDoc = JsonDocument.Parse(JsonSerializer.Serialize(new Dictionary<string, object>
            {
                [extId] = new { state = "1", from_webstore = "true", path = 42 }
            })))
            {
                Assert.Empty(InstallerOps.ExtractEnabledUnpackedProfileIds(badTypesDoc.RootElement, new[] { extId }, stableFolder));
            }
        }

        [Fact]
        public void HasUnpackedExtensionEvidence_ReadsPrefsSafelyAndHandlesMalformedOrMissing()
        {
            var stableFolder = Path.Combine(_root, "stable-connector");
            var profileDir = Path.Combine(_root, "Profile");
            Directory.CreateDirectory(profileDir);
            var extId = InstallerOps.DefaultExtensionId();

            Assert.False(InstallerOps.HasUnpackedExtensionEvidence(profileDir, "Preferences", new[] { extId }, stableFolder));

            // Enabled unpacked entry in Preferences -> true.
            File.WriteAllText(
                Path.Combine(profileDir, "Preferences"),
                JsonSerializer.Serialize(new
                {
                    profile = new { name = "User", email = "ignore@example.com" },
                    extensions = new
                    {
                        settings = new Dictionary<string, object>
                        {
                            [extId] = new { state = 1, from_webstore = false, path = stableFolder }
                        }
                    }
                }));
            Assert.True(InstallerOps.HasUnpackedExtensionEvidence(profileDir, "Preferences", new[] { extId }, stableFolder));

            // Disabled in Preferences -> false.
            File.WriteAllText(
                Path.Combine(profileDir, "Preferences"),
                JsonSerializer.Serialize(new
                {
                    extensions = new
                    {
                        settings = new Dictionary<string, object>
                        {
                            [extId] = new { state = 0, from_webstore = false, path = stableFolder }
                        }
                    }
                }));
            Assert.False(InstallerOps.HasUnpackedExtensionEvidence(profileDir, "Preferences", new[] { extId }, stableFolder));

            // Other path in Preferences -> false.
            File.WriteAllText(
                Path.Combine(profileDir, "Preferences"),
                JsonSerializer.Serialize(new
                {
                    extensions = new
                    {
                        settings = new Dictionary<string, object>
                        {
                            [extId] = new { state = 1, from_webstore = false, path = Path.Combine(_root, "elsewhere") }
                        }
                    }
                }));
            Assert.False(InstallerOps.HasUnpackedExtensionEvidence(profileDir, "Preferences", new[] { extId }, stableFolder));

            // Malformed JSON -> false, no throw.
            File.WriteAllText(Path.Combine(profileDir, "Preferences"), "{ truncated json");
            Assert.False(InstallerOps.HasUnpackedExtensionEvidence(profileDir, "Preferences", new[] { extId }, stableFolder));

            // Missing extensions.settings subtree -> false, no throw.
            File.WriteAllText(Path.Combine(profileDir, "Preferences"), "{\"extensions\":{}}");
            Assert.False(InstallerOps.HasUnpackedExtensionEvidence(profileDir, "Preferences", new[] { extId }, stableFolder));
        }

        [Fact]
        public void ConnectedProfileNames_DetectsUnpackedPrefsAcrossChromiumBrowsersAndDeduplicates()
        {
            var localAppData = Path.Combine(_root, "LocalAppData");
            var appData = Path.Combine(_root, "AppData");
            var connectorRoot = Path.Combine(_root, "connector-root");
            var chromiumFolder = Path.Combine(connectorRoot, "chromium");
            Directory.CreateDirectory(chromiumFolder);
            File.WriteAllText(Path.Combine(chromiumFolder, "manifest.json"), "{\"version\":\"2.0.5\"}");

            var extId = InstallerOps.DefaultExtensionId();
            var chromeUserData = Path.Combine(localAppData, "Google", "Chrome", "User Data");
            var defaultProfile = Path.Combine(chromeUserData, "Default");
            var secureProfile = Path.Combine(chromeUserData, "Profile 1");
            var disabledProfile = Path.Combine(chromeUserData, "Profile 2");
            var otherPathProfile = Path.Combine(chromeUserData, "Profile 3");
            var storeOnlyProfile = Path.Combine(chromeUserData, "Profile 4");
            Directory.CreateDirectory(defaultProfile);
            Directory.CreateDirectory(secureProfile);
            Directory.CreateDirectory(disabledProfile);
            Directory.CreateDirectory(otherPathProfile);
            Directory.CreateDirectory(storeOnlyProfile);

            // Default: enabled unpacked in Preferences AND store folder (must dedupe to single "Default").
            Directory.CreateDirectory(Path.Combine(defaultProfile, "Extensions", extId));
            File.WriteAllText(
                Path.Combine(defaultProfile, "Preferences"),
                JsonSerializer.Serialize(new
                {
                    extensions = new
                    {
                        settings = new Dictionary<string, object>
                        {
                            [extId] = new { state = 1, from_webstore = false, path = chromiumFolder + "\\" }
                        }
                    }
                }));

            // Profile 1: enabled unpacked in Secure Preferences only.
            File.WriteAllText(
                Path.Combine(secureProfile, "Secure Preferences"),
                JsonSerializer.Serialize(new
                {
                    extensions = new
                    {
                        settings = new Dictionary<string, object>
                        {
                            [extId] = new { state = 1, from_webstore = false, path = chromiumFolder }
                        }
                    }
                }));

            // Profile 2: disabled unpacked entry -> not connected.
            File.WriteAllText(
                Path.Combine(disabledProfile, "Preferences"),
                JsonSerializer.Serialize(new
                {
                    extensions = new
                    {
                        settings = new Dictionary<string, object>
                        {
                            [extId] = new { state = 0, from_webstore = false, path = chromiumFolder }
                        }
                    }
                }));

            // Profile 3: enabled unpacked pointing elsewhere -> not connected.
            File.WriteAllText(
                Path.Combine(otherPathProfile, "Preferences"),
                JsonSerializer.Serialize(new
                {
                    extensions = new
                    {
                        settings = new Dictionary<string, object>
                        {
                            [extId] = new { state = 1, from_webstore = false, path = Path.Combine(_root, "other-dev-ext") }
                        }
                    }
                }));

            // Profile 4: from_webstore store entry with state 1 even when Extensions/{id} folder is missing.
            File.WriteAllText(
                Path.Combine(storeOnlyProfile, "Preferences"),
                JsonSerializer.Serialize(new
                {
                    extensions = new
                    {
                        settings = new Dictionary<string, object>
                        {
                            [extId] = new { state = 1, from_webstore = true, path = extId + "\\2.0.5_0" }
                        }
                    }
                }));

            var chromeProfiles = InstallerOps.ConnectedProfileNames(
                "chrome",
                localAppData,
                appData,
                chromiumConnectorFolder: chromiumFolder);
            Assert.Equal(new[] { "Default", "Profile 1", "Profile 4" }, chromeProfiles);

            // Brave & Edge via ConnectorSetup.ConnectedProfileNames (uses GANNET_CONNECTOR_ROOT).
            var braveDefault = Path.Combine(localAppData, "BraveSoftware", "Brave-Browser", "User Data", "Default");
            Directory.CreateDirectory(braveDefault);
            File.WriteAllText(
                Path.Combine(braveDefault, "Preferences"),
                JsonSerializer.Serialize(new
                {
                    extensions = new
                    {
                        settings = new Dictionary<string, object>
                        {
                            [extId] = new { state = 1, from_webstore = false, path = chromiumFolder }
                        }
                    }
                }));

            var edgeDefault = Path.Combine(localAppData, "Microsoft", "Edge", "User Data", "Default");
            Directory.CreateDirectory(edgeDefault);
            File.WriteAllText(
                Path.Combine(edgeDefault, "Preferences"),
                JsonSerializer.Serialize(new
                {
                    extensions = new
                    {
                        settings = new Dictionary<string, object>
                        {
                            [extId] = new { state = 1, from_webstore = false, path = chromiumFolder }
                        }
                    }
                }));

            var priorEnv = Environment.GetEnvironmentVariable("GANNET_CONNECTOR_ROOT");
            try
            {
                Environment.SetEnvironmentVariable("GANNET_CONNECTOR_ROOT", connectorRoot);

                var braveEntry = Assert.Single(ConnectorSetup.Catalog, e => e.Id == "brave");
                var braveBrowser = ConnectorSetup.ToConnectorBrowser(braveEntry, @"C:\brave.exe");
                Assert.Equal(new[] { "Default" }, ConnectorSetup.ConnectedProfileNames(braveBrowser, localAppData, appData));

                var edgeEntry = Assert.Single(ConnectorSetup.Catalog, e => e.Id == "edge");
                var edgeBrowser = ConnectorSetup.ToConnectorBrowser(edgeEntry, @"C:\msedge.exe");
                Assert.Equal(new[] { "Default" }, ConnectorSetup.ConnectedProfileNames(edgeBrowser, localAppData, appData));

                Assert.Equal(
                    "2.0.5",
                    InstallerOps.ReadUnpackedLoadedExtensionVersion(
                        new[] { Path.Combine(localAppData, "BraveSoftware", "Brave-Browser", "User Data") },
                        new[] { extId }));

                // Store-only profile (from_webstore: true) must NOT read unpacked folder manifest version.
                var storeOnlyRoot = Path.Combine(_root, "StoreOnlyBrowser", "User Data");
                var storeOnlySubProfile = Path.Combine(storeOnlyRoot, "Default");
                Directory.CreateDirectory(storeOnlySubProfile);
                File.WriteAllText(
                    Path.Combine(storeOnlySubProfile, "Preferences"),
                    JsonSerializer.Serialize(new
                    {
                        extensions = new
                        {
                            settings = new Dictionary<string, object>
                            {
                                [extId] = new { state = 1, from_webstore = true, path = extId + "\\2.0.5_0" }
                            }
                        }
                    }));
                Assert.Null(
                    InstallerOps.ReadUnpackedLoadedExtensionVersion(
                        new[] { storeOnlyRoot },
                        new[] { extId }));
            }
            finally
            {
                Environment.SetEnvironmentVariable("GANNET_CONNECTOR_ROOT", priorEnv);
            }
        }

        [Fact]
        public void ExtensionIdFromManifestKey_DerivesProductionIdAndRejectsMalformed()
        {
            var prodKey = ReadProductionManifestKey();
            Assert.Equal("haeddpbbkachpmpefgcpcpifedljcicm", InstallerOps.ExtensionIdFromManifestKey(prodKey));
            Assert.Equal("haeddpbbkachpmpefgcpcpifedljcicm", InstallerOps.ExtensionIdFromManifestKey("  " + prodKey + " \r\n"));

            Assert.Null(InstallerOps.ExtensionIdFromManifestKey(null));
            Assert.Null(InstallerOps.ExtensionIdFromManifestKey(string.Empty));
            Assert.Null(InstallerOps.ExtensionIdFromManifestKey("   "));
            Assert.Null(InstallerOps.ExtensionIdFromManifestKey("not-valid-base64!!!"));
            Assert.Null(InstallerOps.ExtensionIdFromManifestKey("===="));
        }

        [Fact]
        public void ExtractEnabledUnpackedProfileIds_AcceptsAbsentStateAndKeyMatchedFolder_RejectsDisabledAndMismatch()
        {
            var stableFolder = Path.Combine(_root, "connector", "chromium");
            var repoLikeFolder = Path.Combine(_root, "repo", "extension");
            var differentKeyFolder = Path.Combine(_root, "other", "different-key-ext");
            var noKeyFolder = Path.Combine(_root, "other", "no-key-ext");
            var noManifestFolder = Path.Combine(_root, "other", "no-manifest-ext");
            var malformedManifestFolder = Path.Combine(_root, "other", "malformed-manifest-ext");

            Directory.CreateDirectory(repoLikeFolder);
            Directory.CreateDirectory(differentKeyFolder);
            Directory.CreateDirectory(noKeyFolder);
            Directory.CreateDirectory(noManifestFolder);
            Directory.CreateDirectory(malformedManifestFolder);

            var prodKey = ReadProductionManifestKey();
            var extId = InstallerOps.DefaultExtensionId();
            Assert.Equal("haeddpbbkachpmpefgcpcpifedljcicm", extId);

            // Repo-like folder with production key (and tolerant JSON trailing comma) -> matches extId.
            File.WriteAllText(
                Path.Combine(repoLikeFolder, "manifest.json"),
                $"{{\"manifest_version\":3,\"version\":\"1.4.2\",\"key\":\"{prodKey}\",}}");

            // Different valid base64 DER-like key -> derives a different extension id.
            var otherKey = Convert.ToBase64String(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 });
            File.WriteAllText(
                Path.Combine(differentKeyFolder, "manifest.json"),
                JsonSerializer.Serialize(new { manifest_version = 3, version = "9.9.9", key = otherKey }));

            // Folder without key field.
            File.WriteAllText(
                Path.Combine(noKeyFolder, "manifest.json"),
                JsonSerializer.Serialize(new { manifest_version = 3, version = "1.0.0" }));

            // Folder with malformed manifest.json.
            File.WriteAllText(Path.Combine(malformedManifestFolder, "manifest.json"), "{ broken json");

            // 1. Absent state + stable path -> evidence.
            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(new Dictionary<string, object>
            {
                [extId] = new { from_webstore = false, path = stableFolder }
            })))
            {
                Assert.Equal(new[] { extId }, InstallerOps.ExtractEnabledUnpackedProfileIds(doc.RootElement, new[] { extId }, stableFolder));
            }

            // 2. Absent state + repo-like folder with matching key manifest -> evidence.
            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(new Dictionary<string, object>
            {
                [extId] = new { from_webstore = false, path = repoLikeFolder }
            })))
            {
                Assert.Equal(new[] { extId }, InstallerOps.ExtractEnabledUnpackedProfileIds(doc.RootElement, new[] { extId }, stableFolder));
            }

            // 3. State == 1 + repo-like folder with matching key manifest -> evidence.
            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(new Dictionary<string, object>
            {
                [extId] = new { state = 1, from_webstore = false, path = repoLikeFolder }
            })))
            {
                Assert.Equal(new[] { extId }, InstallerOps.ExtractEnabledUnpackedProfileIds(doc.RootElement, new[] { extId }, stableFolder));
            }

            // 4. State == 0 -> no evidence (even for stable path or key-matched folder).
            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(new Dictionary<string, object>
            {
                [extId] = new { state = 0, from_webstore = false, path = repoLikeFolder }
            })))
            {
                Assert.Empty(InstallerOps.ExtractEnabledUnpackedProfileIds(doc.RootElement, new[] { extId }, stableFolder));
            }

            // 5. Non-1 / non-integer states (2, 1.5, "1", null) -> no evidence.
            foreach (var badStateJson in new[]
            {
                $"{{\"{extId}\":{{\"state\":2,\"from_webstore\":false,\"path\":{JsonSerializer.Serialize(stableFolder)}}}}}",
                $"{{\"{extId}\":{{\"state\":1.5,\"from_webstore\":false,\"path\":{JsonSerializer.Serialize(stableFolder)}}}}}",
                $"{{\"{extId}\":{{\"state\":\"1\",\"from_webstore\":false,\"path\":{JsonSerializer.Serialize(repoLikeFolder)}}}}}",
                $"{{\"{extId}\":{{\"state\":null,\"from_webstore\":false,\"path\":{JsonSerializer.Serialize(repoLikeFolder)}}}}}"
            })
            {
                using var doc = JsonDocument.Parse(badStateJson);
                Assert.Empty(InstallerOps.ExtractEnabledUnpackedProfileIds(doc.RootElement, new[] { extId }, stableFolder));
            }

            // 6. Other folder with different key -> no evidence.
            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(new Dictionary<string, object>
            {
                [extId] = new { from_webstore = false, path = differentKeyFolder }
            })))
            {
                Assert.Empty(InstallerOps.ExtractEnabledUnpackedProfileIds(doc.RootElement, new[] { extId }, stableFolder));
            }

            // 7. Other folder without key -> no evidence.
            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(new Dictionary<string, object>
            {
                [extId] = new { from_webstore = false, path = noKeyFolder }
            })))
            {
                Assert.Empty(InstallerOps.ExtractEnabledUnpackedProfileIds(doc.RootElement, new[] { extId }, stableFolder));
            }

            // 8. Other folder without manifest.json -> no evidence.
            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(new Dictionary<string, object>
            {
                [extId] = new { from_webstore = false, path = noManifestFolder }
            })))
            {
                Assert.Empty(InstallerOps.ExtractEnabledUnpackedProfileIds(doc.RootElement, new[] { extId }, stableFolder));
            }

            // 9. Malformed manifest.json -> no evidence, no throw.
            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(new Dictionary<string, object>
            {
                [extId] = new { from_webstore = false, path = malformedManifestFolder }
            })))
            {
                Assert.Empty(InstallerOps.ExtractEnabledUnpackedProfileIds(doc.RootElement, new[] { extId }, stableFolder));
            }
        }

        [Fact]
        public void ConnectedProfileNames_AndReadUnpackedLoadedExtensionVersion_AcceptRedactedSecurePrefsAndKeyMatchedSourceFolder()
        {
            var localAppData = Path.Combine(_root, "LocalAppData");
            var appData = Path.Combine(_root, "AppData");
            var stableFolder = Path.Combine(_root, "connector", "chromium");
            var repoSourceFolder = Path.Combine(_root, "repo-src", "extension");
            var badKeyFolder = Path.Combine(_root, "other-ext");

            Directory.CreateDirectory(stableFolder);
            Directory.CreateDirectory(repoSourceFolder);
            Directory.CreateDirectory(badKeyFolder);

            var prodKey = ReadProductionManifestKey();
            var extId = InstallerOps.DefaultExtensionId();

            File.WriteAllText(
                Path.Combine(stableFolder, "manifest.json"),
                JsonSerializer.Serialize(new { manifest_version = 3, version = "2.0.5" }));
            File.WriteAllText(
                Path.Combine(repoSourceFolder, "manifest.json"),
                JsonSerializer.Serialize(new { manifest_version = 3, version = "1.0.9", key = prodKey }));
            File.WriteAllText(
                Path.Combine(badKeyFolder, "manifest.json"),
                JsonSerializer.Serialize(new { manifest_version = 3, version = "9.9.9", key = Convert.ToBase64String(new byte[] { 7, 8, 9 }) }));

            // Chrome Default: Secure Preferences with absent state and stable folder path.
            var chromeDefault = Path.Combine(localAppData, "Google", "Chrome", "User Data", "Default");
            Directory.CreateDirectory(chromeDefault);
            File.WriteAllText(
                Path.Combine(chromeDefault, "Secure Preferences"),
                JsonSerializer.Serialize(new
                {
                    extensions = new
                    {
                        settings = new Dictionary<string, object>
                        {
                            [extId] = new { from_webstore = false, path = stableFolder }
                        }
                    }
                }));

            // Brave Default: Secure Preferences with absent state and repo source folder (matching key).
            var braveUserData = Path.Combine(localAppData, "BraveSoftware", "Brave-Browser", "User Data");
            var braveDefault = Path.Combine(braveUserData, "Default");
            var braveDisabled = Path.Combine(braveUserData, "Profile 1");
            var braveWrongKey = Path.Combine(braveUserData, "Profile 2");
            Directory.CreateDirectory(braveDefault);
            Directory.CreateDirectory(braveDisabled);
            Directory.CreateDirectory(braveWrongKey);

            File.WriteAllText(
                Path.Combine(braveDefault, "Secure Preferences"),
                JsonSerializer.Serialize(new
                {
                    extensions = new
                    {
                        settings = new Dictionary<string, object>
                        {
                            [extId] = new { from_webstore = false, path = repoSourceFolder }
                        }
                    }
                }));
            File.WriteAllText(
                Path.Combine(braveDisabled, "Secure Preferences"),
                JsonSerializer.Serialize(new
                {
                    extensions = new
                    {
                        settings = new Dictionary<string, object>
                        {
                            [extId] = new { state = 0, from_webstore = false, path = repoSourceFolder }
                        }
                    }
                }));
            File.WriteAllText(
                Path.Combine(braveWrongKey, "Secure Preferences"),
                JsonSerializer.Serialize(new
                {
                    extensions = new
                    {
                        settings = new Dictionary<string, object>
                        {
                            [extId] = new { from_webstore = false, path = badKeyFolder }
                        }
                    }
                }));

            Assert.Equal(
                new[] { "Default" },
                InstallerOps.ConnectedProfileNames("chrome", localAppData, appData, chromiumConnectorFolder: stableFolder));
            Assert.Equal(
                new[] { "Default" },
                InstallerOps.ConnectedProfileNames("brave", localAppData, appData, chromiumConnectorFolder: stableFolder));

            // ReadUnpackedLoadedExtensionVersion must read the matched entry folder's manifest version (1.0.9 for Brave repo folder, 2.0.5 for Chrome stable folder).
            Assert.Equal(
                "2.0.5",
                InstallerOps.ReadUnpackedLoadedExtensionVersion(
                    new[] { Path.Combine(localAppData, "Google", "Chrome", "User Data") },
                    new[] { extId },
                    stableFolder));
            Assert.Equal(
                "1.0.9",
                InstallerOps.ReadUnpackedLoadedExtensionVersion(
                    new[] { braveUserData },
                    new[] { extId },
                    stableFolder));

            // Disabled or wrong-key only -> null version for the same expected extId.
            var rejectedOnlyRoot = Path.Combine(localAppData, "RejectedOnlyBrowser", "User Data");
            var rejectedDisabled = Path.Combine(rejectedOnlyRoot, "Profile 1");
            var rejectedWrongKey = Path.Combine(rejectedOnlyRoot, "Profile 2");
            Directory.CreateDirectory(rejectedDisabled);
            Directory.CreateDirectory(rejectedWrongKey);
            File.WriteAllText(
                Path.Combine(rejectedDisabled, "Secure Preferences"),
                JsonSerializer.Serialize(new
                {
                    extensions = new
                    {
                        settings = new Dictionary<string, object>
                        {
                            [extId] = new { state = 0, from_webstore = false, path = repoSourceFolder }
                        }
                    }
                }));
            File.WriteAllText(
                Path.Combine(rejectedWrongKey, "Secure Preferences"),
                JsonSerializer.Serialize(new
                {
                    extensions = new
                    {
                        settings = new Dictionary<string, object>
                        {
                            [extId] = new { from_webstore = false, path = badKeyFolder }
                        }
                    }
                }));
            Assert.Null(
                InstallerOps.ReadUnpackedLoadedExtensionVersion(
                    new[] { rejectedOnlyRoot },
                    new[] { extId },
                    stableFolder));
        }
    }
}
#nullable restore
