namespace Gannet.Core.Engine;

// Token-bucket speed limiter (0 = unlimited). One shared instance caps the
// aggregate byte rate of every download that references it: buckets fill at
// limit bytes/second, burst capacity is one second, and partial grants let a
// large read chunk drain gradually when the limit is smaller than the chunk.
public sealed class RateLimiter
{
    private readonly object _gate = new();
    private long _limit;
    private long _tokens;
    private long _refillStamp;

    public RateLimiter(long bytesPerSecond)
    {
        SetLimit(bytesPerSecond);
    }

    public void SetLimit(long bytesPerSecond)
    {
        lock (_gate)
        {
            _limit = Math.Max(bytesPerSecond, 0);
            _tokens = _limit;
            _refillStamp = Environment.TickCount64;
        }
    }

    public async ValueTask AcquireAsync(int wanted, CancellationToken ct = default)
    {
        if (wanted <= 0) return;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            long remaining;
            lock (_gate)
            {
                remaining = wanted;
                if (_limit <= 0) return;
                Refill();
                if (_tokens > 0)
                {
                    var grant = Math.Min(_tokens, remaining);
                    _tokens -= grant;
                    remaining -= grant;
                }
            }
            if (remaining <= 0) return;
            wanted = (int)Math.Min(remaining, int.MaxValue);
            await Task.Delay(15, ct);
        }
    }

    private void Refill()
    {
        var now = Environment.TickCount64;
        var elapsed = now - _refillStamp;
        if (elapsed <= 0) return;
        _refillStamp = now;
        var gained = elapsed * _limit / 1000;
        _tokens = Math.Min(_tokens + gained, _limit);
    }
}
