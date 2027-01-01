using System.Globalization;
using Gannet.Core.Schedules;

namespace Gannet.Shell;

internal static class ScheduleOptions
{
    internal enum SchedulePreset
    {
        Tonight,
        TomorrowMorning,
        InOneHour,
        Custom
    }

    internal static DateTime NowUtc(DateTime localNow, TimeZoneInfo tz)
    {
        var unspecified = DateTime.SpecifyKind(localNow, DateTimeKind.Unspecified);
        return new DateTimeOffset(unspecified, tz.GetUtcOffset(unspecified)).UtcDateTime;
    }

    internal static bool IsTonightLabelTomorrow(DateTime localNow)
        => localNow.TimeOfDay >= new TimeSpan(22, 0, 0);

    internal static DateTime ResolvePresetUtc(SchedulePreset preset, DateTime localNow, TimeZoneInfo tz)
    {
        var date = DateOnly.FromDateTime(localNow);
        var nowUtc = NowUtc(localNow, tz);
        return preset switch
        {
            SchedulePreset.Tonight => ResolveTonightUtc(date, nowUtc, tz),
            SchedulePreset.TomorrowMorning => NextRunCalculator.ResolveLocal(date.AddDays(1), new TimeOnly(8, 0), tz).UtcDateTime,
            SchedulePreset.InOneHour => nowUtc.AddHours(1),
            _ => throw new ArgumentOutOfRangeException(nameof(preset), preset, "Preset cannot be resolved without custom inputs.")
        };
    }

    private static DateTime ResolveTonightUtc(DateOnly date, DateTime nowUtc, TimeZoneInfo tz)
    {
        var today22 = NextRunCalculator.ResolveLocal(date, new TimeOnly(22, 0), tz).UtcDateTime;
        return today22 <= nowUtc
            ? NextRunCalculator.ResolveLocal(date.AddDays(1), new TimeOnly(22, 0), tz).UtcDateTime
            : today22;
    }

    internal static string PresetLabelKey(SchedulePreset preset, DateTime localNow) => preset switch
    {
        SchedulePreset.Tonight => IsTonightLabelTomorrow(localNow)
            ? "schedule-preset-tomorrow-2200"
            : "schedule-preset-tonight",
        SchedulePreset.TomorrowMorning => "schedule-preset-tomorrow-morning",
        SchedulePreset.InOneHour => "schedule-preset-in-one-hour",
        SchedulePreset.Custom => "schedule-preset-custom",
        _ => throw new ArgumentOutOfRangeException(nameof(preset), preset, "Unknown schedule preset.")
    };

    internal static bool TryResolveCustom(
        DateOnly? date,
        string? timeText,
        DateTime localNow,
        TimeZoneInfo tz,
        out DateTime utc,
        out string errorKey,
        out DateTime? suggestionUtc)
    {
        utc = default;
        errorKey = "";
        suggestionUtc = null;

        if (!date.HasValue)
        {
            errorKey = "schedule-error-pick-date";
            return false;
        }

        var trimmed = timeText?.Trim();
        if (string.IsNullOrEmpty(trimmed)
            || !TimeOnly.TryParseExact(
                trimmed,
                new[] { "H:mm", "HH:mm" },
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var time))
        {
            errorKey = "schedule-error-invalid-time";
            return false;
        }

        var resolved = NextRunCalculator.ResolveLocal(date.Value, time, tz).UtcDateTime;
        var nowUtc = NowUtc(localNow, tz);
        if (resolved <= nowUtc)
        {
            errorKey = "schedule-error-past";
            for (var day = 1; day <= 7; day++)
            {
                var candidate = NextRunCalculator.ResolveLocal(date.Value.AddDays(day), time, tz).UtcDateTime;
                if (candidate > nowUtc)
                {
                    suggestionUtc = candidate;
                    break;
                }
            }
            return false;
        }

        utc = resolved;
        return true;
    }

    internal static string RelativeText(DateTime utc, DateTime localNow, TimeZoneInfo tz)
    {
        var normalizedUtc = NormalizeUtc(utc);
        var minutes = (int)Math.Round((normalizedUtc - NowUtc(localNow, tz)).TotalMinutes, MidpointRounding.AwayFromZero);
        if (minutes < 1) minutes = 1;
        if (minutes < 60)
            return Strings.Format("schedule-in-minutes-format", minutes);
        if (minutes < 1440)
        {
            var h = minutes / 60;
            var m = minutes % 60;
            return m == 0
                ? Strings.Format("schedule-in-hours-format", h)
                : Strings.Format("schedule-in-hours-minutes-format", h, m);
        }
        return Strings.Format("schedule-in-days-format", minutes / 1440);
    }

    internal static string SummaryText(DateTime utc, DateTime localNow, TimeZoneInfo tz)
        => Strings.Format(
            "schedule-summary-starts-format",
            ScheduleTimeFormat.DayDateTime(utc),
            RelativeText(utc, localNow, tz));

    internal static string QueueNoteText(QueueDefinition def, DateTime nowUtc, TimeZoneInfo tz)
    {
        var manual = Strings.Get("schedule-summary-manual");
        if (def.SchedulePaused)
            return manual + " " + Strings.Get("status-schedule-paused");

        if (!SchedulerDialog.TryParseTimeValue(def.StartTime, out var start))
            return manual;

        var normalizedNowUtc = NormalizeUtc(nowUtc);

        if (!string.IsNullOrWhiteSpace(def.OneTimeDate)
            && DateOnly.TryParseExact(
                def.OneTimeDate.Trim(),
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var oneTimeDate))
        {
            var oneTimeUtc = NextRunCalculator.ResolveLocal(oneTimeDate, start, tz).UtcDateTime;
            return oneTimeUtc > normalizedNowUtc
                ? Strings.Format("schedule-queue-next-run-format", ScheduleTimeFormat.DayTime(oneTimeUtc))
                : manual;
        }

        TimeOnly? stop = SchedulerDialog.TryParseTimeValue(def.StopTime, out var stopVal) && stopVal != start
            ? stopVal
            : null;
        var preview = QueueWindowCalculator.GetNextRun(
            (ScheduleDays)def.Days,
            start,
            stop,
            new DateTimeOffset(normalizedNowUtc, TimeSpan.Zero),
            tz);

        if (preview.IsCurrentlyInsideWindow && preview.NextStartUtc is { } ns)
            return Strings.Format("schedule-queue-running-now-format", ScheduleTimeFormat.DayTime(ns.UtcDateTime));
        if (preview.NextStartUtc is { } ns2)
            return Strings.Format("schedule-queue-next-run-format", ScheduleTimeFormat.DayTime(ns2.UtcDateTime));
        return manual;
    }

    private static DateTime NormalizeUtc(DateTime value)
        => value.Kind == DateTimeKind.Local
            ? value.ToUniversalTime()
            : DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
