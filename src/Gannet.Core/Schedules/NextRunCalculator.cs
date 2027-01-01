namespace Gannet.Core.Schedules;

/// <summary>Pure, timezone- and DST-safe schedule occurrence/window calculator.</summary>
public static class NextRunCalculator
{
    public static NextRunPreview ComputeNextRun(ScheduleDefinition schedule, DateTimeOffset nowUtc, TimeZoneInfo tz)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentNullException.ThrowIfNull(tz);

        if (schedule.Kind == ScheduleKind.PeriodicSync)
        {
            var interval = schedule.SyncInterval ?? TimeSpan.FromMinutes(ScheduleDefinition.MinimumSyncIntervalMinutes);
            return new NextRunPreview(nowUtc + interval, null, false,
                $"Checks for updates every {interval.TotalMinutes:0} minutes.");
        }

        if (schedule.Kind == ScheduleKind.OneTime)
        {
            var at = schedule.OneTimeAtUtc
                ?? ResolveLocal(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(nowUtc, tz).DateTime), schedule.StartTime, tz);
            var stop = ResolveLocal(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, tz).DateTime),
                schedule.StopTime ?? schedule.StartTime.AddHours(1), tz);
            var inside = schedule.Enabled && at <= nowUtc && nowUtc < stop;
            return new NextRunPreview(at > nowUtc ? at : null, stop, inside,
                $"Runs once at {TimeZoneInfo.ConvertTime(at, tz):yyyy-MM-dd HH:mm}.");
        }

        var localNow = TimeZoneInfo.ConvertTime(nowUtc, tz);
        var today = DateOnly.FromDateTime(localNow.DateTime);

        for (var back = 14; back >= 0; back--)
        {
            var date = today.AddDays(-back);
            if (!MatchesDay(schedule.Days, date)) continue;
            var slot = BuildSlot(schedule, date, tz);
            if (nowUtc >= slot.StartUtc && (slot.StopUtc is null || nowUtc < slot.StopUtc.Value))
                return new NextRunPreview(slot.StartUtc, slot.StopUtc, true, "Currently inside the scheduled window.");
        }

        for (var forward = 0; forward <= 14; forward++)
        {
            var date = today.AddDays(forward);
            if (!MatchesDay(schedule.Days, date)) continue;
            var slot = BuildSlot(schedule, date, tz);
            if (slot.StartUtc <= nowUtc) continue;
            var description = $"Starts at {schedule.StartTime:HH:mm}" +
                (schedule.StopTime.HasValue ? $" and stops at {schedule.StopTime:HH:mm}" : "");
            return new NextRunPreview(slot.StartUtc, slot.StopUtc, false, description);
        }

        return new NextRunPreview(null, null, false, "No upcoming run.");
    }

    public static IReadOnlyList<DateTimeOffset> FindMissedRuns(
        ScheduleDefinition schedule, DateTimeOffset lastEvaluatedUtc, DateTimeOffset nowUtc, TimeZoneInfo tz)
    {
        if (!schedule.Enabled || nowUtc <= lastEvaluatedUtc) return Array.Empty<DateTimeOffset>();

        if (schedule.Kind == ScheduleKind.OneTime)
        {
            if (schedule.OneTimeAtUtc is { } at && at > lastEvaluatedUtc && at < nowUtc
                && (!schedule.LastTriggeredSlotUtc.HasValue || at > schedule.LastTriggeredSlotUtc.Value))
                return new[] { at };
            return Array.Empty<DateTimeOffset>();
        }
        if (schedule.Kind == ScheduleKind.PeriodicSync) return Array.Empty<DateTimeOffset>();

        var localLast = TimeZoneInfo.ConvertTime(lastEvaluatedUtc, tz);
        var localNow = TimeZoneInfo.ConvertTime(nowUtc, tz);
        var from = DateOnly.FromDateTime(localLast.DateTime).AddDays(-1);
        var to = DateOnly.FromDateTime(localNow.DateTime).AddDays(1);
        var missed = new List<DateTimeOffset>();

        for (var date = from; date <= to; date = date.AddDays(1))
        {
            if (!MatchesDay(schedule.Days, date)) continue;
            var slot = BuildSlot(schedule, date, tz).StartUtc;
            if (slot > lastEvaluatedUtc && slot < nowUtc
                && (!schedule.LastTriggeredSlotUtc.HasValue || slot > schedule.LastTriggeredSlotUtc.Value))
                missed.Add(slot);
        }
        return missed.OrderBy(x => x).ToArray();
    }

    public static DateTimeOffset? ComputeStopForSlot(ScheduleDefinition schedule, DateTimeOffset slotUtc, TimeZoneInfo tz)
    {
        if (!schedule.StopTime.HasValue) return null;
        var localSlot = TimeZoneInfo.ConvertTime(slotUtc, tz);
        var date = DateOnly.FromDateTime(localSlot.DateTime);
        var stopDate = schedule.StopTime.Value <= schedule.StartTime ? date.AddDays(1) : date;
        return ResolveLocal(stopDate, schedule.StopTime.Value, tz);
    }

    internal static (DateTimeOffset StartUtc, DateTimeOffset? StopUtc) BuildSlot(
        ScheduleDefinition schedule, DateOnly date, TimeZoneInfo tz)
    {
        var start = ResolveLocal(date, schedule.StartTime, tz);
        // An open-ended schedule still has a bounded one-hour active window;
        // otherwise it would appear "inside" forever on every past day.
        if (!schedule.StopTime.HasValue) return (start, start.AddHours(1));

        // An overnight window (stop <= start) closes on the following calendar day.
        var stopDate = schedule.StopTime.Value <= schedule.StartTime ? date.AddDays(1) : date;
        return (start, ResolveLocal(stopDate, schedule.StopTime.Value, tz));
    }

    internal static DateTimeOffset ResolveLocal(DateOnly date, TimeOnly time, TimeZoneInfo tz)
    {
        var local = DateTime.SpecifyKind(date.ToDateTime(time), DateTimeKind.Unspecified);

        // Spring-forward gap: deterministically step forward to the first valid
        // instant after the gap (e.g. 02:30 -> 03:00) instead of throwing.
        if (tz.IsInvalidTime(local))
        {
            for (var minute = 1; minute <= 180; minute++)
            {
                var candidate = local.AddMinutes(minute);
                if (!tz.IsInvalidTime(candidate)) { local = candidate; break; }
            }
        }

        // Fall-back ambiguity: resolve to the FIRST occurrence (the higher offset)
        // so the second occurrence cannot double-fire.
        if (tz.IsAmbiguousTime(local))
        {
            var firstOffset = tz.GetAmbiguousTimeOffsets(local).Max();
            return new DateTimeOffset(local, firstOffset).ToUniversalTime();
        }

        return new DateTimeOffset(local, tz.GetUtcOffset(local)).ToUniversalTime();
    }

    internal static bool MatchesDay(ScheduleDays days, DateOnly date)
        => date.DayOfWeek switch
        {
            DayOfWeek.Monday => days.HasFlag(ScheduleDays.Monday),
            DayOfWeek.Tuesday => days.HasFlag(ScheduleDays.Tuesday),
            DayOfWeek.Wednesday => days.HasFlag(ScheduleDays.Wednesday),
            DayOfWeek.Thursday => days.HasFlag(ScheduleDays.Thursday),
            DayOfWeek.Friday => days.HasFlag(ScheduleDays.Friday),
            DayOfWeek.Saturday => days.HasFlag(ScheduleDays.Saturday),
            DayOfWeek.Sunday => days.HasFlag(ScheduleDays.Sunday),
            _ => false
        };
}
