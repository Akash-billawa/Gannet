using System;
using System.Collections.Generic;
using System.IO;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.44 (Feature F3 / A3): pins the QQ-13-safe metadata-cache pruning
// rules. Only <40-hex>.torrent(.aria2) files are candidates; entries whose
// infohash is referenced by an active/paused row survive even when stale;
// entries younger than the threshold survive; everything else is untouched.
public sealed class MetadataCacheCleanerTests : IDisposable
{
    private readonly string _dir;

    public MetadataCacheCleanerTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "gannet-cache-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private string Seed(string name, DateTime lastWriteUtc)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, new byte[] { 1, 2, 3, 4 });
        File.SetLastWriteTimeUtc(path, lastWriteUtc);
        return path;
    }

    private const string HashA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"; // 40 hex
    private const string HashB = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private const string HashC = "cccccccccccccccccccccccccccccccccccccccc";

    [Fact]
    public void StaleUnreferenced_IsDeleted()
    {
        var stale = Seed(HashA + ".torrent", DateTime.UtcNow.AddDays(-100));
        var staleSidecar = Seed(HashA + ".torrent.aria2", DateTime.UtcNow.AddDays(-100));

        var result = MetadataCacheCleaner.PruneUnusedEntries(
            _dir, 90, new HashSet<string>(StringComparer.OrdinalIgnoreCase), DateTime.UtcNow);

        Assert.Equal(2, result.RemovedCount);
        Assert.False(File.Exists(stale));
        Assert.False(File.Exists(staleSidecar));
    }

    [Fact]
    public void StaleButReferencedByActiveRow_IsPreserved()
    {
        Seed(HashB + ".torrent", DateTime.UtcNow.AddDays(-120));
        var active = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { HashB.ToUpperInvariant() };

        var result = MetadataCacheCleaner.PruneUnusedEntries(_dir, 90, active, DateTime.UtcNow);

        Assert.Equal(0, result.RemovedCount);
        Assert.Equal(1, result.KeptActiveCount);
        Assert.True(File.Exists(Path.Combine(_dir, HashB + ".torrent")));
    }

    [Fact]
    public void FreshUnreferenced_IsPreserved()
    {
        Seed(HashC + ".torrent", DateTime.UtcNow.AddDays(-10));

        var result = MetadataCacheCleaner.PruneUnusedEntries(
            _dir, 90, new HashSet<string>(StringComparer.OrdinalIgnoreCase), DateTime.UtcNow);

        Assert.Equal(0, result.RemovedCount);
        Assert.Equal(1, result.KeptRecentCount);
    }

    [Fact]
    public void NonTorrentFiles_AreUntouched()
    {
        Seed("notes.txt", DateTime.UtcNow.AddDays(-400));
        Seed("dQw4w9WgXcQ.fastresume", DateTime.UtcNow.AddDays(-400));
        Seed(HashA + ".torrent.bak", DateTime.UtcNow.AddDays(-400)); // near-miss name, not a candidate
        Seed("nothexnothexnothexnothexnothexnothex.torrent", DateTime.UtcNow.AddDays(-400));

        var result = MetadataCacheCleaner.PruneUnusedEntries(
            _dir, 90, new HashSet<string>(StringComparer.OrdinalIgnoreCase), DateTime.UtcNow);

        Assert.Equal(0, result.RemovedCount);
        Assert.True(File.Exists(Path.Combine(_dir, "notes.txt")));
        Assert.True(File.Exists(Path.Combine(_dir, "dQw4w9WgXcQ.fastresume")));
        Assert.True(File.Exists(Path.Combine(_dir, HashA + ".torrent.bak")));
        Assert.True(File.Exists(Path.Combine(_dir, "nothexnothexnothexnothexnothexnothex.torrent")));
    }

    [Fact]
    public void ZeroRetention_DeletesNothing()
    {
        Seed(HashA + ".torrent", DateTime.UtcNow.AddDays(-400));

        var result = MetadataCacheCleaner.PruneUnusedEntries(
            _dir, 0, new HashSet<string>(StringComparer.OrdinalIgnoreCase), DateTime.UtcNow);

        Assert.Equal(0, result.RemovedCount);
        Assert.True(File.Exists(Path.Combine(_dir, HashA + ".torrent")));
    }

    [Fact]
    public void MixedCorpus_DeletesOnlyStaleUnreferenced()
    {
        Seed(HashA + ".torrent", DateTime.UtcNow.AddDays(-100)); // stale, unreferenced -> delete
        Seed(HashB + ".torrent", DateTime.UtcNow.AddDays(-100)); // stale, referenced    -> keep
        Seed(HashC + ".torrent", DateTime.UtcNow.AddDays(-5));   // fresh                 -> keep
        Seed("notes.txt", DateTime.UtcNow.AddDays(-400));        // not a candidate       -> keep
        var active = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { HashB };

        var result = MetadataCacheCleaner.PruneUnusedEntries(_dir, 90, active, DateTime.UtcNow);

        Assert.Equal(1, result.RemovedCount);
        Assert.Equal(1, result.KeptActiveCount);
        Assert.Equal(1, result.KeptRecentCount);
        Assert.False(File.Exists(Path.Combine(_dir, HashA + ".torrent")));
        Assert.True(File.Exists(Path.Combine(_dir, HashB + ".torrent")));
        Assert.True(File.Exists(Path.Combine(_dir, HashC + ".torrent")));
        Assert.True(File.Exists(Path.Combine(_dir, "notes.txt")));
    }
}
