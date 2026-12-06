using Gannet.Core.Engine;
using Gannet.Core.Networking;
using Gannet.Core.Security;

namespace Gannet.Core.MediaCapture;

/// <summary>End-to-end bounded media inspection and capture orchestrator.</summary>
public sealed class MediaCaptureCoordinator : IMediaCaptureCoordinator
{
    private readonly UrlGuard _guard;
    private readonly UrlValidationContext _context;
    private readonly HttpClient _client;
    private readonly bool _ownsClient;
    private readonly RedirectExecutor _redirects;
    private readonly HlsManifestParser _hls;
    private readonly DashManifestParser _dash;
    private readonly DrmDetectionPolicy _drm;
    private readonly IFfmpegRemuxer _remuxer;
    private readonly IHybridDownloadRouter? _router;
    private readonly FilenameSanitizer _sanitizer = new();

    public MediaCaptureCoordinator(IFfmpegRemuxer? remuxer = null, IHybridDownloadRouter? router = null,
        HttpClient? client = null, UrlGuard? guard = null, IMotwWriter? motw = null,
        ISafeFileGuard? fileGuard = null)
        : this(remuxer, router, client, guard, motw, fileGuard, null) { }

    internal MediaCaptureCoordinator(IFfmpegRemuxer? remuxer, IHybridDownloadRouter? router,
        HttpClient? client, UrlGuard? guard, IMotwWriter? motw, ISafeFileGuard? fileGuard,
        UrlValidationContext? context)
    {
        _guard = guard ?? new UrlGuard();
        _context = context ?? new UrlValidationContext(UrlSourceKind.BrowserCaptured);
        _client = client ?? new HttpClient(TlsPolicyFactory.CreateHardenedHandler(_guard, _context), disposeHandler: true);
        _ownsClient = client is null;
        _redirects = new RedirectExecutor(new RedirectPolicy(_guard), new EphemeralSessionHeaderStore());
        _hls = new HlsManifestParser(null, _context);
        _dash = new DashManifestParser(null, _context);
        _drm = new DrmDetectionPolicy(_guard);
        _remuxer = remuxer ?? new FfmpegRemuxer(string.Empty, string.Empty);
        _router = router;
        _ = fileGuard;
        _ = motw;
    }

    public async Task<MediaInspectionResult> InspectAsync(Uri sourceUri,
        UrlSourceKind sourceKind = UrlSourceKind.BrowserCaptured, CancellationToken ct = default)
    {
        var validation = _guard.Validate(sourceUri?.ToString(), _context with { Source = sourceKind });
        if (!validation.IsAllowed || validation.NormalizedUri is null)
            return MediaInspectionResult.Failed(validation.ErrorCode ?? "ERR_INVALID_URL",
                "This media address is not allowed.");

        var fetched = await FetchAsync(validation.NormalizedUri, ct).ConfigureAwait(false);
        if (fetched.ErrorCode is not null) return MediaInspectionResult.Failed(fetched.ErrorCode, fetched.Reason!);

        var uri = validation.NormalizedUri;
        var text = System.Text.Encoding.UTF8.GetString(fetched.Bytes);
        var isManifest = IsManifest(fetched.ContentType, uri, text);
        if (isManifest)
        {
            var scheme = uri.AbsolutePath.EndsWith(".mpd", StringComparison.OrdinalIgnoreCase)
                ? "dash" : "hls";
            if (scheme == "dash" && !text.Contains("<MPD", StringComparison.OrdinalIgnoreCase)) scheme = "hls";

            var drm = scheme == "dash" ? _drm.InspectDash(text) : _drm.InspectHls(text, uri);
            if (drm.IsProtected) return MediaInspectionResult.DrmBlocked(drm.Scheme, drm.UserMessage);
            if (drm.IsInvalid) return MediaInspectionResult.Failed(drm.ErrorCode ?? "ERR_MANIFEST_INVALID", drm.UserMessage!);

            if (scheme == "dash")
            {
                var parsed = _dash.Parse(text, uri);
                if (!parsed.IsSuccess) return MediaInspectionResult.Failed(parsed.ErrorCode!, parsed.Reason!);
                return new MediaInspectionResult(true, MediaContainerKind.Dash, parsed.Qualities, parsed.IsLiveStream,
                    false, DrmSchemeKind.None, null, null, fetched.ContentLength,
                    _sanitizer.Sanitize(Path.GetFileNameWithoutExtension(uri.AbsolutePath) + ".mp4").SafeFileName);
            }

            var hls = _hls.Parse(text, uri);
            if (!hls.IsSuccess) return MediaInspectionResult.Failed(hls.ErrorCode!, hls.Reason!);
            return new MediaInspectionResult(true, MediaContainerKind.Hls, hls.Qualities, hls.IsLiveStream,
                false, DrmSchemeKind.None, null, null, fetched.ContentLength,
                _sanitizer.Sanitize(Path.GetFileNameWithoutExtension(uri.AbsolutePath) + ".mp4").SafeFileName);
        }

        var container = IsWebM(fetched.ContentType, uri) ? MediaContainerKind.WebM : MediaContainerKind.Mp4;
        var quality = new MediaQualityOption("original", "Original", null, null,
            container == MediaContainerKind.WebM ? "WebM" : "Mp4", uri, null, null);
        return new MediaInspectionResult(true, container, new[] { quality }, false, false,
            DrmSchemeKind.None, null, null, fetched.ContentLength,
            _sanitizer.Sanitize(Path.GetFileName(uri.AbsolutePath)).SafeFileName);
    }

    public async Task<MediaDownloadResult> DownloadAsync(MediaDownloadRequest request,
        IProgress<MediaProgressEvent>? progress = null, CancellationToken ct = default)
    {
        var inspection = await InspectAsync(request.SourceUri, _context.Source, ct).ConfigureAwait(false);
        if (inspection.DrmProtected)
            return Failed(inspection.ErrorCode!, inspection.UserMessage!);
        if (!inspection.IsSuccess) return Failed(inspection.ErrorCode!, inspection.UserMessage!);

        var fileName = _sanitizer.Sanitize(request.FileName).SafeFileName;
        Directory.CreateDirectory(request.DestinationDirectory);

        if (inspection.ContainerKind is MediaContainerKind.Mp4 or MediaContainerKind.WebM && _router is not null)
        {
            var result = await _router.ExecuteAsync(new DownloadTransferRequest(request.DownloadId,
                request.SourceUri, request.DestinationDirectory, fileName, inspection.ContentLength), progress is null ? null
                : new Progress<DownloadProgressEvent>(p => progress.Report(new MediaProgressEvent(request.DownloadId,
                    p.ConfirmedBytes, p.TotalBytes, "Downloading"))), ct).ConfigureAwait(false);
            return result.State == DownloadLifecycleState.Completed
                ? new MediaDownloadResult(true, result.FinalFilePath, result.BytesTransferred, null, null)
                : Failed(result.ErrorCode ?? "ERR_DOWNLOAD_FAILED", result.Reason ?? "The download did not complete.");
        }

        var quality = request.SelectedQuality ?? inspection.Qualities.FirstOrDefault();
        if (quality is null) return Failed("ERR_MANIFEST_INVALID", "No quality option was available.");
        quality = await ResolveSegmentsAsync(quality, ct).ConfigureAwait(false);

        var staging = Path.Combine(request.DestinationDirectory, ".rdm-media-" + request.DownloadId.ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            var videoPath = await StageTrackAsync(quality.Video, staging, "video.bin", request.DownloadId, progress, ct)
                .ConfigureAwait(false);
            string? audioPath = null;
            if (quality.Audio is not null)
                audioPath = await StageTrackAsync(quality.Audio, staging, "audio.bin", request.DownloadId, progress, ct)
                    .ConfigureAwait(false);

            var remux = await _remuxer.RemuxAsync(new RemuxRequest(videoPath, audioPath,
                request.DestinationDirectory, fileName, quality.Container == "WebM" ? "webm" : "mp4",
                quality.Container != "WebM", request.SourceUri, TimeSpan.FromMinutes(5)), ct).ConfigureAwait(false);
            return remux.IsSuccess
                ? new MediaDownloadResult(true, remux.OutputPath, new FileInfo(remux.OutputPath!).Length, null, null)
                : Failed(remux.ErrorCode ?? "ERR_REMUX_FAILED", remux.Reason ?? "The media could not be finalized.");
        }
        catch (OperationCanceledException) { return Failed("ERR_CANCELED", "The download was canceled."); }
        finally
        {
            try { Directory.Delete(staging, recursive: true); } catch { }
        }
    }

    private async Task<MediaQualityOption> ResolveSegmentsAsync(MediaQualityOption quality, CancellationToken ct)
    {
        if (quality.Video is { Segments.Count: > 0 }) return quality;
        if (!quality.Container.Equals("HLS", StringComparison.OrdinalIgnoreCase)) return quality;

        var fetched = await FetchAsync(quality.SourceUri, ct).ConfigureAwait(false);
        if (fetched.ErrorCode is not null) return quality;
        var parsed = _hls.Parse(System.Text.Encoding.UTF8.GetString(fetched.Bytes), quality.SourceUri);
        var mediaTrack = parsed.IsSuccess ? parsed.Qualities.FirstOrDefault()?.Video : null;
        return mediaTrack is null ? quality : quality with { Video = mediaTrack };
    }

    private async Task<string> StageTrackAsync(MediaTrackSpec? track, string staging, string fileName,
        Guid downloadId, IProgress<MediaProgressEvent>? progress, CancellationToken ct)
    {
        var path = Path.Combine(staging, fileName);
        await using (var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None,
            64 * 1024, FileOptions.Asynchronous | FileOptions.WriteThrough))
        {
            long total = 0;
            foreach (var segment in track?.Segments ?? Array.Empty<MediaSegmentSpec>())
            {
                var validation = _guard.Validate(segment.Uri.ToString(), _context);
                if (!validation.IsAllowed || validation.NormalizedUri is null)
                    throw new InvalidOperationException(validation.ErrorCode ?? "ERR_SSRF_BLOCKED");
                if (validation.NormalizedUri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)
                    && segment.Uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("ERR_HTTPS_DOWNGRADE_BLOCKED");
                using var response = await _client.GetAsync(validation.NormalizedUri, HttpCompletionOption.ResponseHeadersRead, ct)
                    .ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                await using var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                var bytes = await ReadBoundedAsync(input, ct).ConfigureAwait(false);
                await output.WriteAsync(bytes, ct).ConfigureAwait(false);
                total += bytes.Length;
                progress?.Report(new MediaProgressEvent(downloadId, total, null, "Fetching segments"));
            }
            await output.FlushAsync(ct).ConfigureAwait(false);
            output.Flush(flushToDisk: true);
        }
        return path;
    }

    private async Task<byte[]> ReadBoundedAsync(Stream stream, CancellationToken ct)
    {
        await using var buffer = new MemoryStream();
        var chunk = new byte[64 * 1024];
        while (true)
        {
            var read = await stream.ReadAsync(chunk, ct).ConfigureAwait(false);
            if (read == 0) break;
            if (buffer.Length + read > ResourceLimitsPolicy.Default.MaxManifestBytes)
                throw new InvalidOperationException("ERR_MANIFEST_LIMIT_EXCEEDED");
            await buffer.WriteAsync(chunk.AsMemory(0, read), ct).ConfigureAwait(false);
        }
        return buffer.ToArray();
    }

    private async Task<(byte[] Bytes, string? ContentType, long? ContentLength, string? ErrorCode, string? Reason)> FetchAsync(
        Uri uri, CancellationToken ct)
    {
        if (uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) == false
            && uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) == false)
            return (Array.Empty<byte>(), null, null, "ERR_INVALID_URL", "Only web media addresses are allowed.");

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            using var response = await _redirects.SendAsync(_client, request, Guid.NewGuid(), ct).ConfigureAwait(false);
            if (response.Content.Headers.ContentLength > ResourceLimitsPolicy.Default.MaxManifestBytes)
                return (Array.Empty<byte>(), null, null, "ERR_MANIFEST_LIMIT_EXCEEDED", "This media source is too large.");
            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            var bytes = await ReadBoundedAsync(stream, ct).ConfigureAwait(false);
            return (bytes, response.Content.Headers.ContentType?.MediaType, response.Content.Headers.ContentLength,
                null, null);
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("ERR_", StringComparison.Ordinal))
        {
            return (Array.Empty<byte>(), null, null, ex.Message, "This media source is not allowed.");
        }
        catch (Exception ex)
        {
            return (Array.Empty<byte>(), null, null, "ERR_NETWORK_FAILED", ex.Message);
        }
    }

    private static bool IsManifest(string? contentType, Uri uri, string text)
    {
        var type = contentType ?? string.Empty;
        if (type.Contains("mpegurl", StringComparison.OrdinalIgnoreCase)
            || type.Contains("dash+xml", StringComparison.OrdinalIgnoreCase)) return true;
        if (uri.AbsolutePath.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase)
            || uri.AbsolutePath.EndsWith(".mpd", StringComparison.OrdinalIgnoreCase)) return true;
        return text.StartsWith("#EXTM3U", StringComparison.OrdinalIgnoreCase) || text.Contains("<MPD", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsWebM(string? contentType, Uri uri)
        => (contentType ?? string.Empty).Contains("webm", StringComparison.OrdinalIgnoreCase)
           || uri.AbsolutePath.EndsWith(".webm", StringComparison.OrdinalIgnoreCase);

    private static MediaDownloadResult Failed(string code, string message)
        => new(false, null, 0, code, message);
}
