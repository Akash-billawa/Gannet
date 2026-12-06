using System;
using System.Linq;
using Gannet.Core.Schedules;
using Xunit;

namespace Gannet.Core.Tests;

// AC-041: the 7x24 schedule canvas must split overnight windows at midnight and
// clip them to the visible week, and the week must start on Monday. Those rules
// live in ScheduleTimeline so both the canvas and the unit tests exercise the
// same production code the Shell renders with.
public class ScheduleTimelineTests
{
    private static DateTime At(int year, int month, int day, int hour, int minute = 0) =>
        new(year, month, day, hour, minute, 0, DateTimeKind.Local);

    [Fact]
    public void WeekStart_is_monday_for_every_weekday()
    {
        // 2026-11-02 is a Monday.
        Assert.Equal(new DateTime(2026, 11, 2), ScheduleTimeline.WeekStart(At(2026, 11, 2, 9)));

        // Sunday rolls back to the previous Monday (2026-11-08 -> 2026-11-02).
        Assert.Equal(new DateTime(2026, 11, 2), ScheduleTimeline.WeekStart(At(2026, 11, 8, 23)));

        // Saturday rolls back to the same Monday.
        Assert.Equal(new DateTime(2026, 11, 2), ScheduleTimeline.WeekStart(At(2026, 11, 7, 6)));
    }

    [Fact]
    public void Overnight_window_splits_at_midnight()
    {
        // 22:00 -> 02:00 crosses midnight, so it must be drawn as two segments
        // ending exactly at 24:00 and resuming at 00:00 on the next day.
        var monday = new DateTime(2026, 11, 2);
        var segments = ScheduleTimeline
            .SplitAndClip(At(2026, 11, 2, 22), At(2026, 11, 3, 2), monday)
            .ToList();

        Assert.Equal(2, segments.Count);
        Assert.Equal(At(2026, 11, 2, 22), segments[0].Start);
        Assert.Equal(new DateTime(2026, 11, 3, 0, 0, 0, DateTimeKind.Local), segments[0].End);
        Assert.Equal(new DateTime(2026, 11, 3, 0, 0, 0, DateTimeKind.Local), segments[1].Start);
        Assert.Equal(At(2026, 11, 3, 2), segments[1].End);
    }

    [Fact]
    public void A_window_entirely_inside_the_week_is_emitted_once()
    {
        var monday = new DateTime(2026, 11, 2);
        var segments = ScheduleTimeline
            .SplitAndClip(At(2026, 11, 4, 9, 30), At(2026, 11, 4, 12, 15), monday)
            .ToList();

        var only = Assert.Single(segments);
        Assert.Equal(At(2026, 11, 4, 9, 30), only.Start);
        Assert.Equal(At(2026, 11, 4, 12, 15), only.End);
    }

    [Fact]
    public void A_window_that_does_not_end_after_it_starts_is_a_short_marker_not_dropped()
    {
        var monday = new DateTime(2026, 11, 2);
        var segments = ScheduleTimeline
            .SplitAndClip(At(2026, 11, 3, 6), At(2026, 11, 3, 5), monday)
            .ToList();

        var only = Assert.Single(segments);
        Assert.Equal(At(2026, 11, 3, 6), only.Start);
        Assert.Equal(At(2026, 11, 3, 6, 30), only.End);
    }

    [Fact]
    public void Windows_before_the_visible_week_are_clipped_away()
    {
        var monday = new DateTime(2026, 11, 2);
        var segments = ScheduleTimeline
            .SplitAndClip(At(2026, 10, 28, 22), At(2026, 10, 29, 2), monday)
            .ToList();

        Assert.Empty(segments);
    }

    [Fact]
    public void A_window_starting_before_the_week_is_clipped_to_monday_midnight()
    {
        var monday = new DateTime(2026, 11, 2);
        var segments = ScheduleTimeline
            .SplitAndClip(At(2026, 11, 1, 20), At(2026, 11, 2, 4), monday)
            .ToList();

        var only = Assert.Single(segments);
        Assert.Equal(new DateTime(2026, 11, 2, 0, 0, 0, DateTimeKind.Local), only.Start);
        Assert.Equal(At(2026, 11, 2, 4), only.End);
    }

    [Fact]
    public void A_window_ending_after_the_week_is_clipped_to_sunday_midnight()
    {
        var monday = new DateTime(2026, 11, 2);
        var segments = ScheduleTimeline
            .SplitAndClip(At(2026, 11, 8, 22), At(2026, 11, 9, 2), monday)
            .ToList();

        var only = Assert.Single(segments);
        Assert.Equal(At(2026, 11, 8, 22), only.Start);
        Assert.Equal(new DateTime(2026, 11, 9, 0, 0, 0, DateTimeKind.Local), only.End);
    }

    [Fact]
    public void A_multi_day_window_splits_with_partial_end_days()
    {
        // 09:00 -> 09:00 five days later covers five days, so the canvas sees a
        // partial Monday, four whole days, and a partial Saturday: six segments.
        var monday = new DateTime(2026, 11, 2);
        var segments = ScheduleTimeline
            .SplitAndClip(At(2026, 11, 2, 9), At(2026, 11, 7, 9), monday)
            .ToList();

        Assert.Equal(6, segments.Count);
        // Monday and Saturday are partial; Tuesday..Friday are whole days.
        Assert.Equal(At(2026, 11, 2, 9), segments[0].Start);
        Assert.Equal(new DateTime(2026, 11, 3, 0, 0, 0, DateTimeKind.Local), segments[0].End);
        for (var day = 1; day <= 4; day++)
        {
            var expected = monday.AddDays(day);
            Assert.Equal(expected, segments[day].Start);
            Assert.Equal(expected.AddDays(1), segments[day].End);
        }
        Assert.Equal(new DateTime(2026, 11, 7, 0, 0, 0, DateTimeKind.Local), segments[5].Start);
        Assert.Equal(At(2026, 11, 7, 9), segments[5].End);
    }

    [Fact]
    public void DayIndex_maps_monday_to_zero_and_sunday_to_six()
    {
        var monday = new DateTime(2026, 11, 2);
        Assert.Equal(0, ScheduleTimeline.DayIndex(monday, monday));
        Assert.Equal(6, ScheduleTimeline.DayIndex(monday.AddDays(6), monday));
    }
}
