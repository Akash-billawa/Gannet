using Gannet.Core.Organization;
using Xunit;

namespace Gannet.Core.Tests;

public sealed class DownloadOrganizerTests : IDisposable
{
    private readonly List<string> _tempRoots = new();

    private string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-org-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        _tempRoots.Add(root);
        return root;
    }

    public void Dispose()
    {
        foreach (var root in _tempRoots)
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    // ---- classification table (required coverage) ----

    [Theory]
    [InlineData("report.pdf", DownloadOrganizer.Documents)]
    [InlineData("notes.docx", DownloadOrganizer.Documents)]
    [InlineData("deck.pptx", DownloadOrganizer.Documents)]
    [InlineData("sheet.xlsx", DownloadOrganizer.Documents)]
    public void Documents_ClassifyAsDocuments(string name, string category)
        => Assert.Equal(category, DownloadOrganizer.Categorize(name));

    [Theory]
    [InlineData("photo.png", DownloadOrganizer.Images)]
    [InlineData("photo.jpg", DownloadOrganizer.Images)]
    [InlineData("photo.jpeg", DownloadOrganizer.Images)]
    [InlineData("vector.svg", DownloadOrganizer.Images)]
    public void Images_ClassifyAsImages(string name, string category)
        => Assert.Equal(category, DownloadOrganizer.Categorize(name));

    [Fact]
    public void Mp4_ClassifiesAsVideos() => Assert.Equal(DownloadOrganizer.Videos, DownloadOrganizer.Categorize("clip.mp4"));

    [Fact]
    public void Ts_ClassifiesAsVideos() => Assert.Equal(DownloadOrganizer.Videos, DownloadOrganizer.Categorize("episode.ts"));

    [Fact]
    public void Mp3_ClassifiesAsAudio() => Assert.Equal(DownloadOrganizer.Audio, DownloadOrganizer.Categorize("song.mp3"));

    [Fact]
    public void Zip_ClassifiesAsCompressed() => Assert.Equal(DownloadOrganizer.Compressed, DownloadOrganizer.Categorize("bundle.zip"));

    [Fact]
    public void Exe_ClassifiesAsInstallers() => Assert.Equal(DownloadOrganizer.Installers, DownloadOrganizer.Categorize("setup.exe"));

    [Fact]
    public void MsInstaller_ClassifiesAsInstallers() => Assert.Equal(DownloadOrganizer.Installers, DownloadOrganizer.Categorize("setup.msi"));

    [Fact]
    public void Iso_ClassifiesAsDiskImages() => Assert.Equal(DownloadOrganizer.DiskImages, DownloadOrganizer.Categorize("ubuntu-26.04.1-desktop-amd64.iso"));

    [Fact]
    public void Epub_ClassifiesAsEbooks() => Assert.Equal(DownloadOrganizer.Ebooks, DownloadOrganizer.Categorize("book.epub"));

    [Fact]
    public void Py_ClassifiesAsCodeData() => Assert.Equal(DownloadOrganizer.CodeData, DownloadOrganizer.Categorize("script.py"));

    [Fact]
    public void Ttf_ClassifiesAsFonts() => Assert.Equal(DownloadOrganizer.Fonts, DownloadOrganizer.Categorize("font.ttf"));

    [Fact]
    public void TorrentDescriptor_ClassifiesAsTorrents() => Assert.Equal(DownloadOrganizer.Torrents, DownloadOrganizer.Categorize("kali-linux-2026.3-installer-netinst-amd64.iso.torrent"));

    [Fact]
    public void Unknown_ClassifiesAsOther() => Assert.Equal(DownloadOrganizer.Other, DownloadOrganizer.Categorize("mystery.weirdext"));

    [Fact]
    public void TorrentPayload_Iso_ClassifiesAsDiskImages_NotTorrents()
        => Assert.Equal(DownloadOrganizer.DiskImages,
            DownloadOrganizer.Categorize("kali-linux-2026.3-installer-netinst-amd64.iso", isTorrentPayload: true));

    [Fact]
    public void UbuntuIsoViaAddUrl_ClassifiesAsDiskImages()
        => Assert.Equal(DownloadOrganizer.DiskImages,
            DownloadOrganizer.Categorize("ubuntu-26.04.1-desktop-amd64.iso",
                "application/x-iso9660-image"));

    // ---- compound extensions ----

    [Theory]
    [InlineData("archive.tar.gz", DownloadOrganizer.Compressed)]
    [InlineData("archive.tar.bz2", DownloadOrganizer.Compressed)]
    [InlineData("archive.tar.xz", DownloadOrganizer.Compressed)]
    [InlineData("archive.tar.zst", DownloadOrganizer.Compressed)]
    public void CompoundExtensions_ClassifyCorrectly(string name, string category)
        => Assert.Equal(category, DownloadOrganizer.Categorize(name));

    // ---- mime typing ----

    [Theory]
    [InlineData("report", "application/pdf", DownloadOrganizer.Documents)]
    [InlineData("clip", "video/mp4", DownloadOrganizer.Videos)]
    [InlineData("song", "audio/mpeg", DownloadOrganizer.Audio)]
    [InlineData("pic", "image/png", DownloadOrganizer.Images)]
    [InlineData("data", "text/csv", DownloadOrganizer.CodeData)]
    public void MimeOnly_ClassifiesWhenFileNameCarriesNothing(string name, string mime, string category)
        => Assert.Equal(category, DownloadOrganizer.Categorize(name, mime));

    [Fact]
    public void MimeDoesNotDriveTorrents()
        => Assert.NotEqual(DownloadOrganizer.Torrents,
            DownloadOrganizer.Categorize("payload.iso", "application/octet-stream", isTorrentPayload: true));

    // ---- folder resolution & creation ----

    [Fact]
    public void ResolveCategoryDirectory_CreatesFolderOnFirstUse()
    {
        var root = NewRoot();
        var dir = DownloadOrganizer.ResolveCategoryDirectory(root, DownloadOrganizer.DiskImages, null, out var error);
        Assert.Null(error);
        Assert.True(Directory.Exists(dir));
        Assert.Equal(Path.Combine(root, "Disk Images"), dir);
    }

    [Fact]
    public void ResolveCategoryDirectory_BadOverride_StaysInsideRoot()
    {
        var root = NewRoot();
        var dir = DownloadOrganizer.ResolveCategoryDirectory(root, DownloadOrganizer.Other,
            new Dictionary<string, string> { [DownloadOrganizer.Other] = "..\\escape" }, out var error);
        Assert.True(DownloadOrganizer.IsInsideRoot(root, Path.GetFullPath(dir)),
            "override must never move the folder outside the root");
        Assert.True(Directory.Exists(dir));
    }

    [Fact]
    public void FolderOverride_IsRespectedAndCreated()
    {
        var root = NewRoot();
        var dir = DownloadOrganizer.ResolveCategoryDirectory(root, DownloadOrganizer.Documents,
            new Dictionary<string, string> { [DownloadOrganizer.Documents] = "Paperwork" }, out var error);
        Assert.Null(error);
        Assert.Equal(Path.Combine(root, "Paperwork"), dir);
        Assert.True(Directory.Exists(dir));
    }

    [Fact]
    public void GeneralCategory_ResolvesToRootDirectly()
    {
        var root = NewRoot();
        var dir = DownloadOrganizer.ResolveCategoryDirectory(root, "General", null, out var error, createDirectory: false);
        Assert.Null(error);
        Assert.Equal(Path.GetFullPath(root), Path.GetFullPath(dir));
        Assert.Equal("", DownloadOrganizer.DefaultFolderNameFor("General"));
    }

    [Fact]
    public void DefaultFolderNames_CoverAllCategories()
    {
        foreach (var category in DownloadOrganizer.Categories)
        {
            Assert.True(DownloadOrganizer.DefaultFolderNames.ContainsKey(category), category);
            Assert.False(string.IsNullOrWhiteSpace(DownloadOrganizer.DefaultFolderNameFor(category)), category);
        }
    }

    // ---- safety: sanitize, traversal ----

    [Theory]
    [InlineData("report.pdf", "report.pdf")]
    [InlineData(".hidden", "hidden")]
    [InlineData("file<>:\"|?*.exe", "file_______.exe")]
    [InlineData("trailing ...", "trailing")]
    [InlineData("  spaced name.png", "spaced name.png")]
    public void SanitizeFileName_ProducesSafeSingleSegment(string input, string expected)
        => Assert.Equal(expected, DownloadOrganizer.SanitizeFileName(input, "fallback"));

    [Theory]
    [InlineData("..\\..\\evil.exe")]
    [InlineData("..\\evil.exe")]
    [InlineData("/etc/passwd")]
    [InlineData("C:\\abs\\path\\file.exe")]
    [InlineData("..\\foo\\name.zip")]
    public void SanitizeFileName_StripsTraversalAndSeparators(string input)
    {
        var sanitized = DownloadOrganizer.SanitizeFileName(input, "fallback");
        Assert.DoesNotContain('\\', sanitized);
        Assert.DoesNotContain('/', sanitized);
        Assert.DoesNotContain(':', sanitized);
        Assert.DoesNotContain("..", sanitized);
        Assert.NotEqual("fallback", sanitized);
    }

    [Theory]
    [InlineData("CON", "_CON")]
    [InlineData("NUL.txt", "_NUL.txt")]
    [InlineData("COM1", "_COM1")]
    public void SanitizeFileName_PrefixesReservedDeviceNames(string input, string expectedPrefix)
        => Assert.StartsWith(expectedPrefix, DownloadOrganizer.SanitizeFileName(input, "fallback"));

    [Fact]
    public void IsInsideRoot_EnforcesRootBoundary()
    {
        var root = NewRoot();
        Assert.True(DownloadOrganizer.IsInsideRoot(root, Path.Combine(root, "file.iso")));
        Assert.True(DownloadOrganizer.IsInsideRoot(root, Path.Combine(root, "sub", "file.iso")));
        Assert.True(DownloadOrganizer.IsInsideRoot(root, root));
        Assert.False(DownloadOrganizer.IsInsideRoot(root, Path.GetFullPath(Path.Combine(root, "..\\outside.iso"))));
        Assert.False(DownloadOrganizer.IsInsideRoot(root, @"C:\Windows\System32"));
    }

    [Fact]
    public void NextFreeName_PicksFirstFreeSuffix()
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "a.iso", "a (1).iso" };
        Assert.Equal("a (2).iso", DownloadOrganizer.NextFreeName(taken, "a.iso"));
    }
}
