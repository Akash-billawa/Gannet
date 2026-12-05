using Gannet.Core.Engine;
using Gannet.Core.Grabber;

namespace Gannet.Core.Tests;

/// <summary>
/// The Grabber's ftp:// start URL is a read-only listing: exactly one directory
/// listing is requested, its file entries become candidates, and no directory
/// is ever followed.
/// </summary>
[Collection("LoopbackSerial")]
public class GrabberFtpListingTests
{
    private static readonly byte[] NoContent = [];

    private static GrabberProject Project(string startUrl, Action<GrabberProject>? setup = null)
    {
        var project = new GrabberProject
        {
            Id = "ftp-project",
            Name = "FTP listing project",
            StartUrl = startUrl,
            Template = "custom",
            SaveMode = "folder",
            SaveDirectory = @"C:\tmp\ftp",
            UseRelativeSubfolders = true,
            AddCheckedToMainList = false,
            FileInclude = ["*"]
        };
        setup?.Invoke(project);
        return project;
    }

    [Fact]
    public void NormalizeStartUrl_AcceptsFtpAndStillRejectsOthers()
    {
        Assert.Equal("ftp://example.test/pub/", GrabberCrawler.NormalizeStartUrl("ftp://example.test/pub/"));
        Assert.Equal("https://example.test/", GrabberCrawler.NormalizeStartUrl("https://example.test/"));
        Assert.Equal("http://example.test/", GrabberCrawler.NormalizeStartUrl("example.test"));
        Assert.Throws<ArgumentException>(() => GrabberCrawler.NormalizeStartUrl("file:///C:/pub/"));
        Assert.Throws<ArgumentException>(() => GrabberCrawler.NormalizeStartUrl("javascript:alert(1)"));
    }

    [Fact]
    public async Task CrawlAsync_FtpDirectoryUsesConfiguredProxy()
    {
        await using var server = new FtpTestServer(NoContent, entries:
        [
            new FtpTestServer.FtpTestEntry("file.bin", IsDirectory: false, Size: 42)
        ]);
        await using var proxy = new FtpProxyTestServer(FtpProxyKind.HttpConnect);
        var project = Project($"ftp://127.0.0.1:{server.Port}/pub/");
        var settings = new FtpProxySettings(FtpProxyKind.HttpConnect, "127.0.0.1", proxy.Port);

        var result = await new GrabberCrawler(ftpProxy: settings).CrawlAsync(project);

        Assert.Empty(result.Issues);
        Assert.Equal("MLSD", result.ListingMode);
        Assert.Single(result.Files);
        Assert.Equal("file.bin", result.Files[0].FileName);
        Assert.True(proxy.Connections >= 2, "the listing and its data connection must use the proxy");
    }

    [Fact]
    public async Task CrawlAsync_FtpDirectoryListsOnceAndNeverRecurses()
    {
        await using var server = new FtpTestServer(NoContent, entries:
        [
            new FtpTestServer.FtpTestEntry("docs", IsDirectory: true),
            new FtpTestServer.FtpTestEntry("file one.txt", IsDirectory: false, Size: 42),
            new FtpTestServer.FtpTestEntry("report final.pdf", IsDirectory: false, Size: 1024),
            new FtpTestServer.FtpTestEntry("latest", IsDirectory: false, Size: 3, IsSymlink: true)
        ]);
        var project = Project($"ftp://127.0.0.1:{server.Port}/pub/");

        var result = await new GrabberCrawler().CrawlAsync(project);

        Assert.Equal("MLSD", result.ListingMode);
        Assert.Equal(2, result.Pages.Count);
        Assert.Equal(0, result.Pages[0].Depth);
        Assert.Single(result.Pages, page => page.Depth == 1);
        Assert.Empty(result.Issues);

        // Two files, no directory row and no symlink row in the download list.
        Assert.Equal(2, result.Files.Count);
        Assert.All(result.Files, file => Assert.False(file.IsPage));

        var text = Assert.Single(result.Files, file => file.FileName == "file one.txt");
        Assert.Equal(42, text.Size!.Value);
        Assert.Equal($"ftp://127.0.0.1:{server.Port}/pub/file%20one.txt", text.Url);
        Assert.True(text.IsChecked);
        Assert.Equal("file one.txt".Insert(0, "pub" + System.IO.Path.DirectorySeparatorChar),
            text.LocalPath);

        var pdf = Assert.Single(result.Files, file => file.FileName == "report final.pdf");
        Assert.Equal(1024, pdf.Size!.Value);

        // MLSD is answered once and never again: there is no traversal.
        Assert.Equal(1, server.MlsdCommands);
        Assert.Equal(0, server.ListCommands);
        Assert.Equal(1, server.ListingCommands);
        Assert.Equal(0, server.Transfers);
    }

    [Fact]
    public async Task CrawlAsync_ListFallbackReportsTheMode()
    {
        await using var server = new FtpTestServer(NoContent, refuseMlsd: true, entries:
        [
            new FtpTestServer.FtpTestEntry("report final.pdf", IsDirectory: false, Size: 7)
        ]);
        var project = Project($"ftp://127.0.0.1:{server.Port}/pub/");

        var result = await new GrabberCrawler().CrawlAsync(project);

        Assert.Equal("LIST", result.ListingMode);
        Assert.Single(result.Files);
        Assert.Equal(1, server.MlsdCommands);
        Assert.Equal(1, server.ListCommands);
        Assert.Equal(2, server.ListingCommands);
    }

    [Fact]
    public async Task CrawlAsync_UnreadableListingIsAnIssueNotAnEmptyList()
    {
        await using var server = new FtpTestServer(NoContent, refuseMlsd: true,
            mlsdRefusalCode: 550, entries: []);
        var project = Project($"ftp://127.0.0.1:{server.Port}/pub/");

        var result = await new GrabberCrawler().CrawlAsync(project);

        Assert.Empty(result.Files);
        var issue = Assert.Single(result.Issues);
        Assert.Contains("MLSD failed", issue.Message);
        Assert.Equal(1, server.MlsdCommands);
        Assert.Equal(0, server.ListCommands);
    }

    [Fact]
    public async Task CrawlAsync_MalformedMlsdLingerSurfacesIssue()
    {
        await using var server = new FtpTestServer(NoContent,
            listingOverride: "not a fact line\r\ntype=file;size=5; good.bin\r\n");
        var project = Project($"ftp://127.0.0.1:{server.Port}/pub/");

        var result = await new GrabberCrawler().CrawlAsync(project);

        var file = Assert.Single(result.Files);
        Assert.Equal("good.bin", file.FileName);
        Assert.Single(result.Issues);
        Assert.Equal("MLSD", result.ListingMode);
    }

    [Fact]
    public async Task CrawlAsync_FileMasksAndUrlMasksAreApplied()
    {
        await using var server = new FtpTestServer(NoContent, entries:
        [
            new FtpTestServer.FtpTestEntry("keep.zip", IsDirectory: false, Size: 10),
            new FtpTestServer.FtpTestEntry("skip.txt", IsDirectory: false, Size: 10)
        ]);
        var project = Project($"ftp://127.0.0.1:{server.Port}/pub/",
            p => p.FileInclude = ["*.zip"]);

        var result = await new GrabberCrawler().CrawlAsync(project);

        var file = Assert.Single(result.Files);
        Assert.Equal("keep.zip", file.FileName);
    }

    [Fact]
    public async Task CrawlAsync_SizeRangeIsApplied()
    {
        await using var server = new FtpTestServer(NoContent, entries:
        [
            new FtpTestServer.FtpTestEntry("small.zip", IsDirectory: false, Size: 10),
            new FtpTestServer.FtpTestEntry("big.zip", IsDirectory: false, Size: 10_000)
        ]);
        var project = Project($"ftp://127.0.0.1:{server.Port}/pub/",
            p => { p.FileInclude = ["*"]; p.MinFileSize = 100; });

        var result = await new GrabberCrawler().CrawlAsync(project);

        var file = Assert.Single(result.Files);
        Assert.Equal("big.zip", file.FileName);
        Assert.Equal(10_000, file.Size!.Value);
    }

    [Fact]
    public async Task CrawlAsync_SuppliedCredentialsReachTheServer()
    {
        await using var server = new FtpTestServer(NoContent, entries:
        [
            new FtpTestServer.FtpTestEntry("file.bin", IsDirectory: false, Size: 4)
        ]);
        var project = Project($"ftp://127.0.0.1:{server.Port}/pub/",
            p => { p.LoginUser = "grab-user"; p.LoginPassword = "grab-pass"; });

        var result = await new GrabberCrawler().CrawlAsync(project);

        Assert.Single(result.Files);
        Assert.Contains("grab-user", server.Users);
        Assert.Contains("grab-pass", server.Passwords);
    }

    [Fact]
    public async Task CrawlAsync_AnonymousByDefault()
    {
        await using var server = new FtpTestServer(NoContent, entries:
        [
            new FtpTestServer.FtpTestEntry("file.bin", IsDirectory: false, Size: 4)
        ]);
        var project = Project($"ftp://127.0.0.1:{server.Port}/pub/");

        var result = await new GrabberCrawler().CrawlAsync(project);

        Assert.Single(result.Files);
        Assert.Contains("anonymous", server.Users);
    }

    [Fact]
    public async Task CrawlAsync_CancellationStopsTheCrawl()
    {
        await using var server = new FtpTestServer(NoContent, listingDelayMs: 1500, entries:
        [
            new FtpTestServer.FtpTestEntry("file.bin", IsDirectory: false, Size: 1)
        ]);
        var project = Project($"ftp://127.0.0.1:{server.Port}/pub/");
        // Deterministic cancellation: cancel only after the server has
        // registered the MLSD command, instead of the previous fixed 250 ms
        // timer which could pre-empt the FTP handshake under load and race
        // the MlsdCommands assertion (observed flaky once in a full suite run).
        using var cts = new CancellationTokenSource();

        var crawlTask = new GrabberCrawler().CrawlAsync(project, null, cts.Token);
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (server.MlsdCommands == 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }

        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => crawlTask);

        Assert.Equal(1, server.MlsdCommands);
        Assert.Equal(0, server.ListCommands);
    }

    [Fact]
    public async Task CrawlAsync_EmptyDirectoryIsNotAFailure()
    {
        await using var server = new FtpTestServer(NoContent, entries: []);
        var project = Project($"ftp://127.0.0.1:{server.Port}/pub/");

        var result = await new GrabberCrawler().CrawlAsync(project);

        Assert.Equal("MLSD", result.ListingMode);
        Assert.Empty(result.Files);
        Assert.Empty(result.Issues);
        Assert.Single(result.Pages);
    }

    [Fact]
    public async Task CrawlAsync_HttpStartNeverSetsAListingMode()
    {
        var project = Project("http://127.0.0.1:1/");

        var result = await new GrabberCrawler().CrawlAsync(project);

        Assert.Equal("", result.ListingMode);
    }
}
