using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Gannet.Core.Diagnostics.CrashReporting;
using Gannet.Core.Processes;

namespace Gannet.CrashReporter;

public partial class App : Application
{
    private const string SingleInstanceMutexPrefix = @"Local\Gannet.CrashReporter";
    private Mutex? _singleInstanceMutex;
    private bool _ownsMutex;
    private string? _logPath;

    protected override void OnStartup(StartupEventArgs e)
    {
        SafeChildWorkingDirectory.EnsureCurrentDirectoryOutsideInstallRoot();
        base.OnStartup(e);

        var options = HelperOptions.Parse(e.Args);

        // One window per report directory. A global guard silently discarded a
        // new crash whenever an older report window was still open, which left
        // the new report pending until a later launch opened it "randomly".
        if (!TryAcquireSingleWindowGuard(options.ReportPath))
        {
            Shutdown(0);
            return;
        }

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        _logPath = ResolveLogPath(options.SessionPath);
        ReportTheme.Apply(options.Theme);

        try
        {
            var reportPath = ResolveReportJson(options.ReportPath);
            if (reportPath is null)
            {
                Log("Report JSON could not be resolved.");
                Fail("Gannet could not find the saved crash report.");
                return;
            }

            var reportDirectory = Path.GetDirectoryName(reportPath)!;
            var store = new CrashReportStore(reportDirectory);
            var report = store.Load(reportPath);
            if (report is null)
            {
                Log($"Report JSON could not be loaded from {reportPath}.");
                Fail("The saved crash report could not be read.");
                return;
            }

            var markdownPath = Path.Combine(reportDirectory, "report.md");
            ReportWindow window;
            try
            {
                window = new ReportWindow(report, reportPath, markdownPath, options);
            }
            catch (Exception ex)
            {
                Log("Could not create report window: " + ex);
                Fail("The crash report window could not be opened. The report is still saved on disk.");
                return;
            }

            MainWindow = window;
            window.Show();
            store.MarkPresented(reportDirectory);
        }
        catch (Exception ex)
        {
            Log("Startup failed: " + ex);
            Fail("The crash report window could not be opened. The report is still saved on disk.");
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        ReleaseSingleWindowGuard();
        base.OnExit(e);
    }

    private bool TryAcquireSingleWindowGuard(string? reportPath)
    {
        try
        {
            _singleInstanceMutex = new Mutex(initiallyOwned: false, name: GuardName(reportPath));
            try
            {
                _ownsMutex = _singleInstanceMutex.WaitOne(0);
            }
            catch (AbandonedMutexException)
            {
                _ownsMutex = true;
            }

            if (!_ownsMutex)
            {
                _singleInstanceMutex.Dispose();
                _singleInstanceMutex = null;
                return false;
            }

            return true;
        }
        catch
        {
            return true;
        }
    }

    private static string GuardName(string? reportPath)
    {
        if (string.IsNullOrWhiteSpace(reportPath)) return SingleInstanceMutexPrefix;

        try
        {
            var full = Path.GetFullPath(reportPath);
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(full));
            return SingleInstanceMutexPrefix + "." + Convert.ToHexString(hash)[..16];
        }
        catch
        {
            return SingleInstanceMutexPrefix;
        }
    }

    private void ReleaseSingleWindowGuard()
    {
        if (_singleInstanceMutex is null) return;

        if (_ownsMutex)
        {
            try
            {
                _singleInstanceMutex.ReleaseMutex();
            }
            catch
            {
            }
            _ownsMutex = false;
        }

        try
        {
            _singleInstanceMutex.Dispose();
        }
        catch
        {
        }
        _singleInstanceMutex = null;
    }

    private static string ResolveLogPath(string? sessionPath)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(sessionPath))
            {
                var root = Path.GetDirectoryName(Path.GetFullPath(sessionPath));
                if (!string.IsNullOrWhiteSpace(root))
                    return Path.Combine(root, "helper.log");
            }
        }
        catch
        {
        }

        return Path.Combine(Path.GetTempPath(), "Gannet-crash-helper.log");
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        Log("Helper unhandled exception: " + e.Exception);
        try
        {
            MessageBox.Show(
                "The crash report window hit an error while opening the saved report. " +
                "The report itself is still on disk and can be opened as text.",
                "Gannet crash report", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch
        {
        }
        Shutdown(2);
    }

    private void Fail(string message)
    {
        try
        {
            MessageBox.Show(message, "Gannet crash report", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch
        {
        }
        Shutdown(1);
    }

    private static string? ResolveReportJson(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            if (Directory.Exists(path)) path = Path.Combine(path, "report.json");
            else if (string.Equals(Path.GetFileName(path), "report.md", StringComparison.OrdinalIgnoreCase))
                path = Path.Combine(Path.GetDirectoryName(path)!, "report.json");
            return File.Exists(path) ? Path.GetFullPath(path) : null;
        }
        catch
        {
            return null;
        }
    }

    private void Log(string message)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(_logPath)) return;
            var dir = Path.GetDirectoryName(_logPath);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);
            File.AppendAllText(_logPath, $"{DateTimeOffset.UtcNow:O} {message}{Environment.NewLine}");
        }
        catch
        {
        }
    }
}

public sealed class HelperOptions
{
    public string? ReportPath { get; private set; }
    public string OwnerRepo { get; private set; } = "Akash-billawa/Gannet";
    public string? AppExe { get; private set; }
    public string? SessionPath { get; private set; }
    public int ProcessId { get; private set; }
    public int StartupCrashes { get; private set; }
    public string Theme { get; private set; } = "dark";

    public static HelperOptions Parse(string[] args)
    {
        var options = new HelperOptions();
        for (var i = 0; i < args.Length; i++)
        {
            var key = args[i];
            string? Next() => i + 1 < args.Length ? args[++i] : null;
            switch (key)
            {
                case "--report": options.ReportPath = Next(); break;
                case "--repo": options.OwnerRepo = Next() ?? options.OwnerRepo; break;
                case "--exe": options.AppExe = Next(); break;
                case "--session": options.SessionPath = Next(); break;
                case "--theme": options.Theme = Next() ?? options.Theme; break;
                case "--pid":
                    if (int.TryParse(Next(), out var pid)) options.ProcessId = pid;
                    break;
                case "--startup-crashes":
                    if (int.TryParse(Next(), out var count)) options.StartupCrashes = Math.Max(0, count);
                    break;
            }
        }
        return options;
    }
}
