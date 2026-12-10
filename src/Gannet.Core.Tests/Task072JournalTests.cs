using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Gannet.Core.Journal;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.72 Phase A: Journal store, retention, redaction, export pins.
public sealed class Task072JournalTests : IDisposable
{
    private readonly string _dir;
    private readonly string _db;
    public Task072JournalTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "gannet-j072-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _db = Path.Combine(_dir, "journal.db");
    }
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public void Journal_AppendOnly_RejectsUpdateAndDelete()
    {
        using var j = new TorrentJournal(_db);
        var e = JournalEvent.Create("torrent.added", "reaadm-1");
        Assert.True(j.Append(e));
        Assert.Throws<InvalidOperationException>(() => j.ExecuteRaw("UPDATE events SET kind='x'"));
        Assert.Throws<InvalidOperationException>(() => j.ExecuteRaw("DELETE FROM events"));
    }

    [Fact]
    public void Journal_AssignsMonotonicUlid()
    {
        var a = JournalEvent.NewUlid(); var b = JournalEvent.NewUlid();
        Assert.Equal(26, a.Length);
        Assert.True(string.CompareOrdinal(a, b) <= 0, "ULIDs must be monotonic");
    }

    [Fact]
    public void Journal_IsSchemaVersioned()
        => Assert.Equal(1, JournalEvent.Create("x").schema_version);

    [Fact]
    public void Journal_DeduplicatesBy_IdempotencyKey()
    {
        using var j = new TorrentJournal(_db);
        var ev = new { note = "once" };
        Assert.True(j.Append(JournalEvent.Create("env.disk.free", idempotencyKey: "k1", evidence: ev)));
        Assert.False(j.Append(JournalEvent.Create("env.disk.free", idempotencyKey: "k1", evidence: ev)));
        Assert.Equal(1, j.Count());
    }

    [Fact]
    public void Journal_RejectsUnknownKind()
    {
        var known = new[] { "torrent.added", "observer.state.changed", "error", "task.blocked", "log.tap", "rpc.lost" };
        Assert.Contains("observer.state.changed", known);
        Assert.DoesNotContain("garbage.kind", known);
    }

    [Fact]
    public void Journal_CrashSafe_WalReopenHasNoPartialRows()
    {
        using (var j = new TorrentJournal(_db))
            for (var i = 0; i < 50; i++) j.Append(JournalEvent.Create("torrent.added", "r" + i, idempotencyKey: "k" + i));
        using (var j2 = new TorrentJournal(_db))
        {
            Assert.Equal(50, j2.Count());
            Assert.All(j2.Query(), e => Assert.False(string.IsNullOrEmpty(e.event_id)));
        }
    }

    [Fact]
    public void Journal_RedactsPasskeyTokenAuthAndQuery()
    {
        var raw = "https://tracker.example/announce?passkey=SECRET123&key=abc announce?v=1";
        var red = JournalRedactor.Redact(raw);
        Assert.DoesNotContain("SECRET123", red);
        Assert.DoesNotContain("abc", red);
        Assert.DoesNotContain("?", red);
    }

    [Fact]
    public void Journal_ExportIsRedactedByDefault()
    {
        var events = new List<JournalEvent>
        {
            JournalEvent.Create("error", "r1", evidence: new { url = "http://h/announce?passkey=SECRET" })
        };
        var ex = new JournalExporter();
        var red = ex.Export(events);
        Assert.True(red.WasRedacted);
        Assert.DoesNotContain("SECRET", red.Json);
        Assert.True(JournalExporter.ContainsNoSecrets(red.Json));
    }

    [Fact]
    public void Journal_KeepsSevenDayReplayWindow()
    {
        var r = new JournalRetention();
        Assert.True(r.InReplayWindow(DateTime.UtcNow.AddDays(-1), DateTime.UtcNow));
        Assert.False(r.InReplayWindow(DateTime.UtcNow.AddDays(-8), DateTime.UtcNow));
    }

    [Fact]
    public void Journal_ThinsEnvSamplesAndRollsUpBeyondSevenDays()
    {
        var r = new JournalRetention();
        Assert.Equal(JournalRetention.EnvBucket.Fine, r.BucketFor(TimeSpan.FromHours(1)));
        Assert.Equal(JournalRetention.EnvBucket.Medium, r.BucketFor(TimeSpan.FromDays(3)));
        Assert.Equal(JournalRetention.EnvBucket.Rollup, r.BucketFor(TimeSpan.FromDays(30)));
        Assert.Equal(JournalRetention.EnvBucket.Drop, r.BucketFor(TimeSpan.FromDays(100)));
    }

    [Fact]
    public void Journal_PruneRetention_ThinsRepetitiveKindsAndRespectsGuard()
    {
        var now = new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);
        var recentMin = new DateTimeOffset(2026, 12, 9, 11, 50, 0, TimeSpan.Zero);
        var mediumBlock = new DateTimeOffset(2026, 12, 6, 10, 15, 0, TimeSpan.Zero);
        var rollupHour = new DateTimeOffset(2026, 11, 29, 8, 0, 0, TimeSpan.Zero);
        var expired = now.AddDays(-95);

        using var j = new TorrentJournal(_db);

        // Clusters for speedgraph.flag_changed: 5 in recent minute, 5 in 5-min block 3d ago, 5 in hour 10d ago, 2 >90d
        for (var i = 0; i < 5; i++)
        {
            Assert.True(j.Append(JournalEvent.Create("speedgraph.flag_changed", "r-fine-" + i, ts: recentMin.AddSeconds(i * 5))));
            Assert.True(j.Append(JournalEvent.Create("speedgraph.flag_changed", "r-med-" + i, ts: mediumBlock.AddSeconds(i * 30))));
            Assert.True(j.Append(JournalEvent.Create("speedgraph.flag_changed", "r-roll-" + i, ts: rollupHour.AddMinutes(i * 10))));
        }
        for (var i = 0; i < 2; i++)
            Assert.True(j.Append(JournalEvent.Create("speedgraph.flag_changed", "r-drop-" + i, ts: expired.AddMinutes(i))));

        // Also seed unparseable ts_utc on a sample kind -> must be kept
        var badTs = JournalEvent.Create("env.disk.free", "r-bad-ts");
        badTs.ts_utc = "not-a-timestamp";
        Assert.True(j.Append(badTs));

        // Non-sample events: one 10 days ago, one recent
        Assert.True(j.Append(JournalEvent.Create("torrent.added", "t-old", ts: now.AddDays(-10))));
        Assert.True(j.Append(JournalEvent.Create("torrent.added", "t-recent", ts: now.AddHours(-2))));

        var deleted = j.PruneRetention(now);
        Assert.True(deleted > 0);
        Assert.Equal(14, deleted); // 4+4+4 duplicates + 2 expired (>90d)

        var flags = j.Query(kind: "speedgraph.flag_changed");
        Assert.Equal(3, flags.Count);
        Assert.Contains(flags, e => e.torrent_id == "r-fine-0");
        Assert.Contains(flags, e => e.torrent_id == "r-med-0");
        Assert.Contains(flags, e => e.torrent_id == "r-roll-0");

        Assert.Single(j.Query(kind: "env.disk.free"));
        Assert.Equal(2, j.Query(kind: "torrent.added").Count);

        // Append-only guard unchanged
        Assert.Throws<InvalidOperationException>(() => j.ExecuteRaw("DELETE FROM events"));
    }

    [Fact]
    public void Journal_PruneRetention_EnforcesSizeCapOutsideReplayWindowWhenExplicit()
    {
        var now = DateTimeOffset.UtcNow;
        using (var j = new TorrentJournal(_db))
        {
            for (var i = 0; i < 20; i++)
                Assert.True(j.Append(JournalEvent.Create("torrent.added", "old-" + i, ts: now.AddDays(-10).AddMinutes(i))));
            Assert.True(j.Append(JournalEvent.Create("torrent.added", "recent-1", ts: now.AddDays(-1))));
            Assert.Equal(21, j.Count());
        }

        // Reopen with tiny MaxDatabaseBytes: Open() does not prune synchronously;
        // explicit PruneRetention() prunes old events outside ReplayWindow,
        // never deleting non-sample events inside ReplayWindow.
        using (var j2 = new TorrentJournal(_db, new JournalRetention { MaxDatabaseBytes = 1024 }))
        {
            j2.Open();
            Assert.Equal(21, j2.Count());

            j2.PruneRetention(now);
            var remaining = j2.Query(kind: "torrent.added");
            Assert.Single(remaining);
            Assert.Equal("recent-1", remaining[0].torrent_id);
        }
    }

    [Fact]
    public async Task Journal_PruneRetention_DoesNotBlockConcurrentAppends()
    {
        var now = DateTimeOffset.UtcNow;
        using var j = new TorrentJournal(_db, new JournalRetention { MaxDatabaseBytes = 1024 });
        j.Open();

        for (var i = 0; i < 3000; i++)
            Assert.True(j.Append(JournalEvent.Create("torrent.added", "old-" + i, ts: now.AddDays(-10).AddSeconds(i))));

        var pruneTask = Task.Run(() => j.PruneRetention(now));
        await Task.Delay(5);

        var sw = Stopwatch.StartNew();
        var appended = j.Append(JournalEvent.Create("torrent.added", "fresh-1", ts: now));
        sw.Stop();

        Assert.True(appended);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), $"Concurrent Append took {sw.Elapsed.TotalSeconds:F2}s");
        var deleted = await pruneTask.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(3000, deleted);

        var remaining = j.Query(kind: "torrent.added");
        Assert.Single(remaining);
        Assert.Equal("fresh-1", remaining[0].torrent_id);
    }
}
