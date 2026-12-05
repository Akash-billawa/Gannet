using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests.EngineTests;

internal sealed class AdvancingTimeProvider : TimeProvider
{
    private DateTimeOffset _now = new(2026, 11, 24, 12, 0, 0, TimeSpan.Zero);
    public void Advance(TimeSpan delta) => _now += delta;
    public override DateTimeOffset GetUtcNow() => _now;
}

public class HostThrottleRegistryTests
{
    [Fact]
    public void ThrottleEvents_HalveCapAndHoldForFifteenMinutes()
    {
        var time = new AdvancingTimeProvider();
        var registry = new HostThrottleRegistry(time);
        Assert.Equal(4, registry.RecordThrottleEvent("Example.COM", 8));
        Assert.Equal(2, registry.RecordThrottleEvent("example.com", 8));
        Assert.Equal(1, registry.RecordThrottleEvent("example.com", 4));
        Assert.Equal(1, registry.RecordThrottleEvent("example.com", 2));
        Assert.Equal(1, registry.RecordThrottleEvent("example.com", 1));
        Assert.Equal(1, registry.GetEffectiveMaxSegments("EXAMPLE.com", 16));
        Assert.True(registry.IsHostThrottled("example.com"));

        time.Advance(TimeSpan.FromMinutes(15));
        Assert.False(registry.IsHostThrottled("example.com")); // 15-minute window has expired
        Assert.Equal(16, registry.GetEffectiveMaxSegments("example.com", 16));
    }

    [Fact]
    public void RequestedSegments_AreClampedToPolicyCeiling()
    {
        var registry = new HostThrottleRegistry();
        Assert.Equal(16, registry.GetEffectiveMaxSegments("host", 999));
        Assert.Equal(1, registry.GetEffectiveMaxSegments("host", -5));
        registry.ClearExpired();
    }
}
