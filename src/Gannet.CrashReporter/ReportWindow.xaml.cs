using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Gannet.Core.Diagnostics.CrashReporting;
using Gannet.Core.Processes;

namespace Gannet.CrashReporter;

public partial class ReportWindow : Window
{
    private const uint WmNull = 0x0000;
    private const uint SmtoBlock = 0x0001;
    private const uint SmtoAbortIfHung = 0x0002;

    private readonly CrashReport _report;
    private readonly string _markdownPath;
    private readonly string _reportDirectory;
    private readonly HelperOptions _options;
    private GitHubIssue? _duplicate;
    private bool _busy;

    public ReportWindow(CrashReport report, string reportJsonPath, string markdownPath, HelperOptions options)
    {
        InitializeComponent();
        ReportTheme.ApplyToWindow(this, LogoImage);
        _report = report;
        _markdownPath = markdownPath;
        _reportDirectory = Path.GetDirectoryName(reportJsonPath) ?? Path.GetTempPath();
        _options = options;

        Title = CrashKinds.Heading(report.Kind);
        CrashHeading.Text = Title;
        CrashSubtitle.Text = report.Kind == CrashKinds.AbnormalExit
            ? "No error details were saved for the previous session."
            : CrashKinds.Describe(report.Kind);
        KindBadgeText.Text = KindBadge(report.Kind);
        CapturedText.Text = FormatLocal(report.CreatedUtc);

        PopulateSummary();
        PopulateMetadata();
        PopulateEvidence();

        DescriptionBox.Text = report.UserDescription;

        var hasDump = !string.IsNullOrWhiteSpace(report.DumpPath) && File.Exists(report.DumpPath);
        DumpCheckBox.Visibility = hasDump ? Visibility.Visible : Visibility.Collapsed;
        if (hasDump)
        {
            DumpNoteText.Visibility = Visibility.Visible;
            DumpNoteText.Text = "Saved at " + report.DumpPath +
                                " — a dump can contain cookies, passwords and other private data.";
            var stored = report.State.Values.TryGetValue("include crash dump", out var include)
                ? string.Equals(include, "yes", StringComparison.OrdinalIgnoreCase)
                : false;
            DumpCheckBox.IsChecked = stored;
        }

        var running = IsGannetRunning();
        var recovered = report.IsFreeze && IsGannetResponsive();
        if (options.StartupCrashes >= 3)
        {
            RestartButton.Content = "Restart disabled after repeated crashes";
            RestartButton.IsEnabled = false;
            StatusText.Text = "Gannet has crashed repeatedly while starting. Restart is disabled; " +
                              "start Gannet manually after reviewing this report.";
        }
        else if (recovered)
        {
            // A brief stall often clears while this window opens; killing a
            // healthy Gannet would be wrong, so restart is not offered.
            RestartButton.Visibility = Visibility.Collapsed;
            StatusText.Text = "Gannet is responding again. This report is kept on disk for reference; " +
                              "you can close this window.";
        }
        else
        {
            var restartLabel = running ? "End and restart Gannet" : "Restart Gannet";
            RestartButton.Content = restartLabel;
            AutomationProperties.SetName(RestartButton, restartLabel);
            StatusText.Text = "Saved locally on this PC. Nothing is sent automatically.";
        }

        UpdateDuplicateLine();
        DescriptionBox.TextChanged += (_, _) =>
            StatusText.Text = "Description changed. It will be added when you copy or report.";
        DumpCheckBox.Checked += (_, _) =>
            StatusText.Text = "The dump path will be included. The dump itself is never uploaded.";
        DumpCheckBox.Unchecked += (_, _) =>
            StatusText.Text = "The dump path will be left out of the copied report.";
        Loaded += OnLoaded;
        Closing += OnClosing;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ClampToWorkArea();
        DescriptionBox.Focus();
    }

    private void ClampToWorkArea()
    {
        var workArea = SystemParameters.WorkArea;
        if (workArea.Width <= 0 || workArea.Height <= 0) return;

        var maxWidth = Math.Max(MinWidth, workArea.Width - 24);
        var maxHeight = Math.Max(MinHeight, workArea.Height - 24);
        Width = Math.Clamp(Width, MinWidth, maxWidth);
        Height = Math.Clamp(Height, MinHeight, maxHeight);

        if (Left < workArea.Left) Left = workArea.Left + 12;
        if (Top < workArea.Top) Top = workArea.Top + 12;
        if (Left + Width > workArea.Right) Left = Math.Max(workArea.Left, workArea.Right - Width - 12);
        if (Top + Height > workArea.Bottom) Top = Math.Max(workArea.Top, workArea.Bottom - Height - 12);
    }

    private void PopulateSummary()
    {
        switch (_report.Kind)
        {
            case CrashKinds.Freeze:
                SummaryTitle.Text = "The main window stopped answering";
                var timeout = _report.State.Values.TryGetValue("freeze timeout seconds", out var seconds)
                    ? seconds + " seconds"
                    : "the configured timeout";
                SummaryText.Text = $"Gannet's UI thread did not respond within {timeout}. " +
                                   "The stack below shows where it was when the freeze was detected.";
                break;

            case CrashKinds.AbnormalExit:
                SummaryTitle.Text = "No error was captured";
                SummaryText.Text = "The previous session ended without a clean shutdown. " +
                                   "No exception, stack trace, or dump was saved.";
                SummaryLocation.Text = DescribePreviousSession();
                SummaryLocation.Visibility = Visibility.Visible;
                return;

            default:
                SummaryTitle.Text = _report.Error?.Type
                    ?? (_report.Kind == CrashKinds.NativeCrash ? "Unhandled native exception" : "Unexpected failure");
                SummaryText.Text = string.IsNullOrWhiteSpace(_report.Error?.Message)
                    ? _report.Summary
                    : _report.Error!.Message;
                break;
        }

        var code = _report.Error?.Code;
        var hasCode = !string.IsNullOrWhiteSpace(code) &&
                      !string.Equals(code.Trim(), "unavailable", StringComparison.OrdinalIgnoreCase);

        var appFrame = _report.StackTrace.FirstOrDefault(f => f.IsApp)
                       ?? _report.StackTrace.FirstOrDefault();
        var hasFrame = appFrame is not null && !string.IsNullOrWhiteSpace(appFrame.Method) &&
                       !string.Equals(appFrame.Method, "unavailable", StringComparison.OrdinalIgnoreCase);

        if (hasFrame)
        {
            var location = (_report.IsFreeze ? "Last UI frame: " : string.Empty) + DescribeFrame(appFrame!);
            if (!_report.IsFreeze && hasCode)
                location = $"Code {code!.Trim()} · {location}";
            SummaryLocation.Text = location;
            SummaryLocation.Visibility = Visibility.Visible;
        }
        else if (!_report.IsFreeze && hasCode)
        {
            SummaryLocation.Text = $"Code {code!.Trim()}";
            SummaryLocation.Visibility = Visibility.Visible;
        }
    }

    private void PopulateMetadata()
    {
        var metadata = _report.Metadata;
        MetaVersionText.Text = string.IsNullOrWhiteSpace(metadata.AppVersion) ||
                               metadata.AppVersion == "unavailable"
            ? "Unknown"
            : metadata.AppVersion;
        MetaProcessText.Text = metadata.ProcessId > 0
            ? metadata.ProcessId.ToString(CultureInfo.InvariantCulture)
            : "Unknown";
        MetaTimeText.Text = FormatLocal(_report.CreatedUtc);
        MetaUptimeText.Text = FormatUptime(metadata.UptimeSeconds);
        var os = string.IsNullOrWhiteSpace(metadata.OperatingSystem)
            ? "Unknown"
            : metadata.OperatingSystem.Replace("Microsoft ", string.Empty, StringComparison.OrdinalIgnoreCase);
        MetaSystemText.Text = string.IsNullOrWhiteSpace(metadata.Architecture) ||
                              metadata.Architecture == "unavailable"
            ? os
            : os + " · " + metadata.Architecture;

        ToolTipService.SetToolTip(MetaVersionText, "Version " + metadata.AppVersion +
                                                   ", build " + metadata.Build + ", commit " + metadata.Commit);
    }

    private void PopulateEvidence()
    {
        StackText.Text = _report.StackTrace.Count == 0
            ? "No stack trace was available for this report."
            : string.Join(Environment.NewLine, _report.StackTrace.OrderBy(f => f.Index).Select(f => f.Text));

        ActionsText.Text = _report.Breadcrumbs.Count == 0
            ? "No recent actions were recorded."
            : string.Join(Environment.NewLine, _report.Breadcrumbs.TakeLast(50).Select(b =>
                $"[{b.At.ToLocalTime():HH:mm:ss}] {b.Category}: {b.Message}"));

        var builder = new StringBuilder();
        builder.AppendLine("Fingerprint: " + _report.Fingerprint);
        builder.AppendLine("Report ID:   " + _report.ReportId);
        builder.AppendLine("Crash type:  " + _report.Kind);
        builder.AppendLine("Build:       " + _report.Metadata.Build);
        builder.AppendLine("Commit:      " + _report.Metadata.Commit);
        builder.AppendLine("Saved to:    " + _reportDirectory);
        builder.AppendLine();

        var diagnosisFacts = CrashMarkdown.CollectDiagnosisFacts(_report);
        if (diagnosisFacts.Count > 0)
        {
            builder.AppendLine("Diagnosis");
            foreach (var (label, value) in diagnosisFacts)
                builder.AppendLine($"  {label}: {value}");
            builder.AppendLine();
        }

        if (_report.State.Values.Count > 0)
        {
            builder.AppendLine("State");
            foreach (var pair in _report.State.Values.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
                builder.AppendLine($"  {pair.Key}: {pair.Value}");
            builder.AppendLine();
        }

        if (_report.RecentLogs.Count > 0)
        {
            builder.AppendLine("Recent logs");
            foreach (var line in _report.RecentLogs.TakeLast(60))
                builder.AppendLine("  " + line);
            builder.AppendLine();
        }

        if (_report.OtherThreads.Count > 0)
        {
            builder.AppendLine($"Other threads ({_report.OtherThreads.Count})");
            foreach (var thread in _report.OtherThreads.OrderByDescending(t => t.IsUi).Take(32))
                builder.AppendLine($"  Thread {thread.Id} {thread.Name} — {thread.State}");
            builder.AppendLine();
        }

        if (_report.Modules.Count > 0)
            builder.AppendLine($"Loaded modules: {_report.Modules.Count}");

        MoreText.Text = builder.ToString().TrimEnd();
    }

    private string DescribePreviousSession()
    {
        var version = _report.State.Values.TryGetValue("previous app version", out var v) ? v : "unknown";
        var pid = _report.State.Values.TryGetValue("previous process id", out var p) ? p : "unknown";
        var started = _report.State.Values.TryGetValue("previous started utc", out var s) &&
                      DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture,
                          DateTimeStyles.RoundtripKind, out var startedUtc)
            ? FormatLocal(startedUtc)
            : "unknown time";
        return $"Previous session: Gannet {version} · process {pid} · started {started}";
    }

    private static string DescribeFrame(CrashFrame frame)
    {
        var location = frame.Method;
        if (!string.IsNullOrWhiteSpace(frame.File))
        {
            var file = Path.GetFileName(frame.File);
            location += " — " + (string.IsNullOrWhiteSpace(file) ? frame.File : file);
            if (frame.Line is > 0) location += ":" + frame.Line.Value.ToString(CultureInfo.InvariantCulture);
        }
        return location;
    }

    private static string KindBadge(string? kind) => kind switch
    {
        CrashKinds.Freeze => "FREEZE REPORT",
        CrashKinds.AbnormalExit => "UNEXPECTED EXIT",
        CrashKinds.NativeCrash => "NATIVE CRASH",
        CrashKinds.BackgroundCrash or CrashKinds.TaskException => "BACKGROUND ERROR",
        _ => "CRASH REPORT"
    };

    private static string FormatLocal(DateTimeOffset value) =>
        value.ToLocalTime().ToString("MMM d, yyyy · h:mm tt", CultureInfo.CurrentCulture);

    private static string FormatUptime(double seconds)
    {
        if (seconds <= 0) return "Unknown";
        var span = TimeSpan.FromSeconds(seconds);
        if (span.TotalHours >= 1) return $"{(int)span.TotalHours}h {span.Minutes}m";
        if (span.TotalMinutes >= 1) return $"{span.Minutes}m {span.Seconds}s";
        return $"{span.Seconds}s";
    }

    private void UpdateDuplicateLine()
    {
        if (_duplicate is not null)
        {
            DuplicateText.Text = $"Already reported as issue #{_duplicate.Number}: {_duplicate.Title}";
            ReportButton.Content = "Open the reported issue";
        }
        else if (_report.IsDuplicateReady)
        {
            DuplicateText.Text = "Duplicate check: runs when you choose Report on GitHub.";
            ReportButton.Content = "Report on GitHub";
        }
        else
        {
            DuplicateText.Text = "Duplicate check unavailable: this report has no fingerprint.";
            ReportButton.Content = "Report on GitHub";
        }
    }

    private async void OnReportOnGitHub(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = true;
        ReportButton.IsEnabled = false;
        try
        {
            var markdown = ApplyEdits();

            if (_duplicate is not null)
            {
                OpenUrl(_duplicate.WebUrl);
                StatusText.Text = $"Opened issue #{_duplicate.Number} in the browser.";
                return;
            }

            if (_report.IsDuplicateReady)
            {
                StatusText.Text = "Checking existing issues for this fingerprint...";
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                var duplicate = await GitHubIssueClient.FindDuplicateAsync(
                    _options.OwnerRepo, _report.Fingerprint, cts.Token);
                if (duplicate is not null)
                {
                    _duplicate = duplicate;
                    UpdateDuplicateLine();
                    OpenUrl(duplicate.WebUrl);
                    StatusText.Text = $"Opened existing issue #{duplicate.Number}; no new issue was created.";
                    return;
                }
                StatusText.Text = "No existing issue matched. Opening a pre-filled new issue...";
            }

            var copied = TryCopyReport(markdown);
            var url = GitHubIssueUrl.BuildNewIssueUrl(_report, _options.OwnerRepo);
            OpenUrl(url);
            StatusText.Text = copied
                ? "Opened GitHub. The full report is on the clipboard; paste it into the issue."
                : "Opened GitHub, but the clipboard was busy. Use Copy report and paste it into the issue.";
        }
        catch (Exception ex)
        {
            StatusText.Text = "Could not open GitHub: " + ex.Message +
                              " The report is still saved locally and can be copied.";
        }
        finally
        {
            _busy = false;
            ReportButton.IsEnabled = true;
        }
    }

    private void OnCopyReport(object sender, RoutedEventArgs e)
    {
        var markdown = ApplyEdits();
        StatusText.Text = TryCopyReport(markdown)
            ? "Full report copied to the clipboard."
            : "The clipboard was busy. Select the report text and copy it manually.";
    }

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        try
        {
            var target = File.Exists(_markdownPath) ? _markdownPath : _reportDirectory;
            var preferredDir = File.Exists(_markdownPath) ? Path.GetDirectoryName(target) : _reportDirectory;
            Process.Start(SafeChildWorkingDirectory.Apply(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{target}\"",
                UseShellExecute = true
            }, preferredDir));
            StatusText.Text = "Opened the report folder.";
        }
        catch (Exception ex)
        {
            StatusText.Text = "Could not open the report folder: " + ex.Message;
        }
    }

    internal static bool ShouldKillTargetProcess(int optionsProcessId, int currentProcessId) =>
        optionsProcessId > 0 && optionsProcessId != currentProcessId;

    private void OnRestart(object sender, RoutedEventArgs e)
    {
        if (_options.StartupCrashes >= 3)
            return;

        ApplyEdits();
        if (_options.ProcessId == Environment.ProcessId)
        {
            StatusText.Text = "Could not end Gannet: the crash reporter cannot end its own process. " +
                              "Close this window and end it from Task Manager if needed.";
            return;
        }

        if (ShouldKillTargetProcess(_options.ProcessId, Environment.ProcessId) && IsGannetRunning())
        {
            try
            {
                using var process = Process.GetProcessById(_options.ProcessId);
                process.Kill(entireProcessTree: false);
                var exited = process.WaitForExit(5000);
                process.Refresh();
                if (!exited && !process.HasExited)
                {
                    StatusText.Text = "Could not end Gannet: the process is still running. " +
                                      "Close this reporter window and end Gannet from Task Manager, then start it again.";
                    return;
                }
            }
            catch (Exception ex)
            {
                StatusText.Text = "Could not end Gannet: " + ex.Message +
                                  " Close this window and end it from Task Manager if needed.";
                return;
            }
        }

        // The user explicitly asked for a restart. Marking the session report as
        // written after Gannet exits prevents the next launch from offering this
        // crash again while preserving the startup-crash counter.
        MarkSessionReportWritten();

        if (string.IsNullOrWhiteSpace(_options.AppExe) || !File.Exists(_options.AppExe))
        {
            StatusText.Text = "Gannet could not be restarted because its executable path is unavailable. " +
                              "Start it from the Start menu.";
            return;
        }

        try
        {
            Process.Start(SafeChildWorkingDirectory.Apply(new ProcessStartInfo
            {
                FileName = _options.AppExe,
                UseShellExecute = true
            }));
            Close();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Could not restart Gannet: " + ex.Message;
        }
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        try
        {
            ApplyEdits();
            new CrashReportStore(_reportDirectory).MarkPresented(_reportDirectory);
        }
        catch
        {
            // Closing must never be blocked by a disk error.
        }
    }

    /// <summary>
    /// Persists the optional description and dump choice, then returns the
    /// exact markdown that will be copied/opened. Freeze Close deliberately
    /// does not stop Gannet; only the explicit restart button does.
    /// </summary>
    private string ApplyEdits()
    {
        _report.UserDescription = CrashRedactor.Redact(DescriptionBox.Text.Trim());
        if (DumpCheckBox.Visibility == Visibility.Visible)
        {
            _report.State.Values["include crash dump"] = DumpCheckBox.IsChecked == true ? "yes" : "no";
        }

        var markdown = RenderWithDumpChoice();
        try
        {
            // The on-disk report always keeps the full metadata; only the text
            // the user copies or files is filtered by the dump opt-in.
            new CrashReportStore(_reportDirectory).SaveInExistingDirectory(_report, _reportDirectory, markPending: false);
        }
        catch
        {
            // The copy/GitHub action still works with the in-memory report.
        }
        return markdown;
    }

    private string RenderWithDumpChoice()
    {
        var dumpPath = _report.DumpPath;
        if (DumpCheckBox.Visibility == Visibility.Visible && DumpCheckBox.IsChecked != true)
            _report.DumpPath = null;
        try
        {
            return CrashMarkdown.Render(_report);
        }
        finally
        {
            _report.DumpPath = dumpPath;
        }
    }

    private bool TryCopyReport(string markdown)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                Clipboard.SetText(markdown);
                return true;
            }
            catch
            {
                Thread.Sleep(60);
            }
        }
        return false;
    }

    private void OpenUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) throw new InvalidOperationException("empty URL");
        Process.Start(SafeChildWorkingDirectory.Apply(new ProcessStartInfo { FileName = url, UseShellExecute = true }));
    }

    private bool IsGannetRunning()
    {
        if (_options.ProcessId <= 0) return false;
        try
        {
            using var process = Process.GetProcessById(_options.ProcessId);
            if (process.HasExited) return false;
            // The crashing process is often still winding down while this
            // window opens; give it a moment so the button label is truthful.
            return !process.WaitForExit(250);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// True when any Gannet window answers a ping now, meaning the freeze that
    /// produced this report has already cleared. A hidden/tray window has no
    /// Process.MainWindowHandle, so every top-level window is probed instead.
    /// </summary>
    private bool IsGannetResponsive()
    {
        if (_options.ProcessId <= 0) return false;
        try
        {
            using var process = Process.GetProcessById(_options.ProcessId);
            if (process.HasExited) return false;

            var pid = (uint)_options.ProcessId;
            var responded = false;
            EnumWindows((handle, lParam) =>
            {
                GetWindowThreadProcessId(handle, out var owner);
                if (owner != pid) return true;

                var result = SendMessageTimeout(handle, WmNull, UIntPtr.Zero, IntPtr.Zero,
                    SmtoAbortIfHung | SmtoBlock, 500, out _);
                if (result == IntPtr.Zero) return true;
                responded = true;
                return false;
            }, IntPtr.Zero);
            return responded;
        }
        catch
        {
            return false;
        }
    }

    private void MarkSessionReportWritten()
    {
        try
        {
            if (string.IsNullOrWhiteSpace(_options.SessionPath)) return;
            var sessionDirectory = Path.GetDirectoryName(_options.SessionPath);
            if (string.IsNullOrWhiteSpace(sessionDirectory)) return;

            var sessionStore = new CrashSessionStore(sessionDirectory);
            if (sessionStore.ReadPrevious() is not null)
            {
                sessionStore.MarkReportWritten(_reportDirectory, DateTimeOffset.UtcNow);
            }
        }
        catch
        {
        }
    }

    private delegate bool EnumWindowProc(IntPtr hWnd, IntPtr lParam);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowProc callback, IntPtr lParam);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(
        IntPtr hWnd,
        uint msg,
        UIntPtr wParam,
        IntPtr lParam,
        uint fuFlags,
        uint uTimeout,
        out UIntPtr lpdwResult);
}
