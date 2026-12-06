using System.Diagnostics;

namespace Gannet.Core.Diagnostics.CrashReporting;

/// <summary>
/// Pure time-based freeze detector. Reports at most once per stall gap when
/// elapsed time since the last heartbeat meets or exceeds the threshold.
/// </summary>
public sealed class CrashFreezeMonitor
{
    public static readonly TimeSpan DefaultThreshold = TimeSpan.FromSeconds(10);

    private readonly object _gate = new();
    private readonly TimeSpan _threshold;
    private readonly Func<long> _timestampProvider;
    private long _lastBeatTimestamp;
    private bool _reportedCurrentGap;

    public CrashFreezeMonitor(TimeSpan threshold, Func<long>? timestampProvider = null)
    {
        _threshold = threshold <= TimeSpan.Zero ? DefaultThreshold : threshold;
        _timestampProvider = timestampProvider ?? Stopwatch.GetTimestamp;
        _lastBeatTimestamp = _timestampProvider();
    }

    public TimeSpan Threshold => _threshold;

    public void Beat()
    {
        lock (_gate)
        {
            _lastBeatTimestamp = _timestampProvider();
            _reportedCurrentGap = false;
        }
    }

    public void Resume() => Beat();

    public bool ShouldReport()
    {
        lock (_gate)
        {
            if (_reportedCurrentGap) return false;

            var now = _timestampProvider();
            if (Stopwatch.GetElapsedTime(_lastBeatTimestamp, now) < _threshold)
                return false;

            _reportedCurrentGap = true;
            return true;
        }
    }
}
