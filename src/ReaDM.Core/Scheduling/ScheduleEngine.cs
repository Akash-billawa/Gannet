using System;
using System.Collections.Generic;
using System.Linq;
using ReaDM.Core.Journal;

namespace ReaDM.Core.Scheduling;

// TASK 0.82 (F19, §2.5): liveness + evaluation engine.
// One idempotent Evaluate path shared by exact timer, 60s safety tick, store edits,
// TZ/clock changes and power resume. Emission only on value change (dedup).
// Wall clock (injected) for membership; a monotonic stopwatch for interval timing.
public sealed class ScheduleEngine : IDisposable
{
    private static readonly WindowContribution EmptyContribution =
        new(0, 0, 0, "", "", "", Array.Empty<string>());

    private readonly ScheduleStore _store;
    private readonly SchedulerCapContributor _contributor;
    private readonly TorrentJournal _journal;
    private readonly Func<DateTimeOffset> _now;
    private readonly Func<TimeSpan> _monotonic;
    private TimeZoneInfo _tz;
    private WindowContribution _lastEmitted = EmptyContribution;
    private bool _hasEmitted;
    private TimeSpan _lastMonotonic;

    public ScheduleStore Store => _store;
    public TimeZoneInfo TimeZone => _tz;

    public ScheduleEngine(ScheduleStore store, SchedulerCapContributor contributor, TorrentJournal journal)
        : this(store, contributor, journal, TimeZoneInfo.Local, () => DateTimeOffset.UtcNow, () => TimeSpan.Zero) { }

    public ScheduleEngine(ScheduleStore store, SchedulerCapContributor contributor, TorrentJournal journal,
        TimeZoneInfo tz, Func<DateTimeOffset> now)
        : this(store, contributor, journal, tz, now, () => TimeSpan.Zero) { }

    public ScheduleEngine(ScheduleStore store, SchedulerCapContributor contributor, TorrentJournal journal,
        TimeZoneInfo tz, Func<DateTimeOffset> now, Func<TimeSpan> monotonic)
    {
        _store = store;
        _contributor = contributor;
        _journal = journal;
        _tz = tz;
        _now = now;
        _monotonic = monotonic;
        _lastMonotonic = monotonic();
    }

    private bool _enabled;
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            var doc = _store.Load();
            if (_enabled && _store.Exists && !doc.MasterEnabled && doc.Windows.Count == 0)
            {
                try
                {
                    _journal.Append(JournalEvent.Create("schedule.invalid_store",
                        evidence: new { reason = "corrupt_or_invalid" }));
                }
                catch { }
            }
            Evaluate(_enabled ? "enabled" : "disabled");
        }
    }

    public int Emissions { get; private set; }
    public int Evaluations { get; private set; }
    public WindowContribution CurrentContribution { get; private set; } = EmptyContribution;

    public bool Evaluate(string reason)
    {
        Evaluations++;
        var doc = _store.Load();
        var contribution = ScheduleEvaluator.Resolve(doc, _now(), _tz);
        CurrentContribution = contribution;

        if (!contribution.Any)
        {
            _contributor.Withdraw();
            return false; // inert: no emission, no RPC
        }
        if (_hasEmitted && ContributionEquals(contribution, _lastEmitted)) return false;
        _hasEmitted = true;
        _lastEmitted = contribution;
        Emissions++;

        if (contribution.Any)
            _contributor.Publish(contribution, _now(), ExpiresAt(contribution, _now()));
        else
            _contributor.Withdraw();

        try
        {
            _journal.Append(JournalEvent.Create("schedule.contribution_changed", evidence: new
            {
                window_id = contribution.Any ? string.Join(",", contribution.ActiveWindowIds) : "",
                option = "download_limit",
                binding_window = contribution.BindingDownloadId ?? "",
                reason = reason ?? "evaluate",
                tz = _tz.Id,
                clock_source = "wall"
            }));
        }
        catch { /* journal is diagnostic only; never break evaluation */ }
        return true;
    }

    public void SetTimeZone(TimeZoneInfo tz)
    {
        ArgumentNullException.ThrowIfNull(tz);
        _tz = tz;
        Evaluate("timezone_changed");
    }

    public void OnClockJump(DateTimeOffset now)
    {
        // No per-boundary catch-up: reflect the current instant only.
        Evaluate("clock_jump");
    }

    public bool OnTick()
    {
        var current = _monotonic();
        if (current - _lastMonotonic <= TimeSpan.FromSeconds(60)) return false;
        _lastMonotonic = current;
        return Evaluate("safety_tick");
    }

    public void OnPowerResume() => Evaluate("power_resume");

    public DateTimeOffset? ComputeNextBoundary(DateTimeOffset now)
    {
        var doc = _store.Load();
        DateTimeOffset? next = null;
        foreach (var window in doc.Windows.Where(w => w.Enabled))
        {
            for (var day = 0; day <= 7; day++)
            {
                var date = now.Date.AddDays(day);
                if (!window.AllDay && window.Days.Count > 0 && !window.Days.Contains(DayToScheduleDay(date.DayOfWeek))) continue;
                foreach (var candidate in new[] { window.StartLocal, window.EndLocal })
                {
                    if (!TimeOnly.TryParse(candidate, out var time)) continue;
                    var local = DateTime.SpecifyKind(date.Add(time.ToTimeSpan()), DateTimeKind.Unspecified);
                    DateTimeOffset instant;
                    try { instant = new DateTimeOffset(local, _tz.GetUtcOffset(local)).ToUniversalTime(); }
                    catch { continue; }
                    if (instant > now && (next is null || instant < next)) next = instant;
                }
            }
        }
        return next;
    }

    public void Dispose() => _contributor.Withdraw();

    private static bool ContributionEquals(WindowContribution a, WindowContribution b)
        => a.DownloadLimit == b.DownloadLimit
           && a.UploadLimit == b.UploadLimit
           && a.MaxConcurrent == b.MaxConcurrent
           && a.BindingDownloadId == b.BindingDownloadId
           && a.BindingUploadId == b.BindingUploadId
           && a.BindingConcurrentId == b.BindingConcurrentId
           && a.ActiveWindowIds.SequenceEqual(b.ActiveWindowIds);

    private static ScheduleDay DayToScheduleDay(DayOfWeek day)
        => day switch
        {
            DayOfWeek.Monday => ScheduleDay.Monday,
            DayOfWeek.Tuesday => ScheduleDay.Tuesday,
            DayOfWeek.Wednesday => ScheduleDay.Wednesday,
            DayOfWeek.Thursday => ScheduleDay.Thursday,
            DayOfWeek.Friday => ScheduleDay.Friday,
            DayOfWeek.Saturday => ScheduleDay.Saturday,
            DayOfWeek.Sunday => ScheduleDay.Sunday,
            _ => ScheduleDay.Monday
        };

    private static DateTimeOffset? ExpiresAt(WindowContribution contribution, DateTimeOffset now)
        => contribution.Any ? now.AddHours(1) : null;
}
