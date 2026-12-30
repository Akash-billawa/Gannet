using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Gannet.Shell.Tests;

public sealed class ScheduleCalendarThemeTests
{
    private static string ReadRepoFile(params string[] parts)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            var candidate = Path.Combine(new[] { d.FullName }.Concat(parts).ToArray());
            if (File.Exists(candidate)) return File.ReadAllText(candidate);
        }
        throw new FileNotFoundException("repo file not found: " + string.Join("/", parts));
    }

    private static string ResolveThemeText(string dialogXaml)
    {
        if (dialogXaml.Contains("ScheduleCalendarTheme.xaml", StringComparison.Ordinal))
        {
            return ReadRepoFile("src", "Gannet.Shell", "ScheduleCalendarTheme.xaml");
        }
        return dialogXaml;
    }

    [Theory]
    [InlineData("FileInfoDialog.xaml")]
    [InlineData("RescheduleDialog.xaml")]
    public void Dialog_ReferencesCalendarTheme_AndSetsCalendarStyle(string dialogFile)
    {
        var dialogXaml = ReadRepoFile("src", "Gannet.Shell", dialogFile);
        Assert.Contains("ScheduleDatePickerStyle", dialogXaml, StringComparison.Ordinal);

        var styleIdx = dialogXaml.IndexOf("x:Key=\"ScheduleDatePickerStyle\"", StringComparison.Ordinal);
        Assert.True(styleIdx >= 0, $"Missing ScheduleDatePickerStyle in {dialogFile}");
        var styleEnd = dialogXaml.IndexOf("</Style>", styleIdx, StringComparison.Ordinal);
        Assert.True(styleEnd > styleIdx, $"Unclosed ScheduleDatePickerStyle in {dialogFile}");
        var styleBody = dialogXaml.Substring(styleIdx, styleEnd - styleIdx);
        Assert.Contains("Property=\"CalendarStyle\"", styleBody, StringComparison.Ordinal);
        Assert.Contains("ScheduleCalendarStyle", styleBody, StringComparison.Ordinal);

        var themeText = ResolveThemeText(dialogXaml);
        if (dialogXaml.Contains("ScheduleCalendarTheme.xaml", StringComparison.Ordinal))
        {
            Assert.Contains("MergedDictionaries", dialogXaml, StringComparison.Ordinal);
            Assert.Contains("Source=\"ScheduleCalendarTheme.xaml\"", dialogXaml, StringComparison.Ordinal);
        }

        foreach (var token in new[]
        {
            "DayTitleTemplateResourceKey",
            "PART_CalendarItem",
            "PART_Root",
            "PART_PreviousButton",
            "PART_HeaderButton",
            "PART_NextButton",
            "PART_MonthView",
            "PART_YearView",
            "PART_DisabledVisual",
            "TargetType=\"CalendarItem\"",
            "TargetType=\"CalendarDayButton\"",
            "TargetType=\"CalendarButton\"",
            "DynamicResource"
        })
        {
            Assert.Contains(token, themeText, StringComparison.Ordinal);
        }

        // No hardcoded opaque hex colors in the calendar theme dictionary.
        Assert.False(
            Regex.IsMatch(themeText, "#[0-9A-Fa-f]{6,8}"),
            $"Hardcoded hex color found in calendar theme for {dialogFile}");
    }
}
