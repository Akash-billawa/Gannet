using Xunit;

namespace Gannet.Shell.Tests;

public class FileTypeBadgeInfoTests
{
    [Theory]
    [InlineData("slides.PPTX", "PPT", "presentation")]
    [InlineData("report.docx", "DOC", "document")]
    [InlineData("a.XLSX", "XLS", "spreadsheet")]
    [InlineData("book.pdf", "PDF", "pdf")]
    [InlineData("os.ISO", "ISO", "disc")]
    [InlineData("notes.TXT", "TXT", "text")]
    [InlineData("pic.png", "IMG", "image")]
    [InlineData("meme.GIF", "GIF", "sticker")]
    [InlineData("clip.mp4", "VID", "video")]
    [InlineData("song.MP3", "AUD", "audio")]
    [InlineData("app.apk", "APK", "installer-android")]
    [InlineData("setup.EXE", "EXE", "installer-windows")]
    [InlineData("app.dmg", "DMG", "installer-mac")]
    [InlineData("pkg.pkg", "DMG", "installer-mac")]
    [InlineData("MyApp.app", "APP", "installer-mac")]
    [InlineData("linux.deb", "DEB", "installer-linux")]
    [InlineData("bundle.AppImage", "DEB", "installer-linux")]
    [InlineData("a.zip", "ZIP", "archive")]
    [InlineData("t.torrent", "TOR", "torrent")]
    [InlineData("unknown.xyz", "FILE", "other")]
    [InlineData("", "FILE", "other")]
    [InlineData("noextension", "FILE", "other")]
    [InlineData("   ", "FILE", "other")]
    [InlineData(@"C:\downloads\folder\", "FILE", "other")]
    public void For_ClassifiesExtensionCaseInsensitively(
        string fileName,
        string expectedLabel,
        string expectedKind)
    {
        var badge = FileTypeBadge.For(fileName);

        Assert.Equal(expectedLabel, badge.Label);
        Assert.Equal(expectedKind, badge.Kind);
    }

    [Fact]
    public void For_NullInput_DoesNotThrowAndReturnsFallback()
    {
        var badge = FileTypeBadge.For(null);

        Assert.Equal("FILE", badge.Label);
        Assert.Equal("other", badge.Kind);
        Assert.False(string.IsNullOrWhiteSpace(badge.Tooltip));
    }

    [Fact]
    public void For_EveryNonFallbackResult_HasNonEmptyTooltip()
    {
        string[] samples =
        [
            "a.ppt", "a.pptx", "a.pps", "a.ppsx",
            "a.doc", "a.docx",
            "a.xls", "a.xlsx", "a.csv",
            "a.pdf",
            "a.iso", "a.img",
            "a.txt", "a.md", "a.log", "a.rtf",
            "a.png", "a.jpg", "a.jpeg", "a.bmp", "a.webp", "a.svg",
            "a.gif",
            "a.mp4", "a.mkv", "a.avi", "a.mov", "a.webm", "a.m4v",
            "a.mp3", "a.wav", "a.flac", "a.ogg", "a.m4a", "a.aac", "a.opus",
            "a.apk",
            "a.exe", "a.msi", "a.msix",
            "a.dmg", "a.pkg", "a.app",
            "a.deb", "a.rpm", "a.appimage",
            "a.zip", "a.rar", "a.7z", "a.tar", "a.gz", "a.bz2", "a.xz", "a.jar", "a.epub", "a.ova",
            "a.torrent"
        ];

        foreach (var sample in samples)
        {
            var badge = FileTypeBadge.For(sample);
            Assert.NotEqual("other", badge.Kind);
            Assert.NotEqual("FILE", badge.Label);
            Assert.False(string.IsNullOrWhiteSpace(badge.Tooltip));
        }
    }
}
