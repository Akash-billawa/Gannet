using System.IO;
using System.Windows.Controls;
using Gannet.Core.Models;
using Gannet.Core.Queues;
using Gannet.Core.Schedules;
using Xunit;

namespace Gannet.Shell.Tests;

[Collection("WpfApplication")]
public sealed class SchedulerDialogUndoTests
{
    private readonly WpfApplicationFixture _wpf;

    public SchedulerDialogUndoTests(WpfApplicationFixture wpf)
    {
        _wpf = wpf;
    }

    private static (SchedulerDialog Dialog, DownloadManager Manager, List<DownloadRow> Rows) MakeDialog(params string[] fileNames)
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
        var rows = new List<DownloadRow>(fileNames.Length);
        var tempDir = Path.Combine(Path.GetTempPath(), "gannet-scheduler-undo-tests");
        foreach (var name in fileNames)
        {
            var row = new DownloadRow
            {
                Url = "https://example.invalid/" + name,
                TargetPath = Path.Combine(tempDir, name),
                Queue = "Weeknights",
                State = DownloadState.Paused
            };
            row.NoteProgress(500000, 1000000);
            manager.Rows.Add(row);
            rows.Add(row);
        }

        var dialog = new SchedulerDialog(
            settings,
            manager,
            "Weeknights",
            _ => { },
            (_, _) => { },
            _ => false,
            _ => false,
            (_, _) => { });

        return (dialog, manager, rows);
    }

    private static void SelectFileNames(SchedulerDialog dialog, params string[] names)
    {
        var wanted = names.ToHashSet(StringComparer.Ordinal);
        var filesList = (ListView)dialog.FindName("FilesList");
        filesList.SelectedItems.Clear();
        foreach (object item in filesList.Items)
        {
            var fileName = (string)item.GetType().GetProperty("FileName")!.GetValue(item)!;
            if (wanted.Contains(fileName))
            {
                filesList.SelectedItems.Add(item);
            }
        }
    }

    [Fact]
    public void Remove_Single_UndoAvailableThenUndone()
    {
        _wpf.Run(() =>
        {
            var (dialog, _, rows) = MakeDialog("alpha.zip");
            try
            {
                Assert.False(dialog.UndoAvailableForTests);
                SelectFileNames(dialog, "alpha.zip");

                dialog.RemoveSelectedRows();

                Assert.Equal(QueueNames.MainQueueKey, rows[0].Queue);
                Assert.True(dialog.UndoAvailableForTests);

                dialog.UndoRemove();

                Assert.Equal("Weeknights", rows[0].Queue);
                Assert.False(dialog.UndoAvailableForTests);
            }
            finally
            {
                dialog.Close();
            }

            return Task.CompletedTask;
        });
    }

    [Fact]
    public void Remove_MultiSelect_UndoRestoresAll()
    {
        _wpf.Run(() =>
        {
            var (dialog, _, rows) = MakeDialog("alpha.zip", "bravo.zip", "charlie.zip");
            try
            {
                SelectFileNames(dialog, "alpha.zip", "bravo.zip");

                dialog.RemoveSelectedRows();

                Assert.Equal(QueueNames.MainQueueKey, rows[0].Queue);
                Assert.Equal(QueueNames.MainQueueKey, rows[1].Queue);
                Assert.Equal("Weeknights", rows[2].Queue);
                Assert.True(dialog.UndoAvailableForTests);

                dialog.UndoRemove();

                Assert.Equal("Weeknights", rows[0].Queue);
                Assert.Equal("Weeknights", rows[1].Queue);
                Assert.Equal("Weeknights", rows[2].Queue);
                Assert.False(dialog.UndoAvailableForTests);
            }
            finally
            {
                dialog.Close();
            }

            return Task.CompletedTask;
        });
    }
}
