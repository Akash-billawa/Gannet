using System;
using System.Globalization;
using System.Text;

namespace Gannet.Shell;

internal static class ScheduleFormat
{
    public static string FormatWeekRange(DateTime weekStart)
    {
        var culture = CultureInfo.CurrentCulture;
        var end = weekStart.AddDays(6);
        if (weekStart.Year == end.Year && weekStart.Month == end.Month)
        {
            return $"{weekStart.ToString("%d", culture)}\u2013{end.ToString("%d", culture)} {end.ToString("MMM yyyy", culture)}";
        }
        if (weekStart.Year == end.Year)
        {
            return $"{weekStart.ToString("d MMM", culture)} \u2013 {end.ToString("d MMM yyyy", culture)}";
        }
        return $"{weekStart.ToString("d MMM yyyy", culture)} \u2013 {end.ToString("d MMM yyyy", culture)}";
    }

    public static string FormatRelative(DateTimeOffset fromUtc, DateTimeOffset nowUtc)
    {
        var delta = fromUtc - nowUtc;
        if (delta <= TimeSpan.FromMinutes(1))
        {
            return Strings.IsReady ? Strings.GetOr("relative-now", "now") : "now";
        }
        if (delta < TimeSpan.FromMinutes(60))
        {
            var mins = Math.Max(1, (int)Math.Ceiling(delta.TotalMinutes));
            return Strings.IsReady ? Strings.Format("relative-in-minutes", mins) : $"in {mins} min";
        }
        if (delta < TimeSpan.FromHours(48))
        {
            var hours = Math.Max(1, (int)Math.Floor(delta.TotalHours));
            return Strings.IsReady ? Strings.Format("relative-in-hours", hours) : $"in {hours} hr";
        }
        var days = Math.Max(2, (int)Math.Floor(delta.TotalDays));
        return Strings.IsReady ? Strings.Format("relative-in-days", days) : $"in {days} days";
    }

    public static string FormatZoneLabel(TimeZoneInfo tz)
    {
        ArgumentNullException.ThrowIfNull(tz);
        var offset = tz.GetUtcOffset(DateTime.Now);
        var sign = offset < TimeSpan.Zero ? "-" : "+";
        var abs = offset.Duration();
        var offsetText = $"{sign}{abs.Hours.ToString("00", CultureInfo.InvariantCulture)}:{abs.Minutes.ToString("00", CultureInfo.InvariantCulture)}";

        var standard = tz.StandardName ?? string.Empty;
        var parenIndex = standard.IndexOf('(');
        if (parenIndex >= 0) standard = standard[..parenIndex];

        var initials = new StringBuilder();
        foreach (var word in standard.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var ch in word)
            {
                if (char.IsLetter(ch))
                {
                    initials.Append(char.ToUpperInvariant(ch));
                    break;
                }
            }
        }

        var acronym = initials.Length >= 2 ? initials.ToString() : tz.Id;
        return string.IsNullOrWhiteSpace(acronym)
            ? $"Local \u00b7 UTC{offsetText}"
            : $"Local \u00b7 {acronym}, UTC{offsetText}";
    }

    public static string FormatClock(DateTime local) =>
        local.ToString("t", CultureInfo.CurrentCulture);

    public static string FormatTimeRange(DateTime start, DateTime end) =>
        $"{FormatClock(start)}\u2013{FormatClock(end)}";
}
