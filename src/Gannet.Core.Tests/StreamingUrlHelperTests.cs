using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

public sealed class StreamingUrlHelperTests
{
    [Theory]
    [InlineData("https://www.netflix.com/watch/81519291?trackId=264293154&t=10", "https://www.netflix.com/title/81519291", true)]
    [InlineData("https://www.netflix.com/in/watch/81519291", "https://www.netflix.com/title/81519291", true)]
    [InlineData("https://www.netflix.com/title/81519291", "https://www.netflix.com/title/81519291", true)]
    [InlineData("https://www.netflix.com/watch/12345", "https://www.netflix.com/title/12345", true)]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", "https://www.youtube.com/watch?v=dQw4w9WgXcQ", false)]
    [InlineData("https://example.com/archive.zip", "https://example.com/archive.zip", false)]
    public void NormalizeStreamingUrl_HandlesNetflixAndNonNetflix(string input, string expected, bool expectedIsNetflix)
    {
        var result = StreamingUrlHelper.NormalizeStreamingUrl(input, out var isNetflix);
        Assert.Equal(expected, result);
        Assert.Equal(expectedIsNetflix, isNetflix);
    }

    [Theory]
    [InlineData("https://www.netflix.com/watch/81519291", true)]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", true)]
    [InlineData("https://youtu.be/dQw4w9WgXcQ", true)]
    [InlineData("https://vimeo.com/12345678", true)]
    [InlineData("https://www.tiktok.com/@user/video/12345", true)]
    [InlineData("https://twitter.com/user/status/12345", true)]
    [InlineData("https://x.com/user/status/12345", true)]
    [InlineData("https://example.com/test.bin", false)]
    [InlineData("ftp://ftp.test/file.iso", false)]
    public void IsStreamingPlatformUrl_IdentifiesKnownPlatforms(string input, bool expected)
    {
        var result = StreamingUrlHelper.IsStreamingPlatformUrl(input);
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", true)]
    [InlineData("https://www.youtube.com/shorts/dQw4w9WgXcQ", true)]
    [InlineData("https://www.youtube.com/live/dQw4w9WgXcQ", true)]
    [InlineData("https://youtu.be/dQw4w9WgXcQ", true)]
    [InlineData("https://www.youtube.com/feed/subscriptions", false)]
    [InlineData("https://www.netflix.com/watch/81519291", false)]
    public void IsYouTubeWatchUrl_IdentifiesYouTubeWatchUrls(string input, bool expected)
    {
        var result = StreamingUrlHelper.IsYouTubeWatchUrl(input);
        Assert.Equal(expected, result);
    }
}
