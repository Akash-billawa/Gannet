using Gannet.Core.Grabber;

namespace Gannet.Core.Tests;

public class HtmlLinkExtractorTests
{
    private static readonly Uri Page = new("http://example.com/docs/index.html");

    [Fact]
    public void ExtractsLinks_ResolvesThem_AndDropsNonHttpSchemes()
    {
        const string html = """
            <!doctype html>
            <html>
            <head>
              <title> My  Test &amp; Page </title>
              <base href="http://example.com/site/">
              <link rel="stylesheet" href="style.css">
              <style>.hero { background: url('../img/bg.png'); }</style>
            </head>
            <body>
              <a href="page.html">Page <b>One</b></a>
              <a href="/root.html">Root</a>
              <a href="javascript:void(0)">JS</a>
              <a href="mailto:a@example.com">Mail</a>
              <a href="#section">Fragment</a>
              <a href="page.html#section">Duplicate</a>
              <img src="img/a.png" srcset="img/a2.png 2x, img/a3.png 3x">
              <video src="media/v.mp4" poster="img/p.jpg"></video>
            </body>
            </html>
            """;

        var result = HtmlLinkExtractor.Extract(html, Page);
        var urls = result.Links.Select(link => link.Url).ToList();

        Assert.Equal("My Test & Page", result.Title);
        Assert.Equal("http://example.com/site/", result.BaseUrl);
        Assert.Contains("http://example.com/site/style.css", urls);
        Assert.Contains("http://example.com/img/bg.png", urls);
        Assert.Contains("http://example.com/site/page.html", urls);
        Assert.Contains("http://example.com/root.html", urls);
        Assert.Contains("http://example.com/site/img/a.png", urls);
        Assert.Contains("http://example.com/site/img/a2.png", urls);
        Assert.Contains("http://example.com/site/img/a3.png", urls);
        Assert.Contains("http://example.com/site/media/v.mp4", urls);
        Assert.Contains("http://example.com/site/img/p.jpg", urls);
        Assert.DoesNotContain(urls, url => url.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(urls, url => url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase));
        Assert.Single(urls, url => url == "http://example.com/site/page.html");

        var pageLink = result.Links.Single(link => link.Url == "http://example.com/site/page.html");
        Assert.Equal("Page One", pageLink.Text);
    }

    [Fact]
    public void ExtractsMetaRefreshFormsFramesAndObjects()
    {
        const string html = """
            <html><head>
              <meta http-equiv="refresh" content="5; url=/next.html">
            </head><body>
              <form action="/search" method="get"><input name="q"></form>
              <form action="/post" method="post"><input name="q"></form>
              <input type="image" src="/go.png">
              <object data="/obj.swf"></object>
              <iframe src="/frame.html"></iframe>
            </body></html>
            """;

        var urls = HtmlLinkExtractor.Extract(html, Page).Links.Select(link => link.Url).ToList();

        Assert.Contains("http://example.com/next.html", urls);
        Assert.Contains("http://example.com/search", urls);
        Assert.DoesNotContain("http://example.com/post", urls);
        Assert.Contains("http://example.com/go.png", urls);
        Assert.Contains("http://example.com/obj.swf", urls);
        Assert.Contains("http://example.com/frame.html", urls);
    }

    [Fact]
    public void DownloadAttribute_IsReported()
    {
        const string html = """
            <a href="/files/setup.zip" download>Setup</a>
            <a href="/files/plain.zip">Plain</a>
            """;

        var links = HtmlLinkExtractor.Extract(html, Page).Links;

        Assert.True(links.Single(link => link.Url.EndsWith("setup.zip", StringComparison.Ordinal)).IsDownload);
        Assert.False(links.Single(link => link.Url.EndsWith("plain.zip", StringComparison.Ordinal)).IsDownload);
    }

    [Fact]
    public void UnquotedAttributesAndEntities_AreHandled()
    {
        const string html = """
            <a href=/a.html?x=1&amp;y=2 class=row>One</a>
            <img src=/img/a.png alt="">
            """;

        var urls = HtmlLinkExtractor.Extract(html, Page).Links.Select(link => link.Url).ToList();

        Assert.Contains("http://example.com/a.html?x=1&y=2", urls);
        Assert.Contains("http://example.com/img/a.png", urls);
    }

    [Fact]
    public void CssUrls_AreExtractedAndDeduplicated()
    {
        const string html = """
            <style>
              .a { background: url("/img/a.png"); }
              .b { background: url('/img/b.png'); }
              .c { background: url(/img/c.png); }
              .d { background: url("/img/a.png"); }
            </style>
            """;

        var urls = HtmlLinkExtractor.Extract(html, Page).Links.Select(link => link.Url).ToList();

        Assert.Single(urls, url => url.EndsWith("a.png", StringComparison.Ordinal));
        Assert.Contains("http://example.com/img/b.png", urls);
        Assert.Contains("http://example.com/img/c.png", urls);
    }

    [Fact]
    public void FragmentOnlyAndDataLinks_AreSkipped()
    {
        const string html = """
            <a href="#">Top</a>
            <img src="data:image/png;base64,AAAA">
            <source srcset="data:image/png;base64,AAAA 1x">
            <a href="blob:http://example.com/123">Blob</a>
            """;

        Assert.Empty(HtmlLinkExtractor.Extract(html, Page).Links);
    }

    [Fact]
    public void EmptyInput_ReturnsEmptyResult()
    {
        var result = HtmlLinkExtractor.Extract("", Page);

        Assert.Empty(result.Links);
        Assert.Equal("", result.Title);
    }
}
