#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows.Input;
using System.Xml.Linq;
using Gannet.Core.Networking;

namespace Gannet.Installer.Tests
{
    public sealed class BrowserListReworkTests : IDisposable
    {
        private static readonly XNamespace XamlNs = "http://schemas.microsoft.com/winfx/2006/xaml";
        private readonly string _root;

        public BrowserListReworkTests()
        {
            _root = Path.Combine(Path.GetTempPath(), "gannet-browser-list-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        public void Dispose()
        {
            try { Directory.Delete(_root, recursive: true); } catch { }
        }

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Gannet.sln")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate Gannet.sln from " + AppContext.BaseDirectory);
        }

        private static string MainWindowXamlPath() =>
            Path.Combine(FindRepoRoot(), "src", "Gannet.Installer", "MainWindow.xaml");

        private static string MainWindowCodePath() =>
            Path.Combine(FindRepoRoot(), "src", "Gannet.Installer", "MainWindow.xaml.cs");

        private static ConnectorSetup.ConnectorBrowser MakeBrowser(string id, string name, bool chromium = true, string? nmKeyPath = null)
            => new(
                id,
                name,
                $@"C:\Browsers\{id}.exe",
                chromium ? "chrome://extensions/" : "about:debugging#/runtime/this-firefox",
                chromium,
                nmKeyPath,
                Family: chromium ? ConnectorSetup.BrowserFamily.Chromium : ConnectorSetup.BrowserFamily.Firefox);

        [Fact]
        public void DisplayPriority_OrdersFailedUpdateReadyNotConnectedConnected()
        {
            Assert.Equal(0, MainWindow.DisplayPriority(InstallerOps.BrowserRowState.Failed));
            Assert.Equal(1, MainWindow.DisplayPriority(InstallerOps.BrowserRowState.UpdateReady));
            Assert.Equal(2, MainWindow.DisplayPriority(InstallerOps.BrowserRowState.NotConnected));
            Assert.Equal(3, MainWindow.DisplayPriority(InstallerOps.BrowserRowState.Connected));
        }

        [Fact]
        public void SortBrowsersForDisplay_OrdersGroupsDefaultFirstAlphabeticalStableWithoutMutating()
        {
            var input = new[]
            {
                MakeBrowser("vivaldi", "Vivaldi"),
                MakeBrowser("chrome", "Google Chrome"),
                MakeBrowser("opera", "Opera"),
                MakeBrowser("brave", "Brave"),
                MakeBrowser("edge", "Microsoft Edge"),
                MakeBrowser("firefox", "Mozilla Firefox", chromium: false),
                MakeBrowser("waterfox", "Waterfox", chromium: false),
                MakeBrowser("zen", "Zen Browser", chromium: false),
                MakeBrowser("floorp", "Floorp", chromium: false)
            };
            var snapshot = input.ToArray();

            var states = new Dictionary<string, InstallerOps.BrowserRowState>(StringComparer.OrdinalIgnoreCase)
            {
                ["vivaldi"] = InstallerOps.BrowserRowState.Connected,
                ["chrome"] = InstallerOps.BrowserRowState.Connected,
                ["opera"] = InstallerOps.BrowserRowState.NotConnected,
                ["brave"] = InstallerOps.BrowserRowState.NotConnected,
                ["edge"] = InstallerOps.BrowserRowState.UpdateReady,
                ["firefox"] = InstallerOps.BrowserRowState.Failed,
                ["waterfox"] = InstallerOps.BrowserRowState.Failed,
                ["zen"] = InstallerOps.BrowserRowState.Connected,
                ["floorp"] = InstallerOps.BrowserRowState.NotConnected
            };

            // Default browser is "opera" (NotConnected) and another test with "zen" (Connected).
            var sorted = MainWindow.SortBrowsersForDisplay(input, id => states[id], defaultBrowserId: "opera");
            Assert.Equal(snapshot, input);
            Assert.Equal(
                new[] { "firefox", "waterfox", "edge", "opera", "brave", "floorp", "chrome", "vivaldi", "zen" },
                sorted.Select(b => b.Id).ToArray());

            var sortedWithDefaultConnected = MainWindow.SortBrowsersForDisplay(input, id => states[id], defaultBrowserId: "zen");
            Assert.Equal(
                new[] { "firefox", "waterfox", "edge", "brave", "floorp", "opera", "zen", "chrome", "vivaldi" },
                sortedWithDefaultConnected.Select(b => b.Id).ToArray());

            // Stability check when two distinct entries share identical priority, non-default rank, and name.
            var dupA = new ConnectorSetup.ConnectorBrowser("dup-a", "Same Name", @"C:\a.exe", "chrome://extensions/", true);
            var dupB = new ConnectorSetup.ConnectorBrowser("dup-b", "Same Name", @"C:\b.exe", "chrome://extensions/", true);
            var stable = MainWindow.SortBrowsersForDisplay(
                new[] { dupA, dupB },
                _ => InstallerOps.BrowserRowState.NotConnected,
                defaultBrowserId: null);
            Assert.Equal(new[] { "dup-a", "dup-b" }, stable.Select(b => b.Id).ToArray());

            Assert.Empty(MainWindow.SortBrowsersForDisplay(
                Array.Empty<ConnectorSetup.ConnectorBrowser>(),
                _ => InstallerOps.BrowserRowState.Connected,
                null));
        }

        [Fact]
        public void OrderWithFreeze_PreservesPositionsDropsMissingAndAppendsNew()
        {
            var initial = MainWindow.OrderWithFreeze(null, new[] { "firefox", "edge", "chrome" });
            Assert.Equal(new[] { "firefox", "edge", "chrome" }, initial);

            // Even if sortedIds changes order after firefox becomes Connected, frozen order is kept.
            var frozen = MainWindow.OrderWithFreeze(
                new[] { "firefox", "edge", "chrome" },
                new[] { "edge", "chrome", "firefox" });
            Assert.Equal(new[] { "firefox", "edge", "chrome" }, frozen);

            // Removed id is dropped; brand-new ids are appended at the end in sorted order.
            var withNewAndDropped = MainWindow.OrderWithFreeze(
                new[] { "firefox", "edge", "chrome" },
                new[] { "brave", "chrome", "firefox", "zen" });
            Assert.Equal(new[] { "firefox", "chrome", "brave", "zen" }, withNewAndDropped);

            Assert.Empty(MainWindow.OrderWithFreeze(new[] { "chrome" }, Array.Empty<string>()));
        }

        [Fact]
        public void FormatConnectedCount_FormatsCounts()
        {
            Assert.Equal("0 of 0 connected", MainWindow.FormatConnectedCount(0, 0));
            Assert.Equal("1 of 3 connected", MainWindow.FormatConnectedCount(1, 3));
            Assert.Equal("3 of 9 connected", MainWindow.FormatConnectedCount(3, 9));
        }

        [Fact]
        public void ComputeMoreBelowCount_HandlesFiveOrFewerAndScrollOffsets()
        {
            Assert.Equal(0, MainWindow.ComputeMoreBelowCount(0, 0, 184, 0));
            Assert.Equal(0, MainWindow.ComputeMoreBelowCount(5, 0, 184, 184));

            // 9 rows -> 9*36 + 8*1 = 332 extent, 184 viewport (5 visible rows).
            Assert.Equal(4, MainWindow.ComputeMoreBelowCount(9, 0, 184, 332));
            Assert.Equal(3, MainWindow.ComputeMoreBelowCount(9, 37, 184, 332));
            Assert.Equal(0, MainWindow.ComputeMoreBelowCount(9, 148, 184, 332));

            // Unmeasured viewport fallback for >5 rows.
            Assert.Equal(4, MainWindow.ComputeMoreBelowCount(9, 0, 0, 0));
        }

        [Fact]
        public void RailBrowserStepFor_ReturnsDoneOrAttentionWithCount()
        {
            Assert.Equal((MainWindow.RailStepState.Done, 0), MainWindow.RailBrowserStepFor(Array.Empty<InstallerOps.BrowserRowState>()));
            Assert.Equal((MainWindow.RailStepState.Done, 0), MainWindow.RailBrowserStepFor(new[]
            {
                InstallerOps.BrowserRowState.Connected,
                InstallerOps.BrowserRowState.NotConnected
            }));
            Assert.Equal((MainWindow.RailStepState.Attention, 1), MainWindow.RailBrowserStepFor(new[]
            {
                InstallerOps.BrowserRowState.Connected,
                InstallerOps.BrowserRowState.Failed,
                InstallerOps.BrowserRowState.NotConnected
            }));
            Assert.Equal((MainWindow.RailStepState.Attention, 2), MainWindow.RailBrowserStepFor(new[]
            {
                InstallerOps.BrowserRowState.Failed,
                InstallerOps.BrowserRowState.UpdateReady,
                InstallerOps.BrowserRowState.Connected
            }));

            Assert.Equal("1 needs attention", MainWindow.FormatRailAttentionSublabel(1));
            Assert.Equal("2 need attention", MainWindow.FormatRailAttentionSublabel(2));
        }

        [Theory]
        [InlineData("Signed Firefox add-on not found.", "firefox", "Signed Firefox add-on is missing.", "Reconnect to use the temporary add-on instead.")]
        [InlineData("missing .xpi payload", "firefox", "Signed Firefox add-on is missing.", "Reconnect to use the temporary add-on instead.")]
        [InlineData("Connector dir does not exist", "chrome", "Connector folder is missing.", "Reinstall Gannet to restore the connector files.")]
        [InlineData("Target folder missing", "edge", "Connector folder is missing.", "Reinstall Gannet to restore the connector files.")]
        [InlineData("Access is denied while writing registry", "chrome", "Windows denied the registration change.", "Try again, or connect manually from browser settings.")]
        [InlineData("Registry permission error", "firefox", "Windows denied the registration change.", "Try again, or connect manually from browser settings.")]
        [InlineData("unexpected failure", "brave", "Registration did not complete.", "Try again.")]
        [InlineData(null, "chrome", "Registration did not complete.", "Try again.")]
        public void DescribeBrowserFailure_MapsKnownCategoriesAndFormatClipboardExcludesRaw(
            string? rawError,
            string browserId,
            string expectedReason,
            string expectedFix)
        {
            var (reason, fix) = MainWindow.DescribeBrowserFailure(rawError, browserId);
            Assert.Equal(expectedReason, reason);
            Assert.Equal(expectedFix, fix);

            var clipboard = MainWindow.FormatFailureClipboardText("Mozilla Firefox", reason, fix);
            Assert.Equal($"Mozilla Firefox failed: {expectedReason} Fix: {expectedFix}", clipboard);
            if (!string.IsNullOrWhiteSpace(rawError))
            {
                Assert.DoesNotContain(rawError, clipboard, StringComparison.Ordinal);
            }
        }

        [Theory]
        [InlineData("Connected", true, "Connecting")]
        [InlineData("NotConnected", true, "Connecting")]
        [InlineData("UpdateReady", true, "Connecting")]
        [InlineData("Failed", true, "Connecting")]
        [InlineData("Connected", false, "Connected")]
        [InlineData("NotConnected", false, "NotConnected")]
        [InlineData("UpdateReady", false, "UpdateReady")]
        [InlineData("Failed", false, "Failed")]
        public void DisplayRowState_AppliesConnectingPrecedence(
            string underlying,
            bool isConnecting,
            string expected)
        {
            Assert.Equal(
                Enum.Parse<MainWindow.BrowserRowDisplayState>(expected),
                MainWindow.DisplayRowState(
                    Enum.Parse<InstallerOps.BrowserRowState>(underlying),
                    isConnecting));
        }

        [Theory]
        [InlineData("ChromeHTML", "chrome")]
        [InlineData("ChromeBHTML", "chrome-beta")]
        [InlineData("ChromeSSHTML", "chrome-canary")]
        [InlineData("MSEdgeHTM", "edge")]
        [InlineData("FirefoxURL-308046B0AF4A39CB", "firefox")]
        [InlineData("BraveHTML", "brave")]
        [InlineData("VivaldiHTM.ABCDEF", "vivaldi")]
        [InlineData("OperaStable", "opera")]
        [InlineData("OperaGXStable", "opera-gx")]
        [InlineData("OperaAirStable", "opera-air")]
        [InlineData("WaterfoxURL-12345", "waterfox")]
        [InlineData("ZenURL-99999", "zen")]
        [InlineData(null, null)]
        [InlineData("", null)]
        [InlineData("SomeUnknownProgId", null)]
        public void MapProgIdToBrowserId_MapsKnownAndUnknownProgIds(string? progId, string? expectedId)
        {
            Assert.Equal(expectedId, ConnectorSetup.MapProgIdToBrowserId(progId));
        }

        [Fact]
        public void MapProgIdToBrowserId_UsesCommandExeFallbackForUnknownProgId()
        {
            var resolved = ConnectorSetup.MapProgIdToBrowserId(
                "CustomBrowserAssoc.1",
                _ => "\"C:\\Program Files\\Floorp\\floorp.exe\" -osint -url \"%1\"");
            Assert.Equal("floorp", resolved);

            var unquoted = ConnectorSetup.MapProgIdToBrowserId(
                "CustomBrowserAssoc.2",
                _ => @"C:\Program Files\BraveSoftware\Brave-Browser\Application\brave.exe %1");
            Assert.Equal("brave", unquoted);

            var unknownExe = ConnectorSetup.MapProgIdToBrowserId(
                "CustomBrowserAssoc.3",
                _ => "\"C:\\Tools\\notabrowser.exe\" \"%1\"");
            Assert.Null(unknownExe);
        }

        [Fact]
        public void GetNmTargetsForRemoval_MirrorsVerifyBrowserNmKeySelection()
        {
            var firefox = MakeBrowser("firefox", "Mozilla Firefox", chromium: false, nmKeyPath: InstallerOps.FirefoxNmKey);
            var ffTargets = MainWindow.GetNmTargetsForRemoval(firefox, (_, _) => true);
            Assert.Single(ffTargets);
            Assert.Equal(InstallerOps.FirefoxNmKey, ffTargets[0].KeyPath);

            var edge = MakeBrowser("edge", "Microsoft Edge", chromium: true, nmKeyPath: InstallerOps.EdgeNmKey);
            var edgeTargets = MainWindow.GetNmTargetsForRemoval(edge, (k, _) => k == InstallerOps.ChromeNmKey);
            Assert.Single(edgeTargets);
            Assert.Equal(InstallerOps.EdgeNmKey, edgeTargets[0].KeyPath);

            var braveVendor = ConnectorSetup.BuildNmKeyPath(@"BraveSoftware\Brave-Browser");
            var brave = MakeBrowser("brave", "Brave", chromium: true, nmKeyPath: braveVendor);
            var braveOwnVerified = MainWindow.GetNmTargetsForRemoval(brave, (k, _) => k == braveVendor);
            Assert.Single(braveOwnVerified);
            Assert.Equal(braveVendor, braveOwnVerified[0].KeyPath);

            var braveFallbackVerified = MainWindow.GetNmTargetsForRemoval(brave, (k, _) => k == InstallerOps.ChromeNmKey);
            Assert.Equal(2, braveFallbackVerified.Count);
            Assert.Contains(braveFallbackVerified, t => t.KeyPath == braveVendor);
            Assert.Contains(braveFallbackVerified, t => t.KeyPath == InstallerOps.ChromeNmKey);
        }

        [Fact]
        public void RemoveOriginIdsFromSignalFile_FiltersTargetedOriginsAndDeletesWhenEmpty()
        {
            var path = Path.Combine(_root, "extension-connections.json");
            File.WriteAllText(path, JsonSerializer.Serialize(new[]
            {
                new { originId = "ext-a", version = "1.0.0", utc = "2026-12-12T10:00:00Z" },
                new { originId = "ext-b", version = "1.0.1", utc = "2026-12-12T10:01:00Z" }
            }));

            MainWindow.RemoveOriginIdsFromSignalFile(path, new[] { "ext-a" });
            Assert.True(File.Exists(path));
            Assert.Null(InstallerOps.GetLastHandshake("ext-a", path));
            Assert.NotNull(InstallerOps.GetLastHandshake("ext-b", path));

            MainWindow.RemoveOriginIdsFromSignalFile(path, new[] { "ext-b" });
            Assert.False(File.Exists(path));
        }

        [Fact]
        public void KeyboardAndAutomationHelpers_HandleNavigationRowTextAndEnterGuard()
        {
            Assert.Equal(-1, MainWindow.NextFocusedRowIndex(-1, Key.Down, 0));
            Assert.Equal(0, MainWindow.NextFocusedRowIndex(-1, Key.Down, 3));
            Assert.Equal(1, MainWindow.NextFocusedRowIndex(0, Key.Down, 3));
            Assert.Equal(2, MainWindow.NextFocusedRowIndex(2, Key.Down, 3));
            Assert.Equal(1, MainWindow.NextFocusedRowIndex(2, Key.Up, 3));
            Assert.Equal(0, MainWindow.NextFocusedRowIndex(0, Key.Up, 3));

            Assert.Equal(
                "Microsoft Edge, Default browser, Connected, More options button",
                MainWindow.FormatBrowserRowAutomationName("Microsoft Edge", true, "Connected", "More options"));
            Assert.Equal(
                "Mozilla Firefox, Failed, Retry button",
                MainWindow.FormatBrowserRowAutomationName("Mozilla Firefox", false, "Failed", "Retry"));

            Assert.Equal(
                MainWindow.FooterKeyAction.None,
                MainWindow.KeyActionFor(MainWindow.SetupPageKind.Success, Key.Enter, false, false, focusIsBrowserList: true));
            Assert.Equal(
                MainWindow.FooterKeyAction.Close,
                MainWindow.KeyActionFor(MainWindow.SetupPageKind.Success, Key.Escape, false, false, focusIsBrowserList: true));
        }

        [Fact]
        public void SourceContracts_ReworkElementsPresentLegacyMoreAbsentAndRestartNoKill()
        {
            var xamlText = File.ReadAllText(MainWindowXamlPath());
            var codeText = File.ReadAllText(MainWindowCodePath());
            var doc = XDocument.Parse(xamlText);

            var named = doc.Descendants()
                .Where(e => e.Attribute(XamlNs + "Name") is not null)
                .Select(e => (string)e.Attribute(XamlNs + "Name")!)
                .ToHashSet(StringComparer.Ordinal);

            foreach (var absent in new[] { "BrowserMoreButton", "BrowserRowsViewport", "BrowserRowsScroll" })
            {
                Assert.DoesNotContain(absent, named);
                Assert.DoesNotContain(absent, xamlText, StringComparison.Ordinal);
                Assert.DoesNotContain(absent, codeText, StringComparison.Ordinal);
            }

            foreach (var present in new[]
            {
                "BrowserCard",
                "BrowserListScroll",
                "BrowserConnectedCountText",
                "BrowserFailurePopup",
                "BrowserRestartPopup",
                "RailBrowserSublabel",
                "BrowserStatusAnnouncer"
            })
            {
                Assert.Contains(present, named);
            }

            Assert.Contains("CloseMainWindow()", codeText, StringComparison.Ordinal);
            Assert.DoesNotContain(".Kill(", codeText, StringComparison.Ordinal);
            Assert.DoesNotContain("Stop-Process", codeText, StringComparison.Ordinal);

            var seedIdx = codeText.IndexOf("private void SeedDiagBrowsers(", StringComparison.Ordinal);
            Assert.True(seedIdx >= 0);
            var threeIdx = codeText.IndexOf("case \"three\":", seedIdx, StringComparison.Ordinal);
            var manyIdx = codeText.IndexOf("case \"many\":", seedIdx, StringComparison.Ordinal);
            var nineIdx = codeText.IndexOf("case \"nine\":", seedIdx, StringComparison.Ordinal);
            var defaultIdx = codeText.IndexOf("default:", seedIdx, StringComparison.Ordinal);
            Assert.True(threeIdx > seedIdx && manyIdx > threeIdx && nineIdx > manyIdx && defaultIdx > nineIdx);

            var threeSection = codeText.Substring(threeIdx, manyIdx - threeIdx);
            Assert.Contains("Signed Firefox add-on not found.", threeSection, StringComparison.Ordinal);
            Assert.Contains("_diagBrowserStates[\"firefox\"] = InstallerOps.BrowserRowState.Failed", threeSection, StringComparison.Ordinal);
            Assert.Contains("_diagBrowserStates[\"edge\"] = InstallerOps.BrowserRowState.UpdateReady", threeSection, StringComparison.Ordinal);
            Assert.Contains("_diagBrowserStates[\"chrome\"] = InstallerOps.BrowserRowState.Connected", threeSection, StringComparison.Ordinal);

            var nineSection = codeText.Substring(nineIdx, defaultIdx - nineIdx);
            foreach (var id in new[] { "chrome", "edge", "brave", "firefox", "opera", "vivaldi", "waterfox", "zen", "floorp" })
            {
                Assert.Contains($"MakeDiagBrowser(\"{id}\")", nineSection, StringComparison.Ordinal);
            }
        }

        [Fact]
        public void ComputePopupHorizontalOffset_ClampsRightOverflowAndRespectsLeftEdge()
        {
            // Fits within screen working area: offset stays unchanged.
            Assert.Equal(0d, MainWindow.ComputePopupHorizontalOffset(200d, 300d, 1000d, 0d));
            Assert.Equal(25d, MainWindow.ComputePopupHorizontalOffset(200d, 300d, 1000d, 25d));

            // Right-edge overflow (e.g. 1366px @ 200% DPI -> 683 DIPs): shifts left to screenRight - 8.
            Assert.Equal(-245d, MainWindow.ComputePopupHorizontalOffset(600d, 320d, 683d, 0d));

            // Tiny screen where both edges cannot fit: left-edge >= screenLeft + 8 wins.
            Assert.Equal(-142d, MainWindow.ComputePopupHorizontalOffset(150d, 320d, 250d, 0d));

            // Multi-monitor non-zero left edge.
            Assert.Equal(-108d, MainWindow.ComputePopupHorizontalOffset(1200d, 200d, 1300d, 0d, screenLeftX: 1000d));
            Assert.Equal(-192d, MainWindow.ComputePopupHorizontalOffset(1200d, 320d, 1280d, 0d, screenLeftX: 1000d));
        }

        [Fact]
        public void SourceContracts_ScrollViewerAutomationIdsPopupsAndStatusTooltips()
        {
            var xamlText = File.ReadAllText(MainWindowXamlPath());
            var codeText = File.ReadAllText(MainWindowCodePath());
            var doc = XDocument.Parse(xamlText);

            var namedElements = doc.Descendants()
                .Where(e => e.Attribute(XamlNs + "Name") is not null)
                .GroupBy(e => (string)e.Attribute(XamlNs + "Name")!)
                .ToDictionary(g => g.Key, g => g.First());

            static string? GetAutomationId(XElement element) =>
                (string?)element.Attributes().FirstOrDefault(a => a.Name.LocalName == "AutomationProperties.AutomationId");

            Assert.Equal("BrowserListScroll", GetAutomationId(namedElements["BrowserListScroll"]));
            Assert.Equal("ConnectorListScroll", GetAutomationId(namedElements["ConnectorListScroll"]));

            Assert.Equal("OnBrowserPopupOpened", (string?)namedElements["BrowserFailurePopup"].Attribute("Opened"));
            Assert.Equal("OnBrowserPopupOpened", (string?)namedElements["BrowserRestartPopup"].Attribute("Opened"));
            Assert.Contains("ComputePopupHorizontalOffset(", codeText, StringComparison.Ordinal);

            var createRowStart = codeText.IndexOf("private BrowserRowEntry CreateBrowserRow(", StringComparison.Ordinal);
            Assert.True(createRowStart >= 0);
            var createRowEnd = codeText.IndexOf("private void ShowFailurePopover(", createRowStart, StringComparison.Ordinal);
            Assert.True(createRowEnd > createRowStart);
            var createRowBody = codeText.Substring(createRowStart, createRowEnd - createRowStart);

            Assert.Contains("ToolTip = waitText", createRowBody, StringComparison.Ordinal);
            Assert.Contains("labelBlock.ToolTip = srStatusText;", createRowBody, StringComparison.Ordinal);
            Assert.Contains("ToolTip = stateLabel", createRowBody, StringComparison.Ordinal);
        }

        [Fact]
        public void FitStatusText_ReturnsFullWhenWithinBudgetFallbackOnOverflowAndHandlesBoundaries()
        {
            static double CharMeasure(string s) => s.Length * 6.0;

            // Fits within available width -> full text returned.
            Assert.Equal(
                "Connected · Work",
                MainWindow.FitStatusText("Connected · Work", "Connected", 120.0, CharMeasure));

            // Exact-fit boundary (16 chars * 6 = 96.0) -> full text returned.
            Assert.Equal(
                "Connected · Work",
                MainWindow.FitStatusText("Connected · Work", "Connected", 96.0, CharMeasure));

            // Overflow by even a fraction (96.0 > 95.5) -> fallback returned without ellipsis.
            Assert.Equal(
                "Connected",
                MainWindow.FitStatusText("Connected · Work", "Connected", 95.5, CharMeasure));

            // Empty fallback passthrough when overflowing.
            Assert.Equal(
                string.Empty,
                MainWindow.FitStatusText("Connected · Default", string.Empty, 60.0, CharMeasure));
        }

        [Fact]
        public void SourceContracts_StatusColumnUsesFitStatusTextAndPlainWaitingWithoutEllipsis()
        {
            var codeText = File.ReadAllText(MainWindowCodePath());

            var createRowStart = codeText.IndexOf("private BrowserRowEntry CreateBrowserRow(", StringComparison.Ordinal);
            Assert.True(createRowStart >= 0);
            var createRowEnd = codeText.IndexOf("private void ShowFailurePopover(", createRowStart, StringComparison.Ordinal);
            Assert.True(createRowEnd > createRowStart);
            var createRowBody = codeText.Substring(createRowStart, createRowEnd - createRowStart);

            // Name column still uses CharacterEllipsis + full-name ToolTip.
            var statusPanelStart = createRowBody.IndexOf("var statusPanel = new StackPanel", StringComparison.Ordinal);
            Assert.True(statusPanelStart > 0);
            var nameSection = createRowBody.Substring(0, statusPanelStart);
            Assert.Contains("TextTrimming = TextTrimming.CharacterEllipsis", nameSection, StringComparison.Ordinal);
            Assert.Contains("ToolTip = browser.Name", nameSection, StringComparison.Ordinal);

            // Status column must never apply CharacterEllipsis or assign waitText directly to visible Text.
            var statusPanelEnd = createRowBody.IndexOf("Grid.SetColumn(statusPanel, 3);", statusPanelStart, StringComparison.Ordinal);
            Assert.True(statusPanelEnd > statusPanelStart);
            var statusSection = createRowBody.Substring(statusPanelStart, statusPanelEnd - statusPanelStart);

            Assert.DoesNotContain("CharacterEllipsis", statusSection, StringComparison.Ordinal);
            Assert.DoesNotContain("TextTrimming", statusSection, StringComparison.Ordinal);

            var connectingStart = statusSection.IndexOf("if (displayState == BrowserRowDisplayState.Connecting)", StringComparison.Ordinal);
            var connectedStart = statusSection.IndexOf("else if (displayState == BrowserRowDisplayState.Connected)", connectingStart, StringComparison.Ordinal);
            Assert.True(connectingStart >= 0 && connectedStart > connectingStart);
            var connectingSection = statusSection.Substring(connectingStart, connectedStart - connectingStart);

            var textAssignments = System.Text.RegularExpressions.Regex.Matches(connectingSection, @"\bText\s*=");
            Assert.Single(textAssignments);
            Assert.Contains("Text = \"Waiting\"", connectingSection, StringComparison.Ordinal);
            Assert.Contains("ToolTip = waitText", connectingSection, StringComparison.Ordinal);
            Assert.Contains("srStatusText = waitText", connectingSection, StringComparison.Ordinal);

            var connectedSection = statusSection.Substring(connectedStart);
            Assert.Contains("FitStatusText(", connectedSection, StringComparison.Ordinal);
            Assert.Contains("labelBlock.ToolTip = srStatusText;", connectedSection, StringComparison.Ordinal);
        }
    }
}
