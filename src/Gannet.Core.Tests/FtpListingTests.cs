using Gannet.Core.Engine;

namespace Gannet.Core.Tests;

[Collection("LoopbackSerial")]
public class FtpListingTests
{
    private static readonly byte[] NoContent = [];

    // --- MLSD parser -------------------------------------------------------

    [Fact]
    public void Mlsd_ParsesFilesDirectoriesSymlinksAndSkipsParents()
    {
        var text = string.Join("\r\n",
            "type=dir;size=0;modify=20261028120000; docs",
            "type=file;size=123;modify=20261028120500; report final.pdf",
            "type=OS.unix=slink:/etc/passwd;size=11;modify=20261028121000; latest",
            "type=cdir;modify=20261028120000; .",
            "type=pdir;modify=20261028120000; ..");

        var result = FtpListingParser.ParseMlsd(text, "/pub");

        Assert.Empty(result.Issues);
        Assert.False(result.Truncated);
        Assert.Equal(3, result.Entries.Count);

        var directory = Assert.Single(result.Entries, entry => entry.IsDirectory);
        Assert.Equal("docs", directory.Name);
        Assert.Equal("/pub/docs", directory.Path);
        Assert.Equal(0L, directory.Size!.Value);

        var file = Assert.Single(result.Entries, entry => entry.Name == "report final.pdf");
        Assert.False(file.IsDirectory);
        Assert.Equal("/pub/report final.pdf", file.Path);
        Assert.Equal(123L, file.Size!.Value);
        Assert.Equal("Wed, 28 Oct 2026 12:05:00 GMT", file.LastModifiedText);

        var link = Assert.Single(result.Entries, entry => entry.Name == "latest");
        Assert.True(link.IsSymbolicLink);
        Assert.False(link.IsDirectory);
        Assert.Equal("/pub/latest", link.Path);
    }

    [Fact]
    public void Mlsd_MalformedLinesBecomeIssuesAndNeverEntries()
    {
        var text = string.Join("\n",
            "no separator here",
            "size=10; nameless",
            "type=file;size=abc; broken-size",
            "type=file;size=10; bad/name",
            "type=file;size=10; bad\\name",
            "type=file;size=10; bad\0name");

        var result = FtpListingParser.ParseMlsd(text, "/pub");

        Assert.Empty(result.Entries);
        Assert.Equal(6, result.Issues.Count);
        Assert.False(result.Truncated);
    }

    [Fact]
    public void Mlsd_EntryLimitMarksTruncated()
    {
        var lines = Enumerable.Range(0, FtpListingParser.MaxEntries + 2)
            .Select(index => $"type=file;size={index}; limit-{index}.bin")
            .ToArray();

        var result = FtpListingParser.ParseMlsd(lines, "/pub");

        Assert.True(result.Truncated);
        Assert.Equal(FtpListingParser.MaxEntries, result.Entries.Count);
        Assert.Contains(result.Issues, issue => issue.Contains("limit", StringComparison.OrdinalIgnoreCase));
    }

    // --- LIST parser -------------------------------------------------------

    [Fact]
    public void List_Unix_ParsesDirectoriesFilesSpacesAndSymlinks()
    {
        var text = string.Join("\r\n",
            "total 5",
            "drwxr-xr-x    2 owner group        4096 Oct 28 12:00 docs",
            "-rw-r--r--    1 owner group     1234567 Oct 28  2025 annual report.pdf",
            "lrwxrwxrwx    1 owner group          11 Oct 28 12:00 latest -> /srv/file.bin",
            "drwxr-xr-x 1 owner group 0 Oct 28 09:30 folder with spaces",
            "drwxr-xr-x 1 owner group 0 Oct 28 09:30 .",
            "drwxr-xr-x 1 owner group 0 Oct 28 09:30 ..");

        var result = FtpListingParser.ParseList(text, "/pub",
            new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero));

        Assert.Empty(result.Issues);
        Assert.Equal(4, result.Entries.Count);

        var docs = Assert.Single(result.Entries, entry => entry.Name == "docs");
        Assert.True(docs.IsDirectory);
        Assert.Equal("/pub/docs", docs.Path);

        var report = Assert.Single(result.Entries, entry => entry.Name == "annual report.pdf");
        Assert.False(report.IsDirectory);
        Assert.Equal(1234567L, report.Size!.Value);
        Assert.Equal(2025, report.Modified!.Value.Year);
        Assert.Equal("Tue, 28 Oct 2025 00:00:00 GMT", report.LastModifiedText);

        var link = Assert.Single(result.Entries, entry => entry.Name == "latest");
        Assert.True(link.IsSymbolicLink);
        Assert.Equal("/pub/latest", link.Path);

        Assert.Single(result.Entries, entry => entry.Name == "folder with spaces");
    }

    [Fact]
    public void List_Windows_ParsesDirFileAndAmPmTimes()
    {
        var text = string.Join("\r\n",
            "10-28-26  12:00PM       <DIR>          docs",
            "10-28-26  12:00PM             1234567 annual report.pdf",
            "10/28/2026  01:05 AM              42 data file.bin");

        var result = FtpListingParser.ParseList(text, "/pub",
            new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero));

        Assert.Empty(result.Issues);
        Assert.Equal(3, result.Entries.Count);

        var docs = Assert.Single(result.Entries, entry => entry.Name == "docs");
        Assert.True(docs.IsDirectory);
        Assert.Null(docs.Size);

        var report = Assert.Single(result.Entries, entry => entry.Name == "annual report.pdf");
        Assert.False(report.IsDirectory);
        Assert.Equal(1234567L, report.Size!.Value);
        Assert.Equal(new DateTimeOffset(2026, 10, 28, 12, 0, 0, TimeSpan.Zero), report.Modified);

        var data = Assert.Single(result.Entries, entry => entry.Name == "data file.bin");
        Assert.Equal(42L, data.Size!.Value);
        Assert.Equal(new DateTimeOffset(2026, 10, 28, 1, 5, 0, TimeSpan.Zero), data.Modified);
    }

    [Fact]
    public void List_UnknownShapesAreIssuesAndTotalOnlyIsAnEmptyDirectory()
    {
        var invalid = FtpListingParser.ParseList(
            "garbage that is not a listing\n-rw-r--r-- 1 o g 10 Oct 32 12:00 bad-date.txt",
            "/pub");
        Assert.Empty(invalid.Entries);
        Assert.Equal(2, invalid.Issues.Count);

        var empty = FtpListingParser.ParseList("total 0\r\n", "/pub");
        Assert.Empty(empty.Entries);
        Assert.Empty(empty.Issues);
    }

    [Fact]
    public void List_YearlessFutureDateRollsBackOneYear()
    {
        var result = FtpListingParser.ParseList(
            "-rw-r--r-- 1 owner group 10 Dec 31 12:00 old.txt",
            "/pub",
            new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero));

        var entry = Assert.Single(result.Entries);
        Assert.Equal(2025, entry.Modified?.Year);
    }

    [Fact]
    public void List_UnsupportedFileTypesBecomeIssues()
    {
        var result = FtpListingParser.ParseList(
            "crw-rw-rw- 1 owner group 0 Oct 28 12:00 device\n" +
            "brw-rw-rw- 1 owner group 0 Oct 28 12:00 block",
            "/pub");

        Assert.Empty(result.Entries);
        Assert.Equal(2, result.Issues.Count);
    }

    // --- Client ------------------------------------------------------------

    [Fact]
    public async Task ListAsync_MlsdSuccessUsesMlsdOnly()
    {
        await using var server = new FtpTestServer(NoContent, entries:
        [
            new FtpTestServer.FtpTestEntry("docs", IsDirectory: true),
            new FtpTestServer.FtpTestEntry("file one.txt", IsDirectory: false, Size: 42),
            new FtpTestServer.FtpTestEntry("latest", IsDirectory: false, Size: 3, IsSymlink: true)
        ]);

        var result = await FtpListingClient.ListAsync(
            new Uri($"ftp://127.0.0.1:{server.Port}/pub/"));

        Assert.Equal(FtpListingMode.Mlsd, result.Mode);
        Assert.Equal(3, result.Entries.Count);
        Assert.Equal(1, server.MlsdCommands);
        Assert.Equal(0, server.ListCommands);
        Assert.Equal(0, server.Transfers);
        Assert.Contains(result.Entries, entry => entry.Name == "file one.txt" && entry.Size == 42);
        Assert.Contains(result.Entries, entry => entry.Name == "latest" && entry.IsSymbolicLink);
        Assert.All(result.Entries, entry => Assert.StartsWith("/pub/", entry.Path));
    }

    [Fact]
    public async Task ListAsync_MlsdRefusedFallsBackToListOnce()
    {
        await using var server = new FtpTestServer(NoContent, refuseMlsd: true, entries:
        [
            new FtpTestServer.FtpTestEntry("docs", IsDirectory: true),
            new FtpTestServer.FtpTestEntry("report final.pdf", IsDirectory: false, Size: 123)
        ]);

        var result = await FtpListingClient.ListAsync(
            new Uri($"ftp://127.0.0.1:{server.Port}/pub/"));

        Assert.Equal(FtpListingMode.List, result.Mode);
        Assert.Equal(2, result.Entries.Count);
        Assert.Equal(1, server.MlsdCommands);
        Assert.Equal(1, server.ListCommands);
        Assert.Equal(2, server.ListingCommands);
        Assert.Contains(result.Entries, entry => entry.Name == "report final.pdf");
    }

    [Fact]
    public async Task ListAsync_MlsdRejectedWith550DoesNotFallBack()
    {
        await using var server = new FtpTestServer(NoContent, refuseMlsd: true,
            mlsdRefusalCode: 550, entries:
        [
            new FtpTestServer.FtpTestEntry("file.bin", IsDirectory: false, Size: 1)
        ]);

        await Assert.ThrowsAsync<FtpProtocolException>(() =>
            FtpListingClient.ListAsync(new Uri($"ftp://127.0.0.1:{server.Port}/pub/")));

        Assert.Equal(1, server.MlsdCommands);
        Assert.Equal(0, server.ListCommands);
    }

    [Fact]
    public async Task ListAsync_UsesSuppliedCredentials()
    {
        await using var server = new FtpTestServer(NoContent, entries:
        [
            new FtpTestServer.FtpTestEntry("file.bin", IsDirectory: false, Size: 1)
        ]);

        await FtpListingClient.ListAsync(
            new Uri($"ftp://127.0.0.1:{server.Port}/pub/"),
            new FtpCredentials("listing-user", "listing-pass"));

        Assert.Contains("listing-user", server.Users);
        Assert.Contains("listing-pass", server.Passwords);
    }

    [Fact]
    public async Task ListAsync_ActiveModeWorksWhenPassiveIsRefused()
    {
        await using var server = new FtpTestServer(NoContent, refusePassive: true, entries:
        [
            new FtpTestServer.FtpTestEntry("docs", IsDirectory: true),
            new FtpTestServer.FtpTestEntry("file.bin", IsDirectory: false, Size: 7)
        ]);

        var result = await FtpListingClient.ListAsync(
            new Uri($"ftp://127.0.0.1:{server.Port}/pub/"));

        Assert.Equal(FtpListingMode.Mlsd, result.Mode);
        Assert.Equal(2, result.Entries.Count);
        Assert.True(server.PortCommands > 0);
    }

    [Fact]
    public async Task ListAsync_CancellationStopsTheListing()
    {
        await using var server = new FtpTestServer(NoContent, listingDelayMs: 1500, entries:
        [
            new FtpTestServer.FtpTestEntry("file.bin", IsDirectory: false, Size: 1)
        ]);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            FtpListingClient.ListAsync(new Uri($"ftp://127.0.0.1:{server.Port}/pub/"),
                credentials: null, ct: cts.Token));
    }

    [Fact]
    public async Task ListAsync_RejectsNonFtpUrls()
    {
        await Assert.ThrowsAsync<ArgumentException>(() =>
            FtpListingClient.ListAsync(new Uri("https://example.test/pub/")));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            FtpListingClient.ListAsync(new Uri("file:///C:/pub/")));
    }

    [Fact]
    public async Task ListAsync_MalformedListingSurfaceIssues()
    {
        await using var server = new FtpTestServer(NoContent,
            listingOverride: "not a fact line\r\ntype=file;size=5; good.bin\r\n");

        var result = await FtpListingClient.ListAsync(
            new Uri($"ftp://127.0.0.1:{server.Port}/pub/"));

        var entry = Assert.Single(result.Entries);
        Assert.Equal("good.bin", entry.Name);
        var issue = Assert.Single(result.Issues);
        Assert.Contains("Line 1", issue);
    }
}
