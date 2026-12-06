using System.Security.Cryptography;
using System.Text.Json;
using Gannet.Core.Persistence;
using Gannet.Core.Security;

namespace Gannet.Core.Install;

public sealed class UpgradeTransactionManager : IUpgradeTransactionManager
{
    private const string MarkerFileName = "upgrade-in-progress.json";
    private const string ManifestFileName = "backup-manifest.json";
    private readonly PersistenceOptions _options;
    private readonly IAtomicJsonStore _store;
    private readonly ISafeFileGuard _guard;

    public UpgradeTransactionManager(PersistenceOptions? options = null, IAtomicJsonStore? store = null,
        ISafeFileGuard? guard = null)
    {
        _options = options ?? new PersistenceOptions();
        _store = store ?? new AtomicJsonStore(_options);
        _guard = guard ?? new SafeFileGuard();
    }

    public async Task<UpgradeBackupManifest> BeginUpgradeBackupAsync(string fromVersion, string toVersion,
        CancellationToken ct = default)
    {
        var stamp = DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmss");
        var name = $"pre-upgrade-v{fromVersion}-to-v{toVersion}-{stamp}";
        var backupDir = Path.Combine(_options.BackupsDirectory, name);
        Directory.CreateDirectory(backupDir);
        var entries = new List<UpgradeBackupFileEntry>();

        if (Directory.Exists(_options.StateDirectory))
        {
            foreach (var source in Directory.GetFiles(_options.StateDirectory)
                         .Where(f => f.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                                     || Path.GetFileName(f).Equals("checkpoints.ndjson", StringComparison.OrdinalIgnoreCase)))
            {
                var bytes = await File.ReadAllBytesAsync(source, ct).ConfigureAwait(false);
                var hash = Convert.ToHexString(SHA256.HashData(bytes));
                var relative = Path.GetFileName(source);
                await File.WriteAllBytesAsync(Path.Combine(backupDir, relative), bytes, ct).ConfigureAwait(false);
                entries.Add(new UpgradeBackupFileEntry(relative, hash, bytes.Length));
            }
        }

        var manifest = new UpgradeBackupManifest(fromVersion, toVersion, name, DateTimeOffset.UtcNow, entries);
        await File.WriteAllTextAsync(Path.Combine(backupDir, ManifestFileName),
            JsonSerializer.Serialize(manifest), ct).ConfigureAwait(false);
        await _store.SaveAsync(MarkerFileName, "upgrade", 1,
            new UpgradeMarkerState(fromVersion, toVersion, name, DateTimeOffset.UtcNow), ct).ConfigureAwait(false);
        return manifest;
    }

    public async Task<UpgradeRollbackResult> DetectAndRecoverInterruptedUpgradeAsync(CancellationToken ct = default)
    {
        var marker = await _store.LoadAsync<UpgradeMarkerState>(MarkerFileName, ct).ConfigureAwait(false);
        if (marker.Status != StoreLoadStatus.Valid || marker.Value is null)
            return new UpgradeRollbackResult(false, 0, null);
        return await RollbackFromBackupAsync(ct).ConfigureAwait(false);
    }

    public async Task<UpgradeRollbackResult> CompleteUpgradeAsync(InstallHealthReport health,
        CancellationToken ct = default)
    {
        if (health.Healthy)
        {
            TryDelete(Path.Combine(_options.StateDirectory, MarkerFileName));
            return new UpgradeRollbackResult(false, 0, null);
        }
        return await RollbackFromBackupAsync(ct).ConfigureAwait(false);
    }

    public async Task<UpgradeRollbackResult> RollbackFromBackupAsync(CancellationToken ct = default)
    {
        var marker = await _store.LoadAsync<UpgradeMarkerState>(MarkerFileName, ct).ConfigureAwait(false);
        if (marker.Status != StoreLoadStatus.Valid || marker.Value is null)
            return new UpgradeRollbackResult(false, 0, "No upgrade is in progress.");

        var backupDir = Path.Combine(_options.BackupsDirectory, marker.Value.BackupDirectoryName);
        var manifestPath = Path.Combine(backupDir, ManifestFileName);
        if (!File.Exists(manifestPath))
            return new UpgradeRollbackResult(false, 0, "ERR_INTERRUPTED_UPGRADE: backup manifest missing.");

        UpgradeBackupManifest manifest;
        try { manifest = JsonSerializer.Deserialize<UpgradeBackupManifest>(await File.ReadAllTextAsync(manifestPath, ct))!; }
        catch (JsonException) { return new UpgradeRollbackResult(false, 0, "ERR_INTERRUPTED_UPGRADE: corrupt manifest."); }

        foreach (var entry in manifest.Files)
        {
            var backupFile = Path.Combine(backupDir, entry.RelativePath);
            if (!File.Exists(backupFile)) return new UpgradeRollbackResult(false, 0,
                "ERR_INTERRUPTED_UPGRADE: backup file missing.");
            var bytes = await File.ReadAllBytesAsync(backupFile, ct).ConfigureAwait(false);
            var hash = Convert.ToHexString(SHA256.HashData(bytes));
            if (!CryptographicOperations.FixedTimeEquals(
                    System.Text.Encoding.UTF8.GetBytes(hash),
                    System.Text.Encoding.UTF8.GetBytes(entry.Sha256))
                || bytes.Length != entry.Length)
                return new UpgradeRollbackResult(false, 0, "ERR_INTERRUPTED_UPGRADE: backup failed SHA-256 verification.");
        }

        Directory.CreateDirectory(_options.StateDirectory);
        foreach (var entry in manifest.Files)
        {
            var backupFile = Path.Combine(backupDir, entry.RelativePath);
            var destination = Path.Combine(_options.StateDirectory, entry.RelativePath);
            _guard.AssertNoReparsePointsInPath(_options.DataRootPath, destination);
            var temporary = destination + ".rdmrestore";
            await File.WriteAllBytesAsync(temporary, await File.ReadAllBytesAsync(backupFile, ct), ct).ConfigureAwait(false);
            _guard.SafeAtomicMove(_options.DataRootPath, temporary, destination, overwrite: true);
        }
        TryDelete(Path.Combine(_options.StateDirectory, MarkerFileName));
        return new UpgradeRollbackResult(true, manifest.Files.Count,
            "ERR_INTERRUPTED_UPGRADE: restored state from a verified backup.");
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
