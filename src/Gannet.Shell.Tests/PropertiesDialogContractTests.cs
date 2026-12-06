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

        var savedPathText = Assert.Single(namedElements, e => (string?)e.Attribute(XamlName) == "SavedPathText");
        Assert.Equal("True", (string?)savedPathText.Attribute("IsReadOnly"));

        var openFolderButton = Assert.Single(namedElements, e => (string?)e.Attribute(XamlName) == "OpenFolderButton");
        Assert.Equal("OnOpenFolder", (string?)openFolderButton.Attribute("Click"));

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
            "UseAuthCheck",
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
        Assert.DoesNotContain("loc.open-file", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void PropertiesDialog_FooterDoesNotMentionSavePathRestart()
    {
        var cs = File.ReadAllText(ShellSourcePath("PropertiesDialog.xaml.cs"));
        Assert.Contains("NoteLabel.Text = \"Changing the address restarts the transfer.\"", cs, StringComparison.Ordinal);

        var noteAssignments = Regex.Matches(cs, @"NoteLabel\.Text\s*=\s*""([^""]*)""");
        Assert.NotEmpty(noteAssignments);
        foreach (Match match in noteAssignments)
        {
            Assert.DoesNotContain("save path", match.Groups[1].Value, StringComparison.OrdinalIgnoreCase);
        }
    }
}
