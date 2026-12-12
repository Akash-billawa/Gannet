using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Gannet.Shell.Tests;

public class InterruptionQueueGroupingTests
{
    private sealed class FakeInterruptionProvider : IUserInterruptionStateProvider
    {
        public UserInterruptionKind State { get; set; }
        public UserInterruptionKind GetState() => State;
    }

    private static string ShellRootDir =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Gannet.Shell"));

    private static string ReadShellFile(string relativePath) =>
        File.ReadAllText(Path.Combine(ShellRootDir, relativePath));

    private static DownloadRow MakeRow(string name) => new()
    {
        Url = "https://example.com/" + name,
        TargetPath = @"C:\dl\" + name
    };

    private static bool ShouldQueue(AppSettings settings, IUserInterruptionStateProvider provider) =>
        settings.SilencePopupsWhenBusy && provider.GetState() != UserInterruptionKind.None;

    [Fact]
    public void QunsMapping_AllValues()
    {
        // Real QUERY_USER_NOTIFICATION_STATE values (1-based).
        Assert.Equal(UserInterruptionKind.None, UserInterruptionMapping.FromQuns(1)); // NOT_PRESENT
        Assert.Equal(UserInterruptionKind.Busy, UserInterruptionMapping.FromQuns(2)); // BUSY
        Assert.Equal(UserInterruptionKind.FullScreen, UserInterruptionMapping.FromQuns(3)); // RUNNING_D3D_FULL_SCREEN
        Assert.Equal(UserInterruptionKind.Presentation, UserInterruptionMapping.FromQuns(4)); // PRESENTATION_MODE
        Assert.Equal(UserInterruptionKind.None, UserInterruptionMapping.FromQuns(5)); // ACCEPTS_NOTIFICATIONS
        Assert.Equal(UserInterruptionKind.DoNotDisturb, UserInterruptionMapping.FromQuns(6)); // QUIET_TIME
        Assert.Equal(UserInterruptionKind.Busy, UserInterruptionMapping.FromQuns(7)); // APP

        // An unknown or failed value must not silence notifications.
        Assert.Equal(UserInterruptionKind.None, UserInterruptionMapping.FromQuns(0));
        Assert.Equal(UserInterruptionKind.None, UserInterruptionMapping.FromQuns(99));

        Assert.Equal(UserInterruptionKind.FullScreen, UserInterruptionMapping.Combine(UserInterruptionKind.None, true));
        Assert.Equal(UserInterruptionKind.Busy, UserInterruptionMapping.Combine(UserInterruptionKind.Busy, false));
        Assert.Equal(UserInterruptionKind.None, UserInterruptionMapping.Combine(UserInterruptionKind.None, false));
    }

    [Fact]
    public void Grouping_TwentyCompletionsInBurst_OneNotice()
    {
        var now = new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);
        var buffer = new GroupedNoticeBuffer(() => now);

        for (var i = 0; i < 20; i++)
        {
            buffer.AddCompletion(MakeRow($"file-{i}.zip"));
        }

        Assert.Equal(20, buffer.PendingCompletionCount);

        var completionCallbacks = 0;
        IReadOnlyList<DownloadRow>? flushedRows = null;

        now = now.AddSeconds(4);
        var flushedEarly = buffer.FlushDue(
            rows =>
            {
                completionCallbacks++;
                flushedRows = rows;
            },
            (_, _) => { });

        Assert.False(flushedEarly);
        Assert.Equal(0, completionCallbacks);

        now = now.AddSeconds(1);
        var flushedAtWindow = buffer.FlushDue(
            rows =>
            {
                completionCallbacks++;
                flushedRows = rows;
            },
            (_, _) => { });

        Assert.True(flushedAtWindow);
        Assert.Equal(1, completionCallbacks);
        Assert.NotNull(flushedRows);
        Assert.Equal(20, flushedRows!.Count);
        Assert.Equal(0, buffer.PendingCompletionCount);

        var notice = GroupedNoticeBuffer.FormatCompletionNotice(flushedRows);
        Assert.Contains("20", notice, StringComparison.Ordinal);
    }

    [Fact]
    public void Grouping_SingleCompletion_KeepsFinishedFormat()
    {
        var now = new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);
        var buffer = new GroupedNoticeBuffer(() => now);
        var row = MakeRow("archive.tar.gz");
        buffer.AddCompletion(row);

        now = now.Add(GroupedNoticeBuffer.GroupWindow);
        IReadOnlyList<DownloadRow>? flushedRows = null;
        var flushed = buffer.FlushDue(
            rows => flushedRows = rows,
            (_, _) => { });

        Assert.True(flushed);
        Assert.NotNull(flushedRows);
        Assert.Equal($"Finished: {row.FileNameText}", GroupedNoticeBuffer.FormatCompletionNotice(flushedRows!));
    }

    [Fact]
    public void Grouping_Errors_SingleReasonVsCount()
    {
        var now = new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);
        var singleBuffer = new GroupedNoticeBuffer(() => now);
        var errRow = MakeRow("broken.iso");
        singleBuffer.AddError(errRow, "network gone");

        now = now.Add(GroupedNoticeBuffer.GroupWindow);
        string? singleFormatted = null;
        Assert.True(singleBuffer.FlushDue(
            _ => { },
            (rows, reasons) => singleFormatted = GroupedNoticeBuffer.FormatErrorNotice(rows, reasons)));

        Assert.NotNull(singleFormatted);
        Assert.Contains(errRow.FileNameText, singleFormatted!, StringComparison.Ordinal);
        Assert.Contains("network gone", singleFormatted!, StringComparison.Ordinal);

        var multiBuffer = new GroupedNoticeBuffer(() => now);
        multiBuffer.AddError(MakeRow("a.bin"), "err1");
        multiBuffer.AddError(MakeRow("b.bin"), "err2");
        multiBuffer.AddError(MakeRow("c.bin"), "err3");

        now = now.Add(GroupedNoticeBuffer.GroupWindow);
        string? multiFormatted = null;
        Assert.True(multiBuffer.FlushDue(
            _ => { },
            (rows, reasons) => multiFormatted = GroupedNoticeBuffer.FormatErrorNotice(rows, reasons)));

        Assert.NotNull(multiFormatted);
        Assert.Contains("3", multiFormatted!, StringComparison.Ordinal);
    }

    [Fact]
    public void Grouping_DedupesSameRow()
    {
        var now = new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);
        var buffer = new GroupedNoticeBuffer(() => now);
        var row = MakeRow("dup.bin");

        buffer.AddCompletion(row);
        buffer.AddCompletion(row);
        Assert.Equal(1, buffer.PendingCompletionCount);

        buffer.AddError(row, "first reason");
        buffer.AddError(row, "second reason");
        Assert.Equal(1, buffer.PendingErrorCount);
    }

    [Fact]
    public void Queue_BusyStartEnd_ReleasesOneSummary()
    {
        var settings = new AppSettings();
        var provider = new FakeInterruptionProvider { State = UserInterruptionKind.FullScreen };
        var queue = new BackgroundNotificationQueue();
        var buffer = new GroupedNoticeBuffer();
        var summaries = new List<string>();

        for (var i = 0; i < 20; i++)
        {
            var row = MakeRow($"item-{i}.zip");
            if (ShouldQueue(settings, provider))
            {
                queue.EnqueueCompletion(row);
            }
            else
            {
                buffer.AddCompletion(row);
            }
        }

        Assert.Equal(20, queue.PendingCount);
        Assert.Empty(summaries);

        provider.State = UserInterruptionKind.None;
        if (!ShouldQueue(settings, provider) && !queue.IsEmpty)
        {
            var drained = queue.Drain();
            summaries.Add(BackgroundNotificationQueue.FormatSummary(drained));
        }

        Assert.Single(summaries);
        Assert.Contains("20", summaries[0], StringComparison.Ordinal);
        Assert.Equal(0, queue.PendingCount);
    }

    [Fact]
    public void Queue_BusyAtAppStart_HoldsUntilFree()
    {
        var settings = new AppSettings();
        var provider = new FakeInterruptionProvider { State = UserInterruptionKind.FullScreen };
        var queue = new BackgroundNotificationQueue();

        Assert.True(ShouldQueue(settings, provider));
        queue.EnqueueCompletion(MakeRow("done.zip"));
        queue.EnqueueError(MakeRow("fail.zip"), "timeout");
        queue.EnqueueTip();

        Assert.Equal(3, queue.PendingCount);

        provider.State = UserInterruptionKind.None;
        Assert.False(ShouldQueue(settings, provider));

        var drained = queue.Drain();
        var summary = BackgroundNotificationQueue.FormatSummary(drained);
        var lines = summary.Split(Environment.NewLine);

        Assert.Equal(3, lines.Length);
        Assert.Contains("Finished", lines[0], StringComparison.Ordinal);
        Assert.Contains("Failed", lines[1], StringComparison.Ordinal);
        Assert.Contains("Tip of the day", lines[2], StringComparison.Ordinal);
        Assert.Equal(0, queue.PendingCount);
    }

    [Fact]
    public void Queue_DrainPrunesStale()
    {
        var queue = new BackgroundNotificationQueue();
        var rowA = MakeRow("stale.bin");
        var rowB = MakeRow("fresh.bin");

        queue.EnqueueCompletion(rowA);
        queue.EnqueueCompletion(rowB);

        var drained = queue.Drain(e => e.Row != rowA);

        var single = Assert.Single(drained);
        Assert.Same(rowB, single.Row);
        Assert.Equal(0, queue.PendingCount);
    }

    [Fact]
    public void Queue_ClipboardAndUpdateLines()
    {
        var queue = new BackgroundNotificationQueue();
        queue.EnqueueClipboard("https://example.com/1.zip");
        queue.EnqueueClipboard("https://example.com/2.zip");
        queue.EnqueueUpdate("v9 available");

        var summary = BackgroundNotificationQueue.FormatSummary(queue.Drain());

        Assert.Contains("2", summary, StringComparison.Ordinal);
        Assert.Contains("v9 available", summary, StringComparison.Ordinal);
    }

    [Fact]
    public void Setting_DefaultOn_AndOffNeverSuppresses()
    {
        Assert.True(new AppSettings().SilencePopupsWhenBusy);

        var settings = new AppSettings { SilencePopupsWhenBusy = false };
        Assert.False(settings.SilencePopupsWhenBusy);

        var provider = new FakeInterruptionProvider { State = UserInterruptionKind.FullScreen };
        var queue = new BackgroundNotificationQueue();
        var buffer = new GroupedNoticeBuffer();
        var row = MakeRow("direct.zip");

        if (ShouldQueue(settings, provider))
        {
            queue.EnqueueCompletion(row);
        }
        else
        {
            buffer.AddCompletion(row);
        }

        Assert.Equal(0, queue.PendingCount);
        Assert.Equal(1, buffer.PendingCompletionCount);

        var xaml = File.ReadAllText(Path.Combine(ShellRootDir, "SettingsDialog.xaml"));
        Assert.Contains("SilencePopupsWhenBusyCheck", xaml, StringComparison.Ordinal);
        Assert.Contains("loc.silence-popups-when-busy", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void Provider_FakeStates_DriveGateLogic()
    {
        var settings = new AppSettings { SilencePopupsWhenBusy = true };
        var provider = new FakeInterruptionProvider();

        provider.State = UserInterruptionKind.None;
        Assert.False(ShouldQueue(settings, provider));

        foreach (var busyState in new[]
        {
            UserInterruptionKind.FullScreen,
            UserInterruptionKind.Presentation,
            UserInterruptionKind.Busy,
            UserInterruptionKind.DoNotDisturb
        })
        {
            provider.State = busyState;
            Assert.True(ShouldQueue(settings, provider));
        }

        settings.SilencePopupsWhenBusy = false;
        foreach (var busyState in new[]
        {
            UserInterruptionKind.FullScreen,
            UserInterruptionKind.Presentation,
            UserInterruptionKind.Busy,
            UserInterruptionKind.DoNotDisturb
        })
        {
            provider.State = busyState;
            Assert.False(ShouldQueue(settings, provider));
        }
    }

    [Fact]
    public void MainWindowSource_BusyGateQueueFlushAndBadgeWiring()
    {
        var source = ReadShellFile("MainWindow.xaml.cs");

        foreach (var token in new[]
        {
            "PollInterruptionState",
            "FlushPendingNotificationSummary",
            "EnqueueCompletion",
            "EnqueueError",
            "EnqueueClipboard",
            "EnqueueTip",
            "EnqueueUpdate",
            "SetPendingNotifications",
            "FlushGroupedNotices"
        })
        {
            Assert.Contains(token, source, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void MainWindowSource_CompleteVisibleSuppressesGroupedToast()
    {
        var source = ReadShellFile("MainWindow.xaml.cs");
        Assert.Contains("_windows.HasComplete", source, StringComparison.Ordinal);
    }

    [Fact]
    public void MainWindowSource_TorrentPayloadNotifyDeduped()
    {
        var source = ReadShellFile("MainWindow.xaml.cs");
        Assert.Contains("_payloadNotifiedCycles", source, StringComparison.Ordinal);
        var count = Regex.Matches(source, Regex.Escape("NotifyDownloadFinished(row)")).Count;
        Assert.True(count >= 2, $"Expected at least 2 occurrences of NotifyDownloadFinished(row), found {count}.");
    }

    [Fact]
    public void ToastSecondaryAction_XamlAndSource()
    {
        var xaml = ReadShellFile("MainWindow.xaml");
        var source = ReadShellFile("MainWindow.xaml.cs");

        Assert.Contains("ToastSecondaryActionButton", xaml, StringComparison.Ordinal);
        Assert.Contains("OnToastSecondaryActionClick", source, StringComparison.Ordinal);
        Assert.Contains("secondaryActionText", source, StringComparison.Ordinal);
    }

    [Fact]
    public void TrayService_BadgeContract()
    {
        var source = ReadShellFile("TrayIconService.cs");

        Assert.Contains("SetPendingNotifications", source, StringComparison.Ordinal);
        Assert.Contains("PendingNotificationCount", source, StringComparison.Ordinal);
        Assert.Contains("notifications-waiting-count", source, StringComparison.Ordinal);
    }

    [Fact]
    public void BusyGuards_SourceContracts()
    {
        var source = ReadShellFile("MainWindow.xaml.cs");

        static string SliceMethod(string text, string signature)
        {
            var start = text.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, $"Signature not found: {signature}");
            var next = text.IndexOf("private void", start + signature.Length, StringComparison.Ordinal);
            return next >= 0 ? text[start..next] : text[start..];
        }

        var showComplete = SliceMethod(source, "private void ShowCompleteDialog(DownloadRow row)");
        Assert.Contains("IsUserBusyNow()", showComplete, StringComparison.Ordinal);

        var onCompletions = SliceMethod(source, "private void OnGroupedCompletions(IReadOnlyList<DownloadRow> rows)");
        Assert.Contains("IsUserBusyNow()", onCompletions, StringComparison.Ordinal);
        Assert.Contains("EnqueueCompletion", onCompletions, StringComparison.Ordinal);

        var onErrors = SliceMethod(source, "private void OnGroupedErrors(IReadOnlyList<DownloadRow> rows, IReadOnlyList<string> reasons)");
        Assert.Contains("IsUserBusyNow()", onErrors, StringComparison.Ordinal);
        Assert.Contains("EnqueueError", onErrors, StringComparison.Ordinal);
    }
}
