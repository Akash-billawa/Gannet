#nullable enable
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;
using Gannet.Core.BrowserBridge;
using Gannet.Core.Engine;
using Gannet.Core.Networking;

namespace Gannet.Installer;

public sealed class WindowsRunningAppCoordinator : IRunningAppCoordinator
{
    internal static readonly string[] CandidateProcessNames =
    {
        "Gannet.Shell",
        "Gannet.Host",
        "Gannet.CrashReporter",
        "dotnet",
        "aria2c",
        "ffmpeg",
        "ffprobe",
        "yt-dlp"
    };

    private static readonly HashSet<string> WindowCloseProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Gannet.Shell",
        "Gannet.Host",
        "Gannet.CrashReporter"
    };

    private const uint CtrlBreakEvent = 1;
    private const int MinBreakWaitMs = 150;
    private const int MaxBreakWaitMs = 2500;
    private const int MaxWindowCloseWaitMs = 1000;
    private const int PollIntervalMs = 50;
    private const int MinFinalKillWaitMs = 250;

    private delegate bool ConsoleCtrlDelegate(uint ctrlType);

    private static readonly object ConsoleLock = new();
    private static readonly ConsoleCtrlDelegate SwallowHandler = _ => true;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FreeConsole();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(uint dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetConsoleCtrlHandler(ConsoleCtrlDelegate? handlerRoutine, bool add);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GenerateConsoleCtrlEvent(uint dwCtrlEvent, uint dwProcessGroupId);

    internal static bool IsExecutableInsideInstallRoot(string? installDir, string? executablePath)
    {
        if (string.IsNullOrWhiteSpace(installDir) || string.IsNullOrWhiteSpace(executablePath))
            return false;

        try
        {
            var root = Path.GetFullPath(installDir)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            var exe = Path.GetFullPath(executablePath);
            return exe.Length > root.Length && exe.StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    internal static bool TryGracefulConsoleBreak(Process process, int waitMs)
    {
        lock (ConsoleLock)
        {
            try
            {
                if (process.HasExited)
                    return true;

                FreeConsole();
                if (!AttachConsole((uint)process.Id))
                    return false;

                SetConsoleCtrlHandler(SwallowHandler, true);
                GenerateConsoleCtrlEvent(CtrlBreakEvent, 0);
                return process.WaitForExit(waitMs);
            }
            catch
            {
                return false;
            }
            finally
            {
                try { SetConsoleCtrlHandler(SwallowHandler, false); } catch { }
                try { FreeConsole(); } catch { }
            }
        }
    }

    public Task<RunningAppShutdownStatus> CloseRunningInstancesAsync(string installDir, TimeSpan budget,
        CancellationToken ct = default)
    {
        var owned = new List<(Process Process, string CandidateName)>();
        var seenIds = new HashSet<int>();
        var selfId = Environment.ProcessId;

        try
        {
            foreach (var name in CandidateProcessNames)
            {
                Process[] processes;
                try
                {
                    processes = Process.GetProcessesByName(name);
                }
                catch
                {
                    continue;
                }

                foreach (var process in processes)
                {
                    var keep = false;
                    try
                    {
                        var pid = process.Id;
                        if (pid == selfId || seenIds.Contains(pid))
                            continue;

                        string? path;
                        try
                        {
                            path = process.MainModule?.FileName;
                        }
                        catch
                        {
                            continue;
                        }

                        if (!IsExecutableInsideInstallRoot(installDir, path))
                            continue;

                        seenIds.Add(pid);
                        owned.Add((process, name));
                        keep = true;
                    }
                    catch
                    {
                        // Inaccessible process is not owned by us.
                    }
                    finally
                    {
                        if (!keep)
                            process.Dispose();
                    }
                }
            }

            if (owned.Count == 0)
                return Task.FromResult(RunningAppShutdownStatus.NoneRunning);

            var budgetMs = Math.Max(0, budget.TotalMilliseconds);
            var stopwatch = Stopwatch.StartNew();
            double RemainingMs() => Math.Max(0, budgetMs - stopwatch.Elapsed.TotalMilliseconds);

            // Phase a: request graceful main-window close for owned GUI/host processes.
            var windowTargets = new List<Process>();
            foreach (var (process, candidateName) in owned)
            {
                if (!WindowCloseProcessNames.Contains(candidateName) || HasProcessExited(process))
                    continue;

                try
                {
                    if (process.MainWindowHandle != IntPtr.Zero)
                    {
                        process.CloseMainWindow();
                        windowTargets.Add(process);
                    }
                }
                catch
                {
                    // Process may have exited or denied window messaging.
                }
            }

            if (windowTargets.Count > 0)
            {
                var windowCapMs = Math.Min(RemainingMs(), MaxWindowCloseWaitMs);
                WaitForProcessesToExit(windowTargets, windowCapMs);
            }

            // Phase b: send CTRL_BREAK_EVENT to still-running owned aria2c instances so they flush sessions.
            foreach (var (process, candidateName) in owned)
            {
                if (!string.Equals(candidateName, "aria2c", StringComparison.OrdinalIgnoreCase)
                    || HasProcessExited(process))
                {
                    continue;
                }

                var waitMs = (int)Math.Clamp(RemainingMs(), MinBreakWaitMs, MaxBreakWaitMs);
                TryGracefulConsoleBreak(process, waitMs);
            }

            // Phase c: terminate remaining owned processes without killing outside children.
            var killTargets = new List<Process>();
            foreach (var (process, _) in owned)
            {
                if (HasProcessExited(process))
                    continue;

                killTargets.Add(process);
                try
                {
                    process.Kill(entireProcessTree: false);
                }
                catch
                {
                    // Process may have exited between check and kill.
                }
            }

            if (killTargets.Count > 0)
            {
                var finalWaitMs = Math.Max(RemainingMs(), MinFinalKillWaitMs);
                WaitForProcessesToExit(killTargets, finalWaitMs);
            }

            var allExited = owned.All(entry => HasProcessExited(entry.Process));
            return Task.FromResult(allExited
                ? RunningAppShutdownStatus.ClosedCleanly
                : RunningAppShutdownStatus.TimedOut);
        }
        finally
        {
            foreach (var (process, _) in owned)
            {
                try { process.Dispose(); } catch { }
            }
        }
    }

    private static bool HasProcessExited(Process process)
    {
        try
        {
            return process.HasExited;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool WaitForProcessesToExit(List<Process> processes, double timeoutMs)
    {
        var remaining = processes.Where(p => !HasProcessExited(p)).ToList();
        if (remaining.Count == 0)
            return true;

        var wait = Stopwatch.StartNew();
        while (true)
        {
            remaining.RemoveAll(HasProcessExited);
            if (remaining.Count == 0)
                return true;

            var left = timeoutMs - wait.Elapsed.TotalMilliseconds;
            if (left <= 0)
                return false;

            Thread.Sleep((int)Math.Min(PollIntervalMs, Math.Max(1, Math.Ceiling(left))));
        }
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

public sealed class SandboxInstallerSystemIntegrator : IInstallerSystemIntegrator
{
    public Task RegisterAsync(InstallerRegistrationSpec spec, CancellationToken ct = default)
    {
        Directory.CreateDirectory(spec.StateRootDir);
        var chromiumJson = WindowsInstallerSystemIntegrator.BuildChromiumManifestJson(
            spec.InstallDir, spec.StateRootDir);
        WindowsInstallerSystemIntegrator.WriteValidatedHostManifest(
            spec.StateRootDir, "com.gannet.host.json", chromiumJson, NativeHostTargetBrowser.Chromium);

        var firefoxJson = JsonSerializer.Serialize(new
        {
            name = "com.gannet.host",
            description = "Gannet native messaging host (Firefox)",
            path = Path.Combine(spec.InstallDir, "host", "Gannet.Host.exe"),
            type = "stdio",
            allowed_extensions = new[] { spec.FirefoxAddOnId }
        });
        WindowsInstallerSystemIntegrator.WriteValidatedHostManifest(
            spec.StateRootDir, "com.gannet.host.firefox.json", firefoxJson, NativeHostTargetBrowser.Firefox);

        return Task.CompletedTask;
    }

    public Task UnregisterAsync(InstallerRegistrationSpec spec, CancellationToken ct = default)
        => Task.CompletedTask;
}
