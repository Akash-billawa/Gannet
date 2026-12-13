using System.IO;
using Gannet.Core.Schedules;
using Xunit;

namespace Gannet.Shell.Tests;

public sealed class SchedulerDialogRedesignTests
{
    private static string ShellRootDir =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Gannet.Shell"));

    private static string RepoRootDir =>
        Path.GetFullPath(Path.Combine(ShellRootDir, "..", ".."));

    private static string ReadShellFile(string relative) =>
        File.ReadAllText(Path.Combine(ShellRootDir, relative));

    [Fact]
    public void RetryMapping_AllModes()
    {
        Assert.Equal(-1, SchedulerDialog.RetryLimitFromMode("none", 5));
        Assert.Equal(0, SchedulerDialog.RetryLimitFromMode("until", 5));
        Assert.Equal(1, SchedulerDialog.RetryLimitFromMode("count", 1));
        Assert.Equal(10, SchedulerDialog.RetryLimitFromMode("count", 10));
        Assert.Equal(10, SchedulerDialog.RetryLimitFromMode("count", 99));
        Assert.Equal(1, SchedulerDialog.RetryLimitFromMode("count", 0));

        Assert.Equal(("none", 1), SchedulerDialog.RetryModeFromLimit(-1));
        Assert.Equal(("until", 1), SchedulerDialog.RetryModeFromLimit(0));
        Assert.Equal(("count", 1), SchedulerDialog.RetryModeFromLimit(1));
        Assert.Equal(("count", 10), SchedulerDialog.RetryModeFromLimit(10));
        Assert.Equal(("count", 10), SchedulerDialog.RetryModeFromLimit(99));
    }

    [Fact]
    public void Presets_ApplyExpectedFields()
    {
        var overnight = new QueueDefinition { Name = "Custom", IsPeriodic = true };
        SchedulerDialog.ApplyPreset(overnight, "overnight");
        Assert.Equal((int)ScheduleDays.EveryDay, overnight.Days);
        Assert.Equal("22:00", overnight.StartTime);
        Assert.Equal("06:00", overnight.StopTime);
        Assert.False(overnight.IsPeriodic);

        var weekdays = new QueueDefinition { Name = "Custom", StartTime = "09:00", StopTime = "17:00" };
        SchedulerDialog.ApplyPreset(weekdays, "weekdays");
        Assert.Equal((int)(ScheduleDays.Monday | ScheduleDays.Tuesday | ScheduleDays.Wednesday | ScheduleDays.Thursday | ScheduleDays.Friday), weekdays.Days);
        Assert.Equal("09:00", weekdays.StartTime);
        Assert.Equal("17:00", weekdays.StopTime);

        var weekdaysEmpty = new QueueDefinition { Name = "Custom" };
        SchedulerDialog.ApplyPreset(weekdaysEmpty, "weekdays");
        Assert.Equal("22:00", weekdaysEmpty.StartTime);
        Assert.Equal("06:00", weekdaysEmpty.StopTime);

        var everyHour = new QueueDefinition { Name = "Custom" };
        SchedulerDialog.ApplyPreset(everyHour, "everyhour");
        Assert.True(everyHour.IsPeriodic);
        Assert.Equal(60, everyHour.PeriodMinutes);
        Assert.Equal((int)ScheduleDays.EveryDay, everyHour.Days);
    }

    [Fact]
    public void Xaml_HasRedesignedControlsAndNoOk()
    {
        var xaml = ReadShellFile("SchedulerDialog.xaml");
        string[] expectedIds =
        [
            "ManualModeRadio",
            "ScheduledModeRadio",
            "StartTimeBox",
            "StopTimeBox",
            "StopAtToggle",
            "DaysPanel",
            "NextRunPreviewText",
            "OverlapWarningText",
            "AutoStartNotice",
            "MissedPolicyBox",
            "RepeatRow",
            "RetryModeBox",
            "RetryDelayBox",
            "WakeBox",
            "KeepAwakeBox",
            "MeteredBox",
            "QueueNameBox",
            "StartStopButton",
            "PauseScheduleButton",
            "SaveButton",
            "FooterCountsText"
        ];

        foreach (var id in expectedIds)
        {
            Assert.Contains(id, xaml, StringComparison.Ordinal);
        }

        Assert.Contains("Width=\"760\" Height=\"560\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("gs-ok-button", xaml, StringComparison.Ordinal);
        Assert.Contains("loc.browse", xaml, StringComparison.Ordinal);

        var enJson = File.ReadAllText(Path.Combine(RepoRootDir, "local", "en.json"));
        Assert.Contains("\"browse\": \"Browse…\"", enJson, StringComparison.Ordinal);
    }

    [Fact]
    public void Source_SaveGuardAndRuntimeActions()
    {
        var source = ReadShellFile("SchedulerDialog.xaml.cs");

        Assert.Contains("RequestClose", source, StringComparison.Ordinal);
        Assert.Contains("PromptUnsaved", source, StringComparison.Ordinal);
        Assert.Contains("Enter", source, StringComparison.Ordinal);
        Assert.Contains("ModifierKeys.Control", source, StringComparison.Ordinal);
        Assert.Contains("IsWorkingDirty", source, StringComparison.Ordinal);
    }

    [Fact]
    public void FileCategory_MapsAllStates()
    {
        Assert.Equal("active", SchedulerDialog.FileCategory(DownloadState.Running));
        Assert.Equal("active", SchedulerDialog.FileCategory(DownloadState.Probing));
        Assert.Equal("active", SchedulerDialog.FileCategory(DownloadState.Seeding));
        Assert.Equal("failed", SchedulerDialog.FileCategory(DownloadState.Error));
        Assert.Equal("failed", SchedulerDialog.FileCategory(DownloadState.Stalled));
        Assert.Equal("completed", SchedulerDialog.FileCategory(DownloadState.Completed));
        Assert.Equal("waiting", SchedulerDialog.FileCategory(DownloadState.Queued));
        Assert.Equal("waiting", SchedulerDialog.FileCategory(DownloadState.Paused));
        Assert.Equal("waiting", SchedulerDialog.FileCategory(DownloadState.Cancelled));
    }

    [Fact]
    public void MiddleEllipsis_ShortUnchangedLongKeepsEnds()
    {
        Assert.Equal("", SchedulerDialog.MiddleEllipsis(null, 42));
        Assert.Equal("", SchedulerDialog.MiddleEllipsis("", 42));
        Assert.Equal("archive.zip", SchedulerDialog.MiddleEllipsis("archive.zip", 42));

        var input = "alpha_beta_gamma_delta_epsilon_zeta_eta_theta_iota_kappa.tar";
        Assert.Equal(60, input.Length);
        var truncated = SchedulerDialog.MiddleEllipsis(input, 42);
        Assert.Equal(42, truncated.Length);
        Assert.Contains("…", truncated, StringComparison.Ordinal);
        Assert.StartsWith(input[..21], truncated, StringComparison.Ordinal);
        Assert.EndsWith(input[^20..], truncated, StringComparison.Ordinal);

        Assert.Equal("abc", SchedulerDialog.MiddleEllipsis("abcdef", 3));
    }

    [Fact]
    public void FilesXaml_HasToolbarSelectionAndEmptyState()
    {
        var xaml = ReadShellFile("SchedulerDialog.xaml");
        string[] expectedTokens =
        [
            "FilesSearchBox",
            "FilesWaitingChip",
            "FilesActiveChip",
            "FilesFailedChip",
            "FilesCompletedChip",
            "ShowCompletedToggle",
            "ClearCompletedButton",
            "SelectionMode=\"Extended\"",
            "MoveTopButton",
            "MoveBottomButton",
            "RemoveFromQueueButton",
            "FilesEmptyText"
        ];

        foreach (var token in expectedTokens)
        {
            Assert.Contains(token, xaml, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void FilesSource_FiltersAndReorderWiring()
    {
        var source = ReadShellFile("SchedulerDialog.xaml.cs");

        Assert.Contains("FileCategory(", source, StringComparison.Ordinal);
        Assert.Contains("ShowCompletedToggle", source, StringComparison.Ordinal);
        Assert.Contains("MiddleEllipsis(", source, StringComparison.Ordinal);
        Assert.Contains("ClearCompleted", source, StringComparison.Ordinal);
        Assert.True(
            source.Contains("DoDragDrop", StringComparison.Ordinal)
            || source.Contains("OnFilesDrop", StringComparison.Ordinal));
    }
}
