using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using ReaDM.Core.CommandLine;

namespace ReaDM.Shell;

public partial class App : Application
{
    private static Mutex? _instanceMutex;
    private CaptureService? _capture;
    private ClipboardMonitor? _clipboard;

    // Scripted runs suppress interactive dialogs by default so existing smoke
    // flows keep their original window surface. The dialog harness opts in.
    internal static bool SmokeMode { get; private set; }
    internal static bool DialogSmoke { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        // An invalid slash-flag command line is a caller error: record one
        // diagnostic line and exit with code 2. This runs before base.OnStartup
        // (StartupUri window creation), before the single-instance mutex, and
        // before any pipe signal to a running instance, so a malformed CLI can
        // never open the shell or be forwarded as if it were valid.
        var cliArgs = IdmCliArgs.Parse(e.Args);
        if (cliArgs.HasCli && !cliArgs.IsValid)
        {
            LogCliError(e.Args, cliArgs.Errors);
            Shutdown(2);
            return;
        }

        base.OnStartup(e);
        // Resolve the saved appearance before the main window is constructed so
        // the first frame already has the right palette and type scale.
        var startupSettings = AppSettings.Load();
        // Resolve the UI language before the first window is built, so the
        // opening frame already renders in the saved locale.
        Strings.Initialize(startupSettings.UiLanguage);
        ThemeManager.Apply(startupSettings.AppearanceTheme);
        ThemeManager.SetTypography(
            startupSettings.AppearanceFontFamily,
            startupSettings.AppearanceFontSize > 0 ? startupSettings.AppearanceFontSize : 13d);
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
        SmokeMode = HasSmokeArgs(e.Args);
        DialogSmoke = e.Args.Contains("--smoke-dialogs-report");
        if (!AcquireSingleInstance(useMessageBox: !HasSmokeArgs(e.Args) && !cliArgs.HasCli, cliArgs))
        {
            Shutdown();
            return;
        }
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
        string? trayReport = null, dropTargetReport = null, dropTargetUrl = null;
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
        for (var i = 0; i < e.Args.Length; i++)
        {
            switch (e.Args[i])
            {
                case "--smoke-url" when i + 1 < e.Args.Length: url = e.Args[++i]; break;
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
                case "--smoke-resume": resumeAll = true; break;
                case "--smoke-auth" when i + 1 < e.Args.Length:
                    smokeAuthUser = e.Args[++i];
                    if (i + 1 < e.Args.Length && !e.Args[i + 1].StartsWith("--")) smokeAuthPass = e.Args[++i];
                    break;
                case "--smoke-save-login": smokeSaveLogin = true; break;
                case "--smoke-cat-report" when i + 1 < e.Args.Length: catReport = e.Args[++i]; break;
                case "--smoke-grabber-report" when i + 1 < e.Args.Length: grabberReport = e.Args[++i]; break;
                case "--smoke-grabber-dir" when i + 1 < e.Args.Length: grabberDir = e.Args[++i]; break;
                case "--smoke-quota-roll-report" when i + 1 < e.Args.Length: quotaRollReport = e.Args[++i]; break;
                case "--smoke-quota-roll-queue" when i + 1 < e.Args.Length: quotaRollQueue = e.Args[++i]; break;
                case "--smoke-grabber-ftp-report" when i + 1 < e.Args.Length: grabberFtpReport = e.Args[++i]; break;
                case "--smoke-grabber-ftp-url" when i + 1 < e.Args.Length: grabberFtpUrl = e.Args[++i]; break;
                case "--smoke-grabber-ftp-dir" when i + 1 < e.Args.Length: grabberFtpOutDir = e.Args[++i]; break;
                case "--smoke-grabber-ftp-log" when i + 1 < e.Args.Length: grabberFtpServerLog = e.Args[++i]; break;
                case "--smoke-resume-guard-report" when i + 1 < e.Args.Length: resumeGuardReport = e.Args[++i]; break;
                case "--smoke-resume-guard-dir" when i + 1 < e.Args.Length: resumeGuardDir = e.Args[++i]; break;
                case "--smoke-resume-guard-source" when i + 1 < e.Args.Length: resumeGuardSource = e.Args[++i]; break;
            }
        }
        base.OnStartup(e);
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
            try { File.WriteAllLines(Path.Combine(Path.GetTempPath(), "readm-reg-report.txt"), regLog); } catch { }
            Shutdown(0);
            return;
        }
        // Browser-capture intake: native messaging host writes capture requests
        // to the ReaDM.Capture pipe; a single link opens the Add dialog, a media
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
        });
        _capture.Start();
        // Clipboard intake, off during smoke runs so scripted tests never
        // fight whatever lives in the operator clipboard at that moment.
        if (!HasSmokeArgs(e.Args) && AppSettings.Load().ClipboardMonitoring)
        {
            _clipboard = CreateClipboardMonitor();
            _clipboard.Start();
        }
        if (url is not null)
        {
            // StartupUri creates MainWindow after OnStartup returns; defer until
            // the shell is up and the refresh timer is started.
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (MainWindow is MainWindow window)
                {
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
                    window.AutoSmokeCapture(captureReport!, captureUrl ?? "", captureDir,
                        smokeQueueOnly == true);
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
                        finishProof ?? Path.Combine(Path.GetTempPath(), "readm-avproof.txt"));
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
                        failureSoundUrl ?? "http://127.0.0.1:1/readm-fail.bin");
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
                if (MainWindow is MainWindow window)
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
    private static void LogCliError(string[] args, IReadOnlyList<string> errors)
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ReaDM");
            Directory.CreateDirectory(dir);
            var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} | {string.Join(' ', args)} | {string.Join("; ", errors)}{Environment.NewLine}";
            File.AppendAllText(Path.Combine(dir, "cli-errors.log"), line);
        }
        catch
        {
        }
    }

    // One ReaDM per session: a second launch activates the existing running
    // instance and brings it to the foreground.
    // An abandoned mutex (previous crash) counts as acquirable.
    private static bool AcquireSingleInstance(bool useMessageBox, IdmCliArgs? cliArgs = null)
    {
        var mutex = new Mutex(true, @"Local\ReaDM.SingleInstance", out var firstInstance);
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

        var currentId = Environment.ProcessId;
        var otherProcs = System.Diagnostics.Process.GetProcessesByName("ReaDM.Shell")
            .Where(p => p.Id != currentId).ToList();

        if (otherProcs.Count == 0)
        {
            // Mutex was orphaned or no actual other ReaDM.Shell process exists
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
        var signaled = false;
        try
        {
            using var client = new System.IO.Pipes.NamedPipeClientStream(".", CaptureService.PipeName, System.IO.Pipes.PipeDirection.Out);
            client.Connect(500);
            using var writer = new StreamWriter(client) { AutoFlush = true };
            if (cliArgs is { HasCli: true })
            {
                var payload = new
                {
                    action = "cli",
                    url = cliArgs.DownloadUrl,
                    savePath = cliArgs.LocalPath,
                    name = cliArgs.LocalFileName,
                    silent = cliArgs.Silent,
                    addToQueue = cliArgs.AddToQueue,
                    startQueue = cliArgs.StartQueue,
                    exitOnComplete = cliArgs.ExitOnSuccess
                };
                writer.WriteLine(System.Text.Json.JsonSerializer.Serialize(payload));
            }
            else
            {
                writer.WriteLine("{\"action\":\"show\"}");
            }
            signaled = true;
        }
        catch
        {
        }
        if (cliArgs is null || !cliArgs.Silent)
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
            foreach (var proc in System.Diagnostics.Process.GetProcessesByName("ReaDM.Shell"))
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

