using System.Text;
using System.Text.Json;

namespace Gannet.Core.Diagnostics.CrashReporting;

/// <summary>
/// Persisted state for a single application session, used to detect abnormal
/// exits and repeated startup crashes across restarts.
/// </summary>
public sealed class CrashSessionState
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string SessionId { get; set; } = "";
    public DateTimeOffset StartedUtc { get; set; }
    public DateTimeOffset? EndedUtc { get; set; }
    public DateTimeOffset? MainWindowLoadedUtc { get; set; }
    public DateTimeOffset? ReportWrittenUtc { get; set; }
    public bool CleanExit { get; set; }
    public bool ReportWritten { get; set; }
    public int ProcessId { get; set; }
    public int StartupCrashes { get; set; }
    public string AppVersion { get; set; } = "unavailable";
    public string? ReportDirectory { get; set; }
}

/// <summary>
/// Tracks the active and previous session in <c>session.json</c> using atomic
/// file replacement. All I/O is guarded and never throws.
/// </summary>
public sealed class CrashSessionStore
{
    public const string SessionFileName = "session.json";
    public static readonly TimeSpan DefaultStartupWindow = TimeSpan.FromSeconds(60);

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private readonly object _gate = new();
    private readonly string _root;
    private readonly string _sessionPath;
    private CrashSessionState? _current;

    public CrashSessionStore(string root)
    {
        try
        {
            _root = string.IsNullOrWhiteSpace(root) ? "" : Path.GetFullPath(root);
            _sessionPath = string.IsNullOrEmpty(_root) ? "" : Path.Combine(_root, SessionFileName);
        }
        catch
        {
            _root = "";
            _sessionPath = "";
        }
    }

    public string Root => _root;
    public string SessionPath => _sessionPath;

    public CrashSessionState? Current
    {
        get
        {
            lock (_gate) return _current;
        }
    }

    public CrashSessionState? ReadPrevious()
    {
        lock (_gate)
        {
            return ReadPreviousCore();
        }
    }

    public CrashSessionState Begin(
        string? appVersion,
        int processId,
        DateTimeOffset startedUtc,
        TimeSpan? startupWindow = null)
    {
        var window = startupWindow is { } w && w >= TimeSpan.Zero ? w : DefaultStartupWindow;

        lock (_gate)
        {
            var previous = ReadPreviousCore();
            var startupCrashes = NextStartupCrashCount(previous, startedUtc, window);

            var state = new CrashSessionState
            {
                SchemaVersion = CrashSessionState.CurrentSchemaVersion,
                SessionId = Guid.NewGuid().ToString("N"),
                StartedUtc = startedUtc,
                EndedUtc = null,
                ReportWrittenUtc = null,
                CleanExit = false,
                ReportWritten = false,
                ProcessId = processId,
                StartupCrashes = startupCrashes,
                AppVersion = string.IsNullOrWhiteSpace(appVersion) ? "unavailable" : appVersion,
                ReportDirectory = null
            };

            _current = state;
            WriteStateCore(state);
            return state;
        }
    }

    public void MarkReportWritten(string? reportDirectory, DateTimeOffset endedUtc)
    {
        lock (_gate)
        {
            _current ??= ReadPreviousCore();
            if (_current is null) return;

            _current.ReportWritten = true;
            _current.ReportWrittenUtc ??= endedUtc;
            _current.EndedUtc ??= endedUtc;
            if (!string.IsNullOrWhiteSpace(reportDirectory))
                _current.ReportDirectory = reportDirectory;

            WriteStateCore(_current);
        }
    }

    /// <summary>
    /// Records that this session reached its main window. A session that got
    /// this far was not a startup crash, even if it was later ended abruptly.
    /// </summary>
    public void MarkMainWindowLoaded(DateTimeOffset loadedUtc)
    {
        lock (_gate)
        {
            _current ??= ReadPreviousCore();
            if (_current is null || _current.MainWindowLoadedUtc is not null) return;

            _current.MainWindowLoadedUtc = loadedUtc;
            WriteStateCore(_current);
        }
    }

    public void MarkCleanExit(DateTimeOffset endedUtc)
    {
        lock (_gate)
        {
            _current ??= ReadPreviousCore();
            if (_current is null) return;

            _current.CleanExit = true;
            _current.EndedUtc = endedUtc;
            WriteStateCore(_current);
        }
    }

    public static bool IsAbnormalExit(CrashSessionState? previous) =>
        previous is not null && !previous.CleanExit && !previous.ReportWritten;

    public static bool IsStartupCrash(CrashSessionState? previous, DateTimeOffset now, TimeSpan window)
    {
        if (previous is null || previous.CleanExit) return false;
        // A session that reached its main window lived past startup; an abrupt
        // end later is an abnormal exit, not a repeated startup crash.
        if (previous.MainWindowLoadedUtc is not null) return false;
        var end = previous.EndedUtc ?? previous.ReportWrittenUtc ?? now;
        return end - previous.StartedUtc <= window;
    }

    public static int NextStartupCrashCount(CrashSessionState? previous, DateTimeOffset now, TimeSpan window) =>
        IsStartupCrash(previous, now, window) ? Math.Max(0, previous!.StartupCrashes) + 1 : 0;

    private CrashSessionState? ReadPreviousCore()
    {
        try
        {
            if (string.IsNullOrEmpty(_sessionPath) || !File.Exists(_sessionPath))
                return null;
            var json = File.ReadAllText(_sessionPath, Utf8NoBom);
            return JsonSerializer.Deserialize<CrashSessionState>(json, CrashReportJson.Options);
        }
        catch
        {
            return null;
        }
    }

    private void WriteStateCore(CrashSessionState state)
    {
        if (string.IsNullOrEmpty(_root) || string.IsNullOrEmpty(_sessionPath)) return;

        string? tempPath = null;
        try
        {
            Directory.CreateDirectory(_root);
            tempPath = Path.Combine(_root, $"{SessionFileName}.{Guid.NewGuid():N}.tmp");
            var json = JsonSerializer.Serialize(state, CrashReportJson.Options);
            File.WriteAllText(tempPath, json, Utf8NoBom);
            File.Move(tempPath, _sessionPath, overwrite: true);
            tempPath = null;
        }
        catch
        {
        }
        finally
        {
            if (tempPath is not null)
            {
                try { File.Delete(tempPath); }
                catch { }
            }
        }
    }
}
