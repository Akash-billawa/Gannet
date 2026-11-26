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
    public async Task MagnetLink_ResolvesAsDirectTorrent_NeverTouchedHttp()
    {
        var magnet = "magnet:?xt=urn:btih:dee309c89c2d38fc8fb4611f32eee5f5cb1a1794&dn=kali-linux-2026.3-installer-netinst-amd64.iso&xl=746586112";
        var result = await DownloadResolver.ResolveAsync(Client, new Uri(magnet));

        Assert.Equal(DownloadResolutionKind.Direct, result.Kind);
        Assert.True(result.IsTorrent);
        Assert.True(result.IsMagnet);
        Assert.Equal("kali-linux-2026.3-installer-netinst-amd64.iso", result.FileName);
        Assert.Equal("kali-linux-2026.3-installer-netinst-amd64.iso", result.PayloadName);
        Assert.Equal(746_586_112L, result.ContentLength);
        Assert.Equal(0, result.PayloadFileCount); // unknown until metadata scan
        Assert.Equal(1, result.PayloadIndex);
        Assert.Equal(746_586_112L, result.PayloadSize);
    }

    [Fact]
    public async Task MagnetLink_WithoutDn_FallsBackToHash()
    {
        var magnet = "magnet:?xt=urn:btih:dee309c89c2d38fc8fb4611f32eee5f5cb1a1794";
        var result = await DownloadResolver.ResolveAsync(Client, new Uri(magnet));

        Assert.Equal(DownloadResolutionKind.Direct, result.Kind);
        Assert.True(result.IsMagnet);
        Assert.StartsWith("magnet-", result.FileName);
        Assert.Equal(-1L, result.ContentLength);
    }

    [Fact]
    public async Task MagnetLink_WithoutXt_IsRejected()
    {
        var magnet = "magnet:?dn=fake.iso";
        var result = await DownloadResolver.ResolveAsync(Client, new Uri(magnet));

        Assert.Equal(DownloadResolutionKind.Failed, result.Kind);
        Assert.Contains("btih", result.Diagnostic, StringComparison.OrdinalIgnoreCase);
    }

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
    public async Task AntiBotChallenge_OnDirectFileUrl_KeepsFileUrlAsDirect()
    {
        // TASK 0.79: Cloudflare "Just a moment..." page in front of a .zip
        // URL must not fail with "Found 0 candidate link(s)".
        using var server = new LandingFixtureServer();
        var result = await ResolveAsync(server, server.ChallengeZipUrl.ToString());

        Assert.Equal(DownloadResolutionKind.Direct, result.Kind);
        Assert.Equal(server.ChallengeZipUrl.ToString(), result.FinalUrl);
        Assert.Equal("Metasploitable2-Linux.zip", result.FileName);
        Assert.Equal(-1, result.ContentLength);
        Assert.DoesNotContain("text/html", result.ContentType ?? "");
        Assert.Contains("anti-bot", result.Diagnostic, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(result.Candidates);
    }

    [Fact]
    public async Task AntiBotChallenge403_OnDirectFileUrl_KeepsFileUrlAsDirect()
    {
        // 403 + cf-mitigated:challenge is a bot gate, not a credentials prompt.
        using var server = new LandingFixtureServer();
        var result = await ResolveAsync(server, server.Challenge403ZipUrl.ToString());

        Assert.Equal(DownloadResolutionKind.Direct, result.Kind);
        Assert.Equal(server.Challenge403ZipUrl.ToString(), result.FinalUrl);
        Assert.Equal("Metasploitable2-Linux.zip", result.FileName);
        Assert.DoesNotContain("Sign-in", result.Diagnostic, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AntiBotChallenge_OnLandingUrl_StillFailsHonestly()
    {
        // The bypass applies only to explicit file URLs; a challenged page
        // with no file extension must not be silently queued as a download.
        using var server = new LandingFixtureServer();
        var result = await ResolveAsync(server, server.ChallengeLandingUrl.ToString());

        Assert.Equal(DownloadResolutionKind.Failed, result.Kind);
    }

    [Theory]
    [InlineData("<html><title>Just a moment...</title></html>", true)]
    [InlineData("<html><div id=\"cf-challenge-running\"></div></html>", true)]
    [InlineData("<html>Enable JavaScript and cookies to continue.</html>", true)]
    [InlineData("<html><a href=\"/dl/file.iso\">download</a></html>", false)]
    [InlineData("<html><title>Thank you for downloading</title></html>", false)]
    public void LooksLikeAntiBotChallengeHtml_DetectsInterstitials(string html, bool expected)
    {
        Assert.Equal(expected, DownloadResolver.LooksLikeAntiBotChallengeHtml(html));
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
    public async Task MultiFileTorrent_DefaultsToLargestMember()
    {
        using var server = new LandingFixtureServer();
        var result = await ResolveAsync(server, server.MultiFileTorrentUrl.ToString());

        Assert.True(result.IsTorrent);
        Assert.Equal(2, result.PayloadFileCount);
        Assert.Equal(2, result.PayloadIndex);
        Assert.Equal("movie.mp4", result.PayloadName);
        Assert.Equal(5_000_000L, result.PayloadSize);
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
