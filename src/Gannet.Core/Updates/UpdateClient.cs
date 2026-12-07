using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Gannet.Core.Networking;
using Gannet.Core.Persistence;
using Gannet.Core.Security;

namespace Gannet.Core.Updates;

public sealed class UpdateClient : IUpdateClient
{
    private const string StateFileName = "update_state.json";
    private const long DiskSpaceMarginBytes = 64 * 1024;
    private readonly UpdateVerifier _verifier;
    private readonly IAtomicJsonStore _store;
    private readonly TimeProvider _time;
    private readonly HttpClient _client;
    private readonly bool _ownsClient;
    private readonly RedirectExecutor _redirects;
    private readonly ISafeFileGuard _guard;
    private readonly Func<string, long> _availableDiskSpace;
    private readonly TimeSpan _manifestTimeout;
    private UpdatePolicyState _policy = UpdatePolicyState.Default;

    public UpdateClient(UpdateVerifier verifier, IAtomicJsonStore store, HttpClient? client = null,
        TimeProvider? timeProvider = null, ISafeFileGuard? guard = null)
        : this(verifier, store, client, timeProvider, guard, null, null) { }

    internal UpdateClient(UpdateVerifier verifier, IAtomicJsonStore store, HttpClient? client,
        TimeProvider? timeProvider, ISafeFileGuard? guard, UpdatePolicyState? initialPolicy,
        Func<string, long>? availableDiskSpaceProvider = null, TimeSpan? manifestTimeout = null)
    {
        _verifier = verifier;
        _store = store;
        _time = timeProvider ?? TimeProvider.System;
        _ownsClient = client is null;
        _client = client ?? new HttpClient(TlsPolicyFactory.CreateHardenedHandler(new UrlGuard(),
            new UrlValidationContext(UrlSourceKind.UserTypedDirect)), disposeHandler: true);
        _redirects = new RedirectExecutor(new RedirectPolicy(), new EphemeralSessionHeaderStore());
        _guard = guard ?? new SafeFileGuard();
        _availableDiskSpace = availableDiskSpaceProvider ?? DefaultAvailableDiskSpace;
        _manifestTimeout = manifestTimeout is { } t && t > TimeSpan.Zero ? t : TimeSpan.FromSeconds(30);
        if (initialPolicy is not null) _policy = initialPolicy;
    }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        var loaded = await _store.LoadAsync<UpdatePolicyState>(StateFileName, ct).ConfigureAwait(false);
        if (loaded.Status == StoreLoadStatus.Valid && loaded.Value is not null) _policy = loaded.Value;
    }

    public UpdatePolicyState Policy => _policy;

    public async Task SetAutoCheckEnabledAsync(bool enabled, CancellationToken ct = default)
    {
        _policy = _policy with { AutoCheckEnabled = enabled };
        await PersistAsync(ct).ConfigureAwait(false);
    }

    public bool ShouldRunScheduledCheck(DateTimeOffset nowUtc)
    {
        if (!_policy.AutoCheckEnabled) return false;
        if (_policy.LastCheckedUtc is null) return true;
        return nowUtc - _policy.LastCheckedUtc.Value >= TimeSpan.FromDays(_policy.CheckIntervalDays);
    }

    public async Task SnoozeUpdateAsync(SemanticVersion version, TimeSpan? duration = null,
        CancellationToken ct = default)
    {
        _policy = _policy with
        {
            SnoozedVersion = version.ToString(),
            SnoozeUntilUtc = _time.GetUtcNow() + (duration ?? TimeSpan.FromDays(7))
        };
        await PersistAsync(ct).ConfigureAwait(false);
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(Uri manifestUrl, string currentVersion,
        bool isManualCheck = false, CancellationToken ct = default)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(_manifestTimeout);
        var effectiveCt = timeoutCts.Token;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, manifestUrl);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            request.Headers.TryAddWithoutValidation("User-Agent",
                "Gannet-Updater/" + (SemanticVersion.TryParse(currentVersion, out var v) ? v.ToString() : "0.0.0"));

            using var response = await _redirects.SendAsync(_client, request, Guid.NewGuid(), effectiveCt).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return new UpdateCheckResult(UpdateCheckOutcome.Failed, null, "ERR_SERVER_UNAVAILABLE",
                    "The update service is unavailable.");
            var json = await response.Content.ReadAsStringAsync(effectiveCt).ConfigureAwait(false);
            var envelope = JsonSerializer.Deserialize<SignedUpdateEnvelope>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });
            if (envelope is null)
                return new UpdateCheckResult(UpdateCheckOutcome.Failed, null, "ERR_UPDATE_SIGNATURE_INVALID",
                    "The update description could not be read.");

            var result = await _verifier.VerifyAsync(envelope, currentVersion, "stable", effectiveCt).ConfigureAwait(false);
            var now = _time.GetUtcNow();
            if (result.Outcome == UpdateCheckOutcome.UpdateAvailable && !isManualCheck
                && string.Equals(_policy.SnoozedVersion, result.Manifest?.Version, StringComparison.OrdinalIgnoreCase)
                && _policy.SnoozeUntilUtc is { } until && now < until)
                result = result with { Outcome = UpdateCheckOutcome.Snoozed };

            // The opt-in toggle can be flipped by another surface (Updates page,
            // Settings) while this request is in flight, so re-read the policy
            // before stamping the timestamp. A check never rewrites the user's
            // AutoCheckEnabled choice from a stale in-memory copy.
            var persisted = await _store.LoadAsync<UpdatePolicyState>(StateFileName, ct).ConfigureAwait(false);
            var latest = persisted.Status == StoreLoadStatus.Valid && persisted.Value is not null
                ? persisted.Value
                : _policy;
            _policy = latest with { LastCheckedUtc = now };
            await PersistAsync(ct).ConfigureAwait(false);
            return result;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (OperationCanceledException)
        {
            return new UpdateCheckResult(UpdateCheckOutcome.Failed, null, "ERR_SERVER_UNAVAILABLE",
                "The update service is unavailable.");
        }
        catch (Exception)
        {
            return new UpdateCheckResult(UpdateCheckOutcome.Failed, null, "ERR_SERVER_UNAVAILABLE",
                "The update service is unavailable.");
        }
    }

    public async Task<StagedUpdateResult> DownloadAndStageUpdateAsync(UpdateManifest manifest, Uri installerUri,
        string stagingRoot, CancellationToken ct = default)
    {
        var result = await DownloadAndStageUpdateAsync(manifest, installerUri, stagingRoot,
            requirePublisherSignature: true, progress: null, ct: ct).ConfigureAwait(false);
        return new StagedUpdateResult(result.IsSuccess, result.StagedPath, result.ErrorCode, result.Reason);
    }

    public async Task<UpdateDownloadResult> DownloadAndStageUpdateAsync(UpdateManifest manifest, Uri installerUri,
        string stagingRoot, bool requirePublisherSignature, IProgress<UpdateProgress>? progress,
        CancellationToken ct = default, bool resume = true)
    {
        var finalPath = _guard.ValidatePathWithinRoot(stagingRoot,
            Path.Combine(stagingRoot, "update-" + manifest.Version + ".exe"));
        var stagedPart = finalPath + ".rdmpart";

        long existingPartLength = 0;
        if (Directory.Exists(stagingRoot))
        {
            _guard.AssertNoReparsePointsInPath(stagingRoot, stagedPart);
            if (!resume)
            {
                TryDelete(stagedPart);
            }
            else
            {
                var partInfo = new FileInfo(stagedPart);
                if (partInfo.Exists)
                {
                    if (partInfo.Length > 0 && partInfo.Length < manifest.InstallerSizeBytes)
                        existingPartLength = partInfo.Length;
                    else
                        TryDelete(stagedPart);
                }
            }
        }

        var requiredRemaining = Math.Max(0L, manifest.InstallerSizeBytes - existingPartLength);
        var requiredWithMargin = requiredRemaining + DiskSpaceMarginBytes;
        var availableBytes = _availableDiskSpace(stagingRoot);
        if (availableBytes < requiredWithMargin)
        {
            const string msg = "There is not enough free disk space to download the update.";
            progress?.Report(new UpdateProgress(UpdateStage.Failed, existingPartLength,
                manifest.InstallerSizeBytes > 0 ? manifest.InstallerSizeBytes : null, 0, null, msg));
            return new UpdateDownloadResult(false, null, "ERR_DISK_FULL", msg,
                Verification: null, FinalUrl: null, Resumed: false, Restarted: false,
                RequiredBytes: requiredWithMargin, AvailableBytes: availableBytes);
        }

        Directory.CreateDirectory(stagingRoot);
        _guard.AssertNoReparsePointsInPath(stagingRoot, stagedPart);

        long totalBytesWritten = existingPartLength;
        var resumed = false;
        var restarted = false;
        string? finalUrl = null;
        long? totalBytes = null;

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, installerUri);
            if (resume && existingPartLength > 0)
            {
                request.Headers.Range = new RangeHeaderValue(existingPartLength, null);
            }

            using var response = await _redirects.SendAsync(_client, request, Guid.NewGuid(), ct).ConfigureAwait(false);
            finalUrl = response.RequestMessage?.RequestUri?.ToString() ?? installerUri.ToString();

            if (!response.IsSuccessStatusCode)
            {
                if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
                    TryDelete(stagedPart);
                var msg = $"Update server returned HTTP {(int)response.StatusCode}.";
                progress?.Report(new UpdateProgress(UpdateStage.Failed, totalBytesWritten, totalBytes, 0, null, msg));
                return new UpdateDownloadResult(false, null, "ERR_SERVER_UNAVAILABLE", msg,
                    null, finalUrl, false, false);
            }

            FileMode fileMode;
            string? startMessage = null;
            if (existingPartLength > 0 && response.StatusCode == HttpStatusCode.PartialContent)
            {
                var contentRange = response.Content.Headers.ContentRange;
                if (contentRange is { From: var from } && from == existingPartLength)
                {
                    resumed = true;
                    fileMode = FileMode.Append;
                    totalBytes = contentRange.Length
                        ?? (response.Content.Headers.ContentLength is { } cl ? existingPartLength + cl : null);
                }
                else if (contentRange is { From: 0 })
                {
                    restarted = true;
                    existingPartLength = 0;
                    totalBytesWritten = 0;
                    fileMode = FileMode.Create;
                    totalBytes = contentRange.Length ?? response.Content.Headers.ContentLength;
                    startMessage = "Server restarted download from the beginning.";
                }
                else
                {
                    const string msg = "Server returned an unexpected content range.";
                    progress?.Report(new UpdateProgress(UpdateStage.Failed, totalBytesWritten, null, 0, null, msg));
                    return new UpdateDownloadResult(false, null, "ERR_SERVER_UNAVAILABLE", msg,
                        null, finalUrl, false, false);
                }
            }
            else if (existingPartLength > 0)
            {
                restarted = true;
                existingPartLength = 0;
                totalBytesWritten = 0;
                fileMode = FileMode.Create;
                totalBytes = response.Content.Headers.ContentLength;
                startMessage = "Server ignored Range request; restarting download from the beginning.";
            }
            else
            {
                fileMode = FileMode.Create;
                totalBytes = response.Content.Headers.ContentLength;
            }

            progress?.Report(new UpdateProgress(UpdateStage.Downloading, totalBytesWritten, totalBytes, 0, null, startMessage));

            var startTick = Stopwatch.GetTimestamp();
            long sessionBytes = 0;

            await using (var output = new FileStream(stagedPart, fileMode, FileAccess.Write, FileShare.None,
                64 * 1024, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await using var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                var buffer = new byte[64 * 1024];
                while (true)
                {
                    var read = await input.ReadAsync(buffer, ct).ConfigureAwait(false);
                    if (read == 0) break;
                    if (totalBytesWritten + read > manifest.InstallerSizeBytes) break;

                    await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    totalBytesWritten += read;
                    sessionBytes += read;

                    if (progress is not null)
                    {
                        var elapsedSeconds = Stopwatch.GetElapsedTime(startTick).TotalSeconds;
                        var speed = elapsedSeconds > 0 ? sessionBytes / elapsedSeconds : 0;
                        var timeLeft = totalBytes is { } tb && speed > 0 && tb >= totalBytesWritten
                            ? TimeSpan.FromSeconds((tb - totalBytesWritten) / speed)
                            : (TimeSpan?)null;
                        progress.Report(new UpdateProgress(UpdateStage.Downloading, totalBytesWritten, totalBytes,
                            speed, timeLeft));
                    }
                }
                await output.FlushAsync(ct).ConfigureAwait(false);
            }

            progress?.Report(new UpdateProgress(UpdateStage.Verifying, totalBytesWritten, totalBytes, 0, null));
            var (verified, verificationDetails) = await _verifier.VerifyStagedInstallerWithDetailsAsync(
                manifest, stagedPart, stagingRoot, requirePublisherSignature, ct).ConfigureAwait(false);
            if (!verified.IsSuccess)
            {
                TryDelete(stagedPart);
                progress?.Report(new UpdateProgress(UpdateStage.Failed, totalBytesWritten, totalBytes, 0, null, verified.Reason));
                return new UpdateDownloadResult(false, null, verified.ErrorCode, verified.Reason,
                    verificationDetails, finalUrl, resumed, restarted);
            }

            _guard.SafeAtomicMove(stagingRoot, stagedPart, finalPath, overwrite: true);
            progress?.Report(new UpdateProgress(UpdateStage.ReadyToInstall, totalBytesWritten, totalBytes, 0, null));
            return new UpdateDownloadResult(true, finalPath, null, null,
                verificationDetails, finalUrl, resumed, restarted);
        }
        catch (OperationCanceledException)
        {
            progress?.Report(new UpdateProgress(UpdateStage.Cancelled, totalBytesWritten, totalBytes, 0, null));
            throw;
        }
        catch (Exception ex)
        {
            if (!resume || (File.Exists(stagedPart) && new FileInfo(stagedPart).Length == 0))
                TryDelete(stagedPart);
            var errorCode = ex is InvalidOperationException && ex.Message.StartsWith("ERR_", StringComparison.Ordinal)
                ? ex.Message
                : "ERR_SERVER_UNAVAILABLE";
            progress?.Report(new UpdateProgress(UpdateStage.Failed, totalBytesWritten, totalBytes, 0, null, ex.Message));
            return new UpdateDownloadResult(false, null, errorCode, ex.Message,
                null, finalUrl, resumed, restarted);
        }
    }

    public Task<UpdateVerificationResult> VerifyStagedInstallerAsync(UpdateManifest manifest, string stagedPath,
        string stagingRoot, bool requirePublisherSignature, CancellationToken ct = default)
        => _verifier.VerifyStagedInstallerDetailedAsync(manifest, stagedPath, stagingRoot, requirePublisherSignature, ct);

    private static long DefaultAvailableDiskSpace(string stagingRoot)
    {
        var root = Path.GetPathRoot(Path.GetFullPath(stagingRoot));
        if (string.IsNullOrEmpty(root)) return long.MaxValue;
        return new DriveInfo(root).AvailableFreeSpace;
    }

    private Task PersistAsync(CancellationToken ct)
        => _store.SaveAsync(StateFileName, "update-state", 1, _policy, ct);

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
