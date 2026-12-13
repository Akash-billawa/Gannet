using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Gannet.Shell.Tests;

// TASK 0.82 (F19 / SLICE 2): production driver wiring pins for Smart Scheduler.
// Verifies SettingsService enables ScheduleWindowEngine after the C1 apply chain is wired,
// drives OnTick() via a 60 s System.Threading.Timer (no DispatcherTimer), disposes
// timer + engine, and MainWindow.PowerBroadcastWndProc calls OnPowerResume().
public sealed class SchedulerDriverWiringTests
{
    [SkippableFact]
    public void SettingsService_EnablesSchedulerAfterC1ApplyChainIsWired()
    {
        var source = ReadRepoFile("src", "Gannet.Shell", "SettingsService.cs");

        var subscribedIdx = source.IndexOf("CapsResolver.EffectiveCapsChanged += OnEffectiveCapsChanged;", StringComparison.Ordinal);
        var capsTimerIdx = source.IndexOf("_capsApplyTimer = new System.Threading.Timer(", StringComparison.Ordinal);
        var enabledIdx = source.IndexOf("Scheduler.Enabled = true;", StringComparison.Ordinal);

        Assert.True(subscribedIdx >= 0, "Expected C1 EffectiveCapsChanged subscription.");
        Assert.True(capsTimerIdx > subscribedIdx, "Expected _capsApplyTimer created after subscription.");
        Assert.True(enabledIdx > capsTimerIdx, "Scheduler.Enabled = true must occur after C1 apply chain is wired.");
        Assert.DoesNotContain("GANNET_TEST_SCHEDULER_ENABLE", source, StringComparison.Ordinal);
        Assert.Contains("Stopwatch.StartNew()", source, StringComparison.Ordinal);
    }

    [SkippableFact]
    public void SettingsService_DrivesOnTickVia60SecondThreadingTimer_WithoutDispatcherTimer()
    {
        var source = ReadRepoFile("src", "Gannet.Shell", "SettingsService.cs");

        Assert.Contains("private readonly System.Threading.Timer _schedulerTimer;", source, StringComparison.Ordinal);
        Assert.Contains("_schedulerTimer = new System.Threading.Timer(", source, StringComparison.Ordinal);
        Assert.Contains("Scheduler.OnTick()", source, StringComparison.Ordinal);
        Assert.Contains("TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(60)", source, StringComparison.Ordinal);
        Assert.DoesNotContain("new DispatcherTimer", source, StringComparison.Ordinal);
    }

    [SkippableFact]
    public void SettingsService_Dispose_DisposesSchedulerTimerAndEngine()
    {
        var source = ReadRepoFile("src", "Gannet.Shell", "SettingsService.cs");
        var disposeBody = ExtractMethodBlock(source, "public void Dispose()");

        Assert.Contains("_schedulerTimer.Dispose();", disposeBody, StringComparison.Ordinal);
        Assert.Contains("Scheduler.Dispose();", disposeBody, StringComparison.Ordinal);
    }

    [SkippableFact]
    public void MainWindow_PowerBroadcastWndProc_CallsSchedulerOnPowerResume()
    {
        var source = ReadRepoFile("src", "Gannet.Shell", "MainWindow.xaml.cs");
        var wndProc = ExtractMethodBlock(source, "private IntPtr PowerBroadcastWndProc(");

        Assert.Contains("PBT_APMRESUMESUSPEND || code == PBT_APMRESUMEAUTOMATIC", wndProc, StringComparison.Ordinal);
        Assert.Contains("Dispatcher.BeginInvoke", wndProc, StringComparison.Ordinal);
        Assert.Contains("App.Core.Schedules.NotifySystemResumedAsync()", wndProc, StringComparison.Ordinal);
        Assert.Contains("_liveSettings?.Scheduler.OnPowerResume()", wndProc, StringComparison.Ordinal);
        Assert.Contains("catch", wndProc, StringComparison.Ordinal);
        Assert.DoesNotContain("DispatcherTimer", wndProc, StringComparison.Ordinal);
    }

    [SkippableFact]
    public void EvaluateQueue_UsesCalculatorAndNewFields()
    {
        var source = ReadRepoFile("src", "Gannet.Shell", "QueueScheduler.cs");

        Assert.Contains("QueueWindowCalculator.GetWindows", source, StringComparison.Ordinal);
        Assert.Contains("def.SchedulePaused", source, StringComparison.Ordinal);
        Assert.Contains("MissedPolicy", source, StringComparison.Ordinal);
        Assert.Contains("SKIP_MISSED", source, StringComparison.Ordinal);
        Assert.Contains("DontRunOnMetered", source, StringComparison.Ordinal);
        Assert.Contains("METERED_SKIP", source, StringComparison.Ordinal);
    }

    [SkippableFact]
    public void RetryDelay_IsPerQueue()
    {
        var source = ReadRepoFile("src", "Gannet.Shell", "QueueScheduler.cs");
        var block = ExtractMethodBlock(source, "private void HandleQueueRowFinished(");

        Assert.Contains("RetryDelaySeconds", block, StringComparison.Ordinal);
    }

    [SkippableFact]
    public void PowerAfterActionsUseCountdownGuard()
    {
        var source = ReadRepoFile("src", "Gannet.Shell", "QueueScheduler.cs");
        var block = ExtractMethodBlock(source, "private void RunQueueAfterAction(");

        Assert.Contains("RequestPowerActionAsync", block, StringComparison.Ordinal);
        Assert.Contains("AFTER_ACTION_COUNTDOWN", block, StringComparison.Ordinal);
    }

    [SkippableFact]
    public void WakeScheduleReturnsBoolAndLogsBlocked()
    {
        var wakeSource = ReadRepoFile("src", "Gannet.Shell", "WakeTimerService.cs");
        var schedulerSource = ReadRepoFile("src", "Gannet.Shell", "QueueScheduler.cs");

        Assert.Contains("public bool Schedule", wakeSource, StringComparison.Ordinal);
        Assert.Contains("WAKE_BLOCKED", schedulerSource, StringComparison.Ordinal);
    }

    [SkippableFact]
    public void KeepAwakeWired()
    {
        var source = ReadRepoFile("src", "Gannet.Shell", "QueueScheduler.cs");

        Assert.Contains("SetThreadExecutionState", source, StringComparison.Ordinal);
        Assert.Contains("KeepAwakeWhileRunning", source, StringComparison.Ordinal);
    }

    private static string ExtractMethodBlock(string source, string signatureStart)
    {
        var start = source.IndexOf(signatureStart, StringComparison.Ordinal);
        Assert.True(start >= 0, "Method signature not found: " + signatureStart);

        var braceStart = source.IndexOf('{', start);
        Assert.True(braceStart >= 0, "Method opening brace not found: " + signatureStart);

        var depth = 0;
        for (var i = braceStart; i < source.Length; i++)
        {
            if (source[i] == '{') depth++;
            else if (source[i] == '}')
            {
                depth--;
                if (depth == 0)
                    return source.Substring(start, i - start + 1);
            }
        }
        throw new InvalidOperationException("Unbalanced braces for method: " + signatureStart);
    }

    private static string ReadRepoFile(params string[] parts)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            var candidate = Path.Combine(new[] { d.FullName }.Concat(parts).ToArray());
            if (File.Exists(candidate)) return File.ReadAllText(candidate);
        }
        if (parts.Length > 0 && parts[0] == "docs")
            throw Xunit.Sdk.SkipException.ForSkip("Internal documentation not present in this checkout: " + string.Join("/", parts));
        throw new FileNotFoundException("repo file not found: " + string.Join("/", parts));
    }
}
