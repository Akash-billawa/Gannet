using System.Globalization;
using Gannet.Core.Schedules;

namespace Gannet.Shell;

// Persisted representation of painted scheduler slots. Older settings files
// contain no such section; every property is additive, so they load
// unchanged. Weekday numbers deliberately use DateTime::DayOfWeek
// (Sunday = 0 ... Saturday = 6) so a recurring mask does not depend on which
// week is visible.
public sealed class ScheduledPainter
{
    public int SchemaVersion { get; set; } = ScheduledPainterMigration.CurrentSchemaVersion;

    // Monday that anchors the snapshot for a one-time painted week. Recurring
    // snapshots also keep an anchor for diagnostics/migration, but their mask
    // is applied to every visible week.
    public DateTime? WeekStart { get; set; }

    // Selected days (DayOfWeek values) and half-hour slots (0 = 00:00-00:29,
    // 47 = 23:30-23:59), keyed by DayOfWeek. Days mirrors Slots.Keys for the
    // human-facing "selected days" requirement.
    public List<int> Days { get; set; } = new();
    public Dictionary<int, List<int>> Slots { get; set; } = new();

    // one-time: restore only in WeekStart's week. recurring-weekly: restore in
    // every week; Monday selected on Saturday is legitimate here.
    public string Kind { get; set; } = "one-time";
    public string TimeZoneId { get; set; } = TimeZoneInfo.Local.Id;
    public DateTimeOffset SavedUtc { get; set; } = DateTimeOffset.UtcNow;

    public DateTime? DateWeekStart => WeekStart is { } anchor
        ? ScheduleTimeline.WeekStart(anchor.Date)
        : null;

    public ScheduledPainter Clone() => new()
    {
        SchemaVersion = SchemaVersion,
        WeekStart = DateWeekStart,
        Days = new List<int>(Days),
        Slots = Slots.ToDictionary(pair => pair.Key, pair => new List<int>(pair.Value)),
        Kind = string.Equals(Kind, "recurring-weekly", StringComparison.Ordinal)
            ? "recurring-weekly"
            : "one-time",
        TimeZoneId = string.IsNullOrWhiteSpace(TimeZoneId) ? TimeZoneInfo.Local.Id : TimeZoneId,
        SavedUtc = SavedUtc
    };
}

internal static class ScheduledPainterMigration
{
    public const int CurrentSchemaVersion = 1;

    public static List<ScheduledPainter> Migrate(List<ScheduledPainter>? snapshots)
    {
        var migrated = new List<ScheduledPainter>();
        if (snapshots is null) return migrated;

        foreach (var snapshot in snapshots)
        {
            var weekStart = snapshot.DateWeekStart;
            if (weekStart is null) continue;

            var slots = new Dictionary<int, List<int>>();
            foreach (var (rawDay, rawSlots) in snapshot.Slots ?? new Dictionary<int, List<int>>())
            {
                if (rawDay is < 0 or > 6) continue; // DayOfWeek: Sunday = 0.
                var daySlots = (rawSlots ?? new List<int>())
                    .Where(slot => slot is >= 0 and <= 47)
                    .Distinct()
                    .OrderBy(slot => slot)
                    .ToList();
                if (daySlots.Count > 0) slots[rawDay] = daySlots;
            }

            if (slots.Count == 0) continue;

            migrated.Add(new ScheduledPainter
            {
                SchemaVersion = CurrentSchemaVersion,
                WeekStart = weekStart,
                Days = slots.Keys.OrderBy(day => day).ToList(),
                Slots = slots,
                Kind = string.Equals(snapshot.Kind, "recurring-weekly", StringComparison.Ordinal)
                    ? "recurring-weekly"
                    : "one-time",
                TimeZoneId = string.IsNullOrWhiteSpace(snapshot.TimeZoneId)
                    ? TimeZoneInfo.Local.Id
                    : snapshot.TimeZoneId,
                SavedUtc = snapshot.SavedUtc == default
                    ? DateTimeOffset.UtcNow
                    : snapshot.SavedUtc
            });
        }

        return migrated;
    }

    public static ScheduledPainter? Find(List<ScheduledPainter>? snapshots, DateTime weekStart)
    {
        var anchor = ScheduleTimeline.WeekStart(weekStart.Date);
        return Migrate(snapshots)
            .Where(snapshot => string.Equals(snapshot.Kind, "recurring-weekly", StringComparison.Ordinal)
                               || snapshot.WeekStart!.Value.Date == anchor)
            .OrderByDescending(snapshot => snapshot.SavedUtc)
            .FirstOrDefault();
    }

    public static bool HasRecurring(List<ScheduledPainter>? snapshots)
        => Migrate(snapshots).Any(snapshot =>
            string.Equals(snapshot.Kind, "recurring-weekly", StringComparison.Ordinal));

    // Upsert one week's state while preserving other snapshots. An empty
    // painted state removes only the week currently being edited. Recurring
    // snapshots survive until their own painting becomes empty.
    public static List<ScheduledPainter> Replace(List<ScheduledPainter>? snapshots,
        ScheduledPainter replacement, bool replaceRecurring)
    {
        var week = replacement.DateWeekStart;
        if (week is null) return snapshots ?? new List<ScheduledPainter>();

        var migrated = Migrate(snapshots);
        var recurring = string.Equals(replacement.Kind, "recurring-weekly", StringComparison.Ordinal);
        migrated.RemoveAll(snapshot =>
            string.Equals(snapshot.Kind, "recurring-weekly", StringComparison.Ordinal)
                ? replaceRecurring
                : snapshot.WeekStart!.Value.Date == week.Value.Date);

        if (replacement.Slots.Count > 0)
        {
            replacement.SchemaVersion = CurrentSchemaVersion;
            replacement.WeekStart = week.Value;
            replacement.Days = replacement.Slots.Keys.OrderBy(day => day).ToList();
            migrated.Add(replacement.Clone());
        }

        return migrated.OrderBy(snapshot => snapshot.WeekStart).ToList();
    }
}
