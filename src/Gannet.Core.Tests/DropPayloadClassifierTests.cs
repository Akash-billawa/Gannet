using Gannet.Core.Drop;
using Xunit;

namespace Gannet.Core.Tests;

public class DropPayloadClassifierTests : IDisposable
{
    private readonly string _tempDir;

    public DropPayloadClassifierTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "gannet-drop-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch (IOException) { }
    }

    private string MakeFile(string name, string content = "x")
    {
        var path = Path.Combine(_tempDir, name);
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public void AcceptsHttpLinkFromText()
    {
        var verdict = DropPayloadClassifier.Classify("https://example.com/files/disc.iso", null, pendingFileInfoDialog: false);
        Assert.True(verdict.Accepted);
        Assert.Equal("https://example.com/files/disc.iso", verdict.Url);
        Assert.Null(verdict.Files);
    }

    [Fact]
    public void AcceptsLinkBuriedInProse()
    {
        var verdict = DropPayloadClassifier.Classify("grab this https://example.com/a.zip please", null, false);
        Assert.True(verdict.Accepted);
        Assert.Equal("https://example.com/a.zip", verdict.Url);
    }

    [Fact]
    public void ExistingFileListIsAccepted()
    {
        var files = new[] { MakeFile("one.bin"), MakeFile("two.bin") };
        var verdict = DropPayloadClassifier.Classify(null, files, false);
        Assert.True(verdict.Accepted);
        Assert.Equal(2, verdict.Files!.Count);
        Assert.Null(verdict.Detail);
    }

    [Fact]
    public void MissingFileRejectsWholeDrop()
    {
        var existing = MakeFile("exists.bin");
        var verdict = DropPayloadClassifier.Classify(null, new[] { existing, Path.Combine(_tempDir, "gone.bin") }, false);
        Assert.False(verdict.Accepted);
        Assert.Equal(DropRejection.MissingFile, verdict.Rejection);
        Assert.Contains("gone.bin", verdict.Detail);
    }

    [Fact]
    public void FolderInDropRejectsWithReason()
    {
        var verdict = DropPayloadClassifier.Classify(null, new[] { _tempDir }, false);
        Assert.False(verdict.Accepted);
        Assert.Equal(DropRejection.FolderInDrop, verdict.Rejection);
    }

    [Fact]
    public void UrlShortcutIsAcceptedAsLink()
    {
        var shortcut = MakeFile("link.url", "[InternetShortcut]\r\nURL=https://example.com/from-shortcut.zip\r\n");
        var verdict = DropPayloadClassifier.Classify(null, new[] { shortcut }, false);
        Assert.True(verdict.Accepted);
        Assert.Equal("https://example.com/from-shortcut.zip", verdict.Url);
    }

    [Fact]
    public void ShortcutWithoutLinkRejects()
    {
        var shortcut = MakeFile("broken.url", "[InternetShortcut]\r\n\r\n");
        var verdict = DropPayloadClassifier.Classify(null, new[] { shortcut }, false);
        Assert.False(verdict.Accepted);
        Assert.Equal(DropRejection.ShortcutWithoutLink, verdict.Rejection);
    }

    [Fact]
    public void MixedRegularFilesAndShortcutSkipsTheShortcut()
    {
        var regular = MakeFile("keep.bin");
        var shortcut = MakeFile("skip.url", "[InternetShortcut]\r\nURL=https://example.com/x.zip\r\n");
        var verdict = DropPayloadClassifier.Classify(null, new[] { regular, shortcut }, false);
        Assert.True(verdict.Accepted);
        Assert.Equal(new[] { regular }, verdict.Files);
        Assert.Contains("1 .url shortcut(s) skipped", verdict.Detail);
    }

    [Fact]
    public void FtpTextIsRejectedWithUnsupportedScheme()
    {
        var verdict = DropPayloadClassifier.Classify("ftp://files.example.com/release.tar.gz", null, false);
        Assert.False(verdict.Accepted);
        Assert.Equal(DropRejection.UnsupportedScheme, verdict.Rejection);
        Assert.Contains("ftp://", verdict.Detail);
    }

    [Fact]
    public void MagnetTextIsAcceptedAsALink()
    {
        var magnet = "magnet:?xt=urn:btih:dee309c89c2d38fc8fb4611f32eee5f5cb1a1794&dn=Example.iso";
        var verdict = DropPayloadClassifier.Classify(magnet, null, false);
        Assert.True(verdict.Accepted);
        Assert.Equal(magnet, verdict.Url);
    }

    [Theory]
    [InlineData("smb://server/share/file.iso")]
    public void OtherSchemesAreRejectedWithReason(string text)
    {
        var verdict = DropPayloadClassifier.Classify(text, null, false);
        Assert.False(verdict.Accepted);
        Assert.Equal(DropRejection.UnsupportedScheme, verdict.Rejection);
    }

    [Fact]
    public void PlainTextIsRejectedAsNotALink()
    {
        var verdict = DropPayloadClassifier.Classify("just some words, no link", null, false);
        Assert.False(verdict.Accepted);
        Assert.Equal(DropRejection.NotADownloadLink, verdict.Rejection);
    }

    [Fact]
    public void EmptyPayloadIsRejected()
    {
        var verdict = DropPayloadClassifier.Classify(null, null, false);
        Assert.False(verdict.Accepted);
        Assert.Equal(DropRejection.EmptyPayload, verdict.Rejection);
    }

    [Fact]
    public void PendingDialogRejectsEvenValidPayloads()
    {
        var good = MakeFile("good.bin");
        var verdict = DropPayloadClassifier.Classify("https://example.com/ok.zip", new[] { good }, pendingFileInfoDialog: true);
        Assert.False(verdict.Accepted);
        Assert.Equal(DropRejection.PendingDialog, verdict.Rejection);
    }

    [Fact]
    public void LinkTextWinsOverCoPresentFilePayload()
    {
        var file = MakeFile("ignored.bin");
        var verdict = DropPayloadClassifier.Classify("https://example.com/wins.zip", new[] { file }, false);
        Assert.True(verdict.Accepted);
        Assert.Equal("https://example.com/wins.zip", verdict.Url);
    }
}
