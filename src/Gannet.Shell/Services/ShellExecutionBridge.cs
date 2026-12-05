using System.IO;
using System.Security.Cryptography;
using Gannet.Core.Diagnostics;
using Gannet.Core.Engine;
using Gannet.Core.Errors;
using Gannet.Core.I18n;
using Gannet.Core.Networking;
using Gannet.Core.Queues;
using Gannet.Core.Schedules;
using Gannet.Core.Security;
using Gannet.Core.SiteGrabber;

namespace Gannet.Shell.Services;

public sealed record HardenedTransferResult(
    bool Success, string? ErrorCode, string? UserMessage, string? FinalFilePath,
    string? Sha256Hex, int? ZoneId);

/// <summary>WP-M3b: testable bridge from Shell UI to the hardened Core execution backbone.</summary>
public sealed class ShellExecutionBridge
{
    private readonly ShellCoreServices _core;
    public ShellExecutionBridge(ShellCoreServices core) => _core = core;

    public async Task<HardenedTransferResult> ExecuteHardenedTransferAsync(Uri url, string fileName,
        long? expectedTotalBytes = null, Guid? downloadId = null, bool allowFtp = false,
        CancellationToken ct = default)
    {
        // Plain FTP must be gated BEFORE UrlGuard so the user always receives the
        // actionable unencrypted-protocol warning, never an opaque scheme error.
        if (url.Scheme == "ftp" && !allowFtp)
            return Failure("ERR_UNENCRYPTED_FTP_WARNING");
        var validation = _core.UrlGuard.Validate(url.OriginalString,
            new UrlValidationContext(UrlSourceKind.UserTypedDirect, allowFtp));
        if (!validation.IsAllowed || validation.NormalizedUri is null)
            return Failure(validation.ErrorCode ?? "ERR_INVALID_URL");

        var id = downloadId ?? Guid.NewGuid();
        var match = _core.Categories.Match(fileName, null);
        var destination = _core.Categories.BuildSafeFolder(match.CategoryName, _core.Options.DataRootPath);
        Directory.CreateDirectory(destination);
        var request = new DownloadTransferRequest(id, validation.NormalizedUri, destination, fileName,
            expectedTotalBytes);
        _core.Requests[id] = request;
        try
        {
            var result = await _core.Router.ExecuteAsync(request, null, ct).ConfigureAwait(false);
            if (result.State != DownloadLifecycleState.Completed || result.FinalFilePath is null)
                return Failure(result.ErrorCode ?? "ERR_TRANSFER_FAILED");

            var hash = Convert.ToHexString(SHA256.HashData(
                await File.ReadAllBytesAsync(result.FinalFilePath, ct).ConfigureAwait(false)));
            var zone = await new MotwWriter().ReadZoneIdAsync(result.FinalFilePath, ct).ConfigureAwait(false);
            return new HardenedTransferResult(true, null, null, result.FinalFilePath, hash, zone);
        }
        finally
        {
            _core.SessionHeaders.PurgeDownload(id);
            _core.Requests.TryRemove(id, out _);
        }
    }

    public Task<DownloadQueueDefinition> CreateQueueAsync(string name, QueuePolicy? policy = null,
        CancellationToken ct = default) => _core.Queues.CreateQueueAsync(name, policy, ct);

    public Task EnqueueAsync(Guid queueId, Guid downloadId, CancellationToken ct = default)
        => _core.Queues.EnqueueAsync(queueId, downloadId, QueueItemPriority.Normal, ct);

    public Task StartQueueAsync(Guid queueId, CancellationToken ct = default)
        => _core.Queues.StartQueueAsync(queueId, ct);

    public Task StopQueueAsync(Guid queueId, CancellationToken ct = default)
        => _core.Queues.StopQueueAsync(queueId, ct);

    public Task MoveItemAsync(Guid queueId, Guid downloadId, int index, CancellationToken ct = default)
        => _core.Queues.MoveItemAsync(queueId, downloadId, index, ct);

    public Task SetItemPriorityAsync(Guid queueId, Guid downloadId, QueueItemPriority priority,
        CancellationToken ct = default)
        => _core.Queues.SetItemPriorityAsync(queueId, downloadId, priority, ct);

    public void UpdateQueueBandwidthCap(Guid queueId, long bytesPerSecond)
        => _core.Bandwidth.GetOrCreateQueueLimiter(queueId).SetLimitBytesPerSecond(bytesPerSecond);

    public Task<ScheduleDefinition> CreateScheduleAsync(ScheduleDefinition schedule, CancellationToken ct = default)
        => _core.Schedules.CreateScheduleAsync(schedule, ct);

    public IReadOnlyList<MissedRunNotice> MissedRuns() => _core.Schedules.GetPendingMissedRunNotices();

    public Task AcknowledgeMissedRunAsync(Guid noticeId, bool runNow = false, CancellationToken ct = default)
        => _core.Schedules.AcknowledgeMissedRunAsync(noticeId, runNow, ct);

    public Task NotifySystemResumedAsync(CancellationToken ct = default)
        => _core.Schedules.NotifySystemResumedAsync(ct);

    public Task<GrabberPreviewPlan> DiscoverAsync(Uri seed, CancellationToken ct = default)
        => _core.Grabber.DiscoverAsync(seed,
            new GrabberScopeOptions(MaxDepth: 2, MaxFiles: 100, MaxRequestsPerSecond: 4),
            new GrabberFilterOptions(), null, ct);

    public Task<GrabberExecutionResult> ExecutePlanAsync(GrabberPreviewPlan plan, CancellationToken ct = default)
        => _core.Grabber.ExecutePlanAsync(plan, new GrabberExecutionOptions(), null, ct);

    public Task<Gannet.Core.Updates.UpdateCheckResult> CheckForUpdatesAsync(Uri manifestUrl,
        string currentVersion, bool isManualCheck = false, CancellationToken ct = default)
        => _core.Updates.CheckForUpdatesAsync(manifestUrl, currentVersion, isManualCheck, ct);

    public Task SnoozeUpdateAsync(Gannet.Core.Updates.SemanticVersion version, TimeSpan? duration = null,
        CancellationToken ct = default)
        => _core.Updates.SnoozeUpdateAsync(version, duration, ct);

    private static HardenedTransferResult Failure(string code)
    {
        var presentation = ShellErrorPresenter.Present(errorCode: code);
        return new HardenedTransferResult(false, code, presentation.Message, null, null, null);
    }
}
