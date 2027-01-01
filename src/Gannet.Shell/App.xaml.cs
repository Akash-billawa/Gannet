using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Gannet.Core.CommandLine;
using Gannet.Core.Diagnostics.CrashReporting;
using Gannet.Core.Engine;
using Gannet.Core.Networking;
using Gannet.Core.Persistence;
using Gannet.Core.Processes;
using Gannet.Core.Security;
using Gannet.Shell.Services;

namespace Gannet.Shell;

public partial class App : Application
{
    private static Mutex? _instanceMutex;
    private CaptureService? _capture;
    private BrowserStreamServer? _browserStreamServer;
    private ClipboardMonitor? _clipboard;
    private AtomicJsonStore? _atomicStore;
    private CheckpointJournal? _checkpointJournal;
    private RecoveryCoordinator? _recoveryCoordinator;
    private CrashReportingHost? _crashReporting;
    private readonly object _shutdownPersistenceGate = new();
    private bool _shutdownPersistenceStarted;
    private bool _wpfStatePersisted;
    private bool _persistenceReady;
    internal RecoveryReport? StartupRecoveryReport { get; private set; }
    internal static ShellCoreServices? Core { get; private set; }
    internal static string? StartupRecoveryNotice { get; private set; }

    // Scripted runs suppress interactive dialogs by default so existing smoke
    // flows keep their original window surface. The dialog harness opts in.
    internal static bool SmokeMode { get; private set; }
    internal static bool DialogSmoke { get; private set; }
    internal static bool StartupHasDownloadRequest { get; private set; }
    internal static bool BackgroundLaunch { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        if (!ProcessHardening.ApplySafeDllSearchOrder())
        {
            Environment.Exit(2);
            return;
        }
        SafeChildWorkingDirectory.EnsureCurrentDirectoryOutsideInstallRoot();
        // Preload XML assemblies used lazily by DASH/metalink parsing. If a
        // .NET servicing update replaces the shared framework folder while
        // Gannet is running, a first-time lazy load can then fail with
        // FileLoadException. Touching the types here maps them from the
        // startup-resolved framework folder before any download needs them.
        try
        {
            _ = typeof(System.Xml.Linq.XDocument).Assembly;
            _ = typeof(System.Xml.Linq.XElement).Assembly;
        }
        catch
        {
            // Never fail startup for a preload touch.
        }
        // An invalid slash-flag command line is a caller error: record one
        // diagnostic line and exit with code 2. This runs before base.OnStartup
        // (StartupUri window creation), before the single-instance mutex, and
        // before any pipe signal to a running instance, so a malformed CLI can
        // never open the shell or be forwarded as if it were valid.
        var cliArgs = IdmCliArgs.Parse(e.Args);
        if (cliArgs.HasCli && !cliArgs.IsValid)
        {
            var invokesTestMode = false;
            foreach (var a in e.Args)
            {
                if (string.Equals(a, Gannet.Core.Engine.ProfileRoot.TestModeSwitch, StringComparison.Ordinal)) { invokesTestMode = true; break; }
            }
            LogCliError(e.Args, cliArgs.Errors, invokesTestMode);
            try { Console.Error.WriteLine("Gannet refused to start: " + string.Join("; ", cliArgs.Errors)); } catch { }
            // D-028: terminate the process synchronously. Shutdown(2) would
            // return to WPF, which still creates the StartupUri MainWindow and
            // immediately closes it - and MainWindow.OnClosing persists the
            // store and the window placement, writing to the production
            // profile on a refused launch.
            Environment.Exit(2);
            return;
        }
        BackgroundLaunch = e.Args.Any(a =>
            string.Equals(a, Gannet.Core.Engine.StartupRegistrationService.BackgroundSwitch, StringComparison.OrdinalIgnoreCase));
        StartupHasDownloadRequest = cliArgs.HasCli && cliArgs.DownloadUrl is not null;

        // TASK 0.6 (D-017): fail-closed test isolation gate. If the operator
        // requested --test-mode, the isolated profile is validated here, before
        // base.OnStartup, before the single-instance mutex, before ANY store,
        // before ANY engine. Failure means REFUSE TO LAUNCH: no fallback to the
        // production profile, no engine, no window.
        bool testModeRequested = false;
        foreach (var a in e.Args)
        {
            if (string.Equals(a, Gannet.Core.Engine.ProfileRoot.TestModeSwitch, StringComparison.Ordinal)) { testModeRequested = true; break; }
        }
        if (testModeRequested)
        {
            // D-028: a refused test-mode launch must be side-effect-free.
            // No diagnostic file may be created or appended - not in the
            // production profile, not anywhere. The refusal is reported on
            // stderr only (non-persistent) and exits with code 2.
            if (!Gannet.Core.Engine.ProfileRoot.TryEnableFromCommandLine(e.Args, out var isolated, out var isoError))
            {
                var refusal = "Gannet refused to start the test run: " + (isoError ?? "test isolation validation failed");
                try { Console.Error.WriteLine(refusal); } catch { }
                // D-028: terminate synchronously; no window, no writes.
                Environment.Exit(2);
                return;
            }
            // A test harness may have seeded a settings.json pointing elsewhere; a
            // misconfigured test run must never touch a user directory. Validate
            // the seeded default directory against the isolated root.
            try
            {
                var seededDir = System.IO.Path.GetFullPath(AppSettings.Load().DefaultDirectory);
                if (!Gannet.Core.Engine.DestinationGuard.ValidateDestination(seededDir, out var seedError))
                {
                    var refusal = "Gannet refused to start the test run: " + (seedError ?? "seeded DefaultDirectory escapes the isolated profile");
                    try { Console.Error.WriteLine(refusal); } catch { }
                    // D-028: terminate synchronously; no window, no writes.
                    Environment.Exit(2);
                    return;
                }
            }
            catch (Exception ex)
            {
                var refusal = "Gannet refused to start the test run: could not validate seeded settings: " + ex.Message;
                try { Console.Error.WriteLine(refusal); } catch { }
                // D-028: terminate synchronously; no window, no writes.
                Environment.Exit(2);
                return;
            }
        }

        var startupLogPath = Gannet.Core.Engine.ProfileRoot.UnderRoot("startup.log");
        ShellDiagnosticLog.Default.Append(startupLogPath,
            $"[{DateTime.Now}] OnStartup started. Args: {string.Join(" ", e.Args)}{Environment.NewLine}");
        AppDomain.CurrentDomain.UnhandledException += (s, ev) =>
        {
            ShellDiagnosticLog.Default.Append(startupLogPath, $"Unhandled: {ev.ExceptionObject}{Environment.NewLine}");
        };
        DispatcherUnhandledException += (s, ev) =>
        {
            ShellDiagnosticLog.Default.Append(startupLogPath, $"DispatcherUnhandled: {ev.Exception}{Environment.NewLine}");
        };

        var appVersion = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "unavailable";
        SmokeMode = HasSmokeArgs(e.Args);
        DialogSmoke = e.Args.Contains("--smoke-dialogs-report");
#if DEBUG
        if (e.Args.Contains("--smoke-state-preview"))
        {
            DialogSmoke = true;
        }
#endif
        _crashReporting = new CrashReportingHost(
            Gannet.Core.Engine.ProfileRoot.Root,
            appVersion,
            CrashSessionStore.DefaultStartupWindow,
            e.Args,
            SmokeMode);
        _crashReporting.InstallUnhandledHandlers(Dispatcher);

        ShutdownMode = ShutdownMode.OnMainWindowClose;
        // Every window born after this point (main shell, child dialogs,
        // popout harnesses) inherits the same DWM frame treatment, so no
        // dialog ever shows the OS mustard title bar again.
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((sender, _) =>
            {
                if (sender is Window window)
                    ThemeManager.ApplyWindowChrome(window, ThemeManager.CurrentTheme);
            }));
        // App-wide Escape routing for the clipboard suggestion popup: the popup
        // is intentionally non-activating (so it never steals focus), which
        // also means it never receives keyboard input. Reject the offer at the
        // application level without moving focus anywhere.
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.PreviewKeyDownEvent,
            new KeyEventHandler((sender, e) =>
            {
                if (e.Key == Key.Escape && ClipboardCapturePopup.Current is { } suggest)
                {
                    suggest.HandleKey(Key.Escape);
                    e.Handled = true;
                }
            }), true);
        // SmokeMode and DialogSmoke already computed above before CrashReportingHost construction.
        ShellDiagnosticLog.Default.Append(startupLogPath, $"Before AcquireSingleInstance{Environment.NewLine}");
        var single = AcquireSingleInstance(useMessageBox: !HasSmokeArgs(e.Args) && !cliArgs.HasCli, cliArgs);
        ShellDiagnosticLog.Default.Append(startupLogPath, $"After AcquireSingleInstance: {single}{Environment.NewLine}");
        if (!single)
        {
            ShellDiagnosticLog.Default.Append(startupLogPath, $"Calling Shutdown(){Environment.NewLine}");
            Shutdown();
            return;
        }
        StartupRegistration.EnsureUpToDate();
        if (!Gannet.Core.Engine.ProfileRoot.TestModeEnabled)
        {
            try
            {
                var settings = AppSettings.Load();
                var reconciled = StartupRegistration.ReconcileStoredPreference(settings.AutoStartWithWindows);
                if (reconciled is bool value && value != settings.AutoStartWithWindows)
                {
                    var previous = settings.AutoStartWithWindows;
                    settings.AutoStartWithWindows = value;
                    settings.Save();
                    ShellDiagnosticLog.Default.Append(startupLogPath,
                        $"[{DateTime.Now}] Windows startup preference reconciled from the Run entry: AutoStartWithWindows {previous} -> {value}{Environment.NewLine}");
                }
            }
            catch (Exception ex)
            {
                ShellDiagnosticLog.Default.Append(startupLogPath,
                    $"[{DateTime.Now}] Windows startup preference reconciliation failed: {ex.Message}{Environment.NewLine}");
            }
        }
        // Begin the session before recording this launch's own breadcrumbs so
        // an unexpected-exit report only shows what the previous session did.
        _crashReporting.BeginSession(Environment.ProcessId, DateTimeOffset.UtcNow);
        _crashReporting.Breadcrumb("startup", "startup validated");
        _crashReporting.Breadcrumb("startup", "single instance acquired");

        try
        {
            Task.Run(InitializePersistenceAsync).GetAwaiter().GetResult();
            _crashReporting.Breadcrumb("startup", "persistence ready");
        }
        catch (Exception ex)
        {
            LogPersistenceFailure("startup", ex);
            try
            {
                System.Windows.MessageBox.Show(
                    "Gannet could not initialize its protected local stores. The application will now close.",
                    "Gannet", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            }
            catch
            {
            }
            Shutdown(1);
            return;
        }

        // WP-M3a: wire the hardened Core service composition root after the
        // existing persistence/recovery initialization.
        try
        {
            Task.Run(async () =>
            {
                Core = new ShellCoreServices();
#if DEBUG
                // DEBUG ONLY test logger, never in Release.
                if (Environment.GetEnvironmentVariable("GANNET_TEST_POWER_LOGGER") == "1")
                {
                    Core.PowerExecutorOverride = new TestPowerLoggerExecutor();
                }
#endif
                await Core.InitializeAsync(ProfileRoot.Root).ConfigureAwait(false);
            }).GetAwaiter().GetResult();
            StartupRecoveryReport = Core!.RecoveryReport;
            StartupRecoveryNotice = ShellRecoveryBanner.Describe(StartupRecoveryReport);
            _crashReporting.Breadcrumb("startup", "core services ready");
        }
        catch (Exception ex)
        {
            LogPersistenceFailure("core-services-init", ex);
        }

        // Resolve appearance and language only after startup recovery has
        // validated or restored the stores used by the main window.
        var startupSettings = AppSettings.Load();
        Strings.Initialize(startupSettings.UiLanguage);
        ThemeManager.Apply(startupSettings.AppearanceTheme);
        _crashReporting.SetTheme(ThemeManager.CurrentTheme);
        ThemeManager.SetTypography(
            startupSettings.AppearanceFontFamily,
            startupSettings.AppearanceFontSize > 0 ? startupSettings.AppearanceFontSize : 13d);

        string? url = null, target = null, sequence = null, removeMode = null, dropUrl = null, dropFile = null;
        string? queueUrls = null, queueReport = null;
        int queueMax = 1;
        string? schedReport = null, schedDaily = null;
        int schedIdleSec = 0;
        string? qschedReport = null, qschedName = null, qschedUrls = null, qschedDir = null;
        var qschedRetrySec = 30;
        var qschedMax = 0;
        string? batchTemplate = null, importFile = null;
        var batchFrom = 1;
        var batchTo = 5;
        var batchPad = 0;
        string? tableReport = null, tableSort = null, tableToggleCol = null, tableOrder = null,
            tableRedownload = null, tablePropDesc = null, tableSetWidth = null, tableAutoFit = null, tableResize = null;
        string? trayReport = null, uiModeReport = null, dropTargetReport = null, dropTargetUrl = null;
        bool trayCloseWindow = false;
        string? queuesReport = null, queuesName = null;
        string? searchReport = null, searchText = null;
        string? appearanceReport = null, appearanceFont = null, appearanceTheme = null;
        string? settingsReport = null;
        string? browserIntegrationReport = null;
        string? clipboardPopupReport = null;
        string? grabberThumbsReport = null;
        string? localizationReport = null;
        bool? smokeAutoStart = null, smokeClipboard = null;
        bool? smokeShowStart = null, smokeQueueOnly = null;
        string? smokeCaptureTypes = null, smokeExcludedSites = null, smokeExcludedAddresses = null;
        int? smokeMediaMin = null;
        bool? smokeMediaTs = null;
        // Options > Connection + Proxy/Socks + Save To evidence (FF-0013).
        string? smokeQuotaWindow = null, smokeConnectionProfile = null;
        bool? smokeUseSystemProxy = null, smokeCategoryDirMemory = null;
        string? smokeForceCaptureKey = null, smokePreventCaptureKey = null, smokeTempDir = null;
        // TASK 0.87 (F6) TEST-MODE-ONLY real-engine evidence trigger. Inert unless
        // --test-mode (isolated disposable profile) AND --smoke-piece-report are both present.
        string? smokePieceReport = null, smokePieceMode = null;
        bool smokePiecePrivate = false, smokePieceSecond = false, smokePieceEngineDown = false;
        // TASK 0.88 (F2) TEST-MODE-ONLY swarm-recovery real-engine trigger. Inert
        // unless --test-mode (isolated disposable profile) AND --smoke-swarm-report
        // are both present.
        string? smokeSwarmReport = null, smokeSwarmScenario = null;
        bool smokeSwarmEngineDown = false;
        // TASK 0.89 (F23) TEST-MODE-ONLY VPN-guard real-engine trigger. Inert
        // unless --test-mode (isolated disposable profile) AND --smoke-vpn-report
        // are both present.
        string? smokeVpnReport = null, smokeVpnScenario = null;
        // TASK 0.90 (F24) TEST-MODE-ONLY scanner real-engine trigger. Inert
        // unless --test-mode (isolated disposable profile) AND --smoke-scanner-report
        // are both present.
        string? smokeScannerReport = null, smokeScannerScenario = null,
            smokeScannerExe = null, smokeScannerQuarantine = null;
        // TASK 0.91 (F13) TEST-MODE-ONLY variant-picker real-engine trigger. Inert
        // unless --test-mode (isolated disposable profile, fail-closed validated)
        // AND --smoke-picker-report are both present.
        string? smokePickerReport = null, smokePickerKind = null,
            smokePickerDashUrl = null, smokePickerHlsUrl = null,
            smokePickerAudioId = null, smokePickerTextId = null, smokePickerDashAudioId = null;
        // TASK 0.92 (F14) TEST-MODE-ONLY direct-audio real-engine trigger. Inert
        // unless --test-mode (isolated disposable profile, fail-closed validated)
        // AND --smoke-audio-report are both present.
        string? smokeAudioReport = null, smokeAudioUrl = null,
            smokeAudioFormat = null, smokeAudioKind = null;
        // TASK 0.93 (F15) TEST-MODE-ONLY one-shot HLS snapshot DVR trigger. Inert
        // unless --test-mode (isolated disposable profile, fail-closed validated)
        // AND --smoke-dvr-report are both present.
        string? smokeDvrReport = null, smokeDvrUrl = null,
            smokeDvrVariant = null, smokeDvrStop = null, smokeDvrStopReason = null;
        // TASK 0.94 (F22) TEST-MODE-ONLY Site Grabber UI real-engine trigger.
        // --smoke-grabber-report is shared with the legacy grabber smoke; the
        // new F22 path is selected by the presence of --smoke-grabber-url and is
        // inert unless --test-mode AND ProfileRoot.TestModeEnabled both hold.
        string? smokeGrabberUiUrl = null;
        int smokeGrabberUiDepth = 3, smokeGrabberUiBreadth = 100;
        bool smokeGrabberUiUserStop = false; // TEST-MODE-ONLY DP-11 user-stop scenario
        bool smokeGrabberUiViaEdge = false;  // TEST-MODE-ONLY DP-07 static-edge dispatch scenario
        // TASK 0.95 (F17) TEST-MODE-ONLY responsive-toolbar trigger. Inert unless
        // --test-mode AND --smoke-toolbar-report are both present and
        // ProfileRoot.TestModeEnabled holds. Normal launches never reach it.
        string? smokeToolbarReport = null, smokeToolbarDensity = null;
        double smokeToolbarWidth = 0;
        // TASK 0.96 (F26) TEST-MODE-ONLY speed-graph trigger. Inert unless
        // --test-mode AND --smoke-speedgraph-report are both present and
        // ProfileRoot.TestModeEnabled holds. Normal launches never reach it.
        string? smokeSpeedGraphReport = null, smokeSpeedGraphDisplay = null;
        double? smokeSpeedGraphSample = null;
        // TASK 0.97 (F27) TEST-MODE-ONLY in-app toast preference trigger. Inert
        // unless --test-mode AND --smoke-toast-report are both present and
        // ProfileRoot.TestModeEnabled holds. Normal launches never reach it.
        string? smokeToastReport = null, smokeToastEvent = null, smokeToastToggle = null;
        // TASK 0.98 (F28) TEST-MODE-ONLY final-soak trigger. Inert unless
        // --test-mode (isolated disposable profile, fail-closed validated above)
        // AND --smoke-soak-report are both present AND ProfileRoot.TestModeEnabled
        // holds. Normal launches never reach this branch; no polling is added.
        string? smokeSoakReport = null;
        string? smokeNativeToastReport = null;
        bool smokeNativeToastPanel = false;
        string? smokeToastActionReport = null;
        string? smokeToastLiveReport = null;
        string? smokeToastLiveAction = null;
        int smokeSoakWorkload = 200;
        double smokeSoakDurationMin = 0.05;
        string? captureReport = null, captureUrl = null, captureDir = null;
        string? filterReport = null, filterUrls = null;
        string? dupReport = null, dupPolicy = null;
        string? addReport = null, addUrl = null, addMode = null, addQueue = null;
        string? delReport = null, delUrl = null, delMode = null;
        string? exportReport = null, exportPath = null, exportUrl = null;
        string? finishReport = null, finishUrl = null, finishProof = null;
        string? restoreSoundReport = null;
        string? restoreStatesReport = null;
        string? failureSoundReport = null, failureSoundUrl = null;
        string? eventSoundReport = null, eventSoundUrl = null, eventSoundDir = null;
        int? eventSoundConns = null;
        string? eagerReport = null, eagerUrl = null, eagerMode = null, eagerMoveDir = null;
        var eagerHoldMs = 0;
        string? connReport = null, connUrl = null;
        string? dialogsReport = null, dialogsUrl = null, dialogsDir = null;
        string? zipReport = null, zipUrl = null;
        string? torrentReport = null, torrentUrl = null;
        string? torrentRowReport = null, torrentRowDir = null;
        string? updateReport = null, updateFeed = null;
        var updateNoFeed = false;
        string? autoUpdateReport = null, autoUpdateFeed = null;
        var autoUpdateEnabled = true;
        string? mediaReport = null, mediaVideo = null, mediaAudio = null, mediaReferrer = null, mediaBad = null;
        string? hlsReport = null, hlsUrl = null, hlsReferrer = null, hlsDrm = null, hlsDir = null, hlsRestoreReport = null;
        string? streamReport = null, streamUrl = null, streamDir = null, streamMode = null;
        string? dashReport = null, dashUrl = null, dashReferrer = null, dashVideo = null, dashAudio = null, dashDrm = null, dashDir = null;
        string? dashText = null;
        string? dashRestoreReport = null;
        var appearanceSize = 0.0;
        int? conns = null;
        var resumeAll = false;
        var useInfoDialog = false;
        var dragOutProbe = false;
        var registerProbe = false;
        string? smokeAuthUser = null, smokeAuthPass = null;
        bool? smokeSaveLogin = null;
        string? catReport = null;
        string? grabberReport = null, grabberDir = null;
        string? quotaRollReport = null, quotaRollQueue = null;
        string? grabberFtpReport = null, grabberFtpUrl = null, grabberFtpOutDir = null,
            grabberFtpServerLog = null;
        string? resumeGuardReport = null, resumeGuardDir = null, resumeGuardSource = null;
        string? smokeUrlHistoryFile = null;
        string? mainShotReport = null, mainShotPath = null;
#if DEBUG
        string? previewState = null, previewPng = null;
        int previewDpi = 96;
        bool previewExpanded = false;
        bool previewHold = false;
#endif
        for (var i = 0; i < e.Args.Length; i++)
        {
            switch (e.Args[i])
            {
                case "--smoke-url" when i + 1 < e.Args.Length: url = e.Args[++i]; break;
                case "--smoke-url-history-file" when i + 1 < e.Args.Length: smokeUrlHistoryFile = e.Args[++i]; break;
                case "--smoke-dir" when i + 1 < e.Args.Length: target = e.Args[++i]; break;
                case "--smoke-conns" when i + 1 < e.Args.Length && int.TryParse(e.Args[i + 1], out var c): conns = c; i++; break;
                case "--smoke-sequence" when i + 1 < e.Args.Length: sequence = e.Args[++i]; break;
                case "--smoke-remove" when i + 1 < e.Args.Length: removeMode = e.Args[++i]; break;
                case "--smoke-drop" when i + 1 < e.Args.Length: dropUrl = e.Args[++i]; break;
                case "--smoke-drop-file" when i + 1 < e.Args.Length: dropFile = e.Args[++i]; break;
                case "--smoke-dragout": dragOutProbe = true; break;
                case "--smoke-queue" when i + 1 < e.Args.Length: queueUrls = e.Args[++i]; break;
                case "--smoke-queue-report" when i + 1 < e.Args.Length: queueReport = e.Args[++i]; break;
                case "--smoke-queue-max" when i + 1 < e.Args.Length && int.TryParse(e.Args[i + 1], out var qm): queueMax = qm; i++; break;
                case "--smoke-schedule" when i + 1 < e.Args.Length: schedReport = e.Args[++i]; break;
                case "--smoke-schedule-idle-sec" when i + 1 < e.Args.Length && int.TryParse(e.Args[i + 1], out var si): schedIdleSec = si; i++; break;
                case "--smoke-schedule-daily" when i + 1 < e.Args.Length: schedDaily = e.Args[++i]; break;
                case "--smoke-qschedule" when i + 1 < e.Args.Length: qschedReport = e.Args[++i]; break;
                case "--smoke-qschedule-name" when i + 1 < e.Args.Length: qschedName = e.Args[++i]; break;
                case "--smoke-qschedule-urls" when i + 1 < e.Args.Length: qschedUrls = e.Args[++i]; break;
                case "--smoke-qschedule-dir" when i + 1 < e.Args.Length: qschedDir = e.Args[++i]; break;
                case "--smoke-qschedule-retry-sec" when i + 1 < e.Args.Length && int.TryParse(e.Args[i + 1], out var qsr): qschedRetrySec = qsr; i++; break;
                case "--smoke-qschedule-max" when i + 1 < e.Args.Length && int.TryParse(e.Args[i + 1], out var qsm): qschedMax = qsm; i++; break;
                case "--smoke-batch-template" when i + 1 < e.Args.Length: batchTemplate = e.Args[++i]; break;
                case "--smoke-batch-template-from" when i + 1 < e.Args.Length && int.TryParse(e.Args[i + 1], out var bf): batchFrom = bf; i++; break;
                case "--smoke-batch-template-to" when i + 1 < e.Args.Length && int.TryParse(e.Args[i + 1], out var bt): batchTo = bt; i++; break;
                case "--smoke-batch-pad" when i + 1 < e.Args.Length && int.TryParse(e.Args[i + 1], out var bp): batchPad = bp; i++; break;
                case "--smoke-import-file" when i + 1 < e.Args.Length: importFile = e.Args[++i]; break;
                case "--smoke-table-report" when i + 1 < e.Args.Length: tableReport = e.Args[++i]; break;
                case "--smoke-table-sort" when i + 1 < e.Args.Length: tableSort = e.Args[++i]; break;
                case "--smoke-table-toggle-col" when i + 1 < e.Args.Length: tableToggleCol = e.Args[++i]; break;
                case "--smoke-table-colorder" when i + 1 < e.Args.Length: tableOrder = e.Args[++i]; break;
                case "--smoke-redownload" when i + 1 < e.Args.Length: tableRedownload = e.Args[++i]; break;
                case "--smoke-prop-desc" when i + 1 < e.Args.Length: tablePropDesc = e.Args[++i]; break;
                case "--smoke-table-setwidth" when i + 1 < e.Args.Length: tableSetWidth = e.Args[++i]; break;
                case "--smoke-table-autofit" when i + 1 < e.Args.Length: tableAutoFit = e.Args[++i]; break;
                case "--smoke-table-resize" when i + 1 < e.Args.Length: tableResize = e.Args[++i]; break;
                case "--smoke-tray" when i + 1 < e.Args.Length: trayReport = e.Args[++i]; break;
                case "--smoke-tray-close": trayCloseWindow = true; break;
                case "--smoke-drop-target" when i + 1 < e.Args.Length: dropTargetReport = e.Args[++i]; break;
                case "--smoke-drop-target-url" when i + 1 < e.Args.Length: dropTargetUrl = e.Args[++i]; break;
                case "--smoke-queues-report" when i + 1 < e.Args.Length: queuesReport = e.Args[++i]; break;
                case "--smoke-queues-name" when i + 1 < e.Args.Length: queuesName = e.Args[++i]; break;
                case "--smoke-search-report" when i + 1 < e.Args.Length: searchReport = e.Args[++i]; break;
                case "--smoke-search-text" when i + 1 < e.Args.Length: searchText = e.Args[++i]; break;
                case "--smoke-appearance-report" when i + 1 < e.Args.Length: appearanceReport = e.Args[++i]; break;
                case "--smoke-appearance-font" when i + 1 < e.Args.Length: appearanceFont = e.Args[++i]; break;
                case "--smoke-appearance-size" when i + 1 < e.Args.Length && double.TryParse(e.Args[i + 1], out var asz): appearanceSize = asz; i++; break;
                case "--smoke-appearance-theme" when i + 1 < e.Args.Length: appearanceTheme = e.Args[++i]; break;
                case "--smoke-settings-report" when i + 1 < e.Args.Length: settingsReport = e.Args[++i]; break;
                case "--smoke-browser-integration" when i + 1 < e.Args.Length: browserIntegrationReport = e.Args[++i]; break;
                case "--smoke-clipboard-popup" when i + 1 < e.Args.Length: clipboardPopupReport = e.Args[++i]; break;
                case "--smoke-grabber-thumbs" when i + 1 < e.Args.Length: grabberThumbsReport = e.Args[++i]; break;
                case "--smoke-localization" when i + 1 < e.Args.Length: localizationReport = e.Args[++i]; break;
                case "--smoke-settings-autostart" when i + 1 < e.Args.Length && bool.TryParse(e.Args[i + 1], out var sas):
                    smokeAutoStart = sas; i++; break;
                case "--smoke-settings-clipboard" when i + 1 < e.Args.Length && bool.TryParse(e.Args[i + 1], out var scb):
                    smokeClipboard = scb; i++; break;
                case "--smoke-settings-show-start" when i + 1 < e.Args.Length && bool.TryParse(e.Args[i + 1], out var sss):
                    smokeShowStart = sss; i++; break;
                case "--smoke-settings-queue-only" when i + 1 < e.Args.Length && bool.TryParse(e.Args[i + 1], out var sqo):
                    smokeQueueOnly = sqo; i++; break;
                case "--smoke-settings-capture-types" when i + 1 < e.Args.Length: smokeCaptureTypes = e.Args[++i]; break;
                case "--smoke-settings-excluded-sites" when i + 1 < e.Args.Length: smokeExcludedSites = e.Args[++i]; break;
                case "--smoke-settings-excluded-addresses" when i + 1 < e.Args.Length: smokeExcludedAddresses = e.Args[++i]; break;
                case "--smoke-settings-media-min" when i + 1 < e.Args.Length && int.TryParse(e.Args[i + 1], out var smm):
                    smokeMediaMin = smm; i++; break;
                case "--smoke-settings-media-ts" when i + 1 < e.Args.Length && bool.TryParse(e.Args[i + 1], out var smt):
                    smokeMediaTs = smt; i++; break;
                case "--smoke-settings-quota-window" when i + 1 < e.Args.Length: smokeQuotaWindow = e.Args[++i]; break;
                case "--smoke-settings-connection-profile" when i + 1 < e.Args.Length: smokeConnectionProfile = e.Args[++i]; break;
                case "--smoke-settings-use-system-proxy" when i + 1 < e.Args.Length && bool.TryParse(e.Args[i + 1], out var ssp):
                    smokeUseSystemProxy = ssp; i++; break;
                case "--smoke-settings-category-dir-memory" when i + 1 < e.Args.Length && bool.TryParse(e.Args[i + 1], out var sdm):
                    smokeCategoryDirMemory = sdm; i++; break;
                case "--smoke-settings-force-key" when i + 1 < e.Args.Length: smokeForceCaptureKey = e.Args[++i]; break;
                case "--smoke-settings-prevent-key" when i + 1 < e.Args.Length: smokePreventCaptureKey = e.Args[++i]; break;
                case "--smoke-settings-temp-dir" when i + 1 < e.Args.Length: smokeTempDir = e.Args[++i]; break;
                case "--smoke-filter-report" when i + 1 < e.Args.Length: filterReport = e.Args[++i]; break;
                case "--smoke-filter-urls" when i + 1 < e.Args.Length: filterUrls = e.Args[++i]; break;
                case "--smoke-capture-report" when i + 1 < e.Args.Length: captureReport = e.Args[++i]; break;
                case "--smoke-capture-url" when i + 1 < e.Args.Length: captureUrl = e.Args[++i]; break;
                case "--smoke-capture-dir" when i + 1 < e.Args.Length: captureDir = e.Args[++i]; break;
                case "--smoke-dup-report" when i + 1 < e.Args.Length: dupReport = e.Args[++i]; break;
                case "--smoke-dup-policy" when i + 1 < e.Args.Length: dupPolicy = e.Args[++i]; break;
                case "--smoke-add-report" when i + 1 < e.Args.Length: addReport = e.Args[++i]; break;
                case "--smoke-add-url" when i + 1 < e.Args.Length: addUrl = e.Args[++i]; break;
                case "--smoke-add-mode" when i + 1 < e.Args.Length: addMode = e.Args[++i]; break;
                case "--smoke-add-queue" when i + 1 < e.Args.Length: addQueue = e.Args[++i]; break;
                case "--smoke-del-report" when i + 1 < e.Args.Length: delReport = e.Args[++i]; break;
                case "--smoke-del-url" when i + 1 < e.Args.Length: delUrl = e.Args[++i]; break;
                case "--smoke-del-mode" when i + 1 < e.Args.Length: delMode = e.Args[++i]; break;
                case "--smoke-export-report" when i + 1 < e.Args.Length: exportReport = e.Args[++i]; break;
                case "--smoke-export-path" when i + 1 < e.Args.Length: exportPath = e.Args[++i]; break;
                case "--smoke-export-url" when i + 1 < e.Args.Length: exportUrl = e.Args[++i]; break;
                case "--smoke-finishers-report" when i + 1 < e.Args.Length: finishReport = e.Args[++i]; break;
                case "--smoke-finishers-url" when i + 1 < e.Args.Length: finishUrl = e.Args[++i]; break;
                case "--smoke-finishers-proof" when i + 1 < e.Args.Length: finishProof = e.Args[++i]; break;
                case "--smoke-restore-sound-report" when i + 1 < e.Args.Length: restoreSoundReport = e.Args[++i]; break;
                case "--smoke-restore-states-report" when i + 1 < e.Args.Length: restoreStatesReport = e.Args[++i]; break;
                case "--smoke-failure-sound-report" when i + 1 < e.Args.Length: failureSoundReport = e.Args[++i]; break;
                case "--smoke-failure-sound-url" when i + 1 < e.Args.Length: failureSoundUrl = e.Args[++i]; break;
                case "--smoke-event-sound-report" when i + 1 < e.Args.Length: eventSoundReport = e.Args[++i]; break;
                case "--smoke-event-sound-url" when i + 1 < e.Args.Length: eventSoundUrl = e.Args[++i]; break;
                case "--smoke-event-sound-dir" when i + 1 < e.Args.Length: eventSoundDir = e.Args[++i]; break;
                case "--smoke-event-sound-conns" when i + 1 < e.Args.Length && int.TryParse(e.Args[i + 1], out var esc):
                    eventSoundConns = esc; i++; break;
                case "--smoke-eager-report" when i + 1 < e.Args.Length: eagerReport = e.Args[++i]; break;
                case "--smoke-eager-url" when i + 1 < e.Args.Length: eagerUrl = e.Args[++i]; break;
                case "--smoke-eager-hold-ms" when i + 1 < e.Args.Length:
                    _ = int.TryParse(e.Args[++i], out eagerHoldMs); break;
                case "--smoke-eager-mode" when i + 1 < e.Args.Length: eagerMode = e.Args[++i]; break;
                case "--smoke-eager-move-dir" when i + 1 < e.Args.Length: eagerMoveDir = e.Args[++i]; break;
                case "--smoke-conn-report" when i + 1 < e.Args.Length: connReport = e.Args[++i]; break;
                case "--smoke-conn-url" when i + 1 < e.Args.Length: connUrl = e.Args[++i]; break;
                case "--smoke-dialogs-report" when i + 1 < e.Args.Length: dialogsReport = e.Args[++i]; break;
                case "--smoke-ui-mode-report" when i + 1 < e.Args.Length: uiModeReport = e.Args[++i]; break;
                case "--smoke-dialogs-url" when i + 1 < e.Args.Length: dialogsUrl = e.Args[++i]; break;
                case "--smoke-dialogs-dir" when i + 1 < e.Args.Length: dialogsDir = e.Args[++i]; break;
                case "--smoke-zip-report" when i + 1 < e.Args.Length: zipReport = e.Args[++i]; break;
                case "--smoke-zip-url" when i + 1 < e.Args.Length: zipUrl = e.Args[++i]; break;
                case "--smoke-torrent-report" when i + 1 < e.Args.Length: torrentReport = e.Args[++i]; break;
                case "--smoke-torrent-url" when i + 1 < e.Args.Length: torrentUrl = e.Args[++i]; break;
                case "--smoke-torrent-row-report" when i + 1 < e.Args.Length: torrentRowReport = e.Args[++i]; break;
                case "--smoke-torrent-row-dir" when i + 1 < e.Args.Length: torrentRowDir = e.Args[++i]; break;
                case "--smoke-update-report" when i + 1 < e.Args.Length: updateReport = e.Args[++i]; break;
                case "--smoke-update-feed" when i + 1 < e.Args.Length: updateFeed = e.Args[++i]; break;
                // Valueless on purpose: an empty -feed string cannot survive the
                // process-argument boundary, so "unconfigured" gets its own flag.
                case "--smoke-update-no-feed": updateNoFeed = true; break;
                case "--smoke-auto-update-report" when i + 1 < e.Args.Length: autoUpdateReport = e.Args[++i]; break;
                case "--smoke-auto-update-feed" when i + 1 < e.Args.Length: autoUpdateFeed = e.Args[++i]; break;
                case "--smoke-auto-update-off": autoUpdateEnabled = false; break;
                case "--smoke-media-report" when i + 1 < e.Args.Length: mediaReport = e.Args[++i]; break;
                case "--smoke-media-video" when i + 1 < e.Args.Length: mediaVideo = e.Args[++i]; break;
                case "--smoke-media-audio" when i + 1 < e.Args.Length: mediaAudio = e.Args[++i]; break;
                case "--smoke-media-referrer" when i + 1 < e.Args.Length: mediaReferrer = e.Args[++i]; break;
                case "--smoke-media-bad" when i + 1 < e.Args.Length: mediaBad = e.Args[++i]; break;
                case "--smoke-hls-report" when i + 1 < e.Args.Length: hlsReport = e.Args[++i]; break;
                case "--smoke-hls-url" when i + 1 < e.Args.Length: hlsUrl = e.Args[++i]; break;
                case "--smoke-hls-referrer" when i + 1 < e.Args.Length: hlsReferrer = e.Args[++i]; break;
                case "--smoke-hls-drm" when i + 1 < e.Args.Length: hlsDrm = e.Args[++i]; break;
                case "--smoke-hls-dir" when i + 1 < e.Args.Length: hlsDir = e.Args[++i]; break;
                case "--smoke-hls-restore-report" when i + 1 < e.Args.Length: hlsRestoreReport = e.Args[++i]; break;
                case "--smoke-stream-report" when i + 1 < e.Args.Length: streamReport = e.Args[++i]; break;
                case "--smoke-stream-url" when i + 1 < e.Args.Length: streamUrl = e.Args[++i]; break;
                case "--smoke-stream-dir" when i + 1 < e.Args.Length: streamDir = e.Args[++i]; break;
                case "--smoke-stream-mode" when i + 1 < e.Args.Length: streamMode = e.Args[++i]; break;
                case "--smoke-dash-report" when i + 1 < e.Args.Length: dashReport = e.Args[++i]; break;
                case "--smoke-dash-url" when i + 1 < e.Args.Length: dashUrl = e.Args[++i]; break;
                case "--smoke-dash-referrer" when i + 1 < e.Args.Length: dashReferrer = e.Args[++i]; break;
                case "--smoke-dash-video" when i + 1 < e.Args.Length: dashVideo = e.Args[++i]; break;
                case "--smoke-dash-audio" when i + 1 < e.Args.Length: dashAudio = e.Args[++i]; break;
                case "--smoke-dash-drm" when i + 1 < e.Args.Length: dashDrm = e.Args[++i]; break;
                case "--smoke-dash-dir" when i + 1 < e.Args.Length: dashDir = e.Args[++i]; break;
                case "--smoke-dash-text" when i + 1 < e.Args.Length: dashText = e.Args[++i]; break;
                case "--smoke-dash-restore-report" when i + 1 < e.Args.Length: dashRestoreReport = e.Args[++i]; break;
                case "--smoke-register": registerProbe = true; break;
                case "--smoke-info": useInfoDialog = true; break;
                // TASK 0.87 (F6) TEST-MODE-ONLY piece-priority real-engine trigger.
                case "--smoke-piece-report" when i + 1 < e.Args.Length: smokePieceReport = e.Args[++i]; break;
                case "--smoke-piece-mode" when i + 1 < e.Args.Length: smokePieceMode = e.Args[++i]; break;
                case "--smoke-piece-private": smokePiecePrivate = true; break;
                case "--smoke-piece-second": smokePieceSecond = true; break;
                case "--smoke-piece-engine-down": smokePieceEngineDown = true; break;
                // TASK 0.88 (F2) TEST-MODE-ONLY swarm-recovery real-engine trigger.
                case "--smoke-swarm-report" when i + 1 < e.Args.Length: smokeSwarmReport = e.Args[++i]; break;
                case "--smoke-swarm-scenario" when i + 1 < e.Args.Length: smokeSwarmScenario = e.Args[++i]; break;
                case "--smoke-swarm-engine-down": smokeSwarmEngineDown = true; break;
                // TASK 0.89 (F23) TEST-MODE-ONLY VPN-guard real-engine trigger.
                case "--smoke-vpn-report" when i + 1 < e.Args.Length: smokeVpnReport = e.Args[++i]; break;
                case "--smoke-vpn-scenario" when i + 1 < e.Args.Length: smokeVpnScenario = e.Args[++i]; break;
                // TASK 0.90 (F24) TEST-MODE-ONLY scanner real-engine trigger.
                case "--smoke-scanner-report" when i + 1 < e.Args.Length: smokeScannerReport = e.Args[++i]; break;
                case "--smoke-scanner-scenario" when i + 1 < e.Args.Length: smokeScannerScenario = e.Args[++i]; break;
                case "--smoke-scanner-exe" when i + 1 < e.Args.Length: smokeScannerExe = e.Args[++i]; break;
                case "--smoke-scanner-quarantine" when i + 1 < e.Args.Length: smokeScannerQuarantine = e.Args[++i]; break;
                case "--smoke-picker-report" when i + 1 < e.Args.Length: smokePickerReport = e.Args[++i]; break;
                case "--smoke-picker-kind" when i + 1 < e.Args.Length: smokePickerKind = e.Args[++i]; break;
                case "--smoke-picker-dash-url" when i + 1 < e.Args.Length: smokePickerDashUrl = e.Args[++i]; break;
                case "--smoke-picker-hls-url" when i + 1 < e.Args.Length: smokePickerHlsUrl = e.Args[++i]; break;
                case "--smoke-picker-audio-id" when i + 1 < e.Args.Length: smokePickerAudioId = e.Args[++i]; break;
                case "--smoke-picker-text-id" when i + 1 < e.Args.Length: smokePickerTextId = e.Args[++i]; break;
                case "--smoke-picker-dash-audio-id" when i + 1 < e.Args.Length: smokePickerDashAudioId = e.Args[++i]; break;
                // TASK 0.92 (F14) TEST-MODE-ONLY direct-audio real-engine trigger.
                case "--smoke-audio-report" when i + 1 < e.Args.Length: smokeAudioReport = e.Args[++i]; break;
                case "--smoke-audio-url" when i + 1 < e.Args.Length: smokeAudioUrl = e.Args[++i]; break;
                case "--smoke-audio-format" when i + 1 < e.Args.Length: smokeAudioFormat = e.Args[++i]; break;
                case "--smoke-audio-kind" when i + 1 < e.Args.Length: smokeAudioKind = e.Args[++i]; break;
                // TASK 0.93 (F15) TEST-MODE-ONLY one-shot DVR snapshot trigger.
                case "--smoke-dvr-report" when i + 1 < e.Args.Length: smokeDvrReport = e.Args[++i]; break;
                case "--smoke-dvr-url" when i + 1 < e.Args.Length: smokeDvrUrl = e.Args[++i]; break;
                case "--smoke-dvr-variant" when i + 1 < e.Args.Length: smokeDvrVariant = e.Args[++i]; break;
                case "--smoke-dvr-stop" when i + 1 < e.Args.Length: smokeDvrStop = e.Args[++i]; break;
                // TEST-MODE-ONLY (TASK 0.93 REAL-ENGINE): select the change-only
                // stop reason exercised by the smoke hook: user_stop (default,
                // unchanged) or snapshot_exhausted (finite-list exhaustion).
                case "--smoke-dvr-stop-reason" when i + 1 < e.Args.Length: smokeDvrStopReason = e.Args[++i]; break;
                case "--smoke-resume": resumeAll = true; break;
                case "--smoke-auth" when i + 1 < e.Args.Length:
                    smokeAuthUser = e.Args[++i];
                    if (i + 1 < e.Args.Length && !e.Args[i + 1].StartsWith("--")) smokeAuthPass = e.Args[++i];
                    break;
                case "--smoke-save-login": smokeSaveLogin = true; break;
                case "--smoke-cat-report" when i + 1 < e.Args.Length: catReport = e.Args[++i]; break;
                case "--smoke-grabber-report" when i + 1 < e.Args.Length: grabberReport = e.Args[++i]; break;
                case "--smoke-grabber-dir" when i + 1 < e.Args.Length: grabberDir = e.Args[++i]; break;
                // TASK 0.94 (F22) TEST-MODE-ONLY trigger parameters.
                case "--smoke-grabber-url" when i + 1 < e.Args.Length: smokeGrabberUiUrl = e.Args[++i]; break;
                case "--smoke-grabber-depth" when i + 1 < e.Args.Length && int.TryParse(e.Args[i + 1], out var sgd):
                    smokeGrabberUiDepth = sgd; i++; break;
                case "--smoke-grabber-breadth" when i + 1 < e.Args.Length && int.TryParse(e.Args[i + 1], out var sgb):
                    smokeGrabberUiBreadth = sgb; i++; break;
                case "--smoke-grabber-user-stop": smokeGrabberUiUserStop = true; break; // TEST-MODE-ONLY
                case "--smoke-grabber-via-edge": smokeGrabberUiViaEdge = true; break; // TEST-MODE-ONLY
                // TASK 0.95 (F17) TEST-MODE-ONLY responsive-toolbar trigger.
                case "--smoke-toolbar-report" when i + 1 < e.Args.Length: smokeToolbarReport = e.Args[++i]; break;
                case "--smoke-toolbar-width" when i + 1 < e.Args.Length
                    && double.TryParse(e.Args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out var stw):
                    smokeToolbarWidth = stw; i++; break;
                case "--smoke-toolbar-density" when i + 1 < e.Args.Length: smokeToolbarDensity = e.Args[++i]; break;
                // TASK 0.96 (F26) TEST-MODE-ONLY speed-graph trigger parameters.
                case "--smoke-speedgraph-report" when i + 1 < e.Args.Length: smokeSpeedGraphReport = e.Args[++i]; break;
                case "--smoke-speedgraph-sample" when i + 1 < e.Args.Length
                    && double.TryParse(e.Args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out var ssg):
                    smokeSpeedGraphSample = ssg; i++; break;
                case "--smoke-speedgraph-display" when i + 1 < e.Args.Length: smokeSpeedGraphDisplay = e.Args[++i]; break;
                // TASK 0.97 (F27) TEST-MODE-ONLY in-app toast preference switches.
                case "--smoke-toast-report" when i + 1 < e.Args.Length: smokeToastReport = e.Args[++i]; break;
                case "--smoke-toast-event" when i + 1 < e.Args.Length: smokeToastEvent = e.Args[++i]; break;
                case "--smoke-toast-toggle" when i + 1 < e.Args.Length: smokeToastToggle = e.Args[++i]; break;
                // TASK 0.98 (F28) TEST-MODE-ONLY final-soak trigger parameters.
                case "--smoke-soak-report" when i + 1 < e.Args.Length: smokeSoakReport = e.Args[++i]; break;
                // TASK 0.99 (F29) TEST-MODE-ONLY native-toast trigger.
                case "--smoke-native-toast-report" when i + 1 < e.Args.Length: smokeNativeToastReport = e.Args[++i]; break;
                case "--smoke-native-toast-panel": smokeNativeToastPanel = true; break;
                case "--smoke-toast-action-report" when i + 1 < e.Args.Length: smokeToastActionReport = e.Args[++i]; break;
                case "--smoke-toast-live-report" when i + 1 < e.Args.Length: smokeToastLiveReport = e.Args[++i]; break;
                case "--smoke-toast-live-action" when i + 1 < e.Args.Length: smokeToastLiveAction = e.Args[++i]; break;
                case "--smoke-soak-workload" when i + 1 < e.Args.Length && int.TryParse(e.Args[i + 1], out var ssw):
                    smokeSoakWorkload = ssw; i++; break;
                case "--smoke-soak-duration-min" when i + 1 < e.Args.Length
                    && double.TryParse(e.Args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out var ssd):
                    smokeSoakDurationMin = ssd; i++; break;
                case "--smoke-quota-roll-report" when i + 1 < e.Args.Length: quotaRollReport = e.Args[++i]; break;
                case "--smoke-quota-roll-queue" when i + 1 < e.Args.Length: quotaRollQueue = e.Args[++i]; break;
                case "--smoke-grabber-ftp-report" when i + 1 < e.Args.Length: grabberFtpReport = e.Args[++i]; break;
                case "--smoke-grabber-ftp-url" when i + 1 < e.Args.Length: grabberFtpUrl = e.Args[++i]; break;
                case "--smoke-grabber-ftp-dir" when i + 1 < e.Args.Length: grabberFtpOutDir = e.Args[++i]; break;
                case "--smoke-grabber-ftp-log" when i + 1 < e.Args.Length: grabberFtpServerLog = e.Args[++i]; break;
                case "--smoke-resume-guard-report" when i + 1 < e.Args.Length: resumeGuardReport = e.Args[++i]; break;
                case "--smoke-resume-guard-dir" when i + 1 < e.Args.Length: resumeGuardDir = e.Args[++i]; break;
                case "--smoke-resume-guard-source" when i + 1 < e.Args.Length: resumeGuardSource = e.Args[++i]; break;
                case "--smoke-main-shot-report" when i + 1 < e.Args.Length: mainShotReport = e.Args[++i]; break;
                case "--smoke-main-shot" when i + 1 < e.Args.Length: mainShotPath = e.Args[++i]; break;
#if DEBUG
                case "--smoke-state-preview" when i + 4 < e.Args.Length:
                    previewState = e.Args[++i];
                    if (!int.TryParse(e.Args[++i], NumberStyles.Integer, CultureInfo.InvariantCulture, out previewDpi) || previewDpi <= 0)
                    {
                        previewDpi = 96;
                    }
                    previewPng = e.Args[++i];
                    previewExpanded = e.Args[++i] == "1";
                    break;
                case "--smoke-state-preview-hold":
                    previewHold = true;
                    break;
#endif
            }
        }
        string? crashTestKind = null;
        int? crashFreezeSecondsOverride = null;
        for (var i = 0; i < e.Args.Length; i++)
        {
            if (string.Equals(e.Args[i], "--crash-test", StringComparison.Ordinal) && i + 1 < e.Args.Length)
            {
                crashTestKind = NormalizeCrashTestKind(e.Args[++i]);
            }
            else if (string.Equals(e.Args[i], "--crash-freeze-seconds", StringComparison.Ordinal)
                && i + 1 < e.Args.Length
                && int.TryParse(e.Args[i + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedFreezeSeconds))
            {
                crashFreezeSecondsOverride = parsedFreezeSeconds;
                i++;
            }
        }
        var crashFreezeSeconds = Math.Clamp(
            crashFreezeSecondsOverride ?? AppSettings.Load().CrashFreezeSeconds,
            3,
            300);
        _crashReporting.StartFreezeWatchdog(TimeSpan.FromSeconds(crashFreezeSeconds));
        base.OnStartup(e);
        if (Gannet.Core.Engine.ProfileRoot.TestModeEnabled && !string.IsNullOrWhiteSpace(smokeUrlHistoryFile))
        {
            try
            {
                var seededUrls = File.ReadLines(smokeUrlHistoryFile, System.Text.Encoding.UTF8)
                    .Select(line => line.Trim())
                    .Where(line => !string.IsNullOrWhiteSpace(line))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Take(20)
                    .ToList();
                var seededSettings = AppSettings.Load();
                seededSettings.UrlHistory = seededUrls;
                seededSettings.Save();
            }
            catch
            {
            }
        }
        if (catReport is not null)
        {
            // Category tree evidence: one line per category, "name|resolvedDir",
            // after user categories register from settings.
            var settings = AppSettings.Load();
            CategoryTaxonomy.SetUserCategories(settings.CategoryTree);
            try { File.WriteAllLines(catReport, CategoryTaxonomy.All.Select(c => $"{c.Name}|{c.ResolveDir(settings.DefaultDirectory)}")); } catch { }
        }
        if (registerProbe)
        {
            var regLog = new List<string>
            {
                "before: " + BrowserIntegration.StatusText(),
                "register: " + BrowserIntegration.RegisterAll(),
                "after: " + BrowserIntegration.StatusText()
            };
            try { File.WriteAllLines(Path.Combine(Path.GetTempPath(), "gannet-reg-report.txt"), regLog); } catch { }
            Shutdown(0);
            return;
        }
        // Browser-capture intake: native messaging host writes capture requests
        // to the SID-scoped Gannet.Capture pipe; a single link opens the Add dialog, a media
        // panel batch adds its confirmed items directly.
        _capture = new CaptureService(Dispatcher, request =>
        {
            if (MainWindow is MainWindow window)
            {
                if (request.IsBatch) window.CaptureMedia(request.Items, request.AutoStart);
                else window.CaptureUrl(request.Items[0]);
            }
            return Task.CompletedTask;
        }, (cliUrl, cliPath, cliName, cliSilent, cliAddQ, cliStartQ, cliExitDone) =>
        {
            if (MainWindow is MainWindow window)
            {
                window.HandleCliCommand(cliUrl, cliPath, cliName, cliSilent, cliAddQ, cliStartQ, cliExitDone);
            }
        }, dropped =>
        {
            if (MainWindow is MainWindow window) window.ShowCaptureReplayNotice(dropped);
        }, Core?.HeaderSanitizer,
            statusSnapshot: () => MainWindow is MainWindow w ? w.GetCaptureStatusSnapshot() : null,
            siteRuleHandler: (site, block) => MainWindow is MainWindow w2
                ? w2.ApplyCaptureSiteRule(site, block)
                : new CaptureSiteRuleResult(false, false, "ERR_APP_NOT_READY"));
        _capture.Start();
        try
        {
            _browserStreamServer = new BrowserStreamServer(item =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (MainWindow is MainWindow window)
                    {
                        window.CaptureUrl(item);
                    }
                });
            });
        }
        catch { }
        // Clipboard intake, off during smoke runs so scripted tests never
        // fight whatever lives in the operator clipboard at that moment.
        if (!HasSmokeArgs(e.Args) && AppSettings.Load().ClipboardMonitoring)
        {
            _clipboard = CreateClipboardMonitor();
            _clipboard.Start();
        }
        // TASK 0.93 (F15) TEST-MODE-ONLY one-shot DVR snapshot real-engine
        // trigger. Gated on BOTH --test-mode (testModeRequested, isolated
        // disposable profile already fail-closed validated above) AND
        // ProfileRoot.TestModeEnabled; normal runs never reach this branch.
        if (smokeDvrReport is not null && testModeRequested
            && Gannet.Core.Engine.ProfileRoot.TestModeEnabled)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeDvr(smokeDvrReport!, smokeDvrUrl ?? "",
                        smokeDvrVariant ?? "", smokeDvrStop ?? "", smokeDvrStopReason ?? "");
            }));
        }
        // TASK 0.95 (F17) TEST-MODE-ONLY responsive-toolbar smoke trigger.
        // Gated on BOTH --test-mode (isolated disposable profile already
        // fail-closed validated above) AND ProfileRoot.TestModeEnabled; normal
        // launches never reach this branch. No polling, no startup action.
        if (smokeToolbarReport is not null && testModeRequested
            && Gannet.Core.Engine.ProfileRoot.TestModeEnabled)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeToolbarReport(smokeToolbarReport!, smokeToolbarWidth,
                        smokeToolbarDensity ?? "normal");
            }));
        }
        // TASK 0.96 (F26) TEST-MODE-ONLY speed-graph smoke trigger. Gated on BOTH
        // --test-mode (isolated disposable profile already fail-closed validated
        // above) AND ProfileRoot.TestModeEnabled; normal launches never reach this
        // branch. No timer, no polling, no startup sampling, no store write.
        if (smokeSpeedGraphReport is not null && testModeRequested
            && Gannet.Core.Engine.ProfileRoot.TestModeEnabled)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeSpeedGraphReport(smokeSpeedGraphReport!, smokeSpeedGraphSample,
                        smokeSpeedGraphDisplay ?? "on");
            }));
        }
        // TASK 0.97 (F27) TEST-MODE-ONLY in-app toast preference smoke trigger.
        // Gated on BOTH --test-mode (isolated disposable profile already
        // fail-closed validated above) AND ProfileRoot.TestModeEnabled; normal
        // launches never reach this branch. No native OS toast, no new loop, no
        // startup action outside this test-only dispatch.
        if (smokeToastReport is not null && testModeRequested
            && Gannet.Core.Engine.ProfileRoot.TestModeEnabled)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeToastReport(smokeToastReport!, smokeToastEvent, smokeToastToggle);
            }));
        }
        // TASK 0.98 (F28) TEST-MODE-ONLY final-soak trigger. Gated on BOTH
        // --test-mode (isolated disposable profile already fail-closed validated)
        // AND ProfileRoot.TestModeEnabled; normal launches never reach this
        // branch. No timer, no polling, no startup work outside this dispatch.
        if (smokeSoakReport is not null && testModeRequested
            && Gannet.Core.Engine.ProfileRoot.TestModeEnabled)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeSoakReport(smokeSoakReport!, smokeSoakWorkload, smokeSoakDurationMin);
            }));
        }
        // TASK 0.99 (F29) TEST-MODE-ONLY native-toast trigger. Gated on BOTH
        // --test-mode AND ProfileRoot.TestModeEnabled; normal launches inert.
        if (smokeNativeToastReport is not null && testModeRequested
            && Gannet.Core.Engine.ProfileRoot.TestModeEnabled)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeNativeToastReport(smokeNativeToastReport!);
            }));
        }
        // TASK 0.99 TEST-MODE-ONLY: drive each toast button's exact argument
        // string through the shipped activation handler against real rows.
        if (smokeToastActionReport is not null && testModeRequested
            && Gannet.Core.Engine.ProfileRoot.TestModeEnabled)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeToastActions(smokeToastActionReport!);
            }));
        }
        // TASK 0.99 TEST-MODE-ONLY: emit a real toast for a real row and keep it
        // so an external click exercises the actual WinRT activation path.
        if (smokeToastLiveReport is not null && testModeRequested
            && Gannet.Core.Engine.ProfileRoot.TestModeEnabled)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeToastLive(smokeToastLiveReport!, smokeToastLiveAction ?? "focus");
            }));
        }
        // TASK 0.99 UI Tier: directly open the native-toast panel for background
        // UIA observation (avoids transient WPF popup/menu in headless capture).
        if (smokeNativeToastPanel && testModeRequested
            && Gannet.Core.Engine.ProfileRoot.TestModeEnabled)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window) window.AutoOpenNativeToastPanel();
            }));
        }
        if (url is not null && smokeDvrReport is null)
        {
            // StartupUri creates MainWindow after OnStartup returns; defer until
            // the shell is up and the refresh timer is started.
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                {
                    // TASK 0.92 (F14) TEST-MODE-ONLY direct-audio real-engine
                    // trigger. Only a --test-mode launch (isolated disposable
                    // profile, already fail-closed validated above) can carry
                    // --smoke-audio-report; normal runs never reach this branch.
                    if (smokeAudioReport is not null && Gannet.Core.Engine.ProfileRoot.TestModeEnabled)
                    {
                        window.AutoSmokeAudio(smokeAudioReport, smokeAudioUrl ?? url,
                            smokeAudioFormat ?? "m4a", smokeAudioKind ?? "dash");
                        return;
                    }
                    // TASK 0.91 (F13) TEST-MODE-ONLY variant-picker real-engine
                    // trigger. Only a --test-mode launch (isolated disposable
                    // profile, already fail-closed validated above) can carry
                    // --smoke-picker-report; normal runs never reach this branch.
                    if (smokePickerReport is not null && Gannet.Core.Engine.ProfileRoot.TestModeEnabled)
                    {
                        window.AutoSmokePicker(smokePickerReport, url, target,
                            smokePickerKind ?? "dash",
                            smokePickerDashUrl ?? "", smokePickerHlsUrl ?? "",
                            smokePickerAudioId ?? "", smokePickerTextId ?? "",
                            smokePickerDashAudioId ?? "");
                        return;
                    }
                    // TASK 0.90 (F24) TEST-MODE-ONLY scanner real-engine
                    // trigger. Only a --test-mode launch (isolated disposable
                    // profile, already fail-closed validated above) can carry
                    // --smoke-scanner-report; normal runs never reach this branch.
                    if (smokeScannerReport is not null && Gannet.Core.Engine.ProfileRoot.TestModeEnabled)
                    {
                        window.AutoSmokeScanner(smokeScannerReport, url, target,
                            smokeScannerScenario ?? "threat",
                            smokeScannerExe ?? "", smokeScannerQuarantine ?? "");
                        return;
                    }
                    // TASK 0.89 (F23) TEST-MODE-ONLY VPN-guard real-engine
                    // trigger. Only a --test-mode launch (isolated disposable
                    // profile, already fail-closed validated above) can carry
                    // --smoke-vpn-report; normal runs never reach this branch.
                    if (smokeVpnReport is not null && Gannet.Core.Engine.ProfileRoot.TestModeEnabled)
                    {
                        window.AutoSmokeVpn(smokeVpnReport, url, target, smokeVpnScenario ?? "restart");
                        return;
                    }
                    // TASK 0.88 (F2) TEST-MODE-ONLY swarm-recovery real-engine
                    // trigger. Only a --test-mode launch (isolated disposable
                    // profile, already fail-closed validated above) can carry
                    // --smoke-swarm-report; normal runs never reach this branch.
                    if (smokeSwarmReport is not null && Gannet.Core.Engine.ProfileRoot.TestModeEnabled)
                    {
                        window.AutoSmokeSwarm(smokeSwarmReport, url, target,
                            smokeSwarmScenario ?? "recover", smokeSwarmEngineDown);
                        return;
                    }
                    // TASK 0.87 (F6) TEST-MODE-ONLY real-engine trigger. Only a
                    // --test-mode launch (isolated disposable profile, already
                    // fail-closed validated above) can carry --smoke-piece-report;
                    // normal runs never reach this branch.
                    if (smokePieceReport is not null && Gannet.Core.Engine.ProfileRoot.TestModeEnabled)
                    {
                        window.AutoSmokePiece(smokePieceReport, url, target,
                            smokePieceMode ?? "HeadTail", smokePiecePrivate,
                            smokePieceSecond, smokePieceEngineDown);
                        return;
                    }
                    if (useInfoDialog)
                    {
                        window.AutoSmokeInfoDialog(url, target, conns, smokeAuthUser, smokeAuthPass, smokeSaveLogin);
                    }
                    else
                    {
                        window.AutoAdd(url, target, conns, ParseSequence(sequence), removeMode);
                    }
                }
            }));
        }
        if (dragOutProbe)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window) window.AutoSmokeDragOutProbe();
            }));
        }
        if (resumeAll)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window) window.AutoResumeRows();
            }));
        }
        if (schedReport is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window) window.AutoSmokeSchedule(schedReport, schedIdleSec, schedDaily);
            }));
        }
        if (batchTemplate is not null)
        {
            // Batch wizard evidence path: the dialog opens pre-filled and
            // self-commits through the exact button click handler; the script
            // then checks the real store rows on disk.
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeBatch(batchTemplate!, batchFrom, batchTo, batchPad);
            }));
        }
        if (importFile is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window) window.AutoSmokeImportFile(importFile!);
            }));
        }
        if (tableReport is not null)
        {
            // Task-table evidence path: applies the sort/toggle/order/redownload/
            // description edit walk, then writes view+store introspection lines.
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeTable(tableReport!, tableSort, tableToggleCol, tableOrder, tableRedownload, tablePropDesc, tableSetWidth, tableAutoFit, tableResize);
            }));
        }
        if (queueUrls is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window) window.AutoSmokeQueue(queueUrls, target, queueReport ?? "", queueMax);
            }));
        }
        if (dropUrl is not null || dropFile is not null)
        {
            // Simulated drags traverse the real DropUrl pipeline (text or
            // .url FileDrop) and the real offer path (File Info dialog).
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                {
                    if (dropFile is not null) window.AutoSmokeDropFile(dropFile, useInfoDialog);
                    else window.AutoSmokeDropText(dropUrl!, useInfoDialog);
                }
            }));
        }
        if (uiModeReport is not null)
        {
            // TEST-MODE-ONLY: the walk persists the selected mode, so it must
            // never touch a real profile. MainWindow writes SKIPPED otherwise.
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window) window.AutoSmokeUiMode(uiModeReport!);
            }));
        }
        if (trayReport is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window) window.AutoSmokeTray(trayReport!, trayCloseWindow);
            }));
        }
        if (dropTargetReport is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                {
                    window.AutoSmokeDropTarget(dropTargetReport!, dropTargetUrl ?? "http://127.0.0.1:32414/download/drbasket.bin");
                }
            }));
        }
        if (queuesReport is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeQueues(queuesReport!, queuesName ?? "smokeQ");
            }));
        }
        if (qschedReport is not null && qschedUrls is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeQueueScheduler(qschedReport!, qschedName ?? "ScheduledQ", qschedUrls!,
                        qschedDir ?? target ?? Path.GetTempPath(), qschedRetrySec, qschedMax);
            }));
        }
        if (searchReport is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeSearch(searchReport!, searchText ?? "bin");
            }));
        }
        if (appearanceReport is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeAppearance(appearanceReport!, appearanceFont ?? "Segoe UI", appearanceSize, appearanceTheme ?? "dark");
            }));
        }
        if (settingsReport is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeSettings(settingsReport!, smokeAutoStart, smokeClipboard,
                        smokeShowStart, smokeQueueOnly, smokeCaptureTypes, smokeExcludedSites,
                        smokeExcludedAddresses, smokeMediaMin, smokeMediaTs,
                        smokeQuotaWindow, smokeConnectionProfile, smokeUseSystemProxy,
                        smokeCategoryDirMemory, smokeForceCaptureKey, smokePreventCaptureKey, smokeTempDir);
            }));
        }
        if (browserIntegrationReport is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeBrowserIntegration(browserIntegrationReport!);
            }));
        }
        if (filterReport is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeCaptureFilter(filterReport!, filterUrls ?? "");
            }));
        }
        if (captureReport is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                {
                    if (captureUrl is null && Gannet.Core.Engine.ProfileRoot.TestModeEnabled)
                    {
                        window.AutoSmokeCapture(captureReport!);
                        return;
                    }
                    window.AutoSmokeCapture(captureReport!, captureUrl ?? "", captureDir,
                        smokeQueueOnly == true);
                }
            }));
        }
        if (dupReport is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeDuplicate(dupReport!, dupPolicy ?? "skip");
            }));
        }
        if (addReport is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeAddDialog(addReport!, addUrl ?? "", addMode ?? "start", addQueue);
            }));
        }
        if (delReport is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeDeleteOpen(delReport!, delUrl ?? "", delMode ?? "none");
            }));
        }
        if (exportReport is not null && exportPath is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeExport(exportReport!, exportPath!, exportUrl);
            }));
        }
        if (finishReport is not null && finishUrl is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeFinishers(finishReport!, finishUrl!,
                        finishProof ?? Path.Combine(Path.GetTempPath(), "gannet-avproof.txt"));
            }));
        }
        if (restoreSoundReport is not null)
        {
            // Startup-sound regression check: records every sound the restored
            // session would play, without playing any of them.
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window) window.AutoSmokeRestoreSound(restoreSoundReport!);
            }));
        }
        if (restoreStatesReport is not null)
        {
            // FF-0018: Completed/Cancelled/Error rows restore to their own
            // states, Error keeps its message, and nothing replays a sound.
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeRestoreStates(restoreStatesReport!);
            }));
        }
        if (failureSoundReport is not null)
        {
            // Proves a genuine in-session failure still reaches the failure
            // sound after restored errors are seeded silent.
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeFailureSound(failureSoundReport!,
                        failureSoundUrl ?? "http://127.0.0.1:1/gannet-fail.bin");
            }));
        }
        if (eventSoundReport is not null && eventSoundUrl is not null)
        {
            // Drives one start-pause-resume-complete cycle, one cancel/no-pause
            // cycle that is then resumed, and one delete/no-pause cycle.
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeEventSounds(eventSoundReport!, eventSoundUrl!,
                        eventSoundDir, eventSoundConns);
            }));
        }
        if (eagerReport is not null && eagerUrl is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeEager(eagerReport!, eagerUrl!, eagerHoldMs, eagerMode ?? "start", eagerMoveDir);
            }));
        }
        if (connReport is not null && connUrl is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeConnections(connReport!, connUrl!);
            }));
        }
        if (dialogsReport is not null && dialogsUrl is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeDialogs(dialogsReport!, dialogsUrl!, dialogsDir);
            }));
        }
#if DEBUG
        if (previewPng is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeStatePreview(previewState ?? "downloading", previewDpi, previewPng!, previewExpanded, previewHold);
            }));
        }
#endif
        if (clipboardPopupReport is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(async () =>
            {
                if (MainWindow is MainWindow window)
                    await window.AutoSmokeClipboardPopupAsync(clipboardPopupReport!);
            }));
        }
        if (grabberThumbsReport is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(async () =>
            {
                if (MainWindow is MainWindow window)
                    await window.AutoSmokeGrabberThumbsAsync(grabberThumbsReport!);
            }));
        }
        if (localizationReport is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(async () =>
            {
                if (MainWindow is MainWindow window)
                    await window.AutoSmokeLocalizationAsync(localizationReport!);
            }));
        }
        if (mainShotReport is not null && mainShotPath is not null
            && testModeRequested && Gannet.Core.Engine.ProfileRoot.TestModeEnabled)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(async () =>
            {
                if (MainWindow is MainWindow window)
                    await window.AutoSmokeMainShotAsync(mainShotReport!, mainShotPath!);
            }));
        }
        if (quotaRollReport is not null)
        {
            // FF-0018: quota day-roll may resume only quota-stopped rows.
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeQuotaDayRoll(quotaRollReport!, quotaRollQueue ?? "smokeQuota");
            }));
        }
        if (grabberReport is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is not MainWindow window) return;
                // TASK 0.94 (F22): the new F22 smoke is selected by --smoke-grabber-url
                // and gated on BOTH --test-mode (isolated disposable profile,
                // already fail-closed validated above) AND TestModeEnabled.
                // Normal launches never reach this branch.
                if (smokeGrabberUiUrl is not null && testModeRequested
                    && Gannet.Core.Engine.ProfileRoot.TestModeEnabled)
                {
                    _ = window.AutoSmokeGrabberUiAsync(grabberReport!, smokeGrabberUiUrl!,
                        smokeGrabberUiDepth, smokeGrabberUiBreadth, smokeGrabberUiUserStop,
                        smokeGrabberUiViaEdge);
                    return;
                }
                window.AutoSmokeGrabber(grabberReport!, grabberDir);
            }));
        }
        if (grabberFtpReport is not null && grabberFtpUrl is not null)
        {
            // FF-0018: read-only FTP directory listing in the real Grabber.
            // One listing (LIST mode when the fixture refuses MLSD), one file
            // selected and downloaded, zero recursive traversal.
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(async () =>
            {
                if (MainWindow is MainWindow window)
                    await window.AutoSmokeGrabberFtpAsync(grabberFtpReport!,
                        grabberFtpUrl!, grabberFtpOutDir, grabberFtpServerLog);
            }));
        }
        if (resumeGuardReport is not null && resumeGuardSource is not null)
        {
            // Restored Paused rows are resumed one at a time; the guard report
            // records the decision, state and hash, while the harness log
            // proves probe counts and requested byte offsets.
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeResumeGuard(resumeGuardReport!, resumeGuardDir, resumeGuardSource!);
            }));
        }
        if (zipReport is not null && zipUrl is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeZip(zipReport!, zipUrl!);
            }));
        }
        if (torrentReport is not null && torrentUrl is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeTorrent(torrentReport!, torrentUrl!);
            }));
        }
        if (torrentRowReport is not null && torrentRowDir is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeTorrentRow(torrentRowReport!, torrentRowDir!);
            }));
        }
        if (updateReport is not null && (updateFeed is not null || updateNoFeed))
        {
            var feed = updateFeed ?? "";
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(async () =>
            {
                if (MainWindow is MainWindow window)
                    await window.AutoSmokeUpdateAsync(updateReport!, feed);
            }));
        }
        if (autoUpdateReport is not null && autoUpdateFeed is not null)
        {
            var feed = autoUpdateFeed;
            var enabled = autoUpdateEnabled;
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(async () =>
            {
                if (MainWindow is MainWindow window)
                    await window.AutoSmokeAutoUpdateAsync(autoUpdateReport!, feed, enabled);
            }));
        }
        if (mediaReport is not null && mediaVideo is not null && mediaAudio is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeMedia(mediaReport!, mediaVideo!, mediaAudio!, mediaReferrer ?? "", mediaBad);
            }));
        }
        if (hlsRestoreReport is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeHlsRestore(hlsRestoreReport!);
            }));
        }
        if (hlsReport is not null && hlsUrl is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeHls(hlsReport!, hlsUrl!, hlsReferrer ?? "", hlsDrm, hlsDir);
            }));
        }
        if (streamReport is not null && streamUrl is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeStreamResume(streamReport!, streamUrl!, streamDir, streamMode ?? "pause");
            }));
        }
        if (dashReport is not null && dashUrl is not null && dashVideo is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeDash(dashReport!, dashUrl!, dashReferrer ?? "", dashVideo!, dashAudio, dashDrm, dashDir, dashText);
            }));
        }
        if (dashRestoreReport is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                    window.AutoSmokeDashRestore(dashRestoreReport!);
            }));
        }
        if (cliArgs.HasCli)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                {
                    window.HandleCliCommand(
                        cliArgs.DownloadUrl,
                        cliArgs.LocalPath,
                        cliArgs.LocalFileName,
                        cliArgs.Silent,
                        cliArgs.AddToQueue,
                        cliArgs.StartQueue,
                        cliArgs.ExitOnSuccess);
                }
            }));
        }

        // Opt-in once-a-day update check (FF-0012); no-ops unless the user
        // enabled it and a feed URL is configured.
        StartDailyUpdateCheck();
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            if (MainWindow is Window mainWindow)
            {
                _crashReporting?.AttachMainWindow(mainWindow);
            }
            _crashReporting?.Breadcrumb("lifecycle", "main window loaded");
            if (BackgroundLaunch)
            {
                _crashReporting?.DeferPendingReportForBackgroundStartup();
            }
            else
            {
                _crashReporting?.PresentPendingReportOnStartup();
            }

            // First launch of a new version: show that version's bundled
            // changelog once. Smoke, isolated test runs and CLI downloads
            // stay uninterrupted.
            if (!SmokeMode && !Gannet.Core.Engine.ProfileRoot.TestModeEnabled && !StartupHasDownloadRequest
                && !BackgroundLaunch && MainWindow is Window changelogOwner)
            {
                ChangelogPrompt.TryShow(
                    changelogOwner,
                    Gannet.Core.Engine.ProfileRoot.UnderRoot(ChangelogPrompt.MarkerFileName),
                    appVersion);
            }

            if (crashTestKind is not null)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                {
                    _crashReporting?.Breadcrumb("debug", $"crash test {crashTestKind}");
                    _crashReporting?.RunCrashTest(crashTestKind, crashFreezeSeconds);
                }));
            }
        }));
        ShellDiagnosticLog.Default.Append(startupLogPath, $"OnStartup completed successfully{Environment.NewLine}");
    }

    internal bool ClipboardMonitoringActive => _clipboard?.IsRunning == true;

    internal void SetClipboardMonitoring(bool enabled)
    {
        if (SmokeMode) return;
        if (enabled)
        {
            _clipboard ??= CreateClipboardMonitor();
            _clipboard.Start();
        }
        else
        {
            _clipboard?.Stop();
        }
    }

    private ClipboardMonitor CreateClipboardMonitor() => new(Dispatcher, url =>
    {
        if (MainWindow is MainWindow window) return window.OfferClipboardAsync(url);
        return Task.FromResult(false);
    });

    // Opt-in once-a-day update check (FF-0012): fires only for a real, non-smoke
    // launch, and only when the user enabled it in Settings. It runs as soon as
    // the shell is idle so it can never delay the window appearing.
    private void StartDailyUpdateCheck()
    {
        if (SmokeMode) return;
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(async () =>
        {
            if (MainWindow is MainWindow window) await window.MaybeAutoUpdateCheckAsync();
        }));
    }

    internal void PresentPendingCrashReport()
    {
        _crashReporting?.PresentPendingReportOnStartup();
    }

    private static bool HasSmokeArgs(string[] args)
    {
        foreach (var a in args)
        {
            if (a.StartsWith("--smoke-")) return true;
        }
        return false;
    }

    // One diagnostic line per rejected command line, under the same data root
    // as settings.json/downloads.json. A locked or unwritable log must never
    // turn a rejected command line into a launch, so failures are swallowed and
    // the caller still exits with code 2.
    //
    // D-028: when the invocation involves --test-mode, NO file may be created
    // or appended anywhere - the refusal path must be side-effect-free, and in
    // particular must never fall back to the production profile for logging.
    // The refusal is reported on stderr by the caller instead.
    private static void LogCliError(string[] args, IReadOnlyList<string> errors, bool isTestMode)
    {
        if (isTestMode)
        {
            return;
        }
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} | {string.Join(' ', args)} | {string.Join("; ", errors)}{Environment.NewLine}";
        ShellDiagnosticLog.Default.Append(Gannet.Core.Engine.ProfileRoot.CliErrorsLog, line);
    }

    // One Gannet per session: a second launch activates the existing running
    // instance and brings it to the foreground.
    // An abandoned mutex (previous crash) counts as acquirable.
    private static bool AcquireSingleInstance(bool useMessageBox, IdmCliArgs? cliArgs = null)
    {
        // Test runs get a distinct mutex name keyed to the isolated profile so
        // they never take over, signal or terminate a production instance and so
        // two concurrent launches of the SAME test profile refuse each other.
        var mutexName = Gannet.Core.Engine.ProfileRoot.TestModeEnabled
            ? @"Local\Gannet.Test." + Convert.ToHexString(
                  System.Security.Cryptography.SHA256.HashData(
                      System.Text.Encoding.UTF8.GetBytes(Gannet.Core.Engine.ProfileRoot.Root ?? string.Empty)))[..16]
            : @"Local\Gannet.SingleInstance";
        var mutex = new Mutex(true, mutexName, out var firstInstance);
        if (firstInstance)
        {
            _instanceMutex = mutex;
            return true;
        }
        try
        {
            if (mutex.WaitOne(TimeSpan.Zero))
            {
                _instanceMutex = mutex;
                return true;
            }
        }
        catch (AbandonedMutexException)
        {
            // The previous owner crashed while holding it; we own it now.
            _instanceMutex = mutex;
            return true;
        }
        mutex.Dispose();

        // TASK 0.6: a second test launch against the SAME isolated profile must
        // refuse - it must never take over, signal or kill the running instance.
        if (Gannet.Core.Engine.ProfileRoot.TestModeEnabled)
        {
            try { Console.Error.WriteLine("Another Gannet test run already holds this isolated profile: " + Gannet.Core.Engine.ProfileRoot.Root); } catch { }
            return false;
        }
        var currentId = Environment.ProcessId;
        var otherProcs = System.Diagnostics.Process.GetProcessesByName("Gannet.Shell")
            .Where(p => p.Id != currentId).ToList();

        if (otherProcs.Count == 0)
        {
            // Mutex was orphaned or no actual other Gannet.Shell process exists
            return true;
        }

        if (SignalRunningInstance(cliArgs))
        {
            return false;
        }

        // If other processes did not respond to the pipe, kill stale/zombie instances and take over
        foreach (var proc in otherProcs)
        {
            try { proc.Kill(); } catch { }
        }
        return true;
    }

    private static bool SignalRunningInstance(IdmCliArgs? cliArgs = null)
    {
        var backgroundPing = BackgroundLaunch && cliArgs is not { HasCli: true };
        var signaled = false;
        try
        {
            // Signal the instance that owns this profile. In --test-mode the shell
            // listens on a profile-scoped pipe; a test-mode launch must never signal
            // the production instance.
            using var client = new System.IO.Pipes.NamedPipeClientStream(
                ".", CaptureService.PipeName, System.IO.Pipes.PipeDirection.InOut,
                System.IO.Pipes.PipeOptions.Asynchronous);
            client.Connect(500);
            CaptureIpcProtocol.ValidateConnectedOwner(client);
            object payload = cliArgs is { HasCli: true }
                ? new
                {
                    action = "cli",
                    url = cliArgs.DownloadUrl,
                    savePath = cliArgs.LocalPath,
                    name = cliArgs.LocalFileName,
                    silent = cliArgs.Silent,
                    addToQueue = cliArgs.AddToQueue,
                    startQueue = cliArgs.StartQueue,
                    exitOnComplete = cliArgs.ExitOnSuccess
                }
                : backgroundPing ? new { } : new { action = "show" };
            var envelope = CaptureIpcProtocol.CreateEnvelope(
                cliArgs is { HasCli: true } ? "CaptureDownloadRequest" : "Ping", "shell", payload);
            using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(1500));
            CaptureIpcProtocol.WriteFrameAsync(client, CaptureIpcProtocol.Serialize(envelope), timeout.Token)
                .GetAwaiter().GetResult();
            var frame = CaptureIpcProtocol.ReadFrameAsync(client, timeout.Token).GetAwaiter().GetResult();
            if (frame is not null)
            {
                var response = CaptureIpcProtocol.ParseResponse(frame);
                signaled = response.InReplyTo == envelope.MessageId && response.Status == "Accepted";
            }
        }
        catch
        {
        }
        if ((cliArgs is null || !cliArgs.Silent) && !backgroundPing)
        {
            BringExistingWindowToFront();
        }
        return signaled;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    private static void BringExistingWindowToFront()
    {
        try
        {
            var currentId = Environment.ProcessId;
            foreach (var proc in System.Diagnostics.Process.GetProcessesByName("Gannet.Shell"))
            {
                if (proc.Id == currentId) continue;
                var handle = proc.MainWindowHandle;
                if (handle != IntPtr.Zero)
                {
                    ShowWindow(handle, 9); // SW_RESTORE
                    SetForegroundWindow(handle);
                    break;
                }
            }
        }
        catch
        {
        }
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        // Mark clean exit before persistence because Windows may terminate the process during restart/logoff while persistence runs.
        _crashReporting?.MarkCleanExit();
        PersistWpfState();
        Task.Run(PersistGracefulShutdownAsync).GetAwaiter().GetResult();
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // Mark clean exit before persistence because Windows may terminate the process during restart/logoff while persistence runs.
        _crashReporting?.MarkCleanExit(e.ApplicationExitCode);
        PersistWpfState();
        Task.Run(PersistGracefulShutdownAsync).GetAwaiter().GetResult();
        base.OnExit(e);
    }

    private static string? NormalizeCrashTestKind(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "ui" => "ui",
        "bg" => "bg",
        "task" => "task",
        "native" => "native",
        "freeze" => "freeze",
        _ => null
    };

    private void PersistWpfState()
    {
        if (_wpfStatePersisted) return;
        try
        {
            if (MainWindow is MainWindow window) window.PersistForShutdown();
            _wpfStatePersisted = true;
        }
        catch (Exception ex)
        {
            LogPersistenceFailure("wpf-shutdown", ex);
        }
    }

    private async Task InitializePersistenceAsync()
    {
        var options = new PersistenceOptions { DataRootPath = Gannet.Core.Engine.ProfileRoot.Root };
        var store = new AtomicJsonStore(options);
        var journal = new CheckpointJournal(options);
        var migrator = new SchemaMigrator(options, store);
        var coordinator = new RecoveryCoordinator(options, store, migrator, journal);
        _atomicStore = store;
        _checkpointJournal = journal;
        _recoveryCoordinator = coordinator;
        StartupRecoveryReport = await coordinator.RunStartupRecoveryAsync();
        _persistenceReady = true;
    }

    private async Task PersistGracefulShutdownAsync()
    {
        lock (_shutdownPersistenceGate)
        {
            if (_shutdownPersistenceStarted) return;
            _shutdownPersistenceStarted = true;
        }

        try
        {
            // WP-M3a: purge RAM-only browser headers and flush the Core log first.
            if (Core is not null) await Core.ShutdownAsync().ConfigureAwait(false);
            if (_persistenceReady && _checkpointJournal is not null && _recoveryCoordinator is not null)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                var ct = timeout.Token;
                // FlushPendingAsync is the journal's force-flush operation; it
                // drains records regardless of the normal byte/time cadence.
                await _checkpointJournal.FlushPendingAsync(ct);
                await _checkpointJournal.CompactAsync(snapshot => SaveCheckpointSnapshotAsync(snapshot, ct), ct);
                if (!_wpfStatePersisted)
                    throw new InvalidOperationException("WPF state was not persisted during shutdown.");
                await _recoveryCoordinator.MarkCleanShutdownAsync(ct);
            }
        }
        catch (Exception ex)
        {
            // Leave schema_meta CleanShutdown=false so the next launch performs
            // deterministic recovery instead of trusting a partial shutdown.
            LogPersistenceFailure("shutdown", ex);
        }
        finally
        {
            try { _browserStreamServer?.Dispose(); } catch { }
            _capture?.Dispose();
            if (_checkpointJournal is not null)
            {
                try { await _checkpointJournal.DisposeAsync(); } catch { }
            }
        }
    }

    private async Task SaveCheckpointSnapshotAsync(
        IReadOnlyDictionary<(Guid DownloadId, int SegmentIndex), CheckpointEntry> snapshot,
        CancellationToken ct)
    {
        if (_atomicStore is null) return;
        var payload = snapshot.Select(entry => new CheckpointSnapshotEntry(
            entry.Key.DownloadId,
            entry.Key.SegmentIndex,
            entry.Value.Offset)).ToList();
        await _atomicStore.SaveAsync("checkpoint-snapshot.json", "checkpoint_snapshot", 1, payload, ct);
    }

    private void LogPersistenceFailure(string phase, Exception ex)
    {
        ShellDiagnosticLog.Default.Append(
            Gannet.Core.Engine.ProfileRoot.UnderRoot("persistence.log"),
            $"{DateTimeOffset.UtcNow:O} pid={Environment.ProcessId} phase={phase} error={ex.GetType().Name}: {ex.Message}{Environment.NewLine}");
    }

    private sealed record CheckpointSnapshotEntry(Guid DownloadId, int SegmentIndex, long Offset);

    private static (string action, int delayMs)[]? ParseSequence(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        List<(string, int)> items = new();
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var at = part.IndexOf('@');
            if (at > 0 && int.TryParse(part[(at + 1)..], out var ms))
            {
                items.Add((part[..at].ToLowerInvariant(), ms));
            }
        }
        return items.Count > 0 ? items.ToArray() : null;
    }
}

