using System;
using System.Collections.Generic;
using System.IO;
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
        Assert.Equal(UserInterruptionKind.None, UserInterruptionMapping.FromQuns(0));
        Assert.Equal(UserInterruptionKind.Busy, UserInterruptionMapping.FromQuns(1));
        Assert.Equal(UserInterruptionKind.FullScreen, UserInterruptionMapping.FromQuns(2));
        Assert.Equal(UserInterruptionKind.Presentation, UserInterruptionMapping.FromQuns(3));
        Assert.Equal(UserInterruptionKind.DoNotDisturb, UserInterruptionMapping.FromQuns(4));
        Assert.Equal(UserInterruptionKind.Busy, UserInterruptionMapping.FromQuns(99));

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
}
