using ReaDM.Core.Grabber;

namespace ReaDM.Core.Tests;

public class GrabberSyncTests
{
    private static GrabberFile File(long? size, string modified = "", string etag = "")
        => new()
        {
            Url = "https://example.test/file.bin",
            FileName = "file.bin",
            Size = size,
            LastModified = modified,
            ETag = etag
        };

    [Fact]
    public void MissingStamp_ComparesOnlyTheSize()
    {
        Assert.True(GrabberSync.NeedsDownload(
            File(100), "downloads/file.bin", 99, null));
        Assert.False(GrabberSync.NeedsDownload(
            File(100), "downloads/file.bin", 100, null));
    }

    [Fact]
    public void MissingLocalFile_IsAlwaysReportedByTheShellButTheCoreUsesSize()
    {
        // The Core rule is size based; the Shell checks File.Exists before it
        // calls this. An unknown remote size is always a download.
        Assert.True(GrabberSync.NeedsDownload(
            File(null), "downloads/file.bin", 0, null));
    }

    [Fact]
    public void RecordedStamp_UnchangedMetadataDoesNotDownload()
    {
        var remote = File(100, "Thu, 29 Oct 2026 09:00:00 GMT", "\"abc\"");
        var stamp = new GrabberFileStamp(100,
            "Thu, 29 Oct 2026 09:00:00 GMT", "\"abc\"", "downloads/file.bin");

        Assert.False(GrabberSync.NeedsDownload(remote, "downloads/file.bin", 100, stamp));
    }

    [Fact]
    public void RecordedStamp_DetectsSizeEtagAndDateChanges()
    {
        var stamp = new GrabberFileStamp(100,
            "Thu, 29 Oct 2026 09:00:00 GMT", "abc", "downloads/file.bin");

        Assert.True(GrabberSync.NeedsDownload(
            File(101, "Thu, 29 Oct 2026 09:00:00 GMT", "abc"),
            "downloads/file.bin", 100, stamp));
        Assert.True(GrabberSync.NeedsDownload(
            File(100, "Thu, 29 Oct 2026 10:00:00 GMT", "abc"),
            "downloads/file.bin", 100, stamp));
        Assert.True(GrabberSync.NeedsDownload(
            File(100, "Thu, 29 Oct 2026 09:00:00 GMT", "def"),
            "downloads/file.bin", 100, stamp));
    }

    [Fact]
    public void RecordedStamp_ForAnotherTargetDownloadsAgain()
    {
        var stamp = new GrabberFileStamp(100, "", "", "downloads/old.bin");

        Assert.True(GrabberSync.NeedsDownload(
            File(100), "downloads/new.bin", 100, stamp));
    }

    [Fact]
    public void RecordedStamp_LostValidatorsDownloadsOnce()
    {
        var stamp = new GrabberFileStamp(100,
            "Thu, 29 Oct 2026 09:00:00 GMT", "abc", "downloads/file.bin");

        Assert.True(GrabberSync.NeedsDownload(
            File(100), "downloads/file.bin", 100, stamp));
    }

    [Fact]
    public void Stamp_CarriesTheRemoteValidatorsAndLocalPath()
    {
        var stamp = GrabberSync.Stamp(
            File(100, "Thu, 29 Oct 2026 09:00:00 GMT", "abc"),
            "downloads/file.bin");

        Assert.Equal(100, stamp.Size);
        Assert.Equal("Thu, 29 Oct 2026 09:00:00 GMT", stamp.LastModified);
        Assert.Equal("abc", stamp.ETag);
        Assert.Equal("downloads/file.bin", stamp.LocalPath);
    }
}
