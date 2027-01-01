#nullable enable
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Gannet.Core.Persistence;
using Gannet.Core.Updates;
using Microsoft.Win32;
using Xunit;

namespace Gannet.Installer.Tests;

public sealed class UpdateSandboxTests
{
    private static readonly string SystemCmdPath = Path.Combine(Environment.SystemDirectory, "cmd.exe");

    private sealed record RegistrySnapshot(string? RunValue, string? UninstallInstallLocation);

    private static string CreateTempRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-update-sandbox-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static (string PayloadRoot, string AppLayout, string HostLayout) CreatePayload(
        string parentDir,
        string name,
        string shellText,
        string hostText,
        IReadOnlyDictionary<string, string>? extraFiles = null)
    {
        var payloadRoot = Path.Combine(parentDir, name);
        var appLayout = Path.Combine(payloadRoot, "app");
        var hostLayout = Path.Combine(payloadRoot, "host");
        Directory.CreateDirectory(appLayout);
        Directory.CreateDirectory(hostLayout);
        File.WriteAllBytes(Path.Combine(appLayout, "Gannet.Shell.exe"), Encoding.ASCII.GetBytes(shellText));
        File.WriteAllBytes(Path.Combine(hostLayout, "Gannet.Host.exe"), Encoding.ASCII.GetBytes(hostText));
        if (extraFiles is not null)
        {
            foreach (var pair in extraFiles)
            {
                var full = Path.Combine(payloadRoot, pair.Key.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllBytes(full, Encoding.ASCII.GetBytes(pair.Value));
            }
        }
        return (payloadRoot, appLayout, hostLayout);
    }

    private static void SeedState(string dataRoot)
    {
        Directory.CreateDirectory(Path.Combine(dataRoot, "state"));
        var options = new PersistenceOptions { DataRootPath = dataRoot };
        var store = new AtomicJsonStore(options);
        store.SaveAsync("settings.json", "settings", 1, new { Language = "en" }).GetAwaiter().GetResult();
        store.SaveAsync("downloads.json", "downloads", 1, new { Count = 0 }).GetAwaiter().GetResult();
    }

    private static RegistrySnapshot CaptureRegistrySnapshot()
    {
        using var runKey = Registry.CurrentUser.OpenSubKey(InstallerOps.RunKeyName);
        var runVal = runKey?.GetValue(InstallerOps.RunValueName) is object rawRun
            ? Convert.ToString(rawRun)
            : null;
        using var uninstallKey = Registry.CurrentUser.OpenSubKey(InstallerOps.UninstallKeyName);
        var installLocation = uninstallKey?.GetValue("InstallLocation") is object rawInstall
            ? Convert.ToString(rawInstall)
            : null;
        return new RegistrySnapshot(runVal, installLocation);
    }

    private static Process StartCmdHolder(string exePath, string workingDirectory, List<Process> started)
    {
        var psi = new ProcessStartInfo(exePath, "/k")
        {
            WorkingDirectory = workingDirectory,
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

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            Assert.False(process.HasExited, $"Process {exePath} exited unexpectedly during startup.");
            try
            {
                if (!string.IsNullOrEmpty(process.MainModule?.FileName))
                    break;
            }
            catch
            {
                // Retry briefly while Windows finishes initializing the process.
            }
            Thread.Sleep(25);
        }
        Assert.False(process.HasExited, $"Process {exePath} did not stay running.");
        return process;
    }

    private static bool WaitForExit(Process process, TimeSpan timeout)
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

    private static void Cleanup(List<Process> started, params string[] pathsToDelete)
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

        foreach (var path in pathsToDelete)
        {
            try
            {
                if (Directory.Exists(path))
                    Directory.Delete(path, recursive: true);
                else if (File.Exists(path))
                    File.Delete(path);
            }
            catch { }
        }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Gannet.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("Repository root containing Gannet.sln not found.");
    }

    private static string LocateInstallerExe()
    {
        var repoRoot = FindRepoRoot();
        var installerBin = Path.Combine(repoRoot, "src", "Gannet.Installer", "bin");
        var segments = AppContext.BaseDirectory
            .Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
                StringSplitOptions.RemoveEmptyEntries);
        var binIndex = Array.FindIndex(segments, s => string.Equals(s, "bin", StringComparison.OrdinalIgnoreCase));
        var config = binIndex >= 0 && binIndex + 1 < segments.Length ? segments[binIndex + 1] : null;

        string? found = null;
        if (!string.IsNullOrEmpty(config))
        {
            var configDir = Path.Combine(installerBin, config);
            if (Directory.Exists(configDir))
            {
                found = Directory.EnumerateFiles(configDir, "Gannet.Installer.exe", SearchOption.AllDirectories)
                    .FirstOrDefault();
            }
        }
        else if (Directory.Exists(installerBin))
        {
            foreach (var fallbackConfig in new[] { "Release", "Debug" })
            {
                var configDir = Path.Combine(installerBin, fallbackConfig);
                if (!Directory.Exists(configDir))
                    continue;
                found = Directory.EnumerateFiles(configDir, "Gannet.Installer.exe", SearchOption.AllDirectories)
                    .FirstOrDefault();
                if (!string.IsNullOrEmpty(found))
                    break;
            }
        }

        Assert.True(!string.IsNullOrEmpty(found) && File.Exists(found),
            $"Could not locate Gannet.Installer.exe under {installerBin} (config={config ?? "<none>"}).");
        return found!;
    }

    [Fact]
    public void TryResolveUpdateSandbox_RefusesUnsafePathsAndAcceptsTempRoots()
    {
        var guid = Guid.NewGuid().ToString("N");
        var invalidCases = new[]
        {
            null,
            "",
            "   ",
            InstallerOps.InstallRoot,
            InstallerOps.DataRoot,
            Path.Combine(InstallerOps.InstallRoot, "app"),
            Path.Combine(Path.GetPathRoot(Path.GetTempPath())!, "gannet-not-temp-" + guid),
            Path.Combine(Path.GetTempPath(), "gannet-sbx", "..", "..", "gannet-escape-" + guid)
        };

        foreach (var candidate in invalidCases)
        {
            var ok = InstallerOps.TryResolveUpdateSandbox(candidate, out var badPaths, out var error);
            Assert.False(ok, $"Expected unsafe path to be refused: '{candidate}'");
            Assert.Null(badPaths);
            Assert.False(string.IsNullOrWhiteSpace(error), $"Expected error message for '{candidate}'");
        }

        var validRoot = Path.Combine(Path.GetTempPath(), "gannet-sandbox-ok-" + guid);
        var accepted = InstallerOps.TryResolveUpdateSandbox(validRoot, out var paths, out var okError);
        Assert.True(accepted, okError);
        Assert.NotNull(paths);
        Assert.Null(okError);
        Assert.Equal(Path.GetFullPath(validRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), paths!.SandboxRoot);
        Assert.Equal(Path.Combine(paths.SandboxRoot, "install"), paths.InstallRoot);
        Assert.Equal(Path.Combine(paths.SandboxRoot, "data"), paths.DataRoot);
    }

    [Fact]
    public async Task SandboxInstallerSystemIntegrator_WritesStateManifestsOnly()
    {
        var root = CreateTempRoot();
        var started = new List<Process>();
        try
        {
            var install = Path.Combine(root, "install");
            var data = Path.Combine(root, "data");
            Directory.CreateDirectory(install);
            var snapshotBefore = CaptureRegistrySnapshot();

            var integrator = new SandboxInstallerSystemIntegrator();
            await integrator.RegisterAsync(new InstallerRegistrationSpec(
                install,
                data,
                "haeddpbbkachpmpefgcpcpifedljcicm",
                "gannet-connector@example.com",
                HadPriorInstall: false));

            var chromiumPath = Path.Combine(data, "com.gannet.host.json");
            var firefoxPath = Path.Combine(data, "com.gannet.host.firefox.json");
            Assert.True(File.Exists(chromiumPath));
            Assert.True(File.Exists(firefoxPath));

            using (var doc = JsonDocument.Parse(await File.ReadAllTextAsync(chromiumPath)))
            {
                Assert.Equal(
                    Path.Combine(install, "host", "Gannet.Host.exe"),
                    doc.RootElement.GetProperty("path").GetString());
            }
            using (var doc = JsonDocument.Parse(await File.ReadAllTextAsync(firefoxPath)))
            {
                Assert.Equal(
                    Path.Combine(install, "host", "Gannet.Host.exe"),
                    doc.RootElement.GetProperty("path").GetString());
            }

            Assert.False(File.Exists(Path.Combine(install, "README-recovery.md")));
            Assert.Empty(Directory.GetFiles(root, "*.lnk", SearchOption.AllDirectories));
            Assert.Equal(snapshotBefore, CaptureRegistrySnapshot());
        }
        finally
        {
            Cleanup(started, root);
        }
    }

    [Fact]
    public void InstallTransactional_Sandbox_InstallsOnlyUnderSandbox()
    {
        var root = CreateTempRoot();
        var started = new List<Process>();
        try
        {
            var sandboxDir = Path.Combine(root, "sandbox");
            Assert.True(InstallerOps.TryResolveUpdateSandbox(sandboxDir, out var paths, out var error), error);
            var (_, appLayout, hostLayout) = CreatePayload(root, "payload-v1", "shell-v1", "host-v1");
            var snapshotBefore = CaptureRegistrySnapshot();

            var log = new List<string>();
            var tx = InstallerOps.InstallTransactional(
                appLayout,
                hostLayout,
                log,
                null,
                new SemanticVersion(1, 2, 0),
                new SemanticVersion(1, 2, 1),
                paths);

            Assert.True(tx.Succeeded, tx.Reason);
            Assert.Contains("TRANSACTION-COMMIT", log);
            Assert.Equal(
                Encoding.ASCII.GetBytes("shell-v1"),
                File.ReadAllBytes(Path.Combine(paths!.InstallRoot, "app", "Gannet.Shell.exe")));
            Assert.Equal(
                Encoding.ASCII.GetBytes("host-v1"),
                File.ReadAllBytes(Path.Combine(paths.InstallRoot, "host", "Gannet.Host.exe")));
            Assert.Contains("1.2.1", File.ReadAllText(Path.Combine(paths.InstallRoot, "install-version.json")));
            Assert.True(File.Exists(Path.Combine(paths.DataRoot, "com.gannet.host.json")));
            Assert.Equal(snapshotBefore, CaptureRegistrySnapshot());
        }
        finally
        {
            Cleanup(started, root);
        }
    }

    [Fact]
    public void InstallTransactional_Sandbox_StopsOwnedProcessesAndLeavesOutsideCopiesAlive()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = CreateTempRoot();
        var started = new List<Process>();
        try
        {
            var sandboxDir = Path.Combine(root, "sandbox");
            Assert.True(InstallerOps.TryResolveUpdateSandbox(sandboxDir, out var paths, out var error), error);
            var (_, appV1, hostV1) = CreatePayload(root, "payload-v1", "shell-v1", "host-v1");
            var logV1 = new List<string>();
            var txV1 = InstallerOps.InstallTransactional(
                appV1,
                hostV1,
                logV1,
                null,
                new SemanticVersion(1, 1, 0),
                new SemanticVersion(1, 2, 0),
                paths);
            Assert.True(txV1.Succeeded, txV1.Reason);
            SeedState(paths!.DataRoot);

            var outsideDir = Path.Combine(paths.SandboxRoot, "outside");
            Directory.CreateDirectory(outsideDir);
            var outsideHostExe = Path.Combine(outsideDir, "Gannet.Host.exe");
            var outsideDotnetExe = Path.Combine(outsideDir, "dotnet.exe");
            File.Copy(SystemCmdPath, outsideHostExe);
            File.Copy(SystemCmdPath, outsideDotnetExe);

            var outsideHost = StartCmdHolder(outsideHostExe, outsideDir, started);
            var outsideDotnet = StartCmdHolder(outsideDotnetExe, outsideDir, started);

            var ownedHostExe = Path.Combine(paths.InstallRoot, "host", "Gannet.Host.exe");
            File.Copy(SystemCmdPath, ownedHostExe, overwrite: true);
            var ownedHost = StartCmdHolder(ownedHostExe, outsideDir, started);

            var (_, appV2, hostV2) = CreatePayload(root, "payload-v2", "shell-v2", "host-v2");
            var logV2 = new List<string>();
            var txV2 = InstallerOps.InstallTransactional(
                appV2,
                hostV2,
                logV2,
                null,
                new SemanticVersion(1, 2, 0),
                new SemanticVersion(1, 2, 1),
                paths);

            Assert.True(txV2.Succeeded, txV2.Reason);
            Assert.True(WaitForExit(ownedHost, TimeSpan.FromSeconds(5)), "Owned Gannet.Host.exe should have exited.");
            Assert.False(outsideHost.HasExited, "Outside Gannet.Host.exe must remain alive.");
            Assert.False(outsideDotnet.HasExited, "Outside dotnet.exe must remain alive.");
        }
        finally
        {
            Cleanup(started, root);
        }
    }

    [Fact]
    public void InstallTransactional_Sandbox_ViewerHoldingAppFolder_SucceedsViaFallback()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = CreateTempRoot();
        var started = new List<Process>();
        try
        {
            var sandboxDir = Path.Combine(root, "sandbox");
            Assert.True(InstallerOps.TryResolveUpdateSandbox(sandboxDir, out var paths, out var error), error);
            var (_, appV1, hostV1) = CreatePayload(
                root,
                "payload-v1",
                "shell-v1",
                "host-v1",
                new Dictionary<string, string> { ["app/old.dll"] = "old-dll" });
            var logV1 = new List<string>();
            var txV1 = InstallerOps.InstallTransactional(
                appV1,
                hostV1,
                logV1,
                null,
                new SemanticVersion(1, 1, 0),
                new SemanticVersion(1, 2, 0),
                paths);
            Assert.True(txV1.Succeeded, txV1.Reason);
            SeedState(paths!.DataRoot);

            var viewer = StartCmdHolder(SystemCmdPath, Path.Combine(paths.InstallRoot, "app"), started);

            var (_, appV2, hostV2) = CreatePayload(root, "payload-v2", "shell-v2", "host-v2");
            var logV2 = new List<string>();
            var txV2 = InstallerOps.InstallTransactional(
                appV2,
                hostV2,
                logV2,
                null,
                new SemanticVersion(1, 2, 0),
                new SemanticVersion(1, 2, 1),
                paths);

            Assert.True(txV2.Succeeded, txV2.Reason);
            Assert.Equal(
                Encoding.ASCII.GetBytes("shell-v2"),
                File.ReadAllBytes(Path.Combine(paths.InstallRoot, "app", "Gannet.Shell.exe")));
            Assert.Contains("1.2.1", File.ReadAllText(Path.Combine(paths.InstallRoot, "install-version.json")));
            Assert.False(File.Exists(Path.Combine(paths.InstallRoot, "app", "old.dll")));
            Assert.True(File.Exists(Path.Combine(paths.DataRoot, "com.gannet.host.json")));
            Assert.False(viewer.HasExited, "CWD viewer cmd.exe should remain alive.");
        }
        finally
        {
            Cleanup(started, root);
        }
    }

    [Fact]
    public void InstallerExe_UpdateSandboxCli_InstallsAndReports()
    {
        if (!OperatingSystem.IsWindows()) return;
        var exe = LocateInstallerExe();
        var root = CreateTempRoot();
        var started = new List<Process>();
        try
        {
            var sandboxDir = Path.Combine(root, "sandbox");
            var (payloadRoot, _, _) = CreatePayload(root, "payload", "shell-cli", "host-cli");
            var reportPath = Path.Combine(root, "update-report.txt");
            var snapshotBefore = CaptureRegistrySnapshot();

            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("--update");
            psi.ArgumentList.Add("--sandbox-root");
            psi.ArgumentList.Add(sandboxDir);
            psi.ArgumentList.Add("--payload-root");
            psi.ArgumentList.Add(payloadRoot);
            psi.ArgumentList.Add("--from-version");
            psi.ArgumentList.Add("1.2.0");
            psi.ArgumentList.Add("--to-version");
            psi.ArgumentList.Add("1.2.1");
            psi.ArgumentList.Add("--report");
            psi.ArgumentList.Add(reportPath);

            using var process = Process.Start(psi);
            Assert.NotNull(process);
            if (!process!.WaitForExit(180_000))
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                Assert.Fail("Gannet.Installer.exe --update timed out after 180 s.");
            }

            Assert.True(File.Exists(reportPath), $"Expected report at {reportPath}");
            var report = File.ReadAllText(reportPath);
            Assert.True(process.ExitCode == 0, $"Expected exit code 0, got {process.ExitCode}. Report:\n{report}");
            Assert.Contains("UPDATE-OK (sandbox)", report);
            Assert.Contains("restart skipped (sandbox)", report);
            Assert.Contains("TRANSACTION-COMMIT", report);
            Assert.True(File.Exists(Path.Combine(sandboxDir, "install", "app", "Gannet.Shell.exe")));
            Assert.Contains("1.2.1", File.ReadAllText(Path.Combine(sandboxDir, "install", "install-version.json")));
            Assert.True(File.Exists(Path.Combine(sandboxDir, "data", "com.gannet.host.json")));
            Assert.Equal(snapshotBefore, CaptureRegistrySnapshot());
        }
        finally
        {
            Cleanup(started, root);
        }
    }

    [Fact]
    public void InstallerExe_UpdateSandboxCli_RefusesOutsideTempRoot()
    {
        if (!OperatingSystem.IsWindows()) return;
        var exe = LocateInstallerExe();
        var root = CreateTempRoot();
        var started = new List<Process>();
        try
        {
            var notADirFile = Path.Combine(root, "sandbox-is-a-file.txt");
            File.WriteAllText(notADirFile, "not a directory");
            var (payloadRoot, _, _) = CreatePayload(root, "payload", "shell-cli", "host-cli");
            var reportPath = Path.Combine(root, "refuse-report.txt");

            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("--update");
            psi.ArgumentList.Add("--sandbox-root");
            psi.ArgumentList.Add(notADirFile);
            psi.ArgumentList.Add("--payload-root");
            psi.ArgumentList.Add(payloadRoot);
            psi.ArgumentList.Add("--from-version");
            psi.ArgumentList.Add("1.2.0");
            psi.ArgumentList.Add("--to-version");
            psi.ArgumentList.Add("1.2.1");
            psi.ArgumentList.Add("--report");
            psi.ArgumentList.Add(reportPath);

            using var process = Process.Start(psi);
            Assert.NotNull(process);
            if (!process!.WaitForExit(180_000))
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                Assert.Fail("Gannet.Installer.exe --update timed out after 180 s.");
            }

            Assert.NotEqual(0, process.ExitCode);
            Assert.True(File.Exists(reportPath), $"Expected report at {reportPath}");
            var report = File.ReadAllText(reportPath);
            Assert.Contains("UPDATE-FAIL: sandbox refused", report);
        }
        finally
        {
            Cleanup(started, root);
        }
    }
}
