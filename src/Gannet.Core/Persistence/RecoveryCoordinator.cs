using System.Text.Json;
using System.Text.Json.Nodes;

namespace Gannet.Core.Persistence;

/// <summary>
/// WP-1.1 deterministic startup recovery: quarantine corrupt stores, restore
/// from .bak / migration backups, replay post-write checkpoints with a hard
/// physical-file clamp, normalize interrupted downloads to Paused and record
/// plain-English notices for the later UI banner.
/// </summary>
public sealed class RecoveryCoordinator : IRecoveryCoordinator
{
    private static readonly string[] ManagedStores =
    {
        "settings.json", "downloads.json", "queues.json", "schedules.json", "categories.json", "proxies.json"
    };

    private readonly PersistenceOptions _options;
    private readonly IAtomicJsonStore _store;
    private readonly ISchemaMigrator _migrator;
    private readonly ICheckpointJournal _journal;
    private readonly IRecoveryReportProvider? _reportProvider;

    public RecoveryCoordinator(PersistenceOptions options, IAtomicJsonStore store, ISchemaMigrator migrator,
        ICheckpointJournal journal, IRecoveryReportProvider? reportProvider = null)
    {
        _options = options;
        _store = store;
        _migrator = migrator;
        _journal = journal;
        _reportProvider = reportProvider;
    }

    public async Task<RecoveryReport> RunStartupRecoveryAsync(CancellationToken ct = default)
    {
        Directory.CreateDirectory(_options.StateDirectory);
        Directory.CreateDirectory(_options.BackupsDirectory);
        Directory.CreateDirectory(_options.CorruptDirectory);
        _store.CleanupOrphanedTempFiles();

        await _migrator.MigrateToLatestAsync(ct);

        var corruptRecords = new List<CorruptStoreRecord>();
        var notices = new List<RecoveryNotice>();
        foreach (var fileName in ManagedStores)
            await ValidateStoreAsync(fileName, corruptRecords, notices, ct);

        var meta = await _store.LoadAsync<SchemaMeta>("schema_meta.json", ct);
        var wasUnclean = meta.Status != StoreLoadStatus.Valid || !meta.Value!.CleanShutdown;

        var replay = await _journal.ReplayAsync(ct);
        var (pausedCount, replayedCount) = await ReplayAndNormalizeAsync(replay, ct);

        await _journal.CompactAsync(_ => Task.CompletedTask, ct);
        await _store.SaveAsync("schema_meta.json", "schema_meta", 1,
            new SchemaMeta { SchemaVersion = 1, LastMigrationUtc = DateTimeOffset.UtcNow.ToString("O"), CleanShutdown = false }, ct);

        if (wasUnclean && pausedCount > 0)
            notices.Add(new RecoveryNotice(
                $"Gannet closed unexpectedly. {pausedCount} download(s) were safely paused and are ready to resume.", true));
        foreach (var warning in replay.Warnings)
            notices.Add(new RecoveryNotice(warning, true));

        var report = new RecoveryReport
        {
            WasUncleanShutdown = wasUnclean,
            InterruptedDownloadsPausedCount = pausedCount,
            ReplayedCheckpointsCount = replayedCount,
            DiscardedTornJournalLinesCount = replay.DiscardedTrailingLines + replay.DiscardedInteriorLines,
            CorruptStoresRecovered = corruptRecords,
            Notices = notices
        };
        _reportProvider?.Set(report);
        return report;
    }

    public async Task MarkCleanShutdownAsync(CancellationToken ct = default)
    {
        await _journal.FlushPendingAsync(ct);
        await _store.SaveAsync("schema_meta.json", "schema_meta", 1,
            new SchemaMeta { SchemaVersion = 1, LastMigrationUtc = DateTimeOffset.UtcNow.ToString("O"), CleanShutdown = true }, ct);
    }

    private async Task ValidateStoreAsync(string fileName, List<CorruptStoreRecord> corrupt, List<RecoveryNotice> notices, CancellationToken ct)
    {
        var load = await _store.LoadRawAsync(fileName, ct);
        if (load.Status is StoreLoadStatus.Valid or StoreLoadStatus.LegacyV0) return;
        // Missing is treated exactly like Corrupt: a kill landing inside the
        // temp+File.Replace window can remove the target before the .bak is adopted.
        // Never trust an unverified *.tmp; a validated .bak is the safe fallback.

        var target = Path.Combine(_options.StateDirectory, fileName);
        PersistencePathGuard.Resolve(_options.DataRootPath, target);
        var quarantine = Path.Combine(_options.CorruptDirectory,
            $"{fileName}.{DateTimeOffset.UtcNow:yyyyMMddHHmmss}.corrupt");
        var action = RecoveryAction.Quarantined;
        try { if (File.Exists(target)) File.Move(target, quarantine, overwrite: true); } catch { }

        var backup = target + ".bak";
        if (await TryRestoreFromAsync(backup, fileName, ct))
            action = RecoveryAction.RestoredFromBackup;
        else
        {
            var candidates = Directory.Exists(_options.BackupsDirectory)
                ? Directory.GetDirectories(_options.BackupsDirectory, "pre-migration-v*")
                    .OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase)
                    .Select(d => Path.Combine(d, fileName)).Where(File.Exists).ToArray()
                : Array.Empty<string>();
            foreach (var candidate in candidates)
            {
                if (await TryRestoreFromAsync(candidate, fileName, ct)) { action = RecoveryAction.RestoredFromMigrationBackup; break; }
            }
        }

        if (action == RecoveryAction.Quarantined)
        {
            JsonNode empty = fileName.Equals("downloads.json", StringComparison.OrdinalIgnoreCase) ? new JsonArray() : new JsonObject();
            await _store.SaveAsync(fileName, Path.GetFileNameWithoutExtension(fileName), 1, empty, ct);
            notices.Add(new RecoveryNotice(
                $"{fileName} could not be read and was reset; the damaged copy is at {quarantine}. Downloaded files were not touched.", true));
            if (fileName.Equals("settings.json", StringComparison.OrdinalIgnoreCase))
                notices.Add(new RecoveryNotice("Settings were corrupted and reset to safe defaults.", true));
            action = fileName.Equals("settings.json", StringComparison.OrdinalIgnoreCase)
                ? RecoveryAction.RegeneratedDefaults : RecoveryAction.InitializedEmptyStore;
        }
        else
        {
            notices.Add(new RecoveryNotice($"{fileName} was restored from a known-good backup.", true));
        }
        corrupt.Add(new CorruptStoreRecord(fileName, quarantine, load.Reason ?? "unreadable store", action));
    }

    private async Task<bool> TryRestoreFromAsync(string source, string fileName, CancellationToken ct)
    {
        if (!File.Exists(source)) return false;
        try
        {
            byte[] bytes = await File.ReadAllBytesAsync(source, ct);
            using var doc = JsonDocument.Parse(bytes);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("payload", out var payload)) return false;
            await _store.SaveElementAsync(fileName, Path.GetFileNameWithoutExtension(fileName), 1, payload.Clone(), ct);
            return true;
        }
        catch { return false; }
    }

    private async Task<(int Paused, int Replayed)> ReplayAndNormalizeAsync(JournalReplayResult replay, CancellationToken ct)
    {
        var load = await _store.LoadRawAsync("downloads.json", ct);
        if (load.Status != StoreLoadStatus.Valid)
            return (0, 0);

        JsonNode? root;
        var payloadText = load.Value is { } element ? element.GetRawText() : "{}";
        try { root = JsonNode.Parse(payloadText); }
        catch { return (0, 0); }
        if (root is null) return (0, 0);

        var objects = new List<JsonObject>();
        CollectObjects(root, objects);

        var replayed = 0;
        foreach (var entry in replay.Entries.Values)
        {
            var node = objects.FirstOrDefault(o => Matches(o, entry.DownloadId));
            if (node is null) continue;

            // Hard safety clamp: a recorded offset can never exceed the bytes
            // physically present on disk.
            var partPath = FindString(node, "JournalPath") ?? FindString(node, "TargetPath");
            long physical = 0;
            if (!string.IsNullOrWhiteSpace(partPath))
            {
                partPath = Path.GetFullPath(partPath);
                if (File.Exists(partPath)) physical = new FileInfo(partPath).Length;
                else if (File.Exists(partPath + ".rdmpart")) physical = new FileInfo(partPath + ".rdmpart").Length;
            }
            var confirmed = Math.Min(entry.Offset, physical);
            if (confirmed != entry.Offset) node["NeedsIntegrityReVerification"] = true;
            node["ReplayedOffset"] = confirmed;
            replayed++;
        }

        var paused = 0;
        foreach (var node in objects)
        {
            if (!IsActiveState(node)) continue;
            node["State"] = 2; // DownloadState.Paused
            node["PauseReason"] = "InterruptedByUnexpectedShutdown";
            paused++;
        }

        await _store.SaveAsync("downloads.json", "downloads", load.SchemaVersion, root!, ct);
        return (paused, replayed);
    }

    private static void CollectObjects(JsonNode node, List<JsonObject> output)
    {
        if (node is JsonObject obj)
        {
            if (HasKey(obj, "State") || HasKey(obj, "DownloadId") || HasKey(obj, "CycleId"))
                output.Add(obj);
            foreach (var child in obj.ToList())
                if (child.Value is not null) CollectObjects(child.Value, output);
        }
        else if (node is JsonArray array)
            foreach (var child in array)
                if (child is not null) CollectObjects(child, output);
    }

    private static bool HasKey(JsonObject obj, string key)
        => obj.Any(kv => kv.Key.Equals(key, StringComparison.OrdinalIgnoreCase));

    private static bool Matches(JsonObject node, Guid id)
    {
        var idText = id.ToString("N");
        foreach (var key in new[] { "DownloadId", "Id", "CycleId" })
        {
            var value = FindString(node, key);
            if (value is not null && Guid.TryParse(value, out var parsed) && parsed == id) return true;
            if (value is not null && value.Replace("-", "").Equals(idText, StringComparison.OrdinalIgnoreCase)) return true;
        }
        var journal = FindString(node, "JournalPath");
        if (!string.IsNullOrWhiteSpace(journal) && journal.Contains(idText, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static string? FindString(JsonObject node, string key)
    {
        foreach (var kv in node)
        {
            if (kv.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) return kv.Value?.ToString();
            if (kv.Value is JsonObject child)
            {
                var found = FindString(child, key);
                if (found is not null) return found;
            }
        }
        return null;
    }

    private static bool IsActiveState(JsonObject node)
    {
        foreach (var kv in node)
        {
            if (!kv.Key.Equals("State", StringComparison.OrdinalIgnoreCase)) continue;
            if (kv.Value is JsonValue value)
            {
                if (value.TryGetValue<int>(out var code)) return code is 0 or 1; // Probing / Running
                var text = value.ToString();
                return text is "Downloading" or "Connecting" or "Probing" or "Verifying" or "Finalizing" or "Running";
            }
        }
        return false;
    }
}
