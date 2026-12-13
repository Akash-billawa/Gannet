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
    public DateTimeOffset? LastHeartbeatUtc { get; set; }
    public DateTimeOffset? LastBreadcrumbAt { get; set; }
    public string? LastBreadcrumbCategory { get; set; }
    public string? LastBreadcrumbMessage { get; set; }
    public string? StartupPhase { get; set; }
    public int? ArgumentCount { get; set; }
    public string? ArgumentSwitches { get; set; }
    public bool? TestMode { get; set; }
    public bool? SmokeMode { get; set; }
    public int? ExitCode { get; set; }
    public string? EnvironmentSummary { get; set; }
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
        TimeSpan? startupWindow = null,
        int? argumentCount = null,
        string? argumentSwitches = null,
        bool? testMode = null,
        bool? smokeMode = null,
        string? environmentSummary = null)
    {
        var window = startupWindow is { } w && w >= TimeSpan.Zero ? w : DefaultStartupWindow;

        try
        {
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
                    ReportDirectory = null,
                    ArgumentCount = argumentCount,
                    ArgumentSwitches = string.IsNullOrWhiteSpace(argumentSwitches) ? null : CrashRedactor.Redact(argumentSwitches),
                    TestMode = testMode,
                    SmokeMode = smokeMode,
                    EnvironmentSummary = string.IsNullOrWhiteSpace(environmentSummary) ? null : CrashRedactor.Redact(environmentSummary)
                };

                _current = state;
                WriteStateCore(state);
                return state;
            }
        }
        catch
        {
            return new CrashSessionState
            {
                SchemaVersion = CrashSessionState.CurrentSchemaVersion,
                SessionId = Guid.NewGuid().ToString("N"),
                StartedUtc = startedUtc,
                ProcessId = processId,
                AppVersion = string.IsNullOrWhiteSpace(appVersion) ? "unavailable" : appVersion
            };
        }
    }

    public void MarkHeartbeat(DateTimeOffset utc, string? phase = null)
    {
        try
        {
            lock (_gate)
            {
                _current ??= ReadPreviousCore();
                if (_current is null) return;

                _current.LastHeartbeatUtc = utc;
                if (!string.IsNullOrWhiteSpace(phase))
                    _current.StartupPhase = CrashRedactor.Redact(phase.Trim());

                WriteStateCore(_current);
            }
        }
        catch
        {
        }
    }

    public void MarkPhase(string phase, DateTimeOffset utc)
    {
        if (string.IsNullOrWhiteSpace(phase)) return;

        try
        {
            lock (_gate)
            {
                _current ??= ReadPreviousCore();
                if (_current is null) return;

                _current.StartupPhase = CrashRedactor.Redact(phase.Trim());
                if (_current.LastHeartbeatUtc is null || utc > _current.LastHeartbeatUtc)
                    _current.LastHeartbeatUtc = utc;

                WriteStateCore(_current);
            }
        }
        catch
        {
        }
    }

    public void SetExitCode(int code, DateTimeOffset utc)
    {
        try
        {
            lock (_gate)
            {
                _current ??= ReadPreviousCore();
                if (_current is null) return;

                _current.ExitCode = code;
                if (_current.LastHeartbeatUtc is null || utc > _current.LastHeartbeatUtc)
                    _current.LastHeartbeatUtc = utc;

                WriteStateCore(_current);
            }
        }
        catch
        {
        }
    }

    public void MarkBreadcrumb(DateTimeOffset at, string category, string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;

        try
        {
            lock (_gate)
            {
                _current ??= ReadPreviousCore();
                if (_current is null) return;

                var redactedCategory = CrashRedactor.Redact(category);
                var redactedMessage = CrashRedactor.Redact(message);
                _current.LastBreadcrumbAt = at;
                _current.LastBreadcrumbCategory = string.IsNullOrWhiteSpace(redactedCategory)
                    ? "app"
                    : Truncate(redactedCategory, 64);
                _current.LastBreadcrumbMessage = Truncate(redactedMessage, 240);

                WriteStateCore(_current);
            }
        }
        catch
        {
        }
    }

    public void MarkReportWritten(string? reportDirectory, DateTimeOffset endedUtc)
    {
        try
        {
            lock (_gate)
            {
                _current ??= ReadPreviousCore();
                if (_current is null) return;

                _current.ReportWritten = true;
                _current.ReportWrittenUtc ??= endedUtc;
                _current.EndedUtc ??= endedUtc;
                _current.LastHeartbeatUtc = endedUtc;
                if (!string.IsNullOrWhiteSpace(reportDirectory))
                    _current.ReportDirectory = reportDirectory;

                WriteStateCore(_current);
            }
        }
        catch
        {
        }
    }

    /// <summary>
    /// Records that this session reached its main window. A session that got
    /// this far was not a startup crash, even if it was later ended abruptly.
    /// </summary>
    public void MarkMainWindowLoaded(DateTimeOffset loadedUtc)
    {
        try
        {
            lock (_gate)
            {
                _current ??= ReadPreviousCore();
                if (_current is null || _current.MainWindowLoadedUtc is not null) return;

                _current.MainWindowLoadedUtc = loadedUtc;
                WriteStateCore(_current);
            }
        }
        catch
        {
        }
    }

    public void MarkCleanExit(DateTimeOffset endedUtc)
    {
        try
        {
            lock (_gate)
            {
                _current ??= ReadPreviousCore();
                if (_current is null) return;

                _current.CleanExit = true;
                _current.EndedUtc = endedUtc;
                _current.LastHeartbeatUtc = endedUtc;
                WriteStateCore(_current);
            }
        }
        catch
        {
        }
    }

    private static string Truncate(string value, int maxLength)
    {
        if (string.IsNullOrEmpty(value) || value.Length <= maxLength) return value;
        return maxLength <= 3 ? value[..maxLength] : value[..(maxLength - 3)] + "...";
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
