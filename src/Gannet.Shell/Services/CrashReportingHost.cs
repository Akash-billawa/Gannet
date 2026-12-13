using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Gannet.Core.Diagnostics.CrashReporting;

namespace Gannet.Shell.Services;

/// <summary>
/// Hosts in-process crash, freeze, and abnormal-exit detection for the WPF shell
/// and launches the out-of-process crash reporter without relying on live UI state.
/// </summary>
public sealed class CrashReportingHost
{
    private const string OwnerRepo = "Akash-billawa/Gannet";
    private const string ReporterExeName = "Gannet.CrashReporter.exe";
    private const int ExceptionExecuteHandler = 1;
    private const uint WmNull = 0x0000;
    private const uint SmtoBlock = 0x0001;
    private const uint SmtoAbortIfHung = 0x0002;
    private const uint SendMessageTimeoutMs = 800;
    private const long SleepResumeGapMs = 4000;
    private const long UiStackSampleIntervalMs = 3000;
    private const long StoreHeartbeatIntervalMs = 5000;
    private const long StoreBreadcrumbIntervalMs = StoreHeartbeatIntervalMs;
    private const int MaxSampledUiStackFrames = 40;
    private const uint NativeTestExceptionCode = 0xE0000001;
    private const string DeferredReportMarkerFileName = "deferred-report.txt";

    private static readonly NativeUnhandledExceptionFilter s_nativeFilter = NativeUnhandledExceptionCallback;
    private static CrashReportingHost? s_activeHost;

    private readonly string _profileRoot = "";
    private readonly string _appVersion = "unavailable";
    private readonly TimeSpan _startupWindow;
    private readonly CrashSessionStore? _sessionStore;
    private readonly CrashBreadcrumbJournal? _journal;
    private readonly CrashReportStore? _reportStore;
    private readonly object _launchGate = new();
    private readonly object _uiStackGate = new();
    private readonly bool _hasStartupArgs;
    private readonly int _argCount;
    private readonly string _argSwitches = "";
    private readonly bool _testMode;
    private readonly bool _smokeMode;

    private Dispatcher? _dispatcher;
    private Thread? _uiThread;
    private int _uiThreadId;
    private string? _sessionId;
    private DateTimeOffset _sessionStartedUtc;
    private CrashSessionState? _previousSession;
    private string _theme = "dark";
    private string _currentScreen = "unavailable";
    private string _currentPhase = "unavailable";
    private string? _pendingAbnormalReportDir;
    private long _mainWindowHandle;
    private DispatcherTimer? _heartbeatTimer;
    private System.Threading.Timer? _watchdogTimer;
    private TimeSpan _freezeTimeout = CrashFreezeMonitor.DefaultThreshold;
    private int _freezeTimeoutSeconds;
    private sealed record PendingBreadcrumb(DateTimeOffset AtUtc, string Category, string Message);

    private long _lastHeartbeatTick64;
    private long _lastStoreHeartbeatTick64;
    private long _lastStoreBreadcrumbTick64 = Environment.TickCount64 - StoreBreadcrumbIntervalMs;
    private PendingBreadcrumb? _pendingStoreBreadcrumb;
    private long _lastWatchdogTick64;
    private List<string>? _lastUiStack;
    private long _lastUiStackTick64;
    private long _uiStackSampleCounter;

    private int _handlersInstalled;
    private int _sessionBegun;
    private int _cleanExit;
    private int _startupPresented;
    private int _freezeReported;
    private int _fatalCrashHandled;
    private int _watchdogProbeRunning;
    private string? _lastLaunchedReportDir;

    public CrashReportingHost(
        string profileRoot,
        string appVersion,
        TimeSpan startupWindow,
        IReadOnlyList<string>? startupArgs = null,
        bool smokeMode = false)
    {
        _startupWindow = startupWindow >= TimeSpan.Zero ? startupWindow : CrashSessionStore.DefaultStartupWindow;
        _appVersion = string.IsNullOrWhiteSpace(appVersion) ? "unavailable" : appVersion.Trim();
        _uiThread = Thread.CurrentThread;
        _uiThreadId = Environment.CurrentManagedThreadId;

        if (startupArgs is not null)
        {
            var sanitized = CrashDiagnostics.SanitizeArguments(startupArgs);
            _hasStartupArgs = true;
            _argCount = sanitized.Count;
            _argSwitches = sanitized.Switches;
            _testMode = sanitized.HasTestMode;
            _smokeMode = smokeMode || sanitized.HasSmokeMode;
        }
        else
        {
            _smokeMode = smokeMode;
        }

        try
        {
            if (string.IsNullOrWhiteSpace(profileRoot))
                return;

            _profileRoot = Path.GetFullPath(profileRoot);
            CrashRoot = Path.Combine(_profileRoot, "crash");
            _sessionStore = new CrashSessionStore(CrashRoot);
            SessionPath = _sessionStore.SessionPath;
            if (string.IsNullOrWhiteSpace(SessionPath))
                return;

            _journal = new CrashBreadcrumbJournal(Path.Combine(CrashRoot, "breadcrumbs.jsonl"));
            _reportStore = new CrashReportStore(CrashRoot);
            Enabled = true;
        }
        catch
        {
            Enabled = false;
            CrashRoot = "";
            SessionPath = "";
            _profileRoot = "";
            _sessionStore = null;
            _journal = null;
            _reportStore = null;
        }
    }

    public string CrashRoot { get; } = "";
    public string SessionPath { get; } = "";
    public int StartupCrashes { get; private set; }
    public bool Enabled { get; private set; }
    internal Func<string, bool>? ReporterLauncherForTests { get; set; }

    public void InstallUnhandledHandlers(Dispatcher dispatcher)
    {
        if (!Enabled || dispatcher is null) return;
        if (Interlocked.CompareExchange(ref _handlersInstalled, 1, 0) != 0) return;

        try
        {
            _dispatcher = dispatcher;
            _uiThread = dispatcher.Thread;
            _uiThreadId = dispatcher.Thread.ManagedThreadId;

            AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;
            dispatcher.UnhandledException += OnDispatcherUnhandledException;
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

            Interlocked.Exchange(ref s_activeHost, this);
            if (OperatingSystem.IsWindows())
            {
                SetUnhandledExceptionFilter(s_nativeFilter);
            }
        }
        catch
        {
            // Keep running even if handler installation partially fails.
        }
    }

    public void BeginSession(int processId, DateTimeOffset startedUtc)
    {
        if (!Enabled || _sessionStore is null || _reportStore is null) return;

        try
        {
            var previous = _sessionStore.ReadPrevious();
            var wasAbnormal = CrashSessionStore.IsAbnormalExit(previous);
            var envSummary = CrashDiagnostics.EnvironmentSummary();
            var current = _sessionStore.Begin(
                _appVersion,
                processId,
                startedUtc,
                _startupWindow,
                _hasStartupArgs ? _argCount : null,
                _hasStartupArgs ? _argSwitches : null,
                _hasStartupArgs ? _testMode : null,
                (_hasStartupArgs || _smokeMode) ? _smokeMode : null,
                envSummary);

            _sessionId = current.SessionId;
            _sessionStartedUtc = startedUtc;
            _previousSession = previous;
            StartupCrashes = current.StartupCrashes;
            Interlocked.Exchange(ref _sessionBegun, 1);

            Volatile.Write(ref _currentPhase, "session-begin");
            _sessionStore.MarkPhase("session-begin", startedUtc);
            _sessionStore.MarkHeartbeat(startedUtc, "session-begin");
            Volatile.Write(ref _lastStoreHeartbeatTick64, Environment.TickCount64);

            // Only an exit during startup is worth a window: once the main
            // window has been up, an abrupt end is almost always a deliberate
            // kill (Task Manager, a dev stop) and would be pure noise.
            var wasStartupExit = wasAbnormal && previous?.MainWindowLoadedUtc is null;
            if (wasStartupExit)
            {
                var prevState = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                if (!string.IsNullOrWhiteSpace(previous?.SessionId))
                    prevState[CrashStateKeys.PreviousSessionId] = previous.SessionId;
                prevState[CrashStateKeys.PreviousProcessId] = previous is not null && previous.ProcessId > 0
                    ? previous.ProcessId.ToString(CultureInfo.InvariantCulture)
                    : "unavailable";
                prevState[CrashStateKeys.PreviousAppVersion] = !string.IsNullOrWhiteSpace(previous?.AppVersion)
                    ? previous.AppVersion
                    : "unavailable";
                prevState[CrashStateKeys.PreviousStartedUtc] = previous is not null && previous.StartedUtc != default
                    ? previous.StartedUtc.ToString("O", CultureInfo.InvariantCulture)
                    : "unavailable";
                prevState[CrashStateKeys.PreviousEndedUtc] = previous?.EndedUtc is { } endedUtc
                    ? endedUtc.ToString("O", CultureInfo.InvariantCulture)
                    : "unavailable";
                prevState[CrashStateKeys.PreviousLastHeartbeatUtc] = previous?.LastHeartbeatUtc is { } hbUtc
                    ? hbUtc.ToString("O", CultureInfo.InvariantCulture)
                    : "unavailable";
                prevState[CrashStateKeys.PreviousLastBreadcrumbAt] = previous?.LastBreadcrumbAt is { } bcAt
                    ? bcAt.ToString("O", CultureInfo.InvariantCulture)
                    : "unavailable";
                prevState[CrashStateKeys.PreviousLastBreadcrumbCategory] = !string.IsNullOrWhiteSpace(previous?.LastBreadcrumbCategory)
                    ? previous.LastBreadcrumbCategory
                    : "unavailable";
                prevState[CrashStateKeys.PreviousLastBreadcrumbMessage] = !string.IsNullOrWhiteSpace(previous?.LastBreadcrumbMessage)
                    ? previous.LastBreadcrumbMessage
                    : "unavailable";
                prevState[CrashStateKeys.PreviousStartupPhase] = !string.IsNullOrWhiteSpace(previous?.StartupPhase)
                    ? previous.StartupPhase
                    : "unavailable";
                prevState[CrashStateKeys.PreviousArgumentCount] = previous?.ArgumentCount is { } argCount
                    ? argCount.ToString(CultureInfo.InvariantCulture)
                    : "unavailable";
                prevState[CrashStateKeys.PreviousArgumentSwitches] = !string.IsNullOrWhiteSpace(previous?.ArgumentSwitches)
                    ? previous.ArgumentSwitches
                    : "unavailable";
                prevState[CrashStateKeys.PreviousTestMode] = previous?.TestMode is { } testMode
                    ? (testMode ? "yes" : "no")
                    : "unavailable";
                prevState[CrashStateKeys.PreviousSmokeMode] = previous?.SmokeMode is { } smokeMode
                    ? (smokeMode ? "yes" : "no")
                    : "unavailable";
                prevState[CrashStateKeys.PreviousExitCode] = previous?.ExitCode is { } exitCode
                    ? exitCode.ToString(CultureInfo.InvariantCulture)
                    : "unavailable";
                prevState[CrashStateKeys.PreviousEnvironment] = !string.IsNullOrWhiteSpace(previous?.EnvironmentSummary)
                    ? previous.EnvironmentSummary
                    : "unavailable";

                var winEvents = CrashDiagnostics.TryReadWindowsExitEvidence(
                    previous?.StartedUtc ?? DateTimeOffset.MinValue,
                    previous?.EndedUtc ?? previous?.ReportWrittenUtc,
                    startedUtc,
                    previous?.ProcessId ?? 0,
                    previous?.AppVersion);
                string[] eventKeys = [CrashStateKeys.WindowsEvent1, CrashStateKeys.WindowsEvent2, CrashStateKeys.WindowsEvent3];
                for (var i = 0; i < winEvents.Count && i < eventKeys.Length; i++)
                {
                    var line = winEvents[i];
                    if (line.Length > 500) line = line[..500];
                    prevState[eventKeys[i]] = line;
                }

                // Only actions from before this launch belong to the session
                // that ended; the entries added while starting up must not be
                // presented as the last things the crashed session did.
                List<CrashBreadcrumb>? previousTrail = null;
                try
                {
                    var previousStart = previous?.StartedUtc ?? DateTimeOffset.MinValue;
                    previousTrail = _journal?.Snapshot()
                        .Where(b => b.At >= previousStart && b.At <= startedUtc)
                        .ToList();
                }
                catch
                {
                }

                var context = BuildCaptureContext(
                    stackUnavailableNote: "unavailable (previous process exited without writing a crash report)",
                    extraState: prevState,
                    breadcrumbs: previousTrail,
                    includeRuntimeSnapshot: false);
                var report = CrashReportFactory.Create(CrashKinds.AbnormalExit, null, context);
                ApplyPreviousSessionMetadata(report, previous);
                var dir = SaveReportWithOptionalDump(report, writeDump: false);
                if (!string.IsNullOrWhiteSpace(dir))
                    _pendingAbnormalReportDir = dir;
            }
        }
        catch
        {
        }
    }

    public void StartFreezeWatchdog(TimeSpan timeout)
    {
        if (!Enabled) return;

        try
        {
            var effective = timeout <= TimeSpan.Zero ? CrashFreezeMonitor.DefaultThreshold : timeout;
            _freezeTimeout = effective;
            _freezeTimeoutSeconds = Math.Max(1, (int)Math.Round(effective.TotalSeconds));

            var now = Environment.TickCount64;
            Volatile.Write(ref _lastHeartbeatTick64, now);
            Volatile.Write(ref _lastWatchdogTick64, now);

            var dispatcher = _dispatcher;
            if (dispatcher is not null)
            {
                void StartUiTimer()
                {
                    if (_heartbeatTimer is not null) return;
                    // Heartbeat and stack sampling must not be starved by Background-priority work.
                    _heartbeatTimer = new DispatcherTimer(
                        TimeSpan.FromSeconds(1),
                        DispatcherPriority.Normal,
                        (_, _) => RecordUiHeartbeat(),
                        dispatcher);
                    _heartbeatTimer.Start();
                    // Seed the first sample now so an early freeze still has a recent stack.
                    RecordUiHeartbeat();
                }

                if (dispatcher.CheckAccess()) StartUiTimer();
                else dispatcher.BeginInvoke(StartUiTimer);
            }

            _watchdogTimer ??= new System.Threading.Timer(
                _ => ProbeWatchdog(),
                null,
                TimeSpan.FromSeconds(1),
                TimeSpan.FromSeconds(1));
        }
        catch
        {
        }
    }

    public void AttachMainWindow(Window window)
    {
        if (!Enabled || window is null) return;

        try
        {
            void CaptureHandle()
            {
                try
                {
                    var handle = new WindowInteropHelper(window).Handle;
                    if (handle != IntPtr.Zero)
                    {
                        Interlocked.Exchange(ref _mainWindowHandle, handle.ToInt64());
                        _currentScreen = "main window";
                        // Startup is over: an abrupt end from here on is an
                        // abnormal exit, not a repeated startup crash.
                        _sessionStore?.MarkMainWindowLoaded(DateTimeOffset.UtcNow);
                        MarkPhase("main-window-loaded");
                    }
                }
                catch
                {
                }
            }

            if (window.CheckAccess())
            {
                if (window.IsLoaded) CaptureHandle();
                else window.Loaded += (_, _) => CaptureHandle();
            }
            else
            {
                window.Dispatcher.BeginInvoke(() =>
                {
                    if (window.IsLoaded) CaptureHandle();
                    else window.Loaded += (_, _) => CaptureHandle();
                });
            }
        }
        catch
        {
        }
    }

    public void SetTheme(string theme)
    {
        if (string.IsNullOrWhiteSpace(theme)) return;
        _theme = theme.Trim().ToLowerInvariant();
    }

    public void MarkPhase(string phase)
    {
        if (!Enabled || string.IsNullOrWhiteSpace(phase)) return;
        try
        {
            var normalized = phase.Trim();
            Volatile.Write(ref _currentPhase, normalized);
            _sessionStore?.MarkPhase(normalized, DateTimeOffset.UtcNow);
        }
        catch
        {
        }
    }

    public void Breadcrumb(string category, string message)
    {
        if (!Enabled || _journal is null) return;
        try
        {
            var utcNow = DateTimeOffset.UtcNow;
            _journal.Add(category, message);
            if (_sessionStore is null || string.IsNullOrWhiteSpace(message)) return;

            var now = Environment.TickCount64;
            var lastStoreTick = Volatile.Read(ref _lastStoreBreadcrumbTick64);
            if (now - lastStoreTick >= StoreBreadcrumbIntervalMs &&
                Interlocked.CompareExchange(ref _lastStoreBreadcrumbTick64, now, lastStoreTick) == lastStoreTick)
            {
                Interlocked.Exchange(ref _pendingStoreBreadcrumb, null);
                _sessionStore.MarkBreadcrumb(utcNow, category, message);
            }
            else
            {
                Interlocked.Exchange(ref _pendingStoreBreadcrumb, new PendingBreadcrumb(utcNow, category, message));
            }
        }
        catch
        {
        }
    }

    public static void LogBreadcrumb(string category, string message)
    {
        try
        {
            Volatile.Read(ref s_activeHost)?.Breadcrumb(category, message);
        }
        catch
        {
        }
    }

    public void MarkCleanExit(int? exitCode = null)
    {
        if (!Enabled) return;
        if (Volatile.Read(ref _sessionBegun) == 0) return;
        if (Interlocked.CompareExchange(ref _cleanExit, 1, 0) != 0) return;

        try
        {
            StopWatchdog();
            Breadcrumb("lifecycle", "shutdown requested");
            var now = DateTimeOffset.UtcNow;
            var resolvedExitCode = exitCode ?? Environment.ExitCode;
            _sessionStore?.SetExitCode(resolvedExitCode, now);
            Volatile.Write(ref _currentPhase, "clean-exit");
            _sessionStore?.MarkPhase("clean-exit", now);
            _sessionStore?.MarkCleanExit(now);
        }
        catch
        {
        }
    }

    public void DeferPendingReportForBackgroundStartup()
    {
        if (!Enabled || _reportStore is null) return;
        try
        {
            string? chosen = null;
            var newest = DateTimeOffset.MinValue;
            foreach (var directory in _reportStore.EnumerateReportDirectories())
            {
                if (!_reportStore.IsPending(directory)) continue;
                var report = _reportStore.LoadFromDirectory(directory);
                var created = report?.CreatedUtc
                    ?? new DateTimeOffset(Directory.GetCreationTimeUtc(directory), TimeSpan.Zero);
                if (chosen is null || created > newest)
                {
                    chosen = directory;
                    newest = created;
                }
            }
            if (chosen is null) return;

            _pendingAbnormalReportDir = chosen;
            foreach (var directory in _reportStore.EnumerateReportDirectories())
            {
                if (!_reportStore.IsPending(directory)) continue;
                if (string.Equals(directory, chosen, StringComparison.OrdinalIgnoreCase)) continue;
                _reportStore.MarkPresented(directory);
            }
            var markerPath = DeferredReportMarkerPath();
            if (markerPath is not null) File.WriteAllText(markerPath, chosen);
        }
        catch
        {
        }
    }

    public void PresentPendingReportOnStartup()
    {
        if (!Enabled || _reportStore is null) return;
        if (Interlocked.CompareExchange(ref _startupPresented, 1, 0) != 0) return;

        try
        {
            var targetDir = ResolveDeferredReport();
            if (targetDir is null)
            {
                targetDir = ResolveReportToPresent();
            }

            // Anything else that is still pending is stale: it belongs to an
            // older session (or its helper never opened). Archive it so it can
            // never pop up at a later, unrelated launch.
            foreach (var directory in _reportStore.EnumerateReportDirectories())
            {
                if (!_reportStore.IsPending(directory)) continue;
                if (targetDir is not null &&
                    string.Equals(directory, targetDir, StringComparison.OrdinalIgnoreCase))
                    continue;
                _reportStore.MarkPresented(directory);
            }

            if (!string.IsNullOrWhiteSpace(targetDir) && _reportStore.IsPending(targetDir))
            {
                // The report is opened by the process that is running now, so
                // its restart button can end this instance before relaunching.
                var launched = ReporterLauncherForTests?.Invoke(targetDir)
                    ?? LaunchReporter(targetDir, includeProcessId: true);
                if (launched) ClearDeferredReportMarker();
            }
        }
        catch
        {
        }
    }

    private string? DeferredReportMarkerPath()
    {
        if (string.IsNullOrWhiteSpace(CrashRoot)) return null;
        Directory.CreateDirectory(CrashRoot);
        return Path.Combine(CrashRoot, DeferredReportMarkerFileName);
    }

    private string? ResolveDeferredReport()
    {
        var markerPath = DeferredReportMarkerPath();
        if (markerPath is null || !File.Exists(markerPath)) return null;
        try
        {
            var stored = File.ReadAllText(markerPath).Trim();
            if (string.IsNullOrWhiteSpace(stored))
            {
                ClearDeferredReportMarker();
                return null;
            }
            foreach (var directory in _reportStore!.EnumerateReportDirectories())
            {
                if (string.Equals(directory, stored, StringComparison.OrdinalIgnoreCase)
                    && _reportStore.IsPending(directory))
                {
                    return directory;
                }
            }
            ClearDeferredReportMarker();
            return null;
        }
        catch
        {
            return null;
        }
    }

    private void ClearDeferredReportMarker()
    {
        try
        {
            var markerPath = DeferredReportMarkerPath();
            if (markerPath is not null && File.Exists(markerPath)) File.Delete(markerPath);
        }
        catch
        {
        }
    }

    /// <summary>
    /// Chooses at most one report to open: the one for the session that just
    /// ended. A pending report from an older session must not reopen later.
    /// </summary>
    private string? ResolveReportToPresent()
    {
        if (!string.IsNullOrWhiteSpace(_pendingAbnormalReportDir) &&
            _reportStore!.IsPending(_pendingAbnormalReportDir))
        {
            return _pendingAbnormalReportDir;
        }

        if (_previousSession is not { } previous) return null;

        string? newest = null;
        var newestCreated = previous.StartedUtc;
        foreach (var directory in _reportStore!.EnumerateReportDirectories())
        {
            if (!_reportStore.IsPending(directory)) continue;
            var report = _reportStore.LoadFromDirectory(directory);
            if (report is null) continue;
            // Only a report created during the session that just ended may open.
            if (report.CreatedUtc < previous.StartedUtc) continue;
            if (newest is null || report.CreatedUtc > newestCreated)
            {
                newest = directory;
                newestCreated = report.CreatedUtc;
            }
        }

        return newest;
    }

    private static void ApplyPreviousSessionMetadata(CrashReport report, CrashSessionState? previous)
    {
        if (previous is null) return;

        // The report describes the previous process, not the one that just
        // started. Showing this process's uptime and PID made every unexpected
        // exit look like a fresh template crash.
        if (!string.IsNullOrWhiteSpace(previous.AppVersion) &&
            !string.Equals(previous.AppVersion, "unavailable", StringComparison.OrdinalIgnoreCase))
            report.Metadata.AppVersion = previous.AppVersion;
        report.Metadata.Build = "unavailable";
        report.Metadata.Commit = "unavailable";
        report.Metadata.UptimeSeconds = 0;
        if (previous.ProcessId > 0)
            report.Metadata.ProcessId = previous.ProcessId;
        // Details of the process that is running now would be misread as
        // details of the session that ended.
        report.State.Values.Remove("process threads");
        report.State.Values.Remove("ui thread id");
        report.State.Values.Remove("session id");
        if (previous.StartedUtc != default)
        {
            report.Metadata.ProcessStartedUtc = previous.StartedUtc;
            if ((previous.EndedUtc ?? previous.ReportWrittenUtc) is { } ended)
                report.Metadata.UptimeSeconds = Math.Max(0, (ended - previous.StartedUtc).TotalSeconds);
        }
        report.Metadata.WorkingSetBytes = 0;
    }

    public void RunCrashTest(string kind, int freezeSeconds)
    {
        if (string.IsNullOrWhiteSpace(kind)) return;
        var normalized = kind.Trim().ToLowerInvariant();
        if (freezeSeconds > 0 && _freezeTimeoutSeconds <= 0)
            _freezeTimeoutSeconds = Math.Clamp(freezeSeconds, 3, 300);

        switch (normalized)
        {
            case "ui":
                if (_dispatcher is not null && !_dispatcher.CheckAccess())
                {
                    _dispatcher.BeginInvoke(() =>
                        throw new InvalidOperationException("Debug crash trigger: UI thread exception"));
                }
                else
                {
                    throw new InvalidOperationException("Debug crash trigger: UI thread exception");
                }
                break;

            case "bg":
                var bgThread = new Thread(() =>
                    throw new InvalidOperationException("Debug crash trigger: background thread exception"))
                {
                    IsBackground = true,
                    Name = "GannetCrashTestBackground"
                };
                bgThread.Start();
                break;

            case "task":
                SpawnUnobservedFaultedTask();
                _ = Task.Run(async () =>
                {
                    await Task.Delay(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                });
                break;

            case "native":
                TriggerNativeCrash();
                break;

            case "freeze":
                if (_dispatcher is not null && !_dispatcher.CheckAccess())
                {
                    _dispatcher.BeginInvoke(() => Thread.Sleep(TimeSpan.FromSeconds(120)));
                }
                else
                {
                    Thread.Sleep(TimeSpan.FromSeconds(120));
                }
                break;
        }
    }

    public void TriggerNativeCrash()
    {
        if (!OperatingSystem.IsWindows()) return;
        RaiseException(NativeTestExceptionCode, 0, 0, IntPtr.Zero);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void SpawnUnobservedFaultedTask()
    {
        _ = Task.Run(() => throw new InvalidOperationException("Debug crash trigger: unobserved task exception"));
    }

    private void RecordUiHeartbeat()
    {
        var now = Environment.TickCount64;
        Volatile.Write(ref _lastHeartbeatTick64, now);

        // The UI pumped again. Allow a later, separate freeze to be reported
        // instead of silently ignoring every stall after the first one.
        if (Volatile.Read(ref _freezeReported) != 0)
            Interlocked.Exchange(ref _freezeReported, 0);

        var lastStoreTick = Volatile.Read(ref _lastStoreHeartbeatTick64);
        if (now - lastStoreTick >= StoreHeartbeatIntervalMs &&
            Interlocked.CompareExchange(ref _lastStoreHeartbeatTick64, now, lastStoreTick) == lastStoreTick)
        {
            _sessionStore?.MarkHeartbeat(DateTimeOffset.UtcNow, Volatile.Read(ref _currentPhase));
        }

        if (Volatile.Read(ref _pendingStoreBreadcrumb) is not null)
        {
            var lastBreadcrumbTick = Volatile.Read(ref _lastStoreBreadcrumbTick64);
            if (now - lastBreadcrumbTick >= StoreBreadcrumbIntervalMs &&
                Interlocked.CompareExchange(ref _lastStoreBreadcrumbTick64, now, lastBreadcrumbTick) == lastBreadcrumbTick)
            {
                var pending = Interlocked.Exchange(ref _pendingStoreBreadcrumb, null);
                if (pending is not null)
                {
                    _sessionStore?.MarkBreadcrumb(pending.AtUtc, pending.Category, pending.Message);
                }
            }
        }

        try
        {
            var shouldSample = false;
            lock (_uiStackGate)
            {
                _uiStackSampleCounter++;
                if (_lastUiStack is null ||
                    now - _lastUiStackTick64 >= UiStackSampleIntervalMs ||
                    (_uiStackSampleCounter >= 3 && now - _lastUiStackTick64 >= 2500))
                {
                    shouldSample = true;
                }
            }

            if (!shouldSample)
                return;

            var trace = new StackTrace(fNeedFileInfo: false);
            var lines = new List<string>(Math.Min(trace.FrameCount, MaxSampledUiStackFrames));
            var skippingSelf = true;
            for (var i = 0; i < trace.FrameCount && lines.Count < MaxSampledUiStackFrames; i++)
            {
                var frame = trace.GetFrame(i);
                if (frame is null) continue;

                var method = frame.GetMethod();
                var declaringType = method?.DeclaringType;
                if (skippingSelf)
                {
                    if (declaringType == typeof(CrashReportingHost) ||
                        declaringType?.DeclaringType == typeof(CrashReportingHost))
                    {
                        continue;
                    }
                    skippingSelf = false;
                }

                // CrashReportFactory [APP] detection requires the type name; StackFrame.ToString without file info omits it.
                var text = method is not null
                    ? (declaringType is not null
                        ? $"{declaringType.FullName}.{method.Name}()"
                        : $"{method.Name}()")
                    : frame.ToString();
                if (!string.IsNullOrWhiteSpace(text))
                    lines.Add(text);
            }

            if (lines.Count > 0)
            {
                lock (_uiStackGate)
                {
                    _lastUiStack = lines;
                    _lastUiStackTick64 = now;
                    _uiStackSampleCounter = 0;
                }
            }
        }
        catch
        {
        }
    }

    private void ProbeWatchdog()
    {
        if (Interlocked.CompareExchange(ref _watchdogProbeRunning, 1, 0) != 0)
            return;

        try
        {
            var nowTick = Environment.TickCount64;
            var prevTick = Interlocked.Exchange(ref _lastWatchdogTick64, nowTick);
            if (nowTick - prevTick > SleepResumeGapMs)
            {
                Volatile.Write(ref _lastHeartbeatTick64, nowTick);
                return;
            }

            if (!Enabled ||
                Debugger.IsAttached ||
                Volatile.Read(ref _sessionBegun) == 0 ||
                Volatile.Read(ref _cleanExit) != 0 ||
                Volatile.Read(ref _freezeReported) != 0)
            {
                return;
            }

            var hwnd = ResolveMainWindowHandle();
            if (hwnd == IntPtr.Zero || !IsWindow(hwnd))
                return;

            var lastHeartbeat = Volatile.Read(ref _lastHeartbeatTick64);
            if (nowTick - lastHeartbeat < _freezeTimeout.TotalMilliseconds)
                return;

            var response = SendMessageTimeout(
                hwnd,
                WmNull,
                UIntPtr.Zero,
                IntPtr.Zero,
                SmtoAbortIfHung | SmtoBlock,
                SendMessageTimeoutMs,
                out _);
            if (response != IntPtr.Zero)
                return;

            if (Interlocked.CompareExchange(ref _freezeReported, 1, 0) != 0)
                return;

            var sampledStack = TrySampleUiStack(out var unavailableNote, out var sampleAgeSeconds);
            var timeoutDesc = _freezeTimeoutSeconds > 0
                ? $"{_freezeTimeoutSeconds} seconds"
                : $"{_freezeTimeout.TotalSeconds:0.#} seconds";
            Dictionary<string, string>? extraState = null;
            if (sampleAgeSeconds.HasValue)
            {
                extraState = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["ui stack sample age seconds"] = sampleAgeSeconds.Value.ToString(CultureInfo.InvariantCulture)
                };
            }
            var context = BuildCaptureContext(
                syntheticErrorType: "Unresponsive UI thread",
                syntheticErrorMessage: $"The UI thread did not respond within the {timeoutDesc} freeze timeout.",
                stackUnavailableNote: unavailableNote,
                sampledUiStack: sampledStack,
                extraState: extraState);

            var report = CrashReportFactory.Create(CrashKinds.Freeze, null, context);
            var dir = SaveReportWithOptionalDump(report, writeDump: true);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                _sessionStore?.MarkReportWritten(dir, DateTimeOffset.UtcNow);
                LaunchReporter(dir);
            }
        }
        catch
        {
        }
        finally
        {
            Volatile.Write(ref _watchdogProbeRunning, 0);
        }
    }

    private IntPtr ResolveMainWindowHandle()
    {
        var attached = new IntPtr(Volatile.Read(ref _mainWindowHandle));
        if (attached != IntPtr.Zero)
            return attached;

        try
        {
            using var process = Process.GetCurrentProcess();
            return process.MainWindowHandle;
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

    private List<string>? TrySampleUiStack(out string? unavailableNote, out long? sampleAgeSeconds)
    {
        sampleAgeSeconds = null;

        if (_uiThread is null)
        {
            unavailableNote = "unavailable (UI thread reference was not captured)";
            return null;
        }

        if (Thread.CurrentThread.ManagedThreadId == _uiThread.ManagedThreadId)
        {
            try
            {
                var trace = new StackTrace(fNeedFileInfo: true);
                var lines = new List<string>(trace.FrameCount);
                for (var i = 0; i < trace.FrameCount; i++)
                {
                    var frame = trace.GetFrame(i);
                    if (frame is not null)
                        lines.Add(frame.ToString());
                }
                if (lines.Count > 0)
                {
                    unavailableNote = null;
                    return lines;
                }
            }
            catch
            {
            }
        }

        List<string>? cached = null;
        long cachedTick = 0;
        lock (_uiStackGate)
        {
            if (_lastUiStack is { Count: > 0 })
            {
                cached = new List<string>(_lastUiStack);
                cachedTick = _lastUiStackTick64;
            }
        }

        if (cached is not null)
        {
            var ageMs = Math.Max(0L, Environment.TickCount64 - cachedTick);
            unavailableNote = null;
            sampleAgeSeconds = ageMs / 1000;
            return cached;
        }

        unavailableNote = "unavailable (no recent UI stack sample; see crash dump if written)";
        return null;
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        if (!Enabled) return;
        if (Interlocked.CompareExchange(ref _fatalCrashHandled, 1, 0) != 0) return;

        try
        {
            if (CaptureAndLaunchFatal(CrashKinds.Crash, e.Exception))
            {
                e.Handled = true;
                Environment.Exit(1);
            }
        }
        catch
        {
            // Leave e.Handled = false so Windows can handle the crash.
        }
    }

    private void OnAppDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (!Enabled) return;
        if (Interlocked.CompareExchange(ref _fatalCrashHandled, 1, 0) != 0) return;

        try
        {
            var isUiThread = _uiThreadId > 0 && Environment.CurrentManagedThreadId == _uiThreadId;
            var kind = isUiThread ? CrashKinds.Crash : CrashKinds.BackgroundCrash;
            if (e.ExceptionObject is Exception ex)
            {
                CaptureAndLaunchFatal(kind, ex);
            }
            else
            {
                CaptureAndLaunchFatal(
                    kind,
                    exception: null,
                    syntheticErrorType: e.ExceptionObject?.GetType().FullName ?? "NonExceptionObject",
                    syntheticErrorMessage: e.ExceptionObject?.ToString() ?? "unavailable",
                    stackUnavailableNote: "unavailable (non-Exception object thrown on AppDomain.UnhandledException)");
            }
        }
        catch
        {
        }
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        e.SetObserved();
        if (!Enabled || _reportStore is null) return;

        var captured = e.Exception;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                var context = BuildCaptureContext();
                var report = CrashReportFactory.Create(CrashKinds.TaskException, captured, context);
                SaveReportWithOptionalDump(report, writeDump: false);
            }
            catch
            {
            }
        });
    }

    private static int NativeUnhandledExceptionCallback(IntPtr exceptionPointers)
    {
        try
        {
            var host = Volatile.Read(ref s_activeHost);
            if (host is { Enabled: true } &&
                Interlocked.CompareExchange(ref host._fatalCrashHandled, 1, 0) == 0)
            {
                uint code = 0;
                var hasCode = false;
                try
                {
                    if (exceptionPointers != IntPtr.Zero)
                    {
                        var ptrs = Marshal.PtrToStructure<EXCEPTION_POINTERS>(exceptionPointers);
                        if (ptrs.ExceptionRecord != IntPtr.Zero)
                        {
                            code = unchecked((uint)Marshal.ReadInt32(ptrs.ExceptionRecord));
                            hasCode = true;
                        }
                    }
                }
                catch
                {
                }

                var codeHex = hasCode ? $"0x{code:X8}" : "0x00000000";
                host.CaptureAndLaunchFatal(
                    CrashKinds.NativeCrash,
                    exception: null,
                    syntheticErrorType: $"Native exception {codeHex}",
                    syntheticErrorMessage: $"An unhandled native exception ({codeHex}) terminated the process.",
                    stackUnavailableNote: "unavailable (unhandled native exception; see crash dump if written)");
            }
        }
        catch
        {
        }

        return ExceptionExecuteHandler;
    }

    private bool CaptureAndLaunchFatal(
        string kind,
        Exception? exception,
        string? syntheticErrorType = null,
        string? syntheticErrorMessage = null,
        string? stackUnavailableNote = null)
    {
        if (!Enabled || _reportStore is null) return false;

        try
        {
            var context = BuildCaptureContext(
                syntheticErrorType: syntheticErrorType,
                syntheticErrorMessage: syntheticErrorMessage,
                stackUnavailableNote: stackUnavailableNote);
            var report = CrashReportFactory.Create(kind, exception, context);
            var dir = SaveReportWithOptionalDump(report, writeDump: true);
            if (string.IsNullOrWhiteSpace(dir)) return false;

            var now = DateTimeOffset.UtcNow;
            _sessionStore?.SetExitCode(1, now);
            _sessionStore?.MarkReportWritten(dir, now);
            return LaunchReporter(dir);
        }
        catch
        {
            return false;
        }
    }

    private CrashCaptureContext BuildCaptureContext(
        string? syntheticErrorType = null,
        string? syntheticErrorMessage = null,
        string? stackUnavailableNote = null,
        List<string>? sampledUiStack = null,
        Dictionary<string, string>? extraState = null,
        List<CrashBreadcrumb>? breadcrumbs = null,
        bool includeRuntimeSnapshot = true)
    {
        var screen = Volatile.Read(ref _mainWindowHandle) != 0 ? "main window" : _currentScreen;
        var state = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["current screen"] = screen,
            ["startup crashes"] = StartupCrashes.ToString(CultureInfo.InvariantCulture),
            ["freeze timeout seconds"] = _freezeTimeoutSeconds > 0
                ? _freezeTimeoutSeconds.ToString(CultureInfo.InvariantCulture)
                : "unavailable",
            ["theme"] = _theme
        };

        if (!string.IsNullOrWhiteSpace(_sessionId))
            state["session id"] = _sessionId;

        if (includeRuntimeSnapshot)
        {
            try
            {
                state[CrashStateKeys.Environment] = CrashDiagnostics.EnvironmentSummary();
            }
            catch { }

            try
            {
                var snapshot = CrashDiagnostics.ProcessSnapshot();
                if (snapshot.WorkingSetBytes > 0)
                {
                    state[CrashStateKeys.ProcessMemoryMb] =
                        (snapshot.WorkingSetBytes / (1024d * 1024d)).ToString("0.0", CultureInfo.InvariantCulture);
                }
                if (snapshot.HandleCount > 0)
                    state[CrashStateKeys.HandleCount] = snapshot.HandleCount.ToString(CultureInfo.InvariantCulture);
                if (snapshot.GcHeapBytes >= 0)
                {
                    state[CrashStateKeys.GcHeapMb] =
                        (snapshot.GcHeapBytes / (1024d * 1024d)).ToString("0.0", CultureInfo.InvariantCulture);
                }
            }
            catch { }

            var phase = Volatile.Read(ref _currentPhase);
            if (!string.IsNullOrWhiteSpace(phase) &&
                !string.Equals(phase, "unavailable", StringComparison.OrdinalIgnoreCase))
            {
                state[CrashStateKeys.StartupPhase] = phase;
            }

            if (_hasStartupArgs)
            {
                state[CrashStateKeys.ArgumentSummary] =
                    CrashDiagnostics.FormatArgumentSummary(_argCount, _argSwitches, _testMode, _smokeMode);
            }
        }

        if (extraState is not null)
        {
            foreach (var pair in extraState)
                state[pair.Key] = pair.Value;
        }

        List<CrashBreadcrumb>? trail = breadcrumbs;
        if (trail is null)
        {
            try
            {
                trail = _journal?.Snapshot().ToList();
                // Only this session's actions explain this session's failure;
                // older launches' startup steps are noise in a crash report.
                if (trail is not null && _sessionStartedUtc != default)
                    trail = trail.Where(b => b.At >= _sessionStartedUtc).ToList();
            }
            catch { }
        }

        return new CrashCaptureContext
        {
            CurrentScreen = screen,
            SyntheticErrorType = syntheticErrorType,
            SyntheticErrorMessage = syntheticErrorMessage,
            StackUnavailableNote = stackUnavailableNote,
            SampledUiStack = sampledUiStack,
            UiThreadId = _uiThreadId,
            Breadcrumbs = trail,
            RecentLogs = CrashLogReader.ReadRecent(_profileRoot, 100),
            OtherThreads = includeRuntimeSnapshot ? CrashRuntimeInfo.CollectThreads(_uiThreadId) : null,
            Modules = includeRuntimeSnapshot ? CrashRuntimeInfo.CollectModules() : null,
            StateValues = state
        };
    }

    private string? SaveReportWithOptionalDump(CrashReport report, bool writeDump)
    {
        if (_reportStore is null) return null;

        try
        {
            var dir = _reportStore.CreateDirectory(report);
            if (writeDump)
            {
                var dumpPath = CrashDumpWriter.TryWrite(dir);
                if (!string.IsNullOrWhiteSpace(dumpPath))
                    report.DumpPath = dumpPath;
            }
            _reportStore.SaveInExistingDirectory(report, dir, markPending: true);
            return dir;
        }
        catch
        {
            return null;
        }
    }

    private bool LaunchReporter(string reportDirectory, bool includeProcessId = true)
    {
        if (string.IsNullOrWhiteSpace(reportDirectory)) return false;

        lock (_launchGate)
        {
            if (string.Equals(_lastLaunchedReportDir, reportDirectory, StringComparison.OrdinalIgnoreCase))
                return true;

            try
            {
                var helperPath = Path.Combine(AppContext.BaseDirectory, ReporterExeName);
                if (!File.Exists(helperPath))
                {
                    AppendHelperLog($"Crash reporter executable missing at {helperPath}; report={reportDirectory}");
                    return false;
                }

                var psi = new ProcessStartInfo
                {
                    FileName = helperPath,
                    UseShellExecute = false,
                    WorkingDirectory = AppContext.BaseDirectory
                };
                psi.ArgumentList.Add("--report");
                psi.ArgumentList.Add(reportDirectory);
                psi.ArgumentList.Add("--repo");
                psi.ArgumentList.Add(OwnerRepo);
                psi.ArgumentList.Add("--exe");
                psi.ArgumentList.Add(Environment.ProcessPath ?? "");
                psi.ArgumentList.Add("--session");
                psi.ArgumentList.Add(SessionPath);
                if (includeProcessId)
                {
                    psi.ArgumentList.Add("--pid");
                    psi.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
                }
                psi.ArgumentList.Add("--startup-crashes");
                psi.ArgumentList.Add(StartupCrashes.ToString(CultureInfo.InvariantCulture));
                psi.ArgumentList.Add("--theme");
                psi.ArgumentList.Add(_theme);

                using var proc = Process.Start(psi);
                if (proc is null)
                {
                    AppendHelperLog($"Process.Start returned null for {helperPath}; report={reportDirectory}");
                    return false;
                }

                _lastLaunchedReportDir = reportDirectory;
                return true;
            }
            catch (Exception ex)
            {
                AppendHelperLog($"Failed to launch crash reporter ({ex.GetType().Name}: {ex.Message}); report={reportDirectory}");
                return false;
            }
        }
    }

    private void AppendHelperLog(string message)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(CrashRoot)) return;
            Directory.CreateDirectory(CrashRoot);
            var logPath = Path.Combine(CrashRoot, "helper.log");
            File.AppendAllText(logPath, $"{DateTimeOffset.UtcNow:O} {message}{Environment.NewLine}");
        }
        catch
        {
        }
    }

    private void StopWatchdog()
    {
        try
        {
            _watchdogTimer?.Dispose();
            _watchdogTimer = null;
        }
        catch
        {
        }

        try
        {
            if (_heartbeatTimer is { } timer)
            {
                if (timer.Dispatcher.CheckAccess()) timer.Stop();
                else timer.Dispatcher.BeginInvoke(timer.Stop);
            }
        }
        catch
        {
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EXCEPTION_POINTERS
    {
        public IntPtr ExceptionRecord;
        public IntPtr ContextRecord;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int NativeUnhandledExceptionFilter(IntPtr exceptionPointers);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr SetUnhandledExceptionFilter(NativeUnhandledExceptionFilter? lpTopLevelExceptionFilter);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll")]
    private static extern void RaiseException(
        uint dwExceptionCode,
        uint dwExceptionFlags,
        uint nNumberOfArguments,
        IntPtr lpArguments);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern IntPtr SendMessageTimeout(
        IntPtr hWnd,
        uint msg,
        UIntPtr wParam,
        IntPtr lParam,
        uint fuFlags,
        uint uTimeout,
        out UIntPtr lpdwResult);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr hWnd);
}
