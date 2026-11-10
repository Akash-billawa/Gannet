using System.Net;
using ReaDM.Core.Engine;

namespace ReaDM.Core.Tests;

public sealed class DownloadResolverTests
{
    private static readonly HttpClient Client = new(new HttpClientHandler());

    private static async Task<DownloadResolution> ResolveAsync(LandingFixtureServer server, string url,
        CancellationToken ct = default)
        => await DownloadResolver.ResolveAsync(Client, new Uri(url), ct);

    [Fact]
    public async Task DirectFile_ResolvesWithRealMetadata()
    {
        using var server = new LandingFixtureServer();
        var result = await ResolveAsync(server, server.IsoUrl.ToString());

        Assert.Equal(DownloadResolutionKind.Direct, result.Kind);
        Assert.Equal("ubuntu-26.04.1-desktop-amd64.iso", result.FileName);
        Assert.Equal(6_482_409_472L, result.ContentLength);
        Assert.True(result.AcceptRanges);
        Assert.Equal(server.IsoUrl.ToString(), result.FinalUrl);
    }

    [Fact]
    public async Task ThankYouLanding_ResolvesToIso_NotTheHtmlPage()
    {
        using var server = new LandingFixtureServer();
        var result = await ResolveAsync(server, server.LandingUrl.ToString());

        Assert.Equal(DownloadResolutionKind.LandingResolved, result.Kind);
        Assert.Equal("ubuntu-26.04.1-desktop-amd64.iso", result.FileName);
        Assert.Equal(6_482_409_472L, result.ContentLength);
        Assert.NotEqual(result.OriginalUrl, result.FinalUrl);
        Assert.Contains("ubuntu-26.04.1-desktop-amd64.iso", result.FinalUrl);
        Assert.StartsWith(server.LandingUrl.ToString(), result.RedirectChain[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task LandingResolution_DoesNotSilentlyDownloadHtml()
    {
        using var server = new LandingFixtureServer();
        var result = await ResolveAsync(server, server.LandingUrl.ToString());

        Assert.Equal(DownloadResolutionKind.LandingResolved, result.Kind);
        Assert.DoesNotContain("text/html", result.ContentType ?? "");
    }

    [Fact]
    public async Task LandingPage_RedirectChainIsFollowed()
    {
        using var server = new LandingFixtureServer();
        var result = await ResolveAsync(server, server.RedirectUrl.ToString());

        Assert.Equal(DownloadResolutionKind.LandingResolved, result.Kind);
        Assert.Equal("ubuntu-26.04.1-desktop-amd64.iso", result.FileName);
    }

    [Fact]
    public async Task MetaRefresh_OnlyLanding_Resolves()
    {
        using var server = new LandingFixtureServer();
        var result = await ResolveAsync(server, server.MetaLandingUrl.ToString());

        Assert.Equal(DownloadResolutionKind.LandingResolved, result.Kind);
        Assert.Equal("ubuntu-26.04.1-desktop-amd64.iso", result.FileName);
    }

    [Fact]
    public async Task RedirectLoop_ReportsFailure_NotADownload()
    {
        using var server = new LandingFixtureServer();
        var result = await ResolveAsync(server, server.LoopAUrl.ToString());

        Assert.Equal(DownloadResolutionKind.Failed, result.Kind);
        Assert.Contains("loop", result.Diagnostic, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MultipleEquallyScoredCandidates_AreAmbiguousNotSilentlyPicked()
    {
        using var server = new LandingFixtureServer();
        var url = server.BaseUrl + "multi-landing";
        var result = await ResolveAsync(server, url);

        Assert.Equal(DownloadResolutionKind.Ambiguous, result.Kind);
        Assert.Equal(2, result.Candidates.Count);
        Assert.All(result.Candidates, c => Assert.True(c.Verified));
        Assert.Equal(-1, result.ContentLength);
    }

    [Fact]
    public async Task ArchitectureQuery_SteerCandidateChoice()
    {
        using var server = new LandingFixtureServer();
        var url = server.BaseUrl + "multi-landing?architecture=amd64&lts=true&version=26.04.1";
        var result = await ResolveAsync(server, url);

        Assert.Equal(DownloadResolutionKind.LandingResolved, result.Kind);
        Assert.Contains("amd64", result.FinalUrl);
    }

    [Fact]
    public async Task SignedUrl_KeepsQueryAndFilenameFromPath()
    {
        using var server = new LandingFixtureServer();
        var signed = server.IsoUrl + "?sig=abc123=&expires=1770000000";
        var result = await ResolveAsync(server, signed);

        Assert.Equal(DownloadResolutionKind.Direct, result.Kind);
        Assert.Contains("sig=abc123=", result.FinalUrl);
        Assert.Equal("ubuntu-26.04.1-desktop-amd64.iso", result.FileName);
    }

    [Fact]
    public async Task ContentDisposition_WinsOverUrlBasename()
    {
        using var server = new LandingFixtureServer(
            contentDisposition: "attachment; filename=\"setup-1.2.3.iso\"");
        var result = await ResolveAsync(server, server.IsoUrl.ToString());

        Assert.Equal(DownloadResolutionKind.Direct, result.Kind);
        Assert.Equal("setup-1.2.3.iso", result.FileName);
    }

    [Fact]
    public async Task HeadRejected_RangeGetFallsBackToResolve()
    {
        using var server = new LandingFixtureServer(headSupported: false);
        var result = await ResolveAsync(server, server.IsoUrl.ToString());

        Assert.Equal(DownloadResolutionKind.Direct, result.Kind);
        Assert.Equal(6_482_409_472L, result.ContentLength);
    }

    [Fact]
    public async Task MissingContentLength_ResolvesWithUnknownSize_NotZero()
    {
        using var server = new LandingFixtureServer(contentLengthSent: false);
        var result = await ResolveAsync(server, server.IsoUrl.ToString());

        Assert.Equal(DownloadResolutionKind.Direct, result.Kind);
        Assert.Equal(-1, result.ContentLength);
        // The resolver must not invent a size it did not observe.
        Assert.True(result.ContentLength < 0 || result.ContentLength > 0);
    }

    [Fact]
    public async Task JsOnlyLanding_FailsHonestly_NotAsADownload()
    {
        using var server = new LandingFixtureServer();
        var result = await ResolveAsync(server, server.JsOnlyUrl.ToString());

        Assert.Equal(DownloadResolutionKind.Failed, result.Kind);
        Assert.Empty(result.Candidates);
    }

    [Fact]
    public async Task LoginPage_IsNotADownload()
    {
        using var server = new LandingFixtureServer();
        var result = await ResolveAsync(server, server.LoginUrl.ToString());

        Assert.Equal(DownloadResolutionKind.Failed, result.Kind);
        Assert.DoesNotContain("iso", result.FinalUrl, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task LandingWithOnlyBrokenCandidate_FailsLoudly()
    {
        using var server = new LandingFixtureServer();
        var result = await ResolveAsync(server, server.BrokenLandingUrl.ToString());

        Assert.Equal(DownloadResolutionKind.Failed, result.Kind);
    }

    [Fact]
    public async Task UnsupportedScheme_Rejected()
    {
        var result = await DownloadResolver.ResolveAsync(Client, new Uri("file:///C:/Windows/notepad.exe"));

        Assert.Equal(DownloadResolutionKind.Failed, result.Kind);
        Assert.Contains("scheme", result.Diagnostic, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CrossDomainCandidate_ResolvesAndVerifies()
    {
        using var isoServer = new LandingFixtureServer();
        using var pageServer = new LandingFixtureServer(overrideIsoHref: isoServer.IsoUrl.ToString());
        var result = await ResolveAsync(pageServer, pageServer.LandingUrl.ToString());

        Assert.Equal(DownloadResolutionKind.LandingResolved, result.Kind);
        Assert.Equal("ubuntu-26.04.1-desktop-amd64.iso", result.FileName);
        Assert.Equal(6_482_409_472L, result.ContentLength);
        Assert.StartsWith(isoServer.BaseUrl.ToString(), result.FinalUrl, StringComparison.Ordinal);
    }

    [Fact]
    public void FindCandidates_StripsAnchorsAssets_KeepsDownloadLinks()
    {
        var html = "<a href=\"/assets/logo.png\">logo</a>" +
                   "<a href=\"/dl/ubuntu-26.04.1-desktop-amd64.iso\">download now</a>" +
                   "<a href=\"https://example.invalid/x.zip\" download=\"ubuntu-26.04.1.iso\">zip</a>" +
                   "<a href=\"javascript:void(0)\">do nothing</a>";
        var page = new Uri("https://page.example/thank-you");
        var candidates = DownloadResolver.FindCandidates(html, page, page);

        var urls = candidates.Select(c => c.Url).ToList();
        Assert.Contains(urls, u => u.EndsWith(".iso", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(urls, u => u.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(urls, u => u.EndsWith(".png", StringComparison.OrdinalIgnoreCase));
        Assert.All(candidates.Where(c => c.Url.EndsWith(".zip")), c => Assert.True(c.HasDownloadAttribute));
    }

    [Fact]
    public async Task TorrentResolution_ProvisionsPayloadMetadata()
    {
        using var server = new LandingFixtureServer();
        var result = await ResolveAsync(server, server.TorrentUrl.ToString());

        Assert.Equal(DownloadResolutionKind.Direct, result.Kind);
        Assert.True(result.IsTorrent);
        Assert.Equal("ubuntu-26.04.1-desktop-amd64.iso", result.PayloadName);
        Assert.Equal(6_482_409_472L, result.PayloadSize);
        Assert.Equal(1, result.PayloadFileCount);
    }

    [Fact]
    public async Task CancelledToken_ThrowsOperationCancelled_NotAnHttpError()
    {
        using var server = new LandingFixtureServer();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => ResolveAsync(server, server.LandingUrl.ToString(), cts.Token));
    }
}
