using System.Text.Json;
using Gannet.Core.Persistence;
using Xunit;

namespace Gannet.Core.Tests.Persistence;

public class RecoveryCoordinatorTests
{
    private static (RecoveryCoordinator Coordinator, AtomicJsonStore Store, CheckpointJournal Journal, RecoveryReportProvider Provider)
        NewCoordinator(PersistenceOptions o)
    {
        var store = new AtomicJsonStore(o);
        var journal = new CheckpointJournal(o, new FakeTimeProvider());
        var migrator = new SchemaMigrator(o, store);
        var provider = new RecoveryReportProvider();
        return (new RecoveryCoordinator(o, store, migrator, journal, provider), store, journal, provider);
    }

    private static Task SeedDownloadsAsync(AtomicJsonStore store, Guid id, int state, string partPath)
        => store.SaveAsync("downloads.json", "downloads", 1, new[]
        {
            new { DownloadId = id.ToString("N"), State = state, TargetPath = partPath, JournalPath = partPath }
        });

    [Fact]
    public async Task Startup_UncleanShutdown_TransitionsActiveDownloadsToPausedAndReportsCount()
    {
        var o = TestPersistence.NewOptions();
        try
        {
            var (coordinator, store, _, provider) = NewCoordinator(o);
            await SeedDownloadsAsync(store, Guid.NewGuid(), 1, Path.Combine(o.StateDirectory, "none.part"));
            var report = await coordinator.RunStartupRecoveryAsync();
            Assert.Equal(1, report.InterruptedDownloadsPausedCount);
            Assert.True(report.WasUncleanShutdown);
            Assert.Same(report, provider.Report);
            var raw = await store.LoadAsync<JsonElement>("downloads.json");
            Assert.Contains("\"State\":2", (raw.Value is { } el ? el.GetRawText() : ""));
        }
        finally { TestPersistence.Cleanup(o); }
    }

    [Fact]
    public async Task Startup_CorruptSettings_QuarantinesAndRestoresFromBak()
    {
        var o = TestPersistence.NewOptions();
        try
        {
            var (coordinator, store, _, _) = NewCoordinator(o);
            await store.SaveAsync("settings.json", "settings", 1, new { UiLanguage = "en" });
            var path = Path.Combine(o.StateDirectory, "settings.json");
            File.Copy(path, path + ".bak", overwrite: true);
            await File.WriteAllTextAsync(path, "{not-json");

            var report = await coordinator.RunStartupRecoveryAsync();
            var restored = await store.LoadAsync<JsonElement>("settings.json");
            Assert.Equal(StoreLoadStatus.Valid, restored.Status);
            Assert.NotEmpty(Directory.GetFiles(o.CorruptDirectory, "settings.json.*.corrupt"));
            Assert.Contains(report.CorruptStoresRecovered, c => c.StoreName == "settings.json" && c.Action == RecoveryAction.RestoredFromBackup);
        }
        finally { TestPersistence.Cleanup(o); }
    }

    [Fact]
    public async Task Startup_CorruptSettingsAndNoBak_RegeneratesSafeDefaultsWithNotice()
    {
        var o = TestPersistence.NewOptions();
        try
        {
            Directory.CreateDirectory(o.StateDirectory);
            await File.WriteAllTextAsync(Path.Combine(o.StateDirectory, "settings.json"), "{broken");
            var (coordinator, store, _, _) = NewCoordinator(o);
            var report = await coordinator.RunStartupRecoveryAsync();
            var loaded = await store.LoadAsync<JsonElement>("settings.json");
            Assert.Equal(StoreLoadStatus.Valid, loaded.Status);
            Assert.Contains(report.Notices, n => n.Message.Contains("safe defaults", StringComparison.OrdinalIgnoreCase));
        }
        finally { TestPersistence.Cleanup(o); }
    }

    [Fact]
    public async Task Startup_CorruptDownloadsJson_NeverDeletesCompletedOrPartFilesOnDisk()
    {
        var o = TestPersistence.NewOptions();
        try
        {
            Directory.CreateDirectory(o.StateDirectory);
            var completed = Path.Combine(o.DataRootPath, "completed.bin");
            var part = Path.Combine(o.DataRootPath, "partial.rdmpart");
            await File.WriteAllTextAsync(completed, "done");
            await File.WriteAllTextAsync(part, "partial");
            await File.WriteAllTextAsync(Path.Combine(o.StateDirectory, "downloads.json"), "{broken");
            var (coordinator, _, _, _) = NewCoordinator(o);
            await coordinator.RunStartupRecoveryAsync();
            Assert.True(File.Exists(completed));
            Assert.True(File.Exists(part));
        }
        finally { TestPersistence.Cleanup(o); }
    }

    [Fact]
    public async Task Startup_ReplaysJournalAndClampsToPhysicalPartFileLength()
    {
        var o = TestPersistence.NewOptions();
        try
        {
            var (coordinator, store, journal, _) = NewCoordinator(o);
            var id = Guid.NewGuid();
            var part = Path.Combine(o.DataRootPath, "part.rdmpart");
            await File.WriteAllTextAsync(part, new string('x', 100));
            await SeedDownloadsAsync(store, id, 2, part);
            await journal.RecordPostWriteAsync(id, 0, 1000, forceFlush: true);

            var report = await coordinator.RunStartupRecoveryAsync();
            Assert.Equal(1, report.ReplayedCheckpointsCount);
            var raw = await store.LoadAsync<JsonElement>("downloads.json");
            Assert.Contains("\"ReplayedOffset\":100", (raw.Value is { } el ? el.GetRawText() : ""));
            Assert.Contains("\"NeedsIntegrityReVerification\":true", (raw.Value is { } el2 ? el2.GetRawText() : ""));
        }
        finally { TestPersistence.Cleanup(o); }
    }

    [Fact]
    public async Task CleanShutdown_ThenStartup_ReportsZeroInterruptedDownloads()
    {
        var o = TestPersistence.NewOptions();
        try
        {
            var (coordinator, store, _, _) = NewCoordinator(o);
            await SeedDownloadsAsync(store, Guid.NewGuid(), 3, Path.Combine(o.StateDirectory, "none.part"));
            await coordinator.MarkCleanShutdownAsync();
            var report = await coordinator.RunStartupRecoveryAsync();
            Assert.False(report.WasUncleanShutdown);
            Assert.Equal(0, report.InterruptedDownloadsPausedCount);
        }
        finally { TestPersistence.Cleanup(o); }
    }
}
