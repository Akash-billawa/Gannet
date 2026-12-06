using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Gannet.Core.Diagnostics.CrashReporting;

namespace Gannet.CrashReporter;

public partial class ReportWindow : Window
{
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

        CrashHeading.Text = CrashKinds.Heading(report.Kind);
        CrashSubtitle.Text = CrashKinds.Describe(report.Kind) +
                             $"  Fingerprint: {report.Fingerprint}";
        IntroText.Text =
            $"The report was saved locally at {_reportDirectory}. " +
            "Nothing is sent automatically. Read it below, add what you were doing, then use " +
            "Report on GitHub only if you want to open a pre-filled issue.";
        DescriptionBox.Text = report.UserDescription;
        ReportBox.Text = File.Exists(markdownPath)
            ? SafeRead(markdownPath)
            : CrashMarkdown.Render(report);

        var hasDump = !string.IsNullOrWhiteSpace(report.DumpPath) && File.Exists(report.DumpPath);
        DumpCheckBox.Visibility = hasDump ? Visibility.Visible : Visibility.Collapsed;

        var running = IsGannetRunning();
        var restartLabel = running ? "End and restart Gannet" : "Restart Gannet";
        if (options.StartupCrashes >= 3)
        {
            restartLabel = "Restart disabled after repeated crashes";
            RestartButton.IsEnabled = false;
            StatusText.Text = "Gannet has crashed repeatedly while starting. Restart is disabled; " +
                              "start Gannet manually after reviewing this report.";
        }
        else
        {
            StatusText.Text = "The report is saved locally. Nothing is sent automatically.";
        }

        RestartButton.Content = restartLabel;
        AutomationProperties.SetName(RestartButton, restartLabel);

        UpdateDuplicateLine();
        DescriptionBox.TextChanged += (_, _) =>
            StatusText.Text = "Description changed. It will be added when you copy or report.";
        DumpCheckBox.Checked += (_, _) =>
            StatusText.Text = "The dump is never uploaded. Attach it manually to the GitHub issue if you choose.";
        DumpCheckBox.Unchecked += (_, _) => StatusText.Text = "The dump will not be included.";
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
            ReportBox.Text = markdown;
            ReportBox.ScrollToHome();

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
        ReportBox.Text = markdown;
        StatusText.Text = TryCopyReport(markdown)
            ? "Full report copied to the clipboard."
            : "The clipboard was busy. Select the report text and copy it manually.";
    }

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        try
        {
            var target = File.Exists(_markdownPath) ? _markdownPath : _reportDirectory;
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{target}\"",
                UseShellExecute = true
            });
            StatusText.Text = "Opened the report folder.";
        }
        catch (Exception ex)
        {
            StatusText.Text = "Could not open the report folder: " + ex.Message;
        }
    }

    private void OnRestart(object sender, RoutedEventArgs e)
    {
        if (_options.StartupCrashes >= 3)
            return;

        ApplyEdits();
        if (IsGannetRunning())
        {
            try
            {
                using var process = Process.GetProcessById(_options.ProcessId);
                process.Kill(entireProcessTree: true);
                process.WaitForExit(5000);
            }
            catch (Exception ex)
            {
                StatusText.Text = "Could not end Gannet: " + ex.Message +
                                  " Close this window and end it from Task Manager if needed.";
                return;
            }
        }

        // The user explicitly asked for a restart. Marking the session report as
        // written prevents the next launch from offering this crash again while
        // preserving the startup-crash counter.
        MarkSessionReportWritten();

        if (string.IsNullOrWhiteSpace(_options.AppExe) || !File.Exists(_options.AppExe))
        {
            StatusText.Text = "Gannet could not be restarted because its executable path is unavailable. " +
                              "Start it from the Start menu.";
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = _options.AppExe,
                WorkingDirectory = Path.GetDirectoryName(_options.AppExe) ?? Environment.CurrentDirectory,
                UseShellExecute = true
            });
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

        var markdown = CrashMarkdown.Render(_report);
        try
        {
            new CrashReportStore(_reportDirectory).SaveInExistingDirectory(_report, _reportDirectory, markPending: false);
        }
        catch
        {
            // The copy/GitHub action still works with the in-memory report.
        }
        return markdown;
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
        Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
    }

    private bool IsGannetRunning()
    {
        if (_options.ProcessId <= 0) return false;
        try
        {
            using var process = Process.GetProcessById(_options.ProcessId);
            return !process.HasExited;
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

    private static string SafeRead(string path)
    {
        try { return File.ReadAllText(path); }
        catch { return "unavailable"; }
    }
}
