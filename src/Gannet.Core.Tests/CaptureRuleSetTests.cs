using Gannet.Core.Models;
using Xunit;

namespace Gannet.Core.Tests;

public class CaptureRuleSetTests
{
    [Fact]
    public void Defaults_IncludeExpectedBrowserTypes()
    {
        var rules = new CaptureRuleSet();

        Assert.Contains("zip", rules.FileTypes);
        Assert.Contains("pdf", rules.FileTypes);
        Assert.Contains("mp4", rules.FileTypes);
        Assert.Contains("exe", rules.FileTypes);
        Assert.Contains("torrent", rules.FileTypes);
        Assert.Contains("svg", rules.FileTypes);
        Assert.Contains("png", rules.FileTypes);
        Assert.Contains("ico", rules.FileTypes);
        Assert.Contains("woff2", rules.FileTypes);
        Assert.Contains("csv", rules.FileTypes);
        Assert.Contains("cab", rules.FileTypes);
        Assert.Contains("xapk", rules.FileTypes);
        Assert.Contains("jar", rules.FileTypes);
        Assert.DoesNotContain("html", rules.FileTypes);
    }

    [Fact]
    public void ParseTypes_NormalizesDotsCaseAndSeparators()
    {
        var types = CaptureRuleSet.ParseTypes(" .ZIP  pdf,*.RAR;\t7z ");

        Assert.Equal(new[] { "zip", "pdf", "rar", "7z" }, types);
    }

    [Fact]
    public void ParseTypes_RejectsUnsafeTokens()
    {
        var types = CaptureRuleSet.ParseTypes("ok ../bad a/b * 9lives_ok");

        Assert.Equal(new[] { "ok", "9lives_ok" }, types);
    }

    [Theory]
    [InlineData("https://example.com/file.zip", "zip")]
    [InlineData("https://example.com/a/b/File.PDF?token=1", "pdf")]
    [InlineData("https://example.com/a/file.tar.gz", "gz")]
    [InlineData("https://example.com/download", "")]
    [InlineData("https://example.com/a.b/", "")]
    public void ExtensionFromUrl_ExtractsTheLastPathExtension(string url, string expected)
    {
        Assert.Equal(expected, CaptureRuleSet.ExtensionFromUrl(url));
    }

    [Fact]
    public void ExtensionFromMime_MapsKnownTypesOnly()
    {
        Assert.Equal("pdf", CaptureRuleSet.ExtensionFromMime("application/pdf; charset=binary"));
        Assert.Equal("docx", CaptureRuleSet.ExtensionFromMime(
            "application/vnd.openxmlformats-officedocument.wordprocessingml.document"));
        Assert.Equal("mp4", CaptureRuleSet.ExtensionFromMime("video/mp4"));
        Assert.Equal("svg", CaptureRuleSet.ExtensionFromMime("image/svg+xml; charset=utf-8"));
        Assert.Equal("woff2", CaptureRuleSet.ExtensionFromMime("font/woff2"));
        Assert.Equal("ico", CaptureRuleSet.ExtensionFromMime("image/vnd.microsoft.icon"));
        Assert.Equal("csv", CaptureRuleSet.ExtensionFromMime("text/csv"));
        Assert.Equal("", CaptureRuleSet.ExtensionFromMime("application/octet-stream"));
        Assert.Equal("", CaptureRuleSet.ExtensionFromMime("text/html"));
    }

    [Fact]
    public void AutomaticCapture_AllowsDefaultType()
    {
        var rules = new CaptureRuleSet();

        Assert.True(rules.IsAutomaticCaptureAllowed("https://example.com/file.zip"));
        Assert.True(rules.IsAutomaticCaptureAllowed("https://example.com/icon.svg"));
    }

    [Fact]
    public void AutomaticCapture_RejectsUnknownType()
    {
        var rules = new CaptureRuleSet();

        Assert.False(rules.IsAutomaticCaptureAllowed("https://example.com/page.html"));
        Assert.False(rules.IsAutomaticCaptureAllowed("https://example.com/download?id=1"));
    }

    [Fact]
    public void AutomaticCapture_HonorsCustomTypeList()
    {
        var rules = new CaptureRuleSet { FileTypes = new List<string> { "pdf", "bin" } };

        Assert.True(rules.IsAutomaticCaptureAllowed("https://example.com/manual.pdf"));
        Assert.True(rules.IsAutomaticCaptureAllowed("https://example.com/blob", "payload.bin"));
        Assert.False(rules.IsAutomaticCaptureAllowed("https://example.com/archive.zip"));
    }

    [Fact]
    public void AutomaticCapture_EmptyTypeListDisablesEverything()
    {
        var rules = new CaptureRuleSet { FileTypes = new List<string>() };

        Assert.False(rules.IsAutomaticCaptureAllowed("https://example.com/file.zip", "file.zip", "application/zip"));
    }

    [Fact]
    public void AutomaticCapture_PrefersFilenameOverMime()
    {
        var rules = new CaptureRuleSet { FileTypes = new List<string> { "bin" } };

        Assert.True(rules.IsAutomaticCaptureAllowed(
            "https://example.com/download", "setup.bin", "application/octet-stream"));
        Assert.False(rules.IsAutomaticCaptureAllowed(
            "https://example.com/download", "setup.exe", "application/octet-stream"));
    }

    [Fact]
    public void AutomaticCapture_UsesMimeOnlyWhenNoExtensionExists()
    {
        var rules = new CaptureRuleSet();

        Assert.True(rules.IsAutomaticCaptureAllowed(
            "https://example.com/download", null, "application/pdf"));
        Assert.False(rules.IsAutomaticCaptureAllowed(
            "https://example.com/download", null, "application/octet-stream"));
    }

    [Theory]
    [InlineData("example.com", "https://example.com/file.zip", true)]
    [InlineData("example.com", "https://cdn.example.com/file.zip", true)]
    [InlineData("*.example.com", "https://cdn.example.com/file.zip", true)]
    [InlineData("*.example.com", "https://example.com/file.zip", true)]
    [InlineData("*.example.com", "https://badexample.com/file.zip", false)]
    [InlineData("*googlevideo.com", "https://rr3---sn.googlevideo.com/v", true)]
    [InlineData("https://media.example.com/path", "https://media.example.com/file.zip", true)]
    public void ExcludedSites_MatchHostsAndWildcards(string pattern, string url, bool excluded)
    {
        var rules = new CaptureRuleSet { ExcludedSites = new List<string> { pattern } };

        Assert.Equal(excluded, rules.IsSiteExcluded(new Uri(url)));
    }

    [Fact]
    public void ExcludedSite_DisablesAutomaticCaptureEvenForKnownType()
    {
        var rules = new CaptureRuleSet { ExcludedSites = new List<string> { "*.example.com" } };

        Assert.False(rules.IsAutomaticCaptureAllowed("https://cdn.example.com/file.zip"));
        Assert.True(rules.IsAutomaticCaptureAllowed("https://other.example.net/file.zip"));
    }

    [Theory]
    [InlineData("https://example.com/private", "https://example.com/private/file.zip", true)]
    [InlineData("example.com/private", "https://example.com/private/file.zip", true)]
    [InlineData("https://example.com/private/*", "https://example.com/private/a/b.zip", true)]
    [InlineData("https://example.com/private/*", "https://example.com/public/a.zip", false)]
    [InlineData("example.com/private/*", "https://example.com/private/a/b.zip", true)]
    [InlineData("example.com/private/*", "https://example.com/public/a.zip", false)]
    [InlineData("*/private/*", "https://cdn.example.com/a/private/b.zip", true)]
    [InlineData("*.zip", "https://example.com/private/a.zip", true)]
    [InlineData("*.zip", "https://example.com/private/a.pdf", false)]
    public void ExcludedAddresses_MatchPrefixAndWildcards(string pattern, string url, bool excluded)
    {
        var rules = new CaptureRuleSet { ExcludedAddresses = new List<string> { pattern } };

        Assert.Equal(excluded, rules.IsAddressExcluded(new Uri(url)));
    }

    [Fact]
    public void NonHttpSchemes_AreNeverAutomaticallyCaptured()
    {
        var rules = new CaptureRuleSet();

        Assert.False(rules.IsAutomaticCaptureAllowed("ftp://example.com/file.zip"));
        Assert.False(rules.IsAutomaticCaptureAllowed("file:///C:/file.zip"));
        Assert.False(rules.IsAutomaticCaptureAllowed("not a url"));
    }

    [Fact]
    public void DefaultFileTypes_IncludeConnectorImageAndFontAdditions_AndExcludeHtml()
    {
        string[] expectedAdditions =
        {
            "jpg", "jpeg", "png", "gif", "webp", "svg", "bmp", "ico", "tif", "tiff", "avif", "heic", "heif",
            "woff", "woff2", "ttf", "otf", "eot"
        };
        foreach (var ext in expectedAdditions)
        {
            Assert.Contains(ext, CaptureRuleSet.DefaultFileTypes);
        }
        Assert.DoesNotContain("html", CaptureRuleSet.DefaultFileTypes);
    }

    [Fact]
    public void WildcardMatch_IsCaseSensitiveAndIterative()
    {
        Assert.True(CaptureRuleSet.WildcardMatch("*.example.com", "cdn.example.com"));
        Assert.False(CaptureRuleSet.WildcardMatch("*.example.com", "cdn.example.org"));
        Assert.True(CaptureRuleSet.WildcardMatch("a*b*c", "aXXbYYc"));
        Assert.False(CaptureRuleSet.WildcardMatch("a*b*c", "aXXbYY"));
    }
}
