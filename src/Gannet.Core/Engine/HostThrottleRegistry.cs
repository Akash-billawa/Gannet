using Gannet.Core.Security;

namespace Gannet.Core.Engine;

public interface IHostThrottleRegistry
{
    int GetEffectiveMaxSegments(string host, int requestedMaxSegments);
    int RecordThrottleEvent(string host, int currentSegments);
    bool IsHostThrottled(string host);
    void ClearExpired();
}

/// <summary>
/// WP-2.1 per-host adaptive segment limiter (REQ-ENG-004). A 429/503/reset
/// halves the allowed concurrency for 15 minutes, then eligibility is restored.
/// </summary>
public sealed class HostThrottleRegistry : IHostThrottleRegistry
{
    private sealed record ThrottleState(int AllowedSegments, DateTimeOffset ExpiresUtc);

    private readonly object _gate = new();
    private readonly Dictionary<string, ThrottleState> _states = new(StringComparer.OrdinalIgnoreCase);
    private readonly TimeProvider _time;
    private static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(15);

    public HostThrottleRegistry(TimeProvider? timeProvider = null) => _time = timeProvider ?? TimeProvider.System;

    public int GetEffectiveMaxSegments(string host, int requestedMaxSegments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        var ceiling = ResourceLimitsPolicy.Default.MaxSegmentsPerDownload;
        var requested = Math.Clamp(requestedMaxSegments, 1, ceiling);
        lock (_gate)
        {
            if (_states.TryGetValue(host.ToLowerInvariant(), out var state) && _time.GetUtcNow() < state.ExpiresUtc)
                return Math.Clamp(Math.Min(requested, state.AllowedSegments), 1, ceiling);
            _states.Remove(host.ToLowerInvariant());
        }
        return requested;
    }

    public int RecordThrottleEvent(string host, int currentSegments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        var ceiling = ResourceLimitsPolicy.Default.MaxSegmentsPerDownload;
        var current = Math.Clamp(currentSegments, 1, ceiling);
        var halved = Math.Max(1, current / 2);
        var key = host.ToLowerInvariant();
        lock (_gate)
        {
            var existing = _states.TryGetValue(key, out var state) && _time.GetUtcNow() < state.ExpiresUtc
                ? state.AllowedSegments
                : ceiling;
            // Each new event halves the CURRENT effective allowance (8 -> 4 -> 2 -> 1).
            var allowed = Math.Max(1, Math.Min(existing, current) / 2);
            _states[key] = new ThrottleState(allowed, _time.GetUtcNow() + Cooldown);
            return allowed;
        }
    }

    public bool IsHostThrottled(string host)
    {
        lock (_gate)
            return _states.TryGetValue(host.ToLowerInvariant(), out var state) && _time.GetUtcNow() < state.ExpiresUtc;
    }

    public void ClearExpired()
    {
        var now = _time.GetUtcNow();
        lock (_gate)
        {
            foreach (var key in _states.Where(kv => kv.Value.ExpiresUtc <= now).Select(kv => kv.Key).ToArray())
                _states.Remove(key);
        }
    }
}
