using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Gannet.Core.Models;
using Gannet.Core.Queues;
using Gannet.Core.Schedules;
using Xunit;

namespace Gannet.Shell.Tests;

[Collection("WpfApplication")]
public sealed class SchedulerDialogDiskWarningTests
{
    private readonly WpfApplicationFixture _wpf;

    public SchedulerDialogDiskWarningTests(WpfApplicationFixture wpf)
    {
        _wpf = wpf;
    }

    private static SchedulerDialog MakeDialog(long totalBytes)
    {
        var settings = new AppSettings
        {
            Queues = new List<QueueDefinition>
            {
                new() { Name = QueueNames.MainQueueKey, Days = 127 },
                new() { Name = "Weeknights", StartTime = "22:00", StopTime = "06:00", Days = 31 }
            }
        };

        var manager = new DownloadManager(() => settings, () => { }, _ => { }, _ => { });
        var row = new DownloadRow
        {
            Url = "https://example.invalid/huge.bin",
            TargetPath = Path.Combine(Path.GetTempPath(), "gannet-diskwarn-tests", "huge.bin"),
            Queue = "Weeknights",
            State = DownloadState.Paused
        };
        row.NoteProgress(0, totalBytes);
        manager.Rows.Add(row);

        return new SchedulerDialog(
            settings,
            manager,
            "Weeknights",
            _ => { },
            (_, _) => { },
            _ => false,
            _ => false,
            (_, _) => { });
    }

    private static void InvokeRefresh(SchedulerDialog dialog)
    {
        typeof(SchedulerDialog)
            .GetMethod("RefreshFiles", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(dialog, null);
    }

    private static TextBlock GetWarning(SchedulerDialog dialog)
    {
        return (TextBlock)dialog.FindName("DiskSpaceWarningText");
    }

    [Fact]
    public void DiskWarning_VisibleWhenQueueExceedsFreeSpace()
    {
        _wpf.Run(() =>
        {
            var dialog = MakeDialog(2L << 40);
            try
            {
                InvokeRefresh(dialog);
                var warn = GetWarning(dialog);
                Assert.NotNull(warn);
                Assert.Equal(Visibility.Visible, warn.Visibility);
                Assert.False(string.IsNullOrWhiteSpace(warn.Text), "warning text empty");
                Assert.Contains("free on", warn.Text, StringComparison.Ordinal);
            }
            finally
            {
                dialog.Close();
            }

            return Task.CompletedTask;
        });
    }

    [Fact]
    public void DiskWarning_CollapsedWhenQueueFits()
    {
        _wpf.Run(() =>
        {
            var dialog = MakeDialog(1_000_000);
            try
            {
                InvokeRefresh(dialog);
                Assert.Equal(Visibility.Collapsed, GetWarning(dialog).Visibility);
            }
            finally
            {
                dialog.Close();
            }

            return Task.CompletedTask;
        });
    }

    [Fact]
    public void DiskWarning_UsesTotalSizeWhenRemainingIsZero()
    {
        _wpf.Run(() =>
        {
            var dialog = MakeDialog(2L << 40);
            try
            {
                var manager = (DownloadManager)typeof(SchedulerDialog)
                    .GetField("_manager", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(dialog)!;
                manager.Rows[0].NoteProgress(2L << 40, 2L << 40);
                InvokeRefresh(dialog);
                var warn = GetWarning(dialog);
                Assert.NotNull(warn);
                Assert.Equal(Visibility.Visible, warn.Visibility);
                Assert.Contains("free on", warn.Text, StringComparison.Ordinal);
            }
            finally
            {
                dialog.Close();
            }

            return Task.CompletedTask;
        });
    }
}
