using System.IO;
using System.Xml.Linq;
using Xunit;

namespace Gannet.Shell.Tests;

/// <summary>
/// Regression tests for BUG-005: ensure {DynamicResource loc.Keys} is never misused
/// for numeric defaults, preset button labels, connection counts, or countdown text.
/// </summary>
public class LocKeysMisuseTests
{
    private static readonly XName XamlName = XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml");

    private static string ShellRootDir =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Gannet.Shell"));

    private static string ShellSourcePath(string relative) =>
        Path.Combine(ShellRootDir, relative);

    private static XElement FindByName(XDocument doc, string localElementName, string xamlName) =>
        Assert.Single(
            doc.Descendants().Where(e => e.Name.LocalName == localElementName && (string?)e.Attribute(XamlName) == xamlName));

    [Fact]
    public void AllShellXamlFiles_DoNotContainLocKeys()
    {
        var xamlFiles = Directory.GetFiles(ShellRootDir, "*.xaml", SearchOption.AllDirectories)
            .Where(path =>
            {
                var rel = Path.GetRelativePath(ShellRootDir, path);
                return !rel.StartsWith("bin" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    && !rel.StartsWith("obj" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            })
            .ToList();

        Assert.NotEmpty(xamlFiles);

        var offenders = xamlFiles
            .Where(path => File.ReadAllText(path).Contains("loc.Keys", StringComparison.Ordinal))
            .Select(path => Path.GetRelativePath(ShellRootDir, path))
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void AppearanceDialogXaml_PresetButtonsShowNumericSizesMatchingTag()
    {
        var doc = XDocument.Load(ShellSourcePath("AppearanceDialog.xaml"));
        var presetButtons = doc.Descendants()
            .Where(e => e.Name.LocalName == "Button" && (string?)e.Attribute("Click") == "OnPresetSize")
            .ToList();

        var expectedSizes = new[] { "10", "11", "12", "13", "14", "16" };
        Assert.Equal(expectedSizes.Length, presetButtons.Count);

        for (var i = 0; i < expectedSizes.Length; i++)
        {
            var expected = expectedSizes[i];
            Assert.Equal(expected, (string?)presetButtons[i].Attribute("Tag"));
            Assert.Equal(expected, (string?)presetButtons[i].Attribute("Content"));
        }
    }

    [Fact]
    public void BatchWizardDialogXaml_FromToAndPadBoxesHaveNumericDefaults()
    {
        var doc = XDocument.Load(ShellSourcePath("BatchWizardDialog.xaml"));

        Assert.Equal("1", (string?)FindByName(doc, "TextBox", "FromBox").Attribute("Text"));
        Assert.Equal("5", (string?)FindByName(doc, "TextBox", "ToBox").Attribute("Text"));
        Assert.Equal("0", (string?)FindByName(doc, "TextBox", "PadBox").Attribute("Text"));
    }

    [Fact]
    public void ServerExceptionEditDialogXaml_ConnsComboHasNumericItemsWithSecondSelected()
    {
        var doc = XDocument.Load(ShellSourcePath("ServerExceptionEditDialog.xaml"));
        var connsCombo = FindByName(doc, "ComboBox", "ConnsCombo");
        var items = connsCombo.Elements().Where(e => e.Name.LocalName == "ComboBoxItem").ToList();

        var expected = new[] { "1", "2", "4", "8", "16", "24", "32" };
        Assert.Equal(expected.Length, items.Count);
        Assert.Equal(expected, items.Select(i => (string?)i.Attribute("Content")).ToArray());

        for (var i = 0; i < items.Count; i++)
        {
            var isSelected = string.Equals((string?)items[i].Attribute("IsSelected"), "True", StringComparison.OrdinalIgnoreCase);
            Assert.Equal(i == 1, isSelected);
        }
    }

    [Fact]
    public void FileInfoDialogXaml_MagnetCountsDefaultToZero()
    {
        var doc = XDocument.Load(ShellSourcePath("FileInfoDialog.xaml"));

        Assert.Equal("0", (string?)FindByName(doc, "TextBlock", "MagnetPeersCount").Attribute("Text"));
        Assert.Equal("0", (string?)FindByName(doc, "TextBlock", "MagnetSeedersCount").Attribute("Text"));
    }

    [Fact]
    public void ShutdownCountdownDialog_DefaultsSecondsTextTo120InXamlAndConstructor()
    {
        var doc = XDocument.Load(ShellSourcePath("ShutdownCountdownDialog.xaml"));
        var secondsText = FindByName(doc, "TextBlock", "SecondsText");
        var countdownBar = FindByName(doc, "ProgressBar", "CountdownBar");

        Assert.Equal("120", (string?)secondsText.Attribute("Text"));
        Assert.Equal("120", (string?)countdownBar.Attribute("Maximum"));
        Assert.Equal("120", (string?)countdownBar.Attribute("Value"));

        var source = File.ReadAllText(ShellSourcePath("ShutdownCountdownDialog.xaml.cs"));
        Assert.Contains("private int _secondsLeft = 120;", source, StringComparison.Ordinal);

        var ctorStart = source.IndexOf("public ShutdownCountdownDialog()", StringComparison.Ordinal);
        Assert.True(ctorStart >= 0);
        var onAbortStart = source.IndexOf("private void OnAbort(", ctorStart, StringComparison.Ordinal);
        Assert.True(onAbortStart > ctorStart);

        var ctorBody = source[ctorStart..onAbortStart];
        var initIndex = ctorBody.IndexOf("InitializeComponent();", StringComparison.Ordinal);
        var textAssignIndex = ctorBody.IndexOf("SecondsText.Text = _secondsLeft.ToString();", StringComparison.Ordinal);

        Assert.True(initIndex >= 0);
        Assert.True(textAssignIndex > initIndex, "SecondsText.Text must be initialized from _secondsLeft after InitializeComponent().");
    }
}
