using Gannet.Core.Grabber;

namespace Gannet.Core.Tests;

public class GrabberScheduleTests
{
    private static GrabberProject OnceProject(DateTime start, string stop = "")
    {
        var project = new GrabberProject
        {
            ScheduleMode = "once",
            ScheduleStart = GrabberSchedule.FormatOnceStart(start),
            ScheduleStop = stop
        };
        GrabberSchedule.ApplyAction(project, GrabberScheduleAction.ExploreAndDownload);
        return project;
    }

    private static GrabberProject PeriodicProject(string start, string stop, int period = 60,
        string days = "")
    {
        var project = new GrabberProject
        {
            ScheduleMode = "periodic",
            ScheduleStart = start,
            ScheduleStop = stop,
            SchedulePeriodMinutes = period,
            ScheduleDays = days
        };
        GrabberSchedule.ApplyAction(project, GrabberScheduleAction.ExploreAndDownload);
        return project;
    }

    private static DateTime Local(int year, int month, int day, int hour, int minute)
        => new(year, month, day, hour, minute, 0, DateTimeKind.Local);

    [Fact]
    public void ModeAndAction_RoundTripThroughTheModelBooleans()
    {
        var project = new GrabberProject();

        Assert.Equal(GrabberScheduleMode.None, GrabberSchedule.ParseMode(project.ScheduleMode));
        Assert.Equal(GrabberScheduleMode.Once, GrabberSchedule.ParseMode("Once"));
        Assert.Equal(GrabberScheduleMode.Periodic, GrabberSchedule.ParseMode(" periodic "));

        GrabberSchedule.ApplyAction(project, GrabberScheduleAction.DownloadChecked);
        Assert.True(project.ScheduleDownloadChecked);
        Assert.False(project.ScheduleExploreOnly);
        Assert.False(project.ScheduleDownloadAll);
        Assert.Equal(GrabberScheduleAction.DownloadChecked, GrabberSchedule.ActionFor(project));

        GrabberSchedule.ApplyAction(project, GrabberScheduleAction.ExploreOnly);
        Assert.True(project.ScheduleExploreOnly);
        Assert.Equal(GrabberScheduleAction.ExploreOnly, GrabberSchedule.ActionFor(project));

        GrabberSchedule.ApplyAction(project, GrabberScheduleAction.ExploreAndDownload);
        Assert.True(project.ScheduleDownloadAll);
        Assert.Equal(GrabberScheduleAction.ExploreAndDownload, GrabberSchedule.ActionFor(project));
    }

    [Fact]
    public void Once_WaitsForItsStartAndRunsInsideTheWindow()
    {
        var start = Local(2026, 10, 29, 10, 0);
        var project = OnceProject(start, "11:00");

        var before = GrabberSchedule.Evaluate(project, start.AddMinutes(-1));
        var inside = GrabberSchedule.Evaluate(project, start.AddMinutes(5));
        var after = GrabberSchedule.Evaluate(project, start.AddMinutes(61));

        Assert.False(before.Due);
        Assert.Equal("starts later", before.Reason);
        Assert.True(inside.Due);
        Assert.False(inside.OverwriteExisting);
        Assert.Equal(start.Date.AddHours(11), inside.StopAt);
        Assert.False(after.Due);
        Assert.Equal("start window passed", after.Reason);
    }

    [Fact]
    public void Once_StopTimeBeforeStartCrossesMidnight()
    {
        var start = Local(2026, 10, 29, 22, 0);
        var project = OnceProject(start, "07:30");

        var due = GrabberSchedule.Evaluate(project, start.AddMinutes(30));
        var late = GrabberSchedule.Evaluate(project, start.AddHours(10));

        Assert.True(due.Due);
        Assert.Equal(start.Date.AddDays(1).AddHours(7.5), due.StopAt);
        Assert.False(late.Due);
    }

    [Fact]
    public void Once_DoesNotRunTwice()
    {
        var start = Local(2026, 10, 29, 10, 0);
        var project = OnceProject(start);
        project.ScheduleLastRun = GrabberSchedule.FormatLastRun(start.AddMinutes(3));

        var result = GrabberSchedule.Evaluate(project, start.AddHours(1));

        Assert.False(result.Due);
        Assert.Equal("already ran", result.Reason);
    }

    [Fact]
    public void Once_WithoutAStartTimeIsOff()
    {
        var project = new GrabberProject { ScheduleMode = "once" };

        var result = GrabberSchedule.Evaluate(project, Local(2026, 10, 29, 12, 0));

        Assert.False(result.Due);
        Assert.Equal("no start time", result.Reason);
    }

    [Fact]
    public void Periodic_RunsInsideItsWindowAndHonorsThePeriod()
    {
        var project = PeriodicProject("08:00", "18:00", period: 60);
        var now = Local(2026, 10, 29, 9, 0);

        Assert.True(GrabberSchedule.Evaluate(project, now).Due);

        project.ScheduleLastRun = GrabberSchedule.FormatLastRun(now.AddMinutes(-30));
        Assert.False(GrabberSchedule.Evaluate(project, now).Due);

        project.ScheduleLastRun = GrabberSchedule.FormatLastRun(now.AddMinutes(-61));
        Assert.True(GrabberSchedule.Evaluate(project, now).Due);

        Assert.False(GrabberSchedule.Evaluate(project, now.Date.AddHours(7)).Due);
        Assert.False(GrabberSchedule.Evaluate(project, now.Date.AddHours(19)).Due);
    }

    [Fact]
    public void Periodic_CrossMidnightWindowAndWeekdays()
    {
        // 2026-10-29 is a Thursday (4). The schedule starts late Wednesday and
        // stops early Thursday; only Wednesday is selected, so the Thursday
        // after-midnight segment is not a scheduled day under our model.
        var project = PeriodicProject("22:00", "06:00", days: "3");

        var wednesdayLate = GrabberSchedule.Evaluate(project, Local(2026, 10, 28, 23, 0));
        var thursdayEarly = GrabberSchedule.Evaluate(project, Local(2026, 10, 29, 1, 0));

        Assert.True(wednesdayLate.Due);
        Assert.False(thursdayEarly.Due);
        Assert.Equal("weekday not selected", thursdayEarly.Reason);
    }

    [Fact]
    public void Periodic_WithoutStopRunsUntilEndOfDay()
    {
        var project = PeriodicProject("08:00", "");

        var result = GrabberSchedule.Evaluate(project, Local(2026, 10, 29, 9, 0));

        Assert.True(result.Due);
        Assert.Equal(Local(2026, 10, 30, 0, 0), result.StopAt);
    }

    [Fact]
    public void Periodic_ForcesOverwriteAndRemovesExploreOnly()
    {
        var project = PeriodicProject("00:00", "");
        GrabberSchedule.ApplyAction(project, GrabberScheduleAction.ExploreOnly);

        var result = GrabberSchedule.Evaluate(project, Local(2026, 10, 29, 12, 0));

        Assert.True(result.Due);
        Assert.True(result.OverwriteExisting);
        Assert.Equal(GrabberScheduleAction.ExploreAndDownload, result.Action);
    }

    [Fact]
    public void Periodic_DownloadCheckedStaysDownloadChecked()
    {
        var project = PeriodicProject("00:00", "");
        GrabberSchedule.ApplyAction(project, GrabberScheduleAction.DownloadChecked);

        var result = GrabberSchedule.Evaluate(project, Local(2026, 10, 29, 12, 0));

        Assert.True(result.Due);
        Assert.Equal(GrabberScheduleAction.DownloadChecked, result.Action);
    }

    [Fact]
    public void DayMask_FormatsAndMatchesWeekdays()
    {
        var mask = GrabberSchedule.FormatDays(
            [DayOfWeek.Sunday, DayOfWeek.Wednesday, DayOfWeek.Sunday]);

        Assert.Equal("0,3", mask);
        Assert.True(GrabberSchedule.IsDaySelected(mask, DayOfWeek.Sunday));
        Assert.True(GrabberSchedule.IsDaySelected(mask, DayOfWeek.Wednesday));
        Assert.False(GrabberSchedule.IsDaySelected(mask, DayOfWeek.Thursday));
        Assert.True(GrabberSchedule.IsDaySelected("", DayOfWeek.Thursday));
    }

    [Fact]
    public void Describe_CoversOffOnceAndPeriodicSchedules()
    {
        var off = new GrabberProject();
        Assert.Equal("No schedule.", GrabberSchedule.Describe(off));

        var once = OnceProject(Local(2026, 10, 29, 10, 0), "11:30");
        Assert.Equal("One-time 2026-10-29 10:00 until 11:30: explore and download all.",
            GrabberSchedule.Describe(once));

        var periodic = PeriodicProject("08:00", "18:00", period: 30, days: "1,3");
        GrabberSchedule.ApplyAction(periodic, GrabberScheduleAction.DownloadChecked);
        Assert.Equal("Periodic 08:00–18:00, every 30 min (Mon, Wed): download checked files.",
            GrabberSchedule.Describe(periodic));

        var noStop = PeriodicProject("08:00", "");
        Assert.Contains("08:00–end of day", GrabberSchedule.Describe(noStop));
        Assert.Contains("daily", GrabberSchedule.Describe(noStop));
    }

    [Fact]
    public void LastRun_RoundTripsAsLocalTime()
    {
        var value = Local(2026, 10, 29, 21, 5);
        value = value.AddSeconds(42);

        var parsed = GrabberSchedule.ParseLastRun(GrabberSchedule.FormatLastRun(value));

        Assert.Equal(value, parsed);
    }
}
