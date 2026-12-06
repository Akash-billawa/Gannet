using System.Globalization;

namespace Gannet.Core.Grabber;

public enum GrabberScheduleMode
{
    None,
    Once,
    Periodic
}

public enum GrabberScheduleAction
{
    ExploreOnly,
    ExploreAndDownload,
    DownloadChecked
}

/// <summary>
/// Result of evaluating one project's schedule at a wall-clock instant.
/// <see cref="Due"/> is false with a short human-readable reason; the Shell uses
/// the same reason for the scheduler log and the status line.
/// </summary>
public sealed record GrabberScheduleDue(
    bool Due,
    GrabberScheduleMode Mode,
    GrabberScheduleAction Action,
    bool OverwriteExisting,
    DateTime? StopAt,
    string Reason);

/// <summary>
/// UI-neutral scheduling rules for Site Grabber projects.
///
/// One-time schedules store a local date and time in
/// <see cref="GrabberProject.ScheduleStart"/>; periodic schedules store a local
/// time there plus an optional stop time and a weekday mask. A periodic run
/// repeats every <see cref="GrabberProject.SchedulePeriodMinutes"/> inside the
/// start/stop window, which crosses midnight when the stop time is earlier
/// than the start time. Like the documented reference, periodic synchronization
/// always overwrites existing files, and a periodic schedule cannot be an
/// explore-only run.
/// </summary>
public static class GrabberSchedule
{
    public const string OnceFormat = "yyyy-MM-dd HH:mm";
    public const string LastRunFormat = "yyyy-MM-dd HH:mm:ss";

    public static GrabberScheduleMode ParseMode(string? mode) => mode?.Trim().ToLowerInvariant() switch
    {
        "once" => GrabberScheduleMode.Once,
        "periodic" => GrabberScheduleMode.Periodic,
        _ => GrabberScheduleMode.None
    };

    public static string ModeKey(GrabberScheduleMode mode) => mode switch
    {
        GrabberScheduleMode.Once => "once",
        GrabberScheduleMode.Periodic => "periodic",
        _ => "none"
    };

    public static GrabberScheduleAction ActionFor(GrabberProject project)
    {
        if (project.ScheduleDownloadChecked) return GrabberScheduleAction.DownloadChecked;
        if (project.ScheduleExploreOnly) return GrabberScheduleAction.ExploreOnly;
        return GrabberScheduleAction.ExploreAndDownload;
    }

    public static void ApplyAction(GrabberProject project, GrabberScheduleAction action)
    {
        project.ScheduleExploreOnly = action == GrabberScheduleAction.ExploreOnly;
        project.ScheduleDownloadAll = action == GrabberScheduleAction.ExploreAndDownload;
        project.ScheduleDownloadChecked = action == GrabberScheduleAction.DownloadChecked;
    }

    public static bool TryParseClock(string? text, out TimeSpan value)
    {
        value = TimeSpan.Zero;
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (!TimeSpan.TryParse(text.Trim(), CultureInfo.InvariantCulture, out value)) return false;
        return value >= TimeSpan.Zero && value < TimeSpan.FromDays(1);
    }

    public static bool TryParseOnceStart(string? text, out DateTime value)
        => DateTime.TryParseExact((text ?? "").Trim(), OnceFormat, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeLocal, out value);

    public static string FormatOnceStart(DateTime local)
        => local.ToString(OnceFormat, CultureInfo.InvariantCulture);

    public static string FormatLastRun(DateTime local)
        => local.ToString(LastRunFormat, CultureInfo.InvariantCulture);

    public static DateTime? ParseLastRun(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        return DateTime.TryParseExact(text.Trim(), LastRunFormat, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeLocal, out var value)
            ? value
            : null;
    }

    public static bool IsDaySelected(string? days, DayOfWeek day)
    {
        if (string.IsNullOrWhiteSpace(days)) return true;
        foreach (var part in days.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                && value == (int)day)
            {
                return true;
            }
        }
        return false;
    }

    public static string FormatDays(IEnumerable<DayOfWeek> days)
        => string.Join(",", days.Select(day => ((int)day).ToString(CultureInfo.InvariantCulture))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(value => value, StringComparer.Ordinal));

    /// <summary>Short one-line summary for the project window and the rail.</summary>
    public static string Describe(GrabberProject project)
    {
        var mode = ParseMode(project.ScheduleMode);
        if (mode == GrabberScheduleMode.None) return "No schedule.";
        var action = ActionFor(project) switch
        {
            GrabberScheduleAction.ExploreOnly => "explore only",
            GrabberScheduleAction.DownloadChecked => "download checked files",
            _ => "explore and download all"
        };

        if (mode == GrabberScheduleMode.Periodic)
        {
            if (!TryParseClock(project.ScheduleStart, out var start)) return "No schedule.";
            TryParseClock(project.ScheduleStop, out var stop);
            var hasStop = stop > TimeSpan.Zero;
            var window = hasStop
                ? $"{FormatClock(start)}–{FormatClock(stop)}"
                : $"{FormatClock(start)}–end of day";
            var days = string.IsNullOrWhiteSpace(project.ScheduleDays)
                ? "daily"
                : string.Join(", ", project.ScheduleDays
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(value => int.TryParse(value, out var day) && day is >= 0 and <= 6
                        ? DayName((DayOfWeek)day)
                        : null)
                    .Where(value => value is not null));
            var period = Math.Clamp(project.SchedulePeriodMinutes, 1, 1440);
            return $"Periodic {window}, every {period} min ({days}): {action}.";
        }

        if (!TryParseOnceStart(project.ScheduleStart, out var once)) return "No schedule.";
        var stopText = TryParseClock(project.ScheduleStop, out var onceStop)
            ? $" until {FormatClock(onceStop)}"
            : "";
        return $"One-time {once:yyyy-MM-dd HH:mm}{stopText}: {action}.";
    }

    private static string FormatClock(TimeSpan value)
        => value.ToString(@"hh\:mm", CultureInfo.InvariantCulture);

    private static string DayName(DayOfWeek day) => day switch
    {
        DayOfWeek.Sunday => "Sun",
        DayOfWeek.Monday => "Mon",
        DayOfWeek.Tuesday => "Tue",
        DayOfWeek.Wednesday => "Wed",
        DayOfWeek.Thursday => "Thu",
        DayOfWeek.Friday => "Fri",
        _ => "Sat"
    };

    public static GrabberScheduleDue Evaluate(GrabberProject project, DateTime now)
    {
        var mode = ParseMode(project.ScheduleMode);
        var action = ActionFor(project);
        var lastRun = ParseLastRun(project.ScheduleLastRun);

        if (mode == GrabberScheduleMode.None)
            return NotDue(mode, action, "schedule is off");

        if (mode == GrabberScheduleMode.Periodic)
        {
            // Periodic synchronization always refreshes changed files and has
            // no meaningful explore-only mode.
            if (action == GrabberScheduleAction.ExploreOnly)
                action = GrabberScheduleAction.ExploreAndDownload;

            if (!TryParseClock(project.ScheduleStart, out var start))
                return NotDue(mode, action, "no start time");

            TryParseClock(project.ScheduleStop, out var stop);
            var hasStop = stop > TimeSpan.Zero;
            if (!InWindow(start, hasStop ? stop : null, now))
                return NotDue(mode, action, "outside the start/stop window");
            if (!IsDaySelected(project.ScheduleDays, now.DayOfWeek))
                return NotDue(mode, action, "weekday not selected");

            var period = TimeSpan.FromMinutes(Math.Clamp(project.SchedulePeriodMinutes, 1, 1440));
            if (lastRun is { } last && now - last < period)
                return NotDue(mode, action, "waiting for the next period");

            return new GrabberScheduleDue(true, mode, action, true,
                NextPeriodicStop(start, hasStop ? stop : null, now), "");
        }

        if (!TryParseOnceStart(project.ScheduleStart, out var onceStart))
            return NotDue(mode, action, "no start time");
        if (lastRun is { } ran && ran >= onceStart)
            return NotDue(mode, action, "already ran");
        if (now < onceStart)
            return NotDue(mode, action, "starts later");

        var onceStop = OnceStop(onceStart, project.ScheduleStop);
        if (onceStop is { } stopAt && now >= stopAt)
            return NotDue(mode, action, "start window passed");

        return new GrabberScheduleDue(true, mode, action, project.OverwriteExisting,
            onceStop, "");
    }

    private static GrabberScheduleDue NotDue(GrabberScheduleMode mode,
        GrabberScheduleAction action, string reason)
        => new(false, mode, action, false, null, reason);

    private static bool InWindow(TimeSpan start, TimeSpan? stop, DateTime now)
    {
        if (stop is not { } end) return now.TimeOfDay >= start;
        if (end > start) return now.TimeOfDay >= start && now.TimeOfDay < end;
        return now.TimeOfDay >= start || now.TimeOfDay < end;
    }

    private static DateTime? OnceStop(DateTime start, string? stopText)
    {
        if (!TryParseClock(stopText, out var stop)) return null;
        var candidate = start.Date + stop;
        return candidate <= start ? candidate.AddDays(1) : candidate;
    }

    private static DateTime? NextPeriodicStop(TimeSpan start, TimeSpan? stop, DateTime now)
    {
        if (stop is not { } end)
        {
            // No stop time: the documented reference runs until end of day.
            return now.Date.AddDays(1);
        }

        var candidate = now.Date + end;
        if (end <= start)
        {
            // Cross-midnight window: after the start it stops tomorrow, in
            // the after-midnight segment it stops today.
            if (now.TimeOfDay >= start) candidate = candidate.AddDays(1);
        }
        else if (candidate <= now)
        {
            candidate = candidate.AddDays(1);
        }
        return candidate;
    }
}
