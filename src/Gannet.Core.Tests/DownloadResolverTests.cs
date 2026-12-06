using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Gannet.Core.Engine;

namespace Gannet.Core.Tests;

[Collection("LoopbackSerial")]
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
    [InlineData("<html><p>captcha</p></html>", false)]
    public void LooksLikeAntiBotChallengeHtml_DetectsInterstitials(string html, bool expected)
    {
        Assert.Equal(expected, DownloadResolver.LooksLikeAntiBotChallengeHtml(html));
    }

    [Theory]
    [InlineData(
        "https://github.com/anthropics/formal-math/blob/main/lattices/papers/01-quasi-polynomial-quantum-algorithms.pdf",
        "https://raw.githubusercontent.com/anthropics/formal-math/main/lattices/papers/01-quasi-polynomial-quantum-algorithms.pdf")]
    [InlineData(
        "https://github.com/owner/repo/raw/v1.0/archive.zip",
        "https://raw.githubusercontent.com/owner/repo/v1.0/archive.zip")]
    [InlineData(
        "https://github.com/owner/repo/blob/main/docs/paper.pdf?plain=1#L10",
        "https://raw.githubusercontent.com/owner/repo/main/docs/paper.pdf")]
    [InlineData(
        "https://github.com/owner/repo/blob/feature/foo/file.zip",
        "https://raw.githubusercontent.com/owner/repo/feature/foo/file.zip")]
    public void TryGitHubRawUri_ConvertsDownloadShapedBlobAndRawLinks(string inputUrl, string expectedRawUrl)
    {
        var ok = DownloadResolver.TryGitHubRawUri(new Uri(inputUrl), out var rawUri);

        Assert.True(ok);
        Assert.NotNull(rawUri);
        Assert.Equal(expectedRawUrl, rawUri.AbsoluteUri);
    }

    [Theory]
    [InlineData("https://github.com/owner/repo")]
    [InlineData("https://github.com/owner/repo/releases/download/v1.0/archive.zip")]
    [InlineData("https://raw.githubusercontent.com/owner/repo/main/paper.pdf")]
    [InlineData("https://github.com/owner/repo/blob/main/README.md")]
    [InlineData("https://gitlab.com/owner/repo/blob/main/paper.pdf")]
    public void TryGitHubRawUri_RejectsNonEligibleUrls(string inputUrl)
    {
        var ok = DownloadResolver.TryGitHubRawUri(new Uri(inputUrl), out var rawUri);

        Assert.False(ok);
        Assert.Null(rawUri);
    }

    [Fact]
    public async Task GitHubBlobPdf_ResolvesViaRawHost_AndPreservesOriginalUrl()
    {
        const string blobUrl = "https://github.com/anthropics/formal-math/blob/main/lattices/papers/01-quasi-polynomial-quantum-algorithms.pdf";
        const string rawUrl = "https://raw.githubusercontent.com/anthropics/formal-math/main/lattices/papers/01-quasi-polynomial-quantum-algorithms.pdf";
        var seenUrls = new List<string>();

        using var handler = new DelegateHttpMessageHandler((request, _) =>
        {
            var url = request.RequestUri!.AbsoluteUri;
            seenUrls.Add(url);
            if (string.Equals(url, rawUrl, StringComparison.Ordinal))
            {
                var resp = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(Array.Empty<byte>())
                };
                resp.Content.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
                resp.Content.Headers.ContentLength = 12345;
                resp.Headers.AcceptRanges.Add("bytes");
                return Task.FromResult(resp);
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        using var client = new HttpClient(handler);
        var result = await DownloadResolver.ResolveAsync(client, new Uri(blobUrl));

        Assert.Equal(DownloadResolutionKind.Direct, result.Kind);
        Assert.Equal(blobUrl, result.OriginalUrl);
        Assert.Equal(rawUrl, result.FinalUrl);
        Assert.Equal("application/pdf", result.ContentType);
        Assert.Equal("01-quasi-polynomial-quantum-algorithms.pdf", result.FileName);
        Assert.Equal(12345L, result.ContentLength);
        Assert.True(result.AcceptRanges);
        Assert.Equal(new[] { blobUrl, rawUrl }, result.RedirectChain);
        Assert.All(seenUrls, u => Assert.Equal(rawUrl, u));
    }

    [Fact]
    public async Task GitHubBlobPdf_ProbeFailure_FallsBackToRawDirect()
    {
        const string blobUrl = "https://github.com/anthropics/formal-math/blob/main/lattices/papers/01-quasi-polynomial-quantum-algorithms.pdf";
        const string rawUrl = "https://raw.githubusercontent.com/anthropics/formal-math/main/lattices/papers/01-quasi-polynomial-quantum-algorithms.pdf";

        using var handler = new DelegateHttpMessageHandler((request, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)));

        using var client = new HttpClient(handler);
        var result = await DownloadResolver.ResolveAsync(client, new Uri(blobUrl));

        Assert.Equal(DownloadResolutionKind.Direct, result.Kind);
        Assert.Equal(blobUrl, result.OriginalUrl);
        Assert.Equal(rawUrl, result.FinalUrl);
        Assert.Equal("01-quasi-polynomial-quantum-algorithms.pdf", result.FileName);
        Assert.Equal(-1L, result.ContentLength);
        Assert.False(result.AcceptRanges);
        Assert.Null(result.ContentType);
        Assert.Empty(result.Candidates);
        Assert.NotEmpty(result.RedirectChain);
        Assert.Equal(blobUrl, result.RedirectChain[0]);
        Assert.Contains("GitHub", result.Diagnostic, StringComparison.OrdinalIgnoreCase);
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

    [Fact]
    public async Task LandingCandidates_AreProbedConcurrently_AndOrderedByScore()
    {
        const string html = """
            <html><body>
              <a href="/files/alpha-tool.pdf">manual</a>
              <a href="/files/beta-app.zip">get archive</a>
              <a href="/files/gamma-os.iso" download>download 64-bit iso</a>
              <a href="/files/delta-pkg.tar.gz">mirror</a>
            </body></html>
            """;

        var activeProbes = 0;
        var peakProbes = 0;
        var startedProbes = 0;
        var allFourStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using var handler = new DelegateHttpMessageHandler(async (request, ct) =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/landing")
            {
                if (request.Method == HttpMethod.Head)
                {
                    var headResp = new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new ByteArrayContent(Array.Empty<byte>())
                    };
                    headResp.Content.Headers.ContentType = new MediaTypeHeaderValue("text/html");
                    return headResp;
                }

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(html, Encoding.UTF8, "text/html")
                };
            }

            if (path.StartsWith("/files/", StringComparison.Ordinal))
            {
                var current = Interlocked.Increment(ref activeProbes);
                while (true)
                {
                    var observed = Volatile.Read(ref peakProbes);
                    if (current <= observed ||
                        Interlocked.CompareExchange(ref peakProbes, current, observed) == observed)
                        break;
                }

                try
                {
                    if (Interlocked.Increment(ref startedProbes) == 4)
                        allFourStarted.TrySetResult();

                    await Task.WhenAny(allFourStarted.Task, Task.Delay(200, ct));

                    // Force the highest-scoring candidate to complete last so we verify
                    // final ordering comes from candidate score rather than completion order.
                    if (path.EndsWith("gamma-os.iso", StringComparison.Ordinal))
                        await Task.Delay(25, ct);

                    var resp = new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new ByteArrayContent(Array.Empty<byte>())
                    };
                    resp.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                    resp.Content.Headers.ContentLength = 1024;
                    return resp;
                }
                finally
                {
                    Interlocked.Decrement(ref activeProbes);
                }
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var client = new HttpClient(handler);
        var result = await DownloadResolver.ResolveAsync(client, new Uri("https://example.test/landing"));

        Assert.True(peakProbes > 1, $"Expected concurrent candidate probing, but peak was {peakProbes}.");
        Assert.Equal(4, startedProbes);
        Assert.Equal(DownloadResolutionKind.LandingResolved, result.Kind);
        Assert.Equal("https://example.test/files/gamma-os.iso", result.FinalUrl);
        Assert.Equal(2, result.Candidates.Count);
        Assert.Equal("https://example.test/files/gamma-os.iso", result.Candidates[0].Url);
        Assert.Equal("https://example.test/files/beta-app.zip", result.Candidates[1].Url);
        Assert.True(result.Candidates[0].Score > result.Candidates[1].Score);
    }

    [Fact]
    public async Task HeadTimeout_FallsBackToRangeGetOnce_WithoutThrowing()
    {
        var headCount = 0;
        var rangeGetCount = 0;

        using var handler = new DelegateHttpMessageHandler(async (request, ct) =>
        {
            if (request.Method == HttpMethod.Head)
            {
                Interlocked.Increment(ref headCount);
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
                return new HttpResponseMessage(HttpStatusCode.OK);
            }

            if (request.Method == HttpMethod.Get &&
                request.Headers.Range?.Ranges.Any(r => r.From == 0 && r.To == 0) == true)
            {
                Interlocked.Increment(ref rangeGetCount);
                var resp = new HttpResponseMessage(HttpStatusCode.PartialContent)
                {
                    Content = new ByteArrayContent(Array.Empty<byte>())
                };
                resp.Content.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
                resp.Content.Headers.ContentRange = new ContentRangeHeaderValue(0, 0, 4096);
                resp.Content.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment")
                {
                    FileName = "archive.zip"
                };
                return resp;
            }

            return new HttpResponseMessage(HttpStatusCode.BadRequest);
        });

        using var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromMilliseconds(50)
        };

        var result = await DownloadResolver.ResolveAsync(client, new Uri("https://example.test/archive.zip"));

        Assert.Equal(1, headCount);
        Assert.Equal(1, rangeGetCount);
        Assert.Equal(DownloadResolutionKind.Direct, result.Kind);
        Assert.Equal("archive.zip", result.FileName);
        Assert.Equal(4096L, result.ContentLength);
        Assert.True(result.AcceptRanges);
    }

    [Fact]
    public async Task InternalProbeBudgetExpired_ReturnsFailed_NeverThrowsOperationCanceled()
    {
        var hop0Hits = 0;
        var hop1Hits = 0;

        using var handler = new DelegateHttpMessageHandler(async (request, ct) =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/hop-0")
            {
                Interlocked.Increment(ref hop0Hits);
                var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                redirect.Headers.Location = new Uri("https://example.test/hop-1");
                return redirect;
            }

            if (path == "/hop-1")
            {
                Interlocked.Increment(ref hop1Hits);
                await Task.Delay(Timeout.Infinite, ct);
            }

            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        using var client = new HttpClient(handler)
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
        using var callerCts = new CancellationTokenSource();

        var result = await DownloadResolver.ResolveWithTimeoutAsync(
            client,
            new Uri("https://example.test/hop-0"),
            TimeSpan.FromMilliseconds(50),
            callerCts.Token);

        Assert.False(callerCts.IsCancellationRequested);
        // The shared probe budget expires on the HEAD chain, so the later ranged-GET fallback short-circuits on the already-cancelled timeout token and only the redirect target is retried.
        Assert.Equal(1, hop0Hits);
        Assert.Equal(2, hop1Hits);
        Assert.Equal(DownloadResolutionKind.Failed, result.Kind);
        Assert.Equal("The probe timed out.", result.Diagnostic);
    }

    [Fact]
    public async Task HeadForbidden_RangeSucceeds_ResolvesDirect()
    {
        using var handler = new StubHandler(HttpStatusCode.Forbidden, HttpStatusCode.PartialContent);
        using var client = new HttpClient(handler);
        var result = await DownloadResolver.ResolveAsync(client, new Uri("https://example.com/file.exe"));

        Assert.Equal(DownloadResolutionKind.Direct, result.Kind);
        Assert.Equal(12345, result.ContentLength);
    }

    [Fact]
    public async Task HeadAndRangeForbidden_ResolvesAuthenticationRequired()
    {
        using var handler = new StubHandler(HttpStatusCode.Forbidden, HttpStatusCode.Forbidden);
        using var client = new HttpClient(handler);
        var result = await DownloadResolver.ResolveAsync(client, new Uri("https://example.com/file.exe"));

        Assert.Equal(DownloadResolutionKind.AuthenticationRequired, result.Kind);
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _headStatus;
        private readonly HttpStatusCode _rangeStatus;

        public StubHandler(HttpStatusCode headStatus, HttpStatusCode rangeStatus)
        {
            _headStatus = headStatus;
            _rangeStatus = rangeStatus;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Head)
            {
                var headResp = new HttpResponseMessage(_headStatus)
                {
                    Content = new ByteArrayContent(Array.Empty<byte>())
                };
                if ((int)_headStatus >= 200 && (int)_headStatus < 300)
                {
                    headResp.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                }
                return Task.FromResult(headResp);
            }

            if (request.Method == HttpMethod.Get && _rangeStatus == HttpStatusCode.PartialContent)
            {
                var rangeResp = new HttpResponseMessage(HttpStatusCode.PartialContent)
                {
                    Content = new ByteArrayContent(new byte[] { 0 })
                };
                rangeResp.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                rangeResp.Content.Headers.ContentRange = new ContentRangeHeaderValue(0, 0, 12345);
                return Task.FromResult(rangeResp);
            }

            return Task.FromResult(new HttpResponseMessage(_rangeStatus));
        }
    }

    private sealed class DelegateHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;

        public DelegateHttpMessageHandler(
            Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        {
            _handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
            => _handler(request, cancellationToken);
    }
}
