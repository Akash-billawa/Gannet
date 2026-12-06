using Gannet.Core.Diagnostics.CrashReporting;
using Xunit;

namespace Gannet.Core.Tests.CrashReporting;

public sealed class CrashReportingTests
{
    [Fact]
    public void RedactsSecretsEmailsAndUserNamesInPaths()
    {
        var input = "Authorization: Bearer abc123\n" +
                    "https://alice:secret@example.com/file?token=abc&x=1\n" +
                    "cookie: session=abc\n" +
                    "mail alice@example.com\n" +
                    @"open C:\Users\alice\Downloads\file.bin and /home/alice/file";
        var redacted = CrashRedactor.Redact(input);

        Assert.DoesNotContain("abc123", redacted);
        Assert.DoesNotContain("secret", redacted);
        Assert.DoesNotContain("alice@example.com", redacted);
        Assert.DoesNotContain(@"C:\Users\alice", redacted);
        Assert.DoesNotContain("/home/alice", redacted);
        Assert.DoesNotContain("token=abc", redacted);
        Assert.Contains("[REDACTED_EMAIL]", redacted);
        Assert.Contains("[REDACTED]", redacted);
    }

    [Fact]
    public void FingerprintIgnoresMessageAddressesAndLineNumbers()
    {
        var first = Report("System.InvalidOperationException", "boom", "App.Work", 10);
        var second = Report("System.InvalidOperationException", "different text", "App.Work", 99);
        var third = Report("System.InvalidOperationException", "boom", "App.Other", 10);

        Assert.Equal(CrashFingerprint.Compute(first), CrashFingerprint.Compute(second));
        Assert.NotEqual(CrashFingerprint.Compute(first), CrashFingerprint.Compute(third));
    }

    [Fact]
    public void ReportStartsWithAiNoteAndOrdersTheUsefulSectionsFirst()
    {
        var report = CrashReportFactory.Create(CrashKinds.Crash,
            new InvalidOperationException("boom from alice@example.com"),
            new CrashCaptureContext
            {
                CurrentScreen = "Downloads",
                StackUnavailableNote = null,
                RecentLogs = Enumerable.Range(0, 120).Select(i => $"log {i}").ToList(),
                Breadcrumbs = Enumerable.Range(0, 60).Select(i => new CrashBreadcrumb
                {
                    At = DateTimeOffset.UnixEpoch.AddSeconds(i),
                    Category = "ui",
                    Message = $"action {i}"
                }).ToList()
            });

        var markdown = CrashMarkdown.Render(report);

        Assert.StartsWith(CrashReport.AiNote, markdown);
        Assert.Contains("## Summary", markdown);
        Assert.Contains("## Metadata", markdown);
        Assert.Contains("## Error", markdown);
        Assert.Contains("## Stack trace", markdown);
        Assert.Contains("[APP]", markdown);
        Assert.Contains("## Last actions", markdown);
        Assert.Contains("## State", markdown);
        Assert.Contains("## Recent logs", markdown);
        Assert.Contains("## User description", markdown);
        Assert.Contains("## Other threads", markdown);
        Assert.Contains("## Loaded modules", markdown);
        Assert.True(markdown.IndexOf("## Summary", StringComparison.Ordinal) <
                    markdown.IndexOf("## Metadata", StringComparison.Ordinal));
        Assert.True(markdown.IndexOf("## State", StringComparison.Ordinal) <
                    markdown.IndexOf("## Recent logs", StringComparison.Ordinal));
        Assert.True(markdown.IndexOf("## User description", StringComparison.Ordinal) <
                    markdown.IndexOf("## Loaded modules", StringComparison.Ordinal));
        Assert.Contains("log 119", markdown);
        Assert.DoesNotContain("log 0", markdown);
        Assert.DoesNotContain("alice@example.com", markdown);
    }

    [Fact]
    public void FreezeReportUsesUnavailableStackAndFreezeHeading()
    {
        var report = CrashReportFactory.Create(CrashKinds.Freeze, null, new CrashCaptureContext
        {
            Summary = "The UI thread did not pump for 10s.",
            StackUnavailableNote = "unavailable (UI thread blocked; dump attached)"
        });

        var markdown = CrashMarkdown.Render(report);
        Assert.Equal("Gannet stopped responding", CrashKinds.Heading(report.Kind));
        Assert.Contains("## Stack trace", markdown);
        Assert.Contains("unavailable (UI thread blocked; dump attached)", markdown);
        Assert.Contains("- Crash dump: unavailable", markdown);
    }

    [Fact]
    public void GitHubUrlIsBoundedAndCarriesFingerprint()
    {
        var report = Report("System.Exception", new string('x', 5000), "App.Work", 12);
        report.Fingerprint = CrashFingerprint.Compute(report);
        report.Summary = "Summary " + new string('y', 5000);
        report.StackTrace = Enumerable.Range(0, 50).Select(i => new CrashFrame
        {
            Index = i,
            IsApp = true,
            Method = $"App.Method{i}",
            Text = $"[APP] at App.Method{i} in C:\\very\\long\\path\\file{i}.cs:12"
        }).ToList();

        var url = GitHubIssueUrl.BuildNewIssueUrl(report, "Akash-billawa/Gannet", 2000);

        Assert.True(url.Length <= 2000, $"URL was {url.Length} characters");
        Assert.Contains(report.Fingerprint, url);
        Assert.StartsWith("https://github.com/Akash-billawa/Gannet/issues/new?", url);
    }

    [Fact]
    public void StoreKeepsOnlyTheNewestTenReports()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-crash-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new CrashReportStore(root);
            for (var i = 0; i < 13; i++)
            {
                var report = Report("System.Exception", "boom", "App.Work", i);
                report.ReportId = Guid.NewGuid().ToString("N");
                report.CreatedUtc = DateTimeOffset.UtcNow.AddSeconds(i);
                store.Save(report);
                Thread.Sleep(2);
            }

            Assert.Equal(10, store.EnumerateReportDirectories().Count);
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }

    [Fact]
    public void BreadcrumbsAreBoundedAndRedacted()
    {
        var buffer = new CrashBreadcrumbBuffer(3);
        for (var i = 0; i < 5; i++) buffer.Add("ui", $"click {i} alice@example.com");
        var snapshot = buffer.Snapshot();

        Assert.Equal(3, snapshot.Count);
        Assert.Equal("click 2 [REDACTED_EMAIL]", snapshot[0].Message);
        Assert.Equal("click 4 [REDACTED_EMAIL]", snapshot[2].Message);
    }

    private static CrashReport Report(string type, string message, string method, int line) => new()
    {
        Kind = CrashKinds.Crash,
        Error = new CrashError { Type = type, Message = message, CauseChain = "unavailable" },
        StackTrace = new List<CrashFrame>
        {
            new() { Index = 0, Method = method, IsApp = true, Line = line, Text = $"[APP] at {method}" }
        }
    };
}
