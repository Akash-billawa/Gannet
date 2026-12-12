using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Gannet.Core.Persistence;
using Gannet.Core.Security;
using Gannet.Core.Networking;

namespace Gannet.Core.Engine;

/// <summary>
/// WP-2.1 managed HTTP(S) orchestrator (FEAT-002..004). Wires Phase 1 guards
/// (UrlGuard, TlsPolicyFactory, RedirectPolicy, session headers, filename and
/// path guards, MOTW, redaction) to the Phase 2 segmented engine. Secondary
/// adapters are preserved and routed without touching their implementations.
/// </summary>
public interface IHybridDownloadRouter
{
    Task<DownloadExecutionResult> ExecuteAsync(
        DownloadTransferRequest request,
        IProgress<DownloadProgressEvent>? progress = null,
        CancellationToken ct = default);
}

public sealed class HybridDownloadRouter : IHybridDownloadRouter
{
    private readonly UrlGuard _urlGuard;
    private readonly RedirectPolicy _redirectPolicy;
    private readonly IEphemeralSessionHeaderStore _sessionHeaders;
    private readonly FilenameSanitizer _filenameSanitizer;
    private readonly ISafeFileGuard _fileGuard;
    private readonly ICheckpointJournal _journal;
    private readonly IMotwWriter _motw;
    private readonly IHostThrottleRegistry _throttle;
    private readonly IReadOnlyList<IDownloadBackendAdapter> _secondaryAdapters;
    private readonly NetworkTimeoutPolicy _timeouts;
    private readonly RetryPolicy _retry;
    private readonly RedirectExecutor? _redirectExecutor;
    private readonly HierarchicalBandwidthLimiter? _bandwidth;
    private readonly IDownloadQuotaTracker? _quota;

    public HybridDownloadRouter(
        UrlGuard urlGuard,
        RedirectPolicy redirectPolicy,
        IEphemeralSessionHeaderStore sessionHeaders,
        FilenameSanitizer filenameSanitizer,
        ISafeFileGuard fileGuard,
        ICheckpointJournal journal,
        IMotwWriter motw,
        IHostThrottleRegistry? throttle = null,
        IEnumerable<IDownloadBackendAdapter>? secondaryAdapters = null,
        NetworkTimeoutPolicy? timeouts = null,
        RetryPolicy? retry = null,
        RedirectExecutor? redirectExecutor = null,
        HierarchicalBandwidthLimiter? bandwidth = null,
        IDownloadQuotaTracker? quota = null)
    {
        _urlGuard = urlGuard;
        _redirectPolicy = redirectPolicy;
        _sessionHeaders = sessionHeaders;
        _filenameSanitizer = filenameSanitizer;
        _fileGuard = fileGuard;
        _journal = journal;
        _motw = motw;
        _throttle = throttle ?? new HostThrottleRegistry();
        _secondaryAdapters = secondaryAdapters?.ToArray() ?? Array.Empty<IDownloadBackendAdapter>();
        _timeouts = timeouts ?? NetworkTimeoutPolicy.Default;
        _retry = retry ?? new RetryPolicy();
        _redirectExecutor = redirectExecutor;
        _bandwidth = bandwidth;
        _quota = quota;
    }

    public async Task<DownloadExecutionResult> ExecuteAsync(
        DownloadTransferRequest request,
        IProgress<DownloadProgressEvent>? progress = null,
        CancellationToken ct = default)
    {
        var validation = _urlGuard.Validate(request.SourceUri.OriginalString,
            new UrlValidationContext(UrlSourceKind.UserTypedDirect, request.AllowFtp));
        if (!validation.IsAllowed)
            return new DownloadExecutionResult(DownloadLifecycleState.Failed, null, 0, validation.ErrorCode, validation.Reason);

        var adapter = _secondaryAdapters.FirstOrDefault(a => a.CanHandle(request.SourceUri));
        if (adapter is not null)
            return await adapter.ExecuteAsync(request, progress, ct).ConfigureAwait(false);

        var finalName = _filenameSanitizer.Sanitize(request.FileName).SafeFileName;
        var finalPath = Path.Combine(request.DestinationDirectory, finalName);
        var partPath = finalPath + ".rdmpart";

        try
        {
            using var handler = TlsPolicyFactory.CreateHardenedHandler(_urlGuard,
                new UrlValidationContext(UrlSourceKind.UserTypedDirect, request.AllowFtp));
            handler.ConnectTimeout = _timeouts.ConnectTimeout;
            using var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };

            var probe = await ProbeAsync(http, request.SourceUri, ct).ConfigureAwait(false);
            var preflight = new PartFileWriter(_fileGuard, _journal);
            var disk = preflight.CheckDiskAndFilesystem(request.DestinationDirectory, probe.TotalBytes ?? 0);
            if (disk.Fat32FileSizeLimitExceeded || disk.InsufficientDiskSpace)
            {
                await preflight.DisposeAsync().ConfigureAwait(false);
                return new DownloadExecutionResult(DownloadLifecycleState.Failed, null, 0,
                    disk.Fat32FileSizeLimitExceeded ? "ERR_FAT32_FILE_LIMIT" : "ERR_INSUFFICIENT_DISK", disk.Reason);
            }

            var effective = _throttle.GetEffectiveMaxSegments(request.SourceUri.Host,
                ResourceLimitsPolicy.Default.MaxSegmentsPerDownload);
            var (resumeOffset, verifiedHash) = await TryGetVerifiedResumeAsync(
                partPath, request.DownloadId, probe, ct).ConfigureAwait(false);
            var scheduler = new SegmentScheduler(probe.TotalBytes ?? -1, probe.SupportsRanges, effective,
                initialConfirmedOffset: resumeOffset);
            await preflight.OpenAsync(request.DestinationDirectory, partPath, probe.TotalBytes ?? 0, true, ct).ConfigureAwait(false);

            try
            {
                await RunWorkersAsync(http, request, probe, scheduler, preflight, effective, progress, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException pause)
            {
                await preflight.FlushAllAsync(CancellationToken.None).ConfigureAwait(false);
                var isQuota = pause.Message.Contains("ERR_QUOTA_EXCEEDED", StringComparison.Ordinal);
                return new DownloadExecutionResult(DownloadLifecycleState.Paused, partPath,
                    scheduler.Snapshot().Sum(s => Math.Max(0, s.ConfirmedOffset - s.StartOffset)),
                    isQuota ? "ERR_QUOTA_EXCEEDED" : null, null,
                    isQuota ? "QuotaReached" : null);
            }
            finally { await preflight.DisposeAsync().ConfigureAwait(false); }

            var verifier = new IntegrityVerifier(_fileGuard, _motw);
            var snapshots = scheduler.Snapshot().Select(s => new SegmentSnapshot(s.SegmentIndex, s.StartOffset, s.EndOffset, s.ConfirmedOffset)).ToArray();
            // A fully verified resumed part gets an independent finalization
            // hash check even when the caller supplied no integrity expectation.
            var expectation = request.Integrity ?? (verifiedHash is not null
                ? new IntegrityExpectation(HashAlgorithmKind.Sha256, verifiedHash) : null);
            var result = await verifier.FinalizeAsync(request.DestinationDirectory, partPath, finalPath,
                probe.TotalBytes ?? 0, snapshots, expectation, request.SourceUri,
                DestinationCollisionPolicy.AutoRename, ct).ConfigureAwait(false);
            _sessionHeaders.PurgeDownload(request.DownloadId);
            return result.Succeeded
                ? new DownloadExecutionResult(DownloadLifecycleState.Completed, result.FinalFilePath, probe.TotalBytes ?? 0)
                : new DownloadExecutionResult(DownloadLifecycleState.Failed, null, 0, result.ErrorCode, result.Reason);
        }
        finally { _sessionHeaders.PurgeDownload(request.DownloadId); }
    }

    /// <summary>
    /// Resume only when the partial file can be tied to this download id and
    /// server representation AND its persisted bytes hash to a durable
    /// checkpoint. Physical length by itself is never evidence of progress.
    /// Anything untrusted is deleted so the transfer restarts from zero.
    /// </summary>
    private async Task<(long Offset, string? Hash)> TryGetVerifiedResumeAsync(
        string partPath, Guid downloadId, ProbeResult probe, CancellationToken ct)
    {
        if (!File.Exists(partPath)) return (0, null);
        try
        {
            var replay = await _journal.ReplayAsync(ct).ConfigureAwait(false);
            // Segmented partial state is not trusted; only a single verified
            // contiguous range can be resumed safely.
            if (replay.Entries.Count == 1
                && replay.Entries.TryGetValue((downloadId, 0), out var entry)
                && entry.Offset > 0
                && entry.Offset <= (probe.TotalBytes ?? 0)
                && !string.IsNullOrWhiteSpace(entry.EntityTag)
                && string.Equals(entry.EntityTag, probe.ETag, StringComparison.Ordinal)
                && !string.IsNullOrWhiteSpace(entry.ContentHash))
            {
                var length = new FileInfo(partPath).Length;
                if (length == entry.Offset)
                {
                    var actual = Convert.ToHexString(
                        SHA256.HashData(await File.ReadAllBytesAsync(partPath, ct).ConfigureAwait(false)));
                    if (string.Equals(actual, entry.ContentHash, StringComparison.OrdinalIgnoreCase))
                        return (entry.Offset, length == probe.TotalBytes ? actual : null);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Unreadable part or journal => untrusted; fall through to discard.
        }
        try { File.Delete(partPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new IOException("Cannot discard untrusted partial download state.", ex);
        }
        return (0, null);
    }

    private sealed record ProbeResult(long? TotalBytes, bool SupportsRanges, string? ETag, string? LastModified);

    private async Task<ProbeResult> ProbeAsync(HttpClient http, Uri uri, CancellationToken ct)
    {
        long? total = null; bool ranges = false; string? etag = null; string? lastModified = null;
        using (var head = new HttpRequestMessage(HttpMethod.Head, uri))
        {
            var response = await http.SendAsync(head, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                var headLength = response.Content.Headers.ContentLength;
                if (headLength is > 0) total = headLength; // 0 from a HEAD body must be treated as unknown
                ranges = response.Headers.AcceptRanges?.Any(v => v.Equals("bytes", StringComparison.OrdinalIgnoreCase)) == true;
                etag = response.Headers.ETag?.Tag;
                lastModified = response.Content.Headers.LastModified?.ToString("R");
            }
        }
        if (total is null || !ranges)
        {
            using var get = new HttpRequestMessage(HttpMethod.Get, uri);
            get.Headers.Range = new RangeHeaderValue(0, 0);
            var response = await http.SendAsync(get, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.PartialContent)
            {
                ranges = true;
                var cr = response.Content.Headers.ContentRange;
                if (cr?.Length.HasValue == true) total = cr.Length.Value;
                etag ??= response.Headers.ETag?.Tag;
            }
            else
            {
                ranges = false;
                var getLength = response.Content.Headers.ContentLength;
                if (total is null or 0 && getLength is > 0) total = getLength;
            }
        }
        return new ProbeResult(total, ranges, etag, lastModified);
    }

    private async Task RunWorkersAsync(HttpClient http, DownloadTransferRequest request, ProbeResult probe,
        SegmentScheduler scheduler, PartFileWriter writer, int maxSegments,
        IProgress<DownloadProgressEvent>? progress, CancellationToken ct)
    {
        var workers = Enumerable.Range(0, Math.Max(1, Math.Min(maxSegments, probe.SupportsRanges ? maxSegments : 1)))
            .Select(_ => RunWorkerAsync(http, request, probe, scheduler, writer, progress, ct))
            .ToArray();
        var results = await Task.WhenAll(workers).ConfigureAwait(false);
        if (results.Any(throttled => throttled))
        {
            // HTTP 429/503 on secondary connections: host cooldown is recorded and the
            // transfer degrades to one clean single-stream pass instead of failing.
            scheduler.DisableSegmentationAndReset();
            await RunWorkerAsync(http, request, probe, scheduler, writer, progress, ct).ConfigureAwait(false);
        }
    }

    private async Task<HttpResponseMessage> SendWithRetryAsync(HttpClient http, HttpRequestMessage message,
        Guid downloadId, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return _redirectExecutor is not null
                    ? await _redirectExecutor.SendAsync(http, message, downloadId, ct).ConfigureAwait(false)
                    : await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException && attempt <= RetryPolicy.MaxRetries)
            {
                var decision = _retry.Evaluate(attempt, ex, callerCancellation: ct);
                if (!decision.ShouldRetry) throw;
                await Task.Delay(decision.Delay, ct).ConfigureAwait(false);
            }
        }
    }

    private async Task<bool> RunWorkerAsync(HttpClient http, DownloadTransferRequest request, ProbeResult probe,
        SegmentScheduler scheduler, PartFileWriter writer, IProgress<DownloadProgressEvent>? progress, CancellationToken ct)
    {
        while (!scheduler.AllComplete)
        {
            SegmentAssignment? segment = null;
            // Try to steal fresh work when this worker needs it; if none exists, re-read snapshot.
            if (!scheduler.TryClaimOrStealSegment(ResourceLimitsPolicy.Default.MaxSegmentsPerDownload, out segment)
                && !scheduler.TryTakeSegment(out segment))
                break;

            var (range, ifRange) = ResumeValidator.BuildResumeHeaders(segment!.ConfirmedOffset,
                segment.EndOffset >= 0 ? segment.EndOffset : null, probe.ETag, probe.LastModified);
            using var message = new HttpRequestMessage(HttpMethod.Get, request.SourceUri);
            // Cross-subsystem seam fix (WP-6.4): apply the RAM-only, origin-bound
            // browser headers captured by BrowserBridge before every segment GET.
            _sessionHeaders.TryUseOriginHeaders(request.DownloadId, request.SourceUri,
                (ReadOnlySpan<byte> cookie, ReadOnlySpan<byte> authorization) =>
                {
                    if (!cookie.IsEmpty)
                        message.Headers.TryAddWithoutValidation("Cookie", Encoding.UTF8.GetString(cookie));
                    if (!authorization.IsEmpty)
                        message.Headers.TryAddWithoutValidation("Authorization", Encoding.UTF8.GetString(authorization));
                });
            if (scheduler.SegmentationEnabled)
            {
                message.Headers.Range = new RangeHeaderValue(segment.ConfirmedOffset,
                    segment.EndOffset >= 0 ? segment.EndOffset : null);
                if (ifRange is not null) message.Headers.TryAddWithoutValidation("If-Range", ifRange);
            }

            using var response = await SendWithRetryAsync(http, message, request.DownloadId, ct).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
            {
                _throttle.RecordThrottleEvent(request.SourceUri.Host,
                    ResourceLimitsPolicy.Default.MaxSegmentsPerDownload);
                scheduler.CompleteSegment(segment.SegmentIndex);
                return true;
            }

            var outcome = ResumeValidator.Validate(response.StatusCode,
                response.Content.Headers.ContentRange?.ToString(), response.Headers.ETag?.Tag,
                segment.ConfirmedOffset, probe.TotalBytes ?? 0, probe.ETag);
            if (outcome != ResumeValidationOutcome.ValidPartialResume && outcome != ResumeValidationOutcome.RestartFromBeginningRequired)
                throw new IOException($"Resume validation failed: {outcome}");
            if (outcome == ResumeValidationOutcome.RestartFromBeginningRequired)
            {
                await _journal.RecordSegmentResetAsync(request.DownloadId, segment.SegmentIndex, ct).ConfigureAwait(false);
                segment = segment with { ConfirmedOffset = segment.StartOffset };
            }

            var end = scheduler.GetCurrentEndOffset(segment.SegmentIndex); // re-check after every handoff
            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            var buffer = new byte[64 * 1024];
            var offset = segment.ConfirmedOffset;
            while (true)
            {
                var currentEnd = scheduler.GetCurrentEndOffset(segment.SegmentIndex);
                if (currentEnd >= 0 && offset > currentEnd) break; // donor was shrunk by a stealer
                var allowed = buffer.Length;
                if (currentEnd >= 0) allowed = (int)Math.Min(allowed, currentEnd - offset + 1);
                if (allowed <= 0) break;
                if (_bandwidth is not null)
                    await _bandwidth.ThrottleReadAsync(request.DownloadId, null, buffer.Length, ct).ConfigureAwait(false);
                if (_quota is not null && _quota.CheckAndConsume(buffer.Length).QuotaExceeded)
                    throw new OperationCanceledException("ERR_QUOTA_EXCEEDED");
                var read = await StreamReadTimeout.ReadWithInactivityTimeoutAsync(
                    stream, buffer.AsMemory(0, allowed), ct).ConfigureAwait(false);
                if (read == 0) break;
                await writer.WriteSegmentAsync(request.DownloadId, segment.SegmentIndex, offset,
                    buffer.AsMemory(0, read), probe.ETag, false, ct).ConfigureAwait(false);
                offset += read;
                scheduler.UpdateProgress(segment.SegmentIndex, offset);
                progress?.Report(new DownloadProgressEvent(request.DownloadId,
                    scheduler.Snapshot().Sum(s => Math.Max(0, s.ConfirmedOffset - s.StartOffset)),
                    probe.TotalBytes, scheduler.Snapshot().Count, DownloadLifecycleState.Running));
            }
            scheduler.CompleteSegment(segment.SegmentIndex);
            if (scheduler.GetCurrentEndOffset(segment.SegmentIndex) < 0) break;
        }
        return false;
    }
}
