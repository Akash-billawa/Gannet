using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace Gannet.Shell.Tests;

/// <summary>
/// Source-contract tests verifying the UIA-safe Checked event wiring and
/// reentrancy guard on the Normal / Torrent mode rail pills.
/// </summary>
public sealed class UiModeCheckedEventTests
{
    private static string ShellSourcePath(string relative) => Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Gannet.Shell", relative));

    private static string ReadShellSource(string relative) =>
        File.ReadAllText(ShellSourcePath(relative));

    private static string? GetAttributeValue(XElement element, string localName) =>
        element.Attributes().FirstOrDefault(a => a.Name.LocalName == localName)?.Value;

    private static string ExtractMethodBody(string source, string signature, string nextSignature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Method signature not found: {signature}");

        var end = source.IndexOf(nextSignature, start, StringComparison.Ordinal);
        Assert.True(end > start, $"Expected {nextSignature} after {signature}.");

        return source[start..end];
    }

    [Theory]
    [InlineData("UiModeNormalRadio", "normal", "UiModeNormal")]
    [InlineData("UiModeTorrentRadio", "torrent", "UiModeTorrent")]
    public void MainWindowXaml_ModeRadioPill_HooksCheckedInsteadOfClickAndPreservesMetadata(
        string xamlName,
        string expectedTag,
        string expectedAutomationId)
    {
        var doc = XDocument.Load(ShellSourcePath("MainWindow.xaml"));

        var radio = Assert.Single(doc.Descendants()
            .Where(e => e.Name.LocalName == "RadioButton" &&
                        GetAttributeValue(e, "Name") == xamlName));

        Assert.Equal("OnUiModeChecked", GetAttributeValue(radio, "Checked"));
        Assert.Null(GetAttributeValue(radio, "Click"));
        Assert.Equal(expectedTag, GetAttributeValue(radio, "Tag"));
        Assert.Equal("UiMode", GetAttributeValue(radio, "GroupName"));
        Assert.Equal("{StaticResource ModeSwitchSegmentStyle}", GetAttributeValue(radio, "Style"));
        Assert.Equal(expectedAutomationId, GetAttributeValue(radio, "AutomationProperties.AutomationId"));
    }

    [Fact]
    public void MainWindowXaml_NoLongerReferencesOnUiModeClick_AndPreservesOverflowMenuClick()
    {
        var xaml = ReadShellSource("MainWindow.xaml");
        Assert.DoesNotContain("OnUiModeClick", xaml, StringComparison.Ordinal);

        var doc = XDocument.Parse(xaml);
        var normalMenu = Assert.Single(doc.Descendants()
            .Where(e => e.Name.LocalName == "MenuItem" &&
                        GetAttributeValue(e, "Name") == "UiModeMenuNormal"));
        var torrentMenu = Assert.Single(doc.Descendants()
            .Where(e => e.Name.LocalName == "MenuItem" &&
                        GetAttributeValue(e, "Name") == "UiModeMenuTorrent"));

        Assert.Equal("OnUiModeMenuClick", GetAttributeValue(normalMenu, "Click"));
        Assert.Equal("OnUiModeMenuClick", GetAttributeValue(torrentMenu, "Click"));
    }

    [Fact]
    public void MainWindowCodeBehind_OnUiModeChecked_GuardsWithApplyingFlagAndCallsSetUiMode()
    {
        var source = ReadShellSource("MainWindow.xaml.cs");

        Assert.DoesNotContain("OnUiModeClick", source, StringComparison.Ordinal);
        Assert.Contains("private bool _applyingUiMode;", source, StringComparison.Ordinal);

        var checkedBody = ExtractMethodBody(
            source,
            "private void OnUiModeChecked(object sender, RoutedEventArgs e)",
            "private void OnUiModeMenuClick(object sender, RoutedEventArgs e)");

        Assert.Contains("if (_applyingUiMode) return;", checkedBody, StringComparison.Ordinal);
        Assert.Contains("SetUiMode(UiModePolicy.Parse(tag));", checkedBody, StringComparison.Ordinal);
    }

    [Fact]
    public void MainWindowCodeBehind_ApplyUiMode_SetsAndResetsApplyingFlagInTryFinally()
    {
        var source = ReadShellSource("MainWindow.xaml.cs");

        var applyBody = ExtractMethodBody(
            source,
            "private void ApplyUiMode()",
            "private bool _modeSwitchLaidOut;");

        var setIndex = applyBody.IndexOf("_applyingUiMode = true;", StringComparison.Ordinal);
        var tryIndex = applyBody.IndexOf("try", StringComparison.Ordinal);
        var normalRadioIndex = applyBody.IndexOf("UiModeNormalRadio.IsChecked", StringComparison.Ordinal);
        var torrentRadioIndex = applyBody.IndexOf("UiModeTorrentRadio.IsChecked", StringComparison.Ordinal);
        var finallyIndex = applyBody.IndexOf("finally", StringComparison.Ordinal);
        var resetIndex = applyBody.IndexOf("_applyingUiMode = false;", StringComparison.Ordinal);

        Assert.True(setIndex >= 0, "Expected _applyingUiMode = true; in ApplyUiMode.");
        Assert.True(tryIndex > setIndex, "Expected try block after _applyingUiMode = true;.");
        Assert.True(normalRadioIndex > tryIndex, "Expected UiModeNormalRadio.IsChecked inside try block.");
        Assert.True(torrentRadioIndex > tryIndex, "Expected UiModeTorrentRadio.IsChecked inside try block.");
        Assert.True(finallyIndex > torrentRadioIndex, "Expected finally block after IsChecked assignments.");
        Assert.True(resetIndex > finallyIndex, "Expected _applyingUiMode = false; inside finally block.");
    }
}
