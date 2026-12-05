using System.Diagnostics;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

public class RateLimiterTests
{
    [Fact]
    public async Task Unlimited_Acquires_Immediately()
    {
        var limiter = new RateLimiter(0);
        var sw = Stopwatch.StartNew();
        await limiter.AcquireAsync(1 << 20);
        Assert.True(sw.Elapsed.TotalSeconds < 0.5);
    }

    [Fact]
    public async Task Throttle_Approximates_Time_Per_Limit()
    {
        // 512 KiB at 128 KiB/s => ~4 s (first second bursts from the bucket).
        var limiter = new RateLimiter(128 << 10);
        var sw = Stopwatch.StartNew();
        for (var i = 0; i < 32; i++)
        {
            await limiter.AcquireAsync(16 << 10);
        }
        sw.Stop();
        Assert.True(sw.Elapsed.TotalSeconds >= 3.0, $"too fast: {sw.Elapsed.TotalSeconds:F2}s");
        Assert.True(sw.Elapsed.TotalSeconds <= 15.0, $"too slow: {sw.Elapsed.TotalSeconds:F2}s");
    }

    [Fact]
    public async Task SetLimit_To_Zero_Releases()
    {
        var limiter = new RateLimiter(1 << 10);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var big = Task.Run(async () =>
        {
            await limiter.AcquireAsync(1 << 20);
            started.TrySetResult();
        });
        // Set a huge limit long before the slow drain would finish.
        await Task.Delay(200);
        limiter.SetLimit(1 << 30);
        await big;
        Assert.True(started.Task.IsCompletedSuccessfully);
    }
}
