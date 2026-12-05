using Gannet.Core.Journal;
using Gannet.Core.Models;

namespace Gannet.Core.Tests;

[Collection("LoopbackSerial")]
public class DownloadJournalTests
{
    [Fact]
    public async Task Save_Retries_WhenDestinationIsBrieflyLocked()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"gannet-journal-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "job.json");
        try
        {
            var journal = new DownloadJournal(path);
            journal.Save(Data(100));
            Assert.True(File.Exists(path));

            using var start = new ManualResetEventSlim();
            var save = Task.Run(() =>
            {
                start.Wait();
                journal.Save(Data(200));
            });

            // Hold the destination without delete sharing. This is the shape of
            // a scanner holding the journal open and makes the first swap fail.
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                start.Set();
                await Task.Delay(250);
            }

            await save.WaitAsync(TimeSpan.FromSeconds(180));
            Assert.Equal(200, journal.Load()!.TotalSize);
            Assert.False(File.Exists(path + ".tmp"));
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void Save_Ignores_A_Foreign_Fixed_Temp_File()
    {
        // A second writer used to collide on the fixed "<journal>.tmp" scratch
        // name and fail the checkpoint with a sharing violation.
        var dir = Path.Combine(Path.GetTempPath(), $"gannet-journal-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "job.json");
        try
        {
            var journal = new DownloadJournal(path);
            journal.Save(Data(100));

            using (File.Open(path + ".tmp", FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            {
                journal.Save(Data(300));
            }

            Assert.Equal(300, journal.Load()!.TotalSize);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    private static DownloadJournalData Data(long totalSize) => new()
    {
        Url = "https://example.test/file.bin",
        TotalSize = totalSize,
        AcceptRanges = true,
        StartedAt = DateTime.UtcNow,
        Segments =
        [
            new SegmentState
            {
                Index = 0,
                Start = 0,
                End = totalSize - 1,
                Downloaded = totalSize / 2,
                Status = SegmentStatus.Running
            }
        ]
    };
}
