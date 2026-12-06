namespace Gannet.Core.Tests.BrowserBridge;

/// <summary>Deterministic TimeProvider for deadline/drift tests — no NuGet.</summary>
public sealed class ManualTimeProvider : TimeProvider
{
    private readonly object _gate = new();
    private readonly List<ManualTimer> _timers = new();
    private DateTimeOffset _now = new(2026, 11, 26, 12, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() { lock (_gate) return _now; }

    public void Advance(TimeSpan delta)
    {
        ManualTimer[] due;
        lock (_gate)
        {
            _now += delta;
            due = _timers.Where(t => t.IsDue(_now)).ToArray();
        }
        foreach (var timer in due) timer.Fire();
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new ManualTimer(this, callback, state, dueTime, period);
        lock (_gate) _timers.Add(timer);
        return timer;
    }

    private void Remove(ManualTimer timer) { lock (_gate) _timers.Remove(timer); }

    private sealed class ManualTimer : ITimer
    {
        private readonly ManualTimeProvider _owner;
        private readonly TimerCallback _callback;
        private readonly object? _state;
        private DateTimeOffset _due;
        private bool _fired;

        public ManualTimer(ManualTimeProvider owner, TimerCallback callback, object? state,
            TimeSpan dueTime, TimeSpan period)
        {
            _owner = owner;
            _callback = callback;
            _state = state;
            _ = period; // single-shot timers are sufficient for handshake/deadline tests
            _due = owner.GetUtcNow() + dueTime;
        }

        public bool IsDue(DateTimeOffset now) => !_fired && now >= _due;

        public void Fire()
        {
            if (_fired) return;
            _fired = true;
            _callback(_state);
        }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            _due = _owner.GetUtcNow() + dueTime;
            _fired = false;
            return true;
        }

        public void Dispose() => _owner.Remove(this);
        public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
    }
}
