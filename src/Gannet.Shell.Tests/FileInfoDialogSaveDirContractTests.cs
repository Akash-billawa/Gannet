using System.IO;
using System.Xml.Linq;
using Xunit;

namespace Gannet.Shell.Tests;

public class FileInfoDialogSaveDirContractTests
{
    private static readonly XName XamlName = XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml");

    private static string ShellSourcePath(string relative) => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Gannet.Shell", relative));

    [Fact]
    public void FileInfoDialog_HasEditableSaveFolderComboAndBrowseButton()
    {
        var doc = XDocument.Load(ShellSourcePath("FileInfoDialog.xaml"));
        var namedElements = doc.Descendants().Where(e => e.Attribute(XamlName) is not null).ToList();

        Assert.DoesNotContain(namedElements, e => (string?)e.Attribute(XamlName) == "SaveDirText");

        var saveDirBox = Assert.Single(namedElements, e => (string?)e.Attribute(XamlName) == "SaveDirBox");
        Assert.Equal("ComboBox", saveDirBox.Name.LocalName);
        Assert.Equal("True", (string?)saveDirBox.Attribute("IsEditable"));
        Assert.Equal("Save to", (string?)saveDirBox.Attribute("AutomationProperties.Name"));

        var browseButton = Assert.Single(namedElements, e => (string?)e.Attribute(XamlName) == "BrowseButton");
        Assert.Equal("{DynamicResource loc.browse}", (string?)browseButton.Attribute("Content"));

        var cs = File.ReadAllText(ShellSourcePath("FileInfoDialog.xaml.cs"));
        Assert.Contains("SaveDirBox", cs, StringComparison.Ordinal);
        Assert.Contains("OpenFolderDialog", cs, StringComparison.Ordinal);
        Assert.Contains("OnBrowseSaveDir", cs, StringComparison.Ordinal);
        Assert.Contains("_settingSaveDirProgrammatically", cs, StringComparison.Ordinal);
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
            "StartButton"
        ];

        foreach (var name in expectedNames)
        {
            Assert.Contains(namedElements, e => (string?)e.Attribute(XamlName) == name);
        }

        var startButton = Assert.Single(namedElements, e => (string?)e.Attribute(XamlName) == "StartButton");
        Assert.Null(startButton.Attribute("Width"));
        Assert.Equal("130", (string?)startButton.Attribute("MinWidth"));
    }
}
