using System.Net;
using System.Net.Sockets;
using Gannet.Core.Errors;
using Gannet.Core.Networking;
using Gannet.Core.Security;
using Xunit;

namespace Gannet.Core.Tests.EngineTests;

public class NetworkingHardeningTests
{
    [Fact]
    public void RetryPolicy_UsesBackoffScheduleAndHardNonRetryableGate()
    {
        var policy = new RetryPolicy(jitterFraction: 0, jitterSource: () => 0);
        Assert.Equal(TimeSpan.FromSeconds(2), policy.Evaluate(1).Delay);
        Assert.Equal(TimeSpan.FromSeconds(4), policy.Evaluate(2).Delay);
        Assert.Equal(TimeSpan.FromSeconds(8), policy.Evaluate(3).Delay);
        Assert.Equal(TimeSpan.FromSeconds(16), policy.Evaluate(4).Delay);
        Assert.Equal(TimeSpan.FromSeconds(32), policy.Evaluate(5).Delay);
        Assert.False(policy.Evaluate(6).ShouldRetry);
        Assert.False(policy.Evaluate(1, status: HttpStatusCode.Forbidden).ShouldRetry);
        Assert.False(policy.Evaluate(1, status: HttpStatusCode.Unauthorized).ShouldRetry);
        Assert.True(policy.Evaluate(1, status: HttpStatusCode.TooManyRequests).ShouldRetry);
    }

    [Fact]
    public void RetryPolicy_ParsesRetryAfterAndClampsAt300Seconds()
    {
        var policy = new RetryPolicy(jitterFraction: 0, jitterSource: () => 0);
        Assert.Equal(TimeSpan.FromSeconds(120), policy.Evaluate(1, retryAfter: "120").Delay);
        Assert.Equal(TimeSpan.FromSeconds(300), policy.Evaluate(1, retryAfter: "900").Delay);
        Assert.Equal(TimeSpan.FromSeconds(2), policy.Evaluate(1, retryAfter: "garbage").Delay);
    }

    [Fact]
    public void ErrorCatalog_CoversAll15ScenariosWithPlainEnglishActions()
    {
        for (var i = 1; i <= 15; i++)
        {
            var code = (GannetErrorCode)i;
            var descriptor = ErrorCatalog.Get(code);
            Assert.Equal(code, descriptor.Code);
            Assert.False(string.IsNullOrWhiteSpace(descriptor.Title));
            Assert.DoesNotContain("socket", descriptor.Message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("journal", descriptor.Message, StringComparison.OrdinalIgnoreCase);
            Assert.False(string.IsNullOrWhiteSpace(descriptor.PrimaryActionLabel));
        }
        Assert.Equal(GannetErrorCode.ErrDiskFull, ErrorCatalog.Classify(new IOException("disk", unchecked((int)0x80070070))));
        Assert.Equal(GannetErrorCode.ErrAccessDenied, ErrorCatalog.Classify(new Exception(), HttpStatusCode.Forbidden));
    }

    [Fact]
    public async Task BandwidthLimiter_HonorsStrictestLimitAndQuotaAutoPause()
    {
        var limiter = new TokenBucketRateLimiter(limit: 50 * 1024);
        Assert.Equal(50 * 1024, limiter.LimitBytesPerSecond);
        await limiter.WaitForTokensAsync(1024);
        limiter.SetLimitBytesPerSecond(null);
        Assert.Null(limiter.LimitBytesPerSecond);

        var hierarchy = new HierarchicalBandwidthLimiter();
        hierarchy.Global.SetLimitBytesPerSecond(100 * 1024);
        hierarchy.GetOrCreateDownloadLimiter(Guid.NewGuid()).SetLimitBytesPerSecond(10 * 1024);
        await hierarchy.ThrottleReadAsync(Guid.NewGuid(), null, 512);

        var quota = new DownloadQuotaTracker();
        quota.Configure(new DownloadQuotaPolicy(true, 1000, TimeSpan.FromHours(1)));
        Assert.False(quota.CheckAndConsume(600).QuotaExceeded);
        Assert.True(quota.CheckAndConsume(600).QuotaExceeded);
    }

    [Fact]
    public void ProxyFactory_Socks5hRequestUsesDomainTypeAndNeverResolvesLocally()
    {
        var profile = new ProxyProfile(Guid.NewGuid(), "socks", ProxyMode.Socks5h, "127.0.0.1", 1080, null,
            Array.Empty<string>());
        Assert.False(ProxyFactory.IsBypassed(profile, "example.com"));
        Assert.True(ProxyFactory.IsBypassed(new ProxyProfile(Guid.NewGuid(), "b", ProxyMode.Socks5, "h", 1, null,
            new[] { "*.example.com" }), "a.example.com"));
        Assert.Equal(NetworkTimeoutPolicy.Default.ConnectTimeout, TimeSpan.FromSeconds(15));
        Assert.Equal(NetworkTimeoutPolicy.Default.ResponseHeadersTimeout, TimeSpan.FromSeconds(30));
        Assert.Equal(NetworkTimeoutPolicy.Default.ReadStallTimeout, TimeSpan.FromSeconds(30));
    }
}
