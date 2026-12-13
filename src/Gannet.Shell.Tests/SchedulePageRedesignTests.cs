using System;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Gannet.Shell.Tests;

public sealed class SchedulePageRedesignTests
{
    private static string ShellRootDir =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Gannet.Shell"));

    private static string ReadShellFile(string relative) =>
        File.ReadAllText(Path.Combine(ShellRootDir, relative));

    [Fact]
    public void FormatWeekRange_SameMonth()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            var formatted = ScheduleFormat.FormatWeekRange(new DateTime(2026, 12, 7));
            Assert.Contains("7\u201313 Dec 2026", formatted, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void FormatWeekRange_CrossMonth()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            var formatted = ScheduleFormat.FormatWeekRange(new DateTime(2026, 12, 28));
            Assert.Contains("28 Dec", formatted, StringComparison.Ordinal);
            Assert.Contains("3 Jan 2027", formatted, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void FormatZoneLabel_ContainsUtcOffsetAndLocalPrefix()
    {
        var localLabel = ScheduleFormat.FormatZoneLabel(TimeZoneInfo.Local);
        Assert.StartsWith("Local \u00b7", localLabel, StringComparison.Ordinal);
        Assert.Contains("UTC", localLabel, StringComparison.Ordinal);

        var utcLabel = ScheduleFormat.FormatZoneLabel(TimeZoneInfo.Utc);
        Assert.StartsWith("Local \u00b7", utcLabel, StringComparison.Ordinal);
        Assert.Contains("UTC+00:00", utcLabel, StringComparison.Ordinal);
    }

    [Fact]
    public void FormatRelative_Various()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            var now = new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

            Assert.Contains("now", ScheduleFormat.FormatRelative(now.AddSeconds(30), now), StringComparison.Ordinal);
            Assert.Contains("min", ScheduleFormat.FormatRelative(now.AddMinutes(5), now), StringComparison.Ordinal);
            Assert.Contains("3 h", ScheduleFormat.FormatRelative(now.AddHours(3), now), StringComparison.Ordinal);
            Assert.Contains("2 d", ScheduleFormat.FormatRelative(now.AddDays(2), now), StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void Source_PageUsesCalculatorAndNewHeaderElements()
    {
        var mainCs = ReadShellFile("MainWindow.xaml.cs");
        var mainXaml = ReadShellFile("MainWindow.xaml");
        var gridCs = ReadShellFile(Path.Combine("Controls", "ScheduleGrid.cs"));

        Assert.Contains("QueueWindowCalculator.GetWindows", mainCs, StringComparison.Ordinal);
        Assert.Contains("ScheduleFormat.FormatWeekRange", mainCs, StringComparison.Ordinal);
        Assert.Contains("(DateTime.Now.Hour - 1)", mainCs, StringComparison.Ordinal);

        Assert.Contains("ContinuesToNextDay", gridCs, StringComparison.Ordinal);

        Assert.Contains("ScheduleNextText", mainXaml, StringComparison.Ordinal);
        Assert.Contains("ScheduleZoneText", mainXaml, StringComparison.Ordinal);
        Assert.Contains("HowItWorksPopup", mainXaml, StringComparison.Ordinal);
        Assert.Contains("CreateScheduleButton", mainXaml, StringComparison.Ordinal);
    }

    [Fact]
    public void OneTimeDate_DefaultEmptyAndCloneCopies()
    {
        var def = new QueueDefinition { Name = "Custom" };
        Assert.Equal("", def.OneTimeDate);

        def.OneTimeDate = "2026-12-14";
        var copy = def.Clone();
        Assert.Equal("2026-12-14", copy.OneTimeDate);
    }

    [Fact]
    public void Source_PageHasDragAndMenuWiring()
    {
        var gridCs = ReadShellFile(Path.Combine("Controls", "ScheduleGrid.cs"));
        var mainCs = ReadShellFile("MainWindow.xaml.cs");
        var mainXaml = ReadShellFile("MainWindow.xaml");

        Assert.Contains("CreateRequested", gridCs, StringComparison.Ordinal);
        Assert.Contains("ScheduleBlockMovedEventArgs", gridCs, StringComparison.Ordinal);
        Assert.Contains("StrokeDashArray", gridCs, StringComparison.Ordinal);

        Assert.Contains("OnScheduleBlockMoved", mainCs, StringComparison.Ordinal);
        Assert.Contains("OnScheduleBlockMenuAction", mainCs, StringComparison.Ordinal);
        Assert.Contains("DragCreateConfirm", mainCs, StringComparison.Ordinal);

        Assert.Contains("ScheduleLegendChips", mainXaml, StringComparison.Ordinal);
        Assert.Contains("ScheduleSpeedBox", mainXaml, StringComparison.Ordinal);
        Assert.Contains("ScheduleCreatePopup", mainXaml, StringComparison.Ordinal);
    }

    [Fact]
    public void Source_LegendBandwidthTextRemoved()
    {
        var mainXaml = ReadShellFile("MainWindow.xaml");
        Assert.DoesNotContain("ScheduleBandwidthText", mainXaml, StringComparison.Ordinal);
    }

    [Fact]
    public void ScheduleHintDismissed_DefaultFalse()
    {
        Assert.False(new AppSettings().ScheduleHintDismissed);
    }

    [Fact]
    public void Source_P2SidebarHintKeyboardWiring()
    {
        var mainXaml = ReadShellFile("MainWindow.xaml");
        var gridCs = ReadShellFile(Path.Combine("Controls", "ScheduleGrid.cs"));
        var mainCs = ReadShellFile("MainWindow.xaml.cs");

        Assert.Contains("ScheduleQueueList", mainXaml, StringComparison.Ordinal);
        Assert.Contains("ScheduleHintBar", mainXaml, StringComparison.Ordinal);

        Assert.Contains("BlockDeleteRequested", gridCs, StringComparison.Ordinal);
        Assert.Contains("Key.Delete", gridCs, StringComparison.Ordinal);
        Assert.Contains("dddd", gridCs, StringComparison.Ordinal);

        Assert.Contains("ScheduleHintDismissed", mainCs, StringComparison.Ordinal);
        Assert.Contains("ScheduleGrid.BlockDeleteRequested +=", mainCs, StringComparison.Ordinal);
        Assert.Contains("OnScheduleBlockDeleteRequested", mainCs, StringComparison.Ordinal);
        Assert.Contains("DeleteScheduleBlock", mainCs, StringComparison.Ordinal);
    }

    [Fact]
    public void DayHeadersWidthBindsToScrollViewport()
    {
        var mainXaml = ReadShellFile("MainWindow.xaml");

        Assert.Contains("ViewportWidth", mainXaml, StringComparison.Ordinal);
        Assert.Contains("ElementName=ScheduleScroll", mainXaml, StringComparison.Ordinal);
    }

    [Fact]
    public void NowLineDrawsFaintOutsideTodayColumn()
    {
        var gridCs = ReadShellFile(Path.Combine("Controls", "ScheduleGrid.cs"));

        Assert.Contains("0x33", gridCs, StringComparison.Ordinal);
        Assert.Contains("x1", gridCs, StringComparison.Ordinal);
        Assert.Contains("x2", gridCs, StringComparison.Ordinal);
    }

    [Fact]
    public void PaintedRunsDrawTimeRangeLabels()
    {
        var gridCs = ReadShellFile(Path.Combine("Controls", "ScheduleGrid.cs"));

        Assert.True(Regex.Matches(gridCs, "FormatTimeRange").Count >= 2);
        Assert.Contains("painted-schedule", gridCs, StringComparison.Ordinal);
    }

    [Fact]
    public void DraftEscapeClearsPreview()
    {
        var gridCs = ReadShellFile(Path.Combine("Controls", "ScheduleGrid.cs"));

        Assert.Contains("Key.Escape", gridCs, StringComparison.Ordinal);
    }

    [Fact]
    public void HintHiddenWhenWeekEmpty()
    {
        var mainCs = ReadShellFile("MainWindow.xaml.cs");

        Assert.Contains("ScheduleHintDismissed && blocks.Count > 0", mainCs, StringComparison.Ordinal);
    }

    [Fact]
    public void Source_PaintedSlotClickShowsDetailWithEditDelete()
    {
        var gridCs = ReadShellFile(Path.Combine("Controls", "ScheduleGrid.cs"));
        var mainXaml = ReadShellFile("MainWindow.xaml");
        var mainCs = ReadShellFile("MainWindow.xaml.cs");

        Assert.Contains("PaintedSlotClicked", gridCs, StringComparison.Ordinal);
        Assert.Contains("RemovePaintedRange", gridCs, StringComparison.Ordinal);
        Assert.Contains("painted-slot-inactive-status", gridCs, StringComparison.Ordinal);

        Assert.Contains("PaintedSlotPopup", mainXaml, StringComparison.Ordinal);
        Assert.Contains("PaintedSlotQueueBox", mainXaml, StringComparison.Ordinal);
        Assert.Contains("PaintedSlotEditButton", mainXaml, StringComparison.Ordinal);
        Assert.Contains("PaintedSlotDeleteButton", mainXaml, StringComparison.Ordinal);

        Assert.Contains("OnPaintedSlotClicked", mainCs, StringComparison.Ordinal);
        Assert.Contains("OnPaintedSlotEdit", mainCs, StringComparison.Ordinal);
    }
}
