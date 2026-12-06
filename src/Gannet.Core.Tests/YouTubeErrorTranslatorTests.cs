using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

public sealed class YouTubeErrorTranslatorTests
{
    [Fact]
    public void Translate_MembersOnlyLine_ReturnsActionableGuidanceAndDetails()
    {
        const string rawLine = "ERROR: [youtube] dQw4w9WgXcQ: Join this channel to get access to members-only content like this video, and other exclusive perks.";

        var result = YouTubeErrorTranslator.Translate(rawLine);

        Assert.Contains("members-only", result);
        Assert.Contains("channel membership", result);
        Assert.Contains("re-capture", result);
        Assert.Contains("Details:", result);
        Assert.Contains(rawLine, result);
    }

    [Theory]
    [InlineData("ERROR: [youtube] abc: Sign in to confirm your age. This video may be inappropriate for some users.", "This video is age-restricted. Sign in to YouTube in your browser, then re-capture the link in Gannet and retry.")]
    [InlineData("ERROR: [youtube] abc: This video is private.", "This video is private.")]
    [InlineData("ERROR: [youtube] abc: Video unavailable. This video has been removed by the uploader", "This video is no longer available.")]
    [InlineData("ERROR: [youtube] abc: This video is not available in your country.", "This video isn't available in your region.")]
    [InlineData("ERROR: [youtube] abc: The provided YouTube account cookies are no longer valid.", "YouTube sign-in has expired. Re-capture the link from your browser, then retry.")]
    [InlineData("ERROR: [youtube] abc: Requested format is not available. Use --list-formats for a list of available formats", "YouTube didn't offer a downloadable format for this video. Try again or choose a different quality.")]
    [InlineData("ERROR: [youtube] abc: This video is DRM protected (Widevine).", "This video is DRM-protected and can't be downloaded.")]
    [InlineData("ERROR: [youtube] abc: Sign in to confirm you're not a bot", "YouTube requires a sign-in check. Open the video in your browser, complete the check, then retry.")]
    [InlineData("ERROR: Unsupported URL: https://www.youtube.com/unsupported", "This YouTube link isn't supported.")]
    [InlineData("ERROR: unable to download video data: HTTP Error 403: Forbidden", "YouTube refused the download request. Re-capture the link from your browser, then retry.")]
    public void Translate_KnownErrors_ReturnsExpectedGuidance(string rawError, string expectedGuidance)
    {
        var result = YouTubeErrorTranslator.Translate(rawError);

        Assert.Contains(expectedGuidance, result);
        Assert.Contains($"{Environment.NewLine}Details: {rawError}", result);
    }

    [Fact]
    public void Translate_UnknownError_ReturnsLastNonEmptyLineWithoutDetails()
    {
        var rawError = $"WARNING: transient issue{Environment.NewLine}ERROR: Unexpected network reset{Environment.NewLine}   ";

        var result = YouTubeErrorTranslator.Translate(rawError);

        Assert.Equal("ERROR: Unexpected network reset", result);
        Assert.DoesNotContain("Details:", result);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \t  ")]
    public void Translate_NullOrWhitespace_ReturnsSuppliedFallback(string? rawError)
    {
        const string fallback = "Custom fallback error";

        var result = YouTubeErrorTranslator.Translate(rawError, fallback);

        Assert.Equal(fallback, result);
    }

    [Fact]
    public void Translate_MultiLineError_UsesLastNonEmptyLineInDetails()
    {
        const string lastLine = "ERROR: [youtube] xyz: Video unavailable";
        var rawError = $"WARNING: [youtube] Falling back to generic client{Environment.NewLine}{lastLine}{Environment.NewLine}   {Environment.NewLine}";

        var result = YouTubeErrorTranslator.Translate(rawError);

        Assert.Contains("This video is no longer available.", result);
        Assert.EndsWith($"{Environment.NewLine}Details: {lastLine}", result);
    }
}
