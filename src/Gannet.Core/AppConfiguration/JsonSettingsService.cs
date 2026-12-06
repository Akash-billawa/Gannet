using System.Security;
using Gannet.Core.Persistence;
using Gannet.Core.Security;

namespace Gannet.Core.AppConfiguration;

public sealed class JsonSettingsService : ISettingsService
{
    private const string FileName = "settings.json";
    private readonly IAtomicJsonStore _store;
    private readonly ISafeFileGuard _guard;
    private readonly List<SettingsValidationNotice> _notices = new();

    public JsonSettingsService(IAtomicJsonStore store, ISafeFileGuard? guard = null)
    {
        _store = store;
        _guard = guard ?? new SafeFileGuard();
    }

    public IReadOnlyList<SettingsValidationNotice> LastNotices => _notices.ToArray();

    public async Task<AppSettingsModel> LoadAsync(CancellationToken ct = default)
    {
        var loaded = await _store.LoadAsync<AppSettingsModel>(FileName, ct).ConfigureAwait(false);
        if (loaded.Status != StoreLoadStatus.Valid || loaded.Value is null)
        {
            _notices.Clear();
            _notices.Add(new SettingsValidationNotice("Settings", "Your settings were restored to safe defaults."));
            var defaults = AppSettingsModel.Default;
            await SaveAsync(defaults, ct).ConfigureAwait(false);
            return defaults;
        }
        _notices.Clear();
        return Clamp(loaded.Value);
    }

    public AppSettingsModel Clamp(AppSettingsModel settings)
    {
        // WP-6.4 integration fix: a partial/older settings.json may deserialize
        // with missing sections. Fill every section from safe defaults before
        // touching its fields so a legacy file can never crash startup.
        var safe = AppSettingsModel.Default;
        settings = settings with
        {
            General = settings.General ?? safe.General,
            Downloads = settings.Downloads ?? safe.Downloads,
            Connection = settings.Connection ?? safe.Connection,
            Browser = settings.Browser ?? safe.Browser,
            Proxy = settings.Proxy ?? safe.Proxy,
            Security = settings.Security ?? safe.Security,
            Updates = settings.Updates ?? safe.Updates,
            Advanced = settings.Advanced ?? safe.Advanced
        };
        var limits = ResourceLimitsPolicy.Default;
        var notices = new List<SettingsValidationNotice>();
        void Check(bool invalid, string field, string message)
        {
            if (invalid) notices.Add(new SettingsValidationNotice(field, message));
        }

        var downloads = settings.Downloads;
        var maxDownloads = Math.Clamp(downloads.MaxConcurrentDownloads, 1, limits.MaxGlobalConcurrentDownloads);
        Check(maxDownloads != downloads.MaxConcurrentDownloads, "MaxConcurrentDownloads",
            "Concurrent downloads were set to a safe limit.");
        var maxSegments = Math.Clamp(downloads.MaxSegmentsPerDownload, 1, limits.MaxSegmentsPerDownload);
        Check(maxSegments != downloads.MaxSegmentsPerDownload, "MaxSegmentsPerDownload",
            "Segments per download were set to a safe limit.");
        var rps = Math.Clamp((int)Math.Round((double)settings.Advanced.GrabberRequestsPerSecond), 1,
            limits.MaxGrabberRequestsPerSecond);
        Check(rps != settings.Advanced.GrabberRequestsPerSecond, "GrabberRequestsPerSecond",
            "Site request rate was set to a safe limit.");
        var syncMinutes = Math.Max(5, settings.Advanced.PeriodicSyncMinutes);
        Check(syncMinutes != settings.Advanced.PeriodicSyncMinutes, "PeriodicSyncMinutes",
            "Update checks were set to at least every 5 minutes.");
        var maxLog = (int)Math.Clamp(settings.Advanced.MaxLogBytes, 1024, limits.MaxLogTotalBytes);
        Check(maxLog != settings.Advanced.MaxLogBytes, "MaxLogBytes", "Log size was set to a safe limit.");
        var floor = (int)Math.Clamp(settings.Advanced.MinFreeDiskFloorBytes, 1024, limits.MinFreeDiskFloorBytes);
        Check(floor != settings.Advanced.MinFreeDiskFloorBytes, "MinFreeDiskFloorBytes",
            "Free-space floor was set to a safe limit.");

        try
        {
            _guard.AssertNoReparsePointsInPath(Path.GetDirectoryName(Path.GetFullPath(downloads.DefaultSaveFolder))!,
                Path.GetFullPath(downloads.DefaultSaveFolder));
        }
        catch (SecurityException)
        {
            notices.Add(new SettingsValidationNotice("DefaultSaveFolder", "The save folder is not safe."));
        }

        _notices.Clear();
        _notices.AddRange(notices);
        return settings with
        {
            Downloads = downloads with { MaxConcurrentDownloads = maxDownloads, MaxSegmentsPerDownload = maxSegments },
            Advanced = settings.Advanced with
            {
                GrabberRequestsPerSecond = rps, PeriodicSyncMinutes = syncMinutes,
                MaxLogBytes = maxLog, MinFreeDiskFloorBytes = floor
            }
        };
    }

    public Task SaveAsync(AppSettingsModel settings, CancellationToken ct = default)
        => _store.SaveAsync(FileName, "settings", 1, Clamp(settings), ct);

    public async Task ResetToSafeDefaultsAsync(CancellationToken ct = default)
    {
        var defaults = AppSettingsModel.Default;
        await SaveAsync(defaults, ct).ConfigureAwait(false);
        _notices.Clear();
    }
}
