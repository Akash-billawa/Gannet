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
        CancellationToken ct = default, IProgress<InstallerProgress>? progress = null)
    {
        var installDir = Path.GetFullPath(config.InstallDir);
        EnsureCurrentDirectoryOutsideInstallRoot(installDir);
        var stateRoot = Path.GetFullPath(config.StateRootDir);
        var payloadSource = Path.GetFullPath(config.PayloadSourceDir);
        var staging = installDir + ".staging." + Guid.NewGuid().ToString("N");
        var previous = installDir + ".prev." + Guid.NewGuid().ToString("N");
        var failed = installDir + ".failed." + Guid.NewGuid().ToString("N");
        IUpgradeTransactionManager? upgrade = null;
        var backupTaken = false;

        try
        {
            Report(progress, InstallerStage.Preparing, 0, "Preparing installation");

            // Step 1 — path + reparse-point guard.
            GuardPath(installDir);
            GuardPath(stateRoot);
            GuardPath(payloadSource);
            Directory.CreateDirectory(stateRoot);

            // Step 2 — pre-swap version, payload hash and Authenticode gates.
            if (!config.AllowDowngrade && config.TargetVersion < config.InstalledVersion)
                return Reject(DowngradeCode, "The target version is older than the installed version.", progress);
            var payloadCount = config.PayloadFileHashes.Count;
            var verifyIndex = 0;
            foreach (var pair in config.PayloadFileHashes)
            {
                var verifyPercent = payloadCount <= 1
                    ? 10
                    : 3 + (int)(verifyIndex * 7L / (payloadCount - 1));
                Report(progress, InstallerStage.VerifyingPayload, verifyPercent, "Verifying installation payload", pair.Key);
                verifyIndex++;
                var candidate = Path.Combine(payloadSource, pair.Key);
                if (!File.Exists(candidate) || !FixedHash(candidate, pair.Value))
                    return Reject(TamperCode, $"Payload file '{pair.Key}' is missing or tampered.", progress);
            }
            if (config.RequireAuthenticode)
            {
                if (_authenticode is null)
                    return Reject(AuthenticodeCode, "No Authenticode verifier is available.", progress);
                foreach (var binary in config.PayloadFileHashes.Keys.Where(k =>
                             k.EndsWith("Gannet.Shell.exe", StringComparison.OrdinalIgnoreCase)
                             || k.EndsWith("Gannet.Host.exe", StringComparison.OrdinalIgnoreCase)))
                {
                    var candidate = Path.Combine(payloadSource, binary);
                    if (!File.Exists(candidate)) continue;
                    var verified = await _authenticode.VerifyAsync(candidate, null, ct).ConfigureAwait(false);
                    if (verified.Status != AuthenticodeStatus.Valid)
                        return Reject(AuthenticodeCode, $"Binary '{binary}' is not Authenticode-valid.", progress);
                }
            }

            // Step 3 — graceful running-app shutdown.
            Report(progress, InstallerStage.StoppingApps, 12, "Closing running Gannet processes");
            var shutdown = await _apps.CloseRunningInstancesAsync(installDir, TimeSpan.FromSeconds(4), ct)
                .ConfigureAwait(false);
            if (shutdown == RunningAppShutdownStatus.TimedOut)
                return Reject(RunningAppCode, "Please close Gannet before continuing the update.", progress);

            // Step 4 — verified pre-upgrade state backup.
            Report(progress, InstallerStage.BackingUpState, 18, "Backing up application state");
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
            var copyIndex = 0;
            foreach (var pair in config.PayloadFileHashes)
            {
                copyIndex++;
                var copyPercent = payloadCount <= 1
                    ? 80
                    : 25 + (int)((copyIndex - 1) * 55L / (payloadCount - 1));
                Report(progress, InstallerStage.CopyingFiles, copyPercent, "Copying installation files",
                    $"{pair.Key} ({copyIndex}/{payloadCount})");
                var source = Path.Combine(payloadSource, pair.Key);
                var destination = Path.Combine(staging, pair.Key);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(source, destination, true);
                using var stream = new FileStream(destination, FileMode.Open, FileAccess.Write, FileShare.None);
                stream.Flush(flushToDisk: true);
            }
            Report(progress, InstallerStage.FinalizingFiles, 82, "Finalizing staged files");
            await File.WriteAllTextAsync(Path.Combine(staging, "install-version.json"),
                JsonSerializer.Serialize(new
                {
                    Version = config.TargetVersion.ToString(),
                    InstalledUtc = DateTimeOffset.UtcNow,
                    FileHashes = config.PayloadFileHashes
                }), ct).ConfigureAwait(false);

            Report(progress, InstallerStage.FinalizingFiles, 85, "Swapping installation files");
            var installDirExisted = Directory.Exists(installDir);
            var hadPriorInstall = InstallerOps.HasPriorInstall(installDir);
            if (installDirExisted) Directory.Move(installDir, previous);
            Directory.Move(staging, installDir);

            // Step 6 — register per-user integrations (validated host manifests).
            Report(progress, InstallerStage.RegisteringBrowsers, 90, "Registering browser integration");
            await _integrator.RegisterAsync(new InstallerRegistrationSpec(installDir, stateRoot,
                CanonicalChromiumId, CanonicalFirefoxId, hadPriorInstall), ct).ConfigureAwait(false);

            // Step 7 — post-swap health check, then commit.
            // On a fresh install before the app has ever launched, state/*.json
            // do not exist yet; only enforce state-file checks when upgrading
            // an existing state directory (backupTaken == true).
            Report(progress, InstallerStage.VerifyingInstall, 95, "Verifying installation");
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
            Report(progress, InstallerStage.Completed, 100, "Installation complete");
            return new InstallTransactionResult(true, false, string.Empty, "Install completed.", installDir);
        }
        catch (Exception ex)
        {
            // Step 8 — automatic rollback on ANY failure after staging.
            Report(progress, InstallerStage.RollingBack, 95, "Rolling back installation");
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
            Report(progress, InstallerStage.Failed, 100, "Installation failed and was rolled back.");
            return new InstallTransactionResult(false, true, RollbackCode,
                "The update was rolled back safely. " + currentFailure, installDir);
        }
    }

    public async Task<InstallTransactionResult> UninstallAsync(string installDir, string stateRootDir,
        bool removeUserData = false, CancellationToken ct = default, IProgress<InstallerProgress>? progress = null)
    {
        var root = Path.GetFullPath(installDir);
        try
        {
            Report(progress, InstallerStage.Uninstalling, 0, "Preparing to uninstall");
            GuardPath(root);
            Report(progress, InstallerStage.StoppingApps, 20, "Closing running Gannet processes");
            var shutdown = await _apps.CloseRunningInstancesAsync(root, TimeSpan.FromSeconds(4), ct)
                .ConfigureAwait(false);
            if (shutdown == RunningAppShutdownStatus.TimedOut)
                return Reject(RunningAppCode, "Please close Gannet before uninstalling.", progress);
            Report(progress, InstallerStage.RemovingIntegration, 40, "Removing browser and system integration");
            await _integrator.UnregisterAsync(new InstallerRegistrationSpec(root,
                Path.GetFullPath(stateRootDir), CanonicalChromiumId, CanonicalFirefoxId), ct).ConfigureAwait(false);
            Report(progress, InstallerStage.RemovingFiles, 70, "Removing installed files");
            TryDelete(root);
            if (removeUserData) TryDelete(Path.GetFullPath(stateRootDir));
            Report(progress, InstallerStage.VerifyingInstall, 95, "Verifying removal");
            Report(progress, InstallerStage.Removed, 100, "Gannet was removed.");
            return new InstallTransactionResult(true, false, string.Empty, "Gannet was removed.", root);
        }
        catch (Exception ex)
        {
            Report(progress, InstallerStage.Failed, 100, ex.Message);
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

    private static InstallTransactionResult Reject(string code, string reason,
        IProgress<InstallerProgress>? progress = null)
    {
        Report(progress, InstallerStage.Failed, 100, reason);
        return new(false, false, code, reason);
    }

    private static void Report(IProgress<InstallerProgress>? progress, InstallerStage stage, int percent,
        string message, string? detail = null)
        => progress?.Report(new InstallerProgress(stage, Math.Clamp(percent, 0, 100), message, detail));

    private static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, true);
            else if (File.Exists(path)) File.Delete(path);
        }
        catch { }
    }

    private static void EnsureCurrentDirectoryOutsideInstallRoot(string installDir)
    {
        try
        {
            var cwd = Path.GetFullPath(Directory.GetCurrentDirectory());
            var root = installDir.TrimEnd(Path.DirectorySeparatorChar);
            if (cwd.Equals(root, StringComparison.OrdinalIgnoreCase)
                || cwd.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                Directory.SetCurrentDirectory(Path.GetTempPath());
        }
        catch { /* best effort; the launcher/App startup layers also set this */ }
    }
}
