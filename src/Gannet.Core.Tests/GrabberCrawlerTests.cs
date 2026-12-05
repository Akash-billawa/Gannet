using Gannet.Core.Grabber;

namespace Gannet.Core.Tests;

public class GrabberCrawlerTests
{
    private static GrabberProject Project(string startUrl, int levels = 0, int otherLevels = 0)
        => new()
        {
            StartUrl = startUrl,
            CurrentSiteLevels = levels,
            OtherSiteLevels = otherLevels,
            RequestDelayMs = 0,
            MaxConcurrentRequests = 2,
            MaxPages = 100,
            MaxFiles = 100,
            RespectRobots = false,
            SameSiteFilesOnly = true,
            FileInclude = ["*"]
        };

    [Fact]
    public async Task Crawl_ExploresStartAndDirectPages_AndCollectsFiles()
    {
        using var server = new GrabberTestServer();
        server.Html("/", GrabberTestServer.Page("Home", """
            <a href="/page1.html">Page One</a>
            <a href="/files/doc.pdf">Doc</a>
            <img src="/img/a.png">
            <a href="mailto:x@example.com">mail</a>
            <a href="javascript:void(0)">js</a>
            """));
        server.Html("/page1.html", GrabberTestServer.Page("One", """
            <img src="/img/b.jpg">
            <a href="/page2.html">Two</a>
            """));
        server.Html("/page2.html", GrabberTestServer.Page("Two", ""));
        server.File("/files/doc.pdf", new byte[300], "application/pdf");
        server.File("/img/a.png", new byte[100], "image/png");
        server.File("/img/b.jpg", new byte[200], "image/jpeg");

        var project = Project(server.BaseUrl + "/", levels: 1);
        project.FileInclude = ["*.pdf", "*.png", "*.jpg"];

        var result = await new GrabberCrawler().CrawlAsync(project);

        Assert.False(result.Truncated);
        Assert.Equal(2, result.Pages.Count);
        Assert.Equal(0, result.Pages[0].Depth);
        Assert.Equal(1, result.Pages[1].Depth);
        Assert.Equal("Home", result.Pages[0].Title);

        Assert.Equal(3, result.Files.Count);
        var pdf = result.Files.Single(file => file.FileName == "doc.pdf");
        Assert.Equal(300, pdf.Size);
        Assert.Equal("application/pdf", pdf.ContentType);
        Assert.Equal(server.BaseUrl + "/", pdf.Referrer);
        Assert.All(result.Files, file => Assert.False(file.IsPage));
        Assert.All(result.Files, file => Assert.False(string.IsNullOrEmpty(file.LocalPath)));
        Assert.Empty(result.Issues);
    }

    [Fact]
    public async Task Crawl_LevelTwo_ExploresGrandchildPage()
    {
        using var server = new GrabberTestServer();
        server.Html("/", """<a href="/page1.html">One</a>""");
        server.Html("/page1.html", """<a href="/page2.html">Two</a>""");
        server.Html("/page2.html", GrabberTestServer.Page("Two", ""));

        var project = Project(server.BaseUrl + "/", levels: 2);
        project.FileInclude = ["*.png"];

        var result = await new GrabberCrawler().CrawlAsync(project);

        Assert.Equal(3, result.Pages.Count);
        Assert.Equal(new[] { 0, 1, 2 }, result.Pages.Select(page => page.Depth));
    }

    [Fact]
    public async Task FileMasksAndSizeRange_FilterTheResult()
    {
        using var server = new GrabberTestServer();
        server.Html("/", """
            <img src="/img/small.png">
            <a href="/files/big.bin">big</a>
            """);
        server.File("/img/small.png", new byte[10], "image/png");
        server.File("/files/big.bin", new byte[5000], "application/octet-stream");

        var project = Project(server.BaseUrl + "/");
        project.FileInclude = ["*.png", "*.bin"];
        project.MinFileSize = 100;

        var result = await new GrabberCrawler().CrawlAsync(project);

        var file = Assert.Single(result.Files);
        Assert.Equal("big.bin", file.FileName);
        Assert.Equal(5000, file.Size);
    }

    [Fact]
    public async Task ExcludeMask_WinsOverIncludeMask()
    {
        using var server = new GrabberTestServer();
        server.Html("/", """
            <img src="/img/keep.png">
            <img src="/img/drop.png">
            """);
        server.File("/img/keep.png", new byte[10], "image/png");
        server.File("/img/drop.png", new byte[11], "image/png");

        var project = Project(server.BaseUrl + "/");
        project.FileInclude = ["*.png"];
        project.FileExclude = ["drop*"];

        var result = await new GrabberCrawler().CrawlAsync(project);

        var file = Assert.Single(result.Files);
        Assert.Equal("keep.png", file.FileName);
    }

    [Fact]
    public async Task HeadRejected_FallsBackToRangeGetForSize()
    {
        using var server = new GrabberTestServer();
        server.Html("/", """<a href="/files/nohead.bin">no head</a>""");
        server.File("/files/nohead.bin", new byte[4321], "application/octet-stream", head: false);

        var project = Project(server.BaseUrl + "/");
        project.FileInclude = ["*.bin"];

        var result = await new GrabberCrawler().CrawlAsync(project);

        var file = Assert.Single(result.Files);
        Assert.Equal(4321, file.Size);
    }

    [Fact]
    public async Task RobotsTxt_BlocksMarkedPagesAndFiles_WhenEnabled()
    {
        using var server = new GrabberTestServer();
        server.Robots("User-agent: *\nDisallow: /private/\n");
        server.Html("/", """
            <a href="/private/hidden.html">hidden</a>
            <a href="/private/x.zip">x</a>
            <a href="/open/y.zip">y</a>
            <img src="/open/p.png">
            """);
        server.Html("/private/hidden.html", GrabberTestServer.Page("Hidden", ""));
        server.File("/private/x.zip", new byte[10], "application/zip");
        server.File("/open/y.zip", new byte[20], "application/zip");
        server.File("/open/p.png", new byte[30], "image/png");

        var project = Project(server.BaseUrl + "/", levels: 1);
        project.FileInclude = ["*.zip", "*.png"];
        project.RespectRobots = true;

        var result = await new GrabberCrawler().CrawlAsync(project);

        Assert.Single(result.Pages);
        Assert.Equal(2, result.Files.Count);
        Assert.Contains(result.Files, file => file.FileName == "y.zip");
        Assert.Contains(result.Files, file => file.FileName == "p.png");
        Assert.Contains(result.Issues, issue => issue.Url.EndsWith("/private/hidden.html"));
        Assert.Contains(result.Issues, issue => issue.Url.EndsWith("/private/x.zip"));
    }

    [Fact]
    public async Task RobotsTxt_CanBeIgnored()
    {
        using var server = new GrabberTestServer();
        server.Robots("User-agent: *\nDisallow: /private/\n");
        server.Html("/", """<a href="/private/hidden.html">hidden</a>""");
        server.Html("/private/hidden.html", GrabberTestServer.Page("Hidden", ""));

        var project = Project(server.BaseUrl + "/", levels: 1);
        project.FileInclude = ["*.png"];

        var result = await new GrabberCrawler().CrawlAsync(project);

        Assert.Equal(2, result.Pages.Count);
        Assert.Empty(result.Issues);
    }

    [Fact]
    public async Task StartPageExpression_MatchesTheStartPageFile()
    {
        using var server = new GrabberTestServer();
        server.Html("/docs/index.html", """<img src="a.png">""");
        server.File("/docs/a.png", new byte[10], "image/png");

        var project = Project(server.BaseUrl + "/docs/index.html");
        project.FileInclude = ["<start page>"];

        var result = await new GrabberCrawler().CrawlAsync(project);

        var file = Assert.Single(result.Files);
        Assert.True(file.IsPage);
        Assert.Equal("index.html", file.FileName);
    }

    [Fact]
    public async Task RobotsSpecificGroup_OverridesTheWildcardGroup()
    {
        using var server = new GrabberTestServer();
        server.Robots("""
            User-agent: *
            Disallow: /

            User-agent: Gannet-Grabber
            Disallow: /private/
            """);
        server.Html("/", """
            <a href="/public.html">public</a>
            <a href="/private/hidden.html">hidden</a>
            """);
        server.Html("/public.html", GrabberTestServer.Page("Public", ""));
        server.Html("/private/hidden.html", GrabberTestServer.Page("Hidden", ""));

        var project = Project(server.BaseUrl + "/", levels: 1);
        project.FileInclude = ["*.png"];
        project.RespectRobots = true;

        var result = await new GrabberCrawler().CrawlAsync(project);

        Assert.Equal(2, result.Pages.Count);
        Assert.Contains(result.Pages, page => page.Url.EndsWith("/public.html", StringComparison.Ordinal));
        Assert.Contains(result.Issues, issue => issue.Url.EndsWith("/private/hidden.html"));
    }

    [Fact]
    public async Task OtherSiteLevels_UseASeparateCounter()
    {
        using var server = new GrabberTestServer();
        server.Html("/", $"""
            <a href="{server.AltBaseUrl}/ext.html">external</a>
            <img src="/local.png">
            """);
        server.Html("/ext.html", """
            <img src="/ext.png">
            <a href="/ext2.html">deeper</a>
            """);
        server.Html("/ext2.html", """<img src="/ext2.png">""");
        server.File("/local.png", new byte[10], "image/png");
        server.File("/ext.png", new byte[20], "image/png");
        server.File("/ext2.png", new byte[30], "image/png");

        var project = Project(server.BaseUrl + "/", levels: 0, otherLevels: 1);
        project.FileInclude = ["*.png"];
        project.SameSiteFilesOnly = false;

        var result = await new GrabberCrawler().CrawlAsync(project);

        Assert.Equal(2, result.Pages.Count);
        Assert.True(result.Pages[1].IsExternal);
        Assert.Equal(0, result.Pages[1].Depth);
        Assert.Contains(result.Files, file => file.FileName == "local.png");
        Assert.Contains(result.Files, file => file.FileName == "ext.png");
        Assert.DoesNotContain(result.Files, file => file.FileName == "ext2.png");

        project = Project(server.BaseUrl + "/", levels: 0, otherLevels: 2);
        project.FileInclude = ["*.png"];
        project.SameSiteFilesOnly = false;
        result = await new GrabberCrawler().CrawlAsync(project);

        Assert.Equal(3, result.Pages.Count);
        Assert.Contains(result.Files, file => file.FileName == "ext2.png");
    }

    [Fact]
    public async Task RelativeSubfolders_MapTheSiteLayout()
    {
        using var server = new GrabberTestServer();
        server.Html("/docs/index.html", """
            <img src="img/a.png">
            <img src="img/a.png?v=2">
            """);
        server.File("/docs/img/a.png", new byte[50], "image/png");
        server.File("/docs/img/a.png?v=2", new byte[60], "image/png");

        var project = Project(server.BaseUrl + "/docs/index.html");
        project.FileInclude = ["*.png"];
        project.UseRelativeSubfolders = true;

        var result = await new GrabberCrawler().CrawlAsync(project);

        Assert.Equal(2, result.Files.Count);
        Assert.Equal(Path.Combine("docs", "index.html"), Assert.Single(result.Pages).LocalPath);

        var plain = result.Files.Single(file => file.Url.EndsWith("a.png", StringComparison.Ordinal));
        Assert.Equal(Path.Combine("docs", "img", "a.png"), plain.LocalPath);

        var variant = result.Files.Single(file => file.Url.Contains("?v=2", StringComparison.Ordinal));
        Assert.Equal(Path.Combine("docs", "img"), Path.GetDirectoryName(variant.LocalPath));
        Assert.Matches(@"^a_[0-9a-f]{8}\.png$", Path.GetFileName(variant.LocalPath));
    }

    [Fact]
    public async Task HideDuplicates_UsesNameAndSize_OnlyInFlatMode()
    {
        using var server = new GrabberTestServer();
        server.Html("/", """
            <a href="/one/same.bin">one</a>
            <a href="/two/same.bin">two</a>
            """);
        server.File("/one/same.bin", new byte[400], "application/octet-stream");
        server.File("/two/same.bin", new byte[400], "application/octet-stream");

        var flat = Project(server.BaseUrl + "/");
        flat.FileInclude = ["*.bin"];
        flat.HideDuplicates = true;

        var result = await new GrabberCrawler().CrawlAsync(flat);
        var file = Assert.Single(result.Files);
        Assert.Contains("/one/same.bin", file.Url);

        var kept = Project(server.BaseUrl + "/");
        kept.FileInclude = ["*.bin"];
        kept.HideDuplicates = false;
        result = await new GrabberCrawler().CrawlAsync(kept);
        Assert.Equal(2, result.Files.Count);
        Assert.Equal(2, result.Files.Select(file => file.LocalPath).Distinct().Count());

        var nested = Project(server.BaseUrl + "/");
        nested.FileInclude = ["*.bin"];
        nested.HideDuplicates = true;
        nested.UseRelativeSubfolders = true;
        result = await new GrabberCrawler().CrawlAsync(nested);
        Assert.Equal(2, result.Files.Count);
        Assert.Contains(result.Files, file => file.LocalPath == Path.Combine("one", "same.bin"));
        Assert.Contains(result.Files, file => file.LocalPath == Path.Combine("two", "same.bin"));
    }

    [Fact]
    public async Task PageIncludeAndExclude_LimitExploration()
    {
        using var server = new GrabberTestServer();
        server.Html("/index.html", """
            <a href="/docs/a.html">docs</a>
            <a href="/other/b.html">other</a>
            """);
        server.Html("/docs/a.html", GrabberTestServer.Page("A", ""));
        server.Html("/other/b.html", GrabberTestServer.Page("B", ""));

        var project = Project(server.BaseUrl + "/index.html", levels: 1);
        project.FileInclude = ["*.png"];
        project.PageInclude = ["*/docs/*"];

        var result = await new GrabberCrawler().CrawlAsync(project);
        Assert.Equal(2, result.Pages.Count);
        Assert.Contains(result.Pages, page => page.Url.EndsWith("/docs/a.html", StringComparison.Ordinal));

        var excluded = Project(server.BaseUrl + "/index.html", levels: 1);
        excluded.FileInclude = ["*.png"];
        excluded.PageExclude = ["*/docs/*"];
        result = await new GrabberCrawler().CrawlAsync(excluded);
        Assert.Equal(2, result.Pages.Count);
        Assert.Contains(result.Pages, page => page.Url.EndsWith("/other/b.html", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DontExploreParents_StaysUnderTheStartDirectory()
    {
        using var server = new GrabberTestServer();
        server.Html("/docs/index.html", """
            <a href="/docs/child.html">child</a>
            <a href="/outside.html">outside</a>
            """);
        server.Html("/docs/child.html", GrabberTestServer.Page("Child", ""));
        server.Html("/outside.html", GrabberTestServer.Page("Outside", ""));

        var project = Project(server.BaseUrl + "/docs/index.html", levels: 2);
        project.FileInclude = ["*.png"];
        project.DontExploreParents = true;

        var result = await new GrabberCrawler().CrawlAsync(project);

        Assert.Equal(2, result.Pages.Count);
        Assert.Contains(result.Pages, page => page.Url.EndsWith("/docs/child.html", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Pages, page => page.Url.EndsWith("/outside.html", StringComparison.Ordinal));
    }

    [Fact]
    public async Task MaxPages_TruncatesTheCrawl()
    {
        using var server = new GrabberTestServer();
        server.Html("/", """<a href="/p1.html">1</a>""");
        server.Html("/p1.html", """<a href="/p2.html">2</a>""");
        server.Html("/p2.html", GrabberTestServer.Page("Two", ""));

        var project = Project(server.BaseUrl + "/", levels: 5);
        project.FileInclude = ["*.png"];
        project.MaxPages = 2;

        var result = await new GrabberCrawler().CrawlAsync(project);

        Assert.True(result.Truncated);
        Assert.Equal(2, result.Pages.Count);
    }

    [Fact]
    public async Task ContentDisposition_NamesTheDownload()
    {
        using var server = new GrabberTestServer();
        server.Html("/", """<a href="/files/get">download</a>""");
        server.File("/files/get", new byte[77], "application/octet-stream",
            disposition: "attachment; filename=\"setup.exe\"");

        var project = Project(server.BaseUrl + "/");
        project.FileInclude = ["*.exe"];

        var result = await new GrabberCrawler().CrawlAsync(project);

        var file = Assert.Single(result.Files);
        Assert.Equal("setup.exe", file.FileName);
        Assert.Equal(77, file.Size);
    }

    [Fact]
    public async Task Redirect_RecordsTheFinalPageUrl()
    {
        using var server = new GrabberTestServer();
        server.Redirect("/", "/home.html");
        server.Html("/home.html", """<img src="/img/a.png">""");
        server.File("/img/a.png", new byte[10], "image/png");

        var project = Project(server.BaseUrl + "/");
        project.FileInclude = ["*.png"];

        var result = await new GrabberCrawler().CrawlAsync(project);

        Assert.EndsWith("/home.html", Assert.Single(result.Pages).Url);
        Assert.Single(result.Files);
    }

    [Fact]
    public async Task FtpLinks_AreCollectedWithoutProbing()
    {
        using var server = new GrabberTestServer();
        server.Html("/", """<a href="ftp://127.0.0.1/pub/tool.zip">ftp</a>""");

        var project = Project(server.BaseUrl + "/");
        project.FileInclude = ["*.zip"];

        var result = await new GrabberCrawler().CrawlAsync(project);

        var file = Assert.Single(result.Files);
        Assert.StartsWith("ftp://", file.Url);
        Assert.Equal("tool.zip", file.FileName);
        Assert.Null(file.Size);
    }

    [Fact]
    public async Task PreCancelledToken_StopsImmediately()
    {
        using var server = new GrabberTestServer();
        server.Html("/", GrabberTestServer.Page("Home", ""));
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var project = Project(server.BaseUrl + "/");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new GrabberCrawler().CrawlAsync(project, null, cts.Token));
    }

    [Fact]
    public void NormalizeStartUrl_AssumesHttpAcceptsFtpAndRejectsOthers()
    {
        Assert.Equal("http://example.com/", GrabberCrawler.NormalizeStartUrl("example.com"));
        Assert.Equal("https://example.com/a", GrabberCrawler.NormalizeStartUrl("https://example.com/a"));
        Assert.Equal("ftp://example.com/", GrabberCrawler.NormalizeStartUrl("ftp://example.com/"));
        Assert.Throws<ArgumentException>(() => GrabberCrawler.NormalizeStartUrl("file:///C:/pages/"));
        Assert.Throws<ArgumentException>(() => GrabberCrawler.NormalizeStartUrl("javascript:alert(1)"));
        Assert.Throws<ArgumentException>(() => GrabberCrawler.NormalizeStartUrl(""));
    }
}
