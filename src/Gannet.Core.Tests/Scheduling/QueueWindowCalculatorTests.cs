using Gannet.Core.Schedules;
using Xunit;

namespace Gannet.Core.Tests.Scheduling;

public class QueueWindowCalculatorTests
{
    private static readonly TimeZoneInfo Eastern =
        TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");

    private static DateTimeOffset LocalToUtc(int year, int month, int day, int hour, int minute = 0)
    {
        var unspecified = new DateTime(year, month, day, hour, minute, 0, DateTimeKind.Unspecified);
        return new DateTimeOffset(unspecified, Eastern.GetUtcOffset(unspecified)).ToUniversalTime();
    }

    [Fact]
    public void WeekdaysOvernight_FiveWindows()
    {
        var rangeStart = LocalToUtc(2026, 12, 7, 0);
        var rangeEnd = LocalToUtc(2026, 12, 14, 0);

        var windows = QueueWindowCalculator.GetWindows(
            ScheduleDays.Weekdays, new TimeOnly(22, 0), new TimeOnly(6, 0),
            rangeStart, rangeEnd, Eastern);

        Assert.Equal(5, windows.Count);
        Assert.Equal(new DateOnly(2026, 12, 7), windows[0].StartDate);
        Assert.Equal(new DateTimeOffset(2026, 12, 8, 3, 0, 0, TimeSpan.Zero), windows[0].StartUtc);
        Assert.Equal(new DateTimeOffset(2026, 12, 8, 11, 0, 0, TimeSpan.Zero), windows[0].EndUtc);
        Assert.Equal(new DateOnly(2026, 12, 11), windows[4].StartDate);
    }

    [Fact]
    public void SundayOnlyOvernight_OneWindowEndingMonday()
    {
        var rangeStart = LocalToUtc(2026, 12, 13, 0);
        var rangeEnd = LocalToUtc(2026, 12, 15, 0);

        var windows = QueueWindowCalculator.GetWindows(
            ScheduleDays.Sunday, new TimeOnly(22, 0), new TimeOnly(6, 0),
            rangeStart, rangeEnd, Eastern);

        var only = Assert.Single(windows);
        Assert.Equal(new DateOnly(2026, 12, 13), only.StartDate);
        Assert.Equal(new DateTimeOffset(2026, 12, 14, 3, 0, 0, TimeSpan.Zero), only.StartUtc);
        Assert.Equal(new DateTimeOffset(2026, 12, 14, 11, 0, 0, TimeSpan.Zero), only.EndUtc);
    }

    [Fact]
    public void SpringForward_OvernightWindowIsSevenHours()
    {
        var rangeStart = LocalToUtc(2026, 3, 7, 0);
        var rangeEnd = LocalToUtc(2026, 3, 9, 0);

        var windows = QueueWindowCalculator.GetWindows(
            ScheduleDays.Saturday, new TimeOnly(22, 0), new TimeOnly(6, 0),
            rangeStart, rangeEnd, Eastern);

        var only = Assert.Single(windows);
        Assert.Equal(new DateOnly(2026, 3, 7), only.StartDate);
        Assert.Equal(TimeSpan.FromHours(7), only.EndUtc - only.StartUtc);
    }

    [Fact]
    public void FallBack_OvernightWindowIsNineHours()
    {
        var rangeStart = LocalToUtc(2026, 10, 31, 0);
        var rangeEnd = LocalToUtc(2026, 11, 2, 0);

        var windows = QueueWindowCalculator.GetWindows(
            ScheduleDays.Saturday, new TimeOnly(22, 0), new TimeOnly(6, 0),
            rangeStart, rangeEnd, Eastern);

        var only = Assert.Single(windows);
        Assert.Equal(new DateOnly(2026, 10, 31), only.StartDate);
        Assert.Equal(TimeSpan.FromHours(9), only.EndUtc - only.StartUtc);
    }

    [Fact]
    public void MonthBoundary_IncludesOct31ToNov1OvernightWindow()
    {
        var rangeStart = LocalToUtc(2026, 10, 30, 0);
        var rangeEnd = LocalToUtc(2026, 11, 2, 0);

        var windows = QueueWindowCalculator.GetWindows(
            ScheduleDays.EveryDay, new TimeOnly(23, 0), new TimeOnly(1, 0),
            rangeStart, rangeEnd, Eastern);

        Assert.Contains(windows, w =>
            w.StartDate == new DateOnly(2026, 10, 31)
            && w.StartUtc == new DateTimeOffset(2026, 11, 1, 3, 0, 0, TimeSpan.Zero)
            && w.EndUtc == new DateTimeOffset(2026, 11, 1, 5, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public void WindowStartingBeforeRange_IsIncludedWhenOverlapping()
    {
        var rangeStart = LocalToUtc(2026, 12, 8, 2, 0);
        var rangeEnd = LocalToUtc(2026, 12, 8, 12, 0);

        var windows = QueueWindowCalculator.GetWindows(
            ScheduleDays.Monday, new TimeOnly(22, 0), new TimeOnly(6, 0),
            rangeStart, rangeEnd, Eastern);

        var only = Assert.Single(windows);
        Assert.Equal(new DateOnly(2026, 12, 7), only.StartDate);
        Assert.Equal(new DateTimeOffset(2026, 12, 8, 3, 0, 0, TimeSpan.Zero), only.StartUtc);
        Assert.Equal(new DateTimeOffset(2026, 12, 8, 11, 0, 0, TimeSpan.Zero), only.EndUtc);
    }

    [Fact]
    public void NextRun_CoversBeforeInsideAndNoneDays()
    {
        var before = LocalToUtc(2026, 12, 7, 15, 0);
        var beforePreview = QueueWindowCalculator.GetNextRun(
            ScheduleDays.EveryDay, new TimeOnly(22, 0), new TimeOnly(6, 0), before, Eastern);
        Assert.False(beforePreview.IsCurrentlyInsideWindow);
        Assert.Equal(LocalToUtc(2026, 12, 7, 22, 0), beforePreview.NextStartUtc);

        var inside = LocalToUtc(2026, 12, 8, 1, 0);
        var insidePreview = QueueWindowCalculator.GetNextRun(
            ScheduleDays.Weekdays, new TimeOnly(22, 0), new TimeOnly(6, 0), inside, Eastern);
        Assert.True(insidePreview.IsCurrentlyInsideWindow);
        Assert.Equal(LocalToUtc(2026, 12, 7, 22, 0), insidePreview.NextStartUtc);

        var nonePreview = QueueWindowCalculator.GetNextRun(
            ScheduleDays.None, new TimeOnly(22, 0), new TimeOnly(6, 0), before, Eastern);
        Assert.Null(nonePreview.NextStartUtc);
        Assert.False(nonePreview.IsCurrentlyInsideWindow);
    }

    [Fact]
    public void Validate_ReportsInvalidInputsAndAcceptsValidOvernight()
    {
        var noDays = QueueWindowCalculator.Validate(ScheduleDays.None, new TimeOnly(22, 0), new TimeOnly(6, 0));
        Assert.Contains("Select at least one day.", noDays);

        var equalTimes = QueueWindowCalculator.Validate(ScheduleDays.Weekdays, new TimeOnly(9, 0), new TimeOnly(9, 0));
        Assert.Contains(equalTimes, m => m.Contains("Stop time must differ"));

        var badInterval = QueueWindowCalculator.Validate(ScheduleDays.Weekdays, new TimeOnly(9, 0), new TimeOnly(10, 0), 0);
        Assert.Contains(badInterval, m => m.Contains("at least 1 minute"));

        var valid = QueueWindowCalculator.Validate(ScheduleDays.Weekdays, new TimeOnly(22, 0), new TimeOnly(6, 0), 60);
        Assert.Empty(valid);
    }

    [Fact]
    public void Overlaps_FindsOnlyOverlappingPairs()
    {
        var rangeStart = LocalToUtc(2026, 12, 7, 0);
        var rangeEnd = LocalToUtc(2026, 12, 14, 0);

        var windowsA = QueueWindowCalculator.GetWindows(
            ScheduleDays.Monday, new TimeOnly(22, 0), new TimeOnly(6, 0), rangeStart, rangeEnd, Eastern);
        var windowsB = QueueWindowCalculator.GetWindows(
            ScheduleDays.Monday, new TimeOnly(23, 0), new TimeOnly(2, 0), rangeStart, rangeEnd, Eastern);
        var windowsC = QueueWindowCalculator.GetWindows(
            ScheduleDays.Monday, new TimeOnly(9, 0), new TimeOnly(10, 0), rangeStart, rangeEnd, Eastern);

        var overlaps = QueueWindowCalculator.FindOverlaps(new[]
        {
            ("A", windowsA),
            ("B", windowsB),
            ("C", windowsC)
        });

        var only = Assert.Single(overlaps);
        Assert.Equal("A", only.FirstName);
        Assert.Equal("B", only.SecondName);
        Assert.Equal(LocalToUtc(2026, 12, 7, 23, 0), only.OverlapStartUtc);
        Assert.Equal(LocalToUtc(2026, 12, 8, 2, 0), only.OverlapEndUtc);
    }

    [Fact]
    public void GetWindows_ZeroLengthNoneDaysAndNullTz_HandledProperly()
    {
        var rangeStart = LocalToUtc(2026, 12, 7, 0);
        var rangeEnd = LocalToUtc(2026, 12, 14, 0);

        Assert.Empty(QueueWindowCalculator.GetWindows(
            ScheduleDays.EveryDay, new TimeOnly(9, 0), new TimeOnly(9, 0), rangeStart, rangeEnd, Eastern));
        Assert.Empty(QueueWindowCalculator.GetWindows(
            ScheduleDays.None, new TimeOnly(9, 0), new TimeOnly(10, 0), rangeStart, rangeEnd, Eastern));
        Assert.Throws<ArgumentNullException>(() =>
            QueueWindowCalculator.GetWindows(
                ScheduleDays.EveryDay, new TimeOnly(9, 0), null, rangeStart, rangeEnd, null!));
    }
}
