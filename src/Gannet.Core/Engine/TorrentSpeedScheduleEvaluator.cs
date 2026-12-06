namespace Gannet.Core.Engine;

// TASK 0.52 (Feature F11 / B3, spec pages 9, 16, 19, 24, 26 OQ-12):
// The Speed schedule evaluates a weekday-window against LOCAL time each
// minute and decides which overall limit PAIR is effective. Per-torrent
// limits are never part of this computation.
//
// Window semantics (all comparisons in local time, minute precision):
//   Start < End  -> same-day window (e.g. 09:00-17:00)
//   Start > End  -> midnight-wrap window (e.g. 22:00-06:00); an overnight
//                   minute belongs to the PREVIOUS day's flag for the
//                   pre-midnight part and to today's flag for the post-
//                   midnight part.
//   Start == End -> 24-hour window on the flagged days.
// Windows with overlapping flags are simply covered by the OR of both
// branches; no two windows can coexist (there is ONE pair of Start/End
// times per profile), so there is no overlap resolution to define.
public static class TorrentSpeedScheduleEvaluator
{
    public static TorrentWeekdayMask DayBit(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => TorrentWeekdayMask.Monday,
        DayOfWeek.Tuesday => TorrentWeekdayMask.Tuesday,
        DayOfWeek.Wednesday => TorrentWeekdayMask.Wednesday,
        DayOfWeek.Thursday => TorrentWeekdayMask.Thursday,
        DayOfWeek.Friday => TorrentWeekdayMask.Friday,
        DayOfWeek.Saturday => TorrentWeekdayMask.Saturday,
        DayOfWeek.Sunday => TorrentWeekdayMask.Sunday,
        _ => TorrentWeekdayMask.None
    };

    public static bool HasDay(TorrentWeekdayMask mask, DayOfWeek day)
        => (mask & DayBit(day)) != 0;

    public static int MinuteOfDay(DateTime localNow) => localNow.Hour * 60 + localNow.Minute;

    // The engine pushes only whole-byte overall caps; Settings are edited as
    // whole KB/s (1 KB = 1024 B) but stored as bytes.
    public static (long DownloadLimitBytes, long UploadLimitBytes) ResolveEffectiveOverallLimits(
        TorrentSettings settings, bool isAlternateActive)
        => isAlternateActive
            ? (settings.AlternateOverallDownloadLimitBytes, settings.AlternateOverallUploadLimitBytes)
            : (settings.OverallDownloadLimitBytes, settings.OverallUploadLimitBytes);

    public static bool IsWindowActive(TorrentSettings settings, DateTime localNow)
    {
        if (!settings.SpeedScheduleEnabled) return false;
        if (settings.SpeedScheduleDays == TorrentWeekdayMask.None) return false;

        var start = Math.Clamp(settings.SpeedScheduleStartMinutes, 0, 1439);
        var end = Math.Clamp(settings.SpeedScheduleEndMinutes, 0, 1439);
        var minuteOfDay = MinuteOfDay(localNow);

        if (start < end)
        {
            return HasDay(settings.SpeedScheduleDays, localNow.DayOfWeek)
                && minuteOfDay >= start && minuteOfDay < end;
        }

        if (start > end)
        {
            // Overnight window: the post-midnight tail belongs to the
            // previous day's flag.
            if (HasDay(settings.SpeedScheduleDays, localNow.DayOfWeek) && minuteOfDay >= start)
                return true;
            var previousDay = localNow.AddDays(-1).DayOfWeek;
            return HasDay(settings.SpeedScheduleDays, previousDay) && minuteOfDay < end;
        }

        // 24-hour window: active the flagged day, full day.
        return HasDay(settings.SpeedScheduleDays, localNow.DayOfWeek);
    }
}
