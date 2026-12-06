using System.Security.Cryptography;
using Gannet.Core.Persistence;
using Gannet.Core.Security;

namespace Gannet.Core.Install;

public sealed class InstallHealthCheck : IInstallHealthCheck
{
    private readonly IAtomicJsonStore _store;
    private readonly ISafeFileGuard _guard;

    public InstallHealthCheck(IAtomicJsonStore? store = null, ISafeFileGuard? guard = null)
    {
        _guard = guard ?? new SafeFileGuard();
        _store = store ?? new AtomicJsonStore(new PersistenceOptions());
    }

    public async Task<InstallHealthReport> RunAsync(string appDirectory, string dataRootPath,
        IReadOnlyList<string>? requiredBinaries = null,
        IReadOnlyDictionary<string, string>? expectedBinarySha256 = null,
        bool ignoreUpgradeMarker = false,
        CancellationToken ct = default)
    {
        var items = new List<HealthCheckItem>();

        foreach (var name in requiredBinaries ?? Array.Empty<string>())
        {
            var path = Path.Combine(appDirectory, name);
            if (!File.Exists(path)) { items.Add(new HealthCheckItem("binary:" + name, false, "Required binary is missing.")); continue; }
            try { _guard.AssertNoReparsePointsInPath(appDirectory, path); }
            catch (System.Security.SecurityException)
            { items.Add(new HealthCheckItem("binary:" + name, false, "Required binary is a reparse point.")); continue; }

            if (expectedBinarySha256 is not null && expectedBinarySha256.TryGetValue(name, out var expected))
            {
                var computed = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false)));
                if (!CryptographicOperations.FixedTimeEquals(
                        System.Text.Encoding.UTF8.GetBytes(computed), System.Text.Encoding.UTF8.GetBytes(expected)))
                { items.Add(new HealthCheckItem("binary:" + name, false, "Binary hash mismatch.")); continue; }
            }
            items.Add(new HealthCheckItem("binary:" + name, true, null));
        }

        var stateDirectory = Path.Combine(dataRootPath, "state");
        try { PersistencePathGuard.Resolve(dataRootPath, stateDirectory); items.Add(new HealthCheckItem("paths", true, null)); }
        catch (System.Security.SecurityException ex) { items.Add(new HealthCheckItem("paths", false, ex.Message)); }

        if (!Directory.Exists(stateDirectory))
            items.Add(new HealthCheckItem("state", false, "State directory is missing."));
        else
        {
            foreach (var file in new[] { "settings.json", "downloads.json" })
            {
                var path = Path.Combine(stateDirectory, file);
                if (!File.Exists(path)) { items.Add(new HealthCheckItem(file, false, "State file is missing.")); continue; }
                var raw = await _store.LoadRawAsync(file, ct).ConfigureAwait(false);
                items.Add(new HealthCheckItem(file, raw.Status == StoreLoadStatus.Valid,
                    raw.Status == StoreLoadStatus.Valid ? null : "State file failed checksum validation."));
            }
        }

        var marker = Path.Combine(stateDirectory, "upgrade-in-progress.json");
        items.Add(new HealthCheckItem("upgrade-marker", ignoreUpgradeMarker || !File.Exists(marker),
            File.Exists(marker) ? "An interrupted upgrade marker is still present." : null));

        var unhealthy = items.Where(i => !i.Passed).ToArray();
        return new InstallHealthReport(unhealthy.Length == 0, items,
            unhealthy.Length == 0 ? null : string.Join("; ", unhealthy.Select(i => i.Name + ": " + i.Detail)));
    }
}
