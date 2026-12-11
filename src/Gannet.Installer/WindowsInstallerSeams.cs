#nullable enable
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;
using Gannet.Core.BrowserBridge;
using Gannet.Core.Engine;
using Gannet.Core.Networking;

namespace Gannet.Installer;

public sealed class WindowsRunningAppCoordinator : IRunningAppCoordinator
{
    private static readonly string[] OwnedProcesses = { "Gannet.Shell", "Gannet.Host", "dotnet" };

    public Task<RunningAppShutdownStatus> CloseRunningInstancesAsync(string installDir, TimeSpan budget,
        CancellationToken ct = default)
    {
        var root = Path.GetFullPath(installDir).TrimEnd(Path.DirectorySeparatorChar)
                   + Path.DirectorySeparatorChar;
        var found = false;
        var closeTimeoutMs = (int)Math.Clamp(budget.TotalMilliseconds / 2, 500, 1500);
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
                    if (process.MainWindowHandle != IntPtr.Zero)
                    {
                        process.CloseMainWindow();
                        if (process.WaitForExit(closeTimeoutMs)) continue;
                    }
                    // Close-to-tray intercepts WM_CLOSE and headless host/runtime
                    // processes have no window; terminate owned instances cleanly.
                    process.Kill(entireProcessTree: true);
                    if (!process.WaitForExit(1500))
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
    internal static string BuildChromiumManifestJson(string installDir, string stateRootDir)
    {
        var hostExe = Path.Combine(installDir, "host", "Gannet.Host.exe");
        string? idsText = null;
        var idsFile = Path.Combine(stateRootDir, "extension-ids.json");
        if (File.Exists(idsFile))
        {
            try
            {
                idsText = File.ReadAllText(idsFile);
            }
            catch
            {
                idsText = null;
            }
        }
        return NativeMessagingHost.Load(hostExe, idsText).ChromiumManifestJson();
    }

    public Task RegisterAsync(InstallerRegistrationSpec spec, CancellationToken ct = default)
    {
        Directory.CreateDirectory(spec.StateRootDir);
        var chromiumJson = BuildChromiumManifestJson(spec.InstallDir, spec.StateRootDir);
        WriteValidatedHostManifest(spec.StateRootDir, "com.gannet.host.json", chromiumJson,
            NativeHostTargetBrowser.Chromium);

        WriteValidatedHostManifest(spec.StateRootDir, "com.gannet.host.firefox.json", new
        {
            name = "com.gannet.host",
            description = "Gannet native messaging host (Firefox)",
            path = Path.Combine(spec.InstallDir, "host", "Gannet.Host.exe"),
            type = "stdio",
            allowed_extensions = new[] { spec.FirefoxAddOnId }
        }, NativeHostTargetBrowser.Firefox);

        TryWriteSystemIntegration(spec);
        return Task.CompletedTask;
    }

    public Task UnregisterAsync(InstallerRegistrationSpec spec, CancellationToken ct = default)
    {
        TryDeleteRegistry();
        return Task.CompletedTask;
    }

    private static void WriteValidatedHostManifest(string directory, string name, object manifest,
        NativeHostTargetBrowser target)
        => WriteValidatedHostManifest(directory, name, JsonSerializer.Serialize(manifest), target);

    internal static void WriteValidatedHostManifest(string directory, string name, string json,
        NativeHostTargetBrowser target)
    {
        var report = ExtensionAndHostManifestValidator.AuditNativeHostManifest(json, target);
        if (report.Findings.Count != 0)
            throw new InvalidOperationException("Refusing to register an unsafe native host manifest: "
                                                + string.Join("; ", report.Findings.Select(f => f.Code)));
        var path = Path.Combine(directory, name);
        if (!NativeMessagingHost.TryWriteManifestAtomic(path, json))
            throw new IOException("failed to write native host manifest: " + path);
    }

    internal static bool ShouldWriteRunValueForIntegration(bool hadPriorInstall, string? existingRunValue)
        => InstallerOps.DecideRunValueAction(hadPriorInstall, existingRunValue ?? string.Empty).Action
           != InstallerOps.RunValueAction.LeaveAbsent;

    private static void TryWriteSystemIntegration(InstallerRegistrationSpec spec)
    {
        var shellDir = Path.Combine(spec.InstallDir, "app");
        var shellExe = Path.Combine(shellDir, "Gannet.Shell.exe");
        var installerExe = Path.Combine(spec.InstallDir, "Gannet.Installer.exe");
        var manifestPath = Path.Combine(spec.StateRootDir, "com.gannet.host.json");

        try
        {
            if (InstallerOps.ChromeDetected())
            {
                using var k = Registry.CurrentUser.CreateSubKey(InstallerOps.ChromeNmKey);
                k?.SetValue(null, manifestPath);
            }
            if (InstallerOps.EdgeDetected())
            {
                using var k = Registry.CurrentUser.CreateSubKey(InstallerOps.EdgeNmKey);
                k?.SetValue(null, manifestPath);
            }
        }
        catch { }

        try
        {
            if (File.Exists(InstallerOps.LegacyDesktopLnk)) File.Delete(InstallerOps.LegacyDesktopLnk);
            if (Directory.Exists(InstallerOps.LegacyStartMenuDir)) Directory.Delete(InstallerOps.LegacyStartMenuDir, true);
        }
        catch { }

        try
        {
            Directory.CreateDirectory(InstallerOps.StartMenuDir);
            Shortcut.Create(shellExe, shellDir, "Gannet — Dives fast. Brings it back.", InstallerOps.AppLnk, shellExe,
                            Gannet.Core.NativeToast.NativeToastFacts.Aumid);
            Shortcut.Create(shellExe, shellDir, "Gannet — Dives fast. Brings it back.", InstallerOps.DesktopLnk, shellExe,
                            Gannet.Core.NativeToast.NativeToastFacts.Aumid);
            Shortcut.Create(installerExe, spec.InstallDir, "Uninstall Gannet", InstallerOps.UninstallLnk, installerExe);
        }
        catch { }

        try
        {
            string? existingValue = null;
            using (var existingKey = Registry.CurrentUser.OpenSubKey(InstallerOps.RunKeyName))
            {
                var raw = existingKey?.GetValue(InstallerOps.RunValueName);
                existingValue = raw == null ? null : Convert.ToString(raw);
            }
            if (ShouldWriteRunValueForIntegration(spec.HadPriorInstall, existingValue))
            {
                using var runKey = Registry.CurrentUser.CreateSubKey(InstallerOps.RunKeyName);
                runKey?.SetValue(InstallerOps.RunValueName, StartupRegistrationService.CommandFor(shellExe));
            }
        }
        catch { }

        try
        {
            File.WriteAllText(Path.Combine(spec.InstallDir, "README-recovery.md"), InstallerOps.RecoveryText());
        }
        catch { }

        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(InstallerOps.UninstallKeyName);
            key.SetValue("DisplayName", "Gannet Download Manager");
            key.SetValue("DisplayVersion", InstallerOps.VersionText);
            key.SetValue("Publisher", "Gannet");
            key.SetValue("InstallLocation", spec.InstallDir);
            key.SetValue("DisplayIcon", shellExe);
            key.SetValue("UninstallString", "\"" + installerExe + "\" --uninstall");
            key.SetValue("NoModify", 1);
            key.SetValue("NoRepair", 1);
        }
        catch { /* per-user registration is best effort; engine still verifies health */ }
    }

    private static void TryDeleteRegistry()
    {
        try { Registry.CurrentUser.DeleteSubKeyTree(InstallerOps.UninstallKeyName, false); }
        catch { }
    }
}
