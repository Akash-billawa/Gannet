using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Gannet.Core.Models;
using Gannet.Core.Queues;
using Gannet.Core.Schedules;
using Xunit;

namespace Gannet.Shell.Tests;

[Collection("WpfApplication")]
public sealed class ScheduleUiPolishTests
{
    private readonly WpfApplicationFixture _wpf;

    public ScheduleUiPolishTests(WpfApplicationFixture wpf)
    {
        _wpf = wpf;
    }

    private static string ReadRepoFile(params string[] parts)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            var candidate = Path.Combine(new[] { d.FullName }.Concat(parts).ToArray());
            if (File.Exists(candidate)) return File.ReadAllText(candidate);
        }
        throw new FileNotFoundException("repo file not found: " + string.Join("/", parts));
    }

    private static (SchedulerDialog Dialog, DownloadManager Manager) MakeDialog(
        string initialQueue,
        Func<string, bool>? isPaused = null,
        Action<DownloadManager, string>? seed = null)
    {
        var settings = new AppSettings
        {
            Queues = new List<QueueDefinition>
            {
                new() { Name = QueueNames.MainQueueKey, Days = 127 },
                new() { Name = "Weeknights", StartTime = "22:00", StopTime = "06:00", Days = 31 },
                new() { Name = "EmptyQueue", StartTime = "09:00", StopTime = "17:00", Days = 31 }
            }
        };

        var manager = new DownloadManager(() => settings, () => { }, _ => { }, _ => { });
        var tempDir = Path.Combine(Path.GetTempPath(), "gannet-ui-polish-tests");
        seed?.Invoke(manager, tempDir);

        var dialog = new SchedulerDialog(
            settings,
            manager,
            initialQueue,
            _ => { },
            (_, _) => { },
            _ => false,
            isPaused ?? (_ => false),
            (_, _) => { });

        return (dialog, manager);
    }

    private static DownloadRow MakeRow(string tempDir, string fileName, string queue)
    {
        var row = new DownloadRow
        {
            Url = "https://example.invalid/" + fileName,
            TargetPath = Path.Combine(tempDir, fileName),
            Queue = queue,
            State = DownloadState.Paused
        };
        row.NoteProgress(500000, 1000000);
        return row;
    }

    [Fact]
    public void SchedulerDialog_ShowsScheduledStarts_TitleRowsOverflow()
    {
        _wpf.Run(() =>
        {
            if (!Strings.IsReady) Strings.Initialize("en");
            var baseUtc = new DateTime(2030, 5, 10, 20, 0, 0, DateTimeKind.Utc);
            var scheduledTimes = new DateTime[5];
            var names = new[] { "one.zip", "two.zip", "three.zip", "four.zip", "five.zip" };

            var (dialog, _) = MakeDialog("Weeknights", seed: (manager, tempDir) =>
            {
                for (var i = 0; i < names.Length; i++)
                {
                    var row = MakeRow(tempDir, names[i], "Weeknights");
                    manager.Rows.Add(row);
                    scheduledTimes[i] = baseUtc.AddHours(i);
                    manager.ScheduleRow(row, scheduledTimes[i]);
                }
            });

            try
            {
                var panel = (StackPanel)dialog.FindName("ScheduledStartsPanel");
                var title = (TextBlock)dialog.FindName("ScheduledStartsTitle");
                var row1 = (TextBlock)dialog.FindName("ScheduledStartsRow1");
                var row2 = (TextBlock)dialog.FindName("ScheduledStartsRow2");
                var row3 = (TextBlock)dialog.FindName("ScheduledStartsRow3");
                var overflow = (TextBlock)dialog.FindName("ScheduledStartsOverflowText");
                var note = (TextBlock)dialog.FindName("ScheduledStartsNote");

                Assert.Equal(Visibility.Visible, panel.Visibility);
                Assert.Equal(Strings.Format("schedule-oneoff-title-format", 5), title.Text);

                Assert.Equal(Visibility.Visible, row1.Visibility);
                Assert.Equal(ScheduleTimeFormat.DayTime(scheduledTimes[0]) + " \u00B7 " + names[0], row1.Text);
                Assert.Equal(Visibility.Visible, row2.Visibility);
                Assert.Equal(ScheduleTimeFormat.DayTime(scheduledTimes[1]) + " \u00B7 " + names[1], row2.Text);
                Assert.Equal(Visibility.Visible, row3.Visibility);
                Assert.Equal(ScheduleTimeFormat.DayTime(scheduledTimes[2]) + " \u00B7 " + names[2], row3.Text);

                Assert.Equal(Visibility.Visible, overflow.Visibility);
                Assert.Equal(Strings.Format("schedule-oneoff-more-format", 2), overflow.Text);
                Assert.Equal(Visibility.Collapsed, note.Visibility);
            }
            finally
            {
                dialog.Close();
            }

            return Task.CompletedTask;
        });
    }

    [Fact]
    public void SchedulerDialog_ScheduledStarts_Note_ForManualOrPaused_AndHiddenWhenEmpty()
    {
        _wpf.Run(() =>
        {
            if (!Strings.IsReady) Strings.Initialize("en");
            var futureUtc = new DateTime(2030, 5, 12, 22, 0, 0, DateTimeKind.Utc);

            // (a) Manual queue (Main) with 1 scheduled row -> panel and note visible.
            var (manualDlg, _) = MakeDialog(QueueNames.MainQueueKey, seed: (manager, tempDir) =>
            {
                var row = MakeRow(tempDir, "manual.zip", QueueNames.MainQueueKey);
                manager.Rows.Add(row);
                manager.ScheduleRow(row, futureUtc);
            });
            try
            {
                var panel = (StackPanel)manualDlg.FindName("ScheduledStartsPanel");
                var note = (TextBlock)manualDlg.FindName("ScheduledStartsNote");
                Assert.Equal(Visibility.Visible, panel.Visibility);
                Assert.Equal(Visibility.Visible, note.Visibility);
                Assert.Equal(Strings.Get("schedule-oneoff-note"), note.Text);
            }
            finally
            {
                manualDlg.Close();
            }

            // (b) Paused scheduled queue (Weeknights) with 1 scheduled row -> note visible.
            var (pausedDlg, _) = MakeDialog("Weeknights", isPaused: _ => true, seed: (manager, tempDir) =>
            {
                var row = MakeRow(tempDir, "paused.zip", "Weeknights");
                manager.Rows.Add(row);
                manager.ScheduleRow(row, futureUtc);
            });
            try
            {
                var panel = (StackPanel)pausedDlg.FindName("ScheduledStartsPanel");
                var note = (TextBlock)pausedDlg.FindName("ScheduledStartsNote");
                Assert.Equal(Visibility.Visible, panel.Visibility);
                Assert.Equal(Visibility.Visible, note.Visibility);
                Assert.Equal(Strings.Get("schedule-oneoff-note"), note.Text);
            }
            finally
            {
                pausedDlg.Close();
            }

            // (c) Queue with no scheduled rows -> panel collapsed; row in another queue is ignored.
            var (emptyDlg, _) = MakeDialog("EmptyQueue", seed: (manager, tempDir) =>
            {
                var other = MakeRow(tempDir, "other.zip", "Weeknights");
                manager.Rows.Add(other);
                manager.ScheduleRow(other, futureUtc);
            });
            try
            {
                var panel = (StackPanel)emptyDlg.FindName("ScheduledStartsPanel");
                Assert.Equal(Visibility.Collapsed, panel.Visibility);
            }
            finally
            {
                emptyDlg.Close();
            }

            return Task.CompletedTask;
        });
    }

    [Fact]
    public void SourceAndLocaleContracts_OneOffSection()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "SchedulerDialog.xaml");
        foreach (var name in new[]
        {
            "ScheduledStartsPanel",
            "ScheduledStartsTitle",
            "ScheduledStartsRow1",
            "ScheduledStartsRow2",
            "ScheduledStartsRow3",
            "ScheduledStartsOverflowText",
            "ScheduledStartsNote"
        })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml, StringComparison.Ordinal);
        }

        var summaryIdx = xaml.IndexOf("x:Name=\"QueueSummaryText\"", StringComparison.Ordinal);
        var startsIdx = xaml.IndexOf("x:Name=\"ScheduledStartsPanel\"", StringComparison.Ordinal);
        var runModeIdx = xaml.IndexOf("x:Name=\"RunModePanel\"", StringComparison.Ordinal);
        Assert.True(summaryIdx >= 0 && startsIdx > summaryIdx && runModeIdx > startsIdx,
            "ScheduledStartsPanel must sit between QueueSummaryText and RunModePanel.");

        var cs = ReadRepoFile("src", "Gannet.Shell", "SchedulerDialog.xaml.cs");
        foreach (var token in new[]
        {
            "RefreshScheduledStarts",
            "schedule-oneoff-title-format",
            "schedule-oneoff-more-format",
            "schedule-oneoff-note",
            "ScheduleTimeFormat.DayTime"
        })
        {
            Assert.Contains(token, cs, StringComparison.Ordinal);
        }

        foreach (var locale in new[] { "en.json", "de.json", "es.json", "fr.json", "ru.json" })
        {
            var json = ReadRepoFile("local", locale);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            foreach (var key in new[]
            {
                "schedule-oneoff-title-format",
                "schedule-oneoff-more-format",
                "schedule-oneoff-note"
            })
            {
                Assert.True(root.TryGetProperty(key, out var val), $"Missing '{key}' in {locale}");
                Assert.Equal(JsonValueKind.String, val.ValueKind);
                Assert.False(string.IsNullOrWhiteSpace(val.GetString()), $"Empty '{key}' in {locale}");
            }
        }
    }

    private static void EnsureStringsReady()
    {
        if (!Strings.IsReady) Strings.Initialize("en");
        if (Application.Current is { } app && app.TryFindResource("loc.schedule-missed-note") is null)
        {
            // Earlier non-WPF tests can call Strings.Initialize before Application.Current exists,
            // which builds Strings._language without attaching it to Application.Resources.
            var field = typeof(Strings).GetField("_language", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            if (field?.GetValue(null) is ResourceDictionary dict && !app.Resources.MergedDictionaries.Contains(dict))
            {
                app.Resources.MergedDictionaries.Add(dict);
            }
        }
    }

    [Fact]
    public void RescheduleDialog_Presets_And_MissedNote()
    {
        _wpf.Run(() =>
        {
            EnsureStringsReady();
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
                var initialUtc = new DateTime(2026, 12, 30, 10, 0, 0, DateTimeKind.Utc);
                row.ScheduledStartUtc = initialUtc;
                dlg = new RescheduleDialog(row, initialUtc);

                Assert.Equal(true, dlg.PresetCustomRadio.IsChecked);
                Assert.Equal(Strings.Get("schedule-missed-note"), dlg.MissedNoteText.Text);

                dlg.PresetTonightRadio.IsChecked = true;
                Assert.Equal(new DateTime(2026, 12, 29), dlg.DateBox.SelectedDate);
                Assert.Equal("22:00", dlg.TimeBox.Text);
                Assert.True(dlg.TryAccept(out var tonightUtc));
                Assert.Equal(new DateTime(2026, 12, 29, 22, 0, 0, DateTimeKind.Utc), tonightUtc);
                Assert.False(string.IsNullOrWhiteSpace(dlg.SummaryText.Text));

                dlg.TimeBox.Text = "23:30";
                Assert.Equal(true, dlg.PresetCustomRadio.IsChecked);
                Assert.True(dlg.TryAccept(out var customUtc));
                Assert.Equal(new DateTime(2026, 12, 29, 23, 30, 0, DateTimeKind.Utc), customUtc);

                dlg.PresetInOneHourRadio.IsChecked = true;
                Assert.True(dlg.TryAccept(out var inOneHourUtc));
                Assert.Equal(new DateTime(2026, 12, 29, 13, 0, 0, DateTimeKind.Utc), inOneHourUtc);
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
    public void SourceContracts_ReschedulePresetsAndThemedDatePickers()
    {
        var rescheduleXaml = ReadRepoFile("src", "Gannet.Shell", "RescheduleDialog.xaml");
        foreach (var token in new[]
        {
            "PresetPanel",
            "PresetTonightRadio",
            "PresetTomorrowMorningRadio",
            "PresetInOneHourRadio",
            "PresetCustomRadio",
            "MissedNoteText",
            "loc.schedule-preset-",
            "loc.schedule-missed-note",
            "ScheduleDatePickerStyle",
            "PART_Root",
            "PART_TextBox",
            "PART_Button",
            "PART_Popup"
        })
        {
            Assert.Contains(token, rescheduleXaml, StringComparison.Ordinal);
        }

        var fileInfoXaml = ReadRepoFile("src", "Gannet.Shell", "FileInfoDialog.xaml");
        Assert.Contains("ScheduleDatePickerStyle", fileInfoXaml, StringComparison.Ordinal);

        foreach (var radioName in new[] { "ScheduleStartAtRadio", "ScheduleQueueRadio" })
        {
            var idx = fileInfoXaml.IndexOf($"x:Name=\"{radioName}\"", StringComparison.Ordinal);
            Assert.True(idx >= 0, $"Missing {radioName} in FileInfoDialog.xaml");
            var sliceLen = Math.Min(300, fileInfoXaml.Length - idx);
            var slice = fileInfoXaml.Substring(idx, sliceLen);
            Assert.Contains("InvertedSegmentRadioStyle", slice, StringComparison.Ordinal);
        }

        var datePickerIdx = fileInfoXaml.IndexOf("x:Name=\"ScheduleDatePicker\"", StringComparison.Ordinal);
        Assert.True(datePickerIdx >= 0, "Missing ScheduleDatePicker in FileInfoDialog.xaml");
        var dpSlice = fileInfoXaml.Substring(datePickerIdx, Math.Min(300, fileInfoXaml.Length - datePickerIdx));
        Assert.Contains("Style=\"{StaticResource ScheduleDatePickerStyle}\"", dpSlice, StringComparison.Ordinal);
    }
}
