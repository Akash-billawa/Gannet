using System.Globalization;
using System.IO;
using System.Xml.Linq;
using Xunit;

namespace Gannet.Shell.Tests;

/// <summary>
/// XAML contract tests guarding row action button styling and dialog primary button sizing.
/// </summary>
public class RowActionStyleContractTests
{
    private const string XamlNamespace = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static string ShellSourcePath(string relative) => Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Gannet.Shell", relative));

    private static XDocument LoadShellXaml(string relative) =>
        XDocument.Load(ShellSourcePath(relative));

    private static XElement FindStyleByKey(XDocument doc, string key)
    {
        var keyAttr = XName.Get("Key", XamlNamespace);
        var matches = doc.Descendants()
            .Where(e => e.Name.LocalName == "Style" && (string?)e.Attribute(keyAttr) == key)
            .ToList();
        return Assert.Single(matches);
    }

    [Fact]
    public void RowDeleteButton_UsesSubtleDangerRowActionStyle_NotFilledDangerButtonStyle()
    {
        var doc = LoadShellXaml("MainWindow.xaml");

        var deleteButton = Assert.Single(doc.Descendants()
            .Where(e => e.Name.LocalName == "Button" && (string?)e.Attribute("Click") == "OnRowDeleteClick"));

        var style = (string?)deleteButton.Attribute("Style");
        Assert.NotNull(style);
        Assert.Contains("DangerRowActionButtonStyle", style, StringComparison.Ordinal);
        Assert.DoesNotContain("DangerButtonStyle", style, StringComparison.Ordinal);
        Assert.Contains(deleteButton.Descendants(), e => e.Name.LocalName == "Path");
    }

    [Fact]
    public void DangerRowActionButtonStyle_IsBasedOnRowActionButtonStyle_AndTurnsCrimsonOnlyOnHover()
    {
        var doc = LoadShellXaml("Themes/Obsidian.xaml");

        var style = FindStyleByKey(doc, "DangerRowActionButtonStyle");

        var basedOn = (string?)style.Attribute("BasedOn");
        Assert.NotNull(basedOn);
        Assert.Contains("RowActionButtonStyle", basedOn, StringComparison.Ordinal);

        var hoverTrigger = Assert.Single(style.Descendants()
            .Where(e => e.Name.LocalName == "Trigger"
                        && (string?)e.Attribute("Property") == "IsMouseOver"
                        && (string?)e.Attribute("Value") == "True"));

        var foregroundSetter = Assert.Single(hoverTrigger.Descendants()
            .Where(e => e.Name.LocalName == "Setter"
                        && (string?)e.Attribute("Property") == "Foreground"));
        var foregroundValue = (string?)foregroundSetter.Attribute("Value");
        Assert.NotNull(foregroundValue);
        Assert.Contains("CrimsonBrush", foregroundValue, StringComparison.Ordinal);

        var crimsonBackgroundSetters = style.Descendants()
            .Where(e => e.Name.LocalName == "Setter"
                        && (string?)e.Attribute("Property") == "Background"
                        && ((string?)e.Attribute("Value"))?.Contains("Crimson", StringComparison.OrdinalIgnoreCase) == true);
        Assert.Empty(crimsonBackgroundSetters);
    }

    [Fact]
    public void RowActionButtonStyle_DefaultBackgroundIsTransparent()
    {
        var doc = LoadShellXaml("Themes/Obsidian.xaml");

        var style = FindStyleByKey(doc, "RowActionButtonStyle");

        Assert.Contains(style.Elements(),
            e => e.Name.LocalName == "Setter"
                 && (string?)e.Attribute("Property") == "Background"
                 && (string?)e.Attribute("Value") == "Transparent");
    }

    [Fact]
    public void FileInfoDialog_StartButton_IsWideEnoughForItsLabel()
    {
        var doc = LoadShellXaml("FileInfoDialog.xaml");
        var nameAttr = XName.Get("Name", XamlNamespace);

        var startButton = Assert.Single(doc.Descendants()
            .Where(e => (string?)e.Attribute(nameAttr) == "StartButton"));

        var widthRaw = (string?)startButton.Attribute("MinWidth") ?? (string?)startButton.Attribute("Width");
        Assert.NotNull(widthRaw);
        Assert.True(double.TryParse(widthRaw, NumberStyles.Float, CultureInfo.InvariantCulture, out var width));
        Assert.True(width >= 130);

        Assert.Null(startButton.Attribute("Content"));

        var cs = File.ReadAllText(Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "Gannet.Shell", "FileInfoDialog.xaml.cs")));
        Assert.Contains("StartButton.Content = Strings.GetOr(\"download\", \"Download\")", cs, StringComparison.Ordinal);
    }
}
