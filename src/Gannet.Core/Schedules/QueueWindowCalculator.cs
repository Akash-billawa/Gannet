namespace Gannet.Core.Schedules;

public sealed record QueueWindowOccurrence(DateTimeOffset StartUtc, DateTimeOffset EndUtc, DateOnly StartDate);

public sealed record QueueWindowOverlap(string FirstName, string SecondName, DateTimeOffset OverlapStartUtc, DateTimeOffset OverlapEndUtc);

/// <summary>Pure run-window, validation, and overlap calculator built on <see cref="NextRunCalculator"/>.</summary>
public static class QueueWindowCalculator
{
    // All occurrences overlapping [rangeStartUtc, rangeEndUtc) (unclipped times).
    // Days mask applies to the START date. Overnight (stop <= start, stop != start)
    // ends the next local day. No stop = bounded 1-hour window (same convention as
    // NextRunCalculator). stop == start yields no occurrence (Validate reports it).
    public static IReadOnlyList<QueueWindowOccurrence> GetWindows(
        ScheduleDays days, TimeOnly start, TimeOnly? stop,
        DateTimeOffset rangeStartUtc, DateTimeOffset rangeEndUtc, TimeZoneInfo tz)
    {
        ArgumentNullException.ThrowIfNull(tz);

        if (days == ScheduleDays.None
            || rangeEndUtc <= rangeStartUtc
            || (stop.HasValue && stop.Value == start))
        {
            return Array.Empty<QueueWindowOccurrence>();
        }

        var rangeStartDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(rangeStartUtc, tz).DateTime);
        var rangeEndDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(rangeEndUtc, tz).DateTime);
        var fromDate = rangeStartDate.AddDays(-2);
        var toDate = rangeEndDate.AddDays(1);

        var synthetic = CreateSyntheticRecurring(days, start, stop);
        var occurrences = new List<QueueWindowOccurrence>();

        for (var date = fromDate; date <= toDate; date = date.AddDays(1))
        {
            if (!NextRunCalculator.MatchesDay(days, date)) continue;

            var slot = NextRunCalculator.BuildSlot(synthetic, date, tz);
            var endUtc = slot.StopUtc ?? slot.StartUtc.AddHours(1);
            if (slot.StartUtc < rangeEndUtc && endUtc > rangeStartUtc)
            {
                occurrences.Add(new QueueWindowOccurrence(slot.StartUtc, endUtc, date));
            }
        }

        return occurrences.OrderBy(o => o.StartUtc).ToArray();
    }

    // Reuse NextRunCalculator.ComputeNextRun with a synthetic Recurring
    // ScheduleDefinition so DST slot building has exactly one implementation.
    public static NextRunPreview GetNextRun(
        ScheduleDays days, TimeOnly start, TimeOnly? stop, DateTimeOffset nowUtc, TimeZoneInfo tz)
    {
        ArgumentNullException.ThrowIfNull(tz);
        var synthetic = CreateSyntheticRecurring(days, start, stop);
        return NextRunCalculator.ComputeNextRun(synthetic, nowUtc, tz);
    }

    // Stable English validation messages (empty = valid):
    // - days == None -> "Select at least one day."
    // - stop.HasValue && stop.Value == start -> "Stop time must differ from start time."
    // - intervalMinutes.HasValue && intervalMinutes.Value < 1 -> "Repeat interval must be at least 1 minute."
    public static IReadOnlyList<string> Validate(
        ScheduleDays days, TimeOnly start, TimeOnly? stop, int? intervalMinutes = null)
    {
        var errors = new List<string>();
        if (days == ScheduleDays.None)
            errors.Add("Select at least one day.");
        if (stop.HasValue && stop.Value == start)
            errors.Add("Stop time must differ from start time.");
        if (intervalMinutes.HasValue && intervalMinutes.Value < 1)
            errors.Add("Repeat interval must be at least 1 minute.");
        return errors;
    }

    // Pairwise overlaps between differently-named window sets, ordered by overlap start.
    public static IReadOnlyList<QueueWindowOverlap> FindOverlaps(
        IReadOnlyList<(string Name, IReadOnlyList<QueueWindowOccurrence> Windows)> sets)
    {
        ArgumentNullException.ThrowIfNull(sets);

        var overlaps = new List<QueueWindowOverlap>();
        for (var i = 0; i < sets.Count; i++)
        {
            var first = sets[i];
            if (first.Windows is null || first.Windows.Count == 0) continue;

            for (var j = i + 1; j < sets.Count; j++)
            {
                var second = sets[j];
                if (second.Windows is null || second.Windows.Count == 0) continue;
                if (string.Equals(first.Name, second.Name, StringComparison.Ordinal)) continue;

                foreach (var a in first.Windows)
                {
                    foreach (var b in second.Windows)
                    {
                        var overlapStart = a.StartUtc > b.StartUtc ? a.StartUtc : b.StartUtc;
                        var overlapEnd = a.EndUtc < b.EndUtc ? a.EndUtc : b.EndUtc;
                        if (overlapStart < overlapEnd)
                        {
                            overlaps.Add(new QueueWindowOverlap(first.Name, second.Name, overlapStart, overlapEnd));
                        }
                    }
                }
            }
        }

        return overlaps.OrderBy(o => o.OverlapStartUtc).ThenBy(o => o.OverlapEndUtc).ToArray();
    }

    private static ScheduleDefinition CreateSyntheticRecurring(ScheduleDays days, TimeOnly start, TimeOnly? stop)
        => new(Guid.Empty, string.Empty, ScheduleKind.Recurring, Guid.Empty, true,
            start, stop, days, MissedRunPolicy.NotifyOnly);
}
