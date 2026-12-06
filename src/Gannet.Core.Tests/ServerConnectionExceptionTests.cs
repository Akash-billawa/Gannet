using Gannet.Core.Models;
using Xunit;

namespace Gannet.Core.Tests;

public class ServerConnectionExceptionTests
{
    [Fact]
    public void Matches_ExactHost_ReturnsTrue()
    {
        var ex = new ServerConnectionException
        {
            ServerPattern = "example.com",
            Protocol = "ANY",
            MaxConnections = 2
        };

        Assert.True(ex.Matches("https://example.com/file.zip"));
        Assert.True(ex.Matches("http://example.com/file.zip"));
        Assert.False(ex.Matches("https://other.com/file.zip"));
    }

    [Fact]
    public void Matches_WildcardSubdomain_ReturnsTrueForSubdomains()
    {
        var ex = new ServerConnectionException
        {
            ServerPattern = "*.example.com",
            Protocol = "HTTPS",
            MaxConnections = 4
        };

        Assert.True(ex.Matches("https://sub.example.com/video.mp4"));
        Assert.True(ex.Matches("https://deep.sub.example.com/video.mp4"));
        Assert.True(ex.Matches("https://example.com/video.mp4"));
        // Protocol mismatch
        Assert.False(ex.Matches("http://sub.example.com/video.mp4"));
    }

    [Fact]
    public void Matches_ProtocolFilter_Enforced()
    {
        var ex = new ServerConnectionException
        {
            ServerPattern = "*speedtest*",
            Protocol = "HTTP",
            MaxConnections = 1
        };

        Assert.True(ex.Matches("http://speedtest.telecom.net/100mb.bin"));
        Assert.False(ex.Matches("https://speedtest.telecom.net/100mb.bin"));
    }

    [Fact]
    public void Matches_WildcardPattern_MatchesAnywhere()
    {
        var ex = new ServerConnectionException
        {
            ServerPattern = "*googlevideo.com",
            Protocol = "ANY",
            MaxConnections = 8
        };

        Assert.True(ex.Matches("https://rr3---sn-4g5ednls.googlevideo.com/videoplayback"));
        Assert.False(ex.Matches("https://youtube.com/watch?v=123"));
    }
}
