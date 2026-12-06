using Gannet.Core.Models;
using Xunit;

namespace Gannet.Core.Tests;

public sealed class SavedLoginTests
{
    [Fact]
    public void Matches_ExactHost_MatchesHttpAndHttps()
    {
        var login = new SavedLogin { HostPattern = "httpbin.org", Username = "u", Password = "p" };
        Assert.True(login.Matches("https://httpbin.org/basic-auth/testuser/testpass"));
        Assert.True(login.Matches("http://httpbin.org/get"));
        Assert.False(login.Matches("https://example.com/file"));
    }

    [Fact]
    public void Matches_WithSchemePrefix_StripsScheme()
    {
        var login = new SavedLogin { HostPattern = "https://httpbin.org", Username = "u", Password = "p" };
        Assert.True(login.Matches("https://httpbin.org/basic-auth/testuser/testpass"));
        Assert.True(login.Matches("http://httpbin.org/get"));
    }

    [Fact]
    public void Matches_SubdomainWildcard_MatchesDomainAndSubdomains()
    {
        var login = new SavedLogin { HostPattern = "*.example.com", Username = "u", Password = "p" };
        Assert.True(login.Matches("https://example.com/download"));
        Assert.True(login.Matches("https://sub.example.com/download"));
        Assert.True(login.Matches("https://deep.sub.example.com/download"));
        Assert.False(login.Matches("https://other.com/download"));
    }

    [Fact]
    public void Matches_PathPrefix_MatchesOnlyMatchingPaths()
    {
        var login = new SavedLogin { HostPattern = "httpbin.org/basic-auth", Username = "u", Password = "p" };
        Assert.True(login.Matches("https://httpbin.org/basic-auth/testuser/testpass"));
        Assert.True(login.Matches("https://httpbin.org/basic-auth/"));
        Assert.False(login.Matches("https://httpbin.org/bearer"));
        Assert.False(login.Matches("https://httpbin.org/get"));
    }

    [Fact]
    public void Matches_Port_EnforcesPort()
    {
        var login = new SavedLogin { HostPattern = "localhost:8080", Username = "u", Password = "p" };
        Assert.True(login.Matches("http://localhost:8080/file.dat"));
        Assert.False(login.Matches("http://localhost:3000/file.dat"));
        Assert.False(login.Matches("http://localhost/file.dat"));
    }

    [Fact]
    public void Matches_FtpSchemePrefixAndPath()
    {
        var login = new SavedLogin { HostPattern = "ftp://ftp.example.com/pub", Username = "u", Password = "p" };
        Assert.True(login.Matches("ftp://ftp.example.com/pub/file.zip"));
        Assert.False(login.Matches("ftp://ftp.example.com/private/file.zip"));
        Assert.False(login.Matches("ftp://other.example.com/pub/file.zip"));
    }
}
