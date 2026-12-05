namespace Gannet.Core.Networking;

public interface IRateLimiter
{
    void SetLimitBytesPerSecond(long? bytesPerSecond);
    long? LimitBytesPerSecond { get; }
    ValueTask WaitForTokensAsync(int byteCount, CancellationToken ct = default);
}

/// <summary>WP-2.2 token-bucket limiter with fractional refill (REQ-ENG-013).</summary>
public sealed class TokenBucketRateLimiter : IRateLimiter
{
    private readonly object _gate = new();
    private readonly TimeProvider _time;
    private long? _limit;
    private double _tokens;
    private double _burst;
    private long _lastTicks;

    public TokenBucketRateLimiter(TimeProvider? timeProvider = null, long? limit = null)
    {
        _time = timeProvider ?? TimeProvider.System;
        _lastTicks = _time.GetTimestamp();
        if (limit.HasValue) SetLimitBytesPerSecond(limit);
    }

    public long? LimitBytesPerSecond { get { lock (_gate) return _limit; } }

    public void SetLimitBytesPerSecond(long? bytesPerSecond)
    {
        lock (_gate)
        {
            _limit = bytesPerSecond is > 0 ? bytesPerSecond : null;
            _burst = _limit.HasValue
                ? Math.Clamp(_limit.Value / 4.0, 16_384, 1_048_576)
                : 0;
            _tokens = _burst;
            _lastTicks = _time.GetTimestamp();
        }
    }

    public async ValueTask WaitForTokensAsync(int byteCount, CancellationToken ct = default)
    {
        if (byteCount <= 0) return;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            long waitMs = 0;
            lock (_gate)
            {
                RefillLocked();
                if (_limit is null || _tokens >= byteCount)
                {
                    if (_limit is not null) _tokens -= byteCount;
                    return;
                }
                var deficit = byteCount - _tokens;
                waitMs = (long)Math.Ceiling(deficit / _limit.Value * 1000);
            }
            await Task.Delay(TimeSpan.FromMilliseconds(Math.Max(1, waitMs)), ct).ConfigureAwait(false);
        }
    }

    private void RefillLocked()
    {
        var now = _time.GetTimestamp();
        if (_limit is null) { _lastTicks = now; return; }
        var elapsed = _time.GetElapsedTime(_lastTicks, now).TotalSeconds;
        _lastTicks = now;
        _tokens = Math.Min(_burst, _tokens + elapsed * _limit.Value);
    }
}

public sealed class HierarchicalBandwidthLimiter
{
    private readonly TimeProvider _time;
    private readonly Dictionary<Guid, IRateLimiter> _queues = new();
    private readonly Dictionary<Guid, IRateLimiter> _downloads = new();
    private readonly object _gate = new();

    public HierarchicalBandwidthLimiter(TimeProvider? timeProvider = null)
    {
        _time = timeProvider ?? TimeProvider.System;
        Global = new TokenBucketRateLimiter(_time);
    }

    public IRateLimiter Global { get; }

    public IRateLimiter GetOrCreateQueueLimiter(Guid queueId)
    {
        lock (_gate)
        {
            if (!_queues.TryGetValue(queueId, out var limiter))
                _queues[queueId] = limiter = new TokenBucketRateLimiter(_time);
            return limiter;
        }
    }

    public IRateLimiter GetOrCreateDownloadLimiter(Guid downloadId)
    {
        lock (_gate)
        {
            if (!_downloads.TryGetValue(downloadId, out var limiter))
                _downloads[downloadId] = limiter = new TokenBucketRateLimiter(_time);
            return limiter;
        }
    }

    public async ValueTask ThrottleReadAsync(Guid downloadId, Guid? queueId, int byteCount, CancellationToken ct = default)
    {
        await Global.WaitForTokensAsync(byteCount, ct).ConfigureAwait(false);
        if (queueId.HasValue) await GetOrCreateQueueLimiter(queueId.Value).WaitForTokensAsync(byteCount, ct).ConfigureAwait(false);
        await GetOrCreateDownloadLimiter(downloadId).WaitForTokensAsync(byteCount, ct).ConfigureAwait(false);
    }
}

public sealed record DownloadQuotaPolicy(bool Enabled, long MaxBytes, TimeSpan WindowDuration);

public sealed record QuotaStatus(bool QuotaExceeded, long ConsumedBytes, long MaxBytes, DateTimeOffset WindowResetsUtc);

public interface IDownloadQuotaTracker
{
    QuotaStatus CheckAndConsume(long bytesDelta);
    QuotaStatus GetStatus();
    void Configure(DownloadQuotaPolicy policy);
}

/// <summary>Rolling-window download quota with auto-pause signal (FEAT-006).</summary>
public sealed class DownloadQuotaTracker : IDownloadQuotaTracker
{
    private readonly object _gate = new();
    private readonly TimeProvider _time;
    private DownloadQuotaPolicy _policy = new(false, long.MaxValue, TimeSpan.FromHours(1));
    private long _consumed;
    private DateTimeOffset _windowStart;

    public DownloadQuotaTracker(TimeProvider? timeProvider = null)
    {
        _time = timeProvider ?? TimeProvider.System;
        _windowStart = _time.GetUtcNow();
    }

    public void Configure(DownloadQuotaPolicy policy)
    {
        lock (_gate) { _policy = policy; _consumed = 0; _windowStart = _time.GetUtcNow(); }
    }

    public QuotaStatus CheckAndConsume(long bytesDelta)
    {
        lock (_gate)
        {
            RollWindowIfNeeded();
            if (_policy.Enabled && _consumed + Math.Max(0, bytesDelta) >= _policy.MaxBytes)
                return Status(true);
            _consumed += Math.Max(0, bytesDelta);
            return Status(false);
        }
    }

    public QuotaStatus GetStatus()
    {
        lock (_gate) { RollWindowIfNeeded(); return Status(false); }
    }

    private void RollWindowIfNeeded()
    {
        var now = _time.GetUtcNow();
        if (now - _windowStart >= _policy.WindowDuration)
        {
            _windowStart = now;
            _consumed = 0;
        }
    }

    private QuotaStatus Status(bool exceeded)
        => new(exceeded, _consumed, _policy.MaxBytes, _windowStart + _policy.WindowDuration);
}
