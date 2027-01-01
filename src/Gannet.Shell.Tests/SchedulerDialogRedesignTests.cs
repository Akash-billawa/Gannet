using System.Globalization;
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

        var everyHour = new QueueDefinition
        {
            Name = "Custom",
            Days = (int)ScheduleDays.Weekdays,
            StartTime = "09:00",
            StopTime = "17:00",
            IsPeriodic = false
        };
        SchedulerDialog.ApplyPreset(everyHour, "everyhour");
        Assert.True(everyHour.IsPeriodic);
        Assert.Equal(60, everyHour.PeriodMinutes);
        Assert.Equal((int)ScheduleDays.Weekdays, everyHour.Days);
        Assert.Equal("09:00", everyHour.StartTime);
        Assert.Equal("17:00", everyHour.StopTime);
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
            "QueueTitleText",
            "QueueSummaryText",
            "StopOffText",
            "FooterUnsavedText",
            "QueueOverflowMenuButton",
            "StartStopButton",
            "SaveButton",
            "FooterCountsText"
        ];

        foreach (var id in expectedIds)
        {
            Assert.Contains(id, xaml, StringComparison.Ordinal);
        }

        Assert.Contains("Width=\"880\" Height=\"620\"", xaml, StringComparison.Ordinal);
        Assert.Contains("MinWidth=\"800\" MinHeight=\"500\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("PauseScheduleButton", xaml, StringComparison.Ordinal);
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
        Assert.Contains("Key.S", source, StringComparison.Ordinal);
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
            "ClearCompletedButton",
            "SelectionMode=\"Extended\"",
            "MoveTopButton",
            "MoveBottomButton",
            "RemoveFromQueueButton",
            "FilesEmptyText",
            "loc.files-tab-tooltip",
            "Typography.NumeralAlignment=\"Tabular\""
        ];

        foreach (var token in expectedTokens)
        {
            Assert.Contains(token, xaml, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("ShowCompletedToggle", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void FilesXaml_ProgressBindingIsOneWayForReadOnlyPercent()
    {
        var xaml = ReadShellFile("SchedulerDialog.xaml");
        Assert.Contains("Value=\"{Binding Percent, Mode=OneWay}\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Value=\"{Binding Percent}\"", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void FilesSource_FiltersAndReorderWiring()
    {
        var source = ReadShellFile("SchedulerDialog.xaml.cs");

        Assert.Contains("FileCategory(", source, StringComparison.Ordinal);
        Assert.DoesNotContain("ShowCompletedToggle", source, StringComparison.Ordinal);
        Assert.Contains("MiddleEllipsis(", source, StringComparison.Ordinal);
        Assert.Contains("ClearCompleted", source, StringComparison.Ordinal);
        Assert.Contains("clear-completed-empty", source, StringComparison.Ordinal);
        Assert.Contains("r.State != DownloadState.Completed", source, StringComparison.Ordinal);
        Assert.True(
            source.Contains("DoDragDrop", StringComparison.Ordinal)
            || source.Contains("OnFilesDrop", StringComparison.Ordinal));
    }

    [Fact]
    public void InlineUnsavedPrompt_HasThreeButtonsAndBlocksContent()
    {
        var xaml = ReadShellFile("SchedulerDialog.xaml");
        string[] expectedIds =
        [
            "UnsavedPromptOverlay",
            "UnsavedPromptPanel",
            "UnsavedPromptMessage",
            "UnsavedSaveButton",
            "UnsavedDiscardButton",
            "UnsavedKeepEditingButton",
            "loc.unsaved-discard",
            "loc.unsaved-keep-editing"
        ];
        foreach (var id in expectedIds)
        {
            Assert.Contains(id, xaml, StringComparison.Ordinal);
        }

        var source = ReadShellFile("SchedulerDialog.xaml.cs");
        Assert.DoesNotContain("MessageBoxButton.YesNoCancel", source, StringComparison.Ordinal);
        var promptStart = source.IndexOf("private UnsavedChoice PromptUnsaved()", StringComparison.Ordinal);
        Assert.True(promptStart >= 0);
        var promptEnd = source.IndexOf("private static QueueDefinition NormalizeForCompare", promptStart, StringComparison.Ordinal);
        Assert.True(promptEnd > promptStart);
        var promptRegion = source.Substring(promptStart, promptEnd - promptStart);
        Assert.Contains("UnsavedPromptOverlay", promptRegion, StringComparison.Ordinal);
        Assert.Contains("PushFrame", promptRegion, StringComparison.Ordinal);
        Assert.DoesNotContain("UnsavedChangesDialog", promptRegion, StringComparison.Ordinal);
        Assert.DoesNotContain("MessageBox.Show", promptRegion, StringComparison.Ordinal);
    }

    [Fact]
    public void DayChips_LocalizedAbbreviatedOrderedByFirstDay()
    {
        var source = ReadShellFile("SchedulerDialog.xaml.cs");
        var start = source.IndexOf("internal static IReadOnlyList<(DayOfWeek Day, ScheduleDays Mask)> OrderedDaysForCulture", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var end = source.IndexOf("private static void PopulateTimeCombo", start, StringComparison.Ordinal);
        Assert.True(end > start);
        var region = source.Substring(start, end - start);
        Assert.Contains("OrderedDaysForCulture", region, StringComparison.Ordinal);
        Assert.Contains("FirstDayOfWeek", region, StringComparison.Ordinal);
        Assert.Contains("GetAbbreviatedDayName", region, StringComparison.Ordinal);
        Assert.DoesNotContain("[..2]", region, StringComparison.Ordinal);
    }

    [Fact]
    public void Xaml_HasNoLiteralFontSize()
    {
        var xaml = ReadShellFile("SchedulerDialog.xaml");
        Assert.DoesNotContain("FontSize=\"", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void Summary_ManualWeekdaysPausedNoStop()
    {
        var en = CultureInfo.GetCultureInfo("en-US");
        var tz = TimeZoneInfo.Utc;
        var now = new DateTimeOffset(2026, 12, 14, 1, 0, 0, TimeSpan.Zero);

        var manual = SchedulerDialog.BuildScheduleSummary(
            scheduled: false, ScheduleDays.EveryDay, null, null, "start", paused: false,
            isPeriodic: false, periodMinutes: 60, now, tz, en);
        Assert.Contains("You start this queue yourself", manual, StringComparison.Ordinal);

        var weekdays = SchedulerDialog.BuildScheduleSummary(
            scheduled: true, ScheduleDays.Weekdays, new TimeOnly(22, 0), new TimeOnly(6, 0), "start", paused: false,
            isPeriodic: false, periodMinutes: 60, now, tz, en);
        Assert.Contains("Runs Weekdays at 10:00 PM, stops the next day at 6:00 AM", weekdays, StringComparison.Ordinal);
        Assert.Contains("Next run: Mon 14 Dec, 10:00 PM (in 21 hr)", weekdays, StringComparison.Ordinal);
        Assert.Contains("starts when Gannet opens", weekdays, StringComparison.Ordinal);

        var paused = SchedulerDialog.BuildScheduleSummary(
            scheduled: true, ScheduleDays.Weekdays, new TimeOnly(22, 0), new TimeOnly(6, 0), "start", paused: true,
            isPeriodic: false, periodMinutes: 60, now, tz, en);
        Assert.Contains("Schedule paused.", paused, StringComparison.Ordinal);
        Assert.DoesNotContain("Next run:", paused, StringComparison.Ordinal);

        var noStopSkip = SchedulerDialog.BuildScheduleSummary(
            scheduled: true, ScheduleDays.Weekdays, new TimeOnly(22, 0), null, "skip", paused: false,
            isPeriodic: false, periodMinutes: 60, now, tz, en);
        Assert.Contains("runs until finished", noStopSkip, StringComparison.Ordinal);
        Assert.Contains("skipped until the next run", noStopSkip, StringComparison.Ordinal);

        var periodic = SchedulerDialog.BuildScheduleSummary(
            scheduled: true, ScheduleDays.EveryDay, new TimeOnly(22, 0), new TimeOnly(6, 0), "start", paused: false,
            isPeriodic: true, periodMinutes: 60, now, tz, en);
        Assert.Contains("checks again every 60 minutes", periodic, StringComparison.Ordinal);

        var source = ReadShellFile("SchedulerDialog.xaml.cs");
        Assert.DoesNotContain("while the window is open", source, StringComparison.Ordinal);
    }

    [Fact]
    public void PresetMatching_AndDayOrder()
    {
        Assert.Equal("overnight", SchedulerDialog.MatchPresetName(
            ScheduleDays.EveryDay, new TimeOnly(22, 0), new TimeOnly(6, 0), isPeriodic: false, 60));
        Assert.Equal("weekdays", SchedulerDialog.MatchPresetName(
            ScheduleDays.Weekdays, new TimeOnly(9, 0), new TimeOnly(17, 0), isPeriodic: false, 60));
        Assert.Equal("weekends", SchedulerDialog.MatchPresetName(
            ScheduleDays.Weekends, new TimeOnly(10, 0), new TimeOnly(18, 0), isPeriodic: false, 60));
        Assert.Equal("everyhour", SchedulerDialog.MatchPresetName(
            ScheduleDays.EveryDay, new TimeOnly(8, 0), null, isPeriodic: true, 60));
        Assert.Null(SchedulerDialog.MatchPresetName(
            ScheduleDays.EveryDay, new TimeOnly(22, 0), new TimeOnly(5, 0), isPeriodic: false, 60));
        Assert.Null(SchedulerDialog.MatchPresetName(
            ScheduleDays.EveryDay, new TimeOnly(8, 0), null, isPeriodic: true, 30));
        Assert.Null(SchedulerDialog.MatchPresetName(
            ScheduleDays.Monday | ScheduleDays.Wednesday, new TimeOnly(22, 0), new TimeOnly(6, 0), isPeriodic: false, 60));

        var usDays = SchedulerDialog.OrderedDaysForCulture(CultureInfo.GetCultureInfo("en-US"));
        Assert.Equal(7, usDays.Count);
        Assert.Equal(DayOfWeek.Sunday, usDays[0].Day);

        var deDays = SchedulerDialog.OrderedDaysForCulture(CultureInfo.GetCultureInfo("de-DE"));
        Assert.Equal(7, deDays.Count);
        Assert.Equal(DayOfWeek.Monday, deDays[0].Day);
    }

    [Fact]
    public void ManualMode_HidesPauseAndWake()
    {
        var xaml = ReadShellFile("SchedulerDialog.xaml");
        Assert.Contains("WakeRow", xaml, StringComparison.Ordinal);

        var source = ReadShellFile("SchedulerDialog.xaml.cs");
        var start = source.IndexOf("private void RefreshRuntimeButtons()", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var end = source.IndexOf("private bool ApplyPaneToWorking()", start, StringComparison.Ordinal);
        Assert.True(end > start);
        var region = source.Substring(start, end - start);
        Assert.Contains("PauseScheduleMenuItem.Visibility", region, StringComparison.Ordinal);
        Assert.Contains("TryParseTimeValue(def.StartTime", region, StringComparison.Ordinal);
        Assert.DoesNotContain("ManualModeRadio.IsChecked", region, StringComparison.Ordinal);
    }

    [Fact]
    public void RepeatLabelHeaderUnsavedAndStartNow_SourceContracts()
    {
        var xaml = ReadShellFile("SchedulerDialog.xaml");
        Assert.Contains("HeaderUnsavedText", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("repeat-checkbox-format", xaml, StringComparison.Ordinal);

        var source = ReadShellFile("SchedulerDialog.xaml.cs");
        Assert.Contains("repeat-checkbox-format", source, StringComparison.Ordinal);
        Assert.Contains("UpdateRepeatLabel", source, StringComparison.Ordinal);

        var startStopIdx = source.IndexOf("private void OnStartStop(", StringComparison.Ordinal);
        Assert.True(startStopIdx >= 0);
        var pauseIdx = source.IndexOf("private void OnPauseSchedule(", startStopIdx, StringComparison.Ordinal);
        Assert.True(pauseIdx > startStopIdx);
        var startStopRegion = source.Substring(startStopIdx, pauseIdx - startStopIdx);
        Assert.Contains("PromptUnsaved", startStopRegion, StringComparison.Ordinal);
    }

    [Fact]
    public void PrefillAndTouched()
    {
        var source = ReadShellFile("SchedulerDialog.xaml.cs");
        Assert.Contains("new TimeOnly(22, 0)", source, StringComparison.Ordinal);
        Assert.Contains("_startTimeTouched", source, StringComparison.Ordinal);
    }

    [Fact]
    public void NoManualDuplication()
    {
        var source = ReadShellFile("SchedulerDialog.xaml.cs");
        Assert.DoesNotContain("chip-manual", source, StringComparison.Ordinal);
        var xaml = ReadShellFile("SchedulerDialog.xaml");
        Assert.DoesNotContain("QueueChipBorder", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void PrefillSelectsMatchingItem()
    {
        var source = ReadShellFile("SchedulerDialog.xaml.cs");
        Assert.Contains("SetTimeComboText(StartTimeBox, FormatTimeValue(new TimeOnly(22, 0)))", source, StringComparison.Ordinal);
        Assert.Contains("box.SelectedItem = match", source, StringComparison.Ordinal);
    }

    [Fact]
    public void ManualChipHiddenDetailSingle()
    {
        var source = ReadShellFile("SchedulerDialog.xaml.cs");
        var start = source.IndexOf("internal static string FormatRailLabel(", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var end = source.IndexOf("internal static string FormatRailToolTip(", start, StringComparison.Ordinal);
        Assert.True(end > start);
        var region = source.Substring(start, end - start);
        Assert.Contains("Strings.GetOr(\"manual\"", region, StringComparison.Ordinal);
        Assert.DoesNotContain("\\u2192", region, StringComparison.Ordinal);
        Assert.Contains("chipText = \"\"", source, StringComparison.Ordinal);

        var xaml = ReadShellFile("SchedulerDialog.xaml");
        Assert.Contains("UnsavedDotVisibility", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void QueueSwitch_ComparesPaneAgainstLoadedItem()
    {
        var source = ReadShellFile("SchedulerDialog.xaml.cs");
        Assert.Contains("TryReadPaneFor", source, StringComparison.Ordinal);

        var differsStart = source.IndexOf("private bool PaneDiffersFromWorking()", StringComparison.Ordinal);
        Assert.True(differsStart >= 0);
        var differsEnd = source.IndexOf("private bool HasUnsavedChanges()", differsStart, StringComparison.Ordinal);
        Assert.True(differsEnd > differsStart);
        var differsRegion = source.Substring(differsStart, differsEnd - differsStart);
        Assert.Contains("_loadedItem ?? Selected", differsRegion, StringComparison.Ordinal);

        var applyStart = source.IndexOf("private bool ApplyPaneToWorking()", StringComparison.Ordinal);
        Assert.True(applyStart >= 0);
        var applyEnd = source.IndexOf("private static string SelectedComboTag", applyStart, StringComparison.Ordinal);
        Assert.True(applyEnd > applyStart);
        var applyRegion = source.Substring(applyStart, applyEnd - applyStart);
        Assert.Contains("_loadedItem ?? Selected", applyRegion, StringComparison.Ordinal);

        var promptStart = source.IndexOf("private UnsavedChoice PromptUnsaved()", StringComparison.Ordinal);
        Assert.True(promptStart >= 0);
        var promptEnd = source.IndexOf("private void CompleteUnsavedPrompt", promptStart, StringComparison.Ordinal);
        Assert.True(promptEnd > promptStart);
        var promptRegion = source.Substring(promptStart, promptEnd - promptStart);
        Assert.Contains("_loadedItem ?? Selected", promptRegion, StringComparison.Ordinal);
    }

    [Fact]
    public void ComboTextForegroundExplicit()
    {
        var xaml = ReadShellFile("SchedulerDialog.xaml");
        var startTimeIndex = xaml.IndexOf("x:Name=\"StartTimeBox\"", StringComparison.Ordinal);
        Assert.True(startTimeIndex >= 0);
        var stopTimeIndex = xaml.IndexOf("x:Name=\"StopTimeBox\"", startTimeIndex, StringComparison.Ordinal);
        Assert.True(stopTimeIndex > startTimeIndex);
        var startSection = xaml.Substring(startTimeIndex, stopTimeIndex - startTimeIndex);
        Assert.Contains("Foreground=\"{DynamicResource TextPrimaryBrush}\"", startSection, StringComparison.Ordinal);
        Assert.Contains("CaretBrush", startSection, StringComparison.Ordinal);
        Assert.Contains("CaretBrush", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void TimeComboDisplay_SelectsItemWithoutResettingText()
    {
        var source = ReadShellFile("SchedulerDialog.xaml.cs");
        var start = source.IndexOf("private static void SetTimeComboText(ComboBox box, string text)", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var end = source.IndexOf("private static string FormatTimeValue", start, StringComparison.Ordinal);
        Assert.True(end > start);
        var region = source.Substring(start, end - start);

        var selectedMatchIndex = region.IndexOf("SelectedItem = match", StringComparison.Ordinal);
        Assert.True(selectedMatchIndex >= 0);
        var firstTextIndex = region.IndexOf("box.Text", StringComparison.Ordinal);
        Assert.True(firstTextIndex >= 0 && firstTextIndex < selectedMatchIndex);
        var textAfterSelectIndex = region.IndexOf("box.Text", selectedMatchIndex, StringComparison.Ordinal);
        Assert.Equal(-1, textAfterSelectIndex);
    }

    [Fact]
    public void TimeCombosHaveExplicitFontAndForeground()
    {
        var xaml = ReadShellFile("SchedulerDialog.xaml");
        var startTimeIndex = xaml.IndexOf("x:Name=\"StartTimeBox\"", StringComparison.Ordinal);
        Assert.True(startTimeIndex >= 0);
        var stopTimeIndex = xaml.IndexOf("x:Name=\"StopTimeBox\"", startTimeIndex, StringComparison.Ordinal);
        Assert.True(stopTimeIndex > startTimeIndex);
        var startSection = xaml.Substring(startTimeIndex, stopTimeIndex - startTimeIndex);
        Assert.Contains("UiFontFamily", startSection, StringComparison.Ordinal);
        Assert.Contains("Foreground=\"{DynamicResource TextPrimaryBrush}\"", startSection, StringComparison.Ordinal);

        const string token = "FontFamily=\"{DynamicResource UiFontFamily}\"";
        var firstFont = xaml.IndexOf(token, StringComparison.Ordinal);
        Assert.True(firstFont >= 0);
        var secondFont = xaml.IndexOf(token, firstFont + token.Length, StringComparison.Ordinal);
        Assert.True(secondFont > firstFont);
    }

    [Fact]
    public void ObsidianComboTemplate_HasEditableTextPart()
    {
        var xaml = ReadShellFile("Themes/Obsidian.xaml");
        Assert.Contains("PART_EditableTextBox", xaml, StringComparison.Ordinal);
        Assert.Contains("Property=\"IsEditable\"", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryHour_NotGatedByMainQueue()
    {
        var source = ReadShellFile("SchedulerDialog.xaml.cs");
        var start = source.IndexOf("private void UpdateRepeatVisibility()", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var end = source.IndexOf("private void UpdateRetryCountVisibility()", start, StringComparison.Ordinal);
        Assert.True(end > start);
        var region = source.Substring(start, end - start);

        Assert.DoesNotContain("IsMainQueue", region, StringComparison.Ordinal);
        Assert.DoesNotContain("every-hour-main-unavailable", source, StringComparison.Ordinal);

        var mainWindow = ReadShellFile("MainWindow.xaml.cs");
        Assert.DoesNotContain("def.IsPeriodic = def.IsPeriodic && QueueNames.IsSyncQueue", mainWindow, StringComparison.Ordinal);
    }

    [Fact]
    public void FilesColumnsAndSummaryLayout_Contracts()
    {
        var xaml = ReadShellFile("SchedulerDialog.xaml");

        Assert.Contains("{Binding EtaText}", xaml, StringComparison.Ordinal);

        var sizeBindingIdx = xaml.IndexOf("{Binding SizeText}", StringComparison.Ordinal);
        Assert.True(sizeBindingIdx >= 0);
        var sizeEndIdx = xaml.IndexOf("/>", sizeBindingIdx, StringComparison.Ordinal);
        Assert.True(sizeEndIdx > sizeBindingIdx);
        var sizeRegion = xaml.Substring(Math.Max(0, sizeBindingIdx - 32), sizeEndIdx - Math.Max(0, sizeBindingIdx - 32) + 2);
        Assert.Contains("HorizontalAlignment=\"Right\"", sizeRegion, StringComparison.Ordinal);

        var schedulePaneIdx = xaml.IndexOf("x:Name=\"SchedulePane\"", StringComparison.Ordinal);
        var queueSummaryIdx = xaml.IndexOf("x:Name=\"QueueSummaryText\"", StringComparison.Ordinal);
        Assert.True(schedulePaneIdx >= 0);
        Assert.True(queueSummaryIdx > schedulePaneIdx);

        var source = ReadShellFile("SchedulerDialog.xaml.cs");

        var statusStart = source.IndexOf("public string Status", StringComparison.Ordinal);
        Assert.True(statusStart >= 0);
        var statusEnd = source.IndexOf("public string SizeText", statusStart, StringComparison.Ordinal);
        Assert.True(statusEnd > statusStart);
        var statusRegion = source.Substring(statusStart, statusEnd - statusStart);
        Assert.Contains("filter-waiting", statusRegion, StringComparison.Ordinal);

        var refreshStart = source.IndexOf("private void RefreshFiles()", StringComparison.Ordinal);
        Assert.True(refreshStart >= 0);
        var refreshEnd = source.IndexOf("private void RestoreFilesSelection", refreshStart, StringComparison.Ordinal);
        Assert.True(refreshEnd > refreshStart);
        var refreshRegion = source.Substring(refreshStart, refreshEnd - refreshStart);
        Assert.Contains("Columns[6]", refreshRegion, StringComparison.Ordinal);
        Assert.Contains("Columns[7]", refreshRegion, StringComparison.Ordinal);
    }

    [Fact]
    public void PeriodValidation_RangeAndCheckboxContract()
    {
        var source = ReadShellFile("SchedulerDialog.xaml.cs");

        var valStart = source.IndexOf("private Dictionary<string, string> CollectValidationErrors()", StringComparison.Ordinal);
        Assert.True(valStart >= 0);
        var valEnd = source.IndexOf("private bool RefreshValidation()", valStart, StringComparison.Ordinal);
        Assert.True(valEnd > valStart);
        var valRegion = source.Substring(valStart, valEnd - valStart);

        Assert.Contains("period < 5", valRegion, StringComparison.Ordinal);
        Assert.Contains("period > 1440", valRegion, StringComparison.Ordinal);
        Assert.Contains("validation-interval-minimum", valRegion, StringComparison.Ordinal);
        Assert.Contains("validation-period-range", valRegion, StringComparison.Ordinal);
        Assert.DoesNotContain("period < 1", valRegion, StringComparison.Ordinal);
        Assert.DoesNotContain("between 1 and 1440", valRegion, StringComparison.Ordinal);

        var readStart = source.IndexOf("private bool TryReadPaneFor(", StringComparison.Ordinal);
        Assert.True(readStart >= 0);
        var readEnd = source.IndexOf("private Dictionary<string, string> CollectValidationErrors()", readStart, StringComparison.Ordinal);
        Assert.True(readEnd > readStart);
        var readRegion = source.Substring(readStart, readEnd - readStart);
        Assert.Contains("values.IsPeriodic = RepeatRow.Visibility == Visibility.Visible && RepeatBox.IsChecked == true;", readRegion, StringComparison.Ordinal);
    }

    [Fact]
    public void RailDetail_OneLineUsesDetailToolTip()
    {
        var xaml = ReadShellFile("SchedulerDialog.xaml");
        var detailIdx = xaml.IndexOf("Text=\"{Binding DetailText}\"", StringComparison.Ordinal);
        Assert.True(detailIdx >= 0);
        var detailEnd = xaml.IndexOf("/>", detailIdx, StringComparison.Ordinal);
        Assert.True(detailEnd > detailIdx);
        var detailBlock = xaml.Substring(detailIdx, detailEnd - detailIdx + 2);
        Assert.Contains("TextWrapping=\"NoWrap\"", detailBlock, StringComparison.Ordinal);
        Assert.Contains("TextTrimming=\"CharacterEllipsis\"", detailBlock, StringComparison.Ordinal);
        Assert.Contains("ToolTip=\"{Binding DetailToolTip}\"", detailBlock, StringComparison.Ordinal);
        Assert.Contains("<Setter Property=\"Height\" Value=\"46\" />", xaml, StringComparison.Ordinal);

        var source = ReadShellFile("SchedulerDialog.xaml.cs");
        var start = source.IndexOf("internal static string FormatRailLabel(", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var end = source.IndexOf("internal static string FormatRailToolTip(", start, StringComparison.Ordinal);
        Assert.True(end > start);
        var region = source.Substring(start, end - start);
        Assert.Contains("rail-repeat-hourly", region, StringComparison.Ordinal);
        Assert.Contains("rail-repeat-format", region, StringComparison.Ordinal);
        Assert.DoesNotContain("TextTrimming", region, StringComparison.Ordinal);

        Assert.Contains("internal static string FormatRailToolTip(", source, StringComparison.Ordinal);
        Assert.Contains("private string BuildDetailToolTip(QueueDefinition def)", source, StringComparison.Ordinal);
    }

    [Fact]
    public void HumanSize_FormatsPerSpec()
    {
        Assert.Equal("1.00 TB", DownloadRow.HumanSize(1099511627776));
        Assert.Equal("1.0 GB", DownloadRow.HumanSize(1073741824));
        Assert.Equal("1.0 MB", DownloadRow.HumanSize(1048576));
        Assert.Equal("4.8 MB", DownloadRow.HumanSize(5000000));
        Assert.Equal("931.3 GB", DownloadRow.HumanSize(999999999999));
        Assert.Equal("1.0 KB", DownloadRow.HumanSize(1024));
        Assert.Equal("512 B", DownloadRow.HumanSize(512));
    }

    [Fact]
    public void SummaryLine_ManualAndScheduled()
    {
        var en = CultureInfo.GetCultureInfo("en-US");
        var tz = TimeZoneInfo.Utc;
        var now = new DateTimeOffset(2026, 12, 14, 1, 0, 0, TimeSpan.Zero);

        var manual = new QueueDefinition { Name = "Custom", StartTime = "" };
        Assert.Equal("Manual", SchedulerDialog.BuildSummaryLine(manual, now, tz, en));

        var weeknights = new QueueDefinition
        {
            Name = "Weeknights",
            Days = 31,
            StartTime = "22:00",
            StopTime = "06:00",
            MissedPolicy = "start"
        };
        var line = SchedulerDialog.BuildSummaryLine(weeknights, now, tz, en);
        Assert.StartsWith("Weekdays \u00b7 10:00 PM", line, StringComparison.Ordinal);
        Assert.Contains("Next run Mon 10:00 PM", line, StringComparison.Ordinal);

        weeknights.SchedulePaused = true;
        var pausedLine = SchedulerDialog.BuildSummaryLine(weeknights, now, tz, en);
        Assert.Contains("Schedule paused", pausedLine, StringComparison.Ordinal);
        Assert.DoesNotContain("Next run", pausedLine, StringComparison.Ordinal);
    }

    [Fact]
    public void DiskWarning_NeededVsFree()
    {
        var warn = SchedulerDialog.BuildDiskSpaceWarning(2L << 40, 120L << 30, "C:");
        Assert.NotNull(warn);
        Assert.Contains("C:", warn, StringComparison.Ordinal);
        Assert.Contains("TB", warn, StringComparison.Ordinal);
        Assert.Contains("more", warn, StringComparison.Ordinal);
        Assert.DoesNotContain("::", warn, StringComparison.Ordinal);
        Assert.EndsWith("C:", warn, StringComparison.Ordinal);
        Assert.DoesNotContain("unknown", warn, StringComparison.OrdinalIgnoreCase);

        var withTwoUnknown = SchedulerDialog.BuildDiskSpaceWarning(100, 50, "C:", 2);
        Assert.NotNull(withTwoUnknown);
        Assert.Contains("plus 2 files of unknown size", withTwoUnknown, StringComparison.Ordinal);

        var withOneUnknown = SchedulerDialog.BuildDiskSpaceWarning(100, 50, "C:", 1);
        Assert.NotNull(withOneUnknown);
        Assert.Contains("plus 1 file of unknown size", withOneUnknown, StringComparison.Ordinal);

        Assert.Null(SchedulerDialog.BuildDiskSpaceWarning(100, 200, "C:"));
        Assert.Null(SchedulerDialog.BuildDiskSpaceWarning(200, null, "C:"));
    }

    [Fact]
    public void DiskWarning_NeverContainsDoubleColon()
    {
        foreach (var drive in new[] { "C:", "D:", "C:\\", "", "NAS:" })
        {
            foreach (var unknown in new[] { 0, 1, 2 })
            {
                var warn = SchedulerDialog.BuildDiskSpaceWarning(2L << 40, 120L << 30, drive, unknown);
                Assert.NotNull(warn);
                Assert.DoesNotContain("::", warn, StringComparison.Ordinal);
                if (unknown == 0)
                {
                    Assert.EndsWith(drive, warn, StringComparison.Ordinal);
                }
            }
        }
    }

    [Fact]
    public void SummaryLineAndDiskWarning_SourceContracts()
    {
        var xaml = ReadShellFile("SchedulerDialog.xaml");
        Assert.Contains("QueueSummaryLine", xaml, StringComparison.Ordinal);
        Assert.Contains("DiskSpaceWarningText", xaml, StringComparison.Ordinal);

        var source = ReadShellFile("SchedulerDialog.xaml.cs");
        Assert.Contains("BuildSummaryLine", source, StringComparison.Ordinal);
        Assert.Contains("BuildDiskSpaceWarning", source, StringComparison.Ordinal);
    }

    [Fact]
    public void ScheduleLabels_ShareOneCore()
    {
        var en = CultureInfo.GetCultureInfo("en-US");
        var tz = TimeZoneInfo.Utc;
        var now = new DateTimeOffset(2026, 12, 14, 1, 0, 0, TimeSpan.Zero);

        var cases = new (
            bool Scheduled,
            ScheduleDays Days,
            TimeOnly? Start,
            TimeOnly? Stop,
            string MissedPolicy,
            bool Paused,
            bool IsPeriodic,
            int PeriodMinutes,
            string ExpectedDays)[]
        {
            (false, ScheduleDays.EveryDay, null, null, "start", false, false, 60, ""),
            (true, ScheduleDays.Weekdays, new TimeOnly(22, 0), null, "skip", false, false, 60, "Weekdays"),
            (true, ScheduleDays.Weekdays, new TimeOnly(22, 0), new TimeOnly(6, 0), "start", false, false, 60, "Weekdays"),
            (true, ScheduleDays.Weekdays, new TimeOnly(9, 0), null, "start", false, true, 60, "Weekdays"),
            (true, ScheduleDays.Weekdays, new TimeOnly(9, 0), new TimeOnly(17, 0), "start", false, true, 30, "Weekdays"),
            (true, ScheduleDays.EveryDay, new TimeOnly(8, 0), null, "start", false, true, 60, "Every day"),
            (true, ScheduleDays.Monday | ScheduleDays.Wednesday, new TimeOnly(22, 0), new TimeOnly(6, 0), "start", false, false, 60, "2 days"),
            (true, ScheduleDays.Weekdays, new TimeOnly(22, 0), new TimeOnly(6, 0), "start", true, false, 60, "Weekdays")
        };

        foreach (var c in cases)
        {
            var parts = SchedulerDialog.DescribeSchedule(
                c.Scheduled, c.Days, c.Start, c.Stop, c.MissedPolicy, c.Paused, c.IsPeriodic, c.PeriodMinutes, now, tz);

            var rail = SchedulerDialog.FormatRailLabel(parts, en);
            var summary = SchedulerDialog.FormatSummaryLine(parts, en);
            var full = SchedulerDialog.FormatFullSentence(parts, en);
            var supplement = SchedulerDialog.FormatSupplement(parts, en);

            if (c.IsPeriodic && c.Start.HasValue)
            {
                Assert.DoesNotContain(c.Start.Value.ToString("t", en), rail, StringComparison.Ordinal);
            }
            else if (!c.IsPeriodic && c.Start.HasValue)
            {
                Assert.Contains(c.Start.Value.ToString("t", en), rail, StringComparison.Ordinal);
            }

            if (!c.Scheduled || !c.Start.HasValue)
            {
                Assert.Equal("Manual", rail);
                Assert.Equal("Manual", summary);
                Assert.Contains("You start this queue yourself", full, StringComparison.Ordinal);
                Assert.Equal("", supplement);
                continue;
            }

            Assert.Contains(c.ExpectedDays, rail, StringComparison.Ordinal);
            Assert.Contains(c.ExpectedDays, summary, StringComparison.Ordinal);
            Assert.Contains(c.ExpectedDays, full, StringComparison.Ordinal);
            Assert.DoesNotContain("\u2192", rail, StringComparison.Ordinal);

            if (c.IsPeriodic)
            {
                var expectedRailRepeat = c.PeriodMinutes == 60 ? "hourly" : $"every {c.PeriodMinutes} min";
                var expectedSummaryRepeat = c.PeriodMinutes == 60 ? "repeats hourly" : $"repeats every {c.PeriodMinutes} min";
                Assert.Contains(expectedRailRepeat, rail, StringComparison.Ordinal);
                Assert.Contains(expectedSummaryRepeat, summary, StringComparison.Ordinal);
                Assert.Contains("checks again every", full, StringComparison.Ordinal);
                Assert.Contains("checks again every", supplement, StringComparison.Ordinal);
            }
            else if (!c.Paused)
            {
                var expectedMissed = c.MissedPolicy == "skip"
                    ? "skipped until the next run"
                    : "starts when Gannet opens";
                Assert.Contains(expectedMissed, supplement, StringComparison.Ordinal);
            }
            else
            {
                Assert.Equal("", supplement);
            }

            if (c.Stop.HasValue)
            {
                Assert.Contains("\u2192", summary, StringComparison.Ordinal);
                Assert.Contains(c.Stop.Value.ToString("t", en), summary, StringComparison.Ordinal);
                Assert.Contains(c.Stop.Value.ToString("t", en), full, StringComparison.Ordinal);
            }

            if (c.Paused)
            {
                Assert.Contains("Schedule paused", summary, StringComparison.Ordinal);
                Assert.Contains("Schedule paused.", full, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void ToastStrip_ReservedBetweenBodyAndFooter()
    {
        var xaml = ReadShellFile("SchedulerDialog.xaml");
        Assert.Contains("<RowDefinition Height=\"34\" />", xaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"ToastBorder\" Grid.Row=\"2\"", xaml, StringComparison.Ordinal);
        Assert.Contains("<Border Grid.Row=\"3\" Background=\"{DynamicResource ModalFooterBrush}\"", xaml, StringComparison.Ordinal);

        var listBoxCloseIdx = xaml.IndexOf("</ListBox>", StringComparison.Ordinal);
        var toastIdx = xaml.IndexOf("x:Name=\"ToastBorder\"", StringComparison.Ordinal);
        var footerCommentIdx = xaml.IndexOf("<!-- Actions Footer -->", StringComparison.Ordinal);
        Assert.True(listBoxCloseIdx >= 0);
        Assert.True(toastIdx > listBoxCloseIdx);
        Assert.True(footerCommentIdx > toastIdx);

        var toastTextStart = xaml.IndexOf("x:Name=\"ToastText\"", StringComparison.Ordinal);
        Assert.True(toastTextStart >= 0);
        var toastTextEnd = xaml.IndexOf("/>", toastTextStart, StringComparison.Ordinal);
        Assert.True(toastTextEnd > toastTextStart);
        var toastTextElement = xaml.Substring(toastTextStart, toastTextEnd - toastTextStart);
        Assert.Contains("TextWrapping=\"NoWrap\"", toastTextElement, StringComparison.Ordinal);
        Assert.Contains("TextTrimming=\"CharacterEllipsis\"", toastTextElement, StringComparison.Ordinal);
    }

    [Fact]
    public void RailLabel_ShortForms()
    {
        var inv = CultureInfo.InvariantCulture;
        var tz = TimeZoneInfo.Utc;
        var now = new DateTimeOffset(2026, 12, 14, 1, 0, 0, TimeSpan.Zero);

        var weekdaysHourly = SchedulerDialog.DescribeSchedule(
            scheduled: true, ScheduleDays.Weekdays, new TimeOnly(22, 0), null, "start", paused: false,
            isPeriodic: true, periodMinutes: 60, now, tz);
        Assert.Equal("Weekdays \u00b7 hourly", SchedulerDialog.FormatRailLabel(weekdaysHourly, inv));

        var everyDayMorning = SchedulerDialog.DescribeSchedule(
            scheduled: true, ScheduleDays.EveryDay, new TimeOnly(9, 0), null, "start", paused: false,
            isPeriodic: false, periodMinutes: 60, now, tz);
        Assert.Equal("Every day \u00b7 09:00", SchedulerDialog.FormatRailLabel(everyDayMorning, inv));

        var manual = SchedulerDialog.DescribeSchedule(
            scheduled: false, ScheduleDays.EveryDay, null, null, "start", paused: false,
            isPeriodic: false, periodMinutes: 60, now, tz);
        Assert.Equal("Manual", SchedulerDialog.FormatRailLabel(manual, inv));
    }
}
