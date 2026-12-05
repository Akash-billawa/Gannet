using System.Text.Json;
using System.Text.Json.Nodes;

namespace Gannet.Core.Persistence;

/// <summary>
/// WP-1.1 forward-only schema migration engine with pre-migration backups,
/// downgrade protection and automatic rollback.
/// </summary>
public sealed class SchemaMigrator : ISchemaMigrator
{
    private readonly PersistenceOptions _options;
    private readonly IAtomicJsonStore _store;
    private readonly IReadOnlyList<ISchemaMigration> _migrations;

    public SchemaMigrator(PersistenceOptions options, IAtomicJsonStore store, IReadOnlyList<ISchemaMigration>? migrations = null)
    {
        _options = options;
        _store = store;
        _migrations = migrations ?? new ISchemaMigration[] { new Migration_V0_To_V1() };
    }

    public int CurrentVersion => 1;

    public async Task<MigrationResult> MigrateToLatestAsync(CancellationToken ct = default)
    {
        Directory.CreateDirectory(_options.StateDirectory);
        Directory.CreateDirectory(_options.BackupsDirectory);
        var metaResult = await _store.LoadAsync<SchemaMeta>("schema_meta.json", ct);
        var stored = metaResult.Status == StoreLoadStatus.Valid ? metaResult.Value!.SchemaVersion : 0;

        if (stored > CurrentVersion) throw new UnsupportedNewerSchemaException(stored, CurrentVersion);

        if (stored == CurrentVersion && metaResult.Status == StoreLoadStatus.Valid)
            return MigrationResult.Ok(stored, CurrentVersion);

        if (metaResult.Status == StoreLoadStatus.Corrupt)
            return MigrationResult.Failed(metaResult.Reason ?? "schema_meta.json is corrupt.", rolledBack: false);

        // Fresh installation: no legacy files -> initialize v1 directly.
        if (metaResult.Status == StoreLoadStatus.Missing && !HasLegacyStores())
        {
            await _store.SaveAsync("schema_meta.json", "schema_meta", CurrentVersion,
                new SchemaMeta { SchemaVersion = CurrentVersion, LastMigrationUtc = DateTimeOffset.UtcNow.ToString("O"), CleanShutdown = false }, ct);
            return MigrationResult.Ok(0, CurrentVersion);
        }

        var chain = _migrations.Where(m => m.FromVersion >= stored && m.ToVersion <= CurrentVersion)
            .OrderBy(m => m.FromVersion).ToList();
        for (var expected = stored; expected < CurrentVersion; expected++)
        {
            if (!chain.Any(m => m.FromVersion == expected && m.ToVersion == expected + 1))
                return MigrationResult.Failed($"Missing migration step {expected} -> {expected + 1}.", rolledBack: false);
        }

        var stamp = DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmss");
        var backupDir = Path.Combine(_options.BackupsDirectory, $"pre-migration-v{stored}-{stamp}");
        Directory.CreateDirectory(backupDir);
        var migrationContext = new MigrationContext(_options.StateDirectory, _options.BackupsDirectory, _store);

        try
        {
            var files = Directory.GetFiles(_options.StateDirectory)
                .Where(f => f.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".ndjson", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            foreach (var file in files)
                File.Copy(file, Path.Combine(backupDir, Path.GetFileName(file)), overwrite: true);
            if (Directory.GetFiles(backupDir).Length != files.Length)
                throw new IOException("Pre-migration backup verification failed.");
            PruneBackups();

            foreach (var migration in chain)
                await migration.ApplyAsync(migrationContext, ct);

            await _store.SaveAsync("schema_meta.json", "schema_meta", CurrentVersion,
                new SchemaMeta { SchemaVersion = CurrentVersion, LastMigrationUtc = DateTimeOffset.UtcNow.ToString("O"), CleanShutdown = false }, ct);
            return MigrationResult.Ok(stored, CurrentVersion);
        }
        catch (Exception ex)
        {
            RestoreFromBackup(backupDir);
            return MigrationResult.Failed(ex.Message, rolledBack: true);
        }
    }

    private bool HasLegacyStores()
    {
        if (!Directory.Exists(_options.StateDirectory)) return false;
        return Directory.GetFiles(_options.StateDirectory, "*.json")
            .Any(f => !Path.GetFileName(f).Equals("schema_meta.json", StringComparison.OrdinalIgnoreCase));
    }

    private void PruneBackups()
    {
        var dirs = Directory.GetDirectories(_options.BackupsDirectory, "pre-migration-v*")
            .OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase).Skip(_options.MaxBackups);
        foreach (var dir in dirs)
            try { Directory.Delete(dir, recursive: true); } catch { }
    }

    private static void RestoreFromBackup(string backupDir)
    {
        if (!Directory.Exists(backupDir)) return;
        foreach (var file in Directory.GetFiles(backupDir))
        {
            var target = Path.Combine(Path.GetDirectoryName(backupDir)!, "..", "state", Path.GetFileName(file));
            target = Path.GetFullPath(target);
            var tmp = target + ".restore.tmp";
            File.Copy(file, tmp, overwrite: true);
            File.Replace(tmp, target, null, ignoreMetadataErrors: true);
        }
    }
}

/// <summary>
/// v0 -> v1: wrap every existing un-enveloped store file into the checksummed
/// envelope and strip accidentally persisted plaintext secret values.
/// </summary>
public sealed class Migration_V0_To_V1 : ISchemaMigration
{
    public int FromVersion => 0;
    public int ToVersion => 1;
    public string Description => "Wrap legacy v0 JSON stores into checksummed v1 envelopes.";

    private static readonly HashSet<string> SecretKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "password", "authpass", "protectedpassword", "token", "accesstoken", "cookie", "browsercookies",
        "secret", "apikey", "passkey", "bearer"
    };

    public async Task ApplyAsync(MigrationContext context, CancellationToken ct)
    {
        if (!Directory.Exists(context.StateDirectory)) return;
        foreach (var path in Directory.GetFiles(context.StateDirectory, "*.json"))
        {
            var name = Path.GetFileName(path);
            if (name.StartsWith("schema_meta", StringComparison.OrdinalIgnoreCase)) continue;
            if (name.EndsWith(".bak", StringComparison.OrdinalIgnoreCase)) continue;
            JsonNode? root;
            try { root = JsonNode.Parse(await File.ReadAllTextAsync(path, ct)); }
            catch (JsonException) { throw new IOException($"Legacy store {name} is not valid JSON and cannot be migrated."); }
            if (root is not JsonObject obj) continue;
            if (obj.ContainsKey("schemaVersion") && obj.ContainsKey("payloadSha256")) continue; // already v1
            StripSecrets(obj);
            var storeName = Path.GetFileNameWithoutExtension(name);
            await context.Store.SaveAsync(name, storeName, 1, obj, ct);
        }
    }

    private static void StripSecrets(JsonObject obj)
    {
        foreach (var key in obj.Select(kvp => kvp.Key).ToList())
        {
            if (SecretKeys.Contains(key))
            {
                obj[key] = ""; // opaque reference must be re-entered in WP-1.2
                continue;
            }
            if (obj[key] is JsonObject child) StripSecrets(child);
            else if (obj[key] is JsonArray array)
                foreach (var node in array)
                    if (node is JsonObject childObj) StripSecrets(childObj);
        }
    }
}
