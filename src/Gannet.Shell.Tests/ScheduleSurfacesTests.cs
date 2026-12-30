using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls.Primitives;
using Xunit;

namespace Gannet.Shell.Tests;

public sealed class ScheduleSurfaceTextTests
{
    private static DirectoryInfo FindRepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            if (File.Exists(Path.Combine(d.FullName, "Gannet.sln")))
                return d;
        }
        throw new DirectoryNotFoundException("Could not find repository root containing Gannet.sln.");
    }

    private static string ReadRepoFile(params string[] parts)
    {
        var root = FindRepoRoot();
        var path = Path.Combine(new[] { root.FullName }.Concat(parts).ToArray());
        if (!File.Exists(path))
            throw new FileNotFoundException("repo file not found: " + string.Join("/", parts));
        return File.ReadAllText(path);
    }

    [Fact]
    public void StartsText_UsesEtaStartsFormatAndLocalTime()
    {
        if (!Strings.IsReady) Strings.Initialize("en");

        var utc = DateTime.SpecifyKind(new DateTime(2027, 3, 5, 21, 15, 0), DateTimeKind.Utc);
        var local = utc.ToLocalTime();
        var expected = Strings.Format(
            "eta-starts-format",
            CultureInfo.CurrentCulture.DateTimeFormat.GetAbbreviatedDayName(local.DayOfWeek),
            local.ToString("t", CultureInfo.CurrentCulture));

        var actual = ScheduleTimeFormat.StartsText(utc);
        Assert.Equal(expected, actual);
        Assert.DoesNotContain("{0}", actual, StringComparison.Ordinal);
        Assert.DoesNotContain("{1}", actual, StringComparison.Ordinal);
    }

    [Fact]
    public void Locale_ScheduleChangeAndRemoveKeys()
    {
        foreach (var locale in new[] { "en.json", "de.json", "es.json", "fr.json", "ru.json" })
        {
            var json = ReadRepoFile("local", locale);
            using var doc = JsonDocument.Parse(json);
            var obj = doc.RootElement;

            foreach (var key in new[] { "schedule-change", "schedule-change-title", "schedule-remove" })
            {
                Assert.True(obj.TryGetProperty(key, out var val), $"Missing locale key '{key}' in {locale}");
                Assert.Equal(JsonValueKind.String, val.ValueKind);
                Assert.False(string.IsNullOrWhiteSpace(val.GetString()), $"Empty locale key '{key}' in {locale}");
            }

            var changeValue = obj.GetProperty("schedule-change").GetString()!;
            Assert.EndsWith("\u2026", changeValue, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void SourceContracts_RescheduleDialogShell()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "RescheduleDialog.xaml");
        Assert.Contains("x:Class=\"Gannet.Shell.RescheduleDialog\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Style=\"{StaticResource DialogWindowStyle}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("WindowStartupLocation=\"CenterOwner\"", xaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"DateBox\"", xaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"TimeBox\"", xaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"SaveButton\"", xaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"ErrorText\"", xaml, StringComparison.Ordinal);
        Assert.Contains("loc.schedule-change-title", xaml, StringComparison.Ordinal);
        Assert.Contains("loc.gs-save-schedule", xaml, StringComparison.Ordinal);

        var models = ReadRepoFile("src", "Gannet.Shell", "DownloadModels.cs");
        Assert.Contains("public static string StartsText(DateTime utc)", models, StringComparison.Ordinal);
    }
}

[Collection("WpfApplication")]
public sealed class RescheduleDialogTests
{
    private readonly WpfApplicationFixture _wpf;

    public RescheduleDialogTests(WpfApplicationFixture wpf)
    {
        _wpf = wpf;
    }

    [Fact]
    public void PreFillsFromRowSchedule()
    {
        _wpf.Run(() =>
        {
            if (!Strings.IsReady) Strings.Initialize("en");
            RescheduleDialog? dlg = null;
            try
            {
                var raw = DateTime.SpecifyKind(DateTime.UtcNow.AddHours(5), DateTimeKind.Utc);
                var utc = new DateTime(raw.Year, raw.Month, raw.Day, raw.Hour, raw.Minute, 0, DateTimeKind.Utc);
                var row = new DownloadRow
                {
                    Url = "http://127.0.0.1:9/x.bin",
                    TargetPath = @"C:\tmp\x.bin",
                    State = DownloadState.Queued
                };
                row.ScheduledStartUtc = utc;

                dlg = new RescheduleDialog(row, utc);
                Assert.Equal("x.bin", dlg.FileNameText.Text);
                Assert.NotNull(dlg.DateBox.SelectedDate);
                Assert.Matches("^[0-2]\\d:[0-5]\\d$", dlg.TimeBox.Text);
                Assert.True(dlg.SaveButton.IsEnabled);
                Assert.False(string.IsNullOrWhiteSpace(dlg.SummaryText.Text));
            }
            finally
            {
                dlg?.Close();
                RescheduleDialog.NowOverrideLocal = null;
                RescheduleDialog.TimeZoneOverride = null;
            }
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void InvalidTime_ThenPastTime_ShowsErrorAndSuggestion_ThenAccepts()
    {
        _wpf.Run(() =>
        {
            if (!Strings.IsReady) Strings.Initialize("en");
            RescheduleDialog? dlg = null;
            try
            {
                RescheduleDialog.NowOverrideLocal = new DateTime(2026, 12, 29, 12, 0, 0);
                RescheduleDialog.TimeZoneOverride = TimeZoneInfo.Utc;

                var row = new DownloadRow
                {
                    Url = "http://127.0.0.1:9/x.bin",
                    TargetPath = @"C:\tmp\x.bin",
                    State = DownloadState.Queued
                };
                dlg = new RescheduleDialog(row, new DateTime(2026, 12, 30, 10, 0, 0, DateTimeKind.Utc));

                dlg.TimeBox.Text = "25:99";
                Assert.Equal(Visibility.Visible, dlg.ErrorText.Visibility);
                Assert.Equal(Strings.Get("schedule-error-invalid-time"), dlg.ErrorText.Text);
                Assert.False(dlg.SaveButton.IsEnabled);
                Assert.False(dlg.TryAccept(out _));

                dlg.DateBox.SelectedDate = new DateTime(2026, 12, 29);
                dlg.TimeBox.Text = "09:00";
                Assert.Equal(Strings.Get("schedule-error-past"), dlg.ErrorText.Text);
                Assert.Equal(Visibility.Visible, dlg.SuggestionPanel.Visibility);
                Assert.StartsWith("Next valid: ", dlg.SuggestionText.Text, StringComparison.Ordinal);

                dlg.UseSuggestionButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Assert.True(dlg.SaveButton.IsEnabled);
                Assert.True(dlg.TryAccept(out var accepted));
                Assert.Equal(new DateTime(2026, 12, 30, 9, 0, 0, DateTimeKind.Utc), accepted);
            }
            finally
            {
                dlg?.Close();
                RescheduleDialog.NowOverrideLocal = null;
                RescheduleDialog.TimeZoneOverride = null;
            }
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void ValidCustomInput_AcceptsExactly()
    {
        _wpf.Run(() =>
        {
            if (!Strings.IsReady) Strings.Initialize("en");
            RescheduleDialog? dlg = null;
            try
            {
                RescheduleDialog.NowOverrideLocal = new DateTime(2026, 12, 29, 12, 0, 0);
                RescheduleDialog.TimeZoneOverride = TimeZoneInfo.Utc;

                var row = new DownloadRow
                {
                    Url = "http://127.0.0.1:9/x.bin",
                    TargetPath = @"C:\tmp\x.bin",
                    State = DownloadState.Queued
                };
                dlg = new RescheduleDialog(row, new DateTime(2026, 12, 30, 10, 0, 0, DateTimeKind.Utc));
                dlg.DateBox.SelectedDate = new DateTime(2026, 12, 30);
                dlg.TimeBox.Text = "22:00";

                Assert.True(dlg.TryAccept(out var utc));
                Assert.Equal(new DateTime(2026, 12, 30, 22, 0, 0, DateTimeKind.Utc), utc);
                Assert.False(string.IsNullOrWhiteSpace(dlg.SummaryText.Text));
            }
            finally
            {
                dlg?.Close();
                RescheduleDialog.NowOverrideLocal = null;
                RescheduleDialog.TimeZoneOverride = null;
            }
            return Task.CompletedTask;
        });
    }
}
