using System;
using System.Collections.Generic;
using System.Linq;

namespace ReaDM.Core.Scheduling;

// TASK 0.82 (F19): pure membership + precedence evaluation over local wall-clock
// instants. Membership is an instant predicate (never accumulated elapsed time),
// which is what makes DST fall-back safe by construction (§2.2, R-82-23/24/25).
public sealed record WindowContribution(
    long DownloadLimit, long UploadLimit, int MaxConcurrent,
    string BindingDownloadId, string BindingUploadId, string BindingConcurrentId,
    IReadOnlyList<string> ActiveWindowIds)
{
    public bool Any => DownloadLimit > 0 || UploadLimit > 0 || MaxConcurrent > 0;
}

public static class ScheduleEvaluator
{
    // R-82-13/16: AllDay true; else start-inclusive / end-exclusive; midnight crossing
    // applies the day mask to the window's START day (R-82-14).
    public static bool IsActive(ScheduleWindow w, DateTimeOffset now, TimeZoneInfo tz)
    {
        if (!w.Enabled) return false;
        if (!ScheduleValidator.TryParseHhMm(w.StartLocal, out var start)) return false;
        if (!ScheduleValidator.TryParseHhMm(w.EndLocal, out var end)) return false;

        var local = TimeZoneInfo.ConvertTime(now, tz);
        var day = (ScheduleDay)((int)local.DayOfWeek == 0 ? 6 : (int)local.DayOfWeek - 1); // Mon=0..Sun=6
        var minutes = local.Hour * 60 + local.Minute;
        var startMin = start.Hour * 60 + start.Minute;
        var endMin = end.Hour * 60 + end.Minute;

        if (w.AllDay)
            return w.Days is null || w.Days.Count == 0 || w.Days.Contains(day);

        bool timeActive;
        if (startMin < endMin) timeActive = minutes >= startMin && minutes < endMin;
        else if (startMin > endMin) timeActive = minutes >= startMin || minutes < endMin;
        else timeActive = false; // equal times rejected at validation

        bool dayActive;
        if (w.Days is null || w.Days.Count == 0) dayActive = false;
        else if (startMin > endMin)
        {
            // Midnight crossing: day mask applies to the window's start day.
            // Active Mon 23:00-24:00 (Mon in mask) and Tue 00:00-07:00 (Mon in mask).
            dayActive = minutes >= startMin
                ? w.Days.Contains(day)
                : w.Days.Contains(PrevDay(day));
        }
        else dayActive = w.Days.Contains(day);

        return dayActive && timeActive;
    }

    private static ScheduleDay PrevDay(ScheduleDay d)
        => (ScheduleDay)(((int)d + 6) % 7);

    // R-82-17/18/19/21/22: per option, walk active windows in list order
    // (index 0 = highest precedence); first non-zero value wins; 0 falls through.
    public static WindowContribution Resolve(ScheduleDocument doc, DateTimeOffset now, TimeZoneInfo tz)
    {
        var empty = new WindowContribution(0, 0, 0, "", "", "", Array.Empty<string>());
        if (doc is null || !doc.MasterEnabled || doc.Windows is null) return empty;

        var active = doc.Windows.Where(w => IsActive(w, now, tz)).ToList();
        if (active.Count == 0) return empty;

        long dl = 0, ul = 0; int mc = 0;
        string bdl = "", bul = "", bmc = "";
        foreach (var w in active)
        {
            if (dl == 0 && w.DownloadLimit > 0) { dl = w.DownloadLimit; bdl = w.Id; }
            if (ul == 0 && w.UploadLimit > 0) { ul = w.UploadLimit; bul = w.Id; }
            if (mc == 0 && w.MaxConcurrent > 0) { mc = w.MaxConcurrent; bmc = w.Id; }
        }
        return new WindowContribution(dl, ul, mc, bdl, bul, bmc,
            active.Select(w => w.Id).ToList());
    }

    // R-82-23/24: detect a window wholly inside a spring-forward gap.
    // A window [start,end) is skipped only if BOTH endpoints fall in the gap.
    public static bool IsWhollyInDstGap(ScheduleWindow w, DateTime localDate, TimeZoneInfo tz)
    {
        if (!ScheduleValidator.TryParseHhMm(w.StartLocal, out var s)
            || !ScheduleValidator.TryParseHhMm(w.EndLocal, out var e)) return false;
        var start = localDate.Date.AddHours(s.Hour).AddMinutes(s.Minute);
        var end = localDate.Date.AddHours(e.Hour).AddMinutes(e.Minute);
        if (end <= start) end = end.AddDays(1); // midnight crossing
        // The window is skipped only if its entire [start,end) span is invalid
        // on that date (spring-forward gap). A gap-spanning window has one valid
        // endpoint and stays active.
        return tz.IsInvalidTime(start) && tz.IsInvalidTime(end.AddMinutes(-1));
    }
}
