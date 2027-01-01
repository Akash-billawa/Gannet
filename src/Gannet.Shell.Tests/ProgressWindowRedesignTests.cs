using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Shell.Tests;

public sealed class ProgressWindowRedesignTests
{
    private static string ShellRootDir =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Gannet.Shell"));

    private static string ReadShellFile(string relative) =>
        File.ReadAllText(Path.Combine(ShellRootDir, relative));

    [Fact]
    public void SourceContracts_RedesignSymbolsAndXamlIdsPresent()
    {
        var coordinator = ReadShellFile("WindowCoordinator.cs");
        Assert.Contains("KeepForTerminal", coordinator, StringComparison.Ordinal);

        var dialogCs = ReadShellFile("DownloadProgressDialog.xaml.cs");
        Assert.Contains("ShowTerminal", dialogCs, StringComparison.Ordinal);
        Assert.Contains("IsExpiredLink", dialogCs, StringComparison.Ordinal);

        var mainCs = ReadShellFile("MainWindow.xaml.cs");
        Assert.Contains("TaskbarItemInfo", mainCs, StringComparison.Ordinal);
        Assert.Contains("ProgressMorphVisible", mainCs, StringComparison.Ordinal);

        var managerCs = ReadShellFile("DownloadManager.cs");
        Assert.Contains("SupportsLiveSpeedLimit", managerCs, StringComparison.Ordinal);

        var xaml = ReadShellFile("DownloadProgressDialog.xaml");
        string[] requiredIds =
        [
            "PercentText",
            "ProgressBarControl",
            "TelemetryText",
            "PauseButton",
            "HideButton",
            "CancelDownloadButton",
            "DetailsButton",
            "SpeedGraphCanvas",
            "SpeedLimitSwitch",
            "SpeedLimitBox",
            "AfterDownloadBox",
            "WhenAllFinishBox",
            "TerminalPanel",
            "RetryButton",
            "RefreshLinkButton",
            "RestartButton",
            "CompleteOpenButton",
            "CompleteOpenFolderButton"
        ];
        foreach (var id in requiredIds)
        {
            Assert.Contains($"x:Name=\"{id}\"", xaml, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("single stream", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("StopButton", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LiveSpeedLimit_ClearingRestoresFullSpeedImmediately()
    {
        var manager = new DownloadManager(() => new AppSettings(), () => { });
        var row = new DownloadRow { Url = "https://example.com/archive.bin" };
        manager.Rows.Add(row);

        manager.SetRowSpeedLimit(row, 64);

        var registryField = typeof(DownloadManager).GetField(
            "_rowLimiterLists",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(registryField);

        var registry = Assert.IsType<Dictionary<DownloadRow, List<RateLimiter>>>(registryField!.GetValue(manager));
        Assert.True(registry.TryGetValue(row, out var limiters));
        var limiter = Assert.Single(limiters!);

        // Drain the initial 1-second burst (64 KiB) so the next acquire must wait on the rate cap.
        await limiter.AcquireAsync(64 * 1024);

        var blockedTask = limiter.AcquireAsync(32 * 1024).AsTask();
        var blockedWinner = await Task.WhenAny(blockedTask, Task.Delay(300));
        Assert.NotSame(blockedTask, blockedWinner);

        // Clearing the limit must zero the active limiter immediately so full speed resumes.
        manager.SetRowSpeedLimit(row, null);

        var restoreTask = limiter.AcquireAsync(1_000_000).AsTask();
        var restoreWinner = await Task.WhenAny(restoreTask, Task.Delay(300));
        Assert.Same(restoreTask, restoreWinner);
        await restoreTask;

        var drainedWinner = await Task.WhenAny(blockedTask, Task.Delay(300));
        Assert.Same(blockedTask, drainedWinner);
        await blockedTask;
    }

    [Fact]
    public void PersistedRoundtrip_PreservesSpeedLimitAndCompletionPreferences()
    {
        var row = new DownloadRow
        {
            Url = "https://example.com/payload.iso",
            TargetPath = @"C:\Downloads\payload.iso",
            SpeedLimitKbPerSec = 256,
            CompletionActionOverride = "open-file",
            CloseProgressOnComplete = true
        };

        var persisted = PersistedDownload.ToPersisted(row);
        var json = JsonSerializer.Serialize(persisted);
        var rehydrated = JsonSerializer.Deserialize<PersistedDownload>(json);
        Assert.NotNull(rehydrated);

        var restored = PersistedDownload.FromPersisted(rehydrated!);
        Assert.Equal(256, restored.SpeedLimitKbPerSec);
        Assert.Equal("open-file", restored.CompletionActionOverride);
        Assert.True(restored.CloseProgressOnComplete);
    }

    [Fact]
    public void SupportsLiveSpeedLimit_TrueOnlyForSegmentedHttpRows()
    {
        var manager = new DownloadManager(() => new AppSettings(), () => { });

        Assert.True(manager.SupportsLiveSpeedLimit(new DownloadRow { Url = "https://example.com/file.zip" }));
        Assert.False(manager.SupportsLiveSpeedLimit(new DownloadRow { Url = "https://example.com/a.m3u8", StreamType = "hls" }));
        Assert.False(manager.SupportsLiveSpeedLimit(new DownloadRow { Url = "https://example.com/a.mpd", StreamType = "dash" }));
        Assert.False(manager.SupportsLiveSpeedLimit(new DownloadRow { Url = "https://example.com/stream", StreamType = "browser-stream" }));
        Assert.False(manager.SupportsLiveSpeedLimit(new DownloadRow { Url = "https://example.com/t", StreamType = "torrent" }));
        Assert.False(manager.SupportsLiveSpeedLimit(new DownloadRow { Url = "magnet:?xt=urn:btih:deadbeef" }));
        Assert.False(manager.SupportsLiveSpeedLimit(new DownloadRow { Url = "https://www.youtube.com/watch?v=abc", StreamType = "youtube" }));
        Assert.False(manager.SupportsLiveSpeedLimit(new DownloadRow { Url = "https://mega.nz/file/abc#key", StreamType = "mega" }));
    }

    [Fact]
    public void DialogHelpers_EllipsisDurationExpiredLinkClampAndWhenAllEffective()
    {
        Assert.Equal("C:\\very\\l\u2026file.zip", DownloadProgressDialog.MiddleEllipsis("C:\\very\\long\\nested\\path\\file.zip", 18));
        Assert.Equal("45 s", DownloadProgressDialog.FormatDuration(TimeSpan.FromSeconds(45)));
        Assert.Equal("3 min 00 s", DownloadProgressDialog.FormatDuration(TimeSpan.FromMinutes(3)));
        Assert.Equal("5 h 00 min", DownloadProgressDialog.FormatDuration(TimeSpan.FromHours(5)));
        Assert.Equal("72 h 00 min", DownloadProgressDialog.FormatDuration(TimeSpan.FromDays(3)));

        var expiredRow = new DownloadRow { Url = "https://example.com/file" };
        expiredRow.SetTerminated(DownloadState.Error, "HTTP 403 Forbidden - link expired");
        Assert.True(DownloadProgressDialog.IsExpiredLink(expiredRow));

        var otherErr = new DownloadRow { Url = "https://example.com/file" };
        otherErr.SetTerminated(DownloadState.Error, "Disk full");
        Assert.False(DownloadProgressDialog.IsExpiredLink(otherErr));

        var clamped = DownloadProgressDialog.ClampPositionToArea(5000, -200, 460, 220, new Rect(0, 0, 1920, 1040));
        Assert.Equal(1920 - 460, clamped.Left);
        Assert.Equal(0, clamped.Top);

        Assert.Equal("shutdown", AppSettings.EffectiveWhenAllFinish(new AppSettings { ShutdownWhenAllComplete = true }));
        Assert.Equal("sleep", AppSettings.EffectiveWhenAllFinish(new AppSettings { WhenAllDownloadsFinish = "sleep", ShutdownWhenAllComplete = true }));
    }

    [Fact]
    public void SourceContracts_UnstableSpeedTelemetryOmitsDuplicateCalculating()
    {
        var dialogCs = ReadShellFile("DownloadProgressDialog.xaml.cs");
        Assert.Contains("ComposeTelemetry(state, sizePart, speedPart, etaPart, stableSpeed)", dialogCs, StringComparison.Ordinal);
        Assert.Contains("JoinNonEmpty(sizePart, speedPart)", dialogCs, StringComparison.Ordinal);
    }

    [Fact]
    public void FileTypeIconGeometry_AllKindsNonEmptyAndGenericFallback()
    {
        string?[] kinds =
        [
            "document", "pdf", "text", "image", "video", "audio", "archive",
            "spreadsheet", "presentation", "disc", "installer-windows",
            "installer-mac", "installer-linux", "installer-android",
            "torrent", "sticker", "other", null, "bogus"
        ];

        foreach (var kind in kinds)
        {
            var path = DownloadProgressDialog.FileTypeIconGeometry(kind);
            Assert.False(string.IsNullOrWhiteSpace(path));
            Assert.NotNull(System.Windows.Media.Geometry.Parse(path));
        }

        var generic = DownloadProgressDialog.FileTypeIconGeometry("other");
        Assert.Equal(generic, DownloadProgressDialog.FileTypeIconGeometry(null));
        Assert.Equal(generic, DownloadProgressDialog.FileTypeIconGeometry("bogus"));
        Assert.NotEqual(generic, DownloadProgressDialog.FileTypeIconGeometry("document"));
    }

    [Fact]
    public void HeaderUsesFileTypeBadge()
    {
        var dialogCs = ReadShellFile("DownloadProgressDialog.xaml.cs");
        Assert.Contains("FileTypeBadge.For", dialogCs, StringComparison.Ordinal);
        Assert.Contains("FileTypeIconGeometry", dialogCs, StringComparison.Ordinal);
    }

    [Fact]
    public void ProgressTrackHasVisibleLightAndDarkTokens()
    {
        var xaml = ReadShellFile("DownloadProgressDialog.xaml");
        Assert.Contains("HairlineStrongBrush", xaml, StringComparison.Ordinal);
        Assert.Contains("Surface2Brush", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void DetailsPane_HasNoTelemetryDuplicateRows()
    {
        var xaml = ReadShellFile("DownloadProgressDialog.xaml");
        Assert.DoesNotContain("CurrentSpeedText", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("AverageValueText", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("TimeLeftValueText", xaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"DownloadedValueText\"", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void ResumableBadge_IsInHeaderBeforeLivePanel()
    {
        var xaml = ReadShellFile("DownloadProgressDialog.xaml");
        var badgeIdx = xaml.IndexOf("x:Name=\"ResumableBadge\"", StringComparison.Ordinal);
        var liveIdx = xaml.IndexOf("x:Name=\"LivePanel\"", StringComparison.Ordinal);
        Assert.True(badgeIdx >= 0);
        Assert.True(liveIdx > badgeIdx);
    }

    [Fact]
    public void DetailIconButtons_HaveToolTipAndAutomationName()
    {
        var xaml = ReadShellFile("DownloadProgressDialog.xaml");
        var expected = new (string ButtonName, string LocKey)[]
        {
            ("OpenFolderDetailButton", "loc.open-folder"),
            ("CopyPathButton", "loc.progress-copy-path"),
            ("CopyLinkButton", "loc.progress-copy-link")
        };

        foreach (var (buttonName, locKey) in expected)
        {
            var match = Regex.Match(xaml, $@"<Button\b[^>]*x:Name=""{buttonName}""[^>]*>");
            Assert.True(match.Success, $"Missing button {buttonName}");
            var tag = match.Value;
            Assert.Contains($"ToolTip=\"{{DynamicResource {locKey}}}\"", tag, StringComparison.Ordinal);
            Assert.Contains($"AutomationProperties.Name=\"{{DynamicResource {locKey}}}\"", tag, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void FormatStartedLabel_TodayYesterdayAndRegionalDate()
    {
        var enGb = CultureInfo.GetCultureInfo("en-GB");
        var enUs = CultureInfo.GetCultureInfo("en-US");
        var nowLocal = new DateTime(2026, 12, 13, 23, 0, 0, DateTimeKind.Local);

        Assert.Equal(
            string.Empty,
            DownloadProgressDialog.FormatStartedLabel(null, nowLocal, enGb, "Today", "Yesterday"));

        var todayLocal = new DateTime(2026, 12, 13, 22, 47, 0, DateTimeKind.Local);
        var todayLabel = DownloadProgressDialog.FormatStartedLabel(
            todayLocal.ToUniversalTime(), nowLocal, enGb, "Today", "Yesterday");
        Assert.StartsWith("Today,", todayLabel, StringComparison.Ordinal);
        Assert.Contains("22:47", todayLabel, StringComparison.Ordinal);

        var yesterdayLocal = new DateTime(2026, 12, 12, 14, 5, 0, DateTimeKind.Local);
        var yesterdayLabel = DownloadProgressDialog.FormatStartedLabel(
            yesterdayLocal.ToUniversalTime(), nowLocal, enGb, "Today", "Yesterday");
        Assert.StartsWith("Yesterday,", yesterdayLabel, StringComparison.Ordinal);
        Assert.Contains("14:05", yesterdayLabel, StringComparison.Ordinal);

        var otherLocal = new DateTime(2026, 12, 1, 9, 15, 0, DateTimeKind.Local);
        var otherLabel = DownloadProgressDialog.FormatStartedLabel(
            otherLocal.ToUniversalTime(), nowLocal, enUs, "Today", "Yesterday");
        Assert.Contains("/", otherLabel, StringComparison.Ordinal);
        Assert.DoesNotContain("Today", otherLabel, StringComparison.Ordinal);
        Assert.DoesNotContain("Yesterday", otherLabel, StringComparison.Ordinal);
    }

    [Fact]
    public void ProgressTabRadioStyle_UsedByDialogTabsNotGlobalSegment()
    {
        var xaml = ReadShellFile("DownloadProgressDialog.xaml");
        Assert.Contains("x:Key=\"ProgressTabRadioStyle\"", xaml, StringComparison.Ordinal);
        Assert.True(
            Regex.Matches(xaml, "ProgressTabRadioStyle").Count >= 4,
            "Expected ProgressTabRadioStyle definition plus 3 drawer tab references.");

        foreach (var tabName in new[] { "DetailsTabRadio", "SpeedTabRadio", "AfterTabRadio" })
        {
            var match = Regex.Match(xaml, $@"<RadioButton\b[^>]*x:Name=""{tabName}""[^>]*>");
            Assert.True(match.Success, $"Missing tab radio {tabName}");
            Assert.Contains("Style=\"{StaticResource ProgressTabRadioStyle}\"", match.Value, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("SegmentRadioStyle", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void PanesShareFixedMinHeight()
    {
        var xaml = ReadShellFile("DownloadProgressDialog.xaml");
        var paneMatches = Regex.Matches(
            xaml,
            @"<StackPanel\b[^>]*x:Name=""(?:DetailsPane|SpeedPane|AfterPane)""[^>]*MinHeight=""(\d+)""[^>]*>");
        Assert.True(paneMatches.Count >= 3, $"Expected >= 3 panes with MinHeight, found {paneMatches.Count}");

        var heights = paneMatches.Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal).ToList();
        Assert.Single(heights);
    }

    [Fact]
    public void ExpandAnimation_UsesReducedMotionAnd140msCap()
    {
        var cs = ReadShellFile("DownloadProgressDialog.xaml.cs");
        Assert.True(
            cs.Contains("IsReducedMotion", StringComparison.Ordinal)
            || cs.Contains("ClientAreaAnimation", StringComparison.Ordinal));
        Assert.Contains("FromMilliseconds(140)", cs, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", true, null)]
    [InlineData("0", true, null)]
    [InlineData("512", true, 512)]
    [InlineData("512 KB/s", true, 512)]
    [InlineData("2 MB/s", true, 2048)]
    [InlineData("1.5 MB", true, 1536)]
    [InlineData("abc", false, null)]
    [InlineData("-5", false, null)]
    public void TryParseSpeedLimit_Cases(string input, bool expectedOk, int? expectedKb)
    {
        var ok = DownloadProgressDialog.TryParseSpeedLimit(input, out var actualKb);
        Assert.Equal(expectedOk, ok);
        Assert.Equal(expectedKb, actualKb);
    }

    [Fact]
    public void SpeedLimitToggle_LimitOnMeansChecked()
    {
        var cs = ReadShellFile("DownloadProgressDialog.xaml.cs");
        Assert.Contains("IsChecked = limitOn", cs, StringComparison.Ordinal);
    }

    [Fact]
    public void SpeedGraph_HasRawSamplesGridlinesAreaAndLabels()
    {
        var cs = ReadShellFile("DownloadProgressDialog.xaml.cs");
        var xaml = ReadShellFile("DownloadProgressDialog.xaml");
        Assert.Contains("_graphSamples", cs, StringComparison.Ordinal);
        Assert.Contains("SpeedGraphMaxText", xaml, StringComparison.Ordinal);
        Assert.Contains("60 s", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void AfterPane_HasRenameDividerSubtitlePowerWarning()
    {
        var xaml = ReadShellFile("DownloadProgressDialog.xaml");
        var cs = ReadShellFile("DownloadProgressDialog.xaml.cs");
        Assert.Contains("loc.progress-when-this-download-finishes", xaml, StringComparison.Ordinal);
        Assert.Contains("loc.progress-when-all-subtitle", xaml, StringComparison.Ordinal);
        Assert.Contains("PowerWarningText", xaml, StringComparison.Ordinal);
        Assert.Contains("UpdatePowerWarning", cs, StringComparison.Ordinal);
    }

    [Fact]
    public void OneShotPowerAction_IsNeverSerialized()
    {
        var settings = new AppSettings
        {
            WhenAllFinishOneShot = "shutdown",
            WhenAllDownloadsFinish = "none"
        };

        var json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
        Assert.DoesNotContain("WhenAllFinishOneShot", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"WhenAllDownloadsFinish\": \"shutdown\"", json, StringComparison.Ordinal);

        var rehydrated = JsonSerializer.Deserialize<AppSettings>(json);
        Assert.NotNull(rehydrated);
        Assert.Equal("none", rehydrated!.WhenAllDownloadsFinish);
        Assert.Null(rehydrated.WhenAllFinishOneShot);
        Assert.Equal("shutdown", AppSettings.EffectiveWhenAllFinish(settings));
    }

    [Fact]
    public void EffectiveWhenAllFinish_PrefersOneShot()
    {
        var settings = new AppSettings
        {
            WhenAllFinishOneShot = "sleep",
            WhenAllDownloadsFinish = "exit"
        };
        Assert.Equal("sleep", AppSettings.EffectiveWhenAllFinish(settings));
    }

    [Fact]
    public void PowerCombo_UsesOneShotStorage()
    {
        var dialogCs = ReadShellFile("DownloadProgressDialog.xaml.cs");
        Assert.Contains("WhenAllFinishOneShot", dialogCs, StringComparison.Ordinal);
        Assert.Contains("_settings.ShutdownWhenAllComplete = false", dialogCs, StringComparison.Ordinal);
    }

    [Fact]
    public void CountdownWindow_TopmostNoActivateAccent()
    {
        var xaml = ReadShellFile(Path.Combine("Views", "PowerActionCountdownWindow.xaml"));
        var cs = ReadShellFile(Path.Combine("Views", "PowerActionCountdownWindow.xaml.cs"));
        Assert.Contains("Topmost=\"True\"", xaml, StringComparison.Ordinal);
        Assert.Contains("ShowActivated=\"False\"", xaml, StringComparison.Ordinal);
        Assert.Contains("AccentBrush", xaml, StringComparison.Ordinal);
        Assert.Contains("power-countdown-title-shutdown", cs, StringComparison.Ordinal);
    }

    [Fact]
    public void IsLiveForPowerAction_States()
    {
        static DownloadRow RowWithState(DownloadState state)
        {
            var r = new DownloadRow { Url = "https://example.com/file.bin" };
            r.SetTerminated(state);
            return r;
        }

        Assert.True(AppSettings.IsLiveForPowerAction(RowWithState(DownloadState.Running)));
        Assert.True(AppSettings.IsLiveForPowerAction(RowWithState(DownloadState.Queued)));
        Assert.True(AppSettings.IsLiveForPowerAction(RowWithState(DownloadState.Probing)));
        Assert.True(AppSettings.IsLiveForPowerAction(RowWithState(DownloadState.Seeding)));

        var verifyingRow = RowWithState(DownloadState.Running);
        verifyingRow.NotePhase("Verifying checksum...");
        Assert.True(AppSettings.IsLiveForPowerAction(verifyingRow));

        Assert.False(AppSettings.IsLiveForPowerAction(RowWithState(DownloadState.Paused)));
        Assert.False(AppSettings.IsLiveForPowerAction(RowWithState(DownloadState.Stalled)));
        Assert.False(AppSettings.IsLiveForPowerAction(RowWithState(DownloadState.Completed)));
        Assert.False(AppSettings.IsLiveForPowerAction(RowWithState(DownloadState.Cancelled)));
        Assert.False(AppSettings.IsLiveForPowerAction(RowWithState(DownloadState.Error)));

        Assert.True(AppSettings.HasLiveDownloads(new[]
        {
            RowWithState(DownloadState.Completed),
            RowWithState(DownloadState.Queued)
        }));
        Assert.False(AppSettings.HasLiveDownloads(new[]
        {
            RowWithState(DownloadState.Completed),
            RowWithState(DownloadState.Paused),
            RowWithState(DownloadState.Error)
        }));
    }

    [Fact]
    public void GraphScale_UsesNiceScaleAndLeftMaxLabel()
    {
        var cs = ReadShellFile("DownloadProgressDialog.xaml.cs");
        var xaml = ReadShellFile("DownloadProgressDialog.xaml");

        Assert.Contains("GraphScaleDecision", cs, StringComparison.Ordinal);
        var maxMatch = Regex.Match(xaml, @"<TextBlock\b[^>]*x:Name=""SpeedGraphMaxText""[^>]*>");
        Assert.True(maxMatch.Success, "Missing SpeedGraphMaxText");
        Assert.Contains("HorizontalAlignment=\"Left\"", maxMatch.Value, StringComparison.Ordinal);
        Assert.Contains("60 s", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void StraightGraphLine_NoStepPoints()
    {
        var cs = ReadShellFile("DownloadProgressDialog.xaml.cs");
        Assert.DoesNotContain("steppedPoints", cs, StringComparison.Ordinal);
        Assert.DoesNotContain("prevY", cs, StringComparison.Ordinal);
    }

    [Fact]
    public void ResumableBadge_GatedByTerminalStates()
    {
        var cs = ReadShellFile("DownloadProgressDialog.xaml.cs");
        Assert.Contains("ShowResumableBadge", cs, StringComparison.Ordinal);
        Assert.Contains("ProgressDisplayState.Cancelled", cs, StringComparison.Ordinal);
    }

    [Fact]
    public void FailedView_HasKeptLineAndCopyError()
    {
        var xaml = ReadShellFile("DownloadProgressDialog.xaml");
        var cs = ReadShellFile("DownloadProgressDialog.xaml.cs");

        Assert.Contains("CopyErrorButton", xaml, StringComparison.Ordinal);
        Assert.Contains("loc.progress-copy-error", xaml, StringComparison.Ordinal);
        Assert.Contains("progress-failed-kept-resume-format", cs, StringComparison.Ordinal);
        Assert.Contains("OnCopyError", cs, StringComparison.Ordinal);
    }

    [Fact]
    public void WindowTitle_FollowsState()
    {
        var cs = ReadShellFile("DownloadProgressDialog.xaml.cs");
        Assert.Contains("StateTitleText", cs, StringComparison.Ordinal);
        Assert.Contains("StateTitleText(state)", cs, StringComparison.Ordinal);
    }

    [Fact]
    public void IconOnlyButtons_HaveToolTipAndAutomationName_All()
    {
        var xaml = ReadShellFile("DownloadProgressDialog.xaml");
        string[] keys =
        [
            "loc.open-folder",
            "loc.progress-copy-path",
            "loc.progress-copy-link",
            "loc.progress-copy-error"
        ];

        foreach (var key in keys)
        {
            var toolTipCount = Regex.Matches(xaml, Regex.Escape($"ToolTip=\"{{DynamicResource {key}}}\"")).Count;
            var autoNameCount = Regex.Matches(xaml, Regex.Escape($"AutomationProperties.Name=\"{{DynamicResource {key}}}\"")).Count;
            Assert.True(toolTipCount >= 1, $"Expected ToolTip using {key}");
            Assert.True(autoNameCount >= 1, $"Expected AutomationProperties.Name using {key}");
            Assert.True(Regex.Matches(xaml, Regex.Escape($"{{DynamicResource {key}}}")).Count >= 2,
                $"Expected at least 2 references for {key}");
        }
    }

    [Fact]
    public void ClampPositionToArea_BottomEdge100Percent()
    {
        var clamped = DownloadProgressDialog.ClampPositionToArea(737, 900, 460, 411, new Rect(0, 0, 1920, 1080));
        Assert.Equal(737, clamped.Left);
        Assert.Equal(669, clamped.Top);
    }

    [Fact]
    public void ClampPositionToArea_BottomRightEdge150Dip()
    {
        var area = new Rect(0, 0, 1280, 720);
        var bottomEdge = DownloadProgressDialog.ClampPositionToArea(730, 449, 460, 411, area);
        Assert.Equal(730, bottomEdge.Left);
        Assert.Equal(309, bottomEdge.Top);

        var bottomRight = DownloadProgressDialog.ClampPositionToArea(1000, 600, 460, 411, area);
        Assert.Equal(820, bottomRight.Left);
        Assert.Equal(309, bottomRight.Top);
    }

    [Fact]
    public void ClampPositionToArea_WindowLargerThanAreaCenters()
    {
        var clamped = DownloadProgressDialog.ClampPositionToArea(100, 100, 900, 700, new Rect(0, 0, 800, 600));
        Assert.Equal(-50, clamped.Left);
        Assert.Equal(-50, clamped.Top);
    }

    [Fact]
    public void PlacementClamp_WiredOnExpandTabAndDpi()
    {
        var dialogCs = ReadShellFile("DownloadProgressDialog.xaml.cs");
        Assert.Contains("DpiChanged", dialogCs, StringComparison.Ordinal);
        var clampCount = Regex.Matches(dialogCs, Regex.Escape("ClampToVisibleWorkArea(this)")).Count;
        Assert.True(clampCount >= 3, $"Expected >= 3 ClampToVisibleWorkArea(this) calls, found {clampCount}");
    }

    private static (string Dark, string Light) ParsePaletteEntry(string src, string key)
    {
        var match = Regex.Match(
            src,
            $@"\[""{Regex.Escape(key)}""\]\s*=\s*\(\s*""(#[0-9A-Fa-f]{{6,8}})""\s*,\s*""(#[0-9A-Fa-f]{{6,8}})""\s*\)");
        Assert.True(match.Success, $"Missing Palette entry for {key}");
        return (match.Groups[1].Value, match.Groups[2].Value);
    }

    private static double RelativeLuminance(string hex)
    {
        var rgb = hex.Length == 9 ? hex[3..] : hex[1..];
        static double Linear(byte channel)
        {
            var srgb = channel / 255.0;
            return srgb <= 0.03928 ? srgb / 12.92 : Math.Pow((srgb + 0.055) / 1.055, 2.4);
        }
        var r = Convert.ToByte(rgb[0..2], 16);
        var g = Convert.ToByte(rgb[2..4], 16);
        var b = Convert.ToByte(rgb[4..6], 16);
        return 0.2126 * Linear(r) + 0.7152 * Linear(g) + 0.0722 * Linear(b);
    }

    private static double ContrastRatio(string fgHex, string bgHex)
    {
        var l1 = RelativeLuminance(fgHex);
        var l2 = RelativeLuminance(bgHex);
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
    }

    [Fact]
    public void GraphLineBrush_ContrastAtLeast3To1BothThemes()
    {
        var themeCs = ReadShellFile("ThemeManager.cs");
        var graphLine = ParsePaletteEntry(themeCs, "GraphLineBrush");
        var surface2 = ParsePaletteEntry(themeCs, "Surface2Brush");

        var darkRatio = ContrastRatio(graphLine.Dark, surface2.Dark);
        var lightRatio = ContrastRatio(graphLine.Light, surface2.Light);

        Assert.True(darkRatio >= 3.0, $"Dark contrast {darkRatio:F2} < 3.0");
        Assert.True(lightRatio >= 3.0, $"Light contrast {lightRatio:F2} < 3.0");
    }

    [Fact]
    public void GraphUsesGraphLineBrush()
    {
        var dialogCs = ReadShellFile("DownloadProgressDialog.xaml.cs");
        Assert.Contains("GraphLineBrush", dialogCs, StringComparison.Ordinal);
    }

    private static bool AllTokenOccurrencesInsideIfDebug(string source, string token)
    {
        var lines = source.Split('\n');
        var stack = new Stack<string>();
        var foundCount = 0;

        foreach (var raw in lines)
        {
            var trimmed = raw.Trim();
            if (trimmed.StartsWith("#if ", StringComparison.Ordinal))
            {
                stack.Push(trimmed[4..].Trim());
                continue;
            }
            if (trimmed.StartsWith("#endif", StringComparison.Ordinal))
            {
                if (stack.Count > 0) stack.Pop();
                continue;
            }
            if (trimmed.Contains(token, StringComparison.Ordinal))
            {
                foundCount++;
                if (!stack.Contains("DEBUG"))
                {
                    return false;
                }
            }
        }

        return foundCount > 0;
    }

    [Fact]
    public void DebugPreview_IsDebugOnly()
    {
        var previewCs = ReadShellFile("MainWindow.DebugPreview.cs");
        var nonEmptyLines = previewCs
            .Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .ToList();
        Assert.Equal("#if DEBUG", nonEmptyLines[0]);
        Assert.Equal("#endif", nonEmptyLines[^1]);
        Assert.Contains("AutoSmokeStatePreview", previewCs, StringComparison.Ordinal);

        var appCs = ReadShellFile("App.xaml.cs");
        var ifDebugCount = Regex.Matches(appCs, @"^\s*#if\s+DEBUG\b", RegexOptions.Multiline).Count;
        Assert.True(ifDebugCount >= 2, $"Expected >= 2 #if DEBUG blocks in App.xaml.cs, found {ifDebugCount}");
        Assert.True(AllTokenOccurrencesInsideIfDebug(appCs, "smoke-state-preview"));
        Assert.True(AllTokenOccurrencesInsideIfDebug(appCs, "AutoSmokeStatePreview"));
    }

    [Fact]
    public void PowerLogger_IsDebugOnly()
    {
        var loggerCs = ReadShellFile(Path.Combine("Services", "TestPowerLogger.cs"));
        var nonEmptyLines = loggerCs
            .Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .ToList();
        Assert.Equal("#if DEBUG", nonEmptyLines[0]);
        Assert.Equal("#endif", nonEmptyLines[^1]);
        Assert.Contains("TestPowerLoggerExecutor", loggerCs, StringComparison.Ordinal);
        Assert.Contains("GANNET_TEST_POWER_LOG", loggerCs, StringComparison.Ordinal);

        var appCs = ReadShellFile("App.xaml.cs");
        Assert.Contains("#if DEBUG", appCs, StringComparison.Ordinal);
        Assert.True(AllTokenOccurrencesInsideIfDebug(appCs, "GANNET_TEST_POWER_LOGGER"));
        Assert.True(AllTokenOccurrencesInsideIfDebug(appCs, "TestPowerLoggerExecutor"));
    }

    [Fact]
    public void GraphStats_SingleSource()
    {
        var cs = ReadShellFile("DownloadProgressDialog.xaml.cs");
        Assert.Contains("PeakSpeed(_graphSamples)", cs, StringComparison.Ordinal);
        Assert.Contains("MeanSpeed(_graphSamples)", cs, StringComparison.Ordinal);
        Assert.DoesNotContain("_peakSpeed", cs, StringComparison.Ordinal);
    }

    [Fact]
    public void Graph_AverageDottedLineAndSpikeLabel()
    {
        var cs = ReadShellFile("DownloadProgressDialog.xaml.cs");
        Assert.Contains("StrokeDashArray", cs, StringComparison.Ordinal);
        Assert.Contains("spikeClipped", cs, StringComparison.Ordinal);
    }

    [Fact]
    public void DurationFormat_Unified()
    {
        var modelsCs = ReadShellFile("DownloadModels.cs");
        var dialogCs = ReadShellFile("DownloadProgressDialog.xaml.cs");
        Assert.Contains("FormatDurationShort", modelsCs, StringComparison.Ordinal);
        Assert.Contains("FormatDurationShort", dialogCs, StringComparison.Ordinal);
    }

    [Fact]
    public void HealthBadgeTooltip_Removed()
    {
        var mainXaml = ReadShellFile("MainWindow.xaml");
        Assert.DoesNotContain("health-badge-tooltip", mainXaml, StringComparison.Ordinal);
    }

    [Fact]
    public void QueuedStartNow_Wired()
    {
        var dialogCs = ReadShellFile("DownloadProgressDialog.xaml.cs");
        var managerCs = ReadShellFile("DownloadManager.cs");
        Assert.Contains("start-now", dialogCs, StringComparison.Ordinal);
        Assert.Contains("ProgressDisplayState.Queued", dialogCs, StringComparison.Ordinal);
        Assert.Contains("Start now", dialogCs, StringComparison.Ordinal);
        Assert.Contains("QueuePositionOf", managerCs, StringComparison.Ordinal);
    }

    [Fact]
    public void ReconnectingStatus_Wired()
    {
        var dialogCs = ReadShellFile("DownloadProgressDialog.xaml.cs");
        Assert.Contains("progress-reconnecting-status-format", dialogCs, StringComparison.Ordinal);
        Assert.Contains("$\"0 of", dialogCs, StringComparison.Ordinal);
        Assert.Contains("ReconnectAttempt", dialogCs, StringComparison.Ordinal);
    }

    [Fact]
    public void DurationUnification_PropertiesAndFormatLeft()
    {
        var propsCs = ReadShellFile("PropertiesDialog.xaml.cs");
        var modelsCs = ReadShellFile("DownloadModels.cs");
        Assert.Contains("FormatDurationShort", propsCs, StringComparison.Ordinal);
        Assert.True(
            Regex.Matches(modelsCs, Regex.Escape("FormatDurationShort")).Count >= 2,
            "Expected DownloadModels.cs to delegate both FormatSpan and FormatLeft to FormatDurationShort.");
    }

    [Fact]
    public void SeedingButtons_AndSeedModeCancelConfirm_Wired()
    {
        var cs = ReadShellFile("DownloadProgressDialog.xaml.cs");
        Assert.Contains("stop-seeding", cs, StringComparison.Ordinal);
        Assert.Contains("resume-seeding", cs, StringComparison.Ordinal);
        Assert.Contains("remove-ellipsis", cs, StringComparison.Ordinal);

        var onCancelStart = cs.IndexOf("private void OnCancelDownload(", StringComparison.Ordinal);
        var showConfirmStart = cs.IndexOf("private void ShowCancelConfirm(", StringComparison.Ordinal);
        var hideConfirmStart = cs.IndexOf("private void HideCancelConfirm(", StringComparison.Ordinal);
        Assert.True(onCancelStart >= 0 && showConfirmStart > onCancelStart && hideConfirmStart > showConfirmStart);

        var onCancelRegion = cs[onCancelStart..showConfirmStart];
        Assert.Contains("DownloadState.Seeding", onCancelRegion, StringComparison.Ordinal);
        Assert.Contains("seedMode: true", onCancelRegion, StringComparison.Ordinal);

        var showConfirmRegion = cs[showConfirmStart..hideConfirmStart];
        Assert.Contains("bool seedMode = false", showConfirmRegion, StringComparison.Ordinal);
        Assert.Contains("if (seedMode)", showConfirmRegion, StringComparison.Ordinal);
        var elseIfTorrent = showConfirmRegion.IndexOf("else if (torrent)", StringComparison.Ordinal);
        Assert.True(elseIfTorrent > 0);
        var seedModeBranch = showConfirmRegion[..elseIfTorrent];
        Assert.Contains("TorrentRemoveKeepButton.IsDefault = true", seedModeBranch, StringComparison.Ordinal);
        Assert.Contains("keep-seeding", seedModeBranch, StringComparison.Ordinal);
    }

    [Fact]
    public void ResumableBadge_ExcludesSeedingAndCompleted()
    {
        var cs = ReadShellFile("DownloadProgressDialog.xaml.cs");
        var start = cs.IndexOf("private bool ShowResumableBadge(", StringComparison.Ordinal);
        var end = cs.IndexOf("private static string StateTitleText(", StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start);

        var region = cs[start..end];
        Assert.Contains("ProgressDisplayState.Seeding", region, StringComparison.Ordinal);
        Assert.Contains("ProgressDisplayState.Completed", region, StringComparison.Ordinal);
        Assert.Contains("ProgressDisplayState.Cancelled", region, StringComparison.Ordinal);
    }

    [Fact]
    public void ComposeTelemetry_OneLineStatus_ForSeedingQueuedReconnectingFinalizing()
    {
        var cs = ReadShellFile("DownloadProgressDialog.xaml.cs");
        var xaml = ReadShellFile("DownloadProgressDialog.xaml");
        Assert.DoesNotContain("TorrentLineText", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("TorrentLineText", cs, StringComparison.Ordinal);

        var start = cs.IndexOf("private string ComposeTelemetry(", StringComparison.Ordinal);
        var end = cs.IndexOf("private Brush BrushForState(", StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start);
        var body = cs[start..end];

        static string ExtractImmediateJoinNonEmptyArgs(string source, string armMarker)
        {
            var armIdx = source.IndexOf(armMarker, StringComparison.Ordinal);
            Assert.True(armIdx >= 0, $"Missing {armMarker}");
            var callIdx = source.IndexOf("JoinNonEmpty(", armIdx, StringComparison.Ordinal);
            Assert.True(callIdx >= 0, $"Missing JoinNonEmpty( after {armMarker}");
            var openParen = callIdx + "JoinNonEmpty".Length;
            var depth = 0;
            for (var i = openParen; i < source.Length; i++)
            {
                if (source[i] == '(') depth++;
                else if (source[i] == ')')
                {
                    depth--;
                    if (depth == 0)
                    {
                        return source[(openParen + 1)..i];
                    }
                }
            }
            Assert.Fail($"Unbalanced parentheses in JoinNonEmpty for {armMarker}");
            return string.Empty;
        }

        var queuedArgs = ExtractImmediateJoinNonEmptyArgs(body, "ProgressDisplayState.Queued =>");
        Assert.DoesNotContain("sizePart", queuedArgs, StringComparison.Ordinal);

        var reconnectingArgs = ExtractImmediateJoinNonEmptyArgs(body, "ProgressDisplayState.Reconnecting =>");
        Assert.DoesNotContain("sizePart", reconnectingArgs, StringComparison.Ordinal);

        var finalizingIdx = body.IndexOf("ProgressDisplayState.Finalizing =>", StringComparison.Ordinal);
        var pausedIdx = body.IndexOf("ProgressDisplayState.Paused =>", StringComparison.Ordinal);
        Assert.True(finalizingIdx >= 0 && pausedIdx > finalizingIdx);
        var finalizingArm = body[finalizingIdx..pausedIdx];
        Assert.Contains("progress-verifying", finalizingArm, StringComparison.Ordinal);
        Assert.DoesNotContain("sizePart", finalizingArm, StringComparison.Ordinal);

        var seedingIdx = body.IndexOf("ProgressDisplayState.Seeding =>", StringComparison.Ordinal);
        Assert.True(seedingIdx >= 0);
        var seedingEnd = body.IndexOf("_ => sizePart", seedingIdx, StringComparison.Ordinal);
        Assert.True(seedingEnd > seedingIdx);
        var seedingArm = body[seedingIdx..seedingEnd];
        Assert.Contains("progress-seeding-status-format", seedingArm, StringComparison.Ordinal);
        Assert.DoesNotContain("sizePart", seedingArm, StringComparison.Ordinal);
    }

    [Fact]
    public void DetailsDrawer_TorrentOnlyRowsAndMagnetTracker_Wired()
    {
        var xaml = ReadShellFile("DownloadProgressDialog.xaml");
        var cs = ReadShellFile("DownloadProgressDialog.xaml.cs");

        Assert.Contains("x:Name=\"SourceLinkLabel\"", xaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"SourceLinkRow\"", xaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"ConnectionsLabel\"", xaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"MagnetTrackerRow\"", xaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"MagnetTrackerLabelText\"", xaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"MagnetTrackerValueText\"", xaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"CopyMagnetTrackerButton\"", xaml, StringComparison.Ordinal);
        Assert.Contains("loc.progress-connected-peers", xaml, StringComparison.Ordinal);

        Assert.Contains("MagnetLink.IsMagnet", cs, StringComparison.Ordinal);
        Assert.Contains("TorrentPeerInspector.RedactUrlForDisplay", cs, StringComparison.Ordinal);
        Assert.Contains("OnCopyMagnetTracker", cs, StringComparison.Ordinal);
    }

    [Fact]
    public void ProgressStateTokens_PresentInThemeManagerAndObsidian()
    {
        var themeCs = ReadShellFile("ThemeManager.cs");
        var obsidianXaml = ReadShellFile(Path.Combine("Themes", "Obsidian.xaml"));

        var expected = new (string Key, string Dark, string Light)[]
        {
            ("ProgressPausedBrush", "#FFE7B45C", "#FF8A5A00"),
            ("ProgressReconnectingBrush", "#FFE7B45C", "#FF8A5A00"),
            ("ProgressVerifyingBrush", "#FFF2F4F7", "#FF1D4ED8"),
            ("ProgressFailedBrush", "#FFF17A82", "#FFC42131"),
            ("ProgressCompleteBrush", "#FF34D399", "#FF047857"),
            ("ProgressStalledBrush", "#FFF2A93A", "#FF8F5400")
        };

        foreach (var (key, dark, light) in expected)
        {
            var (actualDark, actualLight) = ParsePaletteEntry(themeCs, key);
            Assert.Equal(dark, actualDark);
            Assert.Equal(light, actualLight);
            Assert.Contains($"x:Key=\"{key}\"", obsidianXaml, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ProgressStateBrushes_ContrastAtLeast3To1BothThemes()
    {
        var themeCs = ReadShellFile("ThemeManager.cs");
        var surface2 = ParsePaletteEntry(themeCs, "Surface2Brush");
        string[] keys =
        [
            "ProgressPausedBrush",
            "ProgressReconnectingBrush",
            "ProgressVerifyingBrush",
            "ProgressFailedBrush",
            "ProgressCompleteBrush"
        ];

        foreach (var key in keys)
        {
            var entry = ParsePaletteEntry(themeCs, key);
            var darkRatio = ContrastRatio(entry.Dark, surface2.Dark);
            var lightRatio = ContrastRatio(entry.Light, surface2.Light);
            Assert.True(darkRatio >= 3.0, $"{key} dark contrast {darkRatio:F2} < 3.0");
            Assert.True(lightRatio >= 3.0, $"{key} light contrast {lightRatio:F2} < 3.0");
        }
    }

    [Fact]
    public void VerifyingState_UsesAccentBrushAndLocksPauseButton()
    {
        var cs = ReadShellFile("DownloadProgressDialog.xaml.cs");

        var brushStart = cs.IndexOf("private Brush BrushForState(", StringComparison.Ordinal);
        var brushEnd = cs.IndexOf("private Brush ResolveMutedBrush(", StringComparison.Ordinal);
        Assert.True(brushStart >= 0 && brushEnd > brushStart);
        var brushMethod = cs[brushStart..brushEnd];

        var finalizingIdx = brushMethod.IndexOf("ProgressDisplayState.Finalizing =>", StringComparison.Ordinal);
        var stalledIdx = brushMethod.IndexOf("ProgressDisplayState.Stalled =>", StringComparison.Ordinal);
        Assert.True(finalizingIdx >= 0 && stalledIdx > finalizingIdx);
        var finalizingArm = brushMethod[finalizingIdx..stalledIdx];
        Assert.Contains("ProgressVerifyingBrush", finalizingArm, StringComparison.Ordinal);
        Assert.DoesNotContain("PausedGradient", finalizingArm, StringComparison.Ordinal);

        var pauseStart = cs.IndexOf("PauseButton.IsEnabled =", StringComparison.Ordinal);
        var cancelStart = cs.IndexOf("if (state == ProgressDisplayState.Seeding)", pauseStart, StringComparison.Ordinal);
        Assert.True(pauseStart >= 0 && cancelStart > pauseStart);
        var pauseBlock = cs[pauseStart..cancelStart];
        var pauseEnd = pauseBlock.IndexOf(';') + 1;
        Assert.True(pauseEnd > 0);
        var pauseEnabledExpr = pauseBlock[..pauseEnd];
        Assert.DoesNotContain("Finalizing", pauseEnabledExpr, StringComparison.Ordinal);
    }

    [Fact]
    public void ReconnectPulse_AndPauseButtonShowOnDisabled_Present()
    {
        var cs = ReadShellFile("DownloadProgressDialog.xaml.cs");
        Assert.Contains("UpdateReconnectPulse", cs, StringComparison.Ordinal);
        Assert.Contains("DoubleAnimation", cs, StringComparison.Ordinal);
        Assert.Contains("AutoReverse = true", cs, StringComparison.Ordinal);
        Assert.Contains("RepeatBehavior.Forever", cs, StringComparison.Ordinal);
        Assert.Contains("SineEase", cs, StringComparison.Ordinal);

        var xaml = ReadShellFile("DownloadProgressDialog.xaml");
        var pauseMatch = Regex.Match(xaml, @"<Button\b[^>]*x:Name=""PauseButton""[^>]*>");
        Assert.True(pauseMatch.Success, "Missing PauseButton");
        Assert.Contains("ToolTipService.ShowOnDisabled=\"True\"", pauseMatch.Value, StringComparison.Ordinal);
    }

    [Fact]
    public void TorrentSpeedGraph_UploadLineLegendScaleAndBorderSpikeLabel_Wired()
    {
        var cs = ReadShellFile("DownloadProgressDialog.xaml.cs");
        Assert.Contains("_uploadSamples", cs, StringComparison.Ordinal);
        Assert.Contains("ProgressUploadBrush", cs, StringComparison.Ordinal);
        Assert.Contains("SpeedGraphLegend", cs, StringComparison.Ordinal);
        Assert.Contains("progress-speed-scale-format", cs, StringComparison.Ordinal);

        var spikeStart = cs.IndexOf("if (spikeClipped)", StringComparison.Ordinal);
        var spikeEnd = cs.IndexOf("private void ShowTerminal(", spikeStart, StringComparison.Ordinal);
        Assert.True(spikeStart >= 0 && spikeEnd > spikeStart);
        var spikeRegion = cs[spikeStart..spikeEnd];
        Assert.Contains("new Border", spikeRegion, StringComparison.Ordinal);
        Assert.Contains("Surface2Brush", spikeRegion, StringComparison.Ordinal);

        var xaml = ReadShellFile("DownloadProgressDialog.xaml");
        Assert.Contains("UploadLimitRow", xaml, StringComparison.Ordinal);
        Assert.Contains("loc.upload-limit-label", xaml, StringComparison.Ordinal);
        Assert.Contains("SpeedGraphLegend", xaml, StringComparison.Ordinal);
        Assert.Contains("UploadLegendSwatch", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void TorrentLiveUploadLimit_AndUploadToken_Wired()
    {
        var managerCs = ReadShellFile("DownloadManager.cs");
        var methodStart = managerCs.IndexOf("public void SetRowUploadLimit(", StringComparison.Ordinal);
        var methodEnd = managerCs.IndexOf("internal async Task<string> ApplyLiveTorrentSettingsAsync(", methodStart, StringComparison.Ordinal);
        Assert.True(methodStart >= 0 && methodEnd > methodStart);
        var methodRegion = managerCs[methodStart..methodEnd];
        Assert.Contains("SetRowUploadLimit", methodRegion, StringComparison.Ordinal);
        Assert.Contains("ApplyPerTorrentLivePushAsync", methodRegion, StringComparison.Ordinal);

        var mainCs = ReadShellFile("MainWindow.xaml.cs");
        Assert.Contains("setUploadLimit", mainCs, StringComparison.Ordinal);

        var themeCs = ReadShellFile("ThemeManager.cs");
        var uploadBrush = ParsePaletteEntry(themeCs, "ProgressUploadBrush");
        Assert.Equal("#FF6FD9B4", uploadBrush.Dark);
        Assert.Equal("#FF047857", uploadBrush.Light);

        var obsidianXaml = ReadShellFile(Path.Combine("Themes", "Obsidian.xaml"));
        Assert.Contains("x:Key=\"ProgressUploadBrush\"", obsidianXaml, StringComparison.Ordinal);
    }

    [Fact]
    public void SourceContracts_DebugPreviewHasDeterministicVerifyingSeedingAndGraphStates()
    {
        var previewCs = ReadShellFile("MainWindow.DebugPreview.cs");
        Assert.Contains("case \"verifying\"", previewCs, StringComparison.Ordinal);
        Assert.Contains("case \"graph\"", previewCs, StringComparison.Ordinal);
        Assert.Contains("NotePhase(\"Verifying checksum", previewCs, StringComparison.Ordinal);
        Assert.Contains("row.NoteProgress(totalBytes, totalBytes)", previewCs, StringComparison.Ordinal);
        Assert.Contains("NoteTorrentSwarm(48_200", previewCs, StringComparison.Ordinal);
        Assert.Contains("SeedPreviewGraphSamples", previewCs, StringComparison.Ordinal);
        Assert.Contains("SpeedTabRadio.IsChecked = true", previewCs, StringComparison.Ordinal);
        Assert.Contains("graphDownloadSamples[44] = 1_720_000", previewCs, StringComparison.Ordinal);
    }

    [Fact]
    public void SourceContracts_PreviewGraphFreezeAndSeedAreDebugOnly()
    {
        var dialogCs = ReadShellFile("DownloadProgressDialog.xaml.cs");
        Assert.Contains("_previewGraphFrozen", dialogCs, StringComparison.Ordinal);
        Assert.Contains("SeedPreviewGraphSamples", dialogCs, StringComparison.Ordinal);

        string[] needles =
        [
            "if (_previewGraphFrozen) return;",
            "private bool _previewGraphFrozen;",
            "internal void SeedPreviewGraphSamples("
        ];

        foreach (var needle in needles)
        {
            var idx = dialogCs.IndexOf(needle, StringComparison.Ordinal);
            Assert.True(idx >= 0, $"Missing '{needle}' in DownloadProgressDialog.xaml.cs");

            var ifDebugIdx = dialogCs.LastIndexOf("#if DEBUG", idx, StringComparison.Ordinal);
            Assert.True(ifDebugIdx >= 0, $"Missing #if DEBUG before '{needle}'");

            var endIfBefore = dialogCs.IndexOf("#endif", ifDebugIdx, idx - ifDebugIdx, StringComparison.Ordinal);
            Assert.True(endIfBefore < 0, $"Found #endif closing DEBUG region before '{needle}'");

            var endIfAfter = dialogCs.IndexOf("#endif", idx, StringComparison.Ordinal);
            Assert.True(endIfAfter > idx, $"Missing #endif after '{needle}'");
        }
    }

    [Fact]
    public void SeedingDetailsRows_AndTorrentAwareAfterTab_Wired()
    {
        var xaml = ReadShellFile("DownloadProgressDialog.xaml");
        Assert.Contains("x:Name=\"ActiveTimeLabel\"", xaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"TorrentUploadedValueText\"", xaml, StringComparison.Ordinal);
        Assert.Contains("loc.progress-seeds-swarm", xaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"SeedGoalReadOnlyRow\"", xaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"AfterDownloadLabel\"", xaml, StringComparison.Ordinal);
        Assert.Contains("loc.progress-when-seeding-finishes", xaml, StringComparison.Ordinal);

        var cs = ReadShellFile("DownloadProgressDialog.xaml.cs");

        var activeStart = cs.IndexOf("ActiveTimeLabel.Text =", StringComparison.Ordinal);
        var elapsedStart = cs.IndexOf("ElapsedValueText.Text =", activeStart, StringComparison.Ordinal);
        Assert.True(activeStart >= 0 && elapsedStart > activeStart);
        var activeRegion = cs[activeStart..elapsedStart];
        Assert.Contains("ProgressDisplayState.Seeding", activeRegion, StringComparison.Ordinal);
        Assert.Contains("seeding-time", activeRegion, StringComparison.Ordinal);

        var uploadedLineStart = cs.IndexOf("TorrentUploadedValueText.Text =", StringComparison.Ordinal);
        Assert.True(uploadedLineStart >= 0);
        var uploadedLineEnd = cs.IndexOf(';', uploadedLineStart);
        Assert.True(uploadedLineEnd > uploadedLineStart);
        var uploadedExpr = cs[uploadedLineStart..uploadedLineEnd];
        Assert.Contains("PriorSessionUploadedBytes", uploadedExpr, StringComparison.Ordinal);
        Assert.Contains("TorrentUploadedBytes", uploadedExpr, StringComparison.Ordinal);

        var afterLabelStart = cs.IndexOf("AfterDownloadLabel.Text =", StringComparison.Ordinal);
        var afterTagStart = cs.IndexOf("var afterTag =", afterLabelStart, StringComparison.Ordinal);
        Assert.True(afterLabelStart >= 0 && afterTagStart > afterLabelStart);
        var afterRegion = cs[afterLabelStart..afterTagStart];
        Assert.Contains("progress-when-download-finishes-before-seeding", afterRegion, StringComparison.Ordinal);
        Assert.Contains("TorrentSeedGoalText", afterRegion, StringComparison.Ordinal);
        Assert.Contains("SeedGoalReadOnlyRow.Visibility", afterRegion, StringComparison.Ordinal);
    }

    [Fact]
    public void SourceContracts_DebugPreviewHoldAndAfterStateWired()
    {
        var appCs = ReadShellFile("App.xaml.cs");
        Assert.Contains("smoke-state-preview-hold", appCs, StringComparison.Ordinal);
        Assert.Contains("previewHold", appCs, StringComparison.Ordinal);
        Assert.Contains(
            "AutoSmokeStatePreview(previewState ?? \"downloading\", previewDpi, previewPng!, previewExpanded, previewHold)",
            appCs,
            StringComparison.Ordinal);
        Assert.True(AllTokenOccurrencesInsideIfDebug(appCs, "smoke-state-preview-hold"));
        Assert.True(AllTokenOccurrencesInsideIfDebug(appCs, "previewHold"));

        var previewCs = ReadShellFile("MainWindow.DebugPreview.cs");
        Assert.Contains("bool hold = false", previewCs, StringComparison.Ordinal);
        Assert.Contains("AfterTabRadio.IsChecked = true", previewCs, StringComparison.Ordinal);
        Assert.Contains("if (!hold)", previewCs, StringComparison.Ordinal);
        Assert.Contains("case \"after\"", previewCs, StringComparison.Ordinal);
        Assert.Contains("TorrentJobOptionsSnapshot", previewCs, StringComparison.Ordinal);
    }
}
