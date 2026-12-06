using System.Text.Json;
using Gannet.Core.Persistence;
using Xunit;

namespace Gannet.Core.Tests.Persistence;

public class SchemaMigratorTests
{
    [Fact]
    public async Task Migrate_V0LegacyFiles_CreatesBackupAndUpgradesToV1()
    {
        var o = TestPersistence.NewOptions();
        try
        {
            await File.WriteAllTextAsync(Path.Combine(o.StateDirectory, "settings.json"), "{\"UiLanguage\":\"en\"}");
            await File.WriteAllTextAsync(Path.Combine(o.StateDirectory, "downloads.json"), "[]");
            var store = new AtomicJsonStore(o);
            var migrator = new SchemaMigrator(o, store);
            var result = await migrator.MigrateToLatestAsync();
            Assert.True(result.Success);
            Assert.Equal(1, result.ToVersion);
            Assert.NotEmpty(Directory.GetDirectories(o.BackupsDirectory, "pre-migration-v0-*"));
            var loaded = await store.LoadAsync<JsonElement>("settings.json");
            Assert.Equal(StoreLoadStatus.Valid, loaded.Status);
            Assert.Equal(1, loaded.SchemaVersion);
            var meta = await store.LoadAsync<SchemaMeta>("schema_meta.json");
            Assert.Equal(1, meta.Value!.SchemaVersion);
        }
        finally { TestPersistence.Cleanup(o); }
    }

    private sealed class ThrowingMigration : ISchemaMigration
    {
        public int FromVersion => 0;
        public int ToVersion => 1;
        public string Description => "throws";
        public Task ApplyAsync(MigrationContext context, CancellationToken ct) => throw new InvalidOperationException("boom");
    }

    [Fact]
    public async Task Migrate_WhenStepFails_RollsBackAllFilesFromPreMigrationBackup()
    {
        var o = TestPersistence.NewOptions();
        try
        {
            var legacy = "{\"UiLanguage\":\"en\"}";
            await File.WriteAllTextAsync(Path.Combine(o.StateDirectory, "settings.json"), legacy);
            var store = new AtomicJsonStore(o);
            var migrator = new SchemaMigrator(o, store, new ISchemaMigration[] { new ThrowingMigration() });
            var result = await migrator.MigrateToLatestAsync();
            Assert.False(result.Success);
            Assert.True(result.RolledBack);
            Assert.Equal(legacy, await File.ReadAllTextAsync(Path.Combine(o.StateDirectory, "settings.json")));
        }
        finally { TestPersistence.Cleanup(o); }
    }

    [Fact]
    public async Task Migrate_NewerSchemaVersion_ThrowsWithoutModifyingFiles()
    {
        var o = TestPersistence.NewOptions();
        try
        {
            var store = new AtomicJsonStore(o);
            await store.SaveAsync("schema_meta.json", "schema_meta", 99,
                new SchemaMeta { SchemaVersion = 99, CleanShutdown = false });
            var migrator = new SchemaMigrator(o, store);
            await Assert.ThrowsAsync<UnsupportedNewerSchemaException>(() => migrator.MigrateToLatestAsync());
            var meta = await store.LoadAsync<SchemaMeta>("schema_meta.json");
            Assert.Equal(99, meta.Value!.SchemaVersion);
        }
        finally { TestPersistence.Cleanup(o); }
    }

    [Fact]
    public async Task Migrate_PrunesOldBackupsBeyondRetentionLimit()
    {
        var o = new PersistenceOptions
        {
            DataRootPath = TestPersistence.NewOptions().DataRootPath,
            MaxBackups = 2
        };
        try
        {
            Directory.CreateDirectory(o.StateDirectory);
            Directory.CreateDirectory(o.BackupsDirectory);
            for (var i = 1; i <= 4; i++)
            {
                var dir = Path.Combine(o.BackupsDirectory, $"pre-migration-v0-2026112400000{i}");
                Directory.CreateDirectory(dir);
                await File.WriteAllTextAsync(Path.Combine(dir, "settings.json"), "{}");
            }
            await File.WriteAllTextAsync(Path.Combine(o.StateDirectory, "settings.json"), "{}");
            var migrator = new SchemaMigrator(o, new AtomicJsonStore(o));
            await migrator.MigrateToLatestAsync();
            Assert.Equal(2, Directory.GetDirectories(o.BackupsDirectory, "pre-migration-v*").Length);
        }
        finally { TestPersistence.Cleanup(o); }
    }
}
