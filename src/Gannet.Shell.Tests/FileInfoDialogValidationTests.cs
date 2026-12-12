using Xunit;

namespace Gannet.Shell.Tests;

public class FileInfoDialogValidationTests
{
    [Theory]
    [InlineData("report.pdf")]
    [InlineData("normal file (1).zip")]
    public void ValidateDialogFileName_ValidNames_ReturnNull(string name)
    {
        Assert.Null(FileInfoDialog.ValidateDialogFileName(name));
    }

    [Fact]
    public void ValidateDialogFileName_InvalidNames_ReturnNonEmptyErrors()
    {
        Assert.Equal("Enter a file name.", FileInfoDialog.ValidateDialogFileName(""));
        Assert.Equal("Enter a file name.", FileInfoDialog.ValidateDialogFileName("   "));
        Assert.Equal("Enter a file name.", FileInfoDialog.ValidateDialogFileName(null));
        Assert.False(string.IsNullOrWhiteSpace(FileInfoDialog.ValidateDialogFileName("a<b>.pdf")));
        Assert.False(string.IsNullOrWhiteSpace(FileInfoDialog.ValidateDialogFileName("name.")));
        Assert.False(string.IsNullOrWhiteSpace(FileInfoDialog.ValidateDialogFileName("name ")));
        Assert.False(string.IsNullOrWhiteSpace(FileInfoDialog.ValidateDialogFileName("CON.txt")));
        Assert.False(string.IsNullOrWhiteSpace(FileInfoDialog.ValidateDialogFileName("aux")));
        Assert.False(string.IsNullOrWhiteSpace(FileInfoDialog.ValidateDialogFileName(new string('a', 241))));
    }

    [Theory]
    [InlineData("setup.exe", true)]
    [InlineData("script.PS1", true)]
    [InlineData("photo.png", false)]
    [InlineData("noext", false)]
    [InlineData(null, false)]
    public void IsExecutableOrScript_MatchesExpectedExtensions(string? name, bool expected)
    {
        Assert.Equal(expected, FileInfoDialog.IsExecutableOrScript(name));
    }

    [Theory]
    [InlineData(100, 50, true)]
    [InlineData(100, 100, false)]
    [InlineData(0, 0, false)]
    [InlineData(100, -1, false)]
    public void ExceedsFreeSpace_MatchesContract(long size, long free, bool expected)
    {
        Assert.Equal(expected, FileInfoDialog.ExceedsFreeSpace(size, free));
    }

    [Fact]
    public void MaskSensitiveQuery_MasksSensitiveParametersAndPreservesOthers()
    {
        var masked = FileInfoDialog.MaskSensitiveQuery("https://example.com/file.zip?token=abcdef123456&ok=1");
        Assert.DoesNotContain("abcdef123456", masked, StringComparison.Ordinal);
        Assert.Contains("token=abcd...", masked, StringComparison.Ordinal);
        Assert.Contains("ok=1", masked, StringComparison.Ordinal);

        const string plain = "https://example.com/file.zip";
        Assert.Equal(plain, FileInfoDialog.MaskSensitiveQuery(plain));
    }

    private static FileInfoDialog.Result MakeDefaultResult() =>
        new(
            Url: "https://example.com/file.zip",
            Category: "General",
            SaveDir: "C:\\Downloads",
            Connections: 4,
            Description: null,
            FileName: "file.zip",
            AuthUser: "",
            AuthPass: "",
            SaveLogin: false);

    [Fact]
    public void Result_Defaults_DestinationActionIsRenameAndDuplicateAcknowledgedIsFalse()
    {
        var result = MakeDefaultResult();
        Assert.Equal("rename", result.DestinationAction);
        Assert.False(result.DuplicateAcknowledged);
    }

    [Theory]
    [InlineData("rename")]
    [InlineData("replace")]
    [InlineData("skip")]
    [InlineData("other")]
    public void DuplicateActionForResult_WhenNotAcknowledged_ReturnsNull(string destinationAction)
    {
        var result = MakeDefaultResult() with
        {
            DestinationAction = destinationAction,
            DuplicateAcknowledged = false
        };
        Assert.Null(MainWindow.DuplicateActionForResult(result));
    }

    [Theory]
    [InlineData("rename", DuplicateLinkAction.Rename)]
    [InlineData("replace", DuplicateLinkAction.Overwrite)]
    [InlineData("skip", DuplicateLinkAction.Skip)]
    [InlineData("unknown", DuplicateLinkAction.Rename)]
    public void DuplicateActionForResult_WhenAcknowledged_MapsDestinationAction(
        string destinationAction,
        DuplicateLinkAction expected)
    {
        var result = MakeDefaultResult() with
        {
            DestinationAction = destinationAction,
            DuplicateAcknowledged = true
        };
        Assert.Equal(expected, MainWindow.DuplicateActionForResult(result));
    }

    [Fact]
    public void MiddleElideByWidth_LongPath_FitsWidthAndKeepsPrefixAndSuffix()
    {
        var path = @"C:\Users\Developer\Documents\Projects\Alpha\Beta\Gamma\Delta\Epsilon\Zeta\Eta\Theta\Iota\Kappa\Files";
        Assert.Equal(100, path.Length);
        var result = FileInfoDialog.MiddleElideByWidth(path, 460, s => s.Length * 10.0);

        Assert.True(result.Length * 10.0 <= 460);
        Assert.Contains("…", result, StringComparison.Ordinal);
        var parts = result.Split('…');
        Assert.Equal(2, parts.Length);
        Assert.StartsWith(parts[0], path, StringComparison.Ordinal);
        Assert.EndsWith(parts[1], path, StringComparison.Ordinal);
        Assert.NotEmpty(parts[0]);
        Assert.NotEmpty(parts[1]);
    }

    [Fact]
    public void MiddleElideByWidth_ShortPath_ReturnsUnchanged()
    {
        const string path = @"C:\Downloads\Archive";
        var result = FileInfoDialog.MiddleElideByWidth(path, 460, s => s.Length * 10.0);
        Assert.Equal(path, result);
    }

    [Fact]
    public void MiddleElideByWidth_ZeroAvailWidth_ReturnsEllipsisForNonEmpty()
    {
        var result = FileInfoDialog.MiddleElideByWidth(@"C:\Downloads\Archive", 0, s => s.Length * 10.0);
        Assert.Equal("…", result);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void MiddleElideByWidth_NullOrWhitespace_ReturnsEmpty(string? path)
    {
        var result = FileInfoDialog.MiddleElideByWidth(path, 460, s => s.Length * 10.0);
        Assert.Equal("", result);
    }
}
