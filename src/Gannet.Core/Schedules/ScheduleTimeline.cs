namespace Gannet.Core.Schedules;

/// <summary>
/// Pure wall-clock helpers for the 7-day x 24-hour schedule matrix.
///
/// The Shell owns which windows exist (queue definitions, Grabber projects);
/// this type owns only the arithmetic that is easy to get wrong and easy to
/// test: Monday-based week starts, splitting an overnight window at midnight,
/// and clipping a window to the visible week.
/// </summary>
public static class ScheduleTimeline
{
    /// <summary>Monday-based start of the week that contains <paramref name="date"/>.</summary>
    public static DateTime WeekStart(DateTime date)
    {
        var offset = ((int)date.DayOfWeek + 6) % 7;
        return date.Date.AddDays(-offset);
    }

    /// <summary>
    /// Splits a window at midnight boundaries and clips it to the seven days
    /// starting at <paramref name="weekStart"/>. A window that does not end
    /// after it starts is treated as a short marker rather than dropped.
    /// </summary>
    public static IEnumerable<(DateTime Start, DateTime End)> SplitAndClip(
        DateTime from, DateTime to, DateTime weekStart)
    {
        if (to <= from) to = from.AddMinutes(30);
        var weekEnd = weekStart.Date.AddDays(7);
        var cursor = from < weekStart.Date ? weekStart.Date : from;
        while (cursor < to && cursor < weekEnd)
        {
            var dayEnd = cursor.Date.AddDays(1);
            var segmentEnd = to < dayEnd ? to : dayEnd;
            if (segmentEnd <= cursor) break;
            yield return (cursor, segmentEnd);
            cursor = segmentEnd;
        }
    }

    /// <summary>Day index (0 = Monday) of a timestamp inside the visible week.</summary>
    public static int DayIndex(DateTime moment, DateTime weekStart) =>
        (moment.Date - weekStart.Date).Days;
}
