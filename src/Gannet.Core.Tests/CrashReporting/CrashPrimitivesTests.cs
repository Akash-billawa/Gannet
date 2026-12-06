using System.Diagnostics;
using Gannet.Core.Diagnostics.CrashReporting;
using Xunit;

namespace Gannet.Core.Tests.CrashReporting;

public sealed class CrashPrimitivesTests
{
    [Fact]
    public void ExceptionSummaryIsOneLineRedactedAndIncludesTopGannetFrame()
    {
        Exception captured;
        try
        {
            ThrowWithInnerAndNewlines();
            throw new InvalidOperationException("unreachable");
        }
        catch (Exception ex)
        {
            captured = ex;
        }

        var report = CrashReportFactory.Create(CrashKinds.Crash, captured);

        Assert.DoesNotContain("\r", report.Summary);
        Assert.DoesNotContain("\n", report.Summary);
        Assert.True(report.Summary.Length <= 320);
        Assert.DoesNotContain("alice@example.com", report.Summary);
        Assert.Contains("[REDACTED_EMAIL]", report.Summary);
        Assert.Contains(nameof(CrashPrimitivesTests), report.Summary);

        Assert.NotNull(report.Error);
        Assert.DoesNotContain("\n", report.Error!.Message);
        Assert.DoesNotContain("\n", report.Error.CauseChain);
        Assert.True(report.Error.Message.Length <= 1000);
        Assert.True(report.Error.CauseChain.Length <= 1000);
    }

    [Fact]
    public void SampledFreezeStackProducesAppUiFramesAndFreezeSummary()
    {
        var sampled = new List<string>
        {
            "   at System.Threading.Monitor.Wait(Object obj)",
            @"   at Gannet.Shell.MainWindow.OnLoaded() in C:\Users\alice\MainWindow.xaml.cs:line 12",
            "   at Gannet.Core.Engine.RunLoop() in Engine.cs:88"
        };

        for (var i = 0; i < 45; i++)
            sampled.Add($"   at External.Lib.Step{i}()");

        var report = CrashReportFactory.Create(CrashKinds.Freeze, null, new CrashCaptureContext
        {
            SampledUiStack = sampled
        });

        Assert.Equal(40, report.StackTrace.Count);
        Assert.All(report.StackTrace, f => Assert.Equal("UI", f.Thread));
        for (var i = 0; i < report.StackTrace.Count; i++)
            Assert.Equal(i, report.StackTrace[i].Index);

        var appFrame = report.StackTrace[1];
        Assert.True(appFrame.IsApp);
        Assert.Equal("Gannet.Shell.MainWindow.OnLoaded()", appFrame.Method);
        Assert.Equal(12, appFrame.Line);
        Assert.NotNull(appFrame.File);
        Assert.DoesNotContain("alice", appFrame.File);
        Assert.StartsWith("[APP] ", appFrame.Text);

        var secondAppFrame = report.StackTrace[2];
        Assert.True(secondAppFrame.IsApp);
        Assert.Equal("Gannet.Core.Engine.RunLoop()", secondAppFrame.Method);
        Assert.Equal("Engine.cs", secondAppFrame.File);
        Assert.Equal(88, secondAppFrame.Line);

        Assert.Equal("Gannet stopped responding (last UI frame: Gannet.Shell.MainWindow.OnLoaded())", report.Summary);
    }

    [Fact]
    public void EmptySampledStackKeepsUnavailableBehaviorAndPlainSummary()
    {
        var report = CrashReportFactory.Create(CrashKinds.AbnormalExit, null, new CrashCaptureContext
        {
            SampledUiStack = new List<string>(),
            StackUnavailableNote = "unavailable (no stack)"
        });

        Assert.Single(report.StackTrace);
        Assert.Equal("unavailable (no stack)", report.StackTrace[0].Text);
        Assert.Equal("The previous session ended without a clean shutdown.", report.Summary);
    }

    [Fact]
    public void AbnormalExitReportHasNoFakeErrorSectionOrTemplateHeading()
    {
        var report = CrashReportFactory.Create(CrashKinds.AbnormalExit, null, new CrashCaptureContext
        {
            StackUnavailableNote = "unavailable (previous process exited without writing a crash report)"
        });

        var markdown = CrashMarkdown.Render(report);

        Assert.Null(report.Error);
        Assert.DoesNotContain("## Error", markdown);
        Assert.Contains("## Summary", markdown);
        Assert.Contains("## Loaded modules", markdown);
        Assert.DoesNotContain("## Other threads\r\n\r\nunavailable\r\n## Loaded modules", markdown);
        Assert.DoesNotContain("## Other threads\n\nunavailable\n## Loaded modules", markdown);
        Assert.Equal("Gannet closed unexpectedly", CrashKinds.Heading(CrashKinds.AbnormalExit));
    }

    [Fact]
    public void RedactsCredentialsAwsKeysGithubTokensAndPreservesOrdinaryWords()
    {
        var input =
            "password=my-secret-pass\n" +
            "api_key: super_secret_value\n" +
            "client_secret=cs_12345\n" +
            "aws=AKIAIOSFODNN7EXAMPLE\n" +
            "temp=ASIA1234567890ABCDEF\n" +
            "gh=ghp_1234567890abcdefghij\n" +
            "openai=sk-1234567890abcdefghij\n" +
            "words: tokenizer and keyboard stay intact\n" +
            "already=[REDACTED] and token=[REDACTED_JWT]";

        var redacted = CrashRedactor.Redact(input);

        Assert.Contains("password=[REDACTED]", redacted);
        Assert.Contains("api_key: [REDACTED]", redacted);
        Assert.Contains("client_secret=[REDACTED]", redacted);
        Assert.Contains("[REDACTED_AWS_KEY]", redacted);
        Assert.Contains("[REDACTED_GITHUB_TOKEN]", redacted);
        Assert.Contains("[REDACTED_API_KEY]", redacted);
        Assert.Contains("tokenizer", redacted);
        Assert.Contains("keyboard", redacted);
        Assert.Contains("already=[REDACTED]", redacted);
        Assert.Contains("token=[REDACTED_JWT]", redacted);

        Assert.DoesNotContain("my-secret-pass", redacted);
        Assert.DoesNotContain("super_secret_value", redacted);
        Assert.DoesNotContain("cs_12345", redacted);
        Assert.DoesNotContain("AKIAIOSFODNN7EXAMPLE", redacted);
        Assert.DoesNotContain("ASIA1234567890ABCDEF", redacted);
        Assert.DoesNotContain("ghp_1234567890abcdefghij", redacted);
        Assert.DoesNotContain("sk-1234567890abcdefghij", redacted);
    }

    [Fact]
    public void SessionStoreTracksStartupCrashesCleanExitsAndAbnormalExits()
    {
        var root = CreateTempDirectory();
        try
        {
            var store = new CrashSessionStore(root);
            var t0 = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

            var s1 = store.Begin("1.0.0", 1001, t0);
            Assert.Equal(0, s1.StartupCrashes);
            Assert.False(s1.CleanExit);
            Assert.False(s1.ReportWritten);

            store.MarkReportWritten(Path.Combine(root, "r1"), t0.AddSeconds(15));
            var prev1 = store.ReadPrevious();
            Assert.NotNull(prev1);
            Assert.True(prev1!.ReportWritten);
            Assert.False(CrashSessionStore.IsAbnormalExit(prev1));

            var s2 = store.Begin("1.0.0", 1002, t0.AddSeconds(20));
            Assert.Equal(1, s2.StartupCrashes);

            // Session 2 crashes without writing a report or clean exit.
            var prev2 = store.ReadPrevious();
            Assert.True(CrashSessionStore.IsAbnormalExit(prev2));

            store.MarkCleanExit(t0.AddSeconds(40));
            var prevClean = store.ReadPrevious();
            Assert.NotNull(prevClean);
            Assert.True(prevClean!.CleanExit);
            Assert.False(CrashSessionStore.IsAbnormalExit(prevClean));

            var s3 = store.Begin("1.0.0", 1003, t0.AddSeconds(45));
            Assert.Equal(0, s3.StartupCrashes);
            Assert.Equal(s3.SessionId, store.Current?.SessionId);

            // A session that reached its main window and was then killed is an
            // abnormal exit, not a startup crash.
            store.Begin("1.0.0", 1004, t0.AddSeconds(50));
            store.MarkMainWindowLoaded(t0.AddSeconds(56));
            var s5 = store.Begin("1.0.0", 1005, t0.AddSeconds(70));
            Assert.Equal(0, s5.StartupCrashes);
        }
        finally
        {
            TryDeleteDirectory(root);
        }
    }

    [Fact]
    public void BreadcrumbJournalBoundsMemoryAndFileRedactsAndReloads()
    {
        var root = CreateTempDirectory();
        var journalPath = Path.Combine(root, "breadcrumbs", "trail.jsonl");
        try
        {
            var journal = new CrashBreadcrumbJournal(journalPath, maxLines: 200, capacity: 50);
            for (var i = 0; i < 60; i++)
                journal.Add("ui", $"step {i} alice@example.com");

            Assert.Equal(50, journal.Count);
            var snap60 = journal.Snapshot();
            Assert.Equal(50, snap60.Count);
            Assert.Equal("step 10 [REDACTED_EMAIL]", snap60[0].Message);
            Assert.Equal("step 59 [REDACTED_EMAIL]", snap60[^1].Message);
            Assert.DoesNotContain("alice@example.com", File.ReadAllText(journalPath));

            for (var i = 60; i < 250; i++)
                journal.Add("nav", $"page {i}");

            var diskLines = File.ReadAllLines(journalPath);
            Assert.True(diskLines.Length <= 200, $"Expected <= 200 lines, got {diskLines.Length}");
            Assert.Equal(200, diskLines.Length);

            var reloaded = new CrashBreadcrumbJournal(journalPath, maxLines: 200, capacity: 50);
            Assert.Equal(50, reloaded.Count);
            var recent = reloaded.LoadRecent(10);
            Assert.Equal(10, recent.Count);
            Assert.Equal("page 249", recent[^1].Message);

            reloaded.Clear();
            Assert.Equal(0, reloaded.Count);
            Assert.Empty(reloaded.LoadRecent());

            // Reloading must not rewrite old action times to "now".
            var fixedPath = Path.Combine(root, "breadcrumbs", "fixed.jsonl");
            var fixedAt = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
            File.WriteAllLines(fixedPath, new[]
            {
                $"{{\"at\":\"{fixedAt:O}\",\"category\":\"ui\",\"message\":\"open settings\"}}"
            });
            var fixedJournal = new CrashBreadcrumbJournal(fixedPath);
            var fixedSnapshot = fixedJournal.Snapshot();
            Assert.Single(fixedSnapshot);
            Assert.Equal(fixedAt, fixedSnapshot[0].At);
            Assert.Equal("open settings", fixedSnapshot[0].Message);
        }
        finally
        {
            TryDeleteDirectory(root);
        }
    }

    [Fact]
    public void FreezeMonitorReportsOncePerGapUntilBeatOrResume()
    {
        long ticks = 1_000_000;
        var monitor = new CrashFreezeMonitor(TimeSpan.FromSeconds(5), () => ticks);

        Assert.False(monitor.ShouldReport());

        ticks += Stopwatch.Frequency * 4;
        Assert.False(monitor.ShouldReport());

        ticks += Stopwatch.Frequency * 1;
        Assert.True(monitor.ShouldReport());
        Assert.False(monitor.ShouldReport());

        ticks += Stopwatch.Frequency * 20;
        Assert.False(monitor.ShouldReport());

        monitor.Beat();
        Assert.False(monitor.ShouldReport());

        ticks += Stopwatch.Frequency * 5;
        Assert.True(monitor.ShouldReport());

        monitor.Resume();
        Assert.False(monitor.ShouldReport());

        var clamped = new CrashFreezeMonitor(TimeSpan.Zero, () => ticks);
        Assert.Equal(TimeSpan.FromSeconds(10), clamped.Threshold);
    }

    [Fact]
    public void DumpWriterWritesNonZeroDumpOnWindows()
    {
        if (!OperatingSystem.IsWindows()) return;

        var root = CreateTempDirectory();
        try
        {
            var dumpPath = CrashDumpWriter.TryWrite(root);
            Assert.NotNull(dumpPath);
            Assert.True(File.Exists(dumpPath));
            Assert.True(new FileInfo(dumpPath!).Length > 0);
        }
        finally
        {
            TryDeleteDirectory(root);
        }
    }

    [Fact]
    public void ReportStoreTracksPendingAndPresentedMarkersAndHandlesShortIds()
    {
        var root = CreateTempDirectory();
        try
        {
            var store = new CrashReportStore(root);

            var shortReport = new CrashReport { ReportId = "ab" };
            var shortDir = store.CreateDirectory(shortReport);
            Assert.True(Directory.Exists(shortDir));

            var emptyReport = new CrashReport { ReportId = "" };
            var emptyDir = store.CreateDirectory(emptyReport);
            Assert.True(Directory.Exists(emptyDir));

            var report = new CrashReport
            {
                ReportId = Guid.NewGuid().ToString("N"),
                Kind = CrashKinds.Crash,
                Summary = "boom"
            };
            var (_, jsonPath) = store.Save(report);
            var reportDir = Path.GetDirectoryName(jsonPath)!;

            Assert.True(store.IsPending(reportDir));
            Assert.True(File.Exists(Path.Combine(reportDir, CrashReportStore.PendingMarkerFileName)));
            Assert.Equal(jsonPath, store.FindLatestPendingReportJson());

            store.MarkPresented(reportDir);

            Assert.False(store.IsPending(reportDir));
            Assert.False(File.Exists(Path.Combine(reportDir, CrashReportStore.PendingMarkerFileName)));
            Assert.True(File.Exists(Path.Combine(reportDir, CrashReportStore.PresentedMarkerFileName)));
            Assert.Null(store.FindLatestPendingReportJson());
        }
        finally
        {
            TryDeleteDirectory(root);
        }
    }

    private static void ThrowWithInnerAndNewlines()
    {
        try
        {
            throw new ArgumentException("inner\nline with\textra   spaces");
        }
        catch (Exception inner)
        {
            throw new InvalidOperationException("boom from alice@example.com\r\non second line", inner);
        }
    }

    private static string CreateTempDirectory() =>
        Path.Combine(Path.GetTempPath(), "gannet-crash-primitives-" + Guid.NewGuid().ToString("N"));

    private static void TryDeleteDirectory(string path)
    {
        try { Directory.Delete(path, recursive: true); }
        catch { }
    }
}
