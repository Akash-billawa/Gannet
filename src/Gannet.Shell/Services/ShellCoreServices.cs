using System.IO;
using Gannet.Core.AppConfiguration;
using Gannet.Core.BrowserBridge;
using Gannet.Core.Categories;
using Gannet.Core.Engine;
using Gannet.Core.MediaCapture;
using Gannet.Core.Networking;
using Gannet.Core.Queues;
using Gannet.Core.Schedules;
using Gannet.Core.SiteGrabber;
using Gannet.Core.Diagnostics;
using Gannet.Core.I18n;
using Gannet.Core.Install;
using Gannet.Core.Persistence;
using Gannet.Core.Security;

namespace Gannet.Shell.Services;

/// <summary>
/// WP-M3a single deterministic composition root for the hardened Core services.
/// Owned by App.xaml.cs; zero production logic lives in this class.
/// </summary>
public sealed class ShellCoreServices
{
    public PersistenceOptions Options { get; private set; } = null!;
    public IAtomicJsonStore Store { get; private set; } = null!;
    public ICheckpointJournal Journal { get; private set; } = null!;
    public IRecoveryCoordinator Recovery { get; private set; } = null!;
    public RecoveryReport? RecoveryReport { get; private set; }
    public ICredentialVault Vault { get; private set; } = null!;
    public IEphemeralSessionHeaderStore SessionHeaders { get; private set; } = null!;
    public BrowserHeaderSanitizerAndHandoff HeaderSanitizer { get; private set; } = null!;
    public ILogRedactor Redactor { get; private set; } = null!;
    public IRedactedLogWriter LogWriter { get; private set; } = null!;
    public IDiagnosticsHealthService Health { get; private set; } = null!;
    public IDiagnosticsBundleExporter BundleExporter { get; private set; } = null!;
    public ISelfRepairService SelfRepair { get; private set; } = null!;
    public ICategoryRepository CategoryRepository { get; private set; } = null!;
    public ICategoryMatcher Categories { get; private set; } = null!;
    public ISettingsService Settings { get; private set; } = null!;
    public ILocalizationService Localization { get; private set; } = null!;
    public CultureFormattingService Formatting { get; } = new();

    // Execution backbone (WP-M3b)
    public Gannet.Core.Security.UrlGuard UrlGuard { get; private set; } = null!;
    public Gannet.Core.Security.RedirectPolicy RedirectPolicy { get; private set; } = null!;
    public Gannet.Core.Networking.RedirectExecutor RedirectExecutor { get; private set; } = null!;
    public Gannet.Core.Engine.HostThrottleRegistry Throttle { get; private set; } = null!;
    public Gannet.Core.Networking.HierarchicalBandwidthLimiter Bandwidth { get; private set; } = null!;
    public Gannet.Core.Networking.DownloadQuotaTracker Quota { get; private set; } = null!;
    public Gannet.Core.Networking.ProxyFactory Proxies { get; private set; } = null!;
    public Gannet.Core.Networking.AuthenticationHandler Authentication { get; private set; } = null!;
    public Gannet.Core.Engine.IHybridDownloadRouter Router { get; private set; } = null!;
    public Gannet.Core.Queues.GlobalConcurrencyGovernor Concurrency { get; private set; } = null!;
    public Gannet.Core.Queues.IQueueManager Queues { get; private set; } = null!;
    public Gannet.Core.Schedules.IScheduleEngine Schedules { get; private set; } = null!;
    public Gannet.Core.Schedules.IPowerActionGuard PowerGuard { get; private set; } = null!;
    public Gannet.Core.MediaCapture.IMediaCaptureCoordinator Media { get; private set; } = null!;
    public Gannet.Core.MediaCapture.FfmpegBinaryVerifier FfmpegVerifier { get; private set; } = null!;
    public Gannet.Core.SiteGrabber.ISiteGrabberEngine Grabber { get; private set; } = null!;
    public Gannet.Core.Updates.IUpdateClient Updates { get; private set; } = null!;
    public Uri UpdateManifestUri { get; private set; } = new Uri("https://github.com/Akash-billawa/Gannet/releases/latest/download/stable.json");
    public Gannet.Core.Updates.SemanticVersion CurrentVersion { get; } = LoadCurrentVersion();
    /// <summary>Test seam: deterministic clock; production leaves this as system time.</summary>
    public TimeProvider Time { get; set; } = TimeProvider.System;
    public System.Collections.Concurrent.ConcurrentDictionary<Guid, Gannet.Core.Engine.DownloadTransferRequest> Requests { get; } = new();
    public Gannet.Core.Schedules.ISystemPowerExecutor? PowerExecutorOverride { get; set; }

    public string? GracefulShutdownReason { get; private set; }

    public async Task InitializeAsync(string dataRoot, CancellationToken ct = default)
    {
        Options = new PersistenceOptions { DataRootPath = dataRoot };
        Store = new AtomicJsonStore(Options);
        Journal = new CheckpointJournal(Options, Time);
        var migrator = new SchemaMigrator(Options, Store);
        Recovery = new RecoveryCoordinator(Options, Store, migrator, Journal);
        RecoveryReport = await Recovery.RunStartupRecoveryAsync(ct).ConfigureAwait(false);

        Vault = new CredentialVault(new WindowsCredentialManagerVault("Gannet:shell:"),
            new DpapiCredentialVault(Store));
        SessionHeaders = new EphemeralSessionHeaderStore(Time);
        HeaderSanitizer = new BrowserHeaderSanitizerAndHandoff(SessionHeaders);

        Redactor = new LogRedactor();
        LogWriter = new RedactedRollingFileLogger(Path.Combine(dataRoot, "logs"),
            maxTotalBytes: 50L * 1024 * 1024, redactor: Redactor);
        Health = new DiagnosticsHealthService(Store, dataRoot);
        BundleExporter = new DiagnosticsBundleExporter(Redactor);
        SelfRepair = new SelfRepairService(Store, Recovery,
            new UpgradeTransactionManager(Options, Store), Path.Combine(dataRoot, "state"));

        CategoryRepository = new JsonCategoryRepository(Store);
        Categories = new CategoryMatcher(CategoryRepository);
        await Categories.InitializeAsync(ct).ConfigureAwait(false);
        Settings = new JsonSettingsService(Store);
        _ = await Settings.LoadAsync(ct).ConfigureAwait(false);
        Localization = new LocalizationService();

        // WP-M3b execution backbone: every dependency is a hardened Core service.
        UrlGuard = new UrlGuard();
        RedirectPolicy = new RedirectPolicy(UrlGuard);
        RedirectExecutor = new RedirectExecutor(RedirectPolicy, SessionHeaders, Redactor);
        Throttle = new HostThrottleRegistry(Time);
        Bandwidth = new HierarchicalBandwidthLimiter(Time); // unlimited until a policy is applied
        Quota = new DownloadQuotaTracker(Time);
        Proxies = new ProxyFactory(Vault, UrlGuard, NetworkTimeoutPolicy.Default);
        Authentication = new AuthenticationHandler(Vault, SessionHeaders);
        var guard = new SafeFileGuard();
        var ftp = new FtpBackendAdapter(Vault, UrlGuard, guard, Journal, new MotwWriter());
        Router = new HybridDownloadRouter(UrlGuard, RedirectPolicy, SessionHeaders,
            new FilenameSanitizer(), guard, Journal, new MotwWriter(), Throttle,
            new[] { ftp }, NetworkTimeoutPolicy.Default, new RetryPolicy(Time),
            RedirectExecutor, Bandwidth, Quota);

        Concurrency = new GlobalConcurrencyGovernor();
        var queueStore = new JsonQueueRepository(Store);
        Queues = new QueueManager(queueStore,
            new HybridRouterQueueExecutor(Router, id =>
                Requests.TryGetValue(id, out var request)
                    ? request
                    : throw new KeyNotFoundException("No transfer request registered for " + id)),
            Concurrency, Bandwidth);
        await Queues.InitializeAsync(ct).ConfigureAwait(false);

        var power = new PowerActionGuard(Time,
            PowerExecutorOverride ?? new Gannet.Core.Schedules.WindowsSystemPowerExecutor());
        PowerGuard = power;
        var scheduleEngine = new Gannet.Core.Schedules.ScheduleEngine(
            new JsonScheduleRepository(Store), Queues, new HttpPeriodicSyncExecutor(UrlGuard, RedirectExecutor),
            Time, TimeZoneInfo.Utc, power);
        await scheduleEngine.InitializeAsync(ct).ConfigureAwait(false);
        Schedules = scheduleEngine;
        power.AttachToQueueManager(Queues);
        await scheduleEngine.StartLoopAsync(ct).ConfigureAwait(false);

        Media = new MediaCaptureCoordinator(router: Router, fileGuard: guard,
            motw: new MotwWriter());
        FfmpegVerifier = new FfmpegBinaryVerifier(guard);
        Grabber = new SiteGrabberEngine(Router, Path.Combine(dataRoot, "grabber"),
            timeProvider: Time);
        // Fail-closed when update-public-keys.json is absent/empty.
        var pinnedKeys = LoadPinnedUpdateKeys();
        var allowTestHttp = false;
#if DEBUG
        var testKeysPath = Environment.GetEnvironmentVariable("GANNET_UPDATE_TEST_PUBLIC_KEYS_JSON");
        if (!string.IsNullOrWhiteSpace(testKeysPath) && File.Exists(testKeysPath))
        {
            pinnedKeys = Gannet.Core.Updates.UpdateKeys.Load(File.ReadAllText(testKeysPath));
            allowTestHttp = true;
            var testFeed = Environment.GetEnvironmentVariable("GANNET_UPDATE_TEST_FEED_URL");
            if (!string.IsNullOrWhiteSpace(testFeed) && Uri.TryCreate(testFeed, UriKind.Absolute, out var testUri))
                UpdateManifestUri = testUri;
        }
        else if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GANNET_UPDATE_TEST_FEED_URL")))
        {
            // test feed without test keys is ignored on purpose
        }
#endif
        var updateVerifier = allowTestHttp
            ? new Gannet.Core.Updates.UpdateVerifier(pinnedKeys, Time, null, guard, true)
            : new Gannet.Core.Updates.UpdateVerifier(pinnedKeys, Time, guard: guard);
        Updates = new Gannet.Core.Updates.UpdateClient(updateVerifier, Store,
            timeProvider: Time, guard: guard);
        await ((Gannet.Core.Updates.UpdateClient)Updates).InitializeAsync(ct).ConfigureAwait(false);
    }

    private static Gannet.Core.Updates.SemanticVersion LoadCurrentVersion()
    {
        var versionText = typeof(ShellCoreServices).Assembly.GetName().Version?.ToString(3);
        return Gannet.Core.Updates.SemanticVersion.TryParse(versionText, out var parsed)
            ? parsed
            : new Gannet.Core.Updates.SemanticVersion(1, 0, 1);
    }

    private static IReadOnlyDictionary<string, byte[]> LoadPinnedUpdateKeys()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "update-public-keys.json");
            return File.Exists(path)
                ? Gannet.Core.Updates.UpdateKeys.Load(File.ReadAllText(path))
                : new Dictionary<string, byte[]>();
        }
        catch
        {
            return new Dictionary<string, byte[]>();
        }
    }

    public async Task ShutdownAsync(CancellationToken ct = default)
    {
        if (PowerGuard is not null) PowerGuard.CancelCountdown("AppShuttingDown");
        if (Schedules is not null) await Schedules.StopLoopAsync(ct).ConfigureAwait(false);
        if (Queues is not null)
        {
            await Queues.StopAllQueuesAsync(TimeSpan.FromSeconds(4), ct).ConfigureAwait(false);
            GracefulShutdownReason = "QueuesStopped";
        }
        SessionHeaders.PurgeAll();
        if (LogWriter is IAsyncDisposable disposable) await disposable.DisposeAsync().ConfigureAwait(false);
        await Journal.FlushPendingAsync(ct).ConfigureAwait(false);
        await Recovery.MarkCleanShutdownAsync(ct).ConfigureAwait(false);
    }
}
