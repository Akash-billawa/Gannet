using System.Text;
using Gannet.Core.Install;
using Gannet.Core.Persistence;
using Gannet.Core.Security;
using Xunit;

namespace Gannet.Core.Tests.Install;

public class InstallHealthAndRollbackTests
{
    private sealed record SettingsPayload(string Name);

    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp61-install-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "state"));
        return root;
    }

    [Fact]
    public async Task InterruptedUpgrade_RestoresVerifiedStateAndClearsMarker()
    {
        var root = NewRoot();
        try
        {
            var options = new PersistenceOptions { DataRootPath = root };
            var store = new AtomicJsonStore(options);
            await store.SaveAsync("settings.json", "settings", 1, new SettingsPayload("settings-v1"));
            await store.SaveAsync("downloads.json", "downloads", 1, new SettingsPayload("downloads-v1"));
            var settingsPath = Path.Combine(options.StateDirectory, "settings.json");
            var downloadsPath = Path.Combine(options.StateDirectory, "downloads.json");
            var originalSettings = await File.ReadAllBytesAsync(settingsPath);
            var originalDownloads = await File.ReadAllBytesAsync(downloadsPath);

            var manager = new UpgradeTransactionManager(options, store);
            var backup = await manager.BeginUpgradeBackupAsync("1.0.0", "2.0.0");
            Assert.Equal(2, backup.Files.Count);
            Assert.True(File.Exists(Path.Combine(options.StateDirectory, "upgrade-in-progress.json")));

            await File.WriteAllTextAsync(settingsPath, "CORRUPT");
            File.Delete(downloadsPath);

            var result = await manager.DetectAndRecoverInterruptedUpgradeAsync();
            Assert.True(result.RolledBack);
            Assert.Equal(2, result.RestoredFileCount);
            Assert.Contains("ERR_INTERRUPTED_UPGRADE", result.Notice, StringComparison.Ordinal);
            Assert.Equal(originalSettings, await File.ReadAllBytesAsync(settingsPath));
            Assert.Equal(originalDownloads, await File.ReadAllBytesAsync(downloadsPath));
            Assert.False(File.Exists(Path.Combine(options.StateDirectory, "upgrade-in-progress.json")));
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task TamperedBackup_RefusesRollback()
    {
        var root = NewRoot();
        try
        {
            var options = new PersistenceOptions { DataRootPath = root };
            var store = new AtomicJsonStore(options);
            await store.SaveAsync("settings.json", "settings", 1, new SettingsPayload("v1"));
            var manager = new UpgradeTransactionManager(options, store);
            var backup = await manager.BeginUpgradeBackupAsync("1.0.0", "2.0.0");
            var backupFile = Path.Combine(options.BackupsDirectory, backup.BackupDirectoryName, "settings.json");
            var bytes = await File.ReadAllBytesAsync(backupFile);
            bytes[0] ^= 0xFF;
            await File.WriteAllBytesAsync(backupFile, bytes);

            var result = await manager.DetectAndRecoverInterruptedUpgradeAsync();
            Assert.False(result.RolledBack);
            Assert.Contains("SHA-256", result.Notice, StringComparison.Ordinal);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task InstallHealthCheck_HealthyThenCorruptStateAndJunction()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = NewRoot();
        var app = Path.Combine(root, "app");
        Directory.CreateDirectory(app);
        try
        {
            var binary = Path.Combine(app, "Gannet.Shell.exe");
            await File.WriteAllBytesAsync(binary, Encoding.ASCII.GetBytes("fake-binary"));
            var options = new PersistenceOptions { DataRootPath = root };
            var store = new AtomicJsonStore(options);
            await store.SaveAsync("settings.json", "settings", 1, new SettingsPayload("v1"));
            await store.SaveAsync("downloads.json", "downloads", 1, new SettingsPayload("v1"));

            var health = new InstallHealthCheck(store);
            var good = await health.RunAsync(app, root, new[] { "Gannet.Shell.exe" });
            Assert.True(good.Healthy, good.Reason);

            await File.WriteAllTextAsync(Path.Combine(options.StateDirectory, "settings.json"), "BROKEN");
            var broken = await health.RunAsync(app, root, new[] { "Gannet.Shell.exe" });
            Assert.False(broken.Healthy);
            Assert.Contains(broken.Items, i => !i.Passed && i.Name == "settings.json");

            var psi = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
            { UseShellExecute = false, CreateNoWindow = true };
            psi.ArgumentList.Add("/c"); psi.ArgumentList.Add("mklink"); psi.ArgumentList.Add("/J");
            psi.ArgumentList.Add(Path.Combine(app, "junction")); psi.ArgumentList.Add(app);
            using var process = System.Diagnostics.Process.Start(psi)!;
            await process.WaitForExitAsync();
            var junctionHealth = await health.RunAsync(app, root, new[] { "Gannet.Shell.exe" });
            Assert.False(junctionHealth.Healthy);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }
}
