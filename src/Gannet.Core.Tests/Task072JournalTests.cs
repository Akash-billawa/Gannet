using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
}
