using System.Diagnostics;
using Gannet.Core.Security;
using Gannet.Core.SiteGrabber;
using Xunit;

namespace Gannet.Core.Tests.SiteGrabber;

public class HtmlLinkExtractorAndScopeGuardTests
{
    [Fact]
    public void ExtractsLinks_SkipsCommentsAndScript_DecodesEntities()
    {
        var html = """
            <html><head><base href="https://example.test/root/">
            <link href="/style.css"><script src="/app.js"></script>
            <!-- <a href="/trap.zip">trap</a> -->
            <script>var x = '<a href="/script-trap.zip">';</script></head>
            <body><a href="/docs/page1.html#top">Page</a>
            <a href="/files/a&amp;b.pdf">A & B</a>
            <img src="/img/logo.png"><source src="/media/v.mp4"><video src="/media/v2.mp4"></video>
            <a href="#top">anchor</a></body></html>
            """;
        var links = HtmlLinkExtractor.Extract(html, new Uri("https://example.test/index.html"));
        var values = links.Select(l => l.Uri.AbsoluteUri).ToArray();
        Assert.Contains("https://example.test/docs/page1.html", values);
        Assert.Contains("https://example.test/files/a&b.pdf", values);
        Assert.Contains("https://example.test/img/logo.png", values);
        Assert.Contains("https://example.test/app.js", values);
        Assert.DoesNotContain(values, v => v.EndsWith("/root/", StringComparison.Ordinal));
        Assert.DoesNotContain("https://example.test/trap.zip", values);
        Assert.DoesNotContain("https://example.test/script-trap.zip", values);
        Assert.DoesNotContain(values, v => v.Contains('#'));
    }

    [Fact]
    public void TwoMegabyteMalformedHtml_IsLinearAndFast()
    {
        var html = new string('<', 2 * 1024 * 1024);
        var clock = Stopwatch.StartNew();
        var links = HtmlLinkExtractor.Extract(html, new Uri("https://example.test/"));
        clock.Stop();
        Assert.Empty(links);
        Assert.True(clock.ElapsedMilliseconds < 100, $"took {clock.ElapsedMilliseconds} ms");
    }

    private static GrabberScopeGuard Guard(DomainScopeMode mode)
        => new(null, null, new UrlValidationContext(UrlSourceKind.ManifestOrGrabber));

    [Fact]
    public void DomainLock_ExactHostAndStrictSubdomain()
    {
        var seed = new Uri("https://example.test/index.html");
        var options = new GrabberScopeOptions(DomainScope: DomainScopeMode.ExactHostOnly).Normalize();
        Assert.Equal(GrabberSkipReason.OutOfDomainScope,
            Guard(options.DomainScope).Validate(seed, new Uri("https://sub.example.test/a.pdf"), options, null, null));
        Assert.Equal(GrabberSkipReason.OutOfDomainScope,
            Guard(options.DomainScope).Validate(seed, new Uri("https://evil-example.test/a.pdf"), options, null, null));

        var sub = new GrabberScopeOptions(DomainScope: DomainScopeMode.IncludeSubdomains).Normalize();
        Assert.Equal(GrabberSkipReason.None,
            Guard(sub.DomainScope).Validate(seed, new Uri("https://cdn.example.test/a.pdf"), sub, null, null));
        Assert.Equal(GrabberSkipReason.OutOfDomainScope,
            Guard(sub.DomainScope).Validate(seed, new Uri("https://evilexample.test/a.pdf"), sub, null, null));
        Assert.Equal(GrabberSkipReason.OutOfDomainScope,
            Guard(sub.DomainScope).Validate(seed, new Uri("https://other.test/a.pdf"), sub, null, null));
    }

    [Theory]
    [InlineData("http://example.test/a.zip", GrabberSkipReason.HttpsDowngradeBlocked)]
    [InlineData("http://169.254.169.254/latest", GrabberSkipReason.SsrfOrSchemeBlocked)]
    [InlineData("file:///C:/Windows/win.ini", GrabberSkipReason.SsrfOrSchemeBlocked)]
    [InlineData("javascript:alert(1)", GrabberSkipReason.SsrfOrSchemeBlocked)]
    public void DowngradeAndSsrfTargets_AreRejected(string url, GrabberSkipReason expected)
    {
        var seed = new Uri("https://example.test/index.html");
        var options = new GrabberScopeOptions().Normalize();
        Assert.Equal(expected, Guard(options.DomainScope).Validate(seed, new Uri(url), options, null, null));
    }

    [Theory]
    [InlineData("https://example.test/../../Windows/System32/cmd.exe")]
    [InlineData("https://example.test/a/invoice_\u202Efdp.exe")]
    [InlineData("https://example.test/dir/CON.txt")]
    [InlineData("https://example.test/dir/file.pdf:evil.exe")]
    public void SafeMirroredPath_NeutralizesTraversalRloReservedNamesAndAds(string url)
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp53-path-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var relative = Guard(DomainScopeMode.ExactHostOnly).BuildSafeRelativePath(new Uri(url), root);
            var full = Path.Combine(root, relative);
            new SafeFileGuard().ValidatePathWithinRoot(root, full);
            var fileName = Path.GetFileName(relative);
            Assert.DoesNotContain("..", relative, StringComparison.Ordinal);
            Assert.DoesNotContain('\u202E', relative);
            Assert.DoesNotContain(":", fileName, StringComparison.Ordinal);
            Assert.False(fileName.StartsWith("CON", StringComparison.OrdinalIgnoreCase));
            Assert.True(relative.Length <= 180);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }
}
