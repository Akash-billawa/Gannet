using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Threading;
using Gannet.Core.Diagnostics.CrashReporting;
using Gannet.CrashReporter;
using Xunit;

namespace Gannet.Shell.Tests;

/// <summary>
/// Drives the real crash reporter window with sample reports and checks that
/// each kind renders its own heading, summary, evidence and actions instead of
/// the old shared template.
/// </summary>
public sealed class CrashReporterReportWindowTests
{
    private static readonly DateTimeOffset Captured =
        new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void CrashReport_RendersExceptionFrameAndActions()
    {
        RunSta(() =>
        {
            var report = SampleReport(CrashKinds.Crash);
            using var fixture = new WindowFixture(report, out var window);

            Render(window);

            Assert.Equal("Gannet crashed", window.Title);
            Assert.Equal("Gannet crashed", window.CrashHeading.Text);
            Assert.Equal("CRASH REPORT", window.KindBadgeText.Text);
            Assert.Equal("System.InvalidOperationException", window.SummaryTitle.Text);
            Assert.Equal("boom while opening settings", window.SummaryText.Text);
            Assert.Contains("Gannet.Shell.MainWindow.Work", window.SummaryLocation.Text);
            Assert.Contains("MainWindow.xaml.cs:42", window.SummaryLocation.Text);
            Assert.Equal(Visibility.Visible, window.SummaryLocation.Visibility);
            Assert.Equal("1.0.4", window.MetaVersionText.Text);
            Assert.Equal("4242", window.MetaProcessText.Text);
            Assert.Contains("Windows", window.MetaSystemText.Text);
            Assert.Contains("[APP]", window.StackText.Text);
            Assert.Contains("Gannet.Shell.MainWindow.Work", window.StackText.Text);
            Assert.Contains("opened settings", window.ActionsText.Text);
            Assert.Contains("Fingerprint: 0123456789abcdef", window.MoreText.Text);
            Assert.DoesNotContain(CrashReport.AiNote, window.StackText.Text);
            Assert.Equal(Visibility.Collapsed, window.DumpCheckBox.Visibility);
            Assert.Equal("Restart Gannet", window.RestartButton.Content);
            Assert.NotNull(window.FindResource("PrimaryButton"));
            Assert.NotNull(window.FindResource("DangerButton"));
        });
    }

    [Fact]
    public void FreezeReport_RendersTimeoutAndLastUiFrame()
    {
        RunSta(() =>
        {
            var report = SampleReport(CrashKinds.Freeze);
            report.Error = null;
            report.StackTrace = new List<CrashFrame>
            {
                new()
                {
                    Index = 0,
                    Thread = "UI",
                    Method = "Gannet.Shell.MainWindow.OnLoaded()",
                    IsApp = true,
                    Text = "[APP] Gannet.Shell.MainWindow.OnLoaded()"
                }
            };
            report.State.Values["freeze timeout seconds"] = "10";
            using var fixture = new WindowFixture(report, out var window);

            Render(window);

            Assert.Equal("Gannet stopped responding", window.CrashHeading.Text);
            Assert.Equal("FREEZE REPORT", window.KindBadgeText.Text);
            Assert.Equal("The main window stopped answering", window.SummaryTitle.Text);
            Assert.Contains("10 seconds", window.SummaryText.Text);
            Assert.StartsWith("Last UI frame: Gannet.Shell.MainWindow.OnLoaded()", window.SummaryLocation.Text);
            Assert.Contains("[APP] Gannet.Shell.MainWindow.OnLoaded()", window.StackText.Text);
            Assert.Contains("opened settings", window.ActionsText.Text);
            // No live process is supplied, so restart is offered but not forced.
            Assert.Equal("Restart Gannet", window.RestartButton.Content);
        });
    }

    [Fact]
    public void UnexpectedExitReport_StaysHonestAndShowsOnlyLastSessionActions()
    {
        RunSta(() =>
        {
            var report = SampleReport(CrashKinds.AbnormalExit);
            report.Error = null;
            report.Summary = "The previous session ended without a clean shutdown.";
            report.Metadata.UptimeSeconds = 0;
            report.StackTrace = new List<CrashFrame>
            {
                new()
                {
                    Index = 0,
                    Method = "unavailable",
                    Text = "unavailable (previous process exited without writing a crash report)"
                }
            };
            report.State.Values["previous app version"] = "1.0.2";
            report.State.Values["previous process id"] = "4242";
            report.State.Values["previous started utc"] = "2026-12-06T11:58:00.0000000+00:00";
            using var fixture = new WindowFixture(report, out var window);

            Render(window);

            Assert.Equal("Gannet closed unexpectedly", window.Title);
            Assert.Equal("Gannet closed unexpectedly", window.CrashHeading.Text);
            Assert.Equal("No error details were saved for the previous session.", window.CrashSubtitle.Text);
            Assert.Equal("UNEXPECTED EXIT", window.KindBadgeText.Text);
            Assert.Equal("No error was captured", window.SummaryTitle.Text);
            Assert.Equal(
                "The previous session ended without a clean shutdown. No exception, stack trace, or dump was saved.",
                window.SummaryText.Text);
            Assert.Equal(Visibility.Visible, window.SummaryLocation.Visibility);
            Assert.Contains("Previous session: Gannet 1.0.2", window.SummaryLocation.Text);
            Assert.Contains("process 4242", window.SummaryLocation.Text);
            Assert.Equal("Unknown", window.MetaUptimeText.Text);
            Assert.Contains("previous process exited without writing a crash report", window.StackText.Text);
            Assert.Contains("opened settings", window.ActionsText.Text);
            // No fabricated exception section or template text may leak in.
            Assert.DoesNotContain("For an AI assistant", window.MoreText.Text);
            Assert.DoesNotContain("Exception type: Abnormal exit", window.MoreText.Text);
        });
    }

    [Fact]
    public void FreezeReport_WhenGannetAnswersAgain_HidesRestartAndSaysSo()
    {
        RunSta(() =>
        {
            // A real top-level window owned by this process, never shown: it
            // makes the process answer WM_NULL the way a recovered Gannet does.
            var probe = new Window { Title = "gannet-recovery-probe", Width = 200, Height = 100 };
            var handle = new WindowInteropHelper(probe).EnsureHandle();
            try
            {
                Assert.NotEqual(IntPtr.Zero, handle);

                var report = SampleReport(CrashKinds.Freeze);
                report.Error = null;
                report.State.Values["freeze timeout seconds"] = "10";
                using var fixture = new WindowFixture(report, out var window, Environment.ProcessId);

                Render(window);

                Assert.Equal(Visibility.Collapsed, window.RestartButton.Visibility);
                Assert.Contains("Gannet is responding again", window.StatusText.Text);
                Assert.Contains("kept on disk", window.StatusText.Text);
                // The report itself still renders; only the destructive action goes away.
                Assert.Equal("FREEZE REPORT", window.KindBadgeText.Text);
                Assert.Contains("10 seconds", window.SummaryText.Text);
            }
            finally
            {
                probe.Close();
            }
        });
    }

    [Fact]
    public void CrashReport_WithLiveGannet_StillOffersRestart()
    {
        RunSta(() =>
        {
            var probe = new Window { Title = "gannet-live-probe", Width = 200, Height = 100 };
            var handle = new WindowInteropHelper(probe).EnsureHandle();
            try
            {
                Assert.NotEqual(IntPtr.Zero, handle);
                var report = SampleReport(CrashKinds.Crash);
                using var fixture = new WindowFixture(report, out var window, Environment.ProcessId);

                Render(window);

                // Recovery only applies to a freeze; a crash must still offer a restart.
                Assert.Equal(Visibility.Visible, window.RestartButton.Visibility);
                Assert.True(window.RestartButton.IsEnabled);
                Assert.Equal("End and restart Gannet", window.RestartButton.Content);
                Assert.DoesNotContain("responding again", window.StatusText.Text);
            }
            finally
            {
                probe.Close();
            }
        });
    }

    [Fact]
    public void BackgroundFailure_IsNamedAsSuch()
    {
        RunSta(() =>
        {
            var report = SampleReport(CrashKinds.BackgroundCrash);
            using var fixture = new WindowFixture(report, out var window);

            Render(window);

            Assert.Equal("A Gannet background task failed", window.CrashHeading.Text);
            Assert.Equal("BACKGROUND ERROR", window.KindBadgeText.Text);
            Assert.Contains("boom while opening settings", window.SummaryText.Text);
        });
    }

    [Fact]
    public void CrashDump_IsOfferedButNotIncludedByDefault()
    {
        RunSta(() =>
        {
            var dumpPath = Path.Combine(Path.GetTempPath(), "gannet-test-" + Guid.NewGuid().ToString("N") + ".dmp");
            File.WriteAllBytes(dumpPath, new byte[] { 1, 2, 3 });
            try
            {
                var report = SampleReport(CrashKinds.Crash);
                report.DumpPath = dumpPath;
                using var fixture = new WindowFixture(report, out var window);

                Render(window);

                Assert.Equal(Visibility.Visible, window.DumpCheckBox.Visibility);
                Assert.NotEqual(true, window.DumpCheckBox.IsChecked);
                Assert.Contains(dumpPath, window.DumpNoteText.Text);
                Assert.Equal(Visibility.Visible, window.DumpNoteText.Visibility);
            }
            finally
            {
                try { File.Delete(dumpPath); } catch { }
            }
        });
    }

    [Fact]
    public void NativeCrashSyntheticReport_RendersErrorTypeMessageAndAppLocation()
    {
        RunSta(() =>
        {
            var report = CrashReportFactory.Create(CrashKinds.NativeCrash, null, new CrashCaptureContext
            {
                SyntheticErrorType = "Native exception 0xE0000001",
                SyntheticErrorMessage = "An unhandled native exception (0xE0000001) terminated the process.",
                SampledUiStack = new List<string>
                {
                    @"   at Gannet.Shell.MainWindow.Work() in C:\src\MainWindow.xaml.cs:line 42"
                }
            });
            using var fixture = new WindowFixture(report, out var window);

            Render(window);

            Assert.Equal("Native exception 0xE0000001", window.SummaryTitle.Text);
            Assert.Equal("An unhandled native exception (0xE0000001) terminated the process.", window.SummaryText.Text);
            Assert.Equal(Visibility.Visible, window.SummaryLocation.Visibility);
            Assert.Contains("Code 0xE0000001", window.SummaryLocation.Text);
            Assert.Contains("MainWindow.xaml.cs:42", window.SummaryLocation.Text);
        });
    }

    [Fact]
    public void AbnormalReportWithEnrichedPreviousState_RendersDiagnosisBlockBeforeState()
    {
        RunSta(() =>
        {
            var report = SampleReport(CrashKinds.AbnormalExit);
            report.Error = null;
            report.Summary = "The previous session ended without a clean shutdown.";
            report.Metadata.UptimeSeconds = 0;
            report.Metadata.WorkingSetBytes = 0;
            report.State.Values[CrashStateKeys.PreviousAppVersion] = "1.0.6";
            report.State.Values[CrashStateKeys.PreviousProcessId] = "4242";
            report.State.Values[CrashStateKeys.PreviousStartedUtc] = "2026-12-06T11:58:00.0000000+00:00";
            report.State.Values[CrashStateKeys.PreviousLastHeartbeatUtc] = "2026-12-06T11:59:15.0000000+00:00";
            report.State.Values[CrashStateKeys.PreviousExitCode] = "-1073741819";
            report.State.Values[CrashStateKeys.PreviousStartupPhase] = "session-begin";
            using var fixture = new WindowFixture(report, out var window);

            Render(window);

            Assert.Equal("No error was captured", window.SummaryTitle.Text);
            Assert.Equal(
                "The previous session ended without a clean shutdown. No exception, stack trace, or dump was saved.",
                window.SummaryText.Text);

            var diagIdx = window.MoreText.Text.IndexOf("Diagnosis", StringComparison.Ordinal);
            var stateIdx = window.MoreText.Text.IndexOf("State", StringComparison.Ordinal);
            Assert.True(diagIdx >= 0);
            Assert.True(stateIdx > diagIdx);

            var diagBlock = window.MoreText.Text[diagIdx..stateIdx];
            Assert.Contains("Exit code: -1073741819", diagBlock);
            Assert.Contains("Last heartbeat: 2026-12-06T11:59:15.0000000+00:00", diagBlock);
            Assert.Contains("Last action:", diagBlock);
            Assert.Contains("opened settings", diagBlock);
            Assert.Contains("Phase: session-begin", diagBlock);
        });
    }

    [Fact]
    public void ShouldKillTargetProcess_ProtectsSelfAndInvalidPids()
    {
        Assert.True(ReportWindow.ShouldKillTargetProcess(4242, 1000));
        Assert.False(ReportWindow.ShouldKillTargetProcess(1000, 1000));
        Assert.False(ReportWindow.ShouldKillTargetProcess(0, 1000));
        Assert.False(ReportWindow.ShouldKillTargetProcess(-5, 1000));
    }

    [Fact]
    public void OnRestart_WhenTargetPidIsCurrentProcess_DoesNotKillAndSetsStatus()
    {
        RunSta(() =>
        {
            var report = SampleReport(CrashKinds.Crash);
            using var fixture = new WindowFixture(report, out var window, Environment.ProcessId);

            Render(window);
            window.RestartButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

            Assert.Contains("cannot end its own process", window.StatusText.Text);
        });
    }

    private static CrashReport SampleReport(string kind) => new()
    {
        ReportId = "0123456789abcdef0123456789abcdef",
        Kind = kind,
        CreatedUtc = Captured,
        Summary = "System.InvalidOperationException: boom while opening settings (at Gannet.Shell.MainWindow.Work)",
        Fingerprint = "0123456789abcdef",
        Metadata = new CrashMetadata
        {
            AppVersion = "1.0.4",
            Build = "1.0.4+abcdef",
            OperatingSystem = "Microsoft Windows 10.0.26300",
            Architecture = "X64",
            UptimeSeconds = 65,
            ProcessId = 4242
        },
        Error = new CrashError
        {
            Type = "System.InvalidOperationException",
            Message = "boom while opening settings",
            CauseChain = "unavailable"
        },
        StackTrace = new List<CrashFrame>
        {
            new()
            {
                Index = 0,
                Thread = kind == CrashKinds.Freeze ? "UI" : "Crash",
                Method = "Gannet.Shell.MainWindow.Work",
                File = "MainWindow.xaml.cs",
                Line = 42,
                IsApp = true,
                Text = "[APP] at Gannet.Shell.MainWindow.Work in MainWindow.xaml.cs:42"
            }
        },
        Breadcrumbs = new List<CrashBreadcrumb>
        {
            new()
            {
                At = Captured.AddMinutes(-1),
                Category = "ui",
                Message = "opened settings"
            }
        },
        State = new CrashState()
    };

    private static void Render(Window window)
    {
        // Force the templates and DynamicResource lookups to run, the way a
        // real show would, without depending on an interactive desktop.
        window.Measure(new Size(1060, 800));
        window.Arrange(new Rect(0, 0, 1060, 800));
        window.UpdateLayout();
    }

    private static void RunSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { failure = ex; }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)), "STA test timed out");
        if (failure is not null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }

    /// <summary>Creates the window from a real report directory, then cleans it up.</summary>
    private sealed class WindowFixture : IDisposable
    {
        private readonly string _directory;

        public WindowFixture(CrashReport report, out ReportWindow window, int processId = 0)
        {
            _directory = Path.Combine(Path.GetTempPath(), "gannet-crash-window-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
            var jsonPath = Path.Combine(_directory, "report.json");
            var markdownPath = Path.Combine(_directory, "report.md");
            File.WriteAllText(jsonPath, "{}");
            File.WriteAllText(markdownPath, "# report");

            var options = processId > 0
                ? HelperOptions.Parse(new[] { "--pid", processId.ToString() })
                : new HelperOptions();
            window = new ReportWindow(report, jsonPath, markdownPath, options);
        }

        public void Dispose()
        {
            try { Directory.Delete(_directory, recursive: true); } catch { }
        }
    }
}
