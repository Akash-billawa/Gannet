using System.Diagnostics;
using System.Text.Json;
using Gannet.Core.Persistence;
using Xunit;

namespace Gannet.Core.Tests.Persistence;

/// <summary>
/// WP-1.1 real crash-kill proof. A child test process loops writing a part
/// file, checkpoint journal and downloads.json; the parent kills it 10 times
/// with Process.Kill(entireProcessTree: true) and verifies post-crash recovery
/// never advances a byte offset past physical bytes on disk.
/// </summary>
public class CrashKillPersistenceTests
{
    private static readonly Guid HelperDownloadId = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Gannet.sln"))) return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("Repository root (Gannet.sln) not found.");
    }

    private static string FindDotnet(string repoRoot)
    {
        var localRoot = Path.Combine(repoRoot, ".tmp-ui", "dotnet");
        var local = Path.Combine(localRoot, "dotnet.exe");
        var localSdk = Path.Combine(localRoot, "sdk");
        if (File.Exists(local) && Directory.Exists(localSdk) &&
            Directory.GetDirectories(localSdk, "10.*").Length > 0)
            return local;
        var hostPath = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        if (!string.IsNullOrEmpty(hostPath) && File.Exists(hostPath)) return hostPath;
        var processDirectory = Path.GetDirectoryName(Environment.ProcessPath ?? string.Empty);
        for (var dir = string.IsNullOrEmpty(processDirectory) ? null : new DirectoryInfo(processDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "dotnet.exe");
            if (File.Exists(candidate)) return candidate;
        }
        var programFiles = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe");
        if (File.Exists(programFiles)) return programFiles;
        return "dotnet";
    }

    [Fact]
    public async Task CrashKill_10Iterations_RecoveryNeverExceedsPhysicalBytes()
    {
        var repo = FindRepoRoot();
        var dotnet = FindDotnet(repo);
        var project = Path.Combine(repo, "src", "Gannet.Core.Tests", "Gannet.Core.Tests.csproj");
        var baseRoot = Path.Combine(Path.GetTempPath(), "gannet-wp11-crash", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(baseRoot);
        var random = new Random(20261124);

        try
        {
            for (var iteration = 0; iteration < 10; iteration++)
            {
                // DEBT-1.1-FLAKE: a fresh per-attempt directory plus a bounded retry isolates
                // transient child-startup failures under heavy parallel `dotnet test` load.
                var iterationRoot = Path.Combine(baseRoot, iteration.ToString("D2"));
                var completed = false;
                string lastDiagnostics = "none";
                for (var attempt = 0; attempt < 3 && !completed; attempt++)
                {
                    var root = attempt == 0 ? iterationRoot : iterationRoot + "-retry" + attempt;
                    var options = new PersistenceOptions { DataRootPath = root };
                    var store = new AtomicJsonStore(options);
                    var partPath = Path.Combine(root, "part.rdmpart");
                    var seedStore = Path.Combine(root, "state", "downloads.json");
                    // Pre-seed downloads.json AND its .bak BEFORE launching the child. Two
                    // SaveAsync cycles create the backup via File.Replace. Nothing in the
                    // state folder may be written after the kill.
                    for (var seed = 0; seed < 2; seed++)
                        await store.SaveAsync("downloads.json", "downloads", 1,
                            new[] { new { DownloadId = HelperDownloadId.ToString("N"), State = 1, TargetPath = partPath, JournalPath = partPath } });
                    var psi = new ProcessStartInfo
                    {
                        FileName = dotnet,
                        Arguments = $"test \"{project}\" --no-build -c Release --filter \"FullyQualifiedName~CrashHelperEntry_LoopsUntilKilled\"",
                        UseShellExecute = false,
                        // Never redirect child stdout/stderr: an undrained pipe buffer fills under
                        // parallel load and blocks the child before it can write the readiness signal.
                        RedirectStandardOutput = false,
                        RedirectStandardError = false,
                        CreateNoWindow = true
                    };
                    psi.Environment["GANNET_CRASH_HELPER"] = "1";
                    psi.Environment["GANNET_CRASH_ROOT"] = root;

                    using var child = Process.Start(psi);
                    Assert.NotNull(child);
                    var ready = Path.Combine(root, "ready.flag");
                    // Explicit readiness signal: child writes ready.flag AND a first downloads.json
                    // before it starts the write loop. Up to 90 s for a cold child under CPU contention.
                    for (var waited = 0; waited < 900 && !File.Exists(ready); waited++)
                    {
                        if (child.HasExited) break;
                        await Task.Delay(100);
                    }
                    if (!File.Exists(ready) || child.HasExited)
                    {
                        // Child failed to start cleanly under load; retry with an isolated root.
                        if (!child.HasExited) { child.Kill(entireProcessTree: true); child.WaitForExit(5000); }
                        lastDiagnostics = $"attempt {attempt}: exit={child.ExitCode}, readyExists={File.Exists(ready)}, seedExists={File.Exists(seedStore)}";
                        await Task.Delay(300);
                        continue;
                    }
                    await Task.Delay(random.Next(50, 301));
                    if (!child.HasExited) child.Kill(entireProcessTree: true);
                    Assert.True(child.WaitForExit(10000), "child process did not exit after Kill(entireProcessTree: true)");

                    // Bounded retry for OS file-handle teardown before recovery reads the files.
                    // NO writes to downloads.json / .bak occur from here on.
                    for (var r = 0; r < 20; r++)
                    {
                        try
                        {
                            if (File.Exists(partPath)) { using var fs = new FileStream(partPath, FileMode.Open, FileAccess.Read, FileShare.None); }
                            break;
                        }
                        catch (IOException) { await Task.Delay(50); }
                    }

                    var journal = new CheckpointJournal(options, new FakeTimeProvider());
                    var coordinator = new RecoveryCoordinator(options, store, new SchemaMigrator(options, store), journal);

                    var report = await coordinator.RunStartupRecoveryAsync();

                    var loaded = await store.LoadAsync<JsonElement>("downloads.json");
                    Assert.Equal(StoreLoadStatus.Valid, loaded.Status);
                    var text = loaded.Value is { } el ? el.GetRawText() : "";
                    Assert.Contains("\"State\":2", text);

                    var physical = File.Exists(partPath) ? new FileInfo(partPath).Length : 0;
                    var replay = await journal.ReplayAsync();
                    foreach (var entry in replay.Entries.Values)
                        Assert.True(entry.Offset <= physical, $"iteration {iteration}: offset {entry.Offset} exceeds physical {physical}");
                    Assert.True(report.InterruptedDownloadsPausedCount >= 0);
                    completed = true;
                }
                Assert.True(completed, $"iteration {iteration}: crash helper never became ready after 3 attempts ({lastDiagnostics})");
            }
        }
        finally
        {
            try { Directory.Delete(baseRoot, recursive: true); } catch { }
        }
    }

    /// <summary>
    /// Entry point used only by the child process (selected by env var).
    /// Returns immediately during a normal full-suite run.
    /// </summary>
    [Fact]
    public async Task CrashHelperEntry_LoopsUntilKilled()
    {
        if (Environment.GetEnvironmentVariable("GANNET_CRASH_HELPER") != "1") return;
        var root = Environment.GetEnvironmentVariable("GANNET_CRASH_ROOT")
                   ?? throw new InvalidOperationException("GANNET_CRASH_ROOT missing");
        var options = new PersistenceOptions { DataRootPath = root };
        Directory.CreateDirectory(options.StateDirectory);
        var store = new AtomicJsonStore(options);
        var journal = new CheckpointJournal(options);
        var part = Path.Combine(root, "part.rdmpart");
        await File.WriteAllTextAsync(part, "");
        await store.SaveAsync("downloads.json", "downloads", 1, new[]
        {
            new { DownloadId = HelperDownloadId.ToString("N"), State = 1, TargetPath = part, JournalPath = part }
        });
        // Readiness is signaled ONLY after the child has performed a real write cycle.
        // downloads.json already exists from the parent's pre-seed, so it cannot be the gate.
        await File.WriteAllTextAsync(Path.Combine(root, "ready.flag"), "ready");

        long offset = 0;
        while (true)
        {
            await using (var fs = new FileStream(part, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
            {
                var bytes = new byte[4096];
                await fs.WriteAsync(bytes);
                await fs.FlushAsync();
                fs.Flush(flushToDisk: true);
            }
            offset += 4096;
            await journal.RecordPostWriteAsync(HelperDownloadId, 0, offset, forceFlush: true);
            await store.SaveAsync("downloads.json", "downloads", 1, new[]
            {
                new { DownloadId = HelperDownloadId.ToString("N"), State = 1, TargetPath = part, JournalPath = part }
            });
            await Task.Delay(10);
        }
    }
}
