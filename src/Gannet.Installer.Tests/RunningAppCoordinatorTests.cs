#nullable enable
using System.Diagnostics;
using System.Runtime.InteropServices;
using Xunit;

namespace Gannet.Installer.Tests;

public sealed class RunningAppCoordinatorTests
{
    private static readonly string SystemCmdPath = Path.Combine(Environment.SystemDirectory, "cmd.exe");
    private static readonly string SystemSortPath = Path.Combine(Environment.SystemDirectory, "sort.exe");

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FreeConsole();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(uint dwProcessId);

    private static (string Root, string InstallDir, string OutsideDir) CreateWorkspace()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-coord-" + Guid.NewGuid().ToString("N"));
        var installDir = Path.Combine(root, "install");
        var outsideDir = Path.Combine(root, "outside");
        Directory.CreateDirectory(Path.Combine(installDir, "app"));
        Directory.CreateDirectory(outsideDir);
        return (root, installDir, outsideDir);
    }

    private static Process StartCmdCopy(string exePath, List<Process> started)
    {
        var psi = new ProcessStartInfo(exePath, "/k")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        var process = Process.Start(psi);
        Assert.NotNull(process);
        process!.OutputDataReceived += (_, _) => { };
        process.ErrorDataReceived += (_, _) => { };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        started.Add(process);
        WaitForProcessStarted(process, TimeSpan.FromSeconds(5));
        WaitForConsoleReady(process, TimeSpan.FromSeconds(3));
        return process;
    }

    private static Process StartSortCopy(string exePath, List<Process> started)
    {
        var psi = new ProcessStartInfo(exePath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        var process = Process.Start(psi);
        Assert.NotNull(process);
        process!.OutputDataReceived += (_, _) => { };
        process.ErrorDataReceived += (_, _) => { };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        started.Add(process);
        WaitForProcessStarted(process, TimeSpan.FromSeconds(5));
        WaitForConsoleReady(process, TimeSpan.FromSeconds(3));
        return process;
    }

    private static void WaitForConsoleReady(Process process, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            Assert.False(process.HasExited, "Process exited before its console became ready.");
            FreeConsole();
            if (AttachConsole((uint)process.Id))
            {
                FreeConsole();
                return;
            }
            Thread.Sleep(25);
        }
        Assert.Fail($"Console for process {process.Id} did not become ready within {timeout.TotalMilliseconds:F0} ms.");
    }

    private static void WaitForProcessStarted(Process process, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            Assert.False(process.HasExited, "Process exited unexpectedly during startup.");
            try
            {
                if (!string.IsNullOrEmpty(process.MainModule?.FileName))
                    return;
            }
            catch
            {
                // Retry briefly while Windows finishes initializing the process.
            }
            Thread.Sleep(25);
        }
        Assert.False(process.HasExited, "Process exited before initialization completed.");
    }

    private static bool WaitForProcessExit(Process process, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                if (process.HasExited)
                    return true;
            }
            catch (InvalidOperationException)
            {
                return true;
            }
            Thread.Sleep(25);
        }
        try { return process.HasExited; } catch (InvalidOperationException) { return true; }
    }

    private static Process? WaitForNamedProcessAtPath(string processName, string expectedPath, TimeSpan timeout)
    {
        var fullExpected = Path.GetFullPath(expectedPath);
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            foreach (var candidate in Process.GetProcessesByName(processName))
            {
                var keep = false;
                try
                {
                    var path = candidate.MainModule?.FileName;
                    if (!string.IsNullOrEmpty(path)
                        && string.Equals(Path.GetFullPath(path), fullExpected, StringComparison.OrdinalIgnoreCase))
                    {
                        keep = true;
                        return candidate;
                    }
                }
                catch
                {
                    // Skip inaccessible or exiting candidates.
                }
                finally
                {
                    if (!keep)
                        candidate.Dispose();
                }
            }
            Thread.Sleep(25);
        }
        return null;
    }

    private static void Cleanup(string root, List<Process> started)
    {
        foreach (var process in started)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    process.WaitForExit(3000);
                }
            }
            catch { }
            try { process.CancelOutputRead(); } catch { }
            try { process.CancelErrorRead(); } catch { }
            try { process.StandardInput.Dispose(); } catch { }
            try { process.StandardOutput.Dispose(); } catch { }
            try { process.StandardError.Dispose(); } catch { }
            try { process.Dispose(); } catch { }
        }

        try
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
        catch { }
    }

    [Theory]
    [InlineData(@"C:\Temp\Gannet", @"C:\Temp\Gannet\app\Gannet.Shell.exe", true)]
    [InlineData(@"C:\Temp\Gannet", @"c:\temp\gannet\APP\gannet.shell.exe", true)]
    [InlineData(@"C:/Temp/Gannet", @"C:/Temp/Gannet/app/Gannet.Shell.exe", true)]
    [InlineData(@"C:\Temp\Gannet\", @"C:\Temp\Gannet\app\Gannet.Shell.exe", true)]
    [InlineData(@"C:\Temp\Gannet", @"C:\Temp\Gannet2\app\Gannet.Shell.exe", false)]
    [InlineData(@"C:\Temp\Gannet", @"C:\Temp\Gannet\..\Other\x.exe", false)]
    [InlineData(@"C:\Temp\Gannet", @"C:\Windows\System32\dotnet.exe", false)]
    [InlineData(null, @"C:\Temp\Gannet\app\Gannet.Shell.exe", false)]
    [InlineData("", @"C:\Temp\Gannet\app\Gannet.Shell.exe", false)]
    [InlineData(@"C:\Temp\Gannet", null, false)]
    [InlineData(@"C:\Temp\Gannet", "", false)]
    [InlineData(@"C:\Temp\Gannet", @"C:\Temp\Gannet", false)]
    [InlineData(@"C:\Temp\Gannet", @"C:\Temp\Gannet\", false)]
    public void IsExecutableInsideInstallRoot_MatchesOnlyPathsUnderRoot(
        string? installDir,
        string? executablePath,
        bool expected)
    {
        Assert.Equal(expected, WindowsRunningAppCoordinator.IsExecutableInsideInstallRoot(installDir, executablePath));
    }

    [Fact]
    public async Task CloseRunningInstancesAsync_NoOwnedProcesses_ReturnsNoneRunning()
    {
        var (root, installDir, _) = CreateWorkspace();
        var started = new List<Process>();
        try
        {
            var coordinator = new WindowsRunningAppCoordinator();
            var status = await coordinator.CloseRunningInstancesAsync(installDir, TimeSpan.FromSeconds(1));
            Assert.Equal(RunningAppShutdownStatus.NoneRunning, status);
        }
        finally
        {
            Cleanup(root, started);
        }
    }

    [Fact]
    public async Task CloseRunningInstancesAsync_SameNamedExesOutsideInstall_AreNeverTouched()
    {
        if (!OperatingSystem.IsWindows()) return;
        var (root, installDir, outsideDir) = CreateWorkspace();
        var started = new List<Process>();
        try
        {
            var outsideDotnet = Path.Combine(outsideDir, "dotnet.exe");
            var outsideShell = Path.Combine(outsideDir, "Gannet.Shell.exe");
            File.Copy(SystemCmdPath, outsideDotnet);
            File.Copy(SystemCmdPath, outsideShell);

            var dotnetProc = StartCmdCopy(outsideDotnet, started);
            var shellProc = StartCmdCopy(outsideShell, started);

            var coordinator = new WindowsRunningAppCoordinator();
            var status = await coordinator.CloseRunningInstancesAsync(installDir, TimeSpan.FromSeconds(1));

            Assert.Equal(RunningAppShutdownStatus.NoneRunning, status);
            Assert.False(dotnetProc.HasExited, "Outside dotnet.exe should not have been touched.");
            Assert.False(shellProc.HasExited, "Outside Gannet.Shell.exe should not have been touched.");
        }
        finally
        {
            Cleanup(root, started);
        }
    }

    [Fact]
    public async Task CloseRunningInstancesAsync_OwnedHostProcess_IsStopped()
    {
        if (!OperatingSystem.IsWindows()) return;
        var (root, installDir, _) = CreateWorkspace();
        var started = new List<Process>();
        try
        {
            var ownedHost = Path.Combine(installDir, "app", "Gannet.Host.exe");
            File.Copy(SystemCmdPath, ownedHost);
            var hostProc = StartCmdCopy(ownedHost, started);

            var coordinator = new WindowsRunningAppCoordinator();
            var status = await coordinator.CloseRunningInstancesAsync(installDir, TimeSpan.FromSeconds(2));

            Assert.Equal(RunningAppShutdownStatus.ClosedCleanly, status);
            Assert.True(WaitForProcessExit(hostProc, TimeSpan.FromSeconds(2)), "Owned Gannet.Host.exe did not exit within 2 s.");
        }
        finally
        {
            Cleanup(root, started);
        }
    }

    [Fact]
    public async Task CloseRunningInstancesAsync_OwnedShell_DoesNotKillOutsideChild()
    {
        if (!OperatingSystem.IsWindows()) return;
        var (root, installDir, outsideDir) = CreateWorkspace();
        var started = new List<Process>();
        try
        {
            var ownedShell = Path.Combine(installDir, "app", "Gannet.Shell.exe");
            var outsideViewer = Path.Combine(outsideDir, "viewer.exe");
            File.Copy(SystemCmdPath, ownedShell);
            File.Copy(SystemCmdPath, outsideViewer);

            var shellProc = StartCmdCopy(ownedShell, started);
            await shellProc.StandardInput.WriteLineAsync($"start \"\" /b \"{outsideViewer}\" /k");
            await shellProc.StandardInput.FlushAsync();

            var viewerProc = WaitForNamedProcessAtPath("viewer", outsideViewer, TimeSpan.FromSeconds(5));
            Assert.NotNull(viewerProc);
            started.Add(viewerProc!);

            var coordinator = new WindowsRunningAppCoordinator();
            var status = await coordinator.CloseRunningInstancesAsync(installDir, TimeSpan.FromSeconds(2));

            Assert.Equal(RunningAppShutdownStatus.ClosedCleanly, status);
            Assert.True(WaitForProcessExit(shellProc, TimeSpan.FromSeconds(2)), "Owned Gannet.Shell.exe did not exit.");
            Assert.False(viewerProc!.HasExited, "Outside child viewer.exe must not be killed.");
        }
        finally
        {
            Cleanup(root, started);
        }
    }

    [Fact]
    public async Task CloseRunningInstancesAsync_OwnedAria2c_StopsViaConsoleBreak()
    {
        if (!OperatingSystem.IsWindows()) return;
        var (root, installDir, _) = CreateWorkspace();
        var started = new List<Process>();
        try
        {
            var ownedAria2c = Path.Combine(installDir, "app", "aria2c.exe");
            File.Copy(SystemSortPath, ownedAria2c);
            var ariaProc = StartSortCopy(ownedAria2c, started);

            var coordinator = new WindowsRunningAppCoordinator();
            var status = await coordinator.CloseRunningInstancesAsync(installDir, TimeSpan.FromSeconds(3));

            Assert.Equal(RunningAppShutdownStatus.ClosedCleanly, status);
            Assert.True(WaitForProcessExit(ariaProc, TimeSpan.FromSeconds(2)), "Owned aria2c.exe did not exit.");
            Assert.Equal(unchecked((int)0xC000013A), ariaProc.ExitCode);
        }
        finally
        {
            Cleanup(root, started);
        }
    }

    [Fact]
    public async Task CloseRunningInstancesAsync_BreakIgnored_FallsBackToKillWithinBudget()
    {
        if (!OperatingSystem.IsWindows()) return;
        var (root, installDir, _) = CreateWorkspace();
        var started = new List<Process>();
        try
        {
            var ownedAria2c = Path.Combine(installDir, "app", "aria2c.exe");
            File.Copy(SystemCmdPath, ownedAria2c);
            var ariaProc = StartCmdCopy(ownedAria2c, started);

            var budget = TimeSpan.FromMilliseconds(1200);
            var coordinator = new WindowsRunningAppCoordinator();
            var sw = Stopwatch.StartNew();
            var status = await coordinator.CloseRunningInstancesAsync(installDir, budget);
            sw.Stop();

            Assert.Equal(RunningAppShutdownStatus.ClosedCleanly, status);
            Assert.True(WaitForProcessExit(ariaProc, TimeSpan.FromSeconds(2)), "Owned aria2c.exe did not exit.");
            Assert.True(
                sw.Elapsed.TotalMilliseconds <= budget.TotalMilliseconds + 800,
                $"Expected shutdown within {budget.TotalMilliseconds + 800} ms, actual {sw.Elapsed.TotalMilliseconds:F0} ms.");
        }
        finally
        {
            Cleanup(root, started);
        }
    }
}
