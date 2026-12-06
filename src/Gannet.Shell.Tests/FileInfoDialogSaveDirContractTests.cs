using System.IO;
using System.Xml.Linq;
using Xunit;

namespace Gannet.Shell.Tests;

public class FileInfoDialogSaveDirContractTests
{
    private static readonly XName XamlName = XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml");

    private static string ShellSourcePath(string relative) => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Gannet.Shell", relative));

    [Fact]
    public void FileInfoDialog_HasNoFolderPicker()
    {
        var doc = XDocument.Load(ShellSourcePath("FileInfoDialog.xaml"));
        var namedElements = doc.Descendants().Where(e => e.Attribute(XamlName) is not null).ToList();

        Assert.DoesNotContain(namedElements, e => (string?)e.Attribute(XamlName) == "SaveDirBox");
        Assert.DoesNotContain(namedElements, e => (string?)e.Attribute(XamlName) == "BrowseButton");
        Assert.DoesNotContain(
            doc.Descendants().SelectMany(e => e.Attributes()),
            a => a.Value.Contains("loc.browse", StringComparison.Ordinal));

        var saveDirText = Assert.Single(namedElements, e => (string?)e.Attribute(XamlName) == "SaveDirText");
        Assert.Equal("True", (string?)saveDirText.Attribute("IsReadOnly"));
        Assert.Equal("Save to", (string?)saveDirText.Attribute("AutomationProperties.Name"));

        var cs = File.ReadAllText(ShellSourcePath("FileInfoDialog.xaml.cs"));
        Assert.DoesNotContain("SaveDirBox", cs, StringComparison.Ordinal);
        Assert.DoesNotContain("OpenFolderDialog", cs, StringComparison.Ordinal);
        Assert.DoesNotContain("OnBrowse", cs, StringComparison.Ordinal);
        Assert.DoesNotContain("_programmaticDir", cs, StringComparison.Ordinal);
    }

    [Fact]
    public void FileInfoDialog_SaveFolderIsAutoDerivedAndStillUsed()
    {
        var cs = File.ReadAllText(ShellSourcePath("FileInfoDialog.xaml.cs"));

        Assert.Contains("private string _saveDir", cs, StringComparison.Ordinal);
        Assert.Contains("private void SetSaveDirSilently", cs, StringComparison.Ordinal);
        Assert.Contains("private string CurrentSaveDir()", cs, StringComparison.Ordinal);
        Assert.Contains("CategorySaveDir(", cs, StringComparison.Ordinal);
        Assert.Contains("internal void PrimeSaveDir(string dir)", cs, StringComparison.Ordinal);
        Assert.Contains("string.IsNullOrWhiteSpace(_saveDir) ? CategorySaveDir(", cs, StringComparison.Ordinal);
    }

    [Fact]
    public void FileInfoDialog_KeepsAllOtherControls()
    {
        var doc = XDocument.Load(ShellSourcePath("FileInfoDialog.xaml"));
        var namedElements = doc.Descendants().Where(e => e.Attribute(XamlName) is not null).ToList();

        string[] expectedNames =
        [
            "UrlBox",
            "FileNameBox",
            "CategoryBox",
            "QueueBox",
            "ConnectionsBox",
            "DescriptionBox",
            "UseAuthCheck",
            "PreviewButton",
            "LaterButton",
            "StartButton"
        ];

        foreach (var name in expectedNames)
        {
            Assert.Contains(namedElements, e => (string?)e.Attribute(XamlName) == name);
        }

        var startButton = Assert.Single(namedElements, e => (string?)e.Attribute(XamlName) == "StartButton");
        Assert.Equal("150", (string?)startButton.Attribute("Width"));
    }
}
