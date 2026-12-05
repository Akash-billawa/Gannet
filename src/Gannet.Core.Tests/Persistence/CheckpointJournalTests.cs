using System.Text;
using Gannet.Core.Persistence;
using Xunit;

namespace Gannet.Core.Tests.Persistence;

public class CheckpointJournalTests
{
    [Fact]
    public async Task RecordPostWrite_Respects512KiBAnd2SecondCadence()
    {
        var o = TestPersistence.NewOptions();
        var time = new FakeTimeProvider();
        await using var journal = new CheckpointJournal(o, time);
        var id = Guid.NewGuid();
        try
        {
            await journal.RecordPostWriteAsync(id, 0, 100);
            Assert.False(File.Exists(journal.Path)); // below both thresholds
            await journal.RecordPostWriteAsync(id, 0, 524_388);
            Assert.True(File.Exists(journal.Path));  // 512 KiB delta flushes
            var lines1 = (await File.ReadAllLinesAsync(journal.Path)).Length;
            Assert.Equal(2, lines1);

            await journal.RecordPostWriteAsync(id, 0, 524_400);
            Assert.Equal(2, (await File.ReadAllLinesAsync(journal.Path)).Length);
            time.Advance(TimeSpan.FromSeconds(2));
            await journal.RecordPostWriteAsync(id, 0, 524_500);
            Assert.Equal(4, (await File.ReadAllLinesAsync(journal.Path)).Length);
        }
        finally { TestPersistence.Cleanup(o); }
    }

    [Fact]
    public async Task RecordPostWrite_ForceFlush_WritesImmediately()
    {
        var o = TestPersistence.NewOptions();
        await using var journal = new CheckpointJournal(o, new FakeTimeProvider());
        try
        {
            await journal.RecordPostWriteAsync(Guid.NewGuid(), 0, 7, forceFlush: true);
            Assert.True(File.Exists(journal.Path));
            Assert.Single(await File.ReadAllLinesAsync(journal.Path));
        }
        finally { TestPersistence.Cleanup(o); }
    }

    [Fact]
    public async Task Replay_TornTrailingLine_DiscardsLastLineAndPreservesAllPriorLines()
    {
        var o = TestPersistence.NewOptions();
        await using (var journal = new CheckpointJournal(o, new FakeTimeProvider()))
        {
            var id = Guid.NewGuid();
            await journal.RecordPostWriteAsync(id, 0, 524_288, forceFlush: true);
            await journal.RecordPostWriteAsync(id, 0, 1_048_576, forceFlush: true);
        }
        try
        {
            await File.AppendAllTextAsync(Path.Combine(o.StateDirectory, "checkpoints.ndjson"), "deadbeef|{\"seq\":9,\"broken\":true}\n");
            await using var replayJournal = new CheckpointJournal(o, new FakeTimeProvider());
            var result = await replayJournal.ReplayAsync();
            Assert.Equal(1, result.DiscardedTrailingLines);
            var entry = Assert.Single(result.Entries.Values);
            Assert.Equal(1_048_576, entry.Offset);
        }
        finally { TestPersistence.Cleanup(o); }
    }

    [Fact]
    public async Task Replay_Monotonicity_KeepsHighestSequencePerSegment()
    {
        var o = TestPersistence.NewOptions();
        await using (var journal = new CheckpointJournal(o, new FakeTimeProvider()))
        {
            var id = Guid.NewGuid();
            await journal.RecordPostWriteAsync(id, 0, 100, forceFlush: true);
            await journal.RecordSegmentResetAsync(id, 0);
            await journal.RecordPostWriteAsync(id, 0, 50, forceFlush: true);
        }
        try
        {
            await using var journal2 = new CheckpointJournal(o, new FakeTimeProvider());
            var result = await journal2.ReplayAsync();
            Assert.Equal(50, Assert.Single(result.Entries.Values).Offset);
        }
        finally { TestPersistence.Cleanup(o); }
    }

    [Fact]
    public async Task CompactAsync_CommitsSnapshotBeforeTruncatingJournal()
    {
        var o = TestPersistence.NewOptions();
        await using var journal = new CheckpointJournal(o, new FakeTimeProvider());
        try
        {
            var id = Guid.NewGuid();
            await journal.RecordPostWriteAsync(id, 0, 524_288, forceFlush: true);
            var journalHadLinesWhenSnapshotRan = false;
            await journal.CompactAsync(_ =>
            {
                journalHadLinesWhenSnapshotRan = File.ReadAllLines(journal.Path).Length > 0;
                return Task.CompletedTask;
            });
            Assert.True(journalHadLinesWhenSnapshotRan);
            Assert.Empty(await File.ReadAllLinesAsync(journal.Path));
        }
        finally { TestPersistence.Cleanup(o); }
    }

    [Fact]
    public async Task CompactAsync_WhenSnapshotFails_PreservesJournalUnmodified()
    {
        var o = TestPersistence.NewOptions();
        await using var journal = new CheckpointJournal(o, new FakeTimeProvider());
        try
        {
            await journal.RecordPostWriteAsync(Guid.NewGuid(), 0, 524_288, forceFlush: true);
            var before = await File.ReadAllTextAsync(journal.Path);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                journal.CompactAsync(_ => throw new InvalidOperationException("snapshot failed")));
            Assert.Equal(before, await File.ReadAllTextAsync(journal.Path));
        }
        finally { TestPersistence.Cleanup(o); }
    }
}
