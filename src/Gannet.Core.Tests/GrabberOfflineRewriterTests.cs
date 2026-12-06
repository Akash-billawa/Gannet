using System.Text;
using Gannet.Core.Grabber;

namespace Gannet.Core.Tests;

public class GrabberOfflineRewriterTests
{
    private static Dictionary<string, string> Map(params (string Url, string Path)[] entries)
        => entries.ToDictionary(entry => entry.Url, entry => entry.Path,
            StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void DownloadedPageLink_BecomesRelativeToTheSavedPage()
    {
        var html = "<a href=\"../docs/guide.html\">Guide</a>";
        var targets = Map(("https://example.test/docs/guide.html", "docs/guide.html"));

        var result = GrabberOfflineRewriter.Rewrite(
            html, new Uri("https://example.test/docs/index.html"), "docs/index.html", targets);

        Assert.Contains("href=\"guide.html\"", result.Html);
        Assert.Equal(1, result.LinksRewritten);
    }

    [Fact]
    public void LinkAcrossFolders_UsesParentSegments()
    {
        var html = "<img src=\"../../media/logo.png\">";
        var targets = Map(("https://example.test/media/logo.png", "docs/media/logo.png"));

        var result = GrabberOfflineRewriter.Rewrite(
            html, new Uri("https://example.test/docs/guide/index.html"),
            "docs/guide/index.html", targets);

        Assert.Contains("src=\"../media/logo.png\"", result.Html);
        Assert.Equal(1, result.LinksRewritten);
    }

    [Fact]
    public void Fragment_IsPreservedAfterTheLocalPath()
    {
        var html = "<a href=\"../docs/guide.html#install\">Install</a>";
        var targets = Map(("https://example.test/docs/guide.html", "docs/guide.html"));

        var result = GrabberOfflineRewriter.Rewrite(
            html, new Uri("https://example.test/docs/index.html"), "docs/index.html", targets);

        Assert.Contains("href=\"guide.html#install\"", result.Html);
        Assert.Equal(1, result.LinksRewritten);
    }

    [Fact]
    public void UnmappedAndNonNavigableLinks_AreLeftAlone()
    {
        var html =
            "<a href=\"missing.html\">Missing</a>" +
            "<a href=\"https://other.test/page.html\">Other</a>" +
            "<a href=\"#top\">Top</a>" +
            "<a href=\"mailto:info@example.test\">Mail</a>" +
            "<img src=\"data:image/png;base64,AAAA\">";
        var targets = Map(("https://example.test/docs/known.html", "docs/known.html"));

        var result = GrabberOfflineRewriter.Rewrite(
            html, new Uri("https://example.test/docs/index.html"), "docs/index.html", targets);

        Assert.Equal(html, result.Html);
        Assert.Equal(0, result.LinksRewritten);
    }

    [Fact]
    public void SourceSetCandidates_KeepTheirDescriptors()
    {
        var html = "<img src=\"pic.png\" srcset=\"assets/small.png 1x, assets/large.png 2x\">";
        var targets = Map(
            ("https://example.test/assets/small.png", "media/small.png"),
            ("https://example.test/assets/large.png", "media/large.png"));

        var result = GrabberOfflineRewriter.Rewrite(
            html, new Uri("https://example.test/index.html"), "index.html", targets);

        Assert.Contains("srcset=\"media/small.png 1x, media/large.png 2x\"", result.Html);
        Assert.Contains("src=\"pic.png\"", result.Html);
        Assert.Equal(2, result.LinksRewritten);
    }

    [Fact]
    public void CssUrlValues_AreRewrittenInStyleBlocksAndAttributes()
    {
        var html = "<style>body{background:url('assets/bg.png')}</style>" +
                   "<div style=\"background-image:url(assets/bg.png)\"></div>";
        var targets = Map(("https://example.test/assets/bg.png", "media/bg.png"));

        var result = GrabberOfflineRewriter.Rewrite(
            html, new Uri("https://example.test/index.html"), "index.html", targets);

        Assert.Contains("url(\"media/bg.png\")", result.Html);
        Assert.Equal(2, result.LinksRewritten);
    }

    [Fact]
    public void MediaAndObjectAttributes_AreRewritten()
    {
        var html = "<video src=\"assets/clip.mp4\" poster=\"assets/poster.jpg\"></video>" +
                   "<object data=\"assets/movie.swf\"></object>" +
                   "<script src=\"assets/app.js\"></script>";
        var targets = Map(
            ("https://example.test/assets/clip.mp4", "media/clip.mp4"),
            ("https://example.test/assets/poster.jpg", "media/poster.jpg"),
            ("https://example.test/assets/movie.swf", "media/movie.swf"),
            ("https://example.test/assets/app.js", "media/app.js"));

        var result = GrabberOfflineRewriter.Rewrite(
            html, new Uri("https://example.test/index.html"), "index.html", targets);

        Assert.Contains("src=\"media/clip.mp4\"", result.Html);
        Assert.Contains("poster=\"media/poster.jpg\"", result.Html);
        Assert.Contains("data=\"media/movie.swf\"", result.Html);
        Assert.Contains("src=\"media/app.js\"", result.Html);
        Assert.Equal(4, result.LinksRewritten);
    }

    [Fact]
    public void MetaRefreshUrl_IsRewrittenAndItsQuotesArePreserved()
    {
        var html = "<meta http-equiv=\"refresh\" content=\"0; URL='../docs/guide.html'\">";
        var targets = Map(("https://example.test/docs/guide.html", "docs/guide.html"));

        var result = GrabberOfflineRewriter.Rewrite(
            html, new Uri("https://example.test/docs/index.html"), "docs/index.html", targets);

        Assert.Contains("content=\"0; URL='guide.html'\"", result.Html);
        Assert.Equal(1, result.LinksRewritten);
    }

    [Fact]
    public void BaseHref_IsNeutralizedAndRelativeLinksResolveAgainstIt()
    {
        var html = "<base href=\"https://example.test/assets/\">" +
                   "<a href=\"manual.pdf\">Manual</a>" +
                   "<a href=\"other.html\">Other</a>";
        var targets = Map(("https://example.test/assets/manual.pdf", "docs/assets/manual.pdf"));

        var result = GrabberOfflineRewriter.Rewrite(
            html, new Uri("https://example.test/docs/index.html"), "docs/index.html", targets);

        Assert.Contains("<base href=\"./\">", result.Html);
        Assert.Contains("href=\"assets/manual.pdf\"", result.Html);
        // The unmapped relative link keeps its online meaning because the
        // live base URL no longer applies to the saved page.
        Assert.Contains("href=\"https://example.test/assets/other.html\"", result.Html);
        Assert.Equal(2, result.LinksRewritten);
    }

    [Fact]
    public void SpacesInLocalNames_ArePercentEncoded()
    {
        var html = "<a href=\"docs/my page.html\">Page</a>";
        var targets = Map(("https://example.test/docs/my%20page.html", "docs/my page.html"));

        var result = GrabberOfflineRewriter.Rewrite(
            html, new Uri("https://example.test/index.html"), "index.html", targets);

        Assert.Contains("href=\"docs/my%20page.html\"", result.Html);
        Assert.Equal(1, result.LinksRewritten);
    }

    [Fact]
    public void PostFormActions_AreNotRewritten()
    {
        var html = "<form method=\"post\" action=\"save.php\"></form>";
        var targets = Map(("https://example.test/docs/save.php", "docs/save.php"));

        var result = GrabberOfflineRewriter.Rewrite(
            html, new Uri("https://example.test/docs/index.html"), "docs/index.html", targets);

        Assert.Equal(html, result.Html);
        Assert.Equal(0, result.LinksRewritten);
    }

    [Fact]
    public void RewriteFile_PreservesNonAsciiBytesAndIsIdempotent()
    {
        var directory = Path.Combine(Path.GetTempPath(),
            "gannet-rewriter-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "index.html");
            var original = "<a href=\"next.html\">caf\u00e9</a>";
            File.WriteAllBytes(path, Encoding.Latin1.GetBytes(original));
            var targets = Map(("https://example.test/next.html", "pages/next.html"));

            var first = GrabberOfflineRewriter.RewriteFile(
                path, new Uri("https://example.test/index.html"), "index.html", targets);

            var bytes = File.ReadAllBytes(path);
            Assert.True(first.Changed);
            Assert.Equal(1, first.LinksRewritten);
            Assert.Contains((byte)0xE9, bytes);
            Assert.False(ContainsSequence(bytes));
            Assert.Contains("href=\"pages/next.html\"", Encoding.Latin1.GetString(bytes));

            var second = GrabberOfflineRewriter.RewriteFile(
                path, new Uri("https://example.test/index.html"), "index.html", targets);
            Assert.False(second.Changed);
            Assert.Equal(0, second.LinksRewritten);
            Assert.Equal(bytes, File.ReadAllBytes(path));
        }
        finally
        {
            try { Directory.Delete(directory, recursive: true); } catch { }
        }
    }

    [Fact]
    public void RewriteFile_MarkerPreventsSecondPassFromRepointingFlatLinks()
    {
        var directory = Path.Combine(Path.GetTempPath(),
            "gannet-rewriter-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "index.html");
            File.WriteAllText(path,
                "<html><head><title>Home</title></head>" +
                "<body><a href=\"https://example.test/guide.html\">Guide</a></body></html>");
            // Flat layout: /guide.html is saved as guide.html while the page
            // itself is saved as index.html. Without the marker, the generated
            // href would resolve against /docs/ on a second pass and be
            // repointed at the unrelated /docs/guide.html target.
            var targets = Map(
                ("https://example.test/guide.html", "guide.html"),
                ("https://example.test/docs/guide.html", "guide_2.html"));

            var first = GrabberOfflineRewriter.RewriteFile(
                path, new Uri("https://example.test/docs/index.html"), "index.html", targets);

            Assert.True(first.Changed);
            var html = File.ReadAllText(path);
            Assert.Contains("href=\"guide.html\"", html);
            Assert.Contains("gannet-offline", html);

            var second = GrabberOfflineRewriter.RewriteFile(
                path, new Uri("https://example.test/docs/index.html"), "index.html", targets);
            Assert.False(second.Changed);
            Assert.Equal(0, second.LinksRewritten);
            Assert.Contains("href=\"guide.html\"", File.ReadAllText(path));
        }
        finally
        {
            try { Directory.Delete(directory, recursive: true); } catch { }
        }
    }

    private static bool ContainsSequence(byte[] haystack)
    {
        for (var i = 0; i + 1 < haystack.Length; i++)
        {
            if (haystack[i] == 0xC3 && haystack[i + 1] == 0xA9) return true;
        }
        return false;
    }
}
