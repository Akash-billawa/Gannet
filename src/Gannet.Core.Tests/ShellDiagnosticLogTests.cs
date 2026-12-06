using Gannet.Core.Security;
using Gannet.Shell;

namespace Gannet.Core.Tests;

public sealed class ShellDiagnosticLogTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gannet-log-tests-" + Guid.NewGuid().ToString("N"));

    public ShellDiagnosticLogTests() => Directory.CreateDirectory(_root);

    [Fact]
    public void Append_RedactsSecretsBeforeWriting()
    {
        var path = Path.Combine(_root, "redacted.log");
        var log = NewLog();

        log.Append(path,
            "Authorization: Bearer BEARER_SECRET\n" +
            "Cookie: session=COOKIE_SECRET\n" +
            "url=https://user:PASSWORD_SECRET@example.org/file?token=QUERY_SECRET&passkey=TRACKER_SECRET\n");

        var text = File.ReadAllText(path);
        Assert.DoesNotContain("BEARER_SECRET", text, StringComparison.Ordinal);
        Assert.DoesNotContain("COOKIE_SECRET", text, StringComparison.Ordinal);
        Assert.DoesNotContain("PASSWORD_SECRET", text, StringComparison.Ordinal);
        Assert.DoesNotContain("QUERY_SECRET", text, StringComparison.Ordinal);
        Assert.DoesNotContain("TRACKER_SECRET", text, StringComparison.Ordinal);
        Assert.Contains("example.org", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Append_CountsUtf8Bytes()
    {
        var path = Path.Combine(_root, "utf8.log");
        var message = new string('é', 300);

        NewLog().Append(path, message);

        Assert.Equal(600, new FileInfo(path).Length);
    }

    [Fact]
    public void Append_RotatesCurrentFileToHonorAggregateCap()
    {
        var first = Path.Combine(_root, "first.log");
        var second = Path.Combine(_root, "second.log");
        var log = NewLog(1024);

        log.Append(first, new string('a', 700));
        log.Append(second, new string('b', 300));
        log.Append(first, new string('c', 200));

        Assert.Equal(200, new FileInfo(first).Length);
        Assert.Equal(300, new FileInfo(second).Length);
        Assert.True(new FileInfo(first).Length + new FileInfo(second).Length <= 1024);
    }

    [Fact]
    public void Append_CountsExistingBytesAndDropsWhenNoRoom()
    {
        var first = Path.Combine(_root, "existing.log");
        var second = Path.Combine(_root, "blocked.log");
        File.WriteAllBytes(first, new byte[900]);
        var log = NewLog(1024);

        log.Append(first, "x");
        log.Append(second, new string('x', 200));

        Assert.Equal(901, new FileInfo(first).Length);
        Assert.False(File.Exists(second));
    }

    [Fact]
    public void Append_DropsOversizeRecordWithoutCreatingFile()
    {
        var path = Path.Combine(_root, "oversize.log");

        NewLog(1024).Append(path, new string('x', 1025));

        Assert.False(File.Exists(path));
    }

    [Fact]
    public void Append_ThrowingRedactorNeverFallsBackToPlaintext()
    {
        var path = Path.Combine(_root, "throw.log");

        NewLog(redactor: new ThrowingRedactor()).Append(path, "secret");

        Assert.False(File.Exists(path));
    }

    [Fact]
    public void Append_ConcurrentWritesStayWithinCapAndDoNotInterleave()
    {
        var first = Path.Combine(_root, "concurrent-a.log");
        var second = Path.Combine(_root, "concurrent-b.log");
        var log = NewLog(4096);

        Parallel.For(0, 200, i =>
        {
            var path = i % 2 == 0 ? first : second;
            log.Append(path, $"{i:D4}-{Guid.NewGuid():N}\n");
        });

        var files = Directory.GetFiles(_root, "concurrent-*.log");
        Assert.True(files.Sum(path => new FileInfo(path).Length) <= 4096);
        foreach (var file in files)
        {
            foreach (var line in File.ReadAllLines(file)) Assert.Matches(@"^[0-9]{4}-[0-9a-f]{32}$", line);
        }
    }

    [Fact]
    public void RuntimeLogSites_UseCentralLoggerAndStartupLogIsProfileScoped()
    {
        var root = FindRepoRoot();
        var app = File.ReadAllText(Path.Combine(root, "src", "Gannet.Shell", "App.xaml.cs"));
        var capture = File.ReadAllText(Path.Combine(root, "src", "Gannet.Shell", "CaptureService.cs"));
        var models = File.ReadAllText(Path.Combine(root, "src", "Gannet.Shell", "DownloadModels.cs"));
        var orphan = File.ReadAllText(Path.Combine(root, "src", "Gannet.Shell", "EngineOrphanCleanup.cs"));
        var coordinator = File.ReadAllText(Path.Combine(root, "src", "Gannet.Shell", "TorrentEngineCoordinator.cs"));

        Assert.Contains("ShellDiagnosticLog.Default.Append", app, StringComparison.Ordinal);
        Assert.Contains("ShellDiagnosticLog.Default.Append", capture, StringComparison.Ordinal);
        Assert.Contains("ShellDiagnosticLog.Default.Append", models, StringComparison.Ordinal);
        Assert.Contains("ShellDiagnosticLog.Default.Append", orphan, StringComparison.Ordinal);
        Assert.Contains("ShellDiagnosticLog.Default.Append", coordinator, StringComparison.Ordinal);
        Assert.DoesNotContain("C:\\REA\\startup.log", app, StringComparison.Ordinal);
        Assert.True(app.IndexOf("TryEnableFromCommandLine", StringComparison.Ordinal)
            < app.IndexOf("ProfileRoot.UnderRoot(\"startup.log\")", StringComparison.Ordinal));
    }

    private static ShellDiagnosticLog NewLog(long maxTotalBytes = 52_428_800, ILogRedactor? redactor = null)
        => new(redactor, new ResourceLimitsPolicy { MaxLogTotalBytes = checked((int)maxTotalBytes) });

    private static string FindRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Gannet.sln")))
                return directory.FullName;
            directory = directory.Parent;
        }
        throw new InvalidOperationException("Repository root (Gannet.sln) not found.");
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private sealed class ThrowingRedactor : ILogRedactor
    {
        public string Redact(string? input) => throw new InvalidOperationException("redaction failed");
        public string RedactUri(Uri? uri) => throw new InvalidOperationException("redaction failed");
    }
}
