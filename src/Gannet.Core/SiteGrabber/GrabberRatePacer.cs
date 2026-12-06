using Gannet.Core.Security;

namespace Gannet.Core.SiteGrabber;

/// <summary>Thread-safe request pacer: hard ceiling of 4 req/s, optionally
/// slowed further by robots.txt Crawl-delay. Deterministic under a fake clock.</summary>
public sealed class GrabberRatePacer
{
    private readonly TimeProvider _time;
    private readonly object _gate = new();
    private readonly double _maxRps;
    private DateTimeOffset _lastReserved;
    private TimeSpan? _crawlDelay;

    public GrabberRatePacer(TimeProvider? timeProvider = null, double maxRequestsPerSecond = 4)
    {
        _time = timeProvider ?? TimeProvider.System;
        _maxRps = Math.Clamp(maxRequestsPerSecond, 0.01, ResourceLimitsPolicy.Default.MaxGrabberRequestsPerSecond);
        _lastReserved = _time.GetUtcNow();
        LastReservedUtc = _lastReserved;
    }

    public double MaxRequestsPerSecond => _maxRps;
    public TimeSpan? CrawlDelay => _crawlDelay;
    public TimeSpan EffectiveInterval
        => TimeSpan.FromSeconds(Math.Max(1.0 / _maxRps, (_crawlDelay ?? TimeSpan.Zero).TotalSeconds));
    public DateTimeOffset LastReservedUtc { get; private set; }
    public int ReservationCount { get; private set; }

    public void SetCrawlDelay(TimeSpan? delay)
        => _crawlDelay = delay is { } value && value > TimeSpan.Zero
            ? TimeSpan.FromSeconds(Math.Min(value.TotalSeconds, GrabberScopeOptions.MaxRobotsCrawlDelaySeconds))
            : null;

    public DateTimeOffset Reserve()
    {
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            var next = _lastReserved + EffectiveInterval;
            if (next < now) next = now;
            _lastReserved = next;
            LastReservedUtc = next;
            ReservationCount++;
            return next;
        }
    }

    public async Task WaitTurnAsync(CancellationToken ct = default)
    {
        var at = Reserve();
        if (_time != TimeProvider.System) return; // tests drive the clock explicitly
        var delay = at - _time.GetUtcNow();
        if (delay > TimeSpan.Zero) await Task.Delay(delay, ct).ConfigureAwait(false);
    }
}
