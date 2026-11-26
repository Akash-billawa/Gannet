#nullable enable
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;
using ReaDM.Core.BrowserBridge;

namespace ReaDM.Installer;

public sealed class WindowsRunningAppCoordinator : IRunningAppCoordinator
{
    private static readonly string[] OwnedProcesses = { "ReaDM.Shell", "ReaDM.Host" };

    public Task<RunningAppShutdownStatus> CloseRunningInstancesAsync(string installDir, TimeSpan budget,
        CancellationToken ct = default)
    {
        var root = Path.GetFullPath(installDir).TrimEnd(Path.DirectorySeparatorChar)
                   + Path.DirectorySeparatorChar;
        var found = false;
        foreach (var name in OwnedProcesses)
        {
            foreach (var process in Process.GetProcessesByName(name))
            {
                try
                {
                    var path = process.MainModule?.FileName;
                    if (string.IsNullOrEmpty(path) || !Path.GetFullPath(path).StartsWith(root,
                            StringComparison.OrdinalIgnoreCase)) continue;
                    found = true;
                    process.CloseMainWindow();
                    if (!process.WaitForExit((int)budget.TotalMilliseconds))
                        return Task.FromResult(RunningAppShutdownStatus.TimedOut);
                }
                catch (Exception) { /* inaccessible process is not owned by us */ }
                finally { process.Dispose(); }
            }
        }
        return Task.FromResult(found
            ? RunningAppShutdownStatus.ClosedCleanly
            : RunningAppShutdownStatus.NoneRunning);
    }
}

public sealed class WindowsInstallerSystemIntegrator : IInstallerSystemIntegrator
{
    public Task RegisterAsync(InstallerRegistrationSpec spec, CancellationToken ct = default)
    {
        Directory.CreateDirectory(spec.StateRootDir);
        WriteValidatedHostManifest(spec.StateRootDir, "com.readm.host.json", new
        {
            name = "com.readm.host",
            description = "ReaDM native messaging host",
            path = Path.Combine(spec.InstallDir, "host", "ReaDM.Host.exe"),
            type = "stdio",
            allowed_origins = new[] { $"chrome-extension://{spec.ChromiumExtensionId}/" }
        }, NativeHostTargetBrowser.Chromium);

        WriteValidatedHostManifest(spec.StateRootDir, "com.readm.host.firefox.json", new
        {
            name = "com.readm.host",
            description = "ReaDM native messaging host (Firefox)",
            path = Path.Combine(spec.InstallDir, "host", "ReaDM.Host.exe"),
            type = "stdio",
            allowed_extensions = new[] { spec.FirefoxAddOnId }
        }, NativeHostTargetBrowser.Firefox);

        TryWriteRegistry(spec);
        return Task.CompletedTask;
    }

    public Task UnregisterAsync(InstallerRegistrationSpec spec, CancellationToken ct = default)
    {
        TryDeleteRegistry();
        return Task.CompletedTask;
    }

    private static void WriteValidatedHostManifest(string directory, string name, object manifest,
        NativeHostTargetBrowser target)
    {
        var json = JsonSerializer.Serialize(manifest);
        var report = ExtensionAndHostManifestValidator.AuditNativeHostManifest(json, target);
        if (report.Findings.Count != 0)
            throw new InvalidOperationException("Refusing to register an unsafe native host manifest: "
                                                + string.Join("; ", report.Findings.Select(f => f.Code)));
        File.WriteAllText(Path.Combine(directory, name), json);
    }

    private static void TryWriteRegistry(InstallerRegistrationSpec spec)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(InstallerOps.UninstallKeyName);
            key.SetValue("DisplayName", "Gannet");
            key.SetValue("DisplayVersion", "0.5.11");
            key.SetValue("Publisher", "Gannet");
            key.SetValue("InstallLocation", spec.InstallDir);
            key.SetValue("UninstallString", Path.Combine(spec.InstallDir, "ReaDM.Installer.exe") + " --uninstall");
        }
        catch { /* per-user registration is best effort; engine still verifies health */ }
    }

    private static void TryDeleteRegistry()
    {
        try { Registry.CurrentUser.DeleteSubKeyTree(InstallerOps.UninstallKeyName, false); }
        catch { }
    }
}
