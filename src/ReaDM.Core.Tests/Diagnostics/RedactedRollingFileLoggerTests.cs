using ReaDM.Core.Diagnostics;
using ReaDM.Core.Security;
using Xunit;

namespace ReaDM.Core.Tests.Diagnostics;

public class RedactedRollingFileLoggerTests
{
    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "readm-wp3-logger-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    [Fact]
    public async Task EveryLine_IsRedactedBeforeDisk()
    {
        var root = NewRoot();
        try
        {
            await using var logger = new RedactedRollingFileLogger(root, 1024 * 1024, 512 * 1024);
            var secrets = new[]
            {
                "Authorization: Bearer SUPERSECRET123",
                "Cookie: sid=SUPERSECRET123",
                "Proxy-Authorization: Basic SUPERSECRET123",
                "https://user:pass@host/a?token=SUPERSECRET123",
                "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJzdXBlcnNlY3JldCJ9.SUPERSECRET123signature"
            };
            foreach (var secret in secrets)
                await logger.WriteAsync(DiagnosticLogLevel.Error, secret);

            var raw = string.Join("\n", Directory.GetFiles(root, "readm.log*")
                .SelectMany(f => File.ReadAllLines(f)));
            foreach (var secret in new[] { "SUPERSECRET123", "Bearer SUPERSECRET", "user:pass@" })
                Assert.DoesNotContain(secret, raw, StringComparison.Ordinal);
            var entries = await logger.ReadRecentEntriesAsync(50);
            Assert.Equal(5, entries.Count);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task Rotation_EnforcesTotalCap_AndKeepsNewestEntries()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = NewRoot();
        try
        {
            await using var logger = new RedactedRollingFileLogger(root, 8 * 1024, 2 * 1024);
            for (var i = 0; i < 200; i++)
                await logger.WriteAsync(DiagnosticLogLevel.Info, "entry " + i + " " + new string('x', 100));
            var files = Directory.GetFiles(root, "readm.log*");
            var total = files.Sum(f => new FileInfo(f).Length);
            Assert.True(total <= 8 * 1024, $"total={total}");
            var entries = await logger.ReadRecentEntriesAsync(10);
            Assert.NotEmpty(entries);
            Assert.Contains("entry 199", entries[0].Message);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task JunctionLogDirectory_IsRejected()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = NewRoot();
        try
        {
            var real = Path.Combine(root, "real");
            var junction = Path.Combine(root, "junction");
            Directory.CreateDirectory(real);
            var psi = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
            { UseShellExecute = false, CreateNoWindow = true };
            psi.ArgumentList.Add("/c"); psi.ArgumentList.Add("mklink"); psi.ArgumentList.Add("/J");
            psi.ArgumentList.Add(junction); psi.ArgumentList.Add(real);
            using var process = System.Diagnostics.Process.Start(psi)!;
            await process.WaitForExitAsync();
            await Assert.ThrowsAsync<System.Security.SecurityException>(() =>
                Task.Run(() => new RedactedRollingFileLogger(junction)));
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task ConcurrentWriters_CompleteWithoutIOException()
    {
        var root = NewRoot();
        try
        {
            await using var logger = new RedactedRollingFileLogger(root, 4 * 1024 * 1024, 1024 * 1024);
            var tasks = Enumerable.Range(0, 16).Select(i => Task.Run(async () =>
            {
                for (var j = 0; j < 10; j++) await logger.WriteAsync(DiagnosticLogLevel.Info, $"t{i}-{j}");
            })).ToArray();
            await Task.WhenAll(tasks);
            var entries = await logger.ReadRecentEntriesAsync(200);
            Assert.Equal(160, entries.Count);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }
}
