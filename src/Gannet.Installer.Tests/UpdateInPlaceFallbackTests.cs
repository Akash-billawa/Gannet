#nullable enable
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Gannet.Core.Install;
using Gannet.Core.Updates;
using Xunit;

namespace Gannet.Installer.Tests;

public class UpdateInPlaceFallbackTests
{
    private static readonly string[] StaleKeys =
    {
        "payload.zip",
        "unpack-progress.ps1",
        "unpack.done",
        "app/old-only.dll"
    };

    private static Dictionary<string, byte[]> CreateOldFiles() => new(StringComparer.Ordinal)
    {
        ["app/Gannet.Shell.exe"] = Encoding.ASCII.GetBytes("shell-exe-v1"),
        ["app/Gannet.Core.dll"] = Encoding.ASCII.GetBytes("core-dll-v1"),
        ["host/Gannet.Host.exe"] = Encoding.ASCII.GetBytes("host-exe-v1"),
        ["runtime/shared/rt.dll"] = Encoding.ASCII.GetBytes("runtime-dll-v1"),
        ["payload.zip"] = Encoding.ASCII.GetBytes("stale-zip-bytes"),
        ["unpack-progress.ps1"] = Encoding.ASCII.GetBytes("stale-ps1-bytes"),
        ["unpack.done"] = Encoding.ASCII.GetBytes("stale-done-bytes"),
        ["app/old-only.dll"] = Encoding.ASCII.GetBytes("stale-old-dll")
    };

    private static Dictionary<string, byte[]> CreateNewPayloadFiles() => new(StringComparer.Ordinal)
    {
        ["app/Gannet.Shell.exe"] = Encoding.ASCII.GetBytes("shell-exe-v2"),
        ["app/Gannet.Core.dll"] = Encoding.ASCII.GetBytes("core-dll-v2"),
        ["host/Gannet.Host.exe"] = Encoding.ASCII.GetBytes("host-exe-v2"),
        ["runtime/shared/rt.dll"] = Encoding.ASCII.GetBytes("runtime-dll-v2"),
        ["app/Gannet.Shell.dll"] = Encoding.ASCII.GetBytes("shell-dll-v2-new")
    };

    private static byte[] SeedOldInstallAndPayload(
        TransactionalInstallerTests.Fixture f,
        Dictionary<string, byte[]> oldFiles,
        Dictionary<string, byte[]> newFiles)
    {
        f.Installed = new SemanticVersion(1, 1, 0);
        f.Target = new SemanticVersion(1, 2, 0);

        if (Directory.Exists(f.PayloadRoot))
            Directory.Delete(f.PayloadRoot, true);
        Directory.CreateDirectory(f.PayloadRoot);
        f.Hashes.Clear();

        foreach (var pair in newFiles)
            f.AddPayload(pair.Key, pair.Value);

        var oldHashes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in oldFiles)
        {
            var dest = Path.Combine(f.InstallDir, pair.Key.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.WriteAllBytes(dest, pair.Value);
            oldHashes[pair.Key] = Convert.ToHexString(SHA256.HashData(pair.Value));
        }

        var manifestPath = Path.Combine(f.InstallDir, "install-version.json");
        var manifestBytes = JsonSerializer.SerializeToUtf8Bytes(new
        {
            Version = f.Installed.ToString(),
            InstalledUtc = DateTimeOffset.UtcNow,
            FileHashes = oldHashes
        });
        File.WriteAllBytes(manifestPath, manifestBytes);
        return manifestBytes;
    }

    private static Process StartCwdHolder(string workingDirectory, string installDir, string root)
    {
        var expectedCwd = Path.GetFullPath(workingDirectory);
        var output = new ConcurrentQueue<string>();
        var ready = 0;

        var psi = new ProcessStartInfo("cmd.exe", "/k cd")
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
        process!.OutputDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            output.Enqueue($"[stdout] {e.Data}");
            if (string.Equals(e.Data.Trim(), expectedCwd, StringComparison.OrdinalIgnoreCase))
                Volatile.Write(ref ready, 1);
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            output.Enqueue($"[stderr] {e.Data}");
        };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        string FormatCaptured(bool tailOnly)
        {
            var all = string.Join(Environment.NewLine, output);
            if (all.Length == 0)
                return "<empty>";
            if (!tailOnly || all.Length <= 1500)
                return all;
            return all[^1500..];
        }

        string FormatDiagnostics(string prefix, bool includeMoveInfo = false, int successfulMoves = 0, Exception? lastMoveEx = null)
        {
            string entries;
            try
            {
                entries = Directory.Exists(root)
                    ? string.Join(", ", Directory.EnumerateFileSystemEntries(root).Select(Path.GetFileName))
                    : "<root missing>";
            }
            catch (Exception ex)
            {
                entries = $"<failed to list root: {ex.GetType().Name}: {ex.Message}>";
            }

            var sb = new StringBuilder();
            sb.AppendLine(prefix);
            sb.AppendLine($"  pid={process.Id}, hasExited={process.HasExited}");
            sb.AppendLine($"  workingDirectory={workingDirectory}");
            sb.AppendLine($"  installDir={installDir} (exists={Directory.Exists(installDir)})");
            sb.AppendLine($"  rootEntries=[{entries}]");
            if (includeMoveInfo)
            {
                sb.AppendLine($"  successfulProbeMoves={successfulMoves}");
                sb.AppendLine($"  lastMoveException={(lastMoveEx is null ? "<none>" : $"{lastMoveEx.GetType().FullName}: {lastMoveEx.Message}")}");
            }
            sb.AppendLine("  capturedOutputTail:");
            sb.Append(FormatCaptured(tailOnly: true));
            return sb.ToString();
        }

        try
        {
            var readyDeadline = DateTime.UtcNow.AddSeconds(45);
            while (Volatile.Read(ref ready) == 0)
            {
                if (process.HasExited)
                {
                    try { process.WaitForExit(1000); } catch { }
                    var exitCode = "<unavailable>";
                    try { exitCode = process.ExitCode.ToString(); } catch { }
                    Assert.Fail(
                        $"CWD holder process exited before reporting its CWD. pid={process.Id}, exitCode={exitCode}, workingDirectory={workingDirectory}{Environment.NewLine}{FormatCaptured(tailOnly: false)}");
                }

                if (DateTime.UtcNow >= readyDeadline)
                {
                    Assert.Fail(
                        FormatDiagnostics("holder did not report its CWD within 45s."));
                }

                Thread.Sleep(100);
            }

            var locked = false;
            var lockDeadline = DateTime.UtcNow.AddSeconds(20);
            var probe = Path.Combine(root, "lock-probe-" + Guid.NewGuid().ToString("N"));
            var successfulProbeMoves = 0;
            Exception? lastMoveException = null;

            while (true)
            {
                Assert.False(process.HasExited, "CWD holder process exited before acquiring directory lock.");

                var movedOut = false;
                try
                {
                    Directory.Move(installDir, probe);
                    movedOut = true;
                    successfulProbeMoves++;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    lastMoveException = ex;
                    locked = true;
                    break;
                }
                catch (Exception ex)
                {
                    lastMoveException = ex;
                    throw;
                }
                finally
                {
                    if (movedOut)
                    {
                        try
                        {
                            Directory.Move(probe, installDir);
                        }
                        catch (Exception restoreEx)
                        {
                            Assert.Fail(
                                $"Failed to restore installDir after successful probe move. probe={probe}, installDir={installDir}, error={restoreEx.GetType().FullName}: {restoreEx.Message}");
                        }
                    }
                }

                if (DateTime.UtcNow >= lockDeadline)
                    break;

                Thread.Sleep(100);
            }

            Assert.True(
                locked,
                FormatDiagnostics(
                    "Expected Directory.Move(installDir, probe) to fail while holder process has CWD inside installDir\\app within 20s.",
                    includeMoveInfo: true,
                    successfulMoves: successfulProbeMoves,
                    lastMoveEx: lastMoveException));
            return process;
        }
        catch
        {
            KillHolder(process);
            throw;
        }
    }

    private static void KillHolder(Process? process)
    {
        if (process is null) return;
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
        process.Dispose();
    }

    private static void AssertNoLeftovers(string root, string installDir)
    {
        Assert.Empty(Directory.GetDirectories(root, "install.prev.*"));
        Assert.Empty(Directory.GetDirectories(root, "install.staging.*"));
        Assert.Empty(Directory.GetDirectories(root, "install.failed.*"));
        if (Directory.Exists(installDir))
        {
            Assert.Empty(Directory.GetFiles(installDir, "*.gannet-new", SearchOption.AllDirectories));
            Assert.Empty(Directory.GetFiles(installDir, "*.gannet-restore", SearchOption.AllDirectories));
        }
    }

    [Fact]
    public async Task InPlaceFallback_ViewerHoldsCwd_UpdatesAllFilesRemovesStaleAndLeavesNoArtifacts()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var f = new TransactionalInstallerTests.Fixture();
        var oldFiles = CreateOldFiles();
        var newFiles = CreateNewPayloadFiles();
        SeedOldInstallAndPayload(f, oldFiles, newFiles);

        var holder = StartCwdHolder(Path.Combine(f.InstallDir, "app"), f.InstallDir, f.Root);
        try
        {
            var progress = new TransactionalInstallerTests.RecordingProgress();
            var result = await f.Engine().InstallAsync(f.Config(), CancellationToken.None, progress);

            Assert.True(result.Succeeded, result.Reason);
            Assert.False(result.RolledBack);
            Assert.True(f.Apps.Calls >= 3, $"Expected retry calls to CloseRunningInstancesAsync; actual: {f.Apps.Calls}");

            foreach (var pair in newFiles)
            {
                var path = Path.Combine(f.InstallDir, pair.Key.Replace('/', Path.DirectorySeparatorChar));
                Assert.True(File.Exists(path), $"Missing updated payload file: {pair.Key}");
                Assert.Equal(pair.Value, await File.ReadAllBytesAsync(path));
            }

            using (var doc = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(f.InstallDir, "install-version.json"))))
            {
                Assert.Equal(f.Target.ToString(), doc.RootElement.GetProperty("Version").GetString());
            }

            foreach (var stale in StaleKeys)
            {
                var path = Path.Combine(f.InstallDir, stale.Replace('/', Path.DirectorySeparatorChar));
                Assert.False(File.Exists(path), $"Stale file should have been deleted after commit: {stale}");
            }

            AssertNoLeftovers(f.Root, f.InstallDir);

            Assert.NotEmpty(progress.Events);
            Assert.Equal(InstallerStage.Preparing, progress.Events[0].Stage);
            Assert.Equal(InstallerStage.Completed, progress.Events[^1].Stage);
            Assert.Equal(100, progress.Events[^1].Percent);
            for (var i = 1; i < progress.Events.Count; i++)
                Assert.True(progress.Events[i].Percent >= progress.Events[i - 1].Percent,
                    $"Expected monotonic progress at index {i}: {progress.Events[i - 1].Percent} -> {progress.Events[i].Percent}");
            Assert.Contains(progress.Events, e => e.Stage == InstallerStage.FinalizingFiles && e.Percent >= 85 && e.Percent <= 89);
        }
        finally
        {
            KillHolder(holder);
        }
    }

    [Fact]
    public async Task InPlaceFallback_LockedFileDuringFallback_RollsBackAllBytesAndKeepsStaleFiles()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var f = new TransactionalInstallerTests.Fixture();
        var oldFiles = CreateOldFiles();
        var newFiles = CreateNewPayloadFiles();
        var oldManifestBytes = SeedOldInstallAndPayload(f, oldFiles, newFiles);

        var holder = StartCwdHolder(Path.Combine(f.InstallDir, "app"), f.InstallDir, f.Root);
        try
        {
            InstallTransactionResult result;
            using (var lockedStream = new FileStream(
                Path.Combine(f.InstallDir, "app", "Gannet.Core.dll"),
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read))
            {
                result = await f.Engine().InstallAsync(f.Config());
            }

            Assert.False(result.Succeeded);
            Assert.True(result.RolledBack);
            Assert.Equal("ERR_INTERRUPTED_UPGRADE", result.ErrorCode);
            Assert.StartsWith("The update was rolled back safely. ", result.Reason);

            Assert.True(Directory.Exists(f.InstallDir));
            foreach (var pair in oldFiles)
            {
                var path = Path.Combine(f.InstallDir, pair.Key.Replace('/', Path.DirectorySeparatorChar));
                Assert.True(File.Exists(path), $"Expected old file intact after rollback: {pair.Key}");
                Assert.Equal(pair.Value, await File.ReadAllBytesAsync(path));
            }

            Assert.Equal(oldManifestBytes, await File.ReadAllBytesAsync(Path.Combine(f.InstallDir, "install-version.json")));
            Assert.False(File.Exists(Path.Combine(f.InstallDir, "app", "Gannet.Shell.dll")));
            AssertNoLeftovers(f.Root, f.InstallDir);
        }
        finally
        {
            KillHolder(holder);
        }
    }

    [Fact]
    public async Task InPlaceFallback_LateFailureDuringRegistration_RollsBackOldInstallIntact()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var f = new TransactionalInstallerTests.Fixture();
        var oldFiles = CreateOldFiles();
        var newFiles = CreateNewPayloadFiles();
        var oldManifestBytes = SeedOldInstallAndPayload(f, oldFiles, newFiles);
        f.Integrator.FailRegistration = true;

        var holder = StartCwdHolder(Path.Combine(f.InstallDir, "app"), f.InstallDir, f.Root);
        try
        {
            var result = await f.Engine().InstallAsync(f.Config());

            Assert.False(result.Succeeded);
            Assert.True(result.RolledBack);
            Assert.Equal("ERR_INTERRUPTED_UPGRADE", result.ErrorCode);

            Assert.True(Directory.Exists(f.InstallDir));
            foreach (var pair in oldFiles)
            {
                var path = Path.Combine(f.InstallDir, pair.Key.Replace('/', Path.DirectorySeparatorChar));
                Assert.True(File.Exists(path), $"Expected old file intact after late rollback: {pair.Key}");
                Assert.Equal(pair.Value, await File.ReadAllBytesAsync(path));
            }

            Assert.Equal(oldManifestBytes, await File.ReadAllBytesAsync(Path.Combine(f.InstallDir, "install-version.json")));
            Assert.False(File.Exists(Path.Combine(f.InstallDir, "app", "Gannet.Shell.dll")));
            AssertNoLeftovers(f.Root, f.InstallDir);
        }
        finally
        {
            KillHolder(holder);
        }
    }

    [Fact]
    public async Task PreSwapFailure_LockedPayloadFile_LeavesExistingInstallUntouched()
    {
        using var f = new TransactionalInstallerTests.Fixture();
        var oldFiles = CreateOldFiles();
        var newFiles = CreateNewPayloadFiles();
        var oldManifestBytes = SeedOldInstallAndPayload(f, oldFiles, newFiles);

        var lockedPayloadPath = Path.Combine(f.PayloadRoot, "app", "Gannet.Shell.exe");
        using (var lockStream = new FileStream(lockedPayloadPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var result = await f.Engine().InstallAsync(f.Config());

            Assert.False(result.Succeeded);
            Assert.True(result.RolledBack);
            Assert.Equal("ERR_INTERRUPTED_UPGRADE", result.ErrorCode);
            Assert.StartsWith("The update was rolled back safely. ", result.Reason);

            Assert.True(Directory.Exists(f.InstallDir));
            foreach (var pair in oldFiles)
            {
                var path = Path.Combine(f.InstallDir, pair.Key.Replace('/', Path.DirectorySeparatorChar));
                Assert.True(File.Exists(path), $"Expected old file intact after pre-swap failure: {pair.Key}");
                Assert.Equal(pair.Value, await File.ReadAllBytesAsync(path));
            }

            Assert.Equal(oldManifestBytes, await File.ReadAllBytesAsync(Path.Combine(f.InstallDir, "install-version.json")));
            Assert.False(File.Exists(Path.Combine(f.InstallDir, "app", "Gannet.Shell.dll")));
            AssertNoLeftovers(f.Root, f.InstallDir);
        }

        var retryResult = await f.Engine().InstallAsync(f.Config());
        Assert.True(retryResult.Succeeded, retryResult.Reason);
    }

    [Fact]
    public void ComputePayloadHashes_ExcludesRootBootstrapArtifacts_IncludesNestedAndProductFiles()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "gannet-payload-hash-" + Guid.NewGuid().ToString("N"));
        try
        {
            var files = new Dictionary<string, byte[]>(StringComparer.Ordinal)
            {
                ["payload.zip"] = Encoding.ASCII.GetBytes("excluded-root-zip"),
                ["unpack-progress.ps1"] = Encoding.ASCII.GetBytes("excluded-root-ps1"),
                ["unpack.done"] = Encoding.ASCII.GetBytes("excluded-root-done"),
                ["app/Gannet.Shell.exe"] = Encoding.ASCII.GetBytes("included-shell"),
                ["app/payload.zip"] = Encoding.ASCII.GetBytes("included-nested-zip"),
                ["host/Gannet.Host.exe"] = Encoding.ASCII.GetBytes("included-host"),
                ["runtime/shared/rt.dll"] = Encoding.ASCII.GetBytes("included-runtime")
            };

            foreach (var pair in files)
            {
                var path = Path.Combine(tempRoot, pair.Key.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, pair.Value);
            }

            var reported = new List<(int Percent, string Relative)>();
            var hashes = InstallerOps.ComputePayloadHashes(tempRoot, (percent, rel) => reported.Add((percent, rel)));

            Assert.DoesNotContain("payload.zip", hashes.Keys);
            Assert.DoesNotContain("unpack-progress.ps1", hashes.Keys);
            Assert.DoesNotContain("unpack.done", hashes.Keys);

            var expectedKeys = new[]
            {
                "app/Gannet.Shell.exe",
                "app/payload.zip",
                "host/Gannet.Host.exe",
                "runtime/shared/rt.dll"
            };
            Assert.Equal(expectedKeys.Length, hashes.Count);
            Assert.Equal(expectedKeys.Length, reported.Count);
            foreach (var key in expectedKeys)
            {
                Assert.True(hashes.TryGetValue(key, out var actualHash), $"Missing expected key: {key}");
                Assert.Equal(Convert.ToHexString(SHA256.HashData(files[key])), actualHash);
            }
        }
        finally
        {
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }
}
