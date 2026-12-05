using System.IO.Compression;
using System.Text;
using Gannet.Core.Diagnostics;
using Gannet.Core.Install;
using Gannet.Core.Persistence;
using Xunit;

namespace Gannet.Core.Tests.Diagnostics;

public class DiagnosticsBundleAndSelfRepairTests
{
    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp3-diag-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "state"));
        return root;
    }

    [Fact]
    public async Task HealthService_HealthyThenCorruptStore()
    {
        var root = NewRoot();
        try
        {
            var options = new PersistenceOptions { DataRootPath = root };
            var store = new AtomicJsonStore(options);
            await store.SaveAsync("settings.json", "settings", 1, new Payload { Name = "ok" });
            await store.SaveAsync("downloads.json", "downloads", 1, new Payload { Name = "ok" });
            var service = new DiagnosticsHealthService(store, root);
            var good = await service.RunAsync();
            Assert.Equal(HealthCheckSeverity.Healthy, good.OverallSeverity);

            await File.WriteAllTextAsync(Path.Combine(options.StateDirectory, "settings.json"), "BROKEN");
            var bad = await service.RunAsync();
            Assert.NotEqual(HealthCheckSeverity.Healthy, bad.OverallSeverity);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task Bundle_ContainsRequiredFiles_AndNoSecrets()
    {
        var root = NewRoot();
        try
        {
            var report = new SystemDiagnosticReport(HealthCheckSeverity.Healthy,
                new[] { new DiagnosticCheckResult("Paths", HealthCheckSeverity.Healthy, "Storage locations are safe.") },
                DateTimeOffset.UtcNow);
            var logs = new[]
            {
                new DiagnosticLogEntry(DateTimeOffset.UtcNow, DiagnosticLogLevel.Error,
                    "Authorization: Bearer SUPERSECRET123 Cookie: sid=SUPERSECRET123")
            };
            var exporter = new DiagnosticsBundleExporter();
            var result = await exporter.ExportAsync(root, report, logs);
            Assert.True(result.IsSuccess, result.Reason);
            using var archive = ZipFile.OpenRead(result.BundlePath!);
            var names = archive.Entries.Select(e => e.FullName).ToArray();
            Assert.Contains("health-report.json", names);
            Assert.Contains("settings-summary.json", names);
            Assert.Contains("environment.json", names);
            Assert.Contains("gannet.log", names);
            var allText = new StringBuilder();
            foreach (var entry in archive.Entries)
                using (var reader = new StreamReader(entry.Open(), Encoding.UTF8))
                    allText.Append(await reader.ReadToEndAsync());
            Assert.DoesNotContain("SUPERSECRET123", allText.ToString());
            Assert.DoesNotContain(Environment.UserName, allText.ToString());
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task SelfRepair_DoesNotTouchCompletedFiles()
    {
        var root = NewRoot();
        try
        {
            var options = new PersistenceOptions { DataRootPath = root };
            var store = new AtomicJsonStore(options);
            await store.SaveAsync("settings.json", "settings", 1, new Payload { Name = "ok" });
            await File.WriteAllTextAsync(Path.Combine(options.StateDirectory, "orphan.tmp"), "junk");
            var important = Path.Combine(root, "important.pdf");
            var original = new byte[] { 1, 2, 3, 4, 5 };
            await File.WriteAllBytesAsync(important, original);

            var upgrade = new UpgradeTransactionManager(options, store);
            var service = new SelfRepairService(store, new StubRecovery(), upgrade, options.StateDirectory);
            var result = await service.RunSelfRepairAsync();
            Assert.True(result.IsSuccess, result.Reason);
            Assert.Equal(original, await File.ReadAllBytesAsync(important));
            Assert.False(File.Exists(Path.Combine(options.StateDirectory, "orphan.tmp")));
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    private sealed record Payload { public string Name { get; set; } = ""; }

    private sealed class StubRecovery : IRecoveryCoordinator
    {
        public Task<RecoveryReport> RunStartupRecoveryAsync(CancellationToken ct = default)
            => Task.FromResult(RecoveryReport.Empty());
        public Task MarkCleanShutdownAsync(CancellationToken ct = default) => Task.CompletedTask;
    }
}
