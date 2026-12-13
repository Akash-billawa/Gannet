using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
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
        Assert.Contains("## Error detail", markdown);
        Assert.Contains("No error was captured for this report.", markdown);
        Assert.DoesNotContain("## Error\r", markdown);
        Assert.DoesNotContain("## Error\n", markdown);
        Assert.Contains("## Summary", markdown);
        Assert.Contains("## Loaded modules", markdown);
        Assert.DoesNotContain("## Other threads\r\n\r\nunavailable\r\n## Loaded modules", markdown);
        Assert.DoesNotContain("## Other threads\n\nunavailable\n## Loaded modules", markdown);
        Assert.Equal("Gannet closed unexpectedly", CrashKinds.Heading(CrashKinds.AbnormalExit));
    }

    [Fact]
    public void SyntheticErrorDirectSummaryWithAppFrameRendersErrorDetailBeforeMetadata()
    {
        var report = CrashReportFactory.Create(CrashKinds.NativeCrash, null, new CrashCaptureContext
        {
            SyntheticErrorType = "Native exception 0xE0000001",
            SyntheticErrorMessage = "An unhandled native exception (0xE0000001) terminated the process.",
            SampledUiStack = new List<string>
            {
                @"   at Gannet.Shell.App.OnStartup() in C:\src\App.xaml.cs:line 42"
            }
        });

        Assert.StartsWith("Native exception 0xE0000001: An unhandled native exception", report.Summary);
        Assert.Contains("App.xaml.cs:42", report.Summary);

        var markdown = CrashMarkdown.Render(report);
        var errorDetailIdx = markdown.IndexOf("## Error detail", StringComparison.Ordinal);
        var metadataIdx = markdown.IndexOf("## Metadata", StringComparison.Ordinal);
        Assert.True(errorDetailIdx >= 0);
        Assert.True(metadataIdx > errorDetailIdx);

        var errorDetailBlock = markdown[errorDetailIdx..metadataIdx];
        Assert.Contains("Native exception 0xE0000001: An unhandled native exception (0xE0000001) terminated the process.", errorDetailBlock);
        Assert.Contains("  File \"C:\\src\\App.xaml.cs\", line 42, in Gannet.Shell.App.OnStartup()", errorDetailBlock);
        Assert.DoesNotContain("Caused by:", errorDetailBlock);
    }

    [Fact]
    public void SyntheticErrorWithoutFramesProducesDirectTypeMessageWithoutParens()
    {
        var report = CrashReportFactory.Create(CrashKinds.NativeCrash, null, new CrashCaptureContext
        {
            SyntheticErrorType = "Type",
            SyntheticErrorMessage = "Message"
        });

        Assert.Equal("Type: Message", report.Summary);
        Assert.DoesNotContain("()", report.Summary);

        var fallbackReport = CrashReportFactory.Create(CrashKinds.NativeCrash, null, new CrashCaptureContext
        {
            SyntheticErrorType = "Type"
        });
        Assert.Equal("Type: unavailable", fallbackReport.Summary);
    }

    [Fact]
    public void ExceptionWithInnerCauseRendersErrorDetailWithCausedByBeforeMetadata()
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
        var markdown = CrashMarkdown.Render(report);

        var errorDetailIdx = markdown.IndexOf("## Error detail", StringComparison.Ordinal);
        var metadataIdx = markdown.IndexOf("## Metadata", StringComparison.Ordinal);
        Assert.True(errorDetailIdx >= 0);
        Assert.True(metadataIdx > errorDetailIdx);

        var errorDetailBlock = markdown[errorDetailIdx..metadataIdx];
        Assert.Contains("Caused by:", errorDetailBlock);
        Assert.Contains("System.ArgumentException", errorDetailBlock);
    }

    [Fact]
    public void ErrorDetailSkipsFilePlaceholderWhenPickedFrameHasLineWithoutUsableFile()
    {
        var report = new CrashReport
        {
            Kind = CrashKinds.Crash,
            Error = new CrashError
            {
                Type = "System.InvalidOperationException",
                Message = "Boom"
            },
            StackTrace = new List<CrashFrame>
            {
                new()
                {
                    Index = 0,
                    IsApp = true,
                    File = "unavailable",
                    Line = 42,
                    Method = "Gannet.Shell.App.Work()"
                }
            }
        };

        var markdown = CrashMarkdown.Render(report);
        var errorDetailIdx = markdown.IndexOf("## Error detail", StringComparison.Ordinal);
        var metadataIdx = markdown.IndexOf("## Metadata", StringComparison.Ordinal);
        Assert.True(errorDetailIdx >= 0);
        Assert.True(metadataIdx > errorDetailIdx);

        var errorDetailBlock = markdown[errorDetailIdx..metadataIdx];
        Assert.Contains("  line 42, in Gannet.Shell.App.Work()", errorDetailBlock);
        Assert.DoesNotContain("File \"unavailable\"", errorDetailBlock);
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

    [Fact]
    public void FactoryExtractsWin32AndSyntheticCodesAndKeepsFingerprintStable()
    {
        var win32Report = CrashReportFactory.Create(CrashKinds.Crash, new Win32Exception(126));
        Assert.NotNull(win32Report.Error);
        Assert.Equal("0x0000007E", win32Report.Error!.Code);
        Assert.False(string.IsNullOrWhiteSpace(win32Report.Error.Source));

        var nativeReport = CrashReportFactory.Create(CrashKinds.NativeCrash, null, new CrashCaptureContext
        {
            SyntheticErrorType = "Native exception 0xE0000001",
            SyntheticErrorMessage = "Native boom"
        });
        Assert.NotNull(nativeReport.Error);
        Assert.Equal("0xE0000001", nativeReport.Error!.Code);
        Assert.Equal("Native exception", nativeReport.Error.Source);

        var nonExceptionReport = CrashReportFactory.Create(CrashKinds.BackgroundCrash, null, new CrashCaptureContext
        {
            SyntheticErrorType = "System.Text.StringBuilder",
            SyntheticErrorMessage = "non-exception object"
        });
        Assert.NotNull(nonExceptionReport.Error);
        Assert.Null(nonExceptionReport.Error!.Code);
        Assert.Equal("System.Text.StringBuilder", nonExceptionReport.Error.Source);

        var r1 = new CrashReport
        {
            Kind = CrashKinds.Crash,
            Error = new CrashError { Type = "System.ComponentModel.Win32Exception", Message = "a", Code = null },
            StackTrace = new List<CrashFrame> { new() { Index = 0, IsApp = true, Method = "Gannet.Shell.App.Run" } }
        };
        var r2 = new CrashReport
        {
            Kind = CrashKinds.Crash,
            Error = new CrashError { Type = "System.ComponentModel.Win32Exception", Message = "a", Code = "0x0000007E" },
            StackTrace = new List<CrashFrame> { new() { Index = 0, IsApp = true, Method = "Gannet.Shell.App.Run" } }
        };
        Assert.Equal(CrashFingerprint.Compute(r1), CrashFingerprint.Compute(r2));
    }

    [Fact]
    public void SessionStorePersistsHeartbeatPhaseExitCodeAndLoadsLegacyJson()
    {
        var root = CreateTempDirectory();
        try
        {
            var store = new CrashSessionStore(root);
            var t0 = new DateTimeOffset(2026, 12, 10, 10, 0, 0, TimeSpan.Zero);
            var t1 = t0.AddSeconds(5);
            var t2 = t0.AddSeconds(12);
            var t3 = t0.AddSeconds(20);

            store.Begin("1.0.6", 5555, t0, argumentCount: 2, argumentSwitches: "--test-mode,--smoke", testMode: true, smokeMode: true, environmentSummary: "processors=8");
            store.MarkPhase("main-window-loaded", t1);
            store.MarkHeartbeat(t2, "main-window-loaded");
            store.MarkBreadcrumb(t2, "ui", "clicked start");
            store.SetExitCode(42, t2);
            store.MarkCleanExit(t3);

            var reloaded = store.ReadPrevious();
            Assert.NotNull(reloaded);
            Assert.Equal("main-window-loaded", reloaded!.StartupPhase);
            Assert.Equal(t3, reloaded.LastHeartbeatUtc);
            Assert.Equal(42, reloaded.ExitCode);
            Assert.Equal(2, reloaded.ArgumentCount);
            Assert.Equal("--test-mode,--smoke", reloaded.ArgumentSwitches);
            Assert.True(reloaded.TestMode);
            Assert.True(reloaded.SmokeMode);
            Assert.Equal("ui", reloaded.LastBreadcrumbCategory);
            Assert.Equal("clicked start", reloaded.LastBreadcrumbMessage);

            // Legacy schema v1 JSON without any of the new fields must still deserialize cleanly.
            var legacyJson = """
                {
                  "schemaVersion": 1,
                  "sessionId": "legacy123",
                  "startedUtc": "2026-12-01T10:00:00+00:00",
                  "cleanExit": false,
                  "reportWritten": false,
                  "processId": 999,
                  "startupCrashes": 0,
                  "appVersion": "1.0.0"
                }
                """;
            File.WriteAllText(store.SessionPath, legacyJson);
            var legacy = store.ReadPrevious();
            Assert.NotNull(legacy);
            Assert.Equal("legacy123", legacy!.SessionId);
            Assert.Null(legacy.LastHeartbeatUtc);
            Assert.Null(legacy.StartupPhase);
            Assert.Null(legacy.ExitCode);
            Assert.Null(legacy.ArgumentCount);
            Assert.Null(legacy.TestMode);
        }
        finally
        {
            TryDeleteDirectory(root);
        }
    }

    [Fact]
    public void DiagnosticsSanitizesArgumentsAndAllowlistsEnvironment()
    {
        var args = new[]
        {
            "--url",
            "https://alice:supersecret@example.com/file?token=xyz",
            "--api-key=sk-1234567890abcdefghij",
            "--Test-Mode",
            "--test-mode",
            "--smoke-dialogs-report",
            "positional_secret_value"
        };

        var sanitized = CrashDiagnostics.SanitizeArguments(args);
        Assert.Equal(7, sanitized.Count);
        Assert.True(sanitized.HasTestMode);
        Assert.True(sanitized.HasSmokeMode);
        Assert.Equal("--url,--api-key,--test-mode,--test-mode,--smoke-dialogs-report", sanitized.Switches);
        Assert.DoesNotContain("supersecret", sanitized.Switches);
        Assert.DoesNotContain("sk-1234567890abcdefghij", sanitized.Switches);
        Assert.DoesNotContain("positional_secret_value", sanitized.Switches);

        const string secretVarName = "GANNET_DIAG_TEST_SECRET_VAR";
        const string secretVarValue = "SECRET_VALUE_MUST_NOT_LEAK_987654";
        var prior = Environment.GetEnvironmentVariable(secretVarName);
        try
        {
            Environment.SetEnvironmentVariable(secretVarName, secretVarValue);
            var envSummary = CrashDiagnostics.EnvironmentSummary();
            Assert.Contains("processors=", envSummary);
            Assert.Contains("arch=", envSummary);
            Assert.Contains("culture=", envSummary);
            Assert.Contains("tz=", envSummary);
            Assert.DoesNotContain(secretVarValue, envSummary);
            Assert.DoesNotContain(secretVarName, envSummary);
        }
        finally
        {
            Environment.SetEnvironmentVariable(secretVarName, prior);
        }
    }

    [Fact]
    public void EventParsersExtractDotNetRuntimeAndApplicationErrorEvidence()
    {
        var dotnetText = """
            Application: Gannet.Shell.exe
            Framework Version: v10.0.0
            Description: The process was terminated due to an unhandled exception.
            Exception Info: System.InvalidOperationException: Boom (0x80131509)
               at Gannet.Shell.App.OnStartup()
            """;
        var parsedDotNet = CrashDiagnostics.ParseDotNetRuntimeEventText(
            dotnetText,
            new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));
        Assert.NotNull(parsedDotNet);
        Assert.Contains("System.InvalidOperationException", parsedDotNet);
        Assert.Contains("0x80131509", parsedDotNet);

        var appErrorText = """
            Faulting application name: Gannet.Shell.exe, version: 1.0.6.0, time stamp: 0x65432100
            Faulting module name: KERNELBASE.dll, version: 10.0.26100.1, time stamp: 0x11223344
            Exception code: 0xe0000001
            Fault offset: 0x000000000003c32c
            Faulting process id: 0x1092
            """;
        var parsedAppError = CrashDiagnostics.ParseApplicationErrorEventText(appErrorText, processId: 0x1092);
        Assert.NotNull(parsedAppError);
        Assert.Contains("KERNELBASE.dll", parsedAppError);
        Assert.Contains("0xE0000001", parsedAppError);
        Assert.Contains("(match)", parsedAppError);
    }

    [Fact]
    public void MarkdownRendersDiagnosisBetweenErrorDetailAndMetadataAndHandlesEmptyReport()
    {
        var abnormal = new CrashReport
        {
            Kind = CrashKinds.AbnormalExit,
            Breadcrumbs = new List<CrashBreadcrumb>
            {
                new()
                {
                    At = new DateTimeOffset(2026, 12, 10, 11, 59, 0, TimeSpan.Zero),
                    Category = "startup",
                    Message = "persistence ready"
                }
            },
            State = new CrashState
            {
                Values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [CrashStateKeys.PreviousLastHeartbeatUtc] = "2026-12-10T11:59:10.0000000+00:00",
                    [CrashStateKeys.PreviousExitCode] = "-1073741819",
                    [CrashStateKeys.PreviousStartupPhase] = "session-begin"
                }
            }
        };

        var md = CrashMarkdown.Render(abnormal);
        var errorDetailIdx = md.IndexOf("## Error detail", StringComparison.Ordinal);
        var diagnosisIdx = md.IndexOf("## Diagnosis", StringComparison.Ordinal);
        var metadataIdx = md.IndexOf("## Metadata", StringComparison.Ordinal);

        Assert.True(errorDetailIdx >= 0);
        Assert.True(diagnosisIdx > errorDetailIdx);
        Assert.True(metadataIdx > diagnosisIdx);

        var diagBlock = md[diagnosisIdx..metadataIdx];
        Assert.Contains("- Exit code: -1073741819", diagBlock);
        Assert.Contains("- Last heartbeat: 2026-12-10T11:59:10.0000000+00:00", diagBlock);
        Assert.Contains("- Last action: 2026-12-10T11:59:00.0000000+00:00 [startup] persistence ready", diagBlock);
        Assert.Contains("- Phase: session-begin", diagBlock);

        var empty = new CrashReport { Kind = CrashKinds.AbnormalExit };
        var emptyMd = CrashMarkdown.Render(empty);
        var emptyDiagIdx = emptyMd.IndexOf("## Diagnosis", StringComparison.Ordinal);
        var emptyMetaIdx = emptyMd.IndexOf("## Metadata", StringComparison.Ordinal);
        var emptyDiagBlock = emptyMd[emptyDiagIdx..emptyMetaIdx];
        Assert.Contains("unavailable", emptyDiagBlock);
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
