using System;
using System.Collections.Generic;
using Gannet.Core.Journal;

namespace Gannet.Core.Caps;

// TASK 0.81 (C1): per-option 5 s stability window with an injectable clock.
// HARD changes are immediate; MEDIUM/SOFT hold then emit; oscillating candidates
// reset the timer (debounce, not throttle).
public sealed class Debouncer
{
    public static readonly TimeSpan StabilityWindow = TimeSpan.FromSeconds(5);
    private readonly Func<DateTimeOffset> _now;
    private readonly TorrentJournal? _journal;
    private readonly Dictionary<string, long> _lastApplied = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (long Value, DateTimeOffset Since)> _pending = new(StringComparer.Ordinal);

    public Debouncer(Func<DateTimeOffset>? now = null, TorrentJournal? journal = null)
    { _now = now ?? (() => DateTimeOffset.UtcNow); _journal = journal; }

    public void MarkApplied(string option, long value) { _lastApplied[option] = value; _pending.Remove(option); }

    // HARD: immediate if different from last applied.
    public bool ShouldEmitImmediate(string option, long candidate)
    {
        if (_lastApplied.TryGetValue(option, out var last) && last == candidate) { _pending.Remove(option); return false; }
        _lastApplied[option] = candidate;
        _pending.Remove(option);
        return true;
    }

    // MEDIUM/SOFT: hold 5 s; reset on new candidate; no emit if effective unchanged.
    public bool ShouldEmitAfterStability(string option, long candidate)
    {
        var now = _now();
        if (_lastApplied.TryGetValue(option, out var last) && last == candidate) { _pending.Remove(option); return false; }
        if (!_pending.TryGetValue(option, out var p) || p.Value != candidate)
        {
            _pending[option] = (candidate, now);
            _journal?.Append(JournalEvent.Create("caps.debounce_hold",
                evidence: new { option, candidate_value = candidate, elapsed_ms = 0 }));
            return false;
        }
        var elapsed = now - p.Since;
        if (elapsed < StabilityWindow) return false;
        _pending.Remove(option);
        _lastApplied[option] = candidate;
        return true;
    }

    public long GetLastApplied(string option) => _lastApplied.TryGetValue(option, out var v) ? v : 0;
}
