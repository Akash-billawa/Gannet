using System.Net;
using Gannet.Core.Security;
using Xunit;

namespace Gannet.Core.Tests.Security;

public class UrlGuardAndRedirectPolicyTests
{
    private readonly UrlGuard _guard = new();
    private static UrlValidationContext Ctx(UrlSourceKind kind, bool ftp = false) => new(kind, ftp);

    [Theory]
    [InlineData("file:///C:/Windows/win.ini")]
    [InlineData("smb://server/share/file")]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,hi")]
    public void ForbiddenSchemes_AreRejected(string url)
        => Assert.False(_guard.IsAllowed(url, Ctx(UrlSourceKind.UserTypedDirect)));

    [Fact]
    public void ControlCharactersAndUncPaths_AreRejected()
    {
        Assert.Equal("ERR_CONTROL_CHARACTER", _guard.Validate("https://example.com/a\r\nX: evil", Ctx(UrlSourceKind.UserTypedDirect)).ErrorCode);
        Assert.Equal("ERR_CONTROL_CHARACTER", _guard.Validate("https://example.com/a\0b", Ctx(UrlSourceKind.UserTypedDirect)).ErrorCode);
        Assert.Equal("ERR_UNC_PATH", _guard.Validate("\\\\server\\share\\file", Ctx(UrlSourceKind.UserTypedDirect)).ErrorCode);
        Assert.Equal("ERR_URL_TOO_LONG", _guard.Validate("https://example.com/" + new string('a', 8200), Ctx(UrlSourceKind.UserTypedDirect)).ErrorCode);
    }

    [Theory]
    [InlineData("http://127.0.0.1/x")]
    [InlineData("http://::1/x")]
    [InlineData("http://[::ffff:127.0.0.1]/x")]
    [InlineData("http://0x7f000001/x")]
    [InlineData("http://2130706433/x")]
    [InlineData("http://169.254.169.254/latest/meta-data")]
    [InlineData("http://[fe80::1]/x")]
    [InlineData("http://0.0.0.0/x")]
    [InlineData("http://10.0.0.1/x")]
    [InlineData("http://192.168.1.1/x")]
    [InlineData("http://100.64.0.1/x")]
    [InlineData("http://224.0.0.1/x")]
    public void SsrfTargets_BlockedForServerRedirect(string url)
        => Assert.False(_guard.IsAllowed(url, Ctx(UrlSourceKind.ServerRedirect)));

    [Theory]
    [InlineData("http://127.0.0.1:8080/test.bin")]
    [InlineData("http://192.168.1.50/iso")]
    public void UserTypedDirect_AllowsLoopbackAndLan(string url)
        => Assert.True(_guard.IsAllowed(url, Ctx(UrlSourceKind.UserTypedDirect)));

    [Fact]
    public void ValidateResolvedAddress_UnwrapsIpv4MappedIpv6()
    {
        Assert.False(_guard.ValidateResolvedAddress(IPAddress.Parse("::ffff:127.0.0.1"), Ctx(UrlSourceKind.ServerRedirect)));
        Assert.False(_guard.ValidateResolvedAddress(IPAddress.Parse("::ffff:169.254.169.254"), Ctx(UrlSourceKind.BrowserCaptured)));
        Assert.True(_guard.ValidateResolvedAddress(IPAddress.Parse("::ffff:8.8.8.8"), Ctx(UrlSourceKind.ServerRedirect)));
    }

    [Fact]
    public void RedirectPolicy_BlocksHttpsDowngrade_OverMaxHops_AndLoops()
    {
        var policy = new RedirectPolicy(_guard);
        var downgrade = policy.Evaluate(new Uri("https://example.com/a"), new Uri("http://example.com/b"), 1);
        Assert.False(downgrade.IsAllowed);
        Assert.Equal("ERR_HTTPS_DOWNGRADE_BLOCKED", downgrade.ErrorCode);

        var max = policy.Evaluate(new Uri("https://example.com/a"), new Uri("https://example.com/b"), 11);
        Assert.False(max.IsAllowed);
        Assert.Equal("ERR_TOO_MANY_REDIRECTS", max.ErrorCode);

        var visited = new HashSet<string> { "https://example.com/a" };
        var loop = policy.Evaluate(new Uri("https://example.com/z"), new Uri("https://example.com/a"), 2, visited);
        Assert.False(loop.IsAllowed);
        Assert.Equal("ERR_REDIRECT_LOOP", loop.ErrorCode);
    }

    [Fact]
    public void RedirectPolicy_StripsOriginCredentials_OnlyOnCrossOrigin()
    {
        var policy = new RedirectPolicy(_guard);
        var same = policy.Evaluate(new Uri("https://example.com/a"), new Uri("https://example.com/b"), 1);
        Assert.True(same.IsAllowed);
        Assert.False(same.StripOriginCredentials);

        var crossHost = policy.Evaluate(new Uri("https://example.com/a"), new Uri("https://other.example/b"), 1);
        Assert.True(crossHost.IsAllowed);
        Assert.True(crossHost.StripOriginCredentials);

        var crossPort = policy.Evaluate(new Uri("https://example.com/a"), new Uri("https://example.com:8443/b"), 1);
        Assert.True(crossPort.StripOriginCredentials);
    }

    [Fact]
    public void RedirectPolicy_RejectsPublicToPrivateEvenWhenCurrentIsHttps()
    {
        var policy = new RedirectPolicy(_guard);
        var result = policy.Evaluate(new Uri("https://example.com/a"), new Uri("https://127.0.0.1/b"), 1);
        Assert.False(result.IsAllowed);
        Assert.Equal("ERR_SSRF_BLOCKED", result.ErrorCode);
    }

    [Fact]
    public void Ftp_RequiresExplicitOptIn()
    {
        Assert.False(_guard.IsAllowed("ftp://example.com/file.zip", Ctx(UrlSourceKind.UserTypedDirect)));
        Assert.True(_guard.IsAllowed("ftp://example.com/file.zip", Ctx(UrlSourceKind.UserTypedDirect, ftp: true)));
    }
}
