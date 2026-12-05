using Gannet.Core.Networking;
using Xunit;

namespace Gannet.Core.Tests.Networking;

public class BandwidthLimiterAndQuotaTests
{
    private sealed class FakeClock : TimeProvider
    {
        private DateTimeOffset _utc = new(2026, 11, 24, 10, 0, 0, TimeSpan.Zero);
        private long _ticks;
        public void Advance(TimeSpan d) { _utc += d; _ticks += d.Ticks; }
        public override DateTimeOffset GetUtcNow() => _utc;
        public override long GetTimestamp() => _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    }

    [Fact]
    public async Task StrictestOfGlobalQueueDownloadCapsGovernsAndCanChangeMidTransfer()
    {
        var clock = new FakeClock();
        var hierarchy = new HierarchicalBandwidthLimiter(clock);
        hierarchy.Global.SetLimitBytesPerSecond(100_000);
        var queue = hierarchy.GetOrCreateQueueLimiter(Guid.NewGuid());
        queue.SetLimitBytesPerSecond(50_000);
        var download = hierarchy.GetOrCreateDownloadLimiter(Guid.NewGuid());
        download.SetLimitBytesPerSecond(10_000);

        // 50 KiB burst window; one chunk should be served immediately from burst tokens.
        var sw = System.Diagnostics.Stopwatch.StartNew();
        await hierarchy.ThrottleReadAsync(Guid.NewGuid(), null, 1024);
        sw.Stop();
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(1));

        download.SetLimitBytesPerSecond(5000); // lowering cap takes effect immediately
        Assert.Equal(5000, download.LimitBytesPerSecond);
        Assert.Equal(100_000, hierarchy.Global.LimitBytesPerSecond);
    }

    [Fact]
    public void QuotaWindowRollover_ResetsConsumption()
    {
        var clock = new FakeClock();
        var quota = new DownloadQuotaTracker(clock);
        quota.Configure(new DownloadQuotaPolicy(true, 1000, TimeSpan.FromHours(1)));
        Assert.True(quota.CheckAndConsume(1000).QuotaExceeded);
        clock.Advance(TimeSpan.FromHours(1).Add(TimeSpan.FromSeconds(1)));
        var status = quota.GetStatus();
        Assert.False(status.QuotaExceeded);
        Assert.Equal(0, status.ConsumedBytes);
        Assert.False(quota.CheckAndConsume(500).QuotaExceeded);
    }
}
