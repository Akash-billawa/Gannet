#nullable enable
using System.Security.Cryptography;
using System.IO;
using System.Text.Json;
using Gannet.Core.Install;
using Gannet.Core.Persistence;
using Gannet.Core.Security;
using Gannet.Core.Updates;

namespace Gannet.Installer;

/// <summary>
/// WP-M5 §5.6 8-step transactional install/upgrade engine. Reuses the hardened
/// Core security/transaction components; every OS side effect is behind a seam.
/// </summary>
public sealed class TransactionalInstallerEngine
{
    private const string CanonicalChromiumId = "haeddpbbkachpmpefgcpcpifedljcicm";
    private const string CanonicalFirefoxId = "gannet-connector@example.com";
    private const string DowngradeCode = "ERR_UPDATE_DOWNGRADE_BLOCKED";
    private const string TamperCode = "ERR_INSTALL_PAYLOAD_TAMPERED";
    private const string AuthenticodeCode = "ERR_UPDATE_AUTHENTICODE_INVALID";
    private const string RunningAppCode = "ERR_INSTALL_APP_RUNNING";
    private const string RollbackCode = "ERR_INTERRUPTED_UPGRADE";

    private readonly ISafeFileGuard _guard;
    private readonly IRunningAppCoordinator _apps;
    private readonly IInstallerSystemIntegrator _integrator;
    private readonly IAuthenticodeVerifier? _authenticode;

    public TransactionalInstallerEngine(
        IRunningAppCoordinator apps,
        IInstallerSystemIntegrator integrator,
        ISafeFileGuard? guard = null,
        IAuthenticodeVerifier? authenticode = null)
    {
        _apps = apps ?? throw new ArgumentNullException(nameof(apps));
        _integrator = integrator ?? throw new ArgumentNullException(nameof(integrator));
        _guard = guard ?? new SafeFileGuard();
        _authenticode = authenticode;
    }

    public async Task<InstallTransactionResult> InstallAsync(InstallTransactionConfig config,
        CancellationToken ct = default)
    {
        var installDir = Path.GetFullPath(config.InstallDir);
        var stateRoot = Path.GetFullPath(config.StateRootDir);
        var payloadSource = Path.GetFullPath(config.PayloadSourceDir);
        var staging = installDir + ".staging." + Guid.NewGuid().ToString("N");
        var previous = installDir + ".prev." + Guid.NewGuid().ToString("N");
        var failed = installDir + ".failed." + Guid.NewGuid().ToString("N");
        IUpgradeTransactionManager? upgrade = null;
        var backupTaken = false;

        try
        {
            // Step 1 — path + reparse-point guard.
            GuardPath(installDir);
            GuardPath(stateRoot);
            GuardPath(payloadSource);
            Directory.CreateDirectory(stateRoot);

            // Step 2 — pre-swap version, payload hash and Authenticode gates.
            if (!config.AllowDowngrade && config.TargetVersion < config.InstalledVersion)
                return Reject(DowngradeCode, "The target version is older than the installed version.");
            foreach (var pair in config.PayloadFileHashes)
            {
                var candidate = Path.Combine(payloadSource, pair.Key);
                if (!File.Exists(candidate) || !FixedHash(candidate, pair.Value))
                    return Reject(TamperCode, $"Payload file '{pair.Key}' is missing or tampered.");
            }
            if (config.RequireAuthenticode)
            {
                if (_authenticode is null)
                    return Reject(AuthenticodeCode, "No Authenticode verifier is available.");
                foreach (var binary in config.PayloadFileHashes.Keys.Where(k =>
                             k.EndsWith("Gannet.Shell.exe", StringComparison.OrdinalIgnoreCase)
                             || k.EndsWith("Gannet.Host.exe", StringComparison.OrdinalIgnoreCase)))
                {
                    var candidate = Path.Combine(payloadSource, binary);
                    if (!File.Exists(candidate)) continue;
                    var verified = await _authenticode.VerifyAsync(candidate, null, ct).ConfigureAwait(false);
                    if (verified.Status != AuthenticodeStatus.Valid)
                        return Reject(AuthenticodeCode, $"Binary '{binary}' is not Authenticode-valid.");
                }
            }

            // Step 3 — graceful running-app shutdown.
            var shutdown = await _apps.CloseRunningInstancesAsync(installDir, TimeSpan.FromSeconds(4), ct)
                .ConfigureAwait(false);
            if (shutdown == RunningAppShutdownStatus.TimedOut)
                return Reject(RunningAppCode, "Please close Gannet before continuing the update.");

            // Step 4 — verified pre-upgrade state backup.
            var options = new PersistenceOptions { DataRootPath = stateRoot };
            var store = new AtomicJsonStore(options);
            upgrade = new UpgradeTransactionManager(options, store);
            if (File.Exists(Path.Combine(options.StateDirectory, "settings.json"))
                || File.Exists(Path.Combine(options.StateDirectory, "downloads.json")))
            {
                _ = await upgrade.BeginUpgradeBackupAsync(
                    config.InstalledVersion.ToString(), config.TargetVersion.ToString(), ct).ConfigureAwait(false);
                backupTaken = true;
            }

            // Step 5 — stage verified payload and atomically swap.
            Directory.CreateDirectory(staging);
            foreach (var pair in config.PayloadFileHashes)
            {
                var source = Path.Combine(payloadSource, pair.Key);
                var destination = Path.Combine(staging, pair.Key);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(source, destination, true);
                using var stream = new FileStream(destination, FileMode.Open, FileAccess.Write, FileShare.None);
                stream.Flush(flushToDisk: true);
            }
            await File.WriteAllTextAsync(Path.Combine(staging, "install-version.json"),
                JsonSerializer.Serialize(new
                {
                    Version = config.TargetVersion.ToString(),
                    InstalledUtc = DateTimeOffset.UtcNow,
                    FileHashes = config.PayloadFileHashes
                }), ct).ConfigureAwait(false);

            var existed = Directory.Exists(installDir);
            if (existed) Directory.Move(installDir, previous);
            Directory.Move(staging, installDir);

            // Step 6 — register per-user integrations (validated host manifests).
            await _integrator.RegisterAsync(new InstallerRegistrationSpec(installDir, stateRoot,
                CanonicalChromiumId, CanonicalFirefoxId), ct).ConfigureAwait(false);

            // Step 7 — post-swap health check, then commit.
            // On a fresh install before the app has ever launched, state/*.json
            // do not exist yet; only enforce state-file checks when upgrading
            // an existing state directory (backupTaken == true).
            var health = await new InstallHealthCheck(store).RunAsync(installDir, stateRoot,
                config.PayloadFileHashes.Keys.ToArray(), config.PayloadFileHashes,
                ignoreUpgradeMarker: true, ct).ConfigureAwait(false);
            var blockingFailures = health.Items
                .Where(i => !i.Passed && (backupTaken || (i.Name != "state" && i.Name != "settings.json" && i.Name != "downloads.json")))
                .ToArray();
            if (blockingFailures.Length > 0)
                throw new InvalidOperationException("Post-install health check failed: "
                    + string.Join("; ", blockingFailures.Select(i => i.Name + ": " + i.Detail)));

            if (backupTaken)
                _ = await upgrade.CompleteUpgradeAsync(health, ct).ConfigureAwait(false);
            TryDelete(previous);
            return new InstallTransactionResult(true, false, string.Empty, "Install completed.", installDir);
        }
        catch (Exception ex)
        {
            // Step 8 — automatic rollback on ANY failure after staging.
            var currentFailure = ex.Message;
            TryDelete(staging);
            if (Directory.Exists(installDir))
            {
                try { Directory.Move(installDir, failed); } catch { }
            }
            if (Directory.Exists(previous))
            {
                TryDelete(failed);
                try { Directory.Move(previous, installDir); } catch { }
            }
            if (backupTaken && upgrade is not null)
            {
                try { _ = await upgrade.DetectAndRecoverInterruptedUpgradeAsync(ct).ConfigureAwait(false); }
                catch { }
            }
            TryDelete(failed);
            return new InstallTransactionResult(false, true, RollbackCode,
                "The update was rolled back safely. " + currentFailure, installDir);
        }
    }

    public async Task<InstallTransactionResult> UninstallAsync(string installDir, string stateRootDir,
        bool removeUserData = false, CancellationToken ct = default)
    {
        var root = Path.GetFullPath(installDir);
        try
        {
            GuardPath(root);
            var shutdown = await _apps.CloseRunningInstancesAsync(root, TimeSpan.FromSeconds(4), ct)
                .ConfigureAwait(false);
            if (shutdown == RunningAppShutdownStatus.TimedOut)
                return Reject(RunningAppCode, "Please close Gannet before uninstalling.");
            await _integrator.UnregisterAsync(new InstallerRegistrationSpec(root,
                Path.GetFullPath(stateRootDir), CanonicalChromiumId, CanonicalFirefoxId), ct).ConfigureAwait(false);
            TryDelete(root);
            if (removeUserData) TryDelete(Path.GetFullPath(stateRootDir));
            return new InstallTransactionResult(true, false, string.Empty, "Gannet was removed.", root);
        }
        catch (Exception ex)
        {
            return new InstallTransactionResult(false, false, "ERR_UNINSTALL_FAILED", ex.Message, root);
        }
    }

    private void GuardPath(string path)
    {
        // Check every ancestor up to the volume root so a planted junction in a
        // parent directory is rejected before any file is written (REQ-SEC-009).
        var volumeRoot = Path.GetPathRoot(path) ?? path;
        _guard.AssertNoReparsePointsInPath(volumeRoot, path);
    }

    private static bool FixedHash(string path, string expectedHex)
    {
        var actual = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
        return CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.ASCII.GetBytes(actual.ToUpperInvariant()),
            System.Text.Encoding.ASCII.GetBytes(expectedHex.ToUpperInvariant()));
    }

    private static InstallTransactionResult Reject(string code, string reason)
        => new(false, false, code, reason);

    private static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, true);
            else if (File.Exists(path)) File.Delete(path);
        }
        catch { }
    }
}
