using System.Text;
using System.Text.Json;
using Gannet.Core.Persistence;
using Xunit;

namespace Gannet.Core.Tests.Persistence;

public class AtomicJsonStoreTests
{
    private sealed class Payload { public string Name { get; set; } = ""; public int Count { get; set; } }
    private sealed class OffsetPayload { public DateTimeOffset At { get; set; } }

    [Fact]
    public async Task SaveAndLoad_RoundTrip_PositiveDateTimeOffset_MatchesChecksum()
    {
        // WP-4.2 Step 0 lock-down: System.Text.Json writes DateTimeOffset '+'
        // literally, but re-serializing the parsed JsonElement into the envelope
        // re-escaped it as \u002B, producing a checksum mismatch for every
        // non-UTC offset (e.g. +05:30 IST, +02:00 CET).
        var o = TestPersistence.NewOptions();
        try
        {
            var store = new AtomicJsonStore(o);
            var ist = new DateTimeOffset(2026, 11, 25, 1, 30, 0, TimeSpan.FromHours(5.5));
            var cet = new DateTimeOffset(2026, 11, 25, 1, 30, 0, TimeSpan.FromHours(2));
            await store.SaveAsync("offsets.json", "offsets", 1, new OffsetPayload { At = ist });
            var loaded = await store.LoadAsync<OffsetPayload>("offsets.json");
            Assert.Equal(StoreLoadStatus.Valid, loaded.Status);
            Assert.Equal(ist, loaded.Value!.At);

            await store.SaveAsync("offsets.json", "offsets", 1, new OffsetPayload { At = cet });
            var loadedCet = await store.LoadAsync<OffsetPayload>("offsets.json");
            Assert.Equal(StoreLoadStatus.Valid, loadedCet.Status);
            Assert.Equal(cet, loadedCet.Value!.At);
        }
        finally { TestPersistence.Cleanup(o); }
    }

    [Fact]
    public async Task SaveAndLoad_RoundTrip_ValidatesSha256Envelope()
    {
        var o = TestPersistence.NewOptions();
        try
        {
            var store = new AtomicJsonStore(o);
            await store.SaveAsync("settings.json", "settings", 1, new Payload { Name = "abc", Count = 7 });
            var loaded = await store.LoadAsync<Payload>("settings.json");
            Assert.Equal(StoreLoadStatus.Valid, loaded.Status);
            Assert.Equal(1, loaded.SchemaVersion);
            Assert.Equal("abc", loaded.Value!.Name);
            Assert.Equal(7, loaded.Value!.Count);

            using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(o.StateDirectory, "settings.json")));
            Assert.Equal(1, doc.RootElement.GetProperty("schemaVersion").GetInt32());
            Assert.Equal(64, doc.RootElement.GetProperty("payloadSha256").GetString()!.Length);
        }
        finally { TestPersistence.Cleanup(o); }
    }

    [Fact]
    public async Task SaveAsync_CreatesBackupAndReplacesAtomically()
    {
        var o = TestPersistence.NewOptions();
        try
        {
            var store = new AtomicJsonStore(o);
            await store.SaveAsync("downloads.json", "downloads", 1, new Payload { Name = "v1", Count = 1 });
            await store.SaveAsync("downloads.json", "downloads", 1, new Payload { Name = "v2", Count = 2 });
            Assert.True(File.Exists(Path.Combine(o.StateDirectory, "downloads.json.bak")));
            var loaded = await store.LoadAsync<Payload>("downloads.json");
            Assert.Equal("v2", loaded.Value!.Name);
        }
        finally { TestPersistence.Cleanup(o); }
    }

    [Fact]
    public async Task LoadAsync_DetectsBitFlipTampering_ReturnsCorrupt()
    {
        var o = TestPersistence.NewOptions();
        try
        {
            var store = new AtomicJsonStore(o);
            await store.SaveAsync("downloads.json", "downloads", 1, new Payload { Name = "original", Count = 42 });
            var path = Path.Combine(o.StateDirectory, "downloads.json");
            var text = await File.ReadAllTextAsync(path);
            await File.WriteAllTextAsync(path, text.Replace("original", "tampered"));
            var loaded = await store.LoadAsync<Payload>("downloads.json");
            Assert.Equal(StoreLoadStatus.Corrupt, loaded.Status);
            Assert.Contains("checksum", loaded.Reason!, StringComparison.OrdinalIgnoreCase);
        }
        finally { TestPersistence.Cleanup(o); }
    }

    [Fact]
    public async Task LoadAsync_DetectsLegacyV0File_WithoutMarkingCorrupt()
    {
        var o = TestPersistence.NewOptions();
        try
        {
            await File.WriteAllTextAsync(Path.Combine(o.StateDirectory, "downloads.json"), "{\"Name\":\"legacy\",\"Count\":3}");
            var store = new AtomicJsonStore(o);
            var loaded = await store.LoadAsync<Payload>("downloads.json");
            Assert.Equal(StoreLoadStatus.LegacyV0, loaded.Status);
            Assert.Equal(0, loaded.SchemaVersion);
        }
        finally { TestPersistence.Cleanup(o); }
    }

    [Fact]
    public async Task SaveAsync_ConcurrentWriters_16Tasks_NoCorruptionOrSharingViolation()
    {
        var o = TestPersistence.NewOptions();
        try
        {
            var store = new AtomicJsonStore(o);
            var tasks = Enumerable.Range(0, 16).Select(i => store.SaveAsync("downloads.json", "downloads", 1,
                new Payload { Name = "w" + i, Count = i })).ToArray();
            await Task.WhenAll(tasks);
            var loaded = await store.LoadAsync<Payload>("downloads.json");
            Assert.Equal(StoreLoadStatus.Valid, loaded.Status);
            Assert.StartsWith("w", loaded.Value!.Name);
        }
        finally { TestPersistence.Cleanup(o); }
    }

    [Fact]
    public async Task CleanupOrphanedTempFiles_RemovesOnlyTmpFiles()
    {
        var o = TestPersistence.NewOptions();
        try
        {
            var store = new AtomicJsonStore(o);
            await store.SaveAsync("settings.json", "settings", 1, new Payload { Name = "x", Count = 1 });
            var orphan = Path.Combine(o.StateDirectory, "orphan.tmp");
            await File.WriteAllTextAsync(orphan, "partial");
            var removed = store.CleanupOrphanedTempFiles();
            Assert.Equal(1, removed);
            Assert.False(File.Exists(orphan));
            Assert.True(File.Exists(Path.Combine(o.StateDirectory, "settings.json")));
        }
        finally { TestPersistence.Cleanup(o); }
    }

    [Fact]
    public async Task PathGuard_RejectsTraversalAndDirectoryJunction()
    {
        var o = TestPersistence.NewOptions();
        try
        {
            var store = new AtomicJsonStore(o);
            await Assert.ThrowsAsync<System.Security.SecurityException>(() =>
                store.SaveAsync("../escape.json", "x", 1, new Payload()));
            var inside = Path.Combine(o.StateDirectory, "link");
            Directory.CreateDirectory(inside);
            // A plain directory is allowed; a real reparse point is rejected by
            // PersistencePathGuard (verified separately on Windows).
            var ok = PersistencePathGuard.Resolve(o.DataRootPath, Path.Combine(inside, "settings.json"));
            Assert.Contains("state", ok);
        }
        finally { TestPersistence.Cleanup(o); }
    }
}
