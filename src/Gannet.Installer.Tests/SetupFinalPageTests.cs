#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Input;
using System.Xml.Linq;
using Gannet.Core.Updates;

namespace Gannet.Installer.Tests
{
    public sealed class SetupFinalPageTests : IDisposable
    {
        private static readonly XNamespace WpfNs = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        private static readonly XNamespace XamlNs = "http://schemas.microsoft.com/winfx/2006/xaml";

        private readonly string _root;

        public SetupFinalPageTests()
        {
            _root = Path.Combine(Path.GetTempPath(), "gannet-setup-final-tests-" + Guid.NewGuid().ToString("N"));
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

        [Fact]
        public void OutcomeTexts_ReturnsExpectedTitlesAndSubtitles()
        {
            Assert.Equal(
                ("Gannet 1.0.6 is installed", string.Empty),
                MainWindow.OutcomeTexts(MainWindow.SetupOutcome.Fresh, "1.0.6", null));

            Assert.Equal(
                ("Gannet is updated to 1.0.6", "Updated from 1.0.4. Your settings were kept."),
                MainWindow.OutcomeTexts(MainWindow.SetupOutcome.Update, "1.0.6", "1.0.4"));

            Assert.Equal(
                ("Gannet is updated to 1.0.6", "Updated from 1.0.5. Your settings were kept."),
                MainWindow.OutcomeTexts(MainWindow.SetupOutcome.Update, "1.0.6", null));

            Assert.Equal(
                ("Gannet is repaired", string.Empty),
                MainWindow.OutcomeTexts(MainWindow.SetupOutcome.Repair, "1.0.6", "1.0.6"));
        }

        [Fact]
        public void OutcomeFor_MapsPreAndTargetVersions()
        {
            var target = new SemanticVersion(1, 0, 6);
            var older = new SemanticVersion(1, 0, 5);
            var equal = new SemanticVersion(1, 0, 6);
            var newer = new SemanticVersion(1, 0, 7);

            Assert.Equal(MainWindow.SetupOutcome.Fresh, MainWindow.OutcomeFor(null, target));
            Assert.Equal(MainWindow.SetupOutcome.Update, MainWindow.OutcomeFor(older, target));
            Assert.Equal(MainWindow.SetupOutcome.Repair, MainWindow.OutcomeFor(equal, target));
            Assert.Equal(MainWindow.SetupOutcome.Repair, MainWindow.OutcomeFor(newer, target));
        }

        [Theory]
        [InlineData("Connected", "StoreInstall", "None")]
        [InlineData("Connected", "UnpackedGuided", "None")]
        [InlineData("Connected", "SignedXpi", "None")]
        [InlineData("Connected", "TemporaryAddon", "None")]
        [InlineData("NotConnected", "StoreInstall", "Connect")]
        [InlineData("NotConnected", "UnpackedGuided", "Connect")]
        [InlineData("NotConnected", "SignedXpi", "Connect")]
        [InlineData("NotConnected", "TemporaryAddon", "Connect")]
        [InlineData("UpdateReady", "StoreInstall", "RestartBrowser")]
        [InlineData("UpdateReady", "UnpackedGuided", "RestartBrowser")]
        [InlineData("UpdateReady", "SignedXpi", "RestartBrowser")]
        [InlineData("UpdateReady", "TemporaryAddon", "RestartBrowser")]
        [InlineData("Failed", "StoreInstall", "Retry")]
        [InlineData("Failed", "UnpackedGuided", "Retry")]
        [InlineData("Failed", "SignedXpi", "Retry")]
        [InlineData("Failed", "TemporaryAddon", "Retry")]
        public void RowActionFor_MapsAllStatesAndStrategies(
            string rowState,
            string strategy,
            string expectedAction)
        {
            Assert.Equal(
                Enum.Parse<MainWindow.BrowserRowAction>(expectedAction),
                MainWindow.RowActionFor(
                    Enum.Parse<InstallerOps.BrowserRowState>(rowState),
                    Enum.Parse<InstallerOps.ConnectorStrategy>(strategy)));
        }

        [Theory]
        [InlineData("Success", Key.Enter, false, false, "Primary")]
        [InlineData("Error", Key.Enter, false, false, "Primary")]
        [InlineData("Restart", Key.Enter, false, false, "Primary")]
        [InlineData("Success", Key.Escape, false, false, "Close")]
        [InlineData("Error", Key.Escape, false, false, "Close")]
        [InlineData("Restart", Key.Escape, false, false, "Close")]
        [InlineData("Success", Key.Escape, true, false, "Close")]
        [InlineData("Success", Key.Enter, true, false, "None")]
        [InlineData("Error", Key.Enter, true, false, "None")]
        [InlineData("Restart", Key.Enter, true, false, "None")]
        [InlineData("Success", Key.Enter, false, true, "None")]
        [InlineData("Error", Key.Enter, false, true, "None")]
        [InlineData("Restart", Key.Enter, false, true, "None")]
        [InlineData("Success", Key.Space, false, false, "None")]
        [InlineData("Ready", Key.Enter, false, false, "None")]
        [InlineData("Ready", Key.Escape, false, false, "None")]
        [InlineData("Working", Key.Enter, false, false, "None")]
        [InlineData("Working", Key.Escape, false, false, "None")]
        [InlineData("Connector", Key.Escape, false, false, "Back")]
        [InlineData("Connector", Key.Escape, true, false, "Back")]
        [InlineData("Connector", Key.Escape, false, true, "Back")]
        [InlineData("Connector", Key.Enter, false, false, "None")]
        [InlineData("Connector", Key.Enter, true, false, "None")]
        [InlineData("Connector", Key.Space, false, false, "None")]
        public void KeyActionFor_RespectsPageAndFocusGuards(
            string page,
            Key key,
            bool focusIsButtonOrToggle,
            bool focusIsEditableText,
            string expected)
        {
            Assert.Equal(
                Enum.Parse<MainWindow.FooterKeyAction>(expected),
                MainWindow.KeyActionFor(
                    Enum.Parse<MainWindow.SetupPageKind>(page),
                    key,
                    focusIsButtonOrToggle,
                    focusIsEditableText));
        }

        [Fact]
        public void DetailsExpansionState_DefaultsFalseAndPersistsChanges()
        {
            var state = new MainWindow.DetailsExpansionState();
            Assert.False(state.IsExpanded);

            state.SetExpanded(true);
            Assert.True(state.IsExpanded);

            state.SetExpanded(false);
            Assert.False(state.IsExpanded);
        }

        [Fact]
        public void AutoStartHelpers_FollowPrecedenceAndMergeExistingSettingsOnly()
        {
            var missingSettings = Path.Combine(_root, "missing", "settings.json");
            Assert.True(InstallerOps.ReadInitialAutoStart(missingSettings, () => true));
            Assert.False(InstallerOps.ReadInitialAutoStart(missingSettings, () => false));
            Assert.False(InstallerOps.TryUpdateSettingsAutoStart(missingSettings, true));
            Assert.False(File.Exists(missingSettings));

            var settingsPath = Path.Combine(_root, "settings.json");
            File.WriteAllText(settingsPath, "{\"Language\":\"en\",\"AutoStartWithWindows\":false,\"MaxConnections\":8}");

            Assert.False(InstallerOps.ReadInitialAutoStart(settingsPath, () => true));
            Assert.True(InstallerOps.TryUpdateSettingsAutoStart(settingsPath, true));
            Assert.True(InstallerOps.ReadInitialAutoStart(settingsPath, () => false));

            using var doc = JsonDocument.Parse(File.ReadAllText(settingsPath));
            Assert.Equal("en", doc.RootElement.GetProperty("Language").GetString());
            Assert.Equal(8, doc.RootElement.GetProperty("MaxConnections").GetInt32());
            Assert.True(doc.RootElement.GetProperty("AutoStartWithWindows").GetBoolean());
        }

        [Fact]
        public void MainWindowXamlAndCode_SatisfyR2FinalPageContracts()
        {
            var xamlText = File.ReadAllText(MainWindowXamlPath());
            var codeText = File.ReadAllText(MainWindowCodePath());
            var doc = XDocument.Parse(xamlText);

            var namedElements = doc.Descendants()
                .Where(e => e.Attribute(XamlNs + "Name") is not null)
                .GroupBy(e => (string)e.Attribute(XamlNs + "Name")!)
                .ToDictionary(g => g.Key, g => g.First());

            Assert.False(namedElements.ContainsKey("SecondaryResultButton"));
            Assert.False(namedElements.ContainsKey("ResultGlyph"));
            Assert.DoesNotContain("SecondaryResultButton", xamlText, StringComparison.Ordinal);
            Assert.DoesNotContain("SecondaryResultButton", codeText, StringComparison.Ordinal);
            Assert.DoesNotContain("ResultGlyph", xamlText, StringComparison.Ordinal);
            Assert.DoesNotContain("ResultGlyph", codeText, StringComparison.Ordinal);

            Assert.True(namedElements.TryGetValue("ResultBadge", out var badge));
            Assert.Equal("40", (string?)badge.Attribute("Width"));
            Assert.Equal("40", (string?)badge.Attribute("Height"));
            Assert.True(namedElements.ContainsKey("ResultBadgeCircle"));
            Assert.True(namedElements.ContainsKey("ResultBadgeCheck"));
            Assert.True(namedElements.ContainsKey("ResultBadgeCross"));
            Assert.True(namedElements.ContainsKey("ResultBadgeExclaim"));
            Assert.True(namedElements.ContainsKey("ResultBadgeDot"));

            Assert.True(namedElements.ContainsKey("BrowserSection"));
            Assert.False(namedElements.ContainsKey("BrowserRowsScroll"));
            Assert.False(namedElements.ContainsKey("BrowserRowsViewport"));
            Assert.False(namedElements.ContainsKey("BrowserMoreButton"));
            Assert.DoesNotContain("BrowserRowsScroll", xamlText, StringComparison.Ordinal);
            Assert.DoesNotContain("BrowserRowsViewport", xamlText, StringComparison.Ordinal);
            Assert.DoesNotContain("BrowserMoreButton", xamlText, StringComparison.Ordinal);
            Assert.True(namedElements.TryGetValue("BrowserCard", out var browserCard));
            Assert.Equal("Border", browserCard.Name.LocalName);
            Assert.Equal("True", (string?)browserCard.Attribute("ClipToBounds"));
            Assert.True(namedElements.TryGetValue("BrowserListScroll", out var browserListScroll));
            Assert.Equal("ScrollViewer", browserListScroll.Name.LocalName);
            Assert.Equal("184", (string?)browserListScroll.Attribute("MaxHeight"));
            Assert.Equal("True", (string?)browserListScroll.Attribute("Focusable"));
            Assert.True(namedElements.ContainsKey("BrowserRowsStack"));
            Assert.True(namedElements.ContainsKey("BrowserListFade"));
            Assert.True(namedElements.ContainsKey("BrowserMoreBelowText"));
            Assert.True(namedElements.ContainsKey("BrowserConnectedCountText"));
            Assert.True(namedElements.ContainsKey("BrowserStatusAnnouncer"));
            Assert.True(namedElements.ContainsKey("BrowserFailurePopup"));
            Assert.True(namedElements.ContainsKey("BrowserRestartPopup"));
            Assert.True(namedElements.ContainsKey("RailBrowserSublabel"));
            Assert.True(namedElements.ContainsKey("BrowserNoneText"));
            Assert.True(namedElements.ContainsKey("AutoStartCheck"));
            Assert.True(namedElements.ContainsKey("WhatsNewButton"));
            Assert.True(namedElements.ContainsKey("CopyDetailsButton"));
            Assert.True(namedElements.ContainsKey("CopyLogButton"));
            Assert.True(namedElements.ContainsKey("OpenInstallFolderButton"));

            Assert.True(namedElements.ContainsKey("ConnectorPanel"));
            Assert.True(namedElements.ContainsKey("ConnectorTitle"));
            Assert.True(namedElements.ContainsKey("ConnectorStatusText"));
            Assert.True(namedElements.ContainsKey("ConnectorBackButton"));
            Assert.True(namedElements.ContainsKey("ConnectorBrowserIcon"));
            Assert.True(namedElements.ContainsKey("ConnectorSpinner"));
            Assert.True(namedElements.ContainsKey("ConnectorRetryButton"));
            Assert.True(namedElements.ContainsKey("ConnectorClipboardFallbackText"));
            Assert.True(namedElements.ContainsKey("ConnectorCopyFallbackButton"));
            Assert.True(namedElements.ContainsKey("ConnectorToastText"));
            Assert.True(namedElements.ContainsKey("ConnectorListCard"));
            Assert.True(namedElements.TryGetValue("ConnectorListScroll", out var connectorListScroll));
            Assert.Equal("184", (string?)connectorListScroll.Attribute("MaxHeight"));
            Assert.Equal("True", (string?)connectorListScroll.Attribute("Focusable"));
            Assert.True(namedElements.ContainsKey("ConnectorListRows"));
            Assert.True(namedElements.ContainsKey("ConnectorListFade"));
            Assert.True(namedElements.ContainsKey("ConnectorListMoreBelowText"));
            Assert.False(namedElements.ContainsKey("ConnectorListViewport"));
            Assert.False(namedElements.ContainsKey("ConnectorListMoreButton"));
            Assert.False(namedElements.ContainsKey("ConnectorListMoreChevron"));
            Assert.DoesNotContain("OnBrowserMoreClick", codeText, StringComparison.Ordinal);
            Assert.DoesNotContain("OnConnectorListMoreClick", codeText, StringComparison.Ordinal);
            Assert.DoesNotContain("ApplyTopMore", codeText, StringComparison.Ordinal);
            Assert.DoesNotContain("BrowserRowPriority", codeText, StringComparison.Ordinal);
            Assert.True(namedElements.ContainsKey("ConnectorAdvancedExpander"));
            Assert.True(namedElements.ContainsKey("RemoveConnectorButton"));

            var installerDir = Path.Combine(FindRepoRoot(), "src", "Gannet.Installer");
            Assert.False(File.Exists(Path.Combine(installerDir, "ConnectorSetupWindow.xaml")));
            Assert.False(File.Exists(Path.Combine(installerDir, "ConnectorSetupWindow.xaml.cs")));
            Assert.DoesNotContain("ConnectorSetupWindow", xamlText, StringComparison.Ordinal);
            Assert.DoesNotContain("ConnectorSetupWindow", codeText, StringComparison.Ordinal);
            Assert.DoesNotContain("NeedsExtension", xamlText, StringComparison.Ordinal);
            Assert.DoesNotContain("NeedsExtension", codeText, StringComparison.Ordinal);
            Assert.DoesNotContain("Get extension", xamlText, StringComparison.Ordinal);
            Assert.DoesNotContain("GetExtension", xamlText, StringComparison.Ordinal);

            Assert.True(namedElements.TryGetValue("StatusExpander", out var expander));
            Assert.Equal("Details", (string?)expander.Attribute("Header"));
            Assert.True(namedElements.TryGetValue("ResultPanel", out var resultPanel));
            Assert.Contains(expander, resultPanel.Descendants());

            Assert.True(namedElements.TryGetValue("ResultTitle", out var resultTitle));
            var liveSetting = resultTitle.Attributes()
                .FirstOrDefault(a => a.Name.LocalName == "AutomationProperties.LiveSetting");
            Assert.Equal("Polite", (string?)liveSetting);

            var scrollBarStyles = doc.Descendants(WpfNs + "Style")
                .Where(s => (string?)s.Attribute("TargetType") is "{x:Type ScrollBar}" or "ScrollBar")
                .ToList();
            Assert.True(
                scrollBarStyles.Any(s => (string?)s.Attribute(XamlNs + "Key") == "SetupScrollBarStyle") &&
                scrollBarStyles.Any(s => s.Attribute(XamlNs + "Key") is null && (string?)s.Attribute("BasedOn") == "{StaticResource SetupScrollBarStyle}"),
                "Expected SetupScrollBarStyle and an implicit ScrollBar style based on it in MainWindow.xaml.");
        }

        private static string ExtractMethodBody(string source, string signaturePrefix)
        {
            var sigIdx = source.IndexOf(signaturePrefix, StringComparison.Ordinal);
            Assert.True(sigIdx >= 0, $"Could not find method '{signaturePrefix}' in MainWindow.xaml.cs");

            var braceStart = source.IndexOf('{', sigIdx);
            Assert.True(braceStart >= 0, $"Could not find opening brace for '{signaturePrefix}'");

            var depth = 0;
            for (var i = braceStart; i < source.Length; i++)
            {
                if (source[i] == '{')
                {
                    depth++;
                }
                else if (source[i] == '}')
                {
                    depth--;
                    if (depth == 0)
                    {
                        return source.Substring(braceStart + 1, i - braceStart - 1);
                    }
                }
            }

            throw new InvalidOperationException($"Unbalanced braces in '{signaturePrefix}'");
        }

        [Fact]
        public void SeedDiagBrowsers_DefaultsToRealAndGatesFakeConnectedToExplicitModes()
        {
            var codeText = File.ReadAllText(MainWindowCodePath());
            var body = ExtractMethodBody(codeText, "private void SeedDiagBrowsers(");

            Assert.Contains("browsersArg ?? \"real\"", body, StringComparison.Ordinal);
            Assert.DoesNotContain("?? \"mixed\"", body, StringComparison.Ordinal);
            Assert.Contains("if (mode == \"none\")", body, StringComparison.Ordinal);
            Assert.Contains("_diagBrowsersReal = false;", body, StringComparison.Ordinal);

            var switchIdx = body.IndexOf("switch (mode)", StringComparison.Ordinal);
            Assert.True(switchIdx >= 0, "Expected switch (mode) in SeedDiagBrowsers");
            var switchBody = body.Substring(switchIdx);

            var labelMatches = Regex.Matches(
                switchBody,
                @"^\s*(?:case\s+""(?<label>[^""]+)""\s*:|(?<label>default)\s*:)",
                RegexOptions.Multiline);
            Assert.True(labelMatches.Count >= 6, "Expected explicit state cases plus default in SeedDiagBrowsers");

            var sections = Enumerable.Range(0, labelMatches.Count)
                .Select(i =>
                {
                    var label = labelMatches[i].Groups["label"].Value;
                    var start = labelMatches[i].Index;
                    var end = i + 1 < labelMatches.Count ? labelMatches[i + 1].Index : switchBody.Length;
                    return (Label: label, Text: switchBody.Substring(start, end - start));
                })
                .ToDictionary(x => x.Label, x => x.Text, StringComparer.Ordinal);

            Assert.Contains("connected", sections.Keys);
            Assert.Contains("update-ready", sections.Keys);
            Assert.Contains("not-connected", sections.Keys);
            Assert.Contains("failed", sections.Keys);
            Assert.Contains("mixed", sections.Keys);
            Assert.Contains("three", sections.Keys);
            Assert.Contains("many", sections.Keys);
            Assert.Contains("nine", sections.Keys);
            Assert.Contains("default", sections.Keys);

            Assert.Contains("_diagBrowsersReal = true;", sections["default"], StringComparison.Ordinal);
            Assert.Contains("_diagBrowsers = null;", sections["default"], StringComparison.Ordinal);
            Assert.DoesNotContain("_diagBrowserStates", sections["default"], StringComparison.Ordinal);

            Assert.Contains("BrowserRowState.UpdateReady", sections["update-ready"], StringComparison.Ordinal);

            foreach (var (label, sectionText) in sections)
            {
                if (label is "connected" or "mixed" or "three" or "many" or "nine")
                {
                    Assert.Contains("BrowserRowState.Connected", sectionText, StringComparison.Ordinal);
                }
                else
                {
                    Assert.DoesNotContain("BrowserRowState.Connected", sectionText, StringComparison.Ordinal);
                }
            }
        }

        [Fact]
        public void SeedDiagBrowsers_ManyModeSeedsSixBrowsersAndExpectedStates()
        {
            var codeText = File.ReadAllText(MainWindowCodePath());
            var body = ExtractMethodBody(codeText, "private void SeedDiagBrowsers(");
            var manyIdx = body.IndexOf("case \"many\":", StringComparison.Ordinal);
            Assert.True(manyIdx >= 0, "Expected case \"many\" in SeedDiagBrowsers");
            var defaultIdx = body.IndexOf("default:", manyIdx, StringComparison.Ordinal);
            Assert.True(defaultIdx > manyIdx);
            var manySection = body.Substring(manyIdx, defaultIdx - manyIdx);

            Assert.Contains("_diagBrowserStates[\"chrome\"] = InstallerOps.BrowserRowState.Connected;", manySection, StringComparison.Ordinal);
            Assert.Contains("_diagBrowserStates[\"edge\"] = InstallerOps.BrowserRowState.UpdateReady;", manySection, StringComparison.Ordinal);
            Assert.Contains("_diagBrowserStates[\"brave\"] = InstallerOps.BrowserRowState.NotConnected;", manySection, StringComparison.Ordinal);
            Assert.Contains("_diagBrowserStates[\"firefox\"] = InstallerOps.BrowserRowState.Failed;", manySection, StringComparison.Ordinal);
            Assert.Contains("_diagBrowserStates[\"opera\"] = InstallerOps.BrowserRowState.NotConnected;", manySection, StringComparison.Ordinal);
            Assert.Contains("_diagBrowserStates[\"vivaldi\"] = InstallerOps.BrowserRowState.Connected;", manySection, StringComparison.Ordinal);

            Assert.Contains("ConnectorSetup.DetectBrowsers()", body, StringComparison.Ordinal);
            Assert.Contains("string.Equals(", body, StringComparison.Ordinal);
            Assert.Contains("?.ExePath", body, StringComparison.Ordinal);
            Assert.Contains("?? string.Empty", body, StringComparison.Ordinal);

            Assert.Contains("\"chrome\", \"Google Chrome\", ResolveFakeExePath(\"chrome\")", manySection, StringComparison.Ordinal);
            Assert.Contains("\"edge\", \"Microsoft Edge\", ResolveFakeExePath(\"edge\")", manySection, StringComparison.Ordinal);
            Assert.Contains("\"brave\", \"Brave\", ResolveFakeExePath(\"brave\")", manySection, StringComparison.Ordinal);
            Assert.Contains("\"firefox\", \"Mozilla Firefox\", ResolveFakeExePath(\"firefox\"), \"about:debugging#/runtime/this-firefox\", false", manySection, StringComparison.Ordinal);
            Assert.Contains("\"opera\", \"Opera\", ResolveFakeExePath(\"opera\")", manySection, StringComparison.Ordinal);
            Assert.Contains("\"vivaldi\", \"Vivaldi\", ResolveFakeExePath(\"vivaldi\")", manySection, StringComparison.Ordinal);

            var postSwitch = body.Substring(defaultIdx);
            Assert.Contains("\"chrome\", \"Google Chrome\", ResolveFakeExePath(\"chrome\")", postSwitch, StringComparison.Ordinal);
            Assert.Contains("\"edge\", \"Microsoft Edge\", ResolveFakeExePath(\"edge\")", postSwitch, StringComparison.Ordinal);
            Assert.Contains("\"firefox\", \"Mozilla Firefox\", ResolveFakeExePath(\"firefox\")", postSwitch, StringComparison.Ordinal);
        }

        [Fact]
        public void BuildBrowserRows_UsesSortFreezeAndUpdatesRailAndCounts()
        {
            var codeText = File.ReadAllText(MainWindowCodePath());

            var buildBody = ExtractMethodBody(codeText, "private void BuildBrowserRows(");
            Assert.Contains("SortBrowsersForDisplay(", buildBody, StringComparison.Ordinal);
            Assert.Contains("OrderWithFreeze(", buildBody, StringComparison.Ordinal);
            Assert.Contains("FormatConnectedCount(", buildBody, StringComparison.Ordinal);
            Assert.Contains("GetDefaultBrowserId()", buildBody, StringComparison.Ordinal);
            Assert.Contains("RefreshRailSteps(", buildBody, StringComparison.Ordinal);
        }

        [Fact]
        public void BuildBrowserRows_AndBrowserActions_GateFakePathOnDiagBrowsersReal()
        {
            var codeText = File.ReadAllText(MainWindowCodePath());

            var buildBody = ExtractMethodBody(codeText, "private void BuildBrowserRows(");
            Assert.Contains("var useFake = _diagMode && !_diagBrowsersReal;", buildBody, StringComparison.Ordinal);
            Assert.Contains("useFake", buildBody, StringComparison.Ordinal);
            Assert.Contains("ConnectorSetup.DetectBrowsers()", buildBody, StringComparison.Ordinal);
            Assert.Contains("ProbeBrowserState(browser)", buildBody, StringComparison.Ordinal);
            Assert.Contains("InstallerOps.RowStateFor(", buildBody, StringComparison.Ordinal);
            Assert.DoesNotContain("if (_diagMode)", buildBody, StringComparison.Ordinal);

            var actionBody = ExtractMethodBody(codeText, "private void OnBrowserActionClick(");
            Assert.Contains("var useFake = _diagMode && !_diagBrowsersReal;", actionBody, StringComparison.Ordinal);
            Assert.Contains("if (useFake)", actionBody, StringComparison.Ordinal);
            Assert.DoesNotContain("if (_diagMode)", actionBody, StringComparison.Ordinal);

            var primaryBody = ExtractMethodBody(codeText, "private void OnPrimaryResultClick(");
            Assert.Contains("if (_diagMode)", primaryBody, StringComparison.Ordinal);

            var autoStartBody = ExtractMethodBody(codeText, "private void ApplyAutoStartIfChanged(");
            Assert.Contains("if (_diagMode)", autoStartBody, StringComparison.Ordinal);
        }

        [Fact]
        public void ProbeNmVerified_MapsBraveVivaldiOperaViaVendorKeysAndChromeFallback()
        {
            var codeText = File.ReadAllText(MainWindowCodePath());

            var probeBody = ExtractMethodBody(codeText, "private static bool ProbeNmVerified(");
            Assert.Contains("VerifyBrowserNmKey(browser, InstallerOps.VerifyNativeMessagingKey)", probeBody, StringComparison.Ordinal);

            var helperBody = ExtractMethodBody(codeText, "internal static bool VerifyBrowserNmKey(");
            Assert.Contains("verifyKey(vendorKey, InstallerOps.ManifestPath)", helperBody, StringComparison.Ordinal);
            Assert.Contains("verifyKey(InstallerOps.ChromeNmKey, InstallerOps.ManifestPath)", helperBody, StringComparison.Ordinal);

            var braveEntry = Assert.Single(ConnectorSetup.Catalog, e => e.Id == "brave");
            var vivaldiEntry = Assert.Single(ConnectorSetup.Catalog, e => e.Id == "vivaldi");
            var operaEntry = Assert.Single(ConnectorSetup.Catalog, e => e.Id == "opera");
            var edgeEntry = Assert.Single(ConnectorSetup.Catalog, e => e.Id == "edge");

            Assert.Equal(@"BraveSoftware\Brave-Browser", braveEntry.RegistryVendorPath);
            Assert.Equal("Vivaldi", vivaldiEntry.RegistryVendorPath);
            Assert.Equal("Opera Software", operaEntry.RegistryVendorPath);

            var braveBrowser = ConnectorSetup.ToConnectorBrowser(braveEntry, @"C:\brave.exe");
            Assert.True(MainWindow.VerifyBrowserNmKey(braveBrowser, (key, manifest) =>
                key == braveBrowser.NmKeyPath && manifest == InstallerOps.ManifestPath));
            Assert.True(MainWindow.VerifyBrowserNmKey(braveBrowser, (key, manifest) =>
                key == InstallerOps.ChromeNmKey && manifest == InstallerOps.ManifestPath));
            Assert.False(MainWindow.VerifyBrowserNmKey(braveBrowser, (_, _) => false));

            // Edge must not fall back to ChromeNmKey.
            var edgeBrowser = ConnectorSetup.ToConnectorBrowser(edgeEntry, @"C:\msedge.exe");
            Assert.False(MainWindow.VerifyBrowserNmKey(edgeBrowser, (key, _) => key == InstallerOps.ChromeNmKey));
            Assert.True(MainWindow.VerifyBrowserNmKey(edgeBrowser, (key, manifest) =>
                key == InstallerOps.EdgeNmKey && manifest == InstallerOps.ManifestPath));
        }

        [Fact]
        public void CreateBrowserRow_Uses20pxRowIcons()
        {
            var codeText = File.ReadAllText(MainWindowCodePath());
            var rowBody = ExtractMethodBody(codeText, "private BrowserRowEntry CreateBrowserRow(");
            Assert.Contains("Width = 20", rowBody, StringComparison.Ordinal);
            Assert.Contains("Height = 20", rowBody, StringComparison.Ordinal);
        }

        [Fact]
        public void CreateBrowserRow_ContainsLetterTileFallbackAnd20pxSizingForBothPaths()
        {
            var codeText = File.ReadAllText(MainWindowCodePath());
            var rowBody = ExtractMethodBody(codeText, "private BrowserRowEntry CreateBrowserRow(");

            Assert.Contains("new Image", rowBody, StringComparison.Ordinal);
            Assert.Contains("new Border", rowBody, StringComparison.Ordinal);
            Assert.Equal(2, CountOccurrences(rowBody, "Width = 20"));
            Assert.Equal(2, CountOccurrences(rowBody, "Height = 20"));
            Assert.Contains("CornerRadius = new CornerRadius(5)", rowBody, StringComparison.Ordinal);
            Assert.Contains("ResolveBrush(\"SetupCardBrush\"", rowBody, StringComparison.Ordinal);
            Assert.Contains("ResolveBrush(\"SetupSecondaryBorderBrush\"", rowBody, StringComparison.Ordinal);
            Assert.Contains("BorderThickness = new Thickness(1)", rowBody, StringComparison.Ordinal);
            Assert.Contains("ResolveBrush(\"SetupTextSecondaryBrush\"", rowBody, StringComparison.Ordinal);
            Assert.Contains("FontSize = 10,", rowBody, StringComparison.Ordinal);
            Assert.Contains("FontWeights.SemiBold", rowBody, StringComparison.Ordinal);
            Assert.Contains("char.IsLetterOrDigit", rowBody, StringComparison.Ordinal);
            Assert.Contains("char.ToUpperInvariant", rowBody, StringComparison.Ordinal);
            Assert.Contains("\"?\"", rowBody, StringComparison.Ordinal);
            Assert.Contains("AutomationProperties.SetName(iconElement, $\"{browser.Name} icon\")", rowBody, StringComparison.Ordinal);
            Assert.Contains("new GridLength(20)", rowBody, StringComparison.Ordinal);
            Assert.Contains("new GridLength(120)", rowBody, StringComparison.Ordinal);
            Assert.Contains("new GridLength(96)", rowBody, StringComparison.Ordinal);
        }

        private static int CountOccurrences(string text, string value)
        {
            var count = 0;
            var index = 0;
            while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += value.Length;
            }
            return count;
        }

        [Fact]
        public void BuildBrowserRows_ExemptsStoreInstallFromPayloadVersionComparison()
        {
            var codeText = File.ReadAllText(MainWindowCodePath());
            var buildBody = ExtractMethodBody(codeText, "private void BuildBrowserRows(");

            Assert.Contains("strategy == InstallerOps.ConnectorStrategy.StoreInstall", buildBody, StringComparison.Ordinal);
            Assert.Contains("? null", buildBody, StringComparison.Ordinal);
            Assert.Contains(": probe.PayloadVersion;", buildBody, StringComparison.Ordinal);
            Assert.Contains("payloadVersion,", buildBody, StringComparison.Ordinal);
            Assert.DoesNotContain("probe.PayloadVersion,", buildBody, StringComparison.Ordinal);
        }

        [Fact]
        public void MainWindowActivated_RefreshesBrowserRowsWhenResultPanelVisible()
        {
            var codeText = File.ReadAllText(MainWindowCodePath());
            var ctorBody = ExtractMethodBody(codeText, "public MainWindow()");
            Assert.Contains("Activated += OnWindowActivated;", ctorBody, StringComparison.Ordinal);

            var activatedBody = ExtractMethodBody(codeText, "private void OnWindowActivated(");
            Assert.Contains("Dispatcher.CheckAccess()", activatedBody, StringComparison.Ordinal);
            Assert.Contains("_busy", activatedBody, StringComparison.Ordinal);
            Assert.Contains("ConnectorPanel.Visibility == Visibility.Visible", activatedBody, StringComparison.Ordinal);
            Assert.Contains("ResultPanel.Visibility != Visibility.Visible", activatedBody, StringComparison.Ordinal);
            Assert.Contains("BrowserSection.Visibility == Visibility.Visible", activatedBody, StringComparison.Ordinal);
            Assert.Contains("BuildBrowserRows();", activatedBody, StringComparison.Ordinal);
        }

        [Fact]
        public void MainWindowXaml_DefinesImplicitToolTipStyleWithSetupCardBrush()
        {
            var doc = XDocument.Parse(File.ReadAllText(MainWindowXamlPath()));
            var resources = doc.Root?.Element(WpfNs + "Window.Resources");
            Assert.NotNull(resources);

            var toolTipStyle = resources!.Elements(WpfNs + "Style")
                .SingleOrDefault(s =>
                    s.Attribute(XamlNs + "Key") is null &&
                    (string?)s.Attribute("TargetType") is "{x:Type ToolTip}" or "ToolTip");
            Assert.NotNull(toolTipStyle);

            var backgroundSetter = toolTipStyle!.Elements(WpfNs + "Setter")
                .SingleOrDefault(s => (string?)s.Attribute("Property") == "Background");
            Assert.NotNull(backgroundSetter);
            Assert.Equal("{StaticResource SetupCardBrush}", (string?)backgroundSetter!.Attribute("Value"));
        }

        [Fact]
        public void ProbeBrowserState_PreservesSignalProfileStoreUnpackedPrecedence()
        {
            var codeText = File.ReadAllText(MainWindowCodePath());
            var probeBody = ExtractMethodBody(codeText, "private static BrowserProbeResult ProbeBrowserState(");
            Assert.Contains("ReadLoadedExtensionVersion(browser, expectedIds, handshake?.Version)", probeBody, StringComparison.Ordinal);

            var readBody = ExtractMethodBody(codeText, "private static string? ReadLoadedExtensionVersion(");
            var signalIdx = readBody.IndexOf("!string.IsNullOrWhiteSpace(handshakeVersion)", StringComparison.Ordinal);
            var storeIdx = readBody.IndexOf("Path.Combine(profileDir, \"Extensions\", extId)", StringComparison.Ordinal);
            var unpackedIdx = readBody.IndexOf("InstallerOps.ReadUnpackedLoadedExtensionVersion(roots, unpackedIds)", StringComparison.Ordinal);
            Assert.True(signalIdx >= 0 && storeIdx > signalIdx && unpackedIdx > storeIdx,
                "Expected signal > profile-store > unpacked-folder precedence in ReadLoadedExtensionVersion");
        }
    }
}
