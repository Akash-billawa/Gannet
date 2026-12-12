using System.IO;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace Gannet.Shell.Tests;

/// <summary>
/// Source-contract tests verifying the read-first Download Properties redesign.
/// </summary>
public class PropertiesDialogContractTests
{
    private static readonly XName XamlName = XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml");

    private static string ShellSourcePath(string relative) =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Gannet.Shell", relative));

    [Fact]
    public void PropertiesDialog_HasNoSavePathEditorOrBrowseButton()
    {
        var doc = XDocument.Load(ShellSourcePath("PropertiesDialog.xaml"));
        var namedElements = doc.Descendants().Where(e => e.Attribute(XamlName) is not null).ToList();

        Assert.DoesNotContain(namedElements, e => (string?)e.Attribute(XamlName) == "SavePathBox");
        Assert.DoesNotContain(namedElements, e => (string?)e.Attribute(XamlName) == "BrowseButton");

        Assert.DoesNotContain(
            doc.Descendants().SelectMany(e => e.Attributes()),
            a => a.Value.Contains("loc.browse", StringComparison.Ordinal));

        var locationText = Assert.Single(namedElements, e => (string?)e.Attribute(XamlName) == "LocationText");
        Assert.Equal("TextBlock", locationText.Name.LocalName);

        Assert.DoesNotContain(namedElements, e => (string?)e.Attribute(XamlName) == "OpenFolderButton");
        var showInFolderButton = Assert.Single(namedElements, e => (string?)e.Attribute(XamlName) == "ShowInFolderButton");
        Assert.Equal("OnOpenFolder", (string?)showInFolderButton.Attribute("Click"));

        var locationRow = locationText.Parent;
        Assert.NotNull(locationRow);
        Assert.Contains(
            locationRow!.Descendants(),
            e => (string?)e.Attribute(XamlName) == "CopyPathButton");

        var cs = File.ReadAllText(ShellSourcePath("PropertiesDialog.xaml.cs"));
        Assert.DoesNotContain("OpenFolderDialog", cs, StringComparison.Ordinal);
        Assert.DoesNotContain("SavePathBox", cs, StringComparison.Ordinal);
        Assert.DoesNotContain("Path.IsPathFullyQualified", cs, StringComparison.Ordinal);
        Assert.DoesNotContain("enter-full-save-path", cs, StringComparison.Ordinal);
    }

    [Fact]
    public void PropertiesDialog_KeepsUrlDescriptionAndAuthContracts()
    {
        var doc = XDocument.Load(ShellSourcePath("PropertiesDialog.xaml"));
        var namedElements = doc.Descendants().Where(e => e.Attribute(XamlName) is not null).ToList();

        string[] expectedNames =
        [
            "UrlBox",
            "DescriptionBox",
            "AuthUserBox",
            "AuthPassBox",
            "CopyUrlButton",
            "FileNameText",
            "DiagnosticText"
        ];

        foreach (var name in expectedNames)
        {
            Assert.Contains(namedElements, e => (string?)e.Attribute(XamlName) == name);
        }

        Assert.DoesNotContain(namedElements, e => (string?)e.Attribute(XamlName) == "SourceInfoButton");
        var sourceDomainButton = Assert.Single(namedElements, e => (string?)e.Attribute(XamlName) == "SourceDomainButton");
        Assert.Equal("OnSourceInfoClick", (string?)sourceDomainButton.Attribute("Click"));
        var sourcePopup = Assert.Single(namedElements, e => (string?)e.Attribute(XamlName) == "SourcePopup");
        Assert.Equal("{Binding ElementName=SourceDomainButton}", (string?)sourcePopup.Attribute("PlacementTarget"));

        Assert.DoesNotContain(namedElements, e => (string?)e.Attribute(XamlName) == "RenameButton");
        var fileNameButton = Assert.Single(namedElements, e => (string?)e.Attribute(XamlName) == "FileNameButton");
        Assert.Equal("OnRenameClick", (string?)fileNameButton.Attribute("Click"));

        var urlBox = Assert.Single(namedElements, e => (string?)e.Attribute(XamlName) == "UrlBox");
        Assert.Null(urlBox.Attribute("Click"));
        Assert.Equal("Address URL", (string?)urlBox.Attribute("AutomationProperties.Name"));
    }

    [Fact]
    public void PropertiesDialog_UsesSafeRevealAndReadOnlySavedPath()
    {
        var cs = File.ReadAllText(ShellSourcePath("PropertiesDialog.xaml.cs"));
        Assert.Contains("CompletionSafetyGuard.OpenFolderSelect", cs, StringComparison.Ordinal);
        Assert.Contains("public string SavePath => _savedPath", cs, StringComparison.Ordinal);

        var xaml = XDocument.Load(ShellSourcePath("PropertiesDialog.xaml")).ToString();
        Assert.DoesNotContain("Process.Start", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("OpenFileDialog", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void PropertiesDialog_FooterDoesNotMentionSavePathRestart()
    {
        var cs = File.ReadAllText(ShellSourcePath("PropertiesDialog.xaml.cs"));
        Assert.Contains("AddressHintText.Text = \"Changing the address restarts the transfer.\"", cs, StringComparison.Ordinal);

        var noteAssignments = Regex.Matches(cs, @"AddressHintText\.Text\s*=\s*""([^""]*)""");
        Assert.NotEmpty(noteAssignments);
        foreach (Match match in noteAssignments)
        {
            Assert.DoesNotContain("save path", match.Groups[1].Value, StringComparison.OrdinalIgnoreCase);
        }
    }
}
