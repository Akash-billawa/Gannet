using Gannet.Core.Schedules;
using Xunit;

namespace Gannet.Core.Tests.Scheduling;

public class NextRunCalculatorTests
{
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;
    private static readonly TimeZoneInfo Eastern =
        TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");

    [Fact]
    public void Recurring_WeekdayAndWeekend_ComputesExactStartAndStopUtc()
    {
        var queueId = Guid.NewGuid();
        var weekday = ScheduleTestSupport.Recurring(queueId, "Weekdays", ScheduleDays.Weekdays,
            new TimeOnly(22, 0), new TimeOnly(6, 0));
        var now = new DateTimeOffset(2026, 11, 23, 12, 0, 0, TimeSpan.Zero); // Monday

        var preview = NextRunCalculator.ComputeNextRun(weekday, now, Utc);
        Assert.Equal(new DateTimeOffset(2026, 11, 23, 22, 0, 0, TimeSpan.Zero), preview.NextStartUtc);
        Assert.Equal(new DateTimeOffset(2026, 11, 24, 6, 0, 0, TimeSpan.Zero), preview.NextStopUtc);

        var weekend = ScheduleTestSupport.Recurring(queueId, "Weekends", ScheduleDays.Weekends,
            new TimeOnly(22, 0), new TimeOnly(6, 0));
        var weekendPreview = NextRunCalculator.ComputeNextRun(weekend, now, Utc);
        Assert.Equal(new DateTimeOffset(2026, 11, 28, 22, 0, 0, TimeSpan.Zero), weekendPreview.NextStartUtc);
    }

    [Fact]
    public void OvernightWindow_23To06_InsideAt02NextMorning()
    {
        var schedule = ScheduleTestSupport.Recurring(Guid.NewGuid(), "Overnight", ScheduleDays.Monday,
            new TimeOnly(23, 0), new TimeOnly(6, 0));
        var now = new DateTimeOffset(2026, 11, 24, 2, 0, 0, TimeSpan.Zero); // Tuesday 02:00

        var preview = NextRunCalculator.ComputeNextRun(schedule, now, Utc);
        Assert.True(preview.IsCurrentlyInsideWindow);
        Assert.Equal(new DateTimeOffset(2026, 11, 23, 23, 0, 0, TimeSpan.Zero), preview.NextStartUtc);
        Assert.Equal(new DateTimeOffset(2026, 11, 24, 6, 0, 0, TimeSpan.Zero), preview.NextStopUtc);
    }

    [Fact]
    public void DstSpringForward_InvalidLocalTime_ResolvesWithoutThrow()
    {
        var schedule = ScheduleTestSupport.Recurring(Guid.NewGuid(), "Gap", ScheduleDays.Sunday,
            new TimeOnly(2, 30));
        var now = new DateTimeOffset(2026, 3, 7, 12, 0, 0, TimeSpan.Zero);

        var preview = NextRunCalculator.ComputeNextRun(schedule, now, Eastern);
        Assert.NotNull(preview.NextStartUtc);
        // 02:30 does not exist on 2026-03-08 in Eastern; it resolves to 03:00 EDT.
        Assert.Equal(new DateTimeOffset(2026, 3, 8, 7, 0, 0, TimeSpan.Zero), preview.NextStartUtc!.Value);
    }

    [Fact]
    public void DstFallBack_AmbiguousTime_TriggersOnlyFirstOccurrence()
    {
        var schedule = ScheduleTestSupport.Recurring(Guid.NewGuid(), "FallBack", ScheduleDays.Sunday,
            new TimeOnly(1, 0), new TimeOnly(2, 0));
        var last = new DateTimeOffset(2026, 11, 1, 4, 0, 0, TimeSpan.Zero);
        var now = new DateTimeOffset(2026, 11, 1, 6, 30, 0, TimeSpan.Zero);

        var missed = NextRunCalculator.FindMissedRuns(schedule, last, now, Eastern);
        var only = Assert.Single(missed);
        // First 01:00 occurrence (EDT, -04:00), never the repeated EST one.
        Assert.Equal(new DateTimeOffset(2026, 11, 1, 5, 0, 0, TimeSpan.Zero), only);
    }

    [Fact]
    public void MultiDayOffline_MissedRunsCollapseToCountAndLatest()
    {
        var schedule = ScheduleTestSupport.Recurring(Guid.NewGuid(), "Daily", ScheduleDays.EveryDay,
            new TimeOnly(2, 0));
        var last = new DateTimeOffset(2026, 11, 20, 0, 0, 0, TimeSpan.Zero);
        var now = new DateTimeOffset(2026, 11, 25, 0, 0, 0, TimeSpan.Zero);

        var missed = NextRunCalculator.FindMissedRuns(schedule, last, now, Utc);
        Assert.Equal(5, missed.Count);
        Assert.Equal(new DateTimeOffset(2026, 11, 24, 2, 0, 0, TimeSpan.Zero), missed[^1]);
    }
}
