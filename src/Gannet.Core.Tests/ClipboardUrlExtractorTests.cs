using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

public class ClipboardUrlExtractorTests
{
    [Fact]
    public void ExtractsFirstUrlFromProse()
    {
        Assert.True(ClipboardUrlExtractor.TryExtractFirst(
            "Copied from chat: https://example.com/files/report.pdf thanks", out var url));
        Assert.Equal("https://example.com/files/report.pdf", url);
    }

    [Fact]
    public void ExtractsFirstWhenSeveralUrlsArePresent()
    {
        Assert.True(ClipboardUrlExtractor.TryExtractFirst(
            "https://example.com/one.zip then https://example.com/two.zip", out var url));
        Assert.Equal("https://example.com/one.zip", url);
    }

    [Theory]
    [InlineData("https://example.com/file.zip.", "https://example.com/file.zip")]
    [InlineData("https://example.com/file.zip,", "https://example.com/file.zip")]
    [InlineData("https://example.com/file.zip;", "https://example.com/file.zip")]
    [InlineData("https://example.com/file.zip)", "https://example.com/file.zip")]
    [InlineData("https://example.com/file.zip).", "https://example.com/file.zip")]
    [InlineData("https://example.com/file.zip>", "https://example.com/file.zip")]
    [InlineData("https://example.com/file.zip'", "https://example.com/file.zip")]
    [InlineData("https://example.com/file.zip\"", "https://example.com/file.zip")]
    public void TrimsTrailingSentencePunctuation(string text, string expected)
    {
        Assert.True(ClipboardUrlExtractor.TryExtractFirst(text, out var url));
        Assert.Equal(expected, url);
    }

    [Fact]
    public void AcceptsUppercaseSchemeAndNormalizesIt()
    {
        Assert.True(ClipboardUrlExtractor.TryExtractFirst(
            "HTTPS://EXAMPLE.COM/FILE.ZIP", out var url));
        Assert.Equal("https://example.com/FILE.ZIP", url);
    }

    [Fact]
    public void PreservesQueryAndFragment()
    {
        Assert.True(ClipboardUrlExtractor.TryExtractFirst(
            "https://example.com/download?id=1&x=two#part", out var url));
        Assert.Equal("https://example.com/download?id=1&x=two#part", url);
    }

    [Fact]
    public void StopsAtWhitespace()
    {
        Assert.True(ClipboardUrlExtractor.TryExtractFirst(
            "https://example.com/a.zip\nsecond line", out var url));
        Assert.Equal("https://example.com/a.zip", url);
    }

    [Theory]
    [InlineData("ftp://example.com/file.zip")]
    [InlineData("file:///C:/file.zip")]
    [InlineData("mailto:owner@example.com")]
    [InlineData("just some text without a link")]
    [InlineData("http://")]
    [InlineData("https://")]
    public void RejectsUnsupportedOrMalformedInput(string text)
    {
        Assert.False(ClipboardUrlExtractor.TryExtractFirst(text, out var url));
        Assert.Equal(string.Empty, url);
    }

    [Fact]
    public void MagnetIsAccepted()
    {
        var magnet = "magnet:?xt=urn:btih:dee309c89c2d38fc8fb4611f32eee5f5cb1a1794&dn=Example.iso";
        Assert.True(ClipboardUrlExtractor.TryExtractFirst(magnet, out var url));
        Assert.Equal(magnet, url);
    }

    [Fact]
    public void MagnetBuriedInProseIsExtracted()
    {
        var magnet = "grabbing this now: magnet:?xt=urn:btih:dee309c89c2d38fc8fb4611f32eee5f5cb1a1794&dn=x.iso please";
        Assert.True(ClipboardUrlExtractor.TryExtractFirst(magnet, out var url));
        Assert.Contains("urn:btih:dee309c89c2d38fc8fb4611f32eee5f5cb1a1794", url);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void RejectsBlankInput(string? text)
    {
        Assert.False(ClipboardUrlExtractor.TryExtractFirst(text, out var url));
        Assert.Equal(string.Empty, url);
    }
}
