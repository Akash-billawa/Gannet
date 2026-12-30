using System.IO;
using System.Text.Json;
using Gannet.Core.Schedules;
using Xunit;

namespace Gannet.Shell.Tests;

public sealed class ScheduleDialogTests
{
    private static readonly TimeZoneInfo FixedPlus2 =
        TimeZoneInfo.CreateCustomTimeZone("Fixed+2", TimeSpan.FromHours(2), "Fixed+2", "Fixed+2");

    private static readonly string[] RequiredLocaleKeys =
    {
        "schedule-panel-title",
        "schedule-mode-start-at",
        "schedule-mode-queue",
        "schedule-preset-tonight",
        "schedule-preset-tomorrow-2200",
        "schedule-preset-tomorrow-morning",
        "schedule-preset-in-one-hour",
        "schedule-preset-custom",
        "schedule-date-label",
        "schedule-time-label",
        "schedule-time-hint",
        "schedule-back",
        "schedule-confirm",
        "schedule-summary-starts-format",
        "schedule-in-minutes-format",
        "schedule-in-hours-format",
        "schedule-in-hours-minutes-format",
        "schedule-in-days-format",
        "schedule-missed-note",
        "schedule-wake-note",
        "schedule-autostart-warning",
        "schedule-queue-label",
        "schedule-queue-next-run-format",
        "schedule-queue-running-now-format",
        "schedule-edit-queues",
        "schedule-error-pick-date",
        "schedule-error-invalid-time",
        "schedule-error-past",
        "schedule-next-valid-format",
        "schedule-use-suggestion",
        "schedule-row-badge",
        "state-scheduled",
        "schedule-after-action-held-format",
        "stop-all-scheduled-still-start-format",
        "schedule-restart-refresh-note"
    };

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

    private static TimeZoneInfo GetEuropeanDstZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Central European Standard Time");
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.FindSystemTimeZoneById("W. Europe Standard Time");
        }
    }

    [Theory]
    [InlineData(21, 59, 10, "schedule-preset-tonight")]
    [InlineData(22, 0, 11, "schedule-preset-tomorrow-2200")]
    [InlineData(22, 1, 11, "schedule-preset-tomorrow-2200")]
    public void Presets_TonightNeverPast_AndLabelSwitchesAt2200(int hour, int minute, int expectedLocalDay, string expectedLabelKey)
    {
        var localNow = new DateTime(2026, 6, 10, hour, minute, 0, DateTimeKind.Unspecified);
        var nowUtc = ScheduleOptions.NowUtc(localNow, FixedPlus2);

        var tonightUtc = ScheduleOptions.ResolvePresetUtc(ScheduleOptions.SchedulePreset.Tonight, localNow, FixedPlus2);
        Assert.True(tonightUtc > nowUtc);
        var tonightLocal = TimeZoneInfo.ConvertTimeFromUtc(tonightUtc, FixedPlus2);
        Assert.Equal(new DateTime(2026, 6, expectedLocalDay, 22, 0, 0), tonightLocal);
        Assert.Equal(expectedLabelKey, ScheduleOptions.PresetLabelKey(ScheduleOptions.SchedulePreset.Tonight, localNow));

        var tomorrowMorningUtc = ScheduleOptions.ResolvePresetUtc(ScheduleOptions.SchedulePreset.TomorrowMorning, localNow, FixedPlus2);
        Assert.True(tomorrowMorningUtc > nowUtc);
        Assert.Equal(new DateTime(2026, 6, 11, 8, 0, 0), TimeZoneInfo.ConvertTimeFromUtc(tomorrowMorningUtc, FixedPlus2));

        var inOneHourUtc = ScheduleOptions.ResolvePresetUtc(ScheduleOptions.SchedulePreset.InOneHour, localNow, FixedPlus2);
        Assert.Equal(nowUtc.AddHours(1), inOneHourUtc);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ScheduleOptions.ResolvePresetUtc(ScheduleOptions.SchedulePreset.Custom, localNow, FixedPlus2));
    }

    [Fact]
    public void TryResolveCustom_HandlesMissingDate_InvalidTime_Future_AndPastWithSuggestion()
    {
        var localNow = new DateTime(2026, 6, 10, 15, 30, 0, DateTimeKind.Unspecified);
        var nowUtc = ScheduleOptions.NowUtc(localNow, FixedPlus2);

        Assert.False(ScheduleOptions.TryResolveCustom(null, "18:00", localNow, FixedPlus2, out _, out var errNull, out var sugNull));
        Assert.Equal("schedule-error-pick-date", errNull);
        Assert.Null(sugNull);

        foreach (var bad in new[] { "abc", "25:99", "" })
        {
            Assert.False(ScheduleOptions.TryResolveCustom(new DateOnly(2026, 6, 10), bad, localNow, FixedPlus2, out _, out var errBad, out var sugBad));
            Assert.Equal("schedule-error-invalid-time", errBad);
            Assert.Null(sugBad);
        }

        var futureDate = new DateOnly(2026, 6, 10);
        Assert.True(ScheduleOptions.TryResolveCustom(futureDate, "18:45", localNow, FixedPlus2, out var futureUtc, out var errOk, out var sugOk));
        Assert.Equal("", errOk);
        Assert.Null(sugOk);
        Assert.Equal(NextRunCalculator.ResolveLocal(futureDate, new TimeOnly(18, 45), FixedPlus2).UtcDateTime, futureUtc);

        Assert.False(ScheduleOptions.TryResolveCustom(futureDate, "14:00", localNow, FixedPlus2, out _, out var errPast, out var sugPast));
        Assert.Equal("schedule-error-past", errPast);
        Assert.NotNull(sugPast);
        Assert.True(sugPast!.Value > nowUtc);
        Assert.Equal(new DateTime(2026, 6, 11, 14, 0, 0), TimeZoneInfo.ConvertTimeFromUtc(sugPast.Value, FixedPlus2));
    }

    [Fact]
    public void ResolveLocal_HandlesDstSpringForwardGap_AndFallBackAmbiguity()
    {
        var tz = GetEuropeanDstZone();

        // Spring forward: 2026-03-29 02:00 -> 03:00 in CET/CEST
        var gapUtc = NextRunCalculator.ResolveLocal(new DateOnly(2026, 3, 29), new TimeOnly(2, 30), tz).UtcDateTime;
        var gapLocal = TimeZoneInfo.ConvertTimeFromUtc(gapUtc, tz);
        Assert.True(gapLocal.TimeOfDay >= new TimeSpan(3, 0, 0));

        // Fall back: 2026-10-25 02:30 occurs twice; picks first (earlier UTC / higher offset).
        var fallBackUtc = NextRunCalculator.ResolveLocal(new DateOnly(2026, 10, 25), new TimeOnly(2, 30), tz).UtcDateTime;
        var ambiguousLocal = new DateTime(2026, 10, 25, 2, 30, 0, DateTimeKind.Unspecified);
        Assert.True(tz.IsAmbiguousTime(ambiguousLocal));
        var offsets = tz.GetAmbiguousTimeOffsets(ambiguousLocal);
        var earlierUtc = new DateTimeOffset(ambiguousLocal, offsets.Max()).UtcDateTime;
        var laterUtc = new DateTimeOffset(ambiguousLocal, offsets.Min()).UtcDateTime;
        Assert.Equal(earlierUtc, fallBackUtc);
        Assert.True(fallBackUtc < laterUtc);
    }

    [Fact]
    public void RelativeText_AndSummaryText_FormatExpectedStrings()
    {
        Strings.Initialize("en");
        var localNow = new DateTime(2026, 6, 10, 12, 0, 0, DateTimeKind.Unspecified);
        var nowUtc = ScheduleOptions.NowUtc(localNow, FixedPlus2);

        Assert.Equal("in 30 min", ScheduleOptions.RelativeText(nowUtc.AddMinutes(30), localNow, FixedPlus2));
        Assert.Equal("in 2 h", ScheduleOptions.RelativeText(nowUtc.AddHours(2), localNow, FixedPlus2));
        Assert.Equal("in 2 h 30 min", ScheduleOptions.RelativeText(nowUtc.AddHours(2).AddMinutes(30), localNow, FixedPlus2));
        Assert.Equal("in 2 d", ScheduleOptions.RelativeText(nowUtc.AddDays(2), localNow, FixedPlus2));

        var target = nowUtc.AddHours(2).AddMinutes(30);
        var summary = ScheduleOptions.SummaryText(target, localNow, FixedPlus2);
        Assert.StartsWith("Starts ", summary, StringComparison.Ordinal);
        Assert.Contains("in 2 h 30 min", summary, StringComparison.Ordinal);
        Assert.Contains(ScheduleTimeFormat.DayDateTime(target), summary, StringComparison.Ordinal);
    }

    [Fact]
    public void QueueNoteText_CoversManualPausedRunningNextAndOneTime()
    {
        Strings.Initialize("en");

        var manualDef = new QueueDefinition { Name = "General", StartTime = "" };
        Assert.Equal("You start this queue yourself.", ScheduleOptions.QueueNoteText(manualDef, new DateTime(2026, 6, 10, 12, 0, 0, DateTimeKind.Utc), FixedPlus2));

        var pausedDef = new QueueDefinition
        {
            Name = "Night",
            StartTime = "22:00",
            StopTime = "06:00",
            Days = (int)ScheduleDays.EveryDay,
            SchedulePaused = true
        };
        var pausedNote = ScheduleOptions.QueueNoteText(pausedDef, new DateTime(2026, 6, 10, 12, 0, 0, DateTimeKind.Utc), FixedPlus2);
        Assert.Contains("You start this queue yourself.", pausedNote, StringComparison.Ordinal);
        Assert.Contains(Strings.Get("status-schedule-paused"), pausedNote, StringComparison.Ordinal);

        var dailyDef = new QueueDefinition
        {
            Name = "Night",
            StartTime = "22:00",
            StopTime = "06:00",
            Days = (int)ScheduleDays.EveryDay
        };
        var insideUtc = ScheduleOptions.NowUtc(new DateTime(2026, 6, 10, 23, 0, 0, DateTimeKind.Unspecified), FixedPlus2);
        var outsideUtc = ScheduleOptions.NowUtc(new DateTime(2026, 6, 10, 12, 0, 0, DateTimeKind.Unspecified), FixedPlus2);
        Assert.StartsWith("Running now — next run ", ScheduleOptions.QueueNoteText(dailyDef, insideUtc, FixedPlus2), StringComparison.Ordinal);
        Assert.StartsWith("Next run ", ScheduleOptions.QueueNoteText(dailyDef, outsideUtc, FixedPlus2), StringComparison.Ordinal);

        var pastOneTime = new QueueDefinition { Name = "OncePast", StartTime = "10:00", OneTimeDate = "2026-06-09" };
        var futureOneTime = new QueueDefinition { Name = "OnceFuture", StartTime = "10:00", OneTimeDate = "2026-06-12" };
        Assert.Equal("You start this queue yourself.", ScheduleOptions.QueueNoteText(pastOneTime, outsideUtc, FixedPlus2));
        Assert.StartsWith("Next run ", ScheduleOptions.QueueNoteText(futureOneTime, outsideUtc, FixedPlus2), StringComparison.Ordinal);
    }

    [Fact]
    public void Result_Defaults_ScheduleNone_AndScheduledStartUtcNull()
    {
        var result = new FileInfoDialog.Result(
            Url: "https://example.com/file.zip",
            Category: "General",
            SaveDir: "C:\\Downloads",
            Connections: 4,
            Description: null,
            FileName: "file.zip",
            AuthUser: "",
            AuthPass: "",
            SaveLogin: false);

        Assert.Equal(FileInfoDialog.ScheduleSelection.None, result.Schedule);
        Assert.Null(result.ScheduledStartUtc);
    }

    [Fact]
    public void SourceAndLocaleContracts_HoldAcrossDialogMainWindowAndLocales()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "FileInfoDialog.xaml");
        var panelIdx = xaml.IndexOf("x:Name=\"SchedulePanel\"", StringComparison.Ordinal);
        var moreIdx = xaml.IndexOf("x:Name=\"MoreOptionsExpander\"", StringComparison.Ordinal);
        Assert.True(panelIdx >= 0, "SchedulePanel must exist in FileInfoDialog.xaml.");
        Assert.True(moreIdx > panelIdx, "SchedulePanel must appear before MoreOptionsExpander.");

        var expectedNames = new[]
        {
            "SchedulePanel",
            "SchedulePanelTitle",
            "ScheduleBackButton",
            "ScheduleStartAtRadio",
            "ScheduleStartAtPanel",
            "SchedulePresetsPanel",
            "SchedulePresetTonightRadio",
            "SchedulePresetTomorrowMorningRadio",
            "SchedulePresetInOneHourRadio",
            "SchedulePresetCustomRadio",
            "ScheduleCustomPanel",
            "ScheduleDatePicker",
            "ScheduleTimeBox",
            "ScheduleSummaryText",
            "ScheduleErrorText",
            "ScheduleSuggestionPanel",
            "ScheduleSuggestionText",
            "ScheduleUseSuggestionButton",
            "ScheduleMissedNote",
            "ScheduleQueueRadio",
            "ScheduleQueuePanel",
            "ScheduleQueueBox",
            "ScheduleQueueNoteText",
            "ScheduleEditQueuesButton",
            "ScheduleWakeNote",
            "ScheduleAutostartWarning",
            "ScheduleRefreshNote",
            "ScheduleMenuItem"
        };
        foreach (var name in expectedNames)
            Assert.Contains($"x:Name=\"{name}\"", xaml, StringComparison.Ordinal);

        var root = FindRepoRoot();
        var srcDir = Path.Combine(root.FullName, "src");
        var removedCallback = "Schedule" + "Requested";
        foreach (var csFile in Directory.EnumerateFiles(srcDir, "*.cs", SearchOption.AllDirectories))
        {
            var content = File.ReadAllText(csFile);
            Assert.DoesNotContain(removedCallback, content, StringComparison.Ordinal);
        }

        var mainWindow = ReadRepoFile("src", "Gannet.Shell", "MainWindow.xaml.cs");
        Assert.DoesNotContain("var scheduleRequested", mainWindow, StringComparison.Ordinal);
        Assert.Contains("RunFileInfoResult(result, dialog.StartNow, dialog)", mainWindow, StringComparison.Ordinal);

        foreach (var locale in new[] { "en.json", "de.json", "es.json", "fr.json", "ru.json" })
        {
            var json = ReadRepoFile("local", locale);
            using var doc = JsonDocument.Parse(json);
            var obj = doc.RootElement;
            foreach (var key in RequiredLocaleKeys)
            {
                Assert.True(obj.TryGetProperty(key, out var val), $"Missing locale key '{key}' in {locale}");
                Assert.Equal(JsonValueKind.String, val.ValueKind);
                Assert.False(string.IsNullOrWhiteSpace(val.GetString()), $"Empty locale key '{key}' in {locale}");
            }
        }
    }
}
